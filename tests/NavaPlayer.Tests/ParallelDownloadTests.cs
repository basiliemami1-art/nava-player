using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using NavaPlayer.Playback;
using Xunit;

namespace NavaPlayer.Tests;

public class ParallelDownloadTests
{
    /// <summary>A file server that caps every connection, and can refuse extra ones or go quiet.</summary>
    private sealed class Site : IDisposable
    {
        public readonly byte[] File = new byte[9_000_123];
        public int Open, Most, Requests, Allowed = 99, SilentAt = -1;
        public bool Ranges = true;
        public int BytesPerSecond = 4_000_000;
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        public Uri Url => new("http://" + _listener.LocalEndpoint + "/film.mkv?key=1");

        public Site()
        {
            new Random(7).NextBytes(File);
            _listener.Start();
            _ = Listen();
        }

        private async Task Listen()
        {
            try { while (true) _ = Serve(await _listener.AcceptTcpClientAsync(_stop.Token)); }
            catch (Exception) { }
        }

        private async Task Serve(TcpClient client)
        {
            using var _ = client;
            try
            {
                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII);
                string head = "";
                while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 } line) head += line + "\r\n";
                var (from, to, partial) = ParallelDownload.ParseRange(head, File.Length);
                int request = Interlocked.Increment(ref Requests), open = Interlocked.Increment(ref Open);
                try
                {
                    if (open > Allowed)
                    {
                        await stream.WriteAsync("HTTP/1.1 503 Busy\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray(), _stop.Token);
                        return;
                    }
                    lock (File) Most = Math.Max(Most, open);
                    if (!Ranges) (from, to, partial) = (0, File.Length - 1, false);
                    await stream.WriteAsync(Encoding.ASCII.GetBytes((partial ? $"HTTP/1.1 206 Partial\r\nContent-Range: bytes {from}-{to}/{File.Length}\r\n" : "HTTP/1.1 200 OK\r\n") +
                        $"Content-Type: video/x-matroska\r\nContent-Length: {to - from + 1}\r\nConnection: close\r\n\r\n"), _stop.Token);
                    for (long at = from; at <= to;)
                    {
                        if (request == SilentAt && at > from) await Task.Delay(Timeout.Infinite, _stop.Token);
                        int n = (int)Math.Min(BytesPerSecond / 20, to - at + 1);
                        await stream.WriteAsync(File.AsMemory((int)at, n), _stop.Token);
                        at += n;
                        if (at <= to) await Task.Delay(50, _stop.Token);
                    }
                }
                finally { Interlocked.Decrement(ref Open); }
            }
            catch (Exception) { }
        }

        public void Dispose() { _stop.Cancel(); _listener.Stop(); }
    }

    private static async Task<byte[]> Read(string address, long? from = null, long? to = null)
    {
        using var http = new HttpClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, address);
        if (from != null) request.Headers.Range = new RangeHeaderValue(from, to);
        using var response = await http.SendAsync(request);
        Assert.Equal(from == null ? HttpStatusCode.OK : HttpStatusCode.PartialContent, response.StatusCode);
        return await response.Content.ReadAsByteArrayAsync();
    }

    [Fact]
    public async Task TheFileArrivesIntactAndFasterThanOneConnectionCould()
    {
        using var site = new Site { BytesPerSecond = 1_500_000 };
        using var stop = new CancellationTokenSource();
        var download = await ParallelDownload.Open(site.Url, stop.Token);
        Assert.NotNull(download);
        var clock = Stopwatch.StartNew();
        Assert.Equal(site.File, await Read(download.Address));
        Assert.True(clock.Elapsed.TotalSeconds < site.File.Length / 1_500_000.0 * 0.75, $"{clock.Elapsed.TotalSeconds:0.0} s");
        Assert.InRange(site.Most, 2, 4); // three, and one that is just closing
        stop.Cancel();
    }

    [Fact]
    public async Task SeeksGetExactlyTheirBytes()
    {
        using var site = new Site();
        using var stop = new CancellationTokenSource();
        var download = await ParallelDownload.Open(site.Url, stop.Token);
        Assert.NotNull(download);
        foreach (var (from, to) in new (long, long?)[] { (8_999_000, null), (1_048_570, 1_048_590), (3_333_333, 5_555_555), (0, 9) })
            Assert.Equal(site.File[(int)from..(int)((to ?? site.File.Length - 1) + 1)], await Read(download.Address, from, to));
        stop.Cancel();
    }

    [Fact]
    public async Task ASiteThatAllowsOneConnectionStillWorks()
    {
        using var site = new Site { Allowed = 1, BytesPerSecond = 8_000_000 };
        using var stop = new CancellationTokenSource();
        var download = await ParallelDownload.Open(site.Url, stop.Token);
        Assert.NotNull(download);
        Assert.Equal(site.File, await Read(download.Address));
        Assert.False(download.Failed);
        stop.Cancel();
    }

    [Fact]
    public async Task APartThatGoesSilentIsAskedForAgain()
    {
        using var site = new Site { SilentAt = 3, BytesPerSecond = 8_000_000 };
        using var stop = new CancellationTokenSource();
        var download = await ParallelDownload.Open(site.Url, stop.Token);
        Assert.NotNull(download);
        Assert.Equal(site.File, await Read(download.Address));
        stop.Cancel();
    }

    [Fact]
    public async Task ASiteWithoutRangesIsLeftAlone()
    {
        using var site = new Site { Ranges = false };
        Assert.Null(await ParallelDownload.Open(site.Url, CancellationToken.None));
        Assert.False(await ParallelDownload.Possible(site.Url, CancellationToken.None));
    }

    private static bool Slow(double perSecond, double left, double speed = 1, bool idle = false)
    {
        var pace = new StreamPace();
        bool slow = false;
        for (int i = 0; i < 60; i++) slow |= pace.Sample(1000 + i * 500, 100 + i * .5 * perSecond, left, speed, idle);
        return slow;
    }

    [Fact]
    public void OnlyALowBufferThatKeepsShrinkingCounts()
    {
        Assert.True(Slow(0.8, 20));
        Assert.True(Slow(1.2, 20, speed: 1.5));
        Assert.False(Slow(0.8, 60));
        Assert.False(Slow(1.1, 5));
        Assert.False(Slow(0, 20, idle: true));
        Assert.False(Slow(0, 20)); // nothing arrives: an interruption, not a slow site
    }
}
