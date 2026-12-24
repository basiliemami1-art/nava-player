using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using NavaPlayer.Controls;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>
/// The top of the home page: a scene of the film watched last, coming out of the dark on the side away from the text and
/// melting into the page. Without a film, the Nava wave. The scene's colours light the rest of the window.
/// </summary>
public sealed class HomeStage : Grid
{
    private readonly Image _image = new() { Stretch = Stretch.UniformToFill, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _picture = new() { ClipToBounds = true, Visibility = Visibility.Collapsed };
    private readonly NavaWave _wave = new();
    private readonly ScaleTransform _settle = new();
    private string? _shown;
    private bool _wide = true;

    /// <summary>The colours of the scene shown, null when there is none.</summary>
    public event Action<(Color A, Color B)?>? Lit;

    public HomeStage()
    {
        IsHitTestVisible = false;
        // a picture is never mirrored, whatever the language; the sides are chosen here instead
        FlowDirection = FlowDirection.LeftToRight;
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _image.RenderTransform = _settle;
        _image.RenderTransformOrigin = new Point(0.5, 0.5);
        _picture.Children.Add(_image);
        _wave.Mirror = !L.En;
        Children.Add(_wave);
        Children.Add(_picture);
        OpacityMask = Fade(new Point(0, 0), new Point(0, 1), (0, 1), (0.50, 1), (0.66, 0.80), (0.80, 0.42), (0.92, 0.12), (1, 0));
        SizeChanged += (_, _) => Arrange();
        Loaded += (_, _) => CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX) { SnapsToDevicePixels = true };
        Arrange();
    }

    /// <summary>Room for the scene beside the text; in a narrow window it lies behind the text, much dimmer.</summary>
    public bool Wide { get => _wide; set { if (_wide == value) return; _wide = value; Arrange(); } }

    private void Arrange()
    {
        bool rtl = !L.En;
        var far = rtl ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _picture.HorizontalAlignment = _wave.HorizontalAlignment = _wide ? far : HorizontalAlignment.Stretch;
        _picture.Width = _wide ? ActualWidth * 0.74 : double.NaN;
        _wave.Width = _wide ? ActualWidth * 0.80 : double.NaN;
        Point near = new(rtl ? 1 : 0, 0), end = new(rtl ? 0 : 1, 0);
        _picture.OpacityMask = _wide
            ? Fade(near, end, (0, 0), (0.12, 0.04), (0.26, 0.20), (0.40, 0.55), (0.54, 0.88), (0.64, 1), (1, 1))
            : Fade(near, end, (0, 0.22), (0.5, 0.34), (1, 0.62));
        _wave.Opacity = _wide ? 1 : 0.5;
    }

    private static LinearGradientBrush Fade(Point from, Point to, params (double Offset, double Alpha)[] stops)
    {
        var brush = new LinearGradientBrush { StartPoint = from, EndPoint = to };
        foreach (var (offset, alpha) in stops) brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(alpha * 255), 0, 0, 0), offset));
        brush.Freeze();
        return brush;
    }

    public async void Show(string? picture)
    {
        if (picture == _shown) return;
        _shown = picture;
        BitmapSource? bitmap = null;
        (Color, Color)? light = null;
        if (!string.IsNullOrEmpty(picture))
        {
            try
            {
                // off the interface thread: a 1280-pixel scene takes long enough to decode to be felt
                (bitmap, light) = picture.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                    ? With(await DownloadAsync(picture))
                    : await Task.Run(() => With(Load(picture)));
            }
            catch (Exception ex) { Log.Warn("home picture: " + ex.Message); }
            if (_shown != picture) return;   // another film meanwhile
        }
        _image.Source = bitmap;
        _picture.Visibility = bitmap == null ? Visibility.Collapsed : Visibility.Visible;
        _wave.Visibility = bitmap == null ? Visibility.Visible : Visibility.Collapsed;
        Lit?.Invoke(light);
        if (bitmap == null || !Motion.Allowed) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        _picture.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(700)) { EasingFunction = ease });
        var settle = new DoubleAnimation(1.05, 1, TimeSpan.FromMilliseconds(1100)) { EasingFunction = ease };
        _settle.BeginAnimation(ScaleTransform.ScaleXProperty, settle);
        _settle.BeginAnimation(ScaleTransform.ScaleYProperty, settle);
    }

    private static (BitmapSource?, (Color, Color)?) With(BitmapSource? b) => (b, b == null ? null : PicturePalette.From(b));

    /// <summary>The cover of an online video, until a frame of it has been kept on this computer.</summary>
    private static async Task<BitmapSource?> DownloadAsync(string url)
    {
        var bmp = new BitmapImage(new Uri(url));
        if (bmp.IsDownloading)
        {
            var done = new TaskCompletionSource<bool>();
            bmp.DownloadCompleted += (_, _) => done.TrySetResult(true);
            bmp.DownloadFailed += (_, _) => done.TrySetResult(false);
            bmp.DecodeFailed += (_, _) => done.TrySetResult(false);
            if (!await done.Task) return null;
        }
        bmp.Freeze();
        return bmp;
    }

    private static BitmapSource? Load(string path)
    {
        if (!File.Exists(path)) return null;
        var size = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0].PixelWidth;
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        if (size > 1600) bmp.DecodePixelWidth = 1600;
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }
}
