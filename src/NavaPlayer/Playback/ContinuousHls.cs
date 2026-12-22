using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

// A single MPEG-TS input keeps mpv's decoded frames and audio queue across a switch.
// Only handle simple, same-origin muxed live playlists. Leave all other HLS to libavformat.
internal sealed class ContinuousHls
{
    internal record Rendition(TrackItem Track, Uri Playlist);
    internal record Segment(long Number, double Duration, Uri Url);
    private readonly HttpClient _http;
    private readonly CancellationToken _stop;
    private readonly object _gate = new();
    private CancellationTokenSource? _transfer;
    private volatile int _revision;
    private volatile Rendition _target;
    private readonly Rendition[] _choices;
    public TrackItem[] Tracks { get; }
    public string Address { get; private set; } = "";
    private long _transferStarted;
    public bool Late(long now, double buffer)
    {
        long start = Interlocked.Read(ref _transferStarted);
        return start > 0 && now - start >= 1500 && buffer < 3;
    }
    public long TargetId => _target.Track.Id;

    private ContinuousHls(HttpClient http, Rendition[] choices, long track, CancellationToken stop)
    {
        _http = http;
        _stop = stop;
        _choices = choices;
        Tracks = choices.Select(c => c.Track).ToArray();
        _target = choices.FirstOrDefault(c => c.Track.Id == track) ?? choices[^1];
    }

    public void Select(long id)
    {
        lock (_gate)
        {
            if (_target.Track.Id == id) return;
            _target = _choices.First(c => c.Track.Id == id);
            _revision++;
            // The segment hasn't been committed yet. Retry the same number at the new rate.
            _transfer?.Cancel();
        }
    }

    private static Uri Resolve(Uri origin, string path)
    {
        if (path.Length > 8192 || !Uri.TryCreate(origin, path, out var uri) ||
            uri.Scheme != origin.Scheme || uri.Authority != origin.Authority ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0) throw new InvalidDataException();
        return uri;
    }

    internal static Rendition[] Master(Uri uri, string body)
    {
        var lines = body.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0 || lines[0] != "#EXTM3U" || lines.Any(l => l.StartsWith("#EXT-X-MEDIA:") ||
            l.StartsWith("#EXT-X-SESSION-KEY:") || l.StartsWith("#EXT-X-DEFINE:"))) return [];
        var choices = new List<Rendition>();
        for (int i = 1; i < lines.Length; i++)
        {
            string line = lines[i];
            if (!line.StartsWith("#EXT-X-STREAM-INF:")) continue;
            if (++i >= lines.Length || lines[i].StartsWith('#') || choices.Count >= 16 ||
                line.Length > 4096 || line.Contains("AUDIO=") || line.Contains("VIDEO=") || line.Contains("SUBTITLES=")) return [];
            var size = Regex.Match(line, @"[:,]RESOLUTION=(\d+)x(\d+)(?:,|$)");
            var rate = Regex.Match(line, @"[:,]BANDWIDTH=(\d+)(?:,|$)");
            if (!int.TryParse(size.Groups[1].Value, out int w) || !int.TryParse(size.Groups[2].Value, out int h)
                || w is < 1 or > 8192 || h is < 1 or > 4320 || !long.TryParse(rate.Groups[1].Value, out var bps)
                || bps is < 1 or > 100000000 || (line.Contains("CODECS=") && !line.Contains("avc1", StringComparison.OrdinalIgnoreCase))) return [];
            choices.Add(new(new TrackItem { Type = "video", Id = choices.Count + 1, Height = h, Width = w, HlsRate = bps },
                Resolve(uri, lines[i])));
        }
        return choices.Count < 2 ? [] : choices.OrderBy(c => c.Track.Height).ThenBy(c => c.Track.HlsRate).ToArray();
    }

    internal static List<Segment> Window(Uri uri, string body)
    {
        long seq = -1;
        double duration = 0;
        var segments = new List<Segment>();
        foreach (var line in body.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("#EXT-X-MEDIA-SEQUENCE:"))
            {
                if (seq != -1 || !long.TryParse(line.Split(':')[1], out seq) || seq < 0 || seq > long.MaxValue - 10000) return [];
            }
            else if (line.StartsWith("#EXTINF:"))
            {
                if (!double.TryParse(line[8..].Split(',')[0], NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out duration) || duration is <= 0 or > 15) return [];
            }
            else if (!line.StartsWith('#'))
            {
                if (duration == 0 || seq < 0 || segments.Count >= 1000) return [];
                var url = Resolve(uri, line);
                if (!url.AbsolutePath.EndsWith(".ts", StringComparison.OrdinalIgnoreCase)) return [];
                segments.Add(new(seq++, duration, url));
                duration = 0;
            }
            else if (line.StartsWith("#EXT-X-") && !line.StartsWith("#EXT-X-TARGETDURATION:") &&
                !line.StartsWith("#EXT-X-VERSION:") && !line.StartsWith("#EXT-X-PROGRAM-DATE-TIME:") &&
                line != "#EXT-X-INDEPENDENT-SEGMENTS") return [];
        }
        return segments;
    }

    private static async Task<byte[]> Fetch(HttpClient http, Uri url, int limit, CancellationToken ct)
    {
        using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > limit)
            throw new InvalidDataException();
        await response.Content.LoadIntoBufferAsync(limit, ct).ConfigureAwait(false);
        return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
    }

    private static async Task<string> Manifest(HttpClient http, Uri url, CancellationToken ct) =>
        Encoding.UTF8.GetString(await Fetch(http, url, 256 * 1024, ct).ConfigureAwait(false)).TrimStart('\uFEFF');

    public static async Task<ContinuousHls?> Open(Uri address, long track, int mode, CancellationToken stop)
    {
        if (address.Scheme is not ("http" or "https") || address.UserInfo.Length != 0 ||
            !address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) return null;
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All, UseProxy = SettingsService.Current.ProxyMode != "none" };
        if (SettingsService.Current.ProxyMode == "custom" && Net.ProxyUrl is { } proxy) handler.Proxy = new WebProxy(proxy);
        var http = new HttpClient(handler);
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Net.ChromeUserAgent);
        try
        {
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(stop);
            probe.CancelAfter(TimeSpan.FromSeconds(3));
            var choices = Master(address, await Manifest(http, address, probe.Token).ConfigureAwait(false));
            if (choices.Length < 2) throw new InvalidDataException();
            var feed = new ContinuousHls(http, choices, track, stop);
            var list = await feed.Load(feed._target, probe.Token).ConfigureAwait(false);
            if (list.Count < 3) throw new InvalidDataException();
            int behind = mode == 0 ? 2 : mode == 2 ? 6 : 3;
            var first = list[Math.Max(0, list.Count - behind)];
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start(1);
            string path = "/" + Guid.NewGuid().ToString("N") + ".ts";
            feed.Address = "http://" + server.LocalEndpoint + path;
            _ = feed.Serve(server, path, first.Number, list);
            return feed;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            http.Dispose();
            return null;
        }
    }

    private async Task<List<Segment>> Load(Rendition choice, CancellationToken ct)
    {
        var list = Window(choice.Playlist, await Manifest(_http, choice.Playlist, ct).ConfigureAwait(false));
        return list.Count > 0 ? list : throw new InvalidDataException();
    }

    // MPEG-TS PES video timestamps are 33-bit, at 90 kHz. Refuse a switch to an
    // unrelated timeline even if two providers reuse the same sequence numbers.
    internal static long VideoPts(byte[] data)
    {
        if (data.Length % 188 != 0) return -1;
        for (int i = 0; i < data.Length; i += 188)
        {
            if (data[i] != 0x47) return -1;
            if ((data[i + 1] & 0x40) == 0 || (data[i + 3] & 0x10) == 0) continue;
            int p = i + 4 + ((data[i + 3] & 0x20) != 0 ? 1 + data[i + 4] : 0);
            if (p + 14 > i + 188 || data[p] != 0 || data[p + 1] != 0 || data[p + 2] != 1 ||
                (data[p + 3] & 0xf0) != 0xe0 || (data[p + 7] & 0x80) == 0) continue;
            return ((long)(data[p + 9] & 14) << 29) + (data[p + 10] << 22) +
                ((data[p + 11] >> 1) << 15) + (data[p + 12] << 7) + (data[p + 13] >> 1);
        }
        return -1;
    }

    internal static bool Aligned(long expected, long actual)
    {
        if (actual < 0) return false;
        long delta = Math.Abs(expected - actual);
        return Math.Min(delta, Math.Abs((1L << 33) - delta)) <= 9000;
    }

    // Each encoder maintains its own 4-bit packet continuity counter for each PID.
    // Shift counters at joins only. Keep gaps inside a rendition visible to the decoder.
    internal sealed class Continuity
    {
        private readonly int[] _last = Enumerable.Repeat(-1, 8192).ToArray();
        private readonly int[] _offset = new int[8192];
        public void Join(byte[] data, bool switched)
        {
            if (switched) Array.Fill(_offset, -1);
            for (int i = 0; i < data.Length; i += 188)
            {
                if (i + 188 > data.Length || data[i] != 0x47) throw new InvalidDataException();
                int pid = (data[i + 1] & 31) * 256 + data[i + 2];
                if (pid == 8191) continue;
                int flags = data[i + 3], cc = flags & 15;
                if (_offset[pid] < 0)
                    _offset[pid] = _last[pid] < 0 ? 0 : (_last[pid] + ((flags >> 4) & 1) - cc) & 15;
                _last[pid] = (cc + _offset[pid]) & 15;
                data[i + 3] = (byte)((flags & 240) | _last[pid]);
            }
        }
    }

    private async Task Serve(TcpListener server, string path, long number, List<Segment> list)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var client = await server.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
            server.Stop();
            using var stream = client.GetStream();
            var header = new byte[8192];
            int used = 0;
            while (used < header.Length)
            {
                int n = await stream.ReadAsync(header.AsMemory(used), timeout.Token);
                if (n <= 0) throw new IOException();
                used += n;
                if (header.AsSpan(0, used).IndexOf("\r\n\r\n"u8) >= 0) break;
            }
            if (!Encoding.ASCII.GetString(header, 0, used).StartsWith("GET " + path + " HTTP/1.", StringComparison.Ordinal))
                throw new InvalidDataException();
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n"u8.ToArray(), timeout.Token);
            var loaded = _target;
            var previous = loaded;
            var counters = new Continuity();
            long expected = -1;
            while (!_stop.IsCancellationRequested)
            {
                using var transfer = CancellationTokenSource.CreateLinkedTokenSource(_stop);
                transfer.CancelAfter(TimeSpan.FromSeconds(25));
                Rendition target;
                int revision;
                lock (_gate) { target = _target; revision = _revision; _transfer = transfer; }
                Segment segment;
                byte[] bytes;
                try
                {
                    if (target != loaded)
                    {
                        list = await Load(target, transfer.Token);
                        loaded = target;
                    }
                    while (number > list[^1].Number)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(list[^1].Duration / 4, .25, 2)), transfer.Token);
                        list = await Load(target, transfer.Token);
                    }
                    segment = list.FirstOrDefault(s => s.Number == number) ?? throw new InvalidDataException();
                    Interlocked.Exchange(ref _transferStarted, Environment.TickCount64);
                    bytes = await Fetch(_http, segment.Url, 16 * 1024 * 1024, transfer.Token);
                }
                catch (OperationCanceledException) when (!_stop.IsCancellationRequested && revision != _revision) { continue; }
                finally
                {
                    Interlocked.Exchange(ref _transferStarted, 0);
                    lock (_gate) _transfer = null;
                }
                long pts = VideoPts(bytes);
                if (pts < 0 || (target != previous && !Aligned(expected, pts))) throw new InvalidDataException();
                counters.Join(bytes, target != previous);
                await stream.WriteAsync(bytes, _stop);
                if (previous != target) Log.Info($"tv: continuous switch at segment {number}, PTS delta {(pts - expected) / 90} ms, {target.Track.Height}p");
                expected = pts + (long)Math.Round(segment.Duration * 90000);
                previous = target;
                number++;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!_stop.IsCancellationRequested)
            {
                Log.Warn("tv: use native stream on retry (" + ex.GetType().Name + ")");
            }
        }
        finally { server.Stop(); _http.Dispose(); }
    }
}
