using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Smart picture: what the player does by itself, only where a source needs it, at next to no GPU cost.
/// Interlaced TV (1080i/576i channels) is deinterlaced on the GPU at field rate (50/60 fps, no combing);
/// a starved stream (IPTV, small web copies) gets its colour banding smoothed; an HDR film on an ordinary
/// screen is tone-mapped keeping its contrast instead of looking dim and flat. A good source is left alone.
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>What smart picture is doing for the playing video ("" when nothing is needed).</summary>
    [ObservableProperty] private string _smartPictureState = "";

    private bool _autoDeband, _deinterlaceActive, _hdrToneMapped;
    private string _sourceGamma = "", _targetGamma = "";
    private DispatcherTimer? _smartTimer;

    /// <summary>mpv doesn't announce the measured bitrate or the deinterlacer's state: read every 2 s while playing.</summary>
    private void InitSmartPicture()
    {
        _smartTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) =>
        {
            if (!HasMedia || IsPaused || IsAudioOnly) return;
            OnVideoBitrate(Mpv.GetDouble("video-bitrate"));
            OnDeinterlaceActive(Mpv.GetFlag("deinterlace-active") == true);
            CheckAv1Health();
            CheckCaptionSilence();
        }, _ui);
        _smartTimer.Start();
    }
    private long _lowBitrateSince, _goodBitrateSince, _debandChangedAt;
    private double _bppAverage;

    /// <summary>At start, before mpv initializes.</summary>
    private void ConfigureSmartPicture(Action<string, string> o)
    {
        // only frames marked interlaced; with hardware decoding mpv uses the GPU's deinterlacer at field rate
        o("deinterlace", "auto");
        // tone mapping (HDR on an SDR screen): a few blown highlights must not dim the whole picture,
        // and the local contrast squeezed out by the tone curve is brought back
        o("hdr-peak-percentile", "99.995");
        o("hdr-contrast-recovery", "0.30");
    }

    /// <summary>A new file: the banding verdict belongs to the old one.</summary>
    private void ResetSmartPicture()
    {
        _lowBitrateSince = _goodBitrateSince = _debandChangedAt = 0;
        _bppAverage = 0;
        _dropsBase = -1;
        _av1Errors.Clear();
        _autoDeband = false;
        _deinterlaceActive = false;
        SchedulePictureQuality();
        UpdateSmartPicture();
    }

    /// <summary>
    /// The stream's measured bitrate against its size: bits per pixel per frame below what the codec needs
    /// for clean gradients (H.264 ≈ 0.06, HEVC/AV1/VP9 ≈ half) means banding in skies and shadows.
    /// A verdict needs a few seconds to settle either way (bitrate swings with the picture).
    /// </summary>
    private void SeedPictureQualityFromTrack()
    {
        var track = VideoTracks.FirstOrDefault(t => t.IsSelected);
        if (track == null || IsAudioOnly) return;
        var choice = Streams is { } stream ? CurrentVideo(stream) : null;
        double bits = Mpv.GetDouble("current-tracks/video/demux-bitrate") ?? (choice?.Kbps ?? 0) * 1000;
        double fps = Mpv.GetDouble("container-fps") ?? Mpv.GetDouble("current-tracks/video/demux-fps") ?? choice?.Fps ?? 0;
        if (bits <= 0 || fps <= 0 || track.Width is not > 0 || track.Height is not > 0) return;
        _bppAverage = bits / (fps * track.Width.Value * track.Height.Value);
        _compressedAtOpen = _autoDeband = _bppAverage < LowBitrateThreshold(track.Codec);
        _playbackFps = fps;
    }

    private static double LowBitrateThreshold(string? codec) =>
        codec is "h264" or "mpeg2video" or "mpeg4" or "mpeg1video" or "vc1" ? 0.06 : 0.035;

    private void OnVideoBitrate(double? bitsPerSecond)
    {
        if (bitsPerSecond is not > 0 || VideoWidth < 64 || VideoHeight < 64 || IsPaused || IsAudioOnly) return;
        double fps = Mpv.GetDouble("container-fps") ?? 0;
        if (fps is < 10 or > 120) fps = 25;
        double bpp = bitsPerSecond.Value / (VideoWidth * VideoHeight * fps);
        // adaptive streams (HLS channels, YouTube) swing with every segment: the verdict follows a moving
        // average (about half a minute), needs 10 s below / a minute above, and holds at least a minute
        _bppAverage = _bppAverage <= 0 ? bpp : _bppAverage * 0.85 + bpp * 0.15;
        var codec = Mpv.GetString("video-format") ?? "";
        double low = LowBitrateThreshold(codec);
        long now = Environment.TickCount64;
        if (_debandChangedAt != 0 && now - _debandChangedAt < 60_000) return;
        if (_bppAverage < low)
        {
            _goodBitrateSince = 0;
            if (_lowBitrateSince == 0) _lowBitrateSince = now;
            if (!_autoDeband && now - _lowBitrateSince > 10_000) SetAutoDeband(true, _bppAverage);
        }
        else if (_bppAverage > low * 1.4)
        {
            _lowBitrateSince = 0;
            if (_goodBitrateSince == 0) _goodBitrateSince = now;
            if (_autoDeband && now - _goodBitrateSince > 60_000) SetAutoDeband(false, _bppAverage);
        }
        else _lowBitrateSince = _goodBitrateSince = 0; // in between: no change
    }

    private void SetAutoDeband(bool on, double bpp)
    {
        if (on && _performanceLimited) return; // (also in the first seconds of a file, until the frames prove steady)
        _autoDeband = on;
        _debandChangedAt = Environment.TickCount64;
        if (!on) _compressedAtOpen = false;
        ApplyVsr();
        ApplyPictureQuality();
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"smart picture: deband {(on ? "on" : "off")} ({bpp:0.000} bits/pixel)"));
        UpdateSmartPicture();
    }

    private void OnDeinterlaceActive(bool active)
    {
        if (active == _deinterlaceActive) return;
        _deinterlaceActive = active;
        if (active) Log.Info("smart picture: interlaced source, GPU deinterlacing");
        UpdateSmartPicture();
    }

    private void UpdateSmartPicture()
    {
        var parts = new List<string>();
        if (HasMedia && _deinterlaceActive)
        {
            double fps = Mpv.GetDouble("estimated-vf-fps") ?? 0;
            parts.Add(L.T("تصویر درهم‌آمیختهٔ تلویزیونی با کارت گرافیک صاف شد", "Interlaced TV picture smoothed by the graphics card") + (fps > 40 ? " — " + Fa.Num(Math.Round(fps)) + L.T(" فریم در ثانیه", " frames per second") : ""));
        }
        if (HasMedia && _autoDeband) parts.Add(L.T("منبع کم‌حجم است: نوارهای رنگی آسمان و سایه‌ها نرم شد", "Low-bitrate source: color banding in skies and shadows smoothed"));
        if (HasMedia && _hdrToneMapped) parts.Add(L.T("HDR روی نمایشگر معمولی، با حفظ روشنایی و کنتراست", "HDR on a regular display, keeping brightness and contrast"));
        var state = string.Join("\n", parts);
        if (state != SmartPictureState) SmartPictureState = state;
        UpdateTechInfo();
    }

    /// <summary>The video's transfer (pq/hlg = HDR) and what mpv presents to the screen: HDR shown as SDR is tone-mapped.</summary>
    private void OnSourceGamma(string gamma)
    {
        bool wasHdr = CurrentScene == Scene.Hdr;
        _sourceGamma = gamma;
        UpdateToneMapped();
        if (gamma.Length > 0) _awaitsColour = false;
        if (gamma.Length > 0) ReviewGuess(gamma is "pq" or "hlg"); // empty: only the size is known so far
        if (gamma.Length > 0 && Adaptive && _loadRequestedAt > 0) ApplyPictureQuality(); // the first frame is still waiting: build its shaders once
        else if (wasHdr != (CurrentScene == Scene.Hdr)) SchedulePictureQuality();
    }

    private void OnTargetGamma(string? gamma) { _targetGamma = gamma ?? ""; UpdateToneMapped(); SchedulePictureQuality(); }

    private void UpdateToneMapped()
    {
        bool mapped = _sourceGamma is "pq" or "hlg" && _targetGamma.Length > 0 && _targetGamma is not ("pq" or "hlg");
        if (mapped == _hdrToneMapped) return;
        _hdrToneMapped = mapped;
        if (mapped) Log.Info($"smart picture: HDR ({_sourceGamma}) shown on an SDR screen ({_targetGamma}), tone mapping");
        UpdateSmartPicture();
    }

    /// <summary>Short tags for the tech line.</summary>
    private IEnumerable<string> SmartPictureTags()
    {
        if (_deinterlaceActive) yield return "Deint";
        if (_autoDeband) yield return "Deband";
    }
}
