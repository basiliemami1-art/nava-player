using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using NavaPlayer.Controls;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class PlayerPage : UserControl
{
    private PlayerViewModel _vm = null!;
    private MainWindow _window = null!;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _clickTimer;
    private readonly DispatcherTimer _osdTimer;
    private bool _controlsVisible = true;
    private bool _drawerOpen;
    private bool _showRemaining;
    private Point _lastMouse;
    private Storyboard? _spin;
    private Storyboard? _pulse;
    private SeekPreview? _preview;
    private double _mpvSubMargin = 40;

    internal SeekBar SeekBar => Seek;
    internal Panel OverlayToastHost => ToastHost;
    internal UIElement OverlayDropHint => DropHint;

    public PlayerPage()
    {
        InitializeComponent();
        Surface.SizeChanged += (_, _) => UpdateSurfaceClip();
        EmptyState.SizeChanged += (_, _) => FitEmptyState();
        ControlBar.SizeChanged += (_, _) => FitEmptyState();
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.6) };
        _hideTimer.Tick += (_, _) => { _hideTimer.Stop(); TryHideControls(); };
        _clickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        _clickTimer.Tick += (_, _) => { _clickTimer.Stop(); UserTogglePause(); };
        _osdTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.4) };
        _osdTimer.Tick += (_, _) => { _osdTimer.Stop(); OsdBox.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(260))); };
    }

    public void Initialize(PlayerViewModel vm, MainWindow window)
    {
        _vm = vm;
        _window = window;
        DataContext = vm;
        DrawerContent.Initialize(vm, this);

        vm.PropertyChanged += OnVmChanged;
        vm.Osd += ShowOsd;
        vm.MediaStarted += () => { ShowControls(); UpdateStates(); ConfigureSeekPreview(); UpdateDownloadButton(); };
        Seek.SeekRequested += (t, final) =>
        {
            if (!_seekTracking) { _seekFrom = vm.Position; _seekTracking = true; } // where the drag started
            vm.Seek(t, final);
            if (!final) return;
            vm.NoteUserJump(_seekFrom, t);
            _seekTracking = false;
        };

        Seek.BookmarkContextRequested += OnSeekBarMenu;

        _preview = new SeekPreview(Dispatcher);
        _preview.Ready += (_, img) => { if (Seek.IsHovering) Seek.SetPreview(img); };
        Seek.HoverTimeChanged += t =>
        {
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double aspect = _vm.VideoHeight > 0 ? _vm.VideoWidth / _vm.VideoHeight : 16.0 / 9;
            _preview.Request(_vm.Current, t, _vm.Duration, aspect, (int)(208 * scale));
        };
        SettingsService.Changed += ConfigureSeekPreview;
        DownloadService.Changed += UpdateDownloadChip;

        vm.CompareReady += f =>
        {
            Compare.SetChoice(vm.FilmRestoreChoice, vm.RestoreChoiceIsSeries);
            Compare.Show(f.Original, f.Left, f.Top, f.Width, f.Height, f.WindowW, f.WindowH);
            ShowControls();
        };
        vm.CompareClosed += () => Compare.Hide();
        Compare.CloseRequested += () => vm.CloseCompare();
        Compare.ChoiceRequested += c => vm.SetFilmRestoreChoice(c);
        Compare.SizeChanged += (_, e) => { if (vm.CompareOpen && e.PreviousSize.Width > 0) vm.CloseCompare(); }; // the picture moved

        Loaded += OnLoaded;
        SizeChanged += (_, _) => LayoutSubtitles(false);
        Surface.MouseMove += OnSurfaceMouseMove;
        Surface.MouseLeftButtonDown += OnSurfaceMouseDown;
        Surface.MouseRightButtonUp += OnSurfaceRightClick;
        Surface.MouseWheel += OnSurfaceWheel;
        Surface.MouseLeave += (_, _) => { if (_vm.HasMedia && !_vm.IsPaused) _hideTimer.Start(); };
        ControlBar.MouseEnter += (_, _) => _hideTimer.Stop();
        ControlBar.MouseLeave += (_, _) => RestartHideTimer();

        ThemeService.SkinChanged += ApplyBarStyle;
        SettingsService.Changed += () => { ApplySubtitleStyle(); LayoutSubtitles(false); };
        ApplyBarStyle();
        ApplySubtitleStyle();
        UpdateStates();
        UpdateDurationLabel();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => LayoutSubtitles(false);

    // ------------------------------------------------------------------ download

    /// <summary>Online media (YouTube and every site yt-dlp knows) can be saved; live streams can't.</summary>
    private bool CanDownload => _vm.HasMedia && _vm.Current is { Kind: not MediaKind.File } && !_vm.IsLive;

    private void UpdateDownloadButton() => DownloadButton.Visibility = CanDownload ? Visibility.Visible : Visibility.Collapsed;

    private void OnDownloadButton(object sender, RoutedEventArgs e) => ShowDownloadMenu();
    private void OnAboutButton(object sender, RoutedEventArgs e) => OpenDrawer("info");

    public void ShowDownloadMenu()
    {
        if (!CanDownload || _vm.Current is not { } item) return;
        var menu = DownloadMenu.Build(DownloadButton, item.Resolved?.Heights, option =>
        {
            var url = item.Resolved?.WebpageUrl is { Length: > 0 } w ? w : item.Source;
            var srt = SettingsService.Current.DownloadPersianSubs ? _vm.BuildPersianSrt()?.Srt : null;
            DownloadService.Enqueue(url, _vm.Title, option, srt);
            ShowOsd("", L.T("دانلود شروع شد — ", "Download started — ") + option.Label);
        });
        OpenMenu(menu);
    }

    private long _lastChipUpdate;

    /// <summary>"⬇ ۴۵٪" in the top bar while downloads run (a few updates per second at most).</summary>
    private void UpdateDownloadChip()
    {
        int active = DownloadService.ActiveCount;
        long now = Environment.TickCount64;
        bool show = active > 0;
        if (show && DownloadChip.Visibility == Visibility.Visible && now - _lastChipUpdate < 400) return;
        _lastChipUpdate = now;
        DownloadChip.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show)
            DownloadChipText.Text = (active > 1 ? Fa.Digits(active.ToString()) + L.T(" دانلود، ", " downloads · ") : L.T("دانلود ", "Downloading ")) + Fa.Percent(DownloadService.ActiveProgress);
    }

    private void OnDownloadChip(object sender, MouseButtonEventArgs e) { OpenDrawer("downloads"); e.Handled = true; }

    /// <summary>Thumbnails in the seek-bar bubble for local videos and YouTube (storyboards).</summary>
    private void ConfigureSeekPreview()
    {
        bool on = SettingsService.Current.SeekPreview && !_vm.IsAudioOnly && !_vm.IsLive && SeekPreview.Supports(_vm.Current);
        double aspect = _vm.VideoHeight > 0 ? _vm.VideoWidth / _vm.VideoHeight : 16.0 / 9;
        Seek.ConfigurePreview(on, aspect);
    }

    public void Shutdown()
    {
        _preview?.Dispose();
    }

    // ------------------------------------------------------------------ vm → view

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.PersianText):
                OnPersianTextChanged();
                break;
            case nameof(PlayerViewModel.PersianPrevText):
                UpdatePrevLine();
                break;
            case nameof(PlayerViewModel.OriginalText):
            case nameof(PlayerViewModel.LearningMode):
                UpdateOrigWords();
                break;
            case nameof(PlayerViewModel.BannerVisible):
                AnimateBanner(_vm.BannerVisible);
                break;
            case nameof(PlayerViewModel.BannerProgress):
                if (BannerBar.Parent is FrameworkElement track) BannerBar.Width = Math.Max(0, track.ActualWidth * _vm.BannerProgress);
                break;
            case nameof(PlayerViewModel.HasMedia):
            case nameof(PlayerViewModel.IsResolving):
            case nameof(PlayerViewModel.IsBuffering):
            case nameof(PlayerViewModel.IsRecoveringVideo):
            case nameof(PlayerViewModel.IsReconnecting):
            case nameof(PlayerViewModel.IsAudioOnly):
            case nameof(PlayerViewModel.ErrorText):
                UpdateStates();
                if (e.PropertyName == nameof(PlayerViewModel.IsAudioOnly)) ConfigureSeekPreview();
                break;
            case nameof(PlayerViewModel.ShowMusicLyricsPanel):
                LayoutMusic();
                break;
            case nameof(PlayerViewModel.CanHaveLyrics):
            case nameof(PlayerViewModel.MusicLyricsOn):
            case nameof(PlayerViewModel.MusicLyricsStatus):
                LayoutMusic();
                break;
            case nameof(PlayerViewModel.VideoWidth):
            case nameof(PlayerViewModel.VideoHeight):
                ConfigureSeekPreview();
                break;
            case nameof(PlayerViewModel.IsPaused):
                if (_vm.IsPaused) ShowControls(); else RestartHideTimer();
                if (_vm.CompareStale()) _vm.CloseCompare();
                break;
            case nameof(PlayerViewModel.Duration):
            case nameof(PlayerViewModel.Position):
            case nameof(PlayerViewModel.IsLive):
                if (!_autoCollapsed.Contains(BottomArea)) UpdateDurationLabel();
                if (e.PropertyName == nameof(PlayerViewModel.Position) && _vm.CompareStale()) _vm.CloseCompare();
                break;
            case nameof(PlayerViewModel.FilmRestoreChoice):
                if (_vm.CompareOpen) Compare.SetChoice(_vm.FilmRestoreChoice, _vm.RestoreChoiceIsSeries);
                break;
            case nameof(PlayerViewModel.SleepActive):
                SleepButton.Foreground = _vm.SleepActive ? (Brush)FindResource("Accent2") : Brushes.White;
                break;
            case nameof(PlayerViewModel.IsChannelMode):
                FitControls(ControlRow.ActualWidth);
                break;
            case nameof(PlayerViewModel.Shuffle):
                ShuffleButton.Foreground = _vm.Shuffle ? (Brush)FindResource("Accent2") : Brushes.White;
                break;
            case nameof(PlayerViewModel.LoopPlaylist):
            case nameof(PlayerViewModel.RepeatOne):
                RepeatButton.Foreground = _vm.LoopPlaylist || _vm.RepeatOne ? (Brush)FindResource("Accent2") : Brushes.White;
                break;
        }
    }

    // ------------------------------------------------------------------ Persian lines: ease in and out

    private bool _faFadingOut;
    private string? _faBefore;
    /// <summary>The line as the view model gave it (FaText may hold it split in two balanced halves).</summary>
    private string? _faRaw;

    /// <summary>
    /// A line too long for one row is split by hand near its middle — after a comma or full stop when one is
    /// close — so the two rows come out about equal, like a professionally set subtitle (plain wrapping
    /// leaves a long row over a word or two).
    /// </summary>
    private string Balanced(string text)
    {
        if (text.Contains('\n') || FaText.FontSize <= 0) return text;
        double max = SubtitleStack.MaxWidth - FaBox.Padding.Left - FaBox.Padding.Right - 8;
        if (double.IsInfinity(max) || double.IsNaN(max) || max < 100) return text;
        var face = new Typeface(FaText.FontFamily, FaText.FontStyle, FaText.FontWeight, FaText.FontStretch);
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double Width(string s) => new FormattedText(s, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.RightToLeft,
            face, FaText.FontSize, Brushes.White, dip).WidthIncludingTrailingWhitespace;
        double whole = Width(text);
        if (whole <= max || whole > max * 1.9) return text; // fits on one row, or needs three anyway
        int mid = text.Length / 2, best = -1;
        double bestScore = double.MaxValue;
        for (int i = 1; i < text.Length - 1; i++)
        {
            if (text[i] != ' ') continue;
            double score = Math.Abs(i - mid) - ("،.؛!؟:…".Contains(text[i - 1]) ? text.Length * 0.12 : 0);
            if (score >= bestScore || Width(text[..i]) > max || Width(text[(i + 1)..]) > max) continue;
            bestScore = score;
            best = i;
        }
        return best < 0 ? text : text[..best] + "\n" + text[(best + 1)..];
    }

    /// <summary>A line eases in, a new line fades up over the old, and the last one eases out: no blinking.</summary>
    private void OnPersianTextChanged()
    {
        var text = _vm.PersianText;
        if (text != null)
        {
            bool appearing = FaBox.Visibility != Visibility.Visible || _faFadingOut;
            _faBefore = appearing ? null : _faRaw;
            bool changed = _faRaw != text;
            _faFadingOut = false;
            _faRaw = text;
            FaText.Text = Balanced(text);
            FaBox.Visibility = Visibility.Visible;
            UpdatePrevLine();
            var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
            if (appearing)
                FaBox.BeginAnimation(OpacityProperty, new DoubleAnimation(FaBox.Opacity >= 1 ? 0 : FaBox.Opacity, 1, TimeSpan.FromMilliseconds(130)) { EasingFunction = ease });
            else if (changed)
                FaText.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(150)) { EasingFunction = ease });
        }
        else if (FaBox.Visibility == Visibility.Visible && !_faFadingOut)
        {
            _faFadingOut = true;
            var a = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } };
            a.Completed += (_, _) =>
            {
                if (!_faFadingOut) return;
                _faFadingOut = false;
                FaBox.Visibility = Visibility.Collapsed;
                FaText.Text = "";
                _faRaw = null;
                FaPrevText.Text = "";
                FaPrevText.Visibility = Visibility.Collapsed;
            };
            FaBox.BeginAnimation(OpacityProperty, a);
        }
    }

    /// <summary>The previous line, still being read, above the new one: it moves up and dims.</summary>
    private void UpdatePrevLine()
    {
        if (_faFadingOut) return;
        var prev = _vm.PersianPrevText;
        if (prev == null)
        {
            FaPrevText.Visibility = Visibility.Collapsed;
            FaPrevText.Text = "";
            return;
        }
        if (FaPrevText.Text == prev && FaPrevText.Visibility == Visibility.Visible) return;
        bool movedUp = prev == _faBefore;
        FaPrevText.Text = prev;
        FaPrevText.Visibility = Visibility.Visible;
        FaPrevText.BeginAnimation(OpacityProperty, movedUp
            ? new DoubleAnimation(1, 0.62, TimeSpan.FromMilliseconds(260)) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } }
            : null);
    }

    private void UpdateStates()
    {
        bool media = _vm.HasMedia;
        bool empty = !media && !_vm.IsResolving && string.IsNullOrEmpty(_vm.ErrorText);
        if (empty && (EmptyState.Visibility != Visibility.Visible || EmptyRecent.ItemsSource == null)) RefreshRecent();
        EmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        bool away = _window.PipOpen;
        PipNotice.Visibility = away && !empty ? Visibility.Visible : Visibility.Collapsed;
        SubtitleStack.Visibility = away ? Visibility.Collapsed : Visibility.Visible; // the small window shows them
        AudioArt.Visibility = media && _vm.IsAudioOnly && !away ? Visibility.Visible : Visibility.Collapsed;
        bool recovering = media && (_vm.IsRecoveringVideo || _vm.IsReconnecting);
        bool busy = _vm.IsResolving || recovering || (media && _vm.IsBuffering);
        Busy.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        BusyText.Visibility = _vm.IsResolving || recovering ? Visibility.Visible : Visibility.Collapsed;
        if (busy) StartSpinner(); else StopSpinner();
        if (AudioArt.Visibility == Visibility.Visible) StartPulse(); else StopPulse();
        SetGroupVisible(TopBar, media || _vm.IsResolving);
        SetGroupVisible(BottomArea, media || _vm.IsResolving || _vm.Playlist.Count > 0);
        if (!media) ShowControls();
        if (empty) Dispatcher.BeginInvoke(FitEmptyState, DispatcherPriority.Loaded); // the bar may have just come or gone
    }

    /// <summary>Visibility by state, without undoing the auto-hide of the controls.</summary>
    private void SetGroupVisible(UIElement el, bool wanted)
    {
        if (!wanted) { _autoCollapsed.Remove(el); el.Visibility = Visibility.Collapsed; return; }
        el.Visibility = _autoCollapsed.Contains(el) ? Visibility.Collapsed : Visibility.Visible;
        if (el is FrameworkElement fe && !_autoCollapsed.Contains(el) && fe.DataContext != _vm) fe.DataContext = _vm;
    }

    private void StartSpinner()
    {
        if (_spin != null) return;
        // This page is a layered window: every animation frame is copied to the compositor, so
        // endless decorative animations run at a modest frame rate.
        _spin = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
        Timeline.SetDesiredFrameRate(_spin, 30);
        var a = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9));
        Storyboard.SetTarget(a, Spinner);
        Storyboard.SetTargetProperty(a, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
        _spin.Children.Add(a);
        _spin.Begin();
    }

    private void StopSpinner()
    {
        _spin?.Stop();
        _spin = null;
    }

    private void StartPulse()
    {
        if (_pulse != null) return;
        _pulse = new Storyboard { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
        Timeline.SetDesiredFrameRate(_pulse, 15);
        foreach (var prop in new[] { "ScaleX", "ScaleY" })
        {
            var a = new DoubleAnimation(0.92, 1.12, TimeSpan.FromSeconds(1.6)) { EasingFunction = new SineEase() };
            Storyboard.SetTarget(a, Pulse);
            Storyboard.SetTargetProperty(a, new PropertyPath($"(UIElement.RenderTransform).(ScaleTransform.{prop})"));
            _pulse.Children.Add(a);
        }
        _pulse.Begin();
    }

    private void StopPulse()
    {
        _pulse?.Stop();
        _pulse = null;
    }

    private void UpdateDurationLabel()
    {
        DurationLabel.Text = _showRemaining && !_vm.IsLive ? _vm.RemainingText : _vm.DurationText;
    }

    private void OnToggleRemaining(object sender, MouseButtonEventArgs e)
    {
        _showRemaining = !_showRemaining;
        UpdateDurationLabel();
        e.Handled = true;
    }

    // ------------------------------------------------------------------ style

    private void ApplyBarStyle()
    {
        bool floating = ThemeService.Current.FloatingBar;
        if (floating)
        {
            ControlBar.Margin = new Thickness(22, 0, 22, 18);
            ControlBar.CornerRadius = new CornerRadius(20);
            ControlBar.SetResourceReference(Border.BackgroundProperty, "OverlayPanel");
            ControlBar.BorderThickness = new Thickness(1);
            BottomShade.Height = 150;
        }
        else
        {
            ControlBar.Margin = new Thickness(0);
            ControlBar.CornerRadius = new CornerRadius(0);
            ControlBar.Background = Brushes.Transparent;
            ControlBar.BorderThickness = new Thickness(0);
            BottomShade.Height = 190;
        }
        ApplyControlPreferences();
        LayoutSubtitles(false);
    }

    private void ApplySubtitleStyle()
    {
        var s = SettingsService.Current;
        FaBox.Background = s.PersianBackground ? new SolidColorBrush(Color.FromArgb(0xA8, 0x05, 0x06, 0x0A)) : Brushes.Transparent;
        Brush text;
        try { text = new SolidColorBrush((Color)ColorConverter.ConvertFromString(s.PersianColor)); text.Freeze(); }
        catch { text = Brushes.White; }
        FaText.Foreground = FaPrevText.Foreground = text;
        foreach (var t in new[] { FaText, FaPrevText })
            if (t.Effect is System.Windows.Media.Effects.DropShadowEffect fx)
            {
                fx.BlurRadius = s.PersianBackground ? 6 : 9;
                fx.Opacity = s.PersianBackground ? 0.8 : 1;
            }
    }

    /// <summary>Scales subtitle size with the player and lifts them above the controls when visible.</summary>
    private void LayoutSubtitles(bool animate)
    {
        if (ActualHeight <= 0) return;
        var s = SettingsService.Current;
        double scale = Math.Clamp(ActualHeight / 720.0, 0.7, 2.4);
        FaText.FontSize = s.PersianFontSize * scale;
        FaText.LineHeight = FaText.FontSize * 1.55;
        FaPrevText.FontSize = FaText.FontSize * 0.86;
        FaPrevText.LineHeight = FaPrevText.FontSize * 1.5;
        OrigText.FontSize = Math.Max(13, s.PersianFontSize * 0.62 * scale);
        // Keep subtitles in the visible part of the video while the side panel is open.
        double side = _drawerOpen && ActualWidth - Drawer.Width - 24 >= 420 ? Drawer.Width + 24 : 0;
        SubtitleStack.MaxWidth = Math.Max(300, (ActualWidth - side) * 0.86);
        if (_faRaw != null) { var balanced = Balanced(_faRaw); if (FaText.Text != balanced) FaText.Text = balanced; } // a new width: split again

        double bottom = ActualHeight * s.PersianBottomMargin / 100.0;
        if (_controlsVisible && _vm?.HasMedia == true)
        {
            double bar = ControlBar.ActualHeight + ControlBar.Margin.Bottom + 12;
            bottom = Math.Max(bottom, bar);
        }
        var target = new Thickness(40, 0, 40 + side, bottom);
        // the skip button sits just above the controls, or low over the picture when they are hidden
        SkipButton.Margin = new Thickness(0, 0, 34 + side, _controlsVisible && _vm?.HasMedia == true
            ? ControlBar.ActualHeight + ControlBar.Margin.Bottom + 18 : 56);

        // mpv's own subtitles (libass) are positioned in 720-line script units; keep them above the bar too.
        double mpvMargin = _controlsVisible && _vm?.HasMedia == true && !_window.PipOpen
            ? Math.Clamp((ControlBar.ActualHeight + ControlBar.Margin.Bottom + 12) / ActualHeight * 720, 40, 300)
            : 40;
        if (_vm != null && Math.Abs(mpvMargin - _mpvSubMargin) > 1)
        {
            _mpvSubMargin = mpvMargin;
            _vm.Mpv.SetLong("sub-margin-y", (long)mpvMargin);
        }
        if (animate)
        {
            var a = new ThicknessAnimation(target, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            SubtitleStack.BeginAnimation(MarginProperty, a);
        }
        else
        {
            SubtitleStack.BeginAnimation(MarginProperty, null);
            SubtitleStack.Margin = target;
        }
    }

    // ------------------------------------------------------------------ controls visibility

    private void ShowControls()
    {
        Surface.Cursor = null;
        if (!_controlsVisible)
        {
            _controlsVisible = true;
            Fade(TopBar, 1);
            Fade(BottomArea, 1);
            TopBar.IsHitTestVisible = BottomArea.IsHitTestVisible = true;
            UpdateLyricsHint();
            // The bar may have just come back from Collapsed: measure it before moving the subtitles up.
            Dispatcher.BeginInvoke(() => LayoutSubtitles(true), DispatcherPriority.Loaded);
        }
        RestartHideTimer();
    }

    /// <summary>Test hook: show the controls and keep them up.</summary>
    internal void RevealControls()
    {
        ShowControls();
        BottomArea.UpdateLayout();
    }
    internal void TestShowControls()
    {
        ShowControls();
        _hideTimer.Stop();
    }

    private void RestartHideTimer()
    {
        _hideTimer.Stop();
        if (_vm != null && _vm.HasMedia && !_vm.IsPaused) _hideTimer.Start();
    }

    private void TryHideControls()
    {
        if (!_vm.HasMedia || _vm.IsPaused || _drawerOpen || Seek.IsDragging) return;
        if (ControlBar.IsKeyboardFocusWithin || ControlBar.IsMouseOver || TopBar.IsMouseOver) { RestartHideTimer(); return; }
        if (ContextMenuOpen) return;
        _controlsVisible = false;
        Fade(TopBar, 0);
        Fade(BottomArea, 0);
        TopBar.IsHitTestVisible = BottomArea.IsHitTestVisible = false;
        UpdateLyricsHint();
        if (Surface.IsMouseOver) Surface.Cursor = Cursors.None;
        LayoutSubtitles(true);
    }

    private bool ContextMenuOpen => Surface.ContextMenu?.IsOpen == true || _openMenu?.IsOpen == true;

    // Control groups faded out by the auto-hide (UpdateStates owns their Visible/Collapsed otherwise).
    private readonly HashSet<UIElement> _autoCollapsed = new();

    /// <summary>
    /// Fades a control group. Once faded out it is also collapsed: the page is a layered window, and
    /// invisible-but-present controls (the ticking clock, the moving seek bar) would keep forcing
    /// layout and redraws of the whole overlay.
    /// </summary>
    private void Fade(UIElement el, double to)
    {
        if (to > 0 && _autoCollapsed.Remove(el) && el.Visibility == Visibility.Collapsed)
        {
            // Reconnect the bindings (clock, seek bar) before it shows.
            if (el is FrameworkElement fe) fe.DataContext = _vm;
            if (el == BottomArea) UpdateDurationLabel();
            el.Visibility = Visibility.Visible;
        }
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 0 ? 160 : 380));
        if (to <= 0)
            a.Completed += (_, _) =>
            {
                if (el.Opacity > 0.01 || el.Visibility != Visibility.Visible || _controlsVisible) return;
                el.Visibility = Visibility.Collapsed;
                _autoCollapsed.Add(el);
                // Even collapsed, a ticking binding re-renders the whole layered overlay window.
                if (el == BottomArea) BottomArea.DataContext = null;
            };
        el.BeginAnimation(OpacityProperty, a);
    }

    private void OnSurfaceMouseMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(Surface);
        if (Math.Abs(p.X - _lastMouse.X) < 2 && Math.Abs(p.Y - _lastMouse.Y) < 2) return;
        _lastMouse = p;
        ShowControls();
    }

    // ------------------------------------------------------------------ mouse on video

    private bool IsOnChrome(DependencyObject? d)
    {
        while (d != null)
        {
            if (d == ControlBar || d == TopBar || d == Drawer || d == Lyrics || d is ButtonBase || d is Slider || d == ErrorBanner) return true;
            if (d == EmptyState) return true;
            d = d is Visual || d is System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    private void OnSurfaceMouseDown(object sender, MouseButtonEventArgs e)
    {
        _window.FocusPlayer();
        if (IsOnChrome(e.OriginalSource as DependencyObject)) return;
        if (_drawerOpen) { CloseDrawer(); e.Handled = true; return; }
        if (!_vm.HasMedia) return;
        if (e.ClickCount == 2)
        {
            _clickTimer.Stop();
            _window.ToggleFullscreen();
        }
        else
        {
            _clickTimer.Stop();
            _clickTimer.Start();
        }
        e.Handled = true;
    }

    private void UserTogglePause()
    {
        // after Stop, Space plays the current item again (from where it was left)
        if (!_vm.HasMedia) { _vm.PlayPause(); return; }
        bool willPause = !_vm.IsPaused;
        _vm.PlayPause();
        Flash(willPause ? Glyphs.Pause : Glyphs.Play);
    }

    private void Flash(string glyph)
    {
        FlashGlyph.Text = glyph;
        var dur = TimeSpan.FromMilliseconds(520);
        FlashHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.95, 0, dur) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn } });
        FlashScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.7, 1.3, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        FlashScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.7, 1.3, dur) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private void OnSurfaceWheel(object sender, MouseWheelEventArgs e)
    {
        if (Drawer.IsMouseOver || Lyrics.IsMouseOver || !_vm.HasMedia) return;
        _vm.ChangeVolume(e.Delta > 0 ? 5 : -5);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ OSD

    private void ShowOsd(string glyph, string text)
    {
        OsdGlyph.Text = glyph;
        OsdText.Text = text;
        // Volume messages get a level bar (0–150 %, with a tick at 100 %).
        bool volume = text.StartsWith(L.T("صدا ", "Volume ")) && !_vm.IsMuted;
        OsdLevelHost.Visibility = volume ? Visibility.Visible : Visibility.Collapsed;
        if (volume)
        {
            OsdLevelHost.UpdateLayout();
            double w = Math.Max(150, OsdLevelHost.ActualWidth);
            OsdLevelFill.BeginAnimation(WidthProperty, new DoubleAnimation(w * Math.Clamp(_vm.Volume / 150, 0, 1), TimeSpan.FromMilliseconds(120)));
            OsdLevelMark.Margin = new Thickness(w * 100 / 150 - 1, 0, 0, 0);
        }
        OsdBox.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        _osdTimer.Stop();
        _osdTimer.Start();
    }

    // ------------------------------------------------------------------ buttons

    private void OnVolumeSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        // While the bar is auto-hidden its bindings are disconnected and the slider falls back to 0.
        if (_vm == null || !ReferenceEquals(BottomArea.DataContext, _vm) || Math.Abs(e.NewValue - _vm.Volume) < 0.5) return;
        _vm.SetVolume(Math.Round(e.NewValue));
    }

    private void OnBack10(object sender, RoutedEventArgs e) => _vm.SeekRelative(-10);
    private void OnFwd10(object sender, RoutedEventArgs e) => _vm.SeekRelative(10);
    private void OnFullscreen(object sender, RoutedEventArgs e) => _window.ToggleFullscreen();
    private void OnPersianToggle(object sender, RoutedEventArgs e) => _vm.TogglePersian();
    private void OnPersianChip(object sender, MouseButtonEventArgs e) { OpenDrawer("subs"); e.Handled = true; }
    private void OnAiDubToggle(object sender, RoutedEventArgs e) => _vm.ToggleAiDub();
    private void OnSkipIntro(object sender, RoutedEventArgs e) => _vm.SkipIntro();
    private bool _seekTracking;
    private double _seekFrom;

    /// <summary>
    /// The transport sits exactly in the middle while both side groups fit beside it; when the window is
    /// too narrow for that, the side groups take what they need and the transport centres between them
    /// (instead of a side group being cut off).
    /// </summary>
    private void OnControlRowSize(object sender, SizeChangedEventArgs e)
    {
        double total = ControlRow.ActualWidth;
        if (total > 0 && _vm != null) FitControls(total);
        if (total <= 0) return;
        VolumeSlider.Width = total < 760 ? 76 : 104;
        VolumeValue.Visibility = total < 760 ? Visibility.Collapsed : Visibility.Visible;
        double left = Used(LeftControls), right = Used(RightControls);
        bool stacked = left + right + CenterControls.ActualWidth + 16 > total;
        Grid.SetRow(LeftControls, stacked ? 1 : 0);
        bool separate = left + right + 8 > total;
        Grid.SetRow(RightControls, separate ? 2 : stacked ? 1 : 0);
        Grid.SetColumn(RightControls, separate ? 0 : 2);
        Grid.SetColumnSpan(RightControls, separate ? 3 : 1);
        Grid.SetColumnSpan(LeftControls, stacked ? 3 : 1);
        LeftControls.HorizontalAlignment = HorizontalAlignment.Left;
        Grid.SetColumn(CenterControls, stacked ? 0 : 1);
        Grid.SetColumnSpan(CenterControls, stacked ? 3 : 1);
        double side = Math.Max(left, right);
        bool centred = stacked || (total - CenterControls.ActualWidth) / 2 >= side;
        var cols = ControlRow.ColumnDefinitions;
        var outer = centred ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        if (cols[0].Width == outer) return;
        cols[0].Width = cols[2].Width = outer;
        cols[1].Width = centred ? GridLength.Auto : new GridLength(1, GridUnitType.Star);

        static double Used(Panel p) => p.Children.OfType<FrameworkElement>()
            .Where(c => c.Visibility != Visibility.Collapsed).Sum(c => c.ActualWidth + c.Margin.Left + c.Margin.Right);
    }
    private void OnDubChip(object sender, MouseButtonEventArgs e) { OpenDrawer("audio"); e.Handled = true; }
    private void OnAssistantButton(object sender, RoutedEventArgs e) => _window.OpenAssistant();
    private void OnSubtitlesButton(object sender, RoutedEventArgs e) => OpenDrawer("subs");
    private void OnAudioButton(object sender, RoutedEventArgs e) => OpenDrawer("audio");
    private void OnPlaylistButton(object sender, RoutedEventArgs e) => OpenDrawer("playlist");
    private void OnSettingsButton(object sender, RoutedEventArgs e) => OpenDrawer("video");
    private void OnDrawerButton(object sender, RoutedEventArgs e) { if (_drawerOpen) CloseDrawer(); else OpenDrawer("playlist"); }
    private void OnOpenFile(object sender, RoutedEventArgs e) => OpenFileDialog();
    private void OnOpenFolder(object sender, RoutedEventArgs e) => OpenFolderDialog();
    private void OnOpenUrl(object sender, RoutedEventArgs e) => _window.OpenUrlDialog();

    private ContextMenu? _openMenu;

    private void OnSpeedButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SpeedButton.IsVisible ? SpeedButton : MoreControls, Placement = PlacementMode.Top, FlowDirection = L.Flow };
        foreach (var sp in new[] { 0.25, 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.5, 3.0 })
        {
            var v = sp;
            var mi = new MenuItem
            {
                Header = sp == 1 ? L.T("عادی", "Normal") : Fa.AlwaysDigits(sp.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) + "×",
                IsCheckable = true,
                IsChecked = Math.Abs(_vm.Speed - sp) < 0.001,
            };
            mi.Click += (_, _) => _vm.SetSpeed(v);
            menu.Items.Add(mi);
        }
        OpenMenu(menu);
    }

    public void ShowRemote() => OnRemoteButton(RemoteButton, new RoutedEventArgs());

    /// <summary>The pairing QR code in a popup (turns the phone remote on if it was off).</summary>
    private void OnRemoteButton(object sender, RoutedEventArgs e)
    {
        if (!RemoteService.IsRunning) RemoteService.SetEnabled(true);
        var menu = new ContextMenu { PlacementTarget = RemoteButton, Placement = PlacementMode.Bottom, FlowDirection = L.Flow };
        menu.Items.Add(new MenuItem { Header = L.T("کنترل با گوشی", "Phone remote"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
        var url = RemoteService.IsRunning ? RemoteService.Url : null;
        if (url == null)
        {
            menu.Items.Add(new MenuItem { Header = RemoteService.LastError ?? L.T("کامپیوتر به هیچ شبکه‌ای وصل نیست.", "This PC isn't connected to any network."), IsEnabled = false });
        }
        else
        {
            var img = new Image { Source = QrCode.Encode(url).ToImage(Colors.Black, Colors.White), Width = 220, Height = 220 };
            RenderOptions.SetEdgeMode(img, EdgeMode.Aliased);
            var card = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(14), Padding = new Thickness(6), Child = img, HorizontalAlignment = HorizontalAlignment.Center };
            menu.Items.Add(new MenuItem { Header = card, IsHitTestVisible = false, Focusable = false, Margin = new Thickness(0, 4, 0, 4) });
            menu.Items.Add(new MenuItem { Header = L.T("با دوربین گوشی اسکن کنید؛ گوشی و کامپیوتر باید روی یک مودم باشند.", "Scan with your phone's camera; the phone and the PC must be on the same network."), IsHitTestVisible = false, Focusable = false });
            menu.Items.Add(new MenuItem { Header = url.Split("/#")[0], IsHitTestVisible = false, Focusable = false, FlowDirection = FlowDirection.LeftToRight, Opacity = 0.7 });
        }
        menu.Items.Add(new Separator());
        var off = new MenuItem { Header = L.T("خاموش کردن کنترل با گوشی", "Turn off the phone remote") };
        off.Click += (_, _) => { RemoteService.SetEnabled(false); ShowOsd(Glyphs.Phone, L.T("کنترل با گوشی خاموش شد", "Phone remote turned off")); };
        menu.Items.Add(off);
        OpenMenu(menu);
    }

    private void OnStop(object sender, RoutedEventArgs e) => _vm.Stop();

    private void OnUpNextPlay(object sender, RoutedEventArgs e) => _vm.PlayUpNextNow();
    private void OnUpNextCancel(object sender, RoutedEventArgs e) => _vm.CancelUpNext();

    /// <summary>Picture quality (with what an hour of it costs in data) and, for dubbed videos, the audio language.</summary>
    private void OnQualityButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = QualityButton, Placement = PlacementMode.Top, FlowDirection = L.Flow };
        var qualities = _vm.QualityOptions;
        if (qualities.Count > 0)
        {
            menu.Items.Add(new MenuItem { Header = L.T("کیفیت تصویر", "Picture quality"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
            foreach (var q in qualities)
            {
                var mi = new MenuItem
                {
                    Header = new TextBlock { Text = q.Label, FlowDirection = FlowDirection.LeftToRight },
                    InputGestureText = q.Detail,
                    IsCheckable = true,
                    IsChecked = q.IsCurrent,
                };
                var id = q.FormatId;
                mi.Click += (_, _) => _vm.SetVideoChoice(id);
                menu.Items.Add(mi);
            }
        }
        var languages = _vm.AudioLanguageOptions;
        if (languages.Count > 0)
        {
            if (menu.Items.Count > 0) menu.Items.Add(new Separator());
            // many dubbed versions (MrBeast-style videos have ~25): a submenu keeps the quality list in view
            ItemsControl host = menu;
            if (languages.Count > 5)
            {
                var sub = new MenuItem { Header = L.T("زبان صدا: ", "Audio language: ") + (languages.FirstOrDefault(l => l.IsCurrent)?.Label ?? "—"), FlowDirection = L.Flow };
                menu.Items.Add(sub);
                host = sub;
            }
            else menu.Items.Add(new MenuItem { Header = L.T("زبان صدا", "Audio language"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
            foreach (var l in languages)
            {
                var mi = new MenuItem { Header = l.Label, IsCheckable = true, IsChecked = l.IsCurrent };
                var id = l.FormatId;
                mi.Click += (_, _) => _vm.SetAudioChoice(id);
                host.Items.Add(mi);
            }
        }
        if (_vm.CurrentQualityHeight is var h && PlayerViewModel.DefaultQualities.Contains(h) && h != SettingsService.Current.YouTubeMaxHeight)
        {
            menu.Items.Add(new Separator());
            var def = new MenuItem { Header = L.T($"همین کیفیت ({h}p) پیش‌فرض ویدیوهای بعدی باشد", $"Make this quality ({h}p) the default for next videos") };
            def.Click += (_, _) =>
            {
                SettingsService.Current.YouTubeMaxHeight = h;
                SettingsService.Save(notify: false);
                ShowOsd(Glyphs.Quality, L.T($"ویدیوهای بعدی با کیفیت {h}p پخش می‌شوند", $"Next videos will play at {h}p"));
            };
            menu.Items.Add(def);
        }
        OpenMenu(menu);
    }

    private void OnSleepButton(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = SleepButton.IsVisible ? SleepButton : MoreControls, Placement = PlacementMode.Top, FlowDirection = L.Flow };
        MenuItem Choice(string header, int minutes)
        {
            var mi = new MenuItem { Header = header, IsCheckable = true, IsChecked = _vm.SleepMinutes == minutes };
            mi.Click += (_, _) => _vm.SetSleepTimer(minutes);
            return mi;
        }
        menu.Items.Add(new MenuItem { Header = L.T("تایمر خواب", "Sleep timer"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
        menu.Items.Add(Choice(L.T("خاموش", "Off"), 0));
        menu.Items.Add(Choice(L.T("پایان همین قسمت", "End of this episode"), -1));
        foreach (var m in PlayerViewModel.SleepPresets)
            menu.Items.Add(Choice(m < 60 || m % 60 != 0 ? Fa.Num(m) + L.T(" دقیقه", " min") : Fa.Num(m / 60) + L.T(" ساعت", " h"), m));
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = L.T("بعد از توقف پخش", "After playback stops"), IsEnabled = false, FontWeight = FontWeights.SemiBold });
        foreach (var (action, label) in new[] { ("pause", L.T("فقط توقف پخش", "Just stop playback")), ("display", L.T("خاموش کردن صفحه‌نمایش", "Turn off the display")), ("sleep", L.T("خواباندن کامپیوتر", "Put the PC to sleep")) })
        {
            var mi = new MenuItem { Header = label, IsCheckable = true, IsChecked = SettingsService.Current.SleepAction == action };
            var a = action;
            mi.Click += (_, _) => _vm.SetSleepAction(a);
            menu.Items.Add(mi);
        }
        OpenMenu(menu);
    }

    private void OpenMenu(ContextMenu menu)
    {
        _openMenu = menu;
        menu.Closed += (_, _) => RestartHideTimer();
        menu.IsOpen = true;
    }

    // ------------------------------------------------------------------ drawer

    public void OpenDrawer(string tab)
    {
        DrawerContent.ShowTab(tab);
        if (_drawerOpen) return;
        _drawerOpen = true;
        Drawer.Visibility = Visibility.Visible;
        if (!SystemParameters.ClientAreaAnimation)
        {
            DrawerShift.BeginAnimation(TranslateTransform.XProperty, null);
            DrawerShift.X = 0;
            Drawer.BeginAnimation(OpacityProperty, null);
            Drawer.Opacity = 1;
        }
        else
        {
            DrawerShift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(420, 0, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            Drawer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        }
        ShowControls();
        LayoutSubtitles(true);
    }

    /// <summary>Before/after on the paused frame (from the picture drawer, or the test hook).</summary>
    public void StartCompare()
    {
        if (_vm.CompareOpen) { _vm.CloseCompare(); return; }
        CloseDrawer();
        _vm.StartCompare();
    }

    public void CloseDrawer()
    {
        if (!_drawerOpen) return;
        HelpButton.Active?.Dismiss();
        _drawerOpen = false;
        if (!SystemParameters.ClientAreaAnimation) Drawer.Visibility = Visibility.Collapsed;
        else
        {
            var a = new DoubleAnimation(0, 420, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            a.Completed += (_, _) => { if (!_drawerOpen) Drawer.Visibility = Visibility.Collapsed; };
            DrawerShift.BeginAnimation(TranslateTransform.XProperty, a);
            Drawer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        }
        RestartHideTimer();
        LayoutSubtitles(true);
        _window.FocusPlayer();
    }

    // ------------------------------------------------------------------ empty state

    private int _recentRound;

    /// <summary>
    /// The three most recent items that can still be played (a snapshot, not a live list). Films on another
    /// computer or a network drive join once it has answered: switched off, it would hold the window up for half a minute.
    /// </summary>
    public void RefreshRecent()
    {
        int round = ++_recentRound;
        _ = FileProbe.FirstReachableAsync(HistoryService.Items.ToList(), h => h.Kind == "file" ? h.Source : null, 3, items =>
        {
            if (round != _recentRound) return;
            EmptyRecent.ItemsSource = items;
            FitEmptyState();
        });
    }

    /// <summary>Drops the extras on short windows so the drop zone always fits.</summary>
    private void FitEmptyState()
    {
        double h = EmptyState.ActualHeight;
        if (h <= 0 || EmptyState.Visibility != Visibility.Visible) return;
        // With a queue, the bar stays after Stop so that it can be played again: keep the content above it.
        double bar = BottomArea.Visibility == Visibility.Visible ? Math.Max(0, ControlBar.DesiredSize.Height - 12) : 0;
        EmptyContent.Margin = new Thickness(40, 24, 40, 24 + bar);
        h -= bar;
        bool hasRecent = EmptyRecent.Items.Count > 0;
        EmptyRecentPanel.Visibility = hasRecent && h >= 600 ? Visibility.Visible : Visibility.Collapsed;
        EmptyChips.Visibility = h >= 520 ? Visibility.Visible : Visibility.Collapsed;
        EmptyHints.Visibility = h >= 470 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Test hook: how far the empty page's content stays above the bar (negative: it runs under it).</summary>
    internal double TestEmptyClearance() =>
        ControlBar.TranslatePoint(new Point(), this).Y - EmptyContent.TranslatePoint(new Point(0, EmptyContent.ActualHeight), this).Y;

    private async void OnRecentClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not HistoryEntry h) return;
        if (h.Kind != "file") _ = _vm.OpenUrlAsync(h.Source);
        else if (await _window.FindFileAsync(h.Source)) _vm.OpenPaths(new[] { h.Source });
    }

    private double _cornerRadius = -1;

    /// <summary>Rounds the player's corners like the page frame around it (0 in fullscreen).</summary>
    public void SetCornerRadius(double radius)
    {
        if (Math.Abs(radius - _cornerRadius) < 0.01) return;
        _cornerRadius = radius;
        UpdateSurfaceClip();
    }

    private void UpdateSurfaceClip()
    {
        if (_cornerRadius <= 0 || Surface.ActualWidth <= 0) { Surface.Clip = null; return; }
        var clip = new RectangleGeometry(new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight), _cornerRadius, _cornerRadius);
        clip.Freeze();
        Surface.Clip = clip;
    }

    public void OnFullscreenChanged(bool fullscreen)
    {
        FullscreenButton.Content = fullscreen ? Glyphs.BackToWindow : Glyphs.FullScreen;
        FullscreenButton.ToolTip = fullscreen ? L.T("خروج از تمام‌صفحه (Esc)", "Exit full screen (Esc)") : L.T("تمام‌صفحه (F)", "Full screen (F)");
        Dispatcher.BeginInvoke(() => LayoutSubtitles(false), DispatcherPriority.Loaded);
        ShowControls();
        _window.FocusPlayer();
    }

    // ------------------------------------------------------------------ dialogs

    public void OpenFileDialog(bool append = false)
    {
        var exts = string.Join(";", PlayerViewModel.MediaExtensions.Select(e => "*" + e));
        var subs = string.Join(";", PlayerViewModel.SubtitleExtensions.Select(e => "*" + e));
        var dlg = new OpenFileDialog
        {
            Title = append ? L.T("افزودن به فهرست پخش", "Add to play queue") : L.T("باز کردن فایل", "Open file"),
            Multiselect = true,
            Filter = L.T($"همهٔ رسانه‌ها|{exts}|زیرنویس|{subs}|همهٔ فایل‌ها|*.*", $"All media|{exts}|Subtitles|{subs}|All files|*.*"),
        };
        if (dlg.ShowDialog(_window) == true)
        {
            _window.ShowPage("player");
            _vm.OpenPaths(dlg.FileNames, append);
        }
    }

    public void OpenFolderDialog()
    {
        var dlg = new OpenFolderDialog { Title = L.T("انتخاب پوشه برای پخش", "Choose a folder to play"), Multiselect = true };
        if (dlg.ShowDialog(_window) == true)
        {
            _window.ShowPage("player");
            _vm.OpenPaths(dlg.FolderNames);
        }
    }

    public void AddSubtitleDialog()
    {
        if (!_vm.HasMedia) return;
        var subs = string.Join(";", PlayerViewModel.SubtitleExtensions.Select(e => "*" + e));
        var dir = _vm.Current?.Kind == MediaKind.File ? Path.GetDirectoryName(_vm.Current.Source) : null;
        var dlg = new OpenFileDialog { Title = L.T("افزودن زیرنویس", "Add subtitles"), Filter = L.T($"زیرنویس|{subs}|همهٔ فایل‌ها|*.*", $"Subtitles|{subs}|All files|*.*"), InitialDirectory = dir ?? "" };
        if (dlg.ShowDialog(_window) == true) _vm.AddSubtitleFile(dlg.FileName);
    }

    /// <summary>Dub sound in a separate file (or the sound of another copy of the film) over the playing video.</summary>
    public void OpenDubSearch() => _window.OpenDubSearch();

    public void AddDubDialog()
    {
        if (!_vm.CanTakeDub) { ShowOsd(Controls.Glyphs.Speaker, L.T("اول ویدیو را پخش کنید، بعد فایل دوبله را اضافه کنید", "Play the video first, then add the dub file")); return; }
        const string sounds = "*.mka;*.mp3;*.m4a;*.aac;*.ac3;*.eac3;*.dts;*.opus;*.ogg;*.oga;*.flac;*.wav;*.wma;*.mp2;*.amr";
        const string videos = "*.mkv;*.mp4;*.m4v;*.avi;*.mov;*.webm;*.ts;*.wmv;*.flv";
        var dir = _vm.Current?.Kind == MediaKind.File ? Path.GetDirectoryName(_vm.Current.Source) : null;
        var dlg = new OpenFileDialog
        {
            Title = L.T("افزودن فایل دوبله", "Add dub file"),
            Filter = L.T($"فایل صوتی دوبله|{sounds}|صدای یک فایل ویدیویی دیگر (مثلاً نسخهٔ دوبلهٔ کم‌حجم)|{videos}|همهٔ فایل‌ها|*.*", $"Dub audio file|{sounds}|Audio of another video file (e.g. a small dubbed copy)|{videos}|All files|*.*"),
            InitialDirectory = dir ?? "",
            Multiselect = true,
        };
        if (dlg.ShowDialog(_window) == true) _vm.AddDubFiles(dlg.FileNames);
    }

    // ------------------------------------------------------------------ context menu

    private void OnSurfaceRightClick(object sender, MouseButtonEventArgs e)
    {
        if (IsOnChrome(e.OriginalSource as DependencyObject) && !(e.OriginalSource is DependencyObject d && IsInside(d, TopBar) && !(d is ButtonBase))) return;
        var menu = new ContextMenu { FlowDirection = L.Flow, Placement = PlacementMode.MousePoint };
        MenuItem Item(string header, string? glyph, Action act, string? gesture = null, bool? check = null, bool enabled = true)
        {
            var mi = new MenuItem { Header = header, InputGestureText = gesture ?? "", IsEnabled = enabled };
            if (glyph != null) mi.Icon = new TextBlock { Text = glyph };
            if (check != null) { mi.IsCheckable = true; mi.IsChecked = check.Value; }
            mi.Click += (_, _) => act();
            return mi;
        }

        bool media = _vm.HasMedia;
        menu.Items.Add(Item(_vm.ShowsPlay ? L.T("پخش", "Play") : L.T("مکث", "Pause"), _vm.ShowsPlay ? Glyphs.Play : Glyphs.Pause, () => _vm.PlayPause(), "Space"));
        menu.Items.Add(Item(L.T("توقف", "Stop"), "", () => _vm.Stop(), null, null, media));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("باز کردن فایل…", "Open file…"), "", () => OpenFileDialog(), "Ctrl+O"));
        menu.Items.Add(Item(L.T("باز کردن پوشه…", "Open folder…"), "", OpenFolderDialog, "Ctrl+Shift+O"));
        menu.Items.Add(Item(L.T("پخش لینک آنلاین…", "Play an online link…"), "", () => _window.OpenUrlDialog(), "Ctrl+U"));
        if (media)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(L.T("زیرنویس فارسی هوشمند", "Smart subtitles"), null, () => _vm.TogglePersian(), "C", _vm.PersianOn));

            var subs = new MenuItem { Header = L.T("زیرنویس", "Subtitles"), Icon = new TextBlock { Text = "" } };
            subs.Items.Add(Item(L.T("خاموش", "Off"), null, () => _vm.SetSubtitleTrack(null), null, !_vm.SubtitleTracks.Any(t => t.IsSelected)));
            foreach (var t in _vm.SubtitleTracks) { var tr = t; subs.Items.Add(Item(t.Display, null, () => _vm.SetSubtitleTrack(tr), null, t.IsSelected)); }
            subs.Items.Add(new Separator());
            if (_vm.CanHear)
            {
                subs.Items.Add(Item(L.T("ساختن از روی صدا", "Make from the sound"), Controls.Glyphs.Code(0xE720), _vm.StartFromSound, "Shift+C"));
                subs.Items.Add(Item(L.T("زبان گفتار…", "Spoken language…"), Controls.Glyphs.Code(0xF2B7), _vm.ChooseSpokenLanguage));
            }
            subs.Items.Add(Item(L.T("افزودن فایل زیرنویس…", "Add subtitle file…"), "", AddSubtitleDialog));
            if (_vm.Current?.Kind != MediaKind.YouTube) subs.Items.Add(Item(L.T("جستجوی زیرنویس فارسی در اینترنت…", "Search subtitles online…"), Controls.Glyphs.Code(0xE721), _window.OpenSubtitleSearch, "Ctrl+Shift+F"));
            if (_vm.SubtitleTracks.Any(t => t.IsSelected && t.IsExternal)) subs.Items.Add(Item(L.T("هم‌زمان‌سازی زیرنویس با صدا", "Sync subtitles to the audio"), Controls.Glyphs.Code(0xE916), () => _ = _vm.SyncSelectedSubtitleAsync()));
            menu.Items.Add(subs);
            menu.Items.Add(SubtitleToolsMenu());

            if (_vm.AudioTracks.Count > 0 || _vm.CanTakeDub)
            {
                var audio = new MenuItem { Header = L.T("ترک صدا", "Audio track"), Icon = new TextBlock { Text = "" } };
                foreach (var t in _vm.AudioTracks) { var tr = t; audio.Items.Add(Item(t.Display, null, () => _vm.SetAudioTrack(tr), null, t.IsSelected)); }
                if (_vm.CanTakeDub)
                {
                    if (audio.Items.Count > 0) audio.Items.Add(new Separator());
                    audio.Items.Add(Item(L.T("هم‌زمان‌سازی دوبله از نسخهٔ دیگر…", "Sync a dub from another copy…"), Controls.Glyphs.Code(0xE721), _window.OpenDubSearch, "Ctrl+Shift+D"));
                    audio.Items.Add(Item(L.T("افزودن فایل دوبله…", "Add dub file…"), Controls.Glyphs.Code(0xE710), AddDubDialog, "Ctrl+Shift+A"));
                    if (_vm.HasDubs) audio.Items.Add(Item(L.T("برداشتن دوبله", "Remove dub"), Controls.Glyphs.Code(0xE711), _vm.RemoveDubs));
                }
                menu.Items.Add(audio);
            }

            var speed = new MenuItem { Header = L.T("سرعت پخش", "Playback speed"), Icon = new TextBlock { Text = "" } };
            foreach (var sp in new[] { 0.5, 0.75, 1.0, 1.25, 1.5, 2.0 })
            {
                var v = sp;
                speed.Items.Add(Item(sp == 1 ? L.T("عادی", "Normal") : Fa.AlwaysDigits(sp.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) + "×", null, () => _vm.SetSpeed(v), null, Math.Abs(_vm.Speed - sp) < 0.001));
            }
            menu.Items.Add(speed);

            var aspect = new MenuItem { Header = L.T("نسبت تصویر", "Aspect ratio"), Icon = new TextBlock { Text = "" } };
            foreach (var (val, label) in new[] { ("auto", L.T("خودکار", "Auto")), ("16:9", L.T("۱۶:۹", "16:9")), ("4:3", L.T("۴:۳", "4:3")), ("21:9", L.T("۲۱:۹", "21:9")), ("fill", L.T("پر کردن صفحه", "Fill the screen")), ("stretch", L.T("کشیده", "Stretch")) })
            {
                var v = val;
                aspect.Items.Add(Item(label, null, () => _vm.SetAspectRatio(v), null, _vm.Aspect == val));
            }
            menu.Items.Add(aspect);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(L.T("عکس از تصویر", "Screenshot"), "", () => _vm.Screenshot(), "S", null, !_vm.IsAudioOnly));
            menu.Items.Add(Item(L.T("تکرار A-B", "A-B repeat"), "", () => _vm.ToggleAbLoop(), "B"));
            menu.Items.Add(new Separator());
            AddMediaTools(menu);
            menu.Items.Add(new Separator());
            menu.Items.Add(Item(L.T("اطلاعات رسانه", "Media info"), "", () => OpenDrawer("info"), "I"));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(L.T("همیشه رو", "Always on top"), "", () => _window.ToggleTopmost(), "Ctrl+T", _window.Topmost));
        menu.Items.Add(Item(_window.IsFullscreen ? L.T("خروج از تمام‌صفحه", "Exit full screen") : L.T("تمام‌صفحه", "Full screen"), "", () => _window.ToggleFullscreen(), "F"));
        OpenMenu(menu);
        e.Handled = true;
    }

    private static bool IsInside(DependencyObject d, DependencyObject container)
    {
        while (d != null)
        {
            if (d == container) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    // ------------------------------------------------------------------ keyboard

    /// <summary>Player shortcuts; returns true when handled.</summary>
    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (_drawerOpen && DrawerContent.HandleHelpKey(key, mods)) return true;
        if (_drawerOpen && mods == ModifierKeys.Alt && DrawerContent.HandleModeKey(key)) return true;
        var s = SettingsService.Current;
        bool ctrl = mods.HasFlag(ModifierKeys.Control);
        bool shift = mods.HasFlag(ModifierKeys.Shift);
        if (_vm.IsChannelMode && mods == ModifierKeys.None && HandleTvKey(key)) return true;
        switch (key)
        {
            case Key.Space:
            case Key.K:
            case Key.MediaPlayPause:
                UserTogglePause(); break;
            case Key.Left:
                _vm.SeekRelative(ctrl ? -s.LongSeekStepSeconds : shift ? -1 : -s.SeekStepSeconds); break;
            case Key.Right:
                _vm.SeekRelative(ctrl ? s.LongSeekStepSeconds : shift ? 1 : s.SeekStepSeconds); break;
            case Key.J: _vm.SeekRelative(-10); break;
            case Key.L when ctrl: OpenDrawer("playlist"); break;
            case Key.L: _vm.SeekRelative(10); break;
            case Key.Up: _vm.ChangeVolume(5); break;
            case Key.Down: _vm.ChangeVolume(-5); break;
            case Key.M: _vm.ToggleMute(); break;
            case Key.F when ctrl && shift: _window.OpenSubtitleSearch(); break;
            case Key.F when ctrl: OpenDialogueSearch(); break;
            case Key.E when ctrl: OpenCorrection(); break;
            case Key.B when ctrl && shift: OpenBookmarks(); break;
            case Key.B when ctrl: _vm.ToggleBookmarkAtCurrent(); break;
            case Key.S when ctrl && shift: OpenClipExport(); break;
            case Key.R when ctrl: _vm.ToggleLiveRecording(); break;
            case Key.Y when mods == ModifierKeys.None && _vm.CanHaveLyrics: _vm.ToggleMusicLyrics(); break;
            case Key.PageDown when ctrl: _vm.JumpToBookmark(1); break;
            case Key.PageUp when ctrl: _vm.JumpToBookmark(-1); break;
            case Key.W when mods == ModifierKeys.None: _vm.LearningMode = !_vm.LearningMode; break;
            case Key.F:
            case Key.F11:
                _window.ToggleFullscreen(); break;
            case Key.Enter when mods == ModifierKeys.None && _vm.SkipLabel != null:
                _vm.SkipIntro(); break;
            case Key.Enter when mods == ModifierKeys.Alt:
                _window.ToggleFullscreen(); break;
            case Key.Escape:
                if (_vm.CompareOpen) _vm.CloseCompare();
                else if (_vm.UpNextVisible) _vm.CancelUpNext();
                else if (_drawerOpen) CloseDrawer();
                else if (_window.IsFullscreen) _window.ToggleFullscreen();
                else return false;
                break;
            case Key.N:
            case Key.PageDown:
            case Key.MediaNextTrack:
                _vm.Next(); break;
            case Key.P:
            case Key.PageUp:
            case Key.MediaPreviousTrack:
                _vm.Previous(); break;
            case Key.OemCloseBrackets: _vm.ChangeSpeed(2); break;
            case Key.OemOpenBrackets: _vm.ChangeSpeed(0.5); break;
            case Key.Back: _vm.SetSpeed(1); break;
            case Key.OemPeriod: _vm.FrameStep(false); break;
            case Key.OemComma: _vm.FrameStep(true); break;
            case Key.S: _vm.Screenshot(); break;
            case Key.C when mods == ModifierKeys.Shift: _vm.StartFromSound(); break;
            case Key.C: _vm.TogglePersian(); break;
            case Key.V: CycleSubtitle(); break;
            case Key.A when ctrl && shift: AddDubDialog(); break;
            case Key.A: CycleAudio(); break;
            case Key.Z when shift: _vm.AdjustAudioDelay(ctrl ? -1 : -0.1); break;
            case Key.X when shift: _vm.AdjustAudioDelay(ctrl ? 1 : 0.1); break;
            case Key.Z: _vm.AdjustSubDelay(-0.1); break;
            case Key.X: _vm.AdjustSubDelay(0.1); break;
            case Key.B: _vm.ToggleAbLoop(); break;
            case Key.E when mods == ModifierKeys.None: _vm.CycleDialogueBoost(); break;
            case Key.Q when mods == ModifierKeys.None: _vm.CycleLoudnessMode(); break;
            case Key.T when mods == ModifierKeys.None: _vm.CycleSleepTimer(); break;
            case Key.I: OpenDrawer("info"); break;
            case Key.D when ctrl && shift: _window.OpenDubSearch(); break;
            case Key.D when ctrl: _vm.ToggleAiDub(); break;
            case Key.D: ShowDownloadMenu(); break;
            case Key.G when mods == ModifierKeys.None: _window.OpenAssistant(); break;
            case Key.Home: _vm.Seek(0); break;
            case Key.F1:
            case Key.OemQuestion:
                OpenDrawer("info"); break;
            case Key.Delete when ctrl: _vm.Stop(); break;
            default:
                if (ctrl && key >= Key.D0 && key <= Key.D4) { _vm.SetAnime4KMode(new[] { "off", "A", "B", "C", "auto" }[key - Key.D0]); break; }
                if (key >= Key.D0 && key <= Key.D9 && !ctrl && _vm.Duration > 0) { _vm.Seek(_vm.Duration * (key - Key.D0) / 10.0); break; }
                if (key >= Key.NumPad0 && key <= Key.NumPad9 && _vm.Duration > 0) { _vm.Seek(_vm.Duration * (key - Key.NumPad0) / 10.0); break; }
                return false;
        }
        ShowControls();
        return true;
    }

    /// <summary>
    /// Keys of a TV set while a channel plays: ↑↓ channel up/down (or move in the open channel list),
    /// digits = channel number, Backspace = previous channel, Enter = channel list, I = banner,
    /// +/− volume, Esc = back to the channel guide.
    /// </summary>
    private bool HandleTvKey(Key key)
    {
        bool list = _drawerOpen && DrawerContent.PlaylistShown;
        switch (key)
        {
            case Key.Up when list: DrawerContent.MovePlaylistSelection(-1); RestartHideTimer(); return true;
            case Key.Down when list: DrawerContent.MovePlaylistSelection(1); RestartHideTimer(); return true;
            case Key.Enter when list: DrawerContent.PlaySelectedItem(); return true;
            case Key.Up: _vm.ChannelStep(1); return true;
            case Key.Down: _vm.ChannelStep(-1); return true;
            case Key.Back: _vm.LastChannel(); return true;
            case Key.End: _vm.GoLive(); return true;
            case Key.Enter: OpenDrawer("playlist"); DrawerContent.SelectCurrentItem(); return true;
            case Key.I: _vm.ShowBanner(); return true;
            case Key.OemPlus or Key.Add: _vm.ChangeVolume(5); ShowControls(); return true;
            case Key.OemMinus or Key.Subtract: _vm.ChangeVolume(-5); ShowControls(); return true;
            case >= Key.D0 and <= Key.D9: _vm.TypeChannelDigit(key - Key.D0); return true;
            case >= Key.NumPad0 and <= Key.NumPad9: _vm.TypeChannelDigit(key - Key.NumPad0); return true;
            case Key.Escape when !_drawerOpen && !_window.IsFullscreen && !_vm.UpNextVisible: _window.ShowPage("tv"); return true;
        }
        return false;
    }

    /// <summary>The live chip of a paused or rewound channel goes back to live.</summary>
    private void OnLiveChip(object sender, MouseButtonEventArgs e)
    {
        if (!_vm.IsTimeShifted) return;
        _vm.GoLive();
        e.Handled = true;
    }

    private void AnimateBanner(bool show)
    {
        if (show) ChannelBanner.Visibility = Visibility.Visible;
        var a = new DoubleAnimation(show ? 1 : 0, TimeSpan.FromMilliseconds(show ? 180 : 320));
        if (!show) a.Completed += (_, _) => { if (!_vm.BannerVisible) ChannelBanner.Visibility = Visibility.Collapsed; };
        ChannelBanner.BeginAnimation(OpacityProperty, a);
        if (show && BannerBar.Parent is FrameworkElement track) BannerBar.Width = Math.Max(0, track.ActualWidth * _vm.BannerProgress);
    }

    private void CycleSubtitle()
    {
        var list = _vm.SubtitleTracks.ToList();
        if (list.Count == 0) { ShowOsd("", L.T("زیرنویسی وجود ندارد", "No subtitles")); return; }
        int i = list.FindIndex(t => t.IsSelected);
        var next = i + 1 < list.Count ? list[i + 1] : null;
        _vm.SetSubtitleTrack(next);
    }

    private void CycleAudio()
    {
        var list = _vm.AudioTracks.ToList();
        if (list.Count < 2) { ShowOsd("", L.T("فقط یک ترک صدا وجود دارد", "There is only one audio track")); return; }
        int i = list.FindIndex(t => t.IsSelected);
        _vm.SetAudioTrack(list[(i + 1) % list.Count]);
    }
}
