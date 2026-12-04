using System.Windows;
using System.Windows.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class HomePage
{
    private readonly Dictionary<string, FrameworkElement> _homeBlocks = new();
    private readonly TextBlock _continueTitle = new() { FontSize = 18, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _continueTime = new() { Margin = new Thickness(0, 6, 0, 10), TextWrapping = TextWrapping.Wrap };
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
        var next = new StackPanel();
        next.Children.Add(new TextBlock { Text = L.T("از همان‌جا ادامه بده", "Pick up where you left off"), FontSize = 12, Margin = new Thickness(0, 0, 0, 8) });
        next.Children.Add(_continueTitle); next.Children.Add(_continueTime);
        var play = new Button { Content = L.T("ادامهٔ تماشا", "Continue watching"), HorizontalAlignment = HorizontalAlignment.Left };
        play.SetResourceReference(StyleProperty, "PrimaryButton");
        play.Click += (_, _) => { if (_continueEntry != null) Play(_continueEntry, _continueEntry.Position); };
        next.Children.Add(play);
        var card = new Border { Child = next, Padding = new Thickness(20), Margin = new Thickness(0, 16, 0, 4), CornerRadius = new CornerRadius(16) };
        card.SetResourceReference(Border.BackgroundProperty, "Bg2"); _homeBlocks["continue"] = card;
        var customize = new Button { Content = L.T("چیدمان صفحهٔ اصلی", "Home page layout"), HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 10) };
        customize.SetResourceReference(StyleProperty, "GhostButton"); customize.Click += OnCustomizeHome; HomeSections.Children.Insert(0, customize);
        ApplyHomeOrder();
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 880;
            HomeSections.Margin = compact ? new Thickness(16) : new Thickness(34, 28, 34, 34);
            HeroLogo.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            HeroContent.Margin = compact ? new Thickness(20) : new Thickness(34, 30, 34, 30);
            ActionsGrid.Columns = e.NewSize.Width < 900 ? 2 : 4;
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
