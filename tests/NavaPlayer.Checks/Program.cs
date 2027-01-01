using System.Buffers.Binary;
using System.Collections.Specialized;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NavaPlayer;
using NavaPlayer.Library;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;
using NavaPlayer.Views;
using Tr = NavaPlayer.Translation;

internal static partial class Program
{
    private static int _passed;
    private static readonly List<string> UiErrors = new();
    private static string _root = "";
    private static void Check(bool condition, string message) { if (!condition) throw new Exception(message); Console.WriteLine("PASS " + message); _passed++; }
    private static void ExpectError(Action action, string message) { try { action(); } catch (ArgumentException) { Check(true, message); return; } throw new Exception(message); }
    private static void Pump(Task task, int timeout = 20000)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && watch.ElapsedMilliseconds < timeout)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(10), DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
            timer.Start(); Dispatcher.PushFrame(frame); timer.Stop();
        }
        if (!task.IsCompleted) throw new TimeoutException("Timed out while pumping UI");
        task.GetAwaiter().GetResult();
    }
    private static void Wait(int ms) => Pump(Task.Delay(ms));
    /// <summary>NAVA_TEST_NO_GPU=1: a machine without a graphics card (CI runners) renders every frame on the CPU.</summary>
    private static readonly bool NoGpu = Environment.GetEnvironmentVariable("NAVA_TEST_NO_GPU") is "1";
    private static void Until(Func<bool> condition, string message, int timeout = 20000)
    {
        if (NoGpu) timeout *= 3;   // software rendering: playback can run slower than real time
        var sw = System.Diagnostics.Stopwatch.StartNew(); while (!condition() && sw.ElapsedMilliseconds < timeout) Wait(50);
        Check(condition(), message);
    }
    [STAThread]
    public static int Main(string[] args)
    {
        _root = Path.GetFullPath(args.FirstOrDefault() ?? Path.Combine(Path.GetTempPath(), "NavaChecks-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(_root);
        Environment.SetEnvironmentVariable("NAVA_TEST", "1");
        Environment.SetEnvironmentVariable("NAVA_TEST_DATA_DIR", Path.Combine(_root, "data"));
        Environment.SetEnvironmentVariable("NAVA_TEST_COMMAND_FILE", Path.Combine(_root, "commands.txt"));
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/NavaPlayer;component/Themes/Controls.xaml", UriKind.Relative) });
            app.Resources["BoolToVis"] = new BooleanToVisibilityConverter();
            app.Resources["InvBoolToVis"] = new InverseBoolToVisibilityConverter();
            app.Resources["NullToVis"] = new NullToVisibilityConverter();
            app.Resources["Not"] = new InverseBoolConverter();
            app.Resources["ProgressWidth"] = new ProgressWidthConverter();
            app.Resources["Eq"] = new StringEqualsConverter();
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            app.DispatcherUnhandledException += (_, e) => { UiErrors.Add(e.Exception.ToString()); e.Handled = true; };
            NavaPlayer.Controls.AccessibleNames.Register();
            TestPrivacy();
            TestStorageRecovery();
            SettingsService.Load();
            // the interface language of the run: Persian unless NAVA_LANG=en (the app itself reads it in App.ApplyLanguage)
            L.Init(Environment.GetEnvironmentVariable("NAVA_LANG") is "en" ? "en" : "fa");
            var settings = SettingsService.Current; settings.TranslateEnabled = false; settings.OnlineSubtitles = false; settings.MediaRecognition = false; settings.AutoUpdateYtDlp = false;
            ThemeService.Apply(settings.Skin, false);
            HistoryService.Load(); MediaProgressStore.Load();
            TestPlaybackGuard(); TestRenderBudget(); TestLightening(); TestNetActivation(); TestSearchIndex(); TestCatalogUpdates(); TestLiveUpscaler(); TestRestoreChain(); TestTranslationEngines(); TestFrameAnalysis(); TestSubtitles(); TestSubtitleLanguages(); TestRange(); TestTags(); TestCache(); TestCatalog();
            LibraryService.Initialize();
            if (Environment.GetEnvironmentVariable("NAVA_LAYOUT_ONLY") == "1") TestLayoutMatrix();
            else if (Environment.GetEnvironmentVariable("NAVA_EDGE_ONLY") == "1")
            {
                var edge = new MainWindow(); edge.Show(); edge.ShowPage("player");
                TestFileInputs(edge.Vm, Path.Combine(Environment.GetEnvironmentVariable("NAVA_TEST_MEDIA_DIR")!, "h264_aac.mp4"));
                edge.Close(); Wait(300);
            }
            else if (Environment.GetEnvironmentVariable("NAVA_TOOLS_ONLY") is { Length: > 0 } tools) { if (tools == "none") TestWindows(); else TestMediaTools(tools); } // in parts, which can run side by side
            else { TestWindows(); TestMediaTools("all"); }
            MediaCatalog.Shutdown();
            Check(UiErrors.Count == 0, "No unhandled UI exceptions: " + string.Join(" | ", UiErrors));
            Console.WriteLine($"RESULT {_passed} checks passed; artifacts: {_root}");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine("FAIL " + ex); File.WriteAllText(Path.Combine(_root, "failure.txt"), ex.ToString() + "\n" + string.Join("\n", UiErrors)); return 1; }
    }
    private static void TestFrameAnalysis()
    {
        const int w = 352, h = 288;
        var rng = new Random(7);
        double Gauss() => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        double Scene(int x, int y, double t = 0) => 128 + 50 * Math.Sin((x + t) / 23.0) * Math.Cos(y / 31.0) + 30 * Math.Sin((x - y) / 57.0);
        FrameAnalysis.Frame Make(Func<int, int, double> f)
        {
            var l = new byte[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) l[y * w + x] = (byte)Math.Clamp(Math.Round(f(x, y)), 0, 255);
            return new FrameAnalysis.Frame { Width = w, Height = h, Luma = l };
        }
        var clean = Make((x, y) => Scene(x, y));
        var noisy = Make((x, y) => Scene(x, y) + 4 * Gauss());
        double nc = FrameAnalysis.Noise(clean), nn = FrameAnalysis.Noise(noisy);
        Check(nc < 0.8, $"Clean frames measure as noiseless ({nc:0.00})");
        Check(nn is > 2.8 and < 4.2, $"Frame noise is measured in video code values ({nn:0.00} for σ 4 full-range)");
        var blocky = Make((x, y) => { int bx = x / 8 * 8, by = y / 8 * 8; return Scene(bx + 4, by + 4) + (x - bx - 3.5) * 0.6; });
        var (bgx, bgy) = FrameAnalysis.Gradients(blocky);
        var (cgx, cgy) = FrameAnalysis.Gradients(noisy);
        var found = FrameAnalysis.DetectBlocking(bgx, bgy, 1, 1, true);
        var none = FrameAnalysis.DetectBlocking(cgx, cgy, 1, 1, true);
        Check(found.Found && Math.Abs(found.Period - 8) < 0.01 && found.Strength > 0.5, $"The 8-pixel coding grid is found ({found.Score:0.00})");
        Check(!none.Found, $"No grid is found in grain alone ({none.Score:0.00})");
        var big = Make((x, y) => { int bx = x / 12 * 12, by = y / 12 * 12; return Scene(bx + 6, by + 6); });
        var (ggx, ggy) = FrameAnalysis.Gradients(big);
        var rescaled = FrameAnalysis.DetectBlocking(ggx, ggy, 1, 1, true);
        Check(Math.Abs(rescaled.Period - 12) < 0.01, $"A grid enlarged 1.5x before recompression is found at its size ({rescaled.Period:0.##})");
        var combed = Make((x, y) => Scene(x, y, (y & 1) * 14) + 2 * Gauss());
        Check(FrameAnalysis.IsCombed(FrameAnalysis.Comb(combed)) && !FrameAnalysis.IsCombed(FrameAnalysis.Comb(noisy)), "Combing of unflagged interlacing is told from a whole frame");
        FrameAnalysis.Frame Enlarge(FrameAnalysis.Frame f, double k)
        {
            int W = (int)Math.Round(f.Width * k), H = (int)Math.Round(f.Height * k);
            var l = new byte[W * H];
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                {
                    double sx = Math.Clamp((x + 0.5) / k - 0.5, 0, f.Width - 1.001), sy = Math.Clamp((y + 0.5) / k - 0.5, 0, f.Height - 1.001);
                    int x0 = (int)sx, y0 = (int)sy; double fx = sx - x0, fy = sy - y0;
                    double v = (f.Luma[y0 * f.Width + x0] * (1 - fx) + f.Luma[y0 * f.Width + x0 + 1] * fx) * (1 - fy)
                             + (f.Luma[(y0 + 1) * f.Width + x0] * (1 - fx) + f.Luma[(y0 + 1) * f.Width + x0 + 1] * fx) * fy;
                    l[y * W + x] = (byte)Math.Round(v);
                }
            return new FrameAnalysis.Frame { Width = W, Height = H, Luma = l, ScaleX = k, ScaleY = k };
        }
        var back = FrameAnalysis.Shrink(Enlarge(blocky, 3.5), w, h, 1, 1);
        var (vgx, vgy) = FrameAnalysis.Gradients(back);
        var vsrGrid = FrameAnalysis.DetectBlocking(vgx, vgy, 1, 1, true);
        var backComb = FrameAnalysis.Shrink(Enlarge(combed, 3.5), w, h, 1, 1);
        var backClean = FrameAnalysis.Shrink(Enlarge(noisy, 3.5), w, h, 1, 1);
        Check(vsrGrid.Found && Math.Abs(vsrGrid.Period - 8) < 0.01 && FrameAnalysis.IsCombed(FrameAnalysis.Comb(backComb)) && !FrameAnalysis.IsCombed(FrameAnalysis.Comb(backClean)),
            $"A frame enlarged 3.5x by VSR, shrunk back, still shows its grid and combing ({vsrGrid.Score:0.00})");
        var torn = Make((x, y) => y >= h - 8 ? Scene((x * 3 + y * 37) % w, y) + 40 * Gauss() : Scene(x, y) + Gauss());
        int rows = FrameAnalysis.HeadSwitchRows(torn);
        Check(rows is >= 7 and <= 10 && FrameAnalysis.HeadSwitchRows(noisy) == 0, $"The VHS head-switching band is found at the bottom ({rows} rows)");
        var stats = new FrameAnalysis.ToneStats();
        for (int i = 0; i < 20000; i++) { stats.Histogram[40 + i % 170]++; stats.Count++; }
        stats.NeutralR = 120 * 5000.0; stats.NeutralG = 110 * 5000.0; stats.NeutralB = 100 * 5000.0; stats.Neutral = 5000;
        var tone = FrameAnalysis.TargetTone(stats);
        Check(tone.Low is > 0.05 and <= 0.12 && tone.High - tone.Low >= 0.8 - 1e-9 && tone.R < 1 && tone.B > 1, $"Faded blacks and a warm cast are corrected, within limits ({tone})");
        var right = new FrameAnalysis.ToneStats();
        for (int i = 0; i < 20000; i++) { right.Histogram[i % 256]++; right.Count++; }
        var keep = FrameAnalysis.TargetTone(right);
        Check(keep.Low == 0 && keep.High == 1 && keep.R == 1 && keep.B == 1, "A picture with full range is left alone");
        TestFilmTone();
    }
    /// <summary>Restore's tone pass: measured over the film, not the scene; nothing for a good picture; a slow glide.</summary>
    private static void TestFilmTone()
    {
        const int w = 320, h = 180;
        // a scene as bgr0 pixels: pixel (x, y) → (r, g, b); the optional bars are pure black rows top and bottom
        static FrameAnalysis.ToneStats Scene(Func<int, int, (double R, double G, double B)> f, int bars = 0)
        {
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var (r, g, b) = y < bars || y >= h - bars ? (0, 0, 0) : f(x, y);
                    int i = (y * w + x) * 4;
                    px[i] = (byte)Math.Clamp(Math.Round(b), 0, 255); px[i + 1] = (byte)Math.Clamp(Math.Round(g), 0, 255); px[i + 2] = (byte)Math.Clamp(Math.Round(r), 0, 255);
                }
            var pin = System.Runtime.InteropServices.GCHandle.Alloc(px, System.Runtime.InteropServices.GCHandleType.Pinned);
            try { return FrameAnalysis.FromBgr0(w, h, w * 4, pin.AddrOfPinnedObject(), 1, 1, true).Tone!; }
            finally { pin.Free(); }
        }
        // a vivid, well-exposed picture: deep blacks, bright whites, strong colour
        (double, double, double) Vivid(int x, int y) { double t = x / (double)(w - 1), v = 255 * (0.5 + 0.5 * Math.Sin(y / 9.0)); return (v * t, v * (1 - t), v * (0.5 + 0.5 * Math.Cos(x / 13.0))); }
        // the same faded: blacks lifted to ~40, whites down to ~210, colour washed out
        (double, double, double) Faded(int x, int y)
        {
            var (r, g, b) = Vivid(x, y);
            double l = 0.2126 * r + 0.7152 * g + 0.0722 * b;
            double F(double c) => 40 + (l + 0.45 * (c - l)) * 170 / 255;
            return (F(r), F(g), F(b));
        }
        // a dark night scene and a bright day scene of that faded film, and a warm candle-lit one
        (double, double, double) FadedNight(int x, int y) { var (r, g, b) = Faded(x, y); return (40 + (r - 40) * 0.35, 40 + (g - 40) * 0.35, 40 + (b - 40) * 0.35); }
        (double, double, double) FadedWarm(int x, int y) { var (r, g, b) = Faded(x, y); return (r * 1.08, g, b * 0.9); }

        var good = new FrameAnalysis.ToneStats();
        for (int i = 0; i < 6; i++) good.Add(Scene(Vivid));
        var goodTone = FrameAnalysis.TargetTone(good);
        Check(goodTone.Low == 0 && goodTone.High == 1 && goodTone.Curve == 0 && goodTone.Vibrance == 0 && goodTone.R == 1 && goodTone.B == 1,
            $"A vivid, well-exposed video forced into restore keeps its colour and brightness ({goodTone})");

        var scenes = new Func<int, int, (double, double, double)>[] { Faded, FadedNight, Faded, FadedWarm, FadedNight, Faded, FadedWarm, Faded };
        var pool = new FrameAnalysis.ToneStats();
        var pooled = new List<FrameAnalysis.Tone>();
        var single = new List<FrameAnalysis.Tone>();
        foreach (var s in scenes)
        {
            var st = Scene(s);
            single.Add(FrameAnalysis.TargetTone(st));
            pool.Add(st);
            pooled.Add(FrameAnalysis.TargetTone(pool));
        }
        double swingSingle = single.Zip(single.Skip(1), (a, b) => a.Distance(b)).Max();
        double swingPooled = pooled.Skip(4).Zip(pooled.Skip(5), (a, b) => a.Distance(b)).Max();
        var film = pooled[^1];
        Check(swingSingle > 0.05 && swingPooled < 0.02,
            $"Measured over the film, a dark or warm scene barely moves the tone (largest step {swingPooled:0.000}; scene by scene it was {swingSingle:0.000})");
        Check(film.Low > 0.06 && film.High < 0.95 && film.Vibrance > 0.1,
            $"A faded film gets its blacks, whites and colour back ({film})");

        var boxed = Scene(Faded, bars: 22);
        var open = Scene(Faded);
        Check(Math.Abs(FrameAnalysis.TargetTone(boxed).Low - FrameAnalysis.TargetTone(open).Low) < 0.01,
            "Letterbox bars are not taken for the film's blacks");

        var at = FrameAnalysis.Tone.Neutral;
        double largest = 0;
        int steps = 0;
        while (at != film && steps < 1000) { var next = at.StepToward(film, 0.06, 0.0008); largest = Math.Max(largest, next.Distance(at)); at = next; steps++; }
        Check(at == film && steps is > 30 and < 150 && largest < 0.02,
            $"The tone glides there in small steps ({steps} steps of 0.1 s, largest {largest:0.0000})");
    }
    private static void TestLiveUpscaler()
    {
        static LiveUpscaler.Network Net(string level = "high", bool full = true, bool hdr = false, bool cartoon = false, bool vsr = false,
            double sw = 640, double sh = 360, double ow = 1920, double oh = 1080, bool on = true) =>
            LiveUpscaler.Choose(on, true, level, full, hdr, cartoon, vsr, sw, sh, ow, oh).Net;
        Check(Net() == LiveUpscaler.Network.Full && Net("eco") == LiveUpscaler.Network.Light, "Live upscaling picks FSRCNNX at high and RAVU at the light level");
        Check(Net(on: false) == LiveUpscaler.Network.None && Net("min") == LiveUpscaler.Network.None && Net(full: false) == LiveUpscaler.Network.None,
            "Live upscaling stays off when switched off or while the render budget is lightened");
        Check(Net(hdr: true) == LiveUpscaler.Network.None && Net(cartoon: true) == LiveUpscaler.Network.None && Net(vsr: true) == LiveUpscaler.Network.None,
            "HDR, the cartoon networks and VSR keep their own paths");
        Check(Net(sw: 1920, sh: 1080) == LiveUpscaler.Network.None && Net(sw: 1280, sh: 720, ow: 1600, oh: 900) == LiveUpscaler.Network.None
            && Net(sw: 1280, sh: 720, ow: 1920, oh: 1080) == LiveUpscaler.Network.Full,
            "Live upscaling runs only where its shader enlarges (1.3x and more)");
        Check(Net("eco", sw: 1280, sh: 720, ow: 1700, oh: 956) == LiveUpscaler.Network.None, "The light network needs the 1.41x it enlarges by itself");
        Check(Net(sw: 640, sh: 480, ow: 1920, oh: 1080) == LiveUpscaler.Network.Full, "A 4:3 picture in a wide window is measured by the side that fills it");
    }

    private static void TestRestoreChain()
    {
        // a picture of height h (decoded height d, default h) filling an ow×oh output
        static RestoreChain.Plan P(double h, bool vsr = true, bool net = true, double ow = 1920, double oh = 1080, double d = 0)
        {
            double w = h * 16 / 9;
            return RestoreChain.Choose(Math.Min(ow / w, oh / h), h, d > 0 ? d : h, vsr, net);
        }
        static bool Is(RestoreChain.Plan p, RestoreChain.Kind k, double vsr) => p.Kind == k && Math.Abs(p.Vsr - vsr) < 1e-9;
        var K = (Shader: RestoreChain.Kind.Shader, Vsr: RestoreChain.Kind.Vsr, VsrNet: RestoreChain.Kind.VsrNet, Net: RestoreChain.Kind.Net);
        Check(Is(P(540), K.Vsr, 2) && Is(P(720), K.Vsr, 1.5) && Is(P(576), K.Vsr, 2),
            "Restore chain 1: VSR to the screen, then denoise and the tuned restore (540p-720p on an RTX card)");
        Check(Is(P(360), K.VsrNet, 1.5) && Is(P(360, ow: 3840, oh: 2160), K.VsrNet, 2) && Is(P(480, ow: 3840, oh: 2160), K.VsrNet, 1.5),
            "Restore chain 2: weak sources get VSR half way and the network doubles the rest (its input kept near 720p)");
        Check(Is(P(480), K.Vsr, 2.25) && Is(P(720, ow: 3840, oh: 2160), K.Vsr, 3),
            "Restore chain 2 only where VSR still has 1.2x left to do; larger pictures stay on chain 1");
        Check(Is(P(240), K.Net, 0) && Is(P(360, vsr: false), K.Net, 0) && Is(P(720, vsr: false), K.Net, 0),
            "Restore chain 3: the network alone below 360p (VSR is worse than plain scaling there) and without NVIDIA VSR");
        Check(Is(P(360, net: false), K.Vsr, 3) && Is(P(240, net: false), K.Vsr, 4) && Is(P(360, vsr: false, net: false), K.Shader, 0),
            "Until the network is ready: VSR with the tuned restore, or the restore shader alone");
        Check(Is(P(1080), K.Shader, 0) && Is(P(720, ow: 1600, oh: 900), K.Vsr, 1.25) && Is(P(720, vsr: false, ow: 1600, oh: 900), K.Shader, 0),
            "A picture that (nearly) fills the screen keeps the restore shader at its own size; the network needs 1.3x");
        Check(Is(P(1080, vsr: false, ow: 3840, oh: 2160), K.Shader, 0) && Is(P(1080, ow: 3840, oh: 2160), K.Vsr, 2),
            "The network alone is not run on pictures larger than about 720p (cost)");
        Check(Is(P(300, d: 360), K.VsrNet, 1.75) && Is(P(300, d: 300), K.Net, 0),
            "A cut black frame: the picture's size decides the chain, the decoded size what VSR can take");
        var t1 = RestoreChain.Tuning(new(K.Vsr, 3))!.Value;
        var t2 = RestoreChain.Tuning(new(K.Net, 0))!.Value;
        Check(Math.Abs(t1.Step - 1.8) < 1e-9 && t1.Sharp == 1.2 && t1.Cas == 0.5 && t2.Step == 1.2 && t2.Denoise == 0.45 && RestoreChain.Tuning(new(K.Shader, 0)) == null,
            "The restore shader's settings follow the chain (as measured)");
        Check(RestoreChain.VsrDenoiseSigma(0, true) == 3 && RestoreChain.VsrDenoiseSigma(8, true) == 6 && RestoreChain.VsrDenoiseSigma(8, false) == 8 && RestoreChain.VsrDenoiseSigma(4.5, true) == 4.5,
            "Chain 1 denoises at least as tuned (sigma 3), more for noisier films");
        Check(LiveUpscaler.Choose(true, true, "high", true, false, false, false, 640, 360, 1920, 1080, restoreNet: true) == (LiveUpscaler.Network.None, LiveUpscaler.Reason.Restore),
            "Live upscaling steps aside while restore runs its own network");
    }

    private static void TestTranslationEngines()
    {
        // the stand-in must be named before the translation classes first read their addresses
        using var server = new GeminiStandIn();
        Environment.SetEnvironmentVariable("NAVA_GEMINI_BASE", server.Base + "models/");
        foreach (var v in new[] { "NAVA_GEMMA_BASE", "NAVA_GROQ_BASE", "NAVA_CEREBRAS_BASE" }) Environment.SetEnvironmentVariable(v, server.Base);

        string Ids(string mode) => string.Join(",", Tr.TextEngine.ChainFor(mode).Select(e => e.Id));
        Check(Ids("main") == "helium,gemini,gemma,groq,cerebras" && Ids("") == Ids("main") && Ids("assist") == "gemini,gemma,groq,helium,cerebras" && Ids("off") == "gemini,gemma,groq,cerebras",
            "Helium leads the engine chain with Flash behind it; its place follows the setting, and Cerebras (no longer free) comes last");
        Check(Tr.ModelCatalog.PickHelium(new[] { "gemini-3.8-flash", "gemini-4-hydrogen", "gemini-helium", "gemini-4-neon", "gemini-4-carbon" }) == "gemini-helium"
            && Tr.ModelCatalog.PickHelium(new[] { "gemini-helium", "gemini-5-helium", "gemini-5.1-helium-preview-03-2027" }) == "gemini-5-helium"
            && Tr.ModelCatalog.PickHelium(new[] { "gemini-helium", "gemini-helium-2", "gemini-helium-12-2026" }) == "gemini-helium-2"
            && Tr.ModelCatalog.PickHelium(new[] { "gemini-4-hydrogen", "gemini-4.1-hydrogen", "gemini-4-neon" }) == "gemini-4.1-hydrogen"
            && Tr.ModelCatalog.PickHelium(new[] { "gemini-3.8-flash", "gemini-4-neon", "gemini-4-carbon" }) == null,
            "The newest stable Helium is taken from Google's list, Hydrogen where it is missing; never a preview or a paid model");
        var groq = ((Tr.OpenAiEngine)Tr.TextEngine.Groq).Preferred;
        var listed = new[] { "canopylabs/orpheus-arabic-saudi", "canopylabs/orpheus-v1-english", "meta-llama/llama-prompt-guard-2-22m", "openai/gpt-oss-120b",
            "openai/gpt-oss-20b", "openai/gpt-oss-safeguard-20b", "qwen/qwen3.8-27b", "whisper-large-v3", "whisper-large-v3-turbo" };
        Check(Tr.OpenAiEngine.ChooseModel(listed, groq) == ("openai/gpt-oss-120b", true)
            && Tr.OpenAiEngine.ChooseModel(listed.Where(i => !i.EndsWith("gpt-oss-120b")).ToList(), groq) == ("qwen/qwen3.8-27b", true),
            "Groq's current free models are recognised (gpt-oss-120b, then Qwen 3.8)");
        Check(Tr.OpenAiEngine.ChooseModel(new[] { "canopylabs/orpheus-v1-english", "whisper-large-v3", "meta-llama/llama-prompt-guard-2-86m" }, groq).Model == null,
            "Speech, voice and safety-filter models are never used to translate");

        static string Reply(string json) => new System.Text.Json.Nodes.JsonObject
        {
            ["candidates"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject
            {
                ["content"] = new System.Text.Json.Nodes.JsonObject { ["parts"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["text"] = json }) },
                ["finishReason"] = "STOP",
            }),
        }.ToJsonString();
        const string dailyQuota = "{\"error\":{\"code\":429,\"message\":\"quota\",\"status\":\"RESOURCE_EXHAUSTED\",\"details\":[{\"@type\":\"type.googleapis.com/google.rpc.QuotaFailure\",\"violations\":[{\"quotaId\":\"GenerateRequestsPerDayPerProjectPerModel-FreeTier\"}]}]}}";
        bool heliumOut = true, heliumMissing = false;
        server.Answer = (path, body) =>
        {
            bool hydrogen = path.EndsWith("/gemini-4-hydrogen:generateContent") && heliumMissing;
            bool helium = path.EndsWith("/gemini-helium:generateContent") && !heliumMissing, flash = path.EndsWith("/" + Tr.ModelCatalog.BuiltInGemini + ":generateContent");
            if (!helium && !hydrogen && !flash) return (404, "{}");
            if (helium && heliumOut) return (429, dailyQuota);
            var prompt = System.Text.Json.Nodes.JsonNode.Parse(body)!["contents"]![0]!["parts"]!.AsArray().Last()!["text"]!.ToString();
            if (prompt.Contains("Transcript:"))
                return (200, Reply("{\"topic\":\"" + (helium ? "helium topic" : "flash topic") + "\",\"register\":\"casual\",\"glossary\":[],\"address\":\"\"}"));
            var items = new System.Text.Json.Nodes.JsonArray();
            int at = prompt.IndexOf("Lines:\n", StringComparison.Ordinal);
            foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(prompt[(at + 7)..], @"^(\d+)\. (.*)$", System.Text.RegularExpressions.RegexOptions.Multiline))
            {
                if (flash && m.Groups[2].Value.Contains("HARD")) continue; // Flash leaves this one out, every time
                items.Add(new System.Text.Json.Nodes.JsonObject { ["id"] = int.Parse(m.Groups[1].Value), ["text"] = (helium ? "هلیوم " : hydrogen ? "هیدروژن " : "فلش ") + m.Groups[1].Value });
            }
            return (200, Reply(new System.Text.Json.Nodes.JsonObject { ["translations"] = items }.ToJsonString()));
        };

        var s = SettingsService.Current;
        var (oldProxy, oldMode, oldChecked) = (s.ProxyMode, s.HeliumMode, s.GeminiModelsChecked);
        var outOf = new List<string>();
        void NoteOut(string model) => outOf.Add(model);
        s.GeminiApiKey = "stand-in-key"; s.ProxyMode = "none"; s.GeminiModelsChecked = DateTime.UtcNow; s.HeliumModelFound = "";
        void Rested() { foreach (var e in Tr.TextEngine.All) e.BlockedUntil = default; server.Requests.Clear(); }
        T Run<T>(Task<T> task) { Pump(task, 30000); return task.Result; }
        var ctx = new Tr.TranslationContext { Title = "stand-in", SourceLangName = "English" };
        try
        {
            s.HeliumMode = "main"; heliumOut = false; Rested();
            Tr.GeminiTranslator.QuotaExhausted += NoteOut;
            var every = Run(Tr.GeminiTranslator.TranslateAsync(new[] { "Good morning", "This HARD line", "See you" }, ctx, default));
            Check(every.SequenceEqual(new[] { "هلیوم 1", "هلیوم 2", "هلیوم 3" }) && server.Requests.Count == 1 && server.Requests[0].Path.EndsWith("/gemini-helium:generateContent")
                && Tr.GeminiTranslator.LastEngine == "Gemini Helium" && Tr.GeminiTranslator.GeminiName == "Gemini Helium",
                "Helium writes every line in one request, and the status line names it");
            Check(server.Requests[0].Body.Contains("\"thinkingLevel\":\"low\"") && server.Requests[0].Body.Contains("\"maxOutputTokens\":65536") && !server.Requests[0].Body.Contains("temperature"),
                "Helium is asked at a low thinking level, with its full output length and without a temperature");
            var key = Run(Tr.GeminiTranslator.TestKeyAsync(default));
            Check(key == ("هلیوم 1", "Gemini Helium", null), "The key test goes through Helium");

            heliumOut = true; Rested();
            var first = Run(Tr.GeminiTranslator.TranslateAsync(new[] { "Hello" }, ctx, default));
            Check(first[0] == "فلش 1" && !Tr.GeminiTranslator.IsBlocked && !Tr.TextEngine.Helium.Ready && Tr.TextEngine.Gemini.Ready && (Tr.TextEngine.Helium.BlockedUntil - Tr.TextEngine.NextPacificMidnight()).Duration() < TimeSpan.FromSeconds(5)
                && Tr.GeminiTranslator.LastEngine == Tr.ModelCatalog.GeminiLabel,
                "Helium's used-up daily quota rests only Helium, until Google's midnight: Flash carries on and its own quota stays open");
            server.Requests.Clear();
            Run(Tr.GeminiTranslator.TranslateAsync(new[] { "Hello again" }, ctx, default));
            Check(server.Requests.Count == 1 && server.Requests[0].Path.Contains("flash") && outOf.SequenceEqual(new[] { "Gemini Helium" }),
                "The next lines go straight to Flash, and the viewer is told once that Helium's quota is used up");
            key = Run(Tr.GeminiTranslator.TestKeyAsync(default));
            Check(key.Sample == "فلش 1" && key.Engine == Tr.ModelCatalog.GeminiLabel && key.Note!.StartsWith("Gemini Helium: "), "With Helium used up the key test passes through Flash and says why");

            heliumMissing = true; Rested();
            var standIn = Run(Tr.GeminiTranslator.TranslateAsync(new[] { "Hello" }, ctx, default));
            Check(standIn[0] == "هیدروژن 1" && Tr.GeminiTranslator.LastEngine == "Gemini 4 Hydrogen" && server.Requests.Count == 2, "A key that is not offered Helium gets Hydrogen");
            heliumMissing = false;
            Tr.ModelCatalog.KeyChanged(); s.GeminiModelsChecked = DateTime.UtcNow;
            Check(Tr.ModelCatalog.Helium == "gemini-helium", "With another key Helium gets its chance again");

            s.HeliumMode = "assist"; heliumOut = false; Rested();
            var hard = Run(Tr.GeminiTranslator.TranslateAsync(new[] { "Good morning", "This HARD line", "See you" }, ctx, default));
            var paths = server.Requests.Select(r => r.Path.Contains("helium") ? "H" : "F").ToList();
            Check(hard[0] == "فلش 1" && hard[1] == "هلیوم 1" && hard[2] == "فلش 3" && string.Join("", paths) == "FFH",
                "A line Flash leaves out twice is written by Helium (assist), the rest stay Flash's");

            Rested();
            Pump(Tr.GeminiTranslator.BuildGlossaryAsync("We talk about things.", ctx, default), 30000);
            Check(ctx.Topic == "helium topic" && server.Requests.Count == 1, "The video's glossary is built by Helium first (assist)");

            s.HeliumMode = "off"; Rested();
            var off = Run(Tr.GeminiTranslator.TranslateAsync(new[] { "Good morning", "This HARD line" }, ctx, default));
            var glossaryCtx = new Tr.TranslationContext { Title = "stand-in", SourceLangName = "English" };
            Pump(Tr.GeminiTranslator.BuildGlossaryAsync("We talk about things.", glossaryCtx, default), 30000);
            Check(off[0] == "فلش 1" && off[1] == null && glossaryCtx.Topic == "flash topic" && server.Requests.All(r => r.Path.Contains("flash")),
                "With Helium off nothing is sent to it");
        }
        finally
        {
            Tr.GeminiTranslator.QuotaExhausted -= NoteOut;
            s.GeminiApiKey = ""; s.ProxyMode = oldProxy; s.HeliumMode = oldMode; s.GeminiModelsChecked = oldChecked;
            s.GeminiQuotaUntil = default; s.GeminiQuotaKey = null;
            foreach (var e in Tr.TextEngine.All) e.BlockedUntil = default;
        }
    }
    private static void TestRenderBudget()
    {
        var b = new RenderBudget();
        Check(b.Level == RenderBudget.Quality.Minimal, "Playback starts at low render cost");
        b.Sample(18, 60, 0); b.Sample(18, 60, 0);
        Check(!b.Starting && b.Level == RenderBudget.Quality.Minimal, "Immediate overload removes optional startup filters");
        b.Reset();
        for (int i = 0; i < 4; i++) b.Sample(4, 60, 0);
        Check(b.Level == RenderBudget.Quality.Full, "Stable playback enables full quality in stages");
        b.Sample(15, 60, 0);
        Check(b.Level == RenderBudget.Quality.Full, "One slow frame sample is ignored");
        b.Sample(15, 60, 0);
        Check(b.Level == RenderBudget.Quality.Balanced, "GPU headroom guard responds before frames drop");
        b.Sample(4, 60, 0);
        b.Interrupt();
        for (int i = 0; i < 31; i++) b.Sample(15, 24, 0);
        Check(b.Level == RenderBudget.Quality.Balanced, "Recovery requires uninterrupted headroom");
        b.Sample(15, 24, 0);
        Check(b.Level == RenderBudget.Quality.Full, "Quality returns during the same video at the lower frame rate");
        b.Sample(4, 60, 0); b.Sample(4, 60, 0); // the change before settles
        b.Sample(null, 60, 3); b.Sample(null, 60, 3);
        Check(b.Level == RenderBudget.Quality.Balanced, "Output drops guard adapters without GPU timestamps");
    }

    private static void TestLightening()
    {
        // what each pass is counted as
        Check(RenderBudget.Classify("ArtCNN C4F16 DS (Conv2D-3-ReLU)") == RenderBudget.Filter.RestoreNet
              && RenderBudget.Classify("Nava denoise (LUMA)") == RenderBudget.Filter.Denoise
              && RenderBudget.Classify("Nava deblock (LUMA x)") == RenderBudget.Filter.Deblock
              && RenderBudget.Classify("debanding") == RenderBudget.Filter.Deband
              && RenderBudget.Classify("Nava film tone (levels, white balance, contrast, colour)") == RenderBudget.Filter.Tone
              && RenderBudget.Classify("Nava film restore (crispness at screen size)") == RenderBudget.Filter.Restore
              && RenderBudget.Classify("KrigBilateral Downscaling Y") == RenderBudget.Filter.Chroma
              && new[] { "feature map 1", "mapping 1_1", "mapping 4_2", "sub-band residuals 2", "sub-pixel convolution 1", "aggregation", "RAVU-Lite-AR (step1, r3)" }
                  .All(d => RenderBudget.Classify(d) == RenderBudget.Filter.LiveNet)
              && RenderBudget.Classify("gamut map (perceptual), contrast recovery") == RenderBudget.Filter.Base
              && RenderBudget.Classify("Anime4K-v4.0-Restore-CNN-(M)") == RenderBudget.Filter.Cartoon
              && RenderBudget.Classify("Nava detail (contrast-adaptive sharpening)") == RenderBudget.Filter.Detail
              && RenderBudget.Classify("color decoding") == RenderBudget.Filter.Base,
            "Render passes are counted per filter from their mpv names");

        // per-frame totals line up across passes; p99 and per-filter means; only the recent frames
        var passes = new List<(string, IReadOnlyList<long>)>
        {
            ("Nava denoise (LUMA)", Enumerable.Repeat(1_000_000L, 99).Append(1_000_000L).ToList()),
            ("ArtCNN C4F16", Enumerable.Repeat(2_000_000L, 99).Append(30_000_000L).ToList()),
            ("color decoding", Enumerable.Repeat(500_000L, 100).ToList()),
        };
        var sum = RenderBudget.Summarise(passes);
        Check(Math.Abs(sum.P99Ms - 3.5) < 1e-6 && Math.Abs(sum.MeanMs - (3.5 * 99 + 31.5) / 100) < 1e-6
              && Math.Abs(sum.Costs[RenderBudget.Filter.Denoise] - 1.0) < 1e-9 && Math.Abs(sum.Costs[RenderBudget.Filter.RestoreNet] - (2.0 * 99 + 30) / 100) < 1e-9,
            "Render statistics give the mean frame, the slowest 1% and each filter's share");
        var recent = RenderBudget.Summarise(passes, 30);
        var older = RenderBudget.Summarise(passes.Select(p => (p.Item1, (IReadOnlyList<long>)p.Item2.Take(99).ToList())).ToList(), 30);
        Check(Math.Abs(recent.P99Ms - 31.5) < 1e-6 && Math.Abs(older.P99Ms - 3.5) < 1e-6, "A slow frame counts in the sample it happened in, not in every later one");

        // the ladder: cheapest visible loss first, filters that would save nothing skipped, colour restore never shed
        var b = new RenderBudget();
        for (int i = 0; i < 4; i++) b.Sample(4, 60, 0);
        Check(b.Level == RenderBudget.Quality.Full && b.Steps.Count == 0, "Steady playback lifts every lightening step");
        var costs = new Dictionary<RenderBudget.Filter, double>
        {
            [RenderBudget.Filter.Detail] = 0.05, [RenderBudget.Filter.Denoise] = 2.0, [RenderBudget.Filter.Deband] = 0.4,
            [RenderBudget.Filter.RestoreNet] = 6.0, [RenderBudget.Filter.Tone] = 0.8, [RenderBudget.Filter.Base] = 5.0,
        };
        // 60 fps: 16.7 ms a frame, 13.8 ms used → target 11.7 ms → 2.1 ms to save: 1.2 (lighter) + 0.2 (deband) + 0.8 (the rest of it)
        b.Sample(13.8, 60, 0, 15, costs); b.Sample(13.8, 60, 0, 15, costs);
        Check(b.Steps.SequenceEqual(new[] { RenderBudget.Shed.DenoiseLight, RenderBudget.Shed.DebandGentle, RenderBudget.Shed.DenoiseOff }),
            "Lightening drops denoise strength before anything else, skips the sharpening that costs nothing, and stops when the frame fits");
        Check(b.Level == RenderBudget.Quality.Balanced && !b.Has(RenderBudget.Shed.RestoreNetOff) && !b.Has(RenderBudget.Shed.Minimal),
            "Colour restore and the restore network stay while denoise is lightened");
        // still too slow: the network goes next, not the whole picture
        var after = new Dictionary<RenderBudget.Filter, double>(costs) { [RenderBudget.Filter.Denoise] = 0, [RenderBudget.Filter.Deband] = 0.2 };
        b.Sample(15.5, 60, 0, 16, after); b.Sample(15.5, 60, 0, 16, after);
        Check(b.Steps.Last() == RenderBudget.Shed.RestoreNetOff, "The restore network is set aside before the lowest level");
        // a frame spike alone counts as slow (twice in a row), a steady mean with rare spikes does not
        var s2 = new RenderBudget();
        for (int i = 0; i < 4; i++) s2.Sample(4, 60, 0);
        s2.Sample(8, 60, 0, 25, costs);
        s2.Sample(8, 60, 0, 12, costs);
        s2.Sample(8, 60, 0, 25, costs);
        Check(s2.Steps.Count == 0, "One slow frame in a sample does not lighten anything");
        s2.Sample(8, 60, 0, 25, costs);
        Check(s2.Steps.Count > 0, "Slow frames in two samples in a row lighten even when the mean fits");
        // a level only the lightest scaler fits in is not tried again while it still would not fit
        var only = new Dictionary<RenderBudget.Filter, double> { [RenderBudget.Filter.Scaler] = 0.1, [RenderBudget.Filter.Base] = 20 };
        RenderBudget Weighed()
        {
            var w = new RenderBudget();
            for (int i = 0; i < 4; i++) w.Sample(4, 60, 0);
            for (int i = 0; i < 3; i++) w.Sample(20, 60, 0, 21, only, _ => false);
            return w;
        }
        var w1 = Weighed();
        Check(w1.Level == RenderBudget.Quality.Minimal && w1.MinimalNeeded, "A frame only the lowest level fits in is known as such");
        for (int i = 0; i < 200; i++) w1.Sample(7, 60, 0, 8, only, _ => false);
        Check(w1.Level == RenderBudget.Quality.Minimal, "A level measured as too heavy is not tried again every few seconds");
        for (int i = 0; i < 40; i++) w1.Sample(3, 60, 0, 4, only, _ => false);
        Check(w1.Level != RenderBudget.Quality.Minimal, "It is tried again once a frame takes much less (a smaller window)");
        var w2 = Weighed();
        w2.Reset();
        Check(!w2.MinimalNeeded, "The next file is measured afresh");
        // one long first frame (shaders being built) is not the load
        var built = RenderBudget.Summarise([("color decoding", new long[] { 430_000_000, 5_000_000, 5_000_000, 5_000_000, 5_000_000 })]);
        Check(built.Frames == 5 && Math.Abs(built.MedianMs - 5) < 1e-9 && built.MeanMs > 80, "The usual frame counts as the load, not the average with one that built its shaders");
        Check(NavaPlayer.Playback.PlayerViewModel.HeavyForIntegrated(3840, 2160, 50) && !NavaPlayer.Playback.PlayerViewModel.HeavyForIntegrated(3840, 2160, 30)
              && !NavaPlayer.Playback.PlayerViewModel.HeavyForIntegrated(1920, 1080, 60), "4K at 50 frames and up starts light on graphics built into the processor");
        // recovery gives back the last step first
        var r = new RenderBudget();
        for (int i = 0; i < 4; i++) r.Sample(4, 60, 0);
        r.Sample(13.8, 60, 0, 15, costs); r.Sample(13.8, 60, 0, 15, costs);
        var before = r.Steps.ToList();
        for (int i = 0; i < 32; i++) r.Sample(4, 60, 0, 5, costs);
        Check(r.Steps.SequenceEqual(before.Take(before.Count - 1)), "Steady frames give back the last lightening step first");
        // without GPU timers: one step at a time, ending at the lowest level
        var n = new RenderBudget();
        for (int i = 0; i < 6; i++) n.Sample(4, 60, 0);
        n.Sample(null, 60, 3, null, null, s => s is RenderBudget.Shed.DenoiseLight or RenderBudget.Shed.DenoiseOff);
        n.Sample(null, 60, 3, null, null, s => s is RenderBudget.Shed.DenoiseLight or RenderBudget.Shed.DenoiseOff);
        Check(n.Steps.SequenceEqual(new[] { RenderBudget.Shed.DenoiseLight }), "Without GPU timers dropped frames lighten one filter that is running");
        n.Sample(4, 60, 0); n.Sample(4, 60, 0);
        n.Sample(null, 60, 3, null, null, _ => false); n.Sample(null, 60, 3, null, null, _ => false);
        Check(n.Level == RenderBudget.Quality.Minimal, "With nothing left to lighten, the lowest level follows");
        // at the start of a file a restore chain keeps its denoise: if that is what is slow, it is lightened first, restore stays
        var k = new RenderBudget();
        k.Sample(3, 120, 0); k.Sample(3, 120, 0);
        Check(k.Steps.SequenceEqual(new[] { RenderBudget.Shed.Balanced }) && !k.Starting, "The start-of-file set stays until the frames prove steady");
        var heavy = new Dictionary<RenderBudget.Filter, double> { [RenderBudget.Filter.Denoise] = 11.0, [RenderBudget.Filter.Restore] = 1.9, [RenderBudget.Filter.Scaler] = 1.3,
            [RenderBudget.Filter.Deblock] = 1.2, [RenderBudget.Filter.Base] = 1.5, [RenderBudget.Filter.Deband] = 0.3 };
        Func<RenderBudget.Shed, bool> running = st => st is RenderBudget.Shed.DenoiseLight or RenderBudget.Shed.DenoiseOff or RenderBudget.Shed.DeblockOff or RenderBudget.Shed.DebandGentle;
        k.Sample(17.2, 120, 60, 25, heavy, running); k.Sample(17.2, 120, 60, 25, heavy, running);
        // drops with the measured filters already light: VSR (outside the timers) goes before restore itself
        var v = new RenderBudget();
        for (int i = 0; i < 6; i++) v.Sample(4, 120, 0);
        var lightCosts = new Dictionary<RenderBudget.Filter, double> { [RenderBudget.Filter.Restore] = 1.5, [RenderBudget.Filter.Base] = 2.0, [RenderBudget.Filter.Deband] = 0.2 };
        v.Sample(3.9, 120, 9, 5, lightCosts, st => st == RenderBudget.Shed.VsrOff); v.Sample(3.9, 120, 9, 5, lightCosts, st => st == RenderBudget.Shed.VsrOff);
        Check(v.Steps.SequenceEqual(new[] { RenderBudget.Shed.VsrOff }) && v.Level == RenderBudget.Quality.Balanced,
            "Dropped frames the timers cannot explain switch VSR off before restore");
        var settle = new RenderBudget();
        for (int i = 0; i < 4; i++) settle.Sample(4, 60, 0);
        settle.Sample(6, 60, 40, 30, costs); settle.Sample(6, 60, 40, 30, costs);
        Check(settle.Steps.Count == 0, "Frames dropped while the last change settles do not lighten anything");
        Check(k.Steps.Take(3).SequenceEqual(new[] { RenderBudget.Shed.Balanced, RenderBudget.Shed.DenoiseLight, RenderBudget.Shed.DebandGentle }) && k.Level != RenderBudget.Quality.Minimal,
            "A restore chain's own denoise is lightened before restore itself is switched off");
        var early = new RenderBudget();
        early.Sample(13.9, 120, 40, 15, heavy, running); early.Sample(13.9, 120, 40, 15, heavy, running);
        Check(!early.Starting && early.Level == RenderBudget.Quality.Balanced && early.Has(RenderBudget.Shed.DenoiseLight, exact: true),
            "An overload in the first second goes down the ladder when the filters' costs are known");
        // the start of a file holds the optional extras back, as before
        var st = new RenderBudget();
        Check(st.Has(RenderBudget.Shed.DetailOff) && st.Has(RenderBudget.Shed.LiveOff) && !st.Has(RenderBudget.Shed.RestoreNetOff) && !st.Has(RenderBudget.Shed.DeblockOff)
              && !st.Has(RenderBudget.Shed.DenoiseLight, exact: true), "The first seconds of a file hold back only the optional extras");

        // the light denoise searches 3×3 instead of 5×5, under its own file name
        var full = NavaPlayer.Playback.PlayerViewModel.DenoiseSource(3, 1, light: false);
        var light = NavaPlayer.Playback.PlayerViewModel.DenoiseSource(3, 1, light: true);
        Check(full.Contains("#define R 2") && light.Contains("#define R 1") && !light.Contains("%R%") && light.Contains("Nava denoise (LUMA)"),
            "Denoise has a light variant for the render budget");
        Check(LiveUpscaler.Choose(true, true, "high", true, false, false, false, 640, 360, 1920, 1080, lighten: true).Net == LiveUpscaler.Network.Light
              && LiveUpscaler.Choose(true, true, "high", true, false, false, false, 640, 360, 1920, 1080).Net == LiveUpscaler.Network.Full,
            "Live upscaling steps down to the light network before it is switched off");
    }

    private static void TestNetActivation()
    {
        Check(RestoreChain.NetSwitchAllowed(false, true, false, false, true, 6) && !RestoreChain.NetSwitchAllowed(false, true, false, false, true, 2)
              && !RestoreChain.NetSwitchAllowed(false, true, false, false, false, 60),
            "The restore network is switched in only after a few seconds without dropped frames at full quality");
        Check(RestoreChain.NetSwitchAllowed(true, true, false, false, false, 0) && RestoreChain.NetSwitchAllowed(false, true, true, false, false, 0)
              && RestoreChain.NetSwitchAllowed(false, true, false, true, false, 0) && RestoreChain.NetSwitchAllowed(false, false, false, false, false, 0),
            "A running network stays; paused, starting or non-adaptive playback switches it in at once");
        Check(NetWarmup.SameDevice("NVIDIA GeForce RTX 4070 Laptop GPU", "nvidia geforce rtx 4070 laptop gpu ")
              && !NetWarmup.SameDevice("NVIDIA GeForce RTX 4070 Laptop GPU", "Intel(R) UHD Graphics")
              && !NetWarmup.SameDevice("NVIDIA GeForce RTX 4070 Laptop GPU", null) && NetWarmup.SameDevice("", null),
            "The network warm-up counts only when mpv built it on the player's card");
    }

    private static void TestSearchIndex()
    {
        var titles = new[]
        {
            "می‌خواهم زنده بمانم Mikhaham.Zende.Bemanam.1956.mkv", "كتاب قانون (۱۳۹۸)", "Breaking.Bad.S02E03.720p.mkv",
            "دایی‌جان ناپلئون", "إسكندر الأكبر", "Bad Boys", "Persian Lessons 2020",
        };
        var index = new SearchIndex(titles);
        List<int> F(string q) => index.Find(q) ?? Enumerable.Range(0, titles.Length).ToList();
        Check(F("می‌خواهم").SequenceEqual(new[] { 0 }) && F("میخواهم").SequenceEqual(new[] { 0 }) && F("می خواهم").SequenceEqual(new[] { 0 }),
            "Search finds a title typed with a half-space, a space or nothing between its parts");
        Check(F("کتاب").SequenceEqual(new[] { 1 }) && F("قانون 1398").SequenceEqual(new[] { 1 }) && F("اسکندر").SequenceEqual(new[] { 4 }),
            "Search matches Arabic and Persian letter forms and digits");
        Check(F("breaking bad").SequenceEqual(new[] { 2 }) && F("BAD").SequenceEqual(new[] { 2, 5 }) && F("s02e03").SequenceEqual(new[] { 2 }),
            "Search ignores case and the dots of file names, and keeps the list order");
        Check(index.Find("  ") == null && F("zz").Count == 0 && F("ناپلئون دایی").SequenceEqual(new[] { 3 }) && F("bad 2020").Count == 0,
            "Search words may come in any order and must all be found");
        // a large library: built once, each keystroke answered from the index
        var rnd = new Random(7);
        var words = new[] { "the", "night", "سفر", "خانه", "dark", "city", "باران", "love", "story", "return", "شب", "river", "king", "دریا" };
        var big = Enumerable.Range(0, 60000).Select(i => string.Join(" ", Enumerable.Range(0, 4).Select(_ => words[rnd.Next(words.Length)])) + $" S{i % 9 + 1:00}E{i % 23 + 1:00} file{i}.mkv").ToList();
        big[41234] = "Unique Treasure Hunt file41234.mkv";
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bigIndex = new SearchIndex(big);
        long build = sw.ElapsedMilliseconds; sw.Restart();
        var hit = bigIndex.Find("treasure hunt");
        for (int i = 0; i < 20; i++) bigIndex.Find("river king");
        long query = sw.ElapsedMilliseconds;
        Console.WriteLine($"  search index: 60000 titles built in {build} ms, 21 searches in {query} ms");
        Check(hit != null && hit.SequenceEqual(new[] { 41234 }) && query < 1500, "Search over 60,000 titles answers from its index");
    }

    private static void TestCatalogUpdates()
    {
        var folder = Path.Combine(_root, "incremental"); Directory.CreateDirectory(folder);
        string Make(string name, byte seed) { var f = Path.Combine(folder, name); File.WriteAllBytes(f, Enumerable.Range(0, 300).Select(i => (byte)(i * seed)).ToArray()); return f; }
        var a = Make("Show.Name.S01E01.mkv", 3);
        var roots = new[] { folder };
        var start = MediaCatalog.ApplyChanges(Array.Empty<CatalogEntry>(), roots, new[] { a })!;
        Check(start.Entries.Count == 1 && start.Entries[0].Episode == 1 && start.Entries[0].Fingerprint.Length > 0, "A file a watcher reports is indexed on its own");
        Check(MediaCatalog.ApplyChanges(start.Entries, roots, new[] { a }) == null, "An unchanged file is not read again");
        var b = Make("Show.Name.S01E02.mkv", 5);
        var two = MediaCatalog.ApplyChanges(start.Entries, roots, new[] { b, Path.Combine(_root, "elsewhere.mkv") })!;
        Check(two.Entries.Select(e => Path.GetFileName(e.Path)).SequenceEqual(new[] { "Show.Name.S01E01.mkv", "Show.Name.S01E02.mkv" }) && ReferenceEquals(two.Entries[0], start.Entries[0]),
            "A new episode is added in order, the rest of the catalog untouched, files outside the folders ignored");
        var moved = Path.Combine(folder, "Show.Name.S01E02.renamed.mkv"); File.Move(b, moved);
        var renamed = MediaCatalog.ApplyChanges(two.Entries, roots, new[] { b, moved })!;
        Check(renamed.Renames.SequenceEqual(new[] { (b, moved) }) && renamed.Entries.Count == 2 && !renamed.Entries.Any(e => e.Path == b),
            "A renamed file is recognised by its content and keeps its place");
        File.Delete(a);
        var gone = MediaCatalog.ApplyChanges(renamed.Entries, roots, new[] { a })!;
        Check(gone.Entries.Single(e => e.Path == a).Missing && !renamed.Entries.Single(e => e.Path == a).Missing, "A deleted file is kept as missing, and the earlier catalog is not changed");
        var sub = Path.Combine(folder, "Season 2"); Directory.CreateDirectory(sub);
        var c = Path.Combine(sub, "Show.Name.S02E01.mkv"); File.WriteAllBytes(c, new byte[] { 9, 9, 9 });
        var withSub = MediaCatalog.ApplyChanges(gone.Entries, roots, new[] { c })!;
        Directory.Delete(sub, true);
        var subGone = MediaCatalog.ApplyChanges(withSub.Entries, roots, new[] { sub })!;
        Check(subGone.Entries.Single(e => e.Path == c).Missing, "A deleted folder marks what was in it missing");
        var e0 = subGone.Entries[0]; var clone = e0.Clone(); clone.Missing = !e0.Missing;
        Check(clone.Path == e0.Path && clone.Fingerprint == e0.Fingerprint && clone.Missing != e0.Missing, "Catalog entries copy without serialising");
        // a large catalog: one changed file costs milliseconds, not a rescan
        var big = Enumerable.Range(0, 50000).Select(i => new CatalogEntry { Path = Path.Combine(folder, $"zz{i:00000}.mkv"), Title = "x", MetaKey = "m", Fingerprint = i.ToString() }).ToList();
        var fresh = Make("Show.Name.S01E09.mkv", 7);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var bigUpdate = MediaCatalog.ApplyChanges(big, roots, new[] { fresh })!;
        long ms = sw.ElapsedMilliseconds;
        Console.WriteLine($"  catalog: one new file in a 50000-entry catalog in {ms} ms");
        Check(bigUpdate.Entries.Count == 50001 && bigUpdate.Entries.Any(e => e.Path == fresh) && ms < 1000, "One new file in a catalog of 50,000 is indexed without a rescan");
    }

    private static void TestSubtitles()
    {
        var (ratio, offset) = SubtitleDocument.TwoPoints(10, 12, 110, 114);
        Check(Math.Abs(ratio - 1.02) < 1e-9 && Math.Abs(offset - 1.8) < 1e-9, "Two-point correction fixes drift and offset");
        Check(SubtitleDocument.ParseTime("۰۰:۰۱:۲۳٫۵۰۰") == 83.5, "Persian time entry");
        ExpectError(() => SubtitleDocument.TwoPoints(10, 20, 10, 30), "Reject coincident synchronization anchors");
        ExpectError(() => SubtitleDocument.Validate(new[] { new EditableCue { Start = 2, End = 1, Text = "bad" } }), "Reject reversed cue timing");
        ExpectError(() => SubtitleDocument.Validate(new[] { new EditableCue { Start = double.NaN, End = 2 } }), "Reject non-finite timestamps");
        var text = SubtitleParser.ToSrt(SubtitleDocument.Validate(new[] { new EditableCue { Start = 1.2, End = 3.4, Text = "سلام\nWorld" } }));
        Check(SubtitleParser.Parse(text, ".srt").Single().Text.Contains("سلام"), "Edited bilingual SRT round trip");
    }
    private static void TestSubtitleLanguages()
    {
        var samples = new Dictionary<string, string>
        {
            ["en"] = "Don't forget the meeting at 10:30!",
            ["fa"] = "می‌دانی کتاب‌ها کجا هستند؟",
            ["ar"] = "هل رأيتَ كتابي على الطاولة؟",
            ["es"] = "¿Dónde está el niño? ¡Aquí está!",
            ["fr"] = "Où est l’hôtel ? « À côté ! »",
            ["de"] = "Grüße aus Köln! Wie heißen Sie?",
            ["it"] = "Perché l’hai già detto?",
            ["pt"] = "Você já viu o coração da cidade?",
            ["ru"] = "Ты всё ещё здесь? — Да.",
            ["uk"] = "Її ім’я — Олена. Де ґанок?",
            ["pl"] = "Czy możesz wrócić do Łodzi?",
            ["nl"] = "’s Avonds ga ik naar huis.",
            ["tr"] = "İstanbul’a yarın mı gidiyorsun?",
            ["hi"] = "क्या आप कल आएँगे? ठीक है।",
            ["ur"] = "کیا آپ نے یہ کتاب پڑھی ہے؟ جی ہاں۔",
            ["id"] = "Anak-anak bermain di halaman.",
            ["vi"] = "Bạn đã đến thành phố Hồ Chí Minh chưa?",
            ["zh-CN"] = "你看过这部电影吗？我很喜欢！",
            ["ja"] = "この映画を見ましたか？大好きです。",
            ["ko"] = "이 영화를 보셨어요? 정말 좋아요!",
        };
        var settings = SettingsService.Current;
        var original = settings.TranslateTo;
        var folder = Directory.CreateDirectory(Path.Combine(_root, "languages")).FullName;
        var item = PlaylistItem.FromPath(Path.Combine(folder, "Movie.mkv"));
        var history = new HistoryEntry { SubtitlesByLanguage = new() };
        var keys = new HashSet<string>();
        var editPaths = new HashSet<string>();
        try
        {
            Check(TargetLanguage.All.Length == samples.Count, "Every supported target has a native-script fixture");
            foreach (var target in TargetLanguage.All)
            {
                settings.TranslateTo = target.Code;
                var line = samples[target.Code];
                var srt = SubtitleParser.ToSrt(Enumerable.Range(0, 24).Select(i => new SubtitleCue(i * 2, i * 2 + 1.9, line)));
                var cues = SubtitleParser.Parse(srt, ".srt");
                Check(SubtitleLanguage.ContentFit(cues, target, 48).Fit > -1000 &&
                    cues.Count == 24 && cues.All(c => c.Text == line) &&
                    SubtitleSearch.NormalizeSubtitle(srt, target) == srt &&
                    TargetLanguage.Normalize(line) == line &&
                    Tr.GeminiTranslator.SystemPrompt(target).Contains(SubtitleLanguage.WritingGuide(target)) &&
                    TargetLanguage.Current.Rtl == (target.Code is "fa" or "ar" or "ur"),
                    $"Dialogue, script, writing guide and direction: {target.Code}");
                var file = PlayerViewModel.SaveOnlineSubtitle(item, srt, ".srt", "OpenSubtitles", target);
                item.OnlineSubFile = file;
                history.SubtitlesByLanguage[target.Code] = file;
                Check(file.EndsWith($".opensubtitles.{target.Short}.srt") && File.ReadAllText(file) == srt &&
                    file == PlayerViewModel.SaveOnlineSubtitle(item, srt, ".srt", "OpenSubtitles", target) &&
                    editPaths.Add(PlayerViewModel.EditedSubtitlePath(item.Source)) &&
                    keys.Add(PlayerViewModel.SpeechCacheKey(item, target, 1)) &&
                    keys.Add(PlayerViewModel.SpeechCacheKey(item, target, 2)),
                    $"Distinct paths and audio cache, identical download reused: {target.Code}");
            }
            foreach (var target in TargetLanguage.All)
            {
                settings.TranslateTo = target.Code;
                var file = history.SubtitleFor(target);
                Check(file != null && file == item.OnlineSubFile && SubtitleParser.ParseFile(file)[0].Text == samples[target.Code],
                    $"Restored language after switching: {target.Code}");
            }
            var fa = TargetLanguage.Find("fa");
            var es = TargetLanguage.Find("es");
            var old = history.SubtitleFor(fa)!;
            var other = PlayerViewModel.SaveOnlineSubtitle(item, "another release", ".srt", "OpenSubtitles", fa);
            Check(old != other && File.ReadAllText(old).Contains(samples["fa"]), "A different release preserves the existing subtitle");
            Check(SubtitleLanguage.ContentFit(SubtitleParser.ParseFile(old), es, 48).Fit == -1000 &&
                SubtitleLanguage.ContentFit(SubtitleParser.ParseFile(history.SubtitleFor(es)!), fa, 48).Fit == -1000,
                "Reject subtitles using unrelated scripts in both directions");
            Check(TargetLanguage.Matches(TargetLanguage.Find("zh-CN"), "zh-Hans") &&
                !TargetLanguage.Matches(TargetLanguage.Find("zh-CN"), "zh-Hant") &&
                TargetLanguage.FromTag("UKR")?.Code == "uk" && TargetLanguage.FromTag("pt_BR")?.Code == "pt",
                "Regional and ISO tags resolve without mixing Chinese scripts");
            Check(TargetLanguage.Normalize("مي روم, كتاب ها?", fa) == "می‌روم، کتاب‌ها؟" &&
                SubtitleSearch.NormalizeSubtitle("ي ك ى", TargetLanguage.Find("ar")) == "ي ك ى",
                "Persian orthography and half-spaces do not change Arabic text");
            foreach (var (code, cp, line) in new[] { ("es", 1252, "Qué película más rápida."), ("ru", 1251, "Добрый день!"),
                ("fa", 1256, "سلام دوست من"), ("ja", 932, "映画を見ました。"), ("zh-CN", 936, "很高兴认识你。"), ("ko", 949, "안녕하세요") })
                Check(SubtitleParser.DecodeBytes(Encoding.GetEncoding(cp).GetBytes(line), TargetLanguage.Find(code)) == line,
                    $"Legacy decoding: {code} ({cp})");

            var longChinese = string.Concat(Enumerable.Repeat(samples["zh-CN"], 5));
            var fixedChinese = SubtitleQuality.Fix(new[] { new SubtitleCue(0, 9, longChinese) }).Single().Text;
            Check(fixedChinese.Contains('\n') && fixedChinese.Replace("\n", "") == longChinese &&
                !fixedChinese.Split('\n').Any(x => "？！。，".Contains(x[0])), "Wrap CJK without losing punctuation or adding spaces");
            var french = string.Join(" ", Enumerable.Repeat("« Où est-il ? »", 5));
            var wrapped = SubtitleQuality.Fix(new[] { new SubtitleCue(0, 9, french) }).Single().Text;
            Check(wrapped.Replace('\n', ' ') == french, "French nonbreaking spaces survive subtitle repair");
            Check(TargetLanguage.Normalize("۳,۰۰۰ و 1,000", fa) == "۳,۰۰۰ و 1,000", "Numbers keep their separators");
            var previous = settings.Glossaries;
            try
            {
                settings.Glossaries = new();
                settings.TranslateTo = "fa"; settings.ActiveGlossary = "shell = پوسته";
                settings.TranslateTo = "es"; settings.ActiveGlossary = "shell = concha";
                settings.TranslateTo = "fa";
                Check(settings.ActiveGlossary == "shell = پوسته", "Custom glossary belongs to its target language");
            }
            finally { settings.Glossaries = previous; }
            const string series = "tv:language check";
            var memory = Tr.SeriesMemory.ForTarget(series, "Test", fa);
            memory.AddCorrection("Hello!", "سلام!");
            memory.Save();
            settings.TranslateTo = "es";
            var query = new SubtitleQuery();
            using var session = new Tr.TranslationSession(new() { new(0, 2, "Hello!") }, "Test", "eng", "google", false);
            settings.TranslateTo = "fa";
            session.UseMemory(Tr.SeriesMemory.ForTarget(series, "Test", session.Target));
            Check(query.Target.Code == "es" && session.Target.Code == "es" && session.Units.Single().Fa == null &&
                Tr.SeriesMemory.ForTarget(series, "Test", fa).CorrectionFor("Hello!") == "سلام!",
                "A Persian correction stays available only in Persian after a target switch");
        }
        finally { settings.TranslateTo = original; }
    }

    private static void TestSubtitleSwitch(PlayerViewModel vm, string fixture)
    {
        var original = SettingsService.Current.TranslateTo;
        var movie = Path.Combine(_root, "Switch.mp4");
        File.Copy(fixture, movie, true);
        try
        {
            vm.PlayCatalog(new[] { movie });
            Until(() => vm.Current?.Source == movie && vm.HasMedia && vm.Duration > 0, "Open isolated subtitle switch fixture");
            void Switch(string code)
            {
                SettingsService.Current.TranslateTo = code;
                vm.OnTargetLanguageChanged();
            }
            void Apply(string code, string line)
            {
                Switch(code);
                var srt = SubtitleParser.ToSrt(new[] { new SubtitleCue(0, 30, line) });
                Pump(vm.ApplyOnlineSubtitleAsync(new SubtitleCandidate { Source = "OpenSubtitles" }, new SubtitleQuery(),
                    sync: false, auto: false, CancellationToken.None, (srt, ".srt")));
                Until(() => vm.SubtitleTracks.Any(t => t.IsSelected && t.Lang == code && t.IsPersian),
                    $"mpv selects the downloaded track with language {code}");
            }
            Apply("es", "¿Qué hora es?");
            Apply("fa", "ساعت چند است؟");
            Switch("es");
            Until(() => vm.SubtitleTracks.Any(t => t.IsSelected && t.Lang == "es"),
                "Switch back to Spanish without redownloading");
            var stale = new SubtitleCandidate { Source = "OpenSubtitles" };
            Switch("ar");
            try
            {
                Pump(vm.ApplyOnlineSubtitleAsync(stale, new SubtitleQuery(), false, false, default, ("stale", ".srt")));
                throw new Exception("Stale language result was applied");
            }
            catch (InvalidOperationException)
            {
                Check(!File.Exists(Path.ChangeExtension(movie, "opensubtitles.ar.srt")), "Reject stale download after switching target");
            }
        }
        finally { SettingsService.Current.TranslateTo = original; }
    }

    private static void TestRange()
    {
        var collection = new RangeObservableCollection<int>(); int changes = 0;
        collection.CollectionChanged += (_, e) => { if (e.Action == NotifyCollectionChangedAction.Reset) changes++; };
        collection.ReplaceWith(Enumerable.Range(0, 10000));
        Check(collection.Count == 10000 && changes == 1, "Large channel queue emits one collection reset");
    }
    private static byte[] Be(int number) { var b = new byte[4]; BinaryPrimitives.WriteInt32BigEndian(b, number); return b; }
    private static byte[] Atom(string type, params byte[][] content) { var body = content.SelectMany(b => b).ToArray(); return Be(body.Length + 8).Concat(Encoding.Latin1.GetBytes(type)).Concat(body).ToArray(); }
    private static void TestTags()
    {
        var dir = Path.Combine(_root, "music"); Directory.CreateDirectory(dir);
        byte[] Frame(string key, string value) { var body = new byte[] { 3 }.Concat(Encoding.UTF8.GetBytes(value)).ToArray(); return Encoding.ASCII.GetBytes(key).Concat(Be(body.Length)).Concat(new byte[2]).Concat(body).ToArray(); }
        var body = Frame("TIT2", "آهنگ آزمایشی").Concat(Frame("TPE1", "خواننده")).Concat(Frame("TALB", "آلبوم")).Concat(Frame("TRCK", "3/12")).ToArray();
        int length = body.Length;
        var header = new byte[] { 73, 68, 51, 3, 0, 0, (byte)((length >> 21) & 127), (byte)((length >> 14) & 127), (byte)((length >> 7) & 127), (byte)(length & 127) };
        var mp3 = Path.Combine(dir, "tagged.mp3"); File.WriteAllBytes(mp3, header.Concat(body).ToArray());
        var entry = new CatalogEntry { Path = mp3, Fingerprint = "test-mp3", Title = "fallback" }; MusicTagReader.Read(entry);
        Check(entry.Title == "آهنگ آزمایشی" && entry.Artist == "خواننده" && entry.Album == "آلبوم" && entry.Track == 3, "ID3 UTF-8 artist, album, title and track");
        byte[] Data(string text) => Atom("data", new byte[8], Encoding.UTF8.GetBytes(text));
        var m4a = Path.Combine(dir, "tagged.m4a");
        var tags = Atom("ilst", Atom("©nam", Data("M4A title")), Atom("©ART", Data("M4A artist")), Atom("©alb", Data("M4A album")));
        File.WriteAllBytes(m4a, Atom("moov", Atom("udta", Atom("meta", new byte[4], tags))));
        var e2 = new CatalogEntry { Path = m4a, Fingerprint = "test-m4a" }; MusicTagReader.Read(e2);
        Check(e2.Title == "M4A title" && e2.Artist == "M4A artist" && e2.Album == "M4A album", "M4A nested metadata atoms");
        var comments = new[] { "TITLE=FLAC title", "ARTIST=FLAC artist", "ALBUM=FLAC album", "TRACKNUMBER=2" };
        var vorbis = BitConverter.GetBytes(0).Concat(BitConverter.GetBytes(comments.Length)).Concat(comments.SelectMany(value => { var bytes = Encoding.UTF8.GetBytes(value); return BitConverter.GetBytes(bytes.Length).Concat(bytes); })).ToArray();
        var flac = Path.Combine(dir, "tagged.flac");
        File.WriteAllBytes(flac, "fLaC"u8.ToArray().Concat(new byte[] { 0x84, (byte)(vorbis.Length >> 16), (byte)(vorbis.Length >> 8), (byte)vorbis.Length }).Concat(vorbis).ToArray());
        var e3 = new CatalogEntry { Path = flac, Fingerprint = "test-flac" }; MusicTagReader.Read(e3);
        Check(e3.Title == "FLAC title" && e3.Artist == "FLAC artist" && e3.Track == 2, "FLAC Vorbis metadata");
        var malformed = Path.Combine(dir, "truncated.mp3"); File.WriteAllBytes(malformed, header);
        MusicTagReader.Read(new CatalogEntry { Path = malformed, Title = "fallback" }); Check(true, "Truncated tags do not crash the scanner");
    }
    private static void TestCache()
    {
        var dir = Path.Combine(AppPaths.CacheDir, "test-generated"); Directory.CreateDirectory(dir);
        var old = Path.Combine(dir, "old.tmp"); File.WriteAllText(old, "old"); File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddDays(-30));
        var metadata = Path.Combine(AppPaths.MetaCacheDir, "protected.json"); File.WriteAllText(metadata, "{}"); File.SetLastWriteTimeUtc(metadata, DateTime.UtcNow.AddDays(-30));
        var active = Path.Combine(dir, "active.tmp"); File.WriteAllText(active, "active");
        using (var locked = new FileStream(active, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        { Pump(CacheManager.TrimAsync(true)); Check(!File.Exists(old) && File.Exists(metadata) && File.Exists(active), "Cache trim preserves locked files and library metadata"); }
        Check(!CacheManager.CanUseDisk(long.MaxValue), "Disk budget guard rejects oversized stream cache");
    }
    private static void TestCatalog()
    {
        var folder = Path.Combine(_root, "films"); Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "Example.Show.S01E01.1080p.mkv"); File.WriteAllBytes(file, new byte[] { 1, 2, 3, 4 });
        File.WriteAllBytes(Path.Combine(folder, "Example.Show.S01E03.720p.mkv"), new byte[] { 4, 5, 6, 7 });
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "not media");
        SettingsService.Current.MediaFolders = new() { folder, Path.Combine(_root, "music") };
        MediaCatalog.Initialize(); Pump(MediaCatalog.RefreshAsync());
        Check(MediaCatalog.Entries.Count(e => !e.Missing && !e.Audio) == 2 && MediaCatalog.Entries.Count(e => e.Audio) == 4, "Catalog indexes supported video and music without text files");
        // a scan that resumes late must not cancel a newer one, and an awaited scan returns only when the newest is done
        var racing = new[] { MediaCatalog.RefreshAsync(), MediaCatalog.RefreshAsync(), MediaCatalog.RefreshAsync() };
        Pump(racing[0]);
        Check(racing.All(t => t.IsCompleted) && !MediaCatalog.IsScanning && MediaCatalog.Entries.Count(e => !e.Missing && !e.Audio) == 2,
            "Overlapping catalog scans finish together with the newest result");
        Check(MediaCatalog.Entries.First(e => e.Path == file).Episode == 1, "Catalog parses series episodes");
        var history = HistoryService.Touch(file, "Example", "file", 100); history.Position = 35; MediaProgressStore.Remember(history);
        var renamed = Path.Combine(folder, "Example.Show.S01E01.renamed.1080p.mkv"); File.Move(file, renamed);
        Pump(MediaCatalog.RefreshAsync());
        Check(HistoryService.Find(renamed)?.Position == 35 && MediaProgressStore.Find(renamed)?.Position == 35, "Renamed media retains its watch position");
        Check(!MediaCatalog.Entries.Any(e => e.Path == file), "Rename replaces the obsolete catalog path");
        File.Delete(renamed); Pump(MediaCatalog.RefreshAsync());
        Check(MediaCatalog.Entries.Any(e => e.Path == renamed && e.Missing), "Deleted media marked unavailable without deleting its progress");
        File.WriteAllBytes(renamed, new byte[] { 1, 2, 3, 4 }); Pump(MediaCatalog.RefreshAsync());
        Check(MediaCatalog.Entries.Any(e => e.Path == renamed && !e.Missing), "Reconnected media becomes available again");
        HistoryService.Items.Clear(); Check(MediaProgressStore.Find(renamed)?.Position == 35, "Library progress outlives recent-history eviction");
    }
    private static void Shot(FrameworkElement window, string name)
    {
        Wait(250); window.UpdateLayout();
        var dpi = Environment.GetEnvironmentVariable("NAVA_CAPTURE_DIP") == "1"
            ? new DpiScale(1,1) : VisualTreeHelper.GetDpi(window);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)(window.ActualWidth * dpi.DpiScaleX)), Math.Max(1, (int)(window.ActualHeight * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(window); var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap)); using var file = File.Create(Path.Combine(_root, name + ".png")); png.Save(file);
    }
    private static void TestUpdates(SettingsPage page, MainWindow window)
    {
        const string data = """
            {"tag_name":"v99.10.0","draft":false,"prerelease":false,"assets":[
              {"name":"NavaPlayer-Setup-99.10.0.exe","size":100,"state":"uploaded","browser_download_url":"https://github.com/basiliemami1-art/nava-player/releases/download/v99.10.0/NavaPlayer-Setup-99.10.0.exe"},
              {"name":"NavaPlayer-Portable-99.10.0.zip","size":100,"state":"uploaded","browser_download_url":"https://github.com/basiliemami1-art/nava-player/releases/download/v99.10.0/NavaPlayer-Portable-99.10.0.zip"}]}
            """;
        var update = AppUpdate.Parse(data);
        page.ShowAppUpdate(update);
        Check(page.DownloadSetup.Visibility == Visibility.Visible && page.DownloadPortable.Visibility == Visibility.Visible,
            "New stable version offers installer and portable downloads");
        Check(AppUpdate.Parse(data.Replace("github.com", "example.invalid")).Installer == null,
            "Update check rejects external asset URLs");
        foreach (string invalid in new[] { data.Replace("false", "true"), data.Replace("v99.10.0", "v99.10.0-beta") })
        {
            bool rejected = false;
            try { AppUpdate.Parse(invalid); } catch (InvalidDataException) { rejected = true; }
            Check(rejected, "Update check rejects drafts or non-stable tags");
        }
        // Android releases live in the same repository: they are never offered here, and never hide a Windows release
        string android = data.Replace("v99.10.0", "android-v99.99.0");
        bool refused = false;
        try { AppUpdate.Parse(android); } catch (InvalidDataException) { refused = true; }
        Check(refused && !AppUpdate.IsForWindows(android) && AppUpdate.IsForWindows(data), "Android releases are not taken for a Windows update");
        string mixed = $"[{android},{data.Replace("99.10.0", "98.0.0")},{data},{data.Replace("99.10.0", "99.11.0").Replace("\"draft\":false", "\"draft\":true")}]";
        Check(AppUpdate.ParseNewest(mixed) is { Installer: not null } newest && newest.Version == new Version(99, 10, 0),
            "The newest stable Windows release is found among Android releases and drafts");
        foreach (var version in new[] { AppUpdate.Current, new Version(1, 0, 0) })
        {
            page.ShowAppUpdate(update with { Version = version });
            Check(page.DownloadSetup.Visibility == Visibility.Collapsed && page.DownloadPortable.Visibility == Visibility.Collapsed,
                "No update offered for same or older release");
        }
        // GitHub publishes each asset's SHA-256 as "digest"; a malformed one means no offer at all
        string sha = new string('a', 63) + "F";
        var digested = AppUpdate.Parse(data.Replace("\"size\":100,", $"\"size\":100,\"digest\":\"sha256:{sha}\","));
        Check(digested.Installer is { Verifiable: true } i && i.Sha256 == sha.ToLowerInvariant() && i.Size == 100 && i.IsProgram && digested.Portable!.Verifiable,
            "Update reads the published SHA-256 of each package");
        Check(!update.Installer!.Verifiable, "Packages without a published checksum are only offered in the browser");
        Check(AppUpdate.Parse(data.Replace("\"size\":100,", "\"size\":100,\"digest\":\"md5:abc\",")).Installer == null,
            "Update refuses a malformed checksum");
        Check(AppUpdate.Parse(data.Replace("\"size\":100,", "\"size\":0,")).Installer == null, "Update refuses empty packages");
        Check(AppUpdate.IsTrustedHost(new Uri("https://github.com/x")) && AppUpdate.IsTrustedHost(new Uri("https://release-assets.githubusercontent.com/a"))
            && !AppUpdate.IsTrustedHost(new Uri("http://github.com/x")) && !AppUpdate.IsTrustedHost(new Uri("https://github.com.evil.example/x"))
            && !AppUpdate.IsTrustedHost(new Uri("https://githubusercontent.com:8443/x")), "Update downloads only from GitHub over HTTPS");
        // Authenticode: unsigned program, signed runtime file, and a tampered copy of it
        Check(Authenticode.Check(Environment.ProcessPath!) == Authenticode.Result.Unsigned, "Unsigned programs are recognised as unsigned");
        var signedFile = typeof(object).Assembly.Location;
        if (Authenticode.Check(signedFile) == Authenticode.Result.Valid)
        {
            var tampered = Path.Combine(_root, "tampered.dll");
            var bytes = File.ReadAllBytes(signedFile); bytes[bytes.Length / 2] ^= 0x5A; File.WriteAllBytes(tampered, bytes);
            Check(Authenticode.Check(tampered) == Authenticode.Result.Invalid, "A tampered signed file fails the signature check");
        }
        page.ShowAppUpdate(digested);
        Check((string)page.DownloadSetup.Content == (AppUpdate.IsInstalled ? L.T("نصب به‌روزرسانی", "Install update") : L.T("دانلود نسخهٔ نصبی", "Download installer")),
            "Installed copies offer to install the update in place");
        if (Environment.GetEnvironmentVariable("NAVA_TEST_GITHUB") == "1")
        {
            var live = AppUpdate.CheckAsync().GetAwaiter().GetResult();
            Check(live.Installer != null && live.Portable != null, $"Live GitHub release v{live.Version} provides both packages");
            Check(live.Installer!.Verifiable && live.Portable!.Verifiable, "Live release publishes SHA-256 digests");
            var progress = new List<double>();
            string file = "";
            Pump(Task.Run(async () => file = await AppUpdate.DownloadAsync(live.Installer, new Progress<double>(progress.Add), CancellationToken.None)), 900_000);
            Check(new FileInfo(file).Length == live.Installer.Size && Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(file))).ToLowerInvariant() == live.Installer.Sha256,
                "Live installer downloaded through GitHub's redirect and verified");
            Check(Directory.GetFiles(AppUpdate.DownloadDir).Length == 1, "No partial download files are left behind");
            var bad = live.Installer with { Sha256 = new string('0', 64) };
            File.Delete(file);
            bool rejected = false;
            try { Pump(AppUpdate.DownloadAsync(bad, null, CancellationToken.None), 900_000); } catch (InvalidDataException) { rejected = true; }
            Check(rejected && Directory.GetFiles(AppUpdate.DownloadDir).Length == 0, "A download that doesn't match the checksum is deleted");
            page.ShowAppUpdate(live);
        }
        page.AboutCard.BringIntoView(); Wait(300); Shot(window, "app-updates");
    }

    /// <summary>Every visible button must have a name a screen reader can say (not an icon-font glyph).</summary>
    private static void CheckButtonNames(DependencyObject root, string where)
    {
        var unnamed = new List<string>();
        int count = 0;
        void Walk(DependencyObject node)
        {
            // parts of another control's template (combo box arrow, slider track) are announced through that control
            if (node is System.Windows.Controls.Primitives.ButtonBase b && b.IsVisible && b.TemplatedParent is not Control)
            {
                count++;
                var name = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(b)?.GetName() ?? "";
                if (NavaPlayer.Controls.AccessibleNames.Readable(name).Length == 0)
                    unnamed.Add($"{b.GetType().Name}#{b.Name}({(b.Content as string ?? b.Content?.GetType().Name ?? "")}) in {(VisualTreeHelper.GetParent(b) as FrameworkElement)?.Name}");
            }
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        Check(count > 0 && unnamed.Count == 0, $"All {count} visible buttons on {where} have accessible names" + (unnamed.Count > 0 ? ": missing " + string.Join(", ", unnamed) : ""));
    }

    private static void TestWelcome(MainWindow window)
    {
        var s = SettingsService.Current;
        bool translate = s.TranslateEnabled, subs = s.OnlineSubtitles, recognize = s.MediaRecognition;
        string engine = s.TranslateEngine;
        var welcome = new WelcomeWindow(window) { Owner = window };
        welcome.Show(); Wait(300);
        Check(welcome.TranslateBox.IsChecked == false && welcome.OnlineSubsBox.IsChecked == false && welcome.RecognizeBox.IsChecked == false,
            "Welcome screen starts with every online feature off");
        Check(welcome.ChosenLanguage == L.Code && welcome.RestartHint.Visibility != Visibility.Visible, "Welcome screen starts in the current language");
        (L.En ? welcome.PersianButton : welcome.EnglishButton).IsChecked = true;
        Check(welcome.RestartHint.Visibility == Visibility.Visible, "Choosing another language explains that Nava reopens");
        (L.En ? welcome.EnglishButton : welcome.PersianButton).IsChecked = true;
        welcome.TranslateBox.IsChecked = true; welcome.KeyBox.Password = " welcome-key-42 ";
        Shot(welcome, "welcome");
        CheckButtonNames(welcome, "the welcome screen");
        Check(!welcome.Apply(), "Keeping the language does not restart Nava");
        welcome.Close();
        Check(s.TranslateEnabled && !s.OnlineSubtitles && !s.MediaRecognition && s.GeminiApiKey == "welcome-key-42" && s.TranslateEngine == "gemini",
            "Welcome choices and the Gemini key are applied");
        var saved = PrivateStore.ReadJson<AppSettings>(AppPaths.SettingsFile, new System.Text.Json.JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals })!;
        Check(saved.TranslateEnabled && saved.GeminiApiKeyProtected is { Length: > 0 } && !saved.GeminiApiKeyProtected.Contains("welcome-key-42"), "Welcome choices are saved at once, key encrypted");
        s.TranslateEnabled = translate; s.OnlineSubtitles = subs; s.MediaRecognition = recognize; s.TranslateEngine = engine; s.GeminiApiKey = "";
        SettingsService.SaveNow();
    }

    // Exercise available space independently of the host's physical display settings.
    // A bitmap DPI is a render test, not a substitute for moving between real monitors.
    private static void TestLayoutMatrix()
    {
        var window = new MainWindow();
        window.Show();
        window.ShowPage("library");
        Wait(600);
        var library = (MediaLibraryPage)((ContentControl)window.FindName("LibraryHost")).Content;
        library.ViewMode.SelectedIndex = 0;
        library.FiltersButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        void Capture(FrameworkElement element, string name, int width)
        {
            element.UpdateLayout();
            foreach (int percent in new[] { 100, 150, 200 })
            {
                double scale = percent / 100d;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale),
                    (int)Math.Ceiling(element.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
                bitmap.Render(element);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(_root, $"{name}-{width}-{percent}.png"));
                png.Save(file);
                Check(file.Length > 1024, $"Render {name} {width} at {percent}%");
            }
        }
        var sizes = new[] { (740,520), (1280,800), (1920,1080) };
        foreach (var (w,h) in sizes)
        {
            window.Width = w; window.Height = h; Wait(180);
            Check(library.YearFilter.IsVisible && library.QualityFilter.IsVisible &&
                library.YearFilter.ActualWidth >= 130 && library.QualityFilter.ActualWidth >= 150 &&
                library.MediaList.ActualHeight > 85, $"Library filters and results at {w}");
            Capture(window, "library", w);
        }
        var vm = window.Vm;
        window.ShowPage("player");
        vm.OpenPaths([Path.Combine(Environment.GetEnvironmentVariable("NAVA_TEST_MEDIA_DIR")!, "h264_aac.mp4")]);
        Until(() => vm.HasMedia && vm.Duration > 0, "Layout test video starts");
        if (!vm.IsPaused) vm.PlayPause();
        var page = window.Player;
        foreach (var (w,h) in sizes)
        {
            window.Width = w; window.Height = h;
            page.TestShowControls(); Wait(350);
            Rect Bounds(FrameworkElement el) => el.TransformToAncestor(page.ControlRow)
                .TransformBounds(new Rect(0, 0, el.ActualWidth, el.ActualHeight));
            var rects = new[] { Bounds(page.LeftControls), Bounds(page.CenterControls), Bounds(page.RightControls) };
            Check(rects.All(r => r.Left >= -1 && r.Right <= page.ControlRow.ActualWidth + 1) &&
                rects.All(r => rects.All(t => t == r || Rect.Intersect(r,t).Width <= 1 || Rect.Intersect(r,t).Height <= 1)),
                $"Transport controls fit without overlap at {w}");
            Capture(Window.GetWindow(page), "player", w);
        }
        vm.Stop(); window.Close(); Wait(250);
    }

    private static void TestFileInputs(PlayerViewModel vm, string sample)
    {
        var folder = Directory.CreateDirectory(Path.Combine(_root, "edge")).FullName;
        var first = Path.Combine(folder, "a0000.mp4");
        var last = Path.Combine(folder, "z9999.mp4");
        File.Copy(sample, first, true); File.Copy(sample, last, true);
        for (int i = 1; i < 1000; i++) File.WriteAllBytes(Path.Combine(folder, $"a{i:0000}.mp4"), []);
        vm.OpenPaths([last]);
        Until(() => vm.HasMedia && vm.Playlist.Count >= 1000, "Large sibling queue is populated");
        Check(vm.Current?.Source == last && vm.Mpv.GetString("filename") == "z9999.mp4" &&
              vm.Playlist.Count(p => p.Source == last) == 1, "Explicit selection survives the 1000-file cap");
        string sub = Path.Combine(_root, "ترجمه جدید.srt");
        File.WriteAllText(sub, "1\n00:00:00,000 --> 00:00:15,000\nسلام\n");
        vm.OpenPaths([sub, first, sub]);
        Until(() => vm.HasMedia && vm.Current?.Source == first && vm.SubtitleTracks.Count == 1, "Mixed subtitle drop attaches exactly once");
        vm.AddSubtitleFile(sub); Wait(300);
        Check(vm.SubtitleTracks.Count == 1, "Repeated subtitle input selects the existing track");
        var item = vm.Current!;
        vm.PlayItem(item);
        Until(() => vm.HasMedia && vm.SubtitleTracks.Count == 1, "Subtitle returns on replay");
        var other = Path.Combine(_root, "a0000.en.srt");
        File.WriteAllText(other, "1\n00:00:00,000 --> 00:00:15,000\nEnglish\n");
        vm.OpenPaths([first, other, sub]);
        Until(() => vm.HasMedia && vm.SubtitleTracks.Count == 2, "Two explicitly supplied languages are both available");
        vm.OpenPaths([first, last, other]);
        Until(() => vm.HasMedia && vm.Current?.Source == first && vm.SubtitleTracks.Count == 1 &&
            vm.Playlist.Count == 2, "A language-suffixed subtitle matches only its movie");
        vm.OpenPaths([last]);
        vm.OpenPaths([first, last]);
        Wait(450);
        Check(vm.Current?.Source == first && vm.Playlist.Count == 2, "A stale folder scan cannot replace a newer queue");
        var bad = Path.Combine(_root, "bad.mp4");
        File.WriteAllBytes(bad, [1,2,3]);
        bool old = SettingsService.Current.AutoPlayNext;
        try
        {
            SettingsService.Current.AutoPlayNext = false;
            vm.OpenPaths([bad, first]);
            Until(() => !string.IsNullOrEmpty(vm.ErrorText) || vm.Current?.Source == first, "Broken media reports failure");
            Wait(500);
            Check(vm.Current?.Source == bad && !string.IsNullOrEmpty(vm.ErrorText), "Disabled autoplay stays on a broken item");
            SettingsService.Current.AutoPlayNext = true;
            vm.OpenPaths([bad, first]);
            Until(() => vm.Current?.Source == first && vm.HasMedia, "Enabled autoplay skips a failed item");
        }
        finally { SettingsService.Current.AutoPlayNext = old; }
    }

    private static void TestWindows()
    {
        var window = new MainWindow(); window.Show(); Wait(900);
        window.ShowPage("home"); Shot(window, "home-wide");
        window.Width = 740; window.Height = 520; Wait(200); Shot(window, "home-compact");
        window.Width = 1280; window.Height = 800;
        window.ShowPage("settings"); Wait(400);
        var settingsPage = (SettingsPage)((ContentControl)window.FindName("SettingsHost")).Content;
        TestUpdates(settingsPage, window);
        settingsPage.ReportProblem.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Wait(100);
        Check(SettingsPage.LastReportUrl is { } report && report.StartsWith(ProblemReport.NewIssue + "?template=bug.yml", StringComparison.Ordinal)
              && report.Contains("&version=" + AppUpdate.Current, StringComparison.Ordinal) && settingsPage.ReportStatus.Visibility == Visibility.Visible,
            "Report a problem opens the bug form with the version filled in");
        TestWelcome(window);
        foreach (var page in new[] { "home", "settings", "library", "music" }) { window.ShowPage(page); Wait(300); CheckButtonNames(window, page); }
        Check(settingsPage.HeliumMain.IsChecked == true && settingsPage.HeliumOff.IsChecked != true && settingsPage.HeliumAssist.IsChecked != true,
            "Settings show Helium as the main translator by default");
        window.ShowPage("settings"); Wait(400);
        settingsPage.HeliumAssist.BringIntoView(new Rect(0, -200, 1, 400)); Wait(300); Shot(window, "settings-helium");
        TestSettingsIndex(settingsPage, window);
        TestSkins(window);
        window.ShowPage("library"); Wait(200); Shot(window, "library-wide");
        var library = (MediaLibraryPage)((ContentControl)window.FindName("LibraryHost")).Content;
        Check(library.Gallery.IsVisible && library.ViewMode.SelectedIndex == 2, "A new library opens with its posters");
        library.ViewMode.SelectedIndex = 0; Wait(150);
        var mediaList = (DataGrid)library.FindName("MediaList");
        Check(mediaList.Items.Count == 2, "Library page displays indexed films");
        mediaList.SelectedIndex = 0; Wait(100);
        Check(((TextBlock)library.FindName("SeriesSummary")).Text.Contains(L.En ? " 1 episodes missing" : "۱"), "Series view reports the missing episode");
        window.Width = 740; window.Height = 520; Shot(window, "library-compact");
        Check(mediaList.ActualHeight > 135, "Compact library retains a usable media list");
        library.FiltersButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Wait(120); Shot(window, "library-filters");
        Check(library.YearFilter.ActualWidth >= 130 && library.QualityFilter.ActualWidth >= 150, "Year and quality text have room in both languages");
        library.FiltersButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        library.ViewMode.SelectedIndex = 2; Wait(240); Shot(window, "library-posters");
        Check(library.Gallery.IsVisible && library.Gallery.Items.Count > 0, "Poster view uses filtered library results");
        library.ViewMode.SelectedIndex = 1; Wait(150);
        Check(library.Gallery.IsVisible && library.Gallery.Items.Count > 0, "Grid view renders the same catalog");
        library.ViewMode.SelectedIndex = 0;
        window.Width = 1280; window.Height = 800; window.ShowPage("music"); Shot(window, "music");
        var music = (MediaLibraryPage)((ContentControl)window.FindName("MusicHost")).Content;
        var musicList = (DataGrid)music.FindName("MediaList");
        Check(musicList.Items.Count == 4, "Music page isolates audio files"); musicList.SelectedIndex = 1; Shot(window, "music-selected");
        var names = new[] { "Title", "Entry.Artist", "Entry.Album" }.SelectMany(path => musicList.Items.Cast<object>().Select(song =>
            musicList.Columns.OfType<DataGridTextColumn>().Single(c => ((System.Windows.Data.Binding)c.Binding).Path.Path == path).GetCellContent(song) as TextBlock)).ToList();
        Check(names.Count(n => n?.Text.Length > 0) >= musicList.Items.Count && names.All(n => n is { TextTrimming: TextTrimming.CharacterEllipsis }
                && (n.Text.Length == 0 || n.FlowDirection == (MainWindow.StartsRtl(n.Text) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight))),
            "Names in the song table are read in their own direction and end in … when too long: " + string.Join(" | ", names.Select(n => n == null ? "none" : $"{n.Text} {n.FlowDirection} {n.TextTrimming}")));
        music.ViewMode.SelectedIndex = 2; Wait(220); Shot(window, "music-albums");
        Check(music.Gallery.Items.Count > 0 && music.MusicQueue.IsVisible, "Albums and queue available on the music page");
        music.ViewMode.SelectedIndex = 0;
        var vm = window.Vm;
        vm.Playlist.ReplaceWith(new[] { PlaylistItem.FromUrl("https://example.com/a", "A"), PlaylistItem.FromUrl("https://example.com/a", "A copy"), PlaylistItem.FromUrl("https://example.com/b", "B") });
        Check(vm.RemoveQueueDuplicates() == 1 && vm.Playlist.Count == 2, "Queue removes duplicate sources");
        vm.Playlist.Add(PlaylistItem.FromUrl("https://youtu.be/AbCdEfG1234")); vm.Playlist.Add(PlaylistItem.FromUrl("https://youtu.be/abcdefg1234"));
        Check(vm.RemoveQueueDuplicates() == 0 && vm.Playlist.Count == 4, "Queue preserves distinct case-sensitive online video IDs");
        vm.Playlist.RemoveAt(3); vm.Playlist.RemoveAt(2);
        var queue = Path.Combine(_root, "queue.m3u8"); vm.SavePlaylistM3u(queue); vm.ImportQueue(queue);
        Check(vm.Playlist.Count == 2 && vm.Playlist[0].Title == "A" && !vm.HasMedia, "M3U queue round trip does not autoplay");
        vm.SortQueue();
        var subtitle = new SubtitleEditorWindow(window); subtitle.Show(); Wait(200); Shot(subtitle, "subtitle-editor"); subtitle.Close();
        var storage = new LibraryStorageWindow(window); storage.Show(); Shot(storage, "storage"); storage.Close();
        var fixtures = Environment.GetEnvironmentVariable("NAVA_TEST_MEDIA_DIR") ?? Path.Combine(AppContext.BaseDirectory, "../../../../../../test-media");
        var sample = Path.GetFullPath(Path.Combine(fixtures, "h264_aac.mp4"));
        if (!File.Exists(sample)) throw new FileNotFoundException(@"Test clips are missing: run tests\make-test-media.ps1 or set NAVA_TEST_MEDIA_DIR.", sample);
        window.ShowPage("player"); vm.OpenPaths(new[] { sample });
        Until(() => vm.HasMedia && vm.Duration > 0, "Local H.264 playback starts");
        Wait(400);
        foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible && w.GetType().Name == "PlayerOverlayWindow"))
            CheckButtonNames(w, "the player controls");
        vm.Seek(4, false); vm.Seek(8, false); vm.Seek(12, true); Wait(600);
        Check(vm.Position >= Math.Min(11, vm.Duration - 1), "Rapid seeking lands on the final requested position");
        var cues = new List<SubtitleCue> { new(0, 20, "زیرنویس ویرایش‌شده") };
        Pump(vm.ApplyEditedSubtitlesAsync(sample, cues));
        Until(() => vm.SubtitleTracks.Any(t => t.Title?.Contains(L.T("ویرایش", "Edited")) == true), "Edited subtitle applied as a separate track", 10000);
        var loadedEditor = new SubtitleEditorWindow(window); loadedEditor.Show(); Wait(300); Shot(loadedEditor, "subtitle-loaded"); loadedEditor.Close();
        TestMediaModes(window, vm);
        TestPlaybackRecovery(vm);
        TestSubtitleSwitch(vm, sample);
        foreach (var file in new[] { "av1_10bit.mp4", "hevc10_ac3.mkv" })
        {
            var source = Path.Combine(Path.GetDirectoryName(sample)!, file);
            vm.PlayCatalog(new[] { source });
            Until(() => vm.HasMedia && !vm.IsResolving && vm.Current?.Source == source && vm.Duration > 0, "Playback starts for " + file);
            Wait(300); Check(string.IsNullOrEmpty(vm.ErrorText), "No decoder error for " + file);
        }
        TestLiveUpscale(window, Path.Combine(Path.GetDirectoryName(sample)!, "av1_10bit.mp4"));
        // the picture-quality checks are done: without a GPU, the rest plays at the light level so that it keeps up
        if (NoGpu) { vm.LiveUpscale = false; vm.PictureQuality = "eco"; }
        TestCadencePlayback(vm, Path.Combine(Path.GetDirectoryName(sample)!, "telecine-ntsc.mp4"));
        TestFileInputs(vm, sample);
        TestTv(window, sample);
        var wavePath = Path.Combine(_root, "audio-test.wav");
        using (var wav = new BinaryWriter(File.Create(wavePath)))
        {
            const int bytes = 8000 * 2 * 20;
            wav.Write("RIFF"u8); wav.Write(bytes + 36); wav.Write("WAVEfmt "u8); wav.Write(16); wav.Write((short)1); wav.Write((short)1); wav.Write(8000); wav.Write(16000); wav.Write((short)2); wav.Write((short)16); wav.Write("data"u8); wav.Write(bytes); wav.Write(new byte[bytes]);
        }
        vm.PlayCatalog(new[] { wavePath }); Until(() => vm.HasMedia && !vm.IsResolving && vm.IsAudioOnly, "Dedicated audio playback mode starts");
        window.ShowPage("player"); Wait(200); vm.Stop(); Wait(400);
        foreach (var (w, h) in new[] { (1280, 800), (740, 520) })
        {
            window.Width = w; window.Height = h; Wait(300);
            Check(vm.Playlist.Count > 0 && window.Player.TestEmptyClearance() >= 0, $"After Stop the empty player page stays above the bar at {w}x{h}");
        }
        Check(vm.ShowsPlay && (window.Player.FindName("PlayButton") as Button)?.Content as string == NavaPlayer.Controls.Glyphs.Play, "After Stop the main button offers Play");
        Until(() => vm.Position == 0 && vm.Duration == 0, "After Stop the clock is back at zero");
        var guideStart = DateTime.Today;
        Check(Math.Abs(NavaPlayer.Controls.GuideRowView.X(600, guideStart.AddMinutes(30), guideStart, 2) - (L.En ? 60 : 540)) < 0.01, "Time in the TV guide runs in the reading direction");
        Check(NavaPlayer.Controls.Bidi.StartEdge(rtl: !L.En) == TextAlignment.Left && NavaPlayer.Controls.Bidi.StartEdge(rtl: L.En) == TextAlignment.Right, "Titles of either direction stay on the interface's start edge");
        vm.ClearPlaylist(); vm.ImportQueue(queue); window.Close(); Wait(300);
        Check(File.Exists(AppPaths.PlaylistFile), "Queue saved on shutdown");
        foreach (var file in new[] { AppPaths.PlaylistFile, AppPaths.HistoryFile, AppPaths.SettingsFile,
            Path.Combine(AppPaths.DataDir, "media-catalog.json"), Path.Combine(AppPaths.DataDir, "media-progress.json") })
            Check(File.ReadAllBytes(file).AsSpan().StartsWith("Nava.DPAPI.1"u8) && PrivateStore.Read(file).Length > 0,
                "Private data encrypted on disk: " + Path.GetFileName(file));
    }
    private static void TestPrivacy()
    {
        SettingsService.Load();
        Check(!SettingsService.Current.YouTubeUseCookies && !SettingsService.Current.MediaRecognition &&
            !SettingsService.Current.OnlineSubtitles && !SettingsService.Current.TranslateEnabled, "New profiles require opt-in for automatic content sharing");
        Check(!SettingsService.Current.ShowRecentFilesOnTaskbar, "Taskbar history is opt-in");
        var path = Path.Combine(_root, "private.txt");
        const string marker = "private-test-marker-8176";
        File.WriteAllText(path, marker);
        Check(PrivateStore.Read(path) == marker && !File.ReadAllText(path).Contains(marker) &&
            PrivateStore.Read(path) == marker, "Legacy state upgrades and decrypts under the Windows user");
        var damaged = File.ReadAllBytes(path);
        damaged[^1] ^= 1;
        File.WriteAllBytes(path, damaged);
        bool refused = false;
        try { PrivateStore.Read(path); } catch (InvalidDataException) { refused = true; }
        Check(refused, "Damaged private state rejected");
        var kept = Directory.GetFiles(_root, "private.unreadable-*.txt");
        Check(!File.Exists(path) && kept.Length == 1 && File.ReadAllBytes(kept[0]).SequenceEqual(damaged), "Unreadable private state kept aside byte for byte");
        PrivateStore.Write(path, "fresh");
        Check(PrivateStore.Read(path) == "fresh", "Saving continues after unreadable private state");
        var settings = SettingsService.Current;
        settings.ProxyUrl = "http://user:" + marker + "@example.invalid";
        settings.GeminiApiKey = marker;
        settings.YouTubeUseCookies = true;
        SettingsService.SaveNow();
        SettingsService.Load();
        Check(!File.ReadAllText(AppPaths.SettingsFile).Contains(marker) && SettingsService.Current.ProxyUrl == settings.ProxyUrl &&
            SettingsService.Current.GeminiApiKey == marker, "Protected settings round trip");
        Check(!Log.Redact($"https://example.invalid/?key={marker}\nAuthorization: Bearer abc123\n{marker}").Contains(marker)
            && !Log.Redact("Cookie: user=abc123").Contains("abc123") && !Log.Redact("loadfile D:\\test\\film.mp4").Contains("film.mp4"),
            "Logs redact private links, credentials and local paths");
        Check(YouTubePage.IsYouTube("https://www.youtube.com/watch?v=abc") && !YouTubePage.IsYouTube("https://exampleyoutube.com/")
            && !YouTubePage.IsYouTube("http://youtube.com/"), "WebView accepts only HTTPS YouTube origins");
        var legacy = Path.Combine(AppPaths.DataDir, "youtube-cookies.txt");
        File.WriteAllText(legacy, marker);
        YouTubeCookies.Initialize();
        Check(!File.Exists(legacy) && !File.ReadAllText(Path.Combine(AppPaths.DataDir, "youtube-cookies.dpapi")).Contains(marker),
            "Legacy cookie jar migrated");
        var info = new System.Diagnostics.ProcessStartInfo();
        Check(YouTubeCookies.Attach(info, "https://example.invalid") == null && info.ArgumentList.Count == 0, "No cookies for other origins");
        using (var lease = YouTubeCookies.Attach(info, "https://www.youtube.com/watch?v=test"))
            Check(lease != null && File.ReadAllText(info.ArgumentList.Last()) == marker, "Isolated child jar available during use");
        Check(!File.Exists(info.ArgumentList.Last()), "Child cookie jar removed on disposal");
        int revision = YouTubeCookies.Revision;
        YouTubeCookies.Clear();
        YouTubeCookies.StoreExport(marker, revision);
        Check(YouTubeCookies.Attach(info, "https://www.youtube.com/") == null, "Sign-out invalidates pending cookie exports");
        Check(RemoteService.Key.Length == 43 && RemotePage.Page.Contains("X-Nava-Key") &&
            !RemotePage.Page.Contains("localStorage.setItem") && !RemotePage.Page.Contains("encodeURIComponent(key"), "Phone secret stays out of persistent browser storage and request URLs");
        Check(QrCode.Encode("http://192.168.111.111:65535/#k=" + RemoteService.Key).Size > 0, "Pairing link fits the QR encoder");
        SettingsService.Current.GeminiApiKey = "";
        SettingsService.Current.ProxyUrl = "";
        SettingsService.Current.YouTubeUseCookies = false;
        SettingsService.SaveNow();
    }

    /// <summary>Saved data that cannot be read must never stop later changes from being saved (2.1.2 lost them).</summary>
    private static void TestStorageRecovery()
    {
        PrivateStore.TakeNotices();
        string Aside(string name) => Directory.GetFiles(AppPaths.DataDir, Path.GetFileNameWithoutExtension(name) + ".unreadable-*" + Path.GetExtension(name)).SingleOrDefault() ?? "";

        // a file another Windows account (or another PC) encrypted
        var foreign = Path.Combine(AppPaths.DataDir, "check-foreign.json");
        var garbage = "Nava.DPAPI.1\n"u8.ToArray().Concat(Enumerable.Range(0, 300).Select(i => (byte)(i * 7))).ToArray();
        File.WriteAllBytes(foreign, garbage);
        bool threw = false;
        try { PrivateStore.ReadJson<List<int>>(foreign); } catch (InvalidDataException) { threw = true; }
        Check(threw && !File.Exists(foreign) && File.ReadAllBytes(Aside("check-foreign.json")).SequenceEqual(garbage),
            "Undecryptable data is set aside byte for byte, not deleted");
        PrivateStore.Write(foreign, "[1,2]");
        Check(PrivateStore.ReadJson<List<int>>(foreign)!.Sum() == 3, "Changes are saved again after unreadable data");
        var notices = PrivateStore.TakeNotices();
        Check(notices.Count == 1 && notices[0].File == "check-foreign.json" && notices[0].SetAside, "User is told once that data was set aside");

        // decrypts but is not valid JSON
        var broken = Path.Combine(AppPaths.DataDir, "check-broken.json");
        PrivateStore.Write(broken, "{ not json");
        threw = false;
        try { PrivateStore.ReadJson<List<int>>(broken); } catch (InvalidDataException) { threw = true; }
        Check(threw && !File.Exists(broken) && Aside("check-broken.json").Length > 0, "Damaged JSON is set aside too");

        // in use by another program: left untouched, never replaced this session
        var busy = Path.Combine(AppPaths.DataDir, "check-busy.json");
        PrivateStore.Write(busy, "[7]");
        var before = File.ReadAllBytes(busy);
        using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            threw = false;
            try { PrivateStore.Read(busy); } catch (IOException) { threw = true; }
            Check(threw, "A busy file is reported, not read as empty");
        }
        threw = false;
        try { PrivateStore.Write(busy, "[]"); } catch (IOException) { threw = true; }
        Check(threw && File.ReadAllBytes(busy).SequenceEqual(before), "A busy file is never overwritten with empty data");
        notices = PrivateStore.TakeNotices();
        Check(notices.Any(n => n.File == "check-busy.json" && !n.SetAside), "User is told when data could not be opened");

        // a full disk: the user is told once, the old file stays, and saving goes on as soon as there is room
        var full = Path.Combine(AppPaths.DataDir, "check-full.json");
        PrivateStore.Write(full, "[5]");
        PrivateStore.BeforeWrite = () => throw new IOException("There is not enough space on the disk.", unchecked((int)0x80070070));
        int failed = 0;
        for (int i = 0; i < 3; i++) try { PrivateStore.Write(full, "[6]"); } catch (IOException) { failed++; }
        PrivateStore.BeforeWrite = null;
        notices = PrivateStore.TakeNotices();
        Check(failed == 3 && notices.Count == 1 && notices[0].DiskFull && PrivateStore.Read(full) == "[5]"
            && Directory.GetFiles(AppPaths.DataDir, "check-full.json.*.tmp").Length == 0,
            "A full disk is reported once and the saved data stays as it was");
        PrivateStore.Write(full, "[6]");
        Check(PrivateStore.Read(full) == "[6]", "Saving goes on when there is room again");

        // caches are rebuilt silently
        var cache = Path.Combine(AppPaths.SubtitleCacheDir, "check-cache.json");
        File.WriteAllBytes(cache, garbage);
        try { PrivateStore.Read(cache); } catch (InvalidDataException) { }
        Check(!File.Exists(cache) && PrivateStore.TakeNotices().Count == 0, "Unreadable caches are dropped without bothering the user");

        // the reported bug: one key this PC cannot decrypt stopped every later setting from being saved
        var s = SettingsService.Current;
        string skin = s.Skin;
        s.GeminiApiKey = "";
        s.GeminiApiKeyProtected = Convert.ToBase64String(Enumerable.Range(0, 64).Select(i => (byte)i).ToArray());
        string foreignCipher = s.GeminiApiKeyProtected;
        PrivateStore.Write(AppPaths.SettingsFile, System.Text.Json.JsonSerializer.Serialize(s, new System.Text.Json.JsonSerializerOptions { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals }));
        SettingsService.Load();
        Check(SettingsService.Current.GeminiApiKey == "" && UnreadableCredentials.Labels.Contains("Gemini") && !SettingsService.SavingSuspended,
            "An unreadable key does not suspend saving");
        SettingsService.Current.Skin = "ocean";
        SettingsService.SaveNow();
        SettingsService.Load();
        Check(SettingsService.Current.Skin == "ocean", "Settings changed after an unreadable key survive a restart");
        Check(SettingsService.Current.GeminiApiKeyProtected == foreignCipher, "The unreadable key is kept for the PC that can read it");
        SettingsService.Current.GeminiApiKey = "new-key-1234";
        SettingsService.SaveNow();
        SettingsService.Load();
        Check(SettingsService.Current.GeminiApiKey == "new-key-1234" && UnreadableCredentials.Labels.Count == 0, "Entering the key again replaces the unreadable one");

        // a save still waiting when the settings are loaded again must not put the old file back
        SettingsService.Save();
        File.WriteAllBytes(AppPaths.SettingsFile, garbage);
        SettingsService.Load();
        Thread.Sleep(700);
        Check(!File.Exists(AppPaths.SettingsFile), "A save from before a reload does not bring the settings file back");
        File.Delete(Aside("settings.json"));

        // a settings file this account cannot read at all
        File.WriteAllBytes(AppPaths.SettingsFile, garbage);
        SettingsService.Load();
        Check(!SettingsService.SavingSuspended && SettingsService.IsFirstRun && File.Exists(Aside("settings.json"))
            && !SettingsService.Current.TranslateEnabled && !SettingsService.Current.MediaRecognition,
            "Unreadable settings start fresh (online features off) and are kept aside");
        SettingsService.Current.Skin = "ocean";
        SettingsService.SaveNow();
        SettingsService.Load();
        Check(SettingsService.Current.Skin == "ocean" && !SettingsService.IsFirstRun, "Settings save normally after a fresh start");
        Check(PrivateStore.TakeNotices().Any(n => n.File == "settings.json" && n.SetAside), "User is told the old settings were set aside");

        SettingsService.Current.Skin = skin;
        SettingsService.Current.GeminiApiKey = "";
        SettingsService.SaveNow();
        foreach (var f in Directory.GetFiles(AppPaths.DataDir, "*.unreadable-*").Concat(Directory.GetFiles(AppPaths.DataDir, "check-*.json")))
            File.Delete(f);
    }

    private static void TestPlaybackGuard()
    {
        var guard = new AvSyncGuard();
        Check(!Enumerable.Range(0, 24).Any(i => guard.Sample(i % 2 == 0 ? 0.3 : -0.3, i * 500)),
            "Alternating jitter never changes the master clock");
        guard.Reset();
        Check(!Enumerable.Range(0, 20).Any(i => guard.Sample(0.12, i * 500)), "Small A/V offsets do not trigger recovery");
        Check(!Enumerable.Range(0, 4).Any(i => guard.Sample(-0.2, 10000 + i * 500)) &&
            !guard.Sample(null, 12000) && !guard.Sample(double.NaN, 12500) && !guard.Sample(-0.2, 13000),
            "Missing or invalid A/V measurements interrupt consecutive drift");
        Check(!Enumerable.Range(0, 3).Any(i => guard.Sample(-0.2, 13500 + i * 500)) &&
            !guard.Sample(-0.2, 17500), "A monitoring gap invalidates old sync samples");
        Check(!Enumerable.Range(0, 3).Any(i => guard.Sample(-0.2, 18000 + i * 500)) &&
            guard.Sample(-0.2, 19500), "Two seconds of sustained drift trigger recovery");
        guard.Reset();
        Check(!guard.Sample(-0.2, 20000), "Changing playback state clears drift history");

        using var player = new MpvPlayer(Dispatcher.CurrentDispatcher);
        player.SetOption("config", "no");
        player.SetOption("idle", "yes");
        player.Initialize();
        int stale = 0;
        player.PropertyChanged += (_, _) => stale++;
        player.Observe("pause", NavaPlayer.Interop.MpvNative.Format.Flag);
        using var started = new CountdownEvent(3);
        var readers = Enumerable.Range(0, 3).Select(_ => Task.Run(() =>
        {
            started.Signal();
            while (player.GetString("mpv-version") != null)
            {
                player.GetFlag("pause");
                player.GetDouble("speed");
                player.GetLong("playlist-count");
            }
        })).ToArray();
        Check(started.Wait(5000), "Concurrent native readers started");
        Thread.Sleep(40); // let the initial property notification queue without pumping the dispatcher
        Parallel.Invoke(player.Dispose, player.Dispose);
        Pump(Task.WhenAll(readers), 5000);
        Wait(80);
        Check(stale == 0 && player.Handle == IntPtr.Zero && player.Command("stop") < 0 &&
            !player.SetString("pause", "yes") && player.GetFlag("pause") == null,
            "Concurrent shutdown retires native reads and queued UI callbacks");
        using var unused = new MpvPlayer(Dispatcher.CurrentDispatcher);
        unused.Dispose();
        Check(unused.Handle == IntPtr.Zero, "Dispose before initialization is safe");
    }

    private static void TestMediaModes(MainWindow window, PlayerViewModel vm)
    {
        Check(PlayerViewModel.InAudioBand(3900, 8000) && !PlayerViewModel.InAudioBand(4000, 8000)
            && !PlayerViewModel.InAudioBand(9000, 8000), "Low-rate audio excludes bands at and above Nyquist");
        Check(PlayerViewModel.SelectToneCurve(false, true, "high") == "spline"
            && PlayerViewModel.SelectToneCurve(false, true, "eco") == "bt.2390"
            && PlayerViewModel.SelectToneCurve(false, true, "min") == "auto"
            && PlayerViewModel.SelectToneCurve(false, false, "high") == "auto"
            && PlayerViewModel.SelectToneCurve(true, false, "high") == "bt.2446a", "HDR mapping, native output and expansion have independent paths");
        var page = window.Player;
        var drawer = page.DrawerContent;
        var audio = (vm.DialogueBoost, vm.LoudnessMode);
        var picture = (vm.PictureQuality, vm.PictureDetail);
        double gain = vm.EqBands[4].Gain;
        Check(Seconds(vm.Mpv.GetString("audio-buffer")) == 1, "A film keeps a second of sound ready, so a busy start can't cut it");
        vm.EqBands[4].Gain = 4;
        Check(Seconds(vm.Mpv.GetString("audio-buffer")) == 0.2, "While an equalizer slider moves, its change is heard at once");
        static double Seconds(string? s) => double.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1;
        page.OpenDrawer("audio"); Wait(350);
        var peer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(drawer.AudioNight);
        Check(peer?.GetAutomationId() == "AudioNight" && peer.GetName() == L.T("شب", "Night"), "Audio mode exposes its localized name and stable automation ID");
        Check(page.HandleKey(System.Windows.Input.Key.D3, System.Windows.Input.ModifierKeys.Alt)
            && drawer.AudioNight.IsChecked == true, "Mode shortcut reaches the non-activating overlay");
        Wait(650);
        Shot(Window.GetWindow(drawer), "modes-audio");
        string af = vm.Mpv.GetString("af") ?? "";
        Check(af.Contains("precision=f64") && af.Contains("latency=1") && af.IndexOf("loudnorm") > af.IndexOf("precision=f64")
            && af.IndexOf("alimiter") > af.IndexOf("loudnorm") && af.IndexOf("alimiter") == af.LastIndexOf("alimiter"),
            "One latency-compensated limiter follows EQ and leveling in mpv");
        drawer.UndoAudio.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check((vm.DialogueBoost, vm.LoudnessMode) == audio && vm.EqBands[4].Gain == 4, "Undo restores audio mode and preserves manual EQ");
        vm.EqBands[4].Gain = gain;
        page.OpenDrawer("video");
        // what Cinema asks for, without the frame-time guard (a machine without a GPU, such as a CI runner,
        // drops frames and the guard correctly lightens the scalers)
        bool adaptive = vm.Adaptive; vm.Adaptive = false;
        drawer.VideoCinema.IsChecked = true;
        Until(() => vm.Mpv.GetString("dscale") == "lanczos" && vm.Mpv.GetString("linear-downscaling") == "yes", "Cinema activates linear-light SDR downscaling");
        vm.Adaptive = adaptive;
        Shot(Window.GetWindow(drawer), "modes-video");
        drawer.PictureControls.SelectedIndex = 2;
        Wait(100);
        var modes = drawer.Anime4KPanel.Children.OfType<RadioButton>().ToList();
        Check(modes.Count == 7 && modes.All(b => b.ToolTip is string { Length: > 0 and < 64 }),
            "All anime presets have concise on-demand help");
        drawer.Anime4KPanel.BringIntoView(new Rect(0, -60, 300, 240));
        Shot(Window.GetWindow(drawer), "anime-compact");
        var help = drawer.AnimeHelp;
        help.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
            { RoutedEvent = UIElement.MouseEnterEvent });
        Wait(120);
        Check(help.Showing && help.Tip.ActualHeight > 50 && help.Explanation.Contains("ArtCNN"),
            "Anime hover opens a wrapped contextual help window");
        Shot(help.Tip, "anime-help");
        help.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0)
            { RoutedEvent = UIElement.MouseLeaveEvent });
        Check(!help.Showing, "Leaving the help circle dismisses hover help");
        Check(page.HandleKey(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.None) && drawer.Help433.Showing,
            "Tab reaches help in the active non-activating drawer");
        Check(page.HandleKey(System.Windows.Input.Key.Tab, System.Windows.Input.ModifierKeys.Shift) && drawer.Help584.Showing && !drawer.Help433.Showing,
            "Shift+Tab wraps to the last visible topic");
        Check(page.HandleKey(System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None)
            && !drawer.Help584.Showing && drawer.PaneVideo.IsVisible, "Escape dismisses help before closing the panel");
        drawer.PaneVideo.ScrollToTop();
        page.HandleKey(System.Windows.Input.Key.Back, System.Windows.Input.ModifierKeys.Alt);
        Check((vm.PictureQuality, vm.PictureDetail) == picture, "Picture undo is independent from sound");
        page.CloseDrawer();
        window.Width = 740; window.Height = 520;
        // the overlay re-fits its controls after a layout pass; a CPU-only runner needs longer than a fixed wait
        bool CompactFits() => page.MoreControls.IsVisible && page.TechnicalLine.Visibility == Visibility.Collapsed &&
            page.RightControls.ActualWidth + page.LeftControls.ActualWidth <= page.ControlRow.ActualWidth;
        var fitWatch = System.Diagnostics.Stopwatch.StartNew();
        while (!CompactFits() && fitWatch.ElapsedMilliseconds < (NoGpu ? 15000 : 5000)) Wait(50);
        Check(CompactFits(), "Compact transport keeps essential actions and removes clipped diagnostics" + (CompactFits() ? "" :
            $" (more={page.MoreControls.IsVisible} tech={page.TechnicalLine.Visibility} left={page.LeftControls.ActualWidth:0} right={page.RightControls.ActualWidth:0} row={page.ControlRow.ActualWidth:0})"));
        Shot(Window.GetWindow(page), "player-compact");
        var timelinePeer = System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(page.SeekBar);
        Check(timelinePeer?.GetPattern(System.Windows.Automation.Peers.PatternInterface.RangeValue) is
            System.Windows.Automation.Provider.IRangeValueProvider { Maximum: > 0 }, "Playback timeline exposes a readable range");
        window.Width = 1280; window.Height = 800; Wait(300);
    }

    private static void TestPlaybackRecovery(PlayerViewModel vm)
    {
        var mpv = vm.Mpv;
        Until(() => mpv.GetFlag("vo-configured") == true && mpv.GetLong("current-tracks/audio/id") is > 0 &&
            vm.VideoTracks.Any(t => t.IsSelected) && vm.AudioTracks.Any(t => t.IsSelected),
            "Renderer and audio track ready for recovery tests");
        var audio = vm.AudioTracks.Single(t => t.IsSelected);
        var video = vm.VideoTracks.Single(t => t.IsSelected);
        Check(mpv.GetFlag("audio-fallback-to-null") == true, "Clock survives loss of all audio endpoints");
        const string audioFailure = "Could not open/initialize audio device";
        vm.TestMpvLog("cplayer", audioFailure);
        Wait(100);
        vm.SetAudioTrack(null);
        vm.TestMpvLog("cplayer", audioFailure);
        Wait(750);
        Check(mpv.GetLong("current-tracks/audio/id") == null, "A queued output repair respects Audio off");
        vm.SetAudioTrack(audio);
        Until(() => mpv.GetLong("current-tracks/audio/id") == audio.Id, "User can re-enable audio");
        mpv.SetString("aid", "no"); // reproduce a dropped track without an Audio off selection
        for (int i = 0; i < 10; i++) vm.TestMpvLog("cplayer", audioFailure);
        Until(() => mpv.GetLong("current-tracks/audio/id") == audio.Id,
            "A burst of audio failures restores the selected track", 5000);
        var smooth = vm.SmoothMotion;
        var auto = vm.SmoothMotionAuto;
        var delay = mpv.GetDouble("audio-delay") ?? 0;
        vm.SmoothMotionAuto = false;
        vm.SmoothMotion = true;
        mpv.SetDouble("audio-delay", 0.25);
        Wait(250);
        Check(mpv.GetString("video-sync") == "display-resample", "Smooth motion starts on the display clock");
        for (int i = 0; i <= 4; i++) vm.WatchSync(0.25, i * 500);
        Check(mpv.GetString("video-sync") == "audio" && mpv.GetFlag("interpolation") == false &&
            mpv.GetDouble("audio-delay") == 0.25 && vm.SmoothMotion && SettingsService.Current.SmoothMotion,
            "A/V fallback preserves manual delay and the saved motion preference");
        vm.SmoothMotion = false; vm.SmoothMotion = true;
        Check(mpv.GetString("video-sync") == "display-resample", "Explicit motion selection overrides timing recovery");
        vm.SmoothMotion = smooth; vm.SmoothMotionAuto = auto;
        mpv.SetDouble("audio-delay", delay);
        Wait(250);
        vm.TestMpvLog("cplayer", "Could not initialize video chain");
        Wait(150);
        Check(!vm.IsRecoveringVideo, "A delayed video error cannot interrupt an already healthy renderer");
        mpv.SetString("vid", "no");
        Until(() => mpv.GetFlag("vo-configured") != true && mpv.GetLong("current-tracks/video/id") == null,
            "Simulated loss releases the actual mpv renderer");
        vm.TestMpvLog("cplayer", "Could not initialize video chain");
        Until(() => vm.IsRecoveringVideo, "Video recovery starts after track loss", 3500);
        Until(() => !vm.IsRecoveringVideo && mpv.GetFlag("vo-configured") == true &&
            mpv.GetLong("current-tracks/video/id") == video.Id && mpv.GetLong("current-tracks/audio/id") == audio.Id &&
            !vm.IsAudioOnly, "Renderer is rebuilt with the previous video and audio tracks", 9500);

        mpv.SetString("vid", "no");
        Until(() => mpv.GetFlag("vo-configured") != true, "Output loss can precede the driver notification");
        vm.TestMpvLog("vo/gpu-next/d3d11", "DXGI_ERROR_DEVICE_RESET");
        Until(() => vm.IsRecoveringVideo, "Late device reset starts a repair without a second error log", 3000);
        vm.Stop();
        Wait(1350);
        Check(!vm.HasMedia && !vm.IsRecoveringVideo && mpv.GetLong("current-tracks/video/id") == null,
            "Stop cancels pending video recovery before the next file");
    }

    private static void TestLiveUpscale(MainWindow window, string file)
    {
        var vm = window.Vm;
        var old = (vm.AiUpscale, vm.LiveUpscale, vm.PictureQuality, vm.FilmRestoreAuto);
        try
        {
            // restore would ask RTX/Intel VSR for this 360p file; without it this is the path AMD and older cards take
            vm.AiUpscale = false; vm.FilmRestoreAuto = false; vm.LiveUpscale = true; vm.PictureQuality = "high";
            vm.PlayCatalog(new[] { file });
            Until(() => vm.Current?.Source == file && vm.HasMedia && !vm.IsResolving && vm.Duration > 0, "360p fixture plays for live upscaling");
            Until(() => vm.LiveUpscaleActive && vm.Mpv.GetString("glsl-shaders") is { } list && list.Contains("FSRCNNX_x2_8") && list.Contains("KrigBilateral"),
                "A 360p film in a large window gets FSRCNNX and KrigBilateral without VSR", 30000);
            Until(() => vm.Mpv.GetString("vo-passes") is { } passes && passes.Contains("feature map") && passes.Contains("KrigBilateral"),
                "The renderer runs the FSRCNNX and KrigBilateral passes");
            Check(vm.TechInfo.Contains("FSRCNNX") && vm.LiveUpscaleState.Contains("FSRCNNX"), "Technical info and drawer state name the live network");
            const string folder = "D:\\films; \"new\" ${title}\\a b";
            string? during, scale = vm.Mpv.GetString("scale"), pictures = vm.Mpv.GetString("screenshot-directory");
            using (vm.Mpv.Together())
            {
                vm.Mpv.SetString("scale", "bilinear"); vm.Mpv.SetString("scale", "mitchell"); vm.Mpv.SetString("screenshot-directory", folder);
                during = vm.Mpv.GetString("scale");
            }
            Check(during == scale && vm.Mpv.GetString("scale") == "mitchell" && vm.Mpv.GetString("screenshot-directory") == folder,
                "Picture settings reach the engine in one step, paths with spaces and quotes unchanged");
            vm.Mpv.SetString("scale", scale ?? ""); vm.Mpv.SetString("screenshot-directory", pictures ?? "");
            Shot(window, "live-upscale");
            vm.PictureQuality = "eco";
            Until(() => vm.Mpv.GetString("glsl-shaders")?.Contains("ravu-lite") == true, "The light picture level switches to RAVU");
            vm.LiveUpscale = false;
            Until(() => !vm.LiveUpscaleActive && vm.Mpv.GetString("glsl-shaders") is { } l && !l.Contains("ravu-lite") && !l.Contains("KrigBilateral"),
                "Switching live upscaling off removes its shaders");
        }
        finally
        {
            (vm.AiUpscale, vm.LiveUpscale, vm.PictureQuality, vm.FilmRestoreAuto) = old;
        }
    }

    private static void TestCadencePlayback(PlayerViewModel vm, string file)
    {
        var old = (vm.NoiseMode, vm.DeblockMode, vm.AutoInterlace, vm.AutoTone, vm.FilmRestoreAuto, vm.FilmRestoreCrop);
        try
        {
            vm.NoiseMode = vm.DeblockMode = "off";
            vm.AutoInterlace = vm.AutoTone = vm.FilmRestoreAuto = vm.FilmRestoreCrop = false;
            vm.PlayCatalog(new[] { file });
            Until(() => vm.Current?.Source == file && vm.HasMedia && vm.Position is > 4 and < 8,
                "NTSC fixture plays with picture cleaning off");
            Check(vm.CleanDump().Contains("samples=0 ") && !vm.TechInfo.Contains("IVTC"),
                "Disabled picture analysis reads no frames");
            vm.AutoInterlace = true;
            Until(() => vm.TechInfo.Contains("IVTC") && vm.Mpv.GetString("vf")?.Contains("fieldmatch") == true,
                "Enabling cadence detection during playback activates inverse telecine");
            Until(() => vm.Mpv.GetDouble("estimated-vf-fps") is > 23.5 and < 24.5,
                "The corrected output runs at the film frame rate");
            vm.AutoInterlace = false;
            Until(() => vm.Mpv.GetString("vf")?.Contains("fieldmatch") != true && !vm.TechInfo.Contains("IVTC"),
                "Disabling cadence correction restores the playback filter chain");
            // Pin the budget only during this shader/status assertion. TestLightening covers load shedding.
            var adaptive = vm.Adaptive;
            try
            {
                vm.Adaptive = false;
                vm.DeblockMode = "strong";
                Until(() => vm.Mpv.GetString("glsl-shaders")?.Contains("nava-deblock-") == true &&
                vm.AiUpscaleState.Contains(L.T("کاهش آثار فشرده‌سازی", "compression artifacts")), "Native deblocking status follows the active shader");
            vm.DeblockMode = "off";
            Until(() => vm.Mpv.GetString("glsl-shaders")?.Contains("nava-deblock-") != true &&
                !vm.AiUpscaleState.Contains(L.T("کاهش آثار فشرده‌سازی", "compression artifacts")), "Disabling deblocking clears both shader and status");
            }
            finally { vm.Adaptive = adaptive; }
        }
        finally
        {
            (vm.NoiseMode, vm.DeblockMode, vm.AutoInterlace, vm.AutoTone, vm.FilmRestoreAuto, vm.FilmRestoreCrop) = old;
        }
    }

    /// <summary>The index beside the settings marks the section in view, and every row has its control.</summary>
    private static void TestSettingsIndex(SettingsPage page, MainWindow window)
    {
        window.ShowPage("settings"); Wait(200);
        var tabs = page.Sections.Children.OfType<RadioButton>().ToList();
        string? Marked() => tabs.FirstOrDefault(t => t.IsChecked == true)?.Tag as string;
        page.Scroller.ScrollToEnd(); Wait(150);
        Check(Marked() == (string)tabs[^1].Tag, "Settings index follows the page to its end");
        page.Scroller.ScrollToVerticalOffset(0); Wait(150);
        Check(Marked() == (string)tabs[0].Tag, "Settings index returns to the first section");
        string lost = "";
        foreach (var tab in tabs)
        {
            page.TestSection((string)tab.Tag); Wait(60);
            if (Marked() != (string)tab.Tag) lost += $" {tab.Tag}->{Marked()}";
        }
        Check(lost.Length == 0, "Settings index keeps the chosen section" + lost);
        page.TestSection("PlaybackCard"); Wait(150);
        var before = window.Vm.PictureQuality;
        page.PicEco.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Check(window.Vm.PictureQuality == "eco" && page.PicAuto.IsVisible, "Picture quality can be chosen in the settings");
        window.Vm.SetPictureQuality(before);
        Shot(window, "settings-playback");
        page.TestSection("LookCard"); Wait(100);
        var cards = page.SkinGallery.Children.OfType<RadioButton>().ToList();
        Check(cards.Count == ThemeService.Skins.Count && cards.All(c => c.Focusable && System.Windows.Automation.AutomationProperties.GetName(c).Length > 0)
              && cards.Count(c => c.IsChecked == true) == 1, "Skins can be chosen from the keyboard and have names");
        Shot(window, "settings-look");
    }

    /// <summary>One dark and one light skin, then Windows' high contrast in place of both.</summary>
    private static void TestSkins(MainWindow window)
    {
        string skin = SettingsService.Current.Skin;
        window.ShowPage("home"); Wait(150);
        foreach (var id in new[] { "nava", "pearl" }) { window.ApplySkin(id); Wait(150); Shot(window, "home-" + id); }
        try
        {
            ThemeService.TestHighContrast = true;
            window.ApplySkin(SettingsService.Current.Skin); Wait(150); Shot(window, "home-contrast");
            Check(ThemeService.Current.Id == "contrast" && SettingsService.Current.Skin == "pearl" &&
                  window.TryFindResource("Text") is SolidColorBrush text && text.Color == SystemColors.WindowTextColor,
                "High contrast uses the Windows colours and keeps the chosen skin for later");
        }
        finally { ThemeService.TestHighContrast = null; window.ApplySkin(skin); Wait(100); }
    }

    private static void TestTv(MainWindow window, string sample)
    {
        using var server = new LocalMediaServer(sample);
        var list = Path.Combine(_root, "test-tv.m3u");
        File.WriteAllText(list, "#EXTM3U\n#EXTINF:-1 tvg-id=\"test-a\" group-title=\"Test\",Test channel A\n" + server.Url + "\n#EXTINF:-1 tvg-id=\"test-copy\" group-title=\"Test\",Test duplicate\n" + server.Url + "\n#EXTINF:-1 tvg-id=\"test-b\" group-title=\"Test\",Test channel B\n" + server.Url + "?alt=1\n");
        var source = new IptvSource { Name = "Local test channels", Url = list };
        SettingsService.Current.IptvSources.Add(source); SettingsService.Current.IptvLastSource = source.Key;
        window.ShowPage("tv"); Wait(500);
        var tv = (LiveTvPage)((ContentControl)window.FindName("LiveTvHost")).Content;
        var channels = (ListBox)tv.FindName("ChannelList");
        Until(() => channels.Items.Count == 2, "TV hides exact duplicate stream addresses");
        Check(tv.SelRow.IsVisible == tv.SelName.Text.Length > 0 && tv.SelActions.IsVisible == tv.SelRow.IsVisible, "TV shows channel tools only beside a channel name");
        var first = ((LiveTvPage.ChannelRow)channels.Items[0]).Channel;
        var second = ((LiveTvPage.ChannelRow)channels.Items[1]).Channel;
        tv.TuneChannel(source.Key, first.Key, false);
        Until(() => window.Vm.Current?.Channel?.Key == first.Key && window.Vm.HasMedia && !window.Vm.IsResolving, "TV plays a local test stream");
        var existing = window.Vm.Playlist.ToArray();
        window.Vm.SetTvQuality(PlayerViewModel.HighestTvQuality);
        Check(window.Vm.PreferHighestTv && SettingsService.Current.IptvHighestQuality, "Highest TV quality is saved as a preference");
        tv.TuneChannel(source.Key, second.Key, false);
        Until(() => window.Vm.Current?.Channel?.Key == second.Key && !window.Vm.IsResolving, "TV tunes another channel with highest selected");
        Check(tv.SelActions.Visibility == Visibility.Visible && tv.SelName.Text.Length > 0, "TV names the chosen channel and offers its tools");
        Check(window.Vm.LockedTvTrack == PlayerViewModel.HighestTvQuality, "Highest quality follows channel changes");
        window.Vm.SetTvQuality(0);
        Check(!window.Vm.PreferHighestTv && window.Vm.LockedTvTrack == 0, "Auto TV quality clears the highest preference");
        tv.TuneChannel(source.Key, second.Key, false); tv.TuneChannel(source.Key, first.Key, false); Wait(500);
        Check(window.Vm.Current?.Channel?.Key == first.Key && ReferenceEquals(existing[0], window.Vm.Playlist[0]), "Fast channel selections coalesce without rebuilding the queue");
        Wait(3200); Shot(window, "tv-wide");
        Check(((TextBlock)tv.FindName("ChannelHealthText")).Text.Length > 0, "TV exposes active stream health");
        var record = (Button)tv.FindName("SelRecord");
        Until(() => record.IsVisible, "TV offers to record the channel that plays", 5000);
        string offer = System.Windows.Automation.AutomationProperties.GetName(record);
        record.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Wait(1200);
        string stop = System.Windows.Automation.AutomationProperties.GetName(record);
        Check(window.Vm.IsRecording && offer.Length > 0 && stop.Length > 0 && stop != offer, $"Its button starts the recording and then offers to stop it: {offer} / {stop}");
        record.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Wait(400);
        Check(!window.Vm.IsRecording && System.Windows.Automation.AutomationProperties.GetName(record) == offer, "... and the second press ends it");
        Check(((FrameworkElement)tv.FindName("Stage")).ActualWidth > ((FrameworkElement)tv.FindName("ChannelList")).ActualWidth,
            "TV preview column is larger than the channel list on desktop");
        var fold = (Button)tv.FindName("FoldGroups");
        var rail = (ColumnDefinition)tv.FindName("RailColumn");
        if (fold.IsVisible)
        {
            fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => rail.ActualWidth > 0, "TV channel groups expand", 5000);
            fold.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(() => rail.ActualWidth == 0, "TV channel groups collapse", 5000);
        }
        // A small screen (CI runners have 1024 x 768) keeps the window too narrow for the groups rail.
        else Check(rail.ActualWidth == 0 && tv.ActualWidth < 980, "A narrow TV page has no groups rail to fold");
        window.Vm.SetTvBuffer(0);
        Check(window.Vm.Mpv.GetDouble("cache-secs") == 3, "Low latency changes the current channel cache");
        window.Vm.SetTvBuffer(2);
        Check(window.Vm.Mpv.GetDouble("demuxer-readahead-secs") == 20, "Stable mode extends read-ahead");
        window.Vm.SetTvBuffer(1);
        Check(window.Vm.Mpv.GetDouble("cache-secs") == 8, "Balanced buffer restored");
        window.Width = 740; window.Height = 520; Shot(window, "tv-compact");
        Check(((FrameworkElement)tv.FindName("CompactQuality")).IsVisible, "Compact TV retains quality controls");
        Check(((FrameworkElement)tv.FindName("LivePane")).ActualWidth < window.ActualWidth, "Compact TV channel list fits the window");
        window.Width = 1280; window.Height = 800;
        window.ShowPage("player"); window.Vm.Stop();
        var resolved = PlaylistItem.FromUrl("https://example.invalid/resolved-page", "Resolved test");
        resolved.ResolvedAt = DateTime.UtcNow;
        resolved.Resolved = new ResolvedMedia { VideoUrl = server.Url, HttpChunkSize = 65536 };
        window.Vm.PlayItem(resolved);
        Until(() => window.Vm.HasMedia && !window.Vm.IsResolving && window.Vm.Current == resolved, "Resolved network playback accepts bounded HTTP request options");
        Until(() => window.Vm.Position > .25, "Bounded-request network playback advances");
        var stalled = PlaylistItem.FromUrl("https://example.invalid/adaptive", "Adaptive test");
        var high = new StreamChoice { Url = server.Url + "?stall", FormatId = "high", Height = 1080, Kbps = 4000, HasAudio = true };
        var low = new StreamChoice { Url = server.Url, FormatId = "low", Height = 480, Kbps = 600, HasAudio = true };
        stalled.ResolvedAt = DateTime.UtcNow;
        stalled.Resolved = new ResolvedMedia { VideoUrl = high.Url, VideoFormatId = high.FormatId, PlayingHeight = high.Height,
            VideoChoices = new() { low, high } };
        window.Vm.PlayItem(stalled);
        Until(() => stalled.Resolved.VideoFormatId == "low", "Sustained network starvation selects a smaller automatic stream", 45000);
        Until(() => !window.Vm.IsBuffering && !window.Vm.IsResolving && window.Vm.Position > .5,
            "Playback resumes on the local alternative after network starvation");
        window.Vm.SetVideoChoice("low");
        Check(stalled.MaxHeight == 480, "Explicitly choosing the current format pins the viewer's quality");
        window.Vm.Stop(); Wait(400);
        var silent = PlaylistItem.FromUrl(server.Url + "?silent", "Silent connection");
        window.Vm.PlayItem(silent);
        Until(() => window.Vm.HasMedia && !window.Vm.IsResolving && window.Vm.Current == silent, "A link opens before its connection goes silent");
        Until(() => window.Vm.IsReconnecting, "A silent connection is noticed", 60000);
        double stopped = window.Vm.Position;
        Until(() => !window.Vm.IsReconnecting && !window.Vm.IsResolving && !window.Vm.IsBuffering && window.Vm.Position > stopped + 1,
            "Playback goes on from the same moment over a new connection", 30000);
        Check(stopped > 0 && window.Vm.ErrorText.Length == 0, "A silent connection shows no error");
        window.Vm.Stop(); Wait(300);
        // A site that caps each connection below what the film needs.
        var slow = PlaylistItem.FromUrl(server.Url + "?slow", "Slow connections");
        window.Vm.PlayItem(slow, 1);
        Until(() => window.Vm.HasMedia && !window.Vm.IsResolving && window.Vm.Current == slow, "A film opens from a site with slow connections", 30000);
        server.SlowRate = new FileInfo(sample).Length / window.Vm.Duration * 0.6;
        Until(() => window.Vm.IsParallelDownload, "A connection slower than the film is noticed", 60000);
        Until(() => window.Vm.HasMedia && !window.Vm.IsResolving && !window.Vm.IsBuffering, "The film goes on over several connections", 30000);
        double resumed = window.Vm.Position;
        // Opening again decodes from the key frame before that moment, up to 8 s of film; only then is the pace measured.
        Until(() => window.Vm.Position > resumed + 1, "The picture moves again after the switch", 20000);
        double moving = window.Vm.Position;
        Until(() => window.Vm.Position > moving + 8, "Several connections keep up with the film", 14000);
        Check(window.Vm.ErrorText.Length == 0 && resumed > 5, "The switch keeps the place in the film");
        window.Vm.Stop(); Wait(300);
        LiveOutage(window, sample);
        var monitor = PlayerViewModel.MonitorText("Film", 480, 1080, 26, 6.3);
        Check(L.En ? monitor == "Film · 480p → 1080p · GPU 26% · P99 6.3 ms"
                : !monitor.Contains('·') && monitor.Contains(Fa.Num(480) + "p ← " + Fa.Num(1080) + "p"),
            "Picture monitor keeps every number with its unit");
    }

    /// <summary>A station with several feeds must come back after the connection was away for all of them.</summary>
    private static void LiveOutage(MainWindow window, string sample)
    {
        var up = new LocalMediaServer(sample);
        int port = up.Port;
        try
        {
            IptvChannel Feed(string name, int i, string id) => new() { Name = name, TvgId = id, Group = "News", Number = i + 1, Url = up.Url + "?feed=" + id + i };
            var feeds = new[] { "Station FHD", "Station HD", "Station SD" }.Select((n, i) => Feed(n, i, "news")).ToArray();
            window.Vm.PlayChannels(feeds, feeds[0]);
            Until(() => window.Vm.HasMedia && !window.Vm.IsResolving && window.Vm.Current?.Channel == feeds[0], "A station with several feeds plays");
            var playing = window.Vm.Current!;
            up.Dispose();
            window.Vm.PlayItem(playing);
            Until(() => window.Vm.IsReconnecting, "With every feed unreachable the player waits and reconnects", 30000);
            Check(window.Vm.ErrorText.Length == 0, "A lost connection is not reported as a dead channel");
            up = new LocalMediaServer(sample, port);
            Until(() => window.Vm.HasMedia && !window.Vm.IsResolving && !window.Vm.IsReconnecting && window.Vm.Current == playing,
                "The interrupted feed plays again when the connection returns", 30000);
            window.Vm.Stop(); Wait(300);
            up.Dispose();
            var dead = Feed("Dead station", 0, "dead");
            window.Vm.PlayChannels([dead], dead);
            Until(() => window.Vm.ErrorText.Length > 0, "A channel that never played still reports that it is unavailable", 30000);
            Check(!window.Vm.IsReconnecting, "An unavailable channel is not retried forever");
            window.Vm.Stop(); Wait(300);
        }
        finally { up.Dispose(); }
    }
}
