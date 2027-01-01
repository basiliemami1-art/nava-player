using System.Collections.Specialized;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using NavaPlayer.Controls;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The bookmarks of the film that plays: mark this moment, jump, change a note, delete (Ctrl+Shift+B).</summary>
public sealed class BookmarksWindow : Window
{
    private readonly PlayerViewModel _vm;
    private readonly ListBox _list = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly StackPanel _empty;
    private readonly TextBox _note;
    private readonly Button _add, _clear, _undo;
    private readonly DispatcherTimer _clock;
    private double? _at; // the moment asked for (a right click on the seek bar); null follows the film
    private string _suggested = "";
    private List<BookmarkItem>? _before; // what an undo brings back
    private string? _beforeSource;

    public BookmarksWindow(MainWindow owner, double? at = null)
    {
        _vm = owner.Vm;
        _at = at;
        ToolWindow.Theme(this, owner, L.T("نشانک‌های این فیلم", "Bookmarks"), 560, 520);

        var root = new DockPanel { Margin = new Thickness(18) };
        Content = root;

        var addRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        addRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _note = new TextBox { MinHeight = 40, Padding = new Thickness(12, 8, 12, 8), VerticalContentAlignment = VerticalAlignment.Center, Tag = L.T("یادداشت این صحنه…", "A note for this scene…"), MaxLength = 200 };
        AutomationProperties.SetName(_note, L.T("یادداشت نشانک", "Bookmark note"));
        addRow.Children.Add(_note);
        _add = ToolWindow.Button("", Add, primary: true);
        _add.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(_add, 1);
        addRow.Children.Add(_add);
        DockPanel.SetDock(addRow, Dock.Top);
        root.Children.Add(addRow);

        var bottom = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        bottom.Children.Add(ToolWindow.Button(L.T("بستن", "Close"), Close));
        _clear = ToolWindow.Button(L.T("پاک کردن همه", "Clear all"), ClearAll);
        bottom.Children.Add(_clear);
        _undo = ToolWindow.Button(L.T("برگرداندن پاک‌شده‌ها", "Undo delete"), Undo);
        _undo.Visibility = Visibility.Collapsed;
        bottom.Children.Add(_undo);
        root.Children.Add(bottom);

        _empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 360 };
        var star = new TextBlock { Text = Glyphs.Code(0xE734), FontSize = 34, HorizontalAlignment = HorizontalAlignment.Center };
        star.SetResourceReference(TextBlock.FontFamilyProperty, "IconFont");
        star.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        _empty.Children.Add(star);
        var hint = ToolWindow.Dim(Fa.KeepTokens(L.T("صحنه‌هایی که می‌خواهید دوباره پیدا کنید اینجا جمع می‌شوند. هنگام تماشا هم با Ctrl+B همان لحظه را نشانه بگذارید.",
            "Scenes you want to find again are kept here. While watching, Ctrl+B marks the moment.")));
        hint.TextAlignment = TextAlignment.Center;
        hint.Margin = new Thickness(0, 12, 0, 0);
        _empty.Children.Add(hint);

        _list.SetResourceReference(StyleProperty, "PlainListBox");
        _list.SetResourceReference(ItemsControl.ItemContainerStyleProperty, "TextListItem");
        AutomationProperties.SetName(_list, Title);
        _list.PreviewMouseLeftButtonUp += (_, e) => { if (RowOf(e.OriginalSource) is { } row && !OnButton(e.OriginalSource)) Jump(row); };
        _list.KeyDown += OnListKey;
        root.Children.Add(new Grid { Children = { _empty, _list } });

        _note.PreviewKeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Add(); } };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        _vm.Bookmarks.CollectionChanged += OnChanged;
        _clock = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => ShowMoment(), Dispatcher);
        Closed += (_, _) => { _clock.Stop(); _vm.Bookmarks.CollectionChanged -= OnChanged; };
        Loaded += (_, _) => { ShowMoment(); Rebuild(); _note.Focus(); _note.SelectAll(); };
    }

    /// <summary>Opens at another moment (the window was already there).</summary>
    internal void SetMoment(double? at)
    {
        _at = at;
        _suggested = _note.Text; // the note of the old moment gives way
        ShowMoment();
        Activate();
    }

    private double Moment => _at ?? _vm.Position;

    private void ShowMoment()
    {
        bool can = _vm.CanBookmark;
        _add.IsEnabled = _note.IsEnabled = can;
        _add.Content = can ? L.T("نشانک در ", "Mark ") + Fa.Time(Moment, _vm.Duration >= 3600) : L.T("نشانک", "Mark");
        if (_note.Text != _suggested) return; // the viewer has written something
        var next = can ? _vm.SuggestBookmarkLabel(Moment) : "";
        if (next == _suggested) return;
        bool all = _note.IsKeyboardFocused && _note.SelectionLength == _note.Text.Length;
        _note.Text = _suggested = next;
        if (all) _note.SelectAll();
    }

    private void Add()
    {
        if (_vm.AddBookmark(Moment, _note.Text) is not { } added) return;
        _at = null;
        _suggested = _note.Text;
        ShowMoment();
        Rebuild(added.Id);
    }

    private bool _queued;

    private void OnChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_queued) return;
        _queued = true;
        Dispatcher.BeginInvoke(() => { _queued = false; Rebuild(); }, DispatcherPriority.Background);
    }

    private void Rebuild(string? select = null)
    {
        select ??= Selected()?.Id;
        _list.Items.Clear();
        foreach (var b in _vm.Bookmarks) _list.Items.Add(Row(b));
        bool any = _list.Items.Count > 0;
        _list.Visibility = _clear.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        _empty.Visibility = any ? Visibility.Collapsed : Visibility.Visible;
        if (_beforeSource != _vm.Current?.Source) { _before = null; _beforeSource = null; } // another film
        _undo.Visibility = _before != null ? Visibility.Visible : Visibility.Collapsed;
        if (_list.Items.OfType<ListBoxItem>().FirstOrDefault(i => (i.Tag as BookmarkItem)?.Id == select) is { } same)
        {
            same.IsSelected = true;
            _list.ScrollIntoView(same);
        }
    }

    private ListBoxItem Row(BookmarkItem b)
    {
        var row = new Grid { MinHeight = 32, Background = System.Windows.Media.Brushes.Transparent };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var time = new TextBlock { Text = b.TimeText, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        time.SetResourceReference(TextBlock.ForegroundProperty, "Accent2Ink");
        row.Children.Add(time);
        bool noted = !string.IsNullOrWhiteSpace(b.Label);
        var label = new TextBlock { Text = noted ? b.Label : L.T("بدون یادداشت", "No note"), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = noted ? b.Label : null };
        label.SetResourceReference(TextBlock.ForegroundProperty, noted ? "Text" : "TextDim");
        Bidi.SetAuto(label, "Right");
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        row.Children.Add(Tool(Glyphs.Code(0xE70F), L.T("تغییر یادداشت (F2)", "Change the note (F2)"), 2, () => Rename(b)));
        row.Children.Add(Tool(Glyphs.Bin, L.T("حذف (Del)", "Delete (Del)"), 3, () => Delete(b)));
        var item = new ListBoxItem { Content = row, Tag = b };
        AutomationProperties.SetName(item, b.DisplayLine);
        return item;
    }

    private static Button Tool(string glyph, string tip, int column, Action run)
    {
        var t = new Button { Content = glyph, ToolTip = tip, Width = 32, Height = 32, FontSize = 13, Margin = new Thickness(4, 0, 0, 0) };
        t.SetResourceReference(StyleProperty, "IconButton");
        AutomationProperties.SetName(t, tip);
        t.Click += (_, _) => run();
        Grid.SetColumn(t, column);
        return t;
    }

    private BookmarkItem? Selected() => (_list.SelectedItem as ListBoxItem)?.Tag as BookmarkItem;

    private static T? Up<T>(object? source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d != null; d = d is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
            if (d is T found) return found;
        return null;
    }

    private static BookmarkItem? RowOf(object? source) => Up<ListBoxItem>(source)?.Tag as BookmarkItem;
    private static bool OnButton(object? source) => Up<Button>(source) != null;

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (Selected() is not { } b || OnButton(e.OriginalSource)) return;
        switch (e.Key)
        {
            case Key.Enter: Jump(b); break;
            case Key.Delete: Delete(b); break;
            case Key.F2: Rename(b); break;
            default: return;
        }
        e.Handled = true;
    }

    private void Jump(BookmarkItem b) => _vm.Seek(b.Time);

    private void Rename(BookmarkItem b)
    {
        if (PromptText(this, L.T("یادداشت نشانک", "Bookmark note"), b.Label, L.T("ذخیره", "Save")) is { } text) _vm.RenameBookmark(b, text);
    }

    private void Remember()
    {
        _before = _vm.Bookmarks.ToList();
        _beforeSource = _vm.Current?.Source;
    }

    private void Delete(BookmarkItem b)
    {
        Remember();
        _vm.RemoveBookmark(b);
        Rebuild();
    }

    private void ClearAll()
    {
        Remember();
        _vm.SetBookmarks(Array.Empty<BookmarkItem>());
        Rebuild();
        _undo.Focus();
    }

    private void Undo()
    {
        if (_before == null || _beforeSource != _vm.Current?.Source) return;
        var now = _vm.Bookmarks.ToList();
        _vm.SetBookmarks(_before.Concat(now.Where(n => _before.All(o => o.Id != n.Id))).ToList()); // marks set since the deletion stay
        _before = null;
        Rebuild();
    }

    /// <summary>One line of text from the user; null when the window was closed without <paramref name="ok"/>.</summary>
    internal static string? PromptText(Window owner, string title, string initial, string ok)
    {
        var win = new Window();
        ToolWindow.Theme(win, owner, title, 440, 175);
        win.SizeToContent = SizeToContent.Height;
        win.MinHeight = 0;
        win.ResizeMode = ResizeMode.NoResize;
        var panel = new StackPanel { Margin = new Thickness(18) };
        win.Content = panel;
        var box = new TextBox { Text = initial, MinHeight = 40, Padding = new Thickness(12, 8, 12, 8), MaxLength = 200 };
        AutomationProperties.SetName(box, title);
        panel.Children.Add(box);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
        string? chosen = null;
        void Done() { chosen = box.Text.Trim(); win.DialogResult = true; }
        buttons.Children.Add(ToolWindow.Button(ok, Done, primary: true));
        buttons.Children.Add(ToolWindow.Button(L.T("انصراف", "Cancel"), win.Close));
        panel.Children.Add(buttons);
        win.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && box.IsKeyboardFocused) { e.Handled = true; Done(); }
            else if (e.Key == Key.Escape) win.Close();
        };
        win.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return win.ShowDialog() == true ? chosen : null;
    }
}
