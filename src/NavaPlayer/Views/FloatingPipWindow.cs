using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using NavaPlayer.Controls;
using NavaPlayer.Interop;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>
/// The film in a small, resizable window above every other program: it hosts <see cref="NativeVideoHost"/>
/// while a layered <see cref="PipOverlayWindow"/> above it draws the subtitles and the controls that show
/// under the pointer. Opened and closed by <see cref="MainWindow.EnterPip"/> and <see cref="MainWindow.ExitPip"/>.
/// </summary>
public sealed class FloatingPipWindow : Window
{
    private const double SmallestWidth = 280, SmallestHeight = 160, DefaultArea = 460 * 259;

    private readonly MainWindow _main;
    private readonly PlayerViewModel _vm;
    private readonly NativeVideoHost _videoHost;
    private readonly PipOverlayWindow _overlay;
    private IntPtr _hwnd;
    private bool _closing;
    private double _aspect;

    internal PipOverlayWindow Overlay => _overlay;

    internal FloatingPipWindow(MainWindow main, NativeVideoHost videoHost)
    {
        _main = main;
        _vm = main.Vm;
        _videoHost = videoHost;

        Title = L.T("پنجرهٔ کوچک، نوا پلیر", "Small window, Nava Player");
        Icon = main.Icon;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = !MainWindow.IsTestMode;
        Background = Brushes.Black;
        MinWidth = SmallestWidth;
        MinHeight = SmallestHeight;
        UseLayoutRounding = true;
        FontFamily = main.FontFamily;

        // the size of last time, in the shape of this film
        var s = SettingsService.Current;
        double area = s.PipWidth is >= SmallestWidth and <= 1600 && s.PipHeight is >= SmallestHeight and <= 1200 ? s.PipWidth * s.PipHeight : DefaultArea;
        _aspect = ShownAspect();
        (Width, Height) = FitSize(area, _aspect);

        WindowStartupLocation = WindowStartupLocation.Manual;
        var all = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (MainWindow.IsTestMode)
        {
            Left = all.Right + 40;
            Top = all.Top;
        }
        else if (!double.IsNaN(s.PipLeft) && !double.IsNaN(s.PipTop) && all.Contains(new Point(s.PipLeft + Width / 2, s.PipTop + Height / 2)))
        {
            Left = s.PipLeft;
            Top = s.PipTop;
        }
        else
        {
            var work = SystemParameters.WorkArea;
            Left = work.Right - Width - 24;
            Top = work.Bottom - Height - 24;
        }

        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0), // the picture covers this window; the overlay offers the edges
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        Content = MusicCard();
        _overlay = new PipOverlayWindow(this, _main, _vm);

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
            // no maximize box: dragging it to a screen edge must not blow it up
            SetWindowLongPtr(_hwnd, GWL_STYLE, (IntPtr)((long)Win32.GetWindowLongPtr(_hwnd, GWL_STYLE) & ~(WS_MAXIMIZEBOX | WS_MINIMIZEBOX)));
            ThemeService.ApplyWindowFrame(this, false);
            int round = 2; // DWMWCP_ROUND
            Win32.DwmSetWindowAttribute(_hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
            // An owned window needs its owner's handle, so not before now.
            _overlay.Owner = this;
            _videoHost.SetParentWindow(_hwnd);
        };
        ContentRendered += (_, _) => SyncLayers();
        IsVisibleChanged += (_, _) => SyncLayers();
        LocationChanged += (_, _) => { SaveBounds(); SyncLayers(); };
        SizeChanged += (_, _) => { SaveBounds(); SyncLayers(); };
        Activated += (_, _) => _overlay.KeepAbove();
        PreviewKeyDown += OnKey;
        _vm.PropertyChanged += OnVmChanged;
    }

    // ------------------------------------------------------------------ size and shape

    /// <summary>The shape of the picture as it is shown (the viewer's own aspect ratio included).</summary>
    private double ShownAspect()
    {
        if (_vm.IsAudioOnly) return 16.0 / 9;
        var chosen = (_vm.Aspect ?? "").Split(':');
        if (chosen.Length == 2 && double.TryParse(chosen[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) && double.TryParse(chosen[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var h) && w > 0 && h > 0) return Math.Clamp(w / h, 0.4, 3.2);
        return _vm.VideoWidth > 0 && _vm.VideoHeight > 0 ? Math.Clamp(_vm.VideoWidth / _vm.VideoHeight, 0.4, 3.2) : 16.0 / 9;
    }

    /// <summary>A window of about this area in this shape, never smaller than its controls need.</summary>
    internal static (double Width, double Height) FitSize(double area, double aspect)
    {
        double w = Math.Sqrt(Math.Max(1, area) * aspect), h = w / aspect;
        double grow = Math.Max(1, Math.Max(SmallestWidth / w, SmallestHeight / h));
        return (Math.Round(w * grow), Math.Round(h * grow));
    }

    /// <summary>Keeps the picture's shape while an edge or corner (WMSZ_*) is dragged: no black bars.</summary>
    internal static Win32.RECT KeepShape(Win32.RECT r, int edge, double aspect, int minWidth, int minHeight)
    {
        double w = Math.Max(1, r.Right - r.Left), h = Math.Max(1, r.Bottom - r.Top);
        if (edge is 3 or 6) w = h * aspect; else h = w / aspect; // top and bottom lead with the height
        double grow = Math.Max(1, Math.Max(minWidth / w, minHeight / h));
        int nw = (int)Math.Round(w * grow), nh = (int)Math.Round(h * grow);
        if (edge is 1 or 4 or 7) r.Left = r.Right - nw; else r.Right = r.Left + nw;
        if (edge is 3 or 4 or 5) r.Top = r.Bottom - nh; else r.Bottom = r.Top + nh;
        return r;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WM_SIZING) return IntPtr.Zero;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var r = KeepShape(Marshal.PtrToStructure<Win32.RECT>(lParam), (int)wParam, _aspect, (int)(SmallestWidth * dpi), (int)(SmallestHeight * dpi));
        Marshal.StructureToPtr(r, lParam, false);
        handled = true;
        return 1;
    }

    /// <summary>The next film may have another shape: the same area, held at the corner nearest the screen's edge.</summary>
    private void Reshape()
    {
        double aspect = ShownAspect();
        if (Math.Abs(aspect - _aspect) < 0.01 || _closing) return;
        _aspect = aspect;
        var (w, h) = FitSize(ActualWidth * ActualHeight, aspect);
        var work = SystemParameters.WorkArea;
        if (Left + ActualWidth / 2 > work.Left + work.Width / 2) Left += ActualWidth - w;
        if (Top + ActualHeight / 2 > work.Top + work.Height / 2) Top += ActualHeight - h;
        Width = w;
        Height = h;
    }

    private void SaveBounds()
    {
        if (!IsLoaded || _closing || WindowState != WindowState.Normal || MainWindow.IsTestMode) return;
        var s = SettingsService.Current;
        s.PipLeft = Left;
        s.PipTop = Top;
        s.PipWidth = Width;
        s.PipHeight = Height;
    }

    // ------------------------------------------------------------------ moving, from the overlay

    /// <summary>Lets Windows run its own resize from one of the edges (HT* code).</summary>
    internal void BeginResize(int hitTest) => SendMessage(_hwnd, WM_NCLBUTTONDOWN, hitTest, IntPtr.Zero);

    internal bool TryBounds(out Win32.RECT r) { r = default; return _hwnd != IntPtr.Zero && Win32.GetWindowRect(_hwnd, out r); }

    /// <summary>Moves the window (device pixels); near an edge of the screen it settles a little inside it.</summary>
    internal void MoveTo(int x, int y)
    {
        if (!TryBounds(out var r)) return;
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
        if (Win32.GetMonitorInfo(Win32.MonitorFromWindow(_hwnd, Win32.MONITOR_DEFAULTTONEAREST), ref mi))
        {
            double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
            int gap = (int)Math.Round(12 * dpi), reach = (int)Math.Round(14 * dpi);
            x = Settle(x, mi.rcWork.Left + gap, mi.rcWork.Right - gap - w, reach);
            y = Settle(y, mi.rcWork.Top + gap, mi.rcWork.Bottom - gap - h, reach);
        }
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    internal static int Settle(int at, int near, int far, int reach) =>
        Math.Abs(at - near) <= reach ? near : Math.Abs(at - far) <= reach ? far : at;

    // ------------------------------------------------------------------ what it shows

    private FrameworkElement MusicCard()
    {
        // under the picture; seen only while music without a picture plays
        var root = new Grid();
        root.SetResourceReference(Panel.BackgroundProperty, "Bg1");
        var light = new Rectangle { Opacity = 0.22 };
        light.SetResourceReference(Shape.FillProperty, "AccentGradient");
        root.Children.Add(light);
        var art = new Border { Width = 92, Height = 92, CornerRadius = new CornerRadius(14), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 34) };
        art.SetResourceReference(Border.BackgroundProperty, "Bg3");
        var note = new TextBlock { Text = Glyphs.Code(0xE8D6), FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        note.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        note.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var cover = new Border { CornerRadius = new CornerRadius(14) };
        var brush = new ImageBrush { Stretch = Stretch.UniformToFill };
        BindingOperations.SetBinding(brush, ImageBrush.ImageSourceProperty, new Binding(nameof(PlayerViewModel.MusicCover)) { Source = _vm, Converter = new ThumbnailConverter() });
        cover.Background = brush;
        art.Child = new Grid { Children = { note, cover } };
        root.Children.Add(art);
        return root;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.HasMedia): SyncLayers(); break;
            case nameof(PlayerViewModel.IsAudioOnly): SyncLayers(); Reshape(); break;
            case nameof(PlayerViewModel.VideoWidth) or nameof(PlayerViewModel.VideoHeight) or nameof(PlayerViewModel.Aspect): Reshape(); break;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Escape or Key.Enter or Key.F or Key.F11 || key == Key.M && mods == ModifierKeys.Control)
        {
            e.Handled = true;
            _main.ExitPip(activateMain: true);
            return;
        }
        // what plays can be controlled here; whatever opens a panel belongs to the main window
        bool plays = mods is ModifierKeys.None or ModifierKeys.Shift or ModifierKeys.Control &&
            key is Key.Space or Key.K or Key.Left or Key.Right or Key.Up or Key.Down or Key.J or Key.N or Key.P or Key.PageUp or Key.PageDown or Key.Home
                or Key.End or Key.OemOpenBrackets or Key.OemCloseBrackets or Key.Back or Key.OemPeriod or Key.OemComma or Key.MediaPlayPause or Key.MediaNextTrack or Key.MediaPreviousTrack
            || mods == ModifierKeys.None && (key is Key.M or Key.L or Key.C or Key.V or Key.A or Key.S or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9);
        if (plays && _main.Player.HandleKey(key, mods)) { e.Handled = true; _overlay.Reveal(); }
    }

    internal void SyncLayers()
    {
        if (_hwnd == IntPtr.Zero || _closing) return;
        if (!IsVisible || WindowState == WindowState.Minimized || !Win32.GetWindowRect(_hwnd, out var r))
        {
            _overlay.Place(0, 0, 0, 0, false);
            _videoHost.Place(0, 0, 1, 1, false);
            return;
        }
        int w = Math.Max(1, r.Right - r.Left), h = Math.Max(1, r.Bottom - r.Top);
        _videoHost.Place(0, 0, w, h, _vm.HasMedia && !_vm.IsAudioOnly);
        _overlay.Place(r.Left, r.Top, w, h, true);
        _overlay.KeepAbove();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_closing || e.Cancel) return;
        SaveBounds();
        _closing = true;
        SettingsService.Save(notify: false);
        _vm.PropertyChanged -= OnVmChanged;
        // the picture leaves before this window is gone, or Windows would destroy it with the window
        var main = new WindowInteropHelper(_main).Handle;
        if (main != IntPtr.Zero) _videoHost.SetParentWindow(main);
        _overlay.Close();
    }

    private const int WM_SIZING = 0x0214, WM_NCLBUTTONDOWN = 0x00A1, GWL_STYLE = -16;
    private const long WS_MAXIMIZEBOX = 0x10000, WS_MINIMIZEBOX = 0x20000;
    private const uint SWP_NOSIZE = 0x1, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10;
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll", EntryPoint = "SendMessageW")] private static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
}

/// <summary>The see-through layer glued over <see cref="FloatingPipWindow"/>: subtitles or lyrics, messages, and the controls under the pointer.</summary>
internal sealed class PipOverlayWindow : Window
{
    private const double Edge = 8;

    private readonly FloatingPipWindow _pip;
    private readonly MainWindow _main;
    private readonly PlayerViewModel _vm;
    private readonly Grid _root;
    private readonly Grid _chrome;
    private readonly Border _origBox, _faBox, _status, _osd, _recording;
    private readonly TextBlock _origText, _faText, _titleText, _clockText, _statusText, _osdGlyph, _osdText, _recordingText;
    private readonly Button _playBtn, _muteBtn;
    private readonly ToggleButton _subtitles;
    private readonly SeekBar _seek;
    private readonly StackPanel _lines;
    private readonly DispatcherTimer _hideTimer, _clickTimer, _osdTimer;

    private IntPtr _hwnd;
    private (int X, int Y, int W, int H) _placed;
    private bool _controlsShown, _pressed, _moved;
    private Win32.POINT _downAt;
    private Win32.RECT _downBounds;

    internal bool ControlsShown => _controlsShown;
    internal string ShownLine => _faBox.Visibility == Visibility.Visible ? _faText.Text : _origText.Text;

    public PipOverlayWindow(FloatingPipWindow pip, MainWindow main, PlayerViewModel vm)
    {
        _pip = pip;
        _main = main;
        _vm = vm;
        Title = "Nava small window overlay";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = main.FontFamily;
        UseLayoutRounding = true;
        DataContext = vm;
        Left = -32000; Top = -32000; Width = 16; Height = 16;

        // nearly transparent, not transparent: the pointer must land here and not on the video window below
        _root = new Grid { Background = Frozen(0x03, 0, 0, 0), FlowDirection = FlowDirection.LeftToRight };
        Content = _root;

        // ---- subtitles, or the lyrics of a song
        _origText = new TextBlock { Foreground = Frozen(0xEB, 0xFF, 0xFF, 0xFF), TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
        _origBox = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 3), Margin = new Thickness(0, 0, 0, 4),
            Background = Frozen(0x99, 0, 0, 0), Child = _origText, Visibility = Visibility.Collapsed,
        };
        _faText = new TextBlock
        {
            Foreground = Brushes.White, FontWeight = FontWeights.Bold, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.95, Color = Colors.Black, RenderingBias = RenderingBias.Performance },
        };
        _faBox = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, CornerRadius = new CornerRadius(8), Padding = new Thickness(11, 3, 11, 5),
            Background = Frozen(0xA8, 0x06, 0x08, 0x10), Child = _faText, Visibility = Visibility.Collapsed,
        };
        _lines = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false, Children = { _origBox, _faBox } };

        // ---- controls, shown under the pointer over a light shade so that they read on a bright picture too
        _chrome = new Grid { Opacity = 0, IsHitTestVisible = false, Background = Frozen(0x59, 0, 0, 0) };

        _titleText = new TextBlock { Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
        Bidi.SetAuto(_titleText, "Right");
        _subtitles = new ToggleButton { Width = 30, Height = 30, FontWeight = FontWeights.Black, FontSize = 12, ToolTip = L.T("زیرنویس هوشمند (C)", "Smart subtitles (C)") };
        _subtitles.SetResourceReference(StyleProperty, "OverlayToggle");
        _subtitles.SetResourceReference(FontFamilyProperty, "UiFont");
        _subtitles.SetBinding(ContentControl.ContentProperty, new Binding(nameof(PlayerViewModel.SubtitleBadge)));
        _subtitles.SetBinding(ToggleButton.IsCheckedProperty, new Binding(nameof(PlayerViewModel.PersianOn)) { Mode = BindingMode.OneWay });
        _subtitles.Click += (_, _) => _vm.TogglePersian();
        AutomationProperties.SetName(_subtitles, (string)_subtitles.ToolTip);
        var back = MakeButton(Glyphs.BigWindow, 30, 13, L.T("بازگشت به پنجرهٔ اصلی (Esc)", "Back to the main window (Esc)"), () => _main.ExitPip(activateMain: true));
        var close = MakeButton(Glyphs.Code(0xE8BB), 30, 11, L.T("بستن پنجرهٔ کوچک", "Close the small window"), () => _main.ExitPip(activateMain: false));
        var topButtons = new StackPanel { Orientation = Orientation.Horizontal, Children = { _subtitles, back, close } };
        DockPanel.SetDock(topButtons, Dock.Right);
        var top = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 8, 8, 0), Children = { topButtons, _titleText } };

        _playBtn = MakeButton(Glyphs.Pause, 48, 19, L.T("پخش / مکث (Space)", "Play / pause (Space)"), () => _vm.PlayPause(), "PlayButton");
        var transport = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                MakeButton(Glyphs.Previous, 34, 13, L.T("قبلی (P)", "Previous (P)"), () => _vm.Previous()),
                MakeButton(Glyphs.Code(0xE7A7), 36, 16, L.T("۱۰ ثانیه عقب (J)", "Back 10 seconds (J)"), () => _vm.SeekRelative(-10)),
                _playBtn,
                MakeButton(Glyphs.Code(0xE7A6), 36, 16, L.T("۱۰ ثانیه جلو (L)", "Forward 10 seconds (L)"), () => _vm.SeekRelative(10)),
                MakeButton(Glyphs.Next, 34, 13, L.T("بعدی (N)", "Next (N)"), () => _vm.Next()),
            },
        };
        _playBtn.Margin = new Thickness(8, 0, 8, 0);

        _clockText = new TextBlock { Foreground = Frozen(0xE6, 0xFF, 0xFF, 0xFF), FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) };
        _seek = new SeekBar { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        void Follow(DependencyProperty property, string path) => _seek.SetBinding(property, new Binding(path) { Mode = BindingMode.OneWay });
        Follow(SeekBar.ValueProperty, nameof(PlayerViewModel.Position));
        Follow(SeekBar.MaximumProperty, nameof(PlayerViewModel.Duration));
        Follow(SeekBar.BufferedProperty, nameof(PlayerViewModel.BufferedEnd));
        Follow(SeekBar.BookmarksProperty, nameof(PlayerViewModel.Bookmarks));
        Follow(SeekBar.AbAProperty, nameof(PlayerViewModel.AbLoopA));
        Follow(SeekBar.AbBProperty, nameof(PlayerViewModel.AbLoopB));
        _seek.SeekRequested += (sec, final) => { if (final) _vm.Seek(sec); };
        _muteBtn = MakeButton(_vm.VolumeGlyph, 30, 14, L.T("بی‌صدا (M)", "Mute (M)"), () => _vm.ToggleMute());
        var bottom = new Grid { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(12, 0, 8, 6) };
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        bottom.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_seek, 1);
        Grid.SetColumn(_muteBtn, 2);
        bottom.Children.Add(_clockText);
        bottom.Children.Add(_seek);
        bottom.Children.Add(_muteBtn);
        _chrome.Children.Add(top);
        _chrome.Children.Add(transport);
        _chrome.Children.Add(bottom);

        // ---- what the viewer must see without the pointer: connecting, an error, a message, a running recording
        _statusText = new TextBlock { Foreground = Brushes.White, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 70, TextAlignment = TextAlignment.Center, FlowDirection = L.Flow };
        _status = Message(_statusText, VerticalAlignment.Top, new Thickness(16, 46, 16, 0));
        _osdGlyph = new TextBlock { FontSize = 13, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        _osdGlyph.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        _osdGlyph.SetResourceReference(TextBlock.ForegroundProperty, "Accent2");
        _osdText = new TextBlock { Foreground = Brushes.White, FontSize = 12, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        var osdRow = new DockPanel { FlowDirection = L.Flow, Children = { _osdGlyph, _osdText } };
        _osd = Message(osdRow, VerticalAlignment.Top, new Thickness(16, 46, 16, 0));
        _recordingText = new TextBlock { Foreground = Brushes.White, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, FlowDirection = L.Flow };
        var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 6, 0) };
        dot.SetResourceReference(Shape.FillProperty, "Danger");
        _recording = Message(new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, _recordingText } }, VerticalAlignment.Bottom, new Thickness(12, 0, 0, 42));
        _recording.HorizontalAlignment = HorizontalAlignment.Left;

        _root.Children.Add(_chrome);
        _root.Children.Add(_lines); // above the shade of the controls, so the words keep their brightness
        _root.Children.Add(_recording);
        _root.Children.Add(_status);
        _root.Children.Add(_osd);

        _hideTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1.9) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (_seek.IsDragging || _pressed || _vm.IsPaused && _root.IsMouseOver) return;
            ShowControls(false);
            if (_root.IsMouseOver) _root.Cursor = Cursors.None;
        };
        _clickTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromMilliseconds(240) };
        _clickTimer.Tick += (_, _) => { _clickTimer.Stop(); _vm.PlayPause(); };
        _osdTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(1.6) };
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); _osd.Visibility = Visibility.Collapsed; UpdateStatus(); };

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)((long)Win32.GetWindowLongPtr(_hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
        };
        PreviewGotKeyboardFocus += (_, e) => e.Handled = true; // the keys stay with the small window itself

        _root.MouseMove += OnMove;
        _root.MouseLeave += (_, _) => { if (!_pressed && !_seek.IsDragging) ShowControls(false); };
        _root.MouseLeftButtonDown += OnDown;
        _root.MouseLeftButtonUp += OnUp;
        _root.LostMouseCapture += (_, _) => _pressed = false;
        _root.MouseWheel += (_, e) => { _vm.ChangeVolume(e.Delta > 0 ? 5 : -5); Reveal(); };

        _vm.PropertyChanged += OnVmChanged;
        _vm.Osd += OnOsd;
        _vm.ActiveLyricChanged += OnLyric;
        SizeChanged += (_, _) => { FitText(); RoundCorners(); };
        Closed += (_, _) =>
        {
            _hideTimer.Stop();
            _clickTimer.Stop();
            _osdTimer.Stop();
            _vm.PropertyChanged -= OnVmChanged;
            _vm.Osd -= OnOsd;
            _vm.ActiveLyricChanged -= OnLyric;
        };
        UpdateAll();
    }

    private static Brush Frozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Border Message(UIElement content, VerticalAlignment where, Thickness margin)
    {
        var box = new Border
        {
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = where, Margin = margin, Padding = new Thickness(11, 5, 11, 6), CornerRadius = new CornerRadius(9),
            BorderThickness = new Thickness(1), IsHitTestVisible = false, Visibility = Visibility.Collapsed, Child = content, Background = Frozen(0xE0, 0x0B, 0x0D, 0x13),
        };
        box.SetResourceReference(Border.BorderBrushProperty, "OverlayEdge");
        return box;
    }

    private static Button MakeButton(string glyph, double size, double fontSize, string tip, Action click, string style = "OverlayIconButton")
    {
        var b = new Button { Content = glyph, ToolTip = tip, Width = size, Height = size, FontSize = fontSize, Margin = new Thickness(2, 0, 2, 0) };
        b.SetResourceReference(StyleProperty, style);
        AutomationProperties.SetName(b, tip);
        b.Click += (_, _) => click();
        return b;
    }

    // ------------------------------------------------------------------ what plays

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.PersianText):
            case nameof(PlayerViewModel.OriginalText):
            case nameof(PlayerViewModel.PersianFlow):
            case nameof(PlayerViewModel.IsAudioOnly):
            case nameof(PlayerViewModel.ShowMusicLyricsPanel):
                UpdateLines();
                break;
            case nameof(PlayerViewModel.ShowsPlay):
            case nameof(PlayerViewModel.IsPaused):
                UpdatePlay();
                break;
            case nameof(PlayerViewModel.PositionText) when _controlsShown: // out of sight it would only redraw the layer
            case nameof(PlayerViewModel.DurationText):
            case nameof(PlayerViewModel.IsLive):
            case nameof(PlayerViewModel.LiveChipText):
                UpdateClock();
                break;
            case nameof(PlayerViewModel.VolumeGlyph):
                _muteBtn.Content = _vm.VolumeGlyph;
                break;
            case nameof(PlayerViewModel.Title):
            case nameof(PlayerViewModel.DisplayTitle):
                UpdateTitle();
                break;
            case nameof(PlayerViewModel.IsResolving):
            case nameof(PlayerViewModel.IsReconnecting):
            case nameof(PlayerViewModel.IsBuffering):
            case nameof(PlayerViewModel.ResolvingText):
            case nameof(PlayerViewModel.ErrorText):
                UpdateStatus();
                break;
            case nameof(PlayerViewModel.IsRecording):
            case nameof(PlayerViewModel.RecordingStatusText):
                UpdateRecording();
                break;
        }
    }

    private void UpdateAll()
    {
        UpdateTitle();
        UpdatePlay();
        UpdateClock();
        UpdateLines();
        UpdateStatus();
        UpdateRecording();
        FitText();
    }

    private void UpdateTitle() => _titleText.Text = string.IsNullOrWhiteSpace(_vm.DisplayTitle) ? _vm.Title : _vm.DisplayTitle;
    private void UpdatePlay() => _playBtn.Content = _vm.ShowsPlay ? Glyphs.Play : Glyphs.Pause;

    private void UpdateClock()
    {
        bool timed = _vm.Duration > 0 && !_vm.IsLive;
        _clockText.Text = timed ? _vm.PositionText + " / " + _vm.DurationText : _vm.IsLive ? _vm.LiveChipText : _vm.PositionText;
        _clockText.FlowDirection = timed ? FlowDirection.LeftToRight : L.Flow;
        _seek.Visibility = timed ? Visibility.Visible : Visibility.Hidden;
    }

    private void OnLyric(int index) => UpdateLines();

    private void UpdateLines()
    {
        string? main, second;
        FlowDirection mainFlow;
        if (_vm.IsAudioOnly)
        {
            var line = _vm.ShowMusicLyricsPanel && _vm.ActiveLyricIndex is >= 0 and var i && i < _vm.MusicLyrics.Count ? _vm.MusicLyrics[i] : null;
            bool two = line?.HasTranslation == true && _vm.MusicLyricsBilingual;
            (main, second) = two ? (line!.Translation, line.Original) : (line?.Original, null);
            mainFlow = MainWindow.StartsRtl(main ?? "") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
        else
        {
            main = _vm.PersianText;
            second = _vm.OriginalText;
            mainFlow = _vm.PersianFlow;
        }
        if (second != null && string.Equals(second.Trim(), main?.Trim(), StringComparison.Ordinal)) second = null;
        Set(_faBox, _faText, main, mainFlow);
        Set(_origBox, _origText, second, MainWindow.StartsRtl(second ?? "") ? FlowDirection.RightToLeft : FlowDirection.LeftToRight);

        static void Set(Border box, TextBlock text, string? value, FlowDirection flow)
        {
            bool shown = !string.IsNullOrWhiteSpace(value);
            text.FlowDirection = flow;
            text.Text = shown ? value! : "";
            box.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    /// <summary>The text grows with the window, and moves up while the controls are shown.</summary>
    private void FitText()
    {
        double scale = Math.Clamp(ActualWidth / 460, 0.75, 1.7);
        _faText.FontSize = Math.Round(15.5 * scale, 1);
        _origText.FontSize = Math.Round(12.2 * scale, 1);
        _lines.Margin = new Thickness(12, 0, 12, _controlsShown ? 44 : 12);
        _origBox.Opacity = _controlsShown && ActualHeight < 330 ? 0 : 1; // no room for two lines between the buttons and the time
    }

    private void UpdateStatus()
    {
        string text = !string.IsNullOrEmpty(_vm.ErrorText) ? _vm.ErrorText
            : _vm.IsResolving || _vm.IsReconnecting ? _vm.ResolvingText
            : _vm.IsBuffering && _vm.HasMedia ? L.T("در حال بافر…", "Buffering…") : "";
        _statusText.Text = text;
        _status.Visibility = text.Length > 0 && _osd.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnOsd(string glyph, string text)
    {
        _osdGlyph.Text = glyph;
        _osdText.Text = text;
        _osd.Visibility = Visibility.Visible;
        _status.Visibility = Visibility.Collapsed;
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    private void UpdateRecording()
    {
        _recordingText.Text = _vm.RecordingStatusText;
        _recording.Visibility = _vm.IsRecording ? Visibility.Visible : Visibility.Collapsed;
    }

    // ------------------------------------------------------------------ the controls under the pointer

    /// <summary>Shows the controls; they leave again by themselves.</summary>
    internal void Reveal()
    {
        ShowControls(true);
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void ShowControls(bool show)
    {
        if (_controlsShown == show) return;
        _controlsShown = show;
        _chrome.IsHitTestVisible = show;
        if (show) UpdateClock();
        _chrome.BeginAnimation(OpacityProperty, SystemParameters.ClientAreaAnimation ? new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(150)) : null);
        if (!SystemParameters.ClientAreaAnimation) _chrome.Opacity = show ? 1 : 0;
        FitText();
    }

    private bool OnControl(DependencyObject? d)
    {
        for (; d != null && d != _root; d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is ButtonBase || d == _seek) return true;
        return false;
    }

    /// <summary>The Windows hit-test code of the edge or corner under a point, or 0 inside.</summary>
    internal static int EdgeAt(Point p, double width, double height)
    {
        bool l = p.X < Edge, r = p.X >= width - Edge, t = p.Y < Edge, b = p.Y >= height - Edge;
        // a corner is easier to catch than eight pixels: near the end of an edge it is the corner
        bool nearL = p.X < Edge * 2, nearR = p.X >= width - Edge * 2, nearT = p.Y < Edge * 2, nearB = p.Y >= height - Edge * 2;
        if (t && nearL || l && nearT) return 13;
        if (t && nearR || r && nearT) return 14;
        if (b && nearL || l && nearB) return 16;
        if (b && nearR || r && nearB) return 17;
        return l ? 10 : r ? 11 : t ? 12 : b ? 15 : 0;
    }

    private static Cursor CursorFor(int edge) => edge switch
    {
        10 or 11 => Cursors.SizeWE,
        12 or 15 => Cursors.SizeNS,
        13 or 17 => Cursors.SizeNWSE,
        14 or 16 => Cursors.SizeNESW,
        _ => Cursors.Arrow,
    };

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (OnControl(e.OriginalSource as DependencyObject)) return;
        e.Handled = true;
        int edge = EdgeAt(e.GetPosition(_root), _root.ActualWidth, _root.ActualHeight);
        if (edge != 0) { _pip.BeginResize(edge); return; }
        if (e.ClickCount == 2)
        {
            _clickTimer.Stop();
            _main.ExitPip(activateMain: true);
            return;
        }
        _pressed = GetCursorPos(out _downAt) && _pip.TryBounds(out _downBounds);
        _moved = false;
        if (_pressed) _root.CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (!_pressed)
        {
            _root.Cursor = CursorFor(EdgeAt(e.GetPosition(_root), _root.ActualWidth, _root.ActualHeight));
            Reveal();
            return;
        }
        if (!GetCursorPos(out var now)) return;
        int dx = now.X - _downAt.X, dy = now.Y - _downAt.Y;
        if (!_moved && Math.Abs(dx) < 5 && Math.Abs(dy) < 5) return;
        _moved = true;
        _pip.MoveTo(_downBounds.Left + dx, _downBounds.Top + dy);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        _pressed = false;
        _root.ReleaseMouseCapture();
        e.Handled = true;
        if (_moved) return;
        _clickTimer.Stop(); // a second click may follow: then it means "back to the big window"
        _clickTimer.Start();
    }

    // ------------------------------------------------------------------ staying glued to the small window

    /// <summary>Windows 11 rounds the small window; this layer must not stick out at its corners.</summary>
    private void RoundCorners()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || ActualWidth <= 0) return;
        var clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), 8, 8);
        clip.Freeze();
        _root.Clip = clip;
    }

    public void Place(int x, int y, int w, int h, bool visible)
    {
        if (!visible)
        {
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible) Show();
        if (_placed == (x, y, w, h)) return;
        _placed = (x, y, w, h);
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, Math.Max(1, w), Math.Max(1, h), SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER);
    }

    public void KeepAbove()
    {
        if (_hwnd != IntPtr.Zero && IsVisible) SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L, WS_EX_TOOLWINDOW = 0x80L;
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOZORDER = 0x4, SWP_NOACTIVATE = 0x10, SWP_NOOWNERZORDER = 0x200;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Win32.POINT point);
}
