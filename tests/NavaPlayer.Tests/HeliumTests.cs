using NavaPlayer.Services;
using NavaPlayer.Translation;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>Gemini Helium leads for everybody; only a choice the viewer made keeps it back.</summary>
public class HeliumTests
{
    [Theory]
    [InlineData("", "assist", "main")]   // 2.5.2's default: the helper's place was never chosen
    [InlineData("", "main", "main")]
    [InlineData("", "off", "off")]       // switched off before: stays off
    [InlineData(null, null, "main")]     // a new installation
    [InlineData("assist", "off", "assist")] // chosen for Helium itself: kept
    [InlineData("off", "main", "off")]
    [InlineData("nonsense", "assist", "main")]
    public void The_first_start_after_the_update_puts_Helium_first(string? helium, string? hydrogen, string expected) =>
        Assert.Equal(expected, SettingsService.HeliumChoice(helium, hydrogen));

    [Theory]
    [InlineData("gemini-helium", "gemini-4-hydrogen")]
    [InlineData("gemini-5-helium", "gemini-helium")]
    [InlineData("gemini-4.1-hydrogen", "gemini-4-hydrogen")]
    [InlineData("gemini-4-hydrogen", "gemini-4-neon")]
    public void The_better_model_of_two_is_picked(string better, string other)
    {
        Assert.Equal(better, ModelCatalog.PickHelium(new[] { other, better }));
        Assert.Equal(better, ModelCatalog.PickHelium(new[] { better, other }));
    }

    [Theory]
    [InlineData("gemini-4-neon")]
    [InlineData("gemini-4-carbon")]
    [InlineData("gemini-helium-preview-12-2026")]
    [InlineData("gemini-helium-12-2026")]
    [InlineData("gemini-3.8-flash")]
    public void Paid_models_and_previews_are_never_picked(string name) => Assert.Null(ModelCatalog.PickHelium(new[] { name }));
}
