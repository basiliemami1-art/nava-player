using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>The lyrics beside the cover: follows the song, a click on a line plays from there, the wheel reads ahead.</summary>
public partial class LyricsView : UserControl
{
    private readonly DispatcherTimer _follow;
    private PlayerViewModel? _vm;
    private Point _pressed;

    /// <summary>Animated scroll position (a ScrollViewer's own offset can't be animated).</summary>
    private static readonly DependencyProperty OffsetProperty = DependencyProperty.Register(
        "Offset", typeof(double), typeof(LyricsView), new PropertyMetadata(0.0, (d, e) => ((LyricsView)d).Scroller.ScrollToVerticalOffset((double)e.NewValue)));

    public LyricsView()
    {
        InitializeComponent();
        // after the viewer scrolled by hand, the song leads again when they have stopped for a moment
        _follow = new DispatcherTimer(DispatcherPriority.Background, Dispatcher) { Interval = TimeSpan.FromSeconds(4) };
        _follow.Tick += (_, _) => { _follow.Stop(); Center(true); };
        DataContextChanged += (_, e) =>
        {
            if (_vm != null) _vm.ActiveLyricChanged -= OnLine;
            _vm = e.NewValue as PlayerViewModel;
            if (_vm != null) _vm.ActiveLyricChanged += OnLine;
        };
        IsVisibleChanged += (_, _) =>
        {
            _follow.Stop();
            if (IsVisible) Dispatcher.BeginInvoke(() => Center(false), DispatcherPriority.Loaded);
        };
        SizeChanged += (_, _) =>
        {
            // room above the first and below the last line, so that they too can stand in the middle
            Lines.Margin = new Thickness(0, ActualHeight * 0.42, 0, ActualHeight * 0.46);
            Dispatcher.BeginInvoke(() => Center(false), DispatcherPriority.Loaded);
        };
        PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true; // reads the lyrics here; elsewhere the wheel is the volume
            Scroll(Scroller.VerticalOffset - Math.Sign(e.Delta) * 96, true);
            _follow.Stop();
            if (_vm?.MusicLyricsSynced == true) _follow.Start();
        };
        PreviewMouseLeftButtonDown += (_, e) => _pressed = e.GetPosition(this);
        PreviewMouseLeftButtonUp += (_, e) =>
        {
            if ((e.GetPosition(this) - _pressed).Length > 6 || (e.OriginalSource as FrameworkElement)?.DataContext is not LyricLineItem { IsSynced: true } line) return;
            e.Handled = true;
            _follow.Stop();
            _vm?.SeekLyric(line);
        };
    }

    private void OnLine(int index)
    {
        if (!IsVisible || _follow.IsEnabled) return;
        if (index < 0) Dispatcher.BeginInvoke(() => Center(false), DispatcherPriority.Loaded); // another song
        else Center(true);
    }

    /// <summary>Brings the line being sung to the middle.</summary>
    private void Center(bool smooth)
    {
        if (_vm == null || !IsVisible || ActualHeight <= 0) return;
        int index = _vm.ActiveLyricIndex;
        if (index < 0) { Scroll(0, false); return; }
        if (Lines.ItemContainerGenerator.ContainerFromIndex(index) is not FrameworkElement { ActualHeight: > 0 } line) return;
        double top = line.TranslatePoint(new Point(), Scroller).Y + Scroller.VerticalOffset;
        Scroll(top + line.ActualHeight / 2 - Scroller.ViewportHeight * 0.46, smooth);
    }

    private void Scroll(double to, bool smooth)
    {
        to = Math.Clamp(to, 0, Scroller.ScrollableHeight);
        double from = Scroller.VerticalOffset;
        BeginAnimation(OffsetProperty, null);
        SetValue(OffsetProperty, from);
        if (!smooth || !SystemParameters.ClientAreaAnimation || Math.Abs(to - from) < 2) { SetValue(OffsetProperty, to); return; }
        var move = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(320)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        Timeline.SetDesiredFrameRate(move, 60);
        BeginAnimation(OffsetProperty, move);
    }
}
