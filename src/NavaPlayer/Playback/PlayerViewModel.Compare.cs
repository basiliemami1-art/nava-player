using System.Globalization;
using System.IO;
using System.Windows.Media.Imaging;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Before/after on the same frame. While paused, a second mpv decodes the frame on screen exactly
/// (precise seek, full-quality software decoding) with none of the player's work on it — no VSR, no
/// restore, denoise, deblocking, tone or networks — but with the same crop, aspect and picture
/// adjustments, enlarged plainly (Lanczos) to the size the picture has on screen. The page lays it over
/// one side of the video, so faces, text and film grain can be compared with a movable divider.
/// The viewer's restore choice can then be kept for this film or the whole series.
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>The original frame and where the picture sits in the video window (device pixels).</summary>
    internal sealed record CompareFrame(BitmapSource Original, double Left, double Top, double Width, double Height, double WindowW, double WindowH, double Time);

    private FramePreviewer? _comparePreviewer;
    private int _compareRequest;
    private double _compareTime = -1;
    private string? _compareFile;

    /// <summary>The comparison is open (or its frame is on the way).</summary>
    public bool CompareOpen { get; private set; }
    internal event Action<CompareFrame>? CompareReady;
    internal event Action? CompareClosed;

    /// <summary>Why the comparison cannot run now, or null.</summary>
    public string? CompareBlocked()
    {
        if (!HasMedia || IsAudioOnly) return L.T("ویدیویی در حال پخش نیست", "No video is playing");
        if (Current is not { Kind: MediaKind.File } file || !File.Exists(file.Source)) return L.T("مقایسه فقط برای فایل‌های روی همین رایانه است", "Comparison is only for files on this computer");
        if (_sourceGamma is "pq" or "hlg" || _trueHdrActive) return L.T("برای ویدیوی HDR در دسترس نیست", "Not available for HDR video");
        if (IsResolving || IsBuffering) return L.T("صبر کنید تا ویدیو آماده شود", "Wait until the video is ready");
        return null;
    }

    /// <summary>Pause if needed and ask for the original of the frame on screen; false (with a message) when it cannot run.</summary>
    public bool StartCompare()
    {
        var blocked = CompareBlocked();
        if (blocked != null) { Osd?.Invoke("", blocked); return false; }
        if (!IsPaused) Mpv.SetFlag("pause", true);
        double t = Mpv.GetDouble("time-pos") ?? Position;
        double w = Mpv.GetDouble("osd-dimensions/w") ?? 0, h = Mpv.GetDouble("osd-dimensions/h") ?? 0;
        double ml = Mpv.GetDouble("osd-dimensions/ml") ?? 0, mt = Mpv.GetDouble("osd-dimensions/mt") ?? 0;
        double mr = Mpv.GetDouble("osd-dimensions/mr") ?? 0, mb = Mpv.GetDouble("osd-dimensions/mb") ?? 0;
        double pw = w - ml - mr, ph = h - mt - mb;
        if (pw < 64 || ph < 36) { Osd?.Invoke("", L.T("پنجرهٔ تصویر برای مقایسه خیلی کوچک است", "The video window is too small to compare")); return false; }
        // rendered at the size on screen (up to 4K: beyond it the page enlarges it a little more)
        double fit = Math.Min(1, Math.Min(3840 / pw, 2160 / ph));
        int rw = (int)Math.Round(pw * fit), rh = (int)Math.Round(ph * fit);

        var props = new Dictionary<string, string>();
        foreach (var name in new[] { "video-crop", "video-aspect-override", "video-rotate", "deinterlace",
                                     "brightness", "contrast", "saturation", "gamma", "hue" })
        {
            if (Mpv.GetString(name) is { } v) props[name] = v;
        }
        // the colour matrix and range chosen for this file (the same filter the player runs), nothing else of its chain
        props["vf"] = _colorsVf;

        var file = Current!.Source;
        int request = ++_compareRequest;
        _compareTime = t;
        _compareFile = file;
        CompareOpen = true;
        if (_comparePreviewer == null)
        {
            try
            {
                _comparePreviewer = new FramePreviewer(exact: true);
                _comparePreviewer.FrameReady += OnCompareFrame;
            }
            catch (Exception ex)
            {
                Log.Warn("compare: " + ex.Message);
                CompareOpen = false;
                Osd?.Invoke("", L.T("مقایسه آماده نشد", "The comparison couldn't be prepared"));
                return false;
            }
        }
        // a hair before the frame's own time: the precise seek then lands on this frame, not the next one
        _comparePreviewer.Request(file, Math.Max(0, t - 0.0005), rw, rh, props);
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"compare: frame at {t:0.000} s, picture {pw:0}x{ph:0} at ({ml:0},{mt:0}) in {w:0}x{h:0}, rendered {rw}x{rh}"));
        _compareGeometry = (ml, mt, pw, ph, w, h);
        return true;
    }

    private (double L, double T, double W, double H, double WinW, double WinH) _compareGeometry;

    private void OnCompareFrame(string file, double time, BitmapSource frame)
    {
        int request = _compareRequest;
        _ui.BeginInvoke(() =>
        {
            if (!CompareOpen || request != _compareRequest || !string.Equals(file, _compareFile, StringComparison.OrdinalIgnoreCase)) return;
            if (!IsPaused || Math.Abs((Mpv.GetDouble("time-pos") ?? _compareTime) - _compareTime) > 0.002) { CloseCompare(); return; }
            var g = _compareGeometry;
            CompareReady?.Invoke(new CompareFrame(frame, g.L, g.T, g.W, g.H, g.WinW, g.WinH, _compareTime));
        });
    }

    /// <summary>Close the comparison (play, seek, another file, Esc).</summary>
    public void CloseCompare()
    {
        if (!CompareOpen) return;
        CompareOpen = false;
        _compareRequest++;
        _comparePreviewer?.Cancel();
        CompareClosed?.Invoke();
    }

    /// <summary>The comparison is open and the picture moved on (played, stepped, sought).</summary>
    internal bool CompareStale() => CompareOpen && (!IsPaused || Math.Abs(Position - _compareTime) > 0.05);

    private void DisposeCompare()
    {
        CloseCompare();
        _comparePreviewer?.Dispose();
        _comparePreviewer = null;
    }

    // ------------------------------------------------------------ the restore choice, per film or series

    /// <summary>The key the restore choice is kept under: the series or film, or (unrecognised) the file.</summary>
    private string? RestoreKey => _parsed?.Key ?? (Current is { Kind: MediaKind.File } f && f.Source.Length > 0 ? "file:" + f.Source.ToLowerInvariant() : null);

    /// <summary>auto | on | off for what is playing.</summary>
    public string FilmRestoreChoice =>
        RestoreKey is { } key && SettingsService.Current.FilmRestoreShows.TryGetValue(key, out var v) ? v : "auto";

    /// <summary>Whether the item playing belongs to a recognised series (the choice then covers every episode).</summary>
    public bool RestoreChoiceIsSeries => _parsed?.IsSeries == true;

    /// <summary>The viewer chose: kept for the whole series (or this film / file) and applied now.</summary>
    public void SetFilmRestoreChoice(string choice)
    {
        var key = RestoreKey;
        if (key == null || FilmRestoreChoice == choice) return;
        if (choice == "auto") SettingsService.Current.FilmRestoreShows.Remove(key);
        else SettingsService.Current.FilmRestoreShows[key] = choice;
        SettingsService.Save(notify: false);
        OnPropertyChanged(nameof(FilmRestoreChoice));
        string scope = RestoreChoiceIsSeries ? L.T("برای همهٔ قسمت‌های این سریال", "for every episode of this series") : L.T("برای این فیلم", "for this film");
        Osd?.Invoke("", choice switch
        {
            "on" => L.T("بازسازی تصویر همیشه روشن — ", "Picture restore always on — ") + scope,
            "off" => L.T("بازسازی تصویر خاموش — ", "Picture restore off — ") + scope,
            _ => L.T("بازسازی تصویر: خودکار — ", "Picture restore: auto — ") + scope,
        });
        Log.Info($"restore: choice {choice} for {key}");
        ScheduleVsr();
    }
}
