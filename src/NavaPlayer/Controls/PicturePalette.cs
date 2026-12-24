using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NavaPlayer.Controls;

/// <summary>
/// The two colours a picture would throw into a dark room: its strongest hue, and the strongest one that is clearly
/// different from it. Used to light the window with the film that was watched last.
/// </summary>
public static class PicturePalette
{
    private const int Side = 40, Bins = 18;

    public static (Color A, Color B)? From(BitmapSource picture)
    {
        if (picture.PixelWidth < 2 || picture.PixelHeight < 2) return null;
        var small = new FormatConvertedBitmap(new TransformedBitmap(picture,
            new ScaleTransform((double)Side / picture.PixelWidth, (double)Side / picture.PixelHeight)), PixelFormats.Bgra32, null, 0);
        int w = small.PixelWidth, h = small.PixelHeight;
        var px = new byte[w * h * 4];
        small.CopyPixels(px, w * 4, 0);
        return From(px);
    }

    /// <summary>From BGRA pixels. A grey picture gives a soft neutral light instead of a made-up colour.</summary>
    internal static (Color A, Color B)? From(byte[] bgra)
    {
        var weight = new double[Bins];
        var sum = new double[Bins, 3];
        double grey = 0, all = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            var (hue, s, v) = Hsv(bgra[i + 2], bgra[i + 1], bgra[i]);
            // near-black says nothing about the light in the picture, and blown-out white has no hue left
            double strength = s * s * v * (v > 0.12 ? 1 : 0);
            int bin = (int)(hue / 360 * Bins) % Bins;
            weight[bin] += strength;
            sum[bin, 0] += bgra[i + 2] * strength; sum[bin, 1] += bgra[i + 1] * strength; sum[bin, 2] += bgra[i] * strength;
            grey += v; all++;
        }
        if (all == 0) return null;
        int a = Array.IndexOf(weight, weight.Max());
        if (weight[a] / all < 0.004)
        {
            byte level = (byte)Math.Clamp(90 + grey / all * 90, 90, 180);
            var neutral = Color.FromRgb((byte)(level * 0.86), (byte)(level * 0.93), level);
            return (neutral, neutral);
        }
        int b = -1;
        for (int i = 0; i < Bins; i++)
        {
            int apart = Math.Min(Math.Abs(i - a), Bins - Math.Abs(i - a));
            if (apart >= 2 && weight[i] > weight[a] * 0.06 && (b < 0 || weight[i] > weight[b])) b = i;
        }
        Color Light(int bin) => Lit(sum[bin, 0] / weight[bin], sum[bin, 1] / weight[bin], sum[bin, 2] / weight[bin]);
        var first = Light(a);
        return (first, b < 0 ? first : Light(b));
    }

    /// <summary>The colour as light: the same hue, bright enough to be seen and never a neon.</summary>
    private static Color Lit(double r, double g, double b)
    {
        var (hue, s, _) = Hsv(r, g, b);
        return FromHsv(hue, Math.Clamp(s, 0.42, 0.82), 0.92);
    }

    internal static (double Hue, double S, double V) Hsv(double r, double g, double b)
    {
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double hue = d == 0 ? 0 : max == r ? 60 * (((g - b) / d + 6) % 6) : max == g ? 60 * ((b - r) / d + 2) : 60 * ((r - g) / d + 4);
        return (hue, max == 0 ? 0 : d / max, max / 255);
    }

    private static Color FromHsv(double hue, double s, double v)
    {
        double F(double n) { double k = (n + hue / 60) % 6; return v - v * s * Math.Max(0, Math.Min(k, Math.Min(4 - k, 1))); }
        return Color.FromRgb((byte)Math.Round(F(5) * 255), (byte)Math.Round(F(3) * 255), (byte)Math.Round(F(1) * 255));
    }
}
