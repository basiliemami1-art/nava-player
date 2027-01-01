using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using NavaPlayer.Views;

namespace NavaPlayer;

/// <summary>The film in a small window above every other program (Ctrl+M).</summary>
public partial class MainWindow
{
    private FloatingPipWindow? _pip;
    private DispatcherTimer? _pipIdle;

    internal FloatingPipWindow? Pip => _pip;
    public bool PipOpen => _pip != null;

    public void TogglePip()
    {
        if (_pip != null) ExitPip(activateMain: true);
        else EnterPip();
    }

    /// <summary>Hands the picture to the small window; the main window steps aside to the taskbar.</summary>
    public void EnterPip()
    {
        if (_pip != null) return;
        if (!Vm.HasMedia)
        {
            Vm.ShowMessage(Controls.Glyphs.SmallWindow, L.T("اول چیزی را پخش کنید، بعد پنجرهٔ کوچک را باز کنید", "Play something first, then open the small window"));
            return;
        }
        if (_fullscreen) ToggleFullscreen();
        Vm.CloseCompare();
        Player.CloseDrawer();
        try
        {
            var pip = new FloatingPipWindow(this, _videoHost);
            _pip = pip;
            pip.Closed += (_, _) => OnPipClosed(pip);
            pip.Show();
        }
        catch (Exception ex)
        {
            // the picture must never be lost with a window that could not open
            Log.Error("small window", ex);
            var failed = _pip;
            _pip = null;
            try { failed?.Close(); } catch (InvalidOperationException) { }
            GiveVideoBack();
            Vm.ShowMessage(Controls.Glyphs.Warning, L.T("پنجرهٔ کوچک باز نشد", "The small window couldn't open"));
            return;
        }
        Player.OnPipChanged(true);
        UpdateMiniPlayer();
        SyncVideoLayers();
        _pipIdle ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, OnPipIdle, Dispatcher);
        _pipNothing = 0;
        _pipIdle.Start();
        Log.Info("small window: open");
        if (!IsTestMode) WindowState = WindowState.Minimized;
    }

    /// <summary>
    /// Closes the small window. The picture goes back to the main window; with <paramref name="activateMain"/>
    /// that window comes to the front, otherwise a film nobody can see any more is paused.
    /// </summary>
    public void ExitPip(bool activateMain)
    {
        if (_pip is not { } pip) return;
        bool hidden = WindowState == WindowState.Minimized || !IsVisible;
        pip.Close(); // OnPipClosed does the rest
        if (activateMain)
        {
            if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
            ShowPage("player");
            if (!IsTestMode) Activate();
        }
        else if (hidden && Vm.HasMedia && !Vm.IsPaused) Vm.PlayPause();
    }

    private void OnPipClosed(FloatingPipWindow pip)
    {
        if (_pip != pip) return;
        _pip = null;
        _pipIdle?.Stop();
        GiveVideoBack();
        Log.Info("small window: closed");
    }

    private void GiveVideoBack()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;
        _videoHost.SetParentWindow(hwnd);
        Player.OnPipChanged(false);
        UpdateMiniPlayer();
        SyncVideoLayers();
        Dispatcher.BeginInvoke(SyncVideoLayers, DispatcherPriority.Loaded);
    }

    private int _pipNothing;

    /// <summary>When playback has ended and nothing follows, an empty small window has no use.</summary>
    private void OnPipIdle(object? sender, EventArgs e)
    {
        bool nothing = !Vm.HasMedia && !Vm.IsResolving && !Vm.IsReconnecting && string.IsNullOrEmpty(Vm.ErrorText);
        _pipNothing = nothing ? _pipNothing + 1 : 0;
        if (_pipNothing >= 3) ExitPip(activateMain: false);
    }
}
