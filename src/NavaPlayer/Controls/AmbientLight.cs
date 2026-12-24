using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using NavaPlayer.Services;

namespace NavaPlayer.Controls;

/// <summary>
/// The light behind the pages: two wide pools of colour, from the skin or from the picture on the home page. Plain radial
/// gradients, so it costs nothing while it stands still, with a fine grain over it that keeps the soft falloff free of bands.
/// </summary>
public sealed class AmbientLight : Grid
{
    private readonly RadialGradientBrush _a = Pool(0.88, -0.06, 0.78, 0.92), _b = Pool(0.02, 1.02, 0.66, 0.80);
    private (Color A, Color B)? _picture;

    public AmbientLight()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        Children.Add(new Rectangle { Fill = _a });
        Children.Add(new Rectangle { Fill = _b });
        Children.Add(new Rectangle { Fill = Grain(), Opacity = 0.05 });
    }

    /// <summary>The colours of a picture, or null for the skin's own.</summary>
    public void Light((Color A, Color B)? picture)
    {
        if (picture == _picture) return;
        _picture = picture;
        Refresh(animate: IsVisible && Motion.Allowed);
    }

    /// <summary>After a change of skin.</summary>
    public void Refresh(bool animate = false)
    {
        var skin = ThemeService.Current;
        bool light = skin.IsLight;
        Color a = _picture?.A ?? skin.GlowA, b = _picture?.B ?? skin.GlowB;
        byte strong = light ? (byte)0x66 : _picture != null ? (byte)0x5C : (byte)0x54, soft = light ? (byte)0x55 : (byte)0x44;
        if (ThemeService.HighContrast) strong = soft = 0;
        Set(_a, Color.FromArgb(strong, a.R, a.G, a.B), animate);
        Set(_b, Color.FromArgb(soft, b.R, b.G, b.B), animate);
    }

    private static RadialGradientBrush Pool(double x, double y, double rx, double ry)
    {
        var brush = new RadialGradientBrush { Center = new Point(x, y), GradientOrigin = new Point(x, y), RadiusX = rx, RadiusY = ry };
        // a smooth falloff needs more than two stops: a straight line of alpha shows as a cone
        foreach (var (offset, _) in Falloff) brush.GradientStops.Add(new GradientStop(Colors.Transparent, offset));
        return brush;
    }

    private static readonly (double Offset, double Share)[] Falloff =
        { (0, 1), (0.18, 0.86), (0.36, 0.58), (0.55, 0.30), (0.75, 0.10), (1, 0) };

    private static void Set(RadialGradientBrush brush, Color colour, bool animate)
    {
        for (int i = 0; i < Falloff.Length; i++)
        {
            var to = Color.FromArgb((byte)(colour.A * Falloff[i].Share), colour.R, colour.G, colour.B);
            var stop = brush.GradientStops[i];
            if (animate)
                stop.BeginAnimation(GradientStop.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(900)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            else
            {
                stop.BeginAnimation(GradientStop.ColorProperty, null);
                stop.Color = to;
            }
        }
    }

    private static ImageBrush Grain()
    {
        const int n = 160;
        var random = new Random(3);
        var px = new byte[n * n * 4];
        for (int i = 0; i < px.Length; i += 4)
        {
            byte v = (byte)(random.Next(2) * 255), alpha = (byte)random.Next(20, 110);
            px[i] = px[i + 1] = px[i + 2] = (byte)(v * alpha / 255); px[i + 3] = alpha;
        }
        var tile = BitmapSource.Create(n, n, 96, 96, PixelFormats.Pbgra32, null, px, n * 4);
        tile.Freeze();
        var brush = new ImageBrush(tile) { TileMode = TileMode.Tile, Viewport = new Rect(0, 0, n, n), ViewportUnits = BrushMappingMode.Absolute, Stretch = Stretch.None };
        brush.Freeze();
        return brush;
    }
}

/// <summary>Whether movement is welcome: Windows' "Animation effects" switch.</summary>
public static class Motion
{
    public static bool Allowed => SystemParameters.ClientAreaAnimation && !ThemeService.HighContrast;
}
