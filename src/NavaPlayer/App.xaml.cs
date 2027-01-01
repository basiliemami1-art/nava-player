using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer;

public partial class App : Application
{
    // Automated test runs (NAVA_TEST=1) get their own names: they must never hand over to, or take
    // over from, the user's own instance.
    private static readonly string Suffix = Environment.GetEnvironmentVariable("NAVA_TEST") == "1" ? ".test" : "";
    private static readonly string PipeName = "NavaPlayer.Instance.v1" + Suffix;
    private Mutex? _mutex;
    private bool _firstInstance;

    public static string[] StartupArgs { get; private set; } = Array.Empty<string>();

    /// <summary>Closes Nava and opens it again (a new interface language takes effect at start-up).</summary>
    public static void Restart()
    {
        try
        {
            if (Environment.ProcessPath is { } exe)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe, "--restarted") { UseShellExecute = false });
        }
        catch (Exception ex) { Log.Warn("restart failed: " + ex.Message); return; }
        Current.MainWindow?.Close();
        Current.Shutdown();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Files/links plus the jump-list switches (--open-url, --youtube, --open-file).
        bool restarted = e.Args.Contains("--restarted");
        StartupArgs = e.Args.Where(a => a is not ("--new-window" or "--restarted")).ToArray();

        // Single instance: hand files to the running player instead of opening a second window.
        _mutex = new Mutex(true, "NavaPlayer.SingleInstance.v1" + Suffix, out bool first);
        if (!first && restarted)
        {
            // a restart (the language was changed): the old window is closing — take over once it has
            try { first = _mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { first = true; }
        }
        _firstInstance = first;
        if (!first && !e.Args.Contains("--new-window"))
        {
            if (ForwardToRunningInstance(StartupArgs)) { Shutdown(); return; }
        }

        base.OnStartup(e);
        // every window, dialogs and the player overlay included, picks its text mode from the screen it is on
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => FitText((Window)s)));
        EventManager.RegisterClassHandler(typeof(Window), Window.DpiChangedEvent, new DpiChangedEventHandler((s, _) => FitText((Window)s)));
        Controls.AccessibleNames.Register();
        DispatcherUnhandledException += OnUiException;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Log.Error("unhandled", a.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, a) => { Log.Error("unobserved task", a.Exception); a.SetObserved(); };

        Log.Info($"Nava Player starting, argument count: {e.Args.Length}");
        try { if (!Open()) Shutdown(1); }
        catch (Exception ex)
        {
            Log.Error("start failed", ex);
            Views.StartProblemWindow.Tell(ex);
            Shutdown(1);
        }
    }

    /// <summary>Settings, look and the main window. False: Nava cannot run here, and the viewer has been told why.</summary>
    private bool Open()
    {
        SettingsService.Load();
        ApplyLanguage();
        CacheManager.Start();
        HistoryService.Load();
        MediaProgressStore.Load();
        YouTubeCookies.Initialize();
        ClearWebViewIfRequested();
        try { File.Delete(Path.Combine(AppPaths.DataDir, "extension", "nava-settings.json")); }
        catch (Exception ex) { Log.Warn("Legacy extension cleanup failed: " + ex.GetType().Name); }
        ThemeService.Apply(SettingsService.Current.Skin, SettingsService.Current.Translucent);
        if (!Views.StartProblemWindow.EngineReady()) return false;
        YtDlpService.EnsureInstalled();

        Library.LibraryService.Initialize();
        Library.MediaCatalog.Initialize();

        var win = new MainWindow();
        MainWindow = win;
        win.Show();
        if (_firstInstance) StartPipeServer(win);
        if (_firstInstance) RemoteService.Attach(win);

        _ = Task.Run(async () =>
        {
            await Task.Delay(8000);
            await YtDlpService.UpdateAsync();
        });
        return true;
    }

    /// <summary>
    /// The interface language (Settings, or NAVA_LANG for tests): layout direction, the UI font and the
    /// culture bindings format with. Applied before the first window is built.
    /// </summary>
    private void ApplyLanguage()
    {
        var forced = Environment.GetEnvironmentVariable("NAVA_LANG");
        L.Init(forced is "en" or "fa" ? forced : SettingsService.Current.UiLanguage);
        Log.Info("interface language: " + L.Code);
        if (L.En)
        {
            // Segoe UI for Latin text; Vazirmatn still draws any Persian or Arabic (titles, subtitles)
            var font = new FontFamily(new Uri("pack://application:,,,/NavaPlayer;component/"), "Segoe UI, ./Assets/Fonts/#Vazirmatn");
            Resources["UiFont"] = font;
            foreach (var d in Resources.MergedDictionaries) if (d.Contains("UiFont")) d["UiFont"] = font;
        }
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag)));
    }

    /// <summary>
    /// Persian text at UI sizes (11–14 px): on an ordinary screen (under 150 %) the glyphs are fitted to the pixel
    /// grid, which keeps Vazirmatn's thin joins and dots sharp instead of grey and soft; on a dense screen the
    /// ideal (unhinted) shapes look best and are kept.
    /// </summary>
    private static void FitText(Window w)
    {
        double scale = VisualTreeHelper.GetDpi(w).DpiScaleX;
        TextOptions.SetTextFormattingMode(w, scale < 1.5 ? TextFormattingMode.Display : TextFormattingMode.Ideal);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CacheManager.Stop();
        Library.MediaCatalog.Shutdown();
        SettingsService.SaveNow();
        HistoryService.SaveNow();
        MediaProgressStore.SaveNow();
        base.OnExit(e);
    }

    private void OnUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        Log.Error("UI exception", e.Exception);
        e.Handled = true;
        if (MainWindow is MainWindow { IsLoaded: true } mw) mw.ShowToast("", L.T("خطای غیرمنتظره: ", "Unexpected error: ") + e.Exception.Message);
    }

    /// <summary>"Clear YouTube data" is applied at the next start, before WebView2 opens its profile.</summary>
    private static void ClearWebViewIfRequested()
    {
        var flag = Path.Combine(AppPaths.DataDir, "clear-webview.flag");
        if (!File.Exists(flag)) return;
        try
        {
            var dir = AppPaths.WebViewDir;
            foreach (var d in Directory.EnumerateDirectories(dir)) Directory.Delete(d, true);
            foreach (var f in Directory.EnumerateFiles(dir)) File.Delete(f);
            SettingsService.Current.ExtensionBuild = 0;
            File.Delete(flag);
            Log.Info("webview profile cleared");
        }
        catch (Exception ex) { Log.Warn("webview clear failed: " + ex.Message); }
    }

    // ------------------------------------------------------------------ single instance

    private static bool ForwardToRunningInstance(string[] args)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(1500);
            var payload = Encoding.UTF8.GetBytes(string.Join("\n", args.Select(a => File.Exists(a) || Directory.Exists(a) ? Path.GetFullPath(a) : a)));
            client.Write(payload, 0, payload.Length);
            client.Flush();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void StartPipeServer(MainWindow win)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
                    server.WaitForConnection();
                    using var ms = new MemoryStream();
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var buffer = new byte[8192];
                    int n;
                    while ((n = server.ReadAsync(buffer.AsMemory(), timeout.Token).AsTask().GetAwaiter().GetResult()) > 0)
                    {
                        if (ms.Length + n > 256 * 1024) throw new InvalidDataException("Instance message too large.");
                        ms.Write(buffer, 0, n);
                    }
                    var args = Encoding.UTF8.GetString(ms.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
                    win.Dispatcher.BeginInvoke(() => win.HandleExternalArgs(args));
                }
                catch (Exception ex)
                {
                    Log.Warn("pipe server: " + ex.Message);
                    Thread.Sleep(500);
                }
            }
        }) { IsBackground = true, Name = "instance-pipe" };
        t.Start();
    }
}
