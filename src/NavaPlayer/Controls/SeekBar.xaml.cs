using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Controls;

public partial class SeekBar : UserControl
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(SeekBar), new PropertyMetadata(0.0, (d, _) => ((SeekBar)d).UpdateVisuals()));
    public static readonly DependencyProperty MaximumProperty = DependencyProperty.Register(
        nameof(Maximum), typeof(double), typeof(SeekBar), new PropertyMetadata(0.0, (d, _) => ((SeekBar)d).OnLayoutInputsChanged()));
    public static readonly DependencyProperty BufferedProperty = DependencyProperty.Register(
        nameof(Buffered), typeof(double), typeof(SeekBar), new PropertyMetadata(0.0, (d, _) => ((SeekBar)d).UpdateVisuals()));
    public static readonly DependencyProperty ChaptersProperty = DependencyProperty.Register(
        nameof(Chapters), typeof(IEnumerable), typeof(SeekBar), new PropertyMetadata(null, OnChaptersChanged));
    public static readonly DependencyProperty SegmentsProperty = DependencyProperty.Register(
        nameof(Segments), typeof(IEnumerable), typeof(SeekBar), new PropertyMetadata(null, OnChaptersChanged));
    public static readonly DependencyProperty BookmarksProperty = DependencyProperty.Register(
        nameof(Bookmarks), typeof(IEnumerable), typeof(SeekBar), new PropertyMetadata(null, OnChaptersChanged));
    public static readonly DependencyProperty AbAProperty = DependencyProperty.Register(
        nameof(AbA), typeof(double?), typeof(SeekBar), new PropertyMetadata(null, (d, _) => ((SeekBar)d).UpdateVisuals()));
    public static readonly DependencyProperty AbBProperty = DependencyProperty.Register(
        nameof(AbB), typeof(double?), typeof(SeekBar), new PropertyMetadata(null, (d, _) => ((SeekBar)d).UpdateVisuals()));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double Maximum { get => (double)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public double Buffered { get => (double)GetValue(BufferedProperty); set => SetValue(BufferedProperty, value); }
    public IEnumerable? Chapters { get => (IEnumerable?)GetValue(ChaptersProperty); set => SetValue(ChaptersProperty, value); }
    /// <summary>SponsorBlock segments, drawn as green ranges.</summary>
    public IEnumerable? Segments { get => (IEnumerable?)GetValue(SegmentsProperty); set => SetValue(SegmentsProperty, value); }
    /// <summary>Scene bookmarks, drawn as golden markers with hover notes and snap-seek.</summary>
    public IEnumerable? Bookmarks { get => (IEnumerable?)GetValue(BookmarksProperty); set => SetValue(BookmarksProperty, value); }
    public double? AbA { get => (double?)GetValue(AbAProperty); set => SetValue(AbAProperty, value); }
    public double? AbB { get => (double?)GetValue(AbBProperty); set => SetValue(AbBProperty, value); }

    /// <summary>(seconds, final). Non-final events are previews while dragging.</summary>
    public event Action<double, bool>? SeekRequested;
    /// <summary>Right-click on the seek bar at a given second (or over a bookmark).</summary>
    public event Action<double, BookmarkItem?>? BookmarkContextRequested;

    /// <summary>The pointer moved over the bar (seconds) — the page answers with <see cref="SetPreview"/>.</summary>
    public event Action<double>? HoverTimeChanged;
    public event Action? HoverEnded;

    private bool _previewEnabled;
    private DateTime _lastHoverEvent;

    public bool IsHovering => _hover || IsDragging;

    /// <summary>Show a thumbnail frame of the given aspect ratio in the hover bubble.</summary>
    public void ConfigurePreview(bool enabled, double aspect)
    {
        _previewEnabled = enabled;
        double w = 208, h = 117;
        if (aspect > 0.2)
        {
            if (aspect >= 1) h = Math.Clamp(w / aspect, 70, 150);
            else { h = 150; w = Math.Max(84, h * aspect); }
        }
        PreviewFrame.Width = w;
        PreviewFrame.Height = h;
        PreviewFrame.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
        Bubble.Padding = enabled ? new Thickness(5, 5, 5, 5) : new Thickness(10, 4, 10, 5);
        if (!enabled) PreviewBrush.ImageSource = null;
    }

    public void SetPreview(ImageSource? image)
    {
        if (!_previewEnabled) return;
        PreviewBrush.ImageSource = image;
    }

    public bool IsDragging { get; private set; }
    private double _dragValue;
    private DateTime _lastPreviewSeek;
    private bool _hover;

    public SeekBar()
    {
        InitializeComponent();
        GotKeyboardFocus += (_, _) => FocusRing.Visibility = Visibility.Visible;
        LostKeyboardFocus += (_, _) => FocusRing.Visibility = Visibility.Collapsed;
        SizeChanged += (_, _) => OnLayoutInputsChanged();
        MouseEnter += (_, _) => SetHover(true);
        MouseLeave += (_, _) => { if (!IsDragging) SetHover(false); };
        MouseMove += OnMouseMove;
        MouseLeftButtonDown += OnDown;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += OnRightUp;
        LostMouseCapture += (_, _) => { if (IsDragging) EndDrag(true); };
    }

    private double Width_ => Math.Max(1, Root.ActualWidth);

    private double XToTime(double x) => Maximum <= 0 ? 0 : Math.Clamp(x / Width_, 0, 1) * Maximum;

    private double TimeToX(double t) => Maximum <= 0 ? 0 : Math.Clamp(t / Maximum, 0, 1) * Width_;

    private void OnLayoutInputsChanged()
    {
        RebuildMarks();
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        double v = IsDragging ? _dragValue : Value;
        NotifyAccessibleTime();
        double x = TimeToX(v);
        Played.Width = x;
        BufferedFill.Width = Maximum > 0 ? TimeToX(Math.Max(v, Buffered)) : 0;
        Canvas.SetLeft(Thumb, x - 7);
        Canvas.SetLeft(Glow, x - 13);
        Canvas.SetTop(Thumb, (ActualHeight - 14) / 2);
        Canvas.SetTop(Glow, (ActualHeight - 26) / 2);

        if (AbA is double a && AbB is double b && b > a)
        {
            AbRange.Visibility = Visibility.Visible;
            AbRange.Margin = new Thickness(TimeToX(a), 0, 0, 0);
            AbRange.Width = Math.Max(2, TimeToX(b) - TimeToX(a));
        }
        else if (AbA is double onlyA)
        {
            AbRange.Visibility = Visibility.Visible;
            AbRange.Margin = new Thickness(TimeToX(onlyA), 0, 0, 0);
            AbRange.Width = 2;
        }
        else AbRange.Visibility = Visibility.Collapsed;
    }

    private static void OnChaptersChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var sb = (SeekBar)d;
        if (e.OldValue is INotifyCollectionChanged o) o.CollectionChanged -= sb.OnChapterCollectionChanged;
        if (e.NewValue is INotifyCollectionChanged n) n.CollectionChanged += sb.OnChapterCollectionChanged;
        sb.RebuildMarks();
    }

    private void OnChapterCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => RebuildMarks();

    private void RebuildMarks()
    {
        Marks.Children.Clear();
        if (Maximum <= 0) return;
        if (Segments != null)
        {
            var green = new SolidColorBrush(Color.FromArgb(0xE6, 0x34, 0xD3, 0x99));
            green.Freeze();
            foreach (var s in Segments.OfType<SkipSegment>())
            {
                var r = new Rectangle { Width = Math.Max(2, TimeToX(s.End) - TimeToX(s.Start)), Height = 4, Fill = green, RadiusX = 1, RadiusY = 1 };
                Canvas.SetLeft(r, TimeToX(s.Start));
                Canvas.SetTop(r, 0);
                Marks.Children.Add(r);
            }
        }
        if (Chapters != null)
        {
            foreach (var c in Chapters.OfType<ChapterItem>())
            {
                if (c.Time <= 0.5) continue;
                var gap = new Rectangle { Width = 3, Height = 8, Fill = new SolidColorBrush(Color.FromArgb(0xCC, 0, 0, 0)) };
                Canvas.SetLeft(gap, TimeToX(c.Time) - 1.5);
                Canvas.SetTop(gap, -2);
                Marks.Children.Add(gap);
            }
        }
        if (Bookmarks != null)
        {
            var gold = new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xC8, 0x45));
            var stroke = new SolidColorBrush(Color.FromArgb(0xE6, 0x0B, 0x0D, 0x13));
            gold.Freeze();
            stroke.Freeze();
            foreach (var b in Bookmarks.OfType<BookmarkItem>())
            {
                var pin = new Polygon
                {
                    Points = new PointCollection { new(4.5, 0), new(9, 4.5), new(4.5, 9), new(0, 4.5) },
                    Fill = gold,
                    Stroke = stroke,
                    StrokeThickness = 1,
                    IsHitTestVisible = false,
                };
                Canvas.SetLeft(pin, TimeToX(b.Time) - 4.5);
                Canvas.SetTop(pin, -2.5);
                Marks.Children.Add(pin);
            }
        }
    }

    private BookmarkItem? BookmarkNearX(double x, double tolerancePx = 8)
    {
        if (Bookmarks == null || Maximum <= 0) return null;
        BookmarkItem? best = null;
        double bestDist = tolerancePx;
        foreach (var b in Bookmarks.OfType<BookmarkItem>())
        {
            double d = Math.Abs(TimeToX(b.Time) - x);
            if (d <= bestDist) { bestDist = d; best = b; }
        }
        return best;
    }

    private string? ChapterAt(double t, double? hoverX = null)
    {
        if (hoverX is double hx && BookmarkNearX(hx, 9) is { } bm)
            return "★ " + (string.IsNullOrWhiteSpace(bm.Label) ? L.T("نشانک صحنه", "Bookmark") : bm.Label);
        if (Chapters == null) return null;
        ChapterItem? found = null;
        foreach (var c in Chapters.OfType<ChapterItem>())
        {
            if (c.Time <= t) found = c; else break;
        }
        return found?.Title;
    }

    private void SetHover(bool on)
    {
        _hover = on;
        var dur = TimeSpan.FromMilliseconds(140);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        BarScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(on ? 1.6 : 1, dur) { EasingFunction = ease });
        ThumbScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(on ? 1 : 0, dur) { EasingFunction = ease });
        ThumbScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(on ? 1 : 0, dur) { EasingFunction = ease });
        if (!on)
        {
            Bubble.Visibility = Visibility.Collapsed;
            HoverFill.Visibility = Visibility.Collapsed;
            PreviewBrush.ImageSource = null;
            HoverEnded?.Invoke();
        }
    }

    /// <summary>Test automation: behave as if the pointer hovered at time <paramref name="t"/>.</summary>
    public void SimulateHover(double t)
    {
        if (!_hover) SetHover(true);
        _lastHoverEvent = DateTime.MinValue;
        UpdateHover(TimeToX(t));
    }

    private void OnMouseMove(object sender, MouseEventArgs e) => UpdateHover(e.GetPosition(Root).X);

    private void UpdateHover(double x)
    {
        double t = XToTime(x);
        if (Maximum > 0)
        {
            HoverFill.Visibility = Visibility.Visible;
            HoverFill.Width = Math.Clamp(x, 0, Width_);
            Bubble.Visibility = Visibility.Visible;
            BubbleTime.Text = Fa.Time(t, Maximum >= 3600);
            var ch = ChapterAt(t, x);
            BubbleChapter.Text = ch ?? "";
            BubbleChapter.Visibility = ch != null ? Visibility.Visible : Visibility.Collapsed;
            Bubble.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double bw = Bubble.DesiredSize.Width;
            Canvas.SetTop(Bubble, (ActualHeight - 4) / 2 - Bubble.DesiredSize.Height - 12);
            Canvas.SetLeft(Bubble, Math.Clamp(x - bw / 2, -8, Width_ - bw + 8));
            if (_previewEnabled && DateTime.UtcNow - _lastHoverEvent > TimeSpan.FromMilliseconds(45))
            {
                _lastHoverEvent = DateTime.UtcNow;
                HoverTimeChanged?.Invoke(t);
            }
        }
        if (IsDragging)
        {
            _dragValue = t;
            UpdateVisuals();
            if (DateTime.UtcNow - _lastPreviewSeek > TimeSpan.FromMilliseconds(90))
            {
                _lastPreviewSeek = DateTime.UtcNow;
                SeekRequested?.Invoke(t, false);
            }
        }
    }

    private double _downX;

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (Maximum <= 0) return;
        IsDragging = true;
        CaptureMouse();
        _downX = e.GetPosition(Root).X;
        _dragValue = BookmarkNearX(_downX, 7)?.Time ?? XToTime(_downX);
        Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, TimeSpan.FromMilliseconds(120)));
        UpdateVisuals();
        SeekRequested?.Invoke(_dragValue, false);
        e.Handled = true;
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (!IsDragging) return;
        double upX = e.GetPosition(Root).X;
        _dragValue = Math.Abs(upX - _downX) < 4 && BookmarkNearX(upX, 7) is { } bm ? bm.Time : XToTime(upX);
        EndDrag(true);
        e.Handled = true;
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        if (Maximum <= 0 || BookmarkContextRequested == null) return;
        double x = e.GetPosition(Root).X;
        BookmarkContextRequested.Invoke(XToTime(x), BookmarkNearX(x, 9));
        e.Handled = true;
    }

    private void EndDrag(bool commit)
    {
        IsDragging = false;
        if (IsMouseCaptured) ReleaseMouseCapture();
        Glow.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(200)));
        if (commit) SeekRequested?.Invoke(_dragValue, true);
        if (!IsMouseOver) SetHover(false);
        UpdateVisuals();
    }
}
