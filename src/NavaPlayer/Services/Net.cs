using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NavaPlayer.Services;

/// <summary>Shared HTTP client and proxy resolution (mpv/ffmpeg ignore the Windows proxy, so we pass it explicitly).</summary>
public static class Net
{
    private static HttpClient? _client;
    private static string? _clientProxy;

    public const string ChromeUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";

    /// <summary>The proxy to use for mpv / yt-dlp, or null for a direct connection.</summary>
    public static string? ProxyUrl
    {
        get
        {
            var s = SettingsService.Current;
            if (s.ProxyMode == "none") return null;
            if (s.ProxyMode == "custom") return Normalize(s.ProxyUrl);
            return SystemProxy();
        }
    }

    public static string? SystemProxy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            if (key?.GetValue("ProxyEnable") is int enabled && enabled == 1 && key.GetValue("ProxyServer") is string server && server.Length > 0)
            {
                // "http=host:port;https=host:port" or plain "host:port"
                if (server.Contains('='))
                {
                    var parts = server.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)
                        .ToDictionary(p => p[0].Trim().ToLowerInvariant(), p => p[1].Trim());
                    if (parts.TryGetValue("https", out var https)) return Normalize(https);
                    if (parts.TryGetValue("http", out var http)) return Normalize(http);
                    if (parts.TryGetValue("socks", out var socks)) return Normalize("socks5://" + socks);
                    return null;
                }
                return Normalize(server);
            }
        }
        catch { /* ignore */ }
        return null;
    }

    private static string? Normalize(string? p)
    {
        if (string.IsNullOrWhiteSpace(p)) return null;
        p = p.Trim();
        if (!Regex.IsMatch(p, "^[a-z0-9]+://", RegexOptions.IgnoreCase)) p = "http://" + p;
        return p.TrimEnd('/');
    }

    public static HttpClient Client
    {
        get
        {
            var proxy = SettingsService.Current.ProxyMode == "custom" ? ProxyUrl : SettingsService.Current.ProxyMode;
            if (_client != null && proxy == _clientProxy) return _client;
            var handler = new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                PooledConnectionLifetime = TimeSpan.FromMinutes(5),
                ConnectTimeout = TimeSpan.FromSeconds(15),
            };
            var s = SettingsService.Current;
            if (s.ProxyMode == "none") handler.UseProxy = false;
            else if (s.ProxyMode == "custom" && ProxyUrl is { } url) handler.Proxy = new WebProxy(url);
            // "system" → default proxy (follows Windows settings automatically)
            var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd(ChromeUserAgent);
            _client = c;
            _clientProxy = proxy;
            return c;
        }
    }
}

public static class YouTubeUrl
{
    private static readonly Regex IdRe = new(
        @"(?:youtube\.com/(?:watch\?(?:.*&)?v=|embed/|shorts/|live/|v/)|youtu\.be/|music\.youtube\.com/watch\?(?:.*&)?v=)([A-Za-z0-9_-]{11})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string? VideoId(string? url)
    {
        if (string.IsNullOrEmpty(url)) return null;
        var m = IdRe.Match(url);
        return m.Success ? m.Groups[1].Value : null;
    }

    public static bool IsYouTube(string? url) =>
        url != null && Regex.IsMatch(url, @"^https?://([a-z0-9-]+\.)*(youtube\.com|youtu\.be|youtube-nocookie\.com)/", RegexOptions.IgnoreCase);

    public static bool IsPlaylist(string? url) =>
        url != null && Regex.IsMatch(url, @"[?&]list=[A-Za-z0-9_-]+", RegexOptions.IgnoreCase) && VideoId(url) == null;

    public static double? StartTime(string url)
    {
        var m = Regex.Match(url, @"[?&#]t=(\d+h)?(\d+m)?(\d+)s?", RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        double t = 0;
        if (m.Groups[1].Success) t += int.Parse(m.Groups[1].Value.TrimEnd('h', 'H')) * 3600;
        if (m.Groups[2].Success) t += int.Parse(m.Groups[2].Value.TrimEnd('m', 'M')) * 60;
        t += int.Parse(m.Groups[3].Value);
        return t;
    }
}
