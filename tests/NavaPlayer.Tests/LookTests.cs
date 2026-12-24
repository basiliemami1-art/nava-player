using System.IO;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using NavaPlayer.Controls;
using NavaPlayer.Services;
using NavaPlayer.Views;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>Rules of the look that are easy to break with a new colour or a new sentence.</summary>
public class LookTests
{
    private static Color Of(ResourceDictionary d, string key) => ((SolidColorBrush)d[key]).Color;

    [Fact]
    public void TextIsReadableInEverySkin()
    {
        foreach (var skin in ThemeService.Skins)
        {
            var d = ThemeService.BuildDictionary(skin, false);
            foreach (var ground in new[] { "Bg1", "Bg2", "Bg3" })
                foreach (var ink in new[] { "Text", "TextDim", "TextFaint", "AccentInk", "Accent2Ink" })
                {
                    double contrast = ThemeService.Contrast(Of(d, ink), Of(d, ground));
                    Assert.True(contrast >= 4.5, $"{skin.Id}: {ink} on {ground} is {contrast:0.00}");
                }
            foreach (var accent in new[] { "Accent", "Accent2" })
            {
                double contrast = ThemeService.Contrast(Of(d, "AccentText"), Of(d, accent));
                Assert.True(contrast >= 3, $"{skin.Id}: AccentText on {accent} is {contrast:0.00}");
            }
        }
    }

    [Fact]
    public void WindowsHighContrastReplacesTheSkin()
    {
        try
        {
            ThemeService.TestHighContrast = true;
            Assert.Equal("contrast", ThemeService.Find("nava").Id);
            ThemeService.TestHighContrast = false;
            Assert.Equal("nava", ThemeService.Find("nava").Id);
            Assert.DoesNotContain(ThemeService.Skins, s => s.Id == "contrast");
        }
        finally { ThemeService.TestHighContrast = null; }
    }

    [Fact]
    public void SkinIdsAreUnique() => Assert.Equal(ThemeService.Skins.Count, ThemeService.Skins.Select(s => s.Id).Distinct().Count());

    private const string Mark = "\u200E";

    [Theory]
    [InlineData("پخش 4K/8K روان", "4K" + Mark + "/" + Mark + "8K")]
    [InlineData("اثر انگشت SHA-256 فایل", "SHA" + Mark + "-" + Mark + "256")]
    [InlineData("میان‌بر Ctrl+0 خاموش", "Ctrl" + Mark + "+" + Mark + "0")]
    public void LatinTokensKeepTheirOrderInPersian(string text, string kept) => Assert.Contains(kept, Fa.KeepTokens(text));

    [Theory]
    [InlineData("پخش HEVC/AV1 روان")]
    [InlineData("زیر ۳۶۰p کارایی ندارد")]
    [InlineData("نسخهٔ ۲٫۵٫۰")]
    [InlineData("یک متن ساده.")]
    public void OtherTextIsLeftAlone(string text) => Assert.Equal(text, Fa.KeepTokens(text));

    /// <summary>XAML texts go through KeepTokens by themselves; a text written in code has to ask for it.</summary>
    [Fact]
    public void PersianTextsInCodeHaveNoLooseTokens()
    {
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(AppSource(), "*.cs", SearchOption.AllDirectories)
                     .Where(f => !f.Contains(@"\obj\", StringComparison.Ordinal) && !f.Contains(@"\bin\", StringComparison.Ordinal)))
            foreach (Match m in Regex.Matches(File.ReadAllText(file), "L\\.T\\(\\$?\"((?:[^\"\\\\]|\\\\.)*)\""))
                if (Regex.IsMatch(m.Groups[1].Value, "[\u0600-\u06FF]") && Fa.KeepTokens(m.Groups[1].Value) != m.Groups[1].Value)
                    bad.Add(Path.GetFileName(file) + ": " + m.Groups[1].Value);
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    private static string AppSource([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "NavaPlayer"));

    [Fact]
    public void WhatsNewSpeaksOfARealVersion()
    {
        Assert.True(Version.TryParse(HomePage.WhatsNewVersionId, out var news));
        Assert.True(news <= AppUpdate.Current, "What's new describes a version that is not out");
        Assert.InRange(HomePage.News.Length, 1, 4);
    }

    [Fact]
    public void APictureGivesItsOwnTwoLights()
    {
        // left half orange, right half blue, with a grey band that must not win
        const int w = 48, h = 27;
        var bgra = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                var (r, g, b) = y > 20 ? (90, 90, 92) : x < w / 2 ? (230, 120, 40) : (40, 90, 220);
                int i = (y * w + x) * 4;
                bgra[i] = (byte)b; bgra[i + 1] = (byte)g; bgra[i + 2] = (byte)r; bgra[i + 3] = 255;
            }
        var light = PicturePalette.From(bgra);
        Assert.NotNull(light);
        var (a, c) = light!.Value;
        Assert.True(a.R > a.B != c.R > c.B, $"expected a warm and a cool light, got {a} and {c}");

        // a black frame has no colour to give: at most a quiet grey
        if (PicturePalette.From(new byte[w * h * 4]) is { } dark)
            Assert.True(Math.Max(dark.Item1.R, Math.Max(dark.Item1.G, dark.Item1.B)) - Math.Min(dark.Item1.R, Math.Min(dark.Item1.G, dark.Item1.B)) < 24);
    }
}
