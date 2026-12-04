using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public sealed record UrlDialogResult(string Url, int? MaxHeight, bool Append);

public partial class OpenUrlDialog : Window
{
    private readonly DispatcherTimer _debounce;
    private CancellationTokenSource? _cts;
    private string? _analyzed;
    private int? _chosenHeight;

    public UrlDialogResult? Result { get; private set; }

    public OpenUrlDialog(string? initial)
    {
        InitializeComponent();
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(650) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = AnalyzeAsync(); };
        Loaded += (_, _) =>
        {
            ThemeService.ApplyWindowFrame(this, false);
            UrlBox.Text = initial ?? ClipboardUrl() ?? "";
            UrlBox.Focus();
            UrlBox.SelectAll();
            BuildRecent();
        };
        Closed += (_, _) => _cts?.Cancel();
    }

    private static string? ClipboardUrl()
    {
        var t = SafeClipboard.Text();
        return t is { Length: < 2000 } && Uri.TryCreate(t, UriKind.Absolute, out var u) && !u.IsFile ? t : null;
    }

    private void BuildRecent()
    {
        RecentPanel.Children.Clear();
        foreach (var url in SettingsService.Current.RecentUrls.Take(6))
        {
            var label = url;
            try { var u = new Uri(url); label = u.Host.Replace("www.", "") + (u.PathAndQuery.Length > 1 ? u.PathAndQuery : ""); } catch { }
            if (label.Length > 38) label = label[..36] + "…";
            var b = new Button
            {
                Style = (Style)FindResource("GhostButton"),
                Content = new TextBlock { Text = label, FontSize = 11.5, FlowDirection = FlowDirection.LeftToRight },
                ToolTip = url,
                Padding = new Thickness(9, 4, 9, 5),
                Margin = new Thickness(0, 0, 6, 4),
                Background = (System.Windows.Media.Brush)FindResource("Bg3"),
            };
            var u2 = url;
            b.Click += (_, _) => { UrlBox.Text = u2; UrlBox.CaretIndex = u2.Length; };
            RecentPanel.Children.Add(b);
        }
    }

    private void OnUrlChanged(object sender, TextChangedEventArgs e)
    {
        ErrorText.Visibility = Visibility.Collapsed;
        _debounce.Stop();
        var t = UrlBox.Text.Trim();
        if (NeedsAnalysis(t)) _debounce.Start();
        else { InfoCard.Visibility = Visibility.Collapsed; _analyzed = null; }
    }

    private static bool NeedsAnalysis(string t)
    {
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || u.IsFile) return false;
        if (u.Scheme is not ("http" or "https")) return false;
        if (SeriesLinkFinder.CanExpand(t)) return true; // one episode of a series: say the rest will come too
        var ext = Path.GetExtension(u.AbsolutePath).ToLowerInvariant();
        return ext is not (".mp4" or ".mkv" or ".m3u8" or ".mpd" or ".webm" or ".mp3" or ".ts" or ".mov" or ".avi" or ".flv");
    }

    private async Task AnalyzeAsync()
    {
        var url = UrlBox.Text.Trim();
        if (url == _analyzed) return;
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        Analyzing.Visibility = Visibility.Visible;
        SpinRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1)) { RepeatBehavior = RepeatBehavior.Forever });
        ErrorText.Visibility = Visibility.Collapsed;
        try
        {
            if (SeriesLinkFinder.CanExpand(url))
            {
                var series = await SeriesLinkFinder.FindAsync(url, cts.Token);
                if (cts.IsCancellationRequested) return;
                if (series == null) InfoCard.Visibility = Visibility.Collapsed;
                else
                {
                    var ep = series.Episodes[series.CurrentIndex];
                    var show = Library.MediaNameParser.Parse(ep.Name)?.Title is { Length: > 1 } t ? t : Path.GetFileNameWithoutExtension(ep.Name);
                    ShowNote(null, show,
                        L.T($"قسمت {Fa.Digits(ep.Number.ToString())} · {Fa.Digits(series.Episodes.Count.ToString())} قسمت روی سرور پیدا شد", $"Episode {Fa.Digits(ep.Number.ToString())} · {Fa.Digits(series.Episodes.Count.ToString())} episodes found on the server"),
                        L.T("با پخش این قسمت، بقیهٔ قسمت‌ها هم به ترتیب در فهرست پخش قرار می‌گیرند.", "Playing this episode puts the other episodes in the play queue, in order."));
                }
            }
            else if (YouTubeUrl.IsPlaylist(url))
            {
                var list = await YtDlpService.PlaylistAsync(url, cts.Token);
                if (cts.IsCancellationRequested) return;
                ShowInfo(null, L.T($"فهرست پخش · {Fa.Digits(list.Count.ToString())} ویدیو", $"Playlist · {Fa.Digits(list.Count.ToString())} videos"), list.FirstOrDefault()?.Title ?? "", new List<int>());
            }
            else if (AparatService.PlaylistId(url) is { } listId)
            {
                var (name, entries) = await AparatService.PlaylistAsync(listId, cts.Token);
                if (cts.IsCancellationRequested) return;
                ShowNote(null, name.Length > 0 ? name : L.T("فهرست پخش آپارات", "Aparat playlist"), L.T($"آپارات · فهرست پخش {Fa.Digits(entries.Count.ToString())} ویدیویی", $"Aparat · playlist of {Fa.Digits(entries.Count.ToString())} videos"),
                    L.T("همهٔ ویدیوهای این فهرست به ترتیب در فهرست پخش قرار می‌گیرند.", "Every video in this list goes into the play queue, in order."));
            }
            else if (AparatService.VideoHash(url) is { } hash)
            {
                var r = await AparatService.ResolveAsync(hash, ScreenInfo.PreferredVideoHeight(), cts.Token);
                if (cts.IsCancellationRequested) return;
                var meta = new List<string>();
                if (!string.IsNullOrEmpty(r.Uploader)) meta.Add(r.Uploader!);
                if (r.Duration > 0) meta.Add(Fa.Duration(r.Duration));
                meta.Add(L.T("آپارات", "Aparat"));
                ShowInfo(r.Thumbnail, Fa.Join(meta), r.Title, r.Heights);
            }
            else
            {
                // A download site's page is not a video for yt-dlp; its links are read meanwhile.
                var scan = YouTubeUrl.IsYouTube(url) ? null : PageLinkFinder.FindAsync(url, cts.Token);
                try
                {
                    var r = await YtDlpService.ResolveAsync(url, ScreenInfo.PreferredVideoHeight(), cts.Token);
                    if (cts.IsCancellationRequested) return;
                    var meta = new List<string>();
                    if (!string.IsNullOrEmpty(r.Uploader)) meta.Add(r.Uploader!);
                    if (r.IsLive) meta.Add(L.T("پخش زنده", "Live stream"));
                    else if (r.Duration > 0) meta.Add(Fa.Duration(r.Duration));
                    if (!string.IsNullOrEmpty(r.Extractor)) meta.Add(r.Extractor);
                    if (r.Captions.Count > 0) meta.Add(L.T("زیرنویس دارد ✓", "Has subtitles ✓"));
                    ShowInfo(r.Thumbnail, Fa.Join(meta), r.Title, r.Heights);
                }
                catch (YtDlpException) when (scan != null && !cts.IsCancellationRequested)
                {
                    var page = await scan;
                    if (cts.IsCancellationRequested) return;
                    if (page is not { Links.Count: > 0 }) throw;
                    PageLinkFinder.Remember(url, page);
                    ShowNote(page.Image, page.PageTitle, PageSummary(page),
                        L.T("این لینک صفحهٔ یک سایت است، نه خود ویدیو. «پخش» را بزنید تا قسمت و کیفیت را انتخاب کنید؛ بقیهٔ قسمت‌ها هم به ترتیب در فهرست پخش قرار می‌گیرند.", "This link is a site's page, not the video itself. Press “Play” to choose the episode and quality; the other episodes go into the play queue in order."));
                }
            }
            _analyzed = url;
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (cts.IsCancellationRequested) return;
            InfoCard.Visibility = Visibility.Collapsed;
            ErrorText.Text = ex.Message + L.T(" — باز هم می‌توانید «پخش» را بزنید تا مستقیم امتحان شود.", " — you can still press “Play” to try it directly.");
            ErrorText.Visibility = Visibility.Visible;
        }
        finally
        {
            if (!cts.IsCancellationRequested)
            {
                Analyzing.Visibility = Visibility.Collapsed;
                SpinRotate.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
            }
        }
    }

    /// <summary>A card without quality choices: what the link is and what «پخش» will do with it.</summary>
    private void ShowNote(string? thumb, string title, string meta, string note)
    {
        InfoCard.Visibility = Visibility.Visible;
        InfoTitle.Text = title;
        InfoMeta.Text = meta;
        SetThumb(thumb, hideWhenNone: true);
        QualityBlock.Visibility = Visibility.Collapsed;
        QualityPanel.Children.Clear();
        _chosenHeight = null;
        NoteText.Text = note;
        NoteBlock.Visibility = Visibility.Visible;
    }

    private void SetThumb(string? thumb, bool hideWhenNone)
    {
        Thumb.Source = thumb != null ? (System.Windows.Media.ImageSource?)new ThumbnailConverter().Convert(thumb, typeof(object), null!, null!) : null;
        ThumbHost.Visibility = thumb == null && hideWhenNone ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>"۵۲ فایل 720p · ۵۲ فایل 480p · ۲ لینک آپارات".</summary>
    private static string PageSummary(PageLinkFinder.Result page) =>
        Fa.Join(page.Links.GroupBy(l => l.Group).Select(g =>
        {
            var n = Fa.Digits(g.Count().ToString());
            return g.First().Kind switch
            {
                FoundLinkKind.File => L.T($"{n} فایل {g.Key}", $"{n} {g.Key} files"),
                FoundLinkKind.YouTube => L.T($"{n} ویدیوی یوتیوب", $"{n} YouTube videos"),
                _ => L.T($"{n} لینک آپارات", $"{n} Aparat links"),
            };
        }).ToList());

    private void ShowInfo(string? thumb, string meta, string title, List<int> heights)
    {
        InfoCard.Visibility = Visibility.Visible;
        InfoTitle.Text = title;
        InfoMeta.Text = meta;
        SetThumb(thumb, hideWhenNone: false);
        NoteBlock.Visibility = Visibility.Collapsed;
        QualityBlock.Visibility = Visibility.Visible;
        QualityPanel.Children.Clear();
        var standard = new[] { 4320, 2160, 1440, 1080, 720, 480, 360 };
        var offered = standard.Where(h => heights.Any(x => x >= h * 0.9 && x <= h * 1.1)).ToList();
        int def = ScreenInfo.PreferredVideoHeight();
        _chosenHeight = null;
        foreach (var h in offered)
        {
            var label = h switch { 4320 => "8K", 2160 => "4K", 1440 => "2K", _ => Fa.Digits(h + "p") };
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                Content = label,
                GroupName = "q",
                Margin = new Thickness(0, 0, 4, 4),
                IsChecked = h == offered.FirstOrDefault(x => x <= def, offered.Last()),
            };
            var hh = h;
            rb.Checked += (_, _) => _chosenHeight = hh;
            var host = new Border { Style = (Style)FindResource("SegmentHost"), Margin = new Thickness(0, 0, 6, 6), Child = rb };
            QualityPanel.Children.Add(host);
        }
        if (offered.Count == 0) QualityPanel.Children.Add(new TextBlock { Text = L.T("بهترین کیفیت موجود", "Best available quality"), Style = (Style)FindResource("Dim") });
    }

    private void OnUrlKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnPlay(sender, e); e.Handled = true; }
        else if (e.Key == Key.Escape) { OnCancel(sender, e); e.Handled = true; }
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (url.Length == 0) { UrlBox.Focus(); return; }
        Result = new UrlDialogResult(url, _chosenHeight, AppendBox.IsChecked == true);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    /// <summary>Test hook: press «پخش».</summary>
    internal void TestPlay() => OnPlay(this, new RoutedEventArgs());

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is Border or StackPanel or Grid) try { DragMove(); } catch { }
    }
}
