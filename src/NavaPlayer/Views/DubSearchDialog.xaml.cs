using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NavaPlayer.Dubbing;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>
/// Persian dubs of the playing film found online (or a link or file the viewer gives): the viewer
/// picks one, sees how big it is and agrees, then its Persian sound is taken out, synced to this
/// video and put on.
/// </summary>
public partial class DubSearchDialog : Window
{
    public sealed record Row(DubCandidate C, string Site, string Name, string Meta, Brush Badge);

    private readonly PlayerViewModel _vm;
    private readonly SubtitleQuery _base;
    private CancellationTokenSource? _cts;
    private bool _busy;
    private static readonly string OwnCopyHint = L.T("لینک مستقیم یا فایلِ نسخهٔ دوبلهٔ همین فیلم را بدهید؛ فقط صدایش برداشته و با همین ویدیو هم‌زمان می‌شود.", "Give a direct link or a file of a dubbed copy of this same film; only its audio is taken and synced to this video.");
    private bool _working; // a dub is being made: nothing else starts
    private (string Source, IReadOnlyDictionary<string, string>? Headers, string Label, bool Whole, bool AudioFile)? _pending;
    private List<Row> _all = new();

    public DubSearchDialog(PlayerViewModel vm, SubtitleQuery query)
    {
        InitializeComponent();
        _vm = vm;
        _base = query;
        VideoName.Text = query.ReleaseName ?? vm.Title;
        TitleBox.Text = query.Title;
        YearBox.Text = query.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
        SeasonBox.Text = query.Season?.ToString(CultureInfo.InvariantCulture) ?? "";
        EpisodeBox.Text = query.Episode?.ToString(CultureInfo.InvariantCulture) ?? "";
        // the viewer's own copy only: a direct link or a file
        QueryRow.Visibility = ResultsBox.Visibility = WholeBox.Visibility = SiteSignInButton.Visibility = ApplyButton.Visibility = Visibility.Collapsed;
        OwnRow.Margin = new Thickness(0, 14, 0, 0);
        Status.Text = OwnCopyHint;
        Loaded += (_, _) => LinkBox.Focus();
        Closing += (_, e) =>
        {
            // the work stops with the window (nothing half-made is left behind)
            if (_working && _cts != null) _cts.Cancel();
        };
    }

    private SubtitleQuery Query() => _base with
    {
        Title = TitleBox.Text.Trim(),
        Year = int.TryParse(YearBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y > 1880 ? y : null,
        Season = int.TryParse(SeasonBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : null,
        Episode = int.TryParse(EpisodeBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var e) && e > 0 ? e : null,
        ImdbId = TitleBox.Text.Trim() == _base.Title ? _base.ImdbId : null,
    };

    private Task SearchAsync() => Task.CompletedTask;

    private List<string> _notes = new();

    /// <summary>
    /// The copies whose sound comes alone (and those that might, but cannot be reached from here, with
    /// the reason); the others only when the viewer asks for them.
    /// </summary>
    private void ShowRows()
    {
        bool whole = WholeBox.IsChecked == true;
        var rows = _all.Where(r => whole || r.C.AudioOnly || (r.C.Blocked != null && !(r.C.FileName + "|" + r.C.Url.Split('?')[0]).Contains(".mkv", StringComparison.OrdinalIgnoreCase))).ToList();
        int hidden = _all.Count - rows.Count;
        List.ItemsSource = rows;
        if (rows.Count > 0) List.SelectedIndex = 0;
        Status.Text = (rows.Count == 0
                ? (hidden > 0
                    ? Fa.Digits(hidden.ToString()) + L.T(" نسخهٔ دوبله پیدا شد، ولی صدای هیچ‌کدام جدا از تصویرش دریافت‌شدنی نیست (باید کل فیلم دریافت شود؛ اگر می‌خواهید، گزینهٔ پایین فهرست را روشن کنید).", " dubbed copies found, but none has audio that can be downloaded apart from its picture (the whole film would be needed; if you want that, turn on the option below the list).")
                    : L.T("نسخهٔ دوبلهٔ فارسی پیدا نشد. نام انگلیسی را امتحان کنید؛ یا لینک یا فایل دوبله را پایین بدهید.", "No dubbed copy found. Try the English name, or give a dub link or file below."))
                : rows.All(r => r.C.Blocked != null)
                    ? Fa.Digits(rows.Count.ToString()) + L.T(" نسخهٔ دوبله پیدا شد، ولی سرورشان از اینجا باز نمی‌شود", " dubbed copies found, but their servers don't open from here")
                : Fa.Digits(rows.Count(r => r.C.Blocked == null).ToString()) + L.T(" نسخهٔ دوبله — فقط صدای فارسی‌شان دریافت می‌شود؛ کیفیت را خودتان انتخاب کنید", " dubbed copies — only their audio is downloaded; choose the quality yourself")
                    + (hidden > 0 && !whole ? " (" + Fa.Digits(hidden.ToString()) + L.T(" نسخهٔ دیگر فقط با دریافت کل فیلم)", " more copies only by downloading the whole film)") : ""))
            + (_notes.Count > 0 ? " — " + string.Join(L.T("، ", ", "), _notes) : "");
    }

    private void OnWhole(object sender, RoutedEventArgs e) => ShowRows();

    /// <summary>"۵۵ تا ۱۳۰ مگابایت": what the sound of a copy of this size usually comes to.</summary>
    private static string AudioEstimate(long size) => Fa.Size((long)(size * 0.04)) + L.T(" تا ", " to ") + Fa.Size((long)(size * 0.14));

    private static Row ToRow(DubCandidate c)
    {
        var meta = new List<string>();
        if (c.Quality.Length > 0) meta.Add(c.Quality);
        if (c.Blocked != null) meta.Add(L.T("باز نمی‌شود: ", "Doesn't open: ") + c.Blocked);
        else if (c.AudioFile) meta.Add(L.T("فایل صدای دوبله", "Dub audio file") + (c.Size is long a ? ": " + Fa.Size(a) : "") + L.T(" — بدون تصویر", " — no picture"));
        else if (c.AudioOnly) meta.Add(c.Size is long s ? L.T("فقط صدا: حدود ", "Audio only: about ") + AudioEstimate(s) + L.T(" (فایل کامل ", " (whole file ") + Fa.Size(s) + ")" : L.T("فقط صدا دریافت می‌شود", "Only the audio is downloaded"));
        else meta.Add((c.Size is long n ? Fa.Size(n) : L.T("حجم نامعلوم", "Size unknown")) + L.T(" — فقط با دریافت کل فیلم", " — only by downloading the whole film"));
        if (c.Episode != null) meta.Add(L.T("فصل ", "Season ") + Fa.Digits((c.Season ?? 1).ToString()) + L.T(" قسمت ", " episode ") + Fa.Digits(c.Episode.Value.ToString()));
        if (c.Censored) meta.Add(L.T("سانسورشده — برش‌ها جبران می‌شوند", "Censored — the cuts are compensated"));
        var color = Color.FromRgb(0x3A, 0x6E, 0xD8);
        var site = c.Site;
        // the site's own words for the version when it has them («نسخه دوبله فارسی سورن»), with the file's name
        var name = c.Note is { Length: > 0 } note ? note + (c.FileName.Length > 0 ? "  ·  " + c.FileName : "") : c.FileName;
        return new Row(c, site, name, Fa.Join(meta), new SolidColorBrush(color));
    }

    // ------------------------------------------------------------ asking first

    private void Ask(string source, IReadOnlyDictionary<string, string>? headers, string label, string what, long? size, bool audioOnly, string? why = null, bool audioFile = false)
    {
        _pending = (source, headers, label, !audioOnly && !audioFile, audioFile);
        ConfirmText.Text = audioFile
            ? what + L.T(" — فایل صدای دوبله است، بدون تصویر", " — it's a dub audio file, without picture") + (size is long f ? " (" + Fa.Size(f) + ")" : L.T(" (حجمش را سرور نگفت)", " (the server didn't give its size)")) + L.T("؛ دریافت و با همین ویدیو هم‌زمان می‌شود. ادامه می‌دهید؟", "; it'll be downloaded and synced to this video. Continue?")
            : audioOnly
            ? what + L.T(" — فقط صدای فارسی‌اش دریافت می‌شود، نه تصویرش", " — only its audio is downloaded, not its picture") + (size is long s ? L.T(" (حدود ", " (about ") + AudioEstimate(s) + L.T(" از فایل ", " out of the file's ") + Fa.Size(s) + ")" : "") + L.T("، و با همین ویدیو هم‌زمان می‌شود. ادامه می‌دهید؟", ", and synced to this video. Continue?")
            : (why != null ? why + L.T("؛ ", "; ") : "") + what + L.T(" فقط با دریافت کل فیلم ممکن است — ", " is only possible by downloading the whole film — ") + (size is long n ? Fa.Size(n) : L.T("حجمش نامعلوم", "size unknown"))
              + L.T(". فیلم روی دیسک نگه داشته نمی‌شود؛ فقط صدای فارسی‌اش می‌ماند. کل فیلم دریافت شود؟", ". The film isn't kept on disk; only its audio stays. Download the whole film?");
        ConfirmYes.Content = audioOnly || audioFile ? L.T("بله، صدا دریافت شود", "Yes, download the audio") : L.T("بله، کل فیلم دریافت شود", "Yes, download the whole film");
        ConfirmBar.Visibility = Visibility.Visible;
        WorkBar.Visibility = Visibility.Collapsed;
        ConfirmYes.Focus();
    }

    private void HideConfirm()
    {
        _pending = null;
        ConfirmBar.Visibility = Visibility.Collapsed;
    }

    private void AskSelected()
    {
        if (_busy || List.SelectedItem is not Row row) return;
        var c = row.C;
        if (c.Blocked != null)
        {
            Status.Text = L.T("«", "“") + row.Name + L.T("» از ", "” from ") + row.Site + L.T(" باز نمی‌شود: ", " doesn't open: ") + c.Blocked + (c.Blocked == DubFinder.IranOnly ? L.T(". VPN را خاموش کنید (یا این سایت را در VPN استثنا کنید) و دوباره جستجو کنید.", ". Turn off the VPN (or exclude this site from the VPN) and search again.") : ".");
            return;
        }
        Ask(c.Url, c.Headers, (c.Site + " " + c.Quality).Trim(), L.T("«", "“") + row.Name + L.T("» از ", "” from ") + row.Site, c.Size, c.AudioOnly, audioFile: c.AudioFile);
    }

    private async Task AskLinkAsync()
    {
        if (_busy) return;
        var url = LinkBox.Text.Trim();
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            Status.Text = L.T("لینک مستقیم فایل دوبله را (با http یا https) بنویسید.", "Type the direct link of the dub file (with http or https).");
            return;
        }
        SetBusy(true, L.T("بررسی فایل…", "Checking the file…"));
        var c = await DubFinder.WithSizeAsync(new DubCandidate { Site = uri.Host, Url = url, FileName = Path.GetFileName(uri.LocalPath) }, CancellationToken.None);
        bool audioFile = Mp4Audio.LooksLikeAudio(url);
        bool audioOnly = audioFile || (c.Blocked == null && Mp4Audio.LooksLikeMp4(url) && await Mp4Audio.ServesRangesAsync(url, null, CancellationToken.None));
        SetBusy(false, "");
        var name = c.FileName.Length > 0 ? Uri.UnescapeDataString(c.FileName) : uri.Host;
        if (c.Blocked != null)
        {
            Status.Text = L.T("«", "“") + name + L.T("» باز نمی‌شود: ", "” doesn't open: ") + c.Blocked + (c.Blocked == DubFinder.IranOnly ? L.T(". VPN را برای این سایت خاموش کنید و دوباره امتحان کنید.", ". Turn off the VPN for this site and try again.") : ".");
            return;
        }
        _linkSize = c.Size;
        Ask(url, null, uri.Host, L.T("«", "“") + name + L.T("»", "”"), c.Size, audioOnly,
            audioOnly ? null : Mp4Audio.LooksLikeMp4(url) ? L.T("سرور این فایل تکه‌های جدا نمی‌دهد", "This file's server doesn't serve separate ranges") : L.T("صدای این نوع فایل جدا از تصویرش دریافت‌شدنی نیست", "The audio of this file type can't be downloaded apart from its picture"), audioFile);
    }

    private long? _linkSize;

    // ------------------------------------------------------------ the work

    private async Task RunAsync(string source, IReadOnlyDictionary<string, string>? headers, string label, bool whole = false, bool audioFile = false)
    {
        if (_working) return;
        _working = true;
        HideConfirm();
        _cts?.Cancel(); // a search still under way
        var cts = _cts = new CancellationTokenSource();
        SetBusy(true, "");
        WorkBar.Visibility = Visibility.Visible;
        ShowStage(L.T("آماده‌سازی…", "Preparing…"), -1);
        try
        {
            var msg = await _vm.MakeDubAsync(source, headers, label,
                new Progress<(string Stage, double Fraction)>(s => ShowStage(s.Stage, s.Fraction)), cts.Token, allowWholeFile: whole, audioFile: audioFile);
            if (msg.Length > 0) _vm.ShowMessage(Controls.Glyphs.Speaker, msg);
            Log.Info("dubdialog: " + (msg.Length > 0 ? msg : "the video changed meanwhile"));
            DialogResult = true;
        }
        catch (OperationCanceledException)
        {
            _working = false;
            WorkBar.Visibility = Visibility.Collapsed;
            SetBusy(false, L.T("متوقف شد.", "Stopped."));
        }
        catch (WholeFileNeededException ex)
        {
            // only the sound did not work out: the viewer decides about the whole film
            _working = false;
            WorkBar.Visibility = Visibility.Collapsed;
            SetBusy(false, "");
            var size = (List.SelectedItem as Row)?.C.Url == source ? (List.SelectedItem as Row)!.C.Size : _linkSize;
            Ask(source, headers, label, L.T("این نسخه", "This copy"), size, audioOnly: false, why: ex.Message);
        }
        catch (Exception ex)
        {
            Log.Info("dubdialog: failed: " + ex.Message);
            _working = false;
            WorkBar.Visibility = Visibility.Collapsed;
            SetBusy(false, L.T("دوبله آماده نشد: ", "The dub wasn't prepared: ") + ex.Message);
        }
    }

    private void ShowStage(string stage, double fraction)
    {
        StageText.Text = stage;
        bool known = fraction is >= 0 and <= 1;
        StagePercent.Text = known ? Fa.Percent(fraction) : "";
        StageScale.ScaleX = known ? Math.Max(0.02, fraction) : 1;
        StageFill.Opacity = known ? 1 : 0.35;
    }

    private void SetBusy(bool busy, string? text)
    {
        _busy = busy;
        if (text != null) Status.Text = text;
        SearchButton.IsEnabled = !_working; // a search can always be started again
        ApplyButton.IsEnabled = LinkButton.IsEnabled = FileButton.IsEnabled = SiteSignInButton.IsEnabled = !busy;
        List.IsEnabled = !busy || WorkBar.Visibility != Visibility.Visible;
        Cursor = busy ? Cursors.AppStarting : null;
    }

    private void PickFile()
    {
        if (_busy) return;
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = L.T("نسخهٔ دوبلهٔ همین فیلم (فایل ویدیو یا صدا)", "A dubbed copy of this same film (video or audio file)"),
            Filter = L.T("ویدیو یا صدا|*.mkv;*.mp4;*.avi;*.m4v;*.mov;*.ts;*.webm;*.mka;*.m4a;*.aac;*.ac3;*.eac3;*.dts;*.mp3;*.opus;*.ogg;*.flac;*.wav|همهٔ فایل‌ها|*.*", "Video or audio|*.mkv;*.mp4;*.avi;*.m4v;*.mov;*.ts;*.webm;*.mka;*.m4a;*.aac;*.ac3;*.eac3;*.dts;*.mp3;*.opus;*.ogg;*.flac;*.wav|All files|*.*"),
        };
        if (dlg.ShowDialog(this) != true) return;
        _ = RunAsync(dlg.FileName, null, L.T("فایل", "File"));
    }

    /// <summary>Test hook: "search", "pick &lt;i&gt;", "yes", "no", "link &lt;url&gt;", "file &lt;path&gt;", "stop", "close".</summary>
    internal void TestCommand(string arg)
    {
        var sp = arg.IndexOf(' ');
        var (cmd, rest) = sp < 0 ? (arg, "") : (arg[..sp], arg[(sp + 1)..]);
        switch (cmd)
        {
            case "search": _ = SearchAsync(); break;
            case "query":
                var qp = rest.Split('|');
                TitleBox.Text = qp[0];
                YearBox.Text = qp.Length > 1 ? qp[1] : "";
                SeasonBox.Text = qp.Length > 2 ? qp[2] : "";
                EpisodeBox.Text = qp.Length > 3 ? qp[3] : "";
                _ = SearchAsync();
                break;
            case "pick" when int.TryParse(rest, out var i) && i < List.Items.Count: List.SelectedIndex = i; AskSelected(); break;
            case "yes": OnConfirmYes(this, new RoutedEventArgs()); break;
            case "no": HideConfirm(); break;
            case "link": LinkBox.Text = rest; _ = AskLinkAsync(); break;
            case "file": _ = RunAsync(rest, null, L.T("فایل", "File")); break;
            case "stop": _cts?.Cancel(); break;
            case "close": Close(); break;
            case "state":
                Log.Info($"dubdialog state: busy={_busy} rows={List.Items.Count} status='{Status.Text}' confirm={(ConfirmBar.Visibility == Visibility.Visible ? ConfirmText.Text : "-")} stage='{StageText.Text}' {StagePercent.Text}");
                foreach (var r in List.Items.OfType<Row>()) Log.Info($"dubdialog row: {r.Site} | {r.Name} | {r.Meta}");
                break;
        }
    }

    private void OnSearch(object sender, RoutedEventArgs e) => _ = SearchAsync();
    private void OnApply(object sender, RoutedEventArgs e) => AskSelected();
    private void OnDoubleClick(object sender, MouseButtonEventArgs e) => AskSelected();
    private void OnSelection(object sender, System.Windows.Controls.SelectionChangedEventArgs e) { if (!_busy) HideConfirm(); }
    private void OnLink(object sender, RoutedEventArgs e) => _ = AskLinkAsync();
    private void OnFile(object sender, RoutedEventArgs e) => PickFile();
    private void OnSiteAccount(object sender, RoutedEventArgs e) { }
    private void OnStop(object sender, RoutedEventArgs e) => _cts?.Cancel();
    private void OnConfirmNo(object sender, RoutedEventArgs e) => HideConfirm();
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnConfirmYes(object sender, RoutedEventArgs e)
    {
        if (_pending is { } p) _ = RunAsync(p.Source, p.Headers, p.Label, p.Whole, p.AudioFile);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (ConfirmBar.Visibility == Visibility.Visible) HideConfirm(); else Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (Keyboard.FocusedElement == LinkBox) _ = AskLinkAsync();
            else if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) _ = SearchAsync();
            else if (ConfirmBar.Visibility == Visibility.Visible) OnConfirmYes(this, new RoutedEventArgs());
            else AskSelected();
            e.Handled = true;
        }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is System.Windows.Controls.Border or System.Windows.Controls.StackPanel or System.Windows.Controls.Grid)
            try { DragMove(); } catch { }
    }
}
