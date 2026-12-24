using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class HomePage : UserControl
{
    private MainWindow _window = null!;

    public HomePage()
    {
        InitializeComponent();
    }

    // card sizes follow the window: as many columns as fit, stretched to fill the row (no empty strip at the side)
    public static readonly DependencyProperty HistoryCardWidthProperty = DependencyProperty.Register(nameof(HistoryCardWidth), typeof(double), typeof(HomePage), new PropertyMetadata(262.0));
    public static readonly DependencyProperty HistoryThumbHeightProperty = DependencyProperty.Register(nameof(HistoryThumbHeight), typeof(double), typeof(HomePage), new PropertyMetadata(147.0));
    public static readonly DependencyProperty ShelfCardWidthProperty = DependencyProperty.Register(nameof(ShelfCardWidth), typeof(double), typeof(HomePage), new PropertyMetadata(160.0));
    public static readonly DependencyProperty ShelfPosterHeightProperty = DependencyProperty.Register(nameof(ShelfPosterHeight), typeof(double), typeof(HomePage), new PropertyMetadata(240.0));
    public double HistoryCardWidth { get => (double)GetValue(HistoryCardWidthProperty); set => SetValue(HistoryCardWidthProperty, value); }
    public double HistoryThumbHeight { get => (double)GetValue(HistoryThumbHeightProperty); set => SetValue(HistoryThumbHeightProperty, value); }
    public double ShelfCardWidth { get => (double)GetValue(ShelfCardWidthProperty); set => SetValue(ShelfCardWidthProperty, value); }
    public double ShelfPosterHeight { get => (double)GetValue(ShelfPosterHeightProperty); set => SetValue(ShelfPosterHeightProperty, value); }

    private void OnGridSize(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || e.NewSize.Width < 200) return;
        double w = e.NewSize.Width;
        if (sender == HistoryList)
        {
            int cols = Math.Max(2, (int)(w / (236 + 16)));
            double card = Math.Floor(w / cols) - 16 - 0.5;
            if (Math.Abs(card - HistoryCardWidth) < 1) return;
            HistoryCardWidth = card;
            HistoryThumbHeight = Math.Round(card * 9 / 16);
        }
        else
        {
            int cols = Math.Max(3, (int)(w / (148 + 18)));
            double card = Math.Floor(w / cols) - 18 - 0.5;
            if (Math.Abs(card - ShelfCardWidth) < 1) return;
            ShelfCardWidth = card;
            ShelfPosterHeight = Math.Round(card * 1.5);
        }
    }

    public void Initialize(MainWindow window)
    {
        _window = window;
        InitializeHomeLayout();
        HistoryService.Items.CollectionChanged += (_, _) => UpdateHistoryState();
        LibraryService.ShelfChanged += UpdateShelfState;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && DetailsHost.Visibility == Visibility.Visible) { CloseDetails(); e.Handled = true; }
        };
        Refresh();
        UpdateShelfState();
    }

    private void UpdateShelfState()
    {
        int n = LibraryService.Shelf.Count;
        ShelfHeader.Visibility = n > 0 ? Visibility.Visible : Visibility.Collapsed;
        ShelfCount.Text = Fa.Digits(n.ToString());
    }

    private static readonly string WhatsNewId = AppUpdate.Current.ToString();

    /// <summary>The version the items below were written for; with any other version the card stays away (a unit test compares the two).</summary>
    internal const string WhatsNewVersionId = "2.5.0";
    public sealed record NewsItem(string Glyph, string Text);
    internal static NewsItem[] News => new[]
    {
        new NewsItem("\uE790", L.T("ظاهر تازه، با پوستهٔ «نوا»", "A new look, with the “Nava” skin")),
        new NewsItem("\uE8B2", L.T("نور صفحهٔ خانه از آخرین فیلم شما", "Home is lit by the film you watched last")),
        new NewsItem("\uE7B3", L.T("خوانایی بهتر و پشتیبانی از حالت پرکنتراست ویندوز", "Easier to read, and Windows high contrast is supported")),
    };

    private void OnDismissWhatsNew(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.WhatsNewSeen = WhatsNewId;
        SettingsService.Save(notify: false);
        var fade = new System.Windows.Media.Animation.DoubleAnimation(0, TimeSpan.FromMilliseconds(180));
        fade.Completed += (_, _) => { WhatsNew.Visibility = Visibility.Collapsed; WhatsNew.BeginAnimation(OpacityProperty, null); };
        WhatsNew.BeginAnimation(OpacityProperty, fade);
    }

    public void Refresh()
    {
        var h = DateTime.Now.Hour;
        Greeting.Text = h < 5 ? L.T("شب بخیر", "Good night") : h < 12 ? L.T("صبح بخیر", "Good morning") : h < 17 ? L.T("روز بخیر", "Good afternoon") : h < 21 ? L.T("عصر بخیر", "Good evening") : L.T("شب بخیر", "Good evening");
        KeyButton.Visibility = string.IsNullOrWhiteSpace(SettingsService.Current.GeminiApiKey) ? Visibility.Visible : Visibility.Collapsed;
        WhatsNew.Visibility = WhatsNewId != WhatsNewVersionId || SettingsService.Current.WhatsNewSeen == WhatsNewId ? Visibility.Collapsed : Visibility.Visible;
        WhatsNewList.ItemsSource = News;
        WhatsNewVersion.Text = L.T("نسخهٔ ", "Version ") + Fa.AlwaysDigits(WhatsNewId);
        UpdateHistoryState();
        UpdateContinueCard();

    }

    private void UpdateHistoryState()
    {
        UpdateContinueCard();
        int n = HistoryService.Items.Count;
        HistoryEmpty.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearHistory.Visibility = n == 0 ? Visibility.Collapsed : Visibility.Visible;
        HistoryCount.Text = Fa.Digits(n.ToString());
    }

    private void OnPasteLink(object sender, RoutedEventArgs e)
    {
        UrlBox.Focus();
        var t = SafeClipboard.Text();
        if (!string.IsNullOrWhiteSpace(t))
        {
            UrlBox.Text = t.Trim();
            UrlBox.SelectAll();
        }
    }

    private void OnUrlKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnPlayUrl(sender, e); e.Handled = true; }
    }

    private void OnPlayUrl(object sender, RoutedEventArgs e)
    {
        var t = UrlBox.Text.Trim();
        if (t.Length == 0) { _window.OpenUrlDialog(); return; }
        UrlBox.Text = "";
        _window.ShowPage("player");
        if (File.Exists(t) || Directory.Exists(t)) _window.Vm.OpenPaths(new[] { t });
        else _ = _window.Vm.OpenUrlAsync(t);
    }

    private void OnOpenFile(object sender, RoutedEventArgs e) => _window.Player.OpenFileDialog();
    private void OnOpenFolder(object sender, RoutedEventArgs e) => _window.Player.OpenFolderDialog();
    private void OnYouTube(object sender, RoutedEventArgs e) => _window.ShowPage("youtube");
    private void OnTv(object sender, RoutedEventArgs e) => _window.ShowPage("tv");
    private void OnSetKey(object sender, RoutedEventArgs e) => _window.ShowPage("settings");

    private static HistoryEntry? EntryOf(object sender) =>
        (sender as FrameworkElement)?.Tag as HistoryEntry ?? (sender as FrameworkElement)?.DataContext as HistoryEntry;

    private void OnHistoryClick(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) Play(h, null);
    }

    private void OnHistoryRestart(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) Play(h, 0);
    }

    private void Play(HistoryEntry h, double? start)
    {
        _window.ShowPage("player");
        if (h.Kind == "file")
        {
            if (!File.Exists(h.Source))
            {
                _window.ShowToast("\uE783", L.T("فایل پیدا نشد (جابه‌جا یا حذف شده است).", "File not found (moved or deleted)."), true);
                return;
            }
            if (start == 0) { h.Position = 0; }
            _window.Vm.OpenPaths(new[] { h.Source });
        }
        else
        {
            _ = _window.Vm.OpenUrlAsync(h.Source, startAt: start);
        }
    }

    private void OnHistoryReveal(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } h) return;
        if (h.Kind == "file" && File.Exists(h.Source))
            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{h.Source}\"") { UseShellExecute = true });
        else if (h.Kind != "file")
            WebLinks.Open(h.Source);
    }

    private void OnHistoryCopy(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) try { Clipboard.SetText(h.Source); } catch { }
    }

    private void OnHistoryRemove(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is { } h) HistoryService.Remove(h);
    }

    /// <summary>Details of a watched file; for one not (or wrongly) recognised, with the correction box open.</summary>
    private void OnHistoryIdentify(object sender, RoutedEventArgs e)
    {
        if (EntryOf(sender) is not { } h) return;
        if (h.Kind != "file")
        {
            _window.ShowToast("\uE946", L.T("شناسایی فیلم و سریال فقط برای فایل‌های روی کامپیوتر است.", "Movie and series identification is only for files on this computer."));
            return;
        }
        if (h.MetaKey != null && LibraryService.Shelf.FirstOrDefault(s => s.Key == h.MetaKey) is { } known)
        {
            ShowDetails(known, correct: true);
            return;
        }
        var p = MetadataService.ParseForCorrection(h.Source);
        var placeholder = new MediaMeta { Key = p.Key, Found = false, Title = p.Title, Kind = p.IsSeries ? "series" : "movie" };
        ShowDetails(new ShelfItem { Key = p.Key, Meta = placeholder, Entries = new List<HistoryEntry> { h } }, correct: true);
    }

    // ------------------------------------------------------------------ movies & series shelf

    private static ShelfItem? ShelfOf(object sender) =>
        (sender as FrameworkElement)?.Tag as ShelfItem ?? (sender as FrameworkElement)?.DataContext as ShelfItem;

    private void OnShelfClick(object sender, RoutedEventArgs e) { if (ShelfOf(sender) is { } s) ShowDetails(s); }
    private void OnShelfDetails(object sender, RoutedEventArgs e) { if (ShelfOf(sender) is { } s) ShowDetails(s); }
    private void OnShelfPlay(object sender, RoutedEventArgs e) { if (ShelfOf(sender) is { } s) PlayShelf(s); }
    private void OnShelfCorrect(object sender, RoutedEventArgs e) { if (ShelfOf(sender) is { } s) ShowDetails(s, correct: true); }

    private void OnShelfReveal(object sender, RoutedEventArgs e)
    {
        if (ShelfOf(sender) is { } s) Reveal(s.Latest.Source);
    }

    private static void Reveal(string path)
    {
        if (File.Exists(path)) Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
    }

    private void PlayShelf(ShelfItem s)
    {
        if (s.IsSeries && NextEpisode(s) is { } next && next != s.Latest.Source)
        {
            PlayFile(next);
            return;
        }
        Play(s.Latest, null);
    }

    /// <summary>The episode to continue with: the last one unless it was finished, then the one after it.</summary>
    private string? NextEpisode(ShelfItem s)
    {
        var last = s.Latest;
        if (!last.IsFinished) return last.Source;
        var files = _details == s && _episodeFiles.Count > 0 ? _episodeFiles : LibraryService.FindEpisodes(last.Source, s.Key);
        int i = files.FindIndex(f => string.Equals(f.Path, last.Source, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i < files.Count - 1 ? files[i + 1].Path : last.Source;
    }

    private void PlayFile(string path)
    {
        if (!File.Exists(path))
        {
            _window.ShowToast("\uE783", L.T("فایل پیدا نشد (جابه‌جا یا حذف شده است).", "File not found (moved or deleted)."), true);
            return;
        }
        CloseDetails(animate: false);
        _window.ShowPage("player");
        _window.Vm.OpenPaths(new[] { path });
    }

    // ------------------------------------------------------------------ details panel

    private ShelfItem? _details;
    private int _detailsSeason;
    private List<LibraryService.EpisodeFile> _episodeFiles = new();

    private void ShowDetails(ShelfItem s, bool correct = false)
    {
        _details = s;
        _episodeFiles = new();
        FillDetails(s);
        var parsed = MetadataService.ParseForCorrection(s.Latest.Source);
        var o = MetadataService.Override(s.Key);
        CorrectTitle.Text = o?.Title ?? parsed?.Title ?? s.Meta.Title;
        CorrectYear.Text = (o?.Title != null ? o.Year : parsed?.Year) is { } y ? y.ToString() : "";
        CorrectBox.Visibility = correct ? Visibility.Visible : Visibility.Collapsed;
        CorrectStatus.Visibility = Visibility.Collapsed;
        EpisodeList.ItemsSource = null;
        SeasonPanel.Children.Clear();
        EpisodesEmpty.Visibility = Visibility.Collapsed;
        EpisodesSection.Visibility = s.IsSeries ? Visibility.Visible : Visibility.Collapsed;

        if (DetailsHost.Visibility != Visibility.Visible)
        {
            DetailsHost.Visibility = Visibility.Visible;
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            DetailsHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170)));
            DetailsScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
            DetailsScale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
        }
        DetailsScroll.ScrollToTop();
        if (correct) Dispatcher.BeginInvoke(() => { CorrectTitle.Focus(); CorrectTitle.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);
        else DetailsCard.Focus();
        if (s.IsSeries) _ = LoadEpisodesAsync(s);
    }

    private void FillDetails(ShelfItem s)
    {
        var m = s.Meta;
        DetPoster.ImageSource = LoadImage(m.PosterFile, 400);
        if (m.BackdropFile != null)
        {
            DetBackdrop.Source = LoadImage(m.BackdropFile, 1400);
            DetBackdropBlur.Source = null;
        }
        else
        {
            // no wide artwork (keyless sources): the poster, blurred, sets the mood instead
            DetBackdrop.Source = null;
            DetBackdropBlur.Source = LoadImage(m.PosterFile, 320);
        }
        DetGlyph.Text = s.KindGlyph;
        DetKind.Text = m.IsSeries ? L.T("سریال", "Series") : L.T("فیلم", "Movie");
        SetBidiText(DetTitle, m.DisplayTitle);
        SetBidiText(DetAltTitle, m.AltTitle);
        DetRatingRow.Visibility = m.RatingText.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DetRating.Text = m.RatingText;
        DetMeta.Text = Fa.Join(new[]
        {
            m.YearText,
            m.Runtime is { } r and > 0 ? (m.IsSeries ? L.T("هر قسمت ", "Each episode ") : "") + Fa.Duration(r * 60) : null,
            string.Join(L.T("، ", ", "), m.GenresFa.Take(3)),
            m.Network,
        });
        var last = s.Latest;
        DetPlayText.Text = m.IsSeries
            ? (last.IsFinished ? L.T("قسمت بعد", "Next episode") : L.T("ادامه: ", "Continue: ") + (last.EpisodeLabel ?? L.T("آخرین قسمت", "Last episode")))
            : last.Progress is > 0.02 and < 0.97 ? L.T("ادامهٔ پخش از ", "Resume from ") + Fa.Time(last.Position) : L.T("پخش", "Play");
        SetBidiText(DetOverview, m.DisplayOverview ?? L.T("خلاصه‌ای برای این عنوان پیدا نشد.", "No synopsis was found for this title."));
        DetMachine.Visibility = m.OverviewFaMachine && m.DisplayOverview == m.OverviewFa ? Visibility.Visible : Visibility.Collapsed;
        var people = new List<string>();
        if (!string.IsNullOrWhiteSpace(m.Director)) people.Add((m.IsSeries ? L.T("سازنده: ", "Creator: ") : L.T("کارگردان: ", "Director: ")) + m.Director);
        if (m.Cast.Count > 0) people.Add(L.T("بازیگران: ", "Cast: ") + string.Join(L.T("، ", ", "), m.Cast.Take(6)));
        SetBidiText(DetPeople, string.Join("\n", people));
        DetSources.Text = L.T("اطلاعات از ", "Info from ") + m.Sources;
        if (!m.Found)
        {
            DetKind.Text = L.T("شناسایی نشده", "Not identified");
            SetBidiText(DetOverview, L.T("نوا از روی نام این فایل نتوانست فیلم یا سریالش را پیدا کند. نام درست را در کادر بالا بنویسید تا پوستر و اطلاعاتش بیاید.", "Nava couldn't find a movie or series from this file name. Type the correct name in the box above to get its poster and details."));
            DetSources.Text = "";
        }
    }

    private async Task LoadEpisodesAsync(ShelfItem s)
    {
        var src = s.Latest.Source;
        var files = await Task.Run(() => LibraryService.FindEpisodes(src, s.Key));
        if (_details != s) return;
        _episodeFiles = files;
        var seasons = files.Select(f => f.Season).Distinct().OrderBy(x => x).ToList();
        _detailsSeason = s.Latest.Season is { } ls && seasons.Contains(ls) ? ls : seasons.FirstOrDefault(1);
        SeasonPanel.Children.Clear();
        foreach (var season in seasons)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                GroupName = "season",
                Content = L.T("فصل ", "Season ") + Fa.Num(season),
                IsChecked = season == _detailsSeason,
            };
            var sn = season;
            rb.Click += async (_, _) =>
            {
                _detailsSeason = sn;
                ShowSeason(s, sn);
                await MetadataService.EnsureSeasonAsync(s.Meta, sn);
                if (_details == s && _detailsSeason == sn) ShowSeason(s, sn);
            };
            SeasonPanel.Children.Add(rb);
        }
        SeasonPanel.Visibility = seasons.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        ShowSeason(s, _detailsSeason);
        await MetadataService.EnsureSeasonAsync(s.Meta, _detailsSeason);
        if (_details == s) ShowSeason(s, _detailsSeason);
    }

    private void ShowSeason(ShelfItem s, int season)
    {
        EpisodesEmpty.Visibility = _episodeFiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var rows = new List<EpisodeRow>();
        foreach (var f in _episodeFiles.Where(e => e.Season == season))
        {
            var info = s.Meta.Episode(f.Season, f.Episode);
            var h = HistoryService.Find(f.Path);
            var name = info?.Name ?? f.NameHint;
            rows.Add(new EpisodeRow
            {
                Path = f.Path,
                Season = f.Season,
                Number = f.Episode,
                NumberEnd = f.EpisodeEnd,
                Title = string.IsNullOrWhiteSpace(name) ? L.T("قسمت ", "Episode ") + Fa.Num(f.Episode) : name!,
                Meta = Fa.Join(new[]
                {
                    info?.Runtime is { } r and > 0 ? Fa.Duration(r * 60) : h?.Duration is > 0 ? Fa.Duration(h.Duration) : null,
                    Fa.JalaliDate(info?.AirDate),
                    info?.Rating is { } rt and > 0 ? "★ " + Fa.Num(rt, "0.0") : null,
                }),
                Overview = info?.DisplayOverview,
                Progress = h?.Progress ?? 0,
                Watched = h?.IsFinished == true,
                IsLast = h != null && ReferenceEquals(h, s.Latest),
                Info = info,
                Still = info?.StillFile is { } sf && File.Exists(sf) ? sf : h?.Thumbnail,
            });
        }
        EpisodeList.ItemsSource = rows;
        _ = LoadStillsAsync(s, rows);
    }

    private async Task LoadStillsAsync(ShelfItem s, List<EpisodeRow> rows)
    {
        foreach (var r in rows)
        {
            if (r.Info?.StillUrl == null || r.Info.StillFile != null && File.Exists(r.Info.StillFile)) continue;
            var path = await MetadataService.EpisodeStillAsync(s.Meta, r.Info);
            if (_details != s || !ReferenceEquals(EpisodeList.ItemsSource, rows)) return;
            if (path != null) r.Still = path;
        }
    }

    private void OnEpisodeClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is EpisodeRow r) PlayFile(r.Path);
    }

    private void OnDetailsPlay(object sender, RoutedEventArgs e)
    {
        if (_details is not { } s) return;
        CloseDetails(animate: false);
        PlayShelf(s);
    }

    private void OnDetailsReveal(object sender, RoutedEventArgs e)
    {
        if (_details is { } s) Reveal(s.Latest.Source);
    }

    private void OnDetailsCorrectToggle(object sender, RoutedEventArgs e)
    {
        CorrectBox.Visibility = CorrectBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (CorrectBox.Visibility == Visibility.Visible) { CorrectTitle.Focus(); CorrectTitle.SelectAll(); }
    }

    private void OnDetailsBackdrop(object sender, MouseButtonEventArgs e) => CloseDetails();
    private void OnDetailsClose(object sender, RoutedEventArgs e) => CloseDetails();

    private void CloseDetails(bool animate = true)
    {
        if (DetailsHost.Visibility != Visibility.Visible) return;
        _details = null;
        if (!animate)
        {
            DetailsHost.BeginAnimation(OpacityProperty, null);
            DetailsHost.Visibility = Visibility.Collapsed;
            return;
        }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
        fade.Completed += (_, _) =>
        {
            if (_details != null) return; // reopened meanwhile
            DetailsHost.Visibility = Visibility.Collapsed;
            DetailsHost.BeginAnimation(OpacityProperty, null);
        };
        DetailsHost.BeginAnimation(OpacityProperty, fade);
    }

    // ------------------------------------------------------------------ recognition corrections

    private void OnCorrectKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) { OnCorrectSearch(sender, e); e.Handled = true; }
    }

    private async void OnCorrectSearch(object sender, RoutedEventArgs e)
    {
        var title = CorrectTitle.Text.Trim();
        if (title.Length == 0) return;
        await ApplyCorrectionAsync(title, ParseYear(CorrectYear.Text), ignore: false);
    }

    private async void OnCorrectAuto(object sender, RoutedEventArgs e) => await ApplyCorrectionAsync(null, null, ignore: false);
    private async void OnCorrectIgnore(object sender, RoutedEventArgs e) => await ApplyCorrectionAsync(null, null, ignore: true);

    /// <summary>"2014", "۲۰۱۴", or a solar year "۱۳۹۳" (→ 2014).</summary>
    private static int? ParseYear(string text)
    {
        var digits = new string(text.Select(c => c is >= '۰' and <= '۹' ? (char)('0' + (c - '۰')) : c is >= '٠' and <= '٩' ? (char)('0' + (c - '٠')) : c).Where(char.IsAsciiDigit).ToArray());
        if (!int.TryParse(digits, out var y)) return null;
        if (y is >= 1300 and <= 1420) y += 621;
        return y is >= 1880 and <= 2100 ? y : null;
    }

    private async Task ApplyCorrectionAsync(string? title, int? year, bool ignore)
    {
        if (_details is not { } s) return;
        var p = MetadataService.ParseForCorrection(s.Latest.Source);
        CorrectStatus.Visibility = Visibility.Visible;
        CorrectStatus.Text = ignore ? "" : L.T("در حال جستجو…", "Searching…");
        CorrectSearch.IsEnabled = false;
        MediaMeta? m;
        try { m = await MetadataService.CorrectAsync(p, title, year, ignore); }
        finally { CorrectSearch.IsEnabled = true; }

        if (ignore)
        {
            foreach (var entry in s.Entries) LibraryService.Detach(entry);
            _window.Vm.OnRecognitionCorrected(p.Key);
            CloseDetails();
            _window.ShowToast("\uE711", L.T("این عنوان دیگر شناسایی نمی‌شود.", "This title won't be identified any more."));
            return;
        }
        if (m == null)
        {
            CorrectStatus.Text = L.T("چیزی با این نام پیدا نشد — املای نام یا سال را بررسی کنید (یا اینترنت در دسترس نیست).", "Nothing found with this name — check the spelling or the year (or the internet isn't reachable).");
            return;
        }
        foreach (var entry in s.Entries) LibraryService.Attach(entry, MediaNameParser.Parse(entry.Source) ?? p, m);
        LibraryService.Rebuild();
        _window.Vm.OnRecognitionCorrected(p.Key);
        var fresh = LibraryService.Shelf.FirstOrDefault(x => x.Key == s.Key) ?? new ShelfItem { Key = s.Key, Meta = m, Entries = s.Entries };
        ShowDetails(fresh);
        _window.ShowToast("\uE73E", L.T("شناسایی شد: ", "Identified: ") + m.DisplayTitle);
    }

    // ------------------------------------------------------------------ test hooks (NAVA_TEST=1)

    internal void TestScroll(double offset) => HomeScroll.ScrollToVerticalOffset(offset);
    internal void TestDetailsScroll(double offset) => DetailsScroll.ScrollToVerticalOffset(offset);

    internal void TestDetails(int index, bool correct)
    {
        if (index >= 0 && index < LibraryService.Shelf.Count) ShowDetails(LibraryService.Shelf[index], correct);
    }

    internal void TestIdentify(string sourcePart)
    {
        var h = HistoryService.Items.FirstOrDefault(i => i.Source.Contains(sourcePart, StringComparison.OrdinalIgnoreCase));
        if (h != null) OnHistoryIdentify(new FrameworkElement { Tag = h }, new RoutedEventArgs());
    }

    internal void TestCorrect(string title, string year)
    {
        CorrectTitle.Text = title;
        CorrectYear.Text = year;
        OnCorrectSearch(this, new RoutedEventArgs());
    }

    // ------------------------------------------------------------------ helpers

    private static void SetBidiText(TextBlock tb, string? text)
    {
        tb.Text = text ?? "";
        tb.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        if (string.IsNullOrWhiteSpace(text)) return;
        bool rtl = MainWindow.StartsRtl(text);
        tb.FlowDirection = rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        tb.TextAlignment = Controls.Bidi.StartEdge(rtl);
    }

    private static BitmapImage? LoadImage(string? path, int width)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = width;
            bmp.UriSource = new Uri(path);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private void OnClearHistory(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(_window, L.T("فهرست «تازه تماشا کرده‌اید» پاک شود؟", "Clear the “Recently watched” list?"), L.T("نوا پلیر", "Nava Player"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No, L.BoxOptions) == MessageBoxResult.Yes)
            HistoryService.Clear();
    }
}
