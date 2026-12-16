using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>Persian subtitles found online for the playing video: pick one, it is downloaded, synced and shown.</summary>
public partial class SubtitleSearchDialog : Window
{
    public sealed record Row(SubtitleCandidate C, string Source, string Release, string Meta, Brush Badge);

    private readonly PlayerViewModel _vm;
    private readonly SubtitleQuery _base;
    private readonly bool _local;
    private CancellationTokenSource? _cts;
    private bool _busy;

    public SubtitleSearchDialog(PlayerViewModel vm, SubtitleQuery query)
    {
        InitializeComponent();
        _vm = vm;
        _base = query;
        _local = vm.Current?.Kind == MediaKind.File;
        VideoName.Text = TargetLanguage.DisplayName(query.Target) + " · " + (query.ReleaseName ?? vm.Title);
        TitleBox.Text = query.Title;
        YearBox.Text = query.Year?.ToString(CultureInfo.InvariantCulture) ?? "";
        SeasonBox.Text = query.Season?.ToString(CultureInfo.InvariantCulture) ?? "";
        EpisodeBox.Text = query.Episode?.ToString(CultureInfo.InvariantCulture) ?? "";
        SyncBox.IsChecked = SettingsService.Current.AutoSyncSubtitles;
        SyncNote.Text = _local
            ? L.T("گفتار فیلم خوانده و زیرنویس روی آن چیده می‌شود (چند ثانیه).", "The film's speech is read and the subtitles are laid onto it (a few seconds).")
            : L.T("چهار دقیقه از صدای فیلم دوباره دریافت می‌شود (برای فیلم‌های پرحجم چند ده مگابایت).", "Four minutes of the film's audio are downloaded again (a few dozen MB for large films).");
        KeyHint.Visibility = SettingsService.Current.SubdlApiKey.Length == 0 || SettingsService.Current.SubSourceApiKey.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => _ = SearchAsync();
        Closed += (_, _) => _cts?.Cancel();
    }

    private SubtitleQuery Query() => _base with
    {
        Title = TitleBox.Text.Trim(),
        Year = int.TryParse(YearBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var y) && y > 1880 ? y : null,
        Season = int.TryParse(SeasonBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var s) && s > 0 ? s : null,
        Episode = int.TryParse(EpisodeBox.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var e) && e > 0 ? e : null,
        // an edited name no longer belongs to the recognised IMDb title
        ImdbId = TitleBox.Text.Trim() == _base.Title ? _base.ImdbId : null,
    };

    private async Task SearchAsync()
    {
        if (_busy) return;
        var q = Query();
        if (q.Title.Length < 2 && q.ImdbId == null) { Status.Text = L.T("نام فیلم یا سریال را بنویسید.", "Type the movie or series name."); return; }
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        SetBusy(true, L.T("در حال جستجو در ", "Searching ") + SourcesText() + "…");
        List.ItemsSource = null;
        try
        {
            var found = await _vm.SearchOnlineSubtitlesAsync(q, cts.Token);
            if (cts.IsCancellationRequested) return;
            var rows = found.Select(ToRow).ToList();
            List.ItemsSource = rows;
            if (rows.Count > 0) List.SelectedIndex = 0;
            Status.Text = rows.Count == 0
                ? L.T("زیرنویس پیدا نشد. نام انگلیسی فیلم را امتحان کنید", "No subtitles in your language were found. Try the film's English name") + (q.Year != null ? L.T(" یا سال را پاک کنید.", " or clear the year.") : ".")
                : Fa.Digits(rows.Count.ToString()) + L.T(" زیرنویس — بهترین گزینه بالای فهرست است", rows.Count == 1 ? " subtitle found" : " subtitles — the best match is at the top of the list") + (rows[0].C.HashMatch ? L.T(" (ساخته‌شده برای همین فایل)", " (made for this exact file)") : "");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status.Text = L.T("جستجو انجام نشد: ", "The search failed: ") + ex.Message; }
        finally { if (_cts == cts) SetBusy(false, null); }
    }

    private static Row ToRow(SubtitleCandidate c)
    {
        var meta = new List<string>();
        if (c.HashMatch) meta.Add(L.T("✓ ساخته‌شده برای همین فایل", "✓ Made for this exact file"));
        if (c.Downloads > 0) meta.Add(Fa.Digits(c.Downloads.ToString("N0", CultureInfo.InvariantCulture)) + L.T(" دانلود", " downloads"));
        if (c.Fps > 1) meta.Add(Fa.Digits(c.Fps.ToString("0.###", CultureInfo.InvariantCulture)) + L.T(" فریم", " fps"));
        if (c.FullSeason) meta.Add(L.T("کل فصل", "Whole season"));
        else if (c.Episode != null) meta.Add(L.T("قسمت ", "Episode ") + Fa.Digits(c.Episode.Value.ToString()));
        if (c.HearingImpaired) meta.Add(L.T("برای ناشنوایان", "For the hearing impaired"));
        if (!string.IsNullOrWhiteSpace(c.Uploader)) meta.Add(c.Uploader!);
        var color = c.Source switch
        {
            "SubDL" => Color.FromRgb(0x2E, 0x9E, 0x6B),
            "SubSource" => Color.FromRgb(0xC2, 0x7A, 0x1E),
            "iSubtitles" => Color.FromRgb(0x8A, 0x4F, 0xC8),
            "YIFY" => Color.FromRgb(0xB8, 0x3B, 0x5E),
            _ => Color.FromRgb(0x3A, 0x6E, 0xD8),
        };
        var release = c.Release.Length > 0 ? c.Release : c.FileName;
        return new Row(c, c.Source, release, Fa.Join(meta), new SolidColorBrush(color));
    }

    /// <summary>"OpenSubtitles، iSubtitles، YIFY و SubDL": the libraries this search reaches.</summary>
    private static string SourcesText()
    {
        var s = SettingsService.Current;
        var names = new List<string> { "OpenSubtitles", "iSubtitles", "YIFY" };
        if (s.SubdlApiKey.Length > 0) names.Add("SubDL");
        if (s.SubSourceApiKey.Length > 0) names.Add("SubSource");
        return string.Join(L.T("، ", ", "), names.Take(names.Count - 1)) + L.T(" و ", " and ") + names[^1];
    }

    private async Task ApplyAsync()
    {
        if (_busy || List.SelectedItem is not Row row) return;
        var cts = _cts = new CancellationTokenSource();
        bool sync = SyncBox.IsChecked == true;
        SetBusy(true, sync && !row.C.HashMatch ? L.T("دریافت و هم‌زمان‌سازی با صدای فیلم…", "Downloading and syncing to the film's audio…") : L.T("دریافت زیرنویس…", "Downloading subtitles…"));
        try
        {
            await _vm.ApplyOnlineSubtitleAsync(row.C, Query(), sync, auto: false, cts.Token);
            if (sync != SettingsService.Current.AutoSyncSubtitles) { SettingsService.Current.AutoSyncSubtitles = sync; SettingsService.Save(notify: false); }
            DialogResult = true;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Status.Text = L.T("این زیرنویس دریافت نشد (", "These subtitles couldn't be downloaded (") + ex.Message + L.T(") — گزینهٔ دیگری را امتحان کنید.", ") — try another option.");
            SetBusy(false, null);
        }
    }

    private void SetBusy(bool busy, string? text)
    {
        _busy = busy;
        if (text != null) Status.Text = text;
        SearchButton.IsEnabled = ApplyButton.IsEnabled = !busy;
        Cursor = busy ? Cursors.AppStarting : null;
    }

    /// <summary>Test hook: "search" or "apply &lt;index&gt;".</summary>
    internal void TestCommand(string arg)
    {
        if (arg == "search") { _ = SearchAsync(); return; }
        var p = arg.Split(' ');
        if (p[0] == "apply" && p.Length > 1 && int.TryParse(p[1], out var i) && i < List.Items.Count) { List.SelectedIndex = i; _ = ApplyAsync(); }
        else if (p[0] == "cancel") DialogResult = false;
    }

    private void OnSearch(object sender, RoutedEventArgs e) => _ = SearchAsync();
    private void OnApply(object sender, RoutedEventArgs e) => _ = ApplyAsync();
    private void OnDoubleClick(object sender, MouseButtonEventArgs e) => _ = ApplyAsync();
    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        else if (e.Key == Key.Enter)
        {
            if (Keyboard.FocusedElement is System.Windows.Controls.TextBox) _ = SearchAsync(); else _ = ApplyAsync();
            e.Handled = true;
        }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is System.Windows.Controls.Border or System.Windows.Controls.StackPanel or System.Windows.Controls.Grid)
            try { DragMove(); } catch { }
    }
}
