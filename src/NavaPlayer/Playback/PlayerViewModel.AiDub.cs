using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Playback;

/// <summary>
/// AI Persian dubbing ("دوبلهٔ هوشمند"): the Persian lines — Nava's own translation, or the film's own
/// Persian subtitles — spoken by an online neural voice in time with the picture, over the film's sound
/// (lowered while the voice speaks). It is a mode: once on it carries on from film to film and channel
/// to channel until it is turned off.
/// </summary>
public sealed partial class PlayerViewModel
{
    private AiDubber? _dubber;
    /// <summary>The Persian track's own lines when the dub speaks those (no translation needed).</summary>
    private List<SubtitleCue>? _dubCues;
    private int _dubGen;

    [ObservableProperty] private bool _aiDubOn;
    partial void OnAiDubOnChanged(bool value)
    {
        UpdatePassthrough();
        if (value) KeepSoundAhead(ShortSound); // the next film goes back to the long one
    }
    [ObservableProperty] private string _aiDubStatus = "";
    /// <summary>The voice is speaking a line right now.</summary>
    [ObservableProperty] private bool _aiDubSpeaking;
    [ObservableProperty] private string _aiDubVoice = SettingsService.Current.AiDubVoice;
    [ObservableProperty] private double _aiDubDuck = SettingsService.Current.AiDubDuck;
    [ObservableProperty] private double _aiDubGain = SettingsService.Current.AiDubGain;
    [ObservableProperty] private bool _aiDubShowText = SettingsService.Current.AiDubShowText;

    public string AiDubVoiceName => NeuralVoice.Find(AiDubVoice).Name;

    public static readonly string DubGlyph = Controls.Glyphs.Code(0xE720); // microphone

    [RelayCommand]
    public void ToggleAiDub()
    {
        if (AiDubOn)
        {
            StopAiDub();
            Osd?.Invoke(DubGlyph, L.T("دوبلهٔ هوشمند خاموش شد", "AI voice-over off"));
        }
        else StartAiDub();
    }

    private void StartAiDub()
    {
        if (!HasMedia)
        {
            Osd?.Invoke(DubGlyph, L.T("اول یک فیلم یا شبکه را پخش کنید، بعد دوبلهٔ هوشمند را روشن کنید", "Play a movie or channel first, then turn on the AI voice-over"));
            return;
        }
        _dubber ??= CreateDubber();
        AiDubOn = true;
        _dubber.DuckLevel = AiDubDuck;
        _dubber.Gain = AiDubGain;
        _dubber.SetVoice(AiDubVoice);
        _dubber.Start(Volume, IsMuted, Speed, IsPaused);
        ApplyAudioFilters(); // the film's sound gets its "duck" control
        Osd?.Invoke(DubGlyph, L.T("دوبلهٔ هوشمند روشن شد — با صدای ", "AI voice-over on — voice: ") + AiDubVoiceName);
        Log.Info($"ai dub: on, voice={AiDubVoice} duck={AiDubDuck:0.00}");
        _ = PrepareDubSourceAsync();
    }

    public void StopAiDub()
    {
        if (!AiDubOn) return;
        _dubGen++;
        AiDubOn = false;
        AiDubSpeaking = false;
        if (_dubCues != null && HasMedia) Mpv.SetFlag("sub-visibility", true);
        _dubCues = null;
        _dubber?.Stop();
        AiDubStatus = "";
        ApplyAudioFilters();
        OnTimeForPersian(_lastTimePos, false); // hidden subtitle text comes back
        Log.Info("ai dub: off");
    }

    private AiDubber CreateDubber()
    {
        var d = new AiDubber(_ui, Mpv, DubLinesBetween);
        d.StatusChanged += msg => { if (AiDubOn) AiDubStatus = msg.Length > 0 ? msg : DubReadyText(); };
        d.Speaking += on => AiDubSpeaking = on;
        return d;
    }

    private string DubReadyText() =>
        L.T("صدای ", "Voice: ") + AiDubVoiceName + (_dubCues != null ? L.T("، از زیرنویس خود فیلم", " · from the film's own subtitles") : L.T("، از ترجمه", " · from the translation"));

    /// <summary>The time on the clock the dub's lines use (the viewer's subtitle offsets included).</summary>
    private double DubClock(double t) => t - SubDelay - (_dubCues == null ? SettingsService.Current.PersianDelay + _hearLag : 0);

    private List<DubLine> DubLinesBetween(double from, double to)
    {
        if (_dubCues is { } cues)
        {
            var list = new List<DubLine>();
            int lo = 0, hi = cues.Count - 1, at = cues.Count;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (cues[mid].Start >= from) { at = mid; hi = mid - 1; } else lo = mid + 1;
            }
            for (int i = at; i < cues.Count && cues[i].Start <= to; i++)
                list.Add(new DubLine(cues[i].Start, cues[i].End, cues[i].Text, false));
            return list;
        }
        return _session?.FaLines(from, to) ?? new List<DubLine>();
    }

    /// <summary>Where the spoken lines come from: the film's own Persian subtitles if it has them, else the translation.</summary>
    private async Task PrepareDubSourceAsync()
    {
        int gen = ++_dubGen;
        _dubCues = null;
        if (!AiDubOn || !HasMedia) return;
        if (_session == null)
        {
            var fa = SubtitleTracks.FirstOrDefault(t => t.IsPersian && t.IsText && t.IsSelected)
                     ?? SubtitleTracks.FirstOrDefault(t => t.IsPersian && t.IsText);
            if (fa != null)
            {
                AiDubStatus = L.T("خواندن زیرنویس فیلم…", "Reading the film's subtitles…");
                var cues = await LoadTrackCuesAsync(fa);
                if (gen != _dubGen || !AiDubOn) return;
                if (cues is { Count: > 0 })
                {
                    cues.Sort((a, b) => a.Start.CompareTo(b.Start));
                    _dubCues = cues;
                    if (!fa.IsSelected) Mpv.SetString("sid", fa.Id.ToString(CultureInfo.InvariantCulture));
                    if (!AiDubShowText) Mpv.SetFlag("sub-visibility", false);
                    AiDubStatus = DubReadyText();
                    Log.Info($"ai dub: speaking the file's Persian track {fa.Display} ({cues.Count} lines)");
                    return;
                }
            }
            // nothing Persian to speak yet: the subtitles are translated first
            AiDubStatus = L.T("آماده‌سازی زیرنویس ترجمه‌شده برای دوبله…", "Preparing subtitles for the voice-over…");
            await StartPersianAsync(userInitiated: true);
            if (gen != _dubGen || !AiDubOn) return;
        }
        AiDubStatus = _session != null ? DubReadyText() : L.T("دوبله به زیرنویس نیاز دارد — ", "The voice-over needs subtitles — ") + PersianStatus;
        Log.Info("ai dub: source = " + (_session != null ? "translation" : "none"));
    }

    /// <summary>A new file or channel while dubbing: the old lines go, the new source is found once the subtitles are known.</summary>
    private async Task ContinueDubAsync(Task persianStart)
    {
        _dubber?.Reset();
        _dubCues = null;
        AiDubStatus = L.T("در انتظار زیرنویس…", "Waiting for subtitles…");
        try { await persianStart; } catch { /* reported by the subtitle code */ }
        if (AiDubOn && HasMedia) await PrepareDubSourceAsync();
    }

    /// <summary>All the lines of a Persian subtitle track (an external file, or read out of the video file).</summary>
    private async Task<List<SubtitleCue>?> LoadTrackCuesAsync(TrackItem t)
    {
        var item = _current;
        if (item == null) return null;
        try
        {
            if (t.IsExternal && t.ExternalFile is { } f && File.Exists(f)) return await Task.Run(() => SubtitleParser.ParseFile(f, t.Lang));
            if (!t.IsExternal && item.Kind == MediaKind.File)
            {
                if (CanReadNatively(item.Source, t))
                {
                    double startTime = Mpv.GetDouble("demuxer-start-time") ?? 0;
                    var cues = await ExtractNativeAsync(item.Source, t);
                    if (cues != null && Math.Abs(startTime) > 0.0005)
                        cues = cues.Select(c => c with { Start = c.Start - startTime, End = c.End - startTime }).ToList();
                    if (cues is { Count: > 0 }) return cues;
                }
                if (t.FfIndex != null && YtDlpService.FindFfmpeg() != null) return await ExtractEmbeddedAsync(item.Source, t.FfIndex.Value);
            }
        }
        catch (Exception ex) { Log.Warn("ai dub: reading the Persian track failed: " + ex.Message); }
        return null;
    }

    /// <summary>The af chain's last filter while dubbing: the film's sound, lowered under the voice.</summary>
    private string? DuckFilter() => AiDubOn
        ? "@navaduck:lavfi=[volume=volume=" + (_dubber?.CurrentDuck ?? 1).ToString("0.###", CultureInfo.InvariantCulture) + "]"
        : null;

    public void SetAiDubVoice(string id)
    {
        if (NeuralVoice.Persian.All(v => v.Id != id)) return;
        AiDubVoice = id;
    }

    partial void OnAiDubVoiceChanged(string value)
    {
        OnPropertyChanged(nameof(AiDubVoiceName));
        SettingsService.Current.AiDubVoice = value;
        SettingsService.Save(notify: false);
        _dubber?.SetVoice(value);
        if (AiDubOn) AiDubStatus = DubReadyText();
    }

    partial void OnAiDubDuckChanged(double value)
    {
        SettingsService.Current.AiDubDuck = value;
        SettingsService.Save(notify: false);
        if (_dubber != null) _dubber.DuckLevel = value;
    }

    partial void OnAiDubGainChanged(double value)
    {
        SettingsService.Current.AiDubGain = value;
        SettingsService.Save(notify: false);
        if (_dubber == null) return;
        _dubber.Gain = value;
        _dubber.OnVolume(Volume, IsMuted);
    }

    partial void OnAiDubShowTextChanged(bool value)
    {
        SettingsService.Current.AiDubShowText = value;
        SettingsService.Save(notify: false);
        if (_dubCues != null && HasMedia) Mpv.SetFlag("sub-visibility", value);
        OnTimeForPersian(_lastTimePos, false);
    }

    /// <summary>Test hook: what the dub is doing.</summary>
    public void TestDubState() =>
        Log.Info($"dub state: on={AiDubOn} voice={AiDubVoice} source={(_dubCues != null ? $"track({_dubCues.Count})" : _session != null ? "translation" : "none")} status='{AiDubStatus}' speaking={AiDubSpeaking} af='{Mpv.GetString("af")}'");
}
