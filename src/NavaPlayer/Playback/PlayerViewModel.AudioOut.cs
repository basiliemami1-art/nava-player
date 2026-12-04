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
    private DateTime _audioRepairAt;

    private static string PreferredDevice => SettingsService.Current.AudioDevice is { Length: > 0 } d ? d : "auto";

    /// <summary>After mpv starts: the saved device if it is there, the default output if not.</summary>
    private void InitAudioOutput()
    {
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
        if (!_announceFallback || !_audioFallback) return;
        _announceFallback = false;
        Osd?.Invoke(Controls.Glyphs.Speaker, L.T("خروجی صدای انتخاب‌شده وصل نیست؛ صدا از خروجی پیش‌فرض پخش می‌شود", "The chosen audio output isn't connected; audio plays from the default output"));
    }

    private void ReadDeviceList(string? json)
    {
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            _deviceNames.Clear();
            foreach (var d in doc.RootElement.EnumerateArray())
            {
                var name = d.GetProperty("name").GetString() ?? "";
                if (name.Length > 0) _deviceNames[name] = d.TryGetProperty("description", out var ds) ? ds.GetString() ?? name : name;
            }
        }
        catch (Exception ex) { Log.Warn("audio-device-list parse failed: " + ex.Message); }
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
        ReadDeviceList(json);
        var preferred = PreferredDevice;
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

    /// <summary>Runs on every mpv warning/error, before the log rate limit.</summary>
    private void WatchAudioLog(string prefix, string text)
    {
        if (prefix == "cplayer" && text.StartsWith("Could not open/initialize audio device", StringComparison.Ordinal))
            _ui.BeginInvoke(OnAudioOutputFailed, DispatcherPriority.Background);
    }

    /// <summary>mpv could not open the output and dropped the sound: pick an output that exists and restore it.</summary>
    private void OnAudioOutputFailed()
    {
        if (!HasMedia || DateTime.UtcNow - _audioRepairAt < TimeSpan.FromSeconds(4)) return;
        if (PassthroughOutputFailed()) return; // a bitstream the device does not take: decoded sound on the same device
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
        if (!HasMedia || IsAudioOnlyWithoutTracks) return;
        _ = _ui.BeginInvoke(async () =>
        {
            await Task.Delay(400);
            if (!HasMedia) return;
            if (Mpv.GetString("current-tracks/audio/id") is { Length: > 0 }) return; // still playing: the output switch was enough
            long id = _audioTrackId > 0 ? _audioTrackId : AudioTracks.FirstOrDefault()?.Id ?? 0;
            if (id <= 0) return;
            _audioRepairAt = DateTime.UtcNow;
            Log.Info($"audio: restoring audio track {id}");
            Mpv.SetString("aid", id.ToString(CultureInfo.InvariantCulture));
        }, DispatcherPriority.Background);
    }

    private bool IsAudioOnlyWithoutTracks => AudioTracks.Count == 0;

    private void NoteSelectedAudioTrack()
    {
        foreach (var t in AudioTracks)
            if (t.IsSelected) { _audioTrackId = t.Id; return; }
    }
}
