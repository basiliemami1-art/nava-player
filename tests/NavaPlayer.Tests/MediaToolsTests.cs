using System.IO;
using System.Text;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Views;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>Bookmarks, lyrics, playlists, network servers, clips: what they keep, read and refuse.</summary>
public sealed class MediaToolsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("nava-tools-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }
    private string At(params string[] parts) => Path.Combine([_dir, .. parts]);
    private string Film(string folder, string name, int size)
    {
        Directory.CreateDirectory(At(folder));
        File.WriteAllBytes(At(folder, name), new byte[size]);
        return At(folder, name);
    }

    // ---------------------------------------------------------------- bookmarks

    [Fact]
    public void FilmsWithTheSameNameKeepTheirOwnBookmarks()
    {
        var one = Film("one", "01.mp4", 100); var two = Film("two", "01.mp4", 200);
        BookmarkService.Add(one, 20, "second"); BookmarkService.Add(one, 10, "first");
        Assert.False(BookmarkService.AdoptMoved(two, 60));
        Assert.Empty(BookmarkService.GetFor(two));
        Assert.Equal(["first", "second"], BookmarkService.GetFor(one).Select(b => b.Label));
    }

    [Fact]
    public void BookmarksFollowAFilmThatWasMovedAndStayEditable()
    {
        var old = Film("before", "moved film.mp4", 321);
        BookmarkService.Add(old, 10, "a", 60);
        var now = Film("after", "moved film.mp4", 321);
        Assert.False(BookmarkService.AdoptMoved(now, 60)); // a copy: the first one is still there
        File.Delete(old);
        Assert.True(BookmarkService.AdoptMoved(now, 60));
        BookmarkService.Add(now, 30, "b", 60);
        BookmarkService.Reload();
        var list = BookmarkService.GetFor(now);
        Assert.Equal(["a", "b"], list.Select(b => b.Label));
        Assert.True(BookmarkService.Rename(now, list[0].Id, "renamed"));
        Assert.True(BookmarkService.Remove(now, list[1].Id));
        Assert.Equal(["renamed"], BookmarkService.GetFor(now).Select(b => b.Label));
        Assert.Empty(BookmarkService.GetFor(old));
    }

    [Fact]
    public void AFreshTokenIsTheSameLinkAndAnotherFilmIsNot()
    {
        BookmarkService.Add("https://host.example/v/film.mp4?token=AAA&expires=1&id=7", 5, "x");
        Assert.Single(BookmarkService.GetFor("https://HOST.example/v/film.mp4?token=BBB&expires=2&id=7"));
        Assert.Empty(BookmarkService.GetFor("https://host.example/v/film.mp4?token=AAA&expires=1&id=8"));
        Assert.Empty(BookmarkService.GetFor("https://host.example/v/other.mp4?token=AAA"));
        Assert.DoesNotContain("film.mp4", File.ReadAllText(AppPaths.BookmarksFile)); // encrypted
    }

    // ------------------------------------------------------------------- lyrics

    [Fact]
    public void BilingualLyricsKeepOriginalAndTranslationApart()
    {
        var text = new StringBuilder("[ti:x]\n[offset:+500]\n");
        for (int i = 0; i < 60; i++) text.Append($"[00:{i:00}.00]line {i}\n[00:{i:00}.00]خط {i}\n");
        var got = LyricsService.ParseLrc(text.ToString());
        Assert.True(got.IsSynced);
        Assert.Equal(60, got.Lines.Count);
        Assert.All(got.Lines, l => { Assert.StartsWith("line", l.Original); Assert.StartsWith("خط", l.Translation); });
        Assert.Equal(9.5, got.Lines[10].Time, 3);
    }

    [Fact]
    public void ABreakInTheSingingEndsTheLine()
    {
        var got = LyricsService.ParseLrc("[00:01.00][00:21.00]chorus\n[00:05.00]\n[00:11.00]<00:11.00>verse <00:12.00>one").Lines;
        Assert.Equal(["chorus", "", "verse one", "chorus"], got.Select(l => l.Original));
        Assert.Equal("", got[LyricsService.ActiveIndexAt(got, 8)].Original);
        Assert.Equal(-1, LyricsService.ActiveIndexAt(got, 0.2));
    }

    [Theory]
    [InlineData("[999:99.999]x\n[00:1.5]y\n[]\n[00:00.00]")]
    [InlineData("\0\0\0")]
    [InlineData("[ar:only tags]")]
    public void OddLyricsDoNotFail(string text) => Assert.NotNull(LyricsService.ParseLrc(text));

    [Fact]
    public async Task ImportingLyricsNeverTouchesTheUsersFiles()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var song = Film("songs", "ترانه.mp3", 10);
        var own = Path.ChangeExtension(song, ".lrc");
        File.WriteAllBytes(own, Encoding.GetEncoding(1256).GetBytes("[00:01.00]شب آرام\n"));
        var before = File.ReadAllBytes(own);
        Assert.Equal("شب آرام", (await LyricsService.FindLocalAsync(song, default))!.Lines[0].Original);

        File.WriteAllText(At("other.lrc"), "[00:01.00]another text\n");
        Assert.NotNull(LyricsService.Import(song, At("other.lrc")));
        Assert.Equal("another text", (await LyricsService.FindLocalAsync(song, default))!.Lines[0].Original);
        Assert.Equal(before, File.ReadAllBytes(own));

        LyricsService.RemoveOwn(song);
        Assert.Equal("شب آرام", (await LyricsService.FindLocalAsync(song, default))!.Lines[0].Original);
    }

    [Fact]
    public void OnlineLyricsMustFitTheRecording()
    {
        const string json = """[{"duration":300,"syncedLyrics":"[00:01.00]long version"},{"duration":201,"syncedLyrics":"[00:01.00]right"},{"duration":200,"plainLyrics":"plain"}]""";
        Assert.Equal("[00:01.00]right", LyricsService.Best(json, 200));
        Assert.Equal("[00:01.00]long version", LyricsService.Best(json, 300));
        Assert.Null(LyricsService.Best(json, 100));
        Assert.Equal(("Song", "Singer"), LyricsService.Query("03. Singer - Song (Official Video)", null));
    }

    [Fact]
    public void NothingIsSentWithoutTheUsersConsent()
    {
        var fresh = new AppSettings();
        Assert.False(fresh.OnlineLyrics);
        Assert.False(fresh.TranslateLyrics);
    }

    // ---------------------------------------------------------------- playlists

    [Fact]
    public void PlaylistsOfOtherPlayersAreUnderstood()
    {
        var a = Film("music", "a.mp3", 5); var b = Film("music", "b c.mp3", 5);
        File.WriteAllText(At("list.m3u8"), $"#EXTM3U\r\n#PLAYLIST:مهمانی\r\n#EXTINF:1,A\r\nmusic/a.mp3\r\n{new Uri(b).AbsoluteUri}\r\nmusic\\missing.mp3\r\nhttps://x.example/y.mp3\r\nbad|name?.mp3\r\n");
        var (list, skipped) = MusicPlaylistService.ImportM3u8(At("list.m3u8"));
        Assert.StartsWith("مهمانی", list.Name);
        Assert.Contains(a, list.Tracks, StringComparer.OrdinalIgnoreCase);
        Assert.Contains(b, list.Tracks, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(list.Tracks, t => t.StartsWith("http", StringComparison.Ordinal));
        Assert.True(skipped >= 1);

        MusicPlaylistService.ExportM3u8(list, At("out.m3u8"));
        Assert.Equal(list.Tracks, M3uFile.Read(At("out.m3u8")).Entries.Select(e => e.Source));
        MusicPlaylistService.Delete(list.Id);
    }

    [Fact]
    public void PlaylistsSurviveARestartInTheirOrder()
    {
        var songs = Enumerable.Range(1, 4).Select(i => Film("p", $"{i}.mp3", 5)).ToArray();
        var list = MusicPlaylistService.Create("صبح", songs);
        Assert.Equal(0, MusicPlaylistService.AddTracks(list.Id, [songs[0].ToUpperInvariant()])); // already there
        Assert.True(MusicPlaylistService.Move(list.Id, songs[3], -1));
        Assert.Equal(1, MusicPlaylistService.RemoveTracks(list.Id, [songs[0]]));
        MusicPlaylistService.Reload();
        Assert.Equal([songs[1], songs[3], songs[2]], MusicPlaylistService.Find(list.Id)!.Tracks);
        Assert.True(MusicPlaylistService.Rename(list.Id, "شب"));
        Assert.True(MusicPlaylistService.Delete(list.Id));
        Assert.Null(MusicPlaylistService.Find(list.Id));
    }

    // ----------------------------------------------------------- network servers

    private static string Entry(string href, bool folder = false) =>
        $"<d:response><d:href>{href}</d:href><d:propstat><d:prop><d:resourcetype>{(folder ? "<d:collection/>" : "")}</d:resourcetype><d:getcontentlength>7</d:getcontentlength></d:prop></d:propstat></d:response>";

    [Fact]
    public void AServerListNeverPointsAnywhereElse()
    {
        var folder = new Uri("https://nas.example:5006/dav/");
        var items = MediaServerService.ParseWebDavMultiStatus("<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\">" + Entry("/dav/", true) + Entry("/dav/Season%201/", true)
            + Entry("/dav/film%20%231%2050%25%20off.mp4") + Entry("http://trap.example/dav/%D8%B4%D8%A8.mp4") + Entry("/dav/Season%2010/", true) + Entry("/dav/Season%202/", true) + Entry("/dav/notes.txt") + "</d:multistatus>", folder);
        Assert.Equal(["Season 1", "Season 2", "Season 10", "film #1 50% off", "شب"], items.Select(i => i.Name));
        Assert.All(items, i => Assert.StartsWith("https://nas.example:5006/dav/", i.PathOrUrl));
        Assert.Contains(items, i => i.PathOrUrl.EndsWith("film%20%231%2050%25%20off.mp4", StringComparison.Ordinal));
    }

    [Fact]
    public void AServerAnswerCannotReadFilesOfThisPc()
    {
        File.WriteAllText(At("secret.txt"), "secret");
        var xml = $"<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY e SYSTEM \"{new Uri(At("secret.txt")).AbsoluteUri}\">]><d:multistatus xmlns:d=\"DAV:\">{Entry("/dav/&e;.mp4")}</d:multistatus>";
        Assert.ThrowsAny<Exception>(() => MediaServerService.ParseWebDavMultiStatus(xml, new Uri("http://nas/dav/")));
    }

    [Fact]
    public void AccountsAreEncryptedAndOnlyMatchTheirOwnServer()
    {
        var acc = MediaServerService.SaveAccount(new MediaServerAccount { Kind = "webdav", Name = "NAS", BaseUrl = "https://nas.example/dav", Username = "ali", Password = "p:w,ß" });
        Assert.DoesNotContain("p:w", File.ReadAllText(AppPaths.MediaServersFile));
        MediaServerService.Reload();
        Assert.Equal("p:w,ß", MediaServerService.Accounts().Single(a => a.Id == acc.Id).Password);
        Assert.Equal(acc.Id, MediaServerService.AccountFor("https://nas.example/dav/x.mp4")?.Id);
        foreach (var other in new[] { "https://nas.example.evil.example/dav/x.mp4", "https://nas.example:444/dav/x.mp4", "http://nas.example/dav/x.mp4", "https://nas.example@evil.example/dav/x.mp4", "file:///c:/x.mp4", "" })
            Assert.Null(MediaServerService.AccountFor(other));
        MediaServerService.RemoveAccount(acc.Id);
        Assert.Null(MediaServerService.AccountFor("https://nas.example/dav/x.mp4"));
    }

    // -------------------------------------------------------------------- clips

    [Fact]
    public void AClipCannotReplaceItsOwnFilm()
    {
        var film = Film("clips", "film.mp4", 50);
        Assert.ThrowsAny<Exception>(() => SafeOutput.Refuse(At("clips", ".", "FILM.mp4"), film));
        Assert.True(SafeOutput.SameFile(film, At("clips", "..", "clips", "film.MP4")));
        SafeOutput.Refuse(At("clips", "film clip.mp4"), film);
    }

    [Fact]
    public void AFailedClipLeavesTheEarlierFileAlone()
    {
        var target = Film("clips", "done.mp4", 50);
        Assert.Throws<InvalidOperationException>(() => SafeOutput.Write<string>(target, part => { File.WriteAllText(part, "half"); throw new InvalidOperationException(); }));
        Assert.Equal(50, new FileInfo(target).Length);
        Assert.Single(Directory.GetFiles(At("clips")));
        SafeOutput.Write(target, part => { File.WriteAllText(part, "whole"); return ""; });
        Assert.Equal("whole", File.ReadAllText(target));
    }

    [Theory]
    [InlineData("1:02:03.5", 3723.5)]
    [InlineData("۰۲:۰۳٫۵", 123.5)]
    [InlineData("90", 90.0)]
    [InlineData("x", null)]
    [InlineData("-5", null)]
    public void ClipTimesCanBeTypedInBothLanguages(string text, double? seconds) =>
        Assert.Equal(seconds, ClipExportWindow.TryParseClock(text, out var s) ? s : null);

    [Fact]
    public void RequestHeadersStayWhole() =>
        Assert.Equal("A: 1\\,2,B: x", MpvHeaders.List([new("A", "1,2"), new("Bad", "x\r\nInjected: 1"), new("B", "x")]));

    [Theory]
    [InlineData(200, 100, 0)]   // the middle moves the window
    [InlineData(2, 100, 10)]
    [InlineData(398, 100, 11)]
    [InlineData(200, 2, 12)]
    [InlineData(200, 223, 15)]
    [InlineData(2, 2, 13)]
    [InlineData(398, 2, 14)]
    [InlineData(2, 223, 16)]
    [InlineData(398, 223, 17)]
    public void TheEdgesOfTheSmallWindowAreItsGrips(double x, double y, int code) =>
        Assert.Equal(code, PipOverlayWindow.EdgeAt(new System.Windows.Point(x, y), 400, 225));
}
