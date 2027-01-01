using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Navigation;
using NavaPlayer.Controls;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Translation;

namespace NavaPlayer.Views;

public partial class SettingsPage : UserControl
{
    private MainWindow _window = null!;
    // true until Initialize()/Load() finished: controls raise change events while XAML loads
    private bool _loading = true;
    private CancellationTokenSource? _keyTestCts;

    public SettingsPage()
    {
        InitializeComponent();
    }

    public void Initialize(MainWindow window)
    {
        _window = window;
        NavaPlayer.Speech.SpeechPacks.Changed += () => Dispatcher.BeginInvoke(ShowPacks);
        AboutLogo.Content = new LogoMark();
        VersionText.Text = "Nava Player " + AppUpdate.Current;
        BuildSkinGallery();
        BuildChoicePanels();
        Load();
        ThemeService.SkinChanged += BuildSkinGallery;
        SizeChanged += (_, e) => IndexColumn.Width = new GridLength(e.NewSize.Width < 760 ? 216 : 232);
        RemoteService.Changed += () => Dispatcher.BeginInvoke(RefreshRemote);
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) Load(); };
    }

    // ------------------------------------------------------------------ load

    private void Load()
    {
        _loading = true;
        var s = SettingsService.Current;
        TranslucentBox.IsChecked = s.Translucent;
        GlowBox.IsChecked = s.ShowAmbientGlow;
        DigitsBox.IsChecked = s.PersianDigits;
        LoadLanguages();

        AutoTranslateBox.IsChecked = s.TranslateEnabled;
        EngInstant.IsChecked = s.TranslateEngine == "instant";
        EngGemini.IsChecked = s.TranslateEngine == "gemini";
        EngGoogle.IsChecked = s.TranslateEngine == "google";
        if (KeyBox.Password != s.GeminiApiKey) KeyBox.Password = s.GeminiApiKey;
        if (CerebrasKeyBox.Password != s.CerebrasApiKey) CerebrasKeyBox.Password = s.CerebrasApiKey;
        if (GroqKeyBox.Password != s.GroqApiKey) GroqKeyBox.Password = s.GroqApiKey;
        ThinkLow.IsChecked = s.GeminiThinking != "medium";
        ThinkMedium.IsChecked = s.GeminiThinking == "medium";
        HeliumOff.IsChecked = s.HeliumMode == "off";
        HeliumAssist.IsChecked = s.HeliumMode == "assist";
        HeliumMain.IsChecked = s.HeliumMode is not ("off" or "assist");
        StyleAuto.IsChecked = s.TranslationStyle is not ("formal" or "casual");
        StyleFormal.IsChecked = s.TranslationStyle == "formal";
        StyleCasual.IsChecked = s.TranslationStyle == "casual";
        GlossaryBox.Text = s.ActiveGlossary;
        FontSlider.Value = s.PersianFontSize;
        BgBox.IsChecked = s.PersianBackground;
        BilingualBox.IsChecked = s.Bilingual;
        LinesTwo.IsChecked = s.PersianLines != 1;
        LinesOne.IsChecked = s.PersianLines == 1;

        HwBox.IsChecked = s.HwDec != "no";
        AiBox.IsChecked = s.AiUpscale;
        AiBox.IsEnabled = _window.Vm.VsrSupported;
        if (!_window.Vm.VsrSupported) AiHint.Text = L.T("کارت گرافیک این سیستم پشتیبانی نمی‌کند — به NVIDIA RTX یا Intel Arc/Iris Xe نیاز است. تصویر با روش خود نوا بزرگ می‌شود.", "This PC's graphics card doesn't support it — it needs an NVIDIA RTX or Intel Arc/Iris Xe GPU. Nava enlarges the picture its own way.");
        SmoothBox.IsChecked = s.SmoothMotion;
        PicAuto.IsChecked = s.PictureQuality is not ("eco" or "high");
        PicEco.IsChecked = s.PictureQuality == "eco";
        PicHigh.IsChecked = s.PictureQuality == "high";
        DlgOff.IsChecked = s.DialogueBoost == "off";
        DlgMild.IsChecked = s.DialogueBoost == "mild";
        DlgStrong.IsChecked = s.DialogueBoost == "strong";
        LoudOff.IsChecked = s.LoudnessMode == "off";
        LoudStandard.IsChecked = s.LoudnessMode == "standard";
        LoudNight.IsChecked = s.LoudnessMode == "night";
        SeekPreviewBox.IsChecked = s.SeekPreview;
        ResumeBox.IsChecked = s.ResumePlayback;
        ShowRecentFilesBox.IsChecked = s.ShowRecentFilesOnTaskbar;
        AutoNextBox.IsChecked = s.AutoPlayNext;
        AwakeBox.IsChecked = s.KeepScreenAwake;
        ShotPng.IsChecked = s.ScreenshotFormat == "png";
        ShotJpg.IsChecked = s.ScreenshotFormat == "jpg";
        ShotWebp.IsChecked = s.ScreenshotFormat == "webp";

        RecognizeBox.IsChecked = s.MediaRecognition;
        PersianTitlesBox.IsChecked = s.PreferPersianTitles;
        TranslateOverviewBox.IsChecked = s.TranslateOverviews;
        if (TmdbBox.Password != s.TmdbApiKey) TmdbBox.Password = s.TmdbApiKey;
        UpdateLibraryCacheInfo();

        RemoteBox.IsChecked = s.RemoteEnabled;
        RefreshRemote();

        AudioLangBox.Text = s.AudioLanguages;
        SubLangBox.Text = s.SubtitleLanguages;
        AutoSubsBox.IsChecked = s.AutoLoadExternalSubtitles;
        OnlineSubsBox.IsChecked = s.OnlineSubtitles;
        HearLocal.IsChecked = s.SpeechEngine == "local";
        HearOnline.IsChecked = s.SpeechEngine == "online";
        HearAuto.IsChecked = s.SpeechEngine is not ("local" or "online");
        ShowPacks();
        OnlineLyricsBox.IsChecked = s.OnlineLyrics;
        TranslateLyricsBox.IsChecked = s.TranslateLyrics;
        AutoSyncBox.IsChecked = s.AutoSyncSubtitles;
        if (SubdlBox.Password != s.SubdlApiKey) SubdlBox.Password = s.SubdlApiKey;
        if (SubSourceBox.Password != s.SubSourceApiKey) SubSourceBox.Password = s.SubSourceApiKey;
        ShowSiteAccount();
        MpvSubSlider.Value = s.SubtitleFontSize;

        ExtBox.IsChecked = s.YouTubeExtensionEnabled;
        // the YouTube extension writes Persian subtitles only
        if (ExtBox.Parent is FrameworkElement extRow) extRow.Visibility = TargetLanguage.IsFa ? Visibility.Visible : Visibility.Collapsed;
        CookiesBox.IsChecked = s.YouTubeUseCookies;
        AltSignInBox.IsChecked = s.YouTubeAltSignIn;
        SponsorBox.IsChecked = s.SponsorBlock;
        foreach (var rb in QualityPanel.Children.OfType<RadioButton>()) rb.IsChecked = (int)rb.Tag == s.YouTubeMaxHeight;
        foreach (var rb in SeekStepPanel.Children.OfType<RadioButton>()) rb.IsChecked = (int)rb.Tag == s.SeekStepSeconds;

        ProxySystem.IsChecked = s.ProxyMode == "system";
        ProxyNone.IsChecked = s.ProxyMode == "none";
        ProxyCustom.IsChecked = s.ProxyMode == "custom";
        ProxyBox.Text = s.ProxyUrl;
        ProxyBox.Visibility = s.ProxyMode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        DomesticBox.IsChecked = s.BypassDomesticProxy;
        DomesticRow.Visibility = s.ProxyMode == "none" ? Visibility.Collapsed : Visibility.Visible;
        var sys = Net.SystemProxy();
        ProxyHint.Text = Net.SystemUsesScript ? L.T("ویندوز پراکسی را با یک اسکریپت تعیین می‌کند", "Windows chooses the proxy with a script") : sys != null ? L.T("پراکسی ویندوز: ", "Windows proxy: ") + sys : L.T("ویندوز پراکسی فعالی ندارد (اتصال مستقیم یا VPN سراسری)", "Windows has no active proxy (direct connection or system-wide VPN)");
        AutoUpdateBox.IsChecked = s.AutoUpdateYtDlp;

        _loading = false;
        UpdatePreview();
        _ = LoadToolStatusAsync();
        UpdateCacheInfo();
        AssocStatus.Text = FileAssociation.IsRegistered() ? L.T("✓ نوا در فهرست «Open with» ویندوز ثبت شده است.", "✓ Nava is in the Windows “Open with” list.") : "";
    }

    private async Task LoadToolStatusAsync()
    {
        try
        {
            var v = await YtDlpService.VersionAsync();
            YtDlpVersion.Text = string.IsNullOrEmpty(v) ? L.T("نصب نیست", "Not installed") : L.T("نسخهٔ ", "Version ") + v + (SettingsService.Current.LastYtDlpUpdate > DateTime.MinValue ? L.T("، آخرین بررسی ", " · last checked ") + Fa.Ago(SettingsService.Current.LastYtDlpUpdate.ToLocalTime()) : "");
        }
        catch { YtDlpVersion.Text = "—"; }
        var ff = YtDlpService.FindFfmpeg();
        FfmpegStatus.Text = ff != null
            ? L.T("✓ پیدا شد: ", "✓ Found: ") + Fa.Ltr(ff)
            : L.T("پیدا نشد — زیرنویس‌های داخلی فایل‌های کم‌یاب‌تر (غیر از MKV و MP4) در حین پخش، جمله‌به‌جمله با Gemini ترجمه می‌شوند. برای ترجمهٔ یک‌جای کل زیرنویس، ffmpeg.exe را در پوشهٔ tools نوا قرار دهید.", "Not found — embedded subtitles of less common files (other than MKV and MP4) are translated line by line with Gemini during playback. To translate a whole subtitle track at once, put ffmpeg.exe in Nava's tools folder.");
    }

    private void UpdateCacheInfo()
    {
        try
        {
            var files = new DirectoryInfo(AppPaths.SubtitleCacheDir).GetFiles("*.json");
            CacheInfo.Text = Fa.Digits(files.Length.ToString()) + L.T(" ترجمهٔ ذخیره‌شده، ", " saved translations · ") + Fa.Size(files.Sum(f => f.Length));
        }
        catch { CacheInfo.Text = ""; }
    }

    // ------------------------------------------------------------------ builders

    private void BuildSkinGallery()
    {
        SkinGallery.Children.Clear();
        foreach (var skin in ThemeService.Skins)
        {
            bool current = (ThemeService.HighContrast ? SettingsService.Current.Skin : ThemeService.Current.Id) == skin.Id;
            var bg0 = new SolidColorBrush(skin.Bg0);
            var bg2 = new SolidColorBrush(skin.Bg2);
            var accent = new LinearGradientBrush(skin.Accent, skin.Accent2, 0);
            var text = new SolidColorBrush(skin.Text);
            var faint = new SolidColorBrush(skin.TextFaint);

            // mini mock-up of the player in that skin
            var mock = new Grid { Height = 92 };
            mock.Children.Add(new Border { Background = bg0, CornerRadius = new CornerRadius(10) });
            var glow = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = new RadialGradientBrush(Color.FromArgb(0x55, skin.GlowA.R, skin.GlowA.G, skin.GlowA.B), Colors.Transparent) { Center = new Point(0.15, 0.1), RadiusX = 0.9, RadiusY = 0.9 },
            };
            mock.Children.Add(glow);
            var rail = new Border { Width = 18, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 8, 0, 8), CornerRadius = new CornerRadius(5), Background = bg2 };
            mock.Children.Add(rail);
            var video = new Border { Margin = new Thickness(30, 8, 8, 8), CornerRadius = new CornerRadius(7), Background = new LinearGradientBrush(Color.FromRgb(0x1b, 0x1f, 0x2e), Color.FromRgb(0x0b, 0x0c, 0x12), 90) };
            var bar = new Border { Height = 12, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(6), CornerRadius = new CornerRadius(skin.FloatingBar ? 6 : 2), Background = new SolidColorBrush(Color.FromArgb(0xB8, 0x0b, 0x0d, 0x13)) };
            var progress = new Border { Height = 3, Width = 40, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(6, 0, 0, 0), CornerRadius = new CornerRadius(2), Background = accent, FlowDirection = FlowDirection.LeftToRight };
            bar.Child = progress;
            var dot = new Border { Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = accent, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
            var vg = new Grid();
            vg.Children.Add(dot);
            vg.Children.Add(bar);
            video.Child = vg;
            mock.Children.Add(video);

            var label = new StackPanel { Margin = new Thickness(2, 8, 2, 0) };
            label.Children.Add(new TextBlock { Text = skin.Name, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("Text") });
            label.Children.Add(new TextBlock { Text = skin.Tagline, Style = (Style)FindResource("Faint"), TextWrapping = TextWrapping.Wrap });

            var stack = new StackPanel();
            stack.Children.Add(mock);
            stack.Children.Add(label);

            var card = new RadioButton
            {
                Width = SkinCardWidth(SkinGallery.ActualWidth),
                Margin = new Thickness(0, 0, 12, 12),
                Style = (Style)FindResource("SkinCard"),
                GroupName = "skin",
                IsChecked = current,
                Content = stack,
                ToolTip = skin.IsLight ? L.T("پوستهٔ روشن", "Light skin") : L.T("پوستهٔ تیره", "Dark skin"),
            };
            System.Windows.Automation.AutomationProperties.SetName(card, skin.Name);
            var id = skin.Id;
            card.Click += (_, _) => _window.ApplySkin(id);
            SkinGallery.Children.Add(card);
        }
    }

    /// <summary>Cards share the width evenly, with at least two beside each other.</summary>
    private static double SkinCardWidth(double room) =>
        room <= 0 ? 196 : Math.Floor(room / Math.Clamp(Math.Floor(room / 200), 2, 5)) - 12.5;

    private void OnGallerySize(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged) return;
        foreach (var card in SkinGallery.Children.OfType<RadioButton>()) card.Width = SkinCardWidth(e.NewSize.Width);
    }

    private void BuildChoicePanels()
    {
        var auto = new RadioButton
        {
            Style = (Style)FindResource("Segment"),
            GroupName = "quality",
            Tag = 0,
            Content = L.T("خودکار", "Automatic"),
            ToolTip = L.T("به اندازهٔ صفحهٔ نمایش: روی این صفحه ", "Matches your screen: on this screen ") + ScreenInfo.Label(ScreenInfo.ScreenVideoHeight()),
        };
        auto.Click += (_, _) => { if (_loading) return; SettingsService.Current.YouTubeMaxHeight = 0; SettingsService.Save(); };
        QualityPanel.Children.Add(auto);
        foreach (var h in PlayerViewModel.DefaultQualities)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                GroupName = "quality",
                Tag = h,
                Content = h switch { 2160 => "4K", 1440 => "2K", _ => Fa.AlwaysDigits(h + "p") },
            };
            rb.Click += (_, _) => { if (_loading) return; SettingsService.Current.YouTubeMaxHeight = (int)rb.Tag; SettingsService.Save(); };
            QualityPanel.Children.Add(rb);
        }
        foreach (var sec in new[] { 3, 5, 10, 15 })
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                GroupName = "seekstep",
                Tag = sec,
                Content = Fa.AlwaysDigits(sec.ToString()) + L.T(" ثانیه", " seconds"),
            };
            rb.Click += (_, _) => { if (_loading) return; SettingsService.Current.SeekStepSeconds = (int)rb.Tag; SettingsService.Save(); };
            SeekStepPanel.Children.Add(rb);
        }
    }

    // ------------------------------------------------------------------ handlers

    internal void TestSection(string card)
    {
        if (Sections.Children.OfType<RadioButton>().FirstOrDefault(r => r.Tag as string == card) is not { } tab) return;
        tab.IsChecked = true;
        OnSection(tab, new RoutedEventArgs());
    }

    // the section just chosen in the index: it keeps the mark while its card is as near the top as the page allows
    private double _chosenOffset = double.NaN;

    private void OnSection(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string name } || FindName(name) is not FrameworkElement target) return;
        UpdateLayout();   // the page may have been opened just now
        _chosenOffset = Math.Clamp(TopOf(target) - 10, 0, Scroller.ScrollableHeight);
        Scroller.ScrollToVerticalOffset(_chosenOffset);
    }

    private double TopOf(FrameworkElement card) => card.TransformToAncestor((Visual)Scroller.Content).Transform(new Point(0, 0)).Y;

    /// <summary>The index follows the page: the mark sits on the card under the upper part of the view.</summary>
    private void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (e.VerticalChange == 0 || !IsLoaded) return;
        if (Math.Abs(e.VerticalOffset - _chosenOffset) < 1) return;
        _chosenOffset = double.NaN;
        double line = e.VerticalOffset + Math.Min(140, Scroller.ViewportHeight * 0.3);
        var tabs = Sections.Children.OfType<RadioButton>().ToList();
        var here = e.VerticalOffset >= Scroller.ScrollableHeight - 1
            ? tabs[^1]
            : tabs.LastOrDefault(r => FindName((string)r.Tag) is FrameworkElement card && TopOf(card) <= line) ?? tabs[0];
        if (here.IsChecked != true) here.IsChecked = true;
    }

    private void OnPictureQuality(object sender, RoutedEventArgs e)
    {
        if (!_loading && sender is RadioButton { Tag: string quality }) _window.Vm.SetPictureQuality(quality);
    }

    private void OnLookChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        bool translucentChanged = s.Translucent != (TranslucentBox.IsChecked == true);
        s.Translucent = TranslucentBox.IsChecked == true;
        s.ShowAmbientGlow = GlowBox.IsChecked == true;
        s.PersianDigits = DigitsBox.IsChecked == true;
        SettingsService.Save();
        if (translucentChanged) _window.ApplySkin(s.Skin);
    }

    private void OnEngine(object sender, RoutedEventArgs e)
    {
        if (_loading || sender is not RadioButton { Tag: string engine }) return;
        _window.Vm.SetPersianEngine(engine);
    }

    // ------------------------------------------------------------ languages

    private void LoadLanguages()
    {
        LanguageBox.Items.Clear();
        LanguageBox.Items.Add(new ComboBoxItem { Content = "English", Tag = "en" });
        LanguageBox.Items.Add(new ComboBoxItem { Content = "فارسی", Tag = "fa" });
        LanguageBox.SelectedIndex = L.En ? 0 : 1;

        TranslateToBox.Items.Clear();
        foreach (var lang in TargetLanguage.All)
        {
            var shown = TargetLanguage.DisplayName(lang);
            TranslateToBox.Items.Add(new ComboBoxItem { Content = shown == lang.Native ? shown : shown + L.Sep + lang.Native, Tag = lang.Code });
        }
        TranslateToBox.SelectedIndex = Array.IndexOf(TargetLanguage.All, TargetLanguage.Current);

        // settings that only mean something in Persian
        if (L.En)
            foreach (var box in new FrameworkElement[] { DigitsBox, PersianTitlesBox, TranslateOverviewBox })
                if (box.Parent is FrameworkElement row) row.Visibility = Visibility.Collapsed;
    }

    private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || LanguageBox.SelectedItem is not ComboBoxItem { Tag: string code } || code == L.Code) return;
        SettingsService.Current.UiLanguage = code;
        SettingsService.Save();
        bool en = code == "en";
        var answer = MessageBox.Show(Window.GetWindow(this),
            en ? "Nava needs to reopen to switch to English. Reopen now?" : "برای رفتن به فارسی، نوا باید دوباره باز شود. الان دوباره باز شود؟",
            en ? "Interface language" : "زبان برنامه", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.Yes,
            en ? MessageBoxOptions.None : MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        if (answer == MessageBoxResult.Yes) App.Restart();
    }

    private void OnTranslateToChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || TranslateToBox.SelectedItem is not ComboBoxItem { Tag: string code } || code == TargetLanguage.Code) return;
        SettingsService.Current.TranslateTo = code;
        GlossaryBox.Text = SettingsService.Current.ActiveGlossary;
        if (ExtBox.Parent is FrameworkElement extRow) extRow.Visibility = TargetLanguage.IsFa ? Visibility.Visible : Visibility.Collapsed;
        SettingsService.Save();
        Log.Info("translate to: " + code);
        _window.Vm.OnTargetLanguageChanged();
    }

    private void OnPersianChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        s.TranslateEnabled = AutoTranslateBox.IsChecked == true;
        s.GeminiThinking = ThinkMedium.IsChecked == true ? "medium" : "low";
        var helium = HeliumOff.IsChecked == true ? "off" : HeliumAssist.IsChecked == true ? "assist" : "main";
        if (helium != s.HeliumMode) TextEngine.Helium.BlockedUntil = default; // a changed choice gets its chance at once
        s.HeliumMode = helium;
        s.TranslationStyle = StyleFormal.IsChecked == true ? "formal" : StyleCasual.IsChecked == true ? "casual" : "auto";
        s.PersianBackground = BgBox.IsChecked == true;
        s.Bilingual = BilingualBox.IsChecked == true;
        s.PersianLines = LinesOne.IsChecked == true ? 1 : 2;
        SettingsService.Save();
        UpdatePreview();
    }

    private void OnGlossaryLost(object sender, RoutedEventArgs e)
    {
        if (_loading || GlossaryBox.Text == SettingsService.Current.ActiveGlossary) return;
        SettingsService.Current.ActiveGlossary = GlossaryBox.Text;
        SettingsService.Save();
        _window.Vm.RestartPersian();
    }

    private void OnFontSlider(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (FontValue == null) return;
        FontValue.Text = Fa.Num(Math.Round(e.NewValue));
        if (_loading) { UpdatePreview(); return; }
        SettingsService.Current.PersianFontSize = Math.Round(e.NewValue);
        SettingsService.Save();
        UpdatePreview();
    }

    private void UpdatePreview()
    {
        if (PreviewText == null) return;
        var s = SettingsService.Current;
        PreviewText.FontSize = Math.Round(s.PersianFontSize * 0.72);
        PreviewBox.Background = s.PersianBackground ? new SolidColorBrush(Color.FromArgb(0xA8, 5, 6, 10)) : Brushes.Transparent;
    }

    private void OnKeyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (KeyPlain.Visibility != Visibility.Visible) SaveKey(KeyBox.Password);
    }

    private void OnKeyPlainChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || KeyPlain.Visibility != Visibility.Visible) return;
        SaveKey(KeyPlain.Text);
    }

    private void SaveKey(string key)
    {
        key = key.Trim();
        if (key == SettingsService.Current.GeminiApiKey) return;
        SettingsService.Current.GeminiApiKey = key;
        ModelCatalog.KeyChanged();
        TextEngine.Helium.BlockedUntil = default; // the old key's quota
        SettingsService.Save();
        KeyStatus.Visibility = Visibility.Collapsed;
    }

    private void OnBackupKeyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        string cerebras = CerebrasKeyBox.Password.Trim(), groq = GroqKeyBox.Password.Trim();
        if (cerebras == s.CerebrasApiKey && groq == s.GroqApiKey) return;
        s.CerebrasApiKey = cerebras;
        s.GroqApiKey = groq;
        TextEngine.Cerebras.BlockedUntil = TextEngine.Groq.BlockedUntil = GroqSpeech.BlockedUntil = default; // a new key gets its chance at once
        SettingsService.Save();
        EnginesStatus.Visibility = Visibility.Collapsed;
    }

    /// <summary>One short line through each backup engine that has a key (Gemini itself has its own test).</summary>
    private async void OnTestEngines(object sender, RoutedEventArgs e)
    {
        OnBackupKeyChanged(sender, e);
        TestEnginesButton.IsEnabled = false;
        EnginesStatus.Visibility = Visibility.Visible;
        EnginesStatus.Foreground = (Brush)FindResource("TextDim");
        EnginesStatus.Text = L.T("در حال آزمایش…", "Testing…");
        var lines = new List<string>();
        bool anyFailed = false;
        foreach (var engine in new[] { TextEngine.Helium, TextEngine.Gemma, TextEngine.Groq, TextEngine.Cerebras })
        {
            if (engine == TextEngine.Helium && SettingsService.Current.HeliumMode == "off") { lines.Add(L.T($"{engine.Label}: خاموش", $"{engine.Label}: off")); continue; }
            if (!engine.HasKey) { lines.Add(L.T($"{engine.Label}: کلید ندارد", $"{engine.Label}: no key")); continue; }
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                engine.BlockedUntil = default;
                var fa = await GeminiTranslator.TestEngineAsync(engine, cts.Token);
                lines.Add(L.T($"✓ {engine.Label}: «{fa}»", $"✓ {engine.Label}: “{fa}”"));
            }
            catch (Exception ex)
            {
                anyFailed = true;
                lines.Add($"✗ {engine.Label}: {ex.Message}");
            }
            EnginesStatus.Text = string.Join("\n", lines);
        }
        // the Groq key also writes subtitles from a video's sound (Whisper): a second of silence goes through it
        if (GroqSpeech.HasKey)
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            try
            {
                GroqSpeech.BlockedUntil = default;
                await GroqSpeech.TestAsync(cts.Token);
                lines.Add(L.T("✓ Whisper (Groq): آمادهٔ ساخت زیرنویس از روی صدای ویدیو", "✓ Whisper (Groq): ready to make subtitles from a video's audio"));
            }
            catch (Exception ex)
            {
                anyFailed = true;
                lines.Add("✗ Whisper (Groq): " + ex.Message);
            }
        }
        EnginesStatus.Foreground = (Brush)FindResource(anyFailed ? "Danger" : "Success");
        EnginesStatus.Text = string.Join("\n", lines);
        TestEnginesButton.IsEnabled = true;
    }

    private void OnToggleKey(object sender, RoutedEventArgs e)
    {
        if (KeyPlain.Visibility == Visibility.Visible)
        {
            KeyBox.Password = KeyPlain.Text;
            KeyPlain.Visibility = Visibility.Collapsed;
            KeyBox.Visibility = Visibility.Visible;
        }
        else
        {
            KeyPlain.Text = KeyBox.Password;
            KeyPlain.Visibility = Visibility.Visible;
            KeyBox.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnTestKey(object sender, RoutedEventArgs e)
    {
        SaveKey(KeyPlain.Visibility == Visibility.Visible ? KeyPlain.Text : KeyBox.Password);
        _keyTestCts?.Cancel();
        var cts = _keyTestCts = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        TestKeyButton.IsEnabled = false;
        KeyStatus.Visibility = Visibility.Visible;
        KeyStatus.Foreground = (Brush)FindResource("TextDim");
        KeyStatus.Text = L.T("در حال آزمایش با Gemini…", "Testing with Gemini…");
        try
        {
            var (fa, model, note) = await GeminiTranslator.TestKeyAsync(cts.Token);
            KeyStatus.Foreground = (Brush)FindResource("Success");
            KeyStatus.Text = L.T("✓ کلید کار می‌کند (", "✓ The key works (") + model + L.T(") — نمونهٔ ترجمه: «", ") — sample translation: “") + fa + L.T("»", "”") + (note == null ? "" : "\n" + note);
            _window.Vm.RestartPersian();
        }
        catch (Exception ex)
        {
            KeyStatus.Foreground = (Brush)FindResource("Danger");
            KeyStatus.Text = "✗ " + ex.Message;
        }
        finally { TestKeyButton.IsEnabled = true; }
    }

    private void OnClearTranslationCache(object sender, RoutedEventArgs e)
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(AppPaths.SubtitleCacheDir, "*.json")) File.Delete(f);
            _window.ShowToast("\uE74D", L.T("حافظهٔ ترجمه‌ها پاک شد", "Saved translations cleared"));
        }
        catch (Exception ex) { _window.ShowToast("\uE783", ex.Message, true); }
        UpdateCacheInfo();
    }

    private void OnPlaybackChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        bool hw = HwBox.IsChecked == true;
        if ((s.HwDec != "no") != hw) _window.Vm.SetHwdec(hw);
        if (_window.Vm.AiUpscale != (AiBox.IsChecked == true)) _window.Vm.AiUpscale = AiBox.IsChecked == true;
        if (_window.Vm.SmoothMotion != (SmoothBox.IsChecked == true)) _window.Vm.SmoothMotion = SmoothBox.IsChecked == true;
        s.SeekPreview = SeekPreviewBox.IsChecked == true;
        s.ResumePlayback = ResumeBox.IsChecked == true;
        if (s.ShowRecentFilesOnTaskbar != (ShowRecentFilesBox.IsChecked == true))
        {
            s.ShowRecentFilesOnTaskbar = ShowRecentFilesBox.IsChecked == true;
            if (!MainWindow.IsTestMode) JumpListService.Update();
        }
        s.AutoPlayNext = AutoNextBox.IsChecked == true;
        s.KeepScreenAwake = AwakeBox.IsChecked == true;
        s.ScreenshotFormat = ShotJpg.IsChecked == true ? "jpg" : ShotWebp.IsChecked == true ? "webp" : "png";
        _window.Vm.Mpv.SetString("screenshot-format", s.ScreenshotFormat);
        SettingsService.Save();
    }

    // ------------------------------------------------------------------ recognition

    // ------------------------------------------------------------------ phone remote

    private void OnRemoteChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        RemoteService.SetEnabled(RemoteBox.IsChecked == true);
        RefreshRemote();
    }

    private string? _remoteQrFor;

    private void RefreshRemote()
    {
        bool on = SettingsService.Current.RemoteEnabled;
        RemotePanel.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on) return;
        var url = RemoteService.IsRunning ? RemoteService.Url : null;
        RemoteQrBox.Visibility = url != null ? Visibility.Visible : Visibility.Collapsed;
        RemoteStatus.Foreground = (Brush)FindResource(url != null ? "Text" : "Danger");
        if (!RemoteService.IsRunning)
            RemoteStatus.Text = RemoteService.LastError ?? L.T("راه‌اندازی نشد.", "Couldn't start.");
        else if (url == null)
            RemoteStatus.Text = L.T("کامپیوتر به هیچ شبکه‌ای وصل نیست؛ آن را به مودم وصل کنید.", "This PC isn't connected to any network; connect it to your router.");
        else
            RemoteStatus.Text = DateTime.Now - RemoteService.LastSeen < TimeSpan.FromSeconds(10)
                ? L.T("گوشی وصل است ✓", "Phone connected ✓")
                : L.T("آماده است؛ کد را با دوربین گوشی اسکن کنید.", "Ready — scan the code with your phone's camera.");
        RemoteUrl.Text = url?.Split("/#")[0] ?? "";
        if (url != null && url != _remoteQrFor)
        {
            _remoteQrFor = url;
            RemoteQr.Source = QrCode.Encode(url).ToImage(Colors.Black, Colors.White);
        }
    }

    private void OnCopyRemoteUrl(object sender, RoutedEventArgs e)
    {
        if (RemoteService.Url is not { } url) return;
        try { Clipboard.SetText(url); _window.ShowToast(Controls.Glyphs.Phone, L.T("نشانی کپی شد؛ آن را در مرورگر گوشی باز کنید.", "Address copied; open it in your phone's browser.")); } catch { /* clipboard busy */ }
    }

    private void OnNewRemoteKey(object sender, RoutedEventArgs e)
    {
        RemoteService.RegenerateKey();
        _window.ShowToast(Controls.Glyphs.Phone, L.T("کد تازه ساخته شد؛ گوشی را دوباره با آن وصل کنید.", "New code created; pair your phone with it again."));
    }

    private void OnLibraryChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        bool wasOn = s.MediaRecognition, wasFa = s.PreferPersianTitles;
        s.MediaRecognition = RecognizeBox.IsChecked == true;
        s.PreferPersianTitles = PersianTitlesBox.IsChecked == true;
        s.TranslateOverviews = TranslateOverviewBox.IsChecked == true;
        SettingsService.Save();
        if (wasFa != s.PreferPersianTitles || wasOn != s.MediaRecognition)
        {
            Library.LibraryService.Refresh();
            _window.Vm.RefreshRecognition();
        }
        if (!wasOn && s.MediaRecognition) Library.LibraryService.Rescan();
    }

    private void OnTmdbChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var key = TmdbBox.Password.Trim();
        if (key == SettingsService.Current.TmdbApiKey) return;
        SettingsService.Current.TmdbApiKey = key;
        SettingsService.Save();
        TmdbStatus.Visibility = Visibility.Collapsed;
    }

    private async void OnTestTmdb(object sender, RoutedEventArgs e)
    {
        var key = TmdbBox.Password.Trim();
        TmdbStatus.Visibility = Visibility.Visible;
        if (key.Length == 0)
        {
            TmdbStatus.Foreground = (Brush)FindResource("TextDim");
            TmdbStatus.Text = L.T("کلید خالی است — بدون کلید هم شناسایی با IMDb، TVmaze و ویکی‌پدیا انجام می‌شود.", "The key is empty — recognition still works without it, using IMDb, TVmaze and Wikipedia.");
            return;
        }
        TestTmdbButton.IsEnabled = false;
        TmdbStatus.Foreground = (Brush)FindResource("TextDim");
        TmdbStatus.Text = L.T("در حال آزمایش با TMDB…", "Testing with TMDB…");
        try
        {
            var ok = await Library.MetadataService.TestTmdbKeyAsync(key);
            TmdbStatus.Foreground = (Brush)FindResource(ok == true ? "Success" : "Danger");
            TmdbStatus.Text = ok switch
            {
                true => L.T("✓ کلید معتبر است — شناسایی‌های بعدی از TMDB هم استفاده می‌کنند. برای به‌روز کردن موارد قبلی «پاک کردن و شناسایی دوباره» را بزنید.", "✓ Key accepted — new recognitions will use TMDB too. To update earlier ones, press “Clear and recognize again”."),
                false => L.T("✗ TMDB این کلید را نپذیرفت. «API Key» یا «API Read Access Token» را کامل کپی کنید.", "✗ TMDB didn't accept this key. Copy the whole “API Key” or “API Read Access Token”."),
                _ => L.T("✗ TMDB در دسترس نیست — اتصال اینترنت یا پراکسی (بخش شبکه) را بررسی کنید.", "✗ TMDB isn't reachable — check your internet connection or proxy (Network section)."),
            };
        }
        finally { TestTmdbButton.IsEnabled = true; }
    }

    private void OnOnlineSubsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Current.OnlineSubtitles = OnlineSubsBox.IsChecked == true;
        SettingsService.Current.AutoSyncSubtitles = AutoSyncBox.IsChecked == true;
        SettingsService.Save();
    }

    private void OnHearChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Current.SpeechEngine = HearLocal.IsChecked == true ? "local" : HearOnline.IsChecked == true ? "online" : "auto";
        SettingsService.Save();
        ShowPacks();
    }

    private void OnAddPack(object sender, RoutedEventArgs e) => _window.OpenSpeechPack();

    /// <summary>The language packs on this computer, each with its size and a way to remove it.</summary>
    private void ShowPacks()
    {
        HearHint.Text = SettingsService.Current.SpeechEngine switch
        {
            "local" => L.T("صدا از این کامپیوتر بیرون نمی‌رود؛ فقط متن برای ترجمه می‌رود.", "The sound never leaves this computer; only the text goes to the translator."),
            "online" => L.T("صدا به Groq (Whisper) یا Gemini فرستاده می‌شود و کلید رایگان آن‌ها لازم است؛ برای کانال زنده نیست.", "The sound is sent to Groq (Whisper) or Gemini, with your free key for them; not for live channels."),
            _ => L.T("اگر کلید Groq یا Gemini وارد کرده باشید، صدای فیلم به آن‌ها فرستاده می‌شود؛ وگرنه همین کامپیوتر گوش می‌دهد. کانال زنده همیشه روی همین کامپیوتر.", "With a Groq or Gemini key, a film's sound is sent there; otherwise this computer listens. Live channels are always heard on this computer."),
        };
        PackList.Children.Clear();
        AddPackButton.Visibility = NavaPlayer.Speech.SpeechEngine.Available ? Visibility.Visible : Visibility.Collapsed;
        foreach (var pack in NavaPlayer.Speech.SpeechPacks.Installed)
        {
            var row = new Grid { Margin = new Thickness(0, 4, 0, 4) };
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            string names = NavaPlayer.Speech.SpeechPacks.LanguagesOf(pack);
            row.Children.Add(new TextBlock
            {
                Text = names + L.T("، ", ", ") + Fa.Num(Math.Round(new System.IO.FileInfo(NavaPlayer.Speech.SpeechPacks.FileOf(pack)).Length / 1e6)) + L.T(" مگابایت", " MB"),
                TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
            });
            var remove = ToolWindow.Button(L.T("حذف", "Remove"), () =>
            {
                try { NavaPlayer.Speech.SpeechPacks.Remove(pack); }
                catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException) { _window.ShowToast(Controls.Glyphs.Warning, L.T("بستهٔ زبان حذف نشد: ", "The language pack could not be removed: ") + ex.Message, true); }
            });
            remove.Margin = default;
            System.Windows.Automation.AutomationProperties.SetName(remove, L.T("حذف ", "Remove ") + names);
            Grid.SetColumn(remove, 1);
            row.Children.Add(remove);
            PackList.Children.Add(row);
        }
    }

    private void OnLyricsChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        if (s.OnlineLyrics != (OnlineLyricsBox.IsChecked == true)) _window.Vm.SetOnlineLyrics(OnlineLyricsBox.IsChecked == true);
        if (s.TranslateLyrics != (TranslateLyricsBox.IsChecked == true)) _window.Vm.SetTranslateLyrics(TranslateLyricsBox.IsChecked == true);
    }

    private void OnSubdlChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var key = SubdlBox.Password.Trim();
        if (key == SettingsService.Current.SubdlApiKey) return;
        SettingsService.Current.SubdlApiKey = key;
        SettingsService.Save();
        SubdlStatus.Visibility = Visibility.Collapsed;
    }

    private async void OnTestSubdl(object sender, RoutedEventArgs e)
    {
        var key = SubdlBox.Password.Trim();
        SubdlStatus.Visibility = Visibility.Visible;
        SubdlStatus.Foreground = (Brush)FindResource("TextDim");
        if (key.Length == 0) { SubdlStatus.Text = L.T("کلید خالی است — بدون کلید، زیرنویس‌ها از OpenSubtitles، iSubtitles و YIFY گرفته می‌شوند.", "The key is empty — without it, subtitles come from OpenSubtitles, iSubtitles and YIFY."); return; }
        TestSubdlButton.IsEnabled = false;
        SubdlStatus.Text = L.T("در حال آزمایش با SubDL…", "Testing with SubDL…");
        try
        {
            var error = await SubtitleSearch.TestSubdlKeyAsync(key);
            SubdlStatus.Foreground = (Brush)FindResource(error == null ? "Success" : "Danger");
            SubdlStatus.Text = error == null ? L.T("✓ کلید معتبر است — از این پس SubDL هم جستجو می‌شود.", "✓ Key accepted — SubDL will be searched from now on.") : L.T("✗ SubDL پاسخ داد: ", "✗ SubDL replied: ") + error;
        }
        finally { TestSubdlButton.IsEnabled = true; }
    }

    private void OnSubSourceChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var key = SubSourceBox.Password.Trim();
        if (key == SettingsService.Current.SubSourceApiKey) return;
        SettingsService.Current.SubSourceApiKey = key;
        SettingsService.Save();
        SubSourceStatus.Visibility = Visibility.Collapsed;
    }

    private async void OnTestSubSource(object sender, RoutedEventArgs e)
    {
        var key = SubSourceBox.Password.Trim();
        SubSourceStatus.Visibility = Visibility.Visible;
        SubSourceStatus.Foreground = (Brush)FindResource("TextDim");
        if (key.Length == 0) { SubSourceStatus.Text = L.T("کلید خالی است — SubSource بدون کلید جستجو نمی‌شود.", "The key is empty — SubSource isn't searched without a key."); return; }
        TestSubSourceButton.IsEnabled = false;
        SubSourceStatus.Text = L.T("در حال آزمایش با SubSource…", "Testing with SubSource…");
        try
        {
            var error = await SubtitleSearch.TestSubSourceKeyAsync(key);
            SubSourceStatus.Foreground = (Brush)FindResource(error == null ? "Success" : "Danger");
            SubSourceStatus.Text = error == null ? L.T("✓ کلید معتبر است — از این پس SubSource هم جستجو می‌شود.", "✓ Key accepted — SubSource will be searched from now on.") : L.T("✗ SubSource پاسخ داد: ", "✗ SubSource replied: ") + error;
        }
        finally { TestSubSourceButton.IsEnabled = true; }
    }

    private static void ShowSiteAccount() { }
    private void OnSiteSignIn(object sender, RoutedEventArgs e) { }
    private void OnSiteSignOut(object sender, RoutedEventArgs e) { }

    private void OnClearLibrary(object sender, RoutedEventArgs e)
    {
        Library.MetadataService.ClearCache();
        Library.LibraryService.Refresh();
        Library.LibraryService.Rescan();
        _window.Vm.RefreshRecognition();
        UpdateLibraryCacheInfo();
        _window.ShowToast("\uE72C", L.T("اطلاعات پاک شد؛ فیلم‌ها و سریال‌ها دوباره شناسایی می‌شوند.", "Info cleared; movies and series will be recognized again."));
    }

    private void UpdateLibraryCacheInfo()
    {
        var (titles, bytes) = Library.MetadataService.CacheStats();
        LibraryCacheInfo.Text = titles == 0 ? L.T("هنوز چیزی ذخیره نشده است", "Nothing saved yet") : Fa.Digits(titles.ToString()) + L.T(" عنوان، ", " titles · ") + Fa.Size(bytes);
    }

    private void OnSoundChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var vm = _window.Vm;
        vm.DialogueBoost = DlgStrong.IsChecked == true ? "strong" : DlgMild.IsChecked == true ? "mild" : "off";
        vm.LoudnessMode = LoudNight.IsChecked == true ? "night" : LoudStandard.IsChecked == true ? "standard" : "off";
    }

    private void OnOpenScreenshots(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(AppPaths.ScreenshotsDir) { UseShellExecute = true });

    private void OnLangLost(object sender, RoutedEventArgs e) => OnLangChanged(sender, e);

    private void OnLangChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        s.AudioLanguages = AudioLangBox.Text.Trim();
        s.SubtitleLanguages = SubLangBox.Text.Trim();
        s.AutoLoadExternalSubtitles = AutoSubsBox.IsChecked == true;
        var mpv = _window.Vm.Mpv;
        mpv.SetString("alang", s.AudioLanguages);
        mpv.SetString("slang", s.SubtitleLanguages);
        mpv.SetString("sub-auto", s.AutoLoadExternalSubtitles ? "fuzzy" : "no");
        SettingsService.Save();
    }

    private void OnMpvSubSize(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (MpvSubValue == null) return;
        MpvSubValue.Text = Fa.Num(Math.Round(e.NewValue));
        if (_loading) return;
        SettingsService.Current.SubtitleFontSize = (int)Math.Round(e.NewValue);
        _window.Vm.Mpv.SetLong("sub-font-size", SettingsService.Current.SubtitleFontSize);
        SettingsService.Save();
    }

    private void OnYouTubeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        s.YouTubeExtensionEnabled = ExtBox.IsChecked == true;
        s.YouTubeUseCookies = CookiesBox.IsChecked == true;
        s.YouTubeAltSignIn = AltSignInBox.IsChecked == true;
        s.SponsorBlock = SponsorBox.IsChecked == true;
        if (!s.YouTubeUseCookies) YouTubeCookies.Clear();
        SettingsService.Save();
    }

    private async void OnClearYouTube(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(_window, L.T("همهٔ داده‌های یوتیوب (ورود به حساب، کوکی‌ها و حافظهٔ مرورگر داخلی) پاک شود؟", "Clear all YouTube data (sign-in, cookies and the built-in browser's cache)?"),
            L.T("نوا پلیر", "Nava Player"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, L.BoxOptions);
        if (r != MessageBoxResult.Yes) return;
        try
        {
            YouTubeCookies.Clear();
            await File.WriteAllTextAsync(Path.Combine(AppPaths.DataDir, "clear-webview.flag"), "1");
            _window.ShowToast("\uE74D", L.T("داده‌های یوتیوب در اجرای بعدی برنامه پاک می‌شوند", "YouTube data will be cleared the next time the app starts"));
        }
        catch (Exception ex) { _window.ShowToast("\uE783", ex.Message, true); }
    }

    private void OnProxyChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = SettingsService.Current;
        s.ProxyMode = ProxyNone.IsChecked == true ? "none" : ProxyCustom.IsChecked == true ? "custom" : "system";
        s.BypassDomesticProxy = DomesticBox.IsChecked == true;
        ProxyBox.Visibility = s.ProxyMode == "custom" ? Visibility.Visible : Visibility.Collapsed;
        DomesticRow.Visibility = s.ProxyMode == "none" ? Visibility.Collapsed : Visibility.Visible;
        SettingsService.Save();
    }

    private void OnProxyLost(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Current.ProxyUrl = ProxyBox.Text.Trim();
        SettingsService.Save();
    }

    private void OnNetworkChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        SettingsService.Current.AutoUpdateYtDlp = AutoUpdateBox.IsChecked == true;
        SettingsService.Save();
    }

    private AppUpdate? _available;

    private async void OnCheckAppUpdate(object sender, RoutedEventArgs e)
    {
        CheckAppUpdate.IsEnabled = false;
        _available = null;
        DownloadSetup.Visibility = DownloadPortable.Visibility = Visibility.Collapsed;
        AppUpdateStatus.Text = L.T("در حال بررسی نسخه‌های نوا…", "Checking for Nava updates…");
        try { ShowAppUpdate(await AppUpdate.CheckAsync()); }
        catch (Exception)
        {
            AppUpdateStatus.Text = L.T("بررسی انجام نشد. دوباره تلاش کنید یا صفحهٔ نسخه‌ها را در GitHub ببینید.",
                "Could not check for updates. Try again or open GitHub releases.");
        }
        finally { CheckAppUpdate.IsEnabled = true; }
    }

    internal void ShowAppUpdate(AppUpdate release)
    {
        _available = release.Version > AppUpdate.Current ? release : null;
        DownloadSetup.Visibility = _available?.Installer != null ? Visibility.Visible : Visibility.Collapsed;
        DownloadPortable.Visibility = _available?.Portable != null ? Visibility.Visible : Visibility.Collapsed;
        // Installed copies update in place; a portable copy gets the verified ZIP. Without a published checksum,
        // the file is only offered in the browser.
        bool installInPlace = _available?.Installer is { Verifiable: true } && AppUpdate.IsInstalled;
        DownloadSetup.Content = installInPlace ? L.T("نصب به‌روزرسانی", "Install update") : L.T("دانلود نسخهٔ نصبی", "Download installer");
        DownloadSetup.Style = (Style)FindResource(installInPlace || !AppUpdate.IsInstalled && _available?.Portable == null ? "PrimaryButton" : "SecondaryButton");
        DownloadPortable.Style = (Style)FindResource(!AppUpdate.IsInstalled && _available?.Portable != null ? "PrimaryButton" : "SecondaryButton");
        AppUpdateStatus.Text = _available == null
            ? L.T("نسخهٔ جدیدتری منتشر نشده است.", "No newer release is available.")
            : release.Installer == null && release.Portable == null
                ? L.T($"نسخهٔ {release.Version} منتشر شده است. صفحهٔ نسخه‌ها را در GitHub ببینید.", $"Version {release.Version} is available. See GitHub releases.")
                : installInPlace
                    ? L.T($"نسخهٔ {release.Version} آماده است. «نصب به‌روزرسانی» آن را دانلود و بررسی می‌کند، نوا را می‌بندد، نصب می‌کند و دوباره باز می‌کند.",
                        $"Version {release.Version} is available. “Install update” downloads and verifies it, closes Nava, installs it and reopens Nava.")
                    : L.T($"نسخهٔ {release.Version} آماده است. فایل دانلود و بررسی می‌شود؛ پیش از جایگزینی فایل‌ها نوا را ببندید.",
                        $"Version {release.Version} is available. The file is downloaded and verified; close Nava before replacing files.");
    }

    private CancellationTokenSource? _updateCts;

    private async void OnUpdatePackage(object sender, RoutedEventArgs e)
    {
        var package = sender == DownloadSetup ? _available?.Installer : _available?.Portable;
        if (package == null || _updateCts != null) return;
        if (!package.Verifiable)
        {
            // Older release without a published checksum: the browser is the only safe route.
            try { Process.Start(new ProcessStartInfo(package.Url) { UseShellExecute = true }); }
            catch (Exception) { AppUpdateStatus.Text = L.T("مرورگر باز نشد.", "Could not open the browser."); }
            return;
        }

        using var cts = _updateCts = new CancellationTokenSource();
        DownloadSetup.IsEnabled = DownloadPortable.IsEnabled = CheckAppUpdate.IsEnabled = false;
        CancelUpdate.Visibility = UpdateProgress.Visibility = Visibility.Visible;
        UpdateProgressScale.ScaleX = 0;
        AppUpdateStatus.Text = L.T("در حال دانلود…", "Downloading…");
        int lastPercent = -1;
        var progress = new Progress<double>(f =>
        {
            UpdateProgressScale.ScaleX = Math.Clamp(f, 0, 1);
            int percent = (int)(f * 100);
            if (percent / 5 != lastPercent / 5)
            {
                lastPercent = percent;
                AppUpdateStatus.Text = L.T($"در حال دانلود… {Fa.Num(percent)}٪", $"Downloading… {percent}%");
            }
        });
        try
        {
            string file = await AppUpdate.DownloadAsync(package, progress, cts.Token);
            if (package.IsProgram && AppUpdate.IsInstalled)
            {
                AppUpdateStatus.Text = L.T("فایل تأیید شد. نوا بسته می‌شود تا به‌روزرسانی نصب شود…", "Verified. Nava is closing to install the update…");
                SettingsService.SaveNow();
                try { AppUpdate.StartInstaller(file); }
                catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
                {
                    AppUpdateStatus.Text = L.T("نصب لغو شد (اجازهٔ ویندوز داده نشد).", "Installation was cancelled (Windows permission was declined).");
                    return;
                }
                await Task.Delay(400);
                Window.GetWindow(this)?.Close();
                Application.Current.Shutdown();
                return;
            }
            AppUpdateStatus.Text = package.IsProgram
                ? L.T("نصب‌کننده دانلود و تأیید شد. آن را اجرا کنید؛ نصب‌کننده نوا را می‌بندد.", "The installer was downloaded and verified. Run it; it closes Nava for you.")
                : L.T("فایل ZIP دانلود و تأیید شد. نوا را ببندید و محتوای آن را جایگزین پوشهٔ قبلی کنید.", "The ZIP was downloaded and verified. Close Nava and unpack it over the old folder.");
            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn("update: could not show the download: " + ex.Message); }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            AppUpdateStatus.Text = L.T("دانلود لغو شد.", "Download cancelled.");
        }
        catch (InvalidDataException ex)
        {
            Log.Warn("update: rejected: " + ex.Message);
            AppUpdateStatus.Text = L.T("فایل دانلودشده با نسخهٔ منتشرشده یکی نبود و پاک شد. چیزی نصب نشد؛ بعداً دوباره امتحان کنید.",
                "The downloaded file didn't match the published release and was deleted. Nothing was installed; please try again later.");
        }
        catch (Exception ex)
        {
            Log.Warn("update: download failed: " + ex.GetType().Name + ": " + ex.Message);
            AppUpdateStatus.Text = L.T("دانلود انجام نشد. اینترنت را بررسی کنید و دوباره تلاش کنید.", "The download failed. Check the internet and try again.");
        }
        finally
        {
            _updateCts = null;
            DownloadSetup.IsEnabled = DownloadPortable.IsEnabled = CheckAppUpdate.IsEnabled = true;
            CancelUpdate.Visibility = UpdateProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void OnCancelUpdate(object sender, RoutedEventArgs e) => _updateCts?.Cancel();

    private void OnOpenRelease(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(AppUpdate.Releases) { UseShellExecute = true }); }
        catch (Exception) { AppUpdateStatus.Text = L.T("مرورگر باز نشد.", "Could not open the browser."); }
    }

    private async void OnUpdateYtDlp(object sender, RoutedEventArgs e)
    {
        UpdateYtDlpButton.IsEnabled = false;
        YtDlpVersion.Text = L.T("در حال به‌روزرسانی…", "Updating…");
        var r = await YtDlpService.UpdateAsync(force: true);
        UpdateYtDlpButton.IsEnabled = true;
        await LoadToolStatusAsync();
        if (!string.IsNullOrWhiteSpace(r)) _window.ShowToast("\uE895", r.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? r);
    }

    private void OnRegister(object sender, RoutedEventArgs e)
    {
        try
        {
            FileAssociation.Register();
            AssocStatus.Text = L.T("✓ ثبت شد. حالا در تنظیمات ویندوز «Nava Player» را پیش‌فرض کنید.", "✓ Registered. Now make “Nava Player” the default in Windows Settings.");
            FileAssociation.OpenDefaultAppsSettings();
        }
        catch (Exception ex) { _window.ShowToast("\uE783", ex.Message, true); }
    }

    private void OnDefaultApps(object sender, RoutedEventArgs e) => FileAssociation.OpenDefaultAppsSettings();

    private void OnUnregister(object sender, RoutedEventArgs e)
    {
        FileAssociation.Unregister();
        AssocStatus.Text = L.T("ثبت حذف شد.", "Unregistered.");
    }

    /// <summary>The URL the last Report a problem opened (the checks read it instead of a browser opening).</summary>
    internal static string? LastReportUrl { get; private set; }

    private void OnReportProblem(object sender, RoutedEventArgs e)
    {
        var system = ProblemReport.SystemLine(Environment.OSVersion.Version,
            System.Runtime.InteropServices.RuntimeInformation.OSArchitecture, GpuInfo.RenderAdapterName());
        var url = ProblemReport.FormUrl(AppUpdate.Current.ToString(), AppUpdate.IsInstalled, system);
        LastReportUrl = url;
        // the log's last lines go to the clipboard, so they can be pasted into the form's Log box after reading them
        var tail = ProblemReport.LogTail(Log.LogFile);
        bool copied = false;
        if (!MainWindow.IsTestMode && tail.Length > 0)
        {
            try { Clipboard.SetText(tail); copied = true; }
            catch (System.Runtime.InteropServices.ExternalException) { /* clipboard busy: the Logs folder button still works */ }
        }
        ReportStatus.Text = copied
            ? L.T("فرم در مرورگر باز شد. آخرین خطوط گزارش (بدون نشانی‌ها و کلیدها) کپی شد؛ پس از خواندن، آن را در بخش Log جای‌گذاری کنید.",
                  "The form opened in your browser. The log's last lines (without addresses or keys) are copied: read them, then paste them into the Log box.")
            : L.T("فرم در مرورگر باز شد.", "The form opened in your browser.");
        ReportStatus.Visibility = Visibility.Visible;
        if (MainWindow.IsTestMode) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn("report form not opened: " + ex.GetType().Name); ReportStatus.Text = url; }
    }

    private void OnOpenLogs(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(Path.GetDirectoryName(Log.LogFile)!) { UseShellExecute = true });

    private void OnOpenData(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(AppPaths.DataDir) { UseShellExecute = true });

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        WebLinks.Open(e.Uri.AbsoluteUri);
        e.Handled = true;
    }
}
