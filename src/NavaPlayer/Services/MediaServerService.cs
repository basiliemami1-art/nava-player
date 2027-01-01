using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using NavaPlayer.Playback;

namespace NavaPlayer.Services;

public sealed class MediaServerAccount
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    /// <summary>"webdav" | "jellyfin"</summary>
    public string Kind { get; set; } = "webdav";
    public string BaseUrl { get; set; } = "";
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string? AccessToken { get; set; }
    public string? UserId { get; set; }
    /// <summary>What this installation calls itself on a Jellyfin server: random, made for this one account.</summary>
    public string DeviceId { get; set; } = "";

    public string DisplayName => Name + L.Sep + (Kind == "jellyfin" ? "Jellyfin" : "WebDAV");
}

/// <summary>A subtitle on the server; the name keeps its language ("Film.fa.srt").</summary>
public sealed record ServerSubtitle(string Url, string FileName);

public sealed class ServerBrowseItem
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool IsFolder { get; init; }
    public bool IsAudio { get; init; }
    public string PathOrUrl { get; init; } = "";
    public long? SizeBytes { get; init; }
    public double DurationSeconds { get; init; }
    public double ResumeSeconds { get; init; }
    public int? Year { get; init; }
    public string? SubtitleSummary { get; init; }
    /// <summary>What to recognise the film by ("Title 2010", "Series S01E02"); null when the name says it.</summary>
    public string? NameHint { get; init; }
    public List<ServerSubtitle> Subtitles { get; } = new();

    public string Glyph => IsFolder ? "\uE8B7" : IsAudio ? "\uE8D6" : "\uE714";
    public string MetaText
    {
        get
        {
            var parts = new List<string>();
            if (Year is > 0) parts.Add(Fa.Digits(Year.Value.ToString(CultureInfo.InvariantCulture)));
            if (DurationSeconds > 0) parts.Add(Fa.Time(DurationSeconds, DurationSeconds >= 3600));
            if (SizeBytes is > 0) parts.Add(Fa.Size(SizeBytes.Value));
            if (ResumeSeconds > 15) parts.Add(L.T("ادامه از ", "Resume ") + Fa.Time(ResumeSeconds));
            if (!string.IsNullOrEmpty(SubtitleSummary)) parts.Add(SubtitleSummary!);
            return Fa.Join(parts);
        }
    }
}

/// <summary>
/// Connects Nava Player to WebDAV and Jellyfin (or Emby-compatible) servers.
/// Credentials and tokens are stored solely in <see cref="PrivateStore"/> (DPAPI per Windows user), never in links,
/// the history or the queue, and they are sent to nobody but the server they belong to: see <see cref="SendAsync"/>.
/// </summary>
public static class MediaServerService
{
    private static readonly object Sync = new();
    private static List<MediaServerAccount>? _accounts;

    public static event Action? Changed;

    private static List<MediaServerAccount> EnsureLoaded()
    {
        lock (Sync)
        {
            if (_accounts != null) return _accounts;
            try
            {
                if (File.Exists(AppPaths.MediaServersFile))
                    _accounts = PrivateStore.ReadJson<List<MediaServerAccount>>(AppPaths.MediaServersFile);
            }
            catch (Exception ex) { Log.Warn("media servers load: " + ex.Message); }
            return _accounts ??= new List<MediaServerAccount>();
        }
    }

    private static void SaveLocked()
    {
        if (_accounts == null) return;
        try { PrivateStore.Write(AppPaths.MediaServersFile, JsonSerializer.Serialize(_accounts)); }
        catch (Exception ex) { Log.Warn("media servers save: " + ex.Message); }
    }

    public static List<MediaServerAccount> Accounts()
    {
        lock (Sync)
        {
            return EnsureLoaded().Select(Clone).ToList();
        }
    }

    public static MediaServerAccount SaveAccount(MediaServerAccount account)
    {
        account.BaseUrl = NormalizeBaseUrl(account.BaseUrl);
        if (string.IsNullOrWhiteSpace(account.Name))
        {
            try { account.Name = new Uri(account.BaseUrl).Host; }
            catch { account.Name = account.Kind == "jellyfin" ? "Jellyfin" : "WebDAV"; }
        }
        lock (Sync)
        {
            var list = EnsureLoaded();
            int idx = list.FindIndex(a => a.Id == account.Id);
            if (idx >= 0) list[idx] = Clone(account);
            else list.Add(Clone(account));
            SaveLocked();
        }
        Changed?.Invoke();
        return account;
    }

    public static void RemoveAccount(string id)
    {
        bool removed;
        lock (Sync)
        {
            removed = EnsureLoaded().RemoveAll(a => a.Id == id) > 0;
            if (removed) SaveLocked();
        }
        if (removed) Changed?.Invoke();
    }

    public static string NormalizeBaseUrl(string url)
    {
        url = (url ?? "").Trim();
        if (url.Length == 0) return "";
        if (!url.Contains("://", StringComparison.Ordinal)) url = "http://" + url;
        return url.TrimEnd('/');
    }

    /// <summary>Lets the checks read the accounts from disk again.</summary>
    internal static void Reload() { lock (Sync) _accounts = null; }

    // ================================================================== requests

    // redirects are followed by hand: a password or token must not travel on to another computer
    private static readonly Lazy<HttpClient> Http = new(() =>
    {
        var client = new HttpClient(new SocketsHttpHandler
        {
            AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(3), ConnectTimeout = TimeSpan.FromSeconds(8), UseProxy = true, Proxy = Net.DynamicProxy,
        }) { Timeout = TimeSpan.FromSeconds(40), MaxResponseContentBufferSize = 32 * 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("NavaPlayer/" + AppUpdate.Current);
        return client;
    });

    /// <summary>The same server: same name and port, or its https side (never from https back to http).</summary>
    internal static bool SameServer(Uri a, Uri b) =>
        a.Host.Equals(b.Host, StringComparison.OrdinalIgnoreCase) &&
        (a.Scheme == b.Scheme && a.Port == b.Port || a.Scheme == "http" && b.Scheme == "https" && (a.IsDefaultPort == b.IsDefaultPort || b.IsDefaultPort));

    /// <summary>Sends a request, going along with redirects inside the same server; one to another server is an error that names it.</summary>
    private static async Task<HttpResponseMessage> SendAsync(Uri uri, Func<Uri, HttpRequestMessage> make, HttpCompletionOption option, CancellationToken ct)
    {
        for (int hop = 0; ; hop++)
        {
            using var request = make(uri);
            var response = await Http.Value.SendAsync(request, option, ct).ConfigureAwait(false);
            if (Redirect(uri, response) is not { } next) return response;
            response.Dispose();
            if (hop >= 5) throw new InvalidOperationException(L.T("سرور مدام به نشانی دیگری می‌فرستد. نشانی را بررسی کنید.", "The server keeps redirecting. Check the address."));
            if (!SameServer(uri, next))
                throw new InvalidOperationException(L.T("این سرور به نشانی دیگری می‌فرستد: ", "This server sends you to another address: ") + Fa.Ltr(next.GetLeftPart(UriPartial.Authority)) +
                    L.T(". اگر مال خودتان است، همان را وارد کنید. نام کاربری و رمز برایش فرستاده نشد.", ". If it is yours, enter that one instead. Your name and password were not sent to it."));
            uri = next;
        }
    }

    private static Uri? Redirect(Uri from, HttpResponseMessage response) =>
        (int)response.StatusCode is 301 or 302 or 303 or 307 or 308 && response.Headers.Location is { } to ? new Uri(from, to) : null;

    /// <summary>What went wrong, in words that say what to look at.</summary>
    internal static string Explain(Exception ex) => ex switch
    {
        InvalidOperationException => ex.Message,
        HttpRequestException { StatusCode: HttpStatusCode.Forbidden } => L.T("سرور اجازهٔ دیدن این بخش را به این کاربر نمی‌دهد.", "The server doesn't let this user see that."),
        HttpRequestException { StatusCode: HttpStatusCode.NotFound } => L.T("چیزی در این نشانی نیست. مسیر بعد از نام سرور را بررسی کنید.", "There is nothing at this address. Check the path after the server's name."),
        HttpRequestException { StatusCode: HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented } => L.T("این نشانی WebDAV نیست.", "This address isn't a WebDAV one."),
        HttpRequestException { StatusCode: { } code } => L.T("سرور خطا داد: ", "The server answered with an error: ") + Fa.Num((int)code),
        HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError } => L.T("سروری با این نام پیدا نشد.", "No server with this name was found."),
        HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => L.T("گواهی امنیتی این سرور پذیرفته نشد.", "This server's security certificate wasn't accepted."),
        HttpRequestException or TaskCanceledException => L.T("سرور جواب نداد. روشن بودنش، نشانی و شمارهٔ پورت را بررسی کنید.", "The server didn't answer. Check that it is on, and the address and port."),
        JsonException or System.Xml.XmlException => L.T("جواب این نشانی از چنین سروری نیست. نوع سرور و نشانی را بررسی کنید.", "This address doesn't answer like such a server. Check the type and the address."),
        _ => ex.Message,
    };

    public static Dictionary<string, string> BuildAuthHeaders(MediaServerAccount acc)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (acc.Kind == "webdav")
        {
            if (!string.IsNullOrEmpty(acc.Username) || !string.IsNullOrEmpty(acc.Password))
            {
                var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{acc.Username}:{acc.Password}"));
                headers["Authorization"] = "Basic " + token;
            }
        }
        else if (acc.Kind == "jellyfin")
        {
            if (!string.IsNullOrEmpty(acc.AccessToken))
            {
                headers["Authorization"] = JellyfinAuthHeader(acc); // current servers
                headers["X-Emby-Token"] = acc.AccessToken;     // Emby and older Jellyfin
            }
        }
        return headers;
    }

    public static PlaylistItem ToPlaylistItem(MediaServerAccount acc, ServerBrowseItem item)
    {
        var pi = PlaylistItem.FromUrl(item.PathOrUrl, item.Name, item.DurationSeconds);
        pi.DirectStream = true;
        pi.NameHint = item.NameHint ?? item.Name;
        pi.Headers = BuildAuthHeaders(acc);
        if (item.Subtitles.Count > 0) pi.ServerSubtitles = item.Subtitles.ToList();
        return pi;
    }

    /// <summary>The account whose server (and folder, for WebDAV) an address lies on.</summary>
    internal static MediaServerAccount? AccountFor(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")) return null;
        return Accounts().Where(a => Uri.TryCreate(a.BaseUrl, UriKind.Absolute, out var home) && SameServer(home, uri) &&
                (uri.AbsolutePath + "/").StartsWith(home.AbsolutePath.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(a => a.BaseUrl.Length).FirstOrDefault();
    }

    /// <summary>
    /// Gets an item of a server ready to open: its headers (an item from the history or the saved queue carries none), a new
    /// token when the old one has run out, and its subtitles. A file the server hands over to another host (a cloud drive
    /// behind WebDAV) is opened there directly, without the server's password.
    /// </summary>
    public static async Task PrepareAsync(PlaylistItem item, CancellationToken ct)
    {
        if (item.Kind != MediaKind.Url || item.Channel != null || item.Resolved != null || AccountFor(item.Source) is not { } acc) return;
        item.DirectStream = true;
        item.Headers = BuildAuthHeaders(acc);
        item.RedirectedUrl = null;
        // a Jellyfin address says nothing about the film: its name comes from the history
        if (acc.Kind == "jellyfin" && item.Title is "stream" or "" && HistoryService.Find(item.Source) is { Title.Length: > 0 } past) item.Title = past.Title;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var (status, elsewhere) = await ProbeAsync(new Uri(item.Source), item.Headers, limit.Token);
            if (status == HttpStatusCode.Unauthorized && acc.Kind == "jellyfin" && acc.Username.Length > 0)
            {
                await AuthenticateJellyfinAsync(acc, limit.Token);
                SaveAccount(acc);
                item.Headers = BuildAuthHeaders(acc);
                (_, elsewhere) = await ProbeAsync(new Uri(item.Source), item.Headers, limit.Token);
            }
            item.RedirectedUrl = elsewhere;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception ex) { Log.Info("server item: " + ex.GetType().Name); } // the player itself reports what it can't open
        if (item.ServerSubtitles is { Count: > 0 } subs && item.AttachedSubtitles.Count == 0)
            item.AttachedSubtitles.AddRange(await DownloadSubtitlesAsync(acc, subs, ct));
    }

    /// <summary>Asks for the first byte: the answer's status, and the address when the file really lies on another host.</summary>
    private static async Task<(HttpStatusCode Status, string? Elsewhere)> ProbeAsync(Uri uri, IReadOnlyDictionary<string, string> headers, CancellationToken ct)
    {
        for (int hop = 0; hop < 5; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            foreach (var (k, v) in headers) request.Headers.TryAddWithoutValidation(k, v);
            using var response = await Http.Value.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (Redirect(uri, response) is not { } next) return (response.StatusCode, null);
            if (!SameServer(uri, next)) return (response.StatusCode, next.AbsoluteUri);
            uri = next;
        }
        return (HttpStatusCode.LoopDetected, null);
    }

    // ================================================================== Jellyfin

    private static string JellyfinAuthHeader(MediaServerAccount acc, bool token = true)
    {
        if (acc.DeviceId.Length == 0) acc.DeviceId = Guid.NewGuid().ToString("N");
        var h = $"MediaBrowser Client=\"Nava Player\", Device=\"Windows PC\", DeviceId=\"{acc.DeviceId}\", Version=\"{AppUpdate.Current}\"";
        if (token && !string.IsNullOrEmpty(acc.AccessToken)) h += $", Token=\"{acc.AccessToken}\"";
        return h;
    }

    private static HttpRequestMessage JellyfinRequest(MediaServerAccount acc, HttpMethod method, Uri uri, bool token = true)
    {
        var request = new HttpRequestMessage(method, uri);
        var header = JellyfinAuthHeader(acc, token);
        request.Headers.TryAddWithoutValidation("Authorization", header);
        request.Headers.TryAddWithoutValidation("X-Emby-Authorization", header);
        if (token && !string.IsNullOrEmpty(acc.AccessToken)) request.Headers.TryAddWithoutValidation("X-Emby-Token", acc.AccessToken);
        return request;
    }

    private static Uri Address(string url, string kind) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.Host.Length > 0 ? uri
            : throw new InvalidOperationException(L.T($"نشانی {kind} درست نیست.", $"The {kind} address isn't valid."));

    public static async Task AuthenticateJellyfinAsync(MediaServerAccount acc, CancellationToken ct)
    {
        var baseUrl = NormalizeBaseUrl(acc.BaseUrl);
        if (baseUrl.Length == 0) throw new InvalidOperationException(L.T("نشانی سرور وارد نشده است.", "Server URL is empty."));
        acc.BaseUrl = baseUrl;

        var payload = JsonSerializer.Serialize(new { Username = acc.Username, Pw = acc.Password });
        using var res = await SendAsync(Address(baseUrl + "/Users/AuthenticateByName", "Jellyfin"), uri =>
        {
            var req = JellyfinRequest(acc, HttpMethod.Post, uri, token: false);
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");
            return req;
        }, HttpCompletionOption.ResponseContentRead, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException(L.T("نام کاربری یا رمز عبور Jellyfin نادرست است.", "Invalid Jellyfin username or password."));
        res.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        acc.AccessToken = root.TryGetProperty("AccessToken", out var at) ? at.GetString() : null;
        acc.UserId = root.TryGetProperty("User", out var u) && u.TryGetProperty("Id", out var id) ? id.GetString() : null;
        if (string.IsNullOrEmpty(acc.AccessToken) || string.IsNullOrEmpty(acc.UserId))
            throw new InvalidOperationException(L.T("پاسخ سرور Jellyfin معتبر نبود.", "Unexpected Jellyfin response."));
    }

    public static Task<List<ServerBrowseItem>> BrowseJellyfinAsync(MediaServerAccount acc, string? parentId, string? searchQuery, CancellationToken ct) =>
        BrowseJellyfinAsync(acc, parentId, searchQuery, renewed: false, ct);

    private static async Task<List<ServerBrowseItem>> BrowseJellyfinAsync(MediaServerAccount acc, string? parentId, string? searchQuery, bool renewed, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(acc.AccessToken) || string.IsNullOrEmpty(acc.UserId))
        {
            await AuthenticateJellyfinAsync(acc, ct);
            SaveAccount(acc);
            renewed = true;
        }

        var baseUrl = NormalizeBaseUrl(acc.BaseUrl);
        string endpoint;
        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            endpoint = $"{baseUrl}/Users/{acc.UserId}/Items?Recursive=true&SearchTerm={Uri.EscapeDataString(searchQuery.Trim())}&IncludeItemTypes=Movie,Series,Episode,Audio,Video,MusicAlbum&Fields=MediaSources,RunTimeTicks,ProductionYear&Limit=150";
        }
        else if (string.IsNullOrEmpty(parentId))
        {
            endpoint = $"{baseUrl}/Users/{acc.UserId}/Views";
        }
        else
        {
            endpoint = $"{baseUrl}/Users/{acc.UserId}/Items?ParentId={Uri.EscapeDataString(parentId)}&Fields=MediaSources,RunTimeTicks,ProductionYear&SortBy=ParentIndexNumber,IndexNumber,SortName&SortOrder=Ascending";
        }

        using var res = await SendAsync(Address(endpoint, "Jellyfin"), uri => JellyfinRequest(acc, HttpMethod.Get, uri), HttpCompletionOption.ResponseContentRead, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
        {
            // the token has run out: sign in again, once. A server that refuses the new one too refuses for another reason.
            if (renewed || string.IsNullOrEmpty(acc.Username))
                throw new InvalidOperationException(L.T("سرور این کاربر را نمی‌پذیرد. نام و رمز را از منوی کنار نام سرور بررسی کنید.", "The server doesn't accept this user. Check the name and password from the menu next to the server's name."));
            await AuthenticateJellyfinAsync(acc, ct);
            SaveAccount(acc);
            return await BrowseJellyfinAsync(acc, parentId, searchQuery, renewed: true, ct);
        }
        res.EnsureSuccessStatusCode();

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        var list = new List<ServerBrowseItem>();
        if (!doc.RootElement.TryGetProperty("Items", out var items) || items.ValueKind != JsonValueKind.Array)
            return list;

        foreach (var el in items.EnumerateArray())
        {
            var id = el.TryGetProperty("Id", out var idEl) ? idEl.GetString() ?? "" : "";
            if (id.Length == 0) continue;
            var name = el.TryGetProperty("Name", out var nEl) ? nEl.GetString() ?? id : id;
            var type = el.TryGetProperty("Type", out var tEl) ? tEl.GetString() ?? "" : "";
            bool isFolder = (el.TryGetProperty("IsFolder", out var fEl) && fEl.ValueKind == JsonValueKind.True)
                            || type is "Series" or "Season" or "BoxSet" or "CollectionFolder" or "Folder" or "MusicAlbum" or "MusicArtist" or "UserView";
            bool isAudio = type == "Audio";
            string? hint = type == "Movie" && el.TryGetProperty("ProductionYear", out var made) && made.ValueKind == JsonValueKind.Number ? $"{name} {made.GetInt32()}" : null;

            if (type == "Episode")
            {
                int? sNum = el.TryGetProperty("ParentIndexNumber", out var sn) && sn.ValueKind == JsonValueKind.Number ? sn.GetInt32() : null;
                int? eNum = el.TryGetProperty("IndexNumber", out var en) && en.ValueKind == JsonValueKind.Number ? en.GetInt32() : null;
                var seriesName = el.TryGetProperty("SeriesName", out var srn) ? srn.GetString() : null;
                if (!string.IsNullOrEmpty(seriesName) && sNum != null && eNum != null) hint = $"{seriesName} S{sNum:00}E{eNum:00}";
                var prefix = sNum != null && eNum != null ? $"S{sNum:00}E{eNum:00} · " : eNum != null ? $"E{eNum:00} · " : "";
                name = (!string.IsNullOrEmpty(seriesName) && !string.IsNullOrWhiteSpace(searchQuery) ? seriesName + " — " : "") + prefix + name;
            }

            double dur = el.TryGetProperty("RunTimeTicks", out var rt) && rt.ValueKind == JsonValueKind.Number ? rt.GetInt64() / 10_000_000.0 : 0;
            double resume = el.TryGetProperty("UserData", out var ud) && ud.TryGetProperty("PlaybackPositionTicks", out var pt) && pt.ValueKind == JsonValueKind.Number
                ? pt.GetInt64() / 10_000_000.0 : 0;
            int? year = el.TryGetProperty("ProductionYear", out var yr) && yr.ValueKind == JsonValueKind.Number ? yr.GetInt32() : null;

            long? size = null;
            string? mediaSourceId = id;
            var subs = new List<ServerSubtitle>();
            if (!isFolder && el.TryGetProperty("MediaSources", out var msArr) && msArr.ValueKind == JsonValueKind.Array && msArr.GetArrayLength() > 0)
            {
                var ms = msArr[0];
                if (ms.TryGetProperty("Id", out var msid) && msid.ValueKind == JsonValueKind.String) mediaSourceId = msid.GetString() ?? id;
                if (ms.TryGetProperty("Size", out var sz) && sz.ValueKind == JsonValueKind.Number) size = sz.GetInt64();
                if (ms.TryGetProperty("MediaStreams", out var streams) && streams.ValueKind == JsonValueKind.Array)
                {
                    foreach (var st in streams.EnumerateArray())
                    {
                        var stType = st.TryGetProperty("Type", out var stt) ? stt.GetString() : null;
                        bool isText = st.TryGetProperty("IsTextSubtitleStream", out var its) && its.ValueKind == JsonValueKind.True;
                        int idx = st.TryGetProperty("Index", out var ix) && ix.ValueKind == JsonValueKind.Number ? ix.GetInt32() : -1;
                        if (stType == "Subtitle" && isText && idx >= 0)
                        {
                            var lang = st.TryGetProperty("Language", out var lg) && lg.ValueKind == JsonValueKind.String ? lg.GetString() : null;
                            subs.Add(new ServerSubtitle($"{baseUrl}/Videos/{id}/{mediaSourceId}/Subtitles/{idx}/Stream.srt", name + (string.IsNullOrEmpty(lang) ? "" : "." + lang) + ".srt"));
                        }
                    }
                }
            }

            string streamUrl = isFolder ? id
                : isAudio ? $"{baseUrl}/Audio/{id}/stream?static=true&mediaSourceId={Uri.EscapeDataString(mediaSourceId!)}"
                : $"{baseUrl}/Videos/{id}/stream?static=true&mediaSourceId={Uri.EscapeDataString(mediaSourceId!)}";

            var item = new ServerBrowseItem
            {
                Id = id,
                Name = name,
                IsFolder = isFolder,
                IsAudio = isAudio,
                PathOrUrl = streamUrl,
                SizeBytes = size,
                DurationSeconds = dur,
                ResumeSeconds = resume,
                Year = year,
                NameHint = hint,
                SubtitleSummary = subs.Count > 0 ? L.T("زیرنویس ✓", "Subtitles ✓") : null,
            };
            item.Subtitles.AddRange(subs);
            list.Add(item);
        }
        return list;
    }

    // ================================================================== WebDAV

    public static async Task<List<ServerBrowseItem>> BrowseWebDavAsync(MediaServerAccount acc, string? folderUrl, CancellationToken ct)
    {
        var baseUrl = NormalizeBaseUrl(acc.BaseUrl);
        if (baseUrl.Length == 0) throw new InvalidOperationException(L.T("نشانی WebDAV وارد نشده است.", "WebDAV URL is empty."));
        var target = string.IsNullOrEmpty(folderUrl) ? baseUrl + "/" : (folderUrl.EndsWith('/') ? folderUrl : folderUrl + "/");
        var targetUri = Address(target, "WebDAV");
        var auth = BuildAuthHeaders(acc);
        const string propBody = "<?xml version=\"1.0\" encoding=\"utf-8\"?><d:propfind xmlns:d=\"DAV:\"><d:prop><d:displayname/><d:resourcetype/><d:getcontentlength/><d:getcontenttype/></d:prop></d:propfind>";
        using var res = await SendAsync(targetUri, uri =>
        {
            var req = new HttpRequestMessage(new HttpMethod("PROPFIND"), uri) { Content = new StringContent(propBody, Encoding.UTF8, "application/xml") };
            req.Headers.TryAddWithoutValidation("Depth", "1");
            foreach (var (k, v) in auth) req.Headers.TryAddWithoutValidation(k, v);
            targetUri = uri;
            return req;
        }, HttpCompletionOption.ResponseContentRead, ct);
        if (res.StatusCode == HttpStatusCode.Unauthorized)
            throw new InvalidOperationException(res.Headers.WwwAuthenticate.Count > 0 && res.Headers.WwwAuthenticate.All(w => !w.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
                ? L.T("این سرور ورود سادهٔ نام و رمز (Basic) را نمی‌پذیرد. آن را در تنظیمات WebDAV سرور روشن کنید.", "This server doesn't take a plain name and password (Basic). Turn that on in its WebDAV settings.")
                : L.T("نام کاربری یا رمز عبور WebDAV نادرست است.", "Invalid WebDAV credentials."));
        res.EnsureSuccessStatusCode();

        var xmlText = await res.Content.ReadAsStringAsync(ct);
        return ParseWebDavMultiStatus(xmlText, targetUri);
    }

    /// <summary>
    /// A listed address, always on the server that was asked: only its path counts. A listing that names another host (a
    /// badly set-up proxy, or a trap) so never gets the password sent there, and still works in the first case.
    /// </summary>
    internal static Uri? OnServer(Uri folder, string href)
    {
        if (!Uri.TryCreate(folder, href, out var any) || any.Scheme is not ("http" or "https")) return null;
        return new Uri(folder.GetLeftPart(UriPartial.Authority) + any.PathAndQuery);
    }

    public static List<ServerBrowseItem> ParseWebDavMultiStatus(string xmlText, Uri requestedFolderUri)
    {
        using var reader = System.Xml.XmlReader.Create(new StringReader(xmlText), new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null });
        var doc = XDocument.Load(reader);
        var folders = new List<ServerBrowseItem>();
        var files = new List<(string Name, string Url, long? Size, string Ext)>();
        var subFiles = new Dictionary<string, List<ServerSubtitle>>(StringComparer.OrdinalIgnoreCase);

        static bool Known(string name) => Path.GetExtension(name) is { Length: > 1 } e && (PlayerViewModel.MediaExtensions.Contains(e) || PlayerViewModel.SubtitleExtensions.Contains(e));
        string reqPath = Uri.UnescapeDataString(requestedFolderUri.AbsolutePath).TrimEnd('/');

        foreach (var resp in doc.Descendants().Where(e => e.Name.LocalName == "response"))
        {
            var href = resp.Elements().FirstOrDefault(e => e.Name.LocalName == "href")?.Value?.Trim();
            if (string.IsNullOrEmpty(href)) continue;

            if (OnServer(requestedFolderUri, href) is not { } itemUri) continue;

            string itemPath = Uri.UnescapeDataString(itemUri.AbsolutePath).TrimEnd('/');
            if (string.Equals(itemPath, reqPath, StringComparison.OrdinalIgnoreCase))
                continue; // skip the directory itself

            var prop = resp.Descendants().FirstOrDefault(e => e.Name.LocalName == "prop");
            bool isCollection = prop?.Descendants().Any(e => e.Name.LocalName == "collection") == true || href.EndsWith('/');
            var displayName = prop?.Elements().FirstOrDefault(e => e.Name.LocalName == "displayname")?.Value?.Trim();
            if (string.IsNullOrEmpty(displayName))
                displayName = Path.GetFileName(itemPath);
            // some servers show a title there instead of the file's name
            if (!isCollection && !Known(displayName) && Known(Path.GetFileName(itemPath))) displayName = Path.GetFileName(itemPath);
            if (string.IsNullOrEmpty(displayName) || displayName.StartsWith('.')) continue;

            if (isCollection)
            {
                var dirUrl = itemUri.AbsoluteUri;
                if (!dirUrl.EndsWith('/')) dirUrl += "/";
                folders.Add(new ServerBrowseItem
                {
                    Id = dirUrl,
                    Name = displayName,
                    IsFolder = true,
                    PathOrUrl = dirUrl,
                });
                continue;
            }

            var ext = Path.GetExtension(displayName);
            if (PlayerViewModel.SubtitleExtensions.Contains(ext))
            {
                var stem = Path.GetFileNameWithoutExtension(displayName);
                // "Film.fa.srt" goes with Film, "Show.01.srt" with Show.01
                var baseStem = Path.GetExtension(stem) is { Length: >= 2 and <= 4 } ? Path.GetFileNameWithoutExtension(stem) : stem;
                foreach (var key in new[] { stem, baseStem }.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!subFiles.TryGetValue(key, out var sl)) subFiles[key] = sl = new List<ServerSubtitle>();
                    sl.Add(new ServerSubtitle(itemUri.AbsoluteUri, displayName));
                }
                continue;
            }
            if (!PlayerViewModel.MediaExtensions.Contains(ext)) continue;

            long? size = null;
            var lenStr = prop?.Elements().FirstOrDefault(e => e.Name.LocalName == "getcontentlength")?.Value?.Trim();
            if (long.TryParse(lenStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsedLen) && parsedLen > 0)
                size = parsedLen;

            files.Add((displayName, itemUri.AbsoluteUri, size, ext));
        }

        var result = new List<ServerBrowseItem>();
        result.AddRange(folders.OrderBy(f => f.Name, NaturalComparer.Instance));

        foreach (var f in files.OrderBy(x => x.Name, NaturalComparer.Instance))
        {
            var stem = Path.GetFileNameWithoutExtension(f.Name);
            subFiles.TryGetValue(stem, out var matchedSubs);
            var item = new ServerBrowseItem
            {
                Id = f.Url,
                Name = stem,
                IsFolder = false,
                IsAudio = PlayerViewModel.IsAudioFile(f.Name),
                PathOrUrl = f.Url,
                SizeBytes = f.Size,
                SubtitleSummary = matchedSubs is { Count: > 0 } ? L.T("زیرنویس کنار فایل ✓", "Sidecar subtitles ✓") : null,
            };
            if (matchedSubs != null) item.Subtitles.AddRange(matchedSubs);
            result.Add(item);
        }
        return result;
    }

    /// <summary>
    /// Copies an item's subtitles into the cache, where the player and the translation can read them. Each keeps its name
    /// (and so its language) in a folder of its own.
    /// </summary>
    internal static async Task<List<string>> DownloadSubtitlesAsync(MediaServerAccount acc, IEnumerable<ServerSubtitle> subtitles, CancellationToken ct)
    {
        var headers = BuildAuthHeaders(acc);
        var saved = await Task.WhenAll(subtitles.Take(8).Select(async sub =>
        {
            try
            {
                var name = string.Concat(sub.FileName.Split(Path.GetInvalidFileNameChars()));
                if (name.Length > 120) name = name[^120..];
                if (!PlayerViewModel.SubtitleExtensions.Contains(Path.GetExtension(name))) name += ".srt";
                var dir = Path.Combine(AppPaths.CacheDir, "server-subs", Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sub.Url)))[..16]);
                var file = Path.Combine(dir, name);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                using var res = await SendAsync(new Uri(sub.Url), uri =>
                {
                    var req = new HttpRequestMessage(HttpMethod.Get, uri);
                    foreach (var (k, v) in headers) req.Headers.TryAddWithoutValidation(k, v);
                    return req;
                }, HttpCompletionOption.ResponseContentRead, limit.Token);
                if (!res.IsSuccessStatusCode) return null;
                var bytes = await res.Content.ReadAsByteArrayAsync(limit.Token);
                Directory.CreateDirectory(dir);
                await File.WriteAllBytesAsync(file, bytes, limit.Token);
                return file;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Log.Info("server subtitle: " + ex.GetType().Name); return null; }
        }));
        return saved.OfType<string>().ToList();
    }

    private static MediaServerAccount Clone(MediaServerAccount a) => new()
    {
        Id = a.Id,
        Name = a.Name,
        Kind = a.Kind,
        BaseUrl = a.BaseUrl,
        Username = a.Username,
        Password = a.Password,
        AccessToken = a.AccessToken,
        UserId = a.UserId,
        DeviceId = a.DeviceId,
    };
}
