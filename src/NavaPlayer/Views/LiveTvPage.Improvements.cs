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
        bool collapse = (compact || SettingsService.Current.IptvFoldGroups) && _tab is "live" or "guide";
        FoldGroups.Visibility = !compact && (_tab is "live" or "guide") ? Visibility.Visible : Visibility.Collapsed;
        QuickGroups.Visibility = width >= (_list?.Source.IsXtream == true ? 1250 : 1010) && collapse ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRow(CompactGroup, compact ? 1 : 0);
        Grid.SetColumn(CompactGroup, compact ? 0 : 1);
        CompactGroup.Margin = new Thickness(0, compact ? 8 : 0, 0, 0);
        CompactGroup.Width = compact ? 148 : 165;
        TvSearchColumn.Width = new GridLength(compact ? 0 : collapse ? 420 : 300);
        LivePane.Margin = new Thickness(collapse ? 0 : 12,0,0,0);
        CompactGroup.Visibility = collapse && GroupList.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RailSplitter.Visibility = collapse ? Visibility.Collapsed : Visibility.Visible;
        RailColumn.MinWidth = collapse ? 0 : width < 1100 ? 120 : 190;
        if (collapse) RailColumn.Width = new GridLength(0);
        else if (width < 1100) RailColumn.Width = new GridLength(150);
        else if (RailColumn.Width.Value < 190)
            RailColumn.Width = new GridLength(SettingsService.Current.IptvRailWidth is >= RailMin and <= RailMax and var rail ? rail : RailDefault);
        SearchBox.Margin = new Thickness(collapse ? compact ? 156 : 173 : 0,compact ? 8 : 0,0,0);
    }
    private DispatcherTimer? _tuneDebounce;
    private (IReadOnlyList<ChannelRow> Rows, ChannelRow Chosen)? _queuedChannel;
    private static IEnumerable<IptvChannel> ChannelsWithoutDuplicates(IEnumerable<IptvChannel> channels) => SettingsService.Current.HideDuplicateChannels
        ? channels.GroupBy(c => c.Url + "\n" + c.UserAgent + "\n" + c.Referer, StringComparer.Ordinal).Select(g => g.First()) : channels;
    private void InitializeChannelImprovements()
    {
        _tuneDebounce = new DispatcherTimer(TimeSpan.FromMilliseconds(85), DispatcherPriority.Input, (_, _) =>
        {
            _tuneDebounce!.Stop(); var tune = _queuedChannel; _queuedChannel = null;
            if (tune != null) _window.Vm.PlayChannels(tune.Value.Rows.Select(r => r.Channel).ToList(), tune.Value.Chosen.Channel);
        }, Dispatcher);
        _tuneDebounce.Stop();
        ((System.Collections.Specialized.INotifyCollectionChanged)GroupList.Items).CollectionChanged += (_, _) => FitGroups(ActualWidth);
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 980;
            bool compactStage = e.NewSize.Width < 800 || e.NewSize.Height < 505;
            TvHeading.Visibility = compact && compactStage ? Visibility.Collapsed : Visibility.Visible;
            CompactQuality.Visibility = compactStage ? Visibility.Visible : Visibility.Collapsed;
            TvSourceRow.Height = compact ? GridLength.Auto : new GridLength(0);
            Grid.SetRow(TvSourceTools, compact ? 1 : 0); Grid.SetColumn(TvSourceTools, compact ? 0 : 1);
            Grid.SetColumnSpan(TvSourceTools, compact ? 2 : 1);
            TvSourceTools.Margin = compact ? new Thickness(0, 8, 0, 0) : new Thickness(0);
            SourceCombo.Width = compact ? 180 : 230;

            TvChannelsColumn.MinWidth = compactStage ? 0 : 300;
            TvStageColumn.Width = compactStage ? new GridLength(0) : new GridLength(1.7, GridUnitType.Star);
            Stage.Visibility = compactStage ? Visibility.Collapsed : Visibility.Visible;
            CompactTvPlay.Visibility = compactStage ? Visibility.Visible : Visibility.Collapsed;
            TvSearchColumn.Width = compact ? new GridLength(0) : new GridLength(320);
            TvSearchRow.Height = compact ? GridLength.Auto : new GridLength(0);
            Grid.SetRow(SearchBox, compact ? 1 : 0); Grid.SetColumn(SearchBox, compact ? 0 : 1);
            FitGroups(e.NewSize.Width);
        };
        _window.Vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PlayerViewModel.Current) && _window.Vm.Current?.Channel is { } playing &&
                _byKey.TryGetValue(playing.Key, out var selected) && _selected != selected)
                SelectRow(selected, false);
            if (e.PropertyName is not (nameof(PlayerViewModel.TvSignal) or nameof(PlayerViewModel.TvVariants) or nameof(PlayerViewModel.PlaybackHealth) or nameof(PlayerViewModel.IsBuffering) or nameof(PlayerViewModel.ErrorText) or nameof(PlayerViewModel.IsResolving))) return;
            var vm = _window.Vm;
            if (vm.Current?.Channel == null) { ChannelHealthText.Text = ""; return; }
            string text = vm.ErrorText.Length > 0 ? L.T("پخش ناموفق؛ اتصال یا منبع را بررسی کنید", "Playback failed; check the connection or the source")
                : vm.IsResolving ? L.T("در حال اتصال به شبکه…", "Connecting to the channel…") : vm.IsBuffering ? L.T("سرعت دریافت برای پخش کافی نیست؛ در حال بافر…", "The download speed isn't enough for playback; buffering…") : vm.HasMedia ? (vm.TvSignal.Length > 0 ? vm.TvSignal + L.Sep : "") + L.T("در حال پخش", "Playing") : "";
            ChannelHealthText.Text = _selected?.Channel.Key == vm.Current.Channel.Key ? text : "";
            TvQuality.Content = vm.PreferHighestTv ? L.T("بالاترین ▾", "Highest ▾") : vm.LockedTvTrack != 0 ? L.T("ثابت ▾", "Fixed ▾") : vm.HasTvVariants ? L.T("خودکار ▾", "Auto ▾") : L.T("کیفیت ▾", "Quality ▾");
            if (_byKey.TryGetValue(vm.Current.Channel.Key, out var row) && vm.HasMedia && !vm.IsResolving && vm.VideoHeight > 0)
                row.DisplayQuality = Fa.Num(vm.VideoHeight) + "p";
            if (row != null) row.HealthText = vm.ErrorText.Length > 0 ? L.T("آخرین پخش ناموفق", "Last playback failed") : vm.IsBuffering ? L.T("در حال بافر", "Buffering") : vm.IsResolving ? L.T("در حال اتصال", "Connecting") : L.T("در حال پخش", "Playing");
        };
        var context = new ContextMenu { FlowDirection = L.Flow };
        var deduplicate = new MenuItem { Header = L.T("پنهان‌کردن آدرس‌های تکراری", "Hide duplicate addresses"), IsCheckable = true, IsChecked = SettingsService.Current.HideDuplicateChannels };
        deduplicate.Click += (_, _) =>
        {
            SettingsService.Current.HideDuplicateChannels = deduplicate.IsChecked; SettingsService.Save(false);
            if (_list == null) return;
            _rows = ChannelsWithoutDuplicates(_list.Channels).Select(c => new ChannelRow(c)).ToList();
            _byKey.Clear(); foreach (var row in _rows) { _byKey.TryAdd(row.Channel.Key, row); UpdateStar(row); row.TileBrush = row.DefaultTile; }
            BuildGroups(); UpdateInfo();
        };
        context.Items.Add(deduplicate); SourceInfo.ContextMenu = context; SourceInfo.ToolTip = L.T("برای مدیریت نمایش تکراری‌ها، راست‌کلیک کنید", "Right-click to manage duplicates");
    }
    private void QueueChannelTune(IReadOnlyList<ChannelRow> rows, ChannelRow chosen)
    {
        if (PreviewVisible && _window.Vm.IsChannelMode && _window.Vm.HasMedia && !_window.Vm.IsResolving)
            _ = HoldPreviewAsync(chosen);
        _queuedChannel = (rows, chosen); _tuneDebounce?.Stop(); _tuneDebounce?.Start();
    }
    private bool _samplingPreview;
    private async Task HoldPreviewAsync(ChannelRow chosen)
    {
        if (_samplingPreview) return;
        _samplingPreview = true;
        try
        {
            var vm = _window.Vm;
            var previous = vm.Current;
            System.Windows.Media.Imaging.BitmapSource? still = null;
            await Task.Run(() => vm.Mpv.ReadFrame((w, h, stride, data) =>
            {
                if (w is < 1 or > 4096 || h is < 1 or > 2160 || stride < w * 4 || stride > 32768) return false;
                still = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgr32,
                    null, data, h * stride, stride);
                still.Freeze();
                return true;
            }, window: true));
            if (_selected == chosen && (vm.Current == previous || vm.IsResolving)) TuningFrame.Source = still;
        }
        catch (Exception ex) { Log.Info("tv preview unavailable: " + ex.GetType().Name); }
        finally { _samplingPreview = false; }
    }

    public bool HoldingPreview => TuningFrame.Source != null && _window.Vm.IsResolving;

    private void OnCompactTvPlay(object sender, RoutedEventArgs e)
    {
        if (_selected != null && !IsPlaying(_selected)) SelectRow(_selected, true);
        _window.ShowPage("player");
    }
}
