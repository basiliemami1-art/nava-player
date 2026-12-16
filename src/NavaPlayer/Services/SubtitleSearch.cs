using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Services;

/// <summary>What is known about the video a subtitle is wanted for.</summary>
public sealed record SubtitleQuery
{
    // Capture once so a language change cannot mix providers or decode a file as another language.
    public TargetLang Target { get; init; } = TargetLanguage.Current;
    public string Title { get; init; } = "";
    public int? Year { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }
    /// <summary>"tt0903747" (of the show, for an episode).</summary>
    public string? ImdbId { get; init; }
    /// <summary>The video's own name ("Movie.2010.720p.BluRay.x264-GRP"): releases are matched against it.</summary>
    public string? ReleaseName { get; init; }
    /// <summary>OpenSubtitles hash and size of the exact file, when it could be read.</summary>
    public string? FileHash { get; init; }
    public long FileSize { get; init; }
    public double Fps { get; init; }
    public bool IsSeries => Episode != null;
}

/// <summary>One downloadable subtitle.</summary>
public sealed record SubtitleCandidate
{
    public TargetLang Target { get; init; } = TargetLanguage.Current;
    public string Source { get; init; } = "";      // OpenSubtitles | SubDL | SubSource | YIFY | iSubtitles
    public string Id { get; init; } = "";
    public string Release { get; init; } = "";
    public string FileName { get; init; } = "";
    public string DownloadUrl { get; init; } = "";
    public int Downloads { get; init; }
    public double Fps { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }
    /// <summary>The site matched it to this exact file (same hash): already in sync.</summary>
    public bool HashMatch { get; init; }
    public bool FullSeason { get; init; }
    public bool HearingImpaired { get; init; }
    public string? Uploader { get; init; }
    public int? Year { get; init; }
    /// <summary>Found by the film's IMDb id or hash (it is the right film), not by its name.</summary>
    public bool ByIdentity { get; init; }
    public double Score { get; set; }
}

/// <summary>
/// Subtitles from the internet, from five libraries searched together:
/// OpenSubtitles (no key; its REST interface also matches by file hash, so a hit is made for exactly
/// this file), iSubtitles (no key; the archive of Subscene, the old home of Persian subtitles, films
/// and series), YIFY Subtitles (no key; films, by IMDb id), and SubDL and SubSource — the two largest
/// Persian libraries since Subscene closed — when the viewer adds their free keys (official APIs).
/// Sites behind a bot check are not used. Results are ranked by how well their release name matches
/// the video's (resolution, source, group), the frame rate and popularity, so the best one can be
/// taken without asking.
/// </summary>
public static class SubtitleSearch
{
    private const string OsBase = "https://rest.opensubtitles.org/search/";
    private const string OsUserAgent = "TemporaryUserAgent";
    private static readonly Regex Token = new(@"[a-z0-9]+", RegexOptions.CultureInvariant);
    private static readonly Regex AdLine = new(@"tryray|opensubtitles|osdb\.link|subdl\.com|subsource\.net|isubtitles\.(?:org|net)|yifysubtitles|yts\.(?:mx|am|lt)|advertise your|become a? ?vip|api\.opensub",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Tags = new(StringComparer.OrdinalIgnoreCase)
    {
        "2160p", "1080p", "720p", "576p", "480p", "360p", "bluray", "brrip", "bdrip", "webrip", "webdl", "web", "hdtv", "dvdrip", "hdrip",
        "x264", "x265", "h264", "h265", "hevc", "xvid", "10bit", "hdr", "amzn", "nf", "dsnp", "hmax", "atvp", "remux", "proper", "repack", "extended", "uncut",
    };

    public static async Task<List<SubtitleCandidate>> SearchAsync(SubtitleQuery q, CancellationToken ct)
    {
        var osLang = q.Target.Tags.First(t => t.Length == 3);
        var tasks = new List<Task<List<SubtitleCandidate>>>();
        if (q.FileHash != null && q.FileSize > 0) tasks.Add(OpenSubtitlesAsync(q.Target, $"moviebytesize-{q.FileSize}/moviehash-{q.FileHash}/sublanguageid-{osLang}", true, ct));
        var imdb = q.ImdbId is { Length: > 2 } id && id.StartsWith("tt", StringComparison.OrdinalIgnoreCase) ? id[2..] : null;
        // the REST interface wants its parameters in alphabetical order
        if (imdb != null)
            tasks.Add(OpenSubtitlesAsync(q.Target, q.IsSeries ? $"episode-{q.Episode}/imdbid-{imdb}/season-{q.Season ?? 1}/sublanguageid-{osLang}" : $"imdbid-{imdb}/sublanguageid-{osLang}", false, ct));
        if (q.Title.Length > 1)
        {
            var title = Uri.EscapeDataString(q.Title.ToLowerInvariant());
            tasks.Add(OpenSubtitlesAsync(q.Target, q.IsSeries ? $"episode-{q.Episode}/query-{title}/season-{q.Season ?? 1}/sublanguageid-{osLang}" : $"query-{title}/sublanguageid-{osLang}", false, ct));
        }
        if (SettingsService.Current.SubdlApiKey is { Length: > 0 } key) tasks.Add(SubdlAsync(q, key, ct));
        if (SettingsService.Current.SubSourceApiKey is { Length: > 0 } ssKey) tasks.Add(SubSourceAsync(q, ssKey, ct));
        if (q.Title.Length > 1) tasks.Add(ISubtitlesAsync(q, ct));
        if (!q.IsSeries && imdb != null) tasks.Add(YifyAsync(q.Target, "tt" + imdb, ct));

        var all = new List<SubtitleCandidate>();
        foreach (var t in tasks)
        {
            try { all.AddRange((await t).Select(c => c with { Target = q.Target })); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Log.Info("subtitles: a source failed: " + ex.Message); }
        }
        // one entry per file: a hash hit wins over the same file found by name
        var list = all.GroupBy(c => c.Source + ":" + c.Id).Select(g => g.OrderByDescending(c => c.HashMatch).First()).ToList();
        foreach (var c in list) c.Score = ScoreOf(c, q);
        list = list.Where(c => c.Score > -500).OrderByDescending(c => c.Score).ToList();
        Log.Info($"subtitles: {list.Count} {q.Target.Code}{(q.IsSeries ? $" S{q.Season}E{q.Episode}" : "")} (hash {(q.FileHash != null ? "yes" : "no")}, sources {tasks.Count})");
        return list;
    }

    // ------------------------------------------------------------ ranking

    private static double ScoreOf(SubtitleCandidate c, SubtitleQuery q)
    {
        double s = 0;
        if (c.HashMatch) s += 1000;
        // found by name only: another film of the same name is no use
        if (!c.ByIdentity && q.Year is int y && c.Year is int cy && Math.Abs(y - cy) > 1) return -1000;
        if (q.IsSeries)
        {
            // another episode is useless; a season pack is fine (the right file is picked from it)
            if (!c.FullSeason && c.Episode is > 0 && c.Episode != q.Episode) return -1000;
            if (c.Season is > 0 && q.Season is > 0 && c.Season != q.Season) return -1000;
        }
        var want = Tokens(q.ReleaseName ?? q.Title);
        var have = Tokens(c.Release + " " + c.FileName);
        var wantTags = want.Where(Tags.Contains).ToHashSet();
        var haveTags = have.Where(Tags.Contains).ToHashSet();
        if (wantTags.Count > 0 && haveTags.Count > 0)
            s += 220.0 * wantTags.Intersect(haveTags).Count() / wantTags.Union(haveTags).Count();
        var group = Group(q.ReleaseName);
        if (group != null && have.Contains(group)) s += 150;
        if (q.Fps > 1 && c.Fps > 1) s += Math.Abs(q.Fps - c.Fps) < 0.05 ? 40 : -60;
        s += 30 * Math.Log10(c.Downloads + 1);
        if (c.HearingImpaired) s -= 10;
        return s;
    }

    private static HashSet<string> Tokens(string? s) =>
        Token.Matches((s ?? "").ToLowerInvariant().Replace("web-dl", "webdl")).Select(m => m.Value).ToHashSet();

    /// <summary>The release group: "…x264-CROSSBOW" → "crossbow".</summary>
    private static string? Group(string? release)
    {
        if (release == null) return null;
        var m = Regex.Match(release, @"-([A-Za-z0-9]{2,15})$");
        return m.Success && !Tags.Contains(m.Groups[1].Value) ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    // ------------------------------------------------------------ OpenSubtitles

    private static async Task<List<SubtitleCandidate>> OpenSubtitlesAsync(TargetLang target, string path, bool byHash, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        using var req = new HttpRequestMessage(HttpMethod.Get, OsBase + path);
        req.Headers.TryAddWithoutValidation("User-Agent", OsUserAgent);
        req.Headers.TryAddWithoutValidation("X-User-Agent", OsUserAgent);
        using var resp = await Net.Client.SendAsync(req, cts.Token);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"OpenSubtitles {(int)resp.StatusCode}");
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        var list = new List<SubtitleCandidate>();
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (Str(e, "SubBad") == "1") continue;
            if (Str(e, "SubLanguageID") is { Length: > 0 } tag && !TargetLanguage.Matches(target, tag)) continue;
            var format = (Str(e, "SubFormat") ?? "").ToLowerInvariant();
            if (format is not ("srt" or "ass" or "ssa" or "vtt" or "sub")) continue;
            if (format == "sub") continue; // MicroDVD frame-based: timing depends on a frame rate we may not know
            list.Add(new SubtitleCandidate
            {
                Source = "OpenSubtitles",
                Id = Str(e, "IDSubtitleFile") ?? "",
                Release = Str(e, "MovieReleaseName")?.Trim() ?? "",
                FileName = Str(e, "SubFileName") ?? "",
                DownloadUrl = Str(e, "SubDownloadLink") ?? "",
                Downloads = Int(e, "SubDownloadsCnt"),
                Fps = Dbl(e, "MovieFPS"),
                Season = Int(e, "SeriesSeason") is > 0 and var se ? se : null,
                Episode = Int(e, "SeriesEpisode") is > 0 and var ep ? ep : null,
                HashMatch = byHash && Str(e, "MatchedBy") == "moviehash",
                ByIdentity = Str(e, "MatchedBy") is "moviehash" or "imdbid",
                Year = Int(e, "MovieYear") is > 1900 and var yr ? yr : null,
                HearingImpaired = Str(e, "SubHearingImpaired") == "1",
                Uploader = Str(e, "UserNickName"),
            });
        }
        return list.Where(c => c.DownloadUrl.Length > 0).ToList();
    }

    // ------------------------------------------------------------ SubDL

    private static async Task<List<SubtitleCandidate>> SubdlAsync(SubtitleQuery q, string key, CancellationToken ct)
    {
        var p = new List<string> { "api_key=" + Uri.EscapeDataString(key), "languages=" + q.Target.Short.ToUpperInvariant(), "subs_per_page=30", "client=other" };
        if (q.ImdbId != null) p.Add("imdb_id=" + q.ImdbId); else p.Add("film_name=" + Uri.EscapeDataString(q.Title));
        p.Add("type=" + (q.IsSeries ? "tv" : "movie"));
        if (q.IsSeries) { p.Add("season_number=" + (q.Season ?? 1)); p.Add("episode_number=" + q.Episode); }
        else if (q.Year != null && q.ImdbId == null) p.Add("year=" + q.Year);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        using var resp = await Net.Client.GetAsync("https://api.subdl.com/api/v1/subtitles?" + string.Join("&", p), cts.Token);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
        var root = doc.RootElement;
        if (!root.TryGetProperty("status", out var st) || st.ValueKind != JsonValueKind.True)
            throw new HttpRequestException("SubDL: " + (Str(root, "error") ?? Str(root, "message") ?? ((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture)));
        var list = new List<SubtitleCandidate>();
        if (!root.TryGetProperty("subtitles", out var subs) || subs.ValueKind != JsonValueKind.Array) return list;
        foreach (var e in subs.EnumerateArray())
        {
            if (Str(e, "lang") is { Length: 2 } tag && !TargetLanguage.Matches(q.Target, tag)) continue;
            var url = Str(e, "url");
            if (string.IsNullOrEmpty(url)) continue;
            list.Add(new SubtitleCandidate
            {
                Source = "SubDL",
                Id = url,
                Release = Str(e, "release_name") ?? "",
                FileName = Str(e, "name") ?? "",
                DownloadUrl = "https://dl.subdl.com" + url,
                Fps = double.TryParse(Str(e, "fps"), NumberStyles.Float, CultureInfo.InvariantCulture, out var fps) ? fps : 0,
                Season = Int(e, "season") is > 0 and var se ? se : null,
                Episode = Int(e, "episode") is > 0 and var ep ? ep : null,
                FullSeason = e.TryGetProperty("full_season", out var fs) && fs.ValueKind == JsonValueKind.True,
                HearingImpaired = e.TryGetProperty("hi", out var hi) && hi.ValueKind == JsonValueKind.True,
                Uploader = Str(e, "author"),
                ByIdentity = q.ImdbId != null,
            });
        }
        return list;
    }

    /// <summary>Checks a SubDL key with a tiny search; null when fine, else the reason.</summary>
    public static async Task<string?> TestSubdlKeyAsync(string key)
    {
        try
        {
            await SubdlAsync(new SubtitleQuery { Title = "Inception", ImdbId = "tt1375666" }, key, CancellationToken.None);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ------------------------------------------------------------ SubSource (official API, free key)

    private const string SsBase = "https://api.subsource.net/api/v1";

    private static async Task<JsonDocument> SubSourceGetAsync(string path, string key, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(20));
        using var req = new HttpRequestMessage(HttpMethod.Get, SsBase + path);
        req.Headers.TryAddWithoutValidation("X-API-Key", key);
        req.Headers.Accept.ParseAdd("application/json");
        using var resp = await Net.Client.SendAsync(req, cts.Token);
        if ((int)resp.StatusCode is 401 or 403) throw new HttpRequestException("SubSource: the key was not accepted");
        if ((int)resp.StatusCode == 429) throw new HttpRequestException("SubSource: too many requests for now (try again in a minute)");
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"SubSource {(int)resp.StatusCode}");
        return JsonDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token));
    }

    private static async Task<List<SubtitleCandidate>> SubSourceAsync(SubtitleQuery q, string key, CancellationToken ct)
    {
        var list = new List<SubtitleCandidate>();
        bool byImdb = q.ImdbId is { Length: > 2 };
        var path = byImdb ? "/movies/search?searchType=imdb&imdb=" + Uri.EscapeDataString(q.ImdbId!)
            : "/movies/search?searchType=text&q=" + Uri.EscapeDataString(q.Title.ToLowerInvariant());
        if (q.IsSeries) path += "&season=" + (q.Season ?? 1);
        var ids = new List<(string Id, int? Year)>();
        using (var doc = await SubSourceGetAsync(path, key, ct))
        {
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) return list;
            var want = Norm(q.Title);
            foreach (var m in data.EnumerateArray())
            {
                var id = Str(m, "movieId") ?? Str(m, "id");
                if (id == null) continue;
                int? year = Int(m, "releaseYear") is > 1900 and var y ? y : null;
                // found by name: the same name, and (films) the same year
                if (!byImdb && Norm(Str(m, "title")) != want && Norm(Str(m, "alternateTitle")) != want) continue;
                if (!byImdb && !q.IsSeries && q.Year is int qy && year is int my && Math.Abs(qy - my) > 1) continue;
                if (q.IsSeries && Int(m, "season") is > 0 and var se && se != (q.Season ?? 1)) continue;
                ids.Add((id, year));
            }
        }
        foreach (var (movieId, year) in ids.Take(2))
        {
            using var doc = await SubSourceGetAsync($"/subtitles?movieId={Uri.EscapeDataString(movieId)}&language={LibraryName(q.Target).Replace('-', '_')}&limit=100", key, ct);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array) continue;
            foreach (var e in data.EnumerateArray())
            {
                var id = Str(e, "subtitleId") ?? Str(e, "id");
                if (id == null) continue;
                var lang = Str(e, "language");
                if (lang != null && !MatchesLabel(q.Target, lang)) continue;
                string release = "";
                if (e.TryGetProperty("releaseInfo", out var ri))
                    release = ri.ValueKind == JsonValueKind.Array
                        ? string.Join(" / ", ri.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()))
                        : Str(e, "releaseInfo") ?? "";
                string? uploader = null;
                if (e.TryGetProperty("contributors", out var co) && co.ValueKind == JsonValueKind.Array)
                    uploader = co.EnumerateArray().Select(x => Str(x, "displayname") ?? Str(x, "displayName")).FirstOrDefault(x => x != null);
                var c = new SubtitleCandidate
                {
                    Source = "SubSource",
                    Id = id,
                    Release = release.Trim(),
                    DownloadUrl = SsBase + "/subtitles/" + Uri.EscapeDataString(id) + "/download",
                    Downloads = Int(e, "downloads"),
                    HearingImpaired = e.TryGetProperty("hearingImpaired", out var hi) && hi.ValueKind == JsonValueKind.True,
                    Uploader = uploader,
                    Year = q.IsSeries ? null : year,
                    ByIdentity = byImdb,
                };
                if (WithEpisode(c, q, knownSeason: q.Season ?? 1) is { } ok) list.Add(ok);
            }
        }
        return list;
    }

    /// <summary>Checks a SubSource key with a tiny search; null when fine, else the reason.</summary>
    public static async Task<string?> TestSubSourceKeyAsync(string key)
    {
        try
        {
            using var _ = await SubSourceGetAsync("/movies/search?searchType=imdb&imdb=tt1375666", key, CancellationToken.None);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ------------------------------------------------------------ iSubtitles (Subscene's archive, no key)

    // ------------------------------------------------------------ the language asked for

    // Each library names languages its own way; all follow the language smart subtitles translate into.
    private static string LibraryName(TargetLang target) => target.Code switch
    {
        "fa" => "farsi-persian",
        "zh-CN" => "chinese",
        _ => target.Name.ToLowerInvariant().Replace(' ', '-'),
    };

    private static bool MatchesLabel(TargetLang target, string label) =>
        TargetLanguage.Matches(target, label) ||
        LibraryName(target).Split('-').Any(w => label.Contains(w, StringComparison.OrdinalIgnoreCase));

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> Rows = new();
    private static Regex RowFor(string key, Func<Regex> make) => Rows.GetOrAdd(key, _ => make());

    private const string IsBase = "https://isubtitles.org";
    private static readonly Regex IsResult = new(@"<a href=""/([a-z0-9-]+)-subtitles"" title=""([^""]+?)\s*(?:-\s*\((\d{4})\)\s*)?Subtitles""", RegexOptions.CultureInvariant);
    private static Regex IsRow(string slug) => RowFor("is|" + slug, () => new Regex(@"href=""/download/([a-z0-9-]+)/farsi-persian/(\d+)""[\s\S]*?data-title=""Release / Movie"">\s*<a[^>]*>([^<]*)</a>[\s\S]*?data-title=""File"">\s*(\d+)".Replace("farsi-persian", Regex.Escape(slug)), RegexOptions.CultureInvariant));

    private static async Task<List<SubtitleCandidate>> ISubtitlesAsync(SubtitleQuery q, CancellationToken ct)
    {
        var slug = LibraryName(q.Target);
        var list = new List<SubtitleCandidate>();
        var search = await HtmlAsync(IsBase + "/search?kwd=" + Uri.EscapeDataString(q.Title), ct);
        if (search == null) return list;
        var want = Norm(q.Title);
        // the same name, and (films) the same year: another film of that name is no use. An entry
        // without a year is taken for a series, or for a film only when nothing has the right year.
        var named = IsResult.Matches(search)
            .Select(m => (Slug: m.Groups[1].Value, Name: WebUtility.HtmlDecode(m.Groups[2].Value),
                Year: m.Groups[3].Success ? int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture) : (int?)null))
            .Where(h => Norm(h.Name) == want)
            .DistinctBy(h => h.Slug).ToList();
        var dated = named.Where(h => h.Year is int hy && (q.Year is not int y || Math.Abs(hy - y) <= (q.IsSeries ? 3 : 1)))
            .OrderBy(h => q.Year is int y ? Math.Abs(h.Year!.Value - y) : 0).ToList();
        var undated = named.Where(h => h.Year == null).ToList();
        var hits = (q.IsSeries ? dated.Concat(undated) : dated.Count > 0 ? dated : q.Year == null ? undated : []).Take(q.IsSeries ? 1 : 2).ToList();
        foreach (var h in hits)
        {
            var page = await HtmlAsync($"{IsBase}/{h.Slug}/{slug}-subtitles", ct);
            if (page == null) continue;
            foreach (Match m in IsRow(slug).Matches(page))
            {
                var c = new SubtitleCandidate
                {
                    Source = "iSubtitles",
                    Id = m.Groups[2].Value,
                    Release = WebUtility.HtmlDecode(m.Groups[3].Value).Trim(),
                    DownloadUrl = $"{IsBase}/download/{m.Groups[1].Value}/{slug}/{m.Groups[2].Value}",
                    FullSeason = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture) > 1,
                    Year = q.IsSeries ? null : h.Year,
                };
                if (!q.IsSeries) list.Add(c);
                else if (WithEpisode(c, q, knownSeason: null) is { } ok) list.Add(ok);
            }
        }
        return list;
    }

    // ------------------------------------------------------------ YIFY Subtitles (films, no key)

    private const string YifyBase = "https://yifysubtitles.ch";
    private static Regex YifyRow(string label) => RowFor("yify|" + label, () => new Regex(@"<tr data-id=""\d+"">\s*<td class=""rating-cell""><span class=""label[^""]*"">(-?\d+)</span></td>\s*<td class=""flag-cell"">(?:(?!</td>).)*<span class=""sub-lang"">Farsi/Persian</span></td>\s*<td>\s*<a href=""/subtitles/([a-z0-9-]+)""><span class=""text-muted"">subtitle</span>([\s\S]*?)</a>[\s\S]*?<td class=""uploader-cell"">(?:<a[^>]*>([^<]*)</a>)?".Replace("Farsi/Persian", Regex.Escape(label)),
        RegexOptions.CultureInvariant));

    private static async Task<List<SubtitleCandidate>> YifyAsync(TargetLang target, string imdbId, CancellationToken ct)
    {
        var label = target.Code switch { "fa" => "Farsi/Persian", "zh-CN" => "Chinese", _ => target.Name };
        var list = new List<SubtitleCandidate>();
        var page = await HtmlAsync($"{YifyBase}/movie-imdb/{imdbId}", ct);
        if (page == null) return list;
        foreach (Match m in YifyRow(label).Matches(page))
        {
            var slug = m.Groups[2].Value;
            var release = Regex.Replace(m.Groups[3].Value, @"<br\s*/?>", " / ");
            release = WebUtility.HtmlDecode(Regex.Replace(release, "<[^>]+>", "")).Trim();
            list.Add(new SubtitleCandidate
            {
                Source = "YIFY",
                Id = slug,
                Release = Regex.Replace(release, @"\s+", " "),
                DownloadUrl = $"{YifyBase}/subtitle/{slug}.zip",
                Downloads = Math.Max(0, int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)) * 20, // votes, not downloads
                Uploader = m.Groups[4].Success && m.Groups[4].Length > 0 ? m.Groups[4].Value : null,
                ByIdentity = true,
            });
        }
        return list;
    }

    // ------------------------------------------------------------ shared helpers for the sites

    /// <summary>A page of a site; null when it has no such page. A bot check is reported, never bypassed.</summary>
    private static async Task<string?> HtmlAsync(string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        using var resp = await Net.Client.GetAsync(url, cts.Token);
        var host = new Uri(url).Host;
        if (resp.StatusCode == HttpStatusCode.NotFound) return null;
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"{host} {(int)resp.StatusCode}");
        var html = await resp.Content.ReadAsStringAsync(cts.Token);
        // (Cloudflare puts a "challenge-platform" script into ordinary pages too; only the check page has these)
        if (html.Contains("_cf_chl_opt", StringComparison.Ordinal) || html.Contains("<title>Just a moment", StringComparison.OrdinalIgnoreCase))
            throw new HttpRequestException(host + " asks for a bot check; skipped");
        return html;
    }

    private static readonly Regex SeEp = new(@"(?<![a-z0-9])s(?:eason)?[ ._-]*0*(\d{1,2})[ ._-]*e(?:p(?:isode)?)?[ ._-]*0*(\d{1,3})(?!\d)|(?<![0-9])0*(\d{1,2})x0*(\d{2,3})(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SeOnly = new(@"(?<![a-z0-9])(?:s|season[ ._-]*)0*(\d{1,2})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PackWord = new(@"season|complete|full|pack|کامل|فصل", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Season and episode read from a release name, for sites that only give text. An entry for
    /// another episode is dropped later by the ranking; one with no episode counts as a season pack only
    /// when it says so (or holds many files), so a single file of an unknown episode is never taken for this one.
    /// </summary>
    private static SubtitleCandidate? WithEpisode(SubtitleCandidate c, SubtitleQuery q, int? knownSeason)
    {
        if (!q.IsSeries) return c;
        var text = c.Release + " " + c.FileName;
        var m = SeEp.Match(text);
        if (m.Success)
        {
            int se = int.Parse(m.Groups[1].Success ? m.Groups[1].Value : m.Groups[3].Value, CultureInfo.InvariantCulture);
            int ep = int.Parse(m.Groups[2].Success ? m.Groups[2].Value : m.Groups[4].Value, CultureInfo.InvariantCulture);
            // "S01E01-E10" style ranges are packs; a lone episode must be this one
            bool range = Regex.IsMatch(text[(m.Index + m.Length)..], @"^\s*[-–~]\s*(?:e\d{1,3}|\d{1,3}(?![\dp]))", RegexOptions.IgnoreCase);
            return c with { Season = se, Episode = range ? null : ep, FullSeason = range || c.FullSeason };
        }
        var s = SeOnly.Match(text);
        int? season = s.Success ? int.Parse(s.Groups[1].Value, CultureInfo.InvariantCulture) : knownSeason;
        if (season == null) return null;
        if (!c.FullSeason && !s.Success && !PackWord.IsMatch(text)) return null;
        return c with { Season = season, Episode = null, FullSeason = true };
    }

    /// <summary>A title for comparing names: lower-case letters and digits only, "&amp;" as "and".</summary>
    private static string Norm(string? s) =>
        Regex.Replace((s ?? "").ToLowerInvariant().Replace("&", " and "), @"[^\p{L}\p{N}]+", "");

    // ------------------------------------------------------------ download

    /// <summary>The subtitle as text (UTF-8, Persian letters normalised) and its extension (".srt"/".ass").</summary>
    public static async Task<(string Text, string Ext)> DownloadAsync(SubtitleCandidate c, SubtitleQuery q, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(40));
        using var req = new HttpRequestMessage(HttpMethod.Get, c.DownloadUrl);
        if (c.Source == "OpenSubtitles") req.Headers.TryAddWithoutValidation("User-Agent", OsUserAgent);
        if (c.Source == "SubSource") req.Headers.TryAddWithoutValidation("X-API-Key", SettingsService.Current.SubSourceApiKey);
        // YIFY serves the zip only to its own subtitle page
        if (c.Source == "YIFY") req.Headers.Referrer = new Uri($"{YifyBase}/subtitles/{c.Id}");
        using var resp = await Net.Client.SendAsync(req, cts.Token);
        if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"{c.Source} {(int)resp.StatusCode}");
        var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token);

        string name = c.FileName;
        if (bytes.Length > 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            using var gz = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
            using var ms = new MemoryStream();
            await gz.CopyToAsync(ms, cts.Token);
            bytes = ms.ToArray();
        }
        else if (bytes.Length > 4 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K')
        {
            using var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
            var entry = PickFromArchive(zip, q) ?? throw new InvalidDataException("no subtitle file inside the archive");
            name = entry.Name;
            using var es = entry.Open();
            using var ms = new MemoryStream();
            await es.CopyToAsync(ms, cts.Token);
            bytes = ms.ToArray();
        }
        var ext = Path.GetExtension(name).ToLowerInvariant() is ".ass" or ".ssa" ? ".ass" : Path.GetExtension(name).ToLowerInvariant() == ".vtt" ? ".vtt" : ".srt";
        var text = NormalizeSubtitle(SubtitleParser.DecodeBytes(bytes, c.Target), c.Target);
        var cues = SubtitleParser.Parse(text, ext);
        if (cues.Count < 5) throw new InvalidDataException("the file holds no usable subtitle lines");
        // sites put their own adverts in as lines ("…one app: tryray.app")
        var clean = cues.Where(c => !AdLine.IsMatch(c.Text)).ToList();
        if (clean.Count < cues.Count)
        {
            Log.Info($"subtitles: removed {cues.Count - clean.Count} advert line(s)");
            return (SubtitleParser.ToSrt(clean), ".srt");
        }
        return (text, ext);
    }

    /// <summary>The subtitle file of a zip for this episode (season packs hold many).</summary>
    private static ZipArchiveEntry? PickFromArchive(ZipArchive zip, SubtitleQuery q)
    {
        var subs = zip.Entries.Where(e => Path.GetExtension(e.Name).ToLowerInvariant() is ".srt" or ".ass" or ".ssa" or ".vtt").ToList();
        if (subs.Count <= 1 || !q.IsSeries) return subs.OrderByDescending(e => e.Length).FirstOrDefault();
        var re = new Regex($@"(?:S0*{q.Season ?? 1}[ ._-]*E0*{q.Episode}(?!\d))|(?:(?<!\d){q.Season ?? 1}x0*{q.Episode}(?!\d))|(?:E(?:p(?:isode)?)?[ ._-]*0*{q.Episode}(?!\d))", RegexOptions.IgnoreCase);
        // a season pack without this episode: another episode's file would be wrong, so none
        return subs.FirstOrDefault(e => re.IsMatch(e.FullName));
    }

    /// <summary>No BOM; for Persian, Arabic yeh/kaf (common in old Persian subtitles) as the Persian letters
    /// (never for other languages: Arabic subtitles need their own letters).</summary>
    internal static string NormalizeSubtitle(string s, TargetLang target) => target.Code != "fa" ? s.TrimStart('﻿') :
        s.TrimStart('﻿').Replace('ي', 'ی').Replace('ك', 'ک').Replace('ى', 'ی');

    // ------------------------------------------------------------ OpenSubtitles hash

    /// <summary>
    /// The OpenSubtitles hash: file size plus the 64-bit little-endian sums of the first and last
    /// 64 KiB. For links, the two blocks are fetched with range requests (no download of the film).
    /// </summary>
    public static async Task<(string Hash, long Size)?> HashAsync(string source, CancellationToken ct)
    {
        const int block = 65536;
        try
        {
            if (File.Exists(source))
            {
                await using var f = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, block, true);
                long size = f.Length;
                if (size < block * 2) return null;
                var head = new byte[block]; var tail = new byte[block];
                await f.ReadExactlyAsync(head, ct);
                f.Seek(size - block, SeekOrigin.Begin);
                await f.ReadExactlyAsync(tail, ct);
                return (Combine(size, head, tail), size);
            }
            if (!Uri.TryCreate(source, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
            var (first, total) = await RangeAsync(u, 0, block - 1, ct);
            if (first == null || total < block * 2) return null;
            var (last, _) = await RangeAsync(u, total - block, total - 1, ct);
            if (last == null) return null;
            return (Combine(total, first, last), total);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException or UnauthorizedAccessException && !ct.IsCancellationRequested)
        {
            Log.Info("subtitles: no file hash (" + ex.Message + ")");
            return null;
        }
    }

    private static async Task<(byte[]? Data, long Total)> RangeAsync(Uri u, long from, long to, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(15));
        using var req = new HttpRequestMessage(HttpMethod.Get, u);
        req.Headers.Range = new RangeHeaderValue(from, to);
        using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
        if (resp.StatusCode != System.Net.HttpStatusCode.PartialContent) return (null, 0); // no ranges: would mean downloading the film
        var data = await resp.Content.ReadAsByteArrayAsync(cts.Token);
        return data.Length == to - from + 1 ? (data, resp.Content.Headers.ContentRange?.Length ?? 0) : (null, 0);
    }

    private static string Combine(long size, byte[] head, byte[] tail)
    {
        ulong h = (ulong)size;
        for (int i = 0; i < head.Length; i += 8) h += BitConverter.ToUInt64(head, i);
        for (int i = 0; i < tail.Length; i += 8) h += BitConverter.ToUInt64(tail, i);
        return h.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static string? Str(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) ? v.ValueKind switch { JsonValueKind.String => v.GetString(), JsonValueKind.Number => v.GetRawText(), _ => null } : null;

    private static int Int(JsonElement e, string n) => int.TryParse(Str(e, n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;

    private static double Dbl(JsonElement e, string n) => double.TryParse(Str(e, n), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
}
