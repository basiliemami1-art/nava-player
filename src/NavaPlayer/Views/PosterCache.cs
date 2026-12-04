using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NavaPlayer.Services;

namespace NavaPlayer.Views;

/// <summary>
/// Posters and album covers for the library, decoded off the UI thread at the size they are shown
/// (two at a time), frozen and kept in a small most-recently-used cache, so scrolling a long list
/// neither stalls nor fills memory. A request whose row scrolled away before its turn is skipped.
/// </summary>
internal static class PosterCache
{
    private const int Capacity = 600;
    private static readonly object Gate = new();
    private static readonly Dictionary<(string File, int W, int H), LinkedListNode<((string, int, int) Key, ImageSource Image)>> Map = new();
    private static readonly LinkedList<((string, int, int) Key, ImageSource Image)> Order = new();
    private static readonly SemaphoreSlim Slots = new(2);

    /// <summary>The image if it is already decoded at this size.</summary>
    public static ImageSource? Peek(string file, int width, int height)
    {
        lock (Gate)
        {
            if (!Map.TryGetValue((file, width, height), out var node)) return null;
            Order.Remove(node);
            Order.AddFirst(node);
            return node.Value.Image;
        }
    }

    /// <summary>Decodes <paramref name="file"/> to <paramref name="width"/> (or <paramref name="height"/>) pixels; null when unreadable or no longer <paramref name="wanted"/>.</summary>
    public static async Task<ImageSource?> LoadAsync(string file, int width, int height, Func<bool>? wanted = null)
    {
        if (Peek(file, width, height) is { } known) return known;
        await Slots.WaitAsync().ConfigureAwait(false);
        try
        {
            if (wanted != null && !wanted()) return null;
            if (Peek(file, width, height) is { } again) return again;
            var image = await Task.Run(() => Decode(file, width, height)).ConfigureAwait(false);
            if (image == null) return null;
            lock (Gate)
            {
                var key = (file, width, height);
                if (Map.TryGetValue(key, out var old)) { Order.Remove(old); Map.Remove(key); }
                Map[key] = Order.AddFirst((key, image));
                while (Map.Count > Capacity && Order.Last is { } last) { Order.RemoveLast(); Map.Remove(last.Value.Key); }
            }
            return image;
        }
        finally { Slots.Release(); }
    }

    private static ImageSource? Decode(string file, int width, int height)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var image = new BitmapImage();
            using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (width > 0) image.DecodePixelWidth = width;
                else if (height > 0) image.DecodePixelHeight = height;
                image.StreamSource = stream;
                image.EndInit();
            }
            image.Freeze();
            return image;
        }
        catch (Exception ex) { Log.Info("poster: " + Path.GetFileName(file) + ": " + ex.Message); return null; }
    }
}
