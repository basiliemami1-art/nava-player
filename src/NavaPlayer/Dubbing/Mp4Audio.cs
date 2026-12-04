using System.Buffers.Binary;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using NavaPlayer.Services;

namespace NavaPlayer.Dubbing;

/// <summary>The copy cannot give its sound alone (another container, or a server that sends only whole files).</summary>
public sealed class AudioOnlyUnavailableException(string reason) : Exception(reason);

/// <summary>The dub could only be made by downloading the whole dubbed film, which the viewer has not agreed to.</summary>
public sealed class WholeFileNeededException(string reason) : Exception(reason);

/// <summary>
/// Only the sound of a dubbed MP4 on a web server, without its picture: the file's index (moov)
/// says where every audio frame lies, and only those bytes are asked for — many stretches per
/// request (an HTTP multi-range request), so a two-hour film's Persian track (≈ 100 MB) comes
/// instead of the whole file (1–2 GB). The frames are written out as a plain audio file
/// (AAC as ADTS, AC-3, E-AC-3 or MP3), which then goes through the sync like any dub file.
/// </summary>
public static class Mp4Audio
{
    private const int RangesPerRequest = 280;   // keeps the Range header near 7 KB (servers allow 8 KB)
    private const int MergeGap = 128;           // a few bytes of picture between two frames: one stretch
    private const int Parallel = 6;
    private const long MaxIndex = 96L << 20;

    /// <summary>A file name that is (probably) an MP4 container.</summary>
    public static bool LooksLikeMp4(string url)
    {
        var path = url.Split('?')[0];
        var q = url.Contains('?') ? url[(url.IndexOf('?') + 1)..] : "";
        return Ext(path) || q.Split('&').Any(p => Ext(Uri.UnescapeDataString(p)));
        static bool Ext(string s) => s.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase)
            || s.EndsWith(".mov", StringComparison.OrdinalIgnoreCase) || s.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A sound file by its name (in the address or its query): fetched whole, it is only sound.</summary>
    public static bool LooksLikeAudio(string url)
    {
        var path = url.Split('?')[0];
        var q = url.Contains('?') ? url[(url.IndexOf('?') + 1)..] : "";
        return Ext(path) || q.Split('&').Any(p => Ext(Uri.UnescapeDataString(p)));
        static bool Ext(string s) => Path.GetExtension(s).ToLowerInvariant() is ".mka" or ".m4a" or ".mp3" or ".ac3" or ".eac3" or ".ec3"
            or ".aac" or ".dts" or ".opus" or ".ogg" or ".oga" or ".flac" or ".wav" or ".wma";
    }

    /// <summary>The server answers a request for two separate stretches with just those (not the whole file).</summary>
    public static async Task<bool> ServesRangesAsync(string url, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(12));
            using var req = Request(url, headers);
            req.Headers.Range = new RangeHeaderValue();
            req.Headers.Range.Ranges.Add(new RangeItemHeaderValue(0, 3));
            req.Headers.Range.Ranges.Add(new RangeItemHeaderValue(8, 11));
            using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            return resp.StatusCode == HttpStatusCode.PartialContent && resp.Content.Headers.ContentType?.MediaType == "multipart/byteranges";
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { Log.Info("mp4audio: range check failed: " + ex.Message); return false; }
    }

    private sealed record Track(int Index, string Codec, string? Lang, string? Name, byte[]? Asc, int Channels, long[] Offsets, int[] Sizes);

    /// <summary>
    /// Writes the copy's Persian track to <paramref name="outputStem"/> + its own extension and
    /// returns that path. Throws <see cref="AudioOnlyUnavailableException"/> when the copy cannot
    /// give its sound alone.
    /// </summary>
    public static async Task<string> FetchAsync(string url, IReadOnlyDictionary<string, string>? headers, string outputStem,
        IProgress<double>? progress, CancellationToken ct)
    {
        // 1. the boxes at the top of the file, to its index (at the start or at the end)
        var (finalUrl, total) = await ProbeAsync(url, headers, ct);
        long pos = 0;
        byte[]? moov = null;
        while (pos + 8 <= total)
        {
            var h = await RangeAsync(finalUrl, headers, pos, Math.Min(total - 1, pos + 15), ct);
            long size = BinaryPrimitives.ReadUInt32BigEndian(h);
            var type = Encoding.ASCII.GetString(h, 4, 4);
            if (size == 1) size = (long)BinaryPrimitives.ReadUInt64BigEndian(h.AsSpan(8));
            else if (size == 0) size = total - pos;
            if (size < 8) throw new AudioOnlyUnavailableException(L.T("فایل MP4 سالم نیست", "The MP4 file is damaged"));
            if (type == "moof") throw new AudioOnlyUnavailableException(L.T("این فایل تکه‌تکه (fragmented) است", "This file is fragmented"));
            if (type == "moov")
            {
                if (size > MaxIndex) throw new AudioOnlyUnavailableException(L.T("فهرست فایل بیش از اندازه بزرگ است", "The file index is too large"));
                moov = await RangeAsync(finalUrl, headers, pos, pos + size - 1, ct);
                break;
            }
            pos += size;
        }
        if (moov == null) throw new AudioOnlyUnavailableException(L.T("فایل MP4 نیست یا فهرستش پیدا نشد", "Not an MP4 file, or its index wasn't found"));

        // 2. its sound tracks; the one in the viewer's language (Persian by default)
        var tracks = Tracks(moov);
        if (tracks.Count == 0) throw new AudioOnlyUnavailableException(L.T("صدایی در این فایل نیست", "There's no audio in this file"));
        var target = TargetLanguage.Current;
        var t = tracks.FirstOrDefault(x => TargetLanguage.Matches(target, x.Lang))
            ?? tracks.FirstOrDefault(x => x.Name != null && DubRender.TitleNames(target, x.Name))
            ?? (tracks.Count > 1 && target.Code != "en" ? tracks.FirstOrDefault(x => x.Lang is not ("eng" or "en")) : null)
            ?? tracks[0];
        string ext = t.Codec switch { "mp4a" when t.Asc != null => ".aac", "mp3" => ".mp3", "ac-3" => ".ac3", "ec-3" => ".eac3", _ => "" };
        if (ext.Length == 0) throw new AudioOnlyUnavailableException(L.T("نوع صدای این فایل (", "This file's audio type (") + t.Codec + L.T(") جدا خواندنی نیست", ") can't be read on its own"));
        long audioBytes = t.Sizes.Sum(s => (long)s);
        Log.Info($"mp4audio: {tracks.Count} sound track(s); taking #{t.Index} {t.Codec} {t.Channels} ch lang={t.Lang ?? "-"}: {t.Sizes.Length} frames, {audioBytes / 1e6:0.0} MB of {total / 1e6:0} MB");

        // 3. the frames' stretches, in the track's order, a request's worth at a time
        var batches = new List<(int First, int Count, List<(long From, long To)> Ranges)>();
        {
            int first = 0;
            var ranges = new List<(long From, long To)>();
            for (int i = 0; i < t.Offsets.Length; i++)
            {
                long a = t.Offsets[i], b = a + t.Sizes[i] - 1;
                if (ranges.Count > 0 && a >= ranges[^1].From && a <= ranges[^1].To + 1 + MergeGap)
                    ranges[^1] = (ranges[^1].From, Math.Max(ranges[^1].To, b));
                else
                {
                    if (ranges.Count == RangesPerRequest) { batches.Add((first, i - first, ranges)); first = i; ranges = new(); }
                    ranges.Add((a, b));
                }
            }
            if (ranges.Count > 0) batches.Add((first, t.Offsets.Length - first, ranges));
        }

        var tmp = outputStem + ext + ".part";
        var output = outputStem + ext;
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        // the requests still under way stop with the first that fails
        using var work = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            await using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16))
            {
                var pending = new Dictionary<int, Task<List<(long From, byte[] Data)>>>();
                int next = 0, started = 0;
                while (next < batches.Count)
                {
                    while (started < batches.Count && started < next + Parallel)
                    {
                        var r = batches[started].Ranges;
                        pending[started] = MultiRangeAsync(finalUrl, headers, r, work.Token);
                        started++;
                    }
                    var parts = await pending[next];
                    pending.Remove(next);
                    var (bf, bc, _) = batches[next];
                    int pi = 0;
                    for (int i = bf; i < bf + bc; i++)
                    {
                        long a = t.Offsets[i];
                        while (pi < parts.Count && a >= parts[pi].From + parts[pi].Data.Length) pi++;
                        int k = pi;
                        if (k >= parts.Count || a < parts[k].From) k = parts.FindIndex(p => a >= p.From && a + t.Sizes[i] <= p.From + p.Data.Length);
                        if (k < 0) throw new IOException("the server left out part of the sound");
                        var frame = parts[k].Data.AsMemory((int)(a - parts[k].From), t.Sizes[i]);
                        if (ext == ".aac") await fs.WriteAsync(Adts(t.Asc!, t.Sizes[i]), ct);
                        await fs.WriteAsync(frame, ct);
                    }
                    next++;
                    progress?.Report(next / (double)batches.Count);
                }
            }
            File.Move(tmp, output, true);
            return output;
        }
        catch
        {
            work.Cancel();
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { /* best effort */ }
            throw;
        }
    }

    // ------------------------------------------------------------ HTTP

    private static HttpRequestMessage Request(string url, IReadOnlyDictionary<string, string>? headers)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (headers != null)
            foreach (var (k, v) in headers)
                if (k.Equals("Referer", StringComparison.OrdinalIgnoreCase)) { if (Uri.TryCreate(v, UriKind.Absolute, out var r)) req.Headers.Referrer = r; }
                else if (k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) { req.Headers.UserAgent.Clear(); req.Headers.TryAddWithoutValidation(k, v); }
                else req.Headers.TryAddWithoutValidation(k, v);
        return req;
    }

    /// <summary>The address after redirects, and the file's size.</summary>
    private static async Task<(string Url, long Total)> ProbeAsync(string url, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        using var req = Request(url, headers);
        req.Headers.Range = new RangeHeaderValue(0, 0);
        using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (resp.StatusCode != HttpStatusCode.PartialContent || resp.Content.Headers.ContentRange?.Length is not long total)
            throw new AudioOnlyUnavailableException(resp.IsSuccessStatusCode ? L.T("سرور فقط کل فایل را می‌دهد", "The server only provides the whole file") : L.T("سرور فایل را نداد (", "The server didn't provide the file (") + (int)resp.StatusCode + ")");
        if (resp.Content.Headers.ContentType?.MediaType is "text/html") throw new AudioOnlyUnavailableException(L.T("سرور به‌جای فایل یک صفحهٔ وب داد", "The server returned a web page instead of the file"));
        return (resp.RequestMessage?.RequestUri?.ToString() ?? url, total);
    }

    private static async Task<byte[]> RangeAsync(string url, IReadOnlyDictionary<string, string>? headers, long from, long to, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var req = Request(url, headers);
                req.Headers.Range = new RangeHeaderValue(from, to);
                using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.StatusCode != HttpStatusCode.PartialContent) throw new AudioOnlyUnavailableException(L.T("سرور فقط کل فایل را می‌دهد", "The server only provides the whole file"));
                var data = await resp.Content.ReadAsByteArrayAsync(ct);
                if (data.Length != to - from + 1) throw new IOException("short answer");
                return data;
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && attempt < 3 && !ct.IsCancellationRequested)
            {
                await Task.Delay(800 * (attempt + 1), ct);
            }
        }
    }

    /// <summary>Several stretches in one request: the multipart/byteranges answer, part by part.</summary>
    private static async Task<List<(long From, byte[] Data)>> MultiRangeAsync(string url, IReadOnlyDictionary<string, string>? headers,
        List<(long From, long To)> ranges, CancellationToken ct)
    {
        if (ranges.Count == 1) return new() { (ranges[0].From, await RangeAsync(url, headers, ranges[0].From, ranges[0].To, ct)) };
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                using var req = Request(url, headers);
                req.Headers.Range = new RangeHeaderValue();
                foreach (var (a, b) in ranges) req.Headers.Range.Ranges.Add(new RangeItemHeaderValue(a, b));
                using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.StatusCode != HttpStatusCode.PartialContent) throw new AudioOnlyUnavailableException(L.T("سرور فقط کل فایل را می‌دهد", "The server only provides the whole file"));
                var type = resp.Content.Headers.ContentType;
                if (type?.MediaType != "multipart/byteranges")
                {
                    // one stretch covering them all: only when it is not much more than asked for
                    var cr = resp.Content.Headers.ContentRange;
                    long want = ranges.Sum(r => r.To - r.From + 1);
                    if (cr?.From is not long f || cr.To is not long e || f > ranges[0].From || e < ranges[^1].To || e - f + 1 > want * 3 + (1 << 20))
                        throw new AudioOnlyUnavailableException(L.T("سرور تکه‌های جدا را با هم نمی‌دهد", "The server doesn't serve separate ranges together"));
                    var all = await resp.Content.ReadAsByteArrayAsync(ct);
                    return new() { (f, all) };
                }
                var boundary = type.Parameters.FirstOrDefault(p => p.Name.Equals("boundary", StringComparison.OrdinalIgnoreCase))?.Value?.Trim('"')
                    ?? throw new IOException("no boundary");
                var body = await resp.Content.ReadAsByteArrayAsync(ct);
                return Parts(body, boundary);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException && attempt < 3 && !ct.IsCancellationRequested)
            {
                await Task.Delay(800 * (attempt + 1), ct);
            }
        }
    }

    internal static List<(long From, byte[] Data)> Parts(byte[] body, string boundary)
    {
        var list = new List<(long, byte[])>();
        var marker = Encoding.ASCII.GetBytes("--" + boundary);
        int at = IndexOf(body, marker, 0);
        while (at >= 0)
        {
            int p = at + marker.Length;
            if (p + 1 < body.Length && body[p] == '-' && body[p + 1] == '-') break; // the closing boundary
            int headEnd = IndexOf(body, "\r\n\r\n"u8.ToArray(), p);
            if (headEnd < 0) break;
            var head = Encoding.ASCII.GetString(body, p, headEnd - p);
            var m = System.Text.RegularExpressions.Regex.Match(head, @"Content-Range:\s*bytes\s+(\d+)-(\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) throw new IOException("a part without its range");
            long from = long.Parse(m.Groups[1].Value), to = long.Parse(m.Groups[2].Value);
            int start = headEnd + 4, len = checked((int)(to - from + 1));
            if (start + len > body.Length) throw new IOException("a part cut short");
            list.Add((from, body.AsSpan(start, len).ToArray()));
            at = IndexOf(body, marker, start + len);
        }
        if (list.Count == 0) throw new IOException("an empty multipart answer");
        return list;
    }

    private static int IndexOf(byte[] hay, byte[] needle, int from)
    {
        var i = hay.AsSpan(from).IndexOf(needle);
        return i < 0 ? -1 : from + i;
    }

    // ------------------------------------------------------------ the index

    private static IEnumerable<(string Type, int Start, int End)> Boxes(byte[] b, int o, int e)
    {
        while (o + 8 <= e)
        {
            long s = BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(o));
            int h = 8;
            if (s == 1) { s = (long)BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(o + 8)); h = 16; }
            else if (s == 0) s = e - o;
            if (s < h || o + s > e) yield break;
            yield return (Encoding.ASCII.GetString(b, o + 4, 4), o + h, (int)(o + s));
            o += (int)s;
        }
    }

    private static (int Start, int End)? Find(byte[] b, int o, int e, params string[] path)
    {
        foreach (var (t, s, en) in Boxes(b, o, e))
            if (t == path[0]) return path.Length == 1 ? (s, en) : Find(b, s, en, path[1..]);
        return null;
    }

    private static List<Track> Tracks(byte[] moov)
    {
        var list = new List<Track>();
        int index = 0;
        foreach (var (type, ts, te) in Boxes(moov, 8, moov.Length))
        {
            if (type != "trak") continue;
            index++;
            var hdlr = Find(moov, ts, te, "mdia", "hdlr");
            if (hdlr == null || Encoding.ASCII.GetString(moov, hdlr.Value.Start + 8, 4) != "soun") continue;
            string? name = hdlr.Value.End - hdlr.Value.Start > 25 ? Encoding.UTF8.GetString(moov, hdlr.Value.Start + 24, hdlr.Value.End - hdlr.Value.Start - 24).Trim('\0', ' ') : null;
            string? lang = null;
            if (Find(moov, ts, te, "mdia", "mdhd") is { } mdhd)
            {
                int lo = mdhd.Start + (moov[mdhd.Start] == 1 ? 32 : 20);
                int packed = BinaryPrimitives.ReadUInt16BigEndian(moov.AsSpan(lo));
                lang = new string(new[] { (char)(((packed >> 10) & 31) + 0x60), (char)(((packed >> 5) & 31) + 0x60), (char)((packed & 31) + 0x60) });
            }
            if (Find(moov, ts, te, "mdia", "minf", "stbl") is not { } stbl) continue;
            var (ss, se) = stbl;
            var stsd = Find(moov, ss, se, "stsd");
            var stsz = Find(moov, ss, se, "stsz");
            var stsc = Find(moov, ss, se, "stsc");
            var stco = Find(moov, ss, se, "stco");
            var co64 = Find(moov, ss, se, "co64");
            if (stsd == null || stsz == null || stsc == null || (stco == null && co64 == null)) continue;

            // the sample description: codec, channels, and for AAC its configuration
            int d = stsd.Value.Start + 8;
            string codec = Encoding.ASCII.GetString(moov, d + 4, 4);
            int channels = BinaryPrimitives.ReadUInt16BigEndian(moov.AsSpan(d + 8 + 16));
            byte[]? asc = null;
            if (codec == "mp4a")
            {
                int version = BinaryPrimitives.ReadUInt16BigEndian(moov.AsSpan(d + 8 + 8));
                int child = d + 8 + 28 + (version == 1 ? 16 : version == 2 ? 36 : 0);
                int dEnd = d + (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(d));
                if (Find(moov, child, dEnd, "esds") is { } esds)
                {
                    var (oti, cfg) = Esds(moov, esds.Start + 4, esds.End);
                    if (oti is 0x6B or 0x69) codec = "mp3";
                    else asc = cfg;
                }
            }

            int n = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(stsz.Value.Start + 8));
            int fixedSize = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(stsz.Value.Start + 4));
            var sizes = new int[n];
            for (int i = 0; i < n; i++) sizes[i] = fixedSize != 0 ? fixedSize : (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(stsz.Value.Start + 12 + 4 * i));
            bool is64 = co64 != null;
            var co = (co64 ?? stco)!.Value;
            int nc = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(co.Start + 4));
            var chunk = new long[nc];
            for (int i = 0; i < nc; i++)
                chunk[i] = is64 ? (long)BinaryPrimitives.ReadUInt64BigEndian(moov.AsSpan(co.Start + 8 + 8 * i)) : BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(co.Start + 8 + 4 * i));
            int ne = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(stsc.Value.Start + 4));
            var firstChunk = new int[ne];
            var perChunk = new int[ne];
            for (int i = 0; i < ne; i++)
            {
                firstChunk[i] = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(stsc.Value.Start + 8 + 12 * i));
                perChunk[i] = (int)BinaryPrimitives.ReadUInt32BigEndian(moov.AsSpan(stsc.Value.Start + 12 + 12 * i));
            }
            var offsets = new long[n];
            int si = 0, entry = 0;
            for (int c = 0; c < nc && si < n; c++)
            {
                while (entry + 1 < ne && firstChunk[entry + 1] <= c + 1) entry++;
                long o = chunk[c];
                for (int k = 0; k < perChunk[entry] && si < n; k++) { offsets[si] = o; o += sizes[si]; si++; }
            }
            if (si < n) { Array.Resize(ref offsets, si); Array.Resize(ref sizes, si); }
            list.Add(new Track(index, codec, lang, string.IsNullOrWhiteSpace(name) ? null : name, asc, channels, offsets, sizes));
        }
        return list;
    }

    /// <summary>The esds descriptors: the object type, and the decoder's own configuration (AudioSpecificConfig).</summary>
    private static (int Oti, byte[]? Config) Esds(byte[] b, int p, int end)
    {
        int oti = 0;
        byte[]? cfg = null;
        while (p < end)
        {
            int tag = b[p++];
            int len = 0;
            for (int i = 0; i < 4 && p < end; i++) { int x = b[p++]; len = (len << 7) | (x & 0x7F); if ((x & 0x80) == 0) break; }
            switch (tag)
            {
                case 3: // ES descriptor: id, flags, then its children
                    int flags = b[p + 2];
                    p += 3;
                    if ((flags & 0x80) != 0) p += 2;
                    if ((flags & 0x40) != 0) p += 1 + b[p];
                    if ((flags & 0x20) != 0) p += 2;
                    continue;
                case 4: // decoder config: object type, then the decoder-specific info
                    oti = b[p];
                    p += 13;
                    continue;
                case 5:
                    cfg = b.AsSpan(p, Math.Min(len, end - p)).ToArray();
                    return (oti, cfg);
                default:
                    p += len;
                    continue;
            }
        }
        return (oti, cfg);
    }

    /// <summary>The 7-byte ADTS header before one AAC frame (from the track's AudioSpecificConfig).</summary>
    internal static byte[] Adts(byte[] asc, int payload)
    {
        int aot = asc[0] >> 3;
        int freq = ((asc[0] & 7) << 1) | (asc[1] >> 7);
        int ch = (asc[1] >> 3) & 15;
        if (aot is 5 or 29) aot = 2; // HE-AAC: the core is AAC-LC (SBR is found by the decoder itself)
        if (aot < 1 || aot > 4) aot = 2;
        int len = payload + 7;
        return new[]
        {
            (byte)0xFF, (byte)0xF1,
            (byte)(((aot - 1) << 6) | (freq << 2) | ((ch >> 2) & 1)),
            (byte)(((ch & 3) << 6) | ((len >> 11) & 3)),
            (byte)((len >> 3) & 0xFF),
            (byte)(((len & 7) << 5) | 0x1F),
            (byte)0xFC,
        };
    }
}
