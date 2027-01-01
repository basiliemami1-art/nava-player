using NavaPlayer.Controls;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using NavaPlayer.Library;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class PlayerDrawer : UserControl
{
    private PlayerViewModel? _vm;
    private PlayerPage? _page;
    // true until Initialize() ran: sliders raise ValueChanged while XAML is still loading
    private bool _loadingSettings = true;

    public PlayerDrawer()
    {
        InitializeComponent();
    }

    public void Initialize(PlayerViewModel vm, PlayerPage page)
    {
        _vm = vm;
        _page = page;
        DataContext = vm;
        _loadingSettings = true;
        vm.TracksChanged += RebuildTracks;
        vm.PropertyChanged += OnVmChanged;
        vm.Playlist.CollectionChanged += (_, _) => UpdatePlaylistEmpty();
        vm.MediaStarted += RebuildInfo;
        vm.MediaInfoChanged += RebuildAbout;
        BuildStaticPanels();
        PictureControls.SelectedIndex = Math.Clamp(SettingsService.Current.PictureControlsLevel, 0, 2);
        InitializeQueueDrag();
        LoadAppearance();
        UpdatePlaylistEmpty();
        UpdateEngineHint();
        SettingsService.Changed += () => { LoadAppearance(); UpdateEngineHint(); _vm?.RefreshCanHear(); };
    }

    // This overlay never activates. Tab follows only visible help buttons in the current pane.
    internal bool HandleHelpKey(Key key, ModifierKeys mods)
    {
        if (key == Key.Escape && HelpButton.Active is { } open)
        {
            open.Dismiss();
            return true;
        }
        if (key != Key.Tab || mods is not (ModifierKeys.None or ModifierKeys.Shift)) return false;
        var buttons = FindHelp(this).ToList();
        if (buttons.Count == 0) return false;
        int current = HelpButton.Active is { } active ? buttons.IndexOf(active) : -1;
        int next = mods == ModifierKeys.Shift ? (current <= 0 ? buttons.Count - 1 : current - 1) : (current + 1) % buttons.Count;
        var target = buttons[next];
        target.BringIntoView(new Rect(0, -30, target.ActualWidth, 100));
        UpdateLayout();
        target.ShowHelp();
        return true;

        static IEnumerable<HelpButton> FindHelp(DependencyObject root)
        {
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<FrameworkElement>())
            {
                if (!child.IsVisible) continue;
                if (child is HelpButton button) yield return button;
                else if (child is Panel or Border or ScrollViewer or UserControl)
                    foreach (var nested in FindHelp(child)) yield return nested;
            }
        }
    }

    public void ShowTab(string tab)
    {
        var rb = tab switch
        {
            "subs" => TabSubs,
            "audio" => TabAudio,
            "video" => TabVideo,
            "info" => TabInfo,
            _ => TabPlaylist,
        };
        if (rb.IsChecked == true) OnTab(rb, new RoutedEventArgs());
        else rb.IsChecked = true;
    }

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (PanePlaylist == null) return;
        PanePlaylist.Visibility = TabPlaylist.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PaneSubs.Visibility = TabSubs.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PaneAudio.Visibility = TabAudio.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PaneVideo.Visibility = TabVideo.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PaneInfo.Visibility = TabInfo.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (TabInfo.IsChecked == true) RebuildInfo();
        if (TabAudio.IsChecked == true || TabSubs.IsChecked == true) RebuildTracks();
        if (TabVideo.IsChecked == true)
        {
            HwSwitch.IsChecked = SettingsService.Current.HwDec != "no";
            VsrHint.Text = _vm == null ? "" : _vm.VsrVendor switch
            {
                "nvidia" => L.T("در برنامهٔ NVIDIA گزینهٔ Super Resolution را روشن کنید.", "Enable Super Resolution in the NVIDIA app."),
                "intel" => "Intel Video Super Resolution",
                _ => L.T("نیازمند NVIDIA RTX یا Intel Arc/Iris Xe؛ در کارت‌های دیگر، تصویر با روش خود نوا بزرگ می‌شود.", "Requires NVIDIA RTX or Intel Arc/Iris Xe. On other cards Nava enlarges the picture its own way."),
            };
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => _page?.CloseDrawer();
    private void OnEditSubtitle(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) new SubtitleEditorWindow(window).Show();
    }

    private void OnSubtitleQuality(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) _ = window.Player.CheckSubtitleQualityAsync();
    }

    private void OnDialogueSearch(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) window.Player.OpenDialogueSearch();
    }

    private void OnExportBilingual(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is not MainWindow window) return;
        if (!window.Vm.PersianOn) { window.Vm.ShowMessage("", L.T("اول زیرنویس هوشمند را روشن کنید (C)؛ خروجی از همان ترجمه ساخته می‌شود", "Turn on smart subtitles first (C); the export is made from that translation")); return; }
        window.Player.ExportBilingual();
    }

    private void OnVocabulary(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) new VocabularyWindow(window).Show();
    }

    private void OnSdhSwitch(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) window.Vm.SetCleanSdh(SdhSwitch.IsChecked == true);
    }

    private void OnLearningSwitch(object sender, RoutedEventArgs e)
    {
        if (Application.Current.MainWindow is MainWindow window) window.Vm.LearningMode = LearningSwitch.IsChecked == true;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(PlayerViewModel.PersianProgress):
                TranslateProgress.Width = Math.Max(0, (TranslateProgress.Parent as FrameworkElement)?.ActualWidth ?? 300) * (_vm?.PersianProgress ?? 0);
                break;
            case nameof(PlayerViewModel.SubDelay):
                SubDelayRun.Text = Fa.Num((_vm?.SubDelay ?? 0) * 1000) + " ms";
                break;
            case nameof(PlayerViewModel.AudioDelay):
                var ad = _vm?.AudioDelay ?? 0;
                AudioDelayRun.Text = Math.Abs(ad) < 0.0005 ? L.T("صفر", "zero")
                    : Math.Abs(ad) >= 1 ? Fa.Num(ad, "+0.0#;−0.0#").Replace('.', L.En ? '.' : '٫') + L.T(" ثانیه", " s")
                    : Fa.Num(ad * 1000, "+0;−0") + L.T(" میلی‌ثانیه", " ms");
                break;
            case nameof(PlayerViewModel.TechInfo):
            case nameof(PlayerViewModel.VideoBadge):
                if (TabInfo.IsChecked == true) RebuildInfo();
                break;
            case nameof(PlayerViewModel.IsRecognizing):
                RebuildAbout();
                break;
            case nameof(PlayerViewModel.Speed):
            case nameof(PlayerViewModel.Aspect):
            case nameof(PlayerViewModel.DialogueBoost):
            case nameof(PlayerViewModel.LoudnessMode):
            case nameof(PlayerViewModel.AudioPassthrough):
            case nameof(PlayerViewModel.PictureQuality):
            case nameof(PlayerViewModel.PictureDetail):
            case nameof(PlayerViewModel.HdrBoost):
            case nameof(PlayerViewModel.Anime4KMode):
            case nameof(PlayerViewModel.NoiseMode):
            case nameof(PlayerViewModel.DeblockMode):
            case nameof(PlayerViewModel.ColorMatrix):
            case nameof(PlayerViewModel.ColorRange):
            case nameof(PlayerViewModel.FilmRestoreChoice):
                SyncPills();
                break;
        }
    }

    // ------------------------------------------------------------------ playlist

    private void UpdatePlaylistEmpty() =>
        PlaylistEmpty.Visibility = (_vm?.Playlist.Count ?? 0) == 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>One click plays an item (the item already playing is left alone; the × button handles its own click).</summary>
    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        if (_queueWasDragged) { e.Handled = true; return; }
        if (ItemOf(sender) is not { } item || _vm == null) return;
        PlaylistList.SelectedItem = item;
        if (item != _vm.Current || !_vm.HasMedia) _vm.PlayItem(item);
        e.Handled = true;
    }

    /// <summary>Test hook: a click on row <paramref name="index"/>, routed like a real one.</summary>
    internal void TestClickItem(int index)
    {
        if (PlaylistList.ItemContainerGenerator.ContainerFromIndex(index) is not ListBoxItem row) return;
        var grid = FindChild<Grid>(row);
        grid?.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left) { RoutedEvent = UIElement.MouseLeftButtonUpEvent });
    }

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(parent, i);
            if (c is T t && (c as FrameworkElement)?.DataContext is PlaylistItem) return t;
            if (FindChild<T>(c) is { } deeper) return deeper;
        }
        return null;
    }

    private void OnPlaylistKey(object sender, KeyEventArgs e)
    {
        if (PlaylistList.SelectedItem is not PlaylistItem item || _vm == null) return;
        if (e.Key == Key.Enter) { _vm.PlayItem(item); e.Handled = true; }
        else if (e.Key == Key.Delete) { _vm.RemoveFromPlaylist(item); e.Handled = true; }
    }

    private static PlaylistItem? ItemOf(object sender) => (sender as FrameworkElement)?.DataContext as PlaylistItem;

    // ---- the channel list on a TV (the overlay never takes keyboard focus: the page forwards the keys)
    public bool PlaylistShown => PanePlaylist.Visibility == Visibility.Visible;

    public void SelectCurrentItem()
    {
        if (_vm?.Current is { } c) { PlaylistList.SelectedItem = c; PlaylistList.ScrollIntoView(c); }
    }

    public void MovePlaylistSelection(int delta)
    {
        int n = PlaylistList.Items.Count;
        if (n == 0) return;
        int i = PlaylistList.SelectedIndex < 0 ? Math.Max(0, PlaylistList.Items.IndexOf(_vm?.Current)) : PlaylistList.SelectedIndex;
        PlaylistList.SelectedIndex = Math.Clamp(i + delta, 0, n - 1);
        PlaylistList.ScrollIntoView(PlaylistList.SelectedItem);
    }

    public void PlaySelectedItem()
    {
        if (PlaylistList.SelectedItem is PlaylistItem item && item != _vm?.Current) _vm?.PlayItem(item);
    }

    private void OnItemPlay(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) _vm?.PlayItem(i); }
    private void OnItemRemove(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) _vm?.RemoveFromPlaylist(i); }
    private void OnItemRemoveButton(object sender, RoutedEventArgs e) { if (ItemOf(sender) is { } i) _vm?.RemoveFromPlaylist(i); }

    private void OnItemUp(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } i && _vm != null) _vm.MovePlaylistItem(i, _vm.Playlist.IndexOf(i) - 1);
    }

    private void OnItemDown(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } i && _vm != null) _vm.MovePlaylistItem(i, _vm.Playlist.IndexOf(i) + 1);
    }

    private void OnItemCopy(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { } i) try { Clipboard.SetText(i.Source); } catch { }
    }

    private async void OnItemReveal(object sender, RoutedEventArgs e)
    {
        if (ItemOf(sender) is { Kind: MediaKind.File } i)
        {
            if (Window.GetWindow(this) is MainWindow w ? await w.FindFileAsync(i.Source) : File.Exists(i.Source))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{i.Source}\"") { UseShellExecute = true });
        }
        else if (ItemOf(sender) is { } u && u.Kind != MediaKind.File)
            WebLinks.Open(u.Source);
    }

    private void OnAddFiles(object sender, RoutedEventArgs e) => _page?.OpenFileDialog(append: true);
    private void OnAddUrl(object sender, RoutedEventArgs e) => (Application.Current.MainWindow as MainWindow)?.OpenUrlDialog();

    private void OnSavePlaylist(object sender, RoutedEventArgs e)
    {
        if (_vm == null || _vm.Playlist.Count == 0) return;
        var dlg = new SaveFileDialog { Filter = L.T("فهرست پخش M3U|*.m3u8", "M3U playlist|*.m3u8"), FileName = "Nava playlist.m3u8" };
        if (dlg.ShowDialog() == true) _vm.SavePlaylistM3u(dlg.FileName);
    }

    private void OnClearPlaylist(object sender, RoutedEventArgs e) => _vm?.ClearPlaylist();

    // ------------------------------------------------------------------ tracks

    private void RebuildTracks()
    {
        if (_vm == null) return;
        SubTrackList.Children.Clear();
        var off = MakeTrackOption(L.T("خاموش", "Off"), "subs", !_vm.SubtitleTracks.Any(t => t.IsSelected));
        off.Checked += (_, _) => { if (!_loading) _vm.SetSubtitleTrack(null); };
        SubTrackList.Children.Add(off);
        foreach (var t in _vm.SubtitleTracks)
        {
            var rb = MakeTrackOption(t.Display, "subs", t.IsSelected);
            var track = t;
            rb.Checked += (_, _) => { if (!_loading) _vm.SetSubtitleTrack(track); };
            SubTrackList.Children.Add(rb);
        }
        if (_vm.SubtitleTracks.Count == 0)
            SubTrackList.Children.Add(new TextBlock { Text = L.T("این رسانه ترک زیرنویس ندارد.", "This media has no subtitle tracks."), Style = (Style)FindResource("PanelHint") });

        AudioTrackList.Children.Clear();
        foreach (var t in _vm.AudioTracks)
        {
            var rb = MakeTrackOption(t.Display, "audio", t.IsSelected);
            var track = t;
            rb.Checked += (_, _) => { if (!_loading) _vm.SetAudioTrack(track); };
            AudioTrackList.Children.Add(rb);
        }
        if (_vm.AudioTracks.Count == 0)
            AudioTrackList.Children.Add(new TextBlock { Text = L.T("ترک صوتی وجود ندارد.", "No audio tracks."), Style = (Style)FindResource("PanelHint") });
        _loading = false;
    }

    private bool _loading;

    private RadioButton MakeTrackOption(string text, string group, bool isChecked)
    {
        _loading = true;
        var rb = new RadioButton
        {
            Style = (Style)FindResource("PillOption"),
            GroupName = group + GetHashCode(),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 5),
            Content = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis },
            IsChecked = isChecked,
        };
        return rb;
    }

    /// <summary>Text colours for the Persian subtitle: white, the classic subtitle yellow, a soft cream, a cool turquoise.</summary>
    private static readonly (string Hex, string Label)[] PersianColors =
    {
        ("#FFFFFFFF", L.T("سفید", "White")), ("#FFFFE45C", L.T("زرد", "Yellow")), ("#FFFFF1D6", L.T("کرم", "Cream")), ("#FFA5F3FC", L.T("فیروزه‌ای", "Turquoise")),
    };

    // ------------------------------------------------------------------ AI dubbing

    private void OnAiDubSwitch(object sender, RoutedEventArgs e) => _vm?.ToggleAiDub();

    private void OnDubVoice(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string voice } && _vm != null && _vm.AiDubVoice != voice) _vm.SetAiDubVoice(voice);
    }

    private void OnDubDuck(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings || _vm == null) return;
        _vm.AiDubDuck = Math.Round(e.NewValue) / 100;
        DubDuckLabel.Text = Fa.Num(Math.Round(e.NewValue)) + L.T("٪", "%");
    }

    private void OnDubGain(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings || _vm == null) return;
        _vm.AiDubGain = Math.Round(e.NewValue) / 100;
        DubGainLabel.Text = Fa.Num(Math.Round(e.NewValue)) + L.T("٪", "%");
    }

    private void OnDubShowText(object sender, RoutedEventArgs e)
    {
        if (_vm != null && sender is CheckBox cb) _vm.AiDubShowText = cb.IsChecked == true;
    }

    // ------------------------------------------------------------------ Persian

    private void OnPersianSwitch(object sender, RoutedEventArgs e) => _vm?.TogglePersian();
    private void OnFromSound(object sender, RoutedEventArgs e) => _vm?.StartFromSound();
    private void OnSpokenLanguage(object sender, RoutedEventArgs e) => _vm?.ChooseSpokenLanguage();

    private void OnEngine(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string engine } && _vm != null && _vm.PersianEngine != engine)
        {
            _vm.SetPersianEngine(engine);
            UpdateEngineHint();
        }
    }

    private void UpdateEngineHint()
    {
        if (_vm == null) return;
        EngineHint.Text = _vm.PersianEngine switch
        {
            "gemini" => L.T("ترجمه با توجه به بافت گفت‌وگو", "Context-aware translation"),
            "google" => L.T("ترجمهٔ فوری بدون کلید", "Instant translation without a key"),
            _ => L.T("ترجمهٔ فوری گوگل با بازبینی Gemini", "Instant Google translation refined by Gemini"),
        };
        KeyWarning.Visibility = _vm.PersianEngine != "google" && string.IsNullOrWhiteSpace(SettingsService.Current.GeminiApiKey)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>FFmpeg lists container families ("mov,mp4,m4a,3gp,3g2,mj2"); show the one in use.</summary>
    private static string? FriendlyContainer(string? format, string? source)
    {
        if (string.IsNullOrEmpty(format)) return null;
        if (!format.Contains(',')) return format.ToUpperInvariant();
        var ext = Path.GetExtension(source ?? "").TrimStart('.').ToLowerInvariant();
        var names = format.Split(',');
        if (ext.Length > 0 && names.Contains(ext)) return ext.ToUpperInvariant();
        return names[0] switch { "mov" => "MP4 / MOV", "matroska" => "MKV / WebM", _ => names[0].ToUpperInvariant() };
    }

    private void OnSavePersian(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        var srt = _vm.BuildPersianSrt();
        var window = Application.Current.MainWindow as MainWindow;
        if (srt == null)
        {
            window?.ShowToast("", L.T("هنوز خطی ترجمه نشده است", "No line has been translated yet"));
            return;
        }
        var (dir, name) = _vm.SuggestPersianSrtPath();
        var dlg = new SaveFileDialog
        {
            Title = L.T("ذخیرهٔ زیرنویس ترجمه‌شده", "Save translated subtitles"),
            FileName = name,
            Filter = L.T("زیرنویس SRT|*.srt", "SRT subtitles|*.srt"),
            InitialDirectory = dir ?? Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
        };
        if (dlg.ShowDialog(window) != true) return;
        try
        {
            // UTF-8 with BOM: older TVs and players then detect Persian text correctly.
            File.WriteAllText(dlg.FileName, srt.Value.Srt, new System.Text.UTF8Encoding(true));
            var (_, done, total) = srt.Value;
            window?.ShowToast("", done < total
                ? L.T($"{Fa.Digits(done.ToString())} از {Fa.Digits(total.ToString())} خط ذخیره شد (ترجمه هنوز کامل نشده)", $"{Fa.Digits(done.ToString())} of {Fa.Digits(total.ToString())} lines saved (the translation isn't finished yet)")
                : L.T("زیرنویس ترجمه‌شده ذخیره شد", "Translated subtitles saved"));
        }
        catch (Exception ex) { window?.ShowToast("", L.T("ذخیره نشد: ", "Not saved: ") + ex.Message, true); }
    }

    private void OnEnterKey(object sender, RoutedEventArgs e)
    {
        _page?.CloseDrawer();
        (Application.Current.MainWindow as MainWindow)?.ShowPage("settings");
    }

    private void LoadAppearance()
    {
        _loadingSettings = true;
        var s = SettingsService.Current;
        foreach (var rb in FaColorPanel.Children.OfType<RadioButton>())
            rb.IsChecked = string.Equals(rb.Tag as string, s.PersianColor, StringComparison.OrdinalIgnoreCase);
        DubDuckSlider.Value = Math.Round(s.AiDubDuck * 100);
        DubGainSlider.Value = Math.Round(s.AiDubGain * 100);
        DubDuckLabel.Text = Fa.Num(DubDuckSlider.Value) + L.T("٪", "%");
        DubGainLabel.Text = Fa.Num(DubGainSlider.Value) + L.T("٪", "%");
        PersianSizeSlider.Value = s.PersianFontSize;
        PersianMarginSlider.Value = s.PersianBottomMargin;
        PersianDelaySlider.Value = s.PersianDelay;
        BgSwitch.IsChecked = s.PersianBackground;
        BilingualSwitch.IsChecked = s.Bilingual;
        SdhSwitch.IsChecked = s.SubtitleCleanSdh;
        LearningSwitch.IsChecked = s.LearningMode;
        Lines2.IsChecked = s.PersianLines != 1;
        Lines1.IsChecked = s.PersianLines == 1;
        FontSizeLabel.Text = Fa.Num(s.PersianFontSize);
        PersianDelayLabel.Text = Fa.Num(s.PersianDelay, "0.0") + L.T(" ثانیه", " s");
        _loadingSettings = false;
    }

    private void OnPersianSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        SettingsService.Current.PersianFontSize = Math.Round(e.NewValue);
        FontSizeLabel.Text = Fa.Num(Math.Round(e.NewValue));
        SettingsService.Save();
    }

    private void OnPersianMargin(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        SettingsService.Current.PersianBottomMargin = Math.Round(e.NewValue, 1);
        SettingsService.Save();
    }

    private void OnPersianDelay(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingSettings) return;
        SettingsService.Current.PersianDelay = Math.Round(e.NewValue, 1);
        PersianDelayLabel.Text = Fa.Num(SettingsService.Current.PersianDelay, "0.0") + L.T(" ثانیه", " s");
        SettingsService.Save();
    }

    private void OnAppearanceSwitch(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        SettingsService.Current.PersianBackground = BgSwitch.IsChecked == true;
        SettingsService.Current.Bilingual = BilingualSwitch.IsChecked == true;
        SettingsService.Save();
    }

    private void OnLines(object sender, RoutedEventArgs e)
    {
        if (_loadingSettings) return;
        SettingsService.Current.PersianLines = Lines1.IsChecked == true ? 1 : 2;
        SettingsService.Save();
    }

    private void OnAddSubtitle(object sender, RoutedEventArgs e) => _page?.AddSubtitleDialog();
    private void OnSearchSubtitles(object sender, RoutedEventArgs e) => (Application.Current.MainWindow as MainWindow)?.OpenSubtitleSearch();
    private void OnSyncSubtitle(object sender, RoutedEventArgs e) => _ = _vm?.SyncSelectedSubtitleAsync();
    private void OnSubDelayMinus(object sender, RoutedEventArgs e) => _vm?.AdjustSubDelay(-0.1);
    private void OnSubDelayPlus(object sender, RoutedEventArgs e) => _vm?.AdjustSubDelay(0.1);
    private void OnSubDelayReset(object sender, RoutedEventArgs e) => _vm?.SetSubDelay(0);

    // ------------------------------------------------------------------ audio

    private void OnAudioDelayMinus(object sender, RoutedEventArgs e) => _vm?.AdjustAudioDelay(-0.1);
    private void OnAudioDelayPlus(object sender, RoutedEventArgs e) => _vm?.AdjustAudioDelay(0.1);
    private void OnAudioDelayReset(object sender, RoutedEventArgs e) => _vm?.Mpv.SetDouble("audio-delay", 0);
    private void OnAudioDelayMinus1(object sender, RoutedEventArgs e) => _vm?.AdjustAudioDelay(-1);
    private void OnAudioDelayPlus1(object sender, RoutedEventArgs e) => _vm?.AdjustAudioDelay(1);
    private void OnAddDub(object sender, RoutedEventArgs e) => _page?.AddDubDialog();
    private void OnFindDub(object sender, RoutedEventArgs e) => _page?.OpenDubSearch();

    /// <summary>Test hook: scroll the open pane.</summary>
    internal void TestScroll(double offset)
    {
        foreach (var sv in new[] { PaneAudio, PaneVideo, PaneInfo }) if (sv.Visibility == Visibility.Visible) sv.ScrollToVerticalOffset(offset);
    }
    private void OnRemoveDub(object sender, RoutedEventArgs e) => _vm?.RemoveDubs();
    private void OnEqReset(object sender, RoutedEventArgs e) => _vm?.ApplyEqPreset("flat");

    private void OnForgetDevice(object sender, RoutedEventArgs e) => _vm?.ForgetAudioDevice();

    private void OnDeviceDropDown(object? sender, EventArgs e)
    {
        if (_vm == null) return;
        _vm.RefreshAudioDevices();
        var current = SettingsService.Current.AudioDevice;
        DeviceCombo.ItemsSource = _vm.AudioDevices;
        DeviceCombo.SelectedItem = _vm.AudioDevices.FirstOrDefault(d => d.Name == current);
    }

    private void OnDeviceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeviceCombo.SelectedItem is AudioDevice d && d.Name != SettingsService.Current.AudioDevice) _vm?.SetAudioDevice(d.Name);
    }

    // ------------------------------------------------------------------ video

    private readonly List<(RadioButton Button, string Value)> _aspectPills = new();
    private readonly List<(RadioButton Button, double Value)> _speedPills = new();
    private readonly List<(RadioButton Button, string Value)> _dialoguePills = new();
    private readonly List<(RadioButton Button, string Value)> _loudnessPills = new();
    private readonly List<(RadioButton Button, bool Value)> _passthroughPills = new();
    private readonly List<(RadioButton Button, string Value)> _qualityPills = new();
    private readonly List<(RadioButton Button, string Value)> _detailPills = new();
    private readonly List<(RadioButton Button, int Value)> _boostPills = new();
    private readonly List<(RadioButton Button, string Value)> _anime4KPills = new();
    private readonly List<(RadioButton Button, string Value)> _noisePills = new();
    private readonly List<(RadioButton Button, string Value)> _deblockPills = new();
    private readonly List<(RadioButton Button, string Value)> _matrixPills = new();
    private readonly List<(RadioButton Button, string Value)> _rangePills = new();
    private readonly List<(RadioButton Button, string Value)> _restoreChoicePills = new();

    private void OnCompare(object sender, RoutedEventArgs e) => _page?.StartCompare();

    private void BuildStaticPanels()
    {
        (string, string)[] aspects = { ("auto", L.T("خودکار", "Auto")), ("16:9", L.T("۱۶:۹", "16:9")), ("4:3", L.T("۴:۳", "4:3")), ("21:9", L.T("۲۱:۹", "21:9")), ("2.35:1", L.T("۲٫۳۵:۱", "2.35:1")), ("1:1", L.T("۱:۱", "1:1")), ("fill", L.T("پر کردن", "Fill")), ("stretch", L.T("کشیده", "Stretch")) };
        foreach (var (val, label) in aspects)
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "aspect", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.Aspect != v) _vm.SetAspectRatio(v); };
            AspectPanel.Children.Add(rb);
            _aspectPills.Add((rb, val));
        }
        double[] speeds = { 0.25, 0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 3 };
        foreach (var sp in speeds)
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "speed", Content = Fa.AlwaysDigits(sp.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)) + "×" };
            var v = sp;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && Math.Abs(_vm.Speed - v) > 0.001) _vm.SetSpeed(v); };
            SpeedPanel.Children.Add(rb);
            _speedPills.Add((rb, sp));
        }
        foreach (var (val, label) in new[] { ("off", L.T("خاموش", "Off")), ("mild", L.T("ملایم", "Mild")), ("strong", L.T("قوی", "Strong")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "dialogue", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.DialogueBoost != v) _vm.SetDialogueBoost(v); };
            DialoguePanel.Children.Add(rb);
            _dialoguePills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("off", L.T("خاموش", "Off")), ("standard", L.T("یکسان‌سازی", "Leveling")), ("night", L.T("حالت شب", "Night mode")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "loudness", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.LoudnessMode != v) _vm.SetLoudnessMode(v); };
            LoudnessPanel.Children.Add(rb);
            _loudnessPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { (false, L.T("خاموش", "Off")), (true, L.T("روشن", "On")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "passthrough", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.AudioPassthrough != v) _vm.SetAudioPassthrough(v); };
            PassthroughPanel.Children.Add(rb);
            _passthroughPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("auto", L.T("خودکار", "Auto")), ("eco", L.T("سبک", "Light")), ("high", L.T("بالا", "High")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "picquality", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.PictureQuality != v) _vm.SetPictureQuality(v); };
            PictureQualityPanel.Children.Add(rb);
            _qualityPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("off", L.T("خاموش", "Off")), ("mild", L.T("ملایم", "Mild")), ("strong", L.T("قوی", "Strong")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "picdetail", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.PictureDetail != v) _vm.SetPictureDetail(v); };
            PictureDetailPanel.Children.Add(rb);
            _detailPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("auto", L.T("خودکار", "Auto")), ("on", L.T("همیشه", "Always")), ("off", L.T("هرگز", "Never")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "restorechoice", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.FilmRestoreChoice != v) _vm.SetFilmRestoreChoice(v); };
            RestoreChoicePanel.Children.Add(rb);
            _restoreChoicePills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("off", L.T("خاموش", "Off")), ("auto", L.T("خودکار", "Auto")), ("light", L.T("ملایم", "Light")), ("medium", L.T("متوسط", "Medium")), ("strong", L.T("قوی", "Strong")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "noise", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.NoiseMode != v) _vm.SetNoiseMode(v); };
            NoisePanel.Children.Add(rb);
            _noisePills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("off", L.T("خاموش", "Off")), ("auto", L.T("خودکار", "Auto")), ("strong", L.T("قوی", "Strong")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "deblock", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.DeblockMode != v) _vm.SetDeblockMode(v); };
            DeblockPanel.Children.Add(rb);
            _deblockPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("auto", L.T("خودکار", "Auto")), ("bt.601", "BT.601 (SD)\u200E"), ("bt.709", "BT.709 (HD)\u200E") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "colormatrix", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.ColorMatrix != v) _vm.SetColorMatrix(v); };
            ColorMatrixPanel.Children.Add(rb);
            _matrixPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("auto", L.T("خودکار", "Auto")), ("limited", L.T("محدود (TV)", "Limited (TV)")), ("full", L.T("کامل (PC)", "Full (PC)")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "colorrange", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.ColorRange != v) _vm.SetColorRange(v); };
            ColorRangePanel.Children.Add(rb);
            _rangePills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { (0, L.T("خاموش", "Off")), (500, L.T("ملایم، ۵۰۰ نیت", "Mild · 500 nits")), (650, L.T("متوسط، ۶۵۰ نیت", "Medium · 650 nits")), (800, L.T("قوی، ۸۰۰ نیت", "Strong · 800 nits")) })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "hdrboost", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.HdrBoost != v) _vm.SetHdrBoost(v); };
            HdrBoostPanel.Children.Add(rb);
            _boostPills.Add((rb, val));
        }
        foreach (var (val, label) in new[] { ("off", L.T("خاموش", "Off")), ("auto", L.T("خودکار", "Auto")), ("A", L.T("حالت A", "Mode A")), ("B", L.T("حالت B", "Mode B")), ("C", L.T("حالت C", "Mode C")), ("N", "ArtCNN"), ("ND", "ArtCNN+\u200E") })
        {
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "anime4k", Content = label };
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing && _vm != null && _vm.Anime4KMode != v) _vm.SetAnime4KMode(v); };
            rb.ToolTip = v switch
            {
                "A" => L.T("رفع تاری و بازسازی خطوط", "Restore blurry lines"),
                "B" => L.T("صاف کردن لبه‌های دندانه‌دار", "Smooth jagged edges"),
                "C" => L.T("بزرگ‌نمایی تصویر کوچک و تمیز", "Enlarge clean, low-resolution images"),
                "N" => L.T("حفظ جزئیات و سبک تصویر اصلی", "Preserve the original artwork"),
                "ND" => L.T("کاهش نویز فشرده‌سازی", "Reduce compression noise"),
                "auto" => L.T("انتخاب حالت متناسب با ویدیو", "Choose a mode for this video"),
                _ => L.T("بدون ارتقای انیمه", "Disable anime upscaling")
            };
            System.Windows.Automation.AutomationProperties.SetHelpText(rb, (string)rb.ToolTip);
            Anime4KPanel.Children.Add(rb);
            _anime4KPills.Add((rb, val));
        }
        foreach (var (hex, label) in PersianColors)
        {
            var swatch = new Border
            {
                Width = 12, Height = 12, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)), BorderThickness = new Thickness(1),
            };
            var content = new StackPanel { Orientation = Orientation.Horizontal, Children = { swatch, new TextBlock { Text = label } } };
            var rb = new RadioButton { Style = (Style)FindResource("PillOption"), GroupName = "facolor", Content = content, Tag = hex };
            rb.Checked += (_, _) =>
            {
                if (_loadingSettings || SettingsService.Current.PersianColor == hex) return;
                SettingsService.Current.PersianColor = hex;
                SettingsService.Save();
            };
            FaColorPanel.Children.Add(rb);
        }
        foreach (var (id, name, _) in PlayerViewModel.EqPresets)
        {
            var b = new Button { Style = (Style)FindResource("PillButton"), Content = name };
            var pid = id;
            b.Click += (_, _) => _vm?.ApplyEqPreset(pid);
            EqPresetPanel.Children.Add(b);
        }
        (string, string)[] keys =
        {
            ("Ctrl + K", L.T("جستجوی سریع: فرمان، شبکه، تاریخچه", "Quick search: commands, channels, history")), ("Ctrl + D", L.T("دوبلهٔ هوشمند", "AI voice-over")), ("G", L.T("دستیار هوشمند ویدیو", "Smart video assistant")),
            ("Space / K", L.T("پخش و مکث", "Play / pause")), ("← / →", L.T("۵ ثانیه عقب / جلو", "Back / forward 5 seconds")), ("Ctrl + ← / →", L.T("۳۰ ثانیه عقب / جلو", "Back / forward 30 seconds")), ("J / L", L.T("۱۰ ثانیه عقب / جلو", "Back / forward 10 seconds")),
            ("↑ / ↓", L.T("بلندی صدا", "Volume")), ("M", L.T("بی‌صدا", "Mute")), (L.T("F / دوبار کلیک", "F / double-click"), L.T("تمام‌صفحه", "Full screen")), ("Esc", L.T("خروج از تمام‌صفحه", "Exit full screen")),
            ("N / P", L.T("بعدی / قبلی", "Next / previous")), ("[ / ]", L.T("کند / تند کردن", "Slower / faster")), ("Backspace", L.T("سرعت عادی", "Normal speed")), (", / .", L.T("فریم به فریم", "Frame by frame")),
            ("C", L.T("زیرنویس ترجمه‌شده", "Smart subtitles")), ("Shift + C", L.T("زیرنویس از روی صدا", "Subtitles from the sound")), ("V", L.T("ترک زیرنویس بعدی", "Next subtitle track")), ("A", L.T("ترک صدای بعدی", "Next audio track")), ("Z / X", L.T("تأخیر زیرنویس", "Subtitle delay")), ("Shift + Z / X", L.T("تأخیر صدا (با Ctrl: یک ثانیه)", "Audio delay (with Ctrl: one second)")), ("Ctrl + Shift + A", L.T("افزودن فایل دوبله", "Add dub file")), ("Ctrl + 0…4", L.T("ارتقای کارتون: خاموش / A / B / C / خودکار", "Cartoon upscaling: off / A / B / C / auto")), ("Ctrl + Shift + F", L.T("جست‌وجوی زیرنویس در اینترنت", "Search subtitles online")), (L.T("تلویزیون: ↑ / ↓", "TV: ↑ / ↓"), L.T("شبکهٔ بعد / قبل", "Next / previous channel")), (L.T("تلویزیون: عدد", "TV: number"), L.T("رفتن به شمارهٔ شبکه", "Go to channel number")), (L.T("تلویزیون: Backspace", "TV: Backspace"), L.T("شبکهٔ قبلی", "Previous channel")), (L.T("تلویزیون: Enter / I", "TV: Enter / I"), L.T("فهرست شبکه‌ها / اطلاعات برنامه", "Channel list / programme info")), (L.T("تلویزیون: Esc", "TV: Esc"), L.T("برگشت به راهنمای شبکه‌ها", "Back to the channel guide")),
            ("S", L.T("عکس از تصویر", "Screenshot")), ("0 … 9", L.T("پرش به ۰٪ تا ۹۰٪", "Jump to 0%–90%")), ("B", L.T("تکرار A-B", "A-B repeat")), ("Ctrl + Shift + S", L.T("ذخیرهٔ بخشی از فیلم", "Save a clip")), ("Ctrl + B", L.T("نشانک روی همین لحظه", "Bookmark this moment")), ("Ctrl + Shift + B", L.T("همهٔ نشانک‌ها", "All bookmarks")), ("Ctrl + PageUp / PageDown", L.T("نشانک قبلی / بعدی", "Previous / next bookmark")), ("Y", L.T("متن آهنگ", "Lyrics")), ("Ctrl + R", L.T("ضبط پخش زنده", "Record live TV")), (L.T("L (با Ctrl)", "L (with Ctrl)"), L.T("فهرست پخش", "Play queue")),
            ("E", L.T("تقویت دیالوگ", "Dialogue boost")), ("Q", L.T("یکسان‌سازی صدا / حالت شب", "Volume leveling / night mode")), ("T", L.T("تایمر خواب", "Sleep timer")), ("Ctrl + Delete", L.T("توقف", "Stop")),
            ("Ctrl + O", L.T("باز کردن فایل", "Open file")), ("Ctrl + U", L.T("پخش لینک", "Play a link")), ("Ctrl + Shift + N", L.T("سرورهای شبکه", "Network servers")), ("Ctrl + M", L.T("پنجرهٔ کوچک", "Small window")), ("Ctrl + T", L.T("همیشه رو", "Always on top")), ("I", L.T("اطلاعات رسانه", "Media info")),
        };
        foreach (var (k, d) in keys)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.Children.Add(new TextBlock { Text = d, Style = (Style)FindResource("PanelLabel") });
            var chip = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(7, 1, 7, 2),
                HorizontalAlignment = HorizontalAlignment.Right,
                Child = new TextBlock { Text = k, FontSize = 11.5, Foreground = Brushes.White, FlowDirection = FlowDirection.LeftToRight },
            };
            g.Children.Add(chip);
            ShortcutList.Items.Add(g);
        }
        SyncPills();
    }

    private bool _syncing;

    private (string Dialogue, string Loudness)? _previousAudio;
    private (string Quality, string Detail)? _previousVideo;

    // The video overlay deliberately never takes keyboard focus. Route from the owner.
    internal bool HandleModeKey(Key key)
    {
        bool audio = TabAudio.IsChecked == true;
        if (!audio && TabVideo.IsChecked != true) return false;
        if (key == Key.Back)
        {
            var undo = audio ? UndoAudio : UndoVideo;
            if (undo.IsEnabled) OnUndoMode(undo, new RoutedEventArgs());
            return true;
        }
        RadioButton? mode = key switch
        {
            Key.D1 => audio ? AudioNatural : VideoAuto,
            Key.D2 => audio ? AudioVoice : VideoCinema,
            Key.D3 => audio ? AudioNight : VideoLight,
            _ => null
        };
        if (mode == null) return false;
        mode.IsChecked = true;
        mode.BringIntoView();
        return true;
    }

    private void OnPictureControls(object sender, SelectionChangedEventArgs e)
    {
        if (ExpertControls == null || PictureControls.SelectedIndex < 0) return;
        int level = PictureControls.SelectedIndex;
        ProControls.Visibility = level >= 1 ? Visibility.Visible : Visibility.Collapsed;
        ExpertControls.Visibility = level == 2 ? Visibility.Visible : Visibility.Collapsed;
        if (level == SettingsService.Current.PictureControlsLevel) return;
        SettingsService.Current.PictureControlsLevel = level;
        SettingsService.Save(false);
    }

    private void OnQuickMode(object sender, RoutedEventArgs e)
    {
        if (_syncing || _vm == null) return;
        if (sender == AudioNatural || sender == AudioVoice || sender == AudioNight)
        {
            _previousAudio = (_vm.DialogueBoost, _vm.LoudnessMode);
            UndoAudio.IsEnabled = true;
            _vm.DialogueBoost = sender == AudioVoice ? "strong" : sender == AudioNight ? "mild" : "off";
            _vm.LoudnessMode = sender == AudioNight ? "night" : "off";
        }
        else
        {
            _previousVideo = (_vm.PictureQuality, _vm.PictureDetail);
            UndoVideo.IsEnabled = true;
            _vm.PictureQuality = sender == VideoCinema ? "high" : sender == VideoLight ? "eco" : "auto";
            _vm.PictureDetail = sender == VideoCinema ? "mild" : "off";
        }
    }

    private void OnUndoMode(object sender, RoutedEventArgs e)
    {
        if (_vm == null) return;
        if (sender == UndoAudio && _previousAudio is { } sound)
        {
            (_vm.DialogueBoost, _vm.LoudnessMode) = sound;
            _previousAudio = null;
            UndoAudio.IsEnabled = false;
        }
        if (sender == UndoVideo && _previousVideo is { } picture)
        {
            (_vm.PictureQuality, _vm.PictureDetail) = picture;
            _previousVideo = null;
            UndoVideo.IsEnabled = false;
        }
    }

    private void SyncPills()
    {
        if (_vm == null) return;
        _syncing = true;
        AudioNatural.IsChecked = (_vm.DialogueBoost, _vm.LoudnessMode) == ("off", "off");
        AudioVoice.IsChecked = (_vm.DialogueBoost, _vm.LoudnessMode) == ("strong", "off");
        AudioNight.IsChecked = (_vm.DialogueBoost, _vm.LoudnessMode) == ("mild", "night");
        VideoAuto.IsChecked = (_vm.PictureQuality, _vm.PictureDetail) == ("auto", "off");
        VideoCinema.IsChecked = (_vm.PictureQuality, _vm.PictureDetail) == ("high", "mild");
        VideoLight.IsChecked = (_vm.PictureQuality, _vm.PictureDetail) == ("eco", "off");
        foreach (var (b, v) in _aspectPills) b.IsChecked = v == _vm.Aspect;
        foreach (var (b, v) in _speedPills) b.IsChecked = Math.Abs(v - _vm.Speed) < 0.001;
        foreach (var (b, v) in _dialoguePills) b.IsChecked = v == _vm.DialogueBoost;
        foreach (var (b, v) in _loudnessPills) b.IsChecked = v == _vm.LoudnessMode;
        foreach (var (b, v) in _passthroughPills) b.IsChecked = v == _vm.AudioPassthrough;
        foreach (var (b, v) in _qualityPills) b.IsChecked = v == _vm.PictureQuality;
        foreach (var (b, v) in _detailPills) b.IsChecked = v == _vm.PictureDetail;
        foreach (var (b, v) in _boostPills) b.IsChecked = v == _vm.HdrBoost;
        foreach (var (b, v) in _anime4KPills) b.IsChecked = v == _vm.Anime4KMode;
        foreach (var (b, v) in _noisePills) b.IsChecked = v == _vm.NoiseMode;
        foreach (var (b, v) in _deblockPills) b.IsChecked = v == _vm.DeblockMode;
        foreach (var (b, v) in _matrixPills) b.IsChecked = v == _vm.ColorMatrix;
        foreach (var (b, v) in _rangePills) b.IsChecked = v == _vm.ColorRange;
        foreach (var (b, v) in _restoreChoicePills) b.IsChecked = v == _vm.FilmRestoreChoice;
        RestoreChoiceTitle.Text = _vm.RestoreChoiceIsSeries ? L.T("بازسازی برای همهٔ قسمت‌های این سریال", "Restore for every episode of this series") : L.T("بازسازی برای این فیلم", "Restore for this film");
        _syncing = false;
    }

    private void OnZoomIn(object sender, RoutedEventArgs e) => _vm?.ChangeZoom(0.1);
    private void OnZoomOut(object sender, RoutedEventArgs e) => _vm?.ChangeZoom(-0.1);
    private void OnZoomReset(object sender, RoutedEventArgs e) => _vm?.ChangeZoom(0);
    private void OnHwSwitch(object sender, RoutedEventArgs e) => _vm?.SetHwdec(HwSwitch.IsChecked == true);
    private void OnOpenHdrSettings(object sender, RoutedEventArgs e) => _vm?.OpenWindowsHdrSettings();

    // ------------------------------------------------------------------ info

    // ------------------------------------------------------------------ about (recognised title)

    private string? _aboutShown;

    private void RebuildAbout()
    {
        if (_vm == null) return;
        var m = _vm.MediaInfo;
        var p = _vm.Parsed;
        AboutLoading.Visibility = m == null && _vm.IsRecognizing && p != null ? Visibility.Visible : Visibility.Collapsed;
        if (p != null) AboutLoadingText.Text = L.T($"در حال شناسایی «{p.Title}» و دریافت پوستر و خلاصه…", $"Recognizing “{p.Title}” and fetching poster and synopsis…");
        if (m == null)
        {
            AboutCard.Visibility = Visibility.Collapsed;
            _aboutShown = null;
            return;
        }
        AboutCard.Visibility = Visibility.Visible;
        var images = $"{m.PosterFile}|{m.BackdropFile}";
        if (_aboutShown != images)
        {
            _aboutShown = images;
            AboutPoster.ImageSource = LoadImage(m.PosterFile, 300);
            AboutBackdrop.Source = LoadImage(m.BackdropFile ?? m.PosterFile, 640);
        }
        AboutGlyph.Text = m.IsSeries ? "\uE7F4" : "\uE8B2";
        AboutKindText.Text = m.IsSeries ? L.T("سریال", "Series") : L.T("فیلم", "Movie");
        SetText(AboutTitle, m.DisplayTitle);
        SetText(AboutAltTitle, m.AltTitle);
        var genres = string.Join(L.T("، ", ", "), m.GenresFa.Take(3));
        SetText(AboutMeta, Fa.Join(new[] { m.YearText, m.Runtime is { } r and > 0 ? Fa.Duration(r * 60) : null, genres, m.Network }));
        AboutRatingRow.Visibility = m.RatingText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        AboutRating.Text = m.RatingText;

        var ep = _vm.CurrentEpisode;
        if (m.IsSeries && p?.IsSeries == true)
        {
            AboutEpisode.Visibility = Visibility.Visible;
            var name = ep?.Name ?? p.EpisodeTitle;
            SetText(AboutEpisodeTitle, LibraryService.EpisodeLabel(p.Season, p.Episode, p.EpisodeEnd) + (string.IsNullOrWhiteSpace(name) ? "" : " — " + Fa.Ltr(name)));
            SetText(AboutEpisodeMeta, Fa.Join(new[]
            {
                ep?.Runtime is { } er and > 0 ? Fa.Duration(er * 60) : null,
                Fa.JalaliDate(ep?.AirDate),
                ep?.Rating is { } rr and > 0 ? "★ " + Fa.Num(rr, "0.0") : null,
            }));
            SetText(AboutEpisodeText, ep?.DisplayOverview);
        }
        else AboutEpisode.Visibility = Visibility.Collapsed;

        SetText(AboutOverview, m.DisplayOverview);
        AboutMachine.Visibility = m.OverviewFaMachine && m.DisplayOverview == m.OverviewFa ? Visibility.Visible : Visibility.Collapsed;
        var people = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.Director)) people.Add((m.IsSeries ? L.T("سازنده: ", "Created by: ") : L.T("کارگردان: ", "Director: ")) + m.Director);
        if (m.Cast.Count > 0) people.Add(L.T("بازیگران: ", "Cast: ") + string.Join(L.T("، ", ", "), m.Cast.Take(5)));
        SetText(AboutPeople, string.Join("\n", people));
        AboutSources.Text = L.T("اطلاعات از ", "Info from ") + m.Sources;
    }

    private static void SetText(TextBlock tb, string? text)
    {
        tb.Text = text ?? "";
        tb.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        if (string.IsNullOrWhiteSpace(text)) return;
        // Latin titles/overviews keep their own direction so ":" and "(…)" stay in place
        bool rtl = MainWindow.StartsRtl(text);
        tb.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        tb.TextAlignment = Controls.Bidi.StartEdge(rtl);
    }

    private static System.Windows.Media.Imaging.BitmapImage? LoadImage(string? path, int width)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            var bmp = new System.Windows.Media.Imaging.BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = width;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void OnRefreshAbout(object sender, RoutedEventArgs e) => _vm?.Rerecognize();

    private void RebuildInfo()
    {
        if (_vm == null) return;
        RebuildAbout();
        InfoList.Children.Clear();
        var mpv = _vm.Mpv;
        void Row(string label, string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(new TextBlock { Text = label, Style = (Style)FindResource("PanelHint"), VerticalAlignment = VerticalAlignment.Top });
            // Latin values (codecs, paths) keep their own direction so "(…)" and digits don't flip.
            bool rtl = MainWindow.StartsRtl(value);
            var tbx = new TextBlock
            {
                Text = value, Foreground = Brushes.White, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
                FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
                TextAlignment = Controls.Bidi.StartEdge(rtl),
            };
            Grid.SetColumn(tbx, 1);
            g.Children.Add(tbx);
            InfoList.Children.Add(g);
        }
        if (!_vm.HasMedia)
        {
            InfoList.Children.Add(new TextBlock { Text = L.T("رسانه‌ای در حال پخش نیست.", "Nothing is playing."), Style = (Style)FindResource("PanelHint") });
            return;
        }
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        Row(L.T("عنوان", "Title"), _vm.Title);
        Row(L.T("مسیر", "Path"), _vm.Current?.Source);
        Row(L.T("قالب", "Format"), FriendlyContainer(mpv.GetString("file-format"), _vm.Current?.Source));
        var size = mpv.GetLong("file-size");
        if (size > 0) Row(L.T("حجم", "Size"), Fa.Size(size.Value));
        Row(L.T("مدت", "Duration"), _vm.DurationText);
        if (!_vm.IsAudioOnly)
        {
            Row(L.T("تصویر", "Video"), string.Join(L.Sep, new[] { _vm.VideoCodecName, _vm.VideoWidth > 0 ? $"{_vm.VideoWidth:0}×{_vm.VideoHeight:0}" : null, _vm.VideoBadge }.Where(s => !string.IsNullOrEmpty(s))));
            var fps = mpv.GetDouble("container-fps");
            if (fps > 0) Row(L.T("فریم بر ثانیه", "Frame rate"), Fa.Num(fps.Value, "0.###"));
            var vbr = mpv.GetDouble("video-bitrate");
            if (vbr > 0) Row(L.T("بیت‌ریت تصویر", "Video bitrate"), Fa.Num(vbr.Value / 1000) + L.T(" کیلوبیت بر ثانیه", " kbps"));
            Row(L.T("رمزگشایی", "Decoding"), string.IsNullOrEmpty(_vm.HwdecCurrent) || _vm.HwdecCurrent == "no" ? L.T("نرم‌افزاری (CPU)", "Software (CPU)") : L.T("سخت‌افزاری، ", "Hardware · ") + _vm.HwdecCurrent);
        }
        Row(L.T("صدا", "Audio"), _vm.AudioCodecName);
        var ch = mpv.GetLong("audio-params/channel-count");
        var sr = mpv.GetLong("audio-params/samplerate");
        if (ch > 0)
        {
            var layout = ch switch { 1 => L.T("مونو", "Mono"), 2 => L.T("استریو", "Stereo"), 6 => L.T("۵٫۱", "5.1"), 8 => L.T("۷٫۱", "7.1"), _ => Fa.Num(ch.Value) + L.T(" کانال", " channels") };
            Row(L.T("کانال‌ها / نرخ", "Channels / rate"), layout + (sr > 0 ? L.Sep + Fa.Num(sr.Value / 1000.0, "0.#") + L.T(" کیلوهرتز", " kHz") : ""));
        }
        var abr = mpv.GetDouble("audio-bitrate");
        if (abr > 0) Row(L.T("بیت‌ریت صدا", "Audio bitrate"), Fa.Num(abr.Value / 1000) + L.T(" کیلوبیت بر ثانیه", " kbps"));
        Row(L.T("کارت گرافیک", "Graphics card"), _vm.GpuName);
        ChaptersCard.Visibility = _vm.Chapters.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnChapter(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is ChapterItem c) _vm?.SeekChapter(c);
    }
}
