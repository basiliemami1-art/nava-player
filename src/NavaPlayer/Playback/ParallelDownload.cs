using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Many download sites cap the speed of each connection, often below what the film needs: the first minutes come
/// from the opening burst and then playback keeps stopping. This fetches the file over a few connections at once and
/// hands it to mpv, in order, from an address on this computer. Used only once a single connection has fallen behind.
/// </summary>
internal sealed class ParallelDownload
{
    internal const int ChunkSize = 1 << 20;
    private const int Connections = 3, Ahead = 8, Keep = 16, MaxTries = 5;

    private sealed class Chunk(int size, CancellationToken stop)
    {
        public readonly byte[] Data = new byte[size];
        public readonly CancellationTokenSource Cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        public TaskCompletionSource Pulse = New();
        public int Filled;
        public bool Failed;
        public long Used;
        public static TaskCompletionSource New() => new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Reader { public long First, Last; }

    private readonly HttpClient _http;
    private readonly Uri _url;
    private readonly long _length;
    private readonly string _type, _path;
    private readonly CancellationToken _stop;
    private readonly SemaphoreSlim _slots = new(Connections);
    private readonly object _gate = new();
    private readonly Dictionary<long, Chunk> _chunks = [];
    private readonly HashSet<Reader> _readers = [];
    private int _limit = Connections;
    private long _clock;

    public string Address { get; }
    /// <summary>The server stopped serving parts of the file; the next try should be a plain connection.</summary>
    public bool Failed { get; private set; }

    private ParallelDownload(HttpClient http, Uri url, long length, string type, TcpListener server, CancellationToken stop)
    {
        (_http, _url, _length, _type, _stop) = (http, url, length, type, stop);
        _path = "/" + Guid.NewGuid().ToString("N") + Path.GetExtension(url.AbsolutePath);
        Address = "http://" + server.LocalEndpoint + _path;
        _ = Listen(server);
    }

    /// <summary>Null when the server cannot send parts of the file (or does not answer): play it the ordinary way.</summary>
    public static async Task<ParallelDownload?> Open(Uri url, CancellationToken stop)
    {
        if (url.Scheme is not ("http" or "https") || url.UserInfo.Length != 0) return null;
        var handler = new SocketsHttpHandler
        {
            UseCookies = false, AutomaticDecompression = DecompressionMethods.None, ConnectTimeout = TimeSpan.FromSeconds(10),
            UseProxy = SettingsService.Current.ProxyMode != "none",
        };
        if (SettingsService.Current.ProxyMode == "custom" && Net.ProxyUrl is { } proxy) handler.Proxy = new WebProxy(proxy);
        var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(Net.ChromeUserAgent);
        try
        {
            using var probe = CancellationTokenSource.CreateLinkedTokenSource(stop);
            probe.CancelAfter(TimeSpan.FromSeconds(8));
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Range = new RangeHeaderValue(0, 0);
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, probe.Token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.PartialContent ||
                response.Content.Headers.ContentRange is not { From: 0, Length: > 4 * ChunkSize and var length }) throw new InvalidDataException();
            var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start(4);
            return new ParallelDownload(http, url, length, response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream", server, stop);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            http.Dispose();
            if (!stop.IsCancellationRequested) Log.Info("network: several connections are not possible here (" + ex.GetType().Name + ")");
            return null;
        }
    }

    /// <summary>Whether the site would serve the file this way right now (asked before giving up the running connection).</summary>
    public static async Task<bool> Possible(Uri url, CancellationToken stop)
    {
        using var trial = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var download = await Open(url, trial.Token).ConfigureAwait(false);
        trial.Cancel();
        return download != null;
    }

    private async Task Listen(TcpListener server)
    {
        try
        {
            while (true) _ = Serve(await server.AcceptTcpClientAsync(_stop).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally { server.Stop(); _http.Dispose(); }
    }

    private async Task Serve(TcpClient client)
    {
        using var closed = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        var reader = new Reader { First = -1, Last = -1 };
        try
        {
            using (client)
            {
                var stream = client.GetStream();
                var header = new byte[16384];
                int used = 0;
                while (header.AsSpan(0, used).IndexOf("\r\n\r\n"u8) < 0)
                {
                    int n = used < header.Length ? await stream.ReadAsync(header.AsMemory(used), closed.Token).ConfigureAwait(false) : 0;
                    if (n <= 0) return;
                    used += n;
                }
                string text = Encoding.ASCII.GetString(header, 0, used);
                bool head = text.StartsWith("HEAD " + _path + " ", StringComparison.Ordinal);
                if (!head && !text.StartsWith("GET " + _path + " ", StringComparison.Ordinal)) return;
                var (from, to, partial) = ParseRange(text, _length);
                string reply = from > to
                    ? $"HTTP/1.1 416 Range Not Satisfiable\r\nContent-Range: bytes */{_length}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                    : (partial ? $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{to}/{_length}\r\n" : "HTTP/1.1 200 OK\r\n") +
                      $"Content-Type: {_type}\r\nAccept-Ranges: bytes\r\nContent-Length: {to - from + 1}\r\nConnection: close\r\n\r\n";
                await stream.WriteAsync(Encoding.ASCII.GetBytes(reply), closed.Token).ConfigureAwait(false);
                if (head || from > to) return;
                _ = WatchClose(stream, closed);
                await Send(stream, reader, from, to, closed.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or SocketException or ObjectDisposedException) { }
        finally
        {
            lock (_gate) { _readers.Remove(reader); Trim(); }
        }
    }

    /// <summary>mpv closes its connection on every seek; what that connection was waiting for must not delay the next one.</summary>
    private static async Task WatchClose(NetworkStream stream, CancellationTokenSource closed)
    {
        try
        {
            while (await stream.ReadAsync(new byte[256], closed.Token).ConfigureAwait(false) > 0) { }
            closed.Cancel();
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
        {
            try { closed.Cancel(); } catch (ObjectDisposedException) { }
        }
    }

    internal static (long From, long To, bool Partial) ParseRange(string headers, long length)
    {
        var m = Regex.Match(headers, @"^Range:\s*bytes=(\d*)-(\d*)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant);
        bool hasFrom = long.TryParse(m.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long from);
        bool hasTo = long.TryParse(m.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out long to);
        if (!hasFrom && !hasTo) return (0, length - 1, false);
        if (!hasFrom) return (Math.Max(0, length - to), length - 1, true);
        return (from, hasTo ? Math.Min(to, length - 1) : length - 1, true);
    }

    private async Task Send(NetworkStream stream, Reader reader, long offset, long end, CancellationToken ct)
    {
        int ahead = Connections;
        while (offset <= end)
        {
            long index = offset / ChunkSize;
            Chunk chunk;
            lock (_gate)
            {
                (reader.First, reader.Last) = (index, Math.Min(end / ChunkSize, index + ahead));
                _readers.Add(reader);
                Trim();
                chunk = Get(index);
                for (long i = index + 1; i <= reader.Last; i++) Get(i);
            }
            ahead = Math.Min(Ahead, ahead + 1);
            int at = (int)(offset % ChunkSize), stop = (int)Math.Min(chunk.Data.Length, end + 1 - index * ChunkSize);
            while (at < stop)
            {
                Task pulse;
                int filled;
                lock (_gate)
                {
                    if (chunk.Failed) throw new IOException();
                    (filled, pulse) = (Math.Min(chunk.Filled, stop), chunk.Pulse.Task);
                }
                if (filled <= at) { await pulse.WaitAsync(ct).ConfigureAwait(false); continue; }
                await stream.WriteAsync(chunk.Data.AsMemory(at, filled - at), ct).ConfigureAwait(false);
                offset += filled - at;
                at = filled;
            }
        }
    }

    // Under _gate.
    private Chunk Get(long index)
    {
        if (!_chunks.TryGetValue(index, out var chunk) || chunk.Failed)
        {
            _chunks[index] = chunk = new Chunk((int)Math.Min(ChunkSize, _length - index * ChunkSize), _stop);
            _ = Fetch(chunk, index * ChunkSize);
        }
        chunk.Used = ++_clock;
        return chunk;
    }

    // Under _gate: unfinished parts nobody reads are dropped at once, finished ones while there is room.
    private void Trim()
    {
        var spare = _chunks.Where(c => !_readers.Any(r => c.Key >= r.First && c.Key <= r.Last)).OrderByDescending(c => c.Value.Used).ToList();
        int kept = 0;
        foreach (var (index, chunk) in spare)
        {
            if (chunk.Filled == chunk.Data.Length && kept++ < Keep) continue;
            _chunks.Remove(index);
            chunk.Cancel.Cancel();
        }
    }

    private async Task Fetch(Chunk chunk, long start)
    {
        var ct = chunk.Cancel.Token;
        bool slot = false;
        try
        {
            await _slots.WaitAsync(ct).ConfigureAwait(false);
            slot = true;
            for (int tries = 0; chunk.Filled < chunk.Data.Length;)
            {
                int before = chunk.Filled;
                HttpStatusCode? status = null;
                try { status = await Receive(chunk, start, ct).ConfigureAwait(false); }
                catch (Exception ex) when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested) { }
                if (chunk.Filled == chunk.Data.Length) break;
                tries = chunk.Filled > before ? 1 : tries + 1;
                if (tries > MaxTries) throw new IOException(status?.ToString() ?? "no data");
                bool fewer;
                lock (_gate) { fewer = status is not null && _limit > 1; if (fewer) _limit--; }
                if (fewer)
                {
                    // The site allows fewer connections at once: give this one up for good.
                    Log.Info($"network: the server refused a connection ({(int)status!}); using fewer");
                    slot = false;
                    await _slots.WaitAsync(ct).ConfigureAwait(false);
                    slot = true;
                }
                await Task.Delay(TimeSpan.FromMilliseconds(300 * (1 << tries)), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!ct.IsCancellationRequested)
            {
                Log.Warn("network: a part of the file could not be fetched (" + ex.Message + ")");
                Failed = true;
                lock (_gate) { chunk.Failed = true; chunk.Pulse.TrySetResult(); }
            }
        }
        finally { if (slot) _slots.Release(); }
    }

    /// <summary>The rest of one part. Null, or the status with which the server refused.</summary>
    private async Task<HttpStatusCode?> Receive(Chunk chunk, long start, CancellationToken ct)
    {
        using var silence = CancellationTokenSource.CreateLinkedTokenSource(ct);
        silence.CancelAfter(TimeSpan.FromSeconds(12));
        long from = start + chunk.Filled;
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        request.Headers.Range = new RangeHeaderValue(from, start + chunk.Data.Length - 1);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, silence.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.PartialContent) return response.StatusCode;
        var range = response.Content.Headers.ContentRange;
        if (range?.From != from || range.Length != _length) throw new InvalidDataException("the file changed");
        using var body = await response.Content.ReadAsStreamAsync(silence.Token).ConfigureAwait(false);
        while (chunk.Filled < chunk.Data.Length)
        {
            int n = await body.ReadAsync(chunk.Data.AsMemory(chunk.Filled), silence.Token).ConfigureAwait(false);
            if (n <= 0) break;
            silence.CancelAfter(TimeSpan.FromSeconds(12));
            lock (_gate)
            {
                chunk.Filled += n;
                chunk.Pulse.TrySetResult();
                chunk.Pulse = Chunk.New();
            }
        }
        return null;
    }
}

/// <summary>Tells a connection that cannot keep up with the film from one that is merely filling its buffer.</summary>
internal sealed class StreamPace
{
    private const long WindowMs = 20_000, EnoughMs = 15_000, SilentMs = 3_000;
    internal const double LowSeconds = 30;
    private readonly Queue<(long At, double End)> _seen = new();
    private double _end;
    private long _arrived;

    /// <summary>
    /// True while the buffer is low and has been arriving slower than it is played. Nothing arriving at all is an
    /// interruption, not a slow site: <see cref="StreamWatchdog"/> plays out the buffer first and then reconnects.
    /// </summary>
    public bool Sample(long now, double bufferedEnd, double bufferLeft, double speed, bool idle)
    {
        if (idle || bufferedEnd < _end) Reset();
        if (bufferedEnd != _end) _arrived = now;
        _end = bufferedEnd;
        if (idle) return false;
        _seen.Enqueue((now, bufferedEnd));
        while (now - _seen.Peek().At > WindowMs) _seen.Dequeue();
        var first = _seen.Peek();
        return now - first.At >= EnoughMs && bufferLeft < LowSeconds && now - _arrived < SilentMs &&
            (bufferedEnd - first.End) * 1000 / (now - first.At) < speed * 0.97;
    }

    public void Reset() { _seen.Clear(); _end = 0; }
}
