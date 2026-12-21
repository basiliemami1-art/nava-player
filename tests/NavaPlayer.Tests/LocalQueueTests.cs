using NavaPlayer.Playback;
using Xunit;

namespace NavaPlayer.Tests;

public class LocalQueueTests
{
    [Theory]
    [InlineData(999)]
    [InlineData(1000)]
    [InlineData(1001)]
    [InlineData(5000)]
    public void QueueKeepsSelectionAtBoundaries(int count)
    {
        var files = Enumerable.Range(0, count).Select(i => $"movie{i}.mp4").ToList();
        foreach (int index in new[] {0, count / 2, count - 1})
        {
            var selected = PlaylistItem.FromPath(files[index]);
            var result = LocalQueue.Around(files, selected);
            Assert.Equal(Math.Min(1000, count), result.Count);
            Assert.Same(selected, Assert.Single(result, item => item.Source == files[index]));
            Assert.Equal(result.Select(i => i.Source), files.Skip(files.IndexOf(result[0].Source)).Take(result.Count));
        }
    }

    [Fact]
    public void MissingFileDoesNotSelectANeighbor()
    {
        var selected = PlaylistItem.FromPath("missing.mp4");
        Assert.Same(selected, Assert.Single(LocalQueue.Around(["another.mp4"], selected)));
    }

    [Fact]
    public void LongestMatchingStemWinsAndAmbiguousInputsNeedAChoice()
    {
        var first = PlaylistItem.FromPath(@"C:\movies\فیلم.mp4");
        var second = PlaylistItem.FromPath(@"C:\movies\فیلم.2.mkv");
        var duplicate = PlaylistItem.FromPath(@"D:\archive\فیلم.2.mp4");
        Assert.Same(second, LocalQueue.Match([first, second], "فیلم.2.fa.srt"));
        Assert.Same(second, LocalQueue.Match([second, duplicate], @"C:\movies\فیلم.2.en.srt"));
        Assert.Null(LocalQueue.Match([second, duplicate], "فیلم.2.en.srt"));
        Assert.Null(LocalQueue.Match([first, second], "ترجمه جدید.srt"));
        Assert.Same(first, LocalQueue.Match([first], "ترجمه جدید.srt"));
    }
}
