using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Library;

/// <summary>JSON over the shared client, one request at a time per host with polite spacing.</summary>
internal static class Http
{
    // Wikimedia asks API clients to identify themselves instead of posing as a browser.
    private const string ApiAgent = "NavaPlayer/1.3 (Windows desktop media player; metadata lookup)";
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> Gates = new();
    private static readonly ConcurrentDictionary<string, long> Last = new();
    private static readonly ConcurrentDictionary<string, long> CoolUntil = new();

    /// <summary>Wikidata and the Wikipedias share one budget per IP (~1 request/s, measured).</summary>
    private static string Group(string host) =>
        host.EndsWith("wikipedia.org", StringComparison.Ordinal) || host.EndsWith("wikidata.org", StringComparison.Ordinal) ? "wikimedia" : host;

    private static int SpacingMs(string group) => group == "wikimedia" ? 1100 : group.EndsWith("tvmaze.com", StringComparison.Ordinal) ? 350 : 60;

    /// <summary>How long Wikimedia still wants us to wait after a 429.</summary>
    public static TimeSpan WikimediaCooldown =>
        CoolUntil.TryGetValue("wikimedia", out var until) && until > Environment.TickCount64
            ? TimeSpan.FromMilliseconds(until - Environment.TickCount64) : TimeSpan.Zero;

    public static async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken ct, Action<HttpRequestMessage>? configure = null)
    {
        var uri = new Uri(url);
        var group = Group(uri.Host);
        if (CoolUntil.TryGetValue(group, out var until) && Environment.TickCount64 < until)
            throw new HttpRequestException($"{group} asked us to slow down", null, HttpStatusCode.TooManyRequests);
        var gate = Gates.GetOrAdd(group, _ => new SemaphoreSlim(1));
        await gate.WaitAsync(ct);
        try
        {
            if (Last.TryGetValue(group, out var last))
            {
                var wait = SpacingMs(group) - (Environment.TickCount64 - last);
                if (wait > 0) await Task.Delay((int)wait, ct);
            }
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            if (!uri.Host.Contains("imdb", StringComparison.Ordinal)) req.Headers.TryAddWithoutValidation("User-Agent", ApiAgent);
            // No "Accept: application/json": every API here answers JSON anyway, and Wikimedia's bot
            // filter answers 429 to that header combined with compressed transfer (measured).
            configure?.Invoke(req);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(20));
            using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            Last[group] = Environment.TickCount64;
            if (resp.StatusCode == HttpStatusCode.TooManyRequests)
            {
                var retry = resp.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60);
                CoolUntil[group] = Environment.TickCount64 + (long)Math.Clamp(retry.TotalMilliseconds, 5_000, 600_000);
                Log.Info($"{group}: rate limited, pausing {retry.TotalSeconds:0} s");
            }
            if (resp.StatusCode == HttpStatusCode.NotFound) return null;
            resp.EnsureSuccessStatusCode();
            await using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
            return await JsonDocument.ParseAsync(s, cancellationToken: cts.Token);
        }
        finally { gate.Release(); }
    }

    public static async Task<byte[]?> GetBytesAsync(string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        using var resp = await Net.Client.GetAsync(url, cts.Token);
        if (!resp.IsSuccessStatusCode) return null;
        return await resp.Content.ReadAsByteArrayAsync(cts.Token);
    }

    public static string? Str(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    public static double? Num(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static JsonElement Obj(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) ? v : default;

    public static IEnumerable<JsonElement> Arr(this JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : Enumerable.Empty<JsonElement>();

    public static int? YearOf(string? date) =>
        date is { Length: >= 4 } && int.TryParse(date.AsSpan(date[0] == '+' ? 1 : 0, 4), NumberStyles.None, CultureInfo.InvariantCulture, out var y) ? y : null;

    public static string? StripHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return null;
        var t = Regex.Replace(html, "<[^>]+>", " ");
        t = WebUtility.HtmlDecode(t);
        t = Regex.Replace(t, @"\s+", " ").Trim();
        return t.Length == 0 ? null : t;
    }
}

/// <summary>Is this candidate the title we are looking for?</summary>
internal static class TitleMatch
{
    /// <summary>Sørensen–Dice coefficient on character bigrams of the normalised titles (0…1).</summary>
    public static double Similarity(string a, string b)
    {
        a = MediaNameParser.Normalize(a).Replace(" ", "");
        b = MediaNameParser.Normalize(b).Replace(" ", "");
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        if (a.Length < 2 || b.Length < 2) return 0;
        var bigrams = new Dictionary<(char, char), int>();
        for (int i = 0; i < a.Length - 1; i++) { var k = (a[i], a[i + 1]); bigrams[k] = bigrams.GetValueOrDefault(k) + 1; }
        int hits = 0;
        for (int i = 0; i < b.Length - 1; i++)
        {
            var k = (b[i], b[i + 1]);
            if (bigrams.TryGetValue(k, out var n) && n > 0) { hits++; bigrams[k] = n - 1; }
        }
        return 2.0 * hits / (a.Length - 1 + b.Length - 1);
    }

    /// <summary>Score of a candidate, or a negative number when it should not be accepted.</summary>
    public static double Score(string wanted, int? wantedYear, string candidate, int? candidateYear)
    {
        double sim = Similarity(wanted, candidate);
        // short names ("Koori") are near-identical to longer ones that contain them ("Akoori")
        bool isShort = MediaNameParser.Normalize(wanted).Replace(" ", "").Length < 8;
        if (wantedYear is { } wy && candidateYear is { } cy)
        {
            int diff = Math.Abs(wy - cy);
            if (diff == 0) return sim >= (isShort ? 0.85 : 0.6) ? sim + 0.3 : -1;
            if (diff == 1) return sim >= (isShort ? 0.95 : 0.8) ? sim + 0.1 : -1;
            return -1;
        }
        // without a year to confirm it, only a near-identical title is trusted
        return sim >= (isShort ? 0.999 : 0.88) ? sim : -1;
    }

    public static bool IsPersianScript(string s) => s.Any(c => c is >= '\u0600' and <= '\u06FF' or >= '\uFB50' and <= '\uFEFF');

    /// <summary>"The Office US" → also try "The Office".</summary>
    public static IEnumerable<string> Variants(string title)
    {
        yield return title;
        var trimmed = Regex.Replace(title, @"\s*\(?\b(?:US|UK|AU|NZ|CA)\)?$", "", RegexOptions.IgnoreCase).Trim();
        if (trimmed.Length > 1 && trimmed != title) yield return trimmed;
    }
}

/// <summary>IMDb's public search-suggestion feed (the one behind its search box): keyless.</summary>
internal static class ImdbSuggest
{
    private static readonly HashSet<string> MovieTypes = new() { "movie", "tvMovie", "video", "short", "tvSpecial" };
    private static readonly HashSet<string> SeriesTypes = new() { "tvSeries", "tvMiniSeries" };

    private sealed record Hit(string Id, string Title, int? Year, int? EndYear, string Type, string? Image, string? Cast, int Rank);

    /// <summary>
    /// A bare one-word name without year or release tags ("loudness.mp4") matches some obscure
    /// film of that name; only a well-known title (IMDb popularity rank) is believable then.
    /// </summary>
    public const int WeakSignalMaxRank = 20000;

    private static async Task<List<Hit>> QueryAsync(string query, CancellationToken ct)
    {
        var q = query.Trim().ToLowerInvariant();
        char first = q.FirstOrDefault(char.IsAsciiLetterOrDigit);
        var url = $"https://v3.sg.media-imdb.com/suggestion/{(first == default ? 'x' : first)}/{Uri.EscapeDataString(q)}.json";
        using var doc = await Http.GetJsonAsync(url, ct);
        var hits = new List<Hit>();
        if (doc == null) return hits;
        foreach (var d in doc.RootElement.Arr("d"))
        {
            var id = d.Str("id");
            if (id == null || !id.StartsWith("tt", StringComparison.Ordinal)) continue;
            int? end = null;
            if (d.Str("yr") is { } yr && yr.Split('-') is { Length: 2 } parts && int.TryParse(parts[1], out var e)) end = e;
            hits.Add(new Hit(id, d.Str("l") ?? "", (int?)d.Num("y"), end, d.Str("qid") ?? "", d.Obj("i").Str("imageUrl"), d.Str("s"), (int)(d.Num("rank") ?? int.MaxValue)));
        }
        return hits;
    }

    public static async Task<MediaMeta?> FindAsync(string title, int? year, bool series, bool weakSignal, CancellationToken ct)
    {
        Hit? best = null;
        double bestScore = -1;
        foreach (var variant in TitleMatch.Variants(title))
        {
            var hits = await QueryAsync(year is { } y && !series ? $"{variant} {y}" : variant, ct);
            if (hits.Count == 0 && year != null && !series) hits = await QueryAsync(variant, ct);
            for (int i = 0; i < hits.Count; i++)
            {
                var h = hits[i];
                if (!(series ? SeriesTypes : MovieTypes).Contains(h.Type)) continue;
                if (weakSignal && h.Rank > WeakSignalMaxRank) continue;
                double s = TitleMatch.Score(variant, year, h.Title, h.Year);
                if (s < 0) continue;
                if (i == 0) s += 0.05; // IMDb orders by popularity: a small bonus for the top hit
                if (s > bestScore) { bestScore = s; best = h; }
            }
            if (best != null) break;
        }
        return best == null ? null : ToMeta(best, series);
    }

    public static async Task<MediaMeta?> ByIdAsync(string imdbId, CancellationToken ct)
    {
        var hit = (await QueryAsync(imdbId, ct)).FirstOrDefault(h => h.Id == imdbId);
        return hit == null ? null : ToMeta(hit, SeriesTypes.Contains(hit.Type));
    }

    private static MediaMeta ToMeta(Hit h, bool series) => new()
    {
        Found = true,
        Kind = series ? "series" : "movie",
        Provider = "imdb",
        ProviderId = h.Id,
        ImdbId = h.Id,
        Title = h.Title,
        Year = h.Year,
        EndYear = h.EndYear,
        Cast = (h.Cast ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList(),
        PosterUrl = ResizeAmazon(h.Image, 500),
        Sources = "IMDb",
    };

    /// <summary>Amazon image URLs take their size in the name: "…._V1_.jpg" → "…._V1_QL80_UX500_.jpg".</summary>
    public static string? ResizeAmazon(string? url, int width) =>
        url == null ? null : Regex.Replace(url, @"\._V1_[^.]*\.jpg$", $"._V1_QL80_UX{width}_.jpg");
}

/// <summary>TVmaze: free, keyless TV database with episode lists, ratings and artwork.</summary>
internal static class TvMaze
{
    public static async Task<MediaMeta?> FindAsync(string title, int? year, CancellationToken ct)
    {
        int? bestId = null;
        double bestScore = -1;
        foreach (var variant in TitleMatch.Variants(title))
        {
            using var doc = await Http.GetJsonAsync("https://api.tvmaze.com/search/shows?q=" + Uri.EscapeDataString(variant), ct);
            if (doc == null) continue;
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                var show = r.Obj("show");
                var name = show.Str("name") ?? "";
                double s = TitleMatch.Score(variant, year, name, Http.YearOf(show.Str("premiered")));
                if (s < 0) continue;
                s += Math.Min(0.1, (r.Num("score") ?? 0) / 10);
                if (s > bestScore && show.Num("id") is { } id) { bestScore = s; bestId = (int)id; }
            }
            if (bestId != null) break;
        }
        return bestId is { } showId ? await ShowAsync(showId, ct) : null;
    }

    public static async Task<MediaMeta?> ShowAsync(int id, CancellationToken ct)
    {
        using var doc = await Http.GetJsonAsync($"https://api.tvmaze.com/shows/{id}?embed[]=episodes&embed[]=cast", ct);
        if (doc == null) return null;
        var s = doc.RootElement;
        var m = new MediaMeta
        {
            Found = true,
            Kind = "series",
            Provider = "tvmaze",
            ProviderId = id.ToString(CultureInfo.InvariantCulture),
            ImdbId = s.Obj("externals").Str("imdb"),
            Title = s.Str("name") ?? "",
            Year = Http.YearOf(s.Str("premiered")),
            EndYear = Http.YearOf(s.Str("ended")),
            Overview = Http.StripHtml(s.Str("summary")),
            Rating = s.Obj("rating").Num("average"),
            Genres = s.Arr("genres").Select(g => g.GetString() ?? "").Where(g => g.Length > 0).ToList(),
            Runtime = (int?)(s.Num("averageRuntime") ?? s.Num("runtime")),
            Network = s.Obj("network").Str("name") ?? s.Obj("webChannel").Str("name"),
            PosterUrl = s.Obj("image").Str("original") ?? s.Obj("image").Str("medium"),
            Sources = "TVmaze",
        };
        var emb = s.Obj("_embedded");
        m.Cast = emb.Arr("cast").Select(c => c.Obj("person").Str("name")).Where(n => n != null).Take(6).ToList()!;
        foreach (var e in emb.Arr("episodes"))
        {
            if (e.Num("season") is not { } season || e.Num("number") is not { } number) continue;
            var ep = new EpisodeMeta
            {
                Season = (int)season,
                Number = (int)number,
                Name = e.Str("name"),
                Overview = Http.StripHtml(e.Str("summary")),
                AirDate = e.Str("airdate"),
                Runtime = (int?)e.Num("runtime"),
                Rating = e.Obj("rating").Num("average"),
                StillUrl = e.Obj("image").Str("medium"),
            };
            m.Episodes[MediaMeta.EpisodeKey(ep.Season, ep.Number)] = ep;
            if (!m.SeasonsLoaded.Contains(ep.Season)) m.SeasonsLoaded.Add(ep.Season);
        }
        return m;
    }
}

/// <summary>TMDB (needs the user's free key): the richest source, with Persian translations.</summary>
internal static class Tmdb
{
    private const string Api = "https://api.themoviedb.org/3/";
    private const string Img = "https://image.tmdb.org/t/p/";

    private static string Url(string path, string key, string query = "") =>
        Api + path + "?" + query + (IsBearer(key) ? "" : (query.Length > 0 ? "&" : "") + "api_key=" + Uri.EscapeDataString(key));

    private static bool IsBearer(string key) => key.StartsWith("eyJ", StringComparison.Ordinal);

    private static Task<JsonDocument?> GetAsync(string url, string key, CancellationToken ct) =>
        Http.GetJsonAsync(url, ct, req => { if (IsBearer(key)) req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key); });

    /// <summary>true = key accepted, false = rejected, null = TMDB unreachable.</summary>
    public static async Task<bool?> TestKeyAsync(string key, CancellationToken ct)
    {
        try
        {
            using var doc = await GetAsync(Url("configuration", key), key, ct);
            return doc != null;
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.Unauthorized) { return false; }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
    }

    public static async Task<MediaMeta?> FindAsync(string title, int? year, bool series, string key, CancellationToken ct)
    {
        int? bestId = null;
        double bestScore = -1;
        foreach (var variant in TitleMatch.Variants(title))
        {
            var q = "query=" + Uri.EscapeDataString(variant) + "&include_adult=false&language=en-US" +
                    (year is { } y ? (series ? "&first_air_date_year=" : "&year=") + y : "");
            using var doc = await GetAsync(Url(series ? "search/tv" : "search/movie", key, q), key, ct);
            if (doc == null) continue;
            int rank = 0;
            foreach (var r in doc.RootElement.Arr("results"))
            {
                var name = r.Str(series ? "name" : "title") ?? "";
                var original = r.Str(series ? "original_name" : "original_title") ?? "";
                int? ry = Http.YearOf(r.Str(series ? "first_air_date" : "release_date"));
                double s = Math.Max(TitleMatch.Score(variant, year, name, ry), TitleMatch.Score(variant, year, original, ry));
                if (s < 0) { rank++; continue; }
                s += rank == 0 ? 0.05 : 0;
                if (s > bestScore && r.Num("id") is { } id) { bestScore = s; bestId = (int)id; }
                rank++;
            }
            if (bestId != null) break;
        }
        return bestId is { } tmdbId ? await DetailsAsync(tmdbId, series, key, ct) : null;
    }

    private static async Task<MediaMeta?> DetailsAsync(int id, bool series, string key, CancellationToken ct)
    {
        var path = (series ? "tv/" : "movie/") + id;
        using var doc = await GetAsync(Url(path, key, "language=en-US&append_to_response=credits,external_ids,translations"), key, ct);
        if (doc == null) return null;
        var d = doc.RootElement;
        var m = new MediaMeta
        {
            Found = true,
            Kind = series ? "series" : "movie",
            Provider = "tmdb",
            ProviderId = id.ToString(CultureInfo.InvariantCulture),
            ImdbId = d.Str("imdb_id") ?? d.Obj("external_ids").Str("imdb_id"),
            Title = d.Str(series ? "name" : "title") ?? "",
            Year = Http.YearOf(d.Str(series ? "first_air_date" : "release_date")),
            EndYear = series && d.Str("status") is "Ended" or "Canceled" ? Http.YearOf(d.Str("last_air_date")) : null,
            Overview = d.Str("overview") is { Length: > 0 } o ? o : null,
            Rating = d.Num("vote_count") is > 20 ? d.Num("vote_average") : null,
            Votes = (int?)d.Num("vote_count"),
            Genres = d.Arr("genres").Select(g => g.Str("name") ?? "").Where(g => g.Length > 0).ToList(),
            Runtime = (int?)(series ? d.Arr("episode_run_time").Select(x => (double?)x.GetDouble()).FirstOrDefault() : d.Num("runtime")),
            Network = series ? d.Arr("networks").Select(n => n.Str("name")).FirstOrDefault() : null,
            PosterUrl = d.Str("poster_path") is { } pp ? Img + "w500" + pp : null,
            BackdropUrl = d.Str("backdrop_path") is { } bp ? Img + "w1280" + bp : null,
            Cast = d.Obj("credits").Arr("cast").Select(c => c.Str("name")).Where(n => n != null).Take(6).ToList()!,
            Director = d.Obj("credits").Arr("crew").Where(c => c.Str("job") == "Director").Select(c => c.Str("name")).FirstOrDefault()
                       ?? d.Arr("created_by").Select(c => c.Str("name")).FirstOrDefault(),
            Sources = "TMDB",
        };
        foreach (var t in d.Obj("translations").Arr("translations"))
        {
            if (t.Str("iso_639_1") != "fa") continue;
            var data = t.Obj("data");
            if (data.Str(series ? "name" : "title") is { Length: > 0 } faTitle) m.PersianTitle = faTitle;
            if (data.Str("overview") is { Length: > 0 } faOverview) m.OverviewFa = faOverview;
        }
        return m;
    }

    public static async Task LoadSeasonAsync(MediaMeta m, int season, string key, CancellationToken ct)
    {
        using var doc = await GetAsync(Url($"tv/{m.ProviderId}/season/{season}", key, "language=en-US"), key, ct);
        if (doc == null) return;
        foreach (var e in doc.RootElement.Arr("episodes"))
        {
            if (e.Num("episode_number") is not { } number) continue;
            var ep = new EpisodeMeta
            {
                Season = season,
                Number = (int)number,
                Name = e.Str("name"),
                Overview = e.Str("overview") is { Length: > 0 } o ? o : null,
                AirDate = e.Str("air_date"),
                Runtime = (int?)e.Num("runtime"),
                Rating = e.Num("vote_count") is > 5 ? e.Num("vote_average") : null,
                StillUrl = e.Str("still_path") is { } sp ? Img + "w300" + sp : null,
            };
            m.Episodes[MediaMeta.EpisodeKey(season, ep.Number)] = ep;
        }
        if (!m.SeasonsLoaded.Contains(season)) m.SeasonsLoaded.Add(season);
    }
}

/// <summary>Wikidata + Wikipedia: Persian titles and summaries, and Iranian films by their Persian name.</summary>
internal static class Wiki
{
    private const string WikidataApi = "https://www.wikidata.org/w/api.php?format=json&";

    /// <summary>"instance of" values that mean a film or a TV/web series.</summary>
    private static readonly HashSet<string> FilmTypes = new() { "Q11424", "Q202866", "Q24862", "Q506240", "Q93204", "Q20650540", "Q24869", "Q226730", "Q17123180" };
    private static readonly HashSet<string> SeriesTypes = new() { "Q5398426", "Q581714", "Q1259759", "Q63952888", "Q526877", "Q21191270", "Q23739", "Q23745", "Q15416", "Q117467246" };

    public static async Task EnrichAsync(MediaMeta m, CancellationToken ct)
    {
        if (m.ImdbId is not { Length: > 2 } imdb) return;
        string? qid;
        using (var s = await Http.GetJsonAsync(WikidataApi + "action=query&list=search&srlimit=1&srsearch=haswbstatement:P345=" + imdb, ct))
            qid = s?.RootElement.Obj("query").Arr("search").Select(x => x.Str("title")).FirstOrDefault();
        if (qid == null) return;
        using var e = await Http.GetJsonAsync(WikidataApi + "action=wbgetentities&props=labels|sitelinks&languages=fa|en&sitefilter=fawiki|enwiki&ids=" + qid, ct);
        var ent = e?.RootElement.Obj("entities").Obj(qid) ?? default;
        await ApplyEntityAsync(m, ent, ct);
    }

    private static async Task ApplyEntityAsync(MediaMeta m, JsonElement ent, CancellationToken ct)
    {
        if (ent.ValueKind != JsonValueKind.Object) return;
        var faLabel = ent.Obj("labels").Obj("fa").Str("value");
        if (string.IsNullOrWhiteSpace(m.PersianTitle) && !string.IsNullOrWhiteSpace(faLabel)) m.PersianTitle = faLabel;
        m.WikiFa = ent.Obj("sitelinks").Obj("fawiki").Str("title");
        m.WikiEn = ent.Obj("sitelinks").Obj("enwiki").Str("title");
        bool used = false;
        // a real Persian summary replaces a machine translation made earlier
        if ((string.IsNullOrWhiteSpace(m.OverviewFa) || m.OverviewFaMachine) && m.WikiFa != null && await ExtractAsync("fa", m.WikiFa, ct) is { } fa)
        {
            m.OverviewFa = fa;
            m.OverviewFaMachine = false;
            used = true;
        }
        if (string.IsNullOrWhiteSpace(m.Overview) && m.WikiEn != null && await ExtractAsync("en", m.WikiEn, ct) is { } en)
        {
            m.Overview = en;
            used = true;
        }
        if (used || !string.IsNullOrWhiteSpace(faLabel)) m.AddSource(L.T("ویکی‌پدیا", "Wikipedia"));
    }

    /// <summary>Iranian (and other) titles written in Persian: find the film or series on Wikidata.</summary>
    public static async Task<MediaMeta?> FindByPersianTitleAsync(string title, int? year, bool series, CancellationToken ct)
    {
        List<string> ids;
        using (var s = await Http.GetJsonAsync(WikidataApi + "action=wbsearchentities&language=fa&uselang=fa&type=item&limit=8&search=" + Uri.EscapeDataString(title), ct))
            ids = s?.RootElement.Arr("search").Select(x => x.Str("id")).OfType<string>().ToList() ?? new();
        if (ids.Count == 0) return null;
        using var e = await Http.GetJsonAsync(WikidataApi + "action=wbgetentities&props=claims|labels|sitelinks&languages=fa|en&sitefilter=fawiki|enwiki&ids=" + string.Join("|", ids), ct);
        if (e == null) return null;
        JsonElement best = default;
        double bestScore = -1;
        bool bestSeries = series;
        foreach (var id in ids)
        {
            var ent = e.RootElement.Obj("entities").Obj(id);
            var claims = ent.Obj("claims");
            var types = claims.Arr("P31").Select(c => c.Obj("mainsnak").Obj("datavalue").Obj("value").Str("id")).Where(x => x != null).ToList();
            bool isFilm = types.Any(t => FilmTypes.Contains(t!)), isSeries = types.Any(t => SeriesTypes.Contains(t!));
            if (!isFilm && !isSeries) continue;
            if (series && !isSeries) continue; // an episode file is never a film
            var label = ent.Obj("labels").Obj("fa").Str("value") ?? "";
            int? y = Http.YearOf(ClaimTime(claims, "P577") ?? ClaimTime(claims, "P580"));
            double score = TitleMatch.Score(title, year, label, y);
            if (score < 0) continue;
            if (isSeries == series) score += 0.1;          // the file name agrees on movie vs series
            if (claims.Arr("P345").Any()) score += 0.05;   // has an IMDb id: a real release
            if (score > bestScore) { bestScore = score; best = ent; bestSeries = isSeries && !isFilm || isSeries && series; }
        }
        if (best.ValueKind != JsonValueKind.Object) return null;

        var bc = best.Obj("claims");
        var imdb = bc.Arr("P345").Select(c => c.Obj("mainsnak").Obj("datavalue").Str("value")).FirstOrDefault(v => v?.StartsWith("tt", StringComparison.Ordinal) == true);
        MediaMeta m = imdb != null ? await ImdbSuggest.ByIdAsync(imdb, ct) ?? new MediaMeta() : new MediaMeta();
        m.Found = true;
        m.Kind = bestSeries ? "series" : "movie";
        if (string.IsNullOrEmpty(m.Provider)) { m.Provider = "wikidata"; m.ProviderId = best.Str("id"); }
        m.ImdbId ??= imdb;
        var en = best.Obj("labels").Obj("en").Str("value");
        var faLabel = best.Obj("labels").Obj("fa").Str("value");
        if (string.IsNullOrEmpty(m.Title)) m.Title = en ?? faLabel ?? title;
        m.PersianTitle = faLabel;
        m.Year ??= Http.YearOf(ClaimTime(bc, "P577") ?? ClaimTime(bc, "P580"));
        if (string.IsNullOrEmpty(m.Sources)) m.Sources = L.T("ویکی‌داده", "Wikidata");
        await ApplyEntityAsync(m, best, ct);
        return m;
    }

    private static string? ClaimTime(JsonElement claims, string prop) =>
        claims.Arr(prop).Select(c => c.Obj("mainsnak").Obj("datavalue").Obj("value").Str("time")).FirstOrDefault(t => t != null);

    /// <summary>The first few sentences of the article's lead section, as plain text.</summary>
    private static async Task<string?> ExtractAsync(string lang, string article, CancellationToken ct)
    {
        try
        {
            using var doc = await Http.GetJsonAsync($"https://{lang}.wikipedia.org/w/api.php?format=json&action=query&prop=extracts&exintro=1&explaintext=1&redirects=1&titles=" + Uri.EscapeDataString(article), ct);
            var pages = doc?.RootElement.Obj("query").Obj("pages") ?? default;
            if (pages.ValueKind != JsonValueKind.Object) return null;
            foreach (var p in pages.EnumerateObject())
            {
                var text = p.Value.Str("extract");
                if (string.IsNullOrWhiteSpace(text)) continue;
                text = Regex.Replace(text, @"\s*\([^()]{0,80}(?:تلفظ|listen|pronounced|/)[^()]{0,80}\)", "");
                text = Regex.Replace(text, @"\s+", " ").Trim();
                return Trim(text, 700);
            }
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests) { throw; }
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Info($"wiki extract ({lang}) failed: {ex.Message}"); }
        return null;
    }

    /// <summary>Cut at a sentence end before <paramref name="max"/> characters.</summary>
    private static string Trim(string text, int max)
    {
        if (text.Length <= max) return text;
        int cut = text.LastIndexOfAny(new[] { '.', '!', '?', '؟' }, max);
        return cut > max / 3 ? text[..(cut + 1)] : text[..max].TrimEnd() + "…";
    }
}
