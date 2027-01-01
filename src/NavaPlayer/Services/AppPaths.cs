using System.IO;

namespace NavaPlayer.Services;

public static class AppPaths
{
    public static string AppDir { get; } = AppContext.BaseDirectory;

    /// <summary>Per-user writable data folder (settings, history, caches, WebView2 profile).</summary>
    public static string DataDir { get; } = Ensure(Environment.GetEnvironmentVariable("NAVA_TEST") == "1" && Environment.GetEnvironmentVariable("NAVA_TEST_DATA_DIR") is { Length: > 0 } testDir ? testDir : Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        Environment.GetEnvironmentVariable("NAVA_TEST") == "1" ? "NavaPlayer-test" : "NavaPlayer"));

    public static string ToolsDir => Ensure(Path.Combine(DataDir, "tools"));
    private static string? _cacheRoot;
    public static string CacheDir => Ensure(_cacheRoot ??= string.IsNullOrWhiteSpace(SettingsService.Current.CacheFolder)
        ? Path.Combine(DataDir, "cache") : Path.Combine(SettingsService.Current.CacheFolder, "NavaPlayer-cache"));
    public static string SubtitleCacheDir => Ensure(Path.Combine(CacheDir, "subtitles"));
    public static string WebViewDir => Ensure(Path.Combine(DataDir, "webview"));
    public static string ScreenshotsDir => Ensure(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Nava Player"));
    // a test run keeps its files with its own data, away from the user's Videos folder
    private static string Videos => Environment.GetEnvironmentVariable("NAVA_TEST") == "1"
        ? Path.Combine(DataDir, "videos") : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
    public static string RecordingsDir => Ensure(Path.Combine(Videos, "Nava Player", "Recordings"));
    public static string ClipsDir => Ensure(Path.Combine(Videos, "Nava Player", "Clips"));

    public static string MetaCacheDir => Ensure(Path.Combine(CacheDir, "library"));
    public static string ArtworkDir => Ensure(Path.Combine(CacheDir, "artwork"));
    public static string LyricsCacheDir => Ensure(Path.Combine(CacheDir, "lyrics"));
    /// <summary>Lyrics the user added to a song themselves.</summary>
    public static string LyricsDir => Ensure(Path.Combine(DataDir, "lyrics"));
    /// <summary>Language packs for speech recognition on this computer.</summary>
    public static string SpeechDir => Ensure(Path.Combine(DataDir, "speech"));
    public static string OverridesFile => Path.Combine(DataDir, "library-overrides.json");
    public static string SettingsFile => Path.Combine(DataDir, "settings.json");
    public static string HistoryFile => Path.Combine(DataDir, "history.json");
    public static string PlaylistFile => Path.Combine(DataDir, "playlist.json");
    public static string BookmarksFile => Path.Combine(DataDir, "bookmarks.json");
    public static string MusicPlaylistsFile => Path.Combine(DataDir, "music-playlists.json");
    public static string MediaServersFile => Path.Combine(DataDir, "media-servers.json");

    internal static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
