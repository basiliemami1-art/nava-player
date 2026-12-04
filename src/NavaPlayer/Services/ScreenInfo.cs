using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using NavaPlayer.Interop;

namespace NavaPlayer.Services;

/// <summary>
/// The screen the player is on, in real pixels: the app is per-monitor DPI aware, so a 4K panel at
/// 300 % scaling still reports 3840×2160, and "the best quality for this screen" is 4K video there.
/// </summary>
public static class ScreenInfo
{
    private static int _last = 1080;

    /// <summary>The highest video height to fetch: the viewer's choice, or on "auto" the one that fills the screen.</summary>
    public static int PreferredVideoHeight()
    {
        int chosen = SettingsService.Current.YouTubeMaxHeight;
        return chosen > 0 ? chosen : ScreenVideoHeight();
    }

    /// <summary>2160 on a 4K screen, 1440 on a 2K one, 1080 on Full HD (the last answer off the UI thread).</summary>
    public static int ScreenVideoHeight()
    {
        try
        {
            var app = Application.Current;
            if (app != null && app.Dispatcher.CheckAccess() && app.MainWindow is { } win)
            {
                var hwnd = new WindowInteropHelper(win).Handle;
                var mi = new Win32.MONITORINFO { cbSize = Marshal.SizeOf<Win32.MONITORINFO>() };
                if (hwnd != IntPtr.Zero && Win32.GetMonitorInfo(Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST), ref mi))
                {
                    int w = mi.rcMonitor.Right - mi.rcMonitor.Left, h = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                    // the 16:9 picture that fills it (a portrait or ultrawide screen too)
                    double fill = Math.Max(Math.Min(w, h), Math.Max(w, h) * 9.0 / 16);
                    _last = fill >= 4000 ? 4320 : fill >= 1900 ? 2160 : fill >= 1300 ? 1440 : fill >= 850 ? 1080 : 720;
                }
            }
        }
        catch (Exception ex) { Log.Info("screen size unknown: " + ex.Message); }
        return _last;
    }

    /// <summary>"4K", "2K", "۱۰۸۰p".</summary>
    public static string Label(int height) => height switch
    {
        4320 => "8K",
        2160 => "4K",
        1440 => "2K",
        _ => Fa.AlwaysDigits(height + "p"),
    };
}
