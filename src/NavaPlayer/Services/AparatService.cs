using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NavaPlayer.Services;

/// <summary>
/// Aparat through its own public API. yt-dlp's Aparat extractor broke when the site changed its pages
/// ("Unable to extract og:title"), so videos from Aparat — and whole playlists such as a cartoon
/// series — are resolved here: one small JSON request, direct MP4 links per quality.
/// </summary>
public static class AparatService
{
    private const string Api = "https://www.aparat.com/api/fa/v1/video";
    private static readonly Regex VideoRe = new(@"aparat\.com/(?:v/|video/video/embed/videohash/)(?<h>[A-Za-z0-9]{4,12})(?![A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PlaylistRe = new(@"aparat\.com/playlist/(?<id>\d{3,12})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex PlaylistParam = new(@"[?&]playlist=(?<id>\d{3,12})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex SizeRe = new(@"(?<n>[\d.,]+)\s*(?<u>گیگ|مگ|کیلو|GB|MB|KB)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string? VideoHash(string url) => VideoRe.Match(url) is { Success: true } m ? m.Groups["h"].Value : null;

    /// <summary>A playlist page, or a video opened from a playlist ("…/v/xyz?playlist=284203").</summary>
    public static string? PlaylistId(string url) =>
        PlaylistRe.Match(url) is { Success: true } m ? m.Groups["id"].Value
        : VideoHash(url) != null && PlaylistParam.Match(url) is { Success: true } p ? p.Groups["id"].Value : null;

    public static bool IsAparat(string url) => VideoHash(url) != null || PlaylistRe.IsMatch(url);

    public static string VideoUrl(string hash) => "https://www.aparat.com/v/" + hash;

    private static async Task<JsonDocument> GetAsync(string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(25));
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Referrer = new Uri("https://www.aparat.com/");
        using var resp = await Net.Client.SendAsync(req, cts.Token);
        if (!resp.IsSuccessStatusCode) throw new YtDlpException(L.T($"آپارات پاسخ نداد (خطای {Fa.Digits(((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture))}).", $"Aparat didn't respond (error {Fa.Digits(((int)resp.StatusCode).ToString(CultureInfo.InvariantCulture))})."));
        return JsonDocument.Parse(await resp.Content.ReadAsStreamAsync(cts.Token));
    }

    public static async Task<ResolvedMedia> ResolveAsync(string hash, int maxHeight, CancellationToken ct)
    {
        JsonDocument doc;
        try { doc = await GetAsync($"{Api}/video/show/videohash/{hash}?pr=1&mf=1", ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Log.Info("aparat: request failed: " + ex.GetType().Name + ": " + ex.Message + (ex.InnerException != null ? " / " + ex.InnerException.Message : ""));
            throw new YtDlpException(L.T("اتصال به آپارات برقرار نشد (اینترنت یا فیلترشکن را بررسی کنید).", "Couldn't connect to Aparat (check the internet or your VPN)."));
        }
        using var _ = doc;
        if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object
            || !data.TryGetProperty("attributes", out var a) || a.ValueKind != JsonValueKind.Object)
            throw new YtDlpException(L.T("این ویدیو در آپارات در دسترس نیست (حذف یا خصوصی شده است).", "This video isn't available on Aparat (removed or private)."));

        double duration = Num(a, "duration");
        var choices = new List<StreamChoice>();
        if (a.TryGetProperty("file_link_all", out var all) && all.ValueKind == JsonValueKind.Array)
            foreach (var f in all.EnumerateArray())
            {
                var profile = Str(f, "profile") ?? "";
                if (!int.TryParse(profile.TrimEnd('p', 'P'), NumberStyles.None, CultureInfo.InvariantCulture, out int height)) continue;
                if (!f.TryGetProperty("urls", out var urls) || urls.ValueKind != JsonValueKind.Array || urls.GetArrayLength() == 0) continue;
                var url = urls[0].GetString();
                if (string.IsNullOrEmpty(url)) continue;
                choices.Add(new StreamChoice
                {
                    FormatId = "aparat-" + profile, Url = url, Height = height, HasAudio = true, Codec = "H.264",
                    Kbps = duration > 0 && ParseMegabytes(Str(f, "size")) is > 0 and var mb ? mb * 8000 / duration : 0,
                });
            }
        choices = choices.OrderBy(c => c.Height).ToList();
        var pick = choices.LastOrDefault(c => maxHeight <= 0 || c.Height <= maxHeight) ?? choices.FirstOrDefault();
        var single = pick?.Url ?? Str(a, "file_link");
        if (string.IsNullOrEmpty(single))
            throw new YtDlpException(Str(a, "userOptMessage") is { Length: > 0 } msg ? msg : L.T("آپارات لینک پخشی برای این ویدیو نداد.", "Aparat didn't provide a playback link for this video."));

        return new ResolvedMedia
        {
            Id = hash,
            Title = Str(a, "title") ?? hash,
            Uploader = Str(a, "owner_username"),
            Duration = duration,
            Thumbnail = Str(a, "big_poster") ?? Str(a, "medium_poster"),
            WebpageUrl = VideoUrl(hash),
            Extractor = "Aparat",
            VideoUrl = single,
            VideoFormatId = pick?.FormatId,
            PlayingHeight = pick?.Height ?? 0,
            VideoChoices = choices,
            Heights = choices.Select(c => c.Height).OrderByDescending(h => h).ToList(),
            Headers = new Dictionary<string, string> { ["Referer"] = "https://www.aparat.com/" },
        };
    }

    /// <summary>The videos of a playlist in order (Aparat returns them all in one answer).</summary>
    public static async Task<(string Title, List<PlaylistEntry> Entries)> PlaylistAsync(string id, CancellationToken ct)
    {
        JsonDocument doc;
        try { doc = await GetAsync($"{Api}/playlist/one/playlist_id/{id}", ct); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Log.Info("aparat: request failed: " + ex.GetType().Name + ": " + ex.Message + (ex.InnerException != null ? " / " + ex.InnerException.Message : ""));
            throw new YtDlpException(L.T("اتصال به آپارات برقرار نشد (اینترنت یا فیلترشکن را بررسی کنید).", "Couldn't connect to Aparat (check the internet or your VPN)."));
        }
        using var _ = doc;
        var root = doc.RootElement;
        // {"data":null}: a playlist that was deleted or made private
        if (!root.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object)
            throw new YtDlpException(L.T("این فهرست پخش در آپارات در دسترس نیست (حذف یا خصوصی شده است).", "This playlist isn't available on Aparat (removed or private)."));
        string title = d.TryGetProperty("attributes", out var da) && da.ValueKind == JsonValueKind.Object ? Str(da, "title") ?? "" : "";
        var list = new List<PlaylistEntry>();
        if (root.TryGetProperty("included", out var inc) && inc.ValueKind == JsonValueKind.Array)
            foreach (var i in inc.EnumerateArray())
            {
                if (Str(i, "type") != "Video" || !i.TryGetProperty("attributes", out var va)) continue;
                var uid = Str(va, "uid");
                if (uid == null) continue;
                list.Add(new PlaylistEntry { Url = VideoUrl(uid), Title = Str(va, "title") ?? uid, Duration = Num(va, "duration") });
            }
        return (title, list);
    }

    /// <summary>"26.1 مگابایت" → 26.1; "1.2 گیگابایت" → 1200.</summary>
    private static double ParseMegabytes(string? text)
    {
        if (text == null || SizeRe.Match(text) is not { Success: true } m) return 0;
        if (!double.TryParse(m.Groups["n"].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return 0;
        return m.Groups["u"].Value.ToLowerInvariant() switch { "گیگ" or "gb" => n * 1000, "کیلو" or "kb" => n / 1000, _ => n };
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.ValueKind switch
        {
            JsonValueKind.Number => v.GetDouble(),
            JsonValueKind.String when double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) => x,
            _ => 0,
        } : 0;
}
