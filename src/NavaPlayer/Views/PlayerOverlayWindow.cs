using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace NavaPlayer.Views;

/// <summary>
/// Borderless, per-pixel-transparent window glued over the video area of the main window. It hosts
/// the player UI (controls, Persian subtitles, side panel) above mpv's native video window, so WPF
/// only redraws when the UI itself changes — never once per video frame.
/// It never takes activation: keyboard shortcuts keep going to the main window.
/// </summary>
internal sealed class PlayerOverlayWindow : Window
{
    private readonly MainWindow _owner;
    private bool _keyboardMode;
    internal void FocusTransport()
    {
        if (!IsVisible) return;
        _keyboardMode = true;
        _owner.Player.RevealControls();
        Activate();
        _owner.Player.SeekBar.Focus();
    }
    private IntPtr _hwnd;
    private (int X, int Y, int W, int H) _placed;

    public PlayerOverlayWindow(MainWindow owner, FrameworkElement content)
    {
        _owner = owner;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Title = "Nava player overlay";
        FontFamily = owner.FontFamily;
        FontSize = owner.FontSize;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextOptions.GetTextFormattingMode(owner));
        AllowDrop = true;
        Content = content;
        Left = -32000;
        Top = -32000;
        Width = 16;
        Height = 16;

        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE);
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)((long)ex | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW));
        };
        // Buttons and sliders here must not take keyboard focus: that would activate this window and
        // pull the shortcuts away from the main window. (Mouse clicks work without focus.)
        PreviewGotKeyboardFocus += (_, e) => e.Handled = !_keyboardMode;
        Deactivated += (_, _) => _keyboardMode = false;
        // Clicking the video (e.g. coming back from another app) should make the player the active
        // window, so its keyboard shortcuts work — the overlay itself never activates.
        PreviewMouseDown += (_, _) => { if (!_owner.IsActive && !MainWindow.IsTestMode) _owner.Activate(); };
        // If something inside still gets keys, the shortcuts must keep working.
        PreviewKeyDown += (_, e) =>
        {
            if (_keyboardMode)
            {
                if (e.Key is Key.F6 or Key.Escape)
                {
                    _keyboardMode = false;
                    _owner.Activate();
                    e.Handled = true;
                    return;
                }
                if (e.Key is Key.Tab or Key.Space or Key.Enter or Key.Home or Key.End or Key.Left or Key.Right
                    or Key.Up or Key.Down or Key.PageDown or Key.PageUp) return;
            }
            _owner.HandleOverlayKey(e);
        };
        PreviewMouseUp += (_, _) =>
        {
            if (!_reactivateOwner) return;
            _reactivateOwner = false;
            Dispatcher.BeginInvoke(() => { if (!_owner.IsActive) _owner.Activate(); }, System.Windows.Threading.DispatcherPriority.Background);
        };
        DragEnter += (_, e) => _owner.OverlayDragEnter(e);
        DragOver += (_, e) => _owner.OverlayDragOver(e);
        DragLeave += (_, e) => _owner.OverlayDragLeave(e);
        Drop += (_, e) => _owner.OverlayDrop(e);
    }

    /// <summary>Covers the given screen rectangle (device pixels); hides when <paramref name="visible"/> is false.</summary>
    public void Place(int x, int y, int w, int h, bool visible)
    {
        if (!visible)
        {
            if (IsVisible) Hide();
            return;
        }
        if (!IsVisible) Show();
        if (_placed == (x, y, w, h)) return;
        _placed = (x, y, w, h);
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, Math.Max(1, w), Math.Max(1, h), SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// The overlay must sit directly above the main window. Windows normally keeps owned windows
    /// above their owner, but some repositioning (fullscreen, snapping) can put the owner on top —
    /// the controls would then be hidden and unclickable. Cheap to call on every layout update.
    /// </summary>
    public void KeepAboveOwner(IntPtr ownerHwnd)
    {
        if (_hwnd == IntPtr.Zero || ownerHwnd == IntPtr.Zero || !IsVisible) return;
        var above = GetWindow(ownerHwnd, GW_HWNDPREV);
        // Anything between the two is fine as long as it's one of ours (a dialog above the overlay).
        for (var w = above; w != IntPtr.Zero; w = GetWindow(w, GW_HWNDPREV))
        {
            if (w == _hwnd) return;
            if (GetWindow(w, GW_OWNER) != ownerHwnd) break;
        }
        SetWindowPos(_hwnd, above == IntPtr.Zero ? IntPtr.Zero : above, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private bool _reactivateOwner;

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        // Keep the main window active (title bar, keyboard) — the overlay is part of it visually.
        // Not in the middle of a click though: switching activation would cancel the button press.
        if (Mouse.LeftButton == MouseButtonState.Pressed || Mouse.RightButton == MouseButtonState.Pressed) _reactivateOwner = true;
        else Dispatcher.BeginInvoke(() => { if (!_owner.IsActive) _owner.Activate(); }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private const int GWL_EXSTYLE = -20;
    private const long WS_EX_NOACTIVATE = 0x08000000L, WS_EX_TOOLWINDOW = 0x80L;
    private const uint SWP_NOACTIVATE = 0x10, SWP_NOZORDER = 0x4, SWP_NOOWNERZORDER = 0x200, SWP_NOMOVE = 0x2, SWP_NOSIZE = 0x1;
    private const uint GW_HWNDPREV = 3, GW_OWNER = 4;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);
}
