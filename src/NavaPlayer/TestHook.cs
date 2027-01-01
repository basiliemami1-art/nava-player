using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer;

/// <summary>
/// Development-only automation: when NAVA_TEST=1, commands written to %TEMP%\nava-cmd.txt are
/// executed (page switching, drawer, skins, playback) so the UI can be checked without input.
/// </summary>
internal static class TestHook
{
    private static readonly string CmdFile = Environment.GetEnvironmentVariable("NAVA_TEST_COMMAND_FILE") ?? Path.Combine(Path.GetTempPath(), "nava-cmd.txt");

    public static void Start(MainWindow w)
    {
        if (!MainWindow.IsTestMode) return;
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        t.Tick += (_, _) =>
        {
            if (!File.Exists(CmdFile)) return;
            string[] lines;
            var claimed = CmdFile + "." + Guid.NewGuid().ToString("N") + ".run";
            try { File.Move(CmdFile, claimed); } // atomic claim: each command file runs once
            catch { return; }
            for (int attempt = 0; ; attempt++) // a virus scanner may still hold the new file
            {
                try { lines = File.ReadAllLines(claimed); break; }
                catch when (attempt < 20) { Thread.Sleep(10); }
                catch { return; }
            }
            try { File.Delete(claimed); } catch { }
            foreach (var line in lines) Run(w, line.Trim());
        };
        t.Start();
    }

    private static long _ambientLast;
    private static void LogAmbient(Playback.AmbientColors c)
    {
        long now = Environment.TickCount64;
        Log.Info($"ambient: +{now - _ambientLast} ms took={Playback.AmbientSampler.LastMs:0.0} avg={c.Average} L={c.Left} R={c.Right} T={c.Top} B={c.Bottom} lit={c.Brightness:0.00}");
        _ambientLast = now;
    }

    /// <summary>"models" (ask Google's list), "whisper" (a second of silence), or an engine id: one test line through it.</summary>
    private static async Task AiTest(string which)
    {
        try
        {
            if (which == "models")
            {
                SettingsService.Current.GeminiModelsChecked = default;
                await Translation.ModelCatalog.RefreshAsync(SettingsService.Current.GeminiApiKey.Trim(), default);
                Log.Info($"aitest models: gemini={Translation.ModelCatalog.Gemini} label={Translation.ModelCatalog.GeminiLabel} gemma={string.Join(",", Translation.ModelCatalog.Gemma)} helium={Translation.ModelCatalog.Helium}");
            }
            else if (which == "whisper")
            {
                Translation.GroqSpeech.BlockedUntil = default;
                await Translation.GroqSpeech.TestAsync(default);
                Log.Info("aitest whisper: ok");
            }
            else
            {
                var engine = Translation.TextEngine.All.First(e => e.Id == which);
                engine.BlockedUntil = default;
                var fa = await Translation.GeminiTranslator.TestEngineAsync(engine, default);
                Log.Info($"aitest {which}: {fa}");
            }
        }
        catch (Exception ex) { Log.Info($"aitest {which} failed: {ex.Message}"); }
    }

    private static async Task EvalAndLog(MainWindow w, string js)
    {
        if (w.YouTube == null) return;
        var r = await w.YouTube.EvalAsync(js);
        Log.Info("yt js: " + r);
    }

    private static void Run(MainWindow w, string line)
    {
        if (line.Length == 0) return;
        var parts = line.Split(' ', 2);
        var arg = parts.Length > 1 ? parts[1] : "";
        Log.Info("test cmd: " + line);
        try
        {
            switch (parts[0])
            {
                case "page": w.ShowPage(arg); break;
                case "show":
                    var wa = SystemParameters.WorkArea;
                    w.WindowState = WindowState.Normal;
                    w.Width = wa.Width * 0.9;
                    w.Height = wa.Height * 0.9;
                    w.Left = wa.Left + (wa.Width - w.Width) / 2;
                    w.Top = wa.Top + (wa.Height - w.Height) / 2;
                    w.Activate();
                    break;
                case "yt": w.OpenYouTube(arg); break;
                case "max": w.WindowState = WindowState.Maximized; break;
                case "maxbtn":
                    var mb = w.MaxButton;
                    var p0 = mb.PointToScreen(new Point(0, 0));
                    var p1 = mb.PointToScreen(new Point(mb.ActualWidth, mb.ActualHeight));
                    Log.Info($"maxbtn {Math.Min(p0.X, p1.X):0} {Math.Min(p0.Y, p1.Y):0} {Math.Abs(p1.X - p0.X):0} {Math.Abs(p1.Y - p0.Y):0}");
                    break;
                case "restore": w.WindowState = WindowState.Normal; break;
                case "controls": w.Player.TestShowControls(); break;
                case "hover": w.Player.TestShowControls(); w.Player.SeekBar.SimulateHover(double.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "drawer": w.Player.OpenDrawer(arg); break;
                case "drawerclick": w.Player.DrawerContent.TestClickItem(int.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "closedrawer": w.Player.CloseDrawer(); break;
                case "drawerscroll": w.Player.DrawerContent.TestScroll(double.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "skin": w.ApplySkin(arg); break;
                case "open": w.ShowPage("player"); w.Vm.OpenPaths(new[] { arg }); break;
                case "url": w.ShowPage("player"); _ = w.Vm.OpenUrlAsync(arg); break;
                case "pause": if (!w.Vm.IsPaused) w.Vm.PlayPause(); break;
                case "play": if (w.Vm.IsPaused) w.Vm.PlayPause(); break;
                case "seek": w.Vm.Seek(double.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "persian": w.Vm.TogglePersian(); break;
                case "fullscreen": w.ToggleFullscreen(); break;
                case "pip":
                    if (arg == "back") w.ExitPip(activateMain: true);
                    else if (arg == "close") w.ExitPip(activateMain: false);
                    else if (arg == "controls") w.Pip?.Overlay.Reveal();
                    else w.TogglePip();
                    Log.Info($"pip {w.PipOpen} {w.Pip?.ActualWidth:0}x{w.Pip?.ActualHeight:0} line='{w.Pip?.Overlay.ShownLine}'");
                    break;
                case "toast": w.ShowToast("", arg); break;
                case "min": w.WindowState = arg == "back" ? WindowState.Normal : WindowState.Minimized; break;
                case "playlists": w.ShowPage("music"); (w.MusicHost.Content as Views.MediaLibraryPage)?.TestPlaylists(arg); break;
                case "keys": // with modifiers, e.g. Ctrl+Shift+S
                {
                    var chord = arg.Split('+');
                    var mods = chord[..^1].Aggregate(ModifierKeys.None, (m, x) => m | (x == "Ctrl" ? ModifierKeys.Control : Enum.Parse<ModifierKeys>(x)));
                    Log.Info($"keys {arg}: {w.Player.HandleKey(Enum.Parse<Key>(chord[^1]), mods)}");
                    break;
                }
                case "hear": // "sound", "window [language]", "go [language]", "state"
                    var hp = arg.Split(' ', 2);
                    if (hp[0] == "sound") w.Vm.StartFromSound();
                    else if (hp[0] == "window") w.OpenSpeechPack(hp.Length > 1 ? hp[1] : null);
                    else if (hp[0] == "go") w.OpenSpeechPack().TestGo(hp.Length > 1 ? hp[1] : null);
                    Log.Info($"hear: on={w.Vm.PersianOn} status={w.Vm.PersianStatus} | source={w.Vm.PersianSource} | packs={string.Join(" ", Speech.SpeechPacks.Installed.Select(p => p.Id))} | window={w.OwnedWindows.OfType<Views.SpeechPackWindow>().FirstOrDefault()?.TestState ?? "-"}");
                    break;
                case "servers": w.OpenServers().TestCommand(arg); break;
                case "lyrics": // a file for the song, "online on|off", "translate on|off", or only the state
                    if (arg.StartsWith("online ", StringComparison.Ordinal)) w.Vm.SetOnlineLyrics(arg.EndsWith("on", StringComparison.Ordinal));
                    else if (arg.StartsWith("translate ", StringComparison.Ordinal)) w.Vm.SetTranslateLyrics(arg.EndsWith("on", StringComparison.Ordinal));
                    else if (arg.Length > 0) _ = w.Vm.ImportLyricsFileAsync(arg);
                    Log.Info($"lyrics {w.Vm.MusicLyrics.Count} synced={w.Vm.MusicLyricsSynced} line={w.Vm.ActiveLyricIndex} panel={w.Vm.ShowMusicLyricsPanel} status='{w.Vm.MusicLyricsStatus}'");
                    break;
                case "key": w.Player.HandleKey(Enum.Parse<Key>(arg), ModifierKeys.None); break;
                case "urldialog": w.Dispatcher.BeginInvoke(() => w.OpenUrlDialog(arg.Length > 0 ? arg : null)); break;
                case "dub": w.Vm.AddDubFiles(arg.Split('|')); break;
                case "undub": w.Vm.RemoveDubs(); break;
                case "subsync": _ = w.Vm.SyncSelectedSubtitleAsync().ContinueWith(t => Log.Info("subsync result: " + (t.IsFaulted ? t.Exception!.InnerException!.Message : t.Result))); break;
                case "subshift": w.Vm.TestShiftSubtitle(arg); break;
                case "temporal": w.Vm.TemporalClean = arg == "on"; break;
                case "profile": w.Vm.VideoProfile = int.Parse(arg); break;
                case "tvquality": w.Vm.SetTvQuality(long.Parse(arg)); break;
                case "tvbuffer": w.Vm.SetTvBuffer(int.Parse(arg)); break;
                case "livetv": w.LiveTv?.TestCommand(arg); break;
                case "remindtick": ReminderService.Tick(); break;
                case "tunekey": w.ShowPage("tv"); w.LiveTv?.TuneChannel(SettingsService.Current.IptvLastSource ?? "", arg, fullScreen: false); break;
                case "remindsoon":
                    // a reminder for the last channel that starts in a few seconds
                    var rs = new IptvChannel { Name = "IRIB 1", StreamId = "100", Number = 1 };
                    ReminderService.Toggle(SettingsService.Current.IptvLastSource ?? "", rs,
                        new EpgProgramme(DateTime.Now.AddSeconds(20), DateTime.Now.AddMinutes(30), L.T("برنامهٔ آزمایشی یادآوری", "Test reminder program"), null));
                    break;
                case "watchseed":
                    // minutes watched at this hour, for "usually at this hour"
                    foreach (var key in arg.Split(','))
                    {
                        var slots = new int[24];
                        slots[DateTime.Now.Hour] = 40;
                        SettingsService.Current.IptvWatchHours[key] = slots;
                    }
                    break;
                case "xtfill": w.AddSourceDialog?.TestFill(arg); break;
                case "dubdialog": if (arg == "open") w.Dispatcher.BeginInvoke(() => w.OpenDubSearch()); else w.DubDialog?.TestCommand(arg); break;
                case "subdialog":if (arg == "open") w.Dispatcher.BeginInvoke(() => w.OpenSubtitleSearch()); else w.SubtitleDialog?.TestCommand(arg); break;
                case "subdiag": NavaPlayer.Subtitles.SpeechScanner.Diagnostics = arg == "on"; break;
                case "subfind": _ = w.Vm.TestFindSubtitleAsync(arg).ContinueWith(t => { if (t.IsFaulted) Log.Warn("subtest failed: " + t.Exception!.InnerException!.Message); }); break;
                case "dubdiag": Dubbing.DubAligner.Diagnostics = arg == "on"; break;
                case "dubmake": _ = w.Vm.TestMakeDubAsync(arg).ContinueWith(t => { if (t.IsFaulted) Log.Warn("dubtest failed: " + t.Exception!.InnerException!.Message); }); break;
                case "subsrc": _ = NavaPlayer.Playback.PlayerViewModel.TestSourcesAsync(arg).ContinueWith(t => { if (t.IsFaulted) Log.Warn("srctest failed: " + t.Exception!.InnerException!.Message); }); break;
                case "anime4k": w.Vm.SetAnime4KMode(arg); break;
                case "picture": // "quality auto|eco|high", "detail off|mild|strong", "boost 0|400|600|800", "state"
                    var pa = arg.Split(' ');
                    if (pa[0] == "quality") w.Vm.SetPictureQuality(pa[1]);
                    else if (pa[0] == "detail") w.Vm.SetPictureDetail(pa[1]);
                    else if (pa[0] == "boost") w.Vm.SetHdrBoost(int.Parse(pa[1], CultureInfo.InvariantCulture));
                    else Log.Info($"picture state: '{w.Vm.PictureQualityState}' boost='{w.Vm.HdrBoostState}' cartoon='{w.Vm.Anime4KState}' shaders={w.Vm.Mpv.GetString("glsl-shaders")} scale={w.Vm.Mpv.GetString("scale")} deband={w.Vm.Mpv.GetString("deband")}");
                    break;
                case "anime4kauto": w.Vm.Anime4KAuto = arg == "on"; break;
                case "clean": // "state", "noise off|auto|light|medium|strong", "deblock off|auto|strong", "interlace on|off", "tone on|off", "matrix auto|bt.601|bt.709", "range auto|limited|full"
                    {
                        var ca = arg.Split(' ');
                        string cv = ca.Length > 1 ? ca[1] : "";
                        switch (ca[0])
                        {
                            case "noise": w.Vm.SetNoiseMode(cv); break;
                            case "deblock": w.Vm.SetDeblockMode(cv); break;
                            case "interlace": w.Vm.AutoInterlace = cv == "on"; break;
                            case "tone": w.Vm.AutoTone = cv == "on"; break;
                            case "matrix": w.Vm.SetColorMatrix(cv); break;
                            case "range": w.Vm.SetColorRange(cv); break;
                            default: Log.Info(w.Vm.CleanDump()); break;
                        }
                        break;
                    }
                case "filmrestore":
                    {
                        var (what, on) = (arg.Split(' ')[0], arg.EndsWith("on"));
                        if (what == "auto") w.Vm.FilmRestoreAuto = on;
                        else if (what == "crop") w.Vm.FilmRestoreCrop = on;
                        else if (what == "state") Log.Info($"restore state: active={w.Vm.RestoreActive} '{w.Vm.FilmRestoreState}' crop='{w.Vm.Mpv.GetString("video-crop")}' vf='{w.Vm.Mpv.GetString("vf")}' shaders='{w.Vm.Mpv.GetString("glsl-shaders")}' scale={w.Vm.Mpv.GetString("scale")} deband={w.Vm.Mpv.GetFlag("deband")} tech='{w.Vm.TechInfo}' drops={w.Vm.Mpv.GetLong("frame-drop-count")}");
                        else w.Vm.FilmRestore = on;
                        break;
                    }
                case "compare": // "start", "close", "choice auto|on|off", "split 0.3", "state"
                    {
                        var cp = arg.Split(' ', 2);
                        switch (cp[0])
                        {
                            case "start": w.Player.StartCompare(); break;
                            case "close": w.Vm.CloseCompare(); break;
                            case "choice": w.Vm.SetFilmRestoreChoice(cp[1]); break;
                            case "split": w.Player.Compare.TestSplit(double.Parse(cp[1], CultureInfo.InvariantCulture)); break;
                            default: Log.Info($"compare state: open={w.Vm.CompareOpen} shown={w.Player.Compare.Visibility} choice={w.Vm.FilmRestoreChoice} series={w.Vm.RestoreChoiceIsSeries} restore={w.Vm.RestoreActive}"); break;
                        }
                        break;
                    }
                case "libsearch": (w.LibraryHost.Content as Views.MediaLibraryPage)?.TestSearch(arg); break;
                case "hdr": w.Vm.RtxHdr = arg == "on"; break;
                case "drop": w.Vm.OpenPaths(arg.Split('|')); break;
                case "urlplay": foreach (var d in Application.Current.Windows.OfType<Views.OpenUrlDialog>().ToList()) d.TestPlay(); break;
                case "stop": w.Vm.Stop(); break;
                case "size":
                    var wh = arg.Split('x');
                    w.Width = double.Parse(wh[0], CultureInfo.InvariantCulture);
                    w.Height = double.Parse(wh[1], CultureInfo.InvariantCulture);
                    break;
                case "close": w.Close(); break;
                case "geminikey":
                    SettingsService.Current.GeminiApiKey = arg;
                    SettingsService.Save();
                    w.Vm.RestartPersian();
                    break;
                case "engine": w.Vm.SetPersianEngine(arg); break;
                case "fixline":
                    if (w.Vm.PersianLineOnScreen() is { } cu) w.Vm.CorrectPersianLine(cu, arg); else Log.Info("correct: no line on screen");
                    break;
                case "restyle": var rsp = arg.Split(' '); w.Vm.RestylePersian(rsp[0], rsp.Length > 1 && rsp[1] == "scene"); break;
                case "dialogues":
                    _ = w.Vm.DialogueLinesAsync().ContinueWith(t =>
                    {
                        var hits = t.Result.Where(l => l.Source.Contains(arg, StringComparison.OrdinalIgnoreCase) || (l.Fa ?? "").Contains(arg)).ToList();
                        Log.Info($"dialogues: {t.Result.Count} lines, {hits.Count} hit(s) for '{arg}'" + string.Concat(hits.Take(3).Select(h => $" | {h.Start:0.0} {h.Source} => {h.Fa}")));
                    });
                    break;
                case "bilingual":
                    var bl = w.Vm.BuildBilingual(arg.EndsWith(".ass"));
                    if (bl != null) File.WriteAllText(arg, bl.Value.Text);
                    Log.Info($"bilingual: {bl?.Count ?? 0} line(s) -> {arg}");
                    break;
                case "subquality": _ = w.Vm.FixSubtitleQualityAsync(arg == "fix").ContinueWith(t => Log.Info("quality: " + (t.IsFaulted ? t.Exception!.InnerException!.Message : t.Result))); break;
                case "sdh": w.Vm.SetCleanSdh(arg == "on"); break;
                case "word":
                    var wdp = arg.Split('|', 2);
                    _ = w.Vm.LookupWordAsync(wdp[0], wdp.Length > 1 ? wdp[1] : wdp[0], CancellationToken.None)
                        .ContinueWith(t => Log.Info("word: " + (t.IsFaulted ? t.Exception!.InnerException!.Message : t.Result?.ToString() ?? "null")));
                    break;
                case "burn":
                    var bs = w.Vm.BurnSource();
                    var ba = w.Vm.BuildBilingual(true);
                    if (bs == null || ba == null) { Log.Info("burn: nothing to burn"); break; }
                    var subFile = Path.Combine(Path.GetTempPath(), "nava-burn-test.ass");
                    File.WriteAllText(subFile, ba.Value.Text);
                    var started = Environment.TickCount64;
                    _ = Playback.VideoBurner.BurnAsync(bs.Value.Video, bs.Value.Audio, subFile, arg, null, w.Vm.Duration, bs.Value.Headers, new Progress<double>(_ => { }), CancellationToken.None)
                        .ContinueWith(t => Log.Info($"burn: {(t.IsFaulted ? "failed " + t.Exception!.InnerException!.Message : "ok " + t.Result)} in {(Environment.TickCount64 - started) / 1000.0:0.0}s"));
                    break;
                case "units": w.Vm.TestDumpUnits(); break;
                case "aidub": if (arg == "state") w.Vm.TestDubState(); else if (arg.StartsWith("voice ")) w.Vm.SetAiDubVoice(arg[6..]); else w.Vm.ToggleAiDub(); break;
                case "palette":
                    if (arg == "open" || arg.Length == 0) w.OpenPalette();
                    else if (arg == "enter") w.Palette?.TestEnter();
                    else if (arg == "close") w.Palette?.Close();
                    else w.Palette?.TestQuery(arg.StartsWith("q ") ? arg[2..] : arg);
                    break;
                case "assist":
                    if (arg == "open" || arg.Length == 0) w.OpenAssistant();
                    else if (arg == "close") w.Assistant?.Close();
                    else if (arg == "look") { w.OpenAssistant(); w.Assistant?.LookAtScene(); }
                    else if (arg == "dump") Log.Info("assistant dump: " + (w.Assistant?.TestDump() ?? "(closed)"));
                    else w.OpenAssistant(arg);
                    break;
                case "ambient":
                    if (arg == "on")
                    {
                        w.Vm.Ambient.Sampled -= LogAmbient;
                        w.Vm.Ambient.Sampled += LogAmbient;
                        w.Vm.Ambient.Enabled = true;
                        w.Vm.Ambient.Start();
                    }
                    else { w.Vm.Ambient.Enabled = false; w.Vm.Ambient.Sampled -= LogAmbient; }
                    break;
                case "mpvset":
                    var kv = arg.Split(' ', 2);
                    w.Vm.Mpv.SetString(kv[0], kv[1]);
                    Log.Info($"mpvset {kv[0]}={kv[1]} -> {w.Vm.Mpv.GetString(kv[0])}");
                    break;
                case "vmset":
                    var pv = arg.Split(' ', 2);
                    var prop = w.Vm.GetType().GetProperty(pv[0])!;
                    prop.SetValue(w.Vm, Convert.ChangeType(pv[1], prop.PropertyType, CultureInfo.InvariantCulture));
                    break;
                case "setting":
                    var sv = arg.Split(' ', 2);
                    var sp = SettingsService.Current.GetType().GetProperty(sv[0])!;
                    sp.SetValue(SettingsService.Current, Convert.ChangeType(sv[1], sp.PropertyType, CultureInfo.InvariantCulture));
                    SettingsService.Save();
                    break;
                case "vmget":Log.Info($"vmget {arg} = {w.Vm.GetType().GetProperty(arg)?.GetValue(w.Vm)}"); break;
                case "vshot":
                    // What mpv shows in its window (the capture API can't read its swap chain).
                    Log.Info($"vshot -> {w.Vm.Mpv.Command("screenshot-to-file", arg, "window")}");
                    break;
                case "oshot":
                    // The player overlay with its real transparency (window capture APIs drop the alpha).
                    var pg = w.Player;
                    var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(pg);
                    var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(pg.ActualWidth * dpi.DpiScaleX), (int)Math.Round(pg.ActualHeight * dpi.DpiScaleY),
                        dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                    rtb.Render(pg);
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                    using (var fs = File.Create(arg + ".tmp")) enc.Save(fs);
                    File.Move(arg + ".tmp", arg, true);
                    break;
                case "pshot": // "<png>": the main window with the video frame and the player overlay composited in, as on screen
                    {
                        var psDpi = System.Windows.Media.VisualTreeHelper.GetDpi(w);
                        double psW = w.ActualWidth, psH = w.ActualHeight;
                        var outBmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(psW * psDpi.DpiScaleX), (int)Math.Round(psH * psDpi.DpiScaleY),
                            psDpi.PixelsPerInchX, psDpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                        var bg = new System.Windows.Media.DrawingVisual();
                        using (var dc = bg.RenderOpen())
                            dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x30, 0x30, 0x38)), null, new Rect(0, 0, psW, psH));
                        outBmp.Render(bg);
                        outBmp.Render(w);
                        var tvPreview = w.LiveTv?.PreviewVisible == true;
                        FrameworkElement surface = tvPreview ? w.LiveTv!.PreviewArea : w.PlayerSlot;
                        if (surface.IsVisible && surface.ActualWidth > 1)
                        {
                            var slot = surface.TransformToAncestor(w).TransformBounds(new Rect(0, 0, surface.ActualWidth, surface.ActualHeight));
                            double rad = tvPreview ? 12 : w.PageInnerRadius();
                            var layer = new System.Windows.Media.DrawingVisual();
                            using (var dc = layer.RenderOpen())
                            {
                                dc.PushClip(new System.Windows.Media.RectangleGeometry(slot, rad, rad));
                                var frame = Path.Combine(Path.GetTempPath(), $"nava-pshot-{Environment.ProcessId}.png");
                                if (w.Vm.HasMedia && !w.Vm.IsAudioOnly && w.Vm.Mpv.Command("screenshot-to-file", frame, "window") is var _ && File.Exists(frame))
                                {
                                    var img = new System.Windows.Media.Imaging.BitmapImage();
                                    img.BeginInit(); img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad; img.UriSource = new Uri(frame); img.EndInit();
                                    dc.DrawImage(img, slot);
                                    File.Delete(frame);
                                }
                                if (!tvPreview)
                                {
                                    var pdp = System.Windows.Media.VisualTreeHelper.GetDpi(w.Player);
                                    var ov = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(w.Player.ActualWidth * pdp.DpiScaleX), (int)Math.Round(w.Player.ActualHeight * pdp.DpiScaleY),
                                        pdp.PixelsPerInchX, pdp.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                                    ov.Render(w.Player);
                                    dc.DrawImage(ov, slot);
                                }
                                dc.Pop();
                            }
                            outBmp.Render(layer);
                        }
                        var pngEnc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        pngEnc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(outBmp));
                        using (var fs3 = File.Create(arg + ".tmp")) pngEnc.Save(fs3);
                        File.Move(arg + ".tmp", arg, true);
                    }
                    break;
                case "wshot": // "<title part>|<png>": a window of ours as WPF draws it (transparent ones too)
                    var wp = arg.Split('|', 2);
                    if (Application.Current.Windows.OfType<Window>().FirstOrDefault(x => x.Title.Contains(wp[0])) is { Content: FrameworkElement root } shotWin)
                    {
                        var wd = System.Windows.Media.VisualTreeHelper.GetDpi(shotWin);
                        // the window itself (a VisualBrush of its content would lose the right-to-left mirroring)
                        double sw = shotWin.ActualWidth, sh = shotWin.ActualHeight;
                        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Round(sw * wd.DpiScaleX), (int)Math.Round(sh * wd.DpiScaleY),
                            wd.PixelsPerInchX, wd.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                        var dv = new System.Windows.Media.DrawingVisual();
                        using (var dc = dv.RenderOpen())
                            dc.DrawRectangle(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x30, 0x30, 0x38)), null, new Rect(0, 0, sw, sh));
                        bmp.Render(dv);
                        bmp.Render(shotWin);
                        var pe = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        pe.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                        using (var fs2 = File.Create(wp[1])) pe.Save(fs2);
                        Log.Info($"wshot {shotWin.Title} {shotWin.Left:0},{shotWin.Top:0} {shotWin.ActualWidth:0}x{shotWin.ActualHeight:0}");
                    }
                    break;
                case "qrpng": var qa = arg.Split(' ', 2); File.WriteAllBytes(qa[0], QrCode.Encode(qa[1]).ToPng(6)); break;
                case "remote": RemoteService.SetEnabled(arg != "off"); Log.Info($"remote: {RemoteService.IsRunning} {RemoteService.Url}"); break;
                case "pageinvoke": // a PlayerPage click handler, e.g. OnRemoteButton
                    typeof(Views.PlayerPage).GetMethod(arg, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!
                        .Invoke(w.Player, new object?[] { null, null });
                    break;
                case "qlist":
                    foreach (var q in w.Vm.QualityOptions) Log.Info($"qlist video {q.FormatId} | {q.Label} | {q.Detail} | {(q.IsCurrent ? "CURRENT" : "")}");
                    foreach (var l in w.Vm.AudioLanguageOptions) Log.Info($"qlist audio {l.FormatId} | {l.Label} | {(l.IsCurrent ? "CURRENT" : "")}");
                    break;
                case "quality": w.Vm.SetVideoChoice(arg); break;
                case "alang": w.Vm.SetAudioChoice(arg); break;
                case "pagepick": // "<group> <index>" in the open page-links picker, or "cancel"
                    foreach (var win in Application.Current.Windows.OfType<Views.PageLinksDialog>().ToList()) win.TestPick(arg);
                    break;
                case "mpvlog": var pl = arg.Split(' ', 2); w.Vm.TestMpvLog(pl[0], pl[1]); break;
                case "aitest": _ = AiTest(arg); break;
                case "passthrough": w.Vm.SetAudioPassthrough(arg == "on"); break;
                case "frames": // GPU time of the latest frames, oldest first
                    if (w.Vm.Mpv.FreshRenderPasses() is { Count: > 0 } passes)
                        foreach (var (desc, samples) in passes) Log.Info($"frames {samples.Count}: {desc} = {string.Join(" ", samples.TakeLast(80).Select(v => (v / 1e6).ToString("0.0", CultureInfo.InvariantCulture)))}");
                    break;
                case "mpvget":Log.Info($"mpvget {arg} = {w.Vm.Mpv.GetString(arg)}"); break;
                case "homescroll": w.Home.TestScroll(double.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "details": w.Home.TestDetails(int.Parse(arg, CultureInfo.InvariantCulture), correct: false); break;
                case "correct": w.Home.TestDetails(int.Parse(arg, CultureInfo.InvariantCulture), correct: true); break;
                case "detailscroll": w.Home.TestDetailsScroll(double.Parse(arg, CultureInfo.InvariantCulture)); break;
                case "identify": w.Home.TestIdentify(arg); break;
                case "section": w.ShowPage("settings"); (w.SettingsHost.Content as Views.SettingsPage)?.TestSection(arg); break;
                case "show-setting": w.ShowPage("settings"); ((w.SettingsHost.Content as Views.SettingsPage)?.FindName(arg) as FrameworkElement)?.BringIntoView(new Rect(0, -160, 1, 420)); break;
                case "fixtitle":
                    var ty = arg.Split('|');
                    w.Home.TestCorrect(ty[0], ty.Length > 1 ? ty[1] : "");
                    break;
                case "shelf":
                    foreach (var s in Library.LibraryService.Shelf)
                        Log.Info($"shelf: {s.Key} → {s.Title} | {s.Line2} | poster={(s.Poster != null)} entries={s.Entries.Count}");
                    break;
                case "mpvcmd": Log.Info($"mpvcmd {arg} -> {w.Vm.Mpv.Command(arg.Split(' '))}"); break;
                case "eqband": var eb = arg.Split(' '); w.Vm.EqBands[int.Parse(eb[0])].Gain = double.Parse(eb[1], CultureInfo.InvariantCulture); break;
                case "ytstatus": Log.Info("yt status: " + (w.YouTube?.StatusDetail ?? "-")); break;
                case "ytjs": _ = EvalAndLog(w, arg); break;
                case "dump":
                    var vm = w.Vm;
                    Log.Info($"dump: hasMedia={vm.HasMedia} paused={vm.IsPaused} persianOn={vm.PersianOn} busy={vm.PersianBusy} chip={vm.PersianChipVisible} status='{vm.PersianStatus}' fa='{vm.PersianText}' subs={vm.SubtitleTracks.Count} audio={vm.AudioTracks.Count} pos={vm.Position:0.0}/{vm.Duration:0.0} playlist={vm.Playlist.Count} at={(vm.Current == null ? -1 : vm.Playlist.IndexOf(vm.Current))} first='{vm.Playlist.FirstOrDefault()?.Title}' next='{vm.NextItem?.Title}' last='{vm.Playlist.LastOrDefault()?.Title}' aid='{vm.AudioTracks.FirstOrDefault(t => t.IsSelected)?.Display}' tracks={vm.AudioTracks.Count} activeDub='{vm.Current?.ActiveDub}' dubs={vm.Current?.DubFiles.Count} adelay={vm.AudioDelay:0.00} canStop={vm.CanStop} a4k={vm.Anime4KMode}/{(vm.Anime4KActive ? "on" : "off")} a4kState='{vm.Anime4KState}' hdrState='{vm.RtxHdrState}' aiState='{vm.AiUpscaleState}' tech='{vm.TechInfo}' shaders='{vm.Mpv.GetString("glsl-shaders")}' vf='{vm.Mpv.GetString("vf")}' hint='{vm.Mpv.GetString("target-colorspace-hint")}'");
                    break;
            }
        }
        catch (Exception ex) { Log.Error("test cmd failed: " + line, ex); }
    }
}
