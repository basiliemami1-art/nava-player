using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NavaPlayer.Interop;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// State and commands of the player. Owns the mpv instance; the view only binds to it.
/// Split in partial files: core (this), playlist/opening, Persian subtitles, adjustments.
/// </summary>
public sealed partial class PlayerViewModel : ObservableObject, IDisposable
{
    private readonly Dispatcher _ui;
    private readonly DispatcherTimer _saveTimer;
    private HistoryEntry? _historyEntry;
    private bool _thumbTaken;
    private int _thumbFailures;
    private double _lastTimePos;
    private long _lastPositionUi;

    public MpvPlayer Mpv { get; }

    // ------------------------------------------------------------ media state
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsPlay))] private bool _hasMedia;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowsPlay))] private bool _isPaused = true;
    /// <summary>What the play button offers: after Stop it starts the queue again, whatever mpv's pause flag says.</summary>
    public bool ShowsPlay => !HasMedia || IsPaused;
    [ObservableProperty] private bool _isBuffering;
    [ObservableProperty] private bool _isSeeking;
    [ObservableProperty] private bool _isAtEnd;
    [ObservableProperty] private double _position;
    [ObservableProperty] private double _duration;
    [ObservableProperty] private double _bufferedEnd;
    [ObservableProperty] private double _volume = 100;
    [ObservableProperty] private bool _isMuted;
    [ObservableProperty] private double _speed = 1;
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _mediaPath = "";
    [ObservableProperty] private bool _isAudioOnly;
    [ObservableProperty] private bool _isLive;
    [ObservableProperty] private string _videoBadge = "";
    [ObservableProperty] private string _techInfo = "";
    [ObservableProperty] private string _hwdecCurrent = "";
    [ObservableProperty] private double _videoWidth;
    [ObservableProperty] private double _videoHeight;

    [ObservableProperty] private double _subDelay;
    [ObservableProperty] private double _audioDelay;
    [ObservableProperty] private double? _abLoopA;
    [ObservableProperty] private double? _abLoopB;
    [ObservableProperty] private int _currentChapter = -1;
    [ObservableProperty] private string _errorText = "";

    // ------------------------------------------------------------ busy state
    [ObservableProperty] private bool _isResolving;
    [ObservableProperty] private string _resolvingText = "";

    public ObservableCollection<TrackItem> AudioTracks { get; } = new();
    public ObservableCollection<TrackItem> SubtitleTracks { get; } = new();
    public ObservableCollection<TrackItem> VideoTracks { get; } = new();
    public ObservableCollection<ChapterItem> Chapters { get; } = new();

    public string PositionText => Fa.Time(Position, Duration >= 3600);
    public string DurationText => IsLive ? L.T("زنده", "LIVE") : Fa.Time(Duration);
    public string RemainingText => "−" + Fa.Time(Math.Max(0, Duration - Position), Duration >= 3600);
    public string VolumeText => Fa.Num(Math.Round(Volume)) + L.T("٪", "%");
    public string SpeedText => Fa.Num(Speed, "0.##") + "×";
    public string VolumeGlyph => IsMuted || Volume <= 0 ? "" : Volume < 34 ? "" : Volume < 67 ? "" : "";

    /// <summary>Short on-screen message (glyph, text) — the view animates it.</summary>
    public event Action<string, string>? Osd;
    /// <summary>A new file started (the view resets per-file UI).</summary>
    public event Action? MediaStarted;
    public event Action? SeekPerformed;

    /// <summary>A click on the video itself (only reaches us where no overlay covers it: the mini player).</summary>
    public event Action? VideoClicked;

    /// <summary>Edge colours of the picture for the TV page's ambient glow (sampled only while it is shown).</summary>
    public AmbientSampler Ambient { get; }

    public PlayerViewModel(Dispatcher ui, IntPtr videoWindow)
    {
        _ui = ui;
        Mpv = new MpvPlayer(ui);
        ConfigureMpv(videoWindow);
        Mpv.Initialize();
        ObserveProperties();
        InitAudioOutput();
        Mpv.Command("keybind", "MBTN_LEFT", "script-message nava-video-click");
        Mpv.ClientMessage += args => { if (args.Length > 0 && args[0] == "nava-video-click") VideoClicked?.Invoke(); };

        Ambient = new AmbientSampler(videoWindow);
        Mpv.PropertyChanged += OnMpvProperty;
        Mpv.FileLoaded += OnFileLoaded;
        Translation.GeminiTranslator.QuotaExhausted += QueueQuotaNotice;
        Mpv.StartFile += () => { ResetClean(); ErrorText = ""; IsAtEnd = false; ResetPlaybackRecovery(); _persianTriedThisFile = false; ApplyCaptionField(); };
        Mpv.EndFile += OnEndFile;
        Mpv.PlaybackRestart += () =>
        {
            if (_loadRequestedAt > 0 && _playbackReady)
            {
                Log.Info($"loadfile to first playback restart: {Environment.TickCount64 - _loadRequestedAt} ms");
                _loadRequestedAt = 0;
            }
            InterruptSync();
            IsSeeking = false;
            SeekPerformed?.Invoke();
            // mpv does not always report an audio-params change between files, but the decoded
            // layout is settled whenever playback (re)starts.
            OnAudioLayout(Mpv.GetString("audio-params/channels"));
            if (_awaitsColour) // nor the colour, when it is the last film's: an SDR film must not stay prepared as HDR
            {
                OnSourceGamma(Mpv.GetString("video-params/gamma") ?? "");
                _awaitsColour = false;
                SchedulePictureQuality();
            }
        };
        Mpv.LogMessage += OnMpvLog;

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _saveTimer.Tick += (_, _) => SaveProgress();
        _saveTimer.Start();

        InitSmartPicture();
        InitPlaybackPerformance();
        InitPlaylistPersistence();
        InitEqualizer();
        InitPictureQuality();
        Volume = SettingsService.Current.Volume;
        IsMuted = SettingsService.Current.Muted;
        LoopPlaylist = SettingsService.Current.LoopPlaylist;
        PersianEngine = SettingsService.Current.TranslateEngine;
        AiUpscale = SettingsService.Current.AiUpscale;
        RtxHdr = SettingsService.Current.RtxHdr;
        Anime4KAuto = SettingsService.Current.Anime4KAuto;
        SmoothMotion = SettingsService.Current.SmoothMotion;
    }

    private void ConfigureMpv(IntPtr videoWindow)
    {
        _videoHwnd = videoWindow;
        var s = SettingsService.Current;
        void O(string k, string v) => Mpv.SetOption(k, v);
        // mpv presents with its own Direct3D 11 flip-model swap chain inside our child window: the
        // frames never pass through WPF, which keeps GPU load at the level of VLC / mpv.exe.
        O("vo", "gpu-next");
        O("gpu-api", "d3d11");
        if (MainWindow.IsTestMode && Environment.GetEnvironmentVariable("NAVA_TEST_ADAPTER") is { Length: > 0 } adapter)
            O("d3d11-adapter", adapter);
        O("wid", videoWindow.ToInt64().ToString(CultureInfo.InvariantCulture));
        O("force-window", "no");
        O("cursor-autohide", "no");       // the player overlay handles the cursor
        O("drag-and-drop", "no");         // drops go to our window, not straight into mpv
        // automated checks on machines without a sound card (CI runners) use mpv's null audio output
        if (MainWindow.IsTestMode && Environment.GetEnvironmentVariable("NAVA_TEST_AO") is "null") O("ao", "null");
        O("window-dragging", "no");
        O("hwdec", s.HwDec);
        // compiled shaders (Anime4K's networks take seconds to compile) are kept between runs
        O("gpu-shader-cache-dir", Path.Combine(AppPaths.CacheDir, "shaders"));
        O("keep-open", "yes");
        O("idle", "yes");
        O("input-default-bindings", "no");
        O("input-vo-keyboard", "no");
        O("osd-level", "0");
        O("ytdl", "no");
        // Built-in Lua/JS helpers (OSC, console, stats…) and mpv's own media keys are handled by Nava.
        O("load-scripts", "no");
        O("osc", "no");
        foreach (var script in new[] { "load-stats-overlay", "load-console", "load-select", "load-commands", "load-positioning", "load-auto-profiles" })
            O(script, "no");
        O("input-builtin-bindings", "no");
        O("media-controls", "no");
        O("audio-client-name", "Nava Player");
        O("audio-buffer", _soundAhead);
        O("audio-fallback-to-null", "yes"); // retain the track and clock while no Windows endpoint exists
        O("user-agent", Net.ChromeUserAgent);
        O("cache", "yes");
        O("demuxer-max-bytes", "256MiB");
        O("demuxer-max-back-bytes", "96MiB");
        O("demuxer-readahead-secs", "30");
        CleanStreamCache();
        O("demuxer-cache-dir", StreamCacheDir);
        O("network-timeout", "30");
        O("hr-seek", "yes");
        ConfigureSmartPicture(O);
        // Smooth motion (off by default): frames are timed to the display refresh and blended only
        // at the boundaries (oversample) — no invented in-between frames, no "soap-opera" look.
        O("tscale", "oversample");
        _smoothTiming = s.SmoothMotion;
        O("video-sync", s.SmoothMotion ? "display-resample" : "audio");
        O("interpolation", s.SmoothMotion ? "yes" : "no");
        O("volume-max", "150");
        O("volume", s.Volume.ToString(CultureInfo.InvariantCulture));
        O("mute", s.Muted ? "yes" : "no");
        O("alang", s.AudioLanguages);
        O("slang", s.SubtitleLanguages);
        O("sub-auto", s.AutoLoadExternalSubtitles ? "fuzzy" : "no");
        O("sub-file-paths", "sub;subs;subtitles;Sub;Subs;Subtitles;زیرنویس");
        O("sub-fonts-dir", Path.Combine(AppPaths.AppDir, "fonts"));
        O("sub-font", "Vazirmatn Medium"); // fuller strokes than Regular hold up over bright, busy pictures
        O("sub-font-size", s.SubtitleFontSize.ToString(CultureInfo.InvariantCulture));
        O("sub-border-size", "2.8");
        O("sub-shadow-offset", "1.2");
        O("sub-shadow-color", "#80000000");
        O("sub-margin-y", "40");
        O("sub-codepage", "auto");
        O("sub-filter-sdh", s.SubtitleCleanSdh ? "yes" : "no");
        O("sub-filter-sdh-harder", s.SubtitleCleanSdh ? "yes" : "no");
        O("screenshot-directory", AppPaths.ScreenshotsDir);
        O("screenshot-format", s.ScreenshotFormat);
        O("screenshot-template", "Nava-%F-%wH.%wM.%wS");
        // aid/sid too: a track picked in one file (or "off") must not carry to the next channel, where track 2 may not exist (silence)
        O("reset-on-next-file", "video-aspect-override,video-zoom,video-pan-x,video-pan-y,video-rotate,sub-delay,audio-delay,ab-loop-a,ab-loop-b,aid,vid,sid");
        O("image-display-duration", "inf");
        // scalers, debanding and the picture shaders are set per video by ApplyPictureQuality
        var proxy = Net.ProxyUrl;
        if (proxy != null && proxy.StartsWith("http", StringComparison.OrdinalIgnoreCase)) O("http-proxy", proxy);
        // Automated UI checks run silently (audio is still decoded).
        if (Environment.GetEnvironmentVariable("NAVA_TEST") == "1") O("ao", "null");

    }

    private void ObserveProperties()
    {
        (string, Format)[] props =
        {
            ("pause", Format.Flag), ("time-pos", Format.Double), ("duration", Format.Double),
            ("volume", Format.Double), ("mute", Format.Flag), ("speed", Format.Double),
            ("media-title", Format.String), ("path", Format.String), ("track-list", Format.String),
            ("chapter-list", Format.String), ("chapter", Format.Int64), ("eof-reached", Format.Flag),
            ("paused-for-cache", Format.Flag), ("seeking", Format.Flag), ("demuxer-cache-time", Format.Double),
            ("idle-active", Format.Flag), ("sub-text", Format.String), ("sub-delay", Format.Double),
            ("audio-delay", Format.Double), ("hwdec-current", Format.String), ("video-params", Format.String),
            ("ab-loop-a", Format.Double), ("ab-loop-b", Format.Double), ("demuxer-via-network", Format.Flag),
            ("sid", Format.String), ("aid", Format.String), ("vid", Format.String),
            ("osd-dimensions", Format.String), ("audio-params/channels", Format.String), ("audio-params/samplerate", Format.Int64),
            ("display-fps", Format.Double), ("container-fps", Format.Double), ("audio-device-list", Format.String),
            ("video-target-params/gamma", Format.String),
            ("current-ao", Format.String), ("vo-configured", Format.Flag),
        };
        foreach (var (n, f) in props) Mpv.Observe(n, f);
    }

    // ------------------------------------------------------------ mpv events

    private int _mpvLogCount;
    private DateTime _mpvLogWindow;

    /// <summary>mpv warnings/errors go to our log (rate-limited: a broken stream can warn per packet).</summary>
    private void OnMpvLog(string prefix, string level, string text)
    {
        // FFmpeg's log is shared by every mpv in the process: the dub voice's clips say this about each MP3
        if (text.Contains("Estimating duration from bitrate", StringComparison.Ordinal)) return;
        // a TV channel's closed captions say this a few times a second: noise, not news
        if (text.Contains("cc_dec: Data ignored", StringComparison.Ordinal) || (prefix == "ffmpeg" && text.Contains("Data ignored due to columns exceeding", StringComparison.Ordinal))) return;
        WatchCodecLog(text);
        WatchForVideoLoss(prefix, text);
        WatchTrueHdrLog(text);
        if (!_driverRefusedVsr && _vsrFactor > 0 &&
            (text.StartsWith("Failed to enable NVIDIA RTX Super Resolution", StringComparison.Ordinal) ||
             text.StartsWith("Failed to enable Intel Video Super Resolution", StringComparison.Ordinal) ||
             text.StartsWith("Failed to enable AMD", StringComparison.Ordinal) ||
             text.StartsWith("Failed to create video processor", StringComparison.Ordinal)))
        {
            _driverRefusedVsr = true;
            ScheduleVsr();
        }
        WatchNetworkLog(prefix, text);
        WatchAudioLog(prefix, text);
        var now = DateTime.UtcNow;
        if (now - _mpvLogWindow > TimeSpan.FromSeconds(10)) { _mpvLogWindow = now; _mpvLogCount = 0; }
        if (++_mpvLogCount > 20) return;
        Log.Info($"mpv[{prefix}] {level}: {text.TrimEnd()}");
    }

    private void OnMpvProperty(string name, object? v)
    {
        switch (name)
        {
            case "pause":
                InterruptSync();
                IsPaused = v as bool? ?? true;
                if (!IsPaused) _pausedFrameReady = false;
                else if (HasMedia && _waitForPause) ApplyVsr();
                if (HasMedia) ApplyAnime4K();
                _dubber?.OnPause(IsPaused || IsBuffering);
                UpdateTimeShift();
                UpdateKeepAwake();
                UpdateUpNext();
                break;
            case "time-pos":
                if (v is double t)
                {
                    bool jumped = Math.Abs(t - _lastTimePos) > 2.5;
                    _lastTimePos = t;
                    // The UI (seek bar, clock) is refreshed at most 4× per second: mpv reports every
                    // frame, and each UI change costs a redraw of the player overlay.
                    long now = Environment.TickCount64;
                    if (jumped || IsPaused || now - _lastPositionUi >= 250)
                    {
                        _lastPositionUi = now;
                        Position = t;
                        UpdateUpNext();
                        if (IsChannelMode) UpdateTimeShift();
                    }
                    OnTimeForPersian(t, jumped);
                    UpdateLyricsForTime(t);
                    if (AiDubOn) _dubber?.OnTime(DubClock(t));
                    CheckSkipSegments(t);
                    CheckSkipIntro(t);
                    CheckDubTail(t);
                    CheckDubGaps(t);
                }
                break;
            case "duration":
                Duration = v as double? ?? 0;
                if (_current != null && Duration > 0) _current.Duration = Duration;
                OnPropertyChanged(nameof(CanBookmark));
                break;
            case "volume":
                if (v is double vol) Volume = vol;
                break;
            case "mute":
                IsMuted = v as bool? ?? false;
                UpdatePassthrough();
                break;
            case "speed":
                InterruptSync();
                if (v is double sp) { Speed = sp; _dubber?.OnSpeed(sp); UpdatePassthrough(); }
                break;
            case "media-title":
                if (v is string title && title.Length > 0 && !Library.MediaNameParser.IsAdTitle(title)
                    && (_current == null || _current.Kind == MediaKind.File || string.IsNullOrEmpty(Title)))
                    Title = title;
                break;
            case "path":
                MediaPath = v as string ?? "";
                break;
            case "track-list":
                ParseTracks(v as string);
                OnTracksForLiveCaptions();
                RefreshCanHear();
                UpdatePassthrough();
                break;
            case "chapter-list":
                ParseChapters(v as string);
                if (HasMedia) BuildSkipSpans();
                break;
            case "chapter":
                CurrentChapter = v is long c ? (int)c : -1;
                break;
            case "eof-reached":
                if (v is true) OnEof();
                else IsAtEnd = false;
                break;
            case "paused-for-cache":
                InterruptSync();
                IsBuffering = v as bool? ?? false;
                _dubber?.OnPause(IsPaused || IsBuffering); // the picture waits for the network: so does the voice
                break;
            case "seeking":
                InterruptSync();
                IsSeeking = v as bool? ?? false;
                break;
            case "demuxer-cache-time":
                BufferedEnd = v as double? ?? 0;
                UpdateTimeShift();
                break;
            case "idle-active":
                if (v is true && !IsResolving)
                {
                    HasMedia = false;
                    Position = Duration = 0; // a last time event can arrive after Stop has cleared the clock
                    UpdateKeepAwake();
                }
                break;
            case "sub-text":
                OnSubText(v as string);
                break;
            case "sub-delay":
                // while a stream's lines are read ahead, mpv's delay carries the lead: the viewer's own offset is kept apart
                SubDelay = _liveAhead ? _liveUserDelay : v as double? ?? 0;
                break;
            case "audio-delay":
                InterruptSync();
                AudioDelay = v as double? ?? 0;
                if (_current?.ActiveDub != null) _current.DubDelay = AudioDelay; // the offset that syncs the dub
                break;
            case "hwdec-current":
                HwdecCurrent = v as string ?? "";
                UpdateTechInfo();
                ScheduleVsr();
                break;
            case "video-params":
                ParseVideoParams(v as string);
                if (HasMedia) UpdateSourceColorInfo();
                if (IsChannelMode) UpdateBannerTracks();
                ApplyAnime4K();
                ScheduleVsr();
                break;
            case "osd-dimensions":
                ScheduleVsr();
                break;
            case "vo-configured":
                OnVideoOutputChanged(v is true);
                break;
            case "current-ao":
                OnAudioOutputChanged(v as string);
                break;
            case "audio-params/samplerate":
                OnAudioLayout(Mpv.GetString("audio-params/channels"));
                break;
            case "audio-params/channels":
                OnAudioLayout(v as string);
                break;
            case "display-fps":
            case "container-fps":
                UpdateSmoothMotionState();
                break;

            case "ab-loop-a":
                AbLoopA = v as double?;
                OnPropertyChanged(nameof(HasAbRange));
                break;
            case "ab-loop-b":
                AbLoopB = v as double?;
                OnPropertyChanged(nameof(HasAbRange));
                break;
            case "audio-device-list":
                OnAudioDevicesChanged(v as string);
                break;
            case "vid":
                IsAudioOnly = HasMedia && (v as string is null or "no" or "" || _current is { Kind: MediaKind.File } audioItem && IsAudioFile(audioItem.Source));
                OnPropertyChanged(nameof(ShowMusicLyricsPanel));
                break;
            case "video-target-params/gamma":
                OnTargetGamma(v as string);
                break;
        }
    }

    partial void OnPositionChanged(double value)
    {
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(RemainingText));
    }

    partial void OnDurationChanged(double value)
    {
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(PositionText));
        OnPropertyChanged(nameof(RemainingText));
    }

    partial void OnIsLiveChanged(bool value)
    {
        OnPropertyChanged(nameof(DurationText));
        OnPropertyChanged(nameof(CanBookmark));
        OnPropertyChanged(nameof(CanRecordLive));
    }

    partial void OnVolumeChanged(double value)
    {
        OnPropertyChanged(nameof(VolumeText));
        OnPropertyChanged(nameof(VolumeGlyph));
        _dubber?.OnVolume(value, IsMuted);
        if (Math.Abs(SettingsService.Current.Volume - value) > 0.5)
        {
            SettingsService.Current.Volume = Math.Round(value);
            SettingsService.Save(notify: false);
        }
    }

    partial void OnIsMutedChanged(bool value)
    {
        OnPropertyChanged(nameof(VolumeGlyph));
        _dubber?.OnVolume(Volume, value);
        if (SettingsService.Current.Muted != value) { SettingsService.Current.Muted = value; SettingsService.Save(notify: false); }
    }

    partial void OnSpeedChanged(double value) => OnPropertyChanged(nameof(SpeedText));

    private void QueueQuotaNotice(string model) => _ui.BeginInvoke(() => { if (!_healthClosed) OnGeminiQuotaExhausted(model); });

    private void OnFileLoaded()
    {
        _playbackReady = true;
        HasMedia = true;
        IsResolving = false;
        ErrorText = "";
        _thumbTaken = false;
        _thumbFailures = 0;
        _lastTimePos = 0;
        if (_current != null && _current.Kind == MediaKind.File)
        {
            // The title tag, unless the uploader used it for an ad ("Doostiha.NET"): then the file name.
            var tag = Mpv.GetString("media-title");
            Title = string.IsNullOrWhiteSpace(tag) || Library.MediaNameParser.IsAdTitle(tag) ? _current.Title : tag;
        }
        if (_current != null) _current.Title = Title;
        Duration = Mpv.GetDouble("duration") ?? 0;
        IsLive = _current?.Resolved?.IsLive == true || _current?.Channel != null || (Duration <= 0 && Mpv.GetFlag("demuxer-via-network") == true);
        var vid = Mpv.GetString("vid");
        IsAudioOnly = vid is null or "no" || _current is { Kind: MediaKind.File } musicItem && IsAudioFile(musicItem.Source);
        UpdateMusicPresentation();
        LoadBookmarksForCurrent();
        OnPropertyChanged(nameof(CanRecordLive));
        OnPropertyChanged(nameof(CanBookmark));
        // The coalesced track-list change may arrive after this event; read it now so
        // subtitle detection (and Persian translation) sees every track.
        ParseTracks(Mpv.GetString("track-list"));
        if (Chapters.Count == 0) ParseChapters(Mpv.GetString("chapter-list"));
        UpdateSmoothMotionState();
        UpdateTechInfo();
        OnFileLoadedNetwork();
        ResumeRecording();
        OnFileLoadedAudio();
        UpdatePassthrough(recheck: true);
        ResetUpNext();
        DiscoverNextEpisodeSoon();
        UpdateStreamChoices();

        if (_current?.Channel != null) OnChannelLoaded(_current);
        else if (_current != null)
        {
            var kind = _current.Kind switch { MediaKind.YouTube => "youtube", MediaKind.Url => "url", _ => "file" };
            CheckResumePoint();
            _historyEntry = HistoryService.Touch(_current.Source, Title, kind, Duration);
            if (Duration > 0) _historyEntry.Duration = Duration;
            if (_current.Thumbnail != null && _historyEntry.Thumbnail == null) _historyEntry.Thumbnail = _current.Thumbnail;
        }
        OnFileLoadedDub();
        ResetSmartPicture();
        SeedPictureQualityFromTrack();
        SeedRenderLevel();
        ResetRestore();
        CloseCompare();
        OnPropertyChanged(nameof(FilmRestoreChoice));
        _vsrUndecided = true;
        ApplyAnime4K();
        ApplyVsr();
        ScheduleVsr(); // settles _vsrUndecided even when nothing about the video changes from the last file
        ApplyPictureQuality();
        StartClean();
        ResetAssistantFor(_current);
        if (_current?.AttachedSubtitles.Where(File.Exists).ToArray() is { Length: > 0 } supplied)
        {
            foreach (var path in supplied.Reverse()) SelectExternalSubtitle(path);
        }
        else
        {
            OnFileLoadedOnlineSubs();
            MaybeFetchOnlineSubtitles();
        }
        if (_current?.Channel == null) StartRecognition();
        MediaStarted?.Invoke();
        LoadSkipSegments();
        BuildSkipSpans();
        UpdateKeepAwake();
        bool persianWanted = RestoreCarryOver();
        RestoreChannelSubDelay();
        var persian = StartPersianAsync(userInitiated: persianWanted);
        if (AiDubOn) _ = ContinueDubAsync(persian);
    }

    private void OnEndFile(EndFileReason reason, int error)
    {
        ResetPlaybackRecovery();
        _cadenceJob?.Cancel();
        if (reason == EndFileReason.Error)
        {
            NoteTvDrop(openFailed: true);
            if (RetryNativeTv() || TryTvBackup() || TryResumeStation() || TryRetryOpen()) return;
            // a reconnect after a dropped connection that failed too (network still down): keep trying
            if (_announceReconnected && _current != null && !Recent(_lastHttpAt, 20) && ScheduleReconnect(_current, "reconnect failed")) return;
            _announceReconnected = false;
            IsReconnecting = false;
            StopLiveRecording();
            var msg = ErrorString(error);
            ErrorText = NetworkErrorText() ?? msg switch
            {
                "loading failed" => L.T("باز کردن این رسانه ممکن نشد (فایل خراب است یا لینک در دسترس نیست).", "This media couldn't be opened (the file is damaged or the link isn't reachable)."),
                "unrecognized file format" => L.T("قالب این فایل شناخته نشد.", "This file's format wasn't recognized."),
                "no audio or video data played" => L.T("هیچ صدا یا تصویری در این فایل پیدا نشد.", "No audio or video was found in this file."),
                _ => L.T("خطا در پخش: ", "Playback error: ") + msg,
            };
            Osd?.Invoke("", ErrorText);
            IsResolving = false;
            Log.Warn($"playback error for {_current?.Source}: {msg}");
            if (_current?.Channel is { } dead)
            {
                // a dead channel: say so and stay (jumping on to the next channel would be confusing)
                IptvService.MarkFailed(dead.Url);
                ErrorText = L.T("این شبکه الان پخش نمی‌شود", "This channel isn't playing right now") + (dead.GeoBlocked ? L.T(" (فقط از داخل کشور خودش دیده می‌شود)", " (it can only be watched from inside its own country)") : L.T(" (لینک از کار افتاده یا فیلترشکن لازم است)", " (the link is dead or a VPN is needed)")) + L.T(" — با N یا P شبکهٔ دیگری را ببینید.", " — press N or P to watch another channel.");
                Osd?.Invoke("", ErrorText);
            }
            else if (_current is { } failed && _resolveCts is { } session && SettingsService.Current.AutoPlayNext && !_upNextCancelled)
                _ui.BeginInvoke(() =>
                {
                    if (_resolveCts == session && !session.IsCancellationRequested && _current == failed &&
                        SettingsService.Current.AutoPlayNext && !_upNextCancelled && Playlist.IndexOf(failed) is >= 0 &&
                        Playlist.Count > 1 && failed != Playlist[^1]) Next();
                }, DispatcherPriority.Background);
        }
    }

    private void OnEof()
    {
        NoteTvDrop(openFailed: false);
        if (RetryNativeTv() || TryReconnectAtEof()) return;
        StopLiveRecording();
        IsAtEnd = true;
        SaveProgress(finished: true);
        if (SleepAtEndOfItem()) return;
        if (!SettingsService.Current.AutoPlayNext || _upNextCancelled) return;
        if (_current != null)
        {
            int i = Playlist.IndexOf(_current);
            if (i >= 0 && i < Playlist.Count - 1) { Next(); return; }
            if (LoopPlaylist && Playlist.Count > 1) { PlayItem(Playlist[0]); return; }
        }
    }

    // ------------------------------------------------------------ parsing

    private void ParseTracks(string? json)
    {
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        VideoTracks.Clear();
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var t in doc.RootElement.EnumerateArray())
            {
                var item = new TrackItem
                {
                    Id = GetLong(t, "id") ?? 0,
                    Type = GetStr(t, "type") ?? "",
                    Title = GetStr(t, "title"),
                    Lang = GetStr(t, "lang"),
                    Codec = GetStr(t, "codec"),
                    Profile = GetStr(t, "codec-profile"),
                    IsExternal = GetBool(t, "external"),
                    ExternalFile = GetStr(t, "external-filename"),
                    FfIndex = (int?)GetLong(t, "ff-index"),
                    SrcId = (int?)GetLong(t, "src-id"),
                    IsDefault = GetBool(t, "default"),
                    IsForced = GetBool(t, "forced"),
                    IsSelected = GetBool(t, "selected"),
                    Width = (int?)GetLong(t, "demux-w"),
                    Height = (int?)GetLong(t, "demux-h"),
                    HlsRate = GetLong(t, "hls-bitrate") ?? 0,
                    Programs = t.TryGetProperty("program-ids", out var groups) && groups.ValueKind == JsonValueKind.Array
                        ? groups.EnumerateArray().Select(g => g.GetInt32()).ToArray()
                        : GetLong(t, "program-id") is long program ? [(int)program] : [],
                    Channels = (int?)GetLong(t, "demux-channel-count"),
                };
                if (GetBool(t, "albumart")) continue;
                switch (item.Type)
                {
                    case "audio": AudioTracks.Add(item); break;
                    case "sub": SubtitleTracks.Add(item); break;
                    case "video": VideoTracks.Add(item); break;
                }
            }
        }
        catch (Exception ex) { Log.Warn("track-list parse failed: " + ex.Message); }
        ReadTvVariants();
        NoteSelectedVideoTrack();
        NoteSelectedAudioTrack();
        if (_speechCts != null && SpeechAudioTrack() != _speechTrack && HasMedia)
            _ = StartPersianAsync(userInitiated: true);
        OnPropertyChanged(nameof(HasSubtitleChoice));
        OnPropertyChanged(nameof(HasAudioChoice));
        TracksChanged?.Invoke();
        if (IsChannelMode) UpdateBannerTracks();
    }

    public event Action? TracksChanged;
    public bool HasSubtitleChoice => SubtitleTracks.Count > 0 || PersianAvailable;
    public bool HasAudioChoice => AudioTracks.Count > 1;

    private void ParseChapters(string? json)
    {
        Chapters.Clear();
        _aiChapters = false;
        if (string.IsNullOrEmpty(json) || json == "[]")
        {
            // Streams resolved by yt-dlp (YouTube…) carry their chapters in the page metadata.
            if (_current?.Resolved?.Chapters is { Count: > 0 } rc)
                for (int i = 0; i < rc.Count; i++)
                    Chapters.Add(new ChapterItem { Index = i, Time = rc[i].Start, Title = rc[i].Title.Length > 0 ? rc[i].Title : L.T("فصل ", "Chapter ") + Fa.Digits((i + 1).ToString()) });
            return;
        }
        try
        {
            using var doc = JsonDocument.Parse(json);
            int i = 0;
            foreach (var c in doc.RootElement.EnumerateArray())
            {
                Chapters.Add(new ChapterItem
                {
                    Index = i,
                    Time = c.TryGetProperty("time", out var tm) ? tm.GetDouble() : 0,
                    Title = GetStr(c, "title") ?? L.T("فصل ", "Chapter ") + Fa.Digits((i + 1).ToString()),
                });
                i++;
            }
        }
        catch (Exception ex) { Log.Warn("chapter-list parse failed: " + ex.Message); }
    }

    private void ParseVideoParams(string? json)
    {
        if (string.IsNullOrEmpty(json)) { VideoBadge = ""; return; }
        try
        {
            using var doc = JsonDocument.Parse(json);
            var r = doc.RootElement;
            VideoWidth = r.TryGetProperty("dw", out var dw) ? dw.GetDouble() : r.TryGetProperty("w", out var w) ? w.GetDouble() : 0;
            VideoHeight = r.TryGetProperty("dh", out var dh) ? dh.GetDouble() : r.TryGetProperty("h", out var h) ? h.GetDouble() : 0;
            var gamma = GetStr(r, "gamma") ?? "";
            bool hdr = gamma is "pq" or "hlg";
            double hgt = Math.Min(VideoWidth, VideoHeight) > 0 ? VideoHeight : 0;
            string res = VideoWidth >= 7000 ? "8K" : VideoWidth >= 3400 || hgt >= 2000 ? "4K" : hgt >= 1400 ? "1440p" : hgt >= 1000 ? "1080p" : hgt >= 700 ? "720p" : hgt > 0 ? Fa.Digits(((int)hgt).ToString()) + "p" : "";
            VideoBadge = (res + (hdr ? " · HDR" : "")).Trim(' ', '·');
            OnVideoParamsForRecovery(VideoWidth);
            OnSourceGamma(gamma);
            SchedulePictureQuality();
        }
        catch { VideoBadge = ""; }
        UpdateTechInfo();
    }

    private void UpdateTechInfo()
    {
        if (!HasMedia) { TechInfo = ""; return; }
        var parts = new List<string>();
        if (!IsAudioOnly && VideoCodecName is { Length: > 0 } vc) parts.Add(vc);
        // the cover of a song is a picture too, but its size and "frame rate" say nothing about the song
        if (IsAudioOnly) VideoBadge = "";
        else if (VideoWidth > 0) parts.Add($"{VideoWidth:0}×{VideoHeight:0}");
        var fps = IsAudioOnly ? null : Mpv.GetDouble("container-fps");
        if (fps is > 0) parts.Add(fps.Value.ToString("0.##", CultureInfo.InvariantCulture) + " fps");
        if (AudioCodecName is { Length: > 0 } ac) parts.Add(ac);
        if (!string.IsNullOrEmpty(HwdecCurrent) && HwdecCurrent != "no") parts.Add("GPU: " + HwdecCurrent);
        if (VsrActive) parts.Add(string.Create(CultureInfo.InvariantCulture, $"AI ×{_vsrFactor:0.##}"));
        if (_trueHdrActive) parts.Add("RTX HDR");
        if (_anime4KApplied != null) parts.Add("Anime4K " + _anime4KApplied);
        if (SmoothMotionActive) parts.Add(string.Create(CultureInfo.InvariantCulture, $"Smooth {_displayFps:0}Hz"));
        parts.AddRange(SmartPictureTags());
        parts.AddRange(RestoreTags());
        parts.AddRange(LiveUpscaleTags());
        parts.AddRange(PictureTags());
        parts.AddRange(CleanTags());
        TechInfo = string.Join("  ·  ", parts);
    }

    /// <summary>"HEVC 10-bit", "H.264", "AV1"… (mpv's codec descriptions can be "(null)" in lean builds).</summary>
    public string VideoCodecName
    {
        get
        {
            var f = Mpv.GetString("video-format");
            if (string.IsNullOrEmpty(f)) return "";
            var name = FriendlyCodec(f);
            // hw-pixelformat is the decoder's surface (p010 for 10-bit); pixelformat is what reaches us.
            int depth = Math.Max(BitDepth(Mpv.GetString("video-params/hw-pixelformat")), BitDepth(Mpv.GetString("video-params/pixelformat")));
            if (depth > 8) name += " " + depth + "-bit";
            return name;
        }
    }

    /// <summary>yuv420p10 / p010 → 10, nv12 / yuv420p → 8.</summary>
    internal static int BitDepth(string? pix)
    {
        pix = (pix ?? "").ToLowerInvariant();
        if (pix.Length == 0) return 0;
        if (pix.StartsWith("p010") || pix.StartsWith("y210") || pix.StartsWith("y410")) return 10;
        if (pix.StartsWith("p012") || pix.StartsWith("y212") || pix.StartsWith("y412")) return 12;
        if (pix.StartsWith("p016")) return 16;
        var m = System.Text.RegularExpressions.Regex.Match(pix, @"p(9|10|12|14|16)(le|be)?$");
        return m.Success ? int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : 8;
    }

    public string AudioCodecName => FriendlyCodec(Mpv.GetString("audio-codec-name") ?? "");

    public static string FriendlyCodec(string c) => c.ToLowerInvariant() switch
    {
        "" => "",
        "h264" => "H.264", "hevc" or "h265" => "HEVC", "vvc" or "h266" => "H.266 (VVC)", "av1" => "AV1", "vp9" => "VP9", "vp8" => "VP8",
        "mpeg2video" => "MPEG-2", "mpeg4" => "MPEG-4", "msmpeg4v3" => "DivX 3", "vc1" => "VC-1", "wmv3" => "WMV 9",
        "prores" => "ProRes", "theora" => "Theora", "mjpeg" => "MJPEG", "rv40" => "RealVideo 4",
        "aac" => "AAC", "ac3" => "Dolby Digital (AC3)", "eac3" => "Dolby Digital+ (E-AC3)", "truehd" => "Dolby TrueHD",
        "dts" => "DTS", "mp3" or "mp3float" => "MP3", "opus" => "Opus", "vorbis" => "Vorbis", "flac" => "FLAC",
        "alac" => "ALAC", "wmav2" => "WMA", "pcm_s16le" or "pcm_s24le" or "pcm_f32le" => "PCM", "mp2" => "MP2",
        var x => x.ToUpperInvariant(),
    };

    private static string? GetStr(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static long? GetLong(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : null;
    private static bool GetBool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;

    // ------------------------------------------------------------ transport commands

    [RelayCommand]
    public void PlayPause()
    {
        if (!HasMedia)
        {
            if (_current != null) PlayItem(_current);
            else if (Playlist.Count > 0) PlayItem(Playlist[0]);
            return;
        }
        if (IsAtEnd)
        {
            Mpv.Command("seek", "0", "absolute");
            Mpv.SetFlag("pause", false);
            return;
        }
        Mpv.Command("cycle", "pause");
    }

    [RelayCommand]
    public void Stop()
    {
        StopLiveRecording();
        Mpv.BeginSelection();
        _folderOpenCts?.Cancel();
        _queuedSeek = null; _seekDispatch?.Stop();
        _resolveCts?.Cancel(); // a link still being prepared must not start playing after Stop
        IsResolving = false;
        CancelReconnect();
        SaveProgress();
        CaptureThumbnail();
        CancelOnlineSubtitles();
        StopPersian();
        _dubber?.Reset();
        CommitWatch();
        ResetPlaybackRecovery();
        Mpv.Command("stop");
        HasMedia = false;
        Position = 0;
        Duration = 0;
        ErrorText = "";
        UpNextVisible = false;
        Bookmarks.Clear();
        ClearLyrics();
        if (_current != null) _current.IsCurrent = false;
        UpdateKeepAwake();
    }

    public void Seek(double seconds, bool exact = true)
    {
        if (!HasMedia) return;
        seconds = Math.Clamp(seconds, 0, Duration > 0 ? Duration : double.MaxValue);
        QueueSeek(seconds, exact);
        Position = seconds;
    }

    [RelayCommand]
    public void SeekRelative(double seconds)
    {
        if (!HasMedia) return;
        NoteRelativeJump(seconds);
        Mpv.CommandAsync("seek", seconds.ToString("0.###", CultureInfo.InvariantCulture), "relative+exact");
        Osd?.Invoke(seconds < 0 ? "" : "", (seconds > 0 ? "+" : "−") + Fa.Num(Math.Abs(seconds)) + L.T(" ثانیه", " s"));
    }

    [RelayCommand]
    public void SetVolume(double value)
    {
        value = Math.Clamp(value, 0, 150);
        Mpv.SetDouble("volume", value);
        if (IsMuted && value > 0) Mpv.SetFlag("mute", false);
        Volume = value;
    }

    [RelayCommand]
    public void ChangeVolume(double delta)
    {
        SetVolume(Math.Round(Volume + delta));
        // a bitstream (Dolby/DTS handed to the TV or soundbar as it is) cannot be made louder or quieter here
        Osd?.Invoke(VolumeGlyph, _spdifActive ? L.T("صدای مستقیم Dolby/DTS: بلندی را با کنترل تلویزیون یا ساندبار تنظیم کنید", "Dolby/DTS passthrough: set the volume with the TV or soundbar remote") : L.T("صدا ", "Volume ") + VolumeText);
    }

    [RelayCommand]
    public void ToggleMute()
    {
        Mpv.Command("cycle", "mute");
        Osd?.Invoke(!IsMuted ? "" : VolumeGlyph, !IsMuted ? L.T("بی‌صدا", "Muted") : L.T("صدا ", "Volume ") + VolumeText);
    }

    [RelayCommand]
    public void SetSpeed(double value)
    {
        value = Math.Clamp(Math.Round(value, 2), 0.1, 8);
        Mpv.SetDouble("speed", value);
        Speed = value;
        Osd?.Invoke("", L.T("سرعت ", "Speed ") + SpeedText);
    }

    [RelayCommand]
    public void ChangeSpeed(double factor) => SetSpeed(factor > 0 ? SpeedStep(Speed, factor > 1) : 1);

    private static double SpeedStep(double s, bool up)
    {
        double[] steps = { 0.25, 0.5, 0.75, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4 };
        if (up) return steps.FirstOrDefault(x => x > s + 0.001, 4);
        return steps.LastOrDefault(x => x < s - 0.001, 0.25);
    }

    [RelayCommand]
    public void FrameStep(bool back)
    {
        if (!HasMedia) return;
        Mpv.Command(back ? "frame-back-step" : "frame-step");
    }

    [RelayCommand]
    public void Screenshot()
    {
        if (!HasMedia || IsAudioOnly) return;
        Mpv.CommandAsync("screenshot", "video");
        Osd?.Invoke("", L.T("عکس در پوشهٔ Pictures\\Nava Player ذخیره شد", "Screenshot saved to Pictures\\Nava Player"));
    }

    [RelayCommand]
    public void ToggleAbLoop()
    {
        if (!HasMedia) return;
        Mpv.Command("ab-loop");
        var a = Mpv.GetDouble("ab-loop-a");
        var b = Mpv.GetDouble("ab-loop-b");
        Osd?.Invoke("", a == null ? L.T("تکرار A-B خاموش شد", "A-B repeat off") : b == null ? L.T("نقطهٔ A: ", "Point A: ") + Fa.Time(a.Value) : L.T("تکرار از ", "Repeating from ") + Fa.Time(a.Value) + L.T(" تا ", " to ") + Fa.Time(b.Value));
    }

    public void SeekChapter(ChapterItem c) => Seek(c.Time);

    public void SetAudioTrack(TrackItem? t)
    {
        if (!Mpv.SetString("aid", t == null ? "no" : t.Id.ToString(CultureInfo.InvariantCulture))) return;
        CancelAudioRepair();
        _audioOffByChoice = t == null;
        _audioTrackId = t?.Id ?? 0;
        OnAudioTrackChosen(t);
        RememberChannelTrack("a", t);
        Osd?.Invoke("", t == null ? L.T("صدا خاموش", "Audio off") : L.T("صدا: ", "Audio: ") + t.Display);
    }

    public void SetSubtitleTrack(TrackItem? t)
    {
        if (t == null && _liveMode) StopPersian(); // subtitles off: nothing left to translate
        Mpv.SetString("sid", t == null ? "no" : t.Id.ToString(CultureInfo.InvariantCulture));
        RememberChannelTrack("s", t);
        if (t != null && PersianOn && !t.IsPersian && t.IsText)
        {
            // Translating: the chosen track becomes the translation source.
            _ = StartPersianAsync(userInitiated: true, sourceOverride: t);
            return;
        }
        if (t != null && PersianOn && t.IsPersian) StopPersian();
        if (!PersianOn) Mpv.SetFlag("sub-visibility", true);
        Osd?.Invoke("", t == null ? L.T("زیرنویس خاموش", "Subtitles off") : L.T("زیرنویس: ", "Subtitles: ") + t.Display);
    }

    /// <summary>The viewer's subtitle offset (mpv's own delay also carries the read-ahead of a translated stream).</summary>
    public void SetSubDelay(double seconds)
    {
        RememberChannelSubDelay(seconds);
        if (_liveAhead)
        {
            _liveUserDelay = seconds;
            SubDelay = seconds;
            Mpv.SetDouble("sub-delay", seconds - _liveLead);
        }
        else Mpv.SetDouble("sub-delay", seconds);
    }

    public void AddSubtitleFile(string path)
    {
        if (!HasMedia) return;
        path = Path.GetFullPath(path);
        if (_current != null)
        {
            _current.AttachedSubtitles.RemoveAll(file => file.Equals(path, StringComparison.OrdinalIgnoreCase));
            _current.AttachedSubtitles.Insert(0, path);
        }
        SelectExternalSubtitle(path);
        Osd?.Invoke("", L.T("زیرنویس اضافه شد: ", "Subtitles added: ") + Fa.Ltr(Path.GetFileName(path)));
    }

    private void SelectExternalSubtitle(string path)
    {
        if (SubtitleTracks.FirstOrDefault(t => t.IsExternal &&
            string.Equals(t.ExternalFile, path, StringComparison.OrdinalIgnoreCase)) is { } track)
            Mpv.SetString("sid", track.Id.ToString(CultureInfo.InvariantCulture));
        else Mpv.Command("sub-add", path, "select");
        Mpv.SetFlag("sub-visibility", true);
    }

    [RelayCommand]
    private void RetryCurrent()
    {
        if (_current is { } item) PlayItem(item);
    }

    public void AdjustSubDelay(double delta)
    {
        double d = Math.Round(SubDelay + delta, 3);
        SetSubDelay(d);
        Osd?.Invoke("", L.T("تأخیر زیرنویس ", "Subtitle delay ") + Fa.Num(d * 1000) + L.T(" میلی‌ثانیه", " ms"));
    }

    public void AdjustAudioDelay(double delta)
    {
        Mpv.Command("add", "audio-delay", delta.ToString(CultureInfo.InvariantCulture));
        var d = Mpv.GetDouble("audio-delay") ?? 0;
        Osd?.Invoke("", L.T("تأخیر صدا ", "Audio delay ") + Fa.Num(d * 1000) + L.T(" میلی‌ثانیه", " ms"));
    }

    // ------------------------------------------------------------ persistence

    private void SaveProgress(bool finished = false)
    {
        if (_historyEntry == null || !HasMedia || IsLive) return;
        var pos = Position;
        if (Duration > 0) _historyEntry.Duration = Duration;
        _historyEntry.Position = finished || (Duration > 0 && pos > Duration - 15) ? Duration : pos;
        MediaProgressStore.Remember(_historyEntry);
        _historyEntry.LastPlayed = DateTime.Now;
        RememberDubs();
        HistoryService.Save();
        if (!_thumbTaken && pos > 8 && !IsAudioOnly && _thumbFailures < 12) CaptureThumbnail();
    }

    private void CaptureThumbnail()
    {
        if (_historyEntry == null || !HasMedia || IsAudioOnly || VideoWidth <= 0) return;
        var entry = _historyEntry;
        var raw = Path.Combine(AppPaths.CacheDir, "thumbs", Guid.NewGuid().ToString("N") + ".jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(raw)!);
        int rc = Mpv.Command("screenshot-to-file", raw, "video");
        if (rc < 0)
        {
            // no decoded frame yet (buffering, a stream still opening): try again on the next save
            if (++_thumbFailures <= 3) Log.Info("thumbnail: no frame yet (" + MpvNative.ErrorString(rc) + "), will retry");
            return;
        }
        _thumbTaken = true;
        _ = Task.Run(() =>
        {
            try
            {
                var small = ThumbnailHelper.Shrink(raw, 960);
                _ui.BeginInvoke(() =>
                {
                    var old = entry.Thumbnail;
                    entry.Thumbnail = small;
                    if (old != small) HistoryService.DeleteThumbnail(old);
                    HistoryService.Save();
                });
            }
            catch (Exception ex) { Log.Warn("thumbnail failed: " + ex.Message); }
        });
    }

    private bool _awake, _working;
    private void UpdateKeepAwake()
    {
        bool want = SettingsService.Current.KeepScreenAwake && HasMedia && !IsPaused && !IsAudioOnly;
        bool work = want || IsRecording; // the screen may sleep during a recording, the PC may not
        if (want == _awake && work == _working) return;
        _awake = want;
        _working = work;
        Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS | (want ? Win32.ES_DISPLAY_REQUIRED : 0) | (work ? Win32.ES_SYSTEM_REQUIRED : 0));
    }

    public void Shutdown()
    {
        _folderOpenCts?.Cancel();
        _resolveCts?.Cancel();
        SaveProgress();
        CaptureThumbnail();
        HistoryService.SaveNow();
        CancelOnlineSubtitles();
        StopPersian();
        _dubber?.Dispose();
        CommitWatch();
        ResetPlaybackRecovery();
        _saveTimer.Stop();
        _healthTimer?.Stop();
        _smartTimer?.Stop();
        _seekDispatch?.Stop();
        SaveQueueNow();
        DisposeCompare();
    }

    public void Dispose()
    {
        _resolveCts?.Cancel();
        Win32.SetThreadExecutionState(Win32.ES_CONTINUOUS);
        _cadenceJob?.Cancel();
        _cleanTimer?.Stop();
        _healthClosed = true;
        _healthTimer?.Stop();
        _smartTimer?.Stop();
        _seekDispatch?.Stop();
        _saveTimer.Stop();
        ResetPlaybackRecovery();
        Translation.GeminiTranslator.QuotaExhausted -= QueueQuotaNotice;
        // The WPF host window is destroyed immediately after this returns. Finish the
        // current screenshot transaction before tearing down its child renderer.
        lock (_sampleGate) { _gpuMeter.Dispose(); Mpv.Dispose(); }
    }
}
