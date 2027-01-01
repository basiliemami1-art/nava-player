using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NavaPlayer.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class MediaLibraryPage
{
    private sealed record Tile(Row Item, double Width, double Height, string Label, string Caption, bool Music, bool Album, HistoryEntry? Progressing)
    {
        public string Glyph => Music ? "" : "";
        public string? Rating => Music || string.IsNullOrEmpty(Item.Meta?.RatingText) ? null : Item.Meta.RatingText;
        public bool Started => Progressing is { IsFinished: false, Position: > 10 };
        public double ProgressWidth => Math.Max(0, Width - 20) * (Progressing?.Progress ?? 0);
    }
    private void OnToggleFilters(object sender, RoutedEventArgs args) =>
        ExtraFilters.Visibility = ExtraFilters.IsVisible ? Visibility.Collapsed : Visibility.Visible;
    private void OnClearFilters(object sender, RoutedEventArgs args)
    {
        foreach (var box in new[] { KindFilter, WatchFilter, GenreFilter, QualityFilter, ArtistFilter, AlbumFilter, YearFilter })
            box.SelectedIndex = 0;
    }
    private void OnViewMode(object sender, SelectionChangedEventArgs args)
    {
        if (Gallery == null) return;
        if (_music) SettingsService.Current.MusicView = ViewMode.SelectedIndex;
        else SettingsService.Current.LibraryView = ViewMode.SelectedIndex;
        SettingsService.Save(false);
        RefreshGallery();
    }
    private void OnGallerySize(object sender, SizeChangedEventArgs e)
    {
        if ((e.WidthChanged || e.HeightChanged) && e.NewSize.Width > 0) RefreshGallery();
    }
    private void RefreshGallery()
    {
        bool grid = ViewMode.SelectedIndex > 0;
        MediaList.Visibility = grid ? Visibility.Collapsed : Visibility.Visible;
        Gallery.Visibility = grid ? Visibility.Visible : Visibility.Collapsed;
        if (!grid) { Gallery.ItemsSource = null; return; }
        bool posters = ViewMode.SelectedIndex == 2;
        const double gap = 18;
        double usable = Math.Max(110, Gallery.ActualWidth - 14);
        int columns = Math.Max(1, (int)(usable / (posters && !_music ? 172 : 212)));
        double width = Math.Floor(usable / columns - gap);
        double height = Math.Round(width * (_music ? 1 : posters ? 1.5 : 0.5625));
        if (Gallery.ActualHeight > 0) height = Math.Min(height, Math.Max(78, Gallery.ActualHeight - 78));
        IEnumerable<Tile> tiles;
        if (posters && _music)
            tiles = _visible.DistinctBy(r => (r.Entry.Artist, string.IsNullOrWhiteSpace(r.Entry.Album) ? r.Entry.Path : r.Entry.Album))
                .Select(r => new Tile(r, width, height, string.IsNullOrWhiteSpace(r.Entry.Album) ? r.Title : r.Entry.Album, r.Entry.Artist, true, true, null));
        else if (posters)
            // one poster for a show, standing for the episode to go on with
            tiles = _visible.GroupBy(r => r.Entry.SeriesKey ?? r.Entry.Path).Select(g =>
            {
                var watched = g.Where(r => r.History != null).OrderByDescending(r => r.History!.LastPlayed).FirstOrDefault();
                var row = watched ?? g.First();
                int episodes = g.DistinctBy(r => (r.Entry.Season, r.Entry.Episode)).Count();
                string caption = row.Entry.SeriesKey == null ? Fa.Join(new[] { row.Year?.ToString() is { } y ? Fa.Digits(y) : null, row.StartedText })
                    : Fa.Num(episodes) + L.T(" قسمت", episodes == 1 ? " episode" : " episodes");
                return new Tile(row, width, height, row.Title, caption, false, false, row.History);
            });
        else
            tiles = _visible.Select(r => new Tile(r, width, height, r.Title,
                _music ? r.Entry.Artist : Fa.Join(new[] { r.Episode, r.State }), _music, false, r.History));
        Gallery.ItemsSource = tiles.Chunk(columns).ToList();
    }

    /// <summary>An empty library asks for a folder; a search without results offers to clear the filters.</summary>
    private void ShowEmptyState()
    {
        bool emptyList = _playlist != null && _playlistRows.Count == 0;
        bool none = _all.Count == 0 && PlaylistFilter.Items.Count <= 1, scanning = Library.MediaCatalog.IsScanning, nothing = _visible.Count == 0;
        EmptyState.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
        FilterBar.Visibility = PageActions.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        ContentGrid.Visibility = nothing ? Visibility.Collapsed : Visibility.Visible;
        StatusText.Visibility = none && !scanning ? Visibility.Collapsed : Visibility.Visible;
        if (!nothing) return;
        EmptyButton.Visibility = none && scanning ? Visibility.Collapsed : Visibility.Visible;
        (EmptyGlyph.Text, EmptyTitle.Text, EmptyText.Text, EmptyButton.Content) =
            none && scanning ? (Glyphs.Refresh, L.T("در حال بررسی پوشه‌ها…", "Looking through your folders…"), L.T("فیلم‌ها و سریال‌ها به‌محض پیدا شدن اینجا می‌آیند.", "Everything shows up here as it is found."), "")
            : none && _music ? (Glyphs.Code(0xE8D6), L.T("موسیقی شما کجاست؟", "Where is your music?"), L.T("پوشهٔ آهنگ‌ها را نشان دهید تا نوا آلبوم‌ها و خوانندگان را مرتب کند. فایل‌ها جابه‌جا نمی‌شوند.", "Point Nava to your music folder and it sorts the albums and artists. Your files stay where they are."), L.T("افزودن پوشه…", "Add folder…"))
            : none ? (Glyphs.Code(0xE8B7), L.T("فیلم‌های شما کجا هستند؟", "Where are your movies?"), L.T("پوشهٔ فیلم‌ها و سریال‌ها را نشان دهید تا نوا پوستر، فصل‌ها و قسمت‌ها را مرتب کند. فایل‌ها جابه‌جا نمی‌شوند.", "Point Nava to your movies folder and it sorts posters, seasons and episodes. Your files stay where they are."), L.T("افزودن پوشه…", "Add folder…"))
            : emptyList ? (Glyphs.Code(0xE8D6), L.T("این پلی‌لیست هنوز خالی است", "This playlist is still empty"), L.T("روی یک آهنگ یا آلبوم راست‌کلیک کنید و «افزودن به پلی‌لیست» را بزنید.", "Right-click a song or an album and choose “Add to a playlist”."), L.T("نمایش همهٔ آهنگ‌ها", "Show all songs"))
            : (Glyphs.Code(0xE721), L.T("چیزی پیدا نشد", "Nothing matches"), L.T("با این جستجو و فیلترها رسانه‌ای نیست.", "There is nothing under this search and these filters."), L.T("پاک کردن جستجو و فیلترها", "Clear search and filters"));
    }

    private void OnEmptyAction(object sender, RoutedEventArgs e)
    {
        if (_playlist != null && _playlistRows.Count == 0) { Choose(null); return; }
        if (_all.Count == 0) { OnAddFolder(sender, e); return; }
        Query.Text = "";
        OnClearFilters(sender, e);
    }

    private void OnTile(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Tile tile }) return;
        MediaList.SelectedItem = tile.Item;
        if (tile.Album && !string.IsNullOrWhiteSpace(tile.Item.Entry.Album))
        {
            AlbumFilter.SelectedItem = tile.Item.Entry.Album;
            ArtistFilter.SelectedItem = string.IsNullOrWhiteSpace(tile.Item.Entry.Artist) ? ArtistFilter.Items[0] : tile.Item.Entry.Artist;
            ViewMode.SelectedIndex = 0;
            ApplyFilter();
        }
        else if (DetailPanel.Visibility != Visibility.Visible) OnDetails(sender, e);
    }
    private void OnTilePlay(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button { DataContext: Tile tile } || tile.Album) return;
        MediaList.SelectedItem = tile.Item;
        OnPlaySelected(sender, e);
        e.Handled = true;
    }
    private void ChangeTile(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is Image { IsLoaded: true }) LoadTile(sender, new RoutedEventArgs());
    }
    private void UnloadTile(object sender, RoutedEventArgs e) => ((Image)sender).Source = null;
    private async void LoadTile(object sender, RoutedEventArgs e)
    {
        var image = (Image)sender;
        image.Source = null;
        if (image.DataContext is not Tile tile || tile.Item.PosterFile is not { } path) return;
        bool Current() => image.IsLoaded && ReferenceEquals(image.DataContext, tile);
        var bitmap = PosterCache.Peek(path, 360, 0) ?? await PosterCache.LoadAsync(path, 360, 0);
        if (Current()) image.Source = bitmap;
    }
}
