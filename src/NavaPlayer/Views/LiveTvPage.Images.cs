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

/// <summary>Channel logos and posters: disk cache, download and their colour.</summary>
public partial class LiveTvPage
{
    // ------------------------------------------------------------ images

    private static readonly ConcurrentDictionary<string, ImageSource?> Images = new();
    private static readonly ConcurrentDictionary<string, Color?> LogoColors = new();
    private static readonly SemaphoreSlim ImageGate = new(6);

    // Decoded images are kept for a bounded number of rows (a 9,000-channel list or a film library
    // scrolled to the end would otherwise keep hundreds of MB): the oldest not on screen are let go
    // and come back from the disk cache when scrolled to again.
    private const int MaxLogos = 300, MaxPosters = 160;
    private readonly LinkedList<ChannelRow> _logoRows = new();
    private readonly LinkedList<PosterRow> _posterRows = new();

    private void KeepLogo(ChannelRow r)
    {
        _logoRows.AddLast(r);
        if (_logoRows.Count <= MaxLogos) return;
        var inView = RowsInView();
        if (_selected != null) inView.Add(_selected);
        for (var node = _logoRows.First; node != null && _logoRows.Count > MaxLogos;)
        {
            var next = node.Next;
            if (!inView.Contains(node.Value))
            {
                if (node.Value.Channel.Logo is { } url) Images.TryRemove("96|" + url, out _);
                node.Value.Logo = null;
                _logoRows.Remove(node);
            }
            node = next;
        }
    }

    private void KeepPoster(PosterRow r)
    {
        _posterRows.AddLast(r);
        while (_posterRows.Count > MaxPosters)
        {
            var old = _posterRows.First!.Value;
            _posterRows.RemoveFirst();
            if (old == _detail) { _posterRows.AddLast(old); if (_posterRows.Count <= MaxPosters + 1) break; continue; }
            if (old.Item.Icon is { } url) Images.TryRemove("240|" + url, out _);
            old.Poster = null;
        }
    }

    private async Task LoadLogoAsync(ChannelRow r)
    {
        if (r.Logo != null || r.Channel.Logo == null) return;
        var img = await ImageAsync(r.Channel.Logo, 96);
        if (img == null || r.Logo != null) return;
        r.Logo = img;
        KeepLogo(r);
        // the tile takes the logo's own colour
        if (LogoColors.GetOrAdd(r.Channel.Logo, _ => DominantColor(img)) is { } col)
        {
            var tile = new LinearGradientBrush(Color.FromArgb(0x55, col.R, col.G, col.B), Color.FromArgb(0x1A, col.R, col.G, col.B), new Point(0, 0), new Point(1, 1));
            tile.Freeze();
            var stroke = new SolidColorBrush(Color.FromArgb(0x66, col.R, col.G, col.B));
            stroke.Freeze();
            r.TileBrush = tile;
            r.TileStroke = stroke;
        }
        if (r == _selected) UpdateSelected();
    }

    /// <summary>The most colourful average of a logo's visible pixels (white, black and transparent left out).</summary>
    private static Color? DominantColor(ImageSource img)
    {
        try
        {
            if (img is not BitmapSource bmp) return null;
            var src = bmp.Format == PixelFormats.Bgra32 ? bmp : new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            int w = src.PixelWidth, h = src.PixelHeight;
            var px = new byte[w * h * 4];
            src.CopyPixels(px, w * 4, 0);
            long r = 0, g = 0, b = 0, n = 0;
            for (int i = 0; i < px.Length; i += 4)
            {
                byte bb = px[i], gg = px[i + 1], rr = px[i + 2], a = px[i + 3];
                if (a < 160) continue;
                int max = Math.Max(rr, Math.Max(gg, bb)), min = Math.Min(rr, Math.Min(gg, bb));
                if (max - min < 40) continue; // greys, white and black carry no colour
                r += rr; g += gg; b += bb; n++;
            }
            if (n < 20) return null;
            return Color.FromRgb((byte)(r / n), (byte)(g / n), (byte)(b / n));
        }
        catch { return null; }
    }

    private async Task LoadPosterAsync(PosterRow r)
    {
        if (r.Poster != null || r.Item.Icon == null) return;
        var img = await ImageAsync(r.Item.Icon, 240);
        if (img == null || r.Poster != null) return;
        r.Poster = img;
        KeepPoster(r);
        if (_detail == r) DetailPoster.Source = r.Poster;
    }

    /// <summary>A logo or poster from the disk cache or the internet (SVGs stay as the placeholder).</summary>
    private static async Task<ImageSource?> ImageAsync(string url, int width)
    {
        var key = width + "|" + url;
        if (Images.TryGetValue(key, out var known)) return known;
        if (url.Contains(".svg", StringComparison.OrdinalIgnoreCase)) { Images[key] = null; return null; }
        await ImageGate.WaitAsync();
        try
        {
            var file = System.IO.Path.Combine(AppPaths.CacheDir, "logos", IptvService.Hash(url));
            if (!File.Exists(file))
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                var bytes = await Net.Client.GetByteArrayAsync(url, cts.Token);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
                await File.WriteAllBytesAsync(file, bytes);
            }
            var img = await Task.Run(() =>
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = width;
                bmp.StreamSource = new MemoryStream(File.ReadAllBytes(file));
                bmp.EndInit();
                bmp.Freeze();
                return (ImageSource)bmp;
            });
            Images[key] = img;
            return img;
        }
        catch { Images[key] = null; return null; }
        finally { ImageGate.Release(); }
    }

    protected override void OnInitialized(EventArgs e)
    {
        base.OnInitialized(e);
        // rows scrolled into view get their logos
        void LoadVisible(ListBox list)
        {
            foreach (var item in list.Items)
                if (list.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement { IsVisible: true } && item is ChannelRow r && r.Logo == null)
                    _ = LoadLogoAsync(r);
        }
        ChannelList.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { LoadVisible(ChannelList); UpdateGuide(); }));
        GuideGrid.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler((_, _) => { LoadVisible(GuideGrid); UpdateGuide(); AlignRuler(); }));
        IsVisibleChanged += (_, _) => UpdateAmbientSampling();
    }
}
