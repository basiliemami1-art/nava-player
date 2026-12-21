using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace NavaPlayer.Views;

public partial class MediaLibraryPage
{
    private sealed record Tile(Row Item, double Width, double Height, string Label, string Caption, bool Music, bool Album)
    {
        public double InnerWidth => Width - 18;
        public string Glyph => Music ? "" : "";
        public double Progress => Item.History?.Progress ?? 0;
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
        double usable = Math.Max(110, Gallery.ActualWidth - 40);
        bool posters = ViewMode.SelectedIndex == 2;
        int columns = Math.Max(1, (int)(usable / (posters ? 164 : 200)));
        double width = Math.Floor(usable / columns) - 8;
        double height = Math.Round((width - 18) * (_music ? 1 : posters ? 1.45 : 0.56));
        if (Gallery.ActualHeight > 0) height = Math.Min(height, Math.Max(78, Gallery.ActualHeight - 92));
        bool albums = posters && _music;
        IEnumerable<Row> shown = _visible;
        if (albums) shown = shown.DistinctBy(r => (r.Entry.Artist,
            string.IsNullOrWhiteSpace(r.Entry.Album) ? r.Entry.Path : r.Entry.Album));
        Gallery.ItemsSource = shown.Select(row => new Tile(row, width, height,
            albums && !string.IsNullOrWhiteSpace(row.Entry.Album) ? row.Entry.Album : row.Title,
            _music ? row.Entry.Artist : string.Join(L.Sep, new[] { row.Episode, row.State }.Where(s => !string.IsNullOrEmpty(s))),
            _music, albums)).Chunk(columns).ToList();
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
