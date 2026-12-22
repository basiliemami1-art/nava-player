using NavaPlayer.Playback;
using Xunit;

namespace NavaPlayer.Tests;

public class StreamWatchdogTests
{
    private static long? FirstAlarm(Func<int, (double End, double Left, bool Buffering, bool Seeking, bool Idle)> at, int seconds)
    {
        var dog = new StreamWatchdog();
        for (int i = 0; i <= seconds * 2; i++)
        {
            var s = at(i);
            if (dog.Sample(1000 + i * 500, s.End, s.Left, s.Buffering, s.Seeking, s.Idle)) return i * 500;
        }
        return null;
    }

    [Fact] public void AnEmptySilentBufferRaisesTheAlarm() =>
        Assert.Equal(StreamWatchdog.SilentMs, FirstAlarm(_ => (40, 0, true, false, false), 60));

    [Fact] public void WhatIsBufferedPlaysOutFirst() =>
        Assert.Equal(29_500, FirstAlarm(i => (60, Math.Max(0, 30 - i * .5), i >= 60, false, false), 60));

    [Fact] public void ASlowConnectionIsNotDead() =>
        Assert.Null(FirstAlarm(i => (40 + i / 20, 0, true, false, false), 120));

    [Fact] public void TheEndOfTheFileIsNotSilence() =>
        Assert.Null(FirstAlarm(i => (60, Math.Max(0, 30 - i * .5), false, false, true), 120));

    [Fact] public void ASeekGetsMoreTime() =>
        Assert.Equal(StreamWatchdog.SeekMs, FirstAlarm(_ => (-1, 0, false, true, false), 60));

    [Fact] public void AfterGivingUpItStaysQuietUntilReset()
    {
        var dog = new StreamWatchdog();
        dog.Sample(1000, 5, 0, true, false, false);
        dog.Stop();
        Assert.False(dog.Sample(90_000, 5, 0, true, false, false));
        dog.Reset();
        Assert.False(dog.Sample(91_000, 5, 0, true, false, false));
        Assert.True(dog.Sample(107_000, 5, 0, true, false, false));
    }
}
