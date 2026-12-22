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

/// <summary>The guide grid: every channel's programmes on a time line.</summary>
public partial class LiveTvPage
{
    // ------------------------------------------------------------ the guide grid (IGuideContext)

    public DateTime WindowStart => _gStart;
    public double WindowMinutes => GuideMinutes;
    public List<EpgProgramme> Programmes(IptvChannel c, DateTime from, DateTime to) => EpgService.Range(c, from, to);
    public bool IsReminded(IptvChannel c, EpgProgramme p) => ReminderService.IsSet(c.Key, p.Start);

    public bool CanReplay(IptvChannel c, EpgProgramme p) =>
        p.Stop <= DateTime.Now && c.ArchiveDays > 0 && _list?.Client != null && c.StreamId != null && DateTime.Now - p.Start < TimeSpan.FromDays(c.ArchiveDays);

    public void Activate(IptvChannel c, EpgProgramme? p) => Activate(c, p, fullScreenLive: true);

    private void Activate(IptvChannel c, EpgProgramme? p, bool fullScreenLive)
    {
        var now = DateTime.Now;
        var row = _byKey.GetValueOrDefault(c.Key);
        if (row == null) return;
        if (p == null || (p.Start <= now && p.Stop > now))
        {
            SelectRow(row, tune: true);
            if (fullScreenLive) FullScreen();
        }
        else if (p.Stop <= now)
        {
            if (CanReplay(c, p)) PlayArchive(c, p);
            else _window.ShowToast("\uE946", L.T("این برنامه پخش شده و این شبکه آرشیو ندارد", "This program has aired and this channel has no catch-up"));
        }
        else ToggleReminder(c, p);
    }

    private void OnGuideChannelClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is ChannelRow r) { SelectRow(r, tune: true); FullScreen(); }
        e.Handled = true;
    }

    /// <summary>The window starts half an hour before the current half hour.</summary>
    private static DateTime GuideNowStart()
    {
        var n = DateTime.Now;
        return new DateTime(n.Year, n.Month, n.Day, n.Hour, n.Minute >= 30 ? 30 : 0, 0).AddMinutes(-30);
    }

    private void OnGuideEarlier(object sender, RoutedEventArgs e) => MoveGuide(-GuideMinutes / 2);
    private void OnGuideLater(object sender, RoutedEventArgs e) => MoveGuide(GuideMinutes / 2);
    private void OnGuideNow(object sender, RoutedEventArgs e) { _gStart = GuideNowStart(); RefreshGuideGrid(); }

    private void MoveGuide(double minutes)
    {
        var s = _gStart.AddMinutes(minutes);
        // the guide holds about a day before and after now
        if (s < DateTime.Now.AddHours(-24) || s > DateTime.Now.AddHours(30)) return;
        _gStart = s;
        RefreshGuideGrid();
    }

    private void ShowGuideGrid()
    {
        var rows = ChannelList.ItemsSource as List<ChannelRow> ?? Visible();
        GuideGrid.ItemsSource = rows;
        GuideStatus.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        GuideStatusText.Text = _rows.Count == 0 ? L.T("فهرست شبکه‌ها هنوز آماده نیست.", "The channel list isn't ready yet.") : L.T("شبکه‌ای در این گروه نیست.", "No channels in this group.");
        foreach (var r in rows.Take(30)) _ = LoadLogoAsync(r);
        RefreshGuideGrid();
    }

    /// <summary>Redraws the rows on screen and the time line (the window moved, a minute passed, a reminder changed).</summary>
    private void RefreshGuideGrid()
    {
        if (_tab != "guide") return;
        var end = _gStart.AddMinutes(GuideMinutes);
        string day = _gStart.Date == DateTime.Today ? L.T("امروز", "Today") : _gStart.Date == DateTime.Today.AddDays(1) ? L.T("فردا", "Tomorrow") : _gStart.Date == DateTime.Today.AddDays(-1) ? L.T("دیروز", "Yesterday") : Fa.Digits(_gStart.ToString("MM/dd"));
        GuideRange.Text = day + L.Sep + Fa.Digits(_gStart.ToString("HH:mm")) + L.T(" تا ", " to ") + Fa.Digits(end.ToString("HH:mm"));
        Ruler.InvalidateVisual();
        foreach (var v in FindVisuals<GuideRowView>(GuideGrid)) v.InvalidateVisual();
        AlignRuler();
    }

    /// <summary>The time line lines up with the rows' programme area (the list's scroll bar takes some width).</summary>
    private void AlignRuler()
    {
        var view = FindVisuals<GuideRowView>(GuideGrid).FirstOrDefault(v => v.ActualWidth > 0);
        if (view == null) { Dispatcher.BeginInvoke(AlignRuler, DispatcherPriority.Loaded); return; }
        if (double.IsNaN(Ruler.Width) || Math.Abs(Ruler.Width - view.ActualWidth) > 0.5) Ruler.Width = view.ActualWidth; // NaN: still "auto"
        Ruler.HorizontalAlignment = HorizontalAlignment.Left;
        // RTL: the ruler's column starts at the right; both begin right after the 218-wide channel column
        Ruler.InvalidateVisual();
    }

    private static IEnumerable<T> FindVisuals<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) yield return t;
            foreach (var d in FindVisuals<T>(c)) yield return d;
        }
    }
}
