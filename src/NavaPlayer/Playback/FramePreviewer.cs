using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// Seek-bar thumbnails for local files: a second, silent mpv instance that decodes the nearest
/// keyframe and renders it into memory with mpv's software render API. Requests are coalesced —
/// while one frame is being decoded only the newest hover position is kept.
/// In exact mode (the before/after comparison) it decodes the very frame asked for, in full quality
/// (precise seek, no decoder shortcuts, software decoding), up to 4K, with the player's own crop and
/// picture adjustments, and publishes it only once the seek has landed.
/// </summary>
public sealed unsafe class FramePreviewer : IDisposable
{
    private readonly IntPtr _mpv;
    private IntPtr _render;
    private readonly Thread _worker;
    private readonly AutoResetEvent _wake = new(false);
    private readonly object _gate = new();
    private readonly RenderUpdateFn _updateCb;
    private readonly RenderUpdateFn _wakeupCb;
    private volatile bool _disposed;
    private volatile bool _frameSignal;
    private readonly bool _exact;
    private bool _restarted;

    // latest request (guarded by _gate)
    private string? _reqFile;
    private double _reqTime = -1;
    private int _reqW, _reqH;
    private IReadOnlyDictionary<string, string>? _reqProps;

    // worker state
    private string? _loadedFile;
    private bool _awaiting;
    private double _awaitTime;
    private int _awaitW, _awaitH;
    private DateTime _awaitSince;
    private byte* _buffer;
    private nuint _bufferSize;

    /// <summary>(file, time, frame) — raised on the worker thread; the frame is frozen.</summary>
    public event Action<string, double, BitmapSource>? FrameReady;

    public FramePreviewer(bool exact = false)
    {
        _exact = exact;
        _mpv = mpv_create();
        if (_mpv == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");
        void O(string k, string v)
        {
            var kp = AllocUtf8(k); var vp = AllocUtf8(v);
            try { mpv_set_option_string(_mpv, (byte*)kp, (byte*)vp); }
            finally { Marshal.FreeHGlobal(kp); Marshal.FreeHGlobal(vp); }
        }
        O("config", "no");
        O("terminal", "no");
        O("vo", "libmpv");
        O("ao", "null");
        O("aid", "no");
        O("sid", "no");
        O("audio-display", "no");
        O("hwdec", exact ? "no" : "d3d11va-copy,no");
        O("pause", "yes");
        O("idle", "yes");
        O("keep-open", "always");
        O("hr-seek", exact ? "yes" : "no");
        O("cache", "no");
        O("demuxer-readahead-secs", "1");
        O("demuxer-max-bytes", exact ? "64MiB" : "8MiB");
        if (!exact)
        {
            O("vd-lavc-skiploopfilter", "all");
            O("vd-lavc-fast", "yes");
            O("sws-fast", "yes");
            O("zimg-fast", "yes");
        }
        else O("sws-scaler", "lanczos"); // the plain enlargement a viewer would get without the player's work
        O("vd-lavc-threads", "4");
        O("ytdl", "no");
        O("load-scripts", "no");
        O("osd-level", "0");
        O("input-default-bindings", "no");
        O("load-auto-profiles", "no");
        int r = mpv_initialize(_mpv);
        if (r < 0) { mpv_terminate_destroy(_mpv); throw new InvalidOperationException("preview mpv init: " + ErrorString(r)); }

        var api = AllocUtf8("sw");
        try
        {
            var p = stackalloc RenderParamItem[2];
            p[0] = new RenderParamItem(RenderParam.ApiType, api);
            p[1] = new RenderParamItem(RenderParam.Invalid, IntPtr.Zero);
            r = mpv_render_context_create(out _render, _mpv, p);
            if (r < 0) throw new InvalidOperationException("preview render context: " + ErrorString(r));
        }
        finally { Marshal.FreeHGlobal(api); }

        _updateCb = _ => { _frameSignal = true; _wake.Set(); };
        _wakeupCb = _ => _wake.Set();
        mpv_render_context_set_update_callback(_render, Marshal.GetFunctionPointerForDelegate(_updateCb), IntPtr.Zero);
        mpv_set_wakeup_callback(_mpv, Marshal.GetFunctionPointerForDelegate(_wakeupCb), IntPtr.Zero);

        _worker = new Thread(Loop) { IsBackground = true, Name = exact ? "compare-frame" : "seek-preview", Priority = exact ? ThreadPriority.Normal : ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>
    /// Ask for a frame of <paramref name="file"/> at <paramref name="time"/> rendered at w×h pixels;
    /// <paramref name="props"/> are mpv properties set first (crop, aspect, picture adjustments).
    /// </summary>
    public void Request(string file, double time, int w, int h, IReadOnlyDictionary<string, string>? props = null)
    {
        lock (_gate)
        {
            _reqFile = file;
            _reqTime = time;
            _reqW = Math.Clamp(w & ~1, 32, _exact ? 3840 : 1280);
            _reqH = Math.Clamp(h & ~1, 18, _exact ? 2160 : 720);
            _reqProps = props;
        }
        _wake.Set();
    }

    /// <summary>Forget the request in flight (the comparison was closed).</summary>
    public void Cancel()
    {
        lock (_gate) { _reqFile = null; _reqTime = -1; }
        _awaiting = false;
    }

    private void Loop()
    {
        while (!_disposed)
        {
            _wake.WaitOne(200);
            if (_disposed) break;
            try
            {
                DrainEvents();
                if (_frameSignal)
                {
                    _frameSignal = false;
                    ulong flags = mpv_render_context_update(_render);
                    // exact: a redraw of the old frame (a property changed) must not pass for the new one
                    if ((flags & RenderUpdateFrame) != 0 && _awaiting && (!_exact || _restarted)) RenderAndPublish();
                }
                if (_exact && _awaiting && _restarted) { mpv_render_context_update(_render); RenderAndPublish(); }
                if (_awaiting && DateTime.UtcNow - _awaitSince > TimeSpan.FromSeconds(_exact ? 20 : 4))
                {
                    if (_exact) Log.Warn("compare: the frame did not arrive in time");
                    _awaiting = false; // give up on this one
                }
                if (!_awaiting) StartNext();
            }
            catch (Exception ex)
            {
                Log.Warn("seek preview: " + ex.Message);
                _awaiting = false;
            }
        }
    }

    private void DrainEvents()
    {
        while (true)
        {
            var ev = mpv_wait_event(_mpv, 0);
            if (ev == null || ev->EventId == EventId.None) return;
            if (ev->EventId == EventId.PlaybackRestart && _awaiting) _restarted = true;
            if (ev->EventId == EventId.EndFile)
            {
                var ef = (EventEndFile*)ev->Data;
                if (ef != null && ef->Reason == EndFileReason.Error) { _awaiting = false; _loadedFile = null; }
            }
        }
    }

    private void StartNext()
    {
        string? file;
        double t;
        IReadOnlyDictionary<string, string>? props;
        lock (_gate)
        {
            if (_reqFile == null || _reqTime < 0) return;
            file = _reqFile;
            t = _reqTime;
            _awaitW = _reqW;
            _awaitH = _reqH;
            props = _reqProps;
            _reqTime = -1;
        }
        if (props != null)
            foreach (var (k, v) in props) SetProperty(k, v);
        _restarted = false;
        var ts = t.ToString(_exact ? "0.######" : "0.###", System.Globalization.CultureInfo.InvariantCulture);
        if (!string.Equals(file, _loadedFile, StringComparison.OrdinalIgnoreCase))
        {
            if (!File.Exists(file)) return;
            Command("loadfile", file, "replace", "-1", "start=" + ts);
            _loadedFile = file;
        }
        else
        {
            Command("seek", ts, _exact ? "absolute+exact" : "absolute+keyframes");
        }
        _awaiting = true;
        _awaitTime = t;
        _awaitSince = DateTime.UtcNow;
    }

    private void RenderAndPublish()
    {
        int w = _awaitW, h = _awaitH;
        nuint stride = (nuint)((w * 4 + 63) & ~63);
        nuint need = stride * (nuint)h;
        if (_buffer == null || _bufferSize < need)
        {
            if (_buffer != null) NativeMemory.AlignedFree(_buffer);
            _buffer = (byte*)NativeMemory.AlignedAlloc(need, 64);
            _bufferSize = need;
        }
        int* size = stackalloc int[2] { w, h };
        var fmt = AllocUtf8("bgr0");
        try
        {
            var p = stackalloc RenderParamItem[5];
            p[0] = new RenderParamItem(RenderParam.SwSize, (IntPtr)size);
            p[1] = new RenderParamItem(RenderParam.SwFormat, fmt);
            p[2] = new RenderParamItem(RenderParam.SwStride, (IntPtr)(&stride));
            p[3] = new RenderParamItem(RenderParam.SwPointer, (IntPtr)_buffer);
            p[4] = new RenderParamItem(RenderParam.Invalid, IntPtr.Zero);
            int r = mpv_render_context_render(_render, p);
            if (r < 0) { Log.Warn("seek preview render: " + ErrorString(r)); _awaiting = false; return; }
        }
        finally { Marshal.FreeHGlobal(fmt); }

        var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, (IntPtr)_buffer, (int)need, (int)stride);
        bmp.Freeze();
        _awaiting = false;
        FrameReady?.Invoke(_loadedFile ?? "", _awaitTime, bmp);
    }

    private void SetProperty(string name, string value)
    {
        var n = AllocUtf8(name); var v = AllocUtf8(value);
        try { mpv_set_property_string(_mpv, (byte*)n, (byte*)v); }
        finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(v); }
    }

    private int Command(params string[] args)
    {
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++) ptrs[i] = AllocUtf8(args[i]);
            fixed (IntPtr* pp = ptrs) return mpv_command(_mpv, pp);
        }
        finally
        {
            foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _wake.Set();
        _worker.Join(2000);
        mpv_render_context_set_update_callback(_render, IntPtr.Zero, IntPtr.Zero);
        mpv_set_wakeup_callback(_mpv, IntPtr.Zero, IntPtr.Zero);
        mpv_render_context_free(_render);
        mpv_terminate_destroy(_mpv);
        if (_buffer != null) NativeMemory.AlignedFree(_buffer);
        _buffer = null;
        _wake.Dispose();
    }
}
