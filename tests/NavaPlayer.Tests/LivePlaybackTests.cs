using NavaPlayer.Playback;
using NavaPlayer.Services;
using Xunit;

namespace NavaPlayer.Tests;

public class LivePlaybackTests
{
    private static readonly long[] Rates = [570000, 1400000, 2700000];

    [Fact]
    public void LiveSegmentBoundariesAllowRecoveryWhilePlaybackContinues()
    {
        var control = new TvRateControl();
        for (int i = 1; i <= 52; ++i)
            Assert.Equal(0, control.Choose(i * 500, 2 - ((i - 1) % 4) * .66, 75000, false, 0, Rates));
        Assert.Equal(1, control.Choose(26500, 2, 75000, false, 0, Rates));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void StallsAndSustainedStarvationRestartRecovery(bool stalled)
    {
        var control = new TvRateControl();
        control.Choose(500, 2, 75000, false, 0, Rates);
        control.Choose(24500, stalled ? 1 : 0, 75000, false, 0, Rates);
        control.Choose(25000, stalled ? 1 : 0, 75000, stalled, 0, Rates);
        Assert.Equal(0, control.Choose(26000, 2, 75000, false, 0, Rates));
        Assert.Equal(1, control.Choose(52000, 2, 75000, false, 0, Rates));
    }

    [Theory]
    [InlineData("ورزش ۱", PlayerViewModel.Scene.Sport)]
    [InlineData("فوتبال زنده", PlayerViewModel.Scene.Sport)]
    [InlineData("Cinema", PlayerViewModel.Scene.Cinema)]
    [InlineData("شبکه خبر", PlayerViewModel.Scene.News)]
    [InlineData("Cartoon", PlayerViewModel.Scene.Animation)]
    [InlineData("مستند", PlayerViewModel.Scene.Auto)]
    public void RecognisesGenre(string name, object mode) =>
        Assert.Equal(mode, PlayerViewModel.ClassifyChannel(name));

    [Fact]
    public void DropsAheadOfAnEmptyCacheAndRespectsHeadroom()
    {
        var control = new TvRateControl();
        for (int i = 0; i < 5; i++)
            Assert.Equal(2, control.Choose(500 * i, 5 - i * .5, 100000, false, 2, Rates));
        Assert.Equal(0, control.Choose(2500, 2.5, 100000, false, 2, Rates));
        Assert.Equal(0, control.Choose(4000, 5, 700000, false, 0, Rates));
        Assert.Equal(0, control.Choose(24500, 5, 700000, false, 0, Rates));
        Assert.Equal(1, control.Choose(29500, 5, 700000, false, 0, Rates));
    }

    [Fact]
    public void AvoidsCyclingOnNormalSegmentBoundaries()
    {
        var control = new TvRateControl();
        for (int i = 0; i < 120; i++)
            Assert.Equal(2, control.Choose(500 * i, 2 - (i % 4) * .5, 75000, false, 2, Rates));
    }

    [Fact]
    public void AFailedProbeDelaysTheNextAttempt()
    {
        var control = new TvRateControl();
        Assert.Equal(0, control.Choose(1000, 4, 800000, false, 0, Rates));
        Assert.Equal(1, control.Choose(27000, 4, 800000, false, 0, Rates));
        Assert.Equal(0, control.Choose(34000, 0, 80000, true, 1, Rates));
        Assert.Equal(0, control.Choose(35000, 3, 800000, false, 0, Rates));
        Assert.Equal(0, control.Choose(61000, 3, 800000, false, 0, Rates));
        Assert.Equal(1, control.Choose(87000, 3, 800000, false, 0, Rates));
    }

    [Theory]
    [InlineData(-1, -1)]
    [InlineData(0, 0)]
    [InlineData(1, 1)]
    public void NoAlternateForSingleQuality(int selected, int expected) =>
        Assert.Equal(expected, new TvRateControl().Choose(1000, 0, 0, true, selected, [900000]));

    [Theory]
    [InlineData("one", "football HD", "Sports", true)]
    [InlineData("one", "football +1", "Sports", false)]
    [InlineData("one", "football", "Other", false)]
    [InlineData("two", "football HD", "Sports", false)]
    [InlineData(null, "football HD", "Sports", false)]
    public void NeverFailOverByNameAlone(string? id, string name, string group, bool expected)
    {
        var a = new IptvChannel { Url = "a", TvgId = "one", Name = "Football SD", Group = "Sports" };
        var b = new IptvChannel { Url = "b", TvgId = id, Name = name, Group = group };
        Assert.Equal(expected, PlayerViewModel.SameStation(a, b));
        Assert.False(PlayerViewModel.SameStation(a, a));
    }
}
