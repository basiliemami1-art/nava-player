using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NavaPlayer.Views;

public partial class PlayerPage
{
    private void ApplyControlPreferences()
    {
        var s = SettingsService.Current;
        ControlBar.Opacity = Math.Clamp(s.ControlsOpacity, .72, 1);
        double scale = Math.Clamp(s.ControlsScale, .85, 1.2);
        ControlBar.LayoutTransform = new ScaleTransform(scale, scale);
        RightControls.FlowDirection = s.MirrorControls ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        if (ControlRow.ActualWidth > 0) FitControls(ControlRow.ActualWidth);
    }

    private void FitControls(double width)
    {
        var s = SettingsService.Current;
        bool simple = width < 830 || s.MinimalControls || s.FocusPlayer;
        static Visibility Visible(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;
        TechnicalLine.Visibility = Visible(!simple && width >= 1040);
        TechnicalLine.MaxWidth = Math.Max(160, width - 680);
        StopButton.Visibility = Visible(!simple);
        PipButton.Visibility = Visible(width >= 560 && !s.FocusPlayer);
        SleepButton.Visibility = PersianToggle.Visibility = AiDubToggle.Visibility = AssistantButton.Visibility = Visible(!simple);
        QueueAction.Visibility = AudioAction.Visibility = Visible(!simple);
        ShuffleButton.Visibility = RepeatButton.Visibility = Visible(!simple && !_vm.IsChannelMode);
        SpeedButton.Visibility = Visible(width >= 690 && !s.FocusPlayer);
        double maxHeight = s.FocusPlayer ? 0 : double.PositiveInfinity;
        if (TopBar.MaxHeight != maxHeight) TopBar.MaxHeight = maxHeight;
    }

    private void OnMoreControls(object sender, RoutedEventArgs e)
    {
        var s = SettingsService.Current;
        var menu = new ContextMenu { PlacementTarget = MoreControls, Placement = PlacementMode.Top, FlowDirection = L.Flow };
        void Option(ItemsControl group, string label, Action click, bool? selected = null)
        {
            var option = new MenuItem { Header = label, IsCheckable = selected.HasValue, IsChecked = selected == true };
            option.Click += (_, _) => click();
            group.Items.Add(option);
        }
        void Set(Action change)
        {
            change();
            SettingsService.Save(false);
            ApplyControlPreferences();
            ShowControls();
        }
        if (!StopButton.IsVisible)
        {
            Option(menu, L.T("توقف", "Stop"), () => _vm.Stop());
            if (!_vm.IsChannelMode)
            {
                Option(menu, L.T("تصادفی", "Shuffle"), () => _vm.ToggleShuffle(), _vm.Shuffle);
                Option(menu, L.T("تکرار", "Repeat"), () => _vm.CycleRepeat(), _vm.RepeatOne || _vm.LoopPlaylist);
            }
            Option(menu, L.T("صدا", "Audio"), () => OpenDrawer("audio"));
            Option(menu, L.T("صف پخش", "Queue"), () => OpenDrawer("playlist"));
            Option(menu, L.T("تایمر خواب", "Sleep timer"), () => Dispatcher.BeginInvoke(() => OnSleepButton(sender,e)));
            Option(menu, L.T("زیرنویس هوشمند", "Smart subtitles"), () => _vm.TogglePersian());
            Option(menu, L.T("دوبله", "Voice-over"), () => _vm.ToggleAiDub());
            Option(menu, L.T("دستیار", "Assistant"), () => _window.OpenAssistant());
            menu.Items.Add(new Separator());
        }
        if (!SpeedButton.IsVisible)
            Option(menu, L.T("سرعت پخش", "Speed"), () => Dispatcher.BeginInvoke(() => OnSpeedButton(sender,e)));
        AddMediaTools(menu);
        if (_vm.HasMedia) menu.Items.Add(new Separator());
        Option(menu, L.T("اطلاعات و عملکرد", "Info and performance"), () => OpenDrawer("info"));
        Option(menu, L.T("کنترل‌های ساده", "Minimal controls"), () => Set(() => s.MinimalControls = !s.MinimalControls), s.MinimalControls);
        Option(menu, L.T("تمرکز روی فیلم", "Focus mode"), () => Set(() => s.FocusPlayer = !s.FocusPlayer), s.FocusPlayer);
        var layout = new MenuItem { Header = L.T("چیدمان و اندازه", "Layout and size") };
        menu.Items.Add(layout);
        Option(layout, L.T("ترتیب معکوس ابزارها", "Reverse tool order"), () => Set(() => s.MirrorControls = !s.MirrorControls), s.MirrorControls);
        foreach (var scale in new[] { .85, 1, 1.15 })
            Option(layout, L.T("اندازه ", "Size ") + Fa.Num(Math.Round(scale * 100)) + "%", () => Set(() => s.ControlsScale = scale), s.ControlsScale == scale);
        foreach (var opacity in new[] { .75, .9, 1 })
            Option(layout, L.T("کدری ", "Opacity ") + Fa.Num(Math.Round(opacity * 100)) + "%", () => Set(() => s.ControlsOpacity = opacity), s.ControlsOpacity == opacity);
        OpenMenu(menu);
    }
}
