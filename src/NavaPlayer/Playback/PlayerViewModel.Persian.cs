using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;
using NavaPlayer.Translation;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    private TranslationSession? _session;
    private bool _liveMode;
    private int _persianGen;
    private string? _lastSubText;

    [ObservableProperty] private bool _persianOn;
    [ObservableProperty] private string? _persianText;
    /// <summary>The previous Persian line while it is still being read (shown dimmed above the new one).</summary>
    [ObservableProperty] private string? _persianPrevText;
    [ObservableProperty] private string? _originalText;
    [ObservableProperty] private string _persianStatus = "";
    [ObservableProperty] private double _persianProgress;
    [ObservableProperty] private bool _persianError;
    [ObservableProperty] private bool _persianBusy;
    [ObservableProperty] private bool _persianAvailable;
    [ObservableProperty] private string _persianSource = "";
    [ObservableProperty] private string _persianEngine = "instant";

    public string PersianEngineName => PersianEngine switch
    {
        "gemini" => Translation.ModelCatalog.GeminiLabel,
        "google" => L.T("گوگل", "Google"),
        _ => L.T("فوری (گوگل ← Gemini)", "Instant (Google → Gemini)"),
    };

    partial void OnPersianEngineChanged(string value)
    {
        OnPropertyChanged(nameof(PersianEngineName));
        if (SettingsService.Current.TranslateEngine != value)
        {
            SettingsService.Current.TranslateEngine = value;
            SettingsService.Save();
        }
    }

    /// <summary>The status chip on the video only shows while translation is on or working.</summary>
    public bool PersianChipVisible => PersianOn || PersianBusy;

    partial void OnPersianOnChanged(bool value)
    {
        OnPropertyChanged(nameof(HasSubtitleChoice));
        OnPropertyChanged(nameof(PersianChipVisible));
    }

    partial void OnPersianBusyChanged(bool value) => OnPropertyChanged(nameof(PersianChipVisible));

    [RelayCommand]
    public void TogglePersian()
    {
        NoteTvPersianChoice(!PersianOn);
        if (PersianOn)
        {
            // the dub speaks the translation: without it there is nothing to say
            bool dubToo = AiDubOn && _dubCues == null;
            if (dubToo) StopAiDub();
            StopPersian();
            PersianStatus = L.T("ترجمهٔ زیرنویس خاموش شد", "Translated subtitles turned off");
            if (dubToo) { Osd?.Invoke("", L.T("ترجمهٔ زیرنویس و دوبلهٔ هوشمند خاموش شد", "Translated subtitles and AI voice-over turned off")); return; }
            Osd?.Invoke("", L.T("ترجمهٔ زیرنویس خاموش", "Translated subtitles off"));
        }
        else
        {
            Osd?.Invoke("", L.T("ترجمهٔ زیرنویس روشن", "Translated subtitles on"));
            _ = StartPersianAsync(userInitiated: true);
        }
    }

    [RelayCommand]
    public void SetPersianEngine(string engine)
    {
        if (engine is not ("instant" or "gemini" or "google")) return;
        PersianEngine = engine;
        if (HasMedia && (PersianOn || _session != null)) _ = StartPersianAsync(userInitiated: true);
    }

    /// <summary>The target language was changed in Settings: the subtitle text direction and voices follow it,
    /// and a translation in progress starts again in the new language.</summary>
    public void OnTargetLanguageChanged()
    {
        OnPropertyChanged(nameof(PersianFlow));
        OnPropertyChanged(nameof(SubtitleBadge));
        if (!NeuralVoice.Persian.Any(v => v.Id == AiDubVoice))
            SetAiDubVoice(NeuralVoice.Persian[0].Id);
        CancelOnlineSubtitles();
        if (!HasMedia || _current == null) return;

        bool translating = PersianOn || PersianBusy;
        bool managed = SubtitleTracks.Any(t => t.IsSelected && t.ExternalFile != null &&
            _historyEntry?.SubtitlesByLanguage?.ContainsValue(t.ExternalFile) == true);
        StopPersian();
        OnFileLoadedOnlineSubs();
        MaybeFetchOnlineSubtitles();
        var existing = SubtitleTracks.FirstOrDefault(t => t.IsPersian && !t.IsForced);
        Task restart = Task.CompletedTask;
        if (_current.OnlineSubFile is not { } file || !File.Exists(file))
        {
            if (existing != null) Mpv.SetString("sid", existing.Id.ToString(CultureInfo.InvariantCulture));
            else
            {
                if (managed) Mpv.SetString("sid", "no");
                if (translating || SettingsService.Current.TranslateEnabled)
                    restart = StartPersianAsync(userInitiated: translating);
            }
        }
        if (AiDubOn) _ = ContinueDubAsync(restart);
    }

    /// <summary>Direction of the translated subtitle text (right to left for Persian, Arabic and Urdu).</summary>
    public string SubtitleBadge => TargetLanguage.Badge;
    public System.Windows.FlowDirection PersianFlow => TargetLanguage.Flow;

    /// <summary>Restart with current settings (key/style changed in the settings page).</summary>
    public void RestartPersian()
    {
        if (HasMedia && PersianOn) _ = StartPersianAsync(userInitiated: true);
    }

    /// <summary>Today's free Gemini quota ran out: subtitles carry on in instant mode with Google, by themselves.</summary>
    private void OnGeminiQuotaExhausted()
    {
        if (TextEngine.Chain.FirstOrDefault(e => e.Ready) is { } next)
        {
            // the next engine of the chain carries on with natural Persian
            if (PersianOn) Osd?.Invoke("", L.T($"سهمیهٔ امروز Gemini تمام شد — ترجمهٔ روان با {next.Label} ادامه دارد", $"Today's Gemini quota is used up — the fluent translation continues with {next.Label}"));
            return;
        }
        if (PersianEngine == "gemini") PersianEngine = "instant"; // instant uses Gemini again once the quota is back
        if (PersianOn) Osd?.Invoke("", L.T("سهمیهٔ امروز Gemini تمام شد — زیرنویس خودکار با گوگل (حالت فوری) ادامه می‌یابد", "Today's Gemini quota is used up — automatic subtitles continue with Google (instant mode)"));
    }

    public void StopPersian()
    {
        // a stream's broken closed captions ("@V@C…") must not show up as soon as translation is off
        bool junkSource = _session is { IsLive: true, SourceLooksBroken: true };
        _persianGen++;
        StopLiveFeed();
        StopSpeechSubs();
        _session?.Dispose();
        _session = null;
        _liveMode = false;
        _lastSubText = null;
        PersianOn = false;
        PersianText = null;
        PersianPrevText = null;
        OriginalText = null;
        PersianBusy = false;
        PersianProgress = 0;
        if (HasMedia) Mpv.SetFlag("sub-visibility", true);
        if (junkSource && HasMedia) Mpv.SetString("sid", "no");
    }

    private async Task StartPersianAsync(bool userInitiated, TrackItem? sourceOverride = null)
    {
        var item = _current;
        if (item == null || !HasMedia) return;
        StopPersian();
        _persianTriedThisFile = true;
        int gen = _persianGen;
        var s = SettingsService.Current;
        PersianError = false;

        var textTracks = SubtitleTracks.Where(t => t.IsText).ToList();
        var persianTrack = SubtitleTracks.FirstOrDefault(t => t.IsPersian);
        var captions = item.Resolved?.Captions ?? new List<CaptionInfo>();
        PersianAvailable = textTracks.Count > 0 || captions.Count > 0;
        OnPropertyChanged(nameof(HasSubtitleChoice));

        if (!userInitiated && !s.TranslateEnabled && !TvPersianWanted) return;

        // The file already carries Persian subtitles: show those, no translation needed.
        if (persianTrack != null && sourceOverride == null && !userInitiated && item.OnlineSubFile == null)
        {
            Mpv.SetString("sid", persianTrack.Id.ToString(CultureInfo.InvariantCulture));
            PersianStatus = L.T("زیرنویس خودِ فایل نمایش داده می‌شود", "The file's own subtitles in your language are shown");
            return;
        }
        // a Persian subtitle found online earlier is being attached (its track is not listed yet)
        if (sourceOverride == null && !userInitiated && item.OnlineSubFile is { } online && File.Exists(online))
        {
            PersianStatus = L.T("زیرنویس از ", "Subtitles from ") + SourceOf(online) + L.T(" نمایش داده می‌شود", " are shown");
            return;
        }

        List<SubtitleCue>? cues = null;
        string? lang = null;
        bool asr = false;
        List<SubtitleCue>? youTubeFa = null; // YouTube's own Persian machine translation: free first drafts
        TrackItem? src = sourceOverride ?? PickSourceTrack(textTracks);
        Log.Info($"persian start: tracks={SubtitleTracks.Count} text={textTracks.Count} src={src?.Display ?? "-"} captions={captions.Count} user={userInitiated} engine={PersianEngine}");

        try
        {
            if (src == null && captions.Count > 0)
            {
                var manualFa = captions.FirstOrDefault(c => !c.IsAuto && IsFaLang(c.Lang));
                if (manualFa != null && !userInitiated)
                {
                    var faCues = await FetchCaptionAsync(manualFa, item);
                    if (gen != _persianGen) return;
                    if (faCues is { Count: > 0 })
                    {
                        AddCuesAsTrack(faCues, TargetLanguage.Current.Short, L.T("یوتیوب · زیرنویس", "YouTube · subtitles"), select: true);
                        PersianStatus = L.T("زیرنویس خودِ ویدیو نمایش داده می‌شود", "The video's own subtitles in your language are shown");
                        return;
                    }
                }
                // a Persian video: its own captions are Persian already — shown as they are, never "translated"
                var spoken = captions.FirstOrDefault(c => c.IsAuto && c.IsOriginal);
                if ((spoken != null && IsFaLang(spoken.Lang.Replace("-orig", ""))) || IsFaLang(item.Resolved?.OriginalLanguage))
                {
                    if (!userInitiated) { PersianStatus = L.T("گفتار این ویدیو به زبان انتخاب‌شده است", "This video is already spoken in your language"); return; }
                    var own = manualFa ?? spoken ?? captions.FirstOrDefault(c => IsFaLang(c.Lang.Replace("-orig", "")));
                    var ownCues = own != null ? await FetchCaptionAsync(own, item) : null;
                    if (gen != _persianGen) return;
                    if (ownCues is { Count: > 0 })
                    {
                        AddCuesAsTrack(ownCues, TargetLanguage.Current.Short, L.T("یوتیوب · زیرنویس", "YouTube · subtitles") + (own!.IsAuto ? L.T(" (خودکار)", " (auto)") : ""), select: true);
                        PersianStatus = L.T("گفتار ویدیو به زبان انتخاب‌شده است — زیرنویس خود یوتیوب نمایش داده می‌شود", "The video is spoken in your language — YouTube's own subtitles are shown");
                        Osd?.Invoke("", PersianStatus);
                        Log.Info($"persian: Persian video, showing its own {(own.IsAuto ? "auto" : "manual")} captions (no translation)");
                        return;
                    }
                }
                var cap = PickCaption(captions, item.Resolved?.OriginalLanguage);
                if (cap != null)
                {
                    PersianBusy = true;
                    PersianStatus = L.T("دریافت زیرنویس ویدیو…", "Downloading the video's subtitles…");
                    var ytFaCap = captions.FirstOrDefault(c => c.IsAuto && !c.IsOriginal && TargetLanguage.Matches(c.Lang));
                    var faTask = ytFaCap != null ? FetchCaptionAsync(ytFaCap, item) : null;
                    cues = await FetchCaptionAsync(cap, item);
                    // an extra the start never waits long for (YouTube may throttle the second caption download)
                    try { if (faTask != null && await Task.WhenAny(faTask, Task.Delay(4000)) == faTask) youTubeFa = await faTask; }
                    catch (Exception ex) { Log.Info("youtube persian captions: " + ex.Message); }
                    if (gen != _persianGen) return;
                    lang = cap.Lang.Replace("-orig", "");
                    asr = cap.IsAuto;
                    PersianSource = L.T("یوتیوب · ", "YouTube · ") + cap.Name + (cap.IsAuto ? L.T(" (خودکار)", " (auto)") : "");
                    if (cues is { Count: > 0 }) AddCuesAsTrack(cues, lang, PersianSource, select: false);
                }
            }
            else if (src != null)
            {
                lang = src.Lang;
                PersianSource = src.Display;
                Mpv.SetString("sid", src.Id.ToString(CultureInfo.InvariantCulture));
                if (src.IsExternal && src.ExternalFile != null && File.Exists(src.ExternalFile))
                {
                    cues = await Task.Run(() => SubtitleParser.ParseFile(src.ExternalFile, src.Lang));
                }
                else if (!src.IsExternal && item.Kind == MediaKind.File &&
                         (CanReadNatively(item.Source, src) || (src.FfIndex != null && YtDlpService.FindFfmpeg() != null)))
                {
                    PersianBusy = true;
                    PersianStatus = L.T("استخراج زیرنویس از فایل…", "Extracting subtitles from the file…");
                    // Show a live draft while the file is scanned.
                    StartLive(gen, src);
                    if (CanReadNatively(item.Source, src))
                    {
                        // Raw container timestamps; mpv's clock starts at the file's first timestamp.
                        double startTime = Mpv.GetDouble("demuxer-start-time") ?? 0;
                        cues = await ExtractNativeAsync(item.Source, src);
                        if (cues != null && Math.Abs(startTime) > 0.0005)
                            cues = cues.Select(c => c with { Start = c.Start - startTime, End = c.End - startTime }).ToList();
                    }
                    if (cues is not { Count: > 0 } && src.FfIndex != null && YtDlpService.FindFfmpeg() != null)
                        cues = await ExtractEmbeddedAsync(item.Source, src.FfIndex.Value);
                    if (gen != _persianGen) return;
                    if (cues is { Count: > 0 }) StopLiveSession();
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("persian source failed: " + ex.Message);
        }
        if (gen != _persianGen) return;
        PersianBusy = false;

        if (cues is { Count: > 0 })
        {
            PersianAvailable = true;
            var session = new TranslationSession(cues, Title, lang, PersianEngine, asr);
            AttachMemory(session);
            if (youTubeFa is { Count: > 0 })
            {
                int seeded = session.SeedFromYouTube(youTubeFa);
                Log.Info($"persian: {seeded} line(s) from YouTube's own Persian translation");
                if (seeded > 0) PersianSource += L.T(" · ترجمهٔ اولیهٔ یوتیوب", " · YouTube's first-pass translation");
            }
            _session = session;
            session.Changed += () => _ui.BeginInvoke(() => { if (_session == session) UpdatePersianStatus(); }, DispatcherPriority.Background);
            PersianOn = true;
            Mpv.SetFlag("sub-visibility", false);
            session.Start(Position);
            OnTimeForPersian(Mpv.GetDouble("time-pos") ?? Position, true);
            return;
        }

        if (src != null)
        {
            // A stream (TV channel, online film): its lines are read ahead of playback and translated as they come.
            if (!_liveMode) StartLive(gen, src);
            return;
        }

        // no subtitles at all: on request, Gemini writes them from the speech
        if (userInitiated && SpeechSource(item) is { } speech)
        {
            if (CanHearSpeech)
            {
                StartSpeechSubs(gen, item, speech);
                Osd?.Invoke("", L.T("این ویدیو زیرنویس ندارد — ", "This video has no subtitles — ") + _speechEngine + L.T(" از روی گفتار زیرنویس می‌سازد", " is making subtitles from the speech"));
                return;
            }
            PersianAvailable = false;
            PersianStatus = GeminiTranslator.IsBlocked && !string.IsNullOrWhiteSpace(s.GeminiApiKey)
                ? L.T("این ویدیو زیرنویس ندارد — ساخت زیرنویس از روی گفتار پس از برگشتن سهمیهٔ Gemini ممکن است (", "This video has no subtitles — making subtitles from speech will be possible once the Gemini quota is back (") + GeminiTranslator.QuotaNote + L.T(")؛ با کلید رایگان Groq (تنظیمات) همین حالا هم می‌شود", "); with a free Groq key (Settings) it works right now")
                : L.T("این ویدیو زیرنویس ندارد — با کلید رایگان Groq یا Gemini (تنظیمات)، نوا از روی گفتار زیرنویس می‌سازد", "This video has no subtitles — with a free Groq or Gemini key (Settings), Nava makes subtitles from the speech");
            Osd?.Invoke("", PersianStatus);
            return;
        }

        PersianAvailable = false;
        PersianStatus = item.Kind == MediaKind.File
            ? L.T("زیرنویس متنی برای ترجمه پیدا نشد — یک فایل زیرنویس اضافه کنید", "No text subtitles to translate — add a subtitle file")
            : L.T("این ویدیو زیرنویس ندارد", "This video has no subtitles");
        if (userInitiated) Osd?.Invoke("", PersianStatus);
    }

    /// <summary>Test hook: the translation units with their timing and engine.</summary>
    public void TestDumpUnits()
    {
        var units = _session?.Units;
        if (units == null) { Log.Info("units: no session"); return; }
        Log.Info($"units: {units.Count} live={_session!.IsLive} lead={_liveLead:0.0} pos={_lastTimePos:0.00}");
        foreach (var u in units.ToList())
            Log.Info($"  #{u.Index} {u.Start:0.00}-{u.End:0.00}{(u.OpenEnd ? "?" : "")} {u.Engine ?? "-"}{(u.Draft ? " draft" : "")}{(u.Stale ? " stale" : "")} shown@{u.ShownAt:0.00} | {u.Source.Replace('\n', ' ')} => {u.Fa}");
    }

    /// <summary>Persian lines translated so far, ready to be saved as SRT (null when nothing to save).</summary>
    public (string Srt, int Done, int Total)? BuildPersianSrt()
    {
        var units = _session?.Units;
        if (units == null) return null;
        var done = units.Where(u => !string.IsNullOrWhiteSpace(u.Fa)).ToList();
        if (done.Count == 0) return null;
        var cues = done.Select(u => new SubtitleCue(u.Start, Math.Max(u.End, u.Start + 0.8), u.Fa!.Trim()));
        return (SubtitleParser.ToSrt(cues), done.Count, units.Count);
    }

    /// <summary>File name for the saved translation: "movie.fa.srt" (the target language's code) next to a local video is picked up automatically next time.</summary>
    public (string? Dir, string Name) SuggestPersianSrtPath()
    {
        var item = _current;
        if (item?.Kind == MediaKind.File)
            return (Path.GetDirectoryName(item.Source), Path.GetFileNameWithoutExtension(item.Source) + "." + TargetLanguage.Current.Short + ".srt");
        var name = string.Concat((Title.Length > 0 ? Title : "subtitle").Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return (null, (name.Length > 80 ? name[..80] : name) + "." + TargetLanguage.Current.Short + ".srt");
    }

    // ------------------------------------------------------------ live lines (streams, TV channels)

    private TrackItem? _liveSrc;
    /// <summary>The source track runs ahead of playback (hidden) so each line is known before it is due.</summary>
    private bool _liveAhead;
    private double _liveLead;
    /// <summary>The viewer's own subtitle offset while mpv's delay also carries the lead.</summary>
    private double _liveUserDelay;
    private DispatcherTimer? _liveLeadTimer;
    private readonly Queue<(long At, double Buffered)> _bufferSamples = new();
    private const double MaxLead = 12;

    /// <summary>Translates a stream's subtitle track line by line, each line read seconds before it is due.</summary>
    private void StartLive(int gen, TrackItem src)
    {
        if (gen != _persianGen) return;
        var session = new TranslationSession(Title, src.Lang, PersianEngine) { CaptionStream = IsJustInTime(src) };
        AttachMemory(session);
        _session = session;
        session.Changed += () => _ui.BeginInvoke(() => { if (_session == session) UpdatePersianStatus(); }, DispatcherPriority.Background);
        _liveMode = true;
        _liveSrc = src;
        PersianOn = true;
        PersianAvailable = true;
        Mpv.SetFlag("sub-visibility", false);
        if (IsJustInTime(src))
        {
            // closed captions come out of the video decoder as each frame is decoded: nothing to read ahead,
            // and a lead would step over every line shorter than it. Gemini answers once the line is up.
            _liveLead = 0;
            session.KeepDraftAfter = 3.0;
        }
        else StartReadAhead();
        session.Start(Position);
        Log.Info($"persian live: src={src.Display} lead={_liveLead:0.0}s engine={PersianEngine}");
        _lastSubText = null;
        OnSubText(Mpv.GetString("sub-text"));
        OnTimeForPersian(Mpv.GetDouble("time-pos") ?? Position, true);
    }

    /// <summary>Closed captions (EIA-608) carried inside the video, decoded only as the picture is.</summary>
    private static bool IsJustInTime(TrackItem t) =>
        (t.Codec ?? "").StartsWith("eia_", StringComparison.OrdinalIgnoreCase);

    /// <summary>The whole track became available (extracted from the file): the live draft ends.</summary>
    private void StopLiveSession()
    {
        if (!_liveMode) return;
        StopLiveFeed();
        _session?.Dispose();
        _session = null;
        _liveMode = false;
    }

    /// <summary>
    /// The source track (hidden) runs <see cref="_liveLead"/> seconds early: each line, with its exact
    /// start and end, is known before it is spoken, so Gemini has time to translate it. The track stays
    /// selected (selecting it again would drop the lines already downloaded); only its delay moves.
    /// The lead follows how much of the stream is buffered: a line not downloaded yet can't be read early.
    /// </summary>
    private void StartReadAhead()
    {
        _liveUserDelay = SubDelay;
        _bufferSamples.Clear();
        _liveLead = Math.Clamp((Mpv.GetDouble("demuxer-cache-duration") ?? 0) - 1, 0, 3);
        _liveAhead = true;
        Mpv.SetDouble("sub-delay", _liveUserDelay - _liveLead);
        _liveLeadTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => AdjustLead(), _ui);
        _liveLeadTimer.Start();
    }

    private void StopLiveFeed()
    {
        _liveLeadTimer?.Stop();
        if (_liveAhead)
        {
            _liveAhead = false;
            _liveLead = 0;
            Mpv.SetDouble("sub-delay", _liveUserDelay);
        }
        _liveSrc = null;
    }

    /// <summary>Reads as far ahead as the buffer allows: at once less when it shrinks, slowly more when it grows
    /// (a jump forward could step over a short line).</summary>
    private void AdjustLead()
    {
        if (!_liveMode || !_liveAhead) { _liveLeadTimer?.Stop(); return; }
        if (IsPaused) return;
        long now = Environment.TickCount64;
        _bufferSamples.Enqueue((now, Mpv.GetDouble("demuxer-cache-duration") ?? 0));
        while (_bufferSamples.Count > 0 && now - _bufferSamples.Peek().At > 12000) _bufferSamples.Dequeue();
        double target = Math.Clamp(_bufferSamples.Min(s => s.Buffered) - 1.0, 0, MaxLead);
        double lead = _liveLead;
        if (target < lead - 0.2) lead = target;
        else if (target > lead + 0.5) lead += 0.5;
        if (Math.Abs(lead - _liveLead) < 0.01) return;
        _liveLead = lead;
        Mpv.SetDouble("sub-delay", _liveUserDelay - lead);
    }

    private void UpdatePersianStatus()
    {
        if (_session == null) return;
        PersianStatus = _session.StatusText;
        PersianProgress = _session.Progress;
        PersianError = _session.StatusIsError;
        PersianBusy = !_session.IsComplete && !_session.StatusIsError;
        OnTimeForPersian(_lastTimePos, false); // the exact clock: Position is refreshed only 4× a second
    }

    private void OnTimeForPersian(double t, bool jumped)
    {
        var session = _session;
        if (session == null) return;
        session.UpdatePosition(t, jumped);
        var q = t - SubDelay - SettingsService.Current.PersianDelay;
        var (fa, prev, src) = session.At(q);
        if (AiDubOn && !AiDubShowText) fa = prev = src = null; // the voice alone, without the text
        if (MainWindow.IsTestMode && (fa != PersianText || prev != PersianPrevText)) Log.Info($"fa@{q:0.00}: {fa ?? "-"} || prev: {prev ?? "-"}");
        if (fa != PersianText) PersianText = fa;
        if (prev != PersianPrevText) PersianPrevText = prev;
        var orig = SettingsService.Current.Bilingual || SettingsService.Current.LearningMode ? src : null;
        if (orig != OriginalText) OriginalText = orig;
    }

    /// <summary>A line of the (hidden, early-running) source track appeared or went away.</summary>
    private void OnSubText(string? text)
    {
        WatchCaptionField(text);
        if (!_liveMode || _session is not { IsLive: true } session) return;
        text = text?.Trim();
        if (text == _lastSubText) return;
        _lastSubText = text;
        double now = Mpv.GetDouble("time-pos") ?? Position;
        double clock = now - SubDelay + _liveLead; // where the early-running track is now
        if (string.IsNullOrEmpty(text))
        {
            session.EndLive(clock);
            return;
        }
        // sub-start/sub-end are the line's own times (no delay in them)
        double? start = Mpv.GetDouble("sub-start"), end = Mpv.GetDouble("sub-end");
        double s = start ?? clock;
        if (end is { } e && (e <= s || e - s > 30)) end = null; // not known yet
        session.AddLive(s, end, text);
        if (_liveLead < 0.3) OnTimeForPersian(now, false);
    }

    // ------------------------------------------------------------ sources

    /// <summary>A caption or track language that is the target language already (Persian by default).</summary>
    private static bool IsFaLang(string? l) => TargetLanguage.Matches(l);

    private static TrackItem? PickSourceTrack(List<TrackItem> text)
    {
        var candidates = text.Where(t => !t.IsPersian).ToList();
        if (candidates.Count == 0) return null;
        return candidates.FirstOrDefault(t => t.IsSelected && !t.IsForced)
               ?? candidates.FirstOrDefault(t => t.IsEnglish && !t.IsForced && t.IsExternal)
               ?? candidates.FirstOrDefault(t => t.IsEnglish && !t.IsForced)
               ?? candidates.FirstOrDefault(t => !t.IsForced)
               ?? candidates[0];
    }

    private static CaptionInfo? PickCaption(List<CaptionInfo> caps, string? originalLang)
    {
        bool En(CaptionInfo c) => c.Lang.StartsWith("en", StringComparison.OrdinalIgnoreCase);
        return caps.FirstOrDefault(c => !c.IsAuto && En(c))
               ?? caps.FirstOrDefault(c => !c.IsAuto && !IsFaLang(c.Lang))
               ?? caps.FirstOrDefault(c => c.IsAuto && c.IsOriginal)
               ?? caps.FirstOrDefault(c => c.IsAuto && originalLang != null && c.Lang == originalLang)
               ?? caps.FirstOrDefault(c => c.IsAuto && c.Lang is "en" or "en-orig");
    }

    private static async Task<List<SubtitleCue>?> FetchCaptionAsync(CaptionInfo cap, PlaylistItem item)
    {
        try
        {
            var text = await Net.Client.GetStringAsync(cap.Url);
            if (text.Length > 40)
            {
                var cues = SubtitleParser.Parse(text, "." + cap.Ext);
                if (cues.Count > 0) return cues;
            }
        }
        catch (Exception ex) { Log.Info("direct caption fetch failed, using yt-dlp: " + ex.Message); }

        var url = item.Resolved?.WebpageUrl is { Length: > 0 } w ? w : item.Source;
        var file = await YtDlpService.DownloadCaptionAsync(url, cap.Lang, cap.IsAuto, CancellationToken.None);
        return file != null ? SubtitleParser.ParseFile(file) : null;
    }

    /// <summary>Makes fetched captions visible in mpv's subtitle list too (for "show original").</summary>
    private void AddCuesAsTrack(List<SubtitleCue> cues, string? lang, string title, bool select)
    {
        try
        {
            var dir = Path.Combine(AppPaths.CacheDir, "captions");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".srt");
            File.WriteAllText(file, SubtitleParser.ToSrt(cues), new UTF8Encoding(false));
            Mpv.Command("sub-add", file, select ? "select" : "auto", title, lang ?? "");
        }
        catch (Exception ex) { Log.Warn("sub-add failed: " + ex.Message); }
    }

    private static bool CanReadNatively(string file, TrackItem src) =>
        (MkvSubtitleReader.IsMatroska(file) && src.SrcId != null) ||
        (Mp4SubtitleReader.IsMp4(file) && src.FfIndex != null && src.Codec == "mov_text");

    /// <summary>Embedded MKV/MP4 text subtitles, read natively (no ffmpeg needed) and cached as SRT.</summary>
    private static async Task<List<SubtitleCue>?> ExtractNativeAsync(string file, TrackItem src)
    {
        bool mkv = MkvSubtitleReader.IsMatroska(file);
        int trackNumber = mkv ? src.SrcId!.Value : src.FfIndex!.Value;
        var fi = new FileInfo(file);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{(mkv ? "mkv" : "mp4")}|{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{trackNumber}")))[..32];
        var dir = Path.Combine(AppPaths.CacheDir, "extracted");
        Directory.CreateDirectory(dir);
        var cached = Path.Combine(dir, key + ".srt");
        if (File.Exists(cached)) return await Task.Run(() => SubtitleParser.ParseFile(cached));
        try
        {
            var sw = Stopwatch.StartNew();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var cues = await Task.Run(() => mkv ? MkvSubtitleReader.ReadTrack(file, trackNumber, cts.Token) : Mp4SubtitleReader.ReadTrack(file, trackNumber), cts.Token);
            Log.Info($"{(mkv ? "mkv" : "mp4")} subtitles: track {trackNumber} → {cues?.Count ?? -1} cues in {sw.ElapsedMilliseconds} ms");
            if (cues is { Count: > 0 }) await File.WriteAllTextAsync(cached, SubtitleParser.ToSrt(cues), new UTF8Encoding(false));
            return cues;
        }
        catch (Exception ex)
        {
            Log.Warn("embedded subtitle read failed: " + ex.Message);
            return null;
        }
    }

    private static async Task<List<SubtitleCue>?> ExtractEmbeddedAsync(string file, int ffIndex)
    {
        var ffmpeg = YtDlpService.FindFfmpeg();
        if (ffmpeg == null) return null;
        var fi = new FileInfo(file);
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{fi.FullName}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|{ffIndex}")))[..32];
        var dir = Path.Combine(AppPaths.CacheDir, "extracted");
        Directory.CreateDirectory(dir);
        var outFile = Path.Combine(dir, key + ".srt");
        if (!File.Exists(outFile))
        {
            var tmp = outFile + ".tmp.srt";
            var psi = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
            };
            foreach (var a in new[] { "-nostdin", "-v", "error", "-y", "-i", file, "-map", "0:" + ffIndex, "-c:s", "srt", "-f", "srt", tmp })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi)!;
            var errTask = p.StandardError.ReadToEndAsync();
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            try { await p.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException) { try { p.Kill(true); } catch { } return null; }
            if (p.ExitCode != 0 || !File.Exists(tmp))
            {
                Log.Warn("ffmpeg subtitle extraction failed: " + await errTask);
                return null;
            }
            File.Move(tmp, outFile, true);
        }
        return await Task.Run(() => SubtitleParser.ParseFile(outFile));
    }
}
