using System.Windows;
using System.Windows.Media;

namespace NavaPlayer.Controls;

/// <summary>
/// "Nava" means melody: a ribbon of sound drawn as fine threads of light in the skin's colours. It fills the home stage
/// while there is no film to show there. A still drawing — nothing runs while it is on screen.
/// </summary>
public sealed class NavaWave : FrameworkElement
{
    public static readonly DependencyProperty FromProperty = DependencyProperty.Register(nameof(From), typeof(Color), typeof(NavaWave),
        new FrameworkPropertyMetadata(Colors.Turquoise, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ToProperty = DependencyProperty.Register(nameof(To), typeof(Color), typeof(NavaWave),
        new FrameworkPropertyMetadata(Colors.RoyalBlue, FrameworkPropertyMetadataOptions.AffectsRender));
    public Color From { get => (Color)GetValue(FromProperty); set => SetValue(FromProperty, value); }
    public Color To { get => (Color)GetValue(ToProperty); set => SetValue(ToProperty, value); }

    /// <summary>Threads start on the text side for a page read from the right.</summary>
    public bool Mirror { get; set; }

    public NavaWave()
    {
        IsHitTestVisible = false;
        SetResourceReference(FromProperty, "AccentColor");
        SetResourceReference(ToProperty, "Accent2Color");
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 40 || h < 40) return;
        if (Mirror) dc.PushTransform(new ScaleTransform(-1, 1, w / 2, 0));
        Ribbon(dc, w, h, 34, 0.50, 0.30, 0.0, From, To, 1.0);
        Ribbon(dc, w, h, 20, 0.62, 0.18, 2.2, To, From, 0.55);
        if (Mirror) dc.Pop();
    }

    private static void Ribbon(DrawingContext dc, double w, double h, int threads, double middle, double swing, double phase, Color a, Color b, double strength)
    {
        for (int k = 0; k < threads; k++)
        {
            double t = k / (double)(threads - 1), edge = Math.Sin(Math.PI * t);
            var line = new StreamGeometry();
            using (var g = line.Open())
            {
                for (double x = 0; x <= w + 6; x += 6)
                {
                    double u = x / w;
                    // the threads meet in knots and open between them, like a plucked string caught in the air
                    double open = 0.25 + 0.75 * Math.Pow(Math.Sin(Math.PI * (u * 1.15 + 0.10 + phase * 0.13)), 2);
                    double y = h * (middle + swing * 0.62 * Math.Sin(2 * Math.PI * (u * 0.92) + phase) * (0.55 + 0.45 * u)
                                    + swing * open * (t - 0.5) * Math.Cos(2 * Math.PI * u * 0.55 + phase * 1.7));
                    if (x == 0) g.BeginFigure(new Point(x, y), false, false); else g.LineTo(new Point(x, y), true, true);
                }
            }
            line.Freeze();
            byte Alpha(double v) => (byte)Math.Clamp(v * strength * 255, 0, 255);
            LinearGradientBrush Ink(double v) => Freeze(new LinearGradientBrush(new GradientStopCollection
            {
                new(Color.FromArgb(0, a.R, a.G, a.B), 0.02),
                new(Color.FromArgb(Alpha(v * 0.55), a.R, a.G, a.B), 0.34),
                new(Color.FromArgb(Alpha(v), a.R, a.G, a.B), 0.62),
                new(Color.FromArgb(Alpha(v), b.R, b.G, b.B), 1),
            }, new Point(0, 0), new Point(1, 0)));
            dc.DrawGeometry(null, Freeze(new Pen(Ink(0.035 + 0.03 * edge), 11)), line);
            dc.DrawGeometry(null, Freeze(new Pen(Ink(0.16 + 0.5 * Math.Pow(1 - edge, 2) + 0.12 * edge), 1.15)), line);
        }
    }

    private static T Freeze<T>(T o) where T : Freezable { o.Freeze(); return o; }
}
