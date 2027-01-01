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
        [ObservableProperty] private string? _displayQuality;
        private static readonly Brush[] FallbackTiles =
        [
            Gradient(0xAA265D88,0x88312680), Gradient(0xAA135D66,0x883C5B85),
            Gradient(0xAA653495,0x88432976), Gradient(0xAA814254,0x88482268)
        ];
        public Brush DefaultTile => FallbackTiles[(uint)Channel.Number % (uint)FallbackTiles.Length];
        public Brush QualityBrush => DisplayQuality switch
        {
            "4K" => Q4K, "FHD" => QFhd, "SD" => QSd, _ => QHd
        };
        partial void OnDisplayQualityChanged(string? value)
        {
            OnPropertyChanged(nameof(QualityBrush));
            OnPropertyChanged(nameof(QualityVisibility));
        }
        public Visibility QualityVisibility => DisplayQuality != null ? Visibility.Visible : Visibility.Collapsed;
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
            DisplayQuality = QualityText = IptvService.QualityTag(c);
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
    private CancellationTokenSource? _loadCts, _shortGuide;
    private readonly DispatcherTimer _guideTimer;
    private readonly DispatcherTimer _searchDebounce;
    private readonly DispatcherTimer _numberTimer;
    private string _typedNumber = "";
    private bool _initialised;
    private (string Source, string Channel)? _pendingTune;

    // the guide grid's window on the time line
    private DateTime _gStart;
    private double GuideMinutes = 180;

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
            else if (e.PropertyName is nameof(PlayerViewModel.IsRecording) or nameof(PlayerViewModel.RecordingStatusText) or nameof(PlayerViewModel.CanRecordLive))
                Dispatcher.BeginInvoke(UpdateRecord, DispatcherPriority.Background);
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
        _shortGuide?.Cancel();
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
        _shortGuide?.Cancel();
        _queuedChannel = null;
        _tuneDebounce?.Stop();
        TuningFrame.Source = null;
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
            foreach (var r in _rows) { _byKey.TryAdd(r.Channel.Key, r); UpdateStar(r); r.RefreshCaptions(); r.TileBrush = r.DefaultTile; }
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
                SourceInfo.Text += L.T("، دریافت راهنمای برنامه…", " · fetching the program guide…");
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
            if (r.Channel.Key != playing || !playingNow) r.DisplayQuality = r.QualityText;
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
        else if (e.Key == Key.R && Keyboard.Modifiers == ModifierKeys.Control) { _window.Vm.ToggleLiveRecording(); e.Handled = true; }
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
        if (r == null) { SelName.Text = ""; UpdateSelected(); return; }
        if (!IsPlaying(r)) ChannelHealthText.Text = "";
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

    private void OnSelRecord(object sender, RoutedEventArgs e) => _window.Vm.ToggleLiveRecording();

    /// <summary>The record button belongs to the channel that plays; while it records, it counts and stops.</summary>
    private void UpdateRecord()
    {
        var vm = _window.Vm;
        SelRecord.Visibility = vm.IsRecording || _selected is { } r && IsPlaying(r) && vm.CanRecordLive ? Visibility.Visible : Visibility.Collapsed;
        SelRecordGlyph.Text = vm.IsRecording ? "\uE71A" : Controls.Glyphs.Record;
        SelRecordText.Text = vm.IsRecording ? vm.RecordingStatusText.Split(L.Sep)[0] : L.T("ضبط", "Record");
        SelRecordGlyph.SetResourceReference(ForegroundProperty, vm.IsRecording ? "Danger" : "Text");
        if (vm.IsRecording) SelRecord.SetResourceReference(BorderBrushProperty, "Danger"); else SelRecord.ClearValue(BorderBrushProperty);
        SelRecord.ToolTip = vm.IsRecording ? L.T("پایان ضبط، ", "Stop recording, ") + vm.RecordingStatusText + " (Ctrl+R)" : L.T("ضبط این شبکه روی کامپیوتر (Ctrl+R)", "Record this channel on the PC (Ctrl+R)");
        System.Windows.Automation.AutomationProperties.SetName(SelRecord, vm.IsRecording ? L.T("پایان ضبط", "Stop recording") : L.T("ضبط این شبکه", "Record this channel"));
    }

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
        double width = Stage.ActualWidth - 12; // the picture's margins
        if (width <= 0) return;
        SelRemindText.Visibility = width < 590 ? Visibility.Collapsed : Visibility.Visible;
        double maxHeight = Math.Max(116, Stage.ActualHeight - (width < 440 ? 212 : 178));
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
        if (!vm.IsResolving && _queuedChannel == null) TuningFrame.Source = null;
        PreviewHint.Visibility = vm.HasMedia && !vm.IsAudioOnly && !vm.IsResolving ? Visibility.Collapsed : Visibility.Visible;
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
        // before a channel is chosen there is nothing to name, record or remind of
        SelRow.Visibility = SelActions.Visibility = r == null ? Visibility.Collapsed : Visibility.Visible;
        UpdateRecord();
        if (r == null) return;
        var c = r.Channel;
        SelName.Text = r.CleanName;
        SelInitial.Text = r.Initial;
        SelLogo.Source = r.Logo;
        if (r.TileBrush != null) SelTile.Background = r.TileBrush;
        if (r.TileStroke != null) SelTile.BorderBrush = r.TileStroke;
        var meta = new List<string> { Fa.Digits(c.Number.ToString()), c.Group };
        if (!IsPlaying(r) && r.QualityText != null) meta.Add(r.QualityText);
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
        if (playing && cur != null) SelName.Text += L.Sep + cur.Title;
        if (playing && next != null)
            SelMeta.Text = L.T("بعدی، ", "Next · ") + Fa.Digits(next.Start.ToString("HH:mm")) + L.Sep + next.Title;
        NowCard.Visibility = cur != null ? Visibility.Visible : Visibility.Collapsed;
        if (cur != null)
        {
            NowTitle.Text = cur.Title;
            NowDesc.Text = cur.Description ?? "";
            NowDesc.Visibility = string.IsNullOrEmpty(cur.Description) ? Visibility.Collapsed : Visibility.Visible;
            NowTime.Text = Fa.Digits(cur.Start.ToString("HH:mm")) + L.T(" تا ", " to ") + Fa.Digits(cur.Stop.ToString("HH:mm"));
            NowLeft.Text = Fa.Digits(((int)Math.Ceiling((cur.Stop - now).TotalMinutes)).ToString()) + L.T(" دقیقه مانده", " min left");
            NowBar.Width = Math.Max(0, (NowCard.ActualWidth - 30) * cur.Progress(now));
            NextText.Text = next != null ? L.T("بعد، ", "Next, ") + Fa.Digits(next.Start.ToString("HH:mm")) + L.Sep + next.Title : "";
            NextText.Visibility = !playing && next != null ? Visibility.Visible : Visibility.Collapsed;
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
        _shortGuide?.Cancel();
        var client = _list?.Client;
        if (client == null || r.Channel.StreamId == null || EpgService.NowNext(r.Channel, DateTime.Now).Now != null) return;
        try
        {
            var cts = _shortGuide = new CancellationTokenSource();
            var list = await client.ShortEpgAsync(r.Channel.StreamId, 10, cts.Token);
            if (cts.IsCancellationRequested || _selected != r) return;
            if (list.Count == 0) return;
            EpgService.Add(r.Channel, list);
            _guideSignature = null;
            if (_selected == r) UpdateSelected();
            UpdateGuide();
            RefreshGuideGrid();
        }
        catch (OperationCanceledException) { }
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
        var item = PlaylistItem.FromUrl(client.ArchiveUrl(c.StreamId, start, minutes), c.Name + L.Sep + p.Title + L.T(" (آرشیو)", " (catch-up)"));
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
        if (_tab == "live" && e.Key == Key.Q && !SearchBox.IsKeyboardFocusWithin && Keyboard.Modifiers == ModifierKeys.None)
        {
            OnTvQuality(Stage.IsVisible ? TvQuality : CompactQuality, e);
            e.Handled = true;
            return;
        }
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
