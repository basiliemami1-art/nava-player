using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Picks the thumbnail source for the seek-bar hover preview: YouTube storyboards for online
/// videos, a hidden decoder (<see cref="FramePreviewer"/>) for local files. Results are cached so
/// sweeping back over the bar is instant.
/// </summary>
public sealed class SeekPreview : IDisposable
{
    private const int MaxCached = 240;

    private readonly Dispatcher _ui;
    private FramePreviewer? _local;
    private bool _localFailed;
    private string _cacheKey = "";
    private readonly Dictionary<int, BitmapSource> _frames = new();
    private readonly Dictionary<string, Task<BitmapSource?>> _sprites = new();
    private double _duration;
    private long _requestId;
    private double _wantedTime;
    private CancellationTokenSource _requestCts = new();

    /// <summary>(requested time, image) on the UI thread.</summary>
    public event Action<double, ImageSource>? Ready;

    public SeekPreview(Dispatcher ui) => _ui = ui;

    public static bool Supports(PlaylistItem? item) =>
        item != null && (item.Kind == MediaKind.File ? !PlayerViewModel.IsAudioFile(item.Source) : item.Resolved?.Storyboard != null);

    /// <param name="pixelWidth">Wanted thumbnail width in device pixels.</param>
    public void Request(PlaylistItem? item, double time, double duration, double aspect, int pixelWidth)
    {
        if (item == null || duration <= 0 || !SettingsService.Current.SeekPreview) return;
        _duration = duration;
        _wantedTime = time;
        long requestId = ++_requestId;
        var key = item.Source;
        if (key != _cacheKey)
        {
            _requestCts.Cancel(); _requestCts.Dispose(); _requestCts = new();
            _cacheKey = key; _frames.Clear(); _sprites.Clear();
        }

        if (item.Kind == MediaKind.File)
        {
            if (PlayerViewModel.IsAudioFile(item.Source) || _localFailed) return;
            int bucket = Bucket(time);
            if (_frames.TryGetValue(bucket, out var cached)) { Ready?.Invoke(time, cached); return; }
            if (!EnsureLocal()) return;
            int w = Math.Clamp(pixelWidth, 96, 640);
            int h = (int)Math.Round(w / (aspect > 0.2 ? aspect : 16.0 / 9));
            _local!.Request(item.Source, time, w, h);
        }
        else if (item.Resolved?.Storyboard is { } sb)
        {
            _ = FromStoryboardAsync(sb, time, requestId, _requestCts.Token);
        }
    }

    private int Bucket(double t) => (int)(t / Math.Max(1, _duration / 400));

    private bool EnsureLocal()
    {
        if (_local != null) return true;
        try
        {
            _local = new FramePreviewer();
            _local.FrameReady += OnLocalFrame;
            return true;
        }
        catch (Exception ex)
        {
            _localFailed = true;
            Log.Warn("seek preview unavailable: " + ex.Message);
            return false;
        }
    }

    private void OnLocalFrame(string file, double time, BitmapSource frame)
    {
        _ui.BeginInvoke(() =>
        {
            if (!string.Equals(file, _cacheKey, StringComparison.OrdinalIgnoreCase)) return;
            if (_frames.Count >= MaxCached) _frames.Clear();
            _frames[Bucket(time)] = frame;
            if (Math.Abs(time - _wantedTime) <= Math.Max(2, _duration / MaxCached)) Ready?.Invoke(time, frame);
        });
    }

    // ------------------------------------------------------------------ YouTube storyboards

    private async Task FromStoryboardAsync(StoryboardInfo sb, double time, long requestId, CancellationToken ct)
    {
        if (sb.Rows <= 0 || sb.Columns <= 0 || sb.Fragments.Count == 0) return;
        int perSheet = sb.Rows * sb.Columns;
        // Thumbnail index: from the storyboard's rate when known, else spread evenly per sheet.
        double interval = sb.Fps > 0 ? 1 / sb.Fps
            : sb.Fragments[0].Duration > 0 ? sb.Fragments[0].Duration / perSheet : _duration / (perSheet * sb.Fragments.Count);
        int index = Math.Max(0, (int)(time / Math.Max(0.1, interval)));
        int sheet = Math.Min(index / perSheet, sb.Fragments.Count - 1);
        int within = Math.Min(index - sheet * perSheet, perSheet - 1);

        var url = sb.Fragments[sheet].Url;
        if (!_sprites.TryGetValue(url, out var task))
        {
            if (_sprites.Count >= 8) _sprites.Remove(_sprites.Keys.First());
            task = LoadSpriteAsync(url, ct);
            _sprites[url] = task;
        }
        var sprite = await task;
        if (ct.IsCancellationRequested || requestId != _requestId) return;
        if (sprite == null) { _sprites.Remove(url); return; }

        int col = within % sb.Columns, row = within / sb.Columns;
        // The last sheet can be partially filled / smaller than Rows×Columns tiles.
        int tileW = sprite.PixelWidth / sb.Columns, tileH = sprite.PixelHeight / sb.Rows;
        if (tileW <= 0 || tileH <= 0) return;
        var rect = new Int32Rect(col * tileW, row * tileH, tileW, tileH);
        if (rect.X + rect.Width > sprite.PixelWidth || rect.Y + rect.Height > sprite.PixelHeight) return;
        var crop = new CroppedBitmap(sprite, rect);
        crop.Freeze();
        Ready?.Invoke(time, crop);
    }

    private static async Task<BitmapSource?> LoadSpriteAsync(string url, CancellationToken ct)
    {
        try
        {
            var bytes = await Net.Client.GetByteArrayAsync(url, ct);
            return await Task.Run(() =>
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(bytes);
                img.EndInit();
                img.Freeze();
                return (BitmapSource)img;
            });
        }
        catch (Exception ex)
        {
            Log.Info("storyboard sprite failed: " + ex.Message);
            return null;
        }
    }

    public void Dispose()
    {
        ++_requestId;
        _requestCts.Cancel();
        _requestCts.Dispose();
        _local?.Dispose();
        _local = null;
    }
}
