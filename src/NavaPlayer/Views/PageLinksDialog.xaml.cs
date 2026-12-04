using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The playable links found on a download page, grouped (720p / 480p / Aparat / YouTube).</summary>
public partial class PageLinksDialog : Window
{
    public sealed record Row(FoundLink Link, string Glyph)
    {
        public string Name => Link.Name;
    }

    private readonly List<FoundLink> _links;
    private string _group = "";

    /// <summary>The chosen link and the links of its group in order (the playlist to build).</summary>
    public (FoundLink Chosen, List<FoundLink> Group)? Result { get; private set; }

    public PageLinksDialog(string pageTitle, List<FoundLink> links)
    {
        InitializeComponent();
        _links = links;
        PageTitle.Text = pageTitle;
        var groups = links.GroupBy(l => l.Group).Select(g => (Name: g.Key, Count: g.Count())).ToList();
        foreach (var (name, count) in groups)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                GroupName = "groups",
                Content = name + " · " + Fa.Digits(count.ToString()),
                Tag = name,
            };
            rb.Checked += (_, _) => ShowGroup((string)rb.Tag);
            Groups.Children.Add(rb);
        }
        Groups.Visibility = groups.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (Groups.Children.Count > 0) ((RadioButton)Groups.Children[0]).IsChecked = true;
        else ShowGroup("");
    }

    private void ShowGroup(string group)
    {
        _group = group;
        var rows = _links.Where(l => l.Group == group).Select(l => new Row(l, l.Kind switch
        {
            FoundLinkKind.AparatPlaylist => Controls.Glyphs.Code(0xE8FD),
            FoundLinkKind.YouTube => Controls.Glyphs.Code(0xE768),
            _ => Controls.Glyphs.Code(0xE714),
        })).ToList();
        List.ItemsSource = rows;
        if (rows.Count > 0)
        {
            List.SelectedIndex = ResumeIndex(rows);
            List.ScrollIntoView(List.SelectedItem);
        }
        Count.Text = rows.Count > 1 && rows.All(r => r.Link.Kind == FoundLinkKind.File)
            ? Fa.Digits(rows.Count.ToString()) + L.T(" فایل — با پخش یکی، بقیه به ترتیب بعد از آن پخش می‌شوند", " files — play one and the rest follow in order")
            : "";
    }

    /// <summary>
    /// Where the viewer left off: the last-played episode of this list found in the history (the one
    /// after it when that was finished), else the first.
    /// </summary>
    private static int ResumeIndex(List<Row> rows)
    {
        var ids = rows.Select(r => HistoryService.MediaIdentity(r.Link.Url)).ToList();
        foreach (var h in HistoryService.Items) // newest first
        {
            var id = HistoryService.MediaIdentity(h.Source);
            if (id == null) continue;
            int i = ids.IndexOf(id);
            if (i < 0) continue;
            return h.IsFinished && i + 1 < rows.Count ? i + 1 : i;
        }
        return 0;
    }

    private void Accept()
    {
        if (List.SelectedItem is not Row row) return;
        var group = _links.Where(l => l.Group == _group).ToList();
        Result = (row.Link, row.Link.Kind == FoundLinkKind.File ? group : new List<FoundLink> { row.Link });
        DialogResult = true;
    }

    /// <summary>Test hook: "cancel", or "&lt;group&gt; &lt;index&gt;" to pick a row and accept.</summary>
    internal void TestPick(string arg)
    {
        Log.Info("page links picker: " + string.Join(" | ", _links.GroupBy(l => l.Group).Select(g => g.Key + "=" + g.Count())));
        if (arg == "cancel") { DialogResult = false; return; }
        var parts = arg.Split(' ');
        foreach (RadioButton rb in Groups.Children) if ((string)rb.Tag == parts[0]) rb.IsChecked = true;
        if (parts.Length > 1 && int.TryParse(parts[1], out int i) && i < List.Items.Count) List.SelectedIndex = i;
        Accept();
    }

    private void OnPlay(object sender, RoutedEventArgs e) => Accept();
    private void OnDoubleClick(object sender, MouseButtonEventArgs e) => Accept();
    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { DialogResult = false; e.Handled = true; }
        else if (e.Key == Key.Enter) { Accept(); e.Handled = true; }
    }

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.OriginalSource is Border or StackPanel or Grid) try { DragMove(); } catch { }
    }
}
