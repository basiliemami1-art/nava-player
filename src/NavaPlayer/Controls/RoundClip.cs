using System.Windows;
using System.Windows.Media;

namespace NavaPlayer.Controls;

/// <summary>
/// Clips an element to rounded corners. A Border's CornerRadius only rounds its own background and
/// border — children (images, gradients, glows) still paint square corners over it.
/// Usage: <c>c:RoundClip.Radius="{DynamicResource RadiusLarge}"</c>.
/// </summary>
public static class RoundClip
{
    public static readonly DependencyProperty RadiusProperty = DependencyProperty.RegisterAttached(
        "Radius", typeof(CornerRadius), typeof(RoundClip), new PropertyMetadata(new CornerRadius(0), OnRadiusChanged));

    public static void SetRadius(DependencyObject d, CornerRadius value) => d.SetValue(RadiusProperty, value);
    public static CornerRadius GetRadius(DependencyObject d) => (CornerRadius)d.GetValue(RadiusProperty);

    private static void OnRadiusChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.SizeChanged -= OnSizeChanged;
        fe.SizeChanged += OnSizeChanged;
        Apply(fe);
    }

    private static void OnSizeChanged(object sender, SizeChangedEventArgs e) => Apply((FrameworkElement)sender);

    private static void Apply(FrameworkElement fe)
    {
        double r = GetRadius(fe).TopLeft;
        if (r <= 0 || fe.ActualWidth <= 0 || fe.ActualHeight <= 0)
        {
            fe.Clip = null;
            return;
        }
        var clip = new RectangleGeometry(new Rect(0, 0, fe.ActualWidth, fe.ActualHeight), r, r);
        clip.Freeze();
        fe.Clip = clip;
    }
}
