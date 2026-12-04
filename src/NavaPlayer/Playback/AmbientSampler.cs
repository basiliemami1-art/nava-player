using System.Runtime.InteropServices;
using System.Windows.Media;
using NavaPlayer.Interop;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>The picture's colours at its edges and overall, for a glow around the video ("ambilight").</summary>
public readonly record struct AmbientColors(Color Average, Color Left, Color Right, Color Top, Color Bottom, double Brightness);

/// <summary>
/// Samples the picture once a second and reduces it to edge colours: GDI shrinks the video window's
/// area of the screen to 64×36 pixels, a few milliseconds off the UI thread that never touch mpv. ("screenshot-raw" was tried: mpv renders and
/// reads back the whole frame, ~170 ms that stalled the picture.) Only while <see cref="Enabled"/>.
/// </summary>
public sealed class AmbientSampler
{
    private const int W = 64, H = 36;
    private readonly IntPtr _window;
    private CancellationTokenSource? _cts;

    /// <summary>Set by the UI thread: sample only while true.</summary>
    public volatile bool Enabled;

    /// <summary>How long the last sample took (diagnostics).</summary>
    public static double LastMs;

    /// <summary>Raised on a worker thread.</summary>
    public event Action<AmbientColors>? Sampled;

    /// <param name="window">The window mpv draws the video into.</param>
    public AmbientSampler(IntPtr window) => _window = window;

    public void Start()
    {
        if (_cts != null) return;
        var cts = _cts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            int failures = 0;
            while (!cts.IsCancellationRequested)
            {
                int wait = 1000; // once a second: a glow needs no more
                if (Enabled)
                {
                    try
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        var colors = Capture();
                        LastMs = sw.Elapsed.TotalMilliseconds;
                        if (colors != null) { Sampled?.Invoke(colors.Value); failures = 0; }
                        else failures++;
                    }
                    catch (Exception ex) { Log.Info("ambient: " + ex.Message); failures++; }
                    if (failures > 5) wait = 2000; // no picture, or Nava is in the background
                }
                try { await Task.Delay(wait, cts.Token); } catch (OperationCanceledException) { }
            }
        });
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts = null;
    }

    /// <summary>
    /// The video window's area of the screen, shrunk to 64×36 by GDI (HALFTONE averages every pixel).
    /// It reads the composed desktop and sends no message to any window: PrintWindow, tried first,
    /// sends WM_PRINT to the video window and mpv's own window from this thread and can stall both.
    /// Only while Nava is the foreground window (otherwise another window could be on top of it).
    /// </summary>
    private unsafe AmbientColors? Capture()
    {
        if (!IsWindowVisible(_window) || GetAncestor(_window, 2) != GetForegroundWindow()) return null; // GA_ROOT
        if (!Win32.GetWindowRect(_window, out var r)) return null;
        int w = r.Right - r.Left, h = r.Bottom - r.Top;
        if (w < 16 || h < 9) return null;
        IntPtr screen = GetDC(IntPtr.Zero), mem = IntPtr.Zero, bmp = IntPtr.Zero, old = IntPtr.Zero;
        try
        {
            mem = CreateCompatibleDC(screen);
            var bi = new BITMAPINFOHEADER { biSize = (uint)sizeof(BITMAPINFOHEADER), biWidth = W, biHeight = -H, biPlanes = 1, biBitCount = 32 };
            bmp = CreateDIBSection(screen, ref bi, 0, out var bits, IntPtr.Zero, 0);
            if (bmp == IntPtr.Zero || bits == IntPtr.Zero) return null;
            old = SelectObject(mem, bmp);
            SetStretchBltMode(mem, 4); // HALFTONE
            SetBrushOrgEx(mem, 0, 0, IntPtr.Zero);
            if (!StretchBlt(mem, 0, 0, W, H, screen, r.Left, r.Top, w, h, 0x00CC0020)) return null; // SRCCOPY
            GdiFlush();
            return Reduce(W, H, W * 4, bits);
        }
        finally
        {
            if (old != IntPtr.Zero) SelectObject(mem, old);
            if (bmp != IntPtr.Zero) DeleteObject(bmp);
            if (mem != IntPtr.Zero) DeleteDC(mem);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public uint biSize; public int biWidth, biHeight; public ushort biPlanes, biBitCount;
        public uint biCompression, biSizeImage; public int biXPelsPerMeter, biYPelsPerMeter; public uint biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr dc, ref BITMAPINFOHEADER bi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr dc, int x, int y, IntPtr old);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();

    /// <summary>Averages of the whole frame and of its four edges (black letterbox bars left out).</summary>
    private static unsafe AmbientColors Reduce(int w, int h, int stride, IntPtr data)
    {
        Span<long> sum = stackalloc long[5 * 4]; // r, g, b, count per region: all, left, right, top, bottom
        sum.Clear();
        int stepX = Math.Max(1, w / 160), stepY = Math.Max(1, h / 90); // all pixels of the 64×36 sample
        int left = w * 18 / 100, right = w - left, top = h * 20 / 100, bottom = h - top;
        byte* p0 = (byte*)data;
        for (int y = 0; y < h; y += stepY)
        {
            byte* row = p0 + (long)y * stride;
            for (int x = 0; x < w; x += stepX)
            {
                byte* px = row + x * 4; // b, g, r, x
                int b = px[0], g = px[1], r = px[2];
                if (r + g + b < 30) continue; // black bars and very dark pixels say nothing about colour
                Add(sum, 0, r, g, b);
                if (x < left) Add(sum, 1, r, g, b);
                else if (x >= right) Add(sum, 2, r, g, b);
                if (y < top) Add(sum, 3, r, g, b);
                else if (y >= bottom) Add(sum, 4, r, g, b);
            }
        }
        long samples = (long)((w + stepX - 1) / stepX) * ((h + stepY - 1) / stepY);
        var avg = Vivid(Avg(sum, 0));
        double lit = samples == 0 ? 0 : (double)sum[3] / samples; // the share of the picture that is not black
        double luma = (0.2126 * avg.R + 0.7152 * avg.G + 0.0722 * avg.B) / 255.0;
        return new AmbientColors(avg, Vivid(Avg(sum, 1), avg), Vivid(Avg(sum, 2), avg), Vivid(Avg(sum, 3), avg), Vivid(Avg(sum, 4), avg),
            Math.Clamp(lit * (0.35 + luma), 0, 1));
    }

    private static void Add(Span<long> s, int region, int r, int g, int b)
    {
        int i = region * 4;
        s[i] += r; s[i + 1] += g; s[i + 2] += b; s[i + 3]++;
    }

    private static Color? Avg(Span<long> s, int region)
    {
        int i = region * 4;
        long n = s[i + 3];
        return n < 8 ? null : Color.FromRgb((byte)(s[i] / n), (byte)(s[i + 1] / n), (byte)(s[i + 2] / n));
    }

    /// <summary>A glow reads better a little more saturated, never washed out to white nor sunk to black.</summary>
    private static Color Vivid(Color? c, Color? fallback = null)
    {
        if (c is not { } col) return fallback ?? Colors.Black;
        double r = col.R / 255.0, g = col.G / 255.0, b = col.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b));
        double l = (max + min) / 2, s = 0, hue = 0;
        double d = max - min;
        if (d > 1e-6)
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            hue = max == r ? (g - b) / d + (g < b ? 6 : 0) : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
            hue /= 6;
        }
        s = Math.Min(1, s * 1.35 + 0.05);
        l = Math.Clamp(l, 0.22, 0.58);
        return FromHsl(hue, s, l);
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
        double Ch(double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p;
        }
        return Color.FromRgb((byte)(Ch(h + 1.0 / 3) * 255), (byte)(Ch(h) * 255), (byte)(Ch(h - 1.0 / 3) * 255));
    }
}
