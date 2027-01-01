using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using NavaPlayer.Services;
using NavaPlayer.Translation;

namespace NavaPlayer.Views;

/// <summary>
/// The real youtube.com (full features, the user's own Google sign-in) inside WebView2,
/// with the bundled Persian-subtitle extension and a "play in Nava" hand-off.
/// </summary>
public partial class YouTubePage : UserControl
{
    /// <summary>Bump when the bundled extension changes so installed copies are refreshed.</summary>
    private const int ExtensionBuild = 7;
    private CoreWebView2Controller? _settingsController;
    private readonly SemaphoreSlim _extensionGate = new(1, 1);
    private bool _closed;
    private const string Home = "https://www.youtube.com/";
    private const string SignInUrl = "https://accounts.google.com/ServiceLogin?service=youtube&uilel=3&passive=true&continue=https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26app%3Ddesktop%26next%3D%252F";

    private MainWindow _window = null!;
    private CoreWebView2? _core;
    private bool _initStarted;
    private string? _pendingUrl;
    private string _chromeUa = Net.ChromeUserAgent;
    private const string FirefoxUa = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:141.0) Gecko/20100101 Firefox/141.0";
    private bool _signedIn;
    private string? _avatar;
    private DateTime _lastCookieExport = DateTime.MinValue;
    private string _statusDetail = "";
    internal string StatusDetail => _statusDetail + " | " + SubsStatus.Text;
    internal Task<string> EvalAsync(string js) => _core?.ExecuteScriptAsync(js) ?? Task.FromResult("no core");

    public YouTubePage()
    {
        InitializeComponent();
        // the bundled extension writes Persian subtitles only; other languages play in Nava's own player
        SubsBtn.Visibility = TargetLanguage.IsFa ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Initialize(MainWindow window)
    {
        _window = window;
        SettingsService.Changed += PushSettings;
        ThemeService.SkinChanged += ApplyColorScheme;
        window.Vm.MediaStarted += PauseWebVideo;
    }

    public void OnShown()
    {
        if (!_initStarted) _ = InitAsync();
    }

    public void Navigate(string url)
    {
        if (_core == null) _pendingUrl = url;
        else _core.Navigate(url);
    }

    // ------------------------------------------------------------------ init

    private async Task InitAsync()
    {
        _initStarted = true;
        try
        {
            var args = "--autoplay-policy=no-user-gesture-required";
            var s = SettingsService.Current;
            if (s.ProxyMode == "custom" && Net.ProxyUrl is { } proxy) args += " --proxy-server=" + proxy;
            else if (s.ProxyMode == "none") args += " --no-proxy-server";
            var opts = new CoreWebView2EnvironmentOptions(args) { AreBrowserExtensionsEnabled = true };
            var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewDir, opts);
            await Web.EnsureCoreWebView2Async(env);
            _core = Web.CoreWebView2;
            if (MainWindow.IsTestMode) _core.IsMuted = true; // automated checks stay silent

            var major = env.BrowserVersionString.Split('.')[0];
            _chromeUa = $"Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/{major}.0.0.0 Safari/537.36";

            var st = _core.Settings;
            st.UserAgent = _chromeUa;
            st.IsStatusBarEnabled = false;
            st.AreDevToolsEnabled = Debugger.IsAttached;
            st.IsZoomControlEnabled = true;
            st.IsPasswordAutosaveEnabled = false;
            st.IsGeneralAutofillEnabled = false;
            st.AreBrowserAcceleratorKeysEnabled = true;
            st.IsSwipeNavigationEnabled = true;
            ApplyColorScheme();

            await InstallExtensionAsync();
            await _core.AddScriptToExecuteOnDocumentCreatedAsync(PageScript);

            _core.NavigationStarting += OnNavigationStarting;
            _core.NavigationCompleted += OnNavigationCompleted;
            _core.SourceChanged += (_, _) => UpdateAddress();
            _core.HistoryChanged += (_, _) => UpdateNavButtons();
            _core.NewWindowRequested += OnNewWindow;
            _core.WebMessageReceived += OnWebMessage;
            _core.ContainsFullScreenElementChanged += (_, _) => SetFullscreen(_core.ContainsFullScreenElement);
            _core.ProcessFailed += OnProcessFailed;

            _core.Navigate(_pendingUrl ?? Home);
            _pendingUrl = null;
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowError(L.T("WebView2 نصب نیست", "WebView2 isn't installed"), L.T("برای نمایش یوتیوب، «Microsoft Edge WebView2 Runtime» لازم است. آن را از سایت مایکروسافت نصب کنید و برنامه را دوباره باز کنید.", "Showing YouTube needs the “Microsoft Edge WebView2 Runtime”. Install it from Microsoft's site and reopen the app."));
        }
        catch (Exception ex)
        {
            Log.Error("webview init failed", ex);
            ShowError(L.T("یوتیوب باز نشد", "YouTube didn't open"), ex.Message);
        }
    }

    private async Task InstallExtensionAsync()
    {
        if (_core == null) return;
        await _extensionGate.WaitAsync();
        try
        {
            if (_closed) return;
            var path = Path.Combine(AppPaths.AppDir, "extension");
            var list = await _core.Profile.GetBrowserExtensionsAsync();
            var ours = list.Where(e => e.Name.StartsWith("Nava", StringComparison.OrdinalIgnoreCase) ||
                e.Name.Contains("Persian Subtitles", StringComparison.OrdinalIgnoreCase)).ToList();
            var s = SettingsService.Current;
            bool enabled = s.YouTubeExtensionEnabled && TargetLanguage.IsFa && Directory.Exists(path);
            if (!enabled || _settingsController == null || ours.Count != 1 || !ours[0].IsEnabled)
            {
                _settingsController?.Close();
                _settingsController = null;
                // Bind the private page to the ID returned by loading this installation's bundle.
                // Never send credentials to an extension identified by display name alone.
                foreach (var old in ours) await old.RemoveAsync();
                if (!enabled || _closed) return;
                var ext = await _core.Profile.AddBrowserExtensionAsync(path);
                s.ExtensionBuild = ExtensionBuild;
                var controller = await _core.Environment.CreateCoreWebView2ControllerAsync(
                    new System.Windows.Interop.WindowInteropHelper(_window).Handle);
                controller.IsVisible = false;
                if (_closed) { controller.Close(); return; }
                _settingsController = controller;
                await OpenSettingsPageAsync(controller.CoreWebView2, ext.Id);
            }
            await SendSettingsAsync(_settingsController.CoreWebView2);
        }
        catch (Exception ex)
        {
            _settingsController?.Close();
            _settingsController = null;
            Log.Error("extension install failed", ex);
            _window.ShowToast("", L.T("نصب افزونهٔ زیرنویس فارسی ممکن نشد: ", "The Persian subtitle extension couldn't be installed: ") + ex.Message, true);
        }
        finally { _extensionGate.Release(); }
    }

    internal static async Task OpenSettingsPageAsync(CoreWebView2 page, string extensionId)
    {
        string expected = $"chrome-extension://{extensionId}/session.html";
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        page.NavigationStarting += (_, e) => e.Cancel = e.Uri != expected;
        page.NewWindowRequested += (_, e) => e.Handled = true;
        page.Settings.AreDevToolsEnabled = false;
        page.NavigationCompleted += (_, e) =>
        {
            if (e.IsSuccess && page.Source == expected) ready.TrySetResult();
            else ready.TrySetException(new InvalidOperationException("Private extension page unavailable."));
        };
        page.Navigate(expected);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(8));
    }

    internal static async Task SendSettingsAsync(CoreWebView2 page)
    {
        var s = SettingsService.Current;
        bool hasKey = !string.IsNullOrWhiteSpace(s.GeminiApiKey);
        string engine = s.TranslateEngine == "google" || !hasKey ? "google" : "gemini";
        var settings = new JsonObject
        {
            ["enabled"] = TargetLanguage.IsFa && s.YouTubeExtensionEnabled && s.TranslateEnabled,
            ["engine"] = engine,
            ["fastStart"] = engine == "gemini" && s.TranslateEngine == "instant",
            ["geminiApiKey"] = engine == "gemini" && s.TranslateEnabled && s.YouTubeExtensionEnabled && TargetLanguage.IsFa ? s.GeminiApiKey : "",
            ["geminiModel"] = TextEngine.HeliumLeads ? ModelCatalog.Helium : ModelCatalog.Gemini,
            ["geminiBackup"] = TextEngine.HeliumLeads ? ModelCatalog.Gemini : "",
            ["geminiThinking"] = s.GeminiThinking,
            ["geminiFallback"] = TextEngine.HeliumLeads,
            ["fontSize"] = Math.Round(s.PersianFontSize * 0.78),
            ["showBackground"] = s.PersianBackground,
            ["subtitleLines"] = s.PersianLines,
            ["bilingual"] = s.Bilingual,
            ["translationStyle"] = s.TranslationStyle,
            ["customGlossary"] = TargetLanguage.IsFa ? s.ActiveGlossary : "",
            ["subtitleDelay"] = Math.Round(s.PersianDelay * 1000),
        };
        // This controller never navigates to a website. Its session store is inaccessible to content scripts.
        await page.ExecuteScriptAsync("window.navaSaved = false; chrome.storage.session.set({nava:" +
            settings.ToJsonString() + "}).then(() => window.navaSaved = true); void 0;");
        for (int i = 0; i < 50; i++)
        {
            if (await page.ExecuteScriptAsync("window.navaSaved") == "true") return;
            await Task.Delay(40);
        }
        throw new TimeoutException("Private extension session unavailable.");
    }

    private void ApplyColorScheme()
    {
        if (_core == null) return;
        _core.Profile.PreferredColorScheme = ThemeService.Current.IsLight ? CoreWebView2PreferredColorScheme.Light : CoreWebView2PreferredColorScheme.Dark;
    }

    // ------------------------------------------------------------------ navigation

    private void OnNavigationStarting(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)) return;
        if (uri.Scheme is not ("http" or "https" or "about" or "data" or "blob"))
        {
            e.Cancel = true;
            return;
        }
        // Google sign-in: some Google checks reject embedded browsers; the alternate mode
        // presents a desktop Firefox identity on the sign-in pages only.
        bool login = uri.Scheme == "https" && uri.Host.Equals("accounts.google.com", StringComparison.OrdinalIgnoreCase);
        var wantUa = login && SettingsService.Current.YouTubeAltSignIn ? FirefoxUa : _chromeUa;
        if (_core != null && _core.Settings.UserAgent != wantUa) _core.Settings.UserAgent = wantUa;
        ErrorPanel.Visibility = Visibility.Collapsed;
        LoadBar.Visibility = Visibility.Visible;
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        LoadBar.Visibility = Visibility.Collapsed;
        Loading.Visibility = Visibility.Collapsed;
        UpdateNavButtons();
        UpdateAddress();
        if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            var msg = e.WebErrorStatus switch
            {
                CoreWebView2WebErrorStatus.HostNameNotResolved or CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ConnectionAborted
                    or CoreWebView2WebErrorStatus.ConnectionReset or CoreWebView2WebErrorStatus.Timeout or CoreWebView2WebErrorStatus.Disconnected
                    => L.T("اتصال به یوتیوب برقرار نشد. اینترنت و فیلترشکن را بررسی کنید.", "Couldn't connect to YouTube. Check the internet and your VPN."),
                _ => L.T("خطای مرورگر: ", "Browser error: ") + e.WebErrorStatus,
            };
            ShowError(L.T("یوتیوب باز نشد", "YouTube didn't open"), msg);
            return;
        }
        if (IsYouTube(_core?.Source))
        {
            PushSettings();
            _ = ExportCookiesAsync(force: false);
        }
    }

    /// <summary>
    /// GPU/utility processes restart on their own; a crashed page is reloaded; only a dead
    /// browser process needs a new WebView.
    /// </summary>
    private bool _needsNewWebView;

    /// <summary>A WebView2 whose browser process died cannot be reused; swap in a fresh control.</summary>
    private void RecreateWebView()
    {
        _needsNewWebView = false;
        if (Web.Parent is not Grid host) return;
        int index = host.Children.IndexOf(Web);
        host.Children.Remove(Web);
        try { Web.Dispose(); } catch { /* already gone */ }
        Web = new Microsoft.Web.WebView2.Wpf.WebView2 { DefaultBackgroundColor = System.Drawing.Color.FromArgb(0x0F, 0x0F, 0x0F) };
        host.Children.Insert(Math.Max(0, index), Web);
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Log.Warn($"webview process failed: {e.ProcessFailedKind} ({e.Reason})");
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                _core = null;
                _initStarted = false;
                _needsNewWebView = true;
                ShowError(L.T("مرورگر داخلی متوقف شد", "The built-in browser stopped"), L.T("برای ادامه «تلاش دوباره» را بزنید.", "Press “Try again” to continue."));
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                try { _core?.Reload(); } catch { /* shown on next navigation */ }
                break;
        }
    }

    private void OnNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (Uri.TryCreate(e.Uri, UriKind.Absolute, out var u) &&
            (u.Host.EndsWith("youtube.com") || u.Host.EndsWith("youtu.be") || u.Host.EndsWith("google.com")))
            _core?.Navigate(e.Uri);
        else if (u != null)
            WebLinks.Open(e.Uri);
    }

    private void UpdateNavButtons()
    {
        BackBtn.IsEnabled = _core?.CanGoBack == true;
        FwdBtn.IsEnabled = _core?.CanGoForward == true;
    }

    private void UpdateAddress()
    {
        var src = _core?.Source ?? "";
        if (!AddressBox.IsKeyboardFocused) AddressBox.Text = PrettyAddress(src);
        PlayNativeBtn.IsEnabled = YouTubeUrl.VideoId(src) != null;
    }

    private static string PrettyAddress(string src)
    {
        if (!Uri.TryCreate(src, UriKind.Absolute, out var u)) return src;
        if (u.Host.EndsWith("youtube.com") && u.AbsolutePath == "/results")
        {
            var q = System.Web.HttpUtility.ParseQueryString(u.Query)["search_query"];
            if (!string.IsNullOrEmpty(q)) return q;
        }
        return src;
    }

    internal static bool IsYouTube(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var u)
        && u.Scheme == "https" && u.IsDefaultPort && u.UserInfo.Length == 0
        && (u.IdnHost == "youtube.com" || u.IdnHost.EndsWith(".youtube.com", StringComparison.Ordinal));

    private void ShowError(string title, string body)
    {
        Loading.Visibility = Visibility.Collapsed;
        ErrorTitle.Text = title;
        ErrorBody.Text = body;
        ErrorPanel.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------------ toolbar

    private void OnBack(object sender, RoutedEventArgs e) { if (_core?.CanGoBack == true) _core.GoBack(); }
    private void OnForward(object sender, RoutedEventArgs e) { if (_core?.CanGoForward == true) _core.GoForward(); }

    private void OnReload(object sender, RoutedEventArgs e)
    {
        ErrorPanel.Visibility = Visibility.Collapsed;
        if (_core == null)
        {
            if (_needsNewWebView) RecreateWebView();
            _initStarted = false;
            OnShown();
        }
        else _core.Reload();
    }

    private void OnHome(object sender, RoutedEventArgs e) => _core?.Navigate(Home);

    private void OnAddressFocus(object sender, KeyboardFocusChangedEventArgs e) => AddressBox.SelectAll();

    private void OnAddressKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        var t = AddressBox.Text.Trim();
        if (t.Length == 0 || _core == null) return;
        if (Uri.TryCreate(t, UriKind.Absolute, out var u) && u.Scheme is "http" or "https") _core.Navigate(t);
        else if (t.Contains('.') && !t.Contains(' ') && Uri.TryCreate("https://" + t, UriKind.Absolute, out var u2)) _core.Navigate(u2.ToString());
        else _core.Navigate("https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(t));
        Web.Focus();
    }

    private async void OnPlayNative(object sender, RoutedEventArgs e)
    {
        if (_core == null) return;
        var url = _core.Source;
        double t = 0;
        try
        {
            var r = await _core.ExecuteScriptAsync("(function(){var v=document.querySelector('video');if(!v)return 0;var t=v.currentTime;v.pause();return t;})()");
            double.TryParse(r, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out t);
        }
        catch { /* page busy */ }
        PlayNative(url, t);
    }

    private void PlayNative(string url, double time)
    {
        if (YouTubeUrl.VideoId(url) is not { } id) return;
        var clean = "https://www.youtube.com/watch?v=" + id;
        _window.ShowPage("player");
        _ = _window.Vm.OpenUrlAsync(clean, startAt: time > 3 ? time : null);
    }

    private async void PauseWebVideo()
    {
        if (_core == null) return;
        try { await _core.ExecuteScriptAsync("document.querySelectorAll('video').forEach(v=>v.pause())"); } catch { }
    }

    private void OnSubsMenu(object sender, RoutedEventArgs e)
    {
        var s = SettingsService.Current;
        var menu = new ContextMenu { PlacementTarget = SubsBtn, Placement = PlacementMode.Bottom, FlowDirection = L.Flow };
        var enabled = new MenuItem { Header = L.T("زیرنویس فارسی روی یوتیوب", "Persian subtitles on YouTube"), IsCheckable = true, IsChecked = s.YouTubeExtensionEnabled && s.TranslateEnabled };
        enabled.Click += async (_, _) =>
        {
            bool on = !(s.YouTubeExtensionEnabled && s.TranslateEnabled);
            s.YouTubeExtensionEnabled = on;
            if (on) s.TranslateEnabled = true;
            SettingsService.Save();
            await InstallExtensionAsync();
            _core?.Reload();
        };
        menu.Items.Add(enabled);
        menu.Items.Add(new Separator());
        foreach (var (id, name) in new[] { ("instant", L.T("⚡ نمایش فوری (گوگل ← Gemini)", "⚡ Instant (Google → Gemini)")), ("gemini", "✦ Gemini"), ("google", "Google Translate") })
        {
            var mi = new MenuItem { Header = name, IsCheckable = true, IsChecked = s.TranslateEngine == id };
            var engine = id;
            mi.Click += (_, _) => { s.TranslateEngine = engine; SettingsService.Save(); };
            menu.Items.Add(mi);
        }
        menu.Items.Add(new Separator());
        var bilingual = new MenuItem { Header = L.T("دوزبانه (نمایش متن اصلی)", "Bilingual (show the original text)"), IsCheckable = true, IsChecked = s.Bilingual };
        bilingual.Click += (_, _) => { s.Bilingual = !s.Bilingual; SettingsService.Save(); };
        menu.Items.Add(bilingual);
        var bg = new MenuItem { Header = L.T("کادر پس‌زمینه", "Background box"), IsCheckable = true, IsChecked = s.PersianBackground };
        bg.Click += (_, _) => { s.PersianBackground = !s.PersianBackground; SettingsService.Save(); };
        menu.Items.Add(bg);
        if (!string.IsNullOrWhiteSpace(_statusDetail))
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = _statusDetail, IsEnabled = false });
        }
        menu.Items.Add(new Separator());
        var settings = new MenuItem { Header = L.T("تنظیمات زیرنویس و کلید Gemini…", "Subtitle settings and Gemini key…") };
        settings.Click += (_, _) => _window.ShowPage("settings");
        menu.Items.Add(settings);
        menu.IsOpen = true;
    }

    private void OnAccount(object sender, RoutedEventArgs e)
    {
        if (!_signedIn)
        {
            _core?.Navigate(SignInUrl);
            return;
        }
        var menu = new ContextMenu { PlacementTarget = AccountBtn, Placement = PlacementMode.Bottom, FlowDirection = L.Flow };
        void Add(string header, string url)
        {
            var mi = new MenuItem { Header = header };
            mi.Click += (_, _) => _core?.Navigate(url);
            menu.Items.Add(mi);
        }
        Add(L.T("کانال من", "My channel"), "https://www.youtube.com/profile");
        Add(L.T("اشتراک‌ها", "Subscriptions"), "https://www.youtube.com/feed/subscriptions");
        Add(L.T("تاریخچه", "History"), "https://www.youtube.com/feed/history");
        Add(L.T("بعداً تماشا کنید", "Watch later"), "https://www.youtube.com/playlist?list=WL");
        Add(L.T("ویدیوهای پسندیده", "Liked videos"), "https://www.youtube.com/playlist?list=LL");
        Add(L.T("فهرست‌های پخش", "Playlists"), "https://www.youtube.com/feed/playlists");
        menu.Items.Add(new Separator());
        var logout = new MenuItem { Header = L.T("خروج از حساب", "Sign out") };
        logout.Click += async (_, _) => await SignOutAsync();
        menu.Items.Add(logout);
        menu.IsOpen = true;
    }

    private async Task SignOutAsync()
    {
        if (_core == null) return;
        try
        {
            await _core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.Cookies);
            YouTubeCookies.Clear();
        }
        catch (Exception ex) { Log.Warn("sign out: " + ex.Message); }
        SetAccount(false, null);
        _core.Navigate(Home);
        _window.ShowToast("", L.T("از حساب یوتیوب خارج شدید", "You've signed out of your YouTube account"));
    }

    private void SetAccount(bool signedIn, string? avatar)
    {
        bool changed = signedIn != _signedIn;
        _signedIn = signedIn;
        AccountText.Text = signedIn ? L.T("حساب من", "My account") : L.T("ورود", "Sign in");
        if (avatar != null && avatar != _avatar)
        {
            _avatar = avatar;
            try
            {
                AvatarBrush.ImageSource = new BitmapImage(new Uri(avatar));
                AvatarEllipse.Visibility = Visibility.Visible;
            }
            catch { AvatarEllipse.Visibility = Visibility.Collapsed; }
        }
        if (!signedIn) { AvatarEllipse.Visibility = Visibility.Collapsed; _avatar = null; }
        if (changed && !signedIn) YouTubeCookies.Clear();
        if (changed && signedIn) _ = ExportCookiesAsync(force: true);
    }

    // ------------------------------------------------------------------ bridge

    private void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsYouTube(e.Source) || !IsYouTube(_core?.Source) ||
            new Uri(e.Source).IdnHost != new Uri(_core!.Source).IdnHost) return;
        JsonNode? msg;
        try
        {
            string json = e.WebMessageAsJson;
            if (json.Length > 32768) return;
            msg = JsonNode.Parse(json);
        }
        catch (System.Text.Json.JsonException) { return; }
        if (msg is JsonValue v && v.TryGetValue<string>(out var str)) { try { msg = JsonNode.Parse(str); } catch { return; } }
        if (msg is not JsonObject) return;
        var type = msg["type"]?.ToString();
        switch (type)
        {
            case "bridge-ready":
                PushSettings();
                break;
            case "ext-status":
                if (msg["data"] is JsonObject status) OnExtensionStatus(status);
                break;
            case "play-native":
                var url = msg!["url"]?.ToString() ?? "";
                double.TryParse(msg["time"]?.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t);
                if (IsYouTube(url) && double.IsFinite(t)) PlayNative(url, t);
                break;
            case "account":
                if (msg["signedOut"] is not JsonValue flag || !flag.TryGetValue<bool>(out var signedOut)) return;
                var avatar = msg["avatar"]?.ToString();
                if (!Uri.TryCreate(avatar, UriKind.Absolute, out var photo) || photo.Scheme != "https" ||
                    !photo.IsDefaultPort || photo.UserInfo.Length != 0 ||
                    !(photo.IdnHost.EndsWith(".ytimg.com", StringComparison.Ordinal) ||
                      photo.IdnHost.EndsWith(".googleusercontent.com", StringComparison.Ordinal) ||
                      photo.IdnHost.EndsWith(".ggpht.com", StringComparison.Ordinal))) avatar = null;
                SetAccount(!signedOut && avatar != null, avatar);
                break;
        }
    }

    private void OnExtensionStatus(JsonNode? d)
    {
        if (d == null) return;
        var status = d["status"]?.ToString() ?? "";
        var detail = d["detail"]?.ToString() ?? "";
        int Count(string name) => d[name] is JsonValue value && value.TryGetValue<int>(out int number) ? number : 0;
        int ready = Count("ready"), total = Count("total"), pending = Count("pending");
        bool native = d["nativePersian"] is JsonValue n && n.TryGetValue<bool>(out bool original) && original;
        _statusDetail = detail;
        SubsStatus.Text = native ? L.T("زیرنویس فارسی اصلی", "Original Persian subtitles") : status switch
        {
            "waiting" when detail.Contains("تبلیغ") => L.T("منتظر پایان تبلیغ…", "Waiting for the ad to finish…"),
            "waiting" or "fetching" => L.T("دریافت زیرنویس…", "Downloading subtitles…"),
            "translating" or "partial" => total > 0 ? L.T($"ترجمه {Fa.Percent((double)ready / total)}", $"Translating {Fa.Percent((double)ready / total)}") : L.T("در حال ترجمه…", "Translating…"),
            "ready" => pending > 0 && total > 0 ? L.T($"بازنویسی با Gemini {Fa.Percent(1 - (double)pending / total)}", $"Rewriting with Gemini {Fa.Percent(1 - (double)pending / total)}") : L.T("فارسی آماده ✓", "Persian ready ✓"),
            "no_captions" => L.T("این ویدیو زیرنویس ندارد", "This video has no subtitles"),
            "error" => L.T("خطا در ترجمه", "Translation error"),
            "disabled" => L.T("زیرنویس فارسی خاموش", "Persian subtitles off"),
            _ => L.T("زیرنویس فارسی", "Persian subtitles"),
        };
        SubsBtn.ToolTip = string.IsNullOrWhiteSpace(detail) ? L.T("زیرنویس فارسی یوتیوب", "Persian subtitles on YouTube") : detail;
    }

    private async void PushSettings()
    {
        SubsBtn.Visibility = TargetLanguage.IsFa ? Visibility.Visible : Visibility.Collapsed;
        if (_core == null || _closed) return;
        await InstallExtensionAsync();
        if (_core == null || !IsYouTube(_core.Source)) return;
        try { await _core.ExecuteScriptAsync("window.postMessage({ __nava: 'settings-changed' }, '*')"); }
        catch (Exception ex) { Log.Warn("push settings failed: " + ex.Message); }
    }

    // ------------------------------------------------------------------ cookies for yt-dlp

    /// <summary>
    /// Shares the YouTube sign-in with yt-dlp (age-restricted / members videos in the native player).
    /// The saved jar is protected with Windows DPAPI.
    /// </summary>
    private async Task ExportCookiesAsync(bool force)
    {
        if (_core == null || !SettingsService.Current.YouTubeUseCookies) return;
        if (!force && DateTime.UtcNow - _lastCookieExport < TimeSpan.FromMinutes(10)) return;
        _lastCookieExport = DateTime.UtcNow;
        int revision = YouTubeCookies.Revision;
        try
        {
            var cookies = await _core.CookieManager.GetCookiesAsync("https://www.youtube.com");
            if (revision != YouTubeCookies.Revision) return;
            if (!cookies.Any(c => c.Name is "SID" or "__Secure-3PSID" or "LOGIN_INFO")) { YouTubeCookies.Clear(); return; }
            var sb = new StringBuilder("# Netscape HTTP Cookie File\n# Exported by Nava Player for yt-dlp\n\n");
            foreach (var c in cookies)
            {
                var domain = c.Domain;
                bool sub = domain.StartsWith('.');
                long exp = c.IsSession ? 0 : new DateTimeOffset(c.Expires.ToUniversalTime()).ToUnixTimeSeconds();
                sb.Append(c.IsHttpOnly ? "#HttpOnly_" : "").Append(domain).Append('\t')
                  .Append(sub ? "TRUE" : "FALSE").Append('\t')
                  .Append(c.Path).Append('\t')
                  .Append(c.IsSecure ? "TRUE" : "FALSE").Append('\t')
                  .Append(exp).Append('\t')
                  .Append(c.Name).Append('\t')
                  .Append(c.Value).Append('\n');
            }
            YouTubeCookies.StoreExport(sb.ToString(), revision);
        }
        catch (Exception ex) { Log.Warn("cookie export failed: " + ex.Message); }
    }

    // ------------------------------------------------------------------ fullscreen

    private void SetFullscreen(bool on)
    {
        Toolbar.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        if (Web.Parent is Grid g && g.Parent is Border b)
        {
            b.Margin = on ? new Thickness(0) : new Thickness(12, 0, 12, 12);
            b.CornerRadius = on ? new CornerRadius(0) : (CornerRadius)FindResource("Radius");
        }
        _window.SetWebFullscreen(on);
    }

    public void Shutdown()
    {
        _closed = true;
        SettingsService.Changed -= PushSettings;
        ThemeService.SkinChanged -= ApplyColorScheme;
        _settingsController?.Close();
        _settingsController = null;
    }

    // ------------------------------------------------------------------ page script

    /// <summary>Main-world helper: relays extension status, reports the account, adds the "play in Nava" button.</summary>
    private static string PageScript => !L.En ? PageScriptFa : PageScriptFa
        .Replace("'پخش در نوا پلیر (کیفیت بالاتر، زیرنویس فارسی)'", "'Play in Nava Player (higher quality, translated subtitles)'")
        .Replace("'پخش در نوا پلیر'", "'Play in Nava Player'");

    private const string PageScriptFa = @"
(() => {
  if (window.top !== window) return;
  if (!/(^|\.)youtube\.com$/.test(location.hostname)) return;
  const post = (o) => { try { window.chrome.webview.postMessage(o); } catch (e) {} };

  window.addEventListener('message', (e) => {
    if (e.source !== window || !e.data || typeof e.data !== 'object') return;
    if (e.data.__nava === 'status') post({ type: 'ext-status', data: e.data });
    else if (e.data.__nava === 'bridge-ready') post({ type: 'bridge-ready' });
  });

  const NS = 'http://www.w3.org/2000/svg';
  function el(name, attrs) {
    const n = document.createElementNS(NS, name);
    for (const k in attrs) n.setAttribute(k, attrs[k]);
    return n;
  }
  function makeButton() {
    const b = document.createElement('button');
    b.className = 'ytp-button nava-play-native';
    b.setAttribute('aria-label', 'پخش در نوا پلیر');
    b.title = 'پخش در نوا پلیر (کیفیت بالاتر، زیرنویس فارسی)';
    b.style.cssText = 'display:inline-flex;align-items:center;justify-content:center;vertical-align:top;';
    const svg = el('svg', { viewBox: '0 0 36 36', width: '100%', height: '100%' });
    const defs = el('defs', {});
    const grad = el('linearGradient', { id: 'navaGrad', x1: '0', y1: '0', x2: '1', y2: '1' });
    grad.appendChild(el('stop', { offset: '0', 'stop-color': '#7C5CFF' }));
    grad.appendChild(el('stop', { offset: '1', 'stop-color': '#22D3EE' }));
    defs.appendChild(grad);
    svg.appendChild(defs);
    svg.appendChild(el('rect', { x: '8', y: '8', width: '20', height: '20', rx: '6', fill: 'url(#navaGrad)' }));
    svg.appendChild(el('path', { d: 'M15 13.2v9.6c0 .8.9 1.3 1.6.9l7.2-4.8c.6-.4.6-1.3 0-1.7l-7.2-4.8c-.7-.5-1.6 0-1.6.8z', fill: '#fff' }));
    b.appendChild(svg);
    b.addEventListener('click', (ev) => {
      ev.stopPropagation(); ev.preventDefault();
      const v = document.querySelector('video');
      const t = v ? v.currentTime : 0;
      if (v) v.pause();
      post({ type: 'play-native', url: location.href, time: t });
    }, true);
    return b;
  }
  function ensureButton() {
    if (!location.pathname.startsWith('/watch')) return;
    const bar = document.querySelector('#movie_player .ytp-right-controls');
    if (!bar || bar.querySelector('.nava-play-native')) return;
    bar.insertBefore(makeButton(), bar.firstChild);
  }
  setInterval(ensureButton, 1200);

  let lastAccount = '';
  function reportAccount() {
    const img = document.querySelector('#avatar-btn img, ytd-topbar-menu-button-renderer #avatar-btn img#img');
    const signIn = document.querySelector('ytd-masthead a[href*=""accounts.google.com/ServiceLogin""]');
    const src = img && img.src && !img.src.startsWith('data:') ? img.src : '';
    const key = (signIn ? 'out' : 'in') + src;
    if (key === lastAccount) return;
    lastAccount = key;
    post({ type: 'account', avatar: src || null, signedOut: !!signIn || !src });
  }
  setInterval(reportAccount, 3000);
})();";
}
