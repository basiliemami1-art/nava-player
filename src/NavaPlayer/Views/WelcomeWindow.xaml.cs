using System.Windows;
using System.Windows.Input;
using System.Windows.Navigation;
using NavaPlayer.Services;
using NavaPlayer.Translation;

namespace NavaPlayer.Views;

/// <summary>
/// Shown once, on a new installation (or after unreadable settings were set aside): interface language,
/// the three online features (all off until the user turns them on) and an optional Gemini key.
/// </summary>
public partial class WelcomeWindow : Window
{
    private readonly MainWindow? _main;

    public WelcomeWindow(MainWindow? main)
    {
        InitializeComponent();
        _main = main;
        var s = SettingsService.Current;
        (L.En ? EnglishButton : PersianButton).IsChecked = true;
        TranslateBox.IsChecked = s.TranslateEnabled;
        OnlineSubsBox.IsChecked = s.OnlineSubtitles;
        RecognizeBox.IsChecked = s.MediaRecognition;
        Loaded += (_, _) =>
        {
            ThemeService.ApplyWindowFrame(this, false);
            StartButton.Focus();
        };
    }

    /// <summary>The language the user picked, "en" or "fa".</summary>
    public string ChosenLanguage => EnglishButton.IsChecked == true ? "en" : "fa";

    public static void ShowFor(MainWindow owner)
    {
        if (owner.OwnedWindows.OfType<WelcomeWindow>().Any()) return;
        try { new WelcomeWindow(owner) { Owner = owner }.ShowDialog(); }
        catch (Exception ex) { Log.Error("welcome window failed", ex); }
    }

    private void OnLanguagePicked(object sender, RoutedEventArgs e)
    {
        if (RestartHint == null) return; // during InitializeComponent
        RestartHint.Visibility = ChosenLanguage != L.Code ? Visibility.Visible : Visibility.Collapsed;
        StartButton.Content = ChosenLanguage != L.Code
            ? (ChosenLanguage == "en" ? "Get started (reopens)" : "شروع (دوباره باز می‌شود)")
            : L.T("شروع", "Get started");
    }

    /// <summary>Applies the choices. Returns true when the interface language changed (Nava must reopen).</summary>
    public bool Apply()
    {
        var s = SettingsService.Current;
        bool recognitionWasOn = s.MediaRecognition;
        s.TranslateEnabled = TranslateBox.IsChecked == true;
        s.OnlineSubtitles = OnlineSubsBox.IsChecked == true;
        s.MediaRecognition = RecognizeBox.IsChecked == true;
        var key = KeyBox.Password.Trim();
        if (key.Length > 0)
        {
            s.GeminiApiKey = key;
            ModelCatalog.KeyChanged();
            TextEngine.Helium.BlockedUntil = default;
            s.TranslateEngine = "gemini";
        }
        bool languageChanged = ChosenLanguage != L.Code;
        s.UiLanguage = ChosenLanguage;
        SettingsService.Save();
        SettingsService.SaveNow(); // written at once: a restart or a crash must not ask again
        if (s.MediaRecognition && !recognitionWasOn)
        {
            Library.LibraryService.Refresh();
            _main?.Vm.RefreshRecognition();
            Library.LibraryService.Rescan();
        }
        return languageChanged;
    }

    private void OnStart(object sender, RoutedEventArgs e)
    {
        bool restart = Apply();
        Close();
        if (restart) App.Restart();
    }

    private void OnSkip(object sender, RoutedEventArgs e)
    {
        // Keep everything off, but remember that the welcome was seen.
        SettingsService.Save();
        SettingsService.SaveNow();
        Close();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { OnSkip(sender, e); e.Handled = true; }
    }

    private void OnLink(object sender, RequestNavigateEventArgs e)
    {
        WebLinks.Open(e.Uri.AbsoluteUri);
        e.Handled = true;
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is System.Windows.Controls.Border or System.Windows.Controls.StackPanel or System.Windows.Controls.Grid)
            try { DragMove(); } catch (InvalidOperationException) { }
    }
}
