using NavaPlayer.Playback;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>Which picture a film starts with, so that its first seconds are smooth.</summary>
public class StartOfPlaybackTests
{
    private static readonly Dictionary<RenderBudget.Filter, double> Scaling = new()
    {
        [RenderBudget.Filter.Scaler] = 0.1, [RenderBudget.Filter.Base] = 20,
    };

    [Fact]
    public void AFilmCanStartWithItsFinalPicture()
    {
        var budget = new RenderBudget();
        budget.StartFull();
        Assert.False(budget.Starting);
        Assert.Equal(RenderBudget.Quality.Full, budget.Level);
        Assert.False(budget.Has(RenderBudget.Shed.LiveOff));
    }

    [Fact]
    public void AnOverloadIsStillLightenedAfterThat()
    {
        var budget = new RenderBudget();
        budget.StartFull();
        for (int i = 0; i < 3; i++) budget.Sample(20, 60, 5, 25, Scaling, _ => false);
        Assert.Equal(RenderBudget.Quality.Minimal, budget.Level);
    }

    [Fact]
    public void TheNextFilmStartsCarefullyAgain()
    {
        var budget = new RenderBudget();
        budget.StartFull();
        budget.Reset();
        Assert.True(budget.Starting);
        Assert.Equal(RenderBudget.Quality.Minimal, budget.Level);
    }

    /// <summary>What a frame of <paramref name="ms"/> is spent on when the light scaler enlarges the picture.</summary>
    private static Dictionary<RenderBudget.Filter, double> Enlarging(double ms) => new() { [RenderBudget.Filter.Scaler] = ms - 0.7, [RenderBudget.Filter.Base] = 0.7 };

    /// <summary>1080p at 24 frames on graphics built into the processor: 25 of 41.7 ms with the light scaler, 107 with the polar one.</summary>
    [Fact]
    public void WhatCannotFitIsNotTried()
    {
        var budget = new RenderBudget();
        for (int i = 0; i < 400; i++) budget.Sample(25.4, 24, 0, 26, Enlarging(25.4), _ => false);
        Assert.Equal([RenderBudget.Shed.LiveOff, RenderBudget.Shed.ScalerFast], budget.Steps);
        for (int i = 0; i < 400; i++) budget.Sample(8, 24, 0, 9, Enlarging(8), _ => false); // a smaller window
        Assert.Empty(budget.Steps);
    }

    [Fact]
    public void WhatMayFitIsTried()
    {
        var budget = new RenderBudget();
        for (int i = 0; i < 6; i++) budget.Sample(12, 24, 0, 13, Enlarging(12), _ => false);
        Assert.Empty(budget.Steps);
    }

    /// <summary>The graphics card's own upscaler (VSR) or a restore filter takes the time, not the scaler: nothing to forecast from.</summary>
    [Fact]
    public void OnlyTheScalersOwnTimeIsForecast()
    {
        var budget = new RenderBudget();
        for (int i = 0; i < 6; i++) budget.Sample(22, 24, 0, 23, Scaling, _ => false);
        Assert.Empty(budget.Steps);
    }

    [Fact]
    public void ANetworkThatAlreadyRunsAndFitsStays()
    {
        var budget = new RenderBudget();
        for (int i = 0; i < 6; i++) budget.Sample(22, 24, 0, 23, Enlarging(22), step => step == RenderBudget.Shed.LiveOff);
        Assert.Empty(budget.Steps);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4070 Laptop GPU", true)]
    [InlineData("AMD Radeon RX 7600", true)]
    [InlineData("Intel(R) Arc(TM) A770 Graphics", true)]
    [InlineData("Intel(R) Arc(TM) Graphics", false)] // built into the processor
    [InlineData("Intel(R) UHD Graphics", false)]
    [InlineData("AMD Radeon(TM) Graphics", false)]
    [InlineData("NVIDIA GeForce MX150", false)]
    public void OnlyFastGraphicsCardsStartWithEverythingOn(string name, bool fast) => Assert.Equal(fast, PlayerViewModel.FastGpu(name));
}
