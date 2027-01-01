using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace NavaPlayer.Controls;

/// <summary>Segoe Fluent Icons code points used across the UI, plus tiny glyph converters.</summary>
public static class Glyphs
{
    public const string Play = "";
    public const string Pause = "";
    public const string FullScreen = "";
    public const string BackToWindow = "";
    public const string Previous = "";
    public const string Next = "";

    // Built from code points: the literal private-use characters don't survive every editor.
    public static readonly string Globe = G(0xE774);
    public static readonly string Warning = G(0xE7BA);
    public static readonly string Refresh = G(0xE72C);
    public static readonly string Moon = G(0xE708);
    public static readonly string Phone = G(0xE8EA);
    public static readonly string Speaker = G(0xE767);
    public static readonly string History = G(0xE81C);
    public static readonly string Quality = G(0xE714);
    public static readonly string SmallWindow = G(0xEE47);
    public static readonly string BigWindow = G(0xEE49);
    public static readonly string Bookmark = G(0xE735);
    public static readonly string Bin = G(0xE74D);
    public static readonly string Scissors = G(0xE8C6);
    public static readonly string Record = G(0xE7C8);
    public static readonly string Server = G(0xE968);
    public static readonly string Lyrics = G(0xE90B);
    public static readonly string Search = G(0xE721);
    public static readonly string Folder = G(0xE838);
    private static string G(int codePoint) => ((char)codePoint).ToString();
    public static string Code(int codePoint) => G(codePoint);

    public static readonly IValueConverter PlayPause = new FuncConverter(v => v is true ? Play : Pause);
    public static readonly IValueConverter Fullscreen = new FuncConverter(v => v is true ? BackToWindow : FullScreen);

    private static readonly Typeface IconTypeface = new(new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    /// <summary>Renders a glyph to an ImageSource (for taskbar thumbnail buttons).</summary>
    public static ImageSource Image(string glyph, Brush brush, double size = 32)
    {
        var ft = new FormattedText(glyph, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, IconTypeface, size, brush, 1.0);
        var geo = ft.BuildGeometry(new Point(0, 0));
        var group = new DrawingGroup();
        // transparent frame so every glyph keeps the same box
        group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, size, size))));
        var b = geo.Bounds;
        var dx = (size - b.Width) / 2 - b.X;
        var dy = (size - b.Height) / 2 - b.Y;
        geo.Transform = new TranslateTransform(dx, dy);
        group.Children.Add(new GeometryDrawing(brush, null, geo));
        var img = new DrawingImage(group);
        img.Freeze();
        return img;
    }

    private sealed class FuncConverter : IValueConverter
    {
        private readonly Func<object?, object> _f;
        public FuncConverter(Func<object?, object> f) => _f = f;
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => _f(value);
        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
    }
}
