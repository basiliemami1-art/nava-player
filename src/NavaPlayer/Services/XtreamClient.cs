using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NavaPlayer.Services;

/// <summary>An Xtream Codes account (the server, user name and password IPTV services hand out).</summary>
public sealed record XtreamAccount(string Server, string User, string Password)
{
    /// <summary>"host:port", "http://host:port/", ".../player_api.php" or a get.php M3U link → "http(s)://host:port".</summary>
    public static string NormalizeServer(string s)
    {
        s = s.Trim();
        if (!s.Contains("://")) s = "http://" + s;
        if (!Uri.TryCreate(s, UriKind.Absolute, out var u)) return s.TrimEnd('/');
        return u.GetLeftPart(UriPartial.Authority);
    }

    /// <summary>An M3U link of an Xtream panel ("…/get.php?username=…&amp;password=…") as the account behind it.</summary>
    public static XtreamAccount? FromM3uLink(string url)
    {
        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u) || !u.AbsolutePath.EndsWith("get.php", StringComparison.OrdinalIgnoreCase)) return null;
        var q = System.Web.HttpUtility.ParseQueryString(u.Query);
        var user = q["username"]; var pass = q["password"];
        return string.IsNullOrEmpty(user) || string.IsNullOrEmpty(pass) ? null : new XtreamAccount(u.GetLeftPart(UriPartial.Authority), user, pass);
    }
}

public sealed record XtreamCategory(string Id, string Name);

/// <summary>A live channel, a film or a series of the account.</summary>
public sealed record XtreamItem
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Icon { get; init; }
    public string CategoryId { get; init; } = "";
    public int Number { get; init; }
    public string? EpgId { get; init; }
    /// <summary>Live: the channel keeps recordings (catch-up), for this many days.</summary>
    public int ArchiveDays { get; init; }
    public string? Extension { get; init; }
    public double Rating { get; init; }
    public string? Plot { get; init; }
    public string? Year { get; init; }
    public long Added { get; init; }
}

public sealed record XtreamEpisode(string Id, int Season, int Number, string Title, string? Extension, string? Image, string? Plot, double DurationSeconds);

public sealed record XtreamAccountInfo(bool Active, string Status, DateTime? Expires, int MaxConnections, int ActiveConnections, bool Trial,
    List<string> Formats, string? TimeZone);

public sealed class XtreamException(string message) : Exception(message);

/// <summary>
/// The Xtream Codes player API (what IPTV Smarters and every IPTV app use): live channels, films
/// and series by category, the guide (short EPG per channel, full XMLTV), and stream addresses.
/// Lists are cached on disk for some hours — big services have tens of thousands of entries.
/// </summary>
public sealed class XtreamClient(XtreamAccount account)
{
    public XtreamAccount Account { get; } = account with { Server = XtreamAccount.NormalizeServer(account.Server) };

    private string Api(string? action = null, string? extra = null) =>
        $"{Account.Server}/player_api.php?username={Uri.EscapeDataString(Account.User)}&password={Uri.EscapeDataString(Account.Password)}"
        + (action != null ? "&action=" + action : "") + (extra != null ? "&" + extra : "");

    /// <summary>The full guide of the account (XMLTV).</summary>
    public string XmltvUrl => $"{Account.Server}/xmltv.php?username={Uri.EscapeDataString(Account.User)}&password={Uri.EscapeDataString(Account.Password)}";

    public string LiveUrl(string id, string format) => $"{Account.Server}/live/{Seg(Account.User)}/{Seg(Account.Password)}/{id}.{format}";
    public string MovieUrl(string id, string? ext) => $"{Account.Server}/movie/{Seg(Account.User)}/{Seg(Account.Password)}/{id}.{ext ?? "mp4"}";
    public string EpisodeUrl(string id, string? ext) => $"{Account.Server}/series/{Seg(Account.User)}/{Seg(Account.Password)}/{id}.{ext ?? "mp4"}";

    /// <summary>A recording of a programme on a catch-up channel (server-local start time).</summary>
    public string ArchiveUrl(string id, DateTime serverLocalStart, int minutes) =>
        $"{Account.Server}/timeshift/{Seg(Account.User)}/{Seg(Account.Password)}/{minutes}/{serverLocalStart:yyyy-MM-dd:HH-mm}/{id}.ts";

    private static string Seg(string s) => Uri.EscapeDataString(s);

    private static async Task<JsonDocument> GetJsonAsync(string url, CancellationToken ct, int timeoutSeconds = 40)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
        HttpResponseMessage resp;
        try { resp = await Net.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token); }
        catch (HttpRequestException ex) { throw new XtreamException(L.T("سرور در دسترس نیست (", "The server isn't reachable (") + ex.Message + L.T("). آدرس سرور و اینترنت یا فیلترشکن را بررسی کنید.", "). Check the server address and the internet or your VPN.")); }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { throw new XtreamException(L.T("سرور پاسخ نداد (زمان انتظار تمام شد).", "The server didn't respond (timed out).")); }
        using (resp)
        {
            if ((int)resp.StatusCode is 401 or 403) throw new XtreamException(L.T("سرور نام کاربری یا رمز را نپذیرفت.", "The server didn't accept the username or password."));
            if (!resp.IsSuccessStatusCode) throw new XtreamException(L.T($"سرور پاسخ خطا داد ({(int)resp.StatusCode}).", $"The server replied with an error ({(int)resp.StatusCode})."));
            var text = await resp.Content.ReadAsStringAsync(cts.Token);
            try { return JsonDocument.Parse(text.Length == 0 ? "null" : text); }
            catch (JsonException) { throw new XtreamException(L.T("پاسخ سرور قابل خواندن نیست — آیا آدرس سرور درست است؟", "The server's reply can't be read — is the server address right?")); }
        }
    }

    // ------------------------------------------------------------ account

    public async Task<XtreamAccountInfo> LoginAsync(CancellationToken ct)
    {
        using var doc = await GetJsonAsync(Api(), ct, 25);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("user_info", out var ui) || ui.ValueKind != JsonValueKind.Object)
            throw new XtreamException(L.T("این سرور Xtream نیست یا نام کاربری و رمز اشتباه است.", "This isn't an Xtream server, or the username and password are wrong."));
        if (Str(ui, "auth") is "0" || (ui.TryGetProperty("auth", out var a) && a.ValueKind == JsonValueKind.Number && a.GetInt32() == 0))
            throw new XtreamException(L.T("نام کاربری یا رمز اشتباه است.", "The username or password is wrong."));
        var status = Str(ui, "status") ?? "";
        DateTime? exp = long.TryParse(Str(ui, "exp_date"), out var e) && e > 0 ? DateTimeOffset.FromUnixTimeSeconds(e).LocalDateTime : null;
        var formats = ui.TryGetProperty("allowed_output_formats", out var f) && f.ValueKind == JsonValueKind.Array
            ? f.EnumerateArray().Select(x => x.GetString() ?? "").Where(x => x.Length > 0).ToList() : new List<string>();
        string? tz = root.TryGetProperty("server_info", out var si) && si.ValueKind == JsonValueKind.Object ? Str(si, "timezone") : null;
        return new XtreamAccountInfo(status.Equals("Active", StringComparison.OrdinalIgnoreCase), status, exp,
            Int(ui, "max_connections"), Int(ui, "active_cons"), Str(ui, "is_trial") == "1", formats, tz);
    }

    // ------------------------------------------------------------ lists

    public Task<List<XtreamCategory>> CategoriesAsync(string kind, bool refresh, CancellationToken ct) =>
        Cached($"{kind}-cats", refresh, ct, async () =>
        {
            using var doc = await GetJsonAsync(Api($"get_{kind}_categories"), ct);
            return doc.RootElement.ValueKind != JsonValueKind.Array ? new List<XtreamCategory>()
                : doc.RootElement.EnumerateArray().Select(c => new XtreamCategory(Str(c, "category_id") ?? "", Str(c, "category_name")?.Trim() ?? "")).ToList();
        });

    /// <summary>kind: live | vod | series.</summary>
    public Task<List<XtreamItem>> ItemsAsync(string kind, bool refresh, CancellationToken ct) =>
        Cached($"{kind}-items", refresh, ct, async () =>
        {
            var action = kind switch { "live" => "get_live_streams", "vod" => "get_vod_streams", _ => "get_series" };
            using var doc = await GetJsonAsync(Api(action), ct, 120);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return new List<XtreamItem>();
            return doc.RootElement.EnumerateArray().Select(e => new XtreamItem
            {
                Id = Str(e, kind == "series" ? "series_id" : "stream_id") ?? "",
                Name = (Str(e, "name") ?? "").Trim(),
                Icon = NullIfEmpty(Str(e, kind == "series" ? "cover" : "stream_icon")),
                CategoryId = Str(e, "category_id") ?? "",
                Number = Int(e, "num"),
                EpgId = NullIfEmpty(Str(e, "epg_channel_id")),
                ArchiveDays = Str(e, "tv_archive") == "1" ? Math.Max(1, Int(e, "tv_archive_duration")) : 0,
                Extension = NullIfEmpty(Str(e, "container_extension")),
                Rating = Dbl(e, "rating"),
                Plot = NullIfEmpty(Str(e, "plot")),
                Year = NullIfEmpty(Str(e, "year") ?? Str(e, "releaseDate")?.Split('-')[0]),
                Added = long.TryParse(Str(e, kind == "series" ? "last_modified" : "added"), out var ad) ? ad : 0,
            }).Where(i => i.Id.Length > 0).ToList();
        });

    public async Task<(string Plot, string? Backdrop, List<XtreamEpisode> Episodes)> SeriesAsync(string seriesId, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(Api("get_series_info", "series_id=" + Uri.EscapeDataString(seriesId)), ct);
        var root = doc.RootElement;
        string plot = "", backdrop = "";
        if (root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object)
        {
            plot = Str(info, "plot") ?? "";
            if (info.TryGetProperty("backdrop_path", out var bp) && bp.ValueKind == JsonValueKind.Array && bp.GetArrayLength() > 0) backdrop = bp[0].GetString() ?? "";
        }
        var eps = new List<XtreamEpisode>();
        if (root.TryGetProperty("episodes", out var episodes) && episodes.ValueKind == JsonValueKind.Object)
            foreach (var season in episodes.EnumerateObject())
            {
                if (season.Value.ValueKind != JsonValueKind.Array) continue;
                foreach (var ep in season.Value.EnumerateArray())
                {
                    var epInfo = ep.TryGetProperty("info", out var ei) && ei.ValueKind == JsonValueKind.Object ? ei : default;
                    eps.Add(new XtreamEpisode(Str(ep, "id") ?? "", Int(ep, "season") is > 0 and var s ? s : int.TryParse(season.Name, out var sn) ? sn : 1,
                        Int(ep, "episode_num"), (Str(ep, "title") ?? "").Trim(), NullIfEmpty(Str(ep, "container_extension")),
                        epInfo.ValueKind == JsonValueKind.Object ? NullIfEmpty(Str(epInfo, "movie_image")) : null,
                        epInfo.ValueKind == JsonValueKind.Object ? NullIfEmpty(Str(epInfo, "plot")) : null,
                        epInfo.ValueKind == JsonValueKind.Object ? Dbl(epInfo, "duration_secs") : 0));
                }
            }
        return (plot, NullIfEmpty(backdrop), eps.Where(e => e.Id.Length > 0).OrderBy(e => e.Season).ThenBy(e => e.Number).ToList());
    }

    public async Task<(string Plot, string? Backdrop, string? Genre, string? Duration, string? Cast)> MovieInfoAsync(string id, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(Api("get_vod_info", "vod_id=" + Uri.EscapeDataString(id)), ct);
        if (!doc.RootElement.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object) return ("", null, null, null, null);
        string? backdrop = info.TryGetProperty("backdrop_path", out var bp) && bp.ValueKind == JsonValueKind.Array && bp.GetArrayLength() > 0 ? bp[0].GetString() : null;
        return (Str(info, "plot") ?? Str(info, "description") ?? "", NullIfEmpty(backdrop), NullIfEmpty(Str(info, "genre")), NullIfEmpty(Str(info, "duration")), NullIfEmpty(Str(info, "cast")));
    }

    /// <summary>A channel's next programmes straight from the panel (titles are base64).</summary>
    public async Task<List<EpgProgramme>> ShortEpgAsync(string streamId, int limit, CancellationToken ct)
    {
        using var doc = await GetJsonAsync(Api("get_short_epg", $"stream_id={Uri.EscapeDataString(streamId)}&limit={limit}"), ct, 20);
        var list = new List<EpgProgramme>();
        if (!doc.RootElement.TryGetProperty("epg_listings", out var l) || l.ValueKind != JsonValueKind.Array) return list;
        foreach (var p in l.EnumerateArray())
        {
            if (!long.TryParse(Str(p, "start_timestamp"), out var s) || !long.TryParse(Str(p, "stop_timestamp"), out var e)) continue;
            list.Add(new EpgProgramme(DateTimeOffset.FromUnixTimeSeconds(s).LocalDateTime, DateTimeOffset.FromUnixTimeSeconds(e).LocalDateTime,
                B64(Str(p, "title")), NullIfEmpty(B64(Str(p, "description")))));
        }
        return list;
    }

    // ------------------------------------------------------------ cache

    private string CacheFile(string what) => Path.Combine(AppPaths.DataDir, "iptv", "xc-" + IptvService.Hash(Account.Server + "|" + Account.User) + "-" + what + ".json");

    private async Task<List<T>> Cached<T>(string what, bool refresh, CancellationToken ct, Func<Task<List<T>>> fetch)
    {
        var file = CacheFile(what);
        if (!refresh && File.Exists(file) && DateTime.Now - File.GetLastWriteTime(file) < TimeSpan.FromHours(6))
        {
            try { return JsonSerializer.Deserialize<List<T>>(await PrivateStore.ReadAsync(file, ct)) ?? new List<T>(); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { /* refetch */ }
        }
        try
        {
            var list = await fetch();
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await PrivateStore.WriteAsync(file, JsonSerializer.Serialize(list), ct);
            return list;
        }
        catch (XtreamException) when (File.Exists(file))
        {
            Log.Info($"xtream: {what} not fetched, using the saved copy");
            return JsonSerializer.Deserialize<List<T>>(await PrivateStore.ReadAsync(file, ct)) ?? new List<T>();
        }
    }

    // ------------------------------------------------------------ JSON helpers (panels send numbers as strings and vice versa)

    private static string? Str(JsonElement e, string n) =>
        e.TryGetProperty(n, out var v) ? v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => null,
        } : null;

    private static int Int(JsonElement e, string n) => int.TryParse(Str(e, n), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : 0;
    private static double Dbl(JsonElement e, string n) => double.TryParse(Str(e, n), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string B64(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        try { return Encoding.UTF8.GetString(Convert.FromBase64String(s)).Trim(); }
        catch (FormatException) { return s; }
    }

    /// <summary>Hides account names and passwords in stream addresses (for logs).</summary>
    public static string Mask(string text) =>
        Regex.Replace(Regex.Replace(text, @"/(live|movie|series|timeshift)/[^/\s]+/[^/\s]+/", "/$1/***/***/", RegexOptions.IgnoreCase),
            @"(username|password)=[^&\s]+", "$1=***", RegexOptions.IgnoreCase);
}
