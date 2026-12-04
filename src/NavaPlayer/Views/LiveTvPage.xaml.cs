using System.Collections.Concurrent;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Controls;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>
/// Live TV like a TV set: channel groups (with "recently watched" and "usually at this hour"), the
/// channel list with what is on, and a stage where the chosen channel plays while browsing — its light
/// spilling around the picture. A guide grid shows every channel's programmes on a time line (watch
/// what is on, replay what was, be reminded of what is coming). An Xtream account also brings its films
/// and series. Sources: the viewer's IPTV account, M3U lists, and the built-in Persian channel lists.
/// </summary>
public partial class LiveTvPage : UserControl, IGuideContext
{
    // ------------------------------------------------------------ rows

    public sealed record GroupRow(string Key, string Name, string Glyph, int Count, Brush GlyphBrush, Brush GlyphBack)
    {
        public string CountText => Fa.Digits(Count.ToString());
        /// <summary>"Recently watched" and "usually at this hour" come from the viewer's history, which can be cleared.</summary>
        public Visibility ClearVisibility => Key is "recent" or "usual" ? Visibility.Visible : Visibility.Collapsed;
        public string ClearTip => Key == "recent" ? L.T("پاک کردن تاریخچهٔ شبکه‌های دیده‌شده", "Clear the history of watched channels") : L.T("پاک کردن آنچه از ساعت‌های تماشای شما یاد گرفته شده", "Clear what was learned from your viewing hours");
    }

    public sealed partial class ChannelRow : ObservableObject
    {
        public IptvChannel Channel { get; }
        public string Name => Channel.Name;
        public string CleanName { get; }
        public string? Country { get; }
        public string NumberText => Fa.Digits(Channel.Number.ToString());
        public string Initial { get; }
        public string? QualityText { get; }
        public Brush? QualityBrush { get; }
        public Visibility QualityVisibility => QualityText != null ? Visibility.Visible : Visibility.Collapsed;
        public Visibility ArchiveVisibility => Channel.ArchiveDays > 0 ? Visibility.Visible : Visibility.Collapsed;
        [ObservableProperty] private Visibility _captionVisibility = Visibility.Collapsed;
        public bool HasCaptions => CaptionVisibility == Visibility.Visible;
        public void RefreshCaptions() => CaptionVisibility = PlayerViewModel.HasKnownCaptions(Channel.Key) ? Visibility.Visible : Visibility.Collapsed;
        [ObservableProperty] private ImageSource? _logo;
        [ObservableProperty] private Brush? _tileBrush;
        [ObservableProperty] private Brush? _tileStroke;
        [ObservableProperty] private string _nowText = "";
        [ObservableProperty] private string _healthText = "";
        [ObservableProperty] private string _timeLeftText = "";
        [ObservableProperty] private GridLength _doneWidth = new(0, GridUnitType.Star);
        [ObservableProperty] private GridLength _leftWidth = new(1, GridUnitType.Star);
        [ObservableProperty] private Visibility _programVisibility = Visibility.Collapsed;
        [ObservableProperty] private Visibility _playingVisibility = Visibility.Collapsed;
        [ObservableProperty] private Visibility _numberVisibility = Visibility.Visible;
        [ObservableProperty] private string _starGlyph = "\uE734";
        [ObservableProperty] private Brush _starBrush = Brushes.Gray;
        [ObservableProperty] private double _rowOpacity = 1;
        /// <summary>A programme the search found on this channel (shown instead of what is on now).</summary>
        public EpgProgramme? Match { get; set; }

        public ChannelRow(IptvChannel c)
        {
            Channel = c;
            (CleanName, Country) = IptvService.CleanName(c.Name);
            Initial = CleanName.Length > 0 ? CleanName[..1].ToUpperInvariant() : "?";
            QualityText = IptvService.QualityTag(c);
            QualityBrush = QualityText switch { "4K" => Q4K, "FHD" => QFhd, "HD" => QHd, "SD" => QSd, _ => null };
        }

        // one brush per kind, shared by thousands of rows
        private static readonly Brush Q4K = Gradient(0xFFF5B83D, 0xFFE0783A), QFhd = Gradient(0xFF7C6CFF, 0xFF4EA8FF), QHd = Gradient(0xFF2BB5A0, 0xFF3D9BD6),
            QSd = Frozen(new SolidColorBrush(Color.FromArgb(0x99, 0x80, 0x80, 0x90)));
        private static Brush Gradient(uint a, uint b) => Frozen(new LinearGradientBrush(C(a), C(b), new Point(0, 0), new Point(1, 1)));
        private static Brush Frozen(Brush b) { b.Freeze(); return b; }
        internal static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);
    }

    public sealed record CategoryRow(string Id, string Name, int Count)
    {
        public string CountText => Fa.Digits(Count.ToString());
    }

    public sealed partial class PosterRow : ObservableObject
    {
        public XtreamItem Item { get; }
        public bool IsSeries { get; }
        public string Name => Item.Name;
        public string Glyph => IsSeries ? "\uE8A9" : "\uE8B2";
        public string Sub { get; }
        public string RatingText => Fa.Digits(Item.Rating.ToString("0.#"));
        public Visibility RatingVisibility => Item.Rating > 0 ? Visibility.Visible : Visibility.Collapsed;
        [ObservableProperty] private ImageSource? _poster;

        public PosterRow(XtreamItem item, bool series)
        {
            Item = item;
            IsSeries = series;
            Sub = Fa.Join(new[] { item.Year is { Length: 4 } y ? Fa.Digits(y) : null, series ? L.T("سریال", "Series") : null });
        }
    }

    public sealed record GuideRow(EpgProgramme P, string TimeText, string Title, string Tag, string Glyph, string Hint, Brush TimeBrush, Brush TitleBrush, bool Playable);

    public sealed record EpisodeRow(XtreamEpisode E, string NumberText, string Title, string Sub);

    // ------------------------------------------------------------ state

    private MainWindow _window = null!;
    private IptvPlaylist? _list;
    private List<ChannelRow> _rows = new();
    private Dictionary<string, ChannelRow> _byKey = new();
    private string _group = "*";
    private string _tab = "live";
    private ChannelRow? _selected;
    private CancellationTokenSource? _loadCts;
    private readonly DispatcherTimer _guideTimer;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _numberTimer;
    private string _typedNumber = "";
    private bool _initialised;
    private (string Source, string Channel)? _pendingTune;

    // the guide grid's window on the time line
    private DateTime _gStart;
    private const double GuideMinutes = 180;

    // films / series
    private List<XtreamItem>? _vod, _series;
    private List<XtreamCategory>? _vodCats, _seriesCats;
    private string _category = "*";
    private List<PosterRow> _libRows = new();
    private int _libShown;
    private const int Page = 120;
    private PosterRow? _detail;
    private List<XtreamEpisode> _episodes = new();
    private int _season;

    public LiveTvPage()
    {
        InitializeComponent();
        _guideTimer = new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => { UpdateGuide(); UpdateSelected(); RefreshGuideGrid(); }, Dispatcher);
        _searchDebounce = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => { _searchDebounce!.Stop(); ApplySearch(); }, Dispatcher);
        _searchDebounce.Stop();
        _numberTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(1100), DispatcherPriority.Background, (_, _) => { _numberTimer!.Stop(); JumpToNumber(); }, Dispatcher);
        _numberTimer.Stop();
        GuideRowView.Context = this;
        _gStart = GuideNowStart();
        BuildAmbient();
    }

    /// <summary>The slot the main window places the video window over (the preview).</summary>
    public FrameworkElement PreviewArea => PreviewSlot;
    public bool PreviewVisible => _tab == "live" && LivePane.IsVisible && Stage.IsVisible && PreviewSlot.ActualWidth > 1;

    public void Initialize(MainWindow window)
    {
        _window = window;
        // a channel just showed captions: its mark, and the "with subtitles" group
        PlayerViewModel.CaptionChannelsChanged += () => Dispatcher.BeginInvoke(() =>
        {
            foreach (var r in _rows) r.RefreshCaptions();
            if (_rows.Count > 0) BuildGroups();
        });
        InitializeChannelImprovements();
        if (SettingsService.Current.IptvRailWidth is >= RailMin and <= RailMax and var rail) RailColumn.Width = new GridLength(rail);
        _window.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PlayerViewModel.HasMedia) or nameof(PlayerViewModel.IsResolving) or nameof(PlayerViewModel.IsBuffering)
                or nameof(PlayerViewModel.ErrorText) or nameof(PlayerViewModel.Title) or nameof(PlayerViewModel.IsMuted))
                Dispatcher.BeginInvoke(UpdatePreviewState, DispatcherPriority.Background);
        };
        _window.Vm.Ambient.Sampled += c => Dispatcher.BeginInvoke(() => ApplyAmbient(c), DispatcherPriority.Background);
    }

    public void OnShown()
    {
        _guideTimer.Start();
        UpdatePreviewState();
        if (_initialised) { RefreshHistoryGroups(); UpdateGuide(); UpdateSelected(); RefreshGuideGrid(); return; }
        _initialised = true;
        FillSources(SettingsService.Current.IptvLastSource);
    }

    public void OnHidden()
    {
        _guideTimer.Stop();
        UpdateAmbientSampling();
    }

    // ------------------------------------------------------------ sources

    private void FillSources(string? select)
    {
        var sources = IptvService.Sources();
        SourceCombo.ItemsSource = sources;
        SourceCombo.SelectedItem = sources.FirstOrDefault(s => s.Key == select) ?? sources[0];
    }

    private IptvSource? Source => SourceCombo.SelectedItem as IptvSource;

    private void OnSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Source is not { } src) return;
        RemoveButton.Visibility = src.BuiltIn ? Visibility.Collapsed : Visibility.Visible;
        SettingsService.Current.IptvLastSource = src.Key;
        SettingsService.Save(notify: false);
        _vod = _series = null; _vodCats = _seriesCats = null;
        TabMovies.Visibility = TabSeries.Visibility = src.IsXtream ? Visibility.Visible : Visibility.Collapsed;
        if (!src.IsXtream && _tab is "vod" or "series") TabLive.IsChecked = true;
        _ = LoadAsync(src, refresh: false);
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        if (Source is not { } src) return;
        _vod = _series = null; _vodCats = _seriesCats = null;
        _ = LoadAsync(src, refresh: true);
        if (_tab is "vod" or "series") _ = LoadLibraryAsync(true);
    }

    private async Task LoadAsync(IptvSource src, bool refresh)
    {
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        ShowStatus("\uE895", src.IsXtream ? L.T("اتصال به حساب و دریافت شبکه‌ها…", "Signing in and fetching channels…") : L.T("دریافت فهرست شبکه‌ها…", "Fetching the channel list…"));
        SourceInfo.Text = src.Name;
        try
        {
            var list = await IptvService.LoadAsync(src, refresh, cts.Token);
            if (cts.IsCancellationRequested) return;
            _list = list;
            _rows = ChannelsWithoutDuplicates(list.Channels).Select(c => new ChannelRow(c)).ToList();
            _byKey = new Dictionary<string, ChannelRow>();
            foreach (var r in _rows) { _byKey.TryAdd(r.Channel.Key, r); UpdateStar(r); r.RefreshCaptions(); r.TileBrush = (Brush)FindResource("Bg3"); }
            BuildGroups();
            UpdateInfo();
            HideStatus();
            if (_rows.Count == 0) ShowStatus("\uE7F4", L.T("این فهرست شبکه‌ای ندارد.", "This list has no channels."));
            var start = _pendingTune is { } pt && pt.Source == src.Key && _byKey.TryGetValue(pt.Channel, out var wanted) ? wanted
                : _byKey.GetValueOrDefault(SettingsService.Current.IptvLastChannel ?? "") ?? _rows.FirstOrDefault();
            bool tune = _pendingTune != null && start != null;
            _pendingTune = null;
            SelectRow(start, tune);
            // the guide comes later (it can be large): the list is usable at once
            if (list.EpgUrls.Count > 0)
            {
                SourceInfo.Text += L.T(" · دریافت راهنمای برنامه…", " · fetching the program guide…");
                await EpgService.LoadAsync(list.EpgUrls, list.Channels, cts.Token);
                if (cts.IsCancellationRequested) return;
                UpdateGuide();
                UpdateSelected();
                UpdateInfo();
                RefreshGuideGrid();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Log.Warn("live tv: " + ex.Message);
            ShowStatus("\uE783", ex.Message);
            SourceInfo.Text = src.Name;
        }
    }

    private void UpdateInfo()
    {
        if (_list == null) return;
        var info = new List<string> { _list.Source.Name, Fa.Digits(_list.Channels.Count.ToString()) + L.T(" شبکه", " channels") };
        if (_list.Account is { } acc)
        {
            if (acc.Expires is { } exp) info.Add(L.T("اعتبار تا ", "Valid until ") + Fa.Digits(exp.ToString("yyyy/MM/dd")));
            if (acc.MaxConnections > 0) info.Add(Fa.Digits(acc.MaxConnections.ToString()) + L.T(" اتصال هم‌زمان", " simultaneous connections"));
        }
        int guided = _rows.Count(r => EpgService.Has(r.Channel));
        info.Add(guided > 0 ? L.T("راهنمای برنامه برای ", "Program guide for ") + Fa.Digits(guided.ToString()) + L.T(" شبکه", " channels")
            : _list.EpgUrls.Count > 0 ? L.T("راهنمای برنامه پیدا نشد", "No program guide found") : L.T("بدون راهنمای برنامه", "No program guide"));
        int reminders = ReminderService.Upcoming().Count;
        if (reminders > 0) info.Add(Fa.Digits(reminders.ToString()) + L.T(" یادآوری", " reminders"));
        if (_list.FromCache) info.Add(L.T("نسخهٔ ذخیره‌شده", "Saved copy"));
        SourceInfo.Text = Fa.Join(info);
    }

    // ------------------------------------------------------------ groups and channels

    private void BuildGroups()
    {
        var accent = (Brush)FindResource("Accent");
        var soft = (Brush)FindResource("AccentSoft");
        Brush Tint(uint argb) { var b = new SolidColorBrush(ChannelRow.C(argb)); b.Freeze(); return b; }
        var groups = new List<GroupRow>
        {
            new("*", L.T("همهٔ شبکه‌ها", "All channels"), "\uE8A9", _rows.Count, accent, soft),
            new("fav", L.T("علاقه‌مندی‌ها", "Favorites"), "\uE735", _rows.Count(r => IptvService.IsFavorite(r.Channel)), Tint(0xFFFFC43D), Tint(0x33FFC43D)),
        };
        int recent = Recent().Count;
        if (recent > 0) groups.Add(new("recent", L.T("اخیراً دیده‌شده", "Recently watched"), "\uE81C", recent, Tint(0xFF4EA8FF), Tint(0x334EA8FF)));
        int reminded = Reminded().Count;
        if (reminded > 0) groups.Add(new("remind", L.T("یادآوری‌ها", "Reminders"), "\uEA8F", reminded, Tint(0xFFFF7AB8), Tint(0x33FF7AB8)));
        int captioned = _rows.Count(r => r.HasCaptions);
        if (captioned > 0) groups.Add(new("captions", L.T("زیرنویس‌دار", "With captions"), "\uE7F0", captioned, Tint(0xFFB794F6), Tint(0x33B794F6)));
        int usual = Usual().Count;
        if (usual > 0) groups.Add(new("usual", L.T("معمولاً این ساعت", "Usually at this hour"), "\uE823", usual, Tint(0xFF2BD4A4), Tint(0x332BD4A4)));
        // an account's own category order; a list's groups by size
        var byGroup = _rows.GroupBy(r => r.Channel.Group);
        if (_list?.Client == null) byGroup = byGroup.OrderByDescending(g => g.Count()).ThenBy(g => g.Key);
        groups.AddRange(byGroup.Select(g => new GroupRow(g.Key, g.Key, GroupGlyph(g.Key), g.Count(), accent, soft)));
        GroupList.ItemsSource = groups;
        GroupList.SelectedItem = groups.FirstOrDefault(g => g.Key == _group) ?? groups[0];
    }

    private static string GroupGlyph(string g)
    {
        var l = g.ToLowerInvariant();
        if (l.Contains("اخبار") || l.Contains("news")) return "\uE12A";
        if (l.Contains("موسیقی") || l.Contains("music")) return "\uE8D6";
        if (l.Contains("ورزش") || l.Contains("sport")) return "\uE805";
        if (l.Contains("کودک") || l.Contains("kid") || l.Contains("انیمیشن") || l.Contains("cartoon")) return "\uE99A";
        if (l.Contains("فیلم") || l.Contains("سریال") || l.Contains("movie") || l.Contains("cinema")) return "\uE8B2";
        if (l.Contains("مستند") || l.Contains("docu") || l.Contains("طبیعت") || l.Contains("nature")) return "\uE909";
        return "\uE7F4";
    }

    /// <summary>Channels watched most recently, newest first.</summary>
    private List<ChannelRow> Recent() =>
        SettingsService.Current.IptvRecent.Select(k => _byKey.GetValueOrDefault(k)).OfType<ChannelRow>().Take(30).ToList();

    /// <summary>Channels with a programme reminder still to come, soonest first (each row shows that programme).</summary>
    private List<ChannelRow> Reminded()
    {
        var list = new List<ChannelRow>();
        foreach (var r in ReminderService.Upcoming())
            if (_list != null && r.SourceKey == _list.Source.Key && _byKey.TryGetValue(r.ChannelKey, out var row) && !list.Contains(row)) list.Add(row);
        return list;
    }

    /// <summary>Channels the viewer usually watches around this hour (minutes watched in the hour before, this one and the next).</summary>
    private List<ChannelRow> Usual()
    {
        int h = DateTime.Now.Hour;
        var scored = new List<(ChannelRow Row, double Score)>();
        foreach (var (key, slots) in SettingsService.Current.IptvWatchHours)
        {
            if (slots.Length != 24 || !_byKey.TryGetValue(key, out var row)) continue;
            double score = slots[h] + 0.5 * slots[(h + 23) % 24] + 0.5 * slots[(h + 1) % 24];
            if (score >= 5) scored.Add((row, score));
        }
        return scored.OrderByDescending(s => s.Score).Take(12).Select(s => s.Row).ToList();
    }

    /// <summary>Back on the page: "recently watched" and "usually at this hour" follow what was watched meanwhile.</summary>
    private void RefreshHistoryGroups()
    {
        if (_rows.Count == 0 || GroupList.ItemsSource is not List<GroupRow> shown) return;
        int Shown(string key) => shown.FirstOrDefault(g => g.Key == key)?.Count ?? 0;
        if (Shown("recent") == Recent().Count && Shown("usual") == Usual().Count) return;
        var keep = _group;
        BuildGroups();
        _group = keep;
    }

    /// <summary>The trash button of a history group: asks, then forgets.</summary>
    private void OnClearGroup(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if ((sender as FrameworkElement)?.DataContext is not GroupRow g) return;
        string question = g.Key == "recent"
            ? L.T("فهرست شبکه‌های «اخیراً دیده‌شده» پاک شود؟", "Clear the “Recently watched” channel list?")
            : L.T("آنچه نوا از ساعت‌های تماشای شما یاد گرفته («معمولاً این ساعت») پاک شود؟", "Clear what Nava has learned from your viewing hours (“Usually at this hour”)?");
        if (MessageBox.Show(_window, question, L.T("تلویزیون زنده", "Live TV"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No, L.BoxOptions) != MessageBoxResult.Yes) return;
        ClearHistory(g.Key);
    }

    private void ClearHistory(string key)
    {
        if (key == "recent") SettingsService.Current.IptvRecent.Clear();
        else SettingsService.Current.IptvWatchHours.Clear();
        SettingsService.Save(notify: false);
        if (_group == key) _group = "*";
        BuildGroups(); // the emptied group leaves the rail
        ApplyFilter();
        _window.ShowToast("\uE74D", key == "recent" ? L.T("تاریخچهٔ شبکه‌های دیده‌شده پاک شد", "Watched channel history cleared") : L.T("ساعت‌های تماشای شما فراموش شد", "Your viewing hours were forgotten"));
    }

    private void OnGroupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (GroupList.SelectedItem is GroupRow g) { _group = g.Key; ApplyFilter(); }
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) { _searchDebounce.Stop(); _searchDebounce.Start(); }

    private void ApplySearch()
    {
        if (_tab is "live" or "guide") ApplyFilter();
        else ShowLibrary();
    }

    /// <summary>The channels of the chosen group; a search matches channel names and also what is on or next ("فوتبال").</summary>
    private List<ChannelRow> Visible()
    {
        var q = SearchBox.Text.Trim();
        IEnumerable<ChannelRow> rows = _group switch
        {
            "*" => _rows,
            "fav" => _rows.Where(r => IptvService.IsFavorite(r.Channel)),
            "recent" => Recent(),
            "remind" => Reminded(),
            "usual" => Usual(),
            "captions" => _rows.Where(r => r.HasCaptions),
            _ => _rows.Where(r => r.Channel.Group == _group),
        };
        foreach (var r in _rows) r.Match = null;
        if (_group == "remind")
            foreach (var rem in ReminderService.Upcoming())
                if (_byKey.TryGetValue(rem.ChannelKey, out var rr) && rr.Match == null) rr.Match = new EpgProgramme(rem.Start, rem.Stop, rem.Title, null);
        if (q.Length > 0)
        {
            var now = DateTime.Now;
            var list = new List<ChannelRow>();
            var byProgramme = new List<ChannelRow>();
            foreach (var r in rows)
            {
                if (r.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || r.Channel.Number.ToString() == q) { list.Add(r); continue; }
                if (q.Length < 2) continue;
                var (cur, next) = EpgService.NowNext(r.Channel, now);
                var hit = cur != null && cur.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ? cur
                    : next != null && next.Title.Contains(q, StringComparison.OrdinalIgnoreCase) ? next : null;
                if (hit != null) { r.Match = hit; byProgramme.Add(r); }
            }
            // what is on now first, then what starts soonest
            list.AddRange(byProgramme.OrderBy(r => r.Match!.Start > now ? 1 : 0).ThenBy(r => r.Match!.Start));
            return list;
        }
        return rows.ToList();
    }

    private void ApplyFilter()
    {
        var rows = Visible();
        ChannelList.ItemsSource = rows;
        if (_selected != null && rows.Contains(_selected)) { ChannelList.SelectedItem = _selected; ChannelList.ScrollIntoView(_selected); }
        string? empty = rows.Count > 0 || _rows.Count == 0 ? null
            : _group == "fav" ? L.T("هنوز شبکه‌ای را علاقه‌مندی نکرده‌اید — روی ستارهٔ کنار هر شبکه بزنید.", "You haven't favorited any channel yet — click the star next to a channel.")
            : SearchBox.Text.Trim().Length > 0 ? L.T("شبکه یا برنامه‌ای با این نام پیدا نشد.", "No channel or program with this name.") : L.T("این گروه خالی است.", "This group is empty.");
        if (empty != null) ShowStatus(_group == "fav" ? "\uE734" : "\uE721", empty);
        else if (_rows.Count > 0) HideStatus();
        UpdateGuide();
        foreach (var r in rows.Take(40)) _ = LoadLogoAsync(r);
        if (_tab == "guide") ShowGuideGrid();
    }

    /// <summary>
    /// The "on now" lines, progress and playing mark of the rows on screen (and the chosen one): a list
    /// can hold thousands of channels, and a row scrolled into view is brought up to date then.
    /// </summary>
    private void UpdateGuide()
    {
        var now = DateTime.Now;
        var playing = _window.Vm.Current?.Channel?.Key;
        bool playingNow = _window.Vm.HasMedia || _window.Vm.IsResolving;
        var rows = RowsInView();
        if (_selected != null) rows.Add(_selected);
        foreach (var r in rows)
        {
            var (cur, _) = EpgService.NowNext(r.Channel, now);
            var shown = r.Match ?? cur;
            r.ProgramVisibility = shown != null ? Visibility.Visible : Visibility.Collapsed;
            if (shown != null)
            {
                bool later = shown.Start > now;
                r.NowText = later ? L.T("بعد: ", "Next: ") + shown.Title : shown.Title;
                r.TimeLeftText = later ? Fa.Digits(shown.Start.ToString("HH:mm")) : Fa.Digits(((int)Math.Ceiling((shown.Stop - now).TotalMinutes)).ToString()) + L.T(" دقیقه", " min");
                double p = later ? 0 : shown.Progress(now);
                r.DoneWidth = new GridLength(p, GridUnitType.Star);
                r.LeftWidth = new GridLength(1 - p, GridUnitType.Star);
            }
            r.RowOpacity = IptvService.HasFailed(r.Channel.Url) ? 0.45 : 1;
            bool on = r.Channel.Key == playing && playingNow;
            r.PlayingVisibility = on ? Visibility.Visible : Visibility.Collapsed;
            r.NumberVisibility = on ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    /// <summary>The rows whose containers exist (the virtualized lists realise only what is on screen).</summary>
    private HashSet<ChannelRow> RowsInView()
    {
        var set = new HashSet<ChannelRow>();
        foreach (var list in new[] { ChannelList, GuideGrid })
            if (list.IsVisible)
                foreach (var item in FindVisuals<ListBoxItem>(list))
                    if (item.DataContext is ChannelRow r) set.Add(r);
        return set;
    }

    private void UpdateStar(ChannelRow r)
    {
        bool fav = IptvService.IsFavorite(r.Channel);
        r.StarGlyph = fav ? "\uE735" : "\uE734";
        r.StarBrush = fav ? new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x3D)) : (Brush)FindResource("TextFaint");
    }

    private void ToggleFavorite(ChannelRow r)
    {
        IptvService.ToggleFavorite(r.Channel);
        UpdateStar(r);
        var keep = _group;
        BuildGroups();
        _group = keep;
        if (_group == "fav") ApplyFilter();
        UpdateSelected();
    }

    private void OnToggleFavorite(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChannelRow r) ToggleFavorite(r);
        e.Handled = true;
    }

    // ------------------------------------------------------------ choosing and watching

    /// <summary>A click tunes the preview (the channel starts playing beside the list).</summary>
    private void OnChannelClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is DependencyObject d && FindParent<Button>(d) != null) return; // the star
        if ((e.OriginalSource as FrameworkElement)?.DataContext is ChannelRow r) SelectRow(r, tune: true);
    }

    private void OnChannelDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ChannelList.SelectedItem is ChannelRow r) { SelectRow(r, tune: true); FullScreen(); }
    }

    private void OnChannelKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ChannelList.SelectedItem is ChannelRow r)
        {
            // first Enter shows it in the preview, the second goes full screen
            if (IsPlaying(r)) FullScreen(); else SelectRow(r, tune: true);
            e.Handled = true;
        }
        else if (e.Key is >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9)
        {
            _typedNumber += (char)('0' + (e.Key >= Key.NumPad0 ? e.Key - Key.NumPad0 : e.Key - Key.D0));
            SourceInfo.Text = L.T("شبکهٔ ", "Channel ") + Fa.Digits(_typedNumber) + "…";
            _numberTimer.Stop(); _numberTimer.Start();
            e.Handled = true;
        }
        else if (e.Key == Key.OemQuestion || (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)) { SearchBox.Focus(); e.Handled = true; }
        else if (e.Key == Key.G) { TabGuide.IsChecked = true; e.Handled = true; }
    }

    private void JumpToNumber()
    {
        if (!int.TryParse(_typedNumber, out var n)) { _typedNumber = ""; return; }
        _typedNumber = "";
        UpdateInfo();
        var row = _rows.FirstOrDefault(r => r.Channel.Number == n);
        if (row == null) return;
        if (ChannelList.ItemsSource is List<ChannelRow> visible && !visible.Contains(row)) { _group = "*"; BuildGroups(); }
        SelectRow(row, tune: true);
    }

    private bool IsPlaying(ChannelRow r) => _window.Vm.Current?.Channel?.Key == r.Channel.Key && (_window.Vm.HasMedia || _window.Vm.IsResolving);

    private void SelectRow(ChannelRow? r, bool tune)
    {
        _selected = r;
        if (r == null) return;
        if (tune) { _tuneDebounce?.Stop(); _queuedChannel = null; }
        if (ChannelList.ItemsSource is List<ChannelRow> shown && shown.Contains(r)) { ChannelList.SelectedItem = r; ChannelList.ScrollIntoView(r); }
        _ = LoadLogoAsync(r);
        if (tune && !IsPlaying(r))
        {
            var rows = (ChannelList.ItemsSource as List<ChannelRow>) ?? _rows;
            if (!rows.Contains(r)) rows = _rows;
            QueueChannelTune(rows, r);
        }
        UpdateSelected();
        _ = FetchShortGuideAsync(r);
        UpdateGuide();
    }

    /// <summary>A reminder's "watch": the channel of another source switches the source first.</summary>
    public void TuneChannel(string sourceKey, string channelKey, bool fullScreen)
    {
        TabLive.IsChecked = true;
        if (_list?.Source.Key == sourceKey && _byKey.TryGetValue(channelKey, out var row))
        {
            SelectRow(row, tune: true);
            if (fullScreen) FullScreen();
            return;
        }
        _pendingTune = (sourceKey, channelKey);
        var src = IptvService.Sources().FirstOrDefault(s => s.Key == sourceKey);
        if (src != null) SourceCombo.SelectedItem = src; // loads, then tunes
    }

    private void FullScreen()
    {
        if (_selected != null && !IsPlaying(_selected)) SelectRow(_selected, tune: true);
        if (_window.Vm.Current?.Channel != null) _window.ShowPage("player");
    }

    private void OnFullScreen(object sender, RoutedEventArgs e) => FullScreen();
    private void OnPreviewMute(object sender, RoutedEventArgs e) => _window.Vm.ToggleMute();
    private void OnOpenGuide(object sender, RoutedEventArgs e) => TabGuide.IsChecked = true;
    private void OnSelFavorite(object sender, RoutedEventArgs e) { if (_selected != null) ToggleFavorite(_selected); }

    /// <summary>Reminder for the selected channel's next programme.</summary>
    private void OnSelRemind(object sender, RoutedEventArgs e)
    {
        if (_selected == null || _list == null) return;
        var (_, next) = EpgService.NowNext(_selected.Channel, DateTime.Now);
        if (next == null) { _window.ShowToast("\uEA8F", L.T("برنامهٔ بعدی این شبکه در راهنما نیست", "The next program on this channel isn't in the guide")); return; }
        ToggleReminder(_selected.Channel, next);
    }

    private void ToggleReminder(IptvChannel c, EpgProgramme p)
    {
        if (_list == null) return;
        bool on = ReminderService.Toggle(_list.Source.Key, c, p);
        _window.ShowToast(on ? "\uEA8F" : "\uE7ED", on
            ? L.T($"ساعت {Fa.Digits(p.Start.ToString("HH:mm"))} یادآوری می‌شود: {p.Title}", $"You'll be reminded at {Fa.Digits(p.Start.ToString("HH:mm"))}: {p.Title}")
            : L.T("یادآوری «", "Reminder for “") + p.Title + L.T("» برداشته شد", "” removed"));
        UpdateSelected();
        UpdateInfo();
        var keep = _group;
        BuildGroups();
        _group = keep;
        RefreshGuideGrid();
    }

    private void OnPreviewSize(object sender, SizeChangedEventArgs e) => _window.RequestVideoSync();

    /// <summary>16:9 across the stage, but never so tall that the buttons and the programme card leave a short window.</summary>
    private void OnStageSize(object sender, SizeChangedEventArgs e)
    {
        double width = Stage.ActualWidth - 24; // the picture's margins
        if (width <= 0) return;
        double maxHeight = Math.Max(140, Stage.ActualHeight - 300);
        double h = Math.Round(Math.Min(width * 9 / 16, maxHeight));
        double w = Math.Round(h * 16 / 9);
        if (Math.Abs(PreviewFrame.Width - w) > 0.5 || Math.Abs(PreviewFrame.Height - h) > 0.5)
        {
            PreviewFrame.Width = w;
            PreviewFrame.Height = h;
        }
        _window.RequestVideoSync();
    }

    private void UpdatePreviewState()
    {
        var vm = _window.Vm;
        bool channel = vm.Current?.Channel != null;
        PreviewHint.Visibility = vm.HasMedia && !vm.IsAudioOnly ? Visibility.Collapsed : Visibility.Visible;
        PreviewHintText.Text = !string.IsNullOrEmpty(vm.ErrorText) ? vm.ErrorText
            : vm.IsResolving || vm.IsBuffering ? L.T("در حال اتصال…", "Connecting…")
            : vm.HasMedia && vm.IsAudioOnly ? L.T("فقط صدا", "Audio only")
            : channel ? L.T("در حال اتصال…", "Connecting…") : L.T("روی یک شبکه کلیک کنید", "Click a channel");
        SelMute.Content = vm.IsMuted ? "\uE74F" : "\uE767";
        UpdateGuide();
        UpdateSelected();
        UpdateAmbientSampling();
        _window.RequestVideoSync();
    }

    // ------------------------------------------------------------ the stage: the chosen channel

    private void UpdateSelected()
    {
        var r = _selected;
        if (r == null) return;
        var c = r.Channel;
        SelName.Text = r.CleanName;
        SelInitial.Text = r.Initial;
        SelLogo.Source = r.Logo;
        if (r.TileBrush != null) SelTile.Background = r.TileBrush;
        if (r.TileStroke != null) SelTile.BorderBrush = r.TileStroke;
        var meta = new List<string> { Fa.Digits(c.Number.ToString()), c.Group };
        if (r.QualityText != null) meta.Add(r.QualityText);
        if (c.ArchiveDays > 0) meta.Add(L.T("آرشیو ", "Catch-up ") + Fa.Digits(c.ArchiveDays.ToString()) + L.T(" روزه", " days"));
        SelMeta.Text = Fa.Join(meta);
        bool playing = IsPlaying(r);
        LivePill.Visibility = playing ? Visibility.Visible : Visibility.Collapsed;
        LivePillText.Text = _window.Vm.HasMedia ? L.T("زنده", "LIVE") : L.T("اتصال…", "Connecting…");
        bool fav = IptvService.IsFavorite(c);
        SelFavGlyph.Text = fav ? "\uE735" : "\uE734";
        SelFavGlyph.Foreground = fav ? new SolidColorBrush(Color.FromRgb(0xFF, 0xC4, 0x3D)) : (Brush)FindResource("Text");

        var now = DateTime.Now;
        var (cur, next) = EpgService.NowNext(c, now);
        NowCard.Visibility = cur != null ? Visibility.Visible : Visibility.Collapsed;
        if (cur != null)
        {
            NowTitle.Text = cur.Title;
            NowDesc.Text = cur.Description ?? "";
            NowDesc.Visibility = string.IsNullOrEmpty(cur.Description) ? Visibility.Collapsed : Visibility.Visible;
            NowTime.Text = Fa.Digits(cur.Start.ToString("HH:mm")) + L.T(" تا ", " to ") + Fa.Digits(cur.Stop.ToString("HH:mm"));
            NowLeft.Text = Fa.Digits(((int)Math.Ceiling((cur.Stop - now).TotalMinutes)).ToString()) + L.T(" دقیقه مانده", " min left");
            NowBar.Width = Math.Max(0, (NowCard.ActualWidth - 30) * cur.Progress(now));
            NextText.Text = next != null ? L.T("بعد، ", "Next, ") + Fa.Digits(next.Start.ToString("HH:mm")) + " · " + next.Title : "";
            NextText.Visibility = next != null ? Visibility.Visible : Visibility.Collapsed;
        }
        bool reminded = next != null && ReminderService.IsSet(c.Key, next.Start);
        SelRemind.IsEnabled = next != null;
        SelRemindText.Text = reminded ? L.T("یادآوری تنظیم شد", "Reminder set") : L.T("یادآوری بعدی", "Remind next");
        SelRemindGlyph.Text = "\uEA8F";
        SelRemindGlyph.Foreground = reminded ? (Brush)FindResource("Accent2") : (Brush)FindResource("Text");
        SelRemind.ToolTip = next != null ? L.T("یادآوری «", "Remind me of “") + next.Title + L.T("» ساعت ", "” at ") + Fa.Digits(next.Start.ToString("HH:mm")) : L.T("برنامهٔ بعدی در راهنما نیست", "The next program isn't in the guide");

        // the list is rebuilt only when it would differ (this runs on every player state change)
        var signature = $"{c.Key}|{now:yyyyMMddHHmm}|{ReminderService.Upcoming().Count}";
        if (signature != _guideSignature)
        {
            _guideSignature = signature;
            GuideList.ItemsSource = DayList(c, now);
        }
        if (_ambientIdle) TintAmbientFromLogo(r);
    }

    private string? _guideSignature;

    /// <summary>The channel's day: on now and what follows, then (for catch-up channels) what was on, latest first.</summary>
    private List<GuideRow> DayList(IptvChannel c, DateTime now)
    {
        var dim = (Brush)FindResource("TextDim");
        var text = (Brush)FindResource("Text");
        var accent = (Brush)FindResource("Accent");
        var day = EpgService.Day(c, now, c.ArchiveDays > 0 ? 6 : 0, 12);
        var rows = new List<GuideRow>();
        foreach (var p in day.Where(p => p.Stop > now))
        {
            bool live = p.Start <= now;
            bool remind = !live && ReminderService.IsSet(c.Key, p.Start);
            rows.Add(new GuideRow(p, Fa.Digits(p.Start.ToString("HH:mm")), p.Title,
                live ? L.T("اکنون", "Now") : remind ? L.T("یادآوری", "Reminder") : "", live ? "\uE768" : remind ? "\uEA8F" : "",
                live ? L.T("تماشا", "Watch") : remind ? L.T("لغو یادآوری", "Cancel reminder") : L.T("یادآوری هنگام شروع", "Remind me when it starts"), live ? accent : text, text, true));
        }
        var past = day.Where(p => p.Stop <= now && CanReplay(c, p)).Reverse().ToList();
        if (past.Count > 0)
        {
            rows.Add(new GuideRow(new EpgProgramme(now, now, "", null), "", L.T("پخش‌شده‌ها — از آرشیو ببینید", "Aired — watch from catch-up"), "", "", "", dim, dim, false));
            foreach (var p in past)
                rows.Add(new GuideRow(p, Fa.Digits(p.Start.ToString("HH:mm")), p.Title, L.T("آرشیو", "Catch-up"), "\uE81C", L.T("پخش از آرشیو", "Play from catch-up"), dim, text, true));
        }
        if (rows.Count == 0)
            rows.Add(new GuideRow(new EpgProgramme(now, now, "", null), "", L.T("راهنمای برنامه برای این شبکه در دسترس نیست", "No program guide is available for this channel"), "", "", "", dim, dim, false));
        return rows;
    }

    /// <summary>An account's panel knows the guide of a channel even when its XMLTV does not.</summary>
    private async Task FetchShortGuideAsync(ChannelRow r)
    {
        var client = _list?.Client;
        if (client == null || r.Channel.StreamId == null || EpgService.NowNext(r.Channel, DateTime.Now).Now != null) return;
        try
        {
            var list = await client.ShortEpgAsync(r.Channel.StreamId, 10, CancellationToken.None);
            if (list.Count == 0) return;
            EpgService.Add(r.Channel, list);
            _guideSignature = null;
            if (_selected == r) UpdateSelected();
            UpdateGuide();
            RefreshGuideGrid();
        }
        catch (Exception ex) { Log.Info("xtream: short guide failed: " + ex.Message); }
    }

    /// <summary>The day's list: the live one plays, a recorded one replays, a later one gets a reminder.</summary>
    private void OnGuideClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not GuideRow g || _selected == null) return;
        Activate(_selected.Channel, g.P, fullScreenLive: false);
    }

    /// <summary>Plays a past programme of a catch-up channel from the server's recording.</summary>
    private void PlayArchive(IptvChannel c, EpgProgramme p)
    {
        if (_list?.Client is not { } client || c.StreamId == null) return;
        var start = ToServerTime(p.Start);
        int minutes = (int)Math.Ceiling((p.Stop - p.Start).TotalMinutes);
        var item = PlaylistItem.FromUrl(client.ArchiveUrl(c.StreamId, start, minutes), c.Name + " · " + p.Title + L.T(" (آرشیو)", " (catch-up)"));
        item.Thumbnail = c.Logo;
        _window.ShowPage("player");
        _window.Vm.PlayItems(new List<PlaylistItem> { item }, 0);
    }

    private DateTime ToServerTime(DateTime local)
    {
        try
        {
            if (_list?.Account?.TimeZone is { Length: > 0 } tz)
                return TimeZoneInfo.ConvertTime(local, TimeZoneInfo.Local, TimeZoneInfo.FindSystemTimeZoneById(tz));
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        return local;
    }

    // ------------------------------------------------------------ the guide grid (IGuideContext)

    public DateTime WindowStart => _gStart;
    public double WindowMinutes => GuideMinutes;
    public List<EpgProgramme> Programmes(IptvChannel c, DateTime from, DateTime to) => EpgService.Range(c, from, to);
    public bool IsReminded(IptvChannel c, EpgProgramme p) => ReminderService.IsSet(c.Key, p.Start);

    public bool CanReplay(IptvChannel c, EpgProgramme p) =>
        p.Stop <= DateTime.Now && c.ArchiveDays > 0 && _list?.Client != null && c.StreamId != null && DateTime.Now - p.Start < TimeSpan.FromDays(c.ArchiveDays);

    public void Activate(IptvChannel c, EpgProgramme? p) => Activate(c, p, fullScreenLive: true);

    private void Activate(IptvChannel c, EpgProgramme? p, bool fullScreenLive)
    {
        var now = DateTime.Now;
        var row = _byKey.GetValueOrDefault(c.Key);
        if (row == null) return;
        if (p == null || (p.Start <= now && p.Stop > now))
        {
            SelectRow(row, tune: true);
            if (fullScreenLive) FullScreen();
        }
        else if (p.Stop <= now)
        {
            if (CanReplay(c, p)) PlayArchive(c, p);
            else _window.ShowToast("\uE946", L.T("این برنامه پخش شده و این شبکه آرشیو ندارد", "This program has aired and this channel has no catch-up"));
        }
        else ToggleReminder(c, p);
    }

    private void OnGuideChannelClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChannelRow r) { SelectRow(r, tune: true); FullScreen(); }
        e.Handled = true;
    }

    /// <summary>The window starts half an hour before the current half hour.</summary>
    private static DateTime GuideNowStart()
    {
        var n = DateTime.Now;
        return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute >= 30 ? 30 : 0, 0).AddMinutes(-30);
    }

    private void OnGuideEarlier(object sender, RoutedEventArgs e) => MoveGuide(-90);
    private void OnGuideLater(object sender, RoutedEventArgs e) => MoveGuide(90);
    private void OnGuideNow(object sender, RoutedEventArgs e) { _gStart = GuideNowStart(); RefreshGuideGrid(); }

    private void MoveGuide(double minutes)
    {
        var s = _gStart.AddMinutes(minutes);
        // the guide holds about a day before and after now
        if (s < DateTime.Now.AddHours(-24) || s > DateTime.Now.AddHours(30)) return;
        _gStart = s;
        RefreshGuideGrid();
    }

    private void ShowGuideGrid()
    {
        var rows = ChannelList.ItemsSource as List<ChannelRow> ?? Visible();
        GuideGrid.ItemsSource = rows;
        GuideStatus.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GuideStatusText.Text = _rows.Count == 0 ? L.T("فهرست شبکه‌ها هنوز آماده نیست.", "The channel list isn't ready yet.") : L.T("شبکه‌ای در این گروه نیست.", "No channels in this group.");
        foreach (var r in rows.Take(30)) _ = LoadLogoAsync(r);
        RefreshGuideGrid();
    }

    /// <summary>Redraws the rows on screen and the time line (the window moved, a minute passed, a reminder changed).</summary>
    private void RefreshGuideGrid()
    {
        if (_tab != "guide") return;
        var end = _gStart.AddMinutes(GuideMinutes);
        string day = _gStart.Date == DateTime.Today ? L.T("امروز", "Today") : _gStart.Date == DateTime.Today.AddDays(1) ? L.T("فردا", "Tomorrow") : _gStart.Date == DateTime.Today.AddDays(-1) ? L.T("دیروز", "Yesterday") : Fa.Digits(_gStart.ToString("MM/dd"));
        GuideRange.Text = day + " · " + Fa.Digits(_gStart.ToString("HH:mm")) + L.T(" تا ", " to ") + Fa.Digits(end.ToString("HH:mm"));
        Ruler.InvalidateVisual();
        foreach (var v in FindVisuals<GuideRowView>(GuideGrid)) v.InvalidateVisual();
        AlignRuler();
    }

    /// <summary>The time line lines up with the rows' programme area (the list's scroll bar takes some width).</summary>
    private void AlignRuler()
    {
        var view = FindVisuals<GuideRowView>(GuideGrid).FirstOrDefault(v => v.ActualWidth > 0);
        if (view == null) { Dispatcher.BeginInvoke(AlignRuler, DispatcherPriority.Loaded); return; }
        if (double.IsNaN(Ruler.Width) || Math.Abs(Ruler.Width - view.ActualWidth) > 0.5) Ruler.Width = view.ActualWidth; // NaN: still "auto"
        Ruler.HorizontalAlignment = HorizontalAlignment.Left;
        // RTL: the ruler's column starts at the right; both begin right after the 218-wide channel column
        Ruler.InvalidateVisual();
    }

    private static IEnumerable<T> FindVisuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in FindVisuals<T>(c)) yield return d;
        }
    }

    // ------------------------------------------------------------ ambient light around the stage

    // edge bands (left, right, top, bottom), corners (top-left, top-right, bottom-left, bottom-right) and the stage wash
    private readonly GradientStop[][] _bandStops = new GradientStop[4][];
    private readonly GradientStop[] _washStops = new GradientStop[3];
    private bool _ambientIdle = true;
    private Color _lastAvg = Colors.Transparent;

    /// <summary>
    /// The light around the picture, like a TV with ambient LEDs: a band along each edge in that edge's
    /// colour, fading outwards (and at its ends, so two bands blend in a corner); and a wide wash of the
    /// whole picture's colour behind the stage. Every gradient fades to its own colour at zero alpha (fading to
    /// "Transparent", a transparent white, would turn it grey) and ends inside its box (no hard edges).
    /// </summary>
    private void BuildAmbient()
    {
        GradientStop[] Stops(params double[] offsets) => offsets.Select(o => new GradientStop(Color.FromArgb(0, 0, 0, 0), o)).ToArray();
        // each light is an ellipse from the picture's edge outwards that fades at its ends too (no opacity
        // masks: they cost an off-screen render on every frame)
        var cells = new (bool Vertical, int Index, Point Center, double Rx, double Ry)[]
        {
            (true, 0, new Point(1, 0.5), 1, 0.5),  // left
            (true, 2, new Point(0, 0.5), 1, 0.5),  // right
            (false, 0, new Point(0.5, 1), 0.5, 1), // top
            (false, 2, new Point(0.5, 0), 0.5, 1), // bottom
        };
        for (int i = 0; i < 4; i++)
        {
            var stops = Stops(0, 0.5, 1);
            _bandStops[i] = stops;
            var brush = new RadialGradientBrush { Center = cells[i].Center, GradientOrigin = cells[i].Center, RadiusX = cells[i].Rx, RadiusY = cells[i].Ry };
            foreach (var st in stops) brush.GradientStops.Add(st);
            var r = new Rectangle { Fill = brush };
            if (cells[i].Vertical) { Grid.SetColumn(r, cells[i].Index); Grid.SetRowSpan(r, 3); }
            else { Grid.SetRow(r, cells[i].Index); Grid.SetColumnSpan(r, 3); }
            AmbientLayer.Children.Add(r);
        }
        var wash = new RadialGradientBrush { Center = new Point(0.5, 0.3), GradientOrigin = new Point(0.5, 0.3), RadiusX = 0.5, RadiusY = 0.5 };
        for (int i = 0; i < 3; i++) { _washStops[i] = new GradientStop(Color.FromArgb(0, 0, 0, 0), i * 0.5); wash.GradientStops.Add(_washStops[i]); }
        StageWash.Background = wash;
    }

    /// <summary>Sampling runs only while the stage shows a playing channel (it costs a few ms twice a second).</summary>
    private void UpdateAmbientSampling()
    {
        var vm = _window?.Vm;
        if (vm == null) return;
        bool on = IsVisible && PreviewVisible && vm.HasMedia && !vm.IsAudioOnly && vm.Current?.Channel != null;
        vm.Ambient.Enabled = on;
        if (on) vm.Ambient.Start();
        if (!on && !_ambientIdle)
        {
            _ambientIdle = true;
            _shownAmbient = null;
            if (_selected != null) TintAmbientFromLogo(_selected); else FadeAmbient(0);
        }
    }

    private AmbientColors? _shownAmbient;

    /// <summary>A small change (most of a scene) is not worth an animation: it redraws the stage.</summary>
    private static bool Differs(AmbientColors a, AmbientColors b)
    {
        static int D(Color x, Color y) => Math.Max(Math.Abs(x.R - y.R), Math.Max(Math.Abs(x.G - y.G), Math.Abs(x.B - y.B)));
        return D(a.Average, b.Average) > 22 || D(a.Left, b.Left) > 28 || D(a.Right, b.Right) > 28 || D(a.Top, b.Top) > 28 || D(a.Bottom, b.Bottom) > 28
               || Math.Abs(a.Brightness - b.Brightness) > 0.12;
    }

    private void ApplyAmbient(AmbientColors c)
    {
        if (!_window.Vm.Ambient.Enabled) return;
        if (!_ambientIdle && _shownAmbient is { } shown && !Differs(shown, c)) return;
        _shownAmbient = c;
        _ambientIdle = false;
        Color[] bands = { c.Left, c.Right, c.Top, c.Bottom };
        for (int i = 0; i < 4; i++) AnimateGlow(_bandStops[i], bands[i], 900, 0xE0, 0x70);
        AnimateGlow(_washStops, c.Average, 1400, 0x55, 0x22);
        _lastAvg = c.Average;
        FadeAmbient(0.45 + 0.55 * c.Brightness);
    }

    /// <summary>No picture to read: a calm glow in the logo's colour.</summary>
    private void TintAmbientFromLogo(ChannelRow r)
    {
        if (r.TileStroke is not SolidColorBrush b || b.Color.A == 0) { FadeAmbient(0); return; }
        var col = Color.FromRgb(b.Color.R, b.Color.G, b.Color.B);
        for (int i = 0; i < 4; i++) AnimateGlow(_bandStops[i], col, 1200, 0xB0, 0x50);
        AnimateGlow(_washStops, col, 1400, 0x40, 0x18);
        FadeAmbient(0.55);
    }

    /// <summary>The gradient's three stops (inner, middle, outer) to a colour: strong, softer, and none.</summary>
    private static void AnimateGlow(GradientStop[] stops, Color to, int ms, byte inner, byte middle)
    {
        byte[] alpha = { inner, middle, 0 };
        for (int i = 0; i < stops.Length; i++)
        {
            var target = Color.FromArgb(alpha[i], to.R, to.G, to.B);
            if (stops[i].Color == target) continue;
            var a = new ColorAnimation(target, TimeSpan.FromMilliseconds(ms)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
            Timeline.SetDesiredFrameRate(a, 20);
            stops[i].BeginAnimation(GradientStop.ColorProperty, a);
        }
    }

    private void FadeAmbient(double to)
    {
        if (Math.Abs(AmbientLayer.Opacity - to) < 0.03) return;
        var a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(700)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(a, 20);
        AmbientLayer.BeginAnimation(OpacityProperty, a);
        StageWash.BeginAnimation(OpacityProperty, a);
    }

    // ------------------------------------------------------------ tabs

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tab } || LivePane == null) return;
        _tab = tab;
        bool library = tab is "vod" or "series";
        LivePane.Visibility = tab == "live" ? Visibility.Visible : Visibility.Collapsed;
        GuidePane.Visibility = tab == "guide" ? Visibility.Visible : Visibility.Collapsed;
        LibraryPane.Visibility = library ? Visibility.Visible : Visibility.Collapsed;
        GroupList.Visibility = library ? Visibility.Collapsed : Visibility.Visible;
        CategoryList.Visibility = library ? Visibility.Visible : Visibility.Collapsed;
        DetailPanel.Visibility = Visibility.Collapsed;
        SearchBox.Text = "";
        SearchBox.Tag = library ? L.T("جستجوی فیلم یا سریال…", "Search a movie or series…") : L.T("جستجوی شبکه یا برنامه (مثلاً فوتبال)…", "Search a channel or program (e.g. football)…");
        _window.RequestVideoSync();
        UpdateAmbientSampling();
        if (library) _ = LoadLibraryAsync(false);
        else if (tab == "guide") { _gStart = GuideNowStart(); ShowGuideGrid(); }
    }

    private async Task LoadLibraryAsync(bool refresh)
    {
        var client = _list?.Client;
        if (client == null)
        {
            ShowLibraryStatus("\uE8B2", L.T("فیلم و سریال فقط در حساب‌های IPTV (نام کاربری و رمز) هست.", "Movies and series are only in IPTV accounts (username and password)."));
            return;
        }
        bool series = _tab == "series";
        if ((series ? _series : _vod) == null)
        {
            ShowLibraryStatus("\uE895", series ? L.T("دریافت فهرست سریال‌ها…", "Fetching the series list…") : L.T("دریافت فهرست فیلم‌ها…", "Fetching the movie list…"));
            PosterList.ItemsSource = null;
            try
            {
                var kind = series ? "series" : "vod";
                var cats = await client.CategoriesAsync(kind, refresh, CancellationToken.None);
                var items = await client.ItemsAsync(kind, refresh, CancellationToken.None);
                if (series) { _series = items; _seriesCats = cats; } else { _vod = items; _vodCats = cats; }
            }
            catch (Exception ex)
            {
                ShowLibraryStatus("\uE783", ex.Message);
                return;
            }
        }
        var all = (series ? _series : _vod)!;
        var catList = (series ? _seriesCats : _vodCats)!;
        var counts = all.GroupBy(i => i.CategoryId).ToDictionary(g => g.Key, g => g.Count());
        var cats2 = new List<CategoryRow> { new("*", L.T("تازه‌ترین‌ها", "Newest"), all.Count) };
        cats2.AddRange(catList.Where(c => counts.ContainsKey(c.Id)).Select(c => new CategoryRow(c.Id, c.Name, counts[c.Id])));
        CategoryList.ItemsSource = cats2;
        _category = "*";
        CategoryList.SelectedIndex = 0;
        ShowLibrary();
    }

    private void OnCategoryChanged(object sender, SelectionChangedEventArgs e)
    {
        if (CategoryList.SelectedItem is CategoryRow c) { _category = c.Id; ShowLibrary(); }
    }

    private void ShowLibrary()
    {
        bool series = _tab == "series";
        var all = series ? _series : _vod;
        if (all == null) return;
        var q = SearchBox.Text.Trim();
        IEnumerable<XtreamItem> items = all;
        if (q.Length > 0) items = items.Where(i => i.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
        else if (_category != "*") items = items.Where(i => i.CategoryId == _category);
        if (_category == "*" || q.Length > 0) items = items.OrderByDescending(i => i.Added);
        _libRows = items.Select(i => new PosterRow(i, series)).ToList();
        _libShown = 0;
        PosterList.ItemsSource = null;
        DetailPanel.Visibility = Visibility.Collapsed;
        PosterScroll.ScrollToTop();
        LibraryStatus.Visibility = Visibility.Collapsed;
        if (_libRows.Count == 0) { ShowLibraryStatus(series ? "\uE8A9" : "\uE8B2", q.Length > 0 ? L.T("چیزی با این نام پیدا نشد.", "Nothing found with this name.") : L.T("این دسته خالی است.", "This category is empty.")); return; }
        ShowMore();
    }

    private void ShowMore()
    {
        _libShown = Math.Min(_libRows.Count, _libShown + Page);
        var shown = _libRows.Take(_libShown).ToList();
        PosterList.ItemsSource = shown;
        MoreButton.Visibility = _libShown < _libRows.Count ? Visibility.Visible : Visibility.Collapsed;
        MoreButton.Content = L.T("نمایش بیشتر (", "Show more (") + Fa.Digits((_libRows.Count - _libShown).ToString()) + L.T(" مورد دیگر)", " more)");
        foreach (var r in shown.Skip(Math.Max(0, _libShown - Page))) _ = LoadPosterAsync(r);
    }

    private void OnMore(object sender, RoutedEventArgs e) => ShowMore();
    private void OnPosterScroll(object sender, ScrollChangedEventArgs e)
    {
        // near the end: the next page comes by itself
        if (e.VerticalOffset > 0 && e.VerticalOffset + e.ViewportHeight > e.ExtentHeight - 300 && _libShown < _libRows.Count) ShowMore();
        // posters let go to save memory come back when scrolled to
        if (PosterList.ItemsSource is not List<PosterRow> shown) return;
        double top = e.VerticalOffset - 300, bottom = e.VerticalOffset + e.ViewportHeight + 300;
        foreach (var r in shown)
        {
            if (r.Poster != null || r.Item.Icon == null) continue;
            if (PosterList.ItemContainerGenerator.ContainerFromItem(r) is FrameworkElement el)
            {
                double y = el.TranslatePoint(new Point(0, 0), PosterList).Y;
                if (y + el.ActualHeight > top && y < bottom) _ = LoadPosterAsync(r);
            }
        }
    }

    private void ShowLibraryStatus(string glyph, string text)
    {
        LibraryGlyph.Text = glyph;
        LibraryText.Text = text;
        LibraryStatus.Visibility = Visibility.Visible;
        MoreButton.Visibility = Visibility.Collapsed;
    }

    private async void OnPosterClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not PosterRow r || _list?.Client is not { } client) return;
        _detail = r;
        DetailPanel.Visibility = Visibility.Visible;
        DetailTitle.Text = r.Name;
        DetailGlyph.Text = r.Glyph;
        DetailPoster.Source = r.Poster;
        DetailPlot.Text = r.Item.Plot ?? "";
        DetailMeta.Text = Fa.Join(new[] { r.Sub, r.Item.Rating > 0 ? L.T("امتیاز ", "Rating ") + r.RatingText : null });
        SeasonPanel.Children.Clear();
        EpisodeList.Visibility = Visibility.Collapsed;
        DetailPlayText.Text = L.T("پخش", "Play");
        DetailPlay.IsEnabled = !r.IsSeries;
        try
        {
            if (!r.IsSeries)
            {
                var url = client.MovieUrl(r.Item.Id, r.Item.Extension);
                if (HistoryService.Find(url) is { Position: > 30, IsFinished: false } h) DetailPlayText.Text = L.T("ادامه از ", "Resume from ") + Fa.Time(h.Position);
                var info = await client.MovieInfoAsync(r.Item.Id, CancellationToken.None);
                if (_detail != r) return;
                if (info.Plot.Length > 0) DetailPlot.Text = info.Plot;
                DetailMeta.Text = Fa.Join(new[] { r.Sub, r.Item.Rating > 0 ? L.T("امتیاز ", "Rating ") + r.RatingText : null, info.Genre, info.Duration });
            }
            else
            {
                DetailPlayText.Text = L.T("در حال دریافت قسمت‌ها…", "Fetching episodes…");
                var (plot, _, eps) = await client.SeriesAsync(r.Item.Id, CancellationToken.None);
                if (_detail != r) return;
                if (plot.Length > 0) DetailPlot.Text = plot;
                _episodes = eps;
                var seasons = eps.Select(x => x.Season).Distinct().OrderBy(x => x).ToList();
                foreach (var s in seasons)
                {
                    var rb = new RadioButton { Style = (Style)FindResource("Segment"), GroupName = "season", Content = L.T("فصل ", "Season ") + Fa.Digits(s.ToString()), Tag = s };
                    rb.Checked += (_, _) => ShowSeason((int)rb.Tag);
                    SeasonPanel.Children.Add(rb);
                }
                // where the viewer is: the last episode watched, else the first
                var resume = eps.Select(x => (Ep: x, H: HistoryService.Find(client.EpisodeUrl(x.Id, x.Extension)))).Where(t => t.H != null).OrderByDescending(t => t.H!.LastPlayed).FirstOrDefault();
                int startSeason = resume.Ep?.Season ?? seasons.FirstOrDefault();
                foreach (RadioButton rb in SeasonPanel.Children) if ((int)rb.Tag == startSeason) rb.IsChecked = true;
                DetailPlay.IsEnabled = eps.Count > 0;
                DetailPlayText.Text = resume.Ep == null ? L.T("پخش قسمت اول", "Play episode 1")
                    : resume.H!.IsFinished ? L.T("قسمت بعد از ", "Episode after ") + Fa.Digits(resume.Ep.Number.ToString()) : L.T("ادامهٔ قسمت ", "Resume episode ") + Fa.Digits(resume.Ep.Number.ToString());
            }
        }
        catch (Exception ex) { DetailMeta.Text = ex.Message; }
    }

    private void ShowSeason(int season)
    {
        _season = season;
        EpisodeList.Visibility = Visibility.Visible;
        EpisodeList.ItemsSource = _episodes.Where(e => e.Season == season).Select(e => new EpisodeRow(e, Fa.Digits(e.Number.ToString()),
            e.Title.Length > 0 ? e.Title : L.T("قسمت ", "Episode ") + Fa.Digits(e.Number.ToString()),
            Fa.Join(new[] { e.DurationSeconds > 0 ? Fa.Time(e.DurationSeconds) : null, e.Plot }))).ToList();
    }

    private void OnCloseDetail(object sender, RoutedEventArgs e) => DetailPanel.Visibility = Visibility.Collapsed;

    private void OnDetailPlay(object sender, RoutedEventArgs e)
    {
        if (_detail == null || _list?.Client is not { } client) return;
        if (!_detail.IsSeries)
        {
            var item = PlaylistItem.FromUrl(client.MovieUrl(_detail.Item.Id, _detail.Item.Extension), _detail.Name);
            item.Thumbnail = _detail.Item.Icon;
            item.NameHint = _detail.Name + "." + (_detail.Item.Extension ?? "mp4");
            _window.ShowPage("player");
            _window.Vm.PlayItems(new List<PlaylistItem> { item }, 0);
            return;
        }
        var resume = _episodes.Select(x => (Ep: x, H: HistoryService.Find(client.EpisodeUrl(x.Id, x.Extension)))).Where(t => t.H != null).OrderByDescending(t => t.H!.LastPlayed).FirstOrDefault();
        var target = resume.Ep == null ? _episodes.FirstOrDefault()
            : resume.H!.IsFinished ? _episodes.SkipWhile(x => x != resume.Ep).Skip(1).FirstOrDefault() ?? resume.Ep : resume.Ep;
        if (target != null) PlayEpisode(target);
    }

    private void OnEpisodeDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (EpisodeList.SelectedItem is EpisodeRow r) PlayEpisode(r.E);
    }

    private void OnEpisodeKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && EpisodeList.SelectedItem is EpisodeRow r) { PlayEpisode(r.E); e.Handled = true; }
    }

    /// <summary>The whole series goes into the playlist (next episode follows by itself), starting at this one.</summary>
    private void PlayEpisode(XtreamEpisode ep)
    {
        if (_detail == null || _list?.Client is not { } client) return;
        var name = _detail.Name;
        var items = _episodes.Select(x =>
        {
            var it = PlaylistItem.FromUrl(client.EpisodeUrl(x.Id, x.Extension),
                name + L.T(" · فصل ", " · season ") + Fa.Digits(x.Season.ToString()) + L.T(" قسمت ", " episode ") + Fa.Digits(x.Number.ToString()) + (x.Title.Length > 0 && !x.Title.Contains(name) ? " — " + x.Title : ""));
            it.Thumbnail = x.Image ?? _detail.Item.Icon;
            it.NameHint = $"{name} S{x.Season:00}E{x.Number:00}.{x.Extension ?? "mp4"}";
            return it;
        }).ToList();
        _window.ShowPage("player");
        _window.Vm.PlayItems(items, Math.Max(0, _episodes.IndexOf(ep)));
    }

    // ------------------------------------------------------------ list status, keys

    private void ShowStatus(string glyph, string text)
    {
        StatusGlyph.Text = glyph;
        StatusText.Text = text;
        StatusPanel.Visibility = Visibility.Visible;
    }

    private void HideStatus() => StatusPanel.Visibility = Visibility.Collapsed;

    /// <summary>Esc closes a film's details.</summary>
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DetailPanel.Visibility == Visibility.Visible) { DetailPanel.Visibility = Visibility.Collapsed; e.Handled = true; return; }
        base.OnPreviewKeyDown(e);
    }

    private static T? FindParent<T>(DependencyObject d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    // ------------------------------------------------------------ add / remove

    private void OnAddSource(object sender, RoutedEventArgs e)
    {
        var dlg = new AddIptvSourceDialog { Owner = _window };
        _window.AddSourceDialog = dlg;
        try
        {
            if (dlg.ShowDialog() != true || dlg.Result is not { } src) return;
            AddSource(src);
        }
        finally { _window.AddSourceDialog = null; }
    }

    private void AddSource(IptvSource src)
    {
        var mine = SettingsService.Current.IptvSources;
        mine.RemoveAll(s => s.Key == src.Key);
        mine.Insert(0, src);
        SettingsService.Save(notify: false);
        FillSources(src.Key);
    }

    private void OnRemoveSource(object sender, RoutedEventArgs e)
    {
        if (Source is not { BuiltIn: false } src) return;
        if (MessageBox.Show(_window, L.T($"«{src.Name}» حذف شود؟", $"Remove “{src.Name}”?"), L.T("تلویزیون زنده", "Live TV"), MessageBoxButton.YesNo, MessageBoxImage.Question,
                MessageBoxResult.No, L.BoxOptions) != MessageBoxResult.Yes) return;
        SettingsService.Current.IptvSources.RemoveAll(s => s.Key == src.Key);
        SettingsService.Save(notify: false);
        FillSources(null);
    }

    // ------------------------------------------------------------ images

    private static readonly ConcurrentDictionary<string, ImageSource?> Images = new();
    private static readonly ConcurrentDictionary<string, Color?> LogoColors = new();
    private static readonly SemaphoreSlim ImageGate = new(6);

    // Decoded images are kept for a bounded number of rows (a 9,000-channel list or a film library
    // scrolled to the end would otherwise keep hundreds of MB): the oldest not on screen are let go
    // and come back from the disk cache when scrolled to again.
    private const int MaxLogos = 300, MaxPosters = 160;
    private readonly LinkedList<ChannelRow> _logoRows = new();
    private readonly LinkedList<PosterRow> _posterRows = new();

    private void KeepLogo(ChannelRow r)
    {
        _logoRows.AddLast(r);
        if (_logoRows.Count <= MaxLogos) return;
        var inView = RowsInView();
        if (_selected != null) inView.Add(_selected);
        for (var node = _logoRows.First; node != null && _logoRows.Count > MaxLogos;)
        {
            var next = node.Next;
            if (!inView.Contains(node.Value))
            {
                if (node.Value.Channel.Logo is { } url) Images.TryRemove("96|" + url, out _);
                node.Value.Logo = null;
                _logoRows.Remove(node);
            }
            node = next;
        }
    }

    private void KeepPoster(PosterRow r)
    {
        _posterRows.AddLast(r);
        while (_posterRows.Count > MaxPosters)
        {
            var old = _posterRows.First!.Value;
            _posterRows.RemoveFirst();
            if (old == _detail) { _posterRows.AddLast(old); if (_posterRows.Count <= MaxPosters + 1) break; continue; }
            if (old.Item.Icon is { } url) Images.TryRemove("240|" + url, out _);
            old.Poster = null;
        }
    }

    private async Task LoadLogoAsync(ChannelRow r)
    {
        if (r.Logo != null || r.Channel.Logo == null) return;
        var img = await ImageAsync(r.Channel.Logo, 96);
        if (img == null || r.Logo != null) return;
        r.Logo = img;
        KeepLogo(r);
        // the tile takes the logo's own colour
        if (LogoColors.GetOrAdd(r.Channel.Logo, _ => DominantColor(img)) is { } col)
        {
            var tile = new LinearGradientBrush(Color.FromArgb(0x55, col.R, col.G, col.B), Color.FromArgb(0x1A, col.R, col.G, col.B), new Point(0, 0), new Point(1, 1));
            tile.Freeze();
            var stroke = new SolidColorBrush(Color.FromArgb(0x66, col.R, col.G, col.B));
            stroke.Freeze();
            r.TileBrush = tile;
            r.TileStroke = stroke;
        }
        if (r == _selected) UpdateSelected();
    }

    /// <summary>The most colourful average of a logo's visible pixels (white, black and transparent left out).</summary>
    private static Color? DominantColor(ImageSource img)
    {
        try
        {
            if (img is not BitmapSource bmp) return null;
            var src = bmp.Format == PixelFormats.Bgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            var px = new byte[w * h * 4];
            src.CopyPixels(px, w * 4, 0);
            long r = 0, g = 0, b = 0, n = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                byte bb = px[i], gg = px[i + 1], rr = px[i + 2], a = px[i + 3];
                if (a < 160) continue;
                int max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                if (max - min < 40) continue; // greys, white and black carry no colour
                r += rr; g += gg; b += bb; n++;
            }
            if (n < 20) return null;
            return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
        }
        catch { return null; }
    }

    private async Task LoadPosterAsync(PosterRow r)
    {
        if (r.Poster != null || r.Item.Icon == null) return;
        var img = await ImageAsync(r.Item.Icon, 240);
        if (img == null || r.Poster != null) return;
        r.Poster = img;
        KeepPoster(r);
        if (_detail == r) DetailPoster.Source = r.Poster;
    }

    /// <summary>A logo or poster from the disk cache or the internet (SVGs stay as the placeholder).</summary>
    private static async Task<ImageSource?> ImageAsync(string url, int width)
    {
        var key = width + "|" + url;
        if (Images.TryGetValue(key, out var known)) return known;
        if (url.Contains(".svg", StringComparison.OrdinalIgnoreCase)) { Images[key] = null; return null; }
        await ImageGate.WaitAsync();
        try
        {
            var file = System.IO.Path.Combine(AppPaths.CacheDir, "logos", IptvService.Hash(url));
            if (!File.Exists(file))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var bytes = await Net.Client.GetByteArrayAsync(url, cts.Token);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
                await File.WriteAllBytesAsync(file, bytes);
            }
            var img = await Task.Run(() =>
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = width;
                bmp.StreamSource = new MemoryStream(File.ReadAllBytes(file));
                bmp.EndInit();
                bmp.Freeze();
                return (ImageSource)bmp;
            });
            Images[key] = img;
            return img;
        }
        catch { Images[key] = null; return null; }
        finally { ImageGate.Release(); }
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        // rows scrolled into view get their logos
        void LoadVisible(ListBox list)
        {
            foreach (var item in list.Items)
                if (list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement { IsVisible: true } && item is ChannelRow r && r.Logo == null)
                    _ = LoadLogoAsync(r);
        }
        ChannelList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { LoadVisible(ChannelList); UpdateGuide(); }));
        GuideGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { LoadVisible(GuideGrid); UpdateGuide(); AlignRuler(); }));
        IsVisibleChanged += (_, _) => UpdateAmbientSampling();
    }

    // ------------------------------------------------------------ test hook

    /// <summary>"play N", "full", "group NAME", "search TEXT", "source N", "tab live|guide|vod|series", "poster N", "detailplay", "episode N", "guide N", "number N",
    /// "gridclick ROW MINUTES" (a click on the guide grid at minutes from its start), "guidemove MINUTES", "dump".</summary>
    private const double RailMin = 190, RailMax = 440, RailDefault = 250;

    /// <summary>The rail was dragged wider or narrower: kept for next time.</summary>
    private void OnRailResized(object sender, System.Windows.Controls.Primitives.DragCompletedEventArgs e)
    {
        // the splitter has set the new width; ActualWidth follows only at the next layout pass
        double w = RailColumn.Width.IsAbsolute ? RailColumn.Width.Value : RailColumn.ActualWidth;
        SettingsService.Current.IptvRailWidth = Math.Round(Math.Clamp(w, RailMin, RailMax));
        SettingsService.Save(notify: false);
    }

    /// <summary>A double-click on the handle puts the rail back to its usual width.</summary>
    private void OnRailReset(object sender, MouseButtonEventArgs e)
    {
        RailColumn.Width = new GridLength(RailDefault);
        SettingsService.Current.IptvRailWidth = 0;
        SettingsService.Save(notify: false);
        e.Handled = true;
    }

    /// <summary>A tab of the TV page (the quick-search palette's "guide", "movies"…).</summary>
    public void ShowTab(string tab) => (tab switch { "vod" => TabMovies, "series" => TabSeries, "guide" => TabGuide, _ => TabLive }).IsChecked = true;

    /// <summary>The loaded source's channels, for the quick-search palette (null until a source is loaded).</summary>
    public (string SourceKey, IReadOnlyList<ChannelRow> Rows)? PaletteChannels() => _list == null ? null : (_list.Source.Key, _rows);

    internal void TestCommand(string arg)
    {
        var p = arg.Split(' ', 2);
        var a1 = p.ElementAtOrDefault(1) ?? "";
        switch (p[0])
        {
            case "play" when int.TryParse(a1, out var i) && ChannelList.ItemsSource is List<ChannelRow> rows && i < rows.Count: SelectRow(rows[i], tune: true); break;
            case "full": FullScreen(); break;
            case "group":
                if (GroupList.ItemsSource is List<GroupRow> gs && gs.FirstOrDefault(g => g.Name == a1 || g.Key == a1) is { } g) GroupList.SelectedItem = g;
                break;
            case "search": SearchBox.Text = a1; break;
            case "railend": if (GroupList.Items.Count > 0) GroupList.ScrollIntoView(GroupList.Items[^1]); break;
            case "raildrag" when double.TryParse(a1, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var dx):
                // the same events a mouse drag of the handle raises
                var handle = FindVisuals<GridSplitter>(this).First();
                handle.RaiseEvent(new System.Windows.Controls.Primitives.DragStartedEventArgs(0, 0));
                handle.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(dx, 0));
                handle.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(dx, 0, false));
                Dispatcher.BeginInvoke(() => Log.Info($"livetv: rail {RailColumn.ActualWidth:0} (saved {SettingsService.Current.IptvRailWidth})"), DispatcherPriority.Background);
                break;
            case "source" when int.TryParse(a1, out var s) && SourceCombo.Items.Count > s: SourceCombo.SelectedIndex = s; break;
            case "tab": (a1 switch { "vod" => TabMovies, "series" => TabSeries, "guide" => TabGuide, _ => TabLive }).IsChecked = true; break;
            case "poster" when int.TryParse(a1, out var pi) && PosterList.ItemsSource is List<PosterRow> pr && pi < pr.Count:
                OnPosterClick(new Button { DataContext = pr[pi] }, new RoutedEventArgs()); break;
            case "detailplay": OnDetailPlay(this, new RoutedEventArgs()); break;
            case "episode" when int.TryParse(a1, out var ei) && EpisodeList.ItemsSource is List<EpisodeRow> er && ei < er.Count: PlayEpisode(er[ei].E); break;
            case "guide" when int.TryParse(a1, out var gi) && GuideList.ItemsSource is List<GuideRow> gr && gi < gr.Count:
                OnGuideClick(new Button { DataContext = gr[gi] }, new RoutedEventArgs()); break;
            case "gridclick":
                var gc = a1.Split(' ');
                if (GuideGrid.ItemsSource is List<ChannelRow> gridRows && int.TryParse(gc[0], out var gri) && gri < gridRows.Count && double.TryParse(gc.ElementAtOrDefault(1), out var gm))
                {
                    var t = _gStart.AddMinutes(gm);
                    var prog = EpgService.Range(gridRows[gri].Channel, t, t.AddSeconds(1)).FirstOrDefault();
                    Log.Info($"livetv: gridclick {gridRows[gri].Name} at {t:HH:mm} -> {prog?.Title ?? "-"}");
                    Activate(gridRows[gri].Channel, prog);
                }
                break;
            case "guidemove" when double.TryParse(a1, out var mv): MoveGuide(mv); break;
            case "number": _typedNumber = a1; JumpToNumber(); break;
            case "clearhistory": ClearHistory(a1); break;
            case "adddialog": Dispatcher.BeginInvoke(() => OnAddSource(this, new RoutedEventArgs())); break;
            case "addsource":
                var x = a1.Split('|');
                AddSource(x[0] == "xtream"
                    ? new IptvSource { Kind = "xtream", Name = x[4], Server = x[1], Username = x[2], Password = x[3] }
                    : new IptvSource { Name = x[0], Url = x[1], EpgUrl = x.Length > 2 && x[2].Length > 0 ? x[2] : null });
                break;
            case "dump":
                Log.Info($"livetv: tab={_tab} {_rows.Count} channels, group={_group}, visible={(ChannelList.ItemsSource as List<ChannelRow>)?.Count}, sel={_selected?.Name}, info='{SourceInfo.Text}', preview={PreviewVisible} frame={PreviewFrame.ActualWidth:0}x{PreviewFrame.ActualHeight:0} h={PreviewFrame.Height} slot={PreviewSlot.ActualWidth:0}x{PreviewSlot.ActualHeight:0}, hint='{PreviewHintText.Text}', ambient={AmbientLayer.Opacity:0.00}/{_lastAvg}");
                if (_tab is "live" or "guide" && ChannelList.ItemsSource is List<ChannelRow> vr)
                    foreach (var r in vr.Take(6)) Log.Info($"livetv:   {r.NumberText} {r.CleanName} [{r.QualityText}] | {r.Channel.Group} | now='{r.NowText}' left='{r.TimeLeftText}' | logo={(r.Logo != null)} | {XtreamClient.Mask(r.Channel.Url)}");
                if (GroupList.ItemsSource is List<GroupRow> gl2) Log.Info("livetv: groups " + string.Join(" | ", gl2.Take(8).Select(gg => gg.Name + " " + gg.Count)));
                if (_tab is "vod" or "series") Log.Info($"livetv: library {_libRows.Count} items, shown {_libShown}, cat={_category}, detail={_detail?.Name}, episodes={_episodes.Count}, play='{DetailPlayText.Text}'");
                if (GuideList.ItemsSource is List<GuideRow> gl) Log.Info("livetv: guide " + string.Join(" | ", gl.Take(8).Select(gg => gg.TimeText + " " + gg.Title + (gg.Tag.Length > 0 ? " [" + gg.Tag + "]" : ""))));
                if (_tab == "guide") Log.Info($"livetv: grid {GuideRange.Text}, rows={(GuideGrid.ItemsSource as List<ChannelRow>)?.Count}, reminders={ReminderService.Upcoming().Count}, ruler={Ruler.ActualWidth:0}x{Ruler.ActualHeight:0} w={Ruler.Width} vis={Ruler.IsVisible}, views={FindVisuals<GuideRowView>(GuideGrid).Count()} first={FindVisuals<GuideRowView>(GuideGrid).FirstOrDefault()?.ActualWidth:0}");
                break;
        }
    }
}
