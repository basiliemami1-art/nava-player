using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class MediaLibraryPage : UserControl
{
    /// <summary>One line of the list; its texts are worked out once, its poster arrives when the line is shown.</summary>
    public sealed class Row : INotifyPropertyChanged
    {
        public Row(CatalogEntry entry, HistoryEntry? history, MediaMeta? meta)
        {
            Entry = entry; History = history; Meta = meta;
            Title = entry.Audio ? entry.Title : meta?.DisplayTitle ?? entry.Title;
            Year = entry.Year ?? meta?.Year;
            Genre = entry.Audio ? entry.Genre : string.Join(L.T("، ", ", "), meta?.GenresFa ?? Array.Empty<string>());
            State = entry.Missing ? L.T("در دسترس نیست", "Unavailable") : history?.IsFinished == true ? L.T("دیده‌شده", "Watched") : history?.Position > 10 ? L.T("در حال تماشا", "Watching") : L.T("دیده‌نشده", "Unwatched");
        }
        public CatalogEntry Entry { get; }
        public HistoryEntry? History { get; }
        public MediaMeta? Meta { get; }
        public string Title { get; }
        public string Episode => Entry.EpisodeText;
        public int? Year { get; }
        public string Genre { get; }
        public string State { get; }
        /// <summary>The state worth a word under a poster: being watched or watched to the end.</summary>
        public string? StartedText => History is { } h && (h.IsFinished || h.Position > 10) || Entry.Missing ? State : null;
        public string? PosterFile => Entry.Cover ?? Meta?.PosterFile;
        public double ThumbWidth => Entry.Audio ? 38 : 26;
        /// <summary>The text searched (title, file name, artist, album).</summary>
        internal string SearchText => Title + " " + Entry.FileName + " " + Entry.Artist + " " + Entry.Album;
        private System.Windows.Media.ImageSource? _thumb;
        public System.Windows.Media.ImageSource? Thumb
        {
            get => _thumb;
            set { _thumb = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Thumb))); }
        }
        internal bool ThumbWanted;
        public event PropertyChangedEventHandler? PropertyChanged;
    }
    public sealed record EpisodeChoice(string Label, CatalogEntry? Entry);
    private readonly MainWindow _window;
    private readonly bool _music;
    private readonly DispatcherTimer _filterTimer;
    private List<Row> _all = new(), _visible = new();
    private bool _loading, _dirty;
    private readonly DispatcherTimer _refreshTimer;
    // the search index over _all (built in the background; null while it is being built)
    private SearchIndex? _search;
    private int _generation;
    private Row? _selected;
    private bool _detailsInWindow;
    public MediaLibraryPage(MainWindow window, bool music)
    {
        _window = window; _music = music;
        InitializeComponent();
        _filterTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(105), DispatcherPriority.Background, (_, _) => { _filterTimer!.Stop(); ApplyFilter(); }, Dispatcher);
        _filterTimer.Stop();
        PageTitle.Text = music ? L.T("موسیقی", "Music") : L.T("کتابخانهٔ فیلم و سریال", "Movie and series library");
        PageHint.Text = music ? L.T("آلبوم‌ها، خوانندگان و آهنگ‌های پوشه‌های شما؛ با صف پخش قابل ذخیره", "The albums, artists and songs in your folders, with a play queue you can save") : L.T("پوشه‌های شما با فصل‌بندی، وضعیت تماشا و تشخیص فایل‌های جابه‌جاشده", "Your folders with seasons, watch state and detection of moved files");
        ArtistColumn.Visibility = AlbumColumn.Visibility = TrackColumn.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        EpisodeColumn.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
        KindFilter.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
        CorrectButton.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
        QualityFilter.Visibility = music ? Visibility.Collapsed : Visibility.Visible;
        AlbumFilter.Visibility = ArtistFilter.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        KindFilter.SelectedIndex = WatchFilter.SelectedIndex = 0;
        // many changes in a row (a scan, a burst of posters arriving) make one rebuild, and none while hidden
        _refreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(300), DispatcherPriority.Background, (_, _) =>
        {
            _refreshTimer!.Stop();
            if (IsVisible) _ = RefreshNowAsync(); else _dirty = true;
        }, Dispatcher);
        _refreshTimer.Stop();
        MediaCatalog.Changed += Refresh;
        MetadataService.Changed += _ => Refresh();
        IsVisibleChanged += (_, e) => { if (e.NewValue is true && _dirty) _ = RefreshNowAsync(); };
        MediaList.LoadingRow += (_, e) => { if (e.Row.Item is Row r) RequestThumb(r); };
        MediaList.UnloadingRow += (_, e) => { if (e.Row.Item is Row r) r.ThumbWanted = false; };
        MusicQueue.Visibility = music ? Visibility.Visible : Visibility.Collapsed;
        if (music) PosterChoice.Content = L.T("آلبوم", "Albums");
        // on a narrow list the names of songs, artists and albums come before the small print
        if (music) MediaList.SizeChanged += (_, e) =>
        {
            if (!e.WidthChanged || e.NewSize.Width <= 0) return;
            StateColumn.Visibility = YearColumn.Visibility = e.NewSize.Width < 760 ? Visibility.Collapsed : Visibility.Visible;
            SizeColumn.Visibility = e.NewSize.Width < 600 ? Visibility.Collapsed : Visibility.Visible;
        };
        InitPlaylists();
        ViewMode.SelectedIndex = Math.Clamp(music ? SettingsService.Current.MusicView : SettingsService.Current.LibraryView, 0, 2);
        _ = RefreshNowAsync();
    }
    public void Refresh()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(Refresh); return; }
        _refreshTimer.Stop(); _refreshTimer.Start();
    }
    private sealed record Built(List<Row> Rows, SearchIndex Index, List<string> Genres, List<string> Years, List<string> Qualities, List<string> Albums, List<string> Artists);

    /// <summary>
    /// The rows, their order, the filter choices and the search index, worked out off the UI thread (with tens of
    /// thousands of files this takes a second or more); the page only swaps them in.
    /// </summary>
    private static Built Build(IReadOnlyList<CatalogEntry> entries, Dictionary<string, HistoryEntry> history, bool music)
    {
        var meta = new Dictionary<string, MediaMeta?>();
        MediaMeta? Meta(string? key)
        {
            if (key == null) return null;
            if (!meta.TryGetValue(key, out var m)) meta[key] = m = MetadataService.Peek(key);
            return m;
        }
        var rows = entries.Where(e => e.Audio == music)
            .Select(e => new Row(e, history.GetValueOrDefault(e.Path) ?? MediaProgressStore.Find(e.Path), Meta(e.MetaKey)))
            // sorted once here; filtering keeps this order
            .OrderBy(r => music ? r.Entry.Artist + " " + r.Entry.Album : r.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Entry.Season).ThenBy(r => r.Entry.Episode).ThenBy(r => r.Entry.Track).ToList();
        static List<string> Choices(IEnumerable<string> values) => values.Where(v => v.Length > 0).Distinct().Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        return new Built(rows, new SearchIndex(rows.Select(r => r.SearchText).ToArray()),
            Choices(rows.Select(r => r.Genre)),
            rows.Where(r => r.Year.HasValue).Select(r => r.Year!.Value).Distinct().OrderDescending().Select(y => y.ToString()).ToList(),
            Choices(rows.Select(r => r.Entry.Quality)), Choices(rows.Select(r => r.Entry.Album)), Choices(rows.Select(r => r.Entry.Artist)));
    }

    private async Task RefreshNowAsync()
    {
        _dirty = false;
        int generation = ++_generation;
        var sw = Stopwatch.StartNew();
        var history = HistoryService.Items.GroupBy(h => h.Source, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var entries = MediaCatalog.Entries;
        bool music = _music;
        if (_all.Count == 0 && entries.Count > 0) StatusText.Text = MediaCatalog.Status + L.T("، در حال آماده‌سازی فهرست…", " · preparing the list…");
        Built built;
        try { built = await Task.Run(() => Build(entries, history, music)); }
        catch (Exception ex) { Log.Warn("library: " + ex.Message); return; }
        if (generation != _generation) return; // a newer rebuild is on its way
        long background = sw.ElapsedMilliseconds; sw.Restart();
        string? selectedPath = _selected?.Entry.Path;
        _loading = true;
        _all = built.Rows;
        _search = built.Index;
        SetChoices(GenreFilter, L.T("همهٔ ژانرها", "All genres"), built.Genres);
        SetChoices(YearFilter, L.T("همهٔ سال‌ها", "All years"), built.Years);
        SetChoices(QualityFilter, L.T("همهٔ کیفیت‌ها", "All qualities"), built.Qualities);
        SetChoices(AlbumFilter, L.T("همهٔ آلبوم‌ها", "All albums"), built.Albums);
        SetChoices(ArtistFilter, L.T("همهٔ خوانندگان", "All artists"), built.Artists);
        RefreshButton.IsEnabled = !MediaCatalog.IsScanning;
        _loading = false;
        if (_playlist != null) await LoadPlaylistRowsAsync(); else ApplyFilter();
        if (selectedPath != null) MediaList.SelectedItem = _visible.FirstOrDefault(r => r.Entry.Path == selectedPath);
        if (background + sw.ElapsedMilliseconds > 150)
            Log.Info($"library: {_all.Count} rows rebuilt in {background} ms in the background, {sw.ElapsedMilliseconds} ms on the UI thread");
    }

    /// <summary>The poster of a line that came into view, from the cache or decoded in the background.</summary>
    private void RequestThumb(Row row)
    {
        if (row.Thumb != null || row.PosterFile is not { } file) return;
        double scale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleY;
        int h = (int)Math.Round(38 * scale);
        if (PosterCache.Peek(file, 0, h) is { } known) { row.Thumb = known; return; }
        row.ThumbWanted = true;
        _ = PosterCache.LoadAsync(file, 0, h, () => row.ThumbWanted).ContinueWith(t =>
        {
            if (t.Result is { } image && row.ThumbWanted) row.Thumb = image;
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }
    private static void SetChoices(ComboBox box, string first, IReadOnlyList<string> values)
    {
        var selected = box.SelectedItem as string;
        box.ItemsSource = new[] { first }.Concat(values).ToList();
        box.SelectedItem = selected; if (box.SelectedIndex < 0) box.SelectedIndex = 0;
    }
    private void OnFilter(object sender, RoutedEventArgs e)
    {
        if (_loading || _filterTimer == null) return;
        _filterTimer.Stop(); _filterTimer.Start();
    }
    private void ApplyFilter()
    {
        var q = Query.Text.Trim(); int kind = KindFilter.SelectedIndex, watch = WatchFilter.SelectedIndex;
        // the words of the query through the index (all lines while it is still being built: checked one by one)
        IEnumerable<Row> found = _playlist == null ? _all : _playlistRows;
        if (q.Length > 0)
        {
            if (_playlist == null && _search != null && _search.Count == _all.Count) found = (_search.Find(q) ?? Enumerable.Range(0, _all.Count).ToList()).Select(i => _all[i]);
            else
            {
                var words = SearchIndex.Words(q);
                found = found.Where(r => { var t = SearchIndex.Fold(r.SearchText); return words.All(w => t.Contains(w, StringComparison.Ordinal)); });
            }
        }
        _visible = found.Where(r =>
            (_music || kind <= 0 || (kind == 2) == (r.Entry.SeriesKey != null))
            && (watch <= 0 || watch == 1 && r.State == L.T("دیده‌نشده", "Unwatched") || watch == 2 && r.State == L.T("در حال تماشا", "Watching") || watch == 3 && r.State == L.T("دیده‌شده", "Watched") || watch == 4 && r.Entry.Missing)
            && (GenreFilter.SelectedIndex <= 0 || r.Genre == GenreFilter.SelectedItem as string)
            && (YearFilter.SelectedIndex <= 0 || r.Year?.ToString() == YearFilter.SelectedItem as string)
            && (_music || QualityFilter.SelectedIndex <= 0 || r.Entry.Quality == QualityFilter.SelectedItem as string)
            && (!_music || AlbumFilter.SelectedIndex <= 0 || r.Entry.Album == AlbumFilter.SelectedItem as string)
            && (!_music || ArtistFilter.SelectedIndex <= 0 || r.Entry.Artist == ArtistFilter.SelectedItem as string)).ToList();
        MediaList.ItemsSource = _visible;
        int active = new[] { KindFilter, WatchFilter, GenreFilter, QualityFilter, ArtistFilter, AlbumFilter, YearFilter }
            .Count(box => box.SelectedIndex > 0);
        FiltersButton.Content = L.T("فیلترها", "Filters") + (active == 0 ? "" : L.Sep + Fa.Num(active));
        ShowEmptyState();
        RefreshGallery();
        StatusText.Text = _playlist != null ? L.T($"پلی‌لیست «{_playlist.Name}»", $"Playlist “{_playlist.Name}”") + L.Sep + Songs(_visible.Count) : MediaCatalog.Status + L.Sep + Fa.Num(_visible.Count) + L.T(" نتیجه", " results");
    }
    /// <summary>Test hook: rebuild now and search, timing both.</summary>
    internal async void TestSearch(string query)
    {
        var sw = Stopwatch.StartNew();
        if (query == "!refresh") { await RefreshNowAsync(); Log.Info($"library test: {_all.Count} rows rebuilt in {sw.ElapsedMilliseconds} ms"); return; }
        _loading = true; Query.Text = query; _loading = false;
        sw.Restart();
        ApplyFilter();
        Log.Info($"library test: '{query}' -> {_visible.Count} of {_all.Count} in {sw.Elapsed.TotalMilliseconds:0.0} ms (index {(_search != null ? "ready" : "building")}); first: {string.Join(" | ", _visible.Take(3).Select(r => r.Entry.FileName))}");
    }
    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = L.T("پوشهٔ فیلم، سریال یا موسیقی", "Movie, series or music folder"), Multiselect = true };
        if (dlg.ShowDialog() == true) foreach (var path in dlg.FolderNames) MediaCatalog.AddFolder(path);
    }
    private void OnServers(object sender, RoutedEventArgs e) => _window.OpenServers();
    private void OnMusicQueue(object sender, RoutedEventArgs e)
    {
        _window.ShowPage("player");
        _window.Player.OpenDrawer("playlist");
    }
    private void OnManage(object sender, RoutedEventArgs e) => new LibraryStorageWindow(_window).ShowDialog();
    private async void OnRefresh(object sender, RoutedEventArgs e) => await MediaCatalog.RefreshAsync();
    private void OnPlayAll(object sender, RoutedEventArgs e) => Play(_visible.Select(r => r.Entry));
    private void OnAppend(object sender, RoutedEventArgs e) => Play(MediaList.SelectedItems.Count > 0 ? MediaList.SelectedItems.Cast<Row>().Select(r => r.Entry) : _visible.Select(r => r.Entry), true);
    private async void Play(IEnumerable<CatalogEntry> entries, bool append = false, string? start = null)
    {
        var paths = entries.Where(e => !e.Missing).Select(e => e.Path).ToList();
        // one question per network drive, asked in the background: every file of a drive that is off would take as long to say no
        foreach (var place in paths.GroupBy(p => FileProbe.NetworkPlace(p) ?? "", StringComparer.OrdinalIgnoreCase).Where(g => g.Key.Length > 0).ToList())
        {
            var first = place.FirstOrDefault(p => p == start) ?? place.First();
            if (!await _window.FindFileAsync(first)) paths = paths.Except(FileProbe.IsAway(first) ? place : new[] { first }).ToList();
        }
        paths.RemoveAll(p => FileProbe.NetworkPlace(p) == null && !File.Exists(p));
        if (paths.Count == 0) { StatusText.Text = L.T("فایل قابل پخشی در این انتخاب نیست.", "There's no playable file in this selection."); return; }
        _window.Vm.PlayCatalog(paths, start, append);
        if (!append) _window.ShowPage("player");
    }
    private void OnPlaySelected(object sender, RoutedEventArgs e)
    {
        if (MediaList.SelectedItem is not Row row || row.Entry.Missing) return;
        var sequence = row.Entry.SeriesKey != null ? _all.Where(r => r.Entry.SeriesKey == row.Entry.SeriesKey).OrderBy(r => r.Entry.Season).ThenBy(r => r.Entry.Episode).Select(r => r.Entry)
            : _music ? _visible.Select(r => r.Entry) : new[] { row.Entry };
        // Prefer one copy per episode, while retaining the selected version.
        if (row.Entry.SeriesKey != null) sequence = sequence.GroupBy(e => (e.Season, e.Episode)).Select(g => g.FirstOrDefault(e => e.Path == row.Entry.Path) ?? g.First(e => !e.Missing || g.All(x => x.Missing)));
        Play(sequence, start: row.Entry.Path);
    }
    private void OnLocate(object sender, RoutedEventArgs e)
    {
        if (_selected == null) return;
        var directory = Path.GetDirectoryName(_selected.Entry.Path);
        if (directory != null && Directory.Exists(directory)) Process.Start(new ProcessStartInfo("explorer.exe") { ArgumentList = { "/select,", _selected.Entry.Path }, UseShellExecute = false });
    }
    private void OnCorrect(object sender, RoutedEventArgs e)
    {
        if (_selected == null || _music) return;
        var entry = _selected.Entry;
        var dialog = new Window { Owner = Window.GetWindow(this), Title = L.T("اصلاح شناسایی فیلم یا سریال", "Fix movie or series identification"), Width = 480, Height = 290, WindowStartupLocation = WindowStartupLocation.CenterOwner, FlowDirection = L.Flow };
        dialog.SetResourceReference(BackgroundProperty, "Bg1"); dialog.SetResourceReference(ForegroundProperty, "Text"); dialog.SetResourceReference(FontFamilyProperty, "UiFont");
        var body = new StackPanel { Margin = new Thickness(20) }; dialog.Content = body;
        body.Children.Add(new TextBlock { Text = L.T("نام درست و سال را وارد کنید؛ نام فایل تغییر نمی‌کند.", "Enter the correct name and year; the file name doesn't change."), TextWrapping = TextWrapping.Wrap });
        var title = new TextBox { Text = _selected.Title, Margin = new Thickness(0, 12, 0, 8) };
        var year = new TextBox { Text = _selected.Year?.ToString() ?? "", Tag = L.T("سال (اختیاری)", "Year (optional)") }; body.Children.Add(title); body.Children.Add(year);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 6) }; body.Children.Add(status);
        var search = new Button { Content = L.T("جستجو و ذخیره", "Search and save"), Margin = new Thickness(0, 8, 0, 0) }; search.SetResourceReference(StyleProperty, "PrimaryButton"); body.Children.Add(search);
        search.Click += async (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(title.Text)) { status.Text = L.T("نام عنوان را وارد کنید.", "Enter the title."); return; }
            search.IsEnabled = false; status.Text = L.T("در حال جستجو…", "Searching…");
            try
            {
                var parsed = MetadataService.ParseForCorrection(entry.Path);
                int? requestedYear = int.TryParse(year.Text, out int y) ? y : null;
                var meta = await MetadataService.CorrectAsync(parsed, title.Text, requestedYear, false);
                if (meta == null) { status.Text = L.T("عنوانی پیدا نشد؛ نام، سال یا اتصال را بررسی کنید.", "No title found; check the name, the year or the connection."); return; }
                foreach (var history in HistoryService.Items.Where(h => h.MetaKey == parsed.Key || h.Source == entry.Path)) LibraryService.Attach(history, MediaNameParser.Parse(history.Source) ?? parsed, meta);
                _window.Vm.OnRecognitionCorrected(parsed.Key); Refresh(); dialog.Close();
            }
            catch (Exception ex) { status.Text = ex.Message; }
            finally { search.IsEnabled = true; }
        };
        dialog.ShowDialog();
    }
    private async void OnSelection(object sender, SelectionChangedEventArgs e)
    {
        if (MediaList.SelectedItem is not Row row) return;
        _selected = row;
        ArrangeDetails();
        DetailTitle.Text = row.Title;
        DetailInfo.Text = string.Join(L.Sep, new[] { row.Entry.Artist, row.Entry.Album, row.Genre, row.State, row.Entry.SizeText }.Where(s => s.Length > 0));
        FilePath.Text = row.Entry.Path;
        Cover.Source = null; Cover.Visibility = Visibility.Collapsed;
        if (row.PosterFile is { } poster)
        {
            // decoded in the background: moving through the list with the arrow keys does not wait for it
            var image = PosterCache.Peek(poster, 400, 0) ?? await PosterCache.LoadAsync(poster, 400, 0, () => _selected == row);
            if (_selected == row && image != null) { Cover.Source = image; Cover.Visibility = Visibility.Visible; }
        }
        if (_selected != row) return;
        if (row.Entry.SeriesKey == null) { Seasons.Visibility = Visibility.Collapsed; Episodes.ItemsSource = null; SeriesSummary.Text = ""; }
        else
        {
            var seasons = _all.Where(r => r.Entry.SeriesKey == row.Entry.SeriesKey).Select(r => r.Entry.Season ?? 1).Distinct().Order().ToList();
            Seasons.ItemsSource = seasons; Seasons.SelectedItem = row.Entry.Season ?? seasons.FirstOrDefault(); Seasons.Visibility = Visibility.Visible; UpdateEpisodes();
        }
        if (!_music && row.Meta == null && !row.Entry.Missing && MetadataService.ParseFile(row.Entry.Path) is { } parsed)
        {
            var meta = await MetadataService.GetAsync(parsed);
            if (_selected == row && meta != null) { DetailTitle.Text = meta.DisplayTitle; DetailInfo.Text += "\n" + meta.DisplayOverview; UpdateEpisodes(); }
        }
    }
    private void OnSeason(object sender, SelectionChangedEventArgs e) => UpdateEpisodes();
    private void UpdateEpisodes()
    {
        if (_selected?.Entry.SeriesKey is not { } key || Seasons.SelectedItem is not int season) return;
        var entries = _all.Where(r => r.Entry.SeriesKey == key && (r.Entry.Season ?? 1) == season).OrderBy(r => r.Entry.Episode).ToList();
        var choices = entries.Select(r => new EpisodeChoice(r.Entry.EpisodeText + L.Sep + r.State + L.Sep + r.Entry.FileName, r.Entry)).ToList();
        var available = entries.Where(r => !r.Entry.Missing).SelectMany(r => Enumerable.Range(r.Entry.Episode ?? 0, Math.Clamp((r.Entry.EpisodeEnd ?? r.Entry.Episode ?? 0) - (r.Entry.Episode ?? 0) + 1, 1, 100))).ToHashSet();
        var meta = MetadataService.Peek(key);
        var known = meta?.Episodes.Values.Where(ep => ep.Season == season).Select(ep => ep.Number).ToList() ?? new();
        if (known.Count == 0 && available.Count > 0) known = Enumerable.Range(1, available.Max()).ToList();
        var missing = known.Where(n => n > 0 && !available.Contains(n)).Distinct().Order().ToList();
        choices.AddRange(missing.Select(n => new EpisodeChoice(L.T($"S{season:00}E{n:00}، فایل موجود نیست", $"S{season:00}E{n:00} · file missing"), null)));
        Episodes.ItemsSource = choices;
        SeriesSummary.Text = L.T("فصل ", "Season ") + Fa.Num(season) + L.Sep + Fa.Num(available.Count) + L.T(" قسمت موجود، ", " episodes available · ") + Fa.Num(missing.Count) + L.T(" قسمت ناموجود\nبرای انتخاب نسخه، روی فایل دلخواه دوبار کلیک کنید.", " episodes missing\nTo choose a version, double-click the file you want.");
    }
    private void OnEpisode(object sender, MouseButtonEventArgs e)
    {
        if (Episodes.SelectedItem is EpisodeChoice { Entry: { Missing: false } entry }) Play(new[] { entry });
    }
    private void OnPageSize(object sender, SizeChangedEventArgs e)
    {
        if (DetailPanel == null || _detailsInWindow) return;
        bool compact = _compact = e.NewSize.Width < 850;
        bool shortWindow = e.NewSize.Height < 550;
        PageLayout.Margin = compact ? new Thickness(16) : new Thickness(24);
        PageTitle.FontSize = compact ? 24 : 32;
        if (!_music) PageTitle.Text = compact ? L.T("کتابخانه", "Library") : L.T("کتابخانهٔ فیلم و سریال", "Movie and series library");
        PageHint.Visibility = compact || shortWindow ? Visibility.Collapsed : Visibility.Visible;
        Query.Width = compact ? 170 : 230;
        if (compact && WatchFilter.Parent != ExtraFilters)
        {
            ((Panel)WatchFilter.Parent).Children.Remove(WatchFilter);
            ExtraFilters.Children.Insert(0, WatchFilter);
        }
        else if (!compact && WatchFilter.Parent == ExtraFilters)
        {
            ExtraFilters.Children.Remove(WatchFilter);
            ((Panel)KindFilter.Parent).Children.Insert(2, WatchFilter);
        }
        GenreFilter.Width = 150; YearFilter.Width = 135;
        QualityFilter.Width = 158; WatchFilter.Width = 158;
        ArtistFilter.Width = compact ? 140 : 150; AlbumFilter.Width = compact ? 145 : 175;
        DetailRow.Height = new GridLength(0);
        Grid.SetColumn(DetailPanel, 1); Grid.SetRow(DetailPanel, 0);
        DetailButton.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        ArrangeDetails();
    }
    private bool _compact;
    /// <summary>The side panel takes its place only once there is something to tell.</summary>
    private void ArrangeDetails()
    {
        if (_detailsInWindow) return;
        bool shown = !_compact && _selected != null;
        DetailColumn.Width = shown ? new GridLength(320) : new GridLength(0);
        DetailPanel.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Margin = new Thickness(24, 0, 0, 0);
    }
    private void OnDetails(object sender, RoutedEventArgs e)
    {
        if (_selected == null) { StatusText.Text = L.T("ابتدا یک رسانه انتخاب کنید.", "Choose an item first."); return; }
        _detailsInWindow = true; ContentGrid.Children.Remove(DetailPanel);
        var dialog = new Window { Owner = Window.GetWindow(this), Title = L.T("اطلاعات و قسمت‌ها", "Info and episodes"), Width = 520, Height = Math.Min(660, SystemParameters.WorkArea.Height * .85), WindowStartupLocation = WindowStartupLocation.CenterOwner, FlowDirection = L.Flow };
        dialog.SetResourceReference(BackgroundProperty, "Bg1"); dialog.SetResourceReference(ForegroundProperty, "Text"); dialog.SetResourceReference(FontFamilyProperty, "UiFont");
        DetailPanel.Margin = new Thickness(20); DetailPanel.Visibility = Visibility.Visible; dialog.Content = DetailPanel;
        try { dialog.ShowDialog(); }
        finally { dialog.Content = null; ContentGrid.Children.Add(DetailPanel); _detailsInWindow = false; ArrangeDetails(); }
    }
}
