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
    private TaskCompletionSource _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile Rendition _target;
    private readonly Rendition[] _choices;
    private readonly Dictionary<long, (long Until, int Times)> _refused = [];
    public TrackItem[] Tracks { get; }
    public string Address { get; private set; } = "";
    private long _transferStarted;
    /// <summary>Where the stream goes on: the time stamp of the next segment (90 kHz), -1 before the first one.</summary>
    private long _expected = -1;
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

    /// <summary>False while this rendition is known not to answer: the stream stays on the one that plays.</summary>
    public bool Select(long id)
    {
        lock (_gate)
        {
            if (_target.Track.Id == id) return true;
            if (_refused.TryGetValue(id, out var refusal) && Environment.TickCount64 < refusal.Until) return false;
            _target = _choices.First(c => c.Track.Id == id);
            // how slow the old rendition was says nothing about the new one
            Interlocked.Exchange(ref _transferStarted, 0);
            _changed.TrySetResult();
            _changed = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return true;
        }
    }

    /// <summary>The chosen rendition did not answer several times: go on with the one that plays and leave the other alone for a while.</summary>
    private void Refuse(Rendition choice, Rendition playing)
    {
        lock (_gate)
        {
            int times = _refused.TryGetValue(choice.Track.Id, out var before) ? before.Times + 1 : 1;
            _refused[choice.Track.Id] = (Environment.TickCount64 + 60_000L * Math.Min(10, times * times), times);
            if (_target == choice) _target = playing;
        }
        Log.Warn($"tv: {choice.Track.Height}p does not answer, staying on {playing.Track.Height}p");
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

    /// <summary>
    /// One media segment and its first video time stamp. The time stamp is in the first packets: when it does
    /// not fit, the transfer stops there and no data is returned.
    /// </summary>
    private async Task<(byte[]? Bytes, long Pts)> FetchSegment(Uri url, Func<long, bool>? fits, CancellationToken ct)
    {
        const int limit = 16 * 1024 * 1024;
        using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK || response.Content.Headers.ContentLength > limit) throw new InvalidDataException();
        await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var data = new MemoryStream((int)(response.Content.Headers.ContentLength ?? 0));
        var chunk = new byte[32 * 1024];
        long pts = -1;
        int seen = 0, n;
        while ((n = await body.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (data.Length + n > limit) throw new InvalidDataException();
            data.Write(chunk, 0, n);
            if (pts >= 0) continue;
            int whole = (int)data.Length / 188 * 188;
            pts = VideoPts(data.GetBuffer().AsSpan(seen, whole - seen));
            seen = whole;
            if (pts >= 0 && fits?.Invoke(pts) == false) return (null, pts);
        }
        if (pts < 0 || data.Length % 188 != 0) throw new InvalidDataException();
        return (data.ToArray(), pts);
    }

    private static async Task<string> Manifest(HttpClient http, Uri url, CancellationToken ct) =>
        Encoding.UTF8.GetString(await Fetch(http, url, 256 * 1024, ct).ConfigureAwait(false)).TrimStart('\uFEFF');

    public static async Task<ContinuousHls?> Open(Uri address, long track, int mode, CancellationToken stop)
    {
        if (address.Scheme is not ("http" or "https") || address.UserInfo.Length != 0 ||
            !address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)) return null;
        var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false,
            AutomaticDecompression = DecompressionMethods.All, UseProxy = SettingsService.Current.ProxyMode != "none",
            MaxResponseDrainSize = 64 * 1024 }; // a transfer that was given up must not go on in the background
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
            _ = feed.Serve(server, path, feed._target, first.Number, list);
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

    // MPEG-TS PES video timestamps are 33-bit, at 90 kHz. They, not the sequence numbers, say which segment
    // of another rendition goes on where this one stops: RFC 8216 (6.3.2) lets every playlist count on its own.
    internal static long VideoPts(ReadOnlySpan<byte> data)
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

    internal static bool Aligned(long expected, long actual) =>
        expected >= 0 && actual >= 0 && Math.Abs(Ahead(actual, expected)) <= 9000;

    /// <summary>How far the time stamp <paramref name="to"/> lies after <paramref name="from"/> (90 kHz), across the 33-bit wraparound.</summary>
    internal static long Ahead(long from, long to)
    {
        long delta = (to - from) % (1L << 33);
        return delta > 1L << 32 ? delta - (1L << 33) : delta < -(1L << 32) ? delta + (1L << 33) : delta;
    }

    /// <summary>
    /// A first guess at the segment of another playlist that goes on at <paramref name="next"/>: the same number
    /// when that playlist has it, otherwise the same distance from the live edge. Its time stamp decides.
    /// </summary>
    internal static long Estimate(List<Segment> from, long next, List<Segment> to)
    {
        if (next >= to[0].Number && next <= to[^1].Number) return next;
        long waiting = from.Count == 0 ? 0 : from[^1].Number + 1 - next;
        return Math.Clamp(to[^1].Number + 1 - waiting, to[0].Number, to[^1].Number);
    }

    /// <summary>
    /// The number of the segment that starts <paramref name="seconds"/> after segment <paramref name="number"/>;
    /// it may still have to be published. Null when that is too far away for the same live timeline.
    /// </summary>
    internal static long? Step(List<Segment> list, long number, double seconds)
    {
        if (Math.Abs(seconds) > 60) return null;
        long i = number - list[0].Number;
        double Length(long k) => list[(int)Math.Clamp(k, 0, list.Count - 1)].Duration;
        for (; seconds > Length(i) / 2; i++) seconds -= Length(i);
        for (; -seconds > Length(i - 1) / 2; i--) seconds += Length(i - 1);
        return list[0].Number + i;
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

    /// <summary>A rendition as the feed knows it. Only the feed's own loop changes it.</summary>
    private sealed class Source(Rendition choice)
    {
        public readonly Rendition Choice = choice;
        public List<Segment> List = [];
        /// <summary>The segment that goes on where the stream is now, in this playlist's own numbers. Null until a time stamp has shown it.</summary>
        public long? Next;
        public int Failures, Misses;
        public long RetryAt;
    }

    private sealed record Part(List<Segment> List, Segment Segment, byte[]? Bytes, long Pts);

    /// <summary>One segment on its way.</summary>
    private sealed class Transfer(Source from, bool joins, CancellationToken stop)
    {
        public readonly Source From = from;
        /// <summary>From another rendition than the one that plays: only good when its time stamp fits.</summary>
        public readonly bool Joins = joins;
        public readonly bool Sure = from.Next != null;
        public readonly long Started = Environment.TickCount64;
        public readonly CancellationTokenSource Cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        /// <summary>Set with the segment's number as soon as its first packets show that it fits.</summary>
        public readonly TaskCompletionSource<long> Proven = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<Part> Work = null!;
        public bool IsProven => Proven.Task.IsCompleted;

        public async Task Drop()
        {
            Cancel.Cancel();
            try { await Work.ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { }
            Cancel.Dispose();
        }
    }

    private async Task<Part> Take(Transfer t, Source playing)
    {
        var (from, ct) = (t.From, t.Cancel.Token);
        var list = from.List;
        long number;
        if (from.Next is { } known)
        {
            number = known;
            // the list of a rendition that has not played for a while says nothing about now
            if (list.Count == 0 || (t.Joins && number > list[^1].Number)) list = await Load(from.Choice, ct).ConfigureAwait(false);
            while (number > list[^1].Number)
            {
                // A live playlist only moves forward. Far behind means that its numbers started again.
                if (number - list[^1].Number > list.Count + 1) throw new InvalidDataException();
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(list[^1].Duration / 4, .25, 2)), ct).ConfigureAwait(false);
                list = await Load(from.Choice, ct).ConfigureAwait(false);
            }
        }
        else
        {
            var (old, next) = (playing.List, playing.Next!.Value);
            list = await Load(from.Choice, ct).ConfigureAwait(false);
            number = Estimate(old, next, list);
        }
        var segment = list.FirstOrDefault(s => s.Number == number) ?? throw new InvalidDataException();
        long started = 0;
        void Watch()
        {
            // only the chosen rendition's own speed says whether it is too heavy for the line
            if (from.Choice != _target) return;
            started = Environment.TickCount64;
            Interlocked.Exchange(ref _transferStarted, started);
        }
        if (!t.Joins) Watch();
        try
        {
            var (bytes, pts) = await FetchSegment(segment.Url, !t.Joins ? null : first =>
            {
                if (!Aligned(Interlocked.Read(ref _expected), first)) return false;
                t.Cancel.CancelAfter(TimeSpan.FromSeconds(25));
                Watch();
                t.Proven.TrySetResult(number);
                return true;
            }, ct).ConfigureAwait(false);
            return new(list, segment, bytes, pts);
        }
        finally { if (started != 0) Interlocked.CompareExchange(ref _transferStarted, 0, started); }
    }

    private Transfer Begin(Source from, Source playing)
    {
        var t = new Transfer(from, from != playing, _stop);
        t.Cancel.CancelAfter(TimeSpan.FromSeconds(t.Joins ? 15 + playing.List[^1].Duration : 25));
        t.Work = Take(t, playing);
        return t;
    }

    private async Task Serve(TcpListener server, string path, Rendition start, long number, List<Segment> list)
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
                int n = await stream.ReadAsync(header.AsMemory(used), timeout.Token).ConfigureAwait(false);
                if (n <= 0) throw new IOException();
                used += n;
                if (header.AsSpan(0, used).IndexOf("\r\n\r\n"u8) >= 0) break;
            }
            if (!Encoding.ASCII.GetString(header, 0, used).StartsWith("GET " + path + " HTTP/1.", StringComparison.Ordinal))
                throw new InvalidDataException();
            await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n"u8.ToArray(), timeout.Token).ConfigureAwait(false);
            var sources = _choices.Select(c => new Source(c)).ToArray();
            var playing = sources.First(c => c.Choice == start);
            (playing.List, playing.Next) = (list, number);
            await Feed(stream, sources, playing).ConfigureAwait(false);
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

    /// <summary>
    /// Sends one segment after another. A newly chosen rendition is looked up beside the one that plays, which
    /// goes on until the first packets of the new one prove to continue the same timeline.
    /// </summary>
    private async Task Feed(Stream stream, Source[] sources, Source playing)
    {
        var counters = new Continuity();
        Transfer? keep = null, join = null;
        Exception? lost = null;
        int beaten = 0;

        async Task Send(Source from, Part part)
        {
            bool switched = from != playing;
            counters.Join(part.Bytes!, switched);
            await stream.WriteAsync(part.Bytes, _stop).ConfigureAwait(false);
            if (switched) Log.Info($"tv: continuous switch at segment {part.Segment.Number}, PTS delta {Ahead(_expected, part.Pts) / 90} ms, {from.Choice.Track.Height}p");
            Interlocked.Exchange(ref _expected, (part.Pts + (long)Math.Round(part.Segment.Duration * 90000)) % (1L << 33));
            (from.List, from.Next, from.Failures, from.Misses) = (part.List, part.Segment.Number, 0, 0);
            foreach (var s in sources) s.Next++; // stays null where the place is not known yet
            playing = from;
        }

        try
        {
            while (true)
            {
                _stop.ThrowIfCancellationRequested();
                Rendition target;
                Task changed;
                lock (_gate) { target = _target; changed = _changed.Task; }
                long now = Environment.TickCount64;
                var chosen = sources.First(c => c.Choice == target);
                if (join != null && join.From != chosen)
                {
                    await join.Drop().ConfigureAwait(false);
                    join = null;
                    lost = null;
                }
                if (chosen == playing) beaten = 0;
                else if (join == null && _expected >= 0 && now >= chosen.RetryAt) join = Begin(chosen, playing);
                if (join == null && lost != null) throw lost;

                // Two servers can publish at a slightly different pace: when the old rendition was ready first
                // twice in a row, wait for the new one, but not for ever.
                long patience = join is { Sure: true } && beaten >= 2 ? join.Started + 2000 + (long)(1000 * playing.List[^1].Duration) - now : 0;
                if (keep == null && lost == null && patience <= 0 && join?.IsProven != true) keep = Begin(playing, playing);

                var waits = new List<Task> { changed };
                if (keep != null) waits.Add(keep.Work);
                if (join != null) waits.Add(join.Work);
                if (join is { IsProven: false }) waits.Add(join.Proven.Task);
                if (keep == null && patience > 0) waits.Add(Task.Delay((int)patience, _stop));
                if (join == null && chosen != playing && _expected >= 0) waits.Add(Task.Delay((int)Math.Max(1, chosen.RetryAt - now), _stop));
                await Task.WhenAny(waits).ConfigureAwait(false);

                if (join is { Work.IsCompleted: true })
                {
                    var (done, to) = (join, join.From);
                    join = null;
                    Part part;
                    try { part = await done.Work.ConfigureAwait(false); }
                    catch (Exception ex) when (ex is not OutOfMemoryException && !_stop.IsCancellationRequested)
                    {
                        (to.List, to.Next) = ([], null);
                        to.RetryAt = Environment.TickCount64 + 1000 * ++to.Failures;
                        Log.Info($"tv: {to.Choice.Track.Height}p not ready ({ex.GetType().Name}), {playing.Choice.Track.Height}p goes on");
                        if (to.Failures >= 3)
                        {
                            to.Failures = 0;
                            Refuse(to.Choice, playing.Choice);
                        }
                        continue;
                    }
                    finally { done.Cancel.Dispose(); }
                    if (part.Bytes != null && Aligned(_expected, part.Pts))
                    {
                        if (keep != null) await keep.Drop().ConfigureAwait(false);
                        (keep, lost, beaten) = (null, null, 0);
                        await Send(to, part).ConfigureAwait(false);
                        continue;
                    }
                    // Another place of the same timeline: its time stamp tells how far to go. Segments that start
                    // elsewhere, or another timeline altogether, are libavformat's to join.
                    to.Next = Step(part.List, part.Segment.Number, Ahead(part.Pts, _expected) / 90000.0);
                    to.List = part.List;
                    if (to.Next == null || to.Next == part.Segment.Number || ++to.Misses > 4) throw new InvalidDataException();
                    continue;
                }
                if (join is { IsProven: true })
                {
                    if (keep is { Work.IsCompletedSuccessfully: false })
                    {
                        await keep.Drop().ConfigureAwait(false);
                        keep = null;
                    }
                    if (keep == null) continue;
                    join.From.Next = join.Proven.Task.Result;
                }
                if (keep is { Work.IsCompleted: true })
                {
                    var done = keep;
                    keep = null;
                    try { await Send(playing, await done.Work.ConfigureAwait(false)).ConfigureAwait(false); }
                    catch (Exception ex) when (join != null && !done.Work.IsCompletedSuccessfully && !_stop.IsCancellationRequested)
                    {
                        lost = ex; // the old rendition is gone: the new one is the way on
                        continue;
                    }
                    finally { done.Cancel.Dispose(); }
                    // The place it was fetched for has passed. One that is still being looked up can go on:
                    // it is compared with the place the stream has reached.
                    if (join != null && (join.Sure || join.IsProven))
                    {
                        await join.Drop().ConfigureAwait(false);
                        join = null;
                        beaten++;
                    }
                }
            }
        }
        finally
        {
            if (keep != null) await keep.Drop().ConfigureAwait(false);
            if (join != null) await join.Drop().ConfigureAwait(false);
        }
    }
}
