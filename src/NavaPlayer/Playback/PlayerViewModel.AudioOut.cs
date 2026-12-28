using System.Globalization;
using System.Text.Json;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// The chosen audio output can vanish: a TV on HDMI that is switched off, Bluetooth headphones out
/// of range. mpv then fails to open the forced device and keeps playing without sound. Instead we
/// fall back to Windows' default output while the chosen one is gone, and return to it when it is
/// back.
/// </summary>
public sealed partial class PlayerViewModel
{
    private readonly Dictionary<string, string> _deviceNames = new();
    private bool _audioFallback;
    private long _audioTrackId;
    private bool _audioOffByChoice, _pendingOutputFailure;
    private DispatcherTimer? _audioRetry;
    private int _audioAttempts;
    private long _lastAudioAttempt;
    private bool _failureQueued, _silentOutput, _intentionalNull;
    private int _audioRevision;

    private void CancelAudioRepair()
    {
        _audioRevision++;
        _audioRetry?.Stop();
        _audioRetry = null;
        _audioAttempts = 0;
        _pendingOutputFailure = _failureQueued = false;
    }

    // While a film opens, the picture filters are built and swapped, and the player's loop can stand still for half
    // a second or more. mpv keeps 0.2 s of sound ready, so the sound broke off two or three times in the first
    // seconds of nearly every film (measured: 17 gaps in 6 openings; with one second ready: none). Volume and mute
    // act at once with either; sound filters are heard only after what is already waiting, so the voice-over (which
    // lowers the film's sound under each line) and the equalizer's sliders take the short one.
    internal const string LongSound = "1", ShortSound = "0.2";
    private string _soundAhead = LongSound;

    /// <summary>How much sound mpv keeps ready. The output reads it when it is opened, so a change opens it again.</summary>
    private void KeepSoundAhead(string seconds)
    {
        if (_soundAhead == seconds) return;
        _soundAhead = seconds;
        Mpv.SetString("audio-buffer", seconds);
        if (HasMedia && _spdif == null && Mpv.GetString("current-ao") is { Length: > 0 } output && output != "null") Mpv.Command("ao-reload");
    }

    private static string PreferredDevice => SettingsService.Current.AudioDevice is { Length: > 0 } d ? d : "auto";

    /// <summary>After mpv starts: the saved device if it is there, the default output if not.</summary>
    private void InitAudioOutput()
    {
        // An explicit null driver (silent automation) is a working clock, not endpoint loss.
        _intentionalNull = Mpv.GetString("ao") == "null";
        ReadDeviceList(Mpv.GetString("audio-device-list"));
        var preferred = PreferredDevice;
        if (preferred == "auto") return;
        if (_deviceNames.TryGetValue(preferred, out var present))
        {
            Mpv.SetString("audio-device", preferred);
            RememberDeviceLabel(present);
        }
        else
        {
            SetAudioFallback(true);
            _announceFallback = true;
            Log.Info($"audio: saved output {preferred} is not connected, using the default output");
        }
    }

    private bool _announceFallback;

    /// <summary>Tell once, when there is something playing, that the saved output was missing at start.</summary>
    private void OnFileLoadedAudio()
    {
        OnAudioOutputChanged(Mpv.GetString("current-ao"));
        if (_pendingOutputFailure)
        {
            _pendingOutputFailure = false;
            QueueOutputFailure();
        }
        if (!_announceFallback || !_audioFallback) return;
        _announceFallback = false;
        Osd?.Invoke(Controls.Glyphs.Speaker, L.T("خروجی صدای انتخاب‌شده وصل نیست؛ صدا از خروجی پیش‌فرض پخش می‌شود", "The chosen audio output isn't connected; audio plays from the default output"));
    }

    private bool ReadDeviceList(string? json)
    {
        if (string.IsNullOrEmpty(json)) return false;
        try
        {
            using var doc = JsonDocument.Parse(json);
            var parsed = new Dictionary<string, string>();
            foreach (var d in doc.RootElement.EnumerateArray())
            {
                var name = d.GetProperty("name").GetString() ?? "";
                if (name.Length > 0) parsed[name] = d.TryGetProperty("description", out var ds) ? ds.GetString() ?? name : name;
            }
            if (parsed.Count == _deviceNames.Count && parsed.All(p => _deviceNames.TryGetValue(p.Key, out var label) && p.Value == label))
                return false;
            _deviceNames.Clear();
            foreach (var entry in parsed) _deviceNames.Add(entry.Key, entry.Value);
            return true;
        }
        catch (Exception ex) { Log.Warn("audio-device-list parse failed: " + ex.Message); return false; }
    }

    private string DeviceLabel(string name) =>
        _deviceNames.TryGetValue(name, out var d) ? d
        : name == PreferredDevice && SettingsService.Current.AudioDeviceLabel is { Length: > 0 } saved ? saved
        : _lastPreferredLabel ?? L.T("انتخاب‌شده", "Chosen");

    /// <summary>The chosen output is not connected: the audio panel says so and offers to forget it.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private string _audioFallbackText = "";

    private void SetAudioFallback(bool on)
    {
        _audioFallback = on;
        var preferred = PreferredDevice;
        AudioFallbackText = on && preferred != "auto"
            ? L.T($"خروجی انتخاب‌شده («{DeviceLabel(preferred)}») الان وصل نیست — صدا از خروجی پیش‌فرض ویندوز پخش می‌شود و با وصل شدنش خودکار برمی‌گردد.", $"The chosen output (“{DeviceLabel(preferred)}”) isn't connected right now — audio plays from the Windows default output and switches back automatically when it's connected.")
            : "";
    }

    /// <summary>The chosen output's name, kept so a later "not connected" can say which one.</summary>
    private void RememberDeviceLabel(string label)
    {
        _lastPreferredLabel = label;
        if (SettingsService.Current.AudioDeviceLabel == label) return;
        SettingsService.Current.AudioDeviceLabel = label;
        SettingsService.Save(notify: false);
    }

    /// <summary>"Forget it": Windows' default output from now on.</summary>
    public void ForgetAudioDevice()
    {
        var label = DeviceLabel(PreferredDevice);
        SetAudioDevice("auto");
        Log.Info("audio: saved output forgotten, using the default output");
        Osd?.Invoke(Controls.Glyphs.Speaker, L.T($"«{label}» فراموش شد؛ صدا همیشه از خروجی پیش‌فرض ویندوز پخش می‌شود", $"“{label}” forgotten; audio always plays from the Windows default output"));
    }

    private string? _lastPreferredLabel;

    /// <summary>audio-device-list changed (hot-plug).</summary>
    private void OnAudioDevicesChanged(string? json)
    {
        if (!ReadDeviceList(json)) return;
        _audioAttempts = 0;
        var preferred = PreferredDevice;
        if (preferred == "auto" || _audioFallback) RepairAudioTrackSoon();
        if (preferred == "auto") return;
        if (_deviceNames.TryGetValue(preferred, out var label)) RememberDeviceLabel(label);
        bool present = _deviceNames.ContainsKey(preferred);

        if (!present && !_audioFallback)
        {
            SetAudioFallback(true);
            Log.Warn($"audio: output {preferred} disconnected, switching to the default output");
            Mpv.SetString("audio-device", "auto");
            Osd?.Invoke(Controls.Glyphs.Speaker, L.T($"خروجی صدای «{DeviceLabel(preferred)}» قطع شد؛ صدا از خروجی پیش‌فرض پخش می‌شود", $"Audio output “{DeviceLabel(preferred)}” disconnected; audio plays from the default output"));
            RepairAudioTrackSoon();
        }
        else if (present && _audioFallback)
        {
            SetAudioFallback(false);
            Log.Info($"audio: output {preferred} is back");
            Mpv.SetString("audio-device", preferred);
            if (HasMedia) Osd?.Invoke(Controls.Glyphs.Speaker, L.T($"صدا به «{DeviceLabel(preferred)}» برگشت", $"Audio back on “{DeviceLabel(preferred)}”"));
            RepairAudioTrackSoon();
        }
    }

    // mpv can keep decoding into its null output when every Windows endpoint is gone.
    // The track remains selected, so aid alone cannot tell whether the user hears anything.
    private void OnAudioOutputChanged(string? output)
    {
        if (_intentionalNull || !_playbackReady || _audioOffByChoice || string.IsNullOrEmpty(output)) return;
        if (output == "null")
        {
            if (!_silentOutput)
                Osd?.Invoke(Controls.Glyphs.Speaker, L.T("خروجی صدا در دسترس نیست. پخش فعلاً بی‌صدا ادامه دارد.", "No audio output available. Playback continues without sound."));
            _silentOutput = true;
            QueueOutputFailure();
        }
        else if (_silentOutput)
        {
            _silentOutput = false;
            _audioAttempts = 0;
            Osd?.Invoke(Controls.Glyphs.Speaker, L.T("خروجی صدا دوباره وصل شد", "Audio output restored"));
        }
    }

    /// <summary>Runs on every mpv warning/error, before the log rate limit.</summary>
    private void WatchAudioLog(string prefix, string text)
    {
        if (prefix == "cplayer" && text.StartsWith("Could not open/initialize audio device", StringComparison.Ordinal))
        {
            if (!_playbackReady) _pendingOutputFailure = true;
            else QueueOutputFailure();
        }
    }

    private void QueueOutputFailure()
    {
        if (_failureQueued || _audioOffByChoice) return;
        _failureQueued = true;
        int revision = _audioRevision;
        _ui.BeginInvoke(() =>
        {
            if (revision != _audioRevision) return;
            _failureQueued = false;
            if (_playbackReady && !_audioOffByChoice) OnAudioOutputFailed();
        }, DispatcherPriority.Background);
    }

    /// <summary>mpv could not open the output and dropped the sound: pick an output that exists and restore it.</summary>
    private void OnAudioOutputFailed()
    {
        if (!HasMedia || _healthClosed || IsResolving) return;
        // A device switch may already have succeeded while the error was waiting on the UI queue.
        if (!_intentionalNull && _spdif == null && Mpv.GetString("current-ao") is { Length: > 0 } output &&
            output != "null" && Mpv.GetLong("current-tracks/audio/id") is > 0) return;
        if (PassthroughOutputFailed()) { RepairAudioTrackSoon(); return; } // a bitstream the device does not take: decoded sound on the same device
        ReadDeviceList(Mpv.GetString("audio-device-list"));
        // decide by the output mpv really tried, not by what we believe it is using
        var failed = Mpv.GetString("audio-device") is { Length: > 0 } d ? d : "auto";
        if (failed != "auto")
        {
            SetAudioFallback(PreferredDevice != "auto");
            Log.Warn($"audio: could not open {failed}, switching to the default output");
            Mpv.SetString("audio-device", "auto");
            Osd?.Invoke(Controls.Glyphs.Speaker, L.T($"خروجی صدای «{DeviceLabel(failed)}» در دسترس نیست؛ صدا از خروجی پیش‌فرض پخش می‌شود", $"Audio output “{DeviceLabel(failed)}” isn't available; audio plays from the default output"));
        }
        RepairAudioTrackSoon();
    }

    /// <summary>
    /// mpv keeps the aid option when it drops a failed audio track, so setting it again rebuilds the
    /// audio chain on the (new) output.
    /// </summary>
    private void RepairAudioTrackSoon()
    {
        if (!_playbackReady || !HasMedia || _audioOffByChoice || _audioRetry != null || _healthClosed) return;
        if (Environment.TickCount64 - _lastAudioAttempt > 15_000) _audioAttempts = 0;
        if (_audioAttempts >= 3) return;
        int epoch = _playbackEpoch;
        var retry = _audioRetry = new DispatcherTimer(DispatcherPriority.Background, _ui)
        {
            Interval = TimeSpan.FromMilliseconds(_audioAttempts switch { 0 => 400, 1 => 1200, _ => 3000 })
        };
        retry.Tick += (_, _) =>
        {
            retry.Stop();
            if (epoch != _playbackEpoch || retry != _audioRetry) return;
            _audioRetry = null;
            if (!_playbackReady || !HasMedia || IsResolving || _audioOffByChoice || _healthClosed) return;
            bool reopen = !_intentionalNull && Mpv.GetString("current-ao") == "null";
            if (!reopen && Mpv.GetLong("current-tracks/audio/id") is > 0) return;
            var track = AudioTracks.FirstOrDefault(t => t.Id == _audioTrackId) ?? AudioTracks.FirstOrDefault();
            if (track == null) return;
            _lastAudioAttempt = Environment.TickCount64;
            _audioAttempts++;
            Log.Info($"audio: restoring {(reopen ? "output" : "track " + track.Id)} (attempt {_audioAttempts})");
            if (reopen) Mpv.SetString("audio-device", _audioFallback ? "auto" : PreferredDevice);
            else Mpv.SetString("aid", track.Id.ToString(CultureInfo.InvariantCulture));
            RepairAudioTrackSoon();
        };
        retry.Start();
    }

    private void NoteSelectedAudioTrack()
    {
        foreach (var t in AudioTracks)
            if (t.IsSelected) { _audioTrackId = t.Id; return; }
    }
}
