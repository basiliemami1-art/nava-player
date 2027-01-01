using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NavaPlayer.Services;

/// <summary>Everything the user can configure. Serialized to %LOCALAPPDATA%\NavaPlayer\settings.json.</summary>
public sealed class AppSettings
{
    // ---------------------------------------------------------- appearance
    /// <summary>Interface language: "en" or "fa" (empty in settings written before 1.9.8: those were Persian).</summary>
    public string UiLanguage { get; set; } = "";
    /// <summary>The language smart subtitles are translated into (<see cref="TargetLanguage"/>); empty = the interface language.</summary>
    public string TranslateTo { get; set; } = "";
    public int PictureControlsLevel { get; set; } = 1;
    public int LibraryView { get; set; } = 2; // 0 list, 1 grid, 2 posters
    public int MusicView { get; set; }
    public bool MinimalControls { get; set; }
    public double ControlsOpacity { get; set; } = 1;
    public double ControlsScale { get; set; } = 1;
    public bool FocusPlayer { get; set; }
    public bool MirrorControls { get; set; }
    public string Skin { get; set; } = "nava";
    public bool Translucent { get; set; }
    public bool PersianDigits { get; set; } = true;
    public bool ShowAmbientGlow { get; set; } = true;

    // ------------------------------------------------------------ playback
    public string HwDec { get; set; } = "auto-safe";
    /// <summary>Old switch (before 1.9): moved once into <see cref="PictureQuality"/>.</summary>
    public bool HighQualityScaling { get; set; }
    /// <summary>auto (high on mains power, light on battery) | eco | high.</summary>
    public string PictureQuality { get; set; } = "auto";
    public bool PictureQualityMigrated { get; set; }
    /// <summary>Extra crispness at screen size: off | mild | strong.</summary>
    public string PictureDetail { get; set; } = "off";
    /// <summary>On an HDR screen, ordinary video's highlights are opened up to this many nits (0 = off).</summary>
    public int HdrBoostNits { get; set; }
    /// <summary>ArtCNN modes already built once on this PC ("N;ND;"): the first use says it takes a moment.</summary>
    public string ArtCnnBuilt { get; set; } = "";
    /// <summary>NVIDIA RTX / Intel Video Super Resolution for videos smaller than the screen.</summary>
    public bool AiUpscale { get; set; }
    /// <summary>Floating Picture-in-Picture window position and size.</summary>
    public double PipLeft { get; set; } = double.NaN;
    public double PipTop { get; set; } = double.NaN;
    public double PipWidth { get; set; } = 460;
    public double PipHeight { get; set; } = 259;
    /// <summary>Show the lyrics of a song beside its cover, and under each line its translation when there is one. Nothing is sent for these two.</summary>
    public bool MusicLyricsOn { get; set; } = true;
    public bool MusicLyricsBilingual { get; set; } = true;
    /// <summary>Ask lrclib.net for lyrics that are not on this PC: sends the song's title and artist. Off until the user turns it on.</summary>
    public bool OnlineLyrics { get; set; }
    /// <summary>Who writes subtitles from the sound: "auto" (a service on the internet when the viewer has a key for one, else this computer), "local" or "online".</summary>
    public string SpeechEngine { get; set; } = "auto";
    /// <summary>Translate lyrics with the translators of the smart subtitles: sends the lyrics. Off until the user turns it on.</summary>
    public bool TranslateLyrics { get; set; }
    /// <summary>The network server (its account's id) that was open last.</summary>
    public string? LastMediaServer { get; set; }
    /// <summary>Pause PC automatically when phone starts Handoff playback.</summary>
    public bool HandoffAutoPausePc { get; set; } = true;
    /// <summary>Filmed (non-cartoon) video smaller than the screen is enlarged by small neural networks
    /// (FSRCNNX / RAVU) with edge-aware colour (KrigBilateral) on any graphics card, when VSR is not doing it.</summary>
    public bool LiveUpscale { get; set; } = true;
    /// <summary>Judder-free motion: video timed to the display refresh (display-resample + interpolation).</summary>
    public bool SmoothMotion { get; set; }
    /// <summary>With SmoothMotion off: turned on by itself for a video that would judder on this screen (25 fps on 120 Hz, 24 on 60 Hz).</summary>
    public bool SmoothMotionAuto { get; set; } = true;
    /// <summary>NVIDIA RTX Video HDR: SDR video shown as HDR on a screen with Windows HDR on.</summary>
    public bool RtxHdr { get; set; }
    /// <summary>Anime4K switches itself on (auto mode) for shows recognised as animation/anime.</summary>
    public bool Anime4KAuto { get; set; }
    /// <summary>Old-film restore for small sources (576p and below): VSR, our restore shader, deband.</summary>
    public bool FilmRestoreAuto { get; set; } = true;
    /// <summary>Restore also cuts the black frame (and the watermark in it) around the picture.</summary>
    public bool FilmRestoreCrop { get; set; } = true;
    /// <summary>Old-video cleaning: noise reduction off | auto | light | medium | strong.</summary>
    public string NoiseReduction { get; set; } = "auto";
    /// <summary>Compression block removal: off | auto | strong.</summary>
    public string Deblock { get; set; } = "auto";
    /// <summary>Interlacing without a flag (and 3:2 telecine) is found in the frames and undone.</summary>
    public bool AutoInterlace { get; set; } = true;
    /// <summary>Restored old films: black/white points and colour cast corrected from the frames.</summary>
    public bool AutoTone { get; set; } = true;
    /// <summary>Anime4K mode chosen per show (parsed-name key): off, auto, A, B or C.</summary>
    public Dictionary<string, string> Anime4KShows { get; set; } = new();
    /// <summary>Old-film restore chosen per series, film or file: on | off (missing = automatic).</summary>
    public Dictionary<string, string> FilmRestoreShows { get; set; } = new();
    public bool ShowRecentFilesOnTaskbar { get; set; }
    public bool ResumePlayback { get; set; } = true;
    /// <summary>Thumbnail above the seek bar while hovering (local files and YouTube).</summary>
    public bool SeekPreview { get; set; } = true;
    public bool AdaptivePlayback { get; set; } = true;
    public int CacheLimitMb { get; set; } = 1024;
    public int CacheRetentionDays { get; set; } = 14;
    public string CacheFolder { get; set; } = "";
    public bool StreamDiskCache { get; set; }
    public int StreamMemoryMb { get; set; } = 192;
    public List<string> MediaFolders { get; set; } = new();
    public List<string> HiddenHomeSections { get; set; } = new();
    public List<string> HomeSectionOrder { get; set; } = new() { "continue", "actions", "history", "shelf" };
    public bool HideDuplicateChannels { get; set; } = true;
    public bool AutoPlayNext { get; set; } = true;
    public double Volume { get; set; } = 100;
    public bool Muted { get; set; }
    public int SeekStepSeconds { get; set; } = 5;
    public int LongSeekStepSeconds { get; set; } = 30;
    public bool KeepScreenAwake { get; set; } = true;
    /// <summary>What the sleep timer does after pausing: pause | display (turn the screen off) | sleep (PC).</summary>
    public string SleepAction { get; set; } = "pause";
    /// <summary>Phone remote: a small web page on the local network (off until the user turns it on).</summary>
    public bool RemoteEnabled { get; set; }
    public int RemotePort { get; set; } = 8765;
    /// <summary>Pairing key carried in the QR link; requests without it are refused.</summary>
    public string RemoteKey { get; set; } = "";
    public string ScreenshotFormat { get; set; } = "png";
    public bool LoopPlaylist { get; set; }

    // --------------------------------------------------------------- audio
    public string AudioLanguages { get; set; } = "fa,fas,per,en,eng";
    /// <summary>Pre-1.3 on/off loudness switch; migrated to <see cref="LoudnessMode"/> on load.</summary>
    public bool NormalizeAudio { get; set; }
    /// <summary>off | standard (EBU R128 leveling) | night (strong compression)</summary>
    public string LoudnessMode { get; set; } = "off";
    /// <summary>off | mild | strong — speech emphasis adapted to the source channel layout.</summary>
    public string DialogueBoost { get; set; } = "off";
    /// <summary>Dolby and DTS sound goes to the TV, soundbar or receiver as it is (bitstream) for it to decode: real surround, but Nava's own sound tools rest meanwhile.</summary>
    public bool AudioPassthrough { get; set; }
    public string AudioDevice { get; set; } = "auto";
    /// <summary>The chosen output's name, to say which one is missing when it is not connected.</summary>
    public string? AudioDeviceLabel { get; set; }
    public double[] Equalizer { get; set; } = new double[10];

    // ------------------------------------------------------- mpv subtitles
    public string SubtitleLanguages { get; set; } = "fa,fas,per,en,eng";
    public bool AutoLoadExternalSubtitles { get; set; } = true;
    /// <summary>Look for a Persian subtitle on the internet when a film or episode has none.</summary>
    public bool OnlineSubtitles { get; set; } = true;
    /// <summary>Align downloaded subtitles to the speech in the film's audio.</summary>
    public bool AutoSyncSubtitles { get; set; } = true;
    /// <summary>Optional free SubDL key: adds the largest Persian subtitle library.</summary>
    [JsonIgnore] public string SubdlApiKey { get; set; } = "";
    public string? SubdlApiKeyProtected { get; set; }
    /// <summary>Optional free SubSource key (its official API): another large Persian library.</summary>
    [JsonIgnore] public string SubSourceApiKey { get; set; } = "";
    public string? SubSourceApiKeyProtected { get; set; }

    // ------------------------------------------------------------- live TV
    /// <summary>Channel lists the viewer added (M3U links or files); the built-in ones are not stored.</summary>
    public List<IptvSource> IptvSources { get; set; } = new();
    public List<string> IptvFavorites { get; set; } = new();
    public string? IptvLastSource { get; set; }
    public int IptvBufferMode { get; set; } = 1;
    public bool IptvHighestQuality { get; set; }
    public bool IptvFoldGroups { get; set; } = true;
    public bool IptvFailover { get; set; } = true;
    public int VideoProfile { get; set; }
    public bool TemporalClean { get; set; }
    public Dictionary<string, int> RenderHints { get; set; } = new();
    public string? IptvLastChannel { get; set; }
    /// <summary>"a:&lt;channel&gt;" / "s:&lt;channel&gt;" → the audio language / subtitle picked on that channel ("lang|title" or "off").</summary>
    public Dictionary<string, string> IptvTrackPrefs { get; set; } = new();
    /// <summary>Programme reminders set in the TV guide.</summary>
    public List<IptvReminder> IptvReminders { get; set; } = new();
    /// <summary>Channels watched most recently first (keys), for "recently watched".</summary>
    public List<string> IptvRecent { get; set; } = new();
    /// <summary>Channels seen carrying closed captions (keys): marked in the channel list, grouped as "with subtitles".</summary>
    public List<string> IptvCaptionChannels { get; set; } = new();
    /// <summary>Which closed-caption field reads as words on each channel (key → "auto", "first" or "second").</summary>
    public Dictionary<string, string> IptvCaptionField { get; set; } = new();
    /// <summary>The field that worked last: a provider's restreams usually all carry captions the same way.</summary>
    public string IptvCaptionFieldDefault { get; set; } = "auto";
    /// <summary>The TV page's rail (groups / categories) width in DIP; 0 = the default.</summary>
    public double IptvRailWidth { get; set; }
    /// <summary>Channel key → minutes watched in each hour of the day (24), for "usually at this hour".</summary>
    public Dictionary<string, int[]> IptvWatchHours { get; set; } = new();
    public int SubtitleFontSize { get; set; } = 46;

    // ------------------------------------------------ Persian translation
    public bool TranslateEnabled { get; set; } = true;
    /// <summary>instant (Google draft, then Gemini) | gemini | google</summary>
    public string TranslateEngine { get; set; } = "instant";
    [JsonIgnore] public string GeminiApiKey { get; set; } = "";
    public string? GeminiApiKeyProtected { get; set; }
    /// <summary>Keys of the engines that take over when Gemini and Gemma run out (console.groq.com is free; cloud.cerebras.ai now needs paid credit).</summary>
    [JsonIgnore] public string CerebrasApiKey { get; set; } = "";
    public string? CerebrasApiKeyProtected { get; set; }
    [JsonIgnore] public string GroqApiKey { get; set; } = "";
    public string? GroqApiKeyProtected { get; set; }
    /// <summary>Hearing-impaired notes left out of subtitles ([music], (sighs), "JOHN:"): mpv's own and the translated ones.</summary>
    public bool SubtitleCleanSdh { get; set; }
    /// <summary>Subtitle delay remembered per TV channel (key → seconds).</summary>
    public Dictionary<string, double> IptvSubDelay { get; set; } = new();
    public string GeminiThinking { get; set; } = "low";
    /// <summary>Until when (UTC) Gemini's free quota is used up for the key tagged <see cref="GeminiQuotaKey"/>.</summary>
    public DateTime GeminiQuotaUntil { get; set; }
    public string? GeminiQuotaKey { get; set; }
    /// <summary>The newest stable Gemini Flash and the Gemma models Google's list offered this key, and when it was asked (UTC).</summary>
    public string GeminiModelFound { get; set; } = "";
    public string GemmaModelsFound { get; set; } = "";
    /// <summary>The newest Helium (or Hydrogen) Google lists (empty: the built-in name).</summary>
    public string HeliumModelFound { get; set; } = "";
    public DateTime GeminiModelsChecked { get; set; }
    /// <summary>
    /// Gemini Helium (same key, a free quota of its own whose size Google does not publish):
    /// main (every line first) | assist (the video's glossary, lines the first engine left out, the last stand-in) | off.
    /// </summary>
    public string HeliumMode { get; set; } = "";
    /// <summary>The same choice for Gemini Hydrogen, up to 2.5.2: only its "off" is taken over.</summary>
    public string HydrogenMode { get; set; } = "assist";
    public string TranslationStyle { get; set; } = "auto";
    public string CustomGlossary { get; set; } = ""; // legacy single-language glossary
    public Dictionary<string, string> Glossaries { get; set; } = new();
    [JsonIgnore] public string ActiveGlossary
    {
        get => Glossaries.GetValueOrDefault(TargetLanguage.Code, "");
        set => Glossaries[TargetLanguage.Code] = value;
    }
    public double PersianFontSize { get; set; } = 30;
    public bool PersianBackground { get; set; } = true;
    /// <summary>The Persian subtitle's text colour (#AARRGGBB).</summary>
    public string PersianColor { get; set; } = "#FFFFFFFF";
    public bool Bilingual { get; set; }
    /// <summary>Language learning: the original line is shown and each word can be clicked for its meaning.</summary>
    public bool LearningMode { get; set; }
    public int PersianLines { get; set; } = 2;
    public double PersianDelay { get; set; }
    public double PersianBottomMargin { get; set; } = 7; // percent of the video height
    /// <summary>AI dubbing: the online neural voice, the film's own sound under it (0…1), the voice's loudness.</summary>
    public string AiDubVoice { get; set; } = "fa-IR-DilaraNeural";
    public double AiDubDuck { get; set; } = 0.25;
    public double AiDubGain { get; set; } = 1.0;
    /// <summary>Opening-title jumps seen per series (key → the last few episodes), for "skip intro".</summary>
    public Dictionary<string, List<Playback.SkipObservation>> SkipLearned { get; set; } = new();
    public bool AiDubShowText { get; set; } = true;

    // ------------------------------------------------------------- library
    /// <summary>Recognise movies and series from file names and fetch posters and details.</summary>
    public bool MediaRecognition { get; set; } = true;
    public bool PreferPersianTitles { get; set; } = true;
    /// <summary>Machine-translate English overviews when no Persian one exists.</summary>
    public bool TranslateOverviews { get; set; } = true;
    /// <summary>Optional TMDB key (v3 key or v4 read token): richer data and Persian translations.</summary>
    [JsonIgnore] public string TmdbApiKey { get; set; } = "";
    public string? TmdbApiKeyProtected { get; set; }

    // ------------------------------------------------------------- YouTube
    public bool YouTubeExtensionEnabled { get; set; } = true;
    /// <summary>Highest video height for YouTube and other sites; 0 = auto (the screen's own: 4K on a 4K screen).</summary>
    public int YouTubeMaxHeight { get; set; }
    /// <summary>The old fixed 1080 default became "auto" once (v1.3.12).</summary>
    public bool NavaSkinMigrated { get; set; }
    public bool QualityAutoMigrated { get; set; }
    public bool YouTubeUseCookies { get; set; }
    public bool YouTubeAltSignIn { get; set; }
    /// <summary>Skip community-marked sponsor segments (sponsor.ajay.app, k-anonymous hash prefix lookup).</summary>
    public bool SponsorBlock { get; set; }

    // ------------------------------------------------------------ download
    /// <summary>Empty = the Windows Downloads folder + "Nava Player".</summary>
    public string DownloadFolder { get; set; } = "";
    /// <summary>Save the Persian translation next to a downloaded video (".fa.srt").</summary>
    public bool DownloadPersianSubs { get; set; } = true;

    // ------------------------------------------------------------- network
    /// <summary>system | none | custom</summary>
    public string ProxyMode { get; set; } = "system";
    public string ProxyUrl { get; set; } = "";
    /// <summary>Iranian sites (.ir, Aparat, Telewebion…) are opened without the proxy; addresses of the home network always are.</summary>
    public bool BypassDomesticProxy { get; set; } = true;
    /// <summary>Collapse episodes of the same TV series into one grouped entry in the library views.</summary>
    public bool GroupSeriesInLibrary { get; set; } = true;
    public bool AutoUpdateYtDlp { get; set; } = true;
    public DateTime LastYtDlpUpdate { get; set; }
    public List<string> RecentUrls { get; set; } = new();

    // -------------------------------------------------------------- window
    public double WindowLeft { get; set; } = double.NaN;
    public double WindowTop { get; set; } = double.NaN;
    public double WindowWidth { get; set; } = 1280;
    public double WindowHeight { get; set; } = 780;
    public bool WindowMaximized { get; set; }
    public int ExtensionBuild { get; set; }
    /// <summary>Version whose "what's new" card the user has dismissed.</summary>
    public string WhatsNewSeen { get; set; } = "";
}

public static class SettingsService
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("NavaPlayer.v1");
    private static Timer? _saveTimer;
    private static readonly object SaveGate = new();
    private static bool _preserveSettings;

    /// <summary>No settings file existed when Nava started (a new installation).</summary>
    public static bool IsFirstRun { get; private set; }

    /// <summary>The settings file could not be opened this session, so changes are not saved until Nava restarts.</summary>
    public static bool SavingSuspended => _preserveSettings;

    public static AppSettings Current { get; private set; } = new();

    public static event Action? Changed;

    public static void Load()
    {
        // a save still waiting belongs to the settings being replaced: writing it now would put a file back
        // where an unreadable one was just set aside, and saving would stay off for the session
        _saveTimer?.Dispose();
        _preserveSettings = false;
        UnreadableCredentials.Clear();
        bool existed = File.Exists(AppPaths.SettingsFile);
        bool fresh = !existed;
        try
        {
            if (existed && PrivateStore.ReadJson<AppSettings>(AppPaths.SettingsFile, Json) is { } s) Current = s;
        }
        catch (InvalidDataException ex)
        {
            // PrivateStore moved the unreadable file aside (or left it untouched if it could not):
            // start from defaults, and keep saving unless the original is still in place.
            Log.Error("settings could not be read; starting with defaults", ex);
            Current = new AppSettings();
            fresh = true;
            _preserveSettings = File.Exists(AppPaths.SettingsFile);
        }
        catch (Exception ex)
        {
            // Busy or access denied: the original stays in place, so this session must not replace it.
            _preserveSettings = true;
            Log.Error("settings load failed; preserving the original file", ex);
            Current = new AppSettings();
            fresh = true;
        }

        if (fresh)
        {
            // Starting playback does not imply consent to submit titles, dialogue or audio.
            Current.MediaRecognition = Current.TranslateEnabled = Current.OnlineSubtitles = false;
        }
        // a new installation, or a fresh start after unreadable settings were set aside (not when merely busy)
        IsFirstRun = fresh && !_preserveSettings;
        Current.GeminiApiKey = Unprotect(Current.GeminiApiKeyProtected, "Gemini");
        Current.CerebrasApiKey = Unprotect(Current.CerebrasApiKeyProtected, "Cerebras");
        Current.GroqApiKey = Unprotect(Current.GroqApiKeyProtected, "Groq");
        Current.TmdbApiKey = Unprotect(Current.TmdbApiKeyProtected, "TMDB");
        Current.SubdlApiKey = Unprotect(Current.SubdlApiKeyProtected, "SubDL");
        Current.SubSourceApiKey = Unprotect(Current.SubSourceApiKeyProtected, "SubSource");
        foreach (var s in Current.IptvSources) s.Password = Unprotect(s.PasswordProtected, s.Name is { Length: > 0 } n ? n : "IPTV");
        // a new install starts in English; settings from before the English interface were Persian
        if (Current.UiLanguage is not ("en" or "fa")) Current.UiLanguage = existed && !fresh ? "fa" : "en";
        Current.Glossaries ??= new();
        if (!string.IsNullOrWhiteSpace(Current.CustomGlossary))
        {
            // Preserve a user's single glossary in the language selected at upgrade.
            Current.Glossaries.TryAdd(string.IsNullOrEmpty(Current.TranslateTo) ? Current.UiLanguage : Current.TranslateTo, Current.CustomGlossary);
            Current.CustomGlossary = "";
        }
        if (Current.Equalizer is not { Length: 10 }) Current.Equalizer = new double[10];
        if (Current.TranslateEngine is not ("instant" or "gemini" or "google")) Current.TranslateEngine = "instant";
        if (Current.GeminiThinking is not ("low" or "medium")) Current.GeminiThinking = "low";
        Current.HeliumMode = HeliumChoice(Current.HeliumMode, Current.HydrogenMode);
        if (!Current.PictureQualityMigrated)
        {
            // the old "high-quality scaling" switch: on stays high; off becomes automatic (high on mains power)
            Current.PictureQuality = Current.HighQualityScaling ? "high" : "auto";
            Current.PictureQualityMigrated = true;
        }
        if (Current.PictureQuality is not ("auto" or "eco" or "high")) Current.PictureQuality = "auto";
        if (Current.PictureDetail is not ("off" or "mild" or "strong")) Current.PictureDetail = "off";
        if (Current.HdrBoostNits is not (0 or 500 or 650 or 800)) Current.HdrBoostNits = 0;
        if (Current.NoiseReduction is not ("off" or "auto" or "light" or "medium" or "strong")) Current.NoiseReduction = "auto";
        if (Current.Deblock is not ("off" or "auto" or "strong")) Current.Deblock = "auto";
        // The skin Nava had until 2.4 was never a choice for those who left it alone: they get the new default once.
        if (!Current.NavaSkinMigrated)
        {
            if (Current.Skin == "midnight") Current.Skin = "nava";
            if (Current.LibraryView == 0) Current.LibraryView = 2;   // the plain list was the default too
            Current.NavaSkinMigrated = true;
        }
        if (!Current.QualityAutoMigrated)
        {
            // 1080 was everyone's default: a 4K screen got 1080 video. From now on the screen decides.
            if (Current.YouTubeMaxHeight == 1080) Current.YouTubeMaxHeight = 0;
            Current.QualityAutoMigrated = true;
        }
        if (Current.NormalizeAudio)
        {
            if (Current.LoudnessMode == "off") Current.LoudnessMode = "standard";
            Current.NormalizeAudio = false;
        }
        if (Current.LoudnessMode is not ("off" or "standard" or "night")) Current.LoudnessMode = "off";
        if (Current.DialogueBoost is not ("off" or "mild" or "strong")) Current.DialogueBoost = "off";
    }

    /// <summary>Saves shortly after the last change so sliders don't hammer the disk.</summary>
    /// <summary>A choice made for Helium stands; before there was one, Helium leads unless Hydrogen had been switched off.</summary>
    internal static string HeliumChoice(string? helium, string? hydrogen) =>
        helium is "off" or "assist" or "main" ? helium : hydrogen == "off" ? "off" : "main";

    public static void Save(bool notify = true)
    {
        _saveTimer?.Dispose();
        _saveTimer = new Timer(_ => SaveNow(), null, 400, Timeout.Infinite);
        if (notify) Changed?.Invoke();
    }

    public static void SaveNow()
    {
        if (_preserveSettings) return;
        lock (SaveGate)
        try
        {
            // A key this PC cannot decrypt keeps its saved copy until the user enters a new one,
            // so moving back to the computer that saved it still works.
            Current.GeminiApiKeyProtected = Protect(Current.GeminiApiKey) ?? Kept(Current.GeminiApiKeyProtected);
            Current.CerebrasApiKeyProtected = Protect(Current.CerebrasApiKey) ?? Kept(Current.CerebrasApiKeyProtected);
            Current.GroqApiKeyProtected = Protect(Current.GroqApiKey) ?? Kept(Current.GroqApiKeyProtected);
            Current.TmdbApiKeyProtected = Protect(Current.TmdbApiKey) ?? Kept(Current.TmdbApiKeyProtected);
            Current.SubdlApiKeyProtected = Protect(Current.SubdlApiKey) ?? Kept(Current.SubdlApiKeyProtected);
            Current.SubSourceApiKeyProtected = Protect(Current.SubSourceApiKey) ?? Kept(Current.SubSourceApiKeyProtected);
            foreach (var s in Current.IptvSources) s.PasswordProtected = s.Password.Length > 0 ? Protect(s.Password) : Kept(s.PasswordProtected);
            PrivateStore.Write(AppPaths.SettingsFile, JsonSerializer.Serialize(Current, Json));
        }
        catch (Exception ex)
        {
            Log.Error("settings save failed", ex);
        }
    }

    private static string? Kept(string? cipher) => cipher != null && UnreadableCredentials.ContainsCipher(cipher) ? cipher : null;

    private static string? Protect(string? plain)
    {
        if (string.IsNullOrWhiteSpace(plain)) return null;
        var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain.Trim()), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(data);
    }

    private static string Unprotect(string? cipher, string label)
    {
        if (string.IsNullOrEmpty(cipher)) return "";
        try
        {
            var data = ProtectedData.Unprotect(Convert.FromBase64String(cipher), Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            UnreadableCredentials.Add(label, cipher);
            Log.Warn($"A saved {label} credential could not be decrypted on this PC; it is kept until a new one is entered.");
            return "";
        }
    }
}

/// <summary>Saved keys and passwords that this Windows account cannot decrypt (shown once, then entered again).</summary>
public static class UnreadableCredentials
{
    private static readonly List<(string Label, string Cipher)> Items = new();
    internal static void Add(string label, string cipher) { lock (Items) Items.Add((label, cipher)); }
    internal static void Clear() { lock (Items) Items.Clear(); }
    internal static bool ContainsCipher(string cipher) { lock (Items) return Items.Any(i => i.Cipher == cipher); }
    /// <summary>Names of the services whose saved key could not be read, e.g. "Gemini".</summary>
    public static IReadOnlyList<string> Labels { get { lock (Items) return Items.Select(i => i.Label).Distinct().ToList(); } }
}
