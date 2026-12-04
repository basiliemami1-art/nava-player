using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// The restore network (ArtCNN, a few thousand lines of shader) takes Direct3D's shader compiler about
/// 30 seconds the first time; done inside the player the picture would stand still for that long. It is
/// built instead by a second, hidden mpv (its own window, never shown) on a small grey picture, into the
/// same shader cache the player reads: measured, the first real use then took 4 s instead of 34, at any
/// video or window size, hardware or software decoding. A marker in the cache says it was done for this
/// mpv build, this graphics card and driver and these shader files, so it runs once (again after an update).
/// On laptops with two graphics cards the hidden mpv is pinned to the card the player renders on, and its
/// own log must name that card, or the work does not count. The player then confirms it with the real
/// pass: if switching to the network still stalls playback, the marker is dropped (see Invalidate).
/// </summary>
internal static unsafe class NetWarmup
{
    private static readonly object Gate = new();
    private static Task<bool>? _running;
    private static string? _failedKey;

    private static string CacheDir => Path.Combine(AppPaths.CacheDir, "shaders");
    private static string Marker => Path.Combine(CacheDir, "nava-net-ready.txt");

    /// <summary>What the compiled shaders depend on: the mpv build, the card and the exact shader texts.</summary>
    internal static string Key(string adapter, IReadOnlyList<string> shaders)
    {
        // asked with every VSR decision: hashed again only when a file changed
        var stamp = adapter + "|" + string.Join("|", shaders.Select(f => { var i = new FileInfo(f); return i.Exists ? $"{f}:{i.Length}:{i.LastWriteTimeUtc.Ticks}" : f; }));
        lock (Gate) if (stamp == _lastStamp && _lastKey != null) return _lastKey;
        var key = ComputeKey(adapter, shaders);
        lock (Gate) { _lastStamp = stamp; _lastKey = key; }
        return key;
    }

    private static string? _lastStamp, _lastKey, _readyKey;

    private static string ComputeKey(string adapter, IReadOnlyList<string> shaders)
    {
        var sb = new StringBuilder(adapter).Append('|');
        try
        {
            var mpv = new FileInfo(Path.Combine(AppContext.BaseDirectory, "libmpv-2.dll"));
            if (mpv.Exists) sb.Append(mpv.Length).Append('-').Append(mpv.LastWriteTimeUtc.Ticks);
            using var sha = SHA256.Create();
            foreach (var s in shaders) sb.Append('|').Append(Convert.ToHexString(sha.ComputeHash(File.ReadAllBytes(s)))[..16]);
        }
        catch (Exception ex) { sb.Append("|?").Append(ex.GetType().Name); }
        return sb.ToString();
    }

    internal static bool IsReady(string key)
    {
        lock (Gate) if (_readyKey == key) return true;
        try
        {
            if (!File.Exists(Marker) || File.ReadAllText(Marker) != key) return false;
            lock (Gate) _readyKey = key;
            return true;
        }
        catch { return false; }
    }

    internal static bool IsRunning { get { lock (Gate) return _running is { IsCompleted: false }; } }

    /// <summary>True when it already failed for this key in this run (not tried again until the next start).</summary>
    internal static bool Failed(string key) { lock (Gate) return _failedKey == key; }

    /// <summary>The player's own pass did not find the network built (it stalled): build it again at the next start.</summary>
    internal static void Invalidate(string key)
    {
        lock (Gate) if (_readyKey == key) _readyKey = null;
        try { if (File.Exists(Marker) && File.ReadAllText(Marker) == key) File.Delete(Marker); }
        catch (Exception ex) { Log.Info("restore network: marker: " + ex.Message); }
    }

    /// <summary>The card mpv named in its log (null when it did not say).</summary>
    internal static string? LastDevice { get; private set; }

    /// <summary>Whether the card mpv reported is the one asked for (names as DXGI and mpv give them).</summary>
    internal static bool SameDevice(string wanted, string? reported) =>
        wanted.Length == 0 || (reported != null && reported.Trim().Equals(wanted.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Builds the shaders in the background on <paramref name="adapter"/>; the task says whether they are ready.</summary>
    internal static Task<bool> Start(string key, IReadOnlyList<string> shaders, string adapter)
    {
        lock (Gate)
        {
            if (_running is { IsCompleted: false }) return _running;
            if (_failedKey == key) return Task.FromResult(false);
            var t = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var thread = new Thread(() =>
            {
                bool ok = false;
                try { ok = Run(shaders, adapter); }
                catch (Exception ex) { Log.Info("restore network: preparation failed: " + ex.Message); }
                if (ok)
                {
                    try { File.WriteAllText(Marker, key); } catch (Exception ex) { Log.Info("restore network: marker: " + ex.Message); }
                    lock (Gate) _readyKey = key;
                }
                else lock (Gate) _failedKey = key;
                t.TrySetResult(ok);
            }) { IsBackground = true, Name = "restore network preparation", Priority = ThreadPriority.BelowNormal };
            thread.Start();
            return _running = t.Task;
        }
    }

    // ------------------------------------------------------------ the hidden mpv

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowExW(int exStyle, string cls, string name, uint style, int x, int y, int w, int h,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int GetMessageW(out Msg msg, IntPtr hwnd, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Msg msg);
    [DllImport("user32.dll")] private static extern IntPtr DispatchMessageW(ref Msg msg);
    [DllImport("user32.dll")] private static extern bool PostThreadMessageW(uint thread, uint msg, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [StructLayout(LayoutKind.Sequential)] private struct Msg { public IntPtr Hwnd; public uint Message; public IntPtr W, L; public uint Time; public int X, Y; }

    private const int WsExToolWindow = 0x80, WsExNoActivate = 0x08000000;
    private const uint WsPopup = 0x80000000; // and not WS_VISIBLE: the window is never shown
    private const uint WmQuit = 0x0012;

    /// <summary>
    /// The hidden window lives on a thread of its own that only pumps its messages: mpv's video window is
    /// created inside it from mpv's thread, and Windows sends the parent messages while that happens, so
    /// the parent's thread must never be the one waiting on mpv.
    /// </summary>
    private sealed class HiddenWindow : IDisposable
    {
        public IntPtr Hwnd;
        private uint _thread;
        public HiddenWindow(int w, int h)
        {
            using var ready = new ManualResetEventSlim();
            var t = new Thread(() =>
            {
                _thread = GetCurrentThreadId();
                Hwnd = CreateWindowExW(WsExToolWindow | WsExNoActivate, "STATIC", "nava-net-warmup", WsPopup, 0, 0, w, h,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                ready.Set();
                if (Hwnd == IntPtr.Zero) return;
                while (GetMessageW(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessageW(ref m); }
                DestroyWindow(Hwnd);
            }) { IsBackground = true, Name = "restore network window" };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.Wait();
        }
        public void Dispose() { if (_thread != 0) PostThreadMessageW(_thread, WmQuit, IntPtr.Zero, IntPtr.Zero); }
    }

    private static bool Run(IReadOnlyList<string> shaders, string adapter)
    {
        LastDevice = null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        // the network only runs when the output is over 1.3× its input: a 96×54 picture in a 320×180 window
        using var window = new HiddenWindow(320, 180);
        var hwnd = window.Hwnd;
        if (hwnd == IntPtr.Zero) { Log.Info("restore network: no window for the preparation"); return false; }
        var h = mpv_create();
        if (h == IntPtr.Zero) return false;
        string shot = Path.Combine(Path.GetTempPath(), $"nava-net-warmup-{Environment.ProcessId}.png");
        try
        {
            void O(string k, string v)
            {
                var kp = AllocUtf8(k); var vp = AllocUtf8(v);
                try { mpv_set_option_string(h, (byte*)kp, (byte*)vp); } finally { Marshal.FreeHGlobal(kp); Marshal.FreeHGlobal(vp); }
            }
            O("config", "no"); O("terminal", "no"); O("load-scripts", "no"); O("ytdl", "no"); O("input-default-bindings", "no");
            O("load-auto-profiles", "no"); O("osd-level", "0");
            O("wid", hwnd.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture));
            O("vo", "gpu-next"); O("gpu-api", "d3d11"); O("hwdec", "no"); O("force-window", "yes");
            // the card the player renders on (DXGI adapter 0), not whichever one this instance would pick
            if (adapter.Length > 0) O("d3d11-adapter", adapter);
            O("ao", "null"); O("aid", "no"); O("sid", "no"); O("pause", "yes"); O("keep-open", "yes"); O("idle", "yes");
            O("gpu-shader-cache-dir", AppPaths.Ensure(CacheDir));
            O("glsl-shaders", string.Join(";", shaders));
            int init = mpv_initialize(h);
            if (init < 0) { Log.Info("restore network: mpv did not start: " + ErrorString(init)); return false; }
            var lvl = AllocUtf8("v"); // the renderer names its card at this level
            try { mpv_request_log_messages(h, (byte*)lvl); } finally { Marshal.FreeHGlobal(lvl); }
            // 8-bit and 10-bit pictures: the texture format may change the compiled code (a cached one takes <1 s)
            foreach (var fmt in new[] { "yuv420p", "yuv420p10le" })
            {
                if (!Command(h, "loadfile", $"av://lavfi:color=c=gray:size=96x54:rate=1,format={fmt}")) return false;
                // the first frame is drawn on loading: the compiling may already happen here
                if (!WaitFor(h, EventId.PlaybackRestart, TimeSpan.FromMinutes(4))) { Log.Info("restore network: the test picture did not load"); return false; }
                bool done = false;
                for (int i = 0; i < 3 && !done; i++)
                {
                    // renders one frame through every pass and waits for it: the compiling happens here
                    done = Command(h, "screenshot-to-file", shot, "window");
                    if (!done) WaitFor(h, EventId.None, TimeSpan.FromMilliseconds(500));
                }
                if (!done) { Log.Info("restore network: the test frame was not rendered"); return false; }
            }
            WaitFor(h, EventId.None, TimeSpan.FromMilliseconds(200)); // the last log lines
            if (!SameDevice(adapter, LastDevice))
            {
                Log.Info($"restore network: built on '{LastDevice ?? "?"}', not on the player's card '{adapter}'; not used");
                return false;
            }
            Log.Info($"restore network: prepared on {LastDevice ?? adapter} in {sw.Elapsed.TotalSeconds:0.0} s");
            return true;
        }
        finally
        {
            mpv_terminate_destroy(h); // writes the compiled shaders to the cache
            try { File.Delete(shot); } catch { }
        }
    }

    private static bool Command(IntPtr h, params string[] parts)
    {
        var args = new IntPtr[parts.Length + 1];
        for (int i = 0; i < parts.Length; i++) args[i] = AllocUtf8(parts[i]);
        try { fixed (IntPtr* p = args) return mpv_command(h, p) >= 0; }
        finally { foreach (var a in args) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }
    }

    /// <summary>Waits for an event (or just lets time pass with <see cref="EventId.None"/>).</summary>
    private static bool WaitFor(IntPtr h, EventId id, TimeSpan limit)
    {
        var end = DateTime.UtcNow + limit;
        while (DateTime.UtcNow < end)
        {
            var ev = mpv_wait_event(h, 0.05);
            if (ev->EventId == EventId.Shutdown) return false;
            if (ev->EventId == EventId.LogMessage && ev->Data != IntPtr.Zero)
            {
                var m = (EventLogMessage*)ev->Data;
                var text = FromUtf8(m->Text) ?? "";
                // "[vo/gpu-next/d3d11] Device Name: NVIDIA GeForce RTX 4070 Laptop GPU"
                if (text.StartsWith("Device Name:", StringComparison.Ordinal) && (FromUtf8(m->Prefix) ?? "").Contains("d3d11"))
                    LastDevice = text["Device Name:".Length..].Trim();
                continue;
            }
            if (id != EventId.None && ev->EventId == id) return true;
            // the next test picture ends the one before (reason: stop); only a failed load ends the wait
            if (ev->EventId == EventId.EndFile && id != EventId.None && ev->Data != IntPtr.Zero && *(int*)ev->Data == (int)EndFileReason.Error) return false;
        }
        return id == EventId.None;
    }
}
