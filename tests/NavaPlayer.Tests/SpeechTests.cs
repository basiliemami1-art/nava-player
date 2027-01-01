using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Speech;
using NavaPlayer.Translation;
using Xunit;

namespace NavaPlayer.Tests;

/// <summary>Subtitles from the sound: everything but the recognizer itself, which needs a language pack (see SpeechChecks).</summary>
[Collection("speech")]
public class SpeechTests
{
    /// <summary>"Good@1 evening.@1.5-2" → words; without an end a word lasts 0.3 s.</summary>
    private static List<SpokenWord> Words(string text) => text.Split(' ').Select(w =>
    {
        var p = w.Split('@'); var t = p[1].Split('-');
        double start = double.Parse(t[0], System.Globalization.CultureInfo.InvariantCulture);
        return new SpokenWord(start, t.Length > 1 ? double.Parse(t[1], System.Globalization.CultureInfo.InvariantCulture) : start + 0.3, p[0]);
    }).ToList();

    private static List<SpokenWord> Even(string text, double start = 0, double each = 0.4) =>
        text.Split(' ').Select((w, i) => new SpokenWord(start + i * each, start + i * each + each - 0.05, w)).ToList();

    [Fact]
    public void Lines_end_with_the_sentence_or_a_long_pause()
    {
        var lines = SpeechText.Lines(Words("Hello@1 there.@1.4 How@2 are@2.3 you?@2.6 Well@5 then@5.3"));
        Assert.Equal(["Hello there.", "How are you?", "Well then"], lines.Select(l => l.Text));
        Assert.Equal(1, lines[0].Start); Assert.Equal(1.7, lines[0].End, 3); Assert.Equal(5, lines[2].Start);
        Assert.Equal(["او آمد؟", "بله."], SpeechText.Lines(Words("او@1 آمد؟@1.4 بله.@2")).Select(l => l.Text));
    }

    [Fact]
    public void Initials_and_an_open_end_are_no_sentence_end()
    {
        Assert.Single(SpeechText.Lines(Words("Mr.@1 Smith@1.3 met@1.6 J.@1.9 Brown...@2.2 today.@2.5")));
        Assert.Empty(SpeechText.Lines([]));
    }

    [Fact]
    public void A_long_sentence_is_divided_at_its_comma_and_otherwise_stays_whole()
    {
        var two = SpeechText.Lines(Even("Heavy rain has closed three bridges in the north of the country, and engineers say the main road will not open before Friday."));
        Assert.Equal(2, two.Count); Assert.EndsWith("country,", two[0].Text); Assert.StartsWith("and engineers", two[1].Text);
        Assert.Single(SpeechText.Lines(Even("And finally a small library in the mountains has received ten thousand books from readers all over the world.", each: 0.3)));
        var endless = SpeechText.Lines(Even(string.Join(' ', Enumerable.Repeat("word", 120))));
        Assert.True(endless.Count >= 4 && endless.All(l => l.Text.Length <= 150), string.Join("|", endless.Select(l => l.Text.Length)));
        Assert.Equal(120, endless.Sum(l => l.Text.Split(' ').Length));
    }

    [Fact]
    public void Only_what_can_no_longer_change_is_settled()
    {
        var w = Words("Good@1 evening.@1.5-2 The@3 main@3.3 road@3.6");
        Assert.Equal(2, SpeechText.Settled(w, 4));             // the second sentence is still being said
        Assert.Equal(0, SpeechText.Settled(w.GetRange(0, 2), 2.3)); // the recognizer may still change the last word
        Assert.Equal(2, SpeechText.Settled(w.GetRange(0, 2), 2.8));
        Assert.Equal(5, SpeechText.Settled(w, 5.5));           // a pause ends it too
        Assert.Equal(0, SpeechText.Settled([], 9));
        // someone who never stops: after nine seconds the words up to the best place, never the newest ones
        var on = Even(string.Join(' ', Enumerable.Repeat("so", 14)) + ", " + string.Join(' ', Enumerable.Repeat("so", 12)));
        Assert.Equal(0, SpeechText.Settled(on.GetRange(0, 20), 8));
        int n = SpeechText.Settled(on, on[^1].End);
        Assert.InRange(n, 8, on.Count - 3);
    }

    [Theory]
    [InlineData("10,00", "10,000")]
    [InlineData("1,250,00.", "1,250,000.")]
    [InlineData("$10,00", "$10,000")]
    [InlineData("10,000", "10,000")]
    [InlineData("10,25", "10,25")]
    [InlineData("10.00", "10.00")]
    [InlineData("books", "books")]
    public void A_zero_lost_from_thousands_is_put_back(string heard, string right) => Assert.Equal(right, SpeechEngine.Thousands(heard));

    [Fact]
    public void Heard_parts_join_and_leave_their_gaps()
    {
        var h = new PlayerViewModel.HeardParts();
        Assert.Equal(3, h.Next(3)); Assert.Equal(double.PositiveInfinity, h.Until(3));
        h.Add(1, 5); h.Add(5.1, 8);
        Assert.Equal(8, h.Next(1)); Assert.Equal(8, h.Next(0.8)); Assert.Equal(9, h.Next(9));
        h.Add(10, 12);
        Assert.Equal(8, h.Next(4)); Assert.Equal(10, h.Until(8)); Assert.Equal(12, h.Next(10));
        h.Add(8, 10);
        Assert.Equal(12, h.Next(2));
        h.Add(5, 5); h.Add(6, 2); // nothing
        Assert.Equal(12, h.Next(2));
    }

    [Fact]
    public void Every_language_has_a_name_and_a_pack()
    {
        Assert.All(SpeechPacks.Languages, code =>
        {
            Assert.NotEqual(code, SpeechPacks.NameOf(code));
            Assert.Contains(code, SpeechPacks.For(code)!.Languages);
        });
        Assert.All(SpeechPacks.All, p => { Assert.Equal(64, p.Sha256.Length); Assert.InRange(p.Size, 20_000_000, 50_000_000); });
        Assert.Equal(SpeechPacks.All.Count, SpeechPacks.All.Select(p => p.Sha256).Distinct().Count());
        Assert.Equal("en-fa", SpeechPacks.For("fa")!.Id); Assert.Equal("en-fa", SpeechPacks.For("en-US")!.Id); Assert.Null(SpeechPacks.For("xx"));
    }

    [Fact]
    public void The_silence_of_the_encoder_is_no_sound()
    {
        var wav = new MemoryStream(); var w = new BinaryWriter(wav);
        short[] samples = [3, -5, 7, 0, 0, 0];
        w.Write("RIFF"u8); w.Write(0); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(16000); w.Write(32000); w.Write((short)2); w.Write((short)16);
        w.Write("LIST"u8); w.Write(3); w.Write([1, 2, 3, 0]); // an odd chunk, with its padding
        w.Write("data"u8); w.Write(samples.Length * 2); foreach (var s in samples) w.Write(s);
        var pcm = AudioClipper.Samples(wav.ToArray(), int.MaxValue)!;
        Assert.Equal(6, pcm.Length); Assert.Equal(7 / 32768f, pcm[2]); Assert.Equal(3, CacheSound.WithoutTail(pcm));
        Assert.Equal(2, AudioClipper.Samples(wav.ToArray(), 2)!.Length);
        Assert.Null(AudioClipper.Samples([1, 2, 3], 5)); Assert.Null(AudioClipper.Samples(null, 5));
    }

    [Fact]
    public void A_line_heard_twice_is_there_once_and_the_own_language_is_not_translated()
    {
        string target = SettingsService.Current.TranslateTo;
        SettingsService.Current.TranslateTo = "fa";
        try
        {
            using var session = new TranslationSession("test", null, "google") { Hears = true };
            session.HeardIn("en");
            session.AddHeard([new(5, 7, "Second."), new(1, 3, "First one.")]);
            session.AddHeard([new(1.1, 3, "first one"), new(3.1, 4.8, "Between.")]);
            Assert.Equal(["First one.", "Between.", "Second."], session.Units.Select(u => u.Source));
            Assert.All(session.Units, u => Assert.Null(u.Fa));
            session.HeardIn("fa");
            session.AddHeard([new(8, 9, "سلام به همه")]);
            Assert.Equal("سلام به همه", session.Units[^1].Fa); Assert.True(session.Units[^1].GoogleTried);
        }
        finally { SettingsService.Current.TranslateTo = target; }
    }

    // ------------------------------------------------------------------ downloads

    private static async Task<(Exception? Error, string[] Left)> Install(Func<HttpListenerContext, Task> answer, CancellationToken ct = default)
    {
        using var server = new HttpListener();
        int port = 20000 + Random.Shared.Next(20000);
        server.Prefixes.Add($"http://127.0.0.1:{port}/"); server.Start();
        _ = Task.Run(async () => { try { while (true) { var c = await server.GetContextAsync(); await answer(c); try { c.Response.Close(); } catch { } } } catch { } });
        Environment.SetEnvironmentVariable("NAVA_SPEECH_BASE", $"http://127.0.0.1:{port}/");
        foreach (var f in Directory.GetFiles(SpeechPacks.Folder)) File.Delete(f);
        try { await SpeechPacks.InstallAsync(SpeechPacks.For("en")!, null, ct); return (null, Directory.GetFiles(SpeechPacks.Folder)); }
        catch (Exception ex) { return (ex, Directory.GetFiles(SpeechPacks.Folder)); }
        finally { Environment.SetEnvironmentVariable("NAVA_SPEECH_BASE", null); }
    }

    private static byte[] Gz(byte[] data) { var m = new MemoryStream(); using (var z = new GZipStream(m, CompressionMode.Compress)) z.Write(data); return m.ToArray(); }

    [Fact]
    public async Task A_changed_or_broken_download_never_becomes_a_pack()
    {
        var gz = Gz(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("not the model ", 5000))));
        var changed = await Install(async c => await c.Response.OutputStream.WriteAsync(gz));
        Assert.IsType<InvalidDataException>(changed.Error); Assert.Empty(changed.Left);

        var noise = new byte[200_000]; Random.Shared.NextBytes(noise);
        var garbage = await Install(async c => await c.Response.OutputStream.WriteAsync(noise));
        Assert.NotNull(garbage.Error); Assert.Empty(garbage.Left);

        var missing = await Install(c => { c.Response.StatusCode = 404; return Task.CompletedTask; });
        Assert.Equal(HttpStatusCode.NotFound, Assert.IsType<HttpRequestException>(missing.Error).StatusCode); Assert.Empty(missing.Left);

        using var stop = new CancellationTokenSource(400);
        var cancelled = await Install(async c => { await c.Response.OutputStream.WriteAsync(gz.AsMemory(0, 60)); await c.Response.OutputStream.FlushAsync(); await Task.Delay(5000); }, stop.Token);
        Assert.IsAssignableFrom<OperationCanceledException>(cancelled.Error); Assert.Empty(cancelled.Left);
        Assert.Empty(SpeechPacks.Installed);
    }

    [Fact]
    public void A_pack_counts_only_with_its_two_helpers()
    {
        foreach (var f in Directory.GetFiles(SpeechPacks.Folder)) File.Delete(f);
        var pack = SpeechPacks.For("en")!;
        long all = SpeechPacks.ToFetch(pack);
        File.WriteAllText(SpeechPacks.FileOf(pack), "x");
        Assert.Empty(SpeechPacks.Installed); Assert.False(SpeechPacks.Has(pack)); Assert.Equal(all - pack.Size, SpeechPacks.ToFetch(pack));
        File.WriteAllText(SpeechPacks.LanguageFinderFile, "x"); File.WriteAllText(SpeechPacks.SpeechFinderFile, "x");
        Assert.Equal(pack, Assert.Single(SpeechPacks.Installed)); Assert.Equal(pack, SpeechPacks.InstalledFor("fa")); Assert.Equal(0, SpeechPacks.ToFetch(pack));
        int changed = 0; void Count() => changed++; SpeechPacks.Changed += Count;
        try { SpeechPacks.Remove(pack); } finally { SpeechPacks.Changed -= Count; }
        Assert.Equal(1, changed); Assert.Empty(Directory.GetFiles(SpeechPacks.Folder)); // the helpers go with the last pack
    }
}
