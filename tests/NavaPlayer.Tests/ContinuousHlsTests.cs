using System.IO;
using NavaPlayer.Playback;
using Xunit;

namespace NavaPlayer.Tests;

public class ContinuousHlsTests
{
    private static readonly Uri Master = new("https://example.org/channel/a.m3u8");
    private const string Header = "#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:101\n";
    private const string Playlist = "#EXTM3U\n#EXT-X-STREAM-INF:BANDWIDTH=4000000,RESOLUTION=1920x1080\nhigh.m3u8\n" +
        "#EXT-X-STREAM-INF:RESOLUTION=640x360,BANDWIDTH=600000\nlow.m3u8";

    [Fact]
    public void HighestResolutionIsIndependentOfManifestOrder()
    {
        var variants = ContinuousHls.Master(Master, Playlist);
        Assert.Equal(1080, variants[^1].Track.Height);
        Assert.Equal(1, variants[^1].Track.Id);
        Assert.Equal(600000, variants[0].Track.HlsRate);
    }

    [Theory]
    [InlineData("#EXT-X-MEDIA:TYPE=AUDIO")]
    [InlineData("#EXT-X-SESSION-KEY:METHOD=AES-128")]
    public void AdvancedRenditionsStayNative(string tag) =>
        Assert.Empty(ContinuousHls.Master(Master, Playlist + "\n" + tag));

    [Theory]
    [InlineData("#EXT-X-ENDLIST")]
    [InlineData("#EXT-X-DISCONTINUITY")]
    [InlineData("#EXT-X-KEY:METHOD=AES-128")]
    [InlineData("#EXT-X-MAP:URI=\"init.mp4\"")]
    [InlineData("#EXT-X-BYTERANGE:121")]
    public void NeverJoinUnsupportedPlaylists(string line) =>
        Assert.Empty(ContinuousHls.Window(Master, Header + "#EXTINF:2,\nvideo.ts\n" + line));

    [Fact]
    public void SequenceNumbersRemainAbsolute()
    {
        var list = ContinuousHls.Window(Master, Header + "#EXTINF:2.01,\na.ts?token=test\n#EXTINF:1.99,\nb.ts");
        Assert.Equal(102, list[1].Number);
        Assert.Equal("https://example.org/channel/a.ts?token=test", list[0].Url.AbsoluteUri);
        Assert.Equal(2.01, list[0].Duration);
    }

    [Theory]
    [InlineData("https://localhost/segment.ts")]
    [InlineData("file:///tmp/other.ts")]
    [InlineData("http://example.org/a.ts")]
    public void NeverFollowCrossOriginSegments(string url) =>
        Assert.Throws<InvalidDataException>(() => ContinuousHls.Window(Master, Header + "#EXTINF:2,\n" + url));

    [Fact]
    public void TimestampWraparoundIsNotAJump()
    {
        Assert.True(ContinuousHls.Aligned((1L << 33) + 200, 201));
        Assert.False(ContinuousHls.Aligned(400000, 580000));
        Assert.False(ContinuousHls.Aligned(0, -1));
    }

    private static List<ContinuousHls.Segment> Numbers(long first, params double[] lengths) =>
        lengths.Select((d, i) => new ContinuousHls.Segment(first + i, d, new Uri($"https://example.org/{first + i}.ts"))).ToList();

    [Theory]
    [InlineData(1003, 0, 1003)]
    [InlineData(1003, 4.02, 1005)]    // two segments on; EXTINF is rounded
    [InlineData(1003, -5.96, 1000)]
    [InlineData(1005, 2, 1006)]       // the next one, not published yet
    [InlineData(1000, -2, 999)]       // already gone from the playlist
    [InlineData(1003, 0.6, 1003)]     // segments that start elsewhere: nothing nearer
    public void TimeSaysWhichSegmentGoesOn(long at, double seconds, long expected) =>
        Assert.Equal(expected, ContinuousHls.Step(Numbers(1000, 2, 2, 2, 2, 2, 2), at, seconds));

    [Theory]
    [InlineData(3600)]
    [InlineData(-61)]
    public void ADistantTimelineIsNotJoined(double seconds) =>
        Assert.Null(ContinuousHls.Step(Numbers(1000, 2, 2, 2), 1001, seconds));

    [Fact]
    public void TheFirstGuessKeepsTheDistanceToTheLiveEdge()
    {
        var old = Numbers(20, 2, 2, 2, 2);
        Assert.Equal(22, ContinuousHls.Estimate(old, 22, Numbers(19, 2, 2, 2, 2, 2)));
        Assert.Equal(1003, ContinuousHls.Estimate(old, 22, Numbers(1000, 2, 2, 2, 2, 2)));
        Assert.Equal(1004, ContinuousHls.Estimate(old, 24, Numbers(1000, 2, 2, 2, 2, 2)));
        Assert.Equal(3, ContinuousHls.Estimate(old, 20, Numbers(3, 2, 2)));
    }

    [Fact]
    public void DistancesCrossTheWraparoundBothWays()
    {
        Assert.Equal(500, ContinuousHls.Ahead((1L << 33) - 200, 300));
        Assert.Equal(-500, ContinuousHls.Ahead(300, (1L << 33) - 200));
        Assert.Equal(-90000, ContinuousHls.Ahead(180000, 90000));
    }

    [Fact]
    public void CounterOffsetsKeepRealGapsAndHandleWraparound()
    {
        var counters = new ContinuousHls.Continuity();
        byte[] Packet(byte cc)
        {
            byte[] packet = new byte[188];
            packet[0] = 0x47;
            packet[3] = (byte)(0x10 | cc);
            return packet;
        }
        counters.Join(Packet(15), false);
        var first = Packet(7);
        counters.Join(first, true);
        Assert.Equal(0x10, first[3]);
        var gap = Packet(9);
        counters.Join(gap, false);
        Assert.Equal(0x12, gap[3]);
        Assert.Throws<InvalidDataException>(() => counters.Join(new byte[187], false));
    }
}
