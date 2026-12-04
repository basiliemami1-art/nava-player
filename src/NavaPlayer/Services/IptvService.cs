using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace NavaPlayer.Services;

/// <summary>
/// A channel source: a built-in list, an M3U link/file, or an Xtream Codes account (server, user
/// name, password — what IPTV services hand out and IPTV Smarters asks for).
/// </summary>
public sealed class IptvSource
{
    public string Name { get; set; } = "";
    /// <summary>m3u | xtream</summary>
    public string Kind { get; set; } = "m3u";
    public string Url { get; set; } = "";
    /// <summary>Optional programme guide (XMLTV, .xml or .xml.gz) for this list.</summary>
    public string? EpgUrl { get; set; }
    public bool BuiltIn { get; set; }

    // ---- Xtream
    public string? Server { get; set; }
    public string? Username { get; set; }
    [System.Text.Json.Serialization.JsonIgnore] public string Password { get; set; } = "";
    /// <summary>The password, encrypted for this Windows user (DPAPI).</summary>
    public string? PasswordProtected { get; set; }
    /// <summary>Live stream container: auto (TS when allowed), ts or m3u8.</summary>
    public string Format { get; set; } = "auto";

    [System.Text.Json.Serialization.JsonIgnore] public bool IsXtream => Kind == "xtream";
    [System.Text.Json.Serialization.JsonIgnore] public string Key => IsXtream ? "xc:" + XtreamAccount.NormalizeServer(Server ?? "") + "|" + Username : Url;
    public XtreamClient? Client() => IsXtream ? new XtreamClient(new XtreamAccount(Server ?? "", Username ?? "", Password)) : null;
}

/// <summary>One channel of a list.</summary>
public sealed class IptvChannel
{
    public string Url { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Logo { get; init; }
    public string Group { get; init; } = "";
    public string? TvgId { get; init; }
    public string? Quality { get; init; }
    public bool GeoBlocked { get; init; }
    public bool NotAlwaysOn { get; init; }
    public string? UserAgent { get; init; }
    public string? Referer { get; init; }
    /// <summary>The channel number of the service (its order otherwise).</summary>
    public int Number { get; set; }
    /// <summary>Xtream stream id (short guide, recordings).</summary>
    public string? StreamId { get; init; }
    /// <summary>Days of recordings kept (catch-up), 0 when none.</summary>
    public int ArchiveDays { get; init; }
    /// <summary>Stable key: the stream id of an account survives its address changing with the password.</summary>
    public string Key => StreamId != null ? "xc:" + StreamId : Url;
}

public sealed record IptvPlaylist(IptvSource Source, List<IptvChannel> Channels, List<string> EpgUrls, DateTime Fetched, bool FromCache)
{
    public XtreamClient? Client { get; init; }
    public XtreamAccountInfo? Account { get; init; }
}

/// <summary>
/// Live TV channel lists (M3U/M3U8 with #EXTINF attributes: tvg-id, tvg-logo, group-title; the
/// x-tvg-url guide address; #EXTVLCOPT user agent/referrer). Built in: iptv-org's public lists of
/// English, Persian-language and Iranian channels (only links that broadcasters make freely available).
/// Lists are kept on disk so the page opens instantly and works when a list's server is down.
/// </summary>
public static class IptvService
{
    private static readonly IptvSource English = new() { Name = L.T("شبکه‌های انگلیسی‌زبان", "English-language channels"), Url = "https://iptv-org.github.io/iptv/languages/eng.m3u", BuiltIn = true };
    private static readonly IptvSource Persian = new() { Name = L.T("شبکه‌های فارسی‌زبان", "Persian-language channels"), Url = "https://iptv-org.github.io/iptv/languages/fas.m3u", BuiltIn = true };
    private static readonly IptvSource Iran = new() { Name = L.T("شبکه‌های ایران", "Iran channels"), Url = "https://iptv-org.github.io/iptv/countries/ir.m3u", BuiltIn = true };

    /// <summary>Built-in lists; the interface language's own list comes first (the language is fixed for a run).</summary>
    public static readonly IptvSource[] BuiltIns = L.En ? new[] { English, Persian, Iran } : new[] { Persian, Iran, English };

    private static readonly Regex Attr = new(@"([\w-]+)=""([^""]*)""", RegexOptions.CultureInvariant);
    private static readonly Regex Tags = new(@"\s*[\[(](?<t>[^\])]{1,30})[\])]\s*", RegexOptions.CultureInvariant);
    private static readonly HashSet<string> Failed = new(StringComparer.OrdinalIgnoreCase);

    private static string CacheDir => Path.Combine(AppPaths.DataDir, "iptv");

    /// <summary>The viewer's own sources first (an account is what they watch), then the built-in lists.</summary>
    public static List<IptvSource> Sources()
    {
        var mine = SettingsService.Current.IptvSources;
        return mine.Where(s => !BuiltIns.Any(b => b.Url == s.Url)).Concat(BuiltIns).ToList();
    }

    /// <summary>The list, from the network when the copy on disk is old (or <paramref name="refresh"/>), else from disk.</summary>
    public static async Task<IptvPlaylist> LoadAsync(IptvSource src, bool refresh, CancellationToken ct)
    {
        if (src.IsXtream) return await LoadXtreamAsync(src, refresh, ct);
        Directory.CreateDirectory(CacheDir);
        var cache = Path.Combine(CacheDir, Hash(src.Url) + ".m3u");
        var age = File.Exists(cache) ? DateTime.Now - File.GetLastWriteTime(cache) : TimeSpan.MaxValue;
        string? text = null;
        bool fromCache = false;
        if (refresh || age > TimeSpan.FromHours(12))
        {
            try
            {
                text = File.Exists(src.Url) ? await File.ReadAllTextAsync(src.Url, ct) : await DownloadAsync(src.Url, ct);
                await File.WriteAllTextAsync(cache, text, new UTF8Encoding(false), ct);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
            {
                Log.Info($"iptv: '{src.Name}' could not be fetched ({ex.Message}); using the saved copy");
            }
        }
        if (text == null)
        {
            if (!File.Exists(cache)) throw new IOException(L.T("فهرست شبکه‌ها دریافت نشد و نسخهٔ ذخیره‌شده‌ای هم نیست (اینترنت را بررسی کنید).", "The channel list couldn't be downloaded and there's no saved copy (check the internet)."));
            text = await File.ReadAllTextAsync(cache, ct);
            fromCache = true;
        }
        var (channels, epg) = Parse(text);
        for (int i = 0; i < channels.Count; i++) if (channels[i].Number <= 0) channels[i].Number = i + 1;
        if (!string.IsNullOrWhiteSpace(src.EpgUrl)) epg.Insert(0, src.EpgUrl!.Trim());
        Log.Info($"iptv: '{src.Name}' {channels.Count} channels, {epg.Count} guide link(s){(fromCache ? " (saved copy)" : "")}");
        return new IptvPlaylist(src, channels, epg, File.GetLastWriteTime(cache), fromCache);
    }

    /// <summary>An Xtream account: its live channels by category, the panel's full guide.</summary>
    private static async Task<IptvPlaylist> LoadXtreamAsync(IptvSource src, bool refresh, CancellationToken ct)
    {
        var client = src.Client()!;
        XtreamAccountInfo? info = null;
        try { info = await client.LoginAsync(ct); }
        catch (XtreamException ex) when (!refresh) { Log.Info("xtream: login failed (" + ex.Message + "); trying the saved lists"); }
        if (info is { Active: false }) throw new XtreamException(L.T("حساب IPTV فعال نیست (وضعیت: ", "The IPTV account isn't active (status: ") + info.Status + (info.Expires is { } x ? L.T("، پایان: ", ", expires: ") + Fa.Digits(x.ToString("yyyy/MM/dd")) : "") + ").");
        var cats = await client.CategoriesAsync("live", refresh, ct);
        var items = await client.ItemsAsync("live", refresh, ct);
        var catName = cats.GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().Name);
        // TS starts faster and is what panels serve best; HLS when the account does not allow TS
        string format = src.Format is "ts" or "m3u8" ? src.Format
            : info?.Formats is { Count: > 0 } f && !f.Contains("ts") && f.Contains("m3u8") ? "m3u8" : "ts";
        var channels = items.Select((i, n) => new IptvChannel
        {
            Url = client.LiveUrl(i.Id, format),
            Name = i.Name,
            Logo = i.Icon,
            Group = catName.TryGetValue(i.CategoryId, out var cn) && cn.Length > 0 ? cn : L.T("سایر", "Other"),
            TvgId = i.EpgId,
            Number = i.Number > 0 ? i.Number : n + 1,
            StreamId = i.Id,
            ArchiveDays = i.ArchiveDays,
        }).OrderBy(c => c.Number).ToList();
        var epg = new List<string> { client.XmltvUrl };
        if (!string.IsNullOrWhiteSpace(src.EpgUrl)) epg.Insert(0, src.EpgUrl!.Trim());
        Log.Info($"iptv: Xtream '{src.Name}' {channels.Count} live channels in {cats.Count} categories, format {format}, account {(info == null ? "offline" : info.Status)}");
        return new IptvPlaylist(src, channels, epg, DateTime.Now, info == null) { Client = client, Account = info };
    }

    private static async Task<string> DownloadAsync(string url, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(30));
        using var resp = await Net.Client.GetAsync(url, cts.Token);
        resp.EnsureSuccessStatusCode();
        var bytes = await resp.Content.ReadAsByteArrayAsync(cts.Token);
        return Encoding.UTF8.GetString(bytes).TrimStart('﻿');
    }

    /// <summary>Channels and the guide links of an M3U text.</summary>
    public static (List<IptvChannel> Channels, List<string> Epg) Parse(string text)
    {
        var channels = new List<IptvChannel>();
        var epg = new List<string>();
        Dictionary<string, string>? attrs = null;
        string? name = null, group = null, ua = null, referer = null;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("#EXTM3U", StringComparison.OrdinalIgnoreCase))
            {
                foreach (Match m in Attr.Matches(line))
                    if (m.Groups[1].Value is "x-tvg-url" or "url-tvg" or "tvg-url")
                        epg.AddRange(m.Groups[2].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            }
            else if (line.StartsWith("#EXTINF", StringComparison.OrdinalIgnoreCase))
            {
                attrs = Attr.Matches(line).ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => m.Groups[2].Value, StringComparer.OrdinalIgnoreCase);
                // the name follows the last comma that is outside the quoted attributes
                int quoteEnd = line.LastIndexOf('"');
                int comma = line.IndexOf(',', Math.Max(0, quoteEnd));
                if (comma < 0) comma = line.LastIndexOf(',');
                name = comma >= 0 ? line[(comma + 1)..].Trim() : null;
                group = null; ua = null; referer = null;
            }
            else if (line.StartsWith("#EXTGRP:", StringComparison.OrdinalIgnoreCase)) group = line[8..].Trim();
            else if (line.StartsWith("#EXTVLCOPT:", StringComparison.OrdinalIgnoreCase))
            {
                var opt = line[11..];
                if (opt.StartsWith("http-user-agent=", StringComparison.OrdinalIgnoreCase)) ua = opt[16..].Trim();
                else if (opt.StartsWith("http-referrer=", StringComparison.OrdinalIgnoreCase)) referer = opt[14..].Trim();
            }
            else if (!line.StartsWith('#'))
            {
                if (name == null && attrs == null) continue;
                if (!seen.Add(line)) { attrs = null; name = null; continue; }
                var display = name ?? attrs?.GetValueOrDefault("tvg-name") ?? line;
                string? quality = null; bool geo = false, notAlways = false;
                // iptv-org adds "(720p)", "[Geo-blocked]", "[Not 24/7]" to names
                display = Tags.Replace(display, m =>
                {
                    var t = m.Groups["t"].Value;
                    if (Regex.IsMatch(t, @"^\d{3,4}p$")) quality = t;
                    else if (t.Contains("Geo", StringComparison.OrdinalIgnoreCase)) geo = true;
                    else if (t.Contains("24/7", StringComparison.OrdinalIgnoreCase)) notAlways = true;
                    else return m.Value;
                    return " ";
                }).Trim();
                var g = attrs?.GetValueOrDefault("group-title") ?? group ?? "";
                channels.Add(new IptvChannel
                {
                    Url = line,
                    Name = display.Length > 0 ? display : line,
                    Logo = attrs?.GetValueOrDefault("tvg-logo") is { Length: > 0 } lg ? lg : null,
                    Group = PersianGroup(g.Split(';')[0].Trim()),
                    TvgId = attrs?.GetValueOrDefault("tvg-id") is { Length: > 0 } id ? id : null,
                    Quality = quality,
                    GeoBlocked = geo,
                    NotAlwaysOn = notAlways,
                    UserAgent = ua ?? attrs?.GetValueOrDefault("http-user-agent"),
                    Number = int.TryParse(attrs?.GetValueOrDefault("tvg-chno"), out var chno) ? chno : 0,
                    Referer = referer ?? attrs?.GetValueOrDefault("http-referrer"),
                });
                attrs = null; name = null;
            }
        }
        return (channels, epg.Distinct(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static readonly Dictionary<string, string> Groups = new(StringComparer.OrdinalIgnoreCase)
    {
        ["News"] = L.T("اخبار", "News"), ["Entertainment"] = L.T("سرگرمی", "Entertainment"), ["Music"] = L.T("موسیقی", "Music"), ["Sports"] = L.T("ورزش", "Sports"), ["Sport"] = L.T("ورزش", "Sports"),
        ["Kids"] = L.T("کودک", "Kids"), ["Children"] = L.T("کودک", "Kids"), ["Animation"] = L.T("انیمیشن", "Animation"), ["Movies"] = L.T("فیلم", "Movies"), ["Movie"] = L.T("فیلم", "Movies"),
        ["Series"] = L.T("سریال", "Series"), ["Religious"] = L.T("مذهبی", "Religious"), ["General"] = L.T("عمومی", "General"), ["Documentary"] = L.T("مستند", "Documentary"), ["Culture"] = L.T("فرهنگی", "Culture"),
        ["Education"] = L.T("آموزشی", "Education"), ["Business"] = L.T("اقتصادی", "Business"), ["Lifestyle"] = L.T("سبک زندگی", "Lifestyle"), ["Cooking"] = L.T("آشپزی", "Cooking"), ["Comedy"] = L.T("کمدی", "Comedy"),
        ["Legislative"] = L.T("مجلس", "Legislative"), ["Outdoor"] = L.T("طبیعت", "Outdoor"), ["Travel"] = L.T("سفر", "Travel"), ["Classic"] = L.T("کلاسیک", "Classic"), ["Family"] = L.T("خانواده", "Family"),
        ["Weather"] = L.T("هوا", "Weather"), ["Shop"] = L.T("خرید", "Shopping"), ["Science"] = L.T("علمی", "Science"), ["Relax"] = L.T("آرامش", "Relax"), ["Auto"] = L.T("خودرو", "Auto"), ["Undefined"] = L.T("سایر", "Other"),
        ["Public"] = L.T("عمومی", "Public"), ["Local"] = L.T("استانی", "Local"),
    };

    private static string PersianGroup(string g) => g.Length == 0 ? L.T("سایر", "Other") : Groups.TryGetValue(g, out var fa) ? fa : g;

    // ------------------------------------------------------------ favourites, failures

    public static bool IsFavorite(IptvChannel c) => SettingsService.Current.IptvFavorites.Contains(c.Key);

    public static void ToggleFavorite(IptvChannel c)
    {
        var favs = SettingsService.Current.IptvFavorites;
        if (!favs.Remove(c.Key)) favs.Add(c.Key);
        SettingsService.Save(notify: false);
    }

    /// <summary>A channel that did not play this session (shown dimmed; lists hold many dead links).</summary>
    public static bool HasFailed(string url) { lock (Failed) return Failed.Contains(url); }
    public static void MarkFailed(string url) { lock (Failed) Failed.Add(url); }
    public static void MarkWorking(string url) { lock (Failed) Failed.Remove(url); }

    public static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..16].ToLowerInvariant();

    // ------------------------------------------------------------ names as a TV shows them

    private static readonly Regex QualityToken = new(@"(?<![\p{L}\p{N}])(4K|UHD|2160P?|FHD|1080P?|HD|720P?|SD|HEVC|H\.?265|RAW|LQ)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
    private static readonly Regex CountryPrefix = new(@"^\s*([A-Z]{2,4})\s*[:|]\s*", RegexOptions.CultureInvariant | RegexOptions.Compiled);

    /// <summary>"4K", "FHD", "HD" or "SD" from the list's quality note or the name; null when it says nothing.</summary>
    public static string? QualityTag(IptvChannel c)
    {
        int best = 0;
        if (c.Quality is { } q && int.TryParse(q.TrimEnd('p', 'P'), out var qh)) best = qh;
        foreach (Match m in QualityToken.Matches(c.Name))
            best = Math.Max(best, m.Value.ToUpperInvariant() switch
            {
                "4K" or "UHD" or "2160" or "2160P" => 2160,
                "FHD" or "1080" or "1080P" => 1080,
                "HD" or "720" or "720P" => 720,
                "SD" => 576,
                _ => 0,
            });
        return best >= 2000 ? "4K" : best >= 1000 ? "FHD" : best >= 700 ? "HD" : best > 0 ? "SD" : null;
    }

    /// <summary>"IR: Iran International FHD" → ("Iran International", "IR"): the name without the
    /// country prefix and quality marks (shown as chips instead).</summary>
    public static (string Name, string? Country) CleanName(string name)
    {
        string? country = null;
        var m = CountryPrefix.Match(name);
        var rest = name;
        if (m.Success) { country = m.Groups[1].Value; rest = name[m.Length..]; }
        rest = QualityToken.Replace(rest, " ");
        rest = Regex.Replace(rest, @"[\(\[]\s*[\)\]]|\s{2,}", " ").Trim(' ', '-', '|', ':');
        return (rest.Length > 0 ? rest : name.Trim(), country);
    }
}
