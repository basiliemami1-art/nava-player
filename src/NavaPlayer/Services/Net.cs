using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace NavaPlayer.Services;

/// <summary>
/// The shared HTTP client, and which proxy (if any) an address goes through. mpv, ffmpeg and yt-dlp don't read the Windows
/// proxy themselves, so they are told. Addresses of the home network are always opened directly, Iranian sites when the
/// setting says so: many of them refuse foreign addresses.
/// </summary>
public static class Net
{
    private static readonly object Gate = new();
    private static HttpClient? _client;
    private static SystemSettings? _system;
    private static long _systemAt;

    /// <summary>The Windows proxy settings (a stand-in during tests).</summary>
    internal sealed record SystemSettings(string? Server, string? Exceptions, string? Script);
    internal static SystemSettings? TestSystem;

    private static readonly string[] DomesticDomains =
    {
        "aparat.com", "aparatkids.com", "aparatgame.com",
        "filimo.com", "telewebion.com", "tamasha.com", "namava.com",
        "arvancloud.com", "arvanvod.com", "arvanstorage.com", "parspack.com",
        "digikala.com", "torob.com", "divar.cloud", "bale.ai", "eitaa.com", "rubika.com",
    };

    public const string ChromeUserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0.0.0 Safari/537.36";

    static Net()
    {
        try { NetworkChange.NetworkAddressChanged += (_, _) => Refresh(); }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException) { }
        SettingsService.Changed += () => { lock (Gate) _system = null; };
    }

    private static TaskCompletionSource _networkChange = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// The pause before trying again after a failed connection: longer each time (2 s to 30 s), but over as soon as
    /// the computer joins another network or a VPN comes up.
    /// </summary>
    public static async Task WaitToRetryAsync(int attempt, CancellationToken ct)
    {
        var pause = TimeSpan.FromSeconds(Math.Min(30, 2 * Math.Pow(2, Math.Clamp(attempt, 0, 6))) * TestPace);
        var change = Volatile.Read(ref _networkChange).Task;
        if (await Task.WhenAny(change, Task.Delay(pause, ct)) == change) await Task.Delay(TimeSpan.FromSeconds(1.5 * TestPace), ct); // addresses and names need a moment
        ct.ThrowIfCancellationRequested();
    }

    /// <summary>For the automated checks: 1 = real pauses.</summary>
    internal static double TestPace = 1;

    /// <summary>Another network, or a VPN went on or off: old connections lead nowhere and the proxy may be another one.</summary>
    private static void Refresh()
    {
        lock (Gate) { _system = null; _client = null; } // requests under way keep the old client
        Interlocked.Exchange(ref _networkChange, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
    }

    /// <summary>For HTTP clients: asked for every address, so a changed setting counts at once.</summary>
    public static IWebProxy DynamicProxy { get; } = new SplitProxy();

    /// <summary>The proxy in general, without looking at an address; null for a direct connection.</summary>
    public static string? ProxyUrl => SettingsService.Current.ProxyMode switch
    {
        "none" => null,
        "custom" => Normalize(SettingsService.Current.ProxyUrl),
        _ => SystemProxy(),
    };

    /// <summary>The proxy for this address, or null when it is opened directly. A Windows proxy script is asked, which can take a moment.</summary>
    public static string? ProxyFor(string? targetUrl)
    {
        if (!Uri.TryCreate(ExtractHttpUrl(targetUrl), UriKind.Absolute, out var uri)) return ProxyUrl;
        if (SettingsService.Current.ProxyMode == "none" || ShouldBypassProxy(uri)) return null;
        return SettingsService.Current.ProxyMode == "custom" ? Normalize(SettingsService.Current.ProxyUrl) : SystemProxyFor(uri);
    }

    /// <summary><see cref="ProxyFor"/> for mpv's <c>http-proxy</c>, which knows HTTP proxies only.</summary>
    public static string? MpvHttpProxyFor(string? targetUrl) =>
        ProxyFor(targetUrl) is { } p && p.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? p : null;

    /// <summary>True when <paramref name="url"/> should connect directly without going through a proxy.</summary>
    public static bool ShouldBypassProxy(string? url)
    {
        var extracted = ExtractHttpUrl(url);
        if (string.IsNullOrWhiteSpace(extracted)) return false;
        if (Uri.TryCreate(extracted, UriKind.Absolute, out var uri))
            return ShouldBypassProxy(uri);
        return false;
    }

    /// <summary>True when <paramref name="uri"/> is local/LAN or (with domestic split-proxy enabled) an Iranian host.</summary>
    public static bool ShouldBypassProxy(Uri? uri)
    {
        if (uri == null) return false;
        if (uri.IsFile || uri.IsLoopback) return true;
        var host = uri.DnsSafeHost;
        if (IsLocalOrPrivateHost(host)) return true;
        return SettingsService.Current.BypassDomesticProxy && IsDomesticHost(host);
    }

    /// <summary>True for bare names, .local/.lan hosts, and private/loopback/link-local IPv4/IPv6 ranges.</summary>
    public static bool IsLocalOrPrivateHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim().Trim('[', ']');
        if (!h.Contains('.') && !h.Contains(':') || // "nas", "localhost": a name without a domain is one of this network
            h.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
            h.EndsWith(".lan", StringComparison.OrdinalIgnoreCase) ||
            h.EndsWith(".home", StringComparison.OrdinalIgnoreCase) ||
            h.EndsWith(".internal", StringComparison.OrdinalIgnoreCase))
            return true;

        if (IPAddress.TryParse(h, out var ip))
        {
            if (IPAddress.IsLoopback(ip)) return true;
            if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var b = ip.GetAddressBytes();
                return b[0] == 10 ||
                       b[0] == 127 ||
                       (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                       (b[0] == 192 && b[1] == 168) ||
                       (b[0] == 169 && b[1] == 254) ||
                       (b[0] == 100 && b[1] is >= 64 and <= 127);
            }
            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return true;
                var b = ip.GetAddressBytes();
                return (b[0] & 0xFE) == 0xFC; // fc00::/7 Unique Local
            }
        }
        return false;
    }

    /// <summary>True for .ir domains and known Iranian video/CDN/streaming platforms.</summary>
    public static bool IsDomesticHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        var h = host.Trim().TrimEnd('.');
        if (h.EndsWith(".ir", StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var d in DomesticDomains)
        {
            if (h.Equals(d, StringComparison.OrdinalIgnoreCase) ||
                (h.Length > d.Length && h.EndsWith(d, StringComparison.OrdinalIgnoreCase) && h[h.Length - d.Length - 1] == '.'))
                return true;
        }
        return false;
    }

    private static string? ExtractHttpUrl(string? targetUrl)
    {
        if (string.IsNullOrWhiteSpace(targetUrl)) return null;
        if (targetUrl.StartsWith("edl://", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(targetUrl, @"https?://[^\s;]+", RegexOptions.IgnoreCase);
            return m.Success ? m.Value : null;
        }
        return targetUrl;
    }

    private static SystemSettings ReadSystem()
    {
        if (TestSystem != null) return TestSystem;
        long now = Environment.TickCount64;
        lock (Gate) if (_system != null && now - _systemAt < 1500) return _system;
        var fresh = new SystemSettings(null, null, null);
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            fresh = new SystemSettings(
                key?.GetValue("ProxyEnable") is 1 ? key.GetValue("ProxyServer") as string : null,
                key?.GetValue("ProxyOverride") as string,
                key?.GetValue("AutoConfigURL") as string is { Length: > 0 } script ? script : null);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException) { }
        lock (Gate) { _system = fresh; _systemAt = now; }
        return fresh;
    }

    /// <summary>Windows finds the proxy with a script, so there is no single address to show.</summary>
    public static bool SystemUsesScript => ReadSystem().Script != null;

    /// <summary>The proxy set in Windows, whatever its exceptions are.</summary>
    public static string? SystemProxy() => ServerFor(ReadSystem().Server, "https");

    private static string? SystemProxyFor(Uri uri)
    {
        var system = ReadSystem();
        if (system.Script != null)
        {
            try { return HttpClient.DefaultProxy.GetProxy(uri)?.OriginalString.TrimEnd('/'); }
            catch (Exception ex) when (ex is InvalidOperationException or HttpRequestException or System.ComponentModel.Win32Exception) { Log.Info("proxy script: " + ex.GetType().Name); }
        }
        return system.Server == null || Excepted(uri, system.Exceptions) ? null : ServerFor(system.Server, uri.Scheme is "https" or "wss" ? "https" : "http");
    }

    /// <summary>"host:port" for everything, or "http=host:port;https=host:port;socks=host:port".</summary>
    private static string? ServerFor(string? server, string scheme)
    {
        if (string.IsNullOrWhiteSpace(server)) return null;
        if (!server.Contains('=')) return Normalize(server);
        var parts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in server.Split(';').Select(p => p.Split('=', 2)).Where(p => p.Length == 2)) parts[p[0].Trim()] = p[1].Trim();
        return parts.TryGetValue(scheme, out var one) ? Normalize(one)
            : parts.TryGetValue("socks", out var socks) ? Normalize("socks5://" + socks)
            : null;
    }

    /// <summary>The exception list of Windows: names with * and, as "&lt;local&gt;", names without a domain.</summary>
    private static bool Excepted(Uri uri, string? list)
    {
        if (string.IsNullOrWhiteSpace(list)) return false;
        var host = uri.DnsSafeHost;
        foreach (var raw in list.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (raw.Equals("<local>", StringComparison.OrdinalIgnoreCase)) { if (!host.Contains('.')) return true; continue; }
            var rule = raw;
            int scheme = rule.IndexOf("://", StringComparison.Ordinal);
            if (scheme >= 0) { if (!rule[..scheme].Equals(uri.Scheme, StringComparison.OrdinalIgnoreCase)) continue; rule = rule[(scheme + 3)..]; }
            var subject = Regex.IsMatch(rule, @":\d+$") && !rule.Contains("::", StringComparison.Ordinal) ? host + ":" + uri.Port : host;
            if (Regex.IsMatch(subject, "^" + Regex.Escape(rule).Replace("\\*", ".*") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return true;
        }
        return false;
    }

    internal static string? Normalize(string? p)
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
            lock (Gate)
            {
                if (_client != null) return _client;
                var handler = new SocketsHttpHandler
                {
                    AutomaticDecompression = DecompressionMethods.All,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(3),
                    ConnectTimeout = TimeSpan.FromSeconds(15),
                    UseProxy = true,
                    Proxy = DynamicProxy,
                };
                var c = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(60) };
                c.DefaultRequestHeaders.UserAgent.ParseAdd(ChromeUserAgent);
                return _client = c;
            }
        }
    }

    private sealed class SplitProxy : IWebProxy
    {
        public ICredentials? Credentials { get; set; }

        public bool IsBypassed(Uri host) => false;

        /// <summary>Null opens the address directly.</summary>
        public Uri? GetProxy(Uri destination)
        {
            var s = SettingsService.Current;
            if (s.ProxyMode is not ("none" or "custom") && !ShouldBypassProxy(destination) && ReadSystem() is { Server: null, Script: null })
                return TestSystem != null ? null : HttpClient.DefaultProxy.GetProxy(destination); // found by the network itself, or set in the environment
            return ProxyFor(destination.AbsoluteUri) is { } p && Uri.TryCreate(p, UriKind.Absolute, out var uri) ? uri : null;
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
