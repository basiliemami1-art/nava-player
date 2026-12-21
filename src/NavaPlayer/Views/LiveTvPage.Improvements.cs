using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

public partial class LiveTvPage
{
    private void FitGroups(double width)
    {
        bool compact = width < 980;
        bool collapse = compact && _tab is "live" or "guide";
        CompactGroup.Visibility = collapse ? Visibility.Visible : Visibility.Collapsed;
        RailSplitter.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
        RailColumn.MinWidth = collapse ? 0 : width < 1100 ? 120 : 190;
        if (collapse) RailColumn.Width = new GridLength(0);
        else if (width < 1100) RailColumn.Width = new GridLength(150);
        else if (RailColumn.Width.Value < 190)
            RailColumn.Width = new GridLength(SettingsService.Current.IptvRailWidth is >= RailMin and <= RailMax and var rail ? rail : RailDefault);
        SearchBox.Margin = compact ? new Thickness(collapse ? 176 : 0,8,0,0) : new Thickness(0);
    }
    private DispatcherTimer? _tuneDebounce;
    private (IReadOnlyList<ChannelRow> Rows, ChannelRow Chosen)? _queuedChannel;
    private static IEnumerable<IptvChannel> ChannelsWithoutDuplicates(IEnumerable<IptvChannel> channels) => SettingsService.Current.HideDuplicateChannels
        ? channels.GroupBy(c => c.Url + "\n" + c.UserAgent + "\n" + c.Referer, StringComparer.Ordinal).Select(g => g.First()) : channels;
    private void InitializeChannelImprovements()
    {
        _tuneDebounce = new DispatcherTimer(TimeSpan.FromMilliseconds(140), DispatcherPriority.Input, (_, _) =>
        {
            _tuneDebounce!.Stop(); var tune = _queuedChannel; _queuedChannel = null;
            if (tune != null) _window.Vm.PlayChannels(tune.Value.Rows.Select(r => r.Channel).ToList(), tune.Value.Chosen.Channel);
        }, Dispatcher);
        _tuneDebounce.Stop();
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 980;
            bool compactStage = e.NewSize.Width < 1100;
            TvSourceRow.Height = compact ? GridLength.Auto : new GridLength(0);
            Grid.SetRow(TvSourceTools, compact ? 1 : 0); Grid.SetColumn(TvSourceTools, compact ? 0 : 1);
            Grid.SetColumnSpan(TvSourceTools, compact ? 2 : 1);
            TvSourceTools.Margin = compact ? new Thickness(0, 8, 0, 0) : new Thickness(0);
            SourceCombo.Width = compact ? 180 : 230;

            TvChannelsColumn.MinWidth = compactStage ? 0 : 300;
            TvStageColumn.Width = new GridLength(compactStage ? 0 : 470);
            Stage.Visibility = compactStage ? Visibility.Collapsed : Visibility.Visible;
            CompactTvPlay.Visibility = compactStage ? Visibility.Visible : Visibility.Collapsed;
            TvSearchColumn.Width = compact ? new GridLength(0) : new GridLength(320);
            TvSearchRow.Height = compact ? GridLength.Auto : new GridLength(0);
            Grid.SetRow(SearchBox, compact ? 1 : 0); Grid.SetColumn(SearchBox, compact ? 0 : 1);
            FitGroups(e.NewSize.Width);
        };
        _window.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(PlayerViewModel.PlaybackHealth) or nameof(PlayerViewModel.IsBuffering) or nameof(PlayerViewModel.ErrorText) or nameof(PlayerViewModel.IsResolving))) return;
            var vm = _window.Vm;
            if (vm.Current?.Channel == null) { ChannelHealthText.Text = ""; return; }
            string text = vm.ErrorText.Length > 0 ? L.T("پخش ناموفق؛ اتصال یا منبع را بررسی کنید", "Playback failed; check the connection or the source")
                : vm.IsResolving ? L.T("در حال اتصال به شبکه…", "Connecting to the channel…") : vm.IsBuffering ? L.T("سرعت دریافت برای پخش کافی نیست؛ در حال بافر…", "The download speed isn't enough for playback; buffering…") : vm.PlaybackHealth;
            ChannelHealthText.Text = text;
            if (_byKey.TryGetValue(vm.Current.Channel.Key, out var row)) row.HealthText = vm.ErrorText.Length > 0 ? L.T("آخرین پخش ناموفق", "Last playback failed") : vm.IsBuffering ? L.T("در حال بافر", "Buffering") : vm.IsResolving ? L.T("در حال اتصال", "Connecting") : L.T("در حال پخش", "Playing");
        };
        var context = new ContextMenu { FlowDirection = L.Flow };
        var deduplicate = new MenuItem { Header = L.T("پنهان‌کردن آدرس‌های تکراری", "Hide duplicate addresses"), IsCheckable = true, IsChecked = SettingsService.Current.HideDuplicateChannels };
        deduplicate.Click += (_, _) =>
        {
            SettingsService.Current.HideDuplicateChannels = deduplicate.IsChecked; SettingsService.Save(false);
            if (_list == null) return;
            _rows = ChannelsWithoutDuplicates(_list.Channels).Select(c => new ChannelRow(c)).ToList();
            _byKey.Clear(); foreach (var row in _rows) { _byKey.TryAdd(row.Channel.Key, row); UpdateStar(row); row.TileBrush = (System.Windows.Media.Brush)FindResource("Bg3"); }
            BuildGroups(); UpdateInfo();
        };
        context.Items.Add(deduplicate); SourceInfo.ContextMenu = context; SourceInfo.ToolTip = L.T("برای مدیریت نمایش تکراری‌ها، راست‌کلیک کنید", "Right-click to manage duplicates");
    }
    private void QueueChannelTune(IReadOnlyList<ChannelRow> rows, ChannelRow chosen)
    {
        _queuedChannel = (rows, chosen); _tuneDebounce?.Stop(); _tuneDebounce?.Start();
    }
    private void OnCompactTvPlay(object sender, RoutedEventArgs e)
    {
        if (_selected != null && !IsPlaying(_selected)) SelectRow(_selected, true);
        _window.ShowPage("player");
    }
}
