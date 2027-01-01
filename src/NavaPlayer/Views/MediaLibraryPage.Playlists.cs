using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using NavaPlayer.Controls;
using NavaPlayer.Library;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>Play lists on the music page: choose one, fill it from the right-click menu, keep its own order.</summary>
public partial class MediaLibraryPage
{
    private MusicPlaylist? _playlist;
    private List<Row> _playlistRows = new();
    /// <summary>Songs of a list that lie outside the library's folders, read once.</summary>
    private readonly Dictionary<string, CatalogEntry> _outside = new(StringComparer.OrdinalIgnoreCase);
    private int _playlistGeneration;

    private void InitPlaylists()
    {
        if (!_music) return;
        PlaylistButton.Visibility = Visibility.Visible;
        MusicPlaylistService.Changed += () => Dispatcher.BeginInvoke(FillPlaylists);
        MediaList.ContextMenuOpening += OnMediaMenu;
        Gallery.ContextMenuOpening += OnMediaMenu;
        MediaList.PreviewKeyDown += OnPlaylistKey;
        FillPlaylists();
    }

    /// <summary>The names in the box (shown once there is a list), and the rows of the chosen one.</summary>
    private void FillPlaylists()
    {
        var lists = MusicPlaylistService.All();
        _playlist = lists.FirstOrDefault(p => p.Id == _playlist?.Id);
        bool before = _loading; _loading = true;
        PlaylistFilter.Items.Clear();
        PlaylistFilter.Items.Add(new ComboBoxItem { Content = L.T("همهٔ آهنگ‌ها", "All songs") });
        foreach (var p in lists)
        {
            PlaylistFilter.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        }
        PlaylistFilter.SelectedIndex = _playlist == null ? 0 : 1 + lists.FindIndex(p => p.Id == _playlist.Id);
        PlaylistFilter.Visibility = lists.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _loading = before;
        _ = LoadPlaylistRowsAsync();
    }

    private void OnPlaylist(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _playlist = (PlaylistFilter.SelectedItem as ComboBoxItem)?.Tag as MusicPlaylist;
        _ = LoadPlaylistRowsAsync();
    }

    /// <summary>The rows of the chosen list in its own order; a file outside the library is read in the background.</summary>
    private async Task LoadPlaylistRowsAsync()
    {
        int generation = ++_playlistGeneration;
        if (_playlist is not { } list) { _playlistRows = new(); ApplyFilter(); return; }
        var known = _all.DistinctBy(r => r.Entry.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(r => r.Entry.Path, StringComparer.OrdinalIgnoreCase);
        var unknown = list.Tracks.Where(t => !known.ContainsKey(t) && !_outside.ContainsKey(t)).ToList();
        if (unknown.Count > 0)
        {
            StatusText.Text = L.T("در حال خواندن پلی‌لیست…", "Reading the playlist…");
            var read = await Task.Run(() => unknown.Select(MediaCatalog.Describe).ToList());
            if (generation != _playlistGeneration) return;
            foreach (var entry in read) _outside[entry.Path] = entry;
        }
        _playlistRows = list.Tracks.Select(t => known.TryGetValue(t, out var row) ? row : new Row(_outside[t], null, null)).ToList();
        string? selected = _selected?.Entry.Path;
        ApplyFilter();
        if (selected != null) MediaList.SelectedItem = _visible.FirstOrDefault(r => r.Entry.Path == selected);
    }

    private static MenuItem Entry(string text, Action run, string? key = null)
    {
        var item = new MenuItem { Header = text, InputGestureText = key ?? "" };
        item.Click += (_, _) => run();
        return item;
    }

    private void OnPlaylistMenu(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { FlowDirection = L.Flow, PlacementTarget = (UIElement)sender, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        menu.Items.Add(Entry(L.T("پلی‌لیست جدید…", "New playlist…"), () => NewPlaylist(Array.Empty<string>())));
        menu.Items.Add(Entry(L.T("آوردن از فایل M3U…", "Import from an M3U file…"), ImportPlaylist));
        if (_playlist is { } list)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry(L.T("تغییر نام…", "Rename…"), () => RenamePlaylist(list)));
            if (list.Tracks.Count > 0) menu.Items.Add(Entry(L.T("ذخیره در فایل M3U…", "Save to an M3U file…"), () => ExportPlaylist(list)));
            menu.Items.Add(Entry(L.T("حذف این پلی‌لیست…", "Delete this playlist…"), () => DeletePlaylist(list)));
        }
        menu.IsOpen = true;
    }

    private void OnMediaMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var origin = e.OriginalSource as FrameworkElement;
        List<Row> rows;
        if (origin?.DataContext is Tile tile)
        {
            rows = tile.Album && !string.IsNullOrWhiteSpace(tile.Item.Entry.Album)
                ? _visible.Where(r => r.Entry.Album == tile.Item.Entry.Album && r.Entry.Artist == tile.Item.Entry.Artist).ToList() : new List<Row> { tile.Item };
        }
        else
        {
            if (sender == Gallery || origin is not null && origin.DataContext is not Row && origin != MediaList) return; // the header or the empty space
            rows = MediaList.SelectedItems.Cast<Row>().ToList();
        }
        if (rows.Count == 0) return;
        // songs picked in any order go in as they stand on the page
        if (rows.Count > 1) { var picked = rows.ToHashSet(); rows = _visible.Where(picked.Contains).ToList(); }
        var menu = SongMenu(rows);
        menu.PlacementTarget = (UIElement)sender;
        if (e.CursorLeft < 0 && origin != null) { menu.PlacementTarget = origin; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; }
        menu.IsOpen = true;
    }

    private ContextMenu SongMenu(List<Row> rows)
    {
        var menu = new ContextMenu { FlowDirection = L.Flow };
        var paths = rows.Select(r => r.Entry.Path).ToList();
        bool playable = rows.Any(r => !r.Entry.Missing);
        if (playable)
        {
            menu.Items.Add(Entry(L.T("پخش", "Play"), () => { if (rows.Count == 1) { MediaList.SelectedItem = rows[0]; OnPlaySelected(this, new RoutedEventArgs()); } else Play(rows.Select(r => r.Entry)); }));
            menu.Items.Add(Entry(L.T("افزودن به صف", "Add to the queue"), () => Play(rows.Select(r => r.Entry), true)));
            menu.Items.Add(new Separator());
        }
        var add = new MenuItem { Header = L.T("افزودن به پلی‌لیست", "Add to a playlist") };
        foreach (var p in MusicPlaylistService.All().Where(p => p.Id != _playlist?.Id))
        {
            var label = new TextBlock { Text = p.Name, MaxWidth = 280, TextTrimming = TextTrimming.CharacterEllipsis };
            Bidi.SetAuto(label, "Keep");
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => AddTo(p, paths);
            add.Items.Add(item);
        }
        if (add.Items.Count > 0) add.Items.Add(new Separator());
        add.Items.Add(Entry(L.T("پلی‌لیست جدید…", "New playlist…"), () => NewPlaylist(paths)));
        menu.Items.Add(add);
        if (_playlist is { } list)
        {
            if (rows.Count == 1 && list.Tracks.Count > 1)
            {
                menu.Items.Add(Entry(L.T("یکی بالاتر", "Move up"), () => MoveInPlaylist(paths[0], -1), "Alt+↑"));
                menu.Items.Add(Entry(L.T("یکی پایین‌تر", "Move down"), () => MoveInPlaylist(paths[0], 1), "Alt+↓"));
            }
            menu.Items.Add(Entry(L.T("برداشتن از این پلی‌لیست", "Remove from this playlist"), () => RemoveFromPlaylist(paths), "Del"));
        }
        if (rows.Count == 1 && playable)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(Entry(L.T("پوشهٔ فایل", "File folder"), () => { MediaList.SelectedItem = rows[0]; _selected = rows[0]; OnLocate(this, new RoutedEventArgs()); }));
        }
        return menu;
    }

    private void OnPlaylistKey(object sender, KeyEventArgs e)
    {
        if (_playlist == null || MediaList.SelectedItems.Count == 0) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Delete && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            RemoveFromPlaylist(MediaList.SelectedItems.Cast<Row>().Select(r => r.Entry.Path).ToList());
        }
        else if (key is Key.Up or Key.Down && Keyboard.Modifiers == ModifierKeys.Alt && MediaList.SelectedItem is Row row)
        {
            e.Handled = true;
            MoveInPlaylist(row.Entry.Path, key == Key.Up ? -1 : 1);
        }
    }

    private void AddTo(MusicPlaylist list, List<string> paths)
    {
        int added = MusicPlaylistService.AddTracks(list.Id, paths);
        _window.ShowToast(Glyphs.Code(0xE8D6), added > 0 ? Songs(added) + L.T($" به «{list.Name}» اضافه شد", $" added to “{list.Name}”") : L.T($"این آهنگ‌ها از قبل در «{list.Name}» هستند", $"Already in “{list.Name}”"));
    }

    private static string Songs(int n) => Fa.Num(n) + L.T(" آهنگ", n == 1 ? " song" : " songs");

    private void NewPlaylist(IReadOnlyCollection<string> paths)
    {
        if (BookmarksWindow.PromptText(_window, L.T("نام پلی‌لیست جدید", "Name the new playlist"), "", L.T("ساختن", "Create")) is not { Length: > 0 } name) return;
        var made = MusicPlaylistService.Create(name, paths);
        if (paths.Count > 0) _window.ShowToast(Glyphs.Code(0xE8D6), Songs(made.Tracks.Count) + L.T($" در پلی‌لیست «{made.Name}» گذاشته شد", $" put in the playlist “{made.Name}”"));
        else Choose(made);
    }

    private void Choose(MusicPlaylist? list)
    {
        _playlist = list;
        FillPlaylists();
    }

    private void RenamePlaylist(MusicPlaylist list)
    {
        if (BookmarksWindow.PromptText(_window, L.T("نام پلی‌لیست", "Playlist name"), list.Name, L.T("ذخیره", "Save")) is { Length: > 0 } name) MusicPlaylistService.Rename(list.Id, name);
    }

    private void DeletePlaylist(MusicPlaylist list)
    {
        if (MessageBox.Show(_window, L.T($"پلی‌لیست «{list.Name}» حذف شود؟ خود آهنگ‌ها دست نمی‌خورند.", $"Delete the playlist “{list.Name}”? The songs themselves stay where they are."),
                L.T("موسیقی", "Music"), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No, L.En ? 0 : MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) != MessageBoxResult.Yes) return;
        MusicPlaylistService.Delete(list.Id);
    }

    private void RemoveFromPlaylist(List<string> paths)
    {
        if (_playlist is not { } list) return;
        int at = MediaList.SelectedIndex, removed = MusicPlaylistService.RemoveTracks(list.Id, paths);
        if (removed == 0) return;
        _window.ShowToast(Glyphs.Bin, Songs(removed) + L.T($" از «{list.Name}» برداشته شد؛ فایل‌ها سر جایشان هستند", $" taken out of “{list.Name}”; the files stay on your disk"));
        Dispatcher.BeginInvoke(() => { if (_visible.Count > 0 && at >= 0) MediaList.SelectedIndex = Math.Min(at, _visible.Count - 1); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private void MoveInPlaylist(string path, int by)
    {
        if (_playlist == null) return;
        // sorted by a column the list would not show its own order: go back to it first
        foreach (var column in MediaList.Columns) column.SortDirection = null;
        MediaList.Items.SortDescriptions.Clear();
        MusicPlaylistService.Move(_playlist.Id, path, by);
    }

    private void ImportPlaylist()
    {
        var dialog = new OpenFileDialog { Title = L.T("انتخاب فهرست پخش", "Choose a playlist file"), Filter = L.T("فهرست پخش", "Playlists") + " (M3U, M3U8)|*.m3u;*.m3u8" };
        if (dialog.ShowDialog(_window) == true) ImportPlaylist(dialog.FileName);
    }

    internal void ImportPlaylist(string file)
    {
        try
        {
            var (made, skipped) = MusicPlaylistService.ImportM3u8(file);
            Choose(made);
            _window.ShowToast(Glyphs.Code(0xE8D6), Songs(made.Tracks.Count) + L.T(" آورده شد", " imported") + (skipped == 0 ? "" : L.T($"؛ {Fa.Num(skipped)} مورد دیگر (لینک یا فیلم) کنار گذاشته شد", $"; {skipped} other items (links or films) were left out")));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { _window.ShowToast(Glyphs.Warning, ex.Message, error: true); }
    }

    private void ExportPlaylist(MusicPlaylist list)
    {
        var dialog = new SaveFileDialog { Filter = "M3U8|*.m3u8", FileName = string.Concat(list.Name.Split(Path.GetInvalidFileNameChars())) + ".m3u8" };
        if (dialog.ShowDialog(_window) != true) return;
        try
        {
            MusicPlaylistService.ExportM3u8(list, dialog.FileName);
            _window.ShowToast(Glyphs.Code(0xE73E), L.T("پلی‌لیست ذخیره شد", "Playlist saved"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _window.ShowToast(Glyphs.Warning, ex.Message, error: true); }
    }

    /// <summary>Test hook: "new name", "add name" (all rows shown), "show name", "import file", "menu", "del", "down".</summary>
    internal void TestPlaylists(string command)
    {
        var (verb, arg) = command.IndexOf(' ') is > 0 and var i ? (command[..i], command[(i + 1)..]) : (command, "");
        MusicPlaylist? Named() => MusicPlaylistService.All().FirstOrDefault(p => p.Name == arg);
        switch (verb)
        {
            case "new": MusicPlaylistService.Create(arg); break;
            case "add": if (Named() is { } to) AddTo(to, _visible.Select(r => r.Entry.Path).ToList()); break;
            case "show": Choose(Named()); break;
            case "import": ImportPlaylist(arg); break;
            case "tools": OnPlaylistMenu(PlaylistButton, new RoutedEventArgs()); break;
            case "menu": if (_visible.Count > 0) { MediaList.SelectedIndex = 0; var m = SongMenu(new List<Row> { _visible[0] }); m.PlacementTarget = MediaList; m.Placement = System.Windows.Controls.Primitives.PlacementMode.Center; m.IsOpen = true; } break;
            case "del": if (_visible.Count > 0) { MediaList.SelectedIndex = 0; RemoveFromPlaylist(new List<string> { _visible[0].Entry.Path }); } break;
            case "down": if (_visible.Count > 0) { MediaList.SelectedIndex = 0; MoveInPlaylist(_visible[0].Entry.Path, 1); } break;
            default: Log.Info($"playlists {MusicPlaylistService.All().Count} chosen='{_playlist?.Name}' rows={string.Join('|', _visible.Select(r => r.Title))} missing={_visible.Count(r => r.Entry.Missing)}"); break;
        }
    }
}
