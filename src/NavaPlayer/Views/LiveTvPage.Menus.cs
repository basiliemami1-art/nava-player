using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using NavaPlayer.Playback;

namespace NavaPlayer.Views;

public partial class LiveTvPage
{
    private static ContextMenu TvMenu(object owner) => new()
    {
        PlacementTarget = (UIElement)owner, Placement = PlacementMode.Bottom, FlowDirection = L.Flow
    };

    private static void Choice(ContextMenu menu, string label, bool active, Action action)
    {
        var item = new MenuItem { Header = label, IsCheckable = true, IsChecked = active };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void OnQuickGroup(object sender, RoutedEventArgs e)
    {
        var key = (string)((Button)sender).Tag;
        if (key == "recent") RefreshHistoryGroups();
        string selected = _group == key ? "*" : key;
        if (GroupList.Items.OfType<GroupRow>().FirstOrDefault(g => g.Key == selected) is { } group)
            GroupList.SelectedItem = group;
        else _window.ShowToast("\uE81C", L.T("هنوز شبکه‌ای در تاریخچه نیست", "No recent channels yet"));
    }

    private void OnFoldGroups(object sender, RoutedEventArgs e)
    {
        SettingsService.Current.IptvFoldGroups = !SettingsService.Current.IptvFoldGroups;
        SettingsService.Save(false);
        FitGroups(ActualWidth);
        _window.RequestVideoSync();
    }

    private void OnTvDetails(object sender, RoutedEventArgs e)
    {
        var vm = _window.Vm;
        var menu = TvMenu(sender);
        menu.Items.Add(new TextBlock
        {
            Text = vm.IsChannelMode && vm.HasMedia ? vm.PictureMonitor + Environment.NewLine + vm.PlaybackHealth :
                L.T("ابتدا شبکه‌ای را پخش کنید", "Play a channel first"),
            MaxWidth = 330, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), FlowDirection = L.Flow
        });
        menu.IsOpen = true;
    }

    private void OnTvQuality(object sender, RoutedEventArgs e)
    {
        var vm = _window.Vm;
        var menu = TvMenu(sender);
        var channel = vm.Current;
        void Pick(long id) { if (vm.Current == channel) vm.SetTvQuality(id); }
        Choice(menu, L.T("کیفیت خودکار", "Auto quality"), vm.LockedTvTrack == 0 && !vm.PreferHighestTv, () => Pick(0));
        Choice(menu, L.T("بالاترین کیفیت", "Highest quality") +
            (vm.HasTvVariants ? L.Sep + Fa.Num(vm.TvVariants[^1].Height!.Value) + "p" : ""),
            vm.PreferHighestTv, () => Pick(PlayerViewModel.HighestTvQuality));
        ((MenuItem)menu.Items[^1]).ToolTip = L.T("برای همهٔ شبکه‌ها ذخیره می‌شود. اینترنت کند ممکن است پخش را متوقف کند.",
            "Remember for all channels. Slow connections may cause buffering.");
        if (vm.IsChannelMode && vm.HasTvVariants)
        {
            foreach (var t in vm.TvVariants.Reverse())
                Choice(menu, (Fa.Digits(t.Height.ToString()!) + "p") +
                    (t.HlsRate > 0 ? L.Sep + Fa.Num(t.HlsRate / 1e6, "0.##") + " Mbps" : "") +
                    (t.IsSelected ? "  ●" : ""), t.Id == vm.LockedTvTrack, () => Pick(t.Id));
            menu.Items.Add(new Separator());
        }
        else menu.Items.Add(new MenuItem { Header = L.T("کیفیت در اختیار فرستنده", "Source quality"), IsEnabled = false });
        string[] labels = [L.T("کم‌تأخیر", "Low latency"), L.T("متعادل", "Balanced"), L.T("پایدار", "Stable")];
        foreach (int i in new[] { 0, 1, 2 })
        {
            int seconds = new[] { 3, 8, 20 }[i];
            Choice(menu, labels[i] + L.Sep + Fa.Num(seconds) + L.T(" ثانیه", " s"),
                SettingsService.Current.IptvBufferMode == i, () => vm.SetTvBuffer(i));
        }
        menu.Items.Add(new Separator());
        var picture = new MenuItem { Header = L.T("پروفایل تصویر", "Picture profile") + L.Sep + vm.ProfileNames[vm.VideoProfile] };
        for (int p = 0; p < vm.ProfileNames.Length; p++)
        {
            int index = p;
            var option = new MenuItem { Header = vm.ProfileNames[index], IsCheckable = true, IsChecked = vm.VideoProfile == index };
            option.Click += (_, _) => vm.VideoProfile = index;
            picture.Items.Add(option);
        }
        menu.Items.Add(picture);
        Choice(menu, L.T("اتصال خودکار به نسخهٔ جایگزین", "Automatic channel backup"), SettingsService.Current.IptvFailover, () =>
        {
            SettingsService.Current.IptvFailover = !SettingsService.Current.IptvFailover;
            SettingsService.Save(false);
        });
        if (!Stage.IsVisible)
        {
            var details = new MenuItem { Header = L.T("جزئیات پخش", "Playback details") };
            details.Click += (_, _) => OnTvDetails(sender, e);
            menu.Items.Add(details);
        }
        menu.IsOpen = true;
    }

    private void OnGuideZoom(object sender, RoutedEventArgs e)
    {
        var menu = TvMenu(sender);
        foreach (int hours in new[] { 1, 2, 3, 6 })
        {
            string label = Fa.Num(hours) + L.T(" ساعت", hours == 1 ? " hour" : " hours");
            Choice(menu, label, GuideMinutes == hours * 60, () =>
            {
                GuideMinutes = hours * 60;
                GuideZoom.Content = label;
                RefreshGuideGrid();
            });
        }
        menu.Items.Add(new Separator());
        foreach (int day in new[] { -1, 0, 1 })
        {
            var date = DateTime.Today.AddDays(day);
            Choice(menu, day switch { -1 => L.T("دیروز", "Yesterday"), 0 => L.T("امروز", "Today"), _ => L.T("فردا", "Tomorrow") },
                _gStart.Date == date, () => { _gStart = date + _gStart.TimeOfDay; RefreshGuideGrid(); });
        }
        menu.IsOpen = true;
    }
}
