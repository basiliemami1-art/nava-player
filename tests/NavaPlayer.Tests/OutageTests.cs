using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using NavaPlayer.Subtitles;
using NavaPlayer.Services;
using NavaPlayer.Translation;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>A network that is gone for a while: translation goes on afterwards, and drives that are off hold nothing up.</summary>
[Collection("speech")] // changes the same settings and stand-ins as SpeechTests
public sealed class OutageTests : IDisposable
{
    private readonly string _target = SettingsService.Current.TranslateTo;
    public OutageTests() { SettingsService.Current.TranslateTo = "de"; Net.TestPace = 0.02; }
    public void Dispose() { SettingsService.Current.TranslateTo = _target; Net.TestPace = 1; GoogleTranslator.TestAnswer = null; FileProbe.TestNetwork = null; }

    [Fact]
    public void A_dead_line_is_an_outage_and_a_refused_text_is_not()
    {
        static HttpRequestException Status(HttpStatusCode c) => new("x", null, c);
        Assert.True(GoogleTranslator.IsOutage(new HttpRequestException("no such host")));
        Assert.True(GoogleTranslator.IsOutage(Status(HttpStatusCode.TooManyRequests)));
        Assert.True(GoogleTranslator.IsOutage(Status(HttpStatusCode.BadGateway)));
        Assert.True(GoogleTranslator.IsOutage(Status(HttpStatusCode.Forbidden))); // a filter
        Assert.True(GoogleTranslator.IsOutage(new JsonException())); // the page of a filter in place of the reply
        Assert.True(GoogleTranslator.IsOutage(new TaskCanceledException()));
        Assert.False(GoogleTranslator.IsOutage(Status(HttpStatusCode.BadRequest)));
        Assert.False(GoogleTranslator.IsOutage(Status(HttpStatusCode.RequestEntityTooLarge)));
        Assert.False(GoogleTranslator.IsOutage(new InvalidOperationException()));
    }

    [Fact]
    public async Task Every_line_is_translated_after_the_internet_comes_back()
    {
        bool online = false; int refused = 0;
        GoogleTranslator.TestAnswer = (texts, _) =>
        {
            if (!Volatile.Read(ref online)) { Interlocked.Increment(ref refused); throw new HttpRequestException("no such host"); }
            return Task.FromResult(texts.Select(t => "«" + t + "»").ToArray());
        };
        var cues = Enumerable.Range(0, 120).Select(i => new SubtitleCue(i * 3, i * 3 + 2, $"Sentence number {i}.")).ToList();
        using var session = new TranslationSession(cues, "Test", "eng", "google", false);
        session.Start(0);
        await Until(() => refused >= 8); // longer than the few tries an ordinary mistake gets
        Assert.All(session.Units, u => Assert.Null(u.Fa));
        Volatile.Write(ref online, true);
        await Until(() => session.Units.All(u => u.Fa != null));
        Assert.All(session.Units, u => Assert.Equal("«" + u.Source + "»", u.Fa));
    }

    private static async Task Until(Func<bool> condition)
    {
        var clock = Stopwatch.StartNew();
        while (!condition()) { Assert.True(clock.Elapsed.TotalSeconds < 15, "waited too long"); await Task.Delay(20); }
    }

    // --------------------------------------------------------- network drives

    [Theory]
    [InlineData(@"\\nas\films\a.mkv", @"\\nas")]
    [InlineData(@"\\?\UNC\nas\films\a.mkv", @"\\nas")]
    [InlineData("//nas/films/a.mkv", @"\\nas")]
    [InlineData(@"\\localhost\c$\a.mkv", null)]
    [InlineData(@"C:\films\a.mkv", null)]
    [InlineData(@"\\?\C:\films\a.mkv", null)]
    [InlineData("https://example.com/a.mkv", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void The_place_of_a_file(string? path, string? place) => Assert.Equal(place, FileProbe.NetworkPlace(path));

    [Fact]
    public async Task A_computer_that_is_off_is_asked_once_and_holds_nothing_up()
    {
        int asked = 0;
        FileProbe.TestNetwork = _ => { Interlocked.Increment(ref asked); Thread.Sleep(2700); return false; };
        string off = @"\\off-" + Guid.NewGuid().ToString("N")[..8];
        var here = Path.GetTempFileName();
        try
        {
            var items = new[] { off + @"\films\1.mkv", here, off + @"\films\2.mkv", off + @"\films\3.mkv" };
            var shown = new List<string[]>();
            var clock = Stopwatch.StartNew();
            var all = FileProbe.FirstReachableAsync(items, f => f, 10, now => { lock (shown) shown.Add([.. now]); });
            Assert.True(clock.ElapsedMilliseconds < 500, $"waited {clock.ElapsedMilliseconds} ms");
            lock (shown) Assert.Equal([here], Assert.Single(shown)); // our own file is there at once
            await all;
            Assert.Equal(1, asked); // the other two are not asked as well
            Assert.True(FileProbe.IsAway(items[2]));
            clock.Restart();
            Assert.False(await FileProbe.ExistsAsync(items[3]));
            Assert.True(clock.ElapsedMilliseconds < 200); Assert.Equal(1, asked);
        }
        finally { File.Delete(here); }
    }

    [Fact]
    public async Task Files_of_a_computer_that_is_on_join_in_their_order()
    {
        FileProbe.TestNetwork = path => { Thread.Sleep(30); return !path.Contains("gone"); };
        string on = @"\\on-" + Guid.NewGuid().ToString("N")[..8];
        var here = Path.GetTempFileName();
        try
        {
            var items = new[] { on + @"\f\new.mkv", here, on + @"\f\gone.mkv", on + @"\f\old.mkv" };
            IReadOnlyList<string> last = [];
            await FileProbe.FirstReachableAsync(items, f => f, 3, now => last = now);
            Assert.Equal([items[0], here, items[3]], last);
            Assert.False(FileProbe.IsAway(items[2])); // that one is deleted, its computer is on
        }
        finally { File.Delete(here); }
    }
}
