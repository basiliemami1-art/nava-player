using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// A GPU fault — a driver reset, a crash inside NVIDIA's RTX Video Super Resolution, a display
/// coming and going — removes mpv's Direct3D device mid-playback. mpv then drops the video track
/// and carries on with sound alone ("Could not initialize video chain"), leaving a blank picture
/// until the file is reopened. We rebuild the video chain on a fresh device instead.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private bool _isRecoveringVideo;

    private DispatcherTimer? _recoverTimer;
    private int _recoverAttempts;
    private int _recoveriesThisFile;
    private long _videoTrackId;
    private bool _videoRendered;
    private DateTime _deviceLostAt;
    private bool _deviceLostWithVsr;

    /// <summary>VSR took the GPU down once: AI upscaling stays off until the next start.</summary>
    private bool _vsrFaulted;
    private bool _hwdecFaulted;

    private const int MaxAttempts = 3;
    private const int MaxRecoveriesPerFile = 6;

    /// <summary>Test hook: feeds a line through the mpv log path.</summary>
    internal void TestMpvLog(string prefix, string text) => OnMpvLog(prefix, "error", text);

    private int _playbackEpoch;
    private bool _playbackReady, _videoCheckQueued;

    // Invalidate delayed device callbacks immediately, even when the next URL takes time to resolve.
    private void ResetPlaybackRecovery()
    {
        _playbackEpoch++;
        InterruptSync();
        _preferAudioClock = false;
        _playbackReady = _videoCheckQueued = false;
        _deviceLostAt = default;
        _deviceLostWithVsr = false;
        _av1Errors.Clear();
        _dropsBase = -1;
        _spdifCheck++;
        _spdifReloading = _spdifActive = false;
        _audioTrackId = 0;
        _audioOffByChoice = _silentOutput = false;
        CancelAudioRepair();
        _recoverTimer?.Stop();
        IsRecoveringVideo = false;
        _recoverAttempts = 0;
        _recoveriesThisFile = 0;
        _videoTrackId = 0;
        _videoRendered = false;
    }

    /// <summary>Runs on every mpv warning/error, before the log rate limit.</summary>
    private void WatchForVideoLoss(string prefix, string text)
    {
        if (text.StartsWith("Device lost", StringComparison.Ordinal)
            || text.Contains("DXGI_ERROR_DEVICE_HUNG", StringComparison.Ordinal)
            || text.Contains("DXGI_ERROR_DEVICE_REMOVED", StringComparison.Ordinal)
            || text.Contains("DXGI_ERROR_DEVICE_RESET", StringComparison.Ordinal))
        {
            if (DateTime.UtcNow - _deviceLostAt > TimeSpan.FromSeconds(5)) _deviceLostWithVsr = false;
            _deviceLostAt = DateTime.UtcNow;
            _deviceLostWithVsr |= _vsrFactor > 0 || _trueHdrActive;
            if (_videoRendered) QueueVideoCheck(true); // the VO change can arrive before the DXGI message
        }
        else if (prefix == "vf" && text.StartsWith("Disabling filter vsr", StringComparison.Ordinal))
        {
            _deviceLostWithVsr = true;
        }
        else if (prefix == "cplayer" && (text.StartsWith("Could not initialize video chain", StringComparison.Ordinal)
                                         || text.StartsWith("Error opening/initializing the selected video_out", StringComparison.Ordinal)))
        {
            // At file start this means an undecodable video track: nothing to recover. Mid-playback it
            // is the device going away (or a retry of ours that failed again).
            bool deviceLost = DateTime.UtcNow - _deviceLostAt < TimeSpan.FromSeconds(5);
            if (_videoRendered || deviceLost || IsRecoveringVideo) QueueVideoCheck(deviceLost);
        }
    }

    private bool VideoOutputReady() => Mpv.GetFlag("vo-configured") == true &&
        Mpv.GetLong("current-tracks/video/id") is > 0 && Mpv.GetDouble("video-params/w") is > 0;

    private void QueueVideoCheck(bool deviceLost)
    {
        if (!_playbackReady || _videoCheckQueued || _healthClosed) return;
        int epoch = _playbackEpoch;
        _videoCheckQueued = true;
        _ui.BeginInvoke(() =>
        {
            if (epoch != _playbackEpoch) return;
            _videoCheckQueued = false;
            if (!VideoOutputReady()) OnVideoChainLost(deviceLost);
        }, DispatcherPriority.Background);
    }

    private void OnVideoOutputChanged(bool configured)
    {
        if (configured)
        {
            if (IsRecoveringVideo && VideoOutputReady()) FinishVideoRecovery();
        }
        else if (_videoRendered && DateTime.UtcNow - _deviceLostAt < TimeSpan.FromSeconds(5))
            QueueVideoCheck(true);
    }

    /// <summary>Remembers the video track the user is watching (it is deselected when the chain dies).</summary>
    private void NoteSelectedVideoTrack()
    {
        foreach (var t in VideoTracks)
            if (t.IsSelected) { _videoTrackId = t.Id; return; }
    }

    private void OnVideoChainLost(bool deviceLost)
    {
        // vid can already be "no" when the failure log arrives.
        if (!HasMedia || IsResolving || (IsAudioOnly && (_videoTrackId <= 0 || !_videoRendered))) return;

        if (_deviceLostWithVsr && !_vsrFaulted)
        {
            _vsrFaulted = true;
            Log.Warn("vsr: the GPU failed while RTX/Intel VSR was active; AI upscaling is off until restart");
            ApplyVsr();
        }

        if (IsRecoveringVideo)
        {
            // Shorten a long watchdog once. Repeated driver errors must not keep postponing the retry.
            if (_recoverTimer != null && _recoverTimer.Interval > TimeSpan.FromMilliseconds(1500))
                ScheduleRecoveryStep(TimeSpan.FromMilliseconds(1500));
            return;
        }

        if (_recoveriesThisFile > MaxRecoveriesPerFile) return;
        if (++_recoveriesThisFile > MaxRecoveriesPerFile)
        {
            Log.Warn("video recovery: too many GPU failures on this file, giving up");
            Osd?.Invoke("", L.T("تصویر مدام از دست می‌رود — فایل را دوباره باز کنید یا درایور کارت گرافیک را بررسی کنید.", "The picture keeps getting lost — reopen the file or check the graphics driver."));
            return;
        }

        Log.Warn($"video recovery: video chain lost (device lost: {deviceLost}, vsr: {_deviceLostWithVsr}), rebuilding");
        _recoverAttempts = 0;
        IsRecoveringVideo = true;
        ResolvingText = L.T("بازیابی تصویر…", "Recovering the picture…");
        // Give the driver a moment to finish resetting the GPU before asking it for a new device.
        ScheduleRecoveryStep(TimeSpan.FromMilliseconds(1200));
    }

    private void ScheduleRecoveryStep(TimeSpan delay)
    {
        _recoverTimer ??= new DispatcherTimer(DispatcherPriority.Background, _ui);
        _recoverTimer.Stop();
        _recoverTimer.Interval = delay;
        _recoverTimer.Tick -= OnRecoveryTick;
        _recoverTimer.Tick += OnRecoveryTick;
        _recoverTimer.Start();
    }

    private void OnRecoveryTick(object? sender, EventArgs e)
    {
        _recoverTimer!.Stop();
        if (!IsRecoveringVideo) return;
        if (!_playbackReady || !HasMedia || IsResolving || _healthClosed) { IsRecoveringVideo = false; return; }

        if (VideoOutputReady())
        {
            FinishVideoRecovery();
            return;
        }

        if (_recoverAttempts >= MaxAttempts)
        {
            IsRecoveringVideo = false;
            Log.Warn("video recovery: failed after " + _recoverAttempts + " attempts");
            Osd?.Invoke("", L.T("تصویر بازیابی نشد — فایل را دوباره باز کنید.", "The picture couldn't be recovered — reopen the file."));
            return;
        }

        _recoverAttempts++;
        long id = _videoTrackId > 0 ? _videoTrackId : VideoTracks.FirstOrDefault()?.Id ?? 0;
        if (id <= 0) { IsRecoveringVideo = false; return; }

        if (_recoverAttempts == MaxAttempts && !_hwdecFaulted && Mpv.GetString("hwdec") != "no")
        {
            // Last try: decode on the CPU, so only presentation still needs the GPU.
            _hwdecFaulted = true;
            Log.Warn("video recovery: falling back to software decoding for this session");
            Mpv.SetString("hwdec", "no");
        }

        Log.Info($"video recovery: attempt {_recoverAttempts}, reselecting video track {id}");
        // mpv keeps the vid option when it drops a failed track, so setting it again is a real switch
        // (from "no track" to this one): it builds a new decoder, filter chain and VO.
        if (Mpv.GetLong("current-tracks/video/id") == id && Mpv.GetFlag("vo-configured") == false
            && Mpv.GetLong("current-tracks/audio/id") is > 0)
            Mpv.SetString("vid", "no"); // still selected, but the renderer is gone
        Mpv.SetString("vid", id.ToString(CultureInfo.InvariantCulture));
        // Watchdog: if neither a picture nor another failure arrives, check again.
        ScheduleRecoveryStep(TimeSpan.FromSeconds(4 * _recoverAttempts));
    }

    /// <summary>video-params came back while recovering.</summary>
    private void OnVideoParamsForRecovery(double width)
    {
        if (width <= 0) return;
        _videoRendered = true;
        if (IsRecoveringVideo && VideoOutputReady()) FinishVideoRecovery();
    }

    private void FinishVideoRecovery()
    {
        _recoverTimer?.Stop();
        IsRecoveringVideo = false;
        IsAudioOnly = false;
        UpdateSmoothMotionState();
        Log.Info($"video recovery: picture restored after {_recoverAttempts} attempt(s)");
        Osd?.Invoke("", _vsrFaulted && AiUpscale
            ? L.T("تصویر بازیابی شد · افزایش وضوح هوشمند باعث خطای درایور شد و تا اجرای بعدی خاموش ماند", "Picture recovered · smart upscaling caused a driver error and stays off until the next run")
            : L.T("تصویر پس از خطای کارت گرافیک بازیابی شد", "Picture recovered after a graphics card error"));
    }
}
