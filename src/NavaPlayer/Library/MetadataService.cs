using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media.Imaging;
using NavaPlayer.Services;
using NavaPlayer.Translation;

namespace NavaPlayer.Library;

/// <summary>
/// Movie/series recognition: file name → <see cref="ParsedName"/> → details and artwork, cached on
/// disk. Sources in order: TMDB (only with the user's key), TVmaze for series, IMDb's suggestion
/// feed, Wikidata for titles written in Persian; Wikidata/Wikipedia then add the Persian title and
/// summary, and a missing Persian summary is machine-translated (marked as such).
/// </summary>
public static class MetadataService
{
    private static readonly TimeSpan FoundTtl = TimeSpan.FromDays(30);
    private static readonly TimeSpan MissTtl = TimeSpan.FromDays(3);
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    private static readonly ConcurrentDictionary<string, MediaMeta> Memory = new();
    private static readonly ConcurrentDictionary<string, Task<MediaMeta?>> Inflight = new();
    private static readonly object OverridesLock = new();
    private static Dictionary<string, RecognitionOverride>? _overrides;

    /// <summary>Raised (on a worker thread) whenever an entry was fetched or completed.</summary>
    public static event Action<MediaMeta>? Changed;

    public static bool Enabled => SettingsService.Current.MediaRecognition;

    /// <summary>
    /// Local files, and links that point straight at a video file ("…/Wishmaster.1997.1080p.BluRay.mkv?md5=…"):
    /// the file name says what it is either way. Pages, YouTube, Aparat and live streams have their own titles.
    /// </summary>
    public static ParsedName? ParseFile(string source)
    {
        if (!Enabled || string.IsNullOrEmpty(source) || NamePath(source) is not { } path) return null;
        if (Playback.PlayerViewModel.IsAudioFile(path)) return null;
        var p = MediaNameParser.Parse(path);
        if (p == null)
        {
            // a name the parser won't guess at ("VID_20240101") is still recognised once the user said what it is
            var named = ForUnparsable(path);
            return Override(named.Key) is { Ignore: false, Title: not null } ? named : null;
        }
        var o = Override(p.Key);
        if (o?.Ignore == true) return null;
        return p;
    }

    /// <summary>What a correction for this file is stored under (also for names the parser rejects).</summary>
    public static ParsedName ParseForCorrection(string source)
    {
        var path = NamePath(source) ?? source;
        return MediaNameParser.Parse(path) ?? ForUnparsable(path);
    }

    /// <summary>The path whose names describe the media: a local path as is, a direct video link's decoded path, else null.</summary>
    public static string? NamePath(string source)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var u) || u.IsFile) return source;
        if (u.Scheme is not ("http" or "https")) return null;
        var path = Uri.UnescapeDataString(u.AbsolutePath);
        var ext = Path.GetExtension(path);
        return ext.Length > 0 && Playback.PlayerViewModel.MediaExtensions.Contains(ext) && ext is not (".m3u" or ".m3u8" or ".pls") ? path : null;
    }

    private static ParsedName ForUnparsable(string source) => new() { Title = Path.GetFileNameWithoutExtension(source) };

    /// <summary>Cached entry if there is one (memory, then disk) — no network.</summary>
    public static MediaMeta? Peek(string key)
    {
        if (Memory.TryGetValue(key, out var m)) return m.Found ? m : null;
        var d = LoadFromDisk(key);
        if (d == null) return null;
        Memory[key] = d;
        return d.Found ? d : null;
    }

    public static Task<MediaMeta?> GetAsync(ParsedName p, bool force = false)
    {
        if (!Enabled) return Task.FromResult<MediaMeta?>(null);
        var key = p.Key;
        if (!force)
        {
            var cached = Memory.TryGetValue(key, out var mm) ? mm : LoadFromDisk(key);
            if (cached != null)
            {
                Memory[key] = cached;
                var age = DateTime.UtcNow - cached.FetchedAt;
                if (age < (cached.Found ? FoundTtl : MissTtl) && cached.Version == MediaMeta.CurrentVersion)
                {
                    if (cached.Found && cached.EnrichPending) _ = CompleteEnrichmentAsync(cached);
                    return Task.FromResult(cached.Found ? cached : null);
                }
            }
        }
        return Inflight.GetOrAdd(key, _ => RunFetchAsync(p, key));
    }

    private static async Task<MediaMeta?> RunFetchAsync(ParsedName p, string key)
    {
        // Never finish synchronously: the finally below must run after GetOrAdd has stored this
        // task, or a fetch that fails at once (rate-limit cooldown) would stay "in flight" forever.
        await Task.Yield();
        try
        {
            var m = await FetchAsync(p, CancellationToken.None);
            if (m == null) return null; // network trouble: retry next time, don't cache a miss
            m.Key = key;
            m.FetchedAt = DateTime.UtcNow;
            Save(m);
            Changed?.Invoke(m);
            if (m.EnrichPending) _ = RetryEnrichmentLaterAsync(m);
            return m.Found ? m : null;
        }
        catch (Exception ex) when (ex is TaskCanceledException or System.Net.Http.HttpRequestException)
        {
            // slow or no connection: nothing is cached, so the next play asks again
            Log.Info($"recognition: no answer for '{p.Title}' ({ex.Message}); will retry later");
            return null;
        }
        catch (Exception ex)
        {
            Log.Warn($"recognition failed for '{p.Title}': {ex.Message}");
            return null;
        }
        finally { Inflight.TryRemove(key, out _); }
    }

    /// <summary>null = could not ask (offline); Found=false = asked, nothing matched.</summary>
    private static async Task<MediaMeta?> FetchAsync(ParsedName p, CancellationToken ct)
    {
        var o = Override(p.Key);
        string title = o?.Title ?? p.Title;
        int? year = o?.Title != null ? o.Year : p.Year;
        bool series = p.IsSeries;
        var tmdbKey = SettingsService.Current.TmdbApiKey?.Trim() ?? "";
        MediaMeta? m = null;
        bool anyAnswer = false;

        async Task<MediaMeta?> Try(string source, Func<Task<MediaMeta?>> f)
        {
            try
            {
                var r = await f();
                anyAnswer = true;
                return r;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Info($"recognition: {source} unavailable for '{title}': {ex.Message}");
                return null;
            }
        }

        if (TitleMatch.IsPersianScript(title))
            m = await Try("wikidata", () => Wiki.FindByPersianTitleAsync(title, year, series, ct));
        if (m == null && tmdbKey.Length > 0)
            m = await Try("tmdb", () => Tmdb.FindAsync(title, year, series, tmdbKey, ct));
        if (m == null && series)
            m = await Try("tvmaze", () => TvMaze.FindAsync(title, year, ct));
        // one bare word, no year, no release tags: could be anything called that
        bool weak = !series && year == null && p.Resolution == null && p.Source == null && !title.Trim().Contains(' ');
        if (m == null && !TitleMatch.IsPersianScript(title))
            m = await Try("imdb", () => ImdbSuggest.FindAsync(title, year, series, weak, ct));

        if (m == null)
        {
            if (!anyAnswer) return null;
            Log.Info($"recognition: no match for '{title}' ({(series ? "series" : "movie")}, {year})");
            return new MediaMeta { Found = false, Title = title, Kind = series ? "series" : "movie" };
        }

        // An IMDb-only series still gets TVmaze's episode list through the IMDb id.
        if (m.IsSeries && m.Provider is "imdb" or "wikidata" && m.ImdbId != null)
        {
            var tv = await Try("tvmaze", () => TvMazeByImdbAsync(m.ImdbId, ct));
            if (tv != null) m = Merge(tv, m);
        }
        if (m.Provider != "wikidata")
        {
            try { await Wiki.EnrichAsync(m, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                m.EnrichPending = true;
                Log.Info($"recognition: Persian details for '{m.Title}' postponed: {ex.Message}");
            }
        }
        if (m.IsSeries && m.Provider == "tmdb" && p.Season is { } season && tmdbKey.Length > 0)
            await Try("tmdb", async () => { await Tmdb.LoadSeasonAsync(m, season, tmdbKey, ct); return m; });
        await TranslateOverviewAsync(m, ct);
        m.PosterFile = await ArtworkAsync(m.PosterUrl, 500, ct);
        m.BackdropFile = await ArtworkAsync(m.BackdropUrl, 1280, ct);
        Log.Info($"recognition: '{p.Title}' → {m.Title} ({m.Year}) via {m.Provider}, fa='{m.PersianTitle}', episodes={m.Episodes.Count}");
        return m;
    }

    /// <summary>Second attempt at the Wikipedia part that was rate-limited or offline the first time.</summary>
    private static async Task CompleteEnrichmentAsync(MediaMeta m)
    {
        var key = "enrich:" + m.Key;
        if (Inflight.ContainsKey(key)) return;
        var task = Task.Run(async () =>
        {
            try
            {
                await Wiki.EnrichAsync(m, CancellationToken.None);
                m.EnrichPending = false;
                await TranslateOverviewAsync(m, CancellationToken.None);
                Save(m);
                Changed?.Invoke(m);
                Log.Info($"recognition: Persian details completed for '{m.Title}' (fa='{m.PersianTitle}')");
            }
            catch (Exception ex) { Log.Info($"recognition: Persian details for '{m.Title}' still unavailable: {ex.Message}"); }
            return (MediaMeta?)m;
        });
        if (!Inflight.TryAdd(key, task)) return;
        try { await task; } finally { Inflight.TryRemove(key, out _); }
    }

    private static async Task RetryEnrichmentLaterAsync(MediaMeta m)
    {
        for (int attempt = 0; attempt < 3 && m.EnrichPending; attempt++)
        {
            await Task.Delay(Http.WikimediaCooldown + TimeSpan.FromSeconds(5 + attempt * 30));
            await CompleteEnrichmentAsync(m);
        }
    }

    /// <summary>A fetch is running (the background pass waits so the playing file goes first).</summary>
    public static bool IsFetching => Inflight.Values.Any(t => !t.IsCompleted);

    /// <summary>A lookup for this title has concluded (found or definitely not found).</summary>
    public static bool HasAnswer(string key) => Memory.ContainsKey(key) || File.Exists(CacheFile(key));

    public static TimeSpan SourcesCooldown => Http.WikimediaCooldown;

    private static async Task<MediaMeta?> TvMazeByImdbAsync(string imdb, CancellationToken ct)
    {
        using var doc = await Http.GetJsonAsync("https://api.tvmaze.com/lookup/shows?imdb=" + imdb, ct);
        return doc?.RootElement.Num("id") is { } id ? await TvMaze.ShowAsync((int)id, ct) : null;
    }

    private static MediaMeta Merge(MediaMeta rich, MediaMeta basic)
    {
        rich.PersianTitle ??= basic.PersianTitle;
        rich.OverviewFa ??= basic.OverviewFa;
        rich.PosterUrl ??= basic.PosterUrl;
        rich.ImdbId ??= basic.ImdbId;
        if (rich.Cast.Count == 0) rich.Cast = basic.Cast;
        foreach (var src in basic.Sources.Split('·', StringSplitOptions.RemoveEmptyEntries))
            if (src.Trim().Trim((char)0x200F).Trim() is { Length: > 0 } name) rich.AddSource(name);
        return rich;
    }

    // ------------------------------------------------------------ episodes

    /// <summary>Makes sure a season's episodes (and their Persian summaries) are present.</summary>
    public static async Task<MediaMeta> EnsureSeasonAsync(MediaMeta m, int season)
    {
        bool changed = false;
        try
        {
            var key = SettingsService.Current.TmdbApiKey?.Trim() ?? "";
            if (m.Provider == "tmdb" && !m.SeasonsLoaded.Contains(season) && key.Length > 0)
            {
                await Tmdb.LoadSeasonAsync(m, season, key, CancellationToken.None);
                changed = true;
            }
            if (SettingsService.Current.TranslateOverviews && !L.En)
            {
                var todo = m.Episodes.Values.Where(e => e.Season == season && e.OverviewFa == null && !string.IsNullOrWhiteSpace(e.Overview)).OrderBy(e => e.Number).ToList();
                if (todo.Count > 0)
                {
                    var fa = await GoogleTranslator.TranslateAsync(todo.Select(e => e.Overview!).ToList(), "en", "fa", CancellationToken.None);
                    for (int i = 0; i < todo.Count && i < fa.Length; i++)
                        if (!string.IsNullOrWhiteSpace(fa[i])) todo[i].OverviewFa = fa[i];
                    changed = true;
                }
            }
        }
        catch (Exception ex) { Log.Info("season details failed: " + ex.Message); }
        if (changed)
        {
            Save(m);
            Changed?.Invoke(m);
        }
        return m;
    }

    /// <summary>Episode still (small landscape image), downloaded once.</summary>
    public static async Task<string?> EpisodeStillAsync(MediaMeta m, EpisodeMeta e)
    {
        if (e.StillFile != null && File.Exists(e.StillFile)) return e.StillFile;
        e.StillFile = await ArtworkAsync(e.StillUrl, 400, CancellationToken.None);
        if (e.StillFile != null) Save(m);
        return e.StillFile;
    }

    private static async Task TranslateOverviewAsync(MediaMeta m, CancellationToken ct)
    {
        if (L.En || !SettingsService.Current.TranslateOverviews || !string.IsNullOrWhiteSpace(m.OverviewFa) || string.IsNullOrWhiteSpace(m.Overview)) return;
        try
        {
            var fa = await GoogleTranslator.TranslateAsync(new[] { m.Overview! }, "en", "fa", ct);
            if (fa.Length == 1 && !string.IsNullOrWhiteSpace(fa[0]))
            {
                m.OverviewFa = fa[0];
                m.OverviewFaMachine = true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Info("overview translation failed: " + ex.Message); }
    }

    // ------------------------------------------------------------ artwork

    private static async Task<string?> ArtworkAsync(string? url, int width, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var path = Path.Combine(AppPaths.ArtworkDir, Hash(url) + ".jpg");
        if (File.Exists(path)) return path;
        try
        {
            var bytes = await Http.GetBytesAsync(url, ct);
            if (bytes == null || bytes.Length < 512) return null;
            await Task.Run(() =>
            {
                var bmp = new BitmapImage();
                using (var ms = new MemoryStream(bytes))
                {
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = ms;
                    bmp.EndInit();
                }
                BitmapSource src = bmp;
                if (bmp.PixelWidth > width)
                {
                    double s = (double)width / bmp.PixelWidth;
                    src = new TransformedBitmap(bmp, new System.Windows.Media.ScaleTransform(s, s));
                }
                src.Freeze();
                var enc = new JpegBitmapEncoder { QualityLevel = 86 };
                enc.Frames.Add(BitmapFrame.Create(src));
                var tmp = path + ".tmp";
                using (var fs = File.Create(tmp)) enc.Save(fs);
                File.Move(tmp, path, true);
            }, ct);
            return path;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Info($"artwork download failed ({url}): {ex.Message}");
            return null;
        }
    }

    // ------------------------------------------------------------ corrections

    public static RecognitionOverride? Override(string key)
    {
        lock (OverridesLock)
        {
            _overrides ??= LoadOverrides();
            return _overrides.TryGetValue(key, out var o) ? o : null;
        }
    }

    /// <summary>User correction: search for another title (null title = back to automatic), or ignore.</summary>
    public static Task<MediaMeta?> CorrectAsync(ParsedName p, string? title, int? year, bool ignore)
    {
        lock (OverridesLock)
        {
            _overrides ??= LoadOverrides();
            if (!ignore && string.IsNullOrWhiteSpace(title)) _overrides.Remove(p.Key);
            else _overrides[p.Key] = new RecognitionOverride { Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim(), Year = year, Ignore = ignore };
            try { File.WriteAllText(AppPaths.OverridesFile, JsonSerializer.Serialize(_overrides, new JsonSerializerOptions { WriteIndented = true })); }
            catch (Exception ex) { Log.Warn("overrides save failed: " + ex.Message); }
        }
        Forget(p.Key);
        return ignore ? Task.FromResult<MediaMeta?>(null) : GetAsync(p, force: true);
    }

    private static Dictionary<string, RecognitionOverride> LoadOverrides()
    {
        try
        {
            if (File.Exists(AppPaths.OverridesFile))
                return JsonSerializer.Deserialize<Dictionary<string, RecognitionOverride>>(File.ReadAllText(AppPaths.OverridesFile)) ?? new();
        }
        catch (Exception ex) { Log.Warn("overrides load failed: " + ex.Message); }
        return new();
    }

    // ------------------------------------------------------------ cache

    private static string CacheFile(string key) => Path.Combine(AppPaths.MetaCacheDir, Hash(key) + ".json");

    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..20].ToLowerInvariant();

    private static MediaMeta? LoadFromDisk(string key)
    {
        try
        {
            var f = CacheFile(key);
            if (!File.Exists(f)) return null;
            var m = JsonSerializer.Deserialize<MediaMeta>(File.ReadAllText(f));
            if (m == null) return null;
            if (m.PosterFile != null && !File.Exists(m.PosterFile)) m.PosterFile = null;
            if (m.BackdropFile != null && !File.Exists(m.BackdropFile)) m.BackdropFile = null;
            return m;
        }
        catch { return null; }
    }

    private static void Save(MediaMeta m)
    {
        Memory[m.Key] = m;
        try
        {
            var f = CacheFile(m.Key);
            string json;
            lock (m) json = JsonSerializer.Serialize(m, Json);
            File.WriteAllText(f + ".tmp", json);
            File.Move(f + ".tmp", f, true);
        }
        catch (Exception ex) { Log.Warn("metadata save failed: " + ex.Message); }
    }

    private static void Forget(string key)
    {
        Memory.TryRemove(key, out _);
        try { File.Delete(CacheFile(key)); } catch { /* not cached */ }
    }

    public static (int Titles, long Bytes) CacheStats()
    {
        try
        {
            var metas = new DirectoryInfo(AppPaths.MetaCacheDir).GetFiles("*.json");
            var art = new DirectoryInfo(AppPaths.ArtworkDir).GetFiles();
            return (metas.Length, metas.Sum(f => f.Length) + art.Sum(f => f.Length));
        }
        catch { return (0, 0); }
    }

    public static void ClearCache()
    {
        Memory.Clear();
        foreach (var dir in new[] { AppPaths.MetaCacheDir, AppPaths.ArtworkDir })
            foreach (var f in new DirectoryInfo(dir).GetFiles())
                try { f.Delete(); } catch { /* in use */ }
    }

    public static Task<bool?> TestTmdbKeyAsync(string key) => Tmdb.TestKeyAsync(key.Trim(), CancellationToken.None);
}
