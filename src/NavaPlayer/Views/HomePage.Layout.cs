using System.Windows;
using System.Windows.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class HomePage
{
    private readonly Dictionary<string, FrameworkElement> _homeBlocks = new();
    private readonly TextBlock _continueTitle = new() { FontSize = 18, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _continueTime = new() { FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis };
    // watched share of the item to continue: a thin bar under its title
    private readonly ColumnDefinition _continueDone = new() { Width = new GridLength(0, GridUnitType.Star) }, _continueLeft = new() { Width = new GridLength(1, GridUnitType.Star) };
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
        // "Continue watching": what and how far on one side, the button on the other
        var next = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var kicker = new TextBlock { Text = L.T("از همان‌جا ادامه بده", "Pick up where you left off"), FontSize = 12, Margin = new Thickness(0, 0, 0, 4) };
        kicker.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        _continueTime.SetResourceReference(TextBlock.ForegroundProperty, "TextDim");
        var bar = new Grid { Height = 4, Margin = new Thickness(0, 12, 0, 2) };
        bar.ColumnDefinitions.Add(_continueDone); bar.ColumnDefinitions.Add(_continueLeft);
        var track = new Border { CornerRadius = new CornerRadius(2) }; Grid.SetColumnSpan(track, 2);
        track.SetResourceReference(Border.BackgroundProperty, "Stroke");
        var fill = new Border { CornerRadius = new CornerRadius(2) };
        fill.SetResourceReference(Border.BackgroundProperty, "AccentGradient");
        bar.Children.Add(track); bar.Children.Add(fill);
        next.Children.Add(kicker); next.Children.Add(_continueTitle); next.Children.Add(_continueTime); next.Children.Add(bar);
        var play = new Button { Content = L.T("ادامهٔ تماشا", "Continue watching"), VerticalAlignment = VerticalAlignment.Center, MinHeight = 42, Padding = new Thickness(22, 0, 22, 0), Margin = new Thickness(20, 0, 0, 0) };
        play.SetResourceReference(StyleProperty, "PrimaryButton");
        play.Click += (_, _) => { if (_continueEntry != null) Play(_continueEntry, _continueEntry.Position); };
        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(play, 1);
        row.Children.Add(next); row.Children.Add(play);
        var card = new Border { Child = row, Padding = new Thickness(22, 18, 22, 18), Margin = new Thickness(0, 16, 0, 4), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.CornerRadiusProperty, "RadiusLarge");
        card.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        card.SetResourceReference(Border.BackgroundProperty, "Bg2"); _homeBlocks["continue"] = card;
        var customize = new Button { Content = L.T("چیدمان صفحهٔ اصلی", "Home page layout"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 10) };
        customize.SetResourceReference(StyleProperty, "GhostButton"); customize.Click += OnCustomizeHome; HomeSections.Children.Insert(0, customize);
        ApplyHomeOrder();
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 880;
            HomeSections.Margin = compact ? new Thickness(16) : new Thickness(34, 28, 34, 34);
            HeroLogo.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            bool tight = compact || e.NewSize.Height < 620;
            HeroHint.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
            Greeting.FontSize = tight ? 21 : 27;
            Greeting.Margin = tight ? new Thickness(0,0,0,8) : new Thickness(0);
            HeroContent.Margin = tight ? new Thickness(16,12,16,12) : new Thickness(28,18,28,18);
            // four tiles in a row only while each one keeps its title whole; otherwise two rows of two
            double rowWidth = Math.Min(e.NewSize.Width - HomeSections.Margin.Left - HomeSections.Margin.Right, 1240);
            int columns = rowWidth / 4 >= 215 ? 4 : 2;
            ActionsGrid.Columns = columns;
            ActionsGrid.Margin = new Thickness(-5, tight ? 6 : 12, -5, 0);
            // icon beside the text: the one-line description is left out only when the tile is too narrow for it
            bool roomy = rowWidth / columns >= 250;
            foreach (Button tile in ActionsGrid.Children)
            {
                tile.Padding = tight ? new Thickness(12, 10, 12, 10) : new Thickness(16, 14, 16, 14);
                tile.Margin = new Thickness(5);
                if (tile.Content is Grid g && g.Children.Count >= 2 && g.Children[0] is Border icon && g.Children[1] is StackPanel text && text.Children.Count >= 2)
                {
                    icon.Width = icon.Height = tight ? 40 : 46;
                    icon.CornerRadius = new CornerRadius(tight ? 12 : 14);
                    text.Margin = new Thickness(tight ? 10 : 14, 0, 0, 0);
                    if (text.Children[0] is TextBlock label) label.FontSize = tight ? 14.5 : 15.5;
                    text.Children[1].Visibility = roomy ? Visibility.Visible : Visibility.Collapsed;
                }
            }
            card.Padding = tight ? new Thickness(16, 12, 16, 12) : new Thickness(22, 18, 22, 18);
            kicker.Visibility = tight ? Visibility.Collapsed : Visibility.Visible;
            _continueTitle.FontSize = tight ? 16 : 18;
            play.MinHeight = tight ? 36 : 42;
            customize.Margin = new Thickness(0,0,0,tight ? 4 : 10);
        };
        HistoryService.Items.CollectionChanged += (_, _) => UpdateContinueCard();
        UpdateContinueCard();
    }
    private void ApplyHomeOrder()
    {
        foreach (var block in _homeBlocks.Values) HomeSections.Children.Remove(block);
        var order = SettingsService.Current.HomeSectionOrder.Concat(_homeBlocks.Keys).Distinct().Where(_homeBlocks.ContainsKey).ToList();
        int index = 2;
        foreach (var key in order)
        {
            var block = _homeBlocks[key];
            block.Visibility = SettingsService.Current.HiddenHomeSections.Contains(key) ? Visibility.Collapsed : Visibility.Visible;
            HomeSections.Children.Insert(Math.Min(index++, HomeSections.Children.Count), block);
        }
        if (_continueEntry == null) _homeBlocks["continue"].Visibility = Visibility.Collapsed;
    }
    private void UpdateContinueCard()
    {
        if (_homeBlocks.Count == 0) return;
        _continueEntry = HistoryService.Items.Where(h => !h.IsFinished && h.Position > 10).OrderByDescending(h => h.LastPlayed).FirstOrDefault();
        _continueTitle.Text = _continueEntry?.ShownTitle ?? "";
        _continueTime.Text = _continueEntry?.Subtitle ?? "";
        double done = _continueEntry is { Duration: > 0 } h ? Math.Clamp(h.Position / h.Duration, 0, 1) : 0;
        _continueDone.Width = new GridLength(done, GridUnitType.Star);
        _continueLeft.Width = new GridLength(1 - done, GridUnitType.Star);
        _homeBlocks["continue"].Visibility = _continueEntry == null || SettingsService.Current.HiddenHomeSections.Contains("continue") ? Visibility.Collapsed : Visibility.Visible;
    }
    private void OnCustomizeHome(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { FlowDirection = L.Flow };
        foreach (var (key, title) in new[] { ("continue", L.T("ادامهٔ تماشا", "Continue watching")), ("actions", L.T("دسترسی سریع", "Quick access")), ("history", L.T("تاریخچه", "History")), ("shelf", L.T("قفسهٔ فیلم و سریال", "Movie and series shelf")) })
        {
            var visible = new MenuItem { Header = L.T("نمایش ", "Show ") + title, IsCheckable = true, IsChecked = !SettingsService.Current.HiddenHomeSections.Contains(key) };
            visible.Click += (_, _) => { SettingsService.Current.HiddenHomeSections.Remove(key); if (!visible.IsChecked) SettingsService.Current.HiddenHomeSections.Add(key); SettingsService.Save(false); ApplyHomeOrder(); };
            menu.Items.Add(visible);
            var first = new MenuItem { Header = title + L.T(" در ابتدای صفحه", " at the top") };
            first.Click += (_, _) => { SettingsService.Current.HomeSectionOrder.Remove(key); SettingsService.Current.HomeSectionOrder.Insert(0, key); SettingsService.Save(false); ApplyHomeOrder(); };
            menu.Items.Add(first);
        }
        var reset = new MenuItem { Header = L.T("بازگرداندن چیدمان پیش‌فرض", "Restore the default layout") };
        reset.Click += (_, _) => { SettingsService.Current.HiddenHomeSections.Clear(); SettingsService.Current.HomeSectionOrder = new() { "continue", "actions", "history", "shelf" }; SettingsService.Save(false); ApplyHomeOrder(); };
        menu.Items.Add(reset); menu.PlacementTarget = sender as UIElement; menu.IsOpen = true;
    }
}
