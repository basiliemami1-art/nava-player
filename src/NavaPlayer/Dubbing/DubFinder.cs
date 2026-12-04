using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Dubbing;

/// <summary>One dubbed copy of the film or episode, found on a site.</summary>
public sealed record DubCandidate
{
    public string Site { get; init; } = "";
    public string PageUrl { get; init; } = "";
    public string Url { get; init; } = "";
    public string FileName { get; init; } = "";
    public string Quality { get; init; } = "";
    public long? Size { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }
    /// <summary>The site says the dubbed copy is censored (shorter): the sync will find the cuts.</summary>
    public bool Censored { get; init; }
    /// <summary>Headers the download needs (a site's referer, a signed-in session).</summary>
    public IReadOnlyDictionary<string, string>? Headers { get; init; }
    /// <summary>Only sound is fetched, not the film: a sound file itself, or an MP4 on a server that sends separate stretches.</summary>
    public bool AudioOnly { get; init; }
    /// <summary>The link is a sound file itself (a site's «دانلود صوت»): fetched whole, it is only the dub.</summary>
    public bool AudioFile { get; init; }
    /// <summary>The site's own words for this version (its studio, «دوبله دو زبانه»…).</summary>
    public string? Note { get; init; }
    /// <summary>Why the file cannot be reached from here (a host that answers only inside Iran…), in Persian.</summary>
    public string? Blocked { get; init; }
}
/// <summary>
/// A dub track for the playing film: a direct link or a file the viewer gives. Sizes come from a
/// 1-byte range request, so nothing is downloaded before the viewer agrees.
/// </summary>
public static partial class DubFinder
{
    private static readonly Regex DubWord = new(@"(?<![a-z])(?:dub|dubbed|duble|doble|dooble)(?![a-z])|دوبله", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex FarsiWord = new(@"(?<![a-z])(?:farsi|persian)(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SubWord = new(@"(?<![a-z])(?:sub|subbed|softsub|hardsub|subtitle)(?![a-z])|زیرنویس", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A name that says "dubbed" ("Farsi" alone only when it is not "Farsi.Subbed").</summary>
    internal static bool SaysDub(string name) => DubWord.IsMatch(name) || (FarsiWord.IsMatch(name) && !SubWord.IsMatch(name));

    /// <summary>A host that answers only inside Iran while a VPN is on.</summary>
    internal static readonly string IranOnly = L.T("این سرور فقط از داخل ایران جواب می‌دهد و الان VPN روشن است", "This server only answers from inside Iran, and a VPN is on right now");
    internal static string LatinDigits(string s) =>
        string.Concat(s.Select(ch => ch is >= '۰' and <= '۹' ? (char)('0' + ch - '۰') : ch is >= '٠' and <= '٩' ? (char)('0' + ch - '٠') : ch));

    internal static string Norm(string? s) =>
        Regex.Replace((s ?? "").ToLowerInvariant().Replace("&", "and"), @"[^a-z0-9]+", "");

    public static async Task<DubCandidate> WithSizeAsync(DubCandidate c, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            using var req = new HttpRequestMessage(HttpMethod.Get, c.Url);
            req.Headers.Range = new RangeHeaderValue(0, 0);
            if (c.Headers != null)
                foreach (var (k, v) in c.Headers)
                    if (k.Equals("Referer", StringComparison.OrdinalIgnoreCase)) req.Headers.Referrer = new Uri(v);
                    else req.Headers.TryAddWithoutValidation(k, v);
            using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (resp.Content.Headers.ContentType?.MediaType is "text/html" or "text/plain" || resp.StatusCode is HttpStatusCode.Forbidden or (HttpStatusCode)451)
            {
                // a page instead of the file: a host that answers only inside Iran ("قطع VPN"), a sign-in page
                var body = "";
                try
                {
                    var buf = new byte[8192];
                    await using var s = await resp.Content.ReadAsStreamAsync(cts.Token);
                    int got = 0, n;
                    while (got < buf.Length && (n = await s.ReadAsync(buf.AsMemory(got), cts.Token)) > 0) got += n;
                    body = System.Text.Encoding.UTF8.GetString(buf, 0, got);
                }
                catch (Exception) when (!ct.IsCancellationRequested) { /* the reason stays general */ }
                bool iran = Regex.IsMatch(body, @"inside Iran|VPN|ایران|فیلترشکن", RegexOptions.IgnoreCase);
                Log.Info($"dubfind: {c.Site} {c.FileName}: the host answered with a web page ({(int)resp.StatusCode}{(iran ? ", Iran only" : "")})");
                return c with { Blocked = iran ? IranOnly : L.T("سرور به‌جای فایل یک صفحهٔ وب داد (", "The server returned a web page instead of the file (") + (int)resp.StatusCode + ")" };
            }
            if (!resp.IsSuccessStatusCode)
            {
                Log.Info($"dubfind: {c.Site} {c.FileName}: HTTP {(int)resp.StatusCode}");
                return c with { Blocked = L.T("سرور فایل را نداد (", "The server didn't provide the file (") + (int)resp.StatusCode + ")" };
            }
            long? size = resp.Content.Headers.ContentRange?.Length ?? (resp.StatusCode == HttpStatusCode.OK ? resp.Content.Headers.ContentLength : null);
            return c with { Size = size ?? c.Size };
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Info($"dubfind: no size for {c.Site} {c.FileName}: {ex.Message}");
            return c;
        }
    }
}
