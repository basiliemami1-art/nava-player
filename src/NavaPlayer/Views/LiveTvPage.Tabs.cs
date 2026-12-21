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

/// <summary>The page's tabs: live channels, the guide, films and series.</summary>
public partial class LiveTvPage
{
    // ------------------------------------------------------------ tabs

    private void OnTab(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string tab } || LivePane == null) return;
        _tab = tab;
        if (ActualWidth > 0) FitGroups(ActualWidth);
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
                name + L.T("، فصل ", " · season ") + Fa.Digits(x.Season.ToString()) + L.T(" قسمت ", " episode ") + Fa.Digits(x.Number.ToString()) + (x.Title.Length > 0 && !x.Title.Contains(name) ? " — " + x.Title : ""));
            it.Thumbnail = x.Image ?? _detail.Item.Icon;
            it.NameHint = $"{name} S{x.Season:00}E{x.Number:00}.{x.Extension ?? "mp4"}";
            return it;
        }).ToList();
        _window.ShowPage("player");
        _window.Vm.PlayItems(items, Math.Max(0, _episodes.IndexOf(ep)));
    }
}
