using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Xml;

namespace NavaPlayer.Services;

/// <summary>One programme of a channel's guide.</summary>
public sealed record EpgProgramme(DateTime Start, DateTime Stop, string Title, string? Description)
{
    public double Progress(DateTime now) => Stop > Start ? Math.Clamp((now - Start).TotalSeconds / (Stop - Start).TotalSeconds, 0, 1) : 0;
}

/// <summary>
/// Programme guides in XMLTV (the format IPTV lists point to with x-tvg-url, plain or gzip).
/// Read as a stream and kept only for the channels of the open list and the next day, so a
/// provider's 100 MB guide costs a few MB. Channels are matched by tvg-id, else by name.
/// </summary>
public static class EpgService
{
    private static readonly Regex NameKey = new(@"[^a-z0-9؀-ۿ]+|\b(hd|sd|fhd|uhd|tv|channel)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static Dictionary<string, List<EpgProgramme>> _byId = new(StringComparer.OrdinalIgnoreCase);
    private static Dictionary<string, string> _idByName = new();
    private static readonly object Gate = new();

    public static bool HasData { get { lock (Gate) return _byId.Count > 0; } }

    private static string CacheDir => Path.Combine(AppPaths.CacheDir, "epg");

    /// <summary>Loads the guides for a channel list (saved copies younger than 12 h are reused).</summary>
    public static async Task LoadAsync(IEnumerable<string> urls, IReadOnlyCollection<IptvChannel> channels, CancellationToken ct)
    {
        var wantIds = new HashSet<string>(channels.Where(c => c.TvgId != null).Select(c => c.TvgId!), StringComparer.OrdinalIgnoreCase);
        var wantNames = new HashSet<string>(channels.Select(c => Key(c.Name)));
        var byId = new Dictionary<string, List<EpgProgramme>>(StringComparer.OrdinalIgnoreCase);
        var idByName = new Dictionary<string, string>();
        foreach (var url in urls.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                var file = await FetchAsync(url, ct);
                if (file == null) continue;
                await Task.Run(() => ParseInto(file, wantIds, wantNames, byId, idByName, ct), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { Log.Info($"epg: {url} not usable: {ex.Message}"); }
        }
        foreach (var list in byId.Values) list.Sort((a, b) => a.Start.CompareTo(b.Start));
        lock (Gate) { _byId = byId; _idByName = idByName; }
        Log.Info($"epg: programmes for {byId.Count} channel(s)");
    }

    private static async Task<string?> FetchAsync(string url, CancellationToken ct)
    {
        Directory.CreateDirectory(CacheDir);
        if (File.Exists(url)) return url;
        var file = Path.Combine(CacheDir, IptvService.Hash(url) + ".xml");
        if (File.Exists(file) && DateTime.Now - File.GetLastWriteTime(file) < TimeSpan.FromHours(12)) return file;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(5)); // a big provider's guide is tens of MB
            using var resp = await Net.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            resp.EnsureSuccessStatusCode();
            await using var net = await resp.Content.ReadAsStreamAsync(cts.Token);
            var tmp = file + ".part";
            await using (var fs = File.Create(tmp)) await net.CopyToAsync(fs, cts.Token);
            // gzip by its magic bytes (many guides are .xml.gz, some servers say nothing about it)
            bool gz;
            await using (var probe = File.OpenRead(tmp)) gz = probe.ReadByte() == 0x1F && probe.ReadByte() == 0x8B;
            if (gz)
            {
                await using var src = new GZipStream(File.OpenRead(tmp), CompressionMode.Decompress);
                await using var dst = File.Create(file);
                await src.CopyToAsync(dst, cts.Token);
                File.Delete(tmp);
            }
            else File.Move(tmp, file, true);
            return file;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            Log.Info($"epg: {url} could not be fetched ({ex.Message})");
            return File.Exists(file) ? file : null; // an older copy still has today's programmes, maybe
        }
    }

    private static void ParseInto(string file, HashSet<string> wantIds, HashSet<string> wantNames,
        Dictionary<string, List<EpgProgramme>> byId, Dictionary<string, string> idByName, CancellationToken ct)
    {
        var now = DateTime.Now;
        DateTime from = now.AddHours(-6), to = now.AddHours(30);
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, IgnoreComments = true, IgnoreWhitespace = true };
        using var reader = XmlReader.Create(file, settings);
        var keep = new HashSet<string>(wantIds, StringComparer.OrdinalIgnoreCase);
        int n = 0;
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element) continue;
            if (reader.Name == "channel")
            {
                var id = reader.GetAttribute("id");
                if (id == null) continue;
                using var sub = reader.ReadSubtree();
                while (sub.Read())
                    if (sub.NodeType == XmlNodeType.Element && sub.Name == "display-name")
                    {
                        var key = Key(sub.ReadElementContentAsString());
                        if (key.Length > 0 && wantNames.Contains(key)) { idByName.TryAdd(key, id); keep.Add(id); }
                    }
            }
            else if (reader.Name == "programme")
            {
                if (++n % 2000 == 0) ct.ThrowIfCancellationRequested();
                var ch = reader.GetAttribute("channel");
                if (ch == null || !keep.Contains(ch)) { reader.Skip(); continue; }
                var start = Time(reader.GetAttribute("start"));
                var stop = Time(reader.GetAttribute("stop"));
                if (start == null || stop == null || stop < from || start > to) { reader.Skip(); continue; }
                string? title = null, desc = null;
                using (var sub = reader.ReadSubtree())
                    while (sub.Read())
                    {
                        if (sub.NodeType != XmlNodeType.Element) continue;
                        if (sub.Name == "title" && (title == null || (L.En ? sub.GetAttribute("lang") is "en" or "eng" : sub.GetAttribute("lang") is "fa" or "per"))) title = sub.ReadElementContentAsString();
                        else if (sub.Name == "desc" && desc == null) desc = sub.ReadElementContentAsString();
                    }
                if (string.IsNullOrWhiteSpace(title)) continue;
                if (!byId.TryGetValue(ch, out var list)) byId[ch] = list = new List<EpgProgramme>();
                list.Add(new EpgProgramme(start.Value, stop.Value, title.Trim(), string.IsNullOrWhiteSpace(desc) ? null : desc.Trim()));
            }
        }
    }

    /// <summary>"20261002193000 +0330" → local time.</summary>
    private static DateTime? Time(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length < 14) return null;
        if (!DateTime.TryParseExact(s[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var t)) return null;
        var tz = s.Length > 15 ? s[15..].Trim() : "";
        if (tz.Length == 5 && int.TryParse(tz[1..3], out var hh) && int.TryParse(tz[3..5], out var mm))
        {
            var off = new TimeSpan(hh, mm, 0) * (tz[0] == '-' ? -1 : 1);
            return new DateTimeOffset(t, off).LocalDateTime;
        }
        return DateTime.SpecifyKind(t, DateTimeKind.Utc).ToLocalTime();
    }

    private static string Key(string name) => NameKey.Replace(name.ToLowerInvariant(), "");

    /// <summary>What is on now and next on a channel (nulls when its guide is unknown).</summary>
    public static (EpgProgramme? Now, EpgProgramme? Next) NowNext(IptvChannel c, DateTime now)
    {
        List<EpgProgramme>? list;
        lock (Gate)
        {
            if ((c.TvgId == null || !_byId.TryGetValue(c.TvgId, out list))
                && !(_idByName.TryGetValue(Key(c.Name), out var id) && _byId.TryGetValue(id, out list)))
                return (null, null);
        }
        EpgProgramme? cur = null, next = null;
        foreach (var p in list)
        {
            if (p.Start <= now && p.Stop > now) cur = p;
            else if (p.Start > now) { next = p; break; }
        }
        return (cur, next);
    }

    /// <summary>A channel's programmes from elsewhere (an Xtream panel's short guide).</summary>
    public static void Add(IptvChannel c, List<EpgProgramme> programmes)
    {
        if (programmes.Count == 0) return;
        lock (Gate)
        {
            var id = c.TvgId ?? "short:" + c.Key;
            var list = _byId.TryGetValue(id, out var old) ? old.Concat(programmes).GroupBy(p => p.Start).Select(g => g.First()).ToList() : programmes.ToList();
            list.Sort((a, b) => a.Start.CompareTo(b.Start));
            // a new dictionary: readers hold the old one without a lock
            _byId = new Dictionary<string, List<EpgProgramme>>(_byId, StringComparer.OrdinalIgnoreCase) { [id] = list };
            if (c.TvgId == null) _idByName = new Dictionary<string, string>(_idByName) { [Key(c.Name)] = id };
        }
    }

    /// <summary>The day around now: programmes of the last <paramref name="hoursBack"/> hours (recordings), the one on, the next ones.</summary>
    public static List<EpgProgramme> Day(IptvChannel c, DateTime now, int hoursBack, int ahead)
    {
        List<EpgProgramme>? list;
        lock (Gate)
        {
            if ((c.TvgId == null || !_byId.TryGetValue(c.TvgId, out list))
                && !(_idByName.TryGetValue(Key(c.Name), out var id) && _byId.TryGetValue(id, out list)))
                return new List<EpgProgramme>();
        }
        var from = now.AddHours(-hoursBack);
        var past = list.Where(p => p.Stop > from && p.Stop <= now);
        var rest = list.Where(p => p.Stop > now).Take(ahead);
        return past.Concat(rest).ToList();
    }

    /// <summary>Programmes overlapping [<paramref name="from"/>, <paramref name="to"/>) (the guide grid's window).</summary>
    public static List<EpgProgramme> Range(IptvChannel c, DateTime from, DateTime to)
    {
        List<EpgProgramme>? list;
        lock (Gate)
        {
            if ((c.TvgId == null || !_byId.TryGetValue(c.TvgId, out list))
                && !(_idByName.TryGetValue(Key(c.Name), out var id) && _byId.TryGetValue(id, out list)))
                return new List<EpgProgramme>();
        }
        return list.Where(p => p.Stop > from && p.Start < to).ToList();
    }

    /// <summary>Whether any guide is known for the channel.</summary>
    public static bool Has(IptvChannel c)
    {
        lock (Gate)
            return (c.TvgId != null && _byId.ContainsKey(c.TvgId)) || (_idByName.TryGetValue(Key(c.Name), out var id) && _byId.ContainsKey(id));
    }

    /// <summary>The rest of today's programmes (for the channel's guide list).</summary>
    public static List<EpgProgramme> Upcoming(IptvChannel c, DateTime now, int max = 12)
    {
        lock (Gate)
        {
            if ((c.TvgId != null && _byId.TryGetValue(c.TvgId, out var list))
                || (_idByName.TryGetValue(Key(c.Name), out var id) && _byId.TryGetValue(id, out list)))
                return list.Where(p => p.Stop > now).Take(max).ToList();
        }
        return new List<EpgProgramme>();
    }
}
