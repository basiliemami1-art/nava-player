using System.Runtime.InteropServices;

namespace NavaPlayer.Interop;

/// <summary>
/// A plain Win32 child window that mpv renders into with its own Direct3D 11 swap chain
/// (<c>--wid</c>). Frames go straight to the desktop compositor — the same path VLC and
/// mpv.exe use — instead of being copied into WPF's composition every frame.
/// The WPF player UI floats above it in <see cref="Views.PlayerOverlayWindow"/>.
/// </summary>
internal sealed class NativeVideoHost : IDisposable
{
    private const string ClassName = "NavaVideoHost";
    private static WndProc? _wndProc; // kept alive for the lifetime of the class registration
    private static bool _registered;

    private Rect32 _placed;
    private bool _visible;
    private int _cornerRadius = -1;
    private bool _allCorners;

    public IntPtr Handle { get; }

    public NativeVideoHost(IntPtr parent)
    {
        var hInstance = GetModuleHandle(null);
        if (!_registered)
        {
            _wndProc = HostProc;
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                style = CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
                hInstance = hInstance,
                hbrBackground = GetStockObject(BLACK_BRUSH),
                lpszClassName = ClassName,
            };
            if (RegisterClassEx(ref wc) == 0) throw new InvalidOperationException("RegisterClassEx failed: " + Marshal.GetLastWin32Error());
            _registered = true;
        }
        Handle = CreateWindowEx(WS_EX_NOPARENTNOTIFY | WS_EX_NOINHERITLAYOUT, ClassName, "Nava video", WS_CHILD | WS_CLIPSIBLINGS | WS_CLIPCHILDREN,
            0, 0, 16, 16, parent, IntPtr.Zero, hInstance, IntPtr.Zero);
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("CreateWindowEx failed: " + Marshal.GetLastWin32Error());
        // The main window is mirrored (right-to-left UI); the video itself must never be.
        var ex = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYOUTRTL) != 0) SetWindowLongPtr(Handle, GWL_EXSTYLE, (IntPtr)(ex & ~WS_EX_LAYOUTRTL));
    }

    /// <summary>
    /// Moves/shows the video (device pixels, relative to the parent's client area). A corner radius
    /// rounds the top corners (mini player) or, with <paramref name="allCorners"/>, all four (the
    /// player page inside its rounded frame).
    /// </summary>
    public void Place(int x, int y, int w, int h, bool visible, int cornerRadius = 0, bool allCorners = false)
    {
        var r = new Rect32(x, y, Math.Max(1, w), Math.Max(1, h));
        if (visible == _visible && r.Equals(_placed) && cornerRadius == _cornerRadius && allCorners == _allCorners) return;
        _placed = r;
        _visible = visible;
        uint flags = SWP_NOACTIVATE | (visible ? SWP_SHOWWINDOW : SWP_HIDEWINDOW);
        SetWindowPos(Handle, HWND_TOP, r.X, r.Y, r.W, r.H, flags);
        if (cornerRadius != _cornerRadius || allCorners != _allCorners || visible)
        {
            _cornerRadius = cornerRadius;
            _allCorners = allCorners;
            // The region is owned by the window afterwards.
            int d = cornerRadius * 2;
            var rgn = cornerRadius <= 0 ? IntPtr.Zero
                : allCorners ? CreateRoundRectRgn(0, 0, r.W + 1, r.H + 1, d, d)
                : CreateRoundRectRgn(0, 0, r.W + 1, r.H + d, d, d);
            SetWindowRgn(Handle, rgn, true);
        }
    }

    public bool IsShown => _visible;

    /// <summary>Reparents the native child window seamlessly (e.g. between MainWindow and FloatingPipWindow).</summary>
    public void SetParentWindow(IntPtr newParent)
    {
        if (Handle == IntPtr.Zero || newParent == IntPtr.Zero) return;
        SetParent(Handle, newParent);
        var ex = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        if ((ex & WS_EX_LAYOUTRTL) != 0) SetWindowLongPtr(Handle, GWL_EXSTYLE, (IntPtr)(ex & ~WS_EX_LAYOUTRTL));
        _placed = default;
        _cornerRadius = -1;
    }

    private static IntPtr HostProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_ERASEBKGND)
        {
            // Black until mpv's swap chain covers it.
            GetClientRect(hwnd, out var rc);
            FillRect(wParam, ref rc, GetStockObject(BLACK_BRUSH));
            return (IntPtr)1;
        }
        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    /// <summary>A window's inside, in screen pixels.</summary>
    internal static (double W, double H) ClientSize(IntPtr hwnd) =>
        hwnd != IntPtr.Zero && GetClientRect(hwnd, out var rc) ? (rc.Right - rc.Left, rc.Bottom - rc.Top) : (0, 0);

    public void Dispose()
    {
        if (Handle != IntPtr.Zero) DestroyWindow(Handle);
    }

    private readonly record struct Rect32(int X, int Y, int W, int H);

    // ------------------------------------------------------------------ Win32

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private const uint CS_HREDRAW = 0x2, CS_VREDRAW = 0x1;
    private const uint WS_CHILD = 0x40000000, WS_CLIPSIBLINGS = 0x04000000, WS_CLIPCHILDREN = 0x02000000;
    private const uint WS_EX_NOPARENTNOTIFY = 0x4, WS_EX_NOINHERITLAYOUT = 0x00100000;
    private const long WS_EX_LAYOUTRTL = 0x00400000L;
    private const int GWL_EXSTYLE = -20;
    private const uint SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_HIDEWINDOW = 0x80;
    private const uint WM_ERASEBKGND = 0x14;
    private const int BLACK_BRUSH = 4;
    private static readonly IntPtr HWND_TOP = IntPtr.Zero;

    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)] private static extern ushort RegisterClassEx(ref WNDCLASSEX wc);
    [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(uint exStyle, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr hInstance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern IntPtr DefWindowProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(IntPtr hwnd, IntPtr rgn, bool redraw);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hwnd, out RECT rc);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr hdc, ref RECT rc, IntPtr brush);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int obj);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int w, int h);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
}
