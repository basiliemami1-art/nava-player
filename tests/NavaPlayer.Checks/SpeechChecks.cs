using System.IO;
using System.Text.RegularExpressions;
using NavaPlayer;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Speech;
using NavaPlayer.Translation;

/// <summary>Subtitles from the sound, with the recognizer on this computer. Needs the English–Persian pack (see BUILDING.md); without it this part is left out.</summary>
internal static partial class Program
{
    private static readonly string[] Spoken =
    [
        "Good evening, and welcome to the news.", "Heavy rain has closed three bridges in the north.", "Engineers say the main road will open on Friday.",
        "The prime minister visited the area this morning.", "In sport, the national team won after a late goal.", "A small library has received ten thousand books.",
        "The weather will be warm and dry tomorrow.", "Good night, and see you again tomorrow.",
    ];

    private static string[] PlainWords(string text) => Regex.Replace(text.ToLowerInvariant(), "[^a-z ]", "").Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>The words of a sentence found in what was heard, in order.</summary>
    private static double Alike(string said, string heard)
    {
        var a = PlainWords(said); var b = PlainWords(heard); var t = new int[a.Length + 1, b.Length + 1];
        for (int i = 1; i <= a.Length; i++) for (int j = 1; j <= b.Length; j++) t[i, j] = a[i - 1] == b[j - 1] ? t[i - 1, j - 1] + 1 : Math.Max(t[i - 1, j], t[i, j - 1]);
        return 2.0 * t[a.Length, b.Length] / Math.Max(1, a.Length + b.Length);
    }

    /// <summary>Puts the pack where Nava looks for it; false (and said) without one.</summary>
    private static bool SpeechPacksHere()
    {
        var packs = Environment.GetEnvironmentVariable("NAVA_TEST_SPEECH_DIR");
        if (packs == null || !File.Exists(Path.Combine(packs, "en-fa.tzf"))) { Console.WriteLine("SKIP subtitles from the sound: no language pack in NAVA_TEST_SPEECH_DIR"); return false; }
        foreach (var f in new[] { "en-fa.tzf", "tinylid.bin", "silero_vad.onnx" }) File.Copy(Path.Combine(packs, f), Path.Combine(AppPaths.SpeechDir, f), true);
        return true;
    }

    private static void TestSpeech(MainWindow window, string media)
    {
        if (!SpeechPacksHere()) return;
        Check(SpeechEngine.Ready && SpeechPacks.InstalledFor("fa") != null && SpeechPacks.InstalledFor("tr") == null, "The recognizer and its language pack are ready");

        string film = Path.Combine(media, "speech.mkv"), channel = Path.Combine(media, "speech.ts");
        var pcm = AudioClipper.SamplesAsync(film, 0, 48, null, null, default).GetAwaiter().GetResult()!;
        Check(Math.Abs(pcm.Length / 16000.0 - 48) < 0.1, $"The film's sound is read ({pcm.Length / 16000.0:0.00} s)");
        var language = SpeechEngine.Language(pcm);
        Check(language is { Language: "en", Sure: > 0.7 }, $"The language is recognized: {language}");
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var words = SpeechEngine.Hear(pcm, "en");
        double speed = 48 / clock.Elapsed.TotalSeconds;
        var lines = SpeechText.Lines(words);
        foreach (var l in lines) Console.WriteLine($"     {l.Start:0.00}-{l.End:0.00} {l.Text}");
        Check(lines.Count == Spoken.Length && lines.Zip(Spoken).All(p => Alike(p.Second, p.First.Text) > 0.85), $"Every sentence is written down ({speed:0}× the speed of speech)");
        Check(lines.Select((l, i) => Math.Abs(l.Start - (2 + 6 * i))).Max() < 0.4, "Each line starts when it is said");

        // what the player has in memory, without the disk or a second connection
        var vm = window.Vm;
        using var feed = new LiveFeed(channel, 48);
        var item = PlaylistItem.FromUrl(feed.Url, "Spoken channel"); item.Channel = new IptvChannel { Url = feed.Url, Name = "Spoken channel", Number = 1 };
        vm.Playlist.ReplaceWith([item]); vm.PlayItem(item);
        Until(() => vm.HasMedia && vm.BufferedEnd > 9.5, "The channel is downloaded ahead");
        foreach (var (from, to) in new[] { (1.0, 5.5), (1.7, 4.3), (2.5, 9.0), (7.2, 9.4) })
        {
            clock.Restart();
            var heard = CacheSound.Read(vm.Mpv, from, to, default);
            Check(heard != null, $"Sound from the memory of the player, {from}-{to}: {clock.ElapsedMilliseconds} ms");
            // the same moment in the film: where do they match best?
            double late = Offset(pcm, heard!.Value.Pcm, heard.Value.Start);
            Check(Math.Abs(heard.Value.Start - from) < 0.03 && Math.Abs(late) < 0.05, $"… is the sound of that moment (off by {late * 1000:0} ms)");
        }
        int missed = 0; // short pieces, also while every other thread is busy
        using (var busy = new CancellationTokenSource())
        {
            var load = Enumerable.Range(0, Environment.ProcessorCount).Select(_ => Task.Run(() => { while (!busy.IsCancellationRequested) Thread.SpinWait(200); })).ToArray();
            for (int k = 0; k < 8; k++)
            {
                clock.Restart(); var got = CacheSound.Read(vm.Mpv, 2, 3.5, default);
                if (got is not { Pcm.Length: > 20000 }) { missed++; Console.WriteLine($"     {k}: {got?.Pcm.Length} samples from {got?.Start:0.00} after {clock.ElapsedMilliseconds} ms"); }
            }
            busy.Cancel(); Task.WaitAll(load);
        }
        Check(missed == 0, $"A short piece is never missed ({missed} of 8)");
        for (int k = 0, compared = 0; k < 40 && compared < 3; k++)
        {
            Wait(330); // also the very newest, beyond the last key frame
            double newest = vm.Mpv.GetDouble("demuxer-cache-time") ?? 0;
            var fresh = CacheSound.Read(vm.Mpv, newest - 3.6, newest - 0.1, default);
            if (fresh is { } quiet && quiet.Pcm.Count(x => Math.Abs(x) > 0.03) < 6000) continue; // nobody speaks: nothing to compare
            double late = fresh is { } f ? Offset(pcm, f.Pcm, f.Start) : 9;
            if (++compared == 3 || Math.Abs(late) > 0.05) Check(Math.Abs(late) < 0.05, $"The newest sound, {newest:0.0}, has the right time (off by {late * 1000:0} ms)");
        }
        int empty = 0, behind = 0; // key frames are seconds apart: also from a moment after the last one
        for (int k = 0; k < 12 && behind < 4; k++)
        {
            Wait(260);
            if (vm.InMemory(vm.Position) is not { } m) { empty++; continue; }
            if (m.End - m.Reach < 0.8) continue;
            behind++;
            var fresh = CacheSound.Read(vm.Mpv, m.Reach + 0.4, m.End, default, m.Reach);
            if (fresh is not { } f || Math.Abs(f.Start - m.Reach - 0.4) > 0.03 || Math.Abs(f.Start + f.Pcm.Length / (double)CacheSound.Rate - m.End) > 0.01) empty++;
        }
        Check(empty == 0 && behind > 0, $"Sound after the last key frame is there too ({behind - empty} of {behind})");
        Check(feed.Connections == 1, "No second connection to the channel");

        // switched off at any moment of it, the player goes on (it once waited for a reader that had left, for good)
        var given = new Random(5); int dropped = 0;
        var pulls = Task.Run(async () =>
        {
            for (int k = 0; k < 60; k++)
            {
                using var off = new CancellationTokenSource(TimeSpan.FromMilliseconds(given.NextDouble() * 25));
                double newest = vm.Mpv.GetDouble("demuxer-cache-time") ?? 0;
                if (CacheSound.Read(vm.Mpv, newest - 6, newest - 0.1, off.Token) == null) dropped++;
                await Task.Delay(5);
            }
        });
        Until(() => pulls.IsCompleted, "Listening can be dropped at any moment"); Check(!pulls.IsFaulted && dropped > 5, $"... {dropped} of 60 were");

        // the whole way, from the start of the channel: a viewer presses the subtitle button on a channel without captions
        vm.Stop(); Wait(200);
        using var feed2 = new LiveFeed(channel, 48);
        var again = PlaylistItem.FromUrl(feed2.Url, "Spoken channel 2"); again.Channel = new IptvChannel { Url = feed2.Url, Name = "Spoken channel 2", Number = 2 };
        vm.Playlist.ReplaceWith([again]); vm.PlayItem(again);
        Until(() => vm.HasMedia && vm.Position is > 0.2 and < 6, "The channel starts again");
        int requests = 0;
        string target = SettingsService.Current.TranslateTo;
        SettingsService.Current.TranslateTo = "de";
        GoogleTranslator.TestAnswer = async (texts, ct) => { requests++; await Task.Delay(400, ct); return texts.Select(t => "«" + t + "»").ToArray(); };
        var said = new List<string>(); void Heard(string _, string text) => said.Add(text);
        string? wanted = "-"; void Wanted(string? l) => wanted = l;
        vm.Osd += Heard; vm.SpeechPackNeeded += Wanted;
        try
        {
            Until(() => vm.Position > 7, "The channel plays");
            clock.Restart();
            vm.TogglePersian();
            Until(() => vm.PersianText != null, $"Subtitles from the sound of the channel");
            Check(clock.Elapsed.TotalSeconds < 6, $"The first one is there after {clock.Elapsed.TotalSeconds:0.0} s");
            var shown = new List<(double At, string Text)>(); string? last = null;
            void Watch(double until) { while (vm.Position < until && clock.Elapsed.TotalSeconds < 60) { if (vm.PersianText != last && (last = vm.PersianText) != null) shown.Add((vm.Position, last)); Wait(40); } }
            Watch(34.5);
            foreach (var l in shown) Console.WriteLine($"     {l.At:0.0} {l.Text}");
            var times = Enumerable.Range(1, 5).Select(i => shown.Where(l => l.Text.StartsWith('«') && Alike(Spoken[i], l.Text) > 0.8).Select(l => l.At - (2 + 6 * i)).ToArray()).ToArray();
            Check(times.All(t => t.Length == 1 && t[0] is > -0.3 and < 0.6), $"Every sentence once, translated, when it is said (at most {times.SelectMany(t => t).DefaultIfEmpty(9).Max():0.0} s late)");
            Check(said.Count(t => t.Contains(L.T("ثانیه عقب‌تر", "Went back"), StringComparison.Ordinal)) is 0 or 1 && !vm.IsTimeShifted, "The channel goes back once at most and still counts as live");
            Check(feed2.Connections == 1 && requests is > 0 and < 12, $"Still one connection ({requests} translation requests)");
            Check(vm.PersianStatus.Contains(SpeechPacks.NameOf("en"), StringComparison.Ordinal) && !vm.PersianError, "The status says what is heard: " + vm.PersianStatus);
            vm.TogglePersian(); Wait(300);
            Check(!vm.PersianOn && vm.PersianText == null, "Off is off");

            // the viewer says it is another language, whose pack is not here
            vm.SpeakIn("tr");
            Until(() => wanted == "tr" && vm.PersianError, "A missing language pack is asked for: " + vm.PersianStatus);
            vm.SpeakIn(null);
            Until(() => vm.PersianOn && !vm.PersianError, "Back to recognizing the language");

            // a film on this computer
            vm.Stop(); Wait(200);
            var copy = Path.Combine(_root, "spoken film.mkv"); File.Copy(film, copy, true);
            vm.OpenPaths([copy]);
            Until(() => vm.HasMedia && vm.CanHear && vm.Position > 0.2, "A film without subtitles plays");
            requests = 0; clock.Restart(); last = null; shown.Clear();
            vm.TogglePersian();
            Until(() => vm.Session is { Units.Count: 8 }, "All its sentences are made into subtitles");
            Check(clock.Elapsed.TotalSeconds < 8 && vm.Session!.Units.Select((u, i) => Math.Abs(u.Start - (2 + 6 * i))).Max() < 0.4 && vm.Session.Units.All(u => u.Fa!.StartsWith('«')), $"… in {clock.Elapsed.TotalSeconds:0.0} s, each with its time and translation");
            vm.Seek(13.2); Until(() => vm.PersianText?.Contains("road", StringComparison.Ordinal) == true, "… and shown after a jump");
            int before = requests;
            vm.TogglePersian(); Wait(200); vm.TogglePersian();
            Until(() => vm.Session is { Units.Count: 8 }, "The second time they come from the memory"); Check(requests == before, "… without asking again");

            // no pack at all: says so and asks for one, and nothing is sent or started
            vm.TogglePersian(); foreach (var f in Directory.GetFiles(AppPaths.SpeechDir)) { SpeechEngine.Release(); File.Delete(f); }
            wanted = "-"; vm.TogglePersian();
            Until(() => wanted != "-", "Without any pack the window for one is asked for");
            Check(!vm.PersianOn && window.OwnedWindows.OfType<NavaPlayer.Views.SpeechPackWindow>().Count() == 1, "… and nothing has started");
            window.OwnedWindows.OfType<NavaPlayer.Views.SpeechPackWindow>().Single().Close();
        }
        finally { vm.Osd -= Heard; vm.SpeechPackNeeded -= Wanted; GoogleTranslator.TestAnswer = null; SettingsService.Current.TranslateTo = target; }
    }

    /// <summary>Many channels have a caption track without words in it: the sound is used then, until the captions have words.</summary>
    private static void TestEmptyCaptions(MainWindow window, string channel)
    {
        if (!SpeechPacksHere()) return;
        if (!File.Exists(channel)) throw new FileNotFoundException(@"speech-captions.ts is missing: run tests\make-test-media.ps1.", channel);
        var vm = window.Vm; string target = SettingsService.Current.TranslateTo;
        SettingsService.Current.TranslateTo = "de";
        GoogleTranslator.TestAnswer = (texts, ct) => Task.FromResult(texts.Select(t => "«" + t + "»").ToArray());
        using var feed = new LiveFeed(channel, 48);
        var item = PlaylistItem.FromUrl(feed.Url, "Captions"); item.Channel = new IptvChannel { Url = feed.Url, Name = "Captions", Number = 3 };
        try
        {
            vm.Playlist.ReplaceWith([item]); vm.PlayItem(item);
            Until(() => vm.HasMedia && vm.SubtitleTracks.Any(t => t.IsText), "A channel with a caption track plays");
            Wait(600); // the wish for subtitles goes with the viewer from the channel before, if there was one
            if (!vm.PersianOn) vm.TogglePersian();
            Until(() => vm.PersianOn, "Subtitles are on"); Check(!vm.Hearing, "Its own captions are tried first");
            Until(() => vm.Hearing, "The captions stay empty: the sound is listened to", 22000);
            var shown = new List<string>();
            void See() { if (vm.PersianText is { } t && (shown.Count == 0 || shown[^1] != t)) shown.Add(t); Wait(40); }
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (vm.Hearing && clock.Elapsed.TotalSeconds < 35) See();
            int heard = shown.Count;
            Check(shown.Any(t => t.StartsWith('«') && Spoken.Any(s => Alike(s, t) > 0.8)), "What is said is shown, translated: " + string.Join(" ", shown));
            Check(!vm.Hearing && vm.PersianOn, $"When the captions have words they take over ({vm.Position:0.0} s)");
            clock.Restart(); while (shown.Count < heard + 2 && clock.Elapsed.TotalSeconds < 9) See();
            Check(shown.Skip(heard).Any(t => t.Contains("until the end", StringComparison.Ordinal) || t.Contains("shown twice", StringComparison.Ordinal) || t.Contains("real words", StringComparison.Ordinal)), "… and are shown: " + string.Join(" ", shown.Skip(heard)));
            Check(feed.Connections == 1, "All of it over one connection");

            // a channel in a playlist file: nothing says that it is one, and its length grows while it plays
            vm.Stop(); Wait(200);
            using var plain = new LiveFeed(channel.Replace("speech-captions", "speech"), 48);
            var list = Path.Combine(_root, "one channel.m3u"); File.WriteAllText(list, "#EXTM3U\n#EXTINF:-1,One channel\n" + plain.Url + "\n");
            vm.OpenPaths([list]);
            Until(() => vm.HasMedia && vm.Position > 5, "A channel from a playlist file plays");
            if (!vm.PersianOn) vm.TogglePersian();
            shown.Clear(); clock.Restart();
            var seen = new List<(double At, string Text)>();
            while (clock.Elapsed.TotalSeconds < 22 && seen.Count < 3) { if (vm.PersianText is { } t && t.StartsWith('«') && (seen.Count == 0 || seen[^1].Text != t)) seen.Add((vm.Position, t)); Wait(40); }
            Check(seen.Count == 3 && seen.Skip(1).All(l => l.At % 6 is > 1.5 and < 2.8), "Its subtitles are made from the sound too, in time: " + string.Join(" ", seen.Select(l => $"{l.At:0.0} {l.Text}")));
        }
        finally { GoogleTranslator.TestAnswer = null; SettingsService.Current.TranslateTo = target; }
    }

    /// <summary>How much later <paramref name="part"/> really is than it says (seconds, within ±0.5 s).</summary>
    private static double Offset(float[] whole, float[] part, double says)
    {
        int at = (int)(says * 16000), best = 0; double most = double.MinValue;
        for (int d = -8000; d <= 8000; d += 4)
        {
            double sum = 0, a = 1e-9, b = 1e-9;
            for (int i = 1000; i < part.Length; i += 23)
            {
                int k = at + d + i;
                if (k < 0 || k >= whole.Length) continue;
                sum += whole[k] * part[i]; a += whole[k] * whole[k]; b += part[i] * part[i];
            }
            sum /= Math.Sqrt(a * b);
            if (sum > most) { most = sum; best = d; }
        }
        return best / 16000.0;
    }
}
