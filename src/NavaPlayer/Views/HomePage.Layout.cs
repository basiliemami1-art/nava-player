using System.Windows;
using System.Windows.Controls;
using NavaPlayer.Library;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class HomePage
{
    private readonly Dictionary<string, FrameworkElement> _homeBlocks = new();
    private HistoryEntry? _continueEntry;

    private void InitializeHomeLayout()
    {
        FrameworkElement Group(params FrameworkElement[] elements)
        {
            var panel = new StackPanel();
            foreach (var element in elements) { HomeSections.Children.Remove(element); panel.Children.Add(element); }
            return panel;
        }
        _homeBlocks["history"] = Group(HistoryHeader, HistoryList, HistoryEmpty);
        _homeBlocks["shelf"] = Group(ShelfHeader, ShelfList);
        HomeSections.Children.Remove(ActionsGrid); _homeBlocks["actions"] = ActionsGrid;
        ApplyHomeOrder();
        SizeChanged += (_, e) => ArrangeHome(e.NewSize);
        HistoryService.Items.CollectionChanged += (_, _) => UpdateContinueCard();
        UpdateContinueCard();
    }

    /// <summary>The stage takes a cinema's share of a large window; in a small one it leaves room for the link bar and "Open file".</summary>
    private void ArrangeHome(Size size)
    {
        bool narrow = size.Width < 820, tight = narrow || size.Height < 600;
        double side = narrow ? 20 : 40;
        HomeSections.Margin = new Thickness(side, 0, side, 36);
        double row = Math.Min(size.Width - 2 * side, 1240);
        ActionsGrid.Columns = row / 4 >= 176 ? 4 : 2;
        // below the stage: the link bar, then the rows of quick actions
        double below = 20 + 70 + (ActionsGrid.Visibility == Visibility.Visible ? 10 + 72 * 4 / ActionsGrid.Columns : 0) + 12;
        double hero = tight ? Math.Clamp(size.Height - below, _continueEntry != null ? 250 : 204, 300) : Math.Clamp(size.Height * 0.60, 360, 620);
        HeroCard.Height = hero;
        Stage.Height = hero + (tight ? 90 : 150);
        Stage.Wide = !narrow;
        HeroContent.Width = Math.Max(240, narrow ? row : Math.Min(row * 0.52, 660));
        SizeHeroTitle(tight);
        LinkBar.Margin = new Thickness(0, tight ? 20 : 30, 0, 0);
    }

    private void FitHero()
    {
        if (ActualWidth > 0) ArrangeHome(new Size(ActualWidth, ActualHeight)); // a film to go on with needs more height than the invitation
        else SizeHeroTitle();
    }

    private bool _tightHero;
    private void SizeHeroTitle(bool? tight = null)
    {
        _tightHero = tight ?? _tightHero;
        // a long title steps down once instead of being cut off
        int length = HeroTitle.Text.Length;
        double size = _tightHero ? length > 28 ? 24 : 30 : length > 44 ? 32 : length > 24 ? 38 : 46;
        HeroTitle.FontSize = size;
        HeroTitle.LineHeight = Math.Round(size * 1.32);
        HeroTitle.MaxHeight = HeroTitle.LineHeight * 2 + 1;
    }

    private void ApplyHomeOrder()
    {
        foreach (var block in _homeBlocks.Values) HomeSections.Children.Remove(block);
        HomeSections.Children.Remove(WhatsNew);
        var order = SettingsService.Current.HomeSectionOrder.Concat(_homeBlocks.Keys).Distinct().Where(_homeBlocks.ContainsKey).ToList();
        int index = HomeSections.Children.IndexOf(LinkBar) + 1;
        // opening a file comes before the news of a version; lists the viewer put first come after it
        bool actionsFirst = order[0] == "actions" && !SettingsService.Current.HiddenHomeSections.Contains("actions");
        if (!actionsFirst) HomeSections.Children.Insert(index++, WhatsNew);
        foreach (var key in order)
        {
            var block = _homeBlocks[key];
            block.Visibility = SettingsService.Current.HiddenHomeSections.Contains(key) ? Visibility.Collapsed : Visibility.Visible;
            HomeSections.Children.Insert(index++, block);
            if (actionsFirst && key == "actions") HomeSections.Children.Insert(index++, WhatsNew);
        }
        UpdateContinueCard();
    }

    /// <summary>The film to go on with, on the stage; or, with none, an invitation to choose one.</summary>
    private void UpdateContinueCard()
    {
        if (_homeBlocks.Count == 0) return;
        bool hidden = SettingsService.Current.HiddenHomeSections.Contains("continue");
        var h = _continueEntry = hidden ? null : HistoryService.Items.Where(e => !e.IsFinished && e.Position > 10).OrderByDescending(e => e.LastPlayed).FirstOrDefault();
        HeroFilm.Visibility = h != null ? Visibility.Visible : Visibility.Collapsed;
        HeroHint.Visibility = h != null ? Visibility.Collapsed : Visibility.Visible;
        if (h == null)
        {
            HeroTitle.Text = L.T("چه چیزی تماشا کنیم؟", "What shall we watch?");
            HeroTitle.FlowDirection = L.Flow;
            HeroTitle.TextAlignment = TextAlignment.Left;
            FitHero();
            Stage.Show(null);
            return;
        }
        var meta = h.MetaKey == null ? null : MetadataService.Peek(h.MetaKey);
        HeroTitle.Text = h.ShownTitle;
        // the title keeps its own direction and stays on the side of the text
        HeroTitle.FlowDirection = MainWindow.StartsRtl(h.ShownTitle) ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        HeroTitle.TextAlignment = HeroTitle.FlowDirection == L.Flow ? TextAlignment.Left : TextAlignment.Right;
        FitHero();
        HeroRatingText.Text = meta?.RatingText ?? "";
        HeroRating.Visibility = HeroRatingText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        HeroFacts.Text = Fa.Join(new[] { h.EpisodeLabel, meta?.YearText, meta?.GenresFa.FirstOrDefault() });
        double done = h.Progress;
        HeroDone.Width = new GridLength(done, GridUnitType.Star);
        HeroLeft.Width = new GridLength(1 - done, GridUnitType.Star);
        HeroProgress.Visibility = h.Duration > 0 ? Visibility.Visible : Visibility.Collapsed;
        HeroTime.Text = h.Duration > 0
            ? L.T($"{Fa.Duration(h.Duration - h.Position)} مانده، {Fa.Ago(h.LastPlayed)}", $"{Fa.Duration(h.Duration - h.Position)} left, watched {Fa.Ago(h.LastPlayed)}")
            : Fa.Ago(h.LastPlayed);
        HeroDetails.Visibility = h.MetaKey != null && LibraryService.Shelf.Any(s => s.Key == h.MetaKey) ? Visibility.Visible : Visibility.Collapsed;
        Stage.Show(meta?.BackdropFile ?? h.Thumbnail ?? h.Poster);
    }

    private void OnHeroPlay(object sender, RoutedEventArgs e) { if (_continueEntry is { } h) Play(h, h.Position); }
    private void OnHeroRestart(object sender, RoutedEventArgs e) { if (_continueEntry is { } h) Play(h, 0); }
    private void OnHeroDetails(object sender, RoutedEventArgs e)
    {
        if (_continueEntry is { } h && LibraryService.Shelf.FirstOrDefault(s => s.Key == h.MetaKey) is { } item) ShowDetails(item);
    }

    private void OnCustomizeHome(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { FlowDirection = L.Flow };
        var sections = new[] { ("continue", L.T("آخرین فیلم در بالای صفحه", "Last film at the top")), ("actions", L.T("دسترسی سریع", "Quick access")), ("history", L.T("تازه تماشا کرده‌اید", "Recently watched")), ("shelf", L.T("قفسهٔ فیلم و سریال", "Movie and series shelf")) };
        foreach (var (key, title) in sections)
        {
            var visible = new MenuItem { Header = title, IsCheckable = true, IsChecked = !SettingsService.Current.HiddenHomeSections.Contains(key) };
            visible.Click += (_, _) => { SettingsService.Current.HiddenHomeSections.Remove(key); if (!visible.IsChecked) SettingsService.Current.HiddenHomeSections.Add(key); SettingsService.Save(false); ApplyHomeOrder(); };
            menu.Items.Add(visible);
        }
        menu.Items.Add(new Separator());
        foreach (var (key, title) in sections.Skip(1))
        {
            var first = new MenuItem { Header = L.T("اول: ", "First: ") + title };
            first.Click += (_, _) => { SettingsService.Current.HomeSectionOrder.Remove(key); SettingsService.Current.HomeSectionOrder.Insert(0, key); SettingsService.Save(false); ApplyHomeOrder(); };
            menu.Items.Add(first);
        }
        menu.Items.Add(new Separator());
        var reset = new MenuItem { Header = L.T("بازگرداندن چیدمان پیش‌فرض", "Restore the default layout") };
        reset.Click += (_, _) => { SettingsService.Current.HiddenHomeSections.Clear(); SettingsService.Current.HomeSectionOrder = new() { "continue", "actions", "history", "shelf" }; SettingsService.Save(false); ApplyHomeOrder(); };
        menu.Items.Add(reset); menu.PlacementTarget = sender as UIElement; menu.IsOpen = true;
    }
}
