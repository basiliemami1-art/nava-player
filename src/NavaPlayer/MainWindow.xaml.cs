using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using NavaPlayer.Controls;
using NavaPlayer.Interop;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Views;

namespace NavaPlayer;

public partial class MainWindow : Window
{
    private YouTubePage? _youtube;
    private SettingsPage? _settings;
    private string _page = "home";
    private bool _fullscreen;
    private WindowState _stateBeforeFullscreen;
    private bool _maxHover;
    private MediaSession? _media;
    private readonly NativeVideoHost _videoHost;
    private readonly PlayerOverlayWindow _overlay;

    public PlayerViewModel Vm { get; }
    /// <summary>The player UI; it lives in <see cref="PlayerOverlayWindow"/> above the native video.</summary>
    public PlayerPage Player { get; }
    internal YouTubePage? YouTube => _youtube;
    public static bool IsTestMode => Environment.GetEnvironmentVariable("NAVA_TEST") == "1";
    public bool IsFullscreen => _fullscreen;
    public string CurrentPage => _page;

    public MainWindow()
    {
        InitializeComponent();
        RestoreBounds_();
        if (IsTestMode)
        {
            // Automated UI checks: render off-screen and never steal focus.
            ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual;
            WindowState = WindowState.Normal;
            Width = 1280;
            Height = 760;
            Left = SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth + 40;
            Top = SystemParameters.VirtualScreenTop;
        }
        SourceInitialized += OnSourceInitialized;
        var hwnd = new WindowInteropHelper(this).EnsureHandle();

        // mpv presents into its own child window (--wid) — created before mpv starts.
        _videoHost = new NativeVideoHost(hwnd);
        Vm = new PlayerViewModel(Dispatcher, _videoHost.Handle);
        DataContext = Vm;
        Vm.GpuName = GpuInfo.RenderAdapterName();
        Vm.ChooseSubtitleTarget = (items, file) =>
        {
            var panel = new StackPanel { Margin = new Thickness(18) };
            var chooser = new ComboBox { ItemsSource = items, DisplayMemberPath = "Source", Margin = new Thickness(0,12,0,16) };
            var apply = new Button { Content = L.T("اتصال زیرنویس", "Attach subtitle"), IsDefault = true, IsEnabled = false };
            var dialog = new Window { Owner = this, Title = L.T("انتخاب فیلم", "Choose a video"),
                FlowDirection = L.Flow, Width = 540, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = panel };
            dialog.SetResourceReference(BackgroundProperty, "Bg1");
            dialog.SetResourceReference(ForegroundProperty, "Text");
            panel.Children.Add(new TextBlock { Text = Path.GetFileName(file), TextWrapping = TextWrapping.Wrap });
            panel.Children.Add(chooser);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            buttons.Children.Add(apply);
            buttons.Children.Add(new Button { Content = L.T("رد کردن", "Skip"), IsCancel = true, Margin = new Thickness(8,0,0,0) });
            panel.Children.Add(buttons);
            chooser.SelectionChanged += (_, _) => apply.IsEnabled = chooser.SelectedItem != null;
            apply.Click += (_, _) => dialog.DialogResult = true;
            return dialog.ShowDialog() == true ? chooser.SelectedItem as PlaylistItem : null;
        };
        Vm.VideoClicked += () => { if (_page != "player") ShowPage("player"); };
        Vm.PageLinksFound += (item, scan) => Dispatcher.BeginInvoke(() => ChoosePageLink(item, scan));
        ReminderService.Due += ShowReminder;
        _reminderTimer = new DispatcherTimer(TimeSpan.FromSeconds(15), DispatcherPriority.Background, (_, _) => ReminderService.Tick(), Dispatcher);
        _reminderTimer.Start();

        Player = new PlayerPage();
        Player.Initialize(Vm, this);
        _overlay = new PlayerOverlayWindow(this, Player);
        Home.Stage.Lit += light => { _filmLight = light; LightRoom(); };
        Home.Initialize(this);
        _media = MediaSession.TryCreate(hwnd, Vm, Dispatcher);

        Vm.SpeechPackNeeded += language => OpenSpeechPack(language);
        Vm.PropertyChanged += OnVmChanged;
        Vm.MediaStarted += () =>
        {
            // the TV page plays the chosen channel in its own preview
            if (_page != "player" && _page != "youtube" && _page != "tv") ShowPage("player");
            if (!IsTestMode) JumpListService.UpdateSoon();
        };
        ThemeService.SkinChanged += ApplySkinExtras;
        SettingsService.Changed += ApplySkinExtras;

        Loaded += OnLoaded;
        Closing += OnClosing;
        StateChanged += (_, _) => { UpdateMaximizedLayout(); SyncVideoLayers(); };
        LocationChanged += (_, _) => SyncVideoLayers();
        LayoutUpdated += (_, _) => SyncVideoLayers();
        PreviewKeyDown += OnPreviewKeyDown;
        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        DragLeave += (_, _) => DropHint.Visibility = Visibility.Collapsed;
        Drop += OnDrop;

        UpdateThumbButtons();
        ApplySkinExtras();
        TestHook.Start(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ShowPage(App.StartupArgs.Any(a => !a.StartsWith("--")) ? "player" : "home");
        if (App.StartupArgs.Length > 0) HandleExternalArgs(App.StartupArgs, activate: false);
        if (!IsTestMode) Dispatcher.BeginInvoke(JumpListService.Update, DispatcherPriority.ApplicationIdle);
        PrivateStore.NoticeAdded += () => Dispatcher.BeginInvoke(ShowStorageNotices, DispatcherPriority.Background);
        Dispatcher.BeginInvoke(() =>
        {
            ShowStorageNotices();
            var keys = UnreadableCredentials.Labels;
            if (keys.Count > 0)
                ShowToast(Controls.Glyphs.Warning, string.Format(L.T(
                    "کلید ذخیره‌شدهٔ {0} روی این رایانه خوانده نشد. لطفاً در تنظیمات دوباره واردش کنید؛ بقیهٔ تنظیمات شما مثل همیشه ذخیره می‌شوند.",
                    "The saved {0} key couldn't be read on this PC. Please enter it again in Settings; all your other settings are saved as usual."),
                    string.Join(L.T("، ", ", "), keys)), error: true, seconds: 12);
            if (!IsTestMode && SettingsService.IsFirstRun) WelcomeWindow.ShowFor(this);
        }, DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Tells the user once when saved data could not be read, and what happens to it.</summary>
    private void ShowStorageNotices()
    {
        foreach (var n in PrivateStore.TakeNotices())
        {
            string what = n.File.ToLowerInvariant() switch
            {
                "settings.json" => L.T("تنظیمات", "settings"),
                "history.json" => L.T("تاریخچهٔ تماشا", "watch history"),
                "playlist.json" => L.T("صف پخش", "play queue"),
                "bookmarks.json" => L.T("نشانک‌ها", "bookmarks"),
                "music-playlists.json" => L.T("پلی‌لیست‌های موسیقی", "music playlists"),
                "media-servers.json" => L.T("سرورهای شبکه", "network servers"),
                "media-progress.json" => L.T("پیشرفت تماشا", "watch progress"),
                "media-catalog.json" => L.T("فهرست کتابخانه", "library index"),
                "library-overrides.json" => L.T("اصلاح عنوان‌های کتابخانه", "library title fixes"),
                _ => n.File,
            };
            ShowToast(Controls.Glyphs.Warning, n.DiskFull
                ? string.Format(L.T(
                    "دیسک پر است و {0} ذخیره نشد. کمی جا باز کنید؛ نوا با تغییر بعدی دوباره ذخیره می‌کند.",
                    "The disk is full, so your {0} couldn't be saved. Please free up some space; Nava saves again at the next change."), what)
                : n.SetAside
                ? string.Format(L.T(
                    "{0} ذخیره‌شده روی این رایانه خوانده نشد، پس نوا با {0} تازه شروع کرد. فایل قبلی به‌عنوان نسخهٔ پشتیبان کنارش نگه داشته شد و از این به بعد تغییرات شما عادی ذخیره می‌شوند.",
                    "Your saved {0} couldn't be read on this PC, so Nava started fresh. The old file was kept next to it as a backup, and from now on your changes are saved as usual."), what)
                : string.Format(L.T(
                    "{0} ذخیره‌شده باز نشد (برنامهٔ دیگری از آن استفاده می‌کند یا دسترسی نیست). فایل دست‌نخورده ماند و تغییرات آن در این اجرا ذخیره نمی‌شود؛ نوا را دوباره باز کنید.",
                    "Your saved {0} couldn't be opened (another program is using it, or access is denied). It was left untouched and changes to it aren't saved this session; please restart Nava."), what),
                error: true, seconds: 12);
        }
    }

    public void HandleExternalArgs(string[] args, bool activate = true)
    {
        if (activate)
        {
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
            Topmost = !Topmost; Topmost = !Topmost; // bring to front reliably
        }
        if (args.Contains(JumpListService.YouTubeSwitch)) ShowPage("youtube");
        if (args.Contains(JumpListService.OpenUrlSwitch)) Dispatcher.BeginInvoke(() => OpenUrlDialog(null), DispatcherPriority.Loaded);
        if (args.Contains(JumpListService.OpenFileSwitch)) Dispatcher.BeginInvoke(() => { ShowPage("player"); Player.OpenFileDialog(); }, DispatcherPriority.Loaded);
        args = args.Where(a => !a.StartsWith("--")).ToArray();
        var paths = args.Where(a => File.Exists(a) || Directory.Exists(a)).ToList();
        var urls = args.Where(a => !paths.Contains(a) && Uri.TryCreate(a, UriKind.Absolute, out var u) && !u.IsFile).ToList();
        if (paths.Count > 0) { ShowPage("player"); Vm.OpenPaths(paths); }
        else if (urls.Count > 0) { ShowPage("player"); _ = Vm.OpenUrlAsync(urls[0]); }
    }

    // ------------------------------------------------------------------ pages

    private void OnNav(object sender, RoutedEventArgs e)
    {
        if (sender == NavLibrary) { ShowPage("library"); return; }
        if (sender == NavMusic) { ShowPage("music"); return; }
        if (sender == NavHome) ShowPage("home");
        else if (sender == NavPlayer) ShowPage("player");
        else if (sender == NavYouTube) ShowPage("youtube");
        else if (sender == NavTv) ShowPage("tv");
        else if (sender == NavSettings) ShowPage("settings");
    }

    // the film on the home stage lights the window there; the other pages have the skin's own light
    private (Color A, Color B)? _filmLight;
    private void LightRoom() => Glow.Light(_page == "home" ? _filmLight : null);

    public void ShowPage(string page)
    {
        if (_fullscreen && page != "player") ToggleFullscreen();
        bool changed = _page != page;
        _page = page;
        Home.Visibility = page == "home" ? Visibility.Visible : Visibility.Collapsed;
        PlayerSlot.Visibility = page == "player" ? Visibility.Visible : Visibility.Collapsed;
        LibraryHost.Visibility = page == "library" ? Visibility.Visible : Visibility.Collapsed;
        MusicHost.Visibility = page == "music" ? Visibility.Visible : Visibility.Collapsed;
        if (page == "library" && LibraryHost.Content == null) LibraryHost.Content = new MediaLibraryPage(this, false);
        if (page == "music" && MusicHost.Content == null) MusicHost.Content = new MediaLibraryPage(this, true);

        if (page == "youtube" && _youtube == null)
        {
            _youtube = new YouTubePage();
            _youtube.Initialize(this);
            YouTubeHost.Content = _youtube;
        }
        if (page == "settings" && _settings == null)
        {
            _settings = new SettingsPage();
            _settings.Initialize(this);
            SettingsHost.Content = _settings;
        }
        if (page == "tv" && LiveTv == null)
        {
            LiveTv = new LiveTvPage();
            LiveTv.Initialize(this);
            LiveTvHost.Content = LiveTv;
        }
        LiveTvHost.Visibility = page == "tv" ? Visibility.Visible : Visibility.Collapsed;
        if (page == "tv") LiveTv?.OnShown(); else LiveTv?.OnHidden();
        YouTubeHost.Visibility = page == "youtube" ? Visibility.Visible : Visibility.Collapsed;
        SettingsHost.Visibility = page == "settings" ? Visibility.Visible : Visibility.Collapsed;

        var radio = page switch { "home" => NavHome, "player" => NavPlayer, "library" => NavLibrary, "music" => NavMusic, "youtube" => NavYouTube, "tv" => NavTv, _ => NavSettings };
        if (radio.IsChecked != true) radio.IsChecked = true;

        if (page == "player") FocusPlayer();
        if (page == "youtube") _youtube?.OnShown();
        if (page == "home") Home.Refresh();
        if (changed) LightRoom();
        if (changed && page == "home") AnimateIn(Home);
        if (changed && page == "settings") AnimateIn(SettingsHost);
        if (changed && page == "tv") AnimateIn(LiveTvHost);
        UpdateMiniPlayer();
        UpdateCaption();
        SyncVideoLayers();
    }

    /// <summary>Keyboard focus for player shortcuts stays in the main window (the overlay never activates).</summary>
    public void FocusPlayer()
    {
        if (_page == "player") PlayerSlot.Focus();
    }

    /// <summary>
    /// Keeps the native video window and the player overlay window exactly over their slots:
    /// the player page, or the mini player on other pages. Cheap to call often.
    /// </summary>
    private void SyncVideoLayers()
    {
        if (_overlay == null || _videoHost == null) return;
        var hwnd = new WindowInteropHelper(this).Handle;
        bool shown = IsVisible && WindowState != WindowState.Minimized && hwnd != IntPtr.Zero;
        bool onPlayer = shown && _page == "player" && PlayerSlot.IsVisible && PlayerSlot.ActualWidth > 1;
        bool onMini = shown && !onPlayer && MiniPlayer.IsVisible && MiniVideoSlot.ActualWidth > 1;
        bool onTv = shown && !onPlayer && _page == "tv" && LiveTv is { PreviewVisible: true };
        bool video = Vm.HasMedia && !Vm.IsAudioOnly;

        // Fullscreen: video and controls cover the whole window, taken from the window itself —
        // a slot measured through WPF layout can round a pixel short at 150–300% scaling.
        bool full = (_fullscreen || _webFullscreen) && onPlayer;
        if (onPlayer && (full ? TryWindowRect(hwnd, out var r) : TryScreenRect(PlayerSlot, out r)))
        {
            _overlay.Place(r.X, r.Y, r.W, r.H, true);
            _overlay.KeepAboveOwner(hwnd);
            var c = full ? (X: 0, Y: 0, r.W, r.H) : ToClient(hwnd, r);
            // Inside the page's rounded frame the picture gets the same rounded corners.
            double radiusDip = full ? 0 : PageInnerRadius();
            Player.SetCornerRadius(radiusDip);
            int radiusPx = (int)Math.Round(radiusDip * VisualTreeHelper.GetDpi(this).DpiScaleX);
            if (_pip == null) _videoHost.Place(c.X, c.Y, c.W, c.H, video, radiusPx, allCorners: true);
        }
        else
        {
            _overlay.Place(0, 0, 0, 0, false);
            if (_pip != null) return; // the picture is in the small window
            if (onTv && TryScreenRect(LiveTv!.PreviewArea, out var tv))
            {
                // the TV page's preview: the channel plays beside the list
                var c = ToClient(hwnd, tv);
                int radius = (int)Math.Round(12 * VisualTreeHelper.GetDpi(this).DpiScaleX);
                _videoHost.Place(c.X, c.Y, c.W, c.H, video && !LiveTv.HoldingPreview, radius, allCorners: true);
            }
            else if (onMini && TryScreenRect(MiniVideoSlot, out var m))
            {
                var c = ToClient(hwnd, m);
                int radius = (int)Math.Round(16 * VisualTreeHelper.GetDpi(this).DpiScaleX);
                _videoHost.Place(c.X, c.Y, c.W, c.H, video, radius);
            }
            else _videoHost.Place(0, 0, 1, 1, false);
        }
    }

    private static bool TryScreenRect(FrameworkElement el, out (int X, int Y, int W, int H) rect)
    {
        rect = default;
        if (PresentationSource.FromVisual(el) == null) return false;
        // PointToScreen accounts for DPI and for the right-to-left mirroring of the window.
        var a = el.PointToScreen(new Point(0, 0));
        var b = el.PointToScreen(new Point(el.ActualWidth, el.ActualHeight));
        int x = (int)Math.Round(Math.Min(a.X, b.X)), y = (int)Math.Round(Math.Min(a.Y, b.Y));
        rect = (x, y, (int)Math.Round(Math.Abs(b.X - a.X)), (int)Math.Round(Math.Abs(b.Y - a.Y)));
        return rect.W > 0 && rect.H > 0;
    }

    /// <summary>Corner radius of the player area inside the page frame (frame radius minus its border).</summary>
    internal double PageInnerRadius()
    {
        var cr = PageFrame.CornerRadius.TopLeft;
        return Math.Max(0, cr - PageFrame.BorderThickness.Left);
    }

    private static bool TryWindowRect(IntPtr hwnd, out (int X, int Y, int W, int H) rect)
    {
        rect = default;
        if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var wr)) return false;
        rect = (wr.Left, wr.Top, wr.Right - wr.Left, wr.Bottom - wr.Top);
        return rect.W > 0 && rect.H > 0;
    }

    private static (int X, int Y, int W, int H) ToClient(IntPtr hwnd, (int X, int Y, int W, int H) r)
    {
        // WPF gives right-to-left windows WS_EX_LAYOUTRTL: client x then runs from the right edge,
        // and a child's position is that of its right edge.
        bool mirrored = ((long)Win32.GetWindowLongPtr(hwnd, -20 /* GWL_EXSTYLE */) & 0x00400000L) != 0;
        var p = new Win32.POINT { X = mirrored ? r.X + r.W : r.X, Y = r.Y };
        Win32.ScreenToClient(hwnd, ref p);
        return (p.X, p.Y, r.W, r.H);
    }

    /// <summary>Page entrance: a short fade with a small upward slide.</summary>
    private static void AnimateIn(FrameworkElement el)
    {
        if (el.RenderTransform is not TranslateTransform tt || tt.IsFrozen)
        {
            tt = new TranslateTransform();
            el.RenderTransform = tt;
        }
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease });
        tt.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
    }

    public void OpenYouTube(string? url = null)
    {
        ShowPage("youtube");
        if (url != null) _youtube?.Navigate(url);
    }

    // ------------------------------------------------------------------ vm glue

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.HasMedia):
                UpdateMiniPlayer();
                UpdateCaption();
                UpdateThumbButtons();
                SyncVideoLayers();
                break;
            case nameof(PlayerViewModel.IsAudioOnly):
                SyncVideoLayers();
                break;
            case nameof(PlayerViewModel.Title):
                UpdateCaption();
                break;
            case nameof(PlayerViewModel.IsPaused):
                UpdateThumbButtons();
                break;
            case nameof(PlayerViewModel.Position):
                if (MiniPlayer.Visibility == Visibility.Visible && Vm.Duration > 0)
                    MiniProgress.Width = 330 * Math.Clamp(Vm.Position / Vm.Duration, 0, 1);
                break;
        }
    }

    private void UpdateCaption()
    {
        var t = Vm.HasMedia && !string.IsNullOrWhiteSpace(Vm.Title) ? Vm.Title : "";
        WindowCaption.Text = t;
        WindowCaption.FlowDirection = StartsRtl(t) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        Title = t.Length > 0 ? L.T($"{t} — نوا پلیر", $"{t} — Nava Player") : L.T("نوا پلیر", "Nava Player");
    }

    /// <summary>Direction of the first strong character (Persian/Arabic/Hebrew → RTL).</summary>
    public static bool StartsRtl(string s)
    {
        foreach (var ch in s)
        {
            if (ch is >= '\u0590' and <= '\u08FF' or >= '\uFB1D' and <= '\uFEFC') return true;
            if (char.IsLetter(ch)) return false;
        }
        return false;
    }

    private void UpdateMiniPlayer()
    {
        bool show = Vm.HasMedia && !_fullscreen && !_webFullscreen && _pip == null && (_page is "home" or "settings");
        MiniPlayer.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnMiniClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return;
        ShowPage("player");
    }

    private void OnMiniClose(object sender, RoutedEventArgs e) => Vm.Stop();

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    // ------------------------------------------------------------------ taskbar

    private ImageSource? _imgPlay, _imgPause, _imgPrev, _imgNext;

    private void UpdateThumbButtons()
    {
        _imgPlay ??= Glyphs.Image(Glyphs.Play, Brushes.White);
        _imgPause ??= Glyphs.Image(Glyphs.Pause, Brushes.White);
        _imgPrev ??= Glyphs.Image(Glyphs.Previous, Brushes.White);
        _imgNext ??= Glyphs.Image(Glyphs.Next, Brushes.White);
        ThumbPrev.ImageSource = _imgPrev;
        ThumbNext.ImageSource = _imgNext;
        ThumbPlay.ImageSource = Vm.HasMedia && !Vm.IsPaused ? _imgPause : _imgPlay;
        ThumbPlay.Description = Vm.HasMedia && !Vm.IsPaused ? L.T("مکث", "Pause") : L.T("پخش", "Play");
    }

    private void OnThumbPrev(object? sender, EventArgs e) => Vm.Previous();
    private void OnThumbPlay(object? sender, EventArgs e) => Vm.PlayPause();
    private void OnThumbNext(object? sender, EventArgs e) => Vm.Next();

    // ------------------------------------------------------------------ window chrome

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnPinButton(object sender, RoutedEventArgs e) => ToggleTopmost();

    public void ToggleTopmost()
    {
        Topmost = !Topmost;
        PinButton.Content = Topmost ? "" : "";
        PinButton.Foreground = Topmost ? (Brush)FindResource("AccentInk") : (Brush)FindResource("TextDim");
        ShowToast(Topmost ? "" : "", Topmost ? L.T("پنجره همیشه روی بقیه می‌ماند", "The window now stays on top of others") : L.T("حالت همیشه رو خاموش شد", "Always on top is off"));
    }

    private void OnSkinButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SkinButton, Placement = PlacementMode.Bottom, FlowDirection = L.Flow };
        foreach (var skin in ThemeService.Skins)
        {
            var swatch = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(6),
                Background = new LinearGradientBrush(skin.Accent, skin.Accent2, 45),
                BorderBrush = new SolidColorBrush(skin.Bg0), BorderThickness = new Thickness(2),
            };
            var item = new MenuItem
            {
                Header = skin.Name,
                Icon = swatch,
                IsCheckable = true,
                IsChecked = ThemeService.Current.Id == skin.Id,
                InputGestureText = skin.IsLight ? L.T("روشن", "Light") : "",
            };
            item.Click += (_, _) => ApplySkin(skin.Id);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var glass = new MenuItem { Header = L.T("جلوهٔ شیشه‌ای ویندوز ۱۱", "Windows 11 glass effect"), IsCheckable = true, IsChecked = SettingsService.Current.Translucent };
        glass.Click += (_, _) => { SettingsService.Current.Translucent = !SettingsService.Current.Translucent; ApplySkin(SettingsService.Current.Skin); };
        menu.Items.Add(glass);
        menu.IsOpen = true;
    }

    public void ApplySkin(string id)
    {
        SettingsService.Current.Skin = id;
        SettingsService.Save();
        ThemeService.Apply(id, SettingsService.Current.Translucent);
        UpdateChromeForTranslucency();
    }

    private void ApplySkinExtras()
    {
        Glow.Visibility = SettingsService.Current.ShowAmbientGlow ? Visibility.Visible : Visibility.Collapsed;
        Glow.Refresh();
    }

    private void UpdateChromeForTranslucency()
    {
        bool t = SettingsService.Current.Translucent;
        Chrome.GlassFrameThickness = t ? new Thickness(-1) : new Thickness(0);
        ThemeService.ApplyWindowFrame(this, t);
        HideNativeCaptionButtons(t);
    }

    // For the translucent (Mica) look the Windows frame is extended over the whole window, and
    // Windows then draws its own minimize/maximize/close into it — mirrored to the left edge of
    // this right-to-left window, faintly visible through the see-through title bar. Without the
    // system-menu style Windows draws no caption buttons at all; ours stay, as do minimize,
    // maximize, snap and the taskbar (they depend on the min/max box styles, which are kept).
    private const int WM_STYLECHANGING = 0x007C;
    private const int GWL_STYLE = -16;
    private const uint WS_SYSMENU = 0x00080000;
    private bool _hideNativeCaption;

    [StructLayout(LayoutKind.Sequential)]
    private struct STYLESTRUCT { public uint styleOld; public uint styleNew; }
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    private void HideNativeCaptionButtons(bool hide)
    {
        _hideNativeCaption = hide;
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        long style = (long)Win32.GetWindowLongPtr(hwnd, GWL_STYLE);
        long want = hide ? style & ~(long)WS_SYSMENU : style | WS_SYSMENU;
        if (want == style) return;
        SetWindowLongPtr(hwnd, GWL_STYLE, (IntPtr)want);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, 0x2 /*NOSIZE*/ | 0x1 /*NOMOVE*/ | 0x4 /*NOZORDER*/ | 0x10 /*NOACTIVATE*/ | SWP_FRAMECHANGED);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var src = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        src?.AddHook(WndProc);
        UpdateChromeForTranslucency();
        UpdateMaximizedLayout();
    }

    private void UpdateMaximizedLayout()
    {
        if (_fullscreen || _webFullscreen) { Root.Margin = new Thickness(0); return; }
        if (WindowState == WindowState.Maximized)
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 96;
            int frame = GetSystemMetricsForDpi(32 /*SM_CXSIZEFRAME*/, dpi) + GetSystemMetricsForDpi(92 /*SM_CXPADDEDBORDER*/, dpi);
            double pad = frame * 96.0 / dpi;
            Root.Margin = new Thickness(pad);
            MaxButton.Content = "";
            MaxButton.ToolTip = L.T("بازگرداندن", "Restore down");
        }
        else
        {
            Root.Margin = new Thickness(0);
            MaxButton.Content = "";
            MaxButton.ToolTip = L.T("بزرگ‌کردن", "Maximize");
        }
    }

    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    private const int HTMAXBUTTON = 9;
    private const int WM_NCMOUSEMOVE = 0x00A0;
    private const int WM_NCMOUSEHOVER = 0x02A0;
    private const int WM_NCMOUSELEAVE = 0x02A2;
    private const int WM_WINDOWPOSCHANGED = 0x0047;
    private const int WM_NCLBUTTONDOWN = 0x00A1;
    private const int WM_NCLBUTTONUP = 0x00A2;
    private const int WM_NCLBUTTONDBLCLK = 0x00A3;
    private const int WM_NCRBUTTONDOWN = 0x00A4;
    private const int WM_NCRBUTTONUP = 0x00A5;

    [StructLayout(LayoutKind.Sequential)]
    private struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }
    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
    private bool _ncTracking;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case Win32.WM_NCHITTEST:
                // Hovering our maximize button shows Windows 11 snap layouts.
                if (!_fullscreen && !_webFullscreen && IsOverMaxButton(lParam))
                {
                    handled = true;
                    SetMaxHover(true);
                    return new IntPtr(HTMAXBUTTON);
                }
                SetMaxHover(false);
                break;
            // Over our maximize button Windows is told "this is the maximize button" (for the snap
            // layouts flyout). Left to DefWindowProc, those non-client mouse messages make Windows
            // hot-track and paint its OWN caption buttons — mirrored to the left edge, because the
            // window is right-to-left. So they are handled here and never reach DefWindowProc.
            case WM_NCMOUSEMOVE:
            case WM_NCMOUSEHOVER:
                if (wParam.ToInt32() == HTMAXBUTTON)
                {
                    SetMaxHover(true);
                    if (!_ncTracking)
                    {
                        var tme = new TRACKMOUSEEVENT { cbSize = Marshal.SizeOf<TRACKMOUSEEVENT>(), dwFlags = 0x10 /*TME_NONCLIENT*/ | 0x2 /*TME_LEAVE*/, hwndTrack = hwnd };
                        _ncTracking = TrackMouseEvent(ref tme);
                    }
                    handled = true;
                    return IntPtr.Zero;
                }
                SetMaxHover(false);
                break;
            case WM_STYLECHANGING:
                // WPF rebuilds the style when WindowStyle/ResizeMode change (fullscreen): keep the
                // system menu out while the translucent frame is on.
                if (_hideNativeCaption && wParam.ToInt32() == GWL_STYLE)
                {
                    var ss = Marshal.PtrToStructure<STYLESTRUCT>(lParam);
                    ss.styleNew &= ~WS_SYSMENU;
                    Marshal.StructureToPtr(ss, lParam, false);
                }
                break;
            case WM_NCMOUSELEAVE:
                _ncTracking = false;
                SetMaxHover(false);
                handled = true;
                return IntPtr.Zero;
            case WM_NCLBUTTONDBLCLK:
            case WM_NCRBUTTONDOWN:
            case WM_NCRBUTTONUP:
                if (wParam.ToInt32() == HTMAXBUTTON) { handled = true; return IntPtr.Zero; }
                break;
            case WM_WINDOWPOSCHANGED:
                // Any restacking of this window (activation, fullscreen, snap) must keep the
                // player controls overlay directly above it.
                _overlay?.KeepAboveOwner(hwnd);
                break;
            case WM_NCLBUTTONDOWN:
                if (wParam.ToInt32() == HTMAXBUTTON) { handled = true; return IntPtr.Zero; }
                break;
            case WM_NCLBUTTONUP:
                if (wParam.ToInt32() == HTMAXBUTTON)
                {
                    handled = true;
                    SetMaxHover(false);
                    OnMaximize(this, new RoutedEventArgs());
                    return IntPtr.Zero;
                }
                break;
            case Win32.WM_APPCOMMAND:
                int cmd = (int)((lParam.ToInt64() >> 16) & 0x0FFF);
                switch (cmd)
                {
                    case 14: Vm.PlayPause(); handled = true; break;       // APPCOMMAND_MEDIA_PLAY_PAUSE
                    case 46: if (Vm.IsPaused) Vm.PlayPause(); handled = true; break; // MEDIA_PLAY
                    case 47: if (!Vm.IsPaused) Vm.PlayPause(); handled = true; break; // MEDIA_PAUSE
                    case 11: Vm.Next(); handled = true; break;            // NEXTTRACK
                    case 12: Vm.Previous(); handled = true; break;        // PREVIOUSTRACK
                    case 13: Vm.Stop(); handled = true; break;            // STOP
                }
                if (handled) return new IntPtr(1);
                break;
        }
        return IntPtr.Zero;
    }

    private bool IsOverMaxButton(IntPtr lParam)
    {
        if (!MaxButton.IsVisible) return false;
        int x = (short)(lParam.ToInt64() & 0xFFFF);
        int y = (short)((lParam.ToInt64() >> 16) & 0xFFFF);
        try
        {
            var topLeft = MaxButton.PointToScreen(new Point(0, 0));
            var bottomRight = MaxButton.PointToScreen(new Point(MaxButton.ActualWidth, MaxButton.ActualHeight));
            double l = Math.Min(topLeft.X, bottomRight.X), r = Math.Max(topLeft.X, bottomRight.X);
            return x >= l && x < r && y >= topLeft.Y && y < bottomRight.Y;
        }
        catch { return false; }
    }

    private void SetMaxHover(bool on)
    {
        if (_maxHover == on) return;
        _maxHover = on;
        MaxButton.Background = on ? (Brush)FindResource("Bg3") : Brushes.Transparent;
    }

    // ------------------------------------------------------------------ fullscreen

    private Rect _boundsBeforeFullscreen;

    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    // No SWP_NOOWNERZORDER here: the player overlay (an owned window) must stay above the window.
    private const uint SWP_FRAMECHANGED = 0x0020, SWP_SHOWWINDOW = 0x0040;

    /// <summary>Player fullscreen (F / double-click): covers the whole monitor, taskbar included.</summary>
    public void ToggleFullscreen()
    {
        if (_webFullscreen) return;
        if (_pip != null) ExitPip(activateMain: true); // the whole screen needs the picture back here
        if (!_fullscreen)
        {
            if (_page != "player") ShowPage("player");
            _fullscreen = true;
            EnterFullscreenFrame();
        }
        else
        {
            _fullscreen = false;
            ExitFullscreenFrame();
        }
        Player.OnFullscreenChanged(_fullscreen);
        SyncVideoLayers();
        Dispatcher.BeginInvoke(SyncVideoLayers, DispatcherPriority.Loaded);
    }

    /// <summary>YouTube's own fullscreen button: same treatment around the web view.</summary>
    public void SetWebFullscreen(bool on)
    {
        if (on == _webFullscreen || _fullscreen) return;
        _webFullscreen = on;
        if (on) EnterFullscreenFrame();
        else ExitFullscreenFrame();
    }

    private void EnterFullscreenFrame()
    {
        _stateBeforeFullscreen = WindowState;
        _boundsBeforeFullscreen = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;

        TitleRow.Height = new GridLength(0);
        TitleBar.Visibility = Visibility.Collapsed;
        NavColumn.Width = new GridLength(0);
        NavRail.Visibility = Visibility.Collapsed;
        PageFrame.Margin = new Thickness(0);
        PageFrame.CornerRadius = new CornerRadius(0);
        PageFrame.BorderThickness = new Thickness(0);
        PlayerSlot.CornerRadius = new CornerRadius(0);
        MiniPlayer.Visibility = Visibility.Collapsed;
        Chrome.CaptionHeight = 0;
        Chrome.ResizeBorderThickness = new Thickness(0);
        Root.Margin = new Thickness(0);
        // Nothing but black may ever show around the picture: not a light skin's background, and
        // not the see-through Mica frame of the translucent look.
        Background = Brushes.Black;
        PageFrame.Background = Brushes.Black;
        if (SettingsService.Current.Translucent)
        {
            Chrome.GlassFrameThickness = new Thickness(0);
            ThemeService.ApplyWindowFrame(this, false);
        }

        // A maximized window is limited to the work area (taskbar stays visible), so go
        // back to a normal, frameless window and size it to the monitor's full bounds.
        WindowState = WindowState.Normal;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;

        var hwnd = new WindowInteropHelper(this).Handle;
        SetDwmFullscreenLook(hwnd, true);
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        if (IsTestMode && Environment.GetEnvironmentVariable("NAVA_TEST_ONSCREEN") != "1")
        {
            // Automated checks: grow in place, off-screen, instead of covering the user's monitor.
            Win32.GetWindowRect(hwnd, out var wr);
            SetWindowPos(hwnd, IntPtr.Zero, wr.Left, wr.Top, 3840, 2160, SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        }
        else if (Win32.GetMonitorInfo(Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST), ref mi))
        {
            var r = mi.rcMonitor;
            SetWindowPos(hwnd, IntPtr.Zero, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top,
                SWP_FRAMECHANGED | SWP_SHOWWINDOW);
        }
        else
        {
            WindowState = WindowState.Maximized;
        }
        Activate();
    }

    private void ExitFullscreenFrame()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        SetDwmFullscreenLook(hwnd, false);
        WindowStyle = WindowStyle.SingleBorderWindow;
        ResizeMode = ResizeMode.CanResize;
        TitleRow.Height = new GridLength(42);
        TitleBar.Visibility = Visibility.Visible;
        NavColumn.Width = new GridLength(88);
        NavRail.Visibility = Visibility.Visible;
        PageFrame.Margin = new Thickness(0, 0, 10, 10);
        PageFrame.SetResourceReference(Border.CornerRadiusProperty, "RadiusLarge");
        PlayerSlot.SetResourceReference(Border.CornerRadiusProperty, "RadiusLarge");
        PageFrame.BorderThickness = new Thickness(1);
        SetResourceReference(BackgroundProperty, "Bg0");
        PageFrame.SetResourceReference(Border.BackgroundProperty, "Bg1");
        UpdateChromeForTranslucency();
        Chrome.CaptionHeight = 42;
        Chrome.ResizeBorderThickness = new Thickness(6);

        var b = _boundsBeforeFullscreen;
        if (!b.IsEmpty && b.Width > 0)
        {
            Left = b.Left;
            Top = b.Top;
            Width = b.Width;
            Height = b.Height;
        }
        WindowState = _stateBeforeFullscreen == WindowState.Maximized ? WindowState.Maximized : WindowState.Normal;
        UpdateMaximizedLayout();
        UpdateMiniPlayer();
    }

    /// <summary>Square corners and no accent border while fullscreen (Windows 11 draws both by default).</summary>
    private static void SetDwmFullscreenLook(IntPtr hwnd, bool fullscreen)
    {
        if (hwnd == IntPtr.Zero) return;
        int corner = fullscreen ? 1 /* DWMWCP_DONOTROUND */ : 2 /* DWMWCP_ROUND */;
        Win32.DwmSetWindowAttribute(hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int border = fullscreen ? unchecked((int)0xFFFFFFFE) /* DWMWA_COLOR_NONE */ : unchecked((int)0xFFFFFFFF) /* default */;
        Win32.DwmSetWindowAttribute(hwnd, 34 /* DWMWA_BORDER_COLOR */, ref border, sizeof(int));
    }

    private bool _webFullscreen;

    // ------------------------------------------------------------------ toasts

    private readonly DispatcherTimer _reminderTimer;

    /// <summary>A programme the viewer asked about is starting: a card with "watch", and the taskbar flashes when Nava is in the background.</summary>
    private void ShowReminder(IptvReminder r)
    {
        var card = new Border
        {
            Background = (Brush)FindResource("Bg1"),
            BorderBrush = (Brush)FindResource("Accent"),
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(16, 12, 14, 12),
            Margin = new Thickness(0, 0, 0, 8),
            Effect = (System.Windows.Media.Effects.Effect)FindResource("PopupShadow"),
            Opacity = 0,
            MaxWidth = 560,
        };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var bell = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(11), Background = (Brush)FindResource("AccentGradient"), VerticalAlignment = VerticalAlignment.Center };
        bell.Child = new TextBlock { Text = "\uEA8F", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 16, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        grid.Children.Add(bell);
        var texts = new StackPanel { Margin = new Thickness(12, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        bool started = r.Start <= DateTime.Now;
        texts.Children.Add(new TextBlock { Text = r.Title, FontWeight = FontWeights.Bold, FontSize = 14, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330 });
        texts.Children.Add(new TextBlock
        {
            Text = (started ? L.T("شروع شد", "Started") : L.T("تا یک دقیقهٔ دیگر", "In a minute")) + L.Sep + r.ChannelName + L.T("، شبکهٔ ", " · channel ") + Fa.Digits(r.ChannelNumber.ToString()),
            Foreground = (Brush)FindResource("TextDim"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 330,
        });
        Grid.SetColumn(texts, 1);
        grid.Children.Add(texts);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var watch = new Button { Content = L.T("تماشا", "Watch"), Style = (Style)FindResource("PrimaryButton"), Padding = new Thickness(16, 7, 16, 7) };
        var close = new Button { Content = "\uE8BB", Style = (Style)FindResource("IconButton"), FontSize = 11, Margin = new Thickness(6, 0, 0, 0), ToolTip = L.T("بستن", "Close") };
        buttons.Children.Add(watch);
        buttons.Children.Add(close);
        Grid.SetColumn(buttons, 2);
        grid.Children.Add(buttons);
        card.Child = grid;

        var host = _page == "player" && _overlay.IsVisible ? Player.OverlayToastHost : ToastHost;
        host.Children.Insert(0, card);
        card.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)));
        var life = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
        void Dismiss()
        {
            life.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(250));
            fade.Completed += (_, _) => host.Children.Remove(card);
            card.BeginAnimation(OpacityProperty, fade);
        }
        life.Tick += (_, _) => Dismiss();
        life.Start();
        close.Click += (_, _) => Dismiss();
        watch.Click += (_, _) =>
        {
            Dismiss();
            ShowPage("tv");
            LiveTv?.TuneChannel(r.SourceKey, r.ChannelKey, fullScreen: true);
        };
        if (!IsActive) FlashTaskbar();
        Log.Info($"reminder: {r.Title} on {r.ChannelName} at {r.Start:HH:mm}");
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }
    [DllImport("user32.dll")] private static extern bool FlashWindowEx(ref FLASHWINFO info);

    private void FlashTaskbar()
    {
        var fi = new FLASHWINFO { cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(), hwnd = new WindowInteropHelper(this).Handle, dwFlags = 3 | 12, uCount = 0, dwTimeout = 0 }; // FLASHW_ALL | FLASHW_TIMERNOFG
        FlashWindowEx(ref fi);
    }

    /// <summary>
    /// Whether a file from the history or the library can be played now; says so when it cannot. A file on another
    /// computer is asked for in the background, so the window keeps answering while Windows waits for it.
    /// </summary>
    public async Task<bool> FindFileAsync(string path)
    {
        var asked = FileProbe.ExistsAsync(path);
        if (!asked.IsCompleted)
        {
            await Task.WhenAny(asked, Task.Delay(700));
            if (!asked.IsCompleted) ShowToast(Glyphs.Server, L.T($"در انتظار پاسخ {Fa.Ltr(FileProbe.NetworkPlace(path)!)}…", $"Waiting for {FileProbe.NetworkPlace(path)} to answer…"));
        }
        if (await asked) return true;
        ShowToast(Glyphs.Warning, FileProbe.IsAway(path)
            ? L.T($"{Fa.Ltr(FileProbe.NetworkPlace(path)!)} پاسخ نمی‌دهد. کامپیوتر یا درایو شبکه را روشن کنید و دوباره امتحان کنید.", $"{FileProbe.NetworkPlace(path)} does not answer. Turn that computer or network drive on and try again.")
            : L.T("فایل پیدا نشد (جابه‌جا یا حذف شده است).", "File not found (moved or deleted)."), true);
        return false;
    }

    public void ShowToast(string glyph, string text, bool error = false, double seconds = 0)
    {
        var border = new Border
        {
            Background = (Brush)FindResource("Bg1"),
            BorderBrush = (Brush)FindResource(error ? "Danger" : "StrokeStrong"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 9, 16, 10),
            Margin = new Thickness(0, 0, 0, 8),
            Effect = (System.Windows.Media.Effects.Effect)FindResource("PopupShadow"),
            Opacity = 0,
            MaxWidth = 560,
        };
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new TextBlock
        {
            Text = glyph,
            FontFamily = (FontFamily)FindResource("IconFont"),
            FontSize = 15,
            Foreground = (Brush)FindResource(error ? "Danger" : "Accent"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        });
        sp.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, MaxWidth = 500, VerticalAlignment = VerticalAlignment.Center });
        border.Child = sp;
        // On the player page the main window's toast area is covered by the player overlay.
        var host = _page == "player" && _overlay.IsVisible ? Player.OverlayToastHost : ToastHost;
        host.Children.Insert(0, border);
        while (host.Children.Count > 3) host.Children.RemoveAt(host.Children.Count - 1);

        border.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(180)));
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds > 0 ? seconds : error ? 6 : 3.2) };
        t.Tick += (_, _) =>
        {
            t.Stop();
            var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(300));
            fade.Completed += (_, _) => host.Children.Remove(border);
            border.BeginAnimation(OpacityProperty, fade);
        };
        t.Start();
    }

    // ------------------------------------------------------------------ drag & drop

    // The player overlay window forwards its input here, so the page behaves as part of this window.
    internal void HandleOverlayKey(KeyEventArgs e) { if (!e.Handled) OnPreviewKeyDown(this, e); }

    internal void OverlayDragEnter(DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
            Player.OverlayDropHint.Visibility = Visibility.Visible;
    }

    internal void OverlayDragOver(DragEventArgs e) => OnDragOver(this, e);

    internal void OverlayDragLeave(DragEventArgs e) => Player.OverlayDropHint.Visibility = Visibility.Collapsed;

    internal void OverlayDrop(DragEventArgs e)
    {
        Player.OverlayDropHint.Visibility = Visibility.Collapsed;
        OnDrop(this, e);
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        if (_page == "youtube") return;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text))
            DropHint.Visibility = Visibility.Visible;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Text) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        DropHint.Visibility = Visibility.Collapsed;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            bool append = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
            ShowPage("player");
            // Sound files dropped on a playing video become its dub (with Shift they join the playlist instead).
            if (!append && Vm.CanTakeDub && files.All(f => File.Exists(f) && PlayerViewModel.IsAudioFile(f))) Vm.AddDubFiles(files);
            else Vm.OpenPaths(files, append);
        }
        else if (e.Data.GetData(DataFormats.Text) is string text && Uri.TryCreate(text.Trim(), UriKind.Absolute, out _))
        {
            ShowPage("player");
            _ = Vm.OpenUrlAsync(text.Trim());
        }
    }

    // ------------------------------------------------------------------ keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        // Global shortcuts (work everywhere)
        if (mods == ModifierKeys.Control)
        {
            switch (e.Key)
            {
                case Key.O: Player.OpenFileDialog(); e.Handled = true; return;
                case Key.U: OpenUrlDialog(); e.Handled = true; return;
                case Key.T: ToggleTopmost(); e.Handled = true; return;
                case Key.OemComma: ShowPage("settings"); e.Handled = true; return;
                case Key.K: OpenPalette(); e.Handled = true; return;
                case Key.M: TogglePip(); e.Handled = true; return;
            }
        }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.N) { OpenServers(); e.Handled = true; return; }
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.O) { Player.OpenFolderDialog(); e.Handled = true; return; }

        // Typing in a text field or browsing YouTube: leave keys alone.
        if (Keyboard.FocusedElement is TextBox or PasswordBox or ComboBox) return;
        if (_page == "youtube") return;
        if (_page == "tv" && mods == ModifierKeys.Control && e.Key == Key.R && (Vm.CanRecordLive || Vm.IsRecording)) { Vm.ToggleLiveRecording(); e.Handled = true; return; }
        if (_page != "player" && !(e.Key is Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack)) return;
        if (_page == "player" && e.Key == Key.F6 && mods == ModifierKeys.None && Vm.HasMedia)
        {
            _overlay.FocusTransport();
            e.Handled = true;
            return;
        }
        if (Player.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, mods)) e.Handled = true;
    }

    private void OnOpenUrl(object sender, RoutedEventArgs e) => OpenUrlDialog();

    // ------------------------------------------------------------------ quick search, video assistant

    internal CommandPalette? Palette { get; private set; }
    internal AssistantWindow? Assistant { get; private set; }

    /// <summary>Ctrl+K: commands, pages, what was watched and the TV channels in one search box.</summary>
    public void OpenPalette()
    {
        if (Palette != null) { Palette.Activate(); return; }
        var p = new CommandPalette(this);
        Palette = p;
        p.Closed += (_, _) => { if (Palette == p) Palette = null; Activate(); };
        p.Show();
    }

    /// <summary>The video assistant beside the player (G); with a question, it is asked at once. G again closes it.</summary>
    public void OpenAssistant(string? ask = null)
    {
        if (Assistant != null)
        {
            if (ask == null && Assistant.IsActive) { Assistant.Close(); return; }
            Assistant.Activate();
        }
        else
        {
            var a = new AssistantWindow(this);
            Assistant = a;
            a.Closed += (_, _) => { if (Assistant == a) Assistant = null; Activate(); };
            a.Show();
        }
        if (ask != null) Assistant!.AskFree(ask);
    }

    /// <summary>The assistant looks at the picture on screen (who, what, where; the text in it in Persian).</summary>
    public void LookAtScene()
    {
        OpenAssistant();
        Assistant?.LookAtScene();
    }

    /// <summary>A download page with several videos on it: let the viewer pick (the rest of its group queues after it).</summary>
    private void ChoosePageLink(PlaylistItem pageItem, PageLinkFinder.Result scan)
    {
        if (_fullscreen) ToggleFullscreen(); // the picker is a window of its own
        var dlg = new PageLinksDialog(scan.PageTitle, scan.Links) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Result is { } r)
        {
            ShowPage("player");
            Vm.PlayFoundLinks(pageItem, r.Chosen, r.Group);
        }
        else Log.Info("page links: picker closed without a choice");
    }

    internal SubtitleSearchDialog? SubtitleDialog { get; private set; }
    internal LiveTvPage? LiveTv { get; private set; }
    internal AddIptvSourceDialog? AddSourceDialog { get; set; }

    /// <summary>A page whose video slot moved or resized (the TV preview) asks for the video window to follow.</summary>
    public void RequestVideoSync() => Dispatcher.BeginInvoke(SyncVideoLayers, DispatcherPriority.Render);

    /// <summary>Persian subtitles from the internet for what plays.</summary>
    public void OpenSubtitleSearch()
    {
        var q = Vm.CurrentSubtitleQuery();
        if (q == null) { Vm.ShowMessage(Controls.Glyphs.Code(0xE7F0), Vm.HasMedia ? L.T("زیرنویس ویدیوهای یوتیوب از خود یوتیوب گرفته می‌شود", "YouTube videos use YouTube's own subtitles") : L.T("اول فیلم را پخش کنید", "Play the film first")); return; }
        if (_fullscreen) ToggleFullscreen(); // the dialog is a window of its own
        var dlg = new SubtitleSearchDialog(Vm, q) { Owner = this };
        SubtitleDialog = dlg;
        try { dlg.ShowDialog(); } finally { SubtitleDialog = null; }
    }

    private SpeechPackWindow? _speechPack;

    /// <summary>The window for subtitles from the sound: the spoken language and its pack.</summary>
    public SpeechPackWindow OpenSpeechPack(string? language = null)
    {
        if (_speechPack != null) { _speechPack.Activate(); return _speechPack; }
        if (_fullscreen) ToggleFullscreen();
        _speechPack = new SpeechPackWindow(this, language);
        _speechPack.Closed += (_, _) => _speechPack = null;
        _speechPack.Show();
        return _speechPack;
    }

    private MediaServerWindow? _servers;

    /// <summary>The network servers' window; one that is already open comes forward.</summary>
    public MediaServerWindow OpenServers()
    {
        if (_servers != null) { _servers.Activate(); return _servers; }
        if (_fullscreen) ToggleFullscreen();
        _servers = new MediaServerWindow(this);
        _servers.Closed += (_, _) => _servers = null;
        _servers.Show();
        return _servers;
    }

    internal DubSearchDialog? DubDialog { get; private set; }

    /// <summary>A Persian dub from the internet (or a link or file) for what plays, synced to it.</summary>
    public void OpenDubSearch()
    {
        if (!Vm.CanTakeDub) { Vm.ShowMessage(Controls.Glyphs.Speaker, L.T("اول فیلم را پخش کنید، بعد دوبله را جستجو کنید", "Play the film first, then add a dub")); return; }
        if (Vm.DubSyncBusy) { Vm.ShowMessage(Controls.Glyphs.Speaker, L.T("یک دوبله در حال آماده شدن است", "A dub is already being prepared")); return; }
        var q = Vm.CurrentSubtitleQuery();
        if (q == null) { Vm.ShowMessage(Controls.Glyphs.Speaker, L.T("برای این پخش نمی‌شود دوبله جستجو کرد", "A dub can't be added to this playback")); return; }
        if (_fullscreen) ToggleFullscreen();
        var dlg = new DubSearchDialog(Vm, q) { Owner = this };
        DubDialog = dlg;
        try { dlg.ShowDialog(); } finally { DubDialog = null; }
    }

    public void OpenUrlDialog(string? initial = null)
    {
        var dlg = new OpenUrlDialog(initial) { Owner = this };
        if (dlg.ShowDialog() == true && dlg.Result is { } r)
        {
            ShowPage("player");
            _ = Vm.OpenUrlAsync(r.Url, r.MaxHeight, r.Append);
        }
    }

    // ------------------------------------------------------------------ bounds & closing

    private void RestoreBounds_()
    {
        var s = SettingsService.Current;
        if (s.WindowWidth >= MinWidth && s.WindowHeight >= MinHeight)
        {
            Width = s.WindowWidth;
            Height = s.WindowHeight;
        }
        // Never open bigger than the screen (high-DPI laptops have small work areas in DIPs).
        var wa = SystemParameters.WorkArea;
        Width = Math.Max(MinWidth, Math.Min(Width, wa.Width * 0.94));
        Height = Math.Max(MinHeight, Math.Min(Height, wa.Height * 0.94));
        if (!double.IsNaN(s.WindowLeft) && !double.IsNaN(s.WindowTop))
        {
            var vs = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (vs.Contains(new Point(s.WindowLeft + 60, s.WindowTop + 20)))
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = s.WindowLeft;
                Top = s.WindowTop;
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_fullscreen) ToggleFullscreen();
        _pip?.Close(); // gives the video window back before mpv lets go of it
        var s = SettingsService.Current;
        var b = RestoreBounds;
        if (!b.IsEmpty && !IsTestMode)
        {
            s.WindowLeft = b.Left; s.WindowTop = b.Top; s.WindowWidth = b.Width; s.WindowHeight = b.Height;
        }
        if (!IsTestMode) s.WindowMaximized = WindowState == WindowState.Maximized;
        SettingsService.SaveNow();
        try
        {
            _media?.Dispose();
            Vm.Shutdown();
            _youtube?.Shutdown();
            Player.Shutdown();
            Vm.Dispose();          // mpv destroys its window inside the host first
            _videoHost.Dispose();
            _overlay.Close();
        }
        catch (Exception ex) { Log.Error("shutdown", ex); }
    }
}
