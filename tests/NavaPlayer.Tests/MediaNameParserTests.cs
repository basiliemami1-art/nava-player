using NavaPlayer.Library;
using Xunit;

namespace NavaPlayer.Tests;

public class MediaNameParserTests
{
    [Theory]
    [InlineData(@"D:\TV\Severance\Season 2\Severance.S02E05.1080p.WEB-DL.mkv", "Severance", 2, 5)]
    [InlineData(@"D:\TV\The.Bear.s01e08.720p.HDTV.x264.mkv", "The Bear", 1, 8)]
    public void Episodes_get_title_season_and_number(string path, string title, int season, int episode)
    {
        var p = MediaNameParser.Parse(path);

        Assert.NotNull(p);
        Assert.Equal(title, p!.Title, ignoreCase: true);
        Assert.Equal(season, p.Season);
        Assert.Equal(episode, p.Episode);
    }

    [Fact]
    public void A_film_gets_its_year_and_loses_the_release_tags()
    {
        var p = MediaNameParser.Parse(@"D:\Films\Spirited.Away.2001.1080p.BluRay.x264-GROUP.mkv");

        Assert.NotNull(p);
        Assert.Equal(2001, p!.Year);
        Assert.Equal("Spirited Away", p.Title, ignoreCase: true);
        Assert.Null(p.Episode);
    }

    [Theory]
    [InlineData("Season 1", true)]
    [InlineData("S02", true)]
    [InlineData("Extras", true)]   // a series' extras sit with its seasons
    [InlineData("Specials", true)]
    [InlineData("Downloads", false)]
    [InlineData("Season of the Witch (1972)", false)]
    public void Season_folders_are_recognized(string folder, bool expected) =>
        Assert.Equal(expected, MediaNameParser.IsSeasonFolder(folder));
}
