using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Dolby and DTS sound handed to the TV, soundbar or receiver as it is in the file (a bitstream over
/// HDMI or S/PDIF), for that device to decode: real surround, Dolby Atmos where the track carries it.
/// Off unless the viewer turns it on, because a bitstream cannot be touched on the way: speech
/// clarity, the equalizer, loudness leveling, the voice dub's lowering and Nava's own volume all need
/// the decoded sound. So it steps in only when nothing else is asked of the sound — a Dolby or DTS
/// track of the video itself, normal speed, not muted, no voice dub — and steps out again by itself.
/// A device that refuses a format gets the decoded sound as before (mpv falls back; Nava notes the
/// refusal and stops asking for that format).
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>Codec of a track → what to ask mpv to pass through, best first.</summary>
    private static readonly Dictionary<string, string[]> SpdifFormats = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ac3"] = new[] { "ac3" },
        ["eac3"] = new[] { "eac3" },
        ["truehd"] = new[] { "truehd" },
        ["dts"] = new[] { "dts-hd", "dts" }, // DTS-HD where the device takes it, else its DTS core
    };

    private readonly HashSet<string> _spdifRefused = new(StringComparer.OrdinalIgnoreCase);
    private string? _spdif;          // what mpv is asked to pass through now (null: decode as usual)
    private string _spdifWhyNot = "";
    private bool _spdifActive;       // mpv really sends the bitstream
    private bool _spdifAnnounced;
    private int _spdifCheck;

    [ObservableProperty] private bool _audioPassthrough;

    /// <summary>What is happening to the sound now, for the audio panel.</summary>
    public string PassthroughState
    {
        get
        {
            if (!AudioPassthrough) return "";
            if (_spdifActive)
                return L.T($"اکنون صدای {FriendlyCodec(SelectedAudioCodec ?? "")} دست‌نخورده به {(PreferredDevice == "auto" ? "خروجی صدای ویندوز" : "«" + DeviceLabel(PreferredDevice) + "»")} می‌رود. ", $"The {FriendlyCodec(SelectedAudioCodec ?? "")} audio now goes untouched to {(PreferredDevice == "auto" ? "the Windows audio output" : "“" + DeviceLabel(PreferredDevice) + "”")}. ") +
                       L.T("وضوح گفتار، اکولایزر و بلندی صدای نوا برای این صدا کار نمی‌کنند؛ بلندی را با کنترل تلویزیون یا ساندبار تنظیم کنید.", "Nava's dialogue clarity, equalizer and loudness don't work on this audio; set the volume with the TV or soundbar remote.");
            return _spdifWhyNot;
        }
    }

    private string? SelectedAudioCodec => AudioTracks.FirstOrDefault(t => t.IsSelected)?.Codec;

    partial void OnAudioPassthroughChanged(bool value)
    {
        if (SettingsService.Current.AudioPassthrough != value)
        {
            SettingsService.Current.AudioPassthrough = value;
            SettingsService.Save(notify: false);
        }
        _spdifRefused.Clear(); // turned on again: every format gets a fresh try
        _spdifAnnounced = false;
        UpdatePassthrough();
    }

    public void SetAudioPassthrough(bool on)
    {
        AudioPassthrough = on;
        Osd?.Invoke(Controls.Glyphs.Speaker, on ? L.T("صدای فراگیر مستقیم (Dolby / DTS) روشن شد", "Surround passthrough (Dolby / DTS) on") : L.T("صدای فراگیر مستقیم خاموش شد", "Surround passthrough off"));
    }

    /// <summary>What to pass through for the sound playing now, or null with the reason in <see cref="_spdifWhyNot"/>.</summary>
    private string? PassthroughTarget()
    {
        _spdifWhyNot = "";
        if (!AudioPassthrough || !HasMedia) return null;
        var track = AudioTracks.FirstOrDefault(t => t.IsSelected);
        if (track?.Codec == null || !SpdifFormats.TryGetValue(track.Codec, out var formats))
        {
            _spdifWhyNot = track?.Codec is { Length: > 0 } c
                ? L.T($"صدای این ویدیو ({FriendlyCodec(c)}) از نوع Dolby یا DTS نیست؛ مثل همیشه پخش می‌شود و ابزارهای صدای نوا کار می‌کنند.", $"This video's audio ({FriendlyCodec(c)}) isn't Dolby or DTS; it plays as usual and Nava's audio tools work.")
                : "";
            return null;
        }
        if (AiDubOn) { _spdifWhyNot = L.T("دوبلهٔ صوتی روشن است؛ صدای فیلم باید آرام شود، پس مثل همیشه پخش می‌شود.", "The AI voice-over is on; the film's audio has to duck, so it plays as usual."); return null; }
        if (Math.Abs(Speed - 1) > 0.001) { _spdifWhyNot = L.T("سرعت پخش عادی نیست؛ صدا مثل همیشه پخش می‌شود.", "The playback speed isn't normal; audio plays as usual."); return null; }
        if (IsMuted) { _spdifWhyNot = L.T("صدا بسته است.", "Audio is muted."); return null; }
        var format = formats.FirstOrDefault(f => !_spdifRefused.Contains(f));
        if (format == null)
            _spdifWhyNot = L.T($"دستگاه صدا قالب {FriendlyCodec(track.Codec)} را به‌صورت مستقیم نپذیرفت؛ نوا خودش آن را باز می‌کند و مثل همیشه پخش می‌شود.", $"The audio device didn't accept {FriendlyCodec(track.Codec)} directly; Nava decodes it itself and it plays as usual.");
        return format;
    }

    /// <summary>Called whenever something the decision rests on changes (track, speed, mute, voice dub, the setting).</summary>
    private void UpdatePassthrough(bool recheck = false)
    {
        if (_spdifReloading) return; // the track list changes while the decoder restarts
        var want = PassthroughTarget();
        if (want == _spdif && want != null && recheck) CheckPassthroughSoon(); // a new file: the same question again
        if (want != _spdif)
        {
            _spdif = want;
            OnPropertyChanged(nameof(AudioFormatHint));
            OnPropertyChanged(nameof(DialogueState));
            _spdifCheck++;
            UpdateSmoothMotionState();
            _spdifActive = false;
            if (want != null)
            {
                Mpv.SetString("af", "");            // a bitstream cannot go through filters
                Mpv.SetString("audio-spdif", want);
                Log.Info($"passthrough: asking for {want}");
            }
            else
            {
                Mpv.SetString("audio-spdif", "");
                Log.Info("passthrough: off for this sound");
                ApplyAudioFilters();
            }
            ReloadAudioDecoder();
            if (want != null) CheckPassthroughSoon();
        }
        OnPropertyChanged(nameof(PassthroughState));
    }

    /// <summary>The choice between a bitstream and decoded sound is made when the decoder starts: start it again.</summary>
    private void ReloadAudioDecoder()
    {
        if (!HasMedia) return;
        var id = Mpv.GetString("current-tracks/audio/id");
        if (string.IsNullOrEmpty(id)) return;
        int epoch = _playbackEpoch;
        _spdifReloading = true;
        try
        {
            Mpv.SetString("aid", "no");
            Mpv.SetString("aid", id);
        }
        finally
        {
            // the track-list changes of these two steps arrive after this method: let them pass first
            _ = _ui.BeginInvoke(async () =>
            {
                await Task.Delay(350);
                if (epoch != _playbackEpoch || _healthClosed) return;
                _spdifReloading = false;
                UpdatePassthrough(); // whatever changed meanwhile (another file, another track) is looked at now
            }, DispatcherPriority.Background);
        }
    }

    private bool _spdifReloading;

    /// <summary>A moment after asking: is the bitstream going out, or did the device refuse and mpv decode after all?</summary>
    private void CheckPassthroughSoon()
    {
        int check = ++_spdifCheck;
        _ = _ui.BeginInvoke(async () =>
        {
            for (int waited = 0; waited < 14;)
            {
                await Task.Delay(500);
                if (check != _spdifCheck || _spdif == null || !HasMedia) return;
                var format = Mpv.GetString("audio-params/format") ?? "";
                if (format.Length == 0)
                {
                    // the sound has not started yet: while paused or buffering that says nothing (some formats need
                    // several frames before the output opens), so only time spent playing counts
                    if (Mpv.GetFlag("pause") != true && Mpv.GetFlag("paused-for-cache") != true) waited++;
                    continue;
                }
                if (format.StartsWith("spdif", StringComparison.OrdinalIgnoreCase))
                {
                    _spdifActive = true;
                    Log.Info($"passthrough: {format} goes out as it is");
                    OnPropertyChanged(nameof(PassthroughState));
                    if (!_spdifAnnounced)
                    {
                        _spdifAnnounced = true;
                        Osd?.Invoke(Controls.Glyphs.Speaker, L.T($"صدای {FriendlyCodec(SelectedAudioCodec ?? "")} مستقیم به دستگاه صدا می‌رود — بلندی را با تلویزیون یا ساندبار تنظیم کنید", $"The {FriendlyCodec(SelectedAudioCodec ?? "")} audio goes straight to the audio device — set the volume with the TV or soundbar"));
                    }
                    return;
                }
                // decoded sound although a bitstream was asked for: the device does not take this format
                Log.Info($"passthrough: the output did not take {_spdif} (playing {format}); not asked again");
                _spdifRefused.Add(_spdif);
                UpdatePassthrough();
                return;
            }
            // seven seconds of playing and still no sound: this format does not get through; decoded sound instead
            if (check != _spdifCheck || _spdif == null) return;
            Log.Info($"passthrough: no sound came with {_spdif}; not asked again");
            _spdifRefused.Add(_spdif);
            UpdatePassthrough();
        }, DispatcherPriority.Background);
    }

    /// <summary>mpv could not open the output while a bitstream was asked for: that format is refused, not the device gone.</summary>
    private bool PassthroughOutputFailed()
    {
        if (_spdif == null) return false;
        Log.Info($"passthrough: the output could not be opened for {_spdif}; not asked again");
        _spdifRefused.Add(_spdif);
        _spdifCheck++;
        UpdatePassthrough();
        return true;
    }
}
