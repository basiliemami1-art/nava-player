using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace NavaPlayer.Services;

/// <summary>A playable link found on a web page.</summary>
public sealed record FoundLink(string Url, string Name, string Group, FoundLinkKind Kind);

public enum FoundLinkKind { File, AparatVideo, AparatPlaylist, YouTube }

/// <summary>
/// Download sites (ir-dl, tvshowplus, …) are pages of links, not players: yt-dlp answers "Unsupported
/// URL" and the page itself is no video. This reads the page and collects what can be played — direct
/// video files (grouped by quality, so a series page becomes "52 episodes in 720p"), Aparat videos and
/// playlists, YouTube videos.
/// </summary>
public static class PageLinkFinder
{
    private static readonly Regex FileLink = new(
        @"(?:https?:)?//[^\s""'<>()]+?\.(?:mkv|mp4|m4v|avi|mov|webm|wmv|flv|ts|m2ts|mpg|mpeg|m3u8|mp3|m4a|flac)(?:\?[^\s""'<>]*)?(?=[\s""'<>)]|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex HrefRel = new(@"(?:href|src|data-src)\s*=\s*[""'](?<u>[^""'#]+?\.(?:mkv|mp4|m4v|avi|mov|webm|m3u8|mp3))(?:\?[^""']*)?[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex AparatLink = new(@"https?://(?:www\.)?aparat\.com/(?:v/[A-Za-z0-9]{4,12}|playlist/\d{3,12}|video/video/embed/videohash/[A-Za-z0-9]{4,12})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex YouTubeLink = new(@"https?://(?:www\.|m\.)?(?:youtube\.com/(?:watch\?v=|embed/|shorts/)|youtu\.be/)[A-Za-z0-9_-]{11}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TitleRe = new(@"<title[^>]*>(?<t>[^<]{1,300})</title>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Quality = new(@"(?<![a-z0-9])(?<q>2160p|4k|1440p|1080p|720p|576p|480p|360p|240p)(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Episode = new(@"(?:S\d{1,2})?E(?<e>\d{1,4})(?!\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex OgImage = new(@"<meta[^>]+(?:property|name)\s*=\s*[""'](?:og:image|twitter:image)[""'][^>]*?content\s*=\s*[""'](?<u>[^""']+)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public sealed record Result(string PageTitle, List<FoundLink> Links, string? Image = null);

    private static readonly Dictionary<string, (DateTime At, Result Result)> Recent = new();

    /// <summary>
    /// Links of a page yt-dlp could not play, found in the last minutes (e.g. by the open-link dialog
    /// while the viewer was still looking at it): opening the page then goes straight to them instead
    /// of asking yt-dlp again.
    /// </summary>
    public static Result? Cached(string pageUrl)
    {
        lock (Recent)
            return Recent.TryGetValue(pageUrl.Trim(), out var r) && DateTime.UtcNow - r.At < TimeSpan.FromMinutes(15) ? r.Result : null;
    }

    /// <summary>Call only after yt-dlp failed on the page (a page it can play keeps going to it).</summary>
    public static void Remember(string pageUrl, Result result)
    {
        if (result.Links.Count > 0) lock (Recent) Recent[pageUrl.Trim()] = (DateTime.UtcNow, result);
    }

    public static async Task<Result?> FindAsync(string pageUrl, CancellationToken ct)
    {
        if (!Uri.TryCreate(pageUrl, UriKind.Absolute, out var baseUri) || baseUri.Scheme is not ("http" or "https")) return null;
        string html;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            using var req = new HttpRequestMessage(HttpMethod.Get, baseUri);
            req.Headers.Accept.ParseAdd("text/html,application/xhtml+xml");
            using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) { Log.Info($"page links: the page answered {(int)resp.StatusCode}"); return null; }
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!type.Contains("html", StringComparison.OrdinalIgnoreCase) && !type.Contains("text", StringComparison.OrdinalIgnoreCase)) return null;
            await using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new MemoryStream();
            var chunk = new byte[81920];
            int n;
            while ((n = await s.ReadAsync(chunk, cts.Token)) > 0 && buf.Length < 4_000_000) buf.Write(chunk, 0, n);
            html = Encoding.UTF8.GetString(buf.ToArray());
            baseUri = resp.RequestMessage?.RequestUri ?? baseUri;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            Log.Info("page links: could not read the page: " + ex.Message);
            return null;
        }

        html = WebUtility.HtmlDecode(html.Replace("\\/", "/"));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var links = new List<FoundLink>();

        void AddFile(string raw)
        {
            if (raw.StartsWith("//")) raw = baseUri.Scheme + ":" + raw;
            if (!Uri.TryCreate(baseUri, raw.Trim(), out var u) || u.Scheme is not ("http" or "https")) return;
            var url = u.AbsoluteUri;
            if (!seen.Add(url)) return;
            var name = Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath));
            if (name.Length == 0) return;
            // previews and trailers next to the real files are not what the viewer came for
            if (Regex.IsMatch(name, @"(?:^|[._\-\s])(?:trailer|teaser|preview|sample|_\d+s)(?:[._\-\s]|$)", RegexOptions.IgnoreCase)) return;
            var q = Quality.Match(name) is { Success: true } qm ? qm.Groups["q"].Value.ToLowerInvariant().Replace("4k", "2160p") : "";
            var ext = Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
            links.Add(new FoundLink(url, name, q.Length > 0 ? q : ext, FoundLinkKind.File));
        }

        foreach (Match m in FileLink.Matches(html)) AddFile(m.Value);
        foreach (Match m in HrefRel.Matches(html)) AddFile(m.Groups["u"].Value);
        foreach (Match m in AparatLink.Matches(html))
        {
            var url = m.Value;
            if (!seen.Add(url.ToLowerInvariant())) continue;
            bool playlist = url.Contains("/playlist/", StringComparison.OrdinalIgnoreCase);
            links.Add(new FoundLink(url, playlist ? L.T("لیست پخش آپارات ", "Aparat playlist ") + url[(url.LastIndexOf('/') + 1)..] : L.T("ویدیوی آپارات ", "Aparat video ") + url[(url.LastIndexOf('/') + 1)..],
                L.T("آپارات", "Aparat"), playlist ? FoundLinkKind.AparatPlaylist : FoundLinkKind.AparatVideo));
        }
        foreach (Match m in YouTubeLink.Matches(html))
        {
            var id = YouTubeUrl.VideoId(m.Value);
            if (id == null || !seen.Add("yt:" + id)) continue;
            links.Add(new FoundLink("https://www.youtube.com/watch?v=" + id, L.T("ویدیوی یوتیوب ", "YouTube video ") + id, L.T("یوتیوب", "YouTube"), FoundLinkKind.YouTube));
        }

        if (links.Count == 0) { Log.Info($"page links: nothing playable on {baseUri.Host}"); return new Result(PageTitle(html, baseUri), links); }
        // files in episode order within each quality; other kinds keep the page's order
        links = links.OrderBy(l => l.Kind != FoundLinkKind.File)
            .ThenBy(l => GroupRank(l.Group))
            .ThenBy(l => l.Kind == FoundLinkKind.File ? EpisodeKey(l.Name) : 0)
            .ThenBy(l => l.Kind == FoundLinkKind.File ? l.Name : "", Playback.NaturalComparer.Instance)
            .ToList();
        Log.Info($"page links: {links.Count} on {baseUri.Host}");
        string? image = OgImage.Match(html) is { Success: true } im && Uri.TryCreate(baseUri, im.Groups["u"].Value.Trim(), out var iu) && iu.Scheme is "http" or "https" ? iu.AbsoluteUri : null;
        return new Result(PageTitle(html, baseUri), links, image);
    }

    private static int GroupRank(string g) => g switch
    {
        "2160p" => 0, "1440p" => 1, "1080p" => 2, "720p" => 3, "576p" => 4, "480p" => 5, "360p" => 6, "240p" => 7,
        "آپارات" => 20, "یوتیوب" => 21, _ => 10,
    };

    private static int EpisodeKey(string name) => Episode.Match(name) is { Success: true } m && int.TryParse(m.Groups["e"].Value, out var e) ? e : int.MaxValue;

    private static string PageTitle(string html, Uri u)
    {
        var t = TitleRe.Match(html) is { Success: true } m ? Regex.Replace(m.Groups["t"].Value, @"\s+", " ").Trim() : "";
        return t.Length > 0 ? t : u.Host;
    }
}
