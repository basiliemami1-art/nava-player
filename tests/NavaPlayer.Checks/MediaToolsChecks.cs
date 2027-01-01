using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NavaPlayer;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Views;

/// <summary>Lyrics, bookmarks, clips, the small window, network servers and live recording, with the real engine and stand-in servers.</summary>
internal static partial class Program
{
    private static void TestMediaTools(string only)
    {
        var media = Environment.GetEnvironmentVariable("NAVA_TEST_MEDIA_DIR") ?? Path.Combine(AppContext.BaseDirectory, "../../../../../../test-media");
        var film = Path.Combine(_root, "film #1 50% off شب.mp4");
        File.Copy(Path.Combine(media, "h264_aac.mp4"), film, true);
        var window = new MainWindow(); window.Show(); window.ShowPage("player"); Wait(300);
        foreach (var (name, run) in new (string, Action)[]
        {
            ("songs", () => TestSongs(window)), ("clips", () => TestClips(film)), ("film", () => TestFilmTools(window, film)),
            ("servers", () => TestServers(window, film)), ("recording", () => TestRecording(window, Path.Combine(media, "live.ts"))),
            ("speech", () => TestSpeech(window, media)), ("captions", () => TestEmptyCaptions(window, Path.Combine(media, "speech-captions.ts"))),
        })
            if (only == "all" || only.Contains(name, StringComparison.Ordinal)) { run(); window.Vm.Stop(); Wait(200); }
        window.Close(); Wait(300);
    }

    // -------------------------------------------------------------------- songs

    /// <summary>A silent MP3 with a title, a singer and a cover of one colour.</summary>
    private static string Song(string folder, string file, string title, Color cover, int seconds = 20)
    {
        var picture = new DrawingVisual();
        using (var d = picture.RenderOpen()) d.DrawRectangle(new SolidColorBrush(cover), null, new Rect(0, 0, 64, 64));
        var bmp = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32); bmp.Render(picture);
        var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
        var image = new MemoryStream(); png.Save(image);

        var tags = new MemoryStream();
        void Frame(string id, byte[] body) { tags.Write(Encoding.ASCII.GetBytes(id)); tags.Write([(byte)(body.Length >> 24), (byte)(body.Length >> 16), (byte)(body.Length >> 8), (byte)body.Length, 0, 0]); tags.Write(body); }
        Frame("TIT2", [0, .. Encoding.Latin1.GetBytes(title)]);
        Frame("TPE1", [0, .. Encoding.Latin1.GetBytes("The Singer")]);
        Frame("APIC", [0, .. Encoding.ASCII.GetBytes("image/png\0"), 3, 0, .. image.ToArray()]);
        int n = (int)tags.Length;
        var path = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, folder)).FullName, file);
        using var f = File.Create(path);
        f.Write([(byte)'I', (byte)'D', (byte)'3', 3, 0, 0, (byte)(n >> 21 & 127), (byte)(n >> 14 & 127), (byte)(n >> 7 & 127), (byte)(n & 127)]);
        f.Write(tags.ToArray());
        var frame = new byte[417]; frame[0] = 0xFF; frame[1] = 0xFB; frame[2] = 0x90; frame[3] = 0xC0;
        for (int i = 0; i < seconds * 44100 / 1152; i++) f.Write(frame);
        return path;
    }

    private static void TestSongs(MainWindow window)
    {
        var vm = window.Vm;
        int asked = 0, sent = 0;
        LyricsService.TestLookup = (_, _, _, _) => { asked++; return Task.FromResult<string?>("[00:00.00]found online\n[00:02.00]second\n"); };
        LyricsService.TestTranslate = (lines, _) => { sent++; return Task.FromResult(lines.Select(l => (string?)("ترجمهٔ " + l)).ToArray()); };
        try
        {
            string red = Song("A", "01.mp3", "red", Colors.Red), blue = Song("B", "01.mp3", "blue", Colors.Blue);
            var own = Path.ChangeExtension(red, ".lrc");
            const string mine = "[00:00.00]my own line\n[00:01.50]second\n[00:03.00]third\n";
            File.WriteAllText(own, mine);
            vm.OpenPaths([red]);
            Until(() => vm.HasMedia && vm.IsAudioOnly && vm.MusicLyrics.Count == 3 && vm.MusicCover != null, "A song shows its cover and the LRC file beside it");
            Until(() => vm.ActiveLyricIndex >= 1, "The lyrics move with the song");
            var first = File.ReadAllBytes(vm.MusicCover!);
            var other = Path.Combine(_root, "other.lrc"); File.WriteAllText(other, "[00:00.00]someone else's\n");
            vm.OpenPaths([other]);
            Until(() => vm.MusicLyrics.Count == 1, "A dropped LRC file is used for the playing song");
            Check(File.ReadAllText(own) == mine, "The user's own LRC file is left as it was");
            vm.RemoveOwnLyrics();
            Until(() => vm.MusicLyrics.Count == 3, "Taking the added lyrics away brings the user's file back");

            vm.OpenPaths([blue]);
            Until(() => vm.HasMedia && vm.Title == "blue" && vm.MusicCover != null && !File.ReadAllBytes(vm.MusicCover).SequenceEqual(first), "Another song with the same file name has its own cover");
            Wait(600); Shot(window, "tools-song-consent");
            Check(vm.MusicLyrics.Count == 0 && asked == 0 && sent == 0, "Without the user's consent no song name and no lyrics leave the PC");
            vm.SetOnlineLyrics(true);
            Until(() => vm.MusicLyrics.Count == 2 && asked == 1, "After consent the lyrics are found online");
            Check(sent == 0, "Allowing the search does not allow the translation");
            vm.SetTranslateLyrics(true);
            Until(() => vm.MusicLyrics.All(l => l.HasTranslation) && sent > 0, "Lyrics are translated once that is allowed too");
            Shot(window, "tools-song-lyrics");
        }
        finally { LyricsService.TestLookup = null; LyricsService.TestTranslate = null; vm.SetOnlineLyrics(false); vm.SetTranslateLyrics(false); }
    }

    // -------------------------------------------------------------------- clips

    private static void TestClips(string film)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "clips")).FullName;
        string Export(ClipKind kind, string name, string? subtitle = null, CancellationToken ct = default)
        {
            var o = Path.Combine(folder, name);
            Pump(Task.Run(() => ClipExporter.ExportAsync(kind, film, null, subtitle, o, 10, 13, null, 320, 10, null, null, ct)), 60000);
            return o;
        }
        var srt = Path.Combine(_root, "clip.srt"); File.WriteAllText(srt, "1\n00:00:10,000 --> 00:00:13,000\nسلام\n");
        foreach (var (kind, name, sub) in new[] { (ClipKind.VideoMp4, "clip شب.mp4", srt), (ClipKind.AudioM4a, "clip.m4a", null), (ClipKind.AudioMp3, "clip.mp3", null), (ClipKind.AudioWav, "clip.wav", null) })
        {
            var made = Export(kind, name, sub);
            using var job = new NavaPlayer.Dubbing.MpvJob();
            var probe = job.Probe(made, default);
            Check(probe is { } p && Math.Abs(p.Duration - 3) < 0.1 && p.Tracks.Count == 1, $"A clip of 3 seconds is saved as {Path.GetExtension(name)} with its sound ({probe?.Duration:0.00} s)");
        }
        var gif = Export(ClipKind.AnimatedGif, "clip.gif", srt);
        using (var s = File.OpenRead(gif)) Check(new GifBitmapDecoder(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames.Count is >= 25 and <= 32, "A GIF of 3 seconds at 10 frames a second is saved");

        long size = new FileInfo(film).Length;
        bool refused = false;
        try { Pump(Task.Run(() => ClipExporter.ExportAsync(ClipKind.VideoMp4, film, null, null, film.ToUpperInvariant(), 10, 12, null, 320, 10, null, null, default)), 60000); } catch (Exception ex) when (ex is not TimeoutException) { refused = true; }
        Check(refused && new FileInfo(film).Length == size, "Saving a clip under the film's own name is refused and the film stays whole");
        using var cancel = new CancellationTokenSource(150);
        bool stopped = false;
        try { Export(ClipKind.VideoMp4, "canceled.mp4", null, cancel.Token); } catch (OperationCanceledException) { stopped = true; }
        Check(stopped && Directory.GetFiles(folder).Length == 5, "A canceled clip leaves no file behind");
    }

    // ----------------------------------------------- bookmarks and the small window

    [DllImport("user32.dll")] private static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, int[] r);

    private static void TestFilmTools(MainWindow window, string film)
    {
        var vm = window.Vm;
        vm.OpenPaths([film]);
        Until(() => vm.HasMedia && vm.Duration > 0 && vm.Position > 0.3, "A film with #, % and Persian letters in its name plays");
        vm.AddBookmark(12, "یک صحنه"); vm.AddBookmark(25, "Two");
        vm.Seek(5, true); Wait(300); vm.JumpToBookmark(1);
        Until(() => Math.Abs(vm.Position - 12) < 1.5, "Jumping to the next bookmark goes there");
        var marks = new BookmarksWindow(window); marks.Show(); Wait(250); Shot(marks, "tools-bookmarks"); marks.Close();
        var clip = new ClipExportWindow(window); clip.Show(); Wait(250); Shot(clip, "tools-clip"); clip.Close();
        vm.Stop(); Wait(200); vm.OpenPaths([film]);
        Until(() => vm.HasMedia && vm.Bookmarks.Count == 2, "The bookmarks are there when the film is opened again");

        window.EnterPip(); Wait(700);
        var pip = window.Pip;
        Check(pip is { IsVisible: true }, "The small window opens");
        var video = (IntPtr)long.Parse(vm.Mpv.GetString("wid")!, System.Globalization.CultureInfo.InvariantCulture);
        Check(GetParent(video) == new WindowInteropHelper(pip!).Handle, "The picture moves into the small window");
        double at = vm.Position; Wait(1200);
        Check(vm.Position > at + 0.5, "The film goes on there");
        int Width(IntPtr of) { var r = new int[4]; GetWindowRect(of, r); return r[2] - r[0]; }
        window.Width += 40; Wait(400);
        int small = Width(video);
        Check(Math.Abs(small - Width(new WindowInteropHelper(pip!).Handle)) <= 4, $"Resizing the main window does not disturb the small picture ({small})");
        pip!.Overlay.Reveal(); Wait(300); Shot(pip.Overlay, "tools-small-window");
        window.ExitPip(true); Wait(600);
        Check(window.Pip == null && vm.HasMedia && GetParent(video) == new WindowInteropHelper(window).Handle && Width(video) > small, "Closing it brings the picture back to the main window");
    }

    // ---------------------------------------------------------- network servers

    /// <summary>A small web server that remembers what it was asked.</summary>
    private sealed class StandIn : IDisposable
    {
        internal sealed record Answer(int Code, string Type, byte[] Body, string Extra = "");
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Func<string, string, string, Answer> _answer;
        public readonly List<string> Seen = [];
        public string Base { get; }
        public StandIn(Func<string, string, string, Answer> answer) { _answer = answer; _listener.Start(); Base = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port; _ = Loop(); }
        public bool Got(string text) { lock (Seen) return Seen.Any(s => s.Contains(text, StringComparison.OrdinalIgnoreCase)); }
        private async Task Loop() { try { while (true) { var c = await _listener.AcceptTcpClientAsync(); _ = Task.Run(() => One(c)); } } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { } }
        private void One(TcpClient client)
        {
            using (client)
                try
                {
                    var stream = client.GetStream(); var head = new StringBuilder(); int b;
                    while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && (b = stream.ReadByte()) >= 0) head.Append((char)b);
                    if (head.Length == 0) return;
                    var text = head.ToString();
                    lock (Seen) Seen.Add(text);
                    var body = new StringBuilder();
                    if (Regex.Match(text, @"Content-Length: (\d+)", RegexOptions.IgnoreCase) is { Success: true } len) for (int n = int.Parse(len.Groups[1].Value); n > 0; n--) body.Append((char)stream.ReadByte());
                    var line = text.Split(' ', 3);
                    var a = _answer(line[0], line[1], text + body);
                    int from = 0, code = a.Code;
                    if (code == 200 && Regex.Match(text, @"Range: bytes=(\d+)-", RegexOptions.IgnoreCase) is { Success: true } range) { from = Math.Min(int.Parse(range.Groups[1].Value), a.Body.Length); code = 206; }
                    stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 {code} X\r\nContent-Type: {a.Type}\r\nAccept-Ranges: bytes\r\nConnection: close\r\nContent-Length: {a.Body.Length - from}\r\n{a.Extra}"
                        + (code == 206 ? $"Content-Range: bytes {from}-{a.Body.Length - 1}/{a.Body.Length}\r\n" : "") + "\r\n"));
                    if (line[0] != "HEAD") stream.Write(a.Body, from, a.Body.Length - from);
                }
                catch (IOException) { }
        }
        public void Dispose() => _listener.Stop();
    }

    private static void TestServers(MainWindow window, string film)
    {
        var vm = window.Vm;
        var bytes = File.ReadAllBytes(film);
        StandIn.Answer Film() => new(200, "video/mp4", bytes);
        var srt = Encoding.UTF8.GetBytes("1\n00:00:00,500 --> 00:00:09,000\nسلام از سرور\n");
        using var elsewhere = new StandIn((_, _, _) => Film());
        const string user = "ali", password = "p:ß,1";
        var basic = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + password));
        string Entry(string href) => $"<d:response><d:href>{href}</d:href><d:propstat><d:prop><d:resourcetype/><d:getcontentlength>{bytes.Length}</d:getcontentlength></d:prop></d:propstat></d:response>";
        using var dav = new StandIn((method, path, head) =>
        {
            if (!head.Contains("Authorization: " + basic, StringComparison.Ordinal)) return new(401, "text/plain", [], "WWW-Authenticate: Basic realm=\"x\"\r\n");
            if (method == "PROPFIND") return new(207, "application/xml", Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><d:multistatus xmlns:d=\"DAV:\">"
                + string.Concat(new[] { "film #1 50% off.mp4", "film #1 50% off.fa.srt", "شب آرام.mp4", "moved.mp4" }.Select(n => Entry(elsewhere.Base + "/dav/" + Uri.EscapeDataString(n)))) + "</d:multistatus>"));
            var name = Uri.UnescapeDataString(path);
            return name switch
            {
                "/dav/moved.mp4" => new(302, "text/plain", [], $"Location: {elsewhere.Base}/signed.mp4\r\n"),
                "/dav/film #1 50% off.fa.srt" => new(200, "text/plain", srt),
                "/dav/film #1 50% off.mp4" or "/dav/شب آرام.mp4" => Film(),
                _ => new(404, "text/plain", []),
            };
        });
        List<ServerBrowseItem> Browse(Func<Task<List<ServerBrowseItem>>> list) { var t = Task.Run(list); Pump(t); return t.Result; }
        void Plays(PlaylistItem item, string message) { vm.Playlist.ReplaceWith([item]); vm.PlayItem(item); Until(() => vm.HasMedia && !vm.IsResolving && vm.Current == item && vm.Duration > 0 && vm.Position > 0.2, message); }

        var account = MediaServerService.SaveAccount(new MediaServerAccount { Kind = "webdav", Name = "NAS", BaseUrl = dav.Base + "/dav", Username = user, Password = password });
        var files = Browse(() => MediaServerService.BrowseWebDavAsync(account, null, default));
        Check(files.Count == 3 && files.All(f => f.PathOrUrl.StartsWith(dav.Base, StringComparison.Ordinal)), "A WebDAV folder lists its films on the server that was asked");
        var numbered = files.Single(f => f.Name.StartsWith("film #1", StringComparison.Ordinal));
        Plays(MediaServerService.ToPlaylistItem(account, numbered), "A server film with #, % and spaces in its name plays");
        Until(() => vm.SubtitleTracks.Count > 0, "The subtitle beside it on the server is loaded");
        Plays(MediaServerService.ToPlaylistItem(account, files.Single(f => f.Name == "شب آرام")), "A server film with a Persian name plays");
        Plays(PlaylistItem.FromUrl(numbered.PathOrUrl), "The film opens again from its bare address, as the history keeps it");
        Plays(MediaServerService.ToPlaylistItem(account, files.Single(f => f.Name == "moved")), "A film the server hands over to another address plays");
        Check(elsewhere.Got("GET /signed.mp4") && !elsewhere.Got("Authorization") && !elsewhere.Got(basic), "The password never goes to another server");
        vm.Stop(); Wait(200);

        int logins = 0; string token = "t0"; bool refuse = false;
        using var jelly = new StandIn((method, path, head) =>
        {
            StandIn.Answer Json(string s) => new(200, "application/json", Encoding.UTF8.GetBytes(s));
            if (path.Contains("AuthenticateByName", StringComparison.OrdinalIgnoreCase)) { token = "t" + ++logins; return Json("{\"AccessToken\":\"" + token + "\",\"User\":{\"Id\":\"u1\"}}"); }
            if (refuse || !head.Contains("X-Emby-Token: " + token + "\r", StringComparison.OrdinalIgnoreCase)) return new(401, "text/plain", []);
            if (path.StartsWith("/Videos/", StringComparison.Ordinal)) return Film();
            return Json("""{"Items":[{"Id":"e2","Name":"The Lamp","Type":"Episode","SeriesName":"Harbor","ParentIndexNumber":1,"IndexNumber":2,"RunTimeTicks":360000000}]}""");
        });
        var living = MediaServerService.SaveAccount(new MediaServerAccount { Kind = "jellyfin", Name = "Living room", BaseUrl = jelly.Base, Username = user, Password = "pw", AccessToken = "old", UserId = "u1" });
        var episode = Browse(() => MediaServerService.BrowseJellyfinAsync(living, "v1", null, default)).Single();
        Check(logins == 1, "A Jellyfin login that ran out is renewed once");
        Plays(MediaServerService.ToPlaylistItem(living, episode), "A Jellyfin episode plays");
        vm.Stop(); Wait(200); token = "changed";
        Plays(PlaylistItem.FromUrl(episode.PathOrUrl), "The episode opens again after the login ran out");
        refuse = true; int before = logins; bool told = false;
        try { Browse(() => MediaServerService.BrowseJellyfinAsync(living, "v1", null, default)); } catch (Exception ex) { told = MediaServerService.Explain(ex).Length > 10; }
        Check(told && logins - before <= 1, "A server that keeps refusing the user is not asked over and over");

        var servers = window.OpenServers(); Wait(700); Shot(servers, "tools-servers");
        Check(ReferenceEquals(window.OpenServers(), servers), "The servers' window opens only once");
        servers.Close();
        foreach (var a in MediaServerService.Accounts()) MediaServerService.RemoveAccount(a.Id);
        var log = Path.Combine(AppPaths.DataDir, "logs");
        Check(!Directory.Exists(log) || Directory.GetFiles(log).All(f => { using var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); var t = r.ReadToEnd(); return !t.Contains(password, StringComparison.Ordinal) && !t.Contains(basic[6..], StringComparison.Ordinal); }),
            "No server password is written to the log");
    }

    // ----------------------------------------------------------- live recording

    /// <summary>A TV channel: its stream comes at the pace of the film and can be cut off.</summary>
    private sealed class LiveFeed : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0); private readonly byte[] _data;
        private int _connections, _cut;
        public int Connections => _connections;
        /// <summary>Seconds sent before they are due, as servers do.</summary>
        public double Ahead { get; init; } = 4;
        public string Url { get; }
        private readonly double _seconds;
        public LiveFeed(string file, double seconds = 40) { _seconds = seconds; _data = File.ReadAllBytes(file); _listener.Start(); Url = "http://127.0.0.1:" + ((IPEndPoint)_listener.LocalEndpoint).Port + "/live.ts"; _ = Loop(); }
        public void Cut() => Interlocked.Increment(ref _cut);
        private async Task Loop() { try { while (true) { var c = await _listener.AcceptTcpClientAsync(); Interlocked.Increment(ref _connections); _ = Task.Run(() => One(c)); } } catch (Exception ex) when (ex is SocketException or ObjectDisposedException) { } }
        private void One(TcpClient client)
        {
            using (client)
                try
                {
                    var s = client.GetStream(); _ = s.Read(new byte[4096]); int mine = _cut;
                    s.Write(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n"));
                    var clock = System.Diagnostics.Stopwatch.StartNew(); int at = 0;
                    while (mine == _cut && at < _data.Length - 188)
                    {
                        int to = (int)Math.Min(_data.Length, (clock.Elapsed.TotalSeconds + Ahead) * _data.Length / _seconds); to -= to % 188;
                        if (to > at) { s.Write(_data, at, to - at); at = to; }
                        Thread.Sleep(40);
                    }
                }
                catch (IOException) { }
        }
        public void Dispose() { Cut(); _listener.Stop(); }
    }

    private static void TestRecording(MainWindow window, string stream)
    {
        if (!File.Exists(stream)) throw new FileNotFoundException(@"live.ts is missing: run tests\make-test-media.ps1.", stream);
        var vm = window.Vm; var said = new List<string>();
        void Heard(string _, string text) => said.Add(text);
        double Length(string file) { using var job = new NavaPlayer.Dubbing.MpvJob(); return job.Probe(file, default)?.Duration ?? 0; }
        using var feed = new LiveFeed(stream); using var second = new LiveFeed(stream);
        PlaylistItem Channel(string url, string name, int n) { var i = PlaylistItem.FromUrl(url, name); i.Channel = new IptvChannel { Url = url, Name = name, Number = n }; return i; }
        var channel = Channel(feed.Url, "Test: channel/1", 1);
        vm.Osd += Heard;
        try
        {
            vm.Playlist.ReplaceWith([channel]); vm.PlayItem(channel);
            Until(() => vm.HasMedia && vm.CanRecordLive && vm.Position > 0.5, "A channel that can be recorded plays");
            int connections = feed.Connections;
            vm.ToggleLiveRecording(); Wait(4000);
            Check(vm.IsRecording && vm.RecordingParts.Count == 1 && new FileInfo(vm.RecordingParts[0]).Length > 200_000, "The channel is being recorded: " + vm.RecordingStatusText);
            Check(feed.Connections == connections, "Recording needs no second connection");
            Shot(window, "tools-recording");
            feed.Cut();
            Until(() => vm.IsRecording && vm.RecordingParts.Count == 2 && new FileInfo(vm.RecordingParts[1]) is { Exists: true, Length: > 100_000 }, "After a dropped connection the recording goes on in a second part", 45000);
            var parts = vm.RecordingParts.ToArray();
            vm.ToggleLiveRecording(); Wait(500);
            Check(!vm.IsRecording && parts.All(p => Length(p) > 1), "Both parts can be played: " + string.Join(", ", parts.Select(p => $"{Length(p):0.0} s")));

            said.Clear();
            PlayerViewModel.TestFreeSpace = _ => 300_000_000;
            vm.ToggleLiveRecording();
            Check(!vm.IsRecording && said.Count == 1, "Recording does not start on a drive that is almost full: " + said.LastOrDefault());
            PlayerViewModel.TestFreeSpace = _ => 1_500_000_000;
            vm.ToggleLiveRecording(); Wait(2500);
            Check(vm.IsRecording && said.Any(t => t.Contains(L.T("رو به پایان", "running out"), StringComparison.Ordinal)), "Little space left is said while recording: " + said.LastOrDefault());
            PlayerViewModel.TestFreeSpace = _ => 400_000_000;
            Until(() => !vm.IsRecording, "The recording ends by itself before the drive is full", 5000);
            Check(vm.LastRecordingPath is { } kept && Length(kept) > 0.5 && said[^1].Contains(L.T("ذخیره شد", "saved"), StringComparison.Ordinal), "What was recorded until then is saved: " + said[^1]);
            PlayerViewModel.TestFreeSpace = null;

            vm.ToggleLiveRecording(); Wait(1500);
            vm.PlayItem(Channel(second.Url, "Another channel", 2)); Wait(300);
            Check(!vm.IsRecording, "Another channel is not written into the recording of the first");
        }
        finally { vm.Osd -= Heard; PlayerViewModel.TestFreeSpace = null; if (vm.IsRecording) vm.StopLiveRecording(false); }
    }
}
