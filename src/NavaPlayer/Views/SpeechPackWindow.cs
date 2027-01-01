using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using NavaPlayer.Playback;
using NavaPlayer.Services;
using NavaPlayer.Speech;

namespace NavaPlayer.Views;

/// <summary>
/// Subtitles from the sound: which language is spoken, and the pack that understands it. Says what is fetched, from
/// where and how large it is before anything is; one button fetches it and starts.
/// </summary>
public sealed class SpeechPackWindow : Window
{
    private readonly PlayerViewModel _vm;
    private readonly ComboBox _spoken = new() { MinHeight = 36, MaxDropDownHeight = 340 };
    private readonly TextBlock _about = ToolWindow.Dim("");
    private readonly TextBlock _source = ToolWindow.Dim("");
    private readonly ProgressBar _bar = ToolWindow.Bar(new Thickness(0, 16, 0, 0));
    private readonly TextBlock _status = ToolWindow.Dim("");
    private readonly Button _go, _close;
    private CancellationTokenSource? _fetching;

    public SpeechPackWindow(MainWindow owner, string? language)
    {
        _vm = owner.Vm;
        ToolWindow.Theme(this, owner, L.T("زیرنویس از روی صدا", "Subtitles from the sound"), 540, 400);
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 22) };
        Content = panel;

        var intro = new TextBlock
        {
            Text = L.T("نوا به صدا گوش می‌دهد، آن را می‌نویسد و ترجمه می‌کند؛ برای فیلم، کلیپ و کانال زنده‌ای که زیرنویس ندارد.",
                       "Nava listens, writes down what is said and translates it: for films, clips and live channels without subtitles."),
            FontSize = 15, LineHeight = 24, TextWrapping = TextWrapping.Wrap,
        };
        panel.Children.Add(intro);
        var privacy = ToolWindow.Dim(L.T("شنیدن روی همین کامپیوتر انجام می‌شود و صدا جایی فرستاده نمی‌شود؛ فقط متن، مثل هر زیرنویس دیگری، برای ترجمه می‌رود.",
                                         "The listening happens on this computer and the sound is sent nowhere; only the text goes to the translator, as with any subtitle."));
        privacy.Margin = new Thickness(0, 6, 0, 18);
        privacy.LineHeight = 21;
        panel.Children.Add(privacy);

        var label = new TextBlock { Text = L.T("در این پخش به چه زبانی صحبت می‌شود؟", "Which language is spoken here?"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 7) };
        panel.Children.Add(label);
        AutomationProperties.SetLabeledBy(_spoken, label);
        panel.Children.Add(_spoken);
        _about.Margin = new Thickness(0, 12, 0, 0);
        panel.Children.Add(_about);
        _source.Margin = new Thickness(0, 4, 0, 0);
        _source.FontSize = 12.5;
        panel.Children.Add(_source);
        AutomationProperties.SetName(_bar, L.T("پیشرفت دریافت", "Download progress"));
        panel.Children.Add(_bar);
        _status.Margin = new Thickness(0, 10, 0, 0);
        _status.Visibility = Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        panel.Children.Add(_status);

        var buttons = new WrapPanel { Margin = new Thickness(0, 20, 0, 0) };
        _go = ToolWindow.Button("", () => _ = GoAsync(), primary: true);
        _go.IsDefault = true;
        _close = ToolWindow.Button(L.T("بستن", "Close"), () => { if (_fetching != null) _fetching.Cancel(); else Close(); });
        buttons.Children.Add(_go);
        buttons.Children.Add(_close);
        panel.Children.Add(buttons);

        Fill(language ?? _vm.SpokenLanguage);
        _spoken.SelectionChanged += (_, _) => Describe();
        Describe();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape && !_spoken.IsDropDownOpen) { e.Handled = true; if (_fetching == null) Close(); } };
        Loaded += (_, _) => { if (language == null) _spoken.Focus(); else _go.Focus(); };
        Closed += (_, _) => _fetching?.Cancel();
    }

    private void Fill(string? language)
    {
        _spoken.Items.Clear();
        if (SpeechPacks.Installed.Count > 0) _spoken.Items.Add(new ComboBoxItem { Content = L.T("خودکار (نوا تشخیص می‌دهد)", "Automatic (Nava finds out)"), Tag = null });
        foreach (var code in SpeechPacks.Languages)
            _spoken.Items.Add(new ComboBoxItem
            {
                Content = SpeechPacks.NameOf(code) + (SpeechPacks.InstalledFor(code) != null ? L.T(" (نصب شده)", " (installed)") : ""),
                Tag = code,
            });
        _spoken.SelectedItem = _spoken.Items.Cast<ComboBoxItem>().FirstOrDefault(i => language != null && (string?)i.Tag == language) ?? _spoken.Items[0];
    }

    private string? Chosen => (_spoken.SelectedItem as ComboBoxItem)?.Tag as string;
    private SpeechPack? ToFetch => Chosen is { } code && SpeechPacks.InstalledFor(code) == null ? SpeechPacks.For(code) : null;
    private static string Mb(long bytes) => Fa.Num(Math.Max(1, Math.Round(bytes / 1e6))) + L.T(" مگابایت", " MB");

    private void Describe()
    {
        bool playing = _vm.CanHear;
        if (ToFetch is { } pack)
        {
            string size = Mb(SpeechPacks.ToFetch(pack));
            _about.Text = pack.Languages.Length > 1
                ? L.T($"بستهٔ این زبان یک بار دریافت می‌شود ({size}) و این زبان‌ها را می‌فهمد: {SpeechPacks.LanguagesOf(pack)}.", $"Its language pack is downloaded once ({size}) and understands: {SpeechPacks.LanguagesOf(pack)}.")
                : L.T($"بستهٔ این زبان یک بار دریافت می‌شود ({size}).", $"Its language pack is downloaded once ({size}).");
            _source.Inlines.Clear();
            _source.Inlines.Add(new Run(L.T("منبع: ", "Source: ")));
            var link = new Hyperlink(new Run("TelegramMessenger/TinyASR")) { Focusable = true };
            link.SetResourceReference(TextElement.ForegroundProperty, "AccentInk");
            link.Click += (_, _) => WebLinks.Open(SpeechPacks.Page);
            _source.Inlines.Add(link);
            _source.Inlines.Add(new Run(L.T(" در Hugging Face، رایگان با مجوز Apache 2.0", " on Hugging Face, free under the Apache 2.0 licence")));
            _source.Visibility = Visibility.Visible;
            _go.Content = playing ? L.T("دریافت و شروع", "Download and start") : L.T("دریافت", "Download");
        }
        else
        {
            _about.Text = Chosen == null
                ? L.T("زبان‌های نصب‌شده: ", "Installed languages: ") + string.Join(L.T("، ", ", "), SpeechPacks.Installed.SelectMany(p => p.Languages).Distinct().Select(SpeechPacks.NameOf)) + "."
                : L.T("بستهٔ این زبان نصب است.", "The pack of this language is installed.");
            _source.Visibility = Visibility.Collapsed;
            _go.Content = L.T("شروع", "Start");
        }
        _go.IsEnabled = ToFetch != null || playing;
    }

    private void Say(string text, bool error = false)
    {
        _status.Text = text;
        _status.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _status.SetResourceReference(TextBlock.ForegroundProperty, error ? "Danger" : "TextDim");
    }

    private async Task GoAsync()
    {
        if (_fetching != null) return;
        string? language = Chosen;
        if (ToFetch is { } pack)
        {
            _fetching = new CancellationTokenSource();
            _go.IsEnabled = _spoken.IsEnabled = false;
            _close.Content = L.T("لغو", "Cancel");
            _bar.Value = 0;
            _bar.Visibility = Visibility.Visible;
            string size = Mb(SpeechPacks.ToFetch(pack));
            void Progress(double p) { _bar.Value = p; Say(L.T($"در حال دریافت… {Fa.Percent(p)} از {size}", $"Downloading… {Fa.Percent(p)} of {size}")); }
            Progress(0);
            bool done = false;
            try
            {
                await SpeechPacks.InstallAsync(pack, new Progress<double>(p => { if (_fetching != null) Progress(p); }), _fetching.Token);
                done = true;
            }
            catch (OperationCanceledException) { Say(L.T("دریافت لغو شد.", "The download was cancelled.")); }
            catch (Exception ex)
            {
                Log.Warn("speech pack: " + ex.Message);
                Say(L.T("دریافت نشد: ", "Could not download: ") + Reason(ex) + L.T(" دوباره امتحان کنید.", " Try again."), error: true);
            }
            _fetching.Dispose();
            _fetching = null;
            _bar.Visibility = Visibility.Collapsed;
            _close.Content = L.T("بستن", "Close");
            _spoken.IsEnabled = true;
            if (!done) { Describe(); return; }
            if (!_vm.CanHear)
            {
                Fill(language);
                Describe();
                Say(L.T($"{SpeechPacks.NameOf(language)} آماده است. هنگام پخش فیلم یا کانالی که زیرنویس ندارد، کلید C را بزنید.", $"{SpeechPacks.NameOf(language)} is ready. Press C while a film or channel without subtitles plays."));
                return;
            }
        }
        if (!IsLoaded) return; // closed meanwhile
        _vm.SpeakIn(language);
        Close();
    }

    /// <summary>For the test hook: chooses a language and presses the button.</summary>
    internal void TestGo(string? language)
    {
        if (language != null) _spoken.SelectedItem = _spoken.Items.Cast<ComboBoxItem>().First(i => (string?)i.Tag == language);
        _ = GoAsync();
    }

    internal string TestState => $"{(_spoken.SelectedItem as ComboBoxItem)?.Content} / {_about.Text} / {_go.Content} / {_status.Text}";

    private static string Reason(Exception ex) => ex switch
    {
        System.Net.Http.HttpRequestException { StatusCode: { } code } => L.T($"سرور پاسخ {Fa.Digits(((int)code).ToString())} داد.", $"the server answered {(int)code}."),
        System.Net.Http.HttpRequestException => L.T("به huggingface.co دسترسی نیست.", "huggingface.co can't be reached."),
        System.IO.IOException io when (io.HResult & 0xFFFF) is 112 or 39 => L.T("دیسک پر است.", "the disk is full."),
        _ => ex.Message.TrimEnd('.') + ".",
    };
}
