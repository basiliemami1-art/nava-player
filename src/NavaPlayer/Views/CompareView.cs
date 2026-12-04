using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NavaPlayer.Views;

/// <summary>
/// Before/after on the paused frame: the original (decoded plainly) covers the video on the left of a
/// movable divider, the player's own picture shows through on the right. Click or drag anywhere on the
/// picture to move the divider; the bar below keeps the restore choice for this film or series.
/// </summary>
public sealed class CompareView : Grid
{
    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private readonly Image _original = new() { Stretch = Stretch.Fill, IsHitTestVisible = false };
    private readonly RectangleGeometry _clip = new();
    private readonly Border _divider, _handle;
    private readonly Border _leftLabel, _rightLabel;
    private readonly StackPanel _bar;
    private readonly List<(RadioButton Button, string Value)> _choices = new();
    private readonly TextBlock _choiceTitle;
    private Rect _picture; // where the picture sits on the page (DIPs)
    private double _split = 0.5;
    private bool _dragging, _syncing;

    public event Action? CloseRequested;
    public event Action<string>? ChoiceRequested;

    public CompareView()
    {
        Visibility = Visibility.Collapsed;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)); // keeps clicks here (not on the video)
        Focusable = false;
        _original.Clip = _clip;
        RenderOptions.SetBitmapScalingMode(_original, BitmapScalingMode.HighQuality);
        _canvas.Children.Add(_original);

        _divider = new Border { Width = 2, Background = Brushes.White, IsHitTestVisible = false, Opacity = 0.9,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 6, ShadowDepth = 0, Opacity = 0.7 } };
        _handle = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Background = new SolidColorBrush(Color.FromArgb(0xE6, 0x16, 0x16, 0x1C)),
            BorderBrush = Brushes.White, BorderThickness = new Thickness(2), IsHitTestVisible = false,
            Child = new TextBlock { Text = "◀ ▶", Foreground = Brushes.White, FontSize = 10, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        _canvas.Children.Add(_divider);
        _canvas.Children.Add(_handle);
        _leftLabel = Label(L.T("اصلی", "Original"));
        _rightLabel = Label(L.T("پس از بهبود", "Enhanced"));
        _canvas.Children.Add(_leftLabel);
        _canvas.Children.Add(_rightLabel);
        Children.Add(_canvas);

        _choiceTitle = new TextBlock { Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 0) };
        _bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, FlowDirection = L.Flow,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 120),
        };
        var barBox = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xE0, 0x12, 0x12, 0x18)), CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 8, 14, 8),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 120),
            Child = _bar,
        };
        _bar.Margin = new Thickness(0);
        _bar.Children.Add(_choiceTitle);
        Loaded += (_, _) => BuildChoices();
        Children.Add(barBox);

        MouseLeftButtonDown += (_, e) =>
        {
            if (IsInBar(e.OriginalSource as DependencyObject)) return;
            _dragging = true;
            CaptureMouse();
            MoveTo(e.GetPosition(_canvas).X);
            e.Handled = true;
        };
        MouseMove += (_, e) => { if (_dragging) MoveTo(e.GetPosition(_canvas).X); };
        MouseLeftButtonUp += (_, e) => { if (_dragging) { _dragging = false; ReleaseMouseCapture(); e.Handled = true; } };
        LostMouseCapture += (_, _) => _dragging = false;
        MouseRightButtonUp += (_, e) => { CloseRequested?.Invoke(); e.Handled = true; };
        SizeChanged += (_, _) => Layout();
    }

    private bool _built;
    private void BuildChoices()
    {
        if (_built) return;
        _built = true;
        foreach (var (val, label) in new[] { ("auto", L.T("خودکار", "Auto")), ("on", L.T("همیشه", "Always")), ("off", L.T("هرگز", "Never")) })
        {
            var rb = new RadioButton { GroupName = "comparechoice", Content = label, Margin = new Thickness(6, 0, 0, 0) };
            if (TryFindResource("PillOption") is Style st) rb.Style = st;
            var v = val;
            rb.Checked += (_, _) => { if (!_syncing) ChoiceRequested?.Invoke(v); };
            _bar.Children.Add(rb);
            _choices.Add((rb, val));
        }
        var close = new Button { Content = L.T("بستن مقایسه (Esc)", "Close comparison (Esc)"), Margin = new Thickness(14, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        if (TryFindResource("GhostButton") is Style gs) close.Style = gs;
        close.Click += (_, _) => CloseRequested?.Invoke();
        _bar.Children.Add(close);
    }

    private static Border Label(string text) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0xB4, 0, 0, 0)), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 4),
        IsHitTestVisible = false,
        Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 14, FontWeight = FontWeights.SemiBold, FlowDirection = L.Flow },
    };

    private bool IsInBar(DependencyObject? d)
    {
        while (d != null)
        {
            if (d == _bar) return true;
            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }
        return false;
    }

    /// <summary>Show the original over the picture rectangle (device pixels of the video window).</summary>
    public void Show(BitmapSource original, double left, double top, double width, double height, double windowW, double windowH)
    {
        // the video window lies under this page: its device pixels are the page's DIPs times the display scale
        // (the layer may still be collapsed here, with no size of its own to go by)
        var dpi = VisualTreeHelper.GetDpi(this);
        double sx = 1 / dpi.DpiScaleX, sy = 1 / dpi.DpiScaleY;
        _picture = new Rect(left * sx, top * sy, width * sx, height * sy);
        _original.Source = original;
        _split = 0.5;
        Visibility = Visibility.Visible;
        UpdateLayout();
        Layout();
    }

    public void Hide()
    {
        Visibility = Visibility.Collapsed;
        _original.Source = null;
        if (_dragging) { _dragging = false; ReleaseMouseCapture(); }
    }

    public void SetChoice(string choice, bool series)
    {
        _syncing = true;
        BuildChoices();
        foreach (var (b, v) in _choices) b.IsChecked = v == choice;
        _choiceTitle.Text = series ? L.T("بازسازی برای همهٔ قسمت‌ها:", "Restore for every episode:") : L.T("بازسازی برای این فیلم:", "Restore for this film:");
        _syncing = false;
    }

    internal void TestSplit(double fraction) { _split = Math.Clamp(fraction, 0, 1); Layout(); }

    private void MoveTo(double x)
    {
        if (_picture.Width <= 0) return;
        _split = Math.Clamp((x - _picture.X) / _picture.Width, 0, 1);
        Layout();
    }

    private void Layout()
    {
        if (_picture.Width <= 0) return;
        Canvas.SetLeft(_original, _picture.X);
        Canvas.SetTop(_original, _picture.Y);
        _original.Width = _picture.Width;
        _original.Height = _picture.Height;
        double cut = _picture.Width * _split;
        _clip.Rect = new Rect(0, 0, cut, _picture.Height);
        double x = _picture.X + cut;
        double top = Math.Max(0, _picture.Y), bottom = Math.Min(ActualHeight, _picture.Bottom);
        Canvas.SetLeft(_divider, x - 1);
        Canvas.SetTop(_divider, top);
        _divider.Height = Math.Max(0, bottom - top);
        Canvas.SetLeft(_handle, x - 17);
        Canvas.SetTop(_handle, (top + bottom) / 2 - 17);
        // labels at the top corners of each side (kept below the top bar)
        double labelTop = Math.Max(top + 14, 104);
        _leftLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _rightLabel.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(_leftLabel, Math.Max(_picture.X, 0) + 16);
        Canvas.SetTop(_leftLabel, labelTop);
        Canvas.SetLeft(_rightLabel, Math.Min(_picture.Right, ActualWidth) - 16 - _rightLabel.DesiredSize.Width);
        Canvas.SetTop(_rightLabel, labelTop);
        _leftLabel.Opacity = _split > 0.08 ? 1 : 0;
        _rightLabel.Opacity = _split < 0.92 ? 1 : 0;
    }
}
