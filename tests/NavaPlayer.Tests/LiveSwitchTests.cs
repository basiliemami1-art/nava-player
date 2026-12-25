using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using NavaPlayer.Playback;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>A live channel that never leaves this computer, and a viewer who notes what arrives.</summary>
public abstract class LiveStage
{
    private const double Seconds = 0.4;

    /// <summary>A live channel in two qualities. Every segment carries its quality and its place in the programme.</summary>
    protected sealed class Channel : IDisposable
    {
        public sealed class Quality
        {
            /// <summary>Added to this playlist's sequence numbers: every playlist may count on its own.</summary>
            public long Numbers;
            /// <summary>Added to this quality's time stamps (90 kHz).</summary>
            public long Clock;
            /// <summary>Segments this quality is published later than the other one.</summary>
            public int Behind;
            public volatile bool Broken;
            public int BytesPerSecond = 20_000_000;
            /// <summary>Requests answered with 404.</summary>
            public int Refusals;
        }

        public readonly Quality Low = new(), High = new();
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _stop = new();
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        public CancellationToken Closed => _stop.Token;
        public Uri Url => new("http://" + _listener.LocalEndpoint + "/master.m3u8");

        public Channel()
        {
            _listener.Start();
            _ = Listen();
        }

        private async Task Listen()
        {
            try { while (true) _ = Serve(await _listener.AcceptTcpClientAsync(_stop.Token)); }
            catch (Exception) { }
        }

        private int Published(Quality q) => 8 + (int)(_clock.Elapsed.TotalSeconds / Seconds) - q.Behind;

        private byte[] Segment(Quality q, int place)
        {
            var data = new byte[188 * 400];
            for (int i = 0; i < data.Length; i += 188)
            {
                data[i] = 0x47;
                data[i + 1] = 1;
                data[i + 3] = (byte)(0x10 | (i / 188 & 15));
            }
            long pts = (long)(place * Seconds * 90000) + q.Clock & (1L << 33) - 1;
            byte[] start = [0x47, 0x41, 0, 0x10, 0, 0, 1, 0xe0, 0, 0, 0x80, 0x80, 5,
                (byte)(0x21 | pts >> 29 & 14), (byte)(pts >> 22), (byte)(pts >> 14 | 1), (byte)(pts >> 7), (byte)(pts << 1 | 1),
                (byte)(q == High ? 'H' : 'L'), (byte)(place >> 8), (byte)place];
            start.CopyTo(data, 0);
            return data;
        }

        private async Task Serve(TcpClient client)
        {
            using var _ = client;
            try
            {
                var stream = client.GetStream();
                var reader = new StreamReader(stream, Encoding.ASCII);
                string name = (await reader.ReadLineAsync(_stop.Token) ?? "").Split(' ')[1].Trim('/');
                while (await reader.ReadLineAsync(_stop.Token) is { Length: > 0 }) { }
                byte[]? body = null;
                var q = name.StartsWith("high") ? High : Low;
                if (name == "master.m3u8")
                    body = Encoding.ASCII.GetBytes("#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=3000000,RESOLUTION=1280x720\nhigh.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=500000,RESOLUTION=640x360\nlow.m3u8\n");
                else if (q.Broken) { }
                else if (name.EndsWith(".m3u8"))
                {
                    int end = Published(q), first = Math.Max(0, end - 6);
                    var text = new StringBuilder("#EXTM3U\n#EXT-X-VERSION:3\n#EXT-X-TARGETDURATION:1\n#EXT-X-MEDIA-SEQUENCE:" + (first + q.Numbers) + "\n");
                    for (int i = first; i < end; i++) text.Append(FormattableString.Invariant($"#EXTINF:{Seconds},\n{(q == High ? "high" : "low")}{i}.ts\n"));
                    body = Encoding.ASCII.GetBytes(text.ToString());
                }
                else if (int.TryParse(name.Replace("high", "").Replace("low", "").Replace(".ts", ""), out int place) && place < Published(q)) body = Segment(q, place);
                if (body == null) Interlocked.Increment(ref q.Refusals);
                await stream.WriteAsync(Encoding.ASCII.GetBytes(body == null ? "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n" :
                    $"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), _stop.Token);
                for (int at = 0, step = Math.Max(188, q.BytesPerSecond / 50); body != null && at < body.Length; at += step)
                {
                    await stream.WriteAsync(body.AsMemory(at, Math.Min(step, body.Length - at)), _stop.Token);
                    if (at + step < body.Length) await Task.Delay(20, _stop.Token);
                }
            }
            catch (Exception) { }
        }

        public void Dispose() { _stop.Cancel(); _listener.Stop(); }
    }

    /// <summary>Plays the feed as mpv does and notes what arrived when.</summary>
    protected sealed class Viewer
    {
        public readonly List<(char Quality, int Place, double At)> Seen = [];
        public bool Ended;
        private readonly Stopwatch _clock = Stopwatch.StartNew();

        public async Task Watch(string address, CancellationToken stop)
        {
            try
            {
                using var http = new HttpClient();
                using var response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, stop);
                await using var body = await response.Content.ReadAsStreamAsync(stop);
                var packet = new byte[188];
                while (true)
                {
                    await body.ReadExactlyAsync(packet, stop);
                    if ((packet[1] & 0x40) == 0) continue;
                    lock (Seen) Seen.Add(((char)packet[18], packet[19] << 8 | packet[20], _clock.Elapsed.TotalSeconds));
                }
            }
            catch (Exception) { Ended = !stop.IsCancellationRequested; }
        }

        public async Task<bool> Until(Func<List<(char Quality, int Place, double At)>, bool> seen, double seconds)
        {
            for (var t = Stopwatch.StartNew(); t.Elapsed.TotalSeconds < seconds; await Task.Delay(20))
                lock (Seen) if (seen(Seen)) return true;
            return false;
        }

        public void NothingMissing()
        {
            lock (Seen)
                for (int i = 1; i < Seen.Count; i++)
                    Assert.True(Seen[i].Place == Seen[i - 1].Place + 1, $"after {Seen[i - 1]} came {Seen[i]}");
        }

        public double LongestWait() { lock (Seen) return Enumerable.Range(1, Seen.Count - 1).Max(i => Seen[i].At - Seen[i - 1].At); }
    }

    private protected static async Task<(ContinuousHls Feed, Viewer Viewer)> Play(Channel channel, long track)
    {
        var feed = await ContinuousHls.Open(channel.Url, track, 1, channel.Closed);
        Assert.NotNull(feed);
        var viewer = new Viewer();
        _ = viewer.Watch(feed.Address, channel.Closed);
        Assert.True(await viewer.Until(s => s.Count >= 2, 5));
        return (feed, viewer);
    }
}

/// <summary>Changing the quality of a live stream while it plays: nothing may be missing, repeated or waited for.</summary>
public class LiveNumberTests : LiveStage
{
    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(1000, 0, 0)]
    [InlineData(0, 1000, 0)]
    [InlineData(2, 0, 0)]
    [InlineData(0, 3, 0)]
    [InlineData(1000, 0, 1)]
    [InlineData(0, 40, -1)]
    public async Task PlaylistsMayCountOnTheirOwn(long high, long low, int lowBehind)
    {
        using var channel = new Channel();
        (channel.High.Numbers, channel.Low.Numbers) = (high, low);
        // near the 33-bit end, so that a switch also crosses the wraparound
        channel.High.Clock = channel.Low.Clock = (1L << 33) - 300_000;
        (channel.Low.Behind, channel.High.Behind) = (Math.Max(0, lowBehind), Math.Max(0, -lowBehind));
        var (feed, viewer) = await Play(channel, 1);
        foreach (var (id, quality) in new[] { (2, 'L'), (1, 'H'), (2, 'L') })
        {
            Assert.True(feed.Select(id));
            Assert.True(await viewer.Until(s => s[^1].Quality == quality, 6), $"never reached {quality}");
        }
        Assert.True(await viewer.Until(s => s.Count >= 12, 6));
        Assert.False(viewer.Ended);
        viewer.NothingMissing();
        Assert.True(viewer.LongestWait() < 2.5, $"waited {viewer.LongestWait():0.0} s");
    }
}

/// <summary>The same with slow, broken and unrelated qualities.</summary>
public class LiveSwitchTests : LiveStage
{
    [Fact]
    public async Task GoingBackAfterAWhileIsAsQuick()
    {
        using var channel = new Channel();
        channel.High.Numbers = 1000;
        var (feed, viewer) = await Play(channel, 1);
        Assert.True(feed.Select(2));
        // longer than the whole playlist: nothing the feed remembers of the first quality is still published
        Assert.True(await viewer.Until(s => s.Count(x => x.Quality == 'L') >= 14, 12));
        int asked = channel.High.Refusals;
        var clock = Stopwatch.StartNew();
        Assert.True(feed.Select(1));
        Assert.True(await viewer.Until(s => s[^1].Quality == 'H', 3));
        Assert.True(clock.Elapsed.TotalSeconds < 1.5, $"took {clock.Elapsed.TotalSeconds:0.0} s");
        Assert.Equal(asked, channel.High.Refusals); // never refused or asked for something that is gone
        viewer.NothingMissing();
    }

    [Fact]
    public async Task ASlowQualityIsLeftAtOnceDespiteOtherNumbers()
    {
        using var channel = new Channel();
        channel.High.Numbers = 1000;
        var (feed, viewer) = await Play(channel, 1);
        channel.High.BytesPerSecond = 9_400; // one segment would take eight seconds
        await Task.Delay(700);
        var asked = Stopwatch.StartNew();
        Assert.True(feed.Select(2));
        Assert.True(await viewer.Until(s => s[^1].Quality == 'L', 3), "the slow transfer held the change back");
        Assert.True(asked.Elapsed.TotalSeconds < 2);
        viewer.NothingMissing();
    }

    [Fact]
    public async Task AQualityThatDoesNotAnswerLeavesThePictureAlone()
    {
        using var channel = new Channel();
        channel.High.Broken = true;
        var (feed, viewer) = await Play(channel, 2);
        Assert.True(feed.Select(1));
        Assert.True(await viewer.Until(_ => feed.TargetId == 2, 8), "the feed still claims the quality it cannot get");
        Assert.InRange(channel.High.Refusals, 3, 4);
        Assert.False(feed.Select(1)); // left alone for a while
        int count = viewer.Seen.Count;
        Assert.True(await viewer.Until(s => s.Count >= count + 3, 4));
        Assert.False(viewer.Ended);
        viewer.NothingMissing();
        Assert.True(viewer.LongestWait() < 1.5, $"waited {viewer.LongestWait():0.0} s");
    }

    [Fact]
    public async Task AnUnrelatedTimelineGoesToTheOtherPlayerQuickly()
    {
        using var channel = new Channel();
        channel.Low.Clock = 90_000 * 3600;
        var (feed, viewer) = await Play(channel, 1);
        Assert.True(feed.Select(2));
        Assert.True(await viewer.Until(_ => viewer.Ended, 3), "kept waiting for a segment that never fits");
        Assert.DoesNotContain(viewer.Seen, s => s.Quality == 'L');
        viewer.NothingMissing();
    }

    [Fact]
    public async Task ChangingOnesMindDoesNotDisturbTheStream()
    {
        using var channel = new Channel();
        channel.High.Numbers = 500;
        var (feed, viewer) = await Play(channel, 1);
        for (int i = 0; i < 12; i++)
        {
            Assert.True(feed.Select(i % 2 == 0 ? 2 : 1));
            await Task.Delay(60 + 45 * (i % 4));
        }
        Assert.True(feed.Select(2));
        Assert.True(await viewer.Until(s => s[^1].Quality == 'L', 5));
        Assert.False(viewer.Ended);
        viewer.NothingMissing();
    }
}
