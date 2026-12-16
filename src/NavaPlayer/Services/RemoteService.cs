using System.IO;

using System.Net;

using System.Net.NetworkInformation;

using System.Net.Sockets;

using System.Security.Cryptography;

using System.Text;

using System.Text.Json;

using System.Windows;

using NavaPlayer.Playback;



namespace NavaPlayer.Services;



/// <summary>

/// Phone remote: a tiny HTTP server on the local network that serves one page (<see cref="RemotePage"/>)

/// and a JSON API behind it. Nothing to install on the phone — it scans the QR code and gets the page.

/// Only private-network clients are answered, the API needs the pairing key carried in the QR link,

/// and requests must address the PC by IP (a web page on some domain can't reach it via DNS rebinding).

/// Plain sockets rather than HttpListener: that one needs an admin URL reservation for LAN addresses.

/// </summary>

public static class RemoteService

{

    private static TcpListener? _listener;

    private static CancellationTokenSource? _cts;

    private static MainWindow? _window;



    public static bool IsRunning => _listener != null;

    public static string? LastError { get; private set; }

    /// <summary>Started/stopped/key changed — the settings card and the QR popup refresh.</summary>

    public static event Action? Changed;

    /// <summary>Last time a phone talked to us (for "connected" in the UI).</summary>

    public static DateTime LastSeen { get; private set; }



    public static int Port => SettingsService.Current.RemotePort is > 1024 and < 65536 and var p ? p : 8765;



    public static string Key

    {

        get

        {

            var k = SettingsService.Current.RemoteKey;

            if (k.Length == 43) return k;

            k = NewKey();

            SettingsService.Current.RemoteKey = k;

            SettingsService.Save(notify: false);

            return k;

        }

    }



    private static string NewKey() =>

        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');



    public static void Attach(MainWindow window)

    {

        _window = window;

        if (SettingsService.Current.RemoteEnabled) Start();

    }



    public static bool Start()

    {

        if (_listener != null) return true;

        try

        {

            _ = Key;

            var l = new TcpListener(IPAddress.Any, Port);

            l.Start();

            _listener = l;

            _cts = new CancellationTokenSource();

            LastError = null;

            _ = AcceptLoopAsync(l, _cts.Token);

            Log.Info($"remote: listening on port {Port} ({string.Join(", ", Addresses())})");

        }

        catch (Exception ex)

        {

            LastError = ex is SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse }

                ? L.T($"درگاه {Fa.Digits(Port.ToString())} را برنامهٔ دیگری گرفته است.", $"Port {Fa.Digits(Port.ToString())} is taken by another program.")

                : L.T("راه‌اندازی ممکن نشد: ", "It couldn't start: ") + ex.Message;

            Log.Warn("remote: start failed: " + ex.Message);

            _listener = null;

        }

        Changed?.Invoke();

        return _listener != null;

    }



    public static void Stop()

    {

        LastSeen = default;
        _cts?.Cancel();

        try { _listener?.Stop(); } catch { /* ignore */ }

        _listener = null;

        Changed?.Invoke();

    }



    public static void SetEnabled(bool on)

    {

        SettingsService.Current.RemoteEnabled = on;

        SettingsService.Save(notify: false);

        if (on) Start(); else Stop();

    }



    /// <summary>A new key: phones paired with the old link stop working.</summary>

    public static void RegenerateKey()

    {

        LastSeen = default;
        SettingsService.Current.RemoteKey = NewKey();

        SettingsService.Save(notify: false);

        Changed?.Invoke();

    }



    /// <summary>IPv4 addresses of connected, non-virtual adapters that have a gateway (Wi-Fi / Ethernet first).</summary>

    public static List<string> Addresses()

    {

        var list = new List<(string Ip, int Rank)>();

        try

        {

            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())

            {

                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var desc = (ni.Description + " " + ni.Name).ToLowerInvariant();

                if (desc.Contains("virtual") || desc.Contains("vethernet") || desc.Contains("hyper-v") || desc.Contains("vmware")

                    || desc.Contains("virtualbox") || desc.Contains("wsl") || desc.Contains("tap-") || desc.Contains("wintun")

                    || desc.Contains("wireguard") || desc.Contains("loopback") || desc.Contains("bluetooth")) continue;

                var props = ni.GetIPProperties();

                bool gateway = props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));

                foreach (var ua in props.UnicastAddresses)

                {

                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork || !IsPrivate(ua.Address) || IPAddress.IsLoopback(ua.Address)) continue;

                    int rank = (gateway ? 0 : 10) + (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 0 : ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 1 : 5);

                    list.Add((ua.Address.ToString(), rank));

                }

            }

        }

        catch (Exception ex) { Log.Warn("remote: adapter scan failed: " + ex.Message); }

        return list.OrderBy(a => a.Rank).Select(a => a.Ip).Distinct().ToList();

    }



    public static string? Url => Addresses().FirstOrDefault() is { } ip ? $"http://{ip}:{Port}/#k={Key}" : null;



    private static bool IsPrivate(IPAddress ip)

    {

        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        if (IPAddress.IsLoopback(ip)) return true;

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)

            return ip.IsIPv6LinkLocal || ip.IsIPv6UniqueLocal || ip.IsIPv6SiteLocal;

        var b = ip.GetAddressBytes();

        return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);

    }



    // ------------------------------------------------------------------ HTTP



    private static readonly SemaphoreSlim Clients = new(24, 24);

    private static async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)

    {

        while (!ct.IsCancellationRequested)

        {

            TcpClient client;

            try { client = await listener.AcceptTcpClientAsync(ct); }

            catch (OperationCanceledException) { return; }

            catch (ObjectDisposedException) { return; }

            catch (SocketException ex) { Log.Warn("remote: accept failed: " + ex.Message); await Task.Delay(500, CancellationToken.None); continue; }

            if (!Clients.Wait(0)) { client.Dispose(); continue; }
            _ = Task.Run(async () => { try { await HandleAsync(client, ct); } finally { Clients.Release(); } });

        }

    }



    private sealed record Request(string Method, string Path, Dictionary<string, string> Query, Dictionary<string, string> Headers, byte[] Body);



    private static async Task HandleAsync(TcpClient client, CancellationToken stop)

    {

        using var _ = client;

        try

        {

            if (client.Client.RemoteEndPoint is not IPEndPoint ep || !IsPrivate(ep.Address) ||
                client.Client.LocalEndPoint is not IPEndPoint local || !IsPrivate(local.Address)) return;

            client.ReceiveTimeout = 10000;

            client.SendTimeout = 10000;

            var stream = client.GetStream();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));

            var req = await ReadRequestAsync(stream, timeout.Token);

            if (req == null) return;

            var (status, type, body, cache) = await RouteAsync(req, local, timeout.Token);

            await WriteResponseAsync(stream, status, type, body, cache, timeout.Token);

        }

        catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException) { /* client went away */ }

        catch (Exception ex) { Log.Warn("remote: request failed: " + ex.Message); }

    }



    private static async Task<Request?> ReadRequestAsync(NetworkStream stream, CancellationToken ct)

    {

        var buf = new byte[16384];

        int len = 0, headerEnd = -1;

        while (headerEnd < 0)

        {

            if (len == buf.Length) return null;

            int n = await stream.ReadAsync(buf.AsMemory(len), ct);

            if (n == 0) return null;

            len += n;

            for (int i = Math.Max(0, len - n - 3); i + 3 < len; i++)

                if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n') { headerEnd = i; break; }

        }

        var head = Encoding.ASCII.GetString(buf, 0, headerEnd).Split("\r\n");

        var first = head[0].Split(' ');

        if (first.Length < 2) return null;

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in head.Skip(1))

        {

            int c = line.IndexOf(':');

            if (c > 0) headers[line[..c].Trim()] = line[(c + 1)..].Trim();

        }

        int contentLength = 0;
        if (headers.ContainsKey("Transfer-Encoding") ||
            (headers.TryGetValue("Content-Length", out var cl) &&
             (!int.TryParse(cl, out contentLength) || contentLength is < 0 or > 16384))) return null;
        var body = new byte[contentLength];

        int have = Math.Min(contentLength, len - headerEnd - 4);

        Array.Copy(buf, headerEnd + 4, body, 0, have);

        while (have < contentLength)

        {

            int n = await stream.ReadAsync(body.AsMemory(have), ct);

            if (n == 0) return null;

            have += n;

        }

        var target = first[1];

        var q = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        int qi = target.IndexOf('?');

        var path = qi >= 0 ? target[..qi] : target;

        if (qi >= 0)

            foreach (var pair in target[(qi + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries))

            {

                int e = pair.IndexOf('=');

                if (e > 0) q[Uri.UnescapeDataString(pair[..e])] = Uri.UnescapeDataString(pair[(e + 1)..].Replace('+', ' '));

            }

        return new Request(first[0].ToUpperInvariant(), path, q, headers, body);

    }



    private static async Task WriteResponseAsync(NetworkStream stream, int status, string type, byte[] body, bool cache, CancellationToken ct)

    {

        string reason = status switch { 200 => "OK", 204 => "No Content", 403 => "Forbidden", 404 => "Not Found", 405 => "Method Not Allowed", 421 => "Misdirected Request", _ => "Error" };

        var head = new StringBuilder()

            .Append("HTTP/1.1 ").Append(status).Append(' ').Append(reason).Append("\r\n")

            .Append("Content-Type: ").Append(type).Append("\r\n")

            .Append("Content-Length: ").Append(body.Length).Append("\r\n")

            .Append("Cache-Control: ").Append(cache ? "max-age=86400" : "no-store").Append("\r\n")

            .Append("X-Frame-Options: DENY\r\nCross-Origin-Resource-Policy: same-origin\r\n")
            .Append("Content-Security-Policy: frame-ancestors 'none'; base-uri 'none'; object-src 'none'; connect-src 'self'; img-src 'self' blob: data:\r\n")
            .Append("X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\nConnection: close\r\n\r\n");

        await stream.WriteAsync(Encoding.ASCII.GetBytes(head.ToString()), ct);

        if (body.Length > 0) await stream.WriteAsync(body, ct);

        await stream.FlushAsync(ct);

    }



    private static readonly byte[] Empty = Array.Empty<byte>();

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);

    private static byte[] Json(object o) => JsonSerializer.SerializeToUtf8Bytes(o);



    private static async Task<(int Status, string Type, byte[] Body, bool Cache)> RouteAsync(Request r, IPEndPoint local, CancellationToken ct)

    {

        // DNS-rebinding guard: the page is only ever opened as http://<ip>:<port>/

        var host = r.Headers.TryGetValue("Host", out var h) ? h : "";

        if (!host.Equals(local.ToString(), StringComparison.OrdinalIgnoreCase) ||
            (r.Headers.TryGetValue("Origin", out var origin) && !origin.Equals("http://" + host, StringComparison.OrdinalIgnoreCase)))
            return (421, "text/plain", Utf8("Use the address shown in Nava Player."), false);



        switch (r.Path)

        {

            case "/":

            case "/index.html":

                return (200, "text/html; charset=utf-8", Utf8(RemotePage.Page), false);

            case "/manifest.webmanifest":

                return (200, "application/manifest+json", Utf8(RemotePage.ManifestText), true);

            case "/icon.svg":

                return (200, "image/svg+xml", Utf8(RemotePage.Icon), true);

            case "/font.ttf":

            case "/font-bold.ttf":

                var font = Path.Combine(AppPaths.AppDir, "fonts", r.Path == "/font.ttf" ? "Vazirmatn-Regular.ttf" : "Vazirmatn-Bold.ttf");

                return File.Exists(font) ? (200, "font/ttf", await File.ReadAllBytesAsync(font), true) : (404, "text/plain", Empty, false);

        }



        if (!r.Path.StartsWith("/api/", StringComparison.Ordinal)) return (404, "text/plain", Empty, false);

        ct.ThrowIfCancellationRequested();
        if (r.Query.ContainsKey("k") || !r.Headers.TryGetValue("X-Nava-Key", out var key))
            return (403, "application/json", Json(new { error = "key" }), false);
        if (!CryptographicOperations.FixedTimeEquals(Utf8(key), Utf8(Key))) return (403, "application/json", Json(new { error = "key" }), false);

        LastSeen = DateTime.Now;



        var w = _window;

        if (w == null) return (404, "text/plain", Empty, false);

        switch (r.Path)

        {

            case "/api/state":

                return (200, "application/json", await w.Dispatcher.InvokeAsync(() => Json(BuildState(w))), false);

            case "/api/cmd" when r.Method == "POST":

                var result = await w.Dispatcher.InvokeAsync(() => ct.IsCancellationRequested || key != Key ? Empty : Execute(w, r.Body));

                return (200, "application/json", result, false);

            case "/api/art":

                var art = await w.Dispatcher.InvokeAsync(() => r.Query.TryGetValue("h", out var hi) && int.TryParse(hi, out var i) ? HistoryArt(i) : w.Vm.CurrentArtwork);

                return art != null && File.Exists(art) ? (200, ImageType(art), await File.ReadAllBytesAsync(art, ct), false) : (404, "text/plain", Empty, false);

            case "/api/yt/search":

                var q = r.Query.TryGetValue("q", out var qv) ? qv.Trim() : "";

                return q.Length is 0 or > 200 ? (400, "application/json", Json(new { error = "query" }), false) : await SearchAsync(q);

            case "/api/yt/thumb":

                var thumb = r.Query.TryGetValue("id", out var tid) ? await ThumbnailAsync(tid) : null;

                return thumb != null ? (200, "image/jpeg", thumb, false) : (404, "text/plain", Empty, false);

            default:

                return (404, "text/plain", Empty, false);

        }

    }



    // ------------------------------------------------------------------ YouTube from the phone



    private static readonly SemaphoreSlim SearchGate = new(1, 1);

    private static readonly Dictionary<string, (DateTime At, byte[] Json)> SearchCache = new();

    private static readonly Dictionary<string, byte[]> ThumbCache = new();

    private static readonly Queue<string> ThumbOrder = new();

    private static readonly System.Text.RegularExpressions.Regex VideoIdRe = new("^[A-Za-z0-9_-]{11}$");



    /// <summary>

    /// Search runs on the PC (it has the connection / VPN to YouTube); results are kept ten minutes so

    /// coming back to the page or searching again doesn't wait on yt-dlp.

    /// </summary>

    private static async Task<(int, string, byte[], bool)> SearchAsync(string query)

    {

        var key = query.ToLowerInvariant();

        lock (SearchCache)

            if (SearchCache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10))

                return (200, "application/json", hit.Json, false);

        await SearchGate.WaitAsync();

        try

        {

            var results = await YtDlpService.SearchAsync(query, 20, CancellationToken.None);

            var json = Json(new

            {

                results = results.Select(x => new { id = x.Id, url = x.Url, title = x.Title, channel = x.Channel ?? "", dur = Math.Round(x.Duration), views = x.Views, live = x.IsLive }),

            });

            lock (SearchCache)

            {

                if (SearchCache.Count > 30) SearchCache.Clear();

                SearchCache[key] = (DateTime.UtcNow, json);

            }

            Log.Info($"remote: youtube search, {results.Count} results");

            return (200, "application/json", json, false);

        }

        catch (Exception ex)

        {

            Log.Warn("remote: youtube search failed: " + ex.Message);

            return (200, "application/json", Json(new { error = ex is YtDlpException ? ex.Message : L.T("جستجو ممکن نشد؛ اینترنت یا فیلترشکن کامپیوتر را بررسی کنید.", "The search failed; check the computer's internet or VPN.") }), false);

        }

        finally { SearchGate.Release(); }

    }



    /// <summary>Thumbnails come through the PC too: the phone may not reach i.ytimg.com without a VPN.</summary>

    private static async Task<byte[]?> ThumbnailAsync(string id)

    {

        if (!VideoIdRe.IsMatch(id)) return null;

        lock (ThumbCache) if (ThumbCache.TryGetValue(id, out var hit)) return hit;

        try

        {

            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));

            var bytes = await Net.Client.GetByteArrayAsync($"https://i.ytimg.com/vi/{id}/mqdefault.jpg", cts.Token);

            lock (ThumbCache)

            {

                if (ThumbCache.TryAdd(id, bytes)) ThumbOrder.Enqueue(id);

                while (ThumbOrder.Count > 200) ThumbCache.Remove(ThumbOrder.Dequeue());

            }

            return bytes;

        }

        catch { return null; }

    }



    /// <summary>

    /// A link sent from the phone: pasted, or shared text such as "Title https://youtu.be/…". Only web

    /// links are accepted — the phone cannot make the PC open local files.

    /// </summary>

    private static string? ExtractLink(string text)

    {

        var m = System.Text.RegularExpressions.Regex.Match(text, @"https?://[^\s<>""']+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        if (!m.Success)

        {

            var bare = System.Text.RegularExpressions.Regex.Match(text, @"(?:www\.|m\.)?(?:youtube\.com|youtu\.be)/[^\s<>""']+", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

            if (!bare.Success) return null;

            return "https://" + bare.Value.TrimEnd('.', ',', ')', '»');

        }

        var url = m.Value.TrimEnd('.', ',', ')', '»');

        return Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme is "http" or "https" ? url : null;

    }



    private static bool OpenFromPhone(MainWindow w, string text, string? title, bool queue)

    {

        if (ExtractLink(text) is not { } url) return false;

        Log.Info($"remote: {(queue ? "queue" : "open")} {url}");

        if (queue && w.Vm.HasMedia)

        {

            _ = w.Vm.OpenUrlAsync(url, append: true, title: title);

            w.ShowToast(Controls.Glyphs.Phone, L.T("از گوشی به فهرست پخش اضافه شد", "Added to the play queue from the phone") + (string.IsNullOrWhiteSpace(title) ? "" : ": " + title));

            return true;

        }

        w.ShowPage("player");

        _ = w.Vm.OpenUrlAsync(url, title: title);

        w.ShowToast(Controls.Glyphs.Phone, L.T("از گوشی", "From the phone") + (string.IsNullOrWhiteSpace(title) ? "" : ": " + title));

        return true;

    }



    private static string ImageType(string path) => Path.GetExtension(path).ToLowerInvariant() switch

    {

        ".png" => "image/png",

        ".webp" => "image/webp",

        _ => "image/jpeg",

    };



    private static string? HistoryArt(int i)

    {

        var items = HistoryService.Items;

        if (i < 0 || i >= items.Count) return null;

        var e = items[i];

        return e.Poster is { } p && File.Exists(p) ? p : e.Thumbnail;

    }



    // ------------------------------------------------------------------ state & commands (UI thread)



    private static object BuildState(MainWindow w)

    {

        var vm = w.Vm;

        var history = HistoryService.Items.Take(8).Select((e, i) => new

        {

            i,

            title = e.ShownTitle,

            sub = e.Subtitle,

            progress = Math.Round(e.Progress, 3),

            kind = e.Kind,

            art = (e.Poster is { } p && File.Exists(p)) || (e.Thumbnail is { } t && File.Exists(t)),

            v = e.LastPlayed.Ticks,

        }).ToList();

        return new

        {

            media = vm.HasMedia,

            busy = vm.IsResolving || vm.IsBuffering || vm.IsReconnecting || vm.IsRecoveringVideo,

            busyText = vm.IsResolving || vm.IsReconnecting || vm.IsRecoveringVideo ? vm.ResolvingText : "",

            title = vm.HasMedia || vm.IsResolving ? vm.DisplayTitle : "",

            sub = vm.HasMedia ? vm.DisplaySubtitle : "",

            paused = vm.IsPaused,

            pos = Math.Round(vm.Position, 1),

            dur = Math.Round(vm.Duration, 1),

            live = vm.IsLive,

            vol = Math.Round(vm.Volume),

            muted = vm.IsMuted,

            speed = vm.Speed,

            full = w.IsFullscreen,

            fa = vm.PersianOn,

            faAvail = vm.PersianAvailable,

            subs = vm.SubtitleTracks.Select(t => new { id = t.Id, name = t.Display, on = t.IsSelected }),

            audio = vm.AudioTracks.Select(t => new { id = t.Id, name = t.Display, on = t.IsSelected }),

            sleep = vm.SleepMinutes,

            sleepText = vm.SleepText,

            sleepAction = SettingsService.Current.SleepAction,

            hasNext = vm.NextItem != null,

            next = vm.NextItem?.Title ?? "",

            upNext = vm.UpNextVisible,

            upNextText = vm.UpNextCountdown,

            art = vm.CurrentArtwork != null,

            artV = vm.CurrentArtwork?.GetHashCode() ?? 0,

            error = vm.ErrorText,

            qualities = vm.QualityOptions.Select(q => new { id = q.FormatId, name = q.Label, detail = q.Detail, on = q.IsCurrent }),

            alangs = vm.AudioLanguageOptions.Select(l => new { id = l.FormatId, name = l.Label, on = l.IsCurrent }),

            history,

        };

    }



    private static byte[] Execute(MainWindow w, byte[] body)

    {

        var vm = w.Vm;

        try

        {

            using var doc = JsonDocument.Parse(body.Length > 0 ? body : Utf8("{}"));

            var root = doc.RootElement;

            string a = root.TryGetProperty("a", out var av) ? av.GetString() ?? "" : "";

            double v = root.TryGetProperty("v", out var vv) && vv.ValueKind == JsonValueKind.Number ? vv.GetDouble() : 0;

            string s = root.TryGetProperty("s", out var sv) && sv.ValueKind == JsonValueKind.String ? sv.GetString() ?? "" : "";

            switch (a)

            {

                case "toggle": vm.PlayPause(); break;
                case "stop": vm.Stop(); break;

                case "seek": vm.Seek(v); break;

                case "seekrel": vm.SeekRelative(v); break;

                case "vol": vm.SetVolume(Math.Clamp(v, 0, 150)); break;

                case "mute": vm.ToggleMute(); break;

                case "next": vm.Next(); break;

                case "prev": vm.Previous(); break;

                case "speed": vm.SetSpeed(Math.Clamp(v, 0.25, 4)); break;

                case "full": w.ToggleFullscreen(); break;

                case "fa": vm.TogglePersian(); break;

                case "sub": vm.SetSubtitleTrack(vm.SubtitleTracks.FirstOrDefault(t => t.Id == (long)v)); break;

                case "audio": if (vm.AudioTracks.FirstOrDefault(t => t.Id == (long)v) is { } at) vm.SetAudioTrack(at); break;

                case "sleep": vm.SetSleepTimer((int)v); break;

                case "sleepAction" when s is "pause" or "display" or "sleep": vm.SetSleepAction(s); break;

                case "upNext": vm.PlayUpNextNow(); break;

                case "upNextCancel": vm.CancelUpNext(); break;

                case "history": PlayHistory(w, (int)v); break;

                case "quality": vm.SetVideoChoice(s); break;

                case "alang": vm.SetAudioChoice(s); break;

                case "open":

                case "queue":

                    string? title = root.TryGetProperty("t", out var tv) && tv.ValueKind == JsonValueKind.String ? tv.GetString() : null;

                    if (!OpenFromPhone(w, s, title, a == "queue")) return Json(new { ok = false, error = "link" });

                    break;

                default: return Json(new { ok = false, error = "unknown" });

            }

            Log.Info("remote: " + a);

            return Json(new { ok = true });

        }

        catch (Exception ex)

        {

            Log.Warn("remote: command failed: " + ex.Message);

            return Json(new { ok = false, error = ex.Message });

        }

    }



    private static void PlayHistory(MainWindow w, int i)

    {

        if (i < 0 || i >= HistoryService.Items.Count) return;

        var h = HistoryService.Items[i];

        w.ShowPage("player");

        if (h.Kind == "file")

        {

            if (!File.Exists(h.Source)) { w.ShowToast(Controls.Glyphs.Warning, L.T("فایل پیدا نشد (جابه‌جا یا حذف شده است).", "File not found (moved or deleted)."), true); return; }

            w.Vm.OpenPaths(new[] { h.Source });

        }

        else _ = w.Vm.OpenUrlAsync(h.Source);

    }

}

