using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;

namespace NavaPlayer.Services;

/// <summary>
/// A direct link to one episode ("…/Show.720p.E23.Farsi.Dubbed.mkv") stands for a whole series on
/// the server. The other episodes — same name, same quality, another number — are read from the
/// folder's file listing (download servers such as ir-dl show one), else found by trying the
/// neighbouring numbers on the server.
/// </summary>
public static class SeriesLinkFinder
{
    public sealed record Episode(string Url, string Name, int Number);

    /// <summary>The episodes in order and which one the link itself is.</summary>
    public sealed record Series(List<Episode> Episodes, int CurrentIndex, bool FromListing);

    private static readonly Regex Href = new(@"href\s*=\s*[""'](?<h>[^""'#]+)[""']", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Dictionary<string, (DateTime At, Series Series)> Cache = new();

    /// <summary>A direct http(s) link to a media file whose name carries an episode number.</summary>
    public static bool CanExpand(string url) => Parse(url) != null;

    private sealed record Parts(Uri Folder, string Name, string Prefix, string Suffix, int Number, int Width);

    private static Parts? Parse(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https")) return null;
        var raw = u.AbsolutePath;
        int slash = raw.LastIndexOf('/');
        if (slash < 0 || slash == raw.Length - 1) return null;
        var name = Uri.UnescapeDataString(raw[(slash + 1)..]);
        var ext = Path.GetExtension(name);
        if (!Playback.PlayerViewModel.MediaExtensions.Contains(ext) || ext is ".m3u" or ".m3u8" or ".pls") return null;
        var m = Playback.PlayerViewModel.EpisodeInUrl.Match(Path.GetFileNameWithoutExtension(name));
        if (!m.Success) return null;
        var g = m.Groups["n"];
        if (!int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n)) return null;
        var folder = new UriBuilder(u) { Path = raw[..(slash + 1)], Query = "", Fragment = "" }.Uri;
        return new Parts(folder, name, name[..g.Index], name[(g.Index + g.Length)..], n, g.Value.Length);
    }

    public static async Task<Series?> FindAsync(string url, CancellationToken ct)
    {
        var p = Parse(url);
        if (p == null) return null;
        var key = p.Folder.AbsoluteUri + "|" + p.Prefix + "|" + p.Suffix;
        lock (Cache)
            if (Cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(20))
                return WithCurrent(hit.Series.Episodes, p.Number, hit.Series.FromListing);

        var list = await FromListingAsync(p, ct);
        bool listing = list is { Count: > 1 };
        if (!listing) list = await ByProbingAsync(p, ct);
        if (list is not { Count: > 1 }) return null;
        var series = WithCurrent(list, p.Number, listing);
        if (series == null) return null;
        lock (Cache) Cache[key] = (DateTime.UtcNow, series);
        return series;
    }

    private static Series? WithCurrent(List<Episode> list, int number, bool listing)
    {
        int i = list.FindIndex(e => e.Number == number);
        return i < 0 ? null : new Series(list, i, listing);
    }

    /// <summary>The folder's own page ("Index of /series/…"), filtered to this series and quality.</summary>
    private static async Task<List<Episode>?> FromListingAsync(Parts p, CancellationToken ct)
    {
        string html;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var resp = await Net.Client.GetAsync(p.Folder, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!resp.IsSuccessStatusCode) return null;
            if (resp.Content.Headers.ContentType?.MediaType?.Contains("html", StringComparison.OrdinalIgnoreCase) != true) return null;
            await using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
            var buf = new MemoryStream();
            var chunk = new byte[65536];
            int n;
            while ((n = await s.ReadAsync(chunk, cts.Token)) > 0 && buf.Length < 2_000_000) buf.Write(chunk, 0, n);
            html = Encoding.UTF8.GetString(buf.ToArray());
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException && !ct.IsCancellationRequested)
        {
            Log.Info("series: no folder listing (" + ex.Message + ")");
            return null;
        }

        var found = new Dictionary<int, Episode>();
        foreach (Match m in Href.Matches(html))
        {
            var href = WebUtility.HtmlDecode(m.Groups["h"].Value);
            if (!Uri.TryCreate(p.Folder, href, out var u) || u.Scheme is not ("http" or "https")) continue;
            var name = Uri.UnescapeDataString(u.AbsolutePath[(u.AbsolutePath.LastIndexOf('/') + 1)..]);
            if (Number(name, p) is not int num || found.ContainsKey(num)) continue;
            // the link's own server and folder: listings of mirrors may point elsewhere
            found[num] = new Episode(new Uri(p.Folder, Uri.EscapeDataString(name)).AbsoluteUri, name, num);
        }
        return found.Values.OrderBy(e => e.Number).Take(1000).ToList();
    }

    /// <summary>"Show.720p.E" + digits + ".Farsi.Dubbed.mkv" → the digits, for names of this series only.</summary>
    private static int? Number(string name, Parts p)
    {
        if (name.Length <= p.Prefix.Length + p.Suffix.Length
            || !name.StartsWith(p.Prefix, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(p.Suffix, StringComparison.OrdinalIgnoreCase)) return null;
        var mid = name[p.Prefix.Length..^p.Suffix.Length];
        return mid.Length <= 4 && mid.All(char.IsAsciiDigit) ? int.Parse(mid, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>
    /// No listing: ask the server for the numbers before and after, a few at a time, until two in a
    /// row are missing.
    /// </summary>
    private static async Task<List<Episode>?> ByProbingAsync(Parts p, CancellationToken ct)
    {
        var found = new List<Episode> { Make(p, p.Number) };
        foreach (int step in new[] { 1, -1 })
        {
            int misses = 0, next = p.Number + step;
            while (misses < 2 && next >= 0 && Math.Abs(next - p.Number) <= 400 && !ct.IsCancellationRequested)
            {
                var batch = Enumerable.Range(0, 4).Select(k => next + k * step).Where(x => x >= 0).ToList();
                var exists = await Task.WhenAll(batch.Select(x => ExistsAsync(Make(p, x).Url, ct)));
                for (int k = 0; k < batch.Count && misses < 2; k++)
                {
                    if (exists[k]) { found.Add(Make(p, batch[k])); misses = 0; }
                    else misses++;
                }
                next += 4 * step;
            }
        }
        if (ct.IsCancellationRequested) return null;
        return found.OrderBy(e => e.Number).ToList();
    }

    private static Episode Make(Parts p, int number)
    {
        var name = p.Prefix + number.ToString(CultureInfo.InvariantCulture).PadLeft(p.Width, '0') + p.Suffix;
        return new Episode(new Uri(p.Folder, Uri.EscapeDataString(name)).AbsoluteUri, name, number);
    }

    /// <summary>The file answers (only its first byte is asked for) and was not redirected to another file.</summary>
    private static async Task<bool> ExistsAsync(string url, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
            using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (resp.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent)) return false;
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (type.Contains("html", StringComparison.OrdinalIgnoreCase)) return false; // an error page served as 200
            var asked = Uri.UnescapeDataString(Path.GetFileName(new Uri(url).AbsolutePath));
            var final = resp.RequestMessage?.RequestUri is { } f ? Uri.UnescapeDataString(Path.GetFileName(f.AbsolutePath)) : asked;
            return string.Equals(final, asked, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }
}
