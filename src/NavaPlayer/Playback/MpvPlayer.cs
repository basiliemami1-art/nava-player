using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using NavaPlayer.Interop;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// Thread-safe wrapper around one libmpv instance. All events are raised on the
/// UI dispatcher; property changes are coalesced so a fast-changing property
/// (time-pos, cache) costs at most one dispatcher hop per frame.
/// </summary>
public sealed unsafe class MpvPlayer : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly Thread _eventThread;
    private readonly Dictionary<ulong, string> _observed = new();
    private Dictionary<string, object?> _pendingProps = new();
    private readonly object _pendingLock = new();
    private bool _flushScheduled;
    private ulong _nextObserveId = 1;
    private volatile bool _disposed;

    // A frame read or property query may outlive the window. Pin the native client for
    // the entire call (including event data and node readers), never across a UI wait.
    private readonly object _lifetime = new();
    private readonly IntPtr _handle;
    private int _references = 1; // owner's reference
    public IntPtr Handle => _disposed ? IntPtr.Zero : _handle;

    private readonly ref struct ClientLease(MpvPlayer? owner)
    {
        internal IntPtr Pointer => owner?._handle ?? IntPtr.Zero;
        public void Dispose() => owner?.Release();
    }

    private ClientLease Acquire()
    {
        lock (_lifetime)
        {
            if (_disposed) return default;
            _references++;
            return new(this);
        }
    }

    private void Release()
    {
        lock (_lifetime)
        {
            if (--_references != 0) return;
        }
        mpv_terminate_destroy(_handle);
    }

    /// <summary>Property name, new value (bool/long/double/string or null when unavailable).</summary>
    public event Action<string, object?>? PropertyChanged;
    public event Action? FileLoaded;
    public event Action? StartFile;
    public event Action<EndFileReason, int>? EndFile;
    public event Action? PlaybackRestart;
    public event Action? VideoReconfig;
    public event Action<string[]>? ClientMessage;
    public event Action<string, string, string>? LogMessage;
    public event Action? Shutdown;

    public MpvPlayer(Dispatcher dispatcher)
    {
        _dispatcher = dispatcher;
        _handle = mpv_create();
        if (Handle == IntPtr.Zero) throw new InvalidOperationException("mpv_create failed");
        _eventThread = new Thread(EventLoop) { IsBackground = true, Name = "mpv-events" };
    }

    public void SetOption(string name, string value)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return;
        var n = AllocUtf8(name); var v = AllocUtf8(value);
        try
        {
            int r = mpv_set_option_string(handle, (byte*)n, (byte*)v);
            if (r < 0) Services.Log.Warn($"mpv option {name}={value} failed: {ErrorString(r)}");
        }
        finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(v); }
    }

    public void Initialize()
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) throw new ObjectDisposedException(nameof(MpvPlayer));
        int r = mpv_initialize(handle);
        if (r < 0) throw new InvalidOperationException("mpv_initialize failed: " + ErrorString(r));
        var lvl = AllocUtf8("warn");
        try { mpv_request_log_messages(handle, (byte*)lvl); } finally { Marshal.FreeHGlobal(lvl); }
        _eventThread.Start();
    }

    // ------------------------------------------------------------ commands

    private int _loadGeneration;
    internal void BeginSelection() => Interlocked.Increment(ref _loadGeneration);

    // Ignore completion callbacks still in the dispatcher when the user selects a new file.
    private void PostForSelection(Action action)
    {
        int generation = Volatile.Read(ref _loadGeneration);
        Post(() => { if (generation == Volatile.Read(ref _loadGeneration)) action(); });
    }

    public int Command(params string[] args) => RunCommand(args, async: false);

    public void CommandAsync(params string[] args) => RunCommand(args, async: true);

    /// <summary>
    /// The frame on screen as raw pixels ("screenshot-raw video": bgr0, the video's own size),
    /// handed to <paramref name="read"/> before mpv frees it. Null when there is no picture.
    /// Blocks while mpv renders and reads the frame back: call it off the UI thread.
    /// </summary>
    public T? ReadFrame<T>(Func<int, int, int, IntPtr, T> read, bool window = false) where T : struct
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return null;
        var args = new[] { AllocUtf8("screenshot-raw"), AllocUtf8(window ? "window" : "video"), IntPtr.Zero };
        try
        {
            MpvNode result = default;
            fixed (IntPtr* p = args)
            {
                if (mpv_command_ret(handle, p, &result) < 0) return null;
            }
            try
            {
                if (result.Format != Format.NodeMap) return null;
                var list = (MpvNodeList*)result.U;
                long w = 0, h = 0, stride = 0;
                IntPtr data = IntPtr.Zero;
                string? fmt = null;
                for (int i = 0; i < list->Num; i++)
                {
                    var key = FromUtf8(list->Keys[i]);
                    var v = list->Values[i];
                    switch (key)
                    {
                        case "w": w = (long)v.U; break;
                        case "h": h = (long)v.U; break;
                        case "stride": stride = (long)v.U; break;
                        case "format": fmt = FromUtf8(v.U); break;
                        case "data" when v.Format == Format.ByteArray: data = ((MpvByteArray*)v.U)->Data; break;
                    }
                }
                if (w <= 0 || h <= 0 || data == IntPtr.Zero || fmt is not ("bgr0" or "bgra")) return null;
                return read((int)w, (int)h, (int)stride, data);
            }
            finally { mpv_free_node_contents(&result); }
        }
        finally
        {
            foreach (var p in args) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    private int RunCommand(string[] args, bool async)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return -1;
        var ptrs = new IntPtr[args.Length + 1];
        try
        {
            for (int i = 0; i < args.Length; i++) ptrs[i] = AllocUtf8(args[i]);
            fixed (IntPtr* p = ptrs)
            {
                int r = async ? mpv_command_async(handle, 0, p) : mpv_command(handle, p);
                if (r < 0) Debug.WriteLine($"mpv command [{args.FirstOrDefault()}] failed: {ErrorString(r)}");
                return r;
            }
        }
        finally
        {
            foreach (var p in ptrs) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }

    // ---------------------------------------------------------- properties

    /// <summary>Sets a property; false when mpv refused it (unknown property, bad value, track already used).</summary>
    public bool SetString(string name, string value)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return false;
        if (_together is { } waiting && waiting.Thread == Environment.CurrentManagedThreadId)
        {
            waiting.Add(name, value);
            return true;
        }
        var n = AllocUtf8(name); var v = AllocUtf8(value);
        try
        {
            int r = mpv_set_property_string(handle, (byte*)n, (byte*)v);
            if (r < 0) Debug.WriteLine($"mpv set {name} failed: {ErrorString(r)}");
            return r >= 0;
        }
        finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(v); }
    }

    private Batch? _together;

    /// <summary>
    /// What this thread sets until the scope ends reaches mpv in one step. Set one after the other, mpv may draw a frame
    /// between two of them and builds the whole shader chain for each half-finished state: up to a second apiece.
    /// </summary>
    public IDisposable? Together() => _together != null ? null : _together = new Batch(this);

    private sealed class Batch(MpvPlayer player) : IDisposable
    {
        public readonly int Thread = Environment.CurrentManagedThreadId;
        private readonly List<(string Name, string Value)> _set = new();

        public void Add(string name, string value)
        {
            _set.RemoveAll(s => s.Name == name); // the last word counts
            _set.Add((name, value));
        }

        public void Dispose()
        {
            player._together = null;
            if (_set.Count == 0) return;
            if (_set.Count > 1 && player.RunText(CommandText(_set))) return;
            foreach (var (name, value) in _set) player.SetString(name, value);
        }
    }

    /// <summary>One line of input.conf commands. "raw" keeps mpv from reading ${…} in a folder name.</summary>
    internal static string CommandText(IEnumerable<(string Name, string Value)> set) =>
        string.Join("; ", set.Select(s => $"raw no-osd set {s.Name} \"{s.Value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\""));

    private bool RunText(string text)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return true;
        var p = AllocUtf8(text);
        try
        {
            int r = mpv_command_string(handle, (byte*)p);
            if (r < 0) Services.Log.Warn("mpv refused a group of settings: " + ErrorString(r));
            return r >= 0;
        }
        finally { Marshal.FreeHGlobal(p); }
    }

    public void SetFlag(string name, bool value) => SetString(name, value ? "yes" : "no");
    public void SetDouble(string name, double value) => SetString(name, value.ToString("R", CultureInfo.InvariantCulture));
    public void SetLong(string name, long value) => SetString(name, value.ToString(CultureInfo.InvariantCulture));

    public string? GetString(string name)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return null;
        var n = AllocUtf8(name);
        try
        {
            var p = mpv_get_property_string(handle, (byte*)n);
            if (p == IntPtr.Zero) return null;
            try { return FromUtf8(p); } finally { mpv_free(p); }
        }
        finally { Marshal.FreeHGlobal(n); }
    }

    public double? GetDouble(string name)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return null;
        var n = AllocUtf8(name);
        try
        {
            double v;
            return mpv_get_property(handle, (byte*)n, Format.Double, &v) >= 0 ? v : null;
        }
        finally { Marshal.FreeHGlobal(n); }
    }

    public long? GetLong(string name)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return null;
        var n = AllocUtf8(name);
        try
        {
            long v;
            return mpv_get_property(handle, (byte*)n, Format.Int64, &v) >= 0 ? v : null;
        }
        finally { Marshal.FreeHGlobal(n); }
    }

    public bool? GetFlag(string name)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return null;
        var n = AllocUtf8(name);
        try
        {
            int v;
            return mpv_get_property(handle, (byte*)n, Format.Flag, &v) >= 0 ? v != 0 : null;
        }
        finally { Marshal.FreeHGlobal(n); }
    }

    /// <summary>
    /// The fresh-frame render passes: each one's description and its recent GPU times (ns, oldest first;
    /// libmpv keeps a short history). Null when mpv's timers are unavailable. Reading the node once also
    /// avoids mixing passes from two render configurations.
    /// </summary>
    internal List<(string Desc, IReadOnlyList<long> Samples)>? FreshRenderPasses()
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return null;
        var name = AllocUtf8("vo-passes");
        try
        {
            MpvNode node = default;
            if (mpv_get_property(handle, (byte*)name, Format.Node, &node) < 0) return null;
            try
            {
                if (node.Format != Format.NodeMap) return null;
                var types = (MpvNodeList*)node.U;
                MpvNodeList* passes = null;
                for (int i = 0; i < types->Num; i++)
                    if (types->Values[i].Format == Format.NodeArray && FromUtf8(types->Keys[i]) == "fresh")
                        passes = (MpvNodeList*)types->Values[i].U;
                if (passes == null) return null;
                var result = new List<(string, IReadOnlyList<long>)>(passes->Num);
                for (int i = 0; i < passes->Num; i++)
                {
                    var pass = passes->Values[i];
                    if (pass.Format != Format.NodeMap) continue;
                    var fields = (MpvNodeList*)pass.U;
                    string desc = "";
                    long last = 0;
                    List<long>? samples = null;
                    for (int j = 0; j < fields->Num; j++)
                    {
                        var key = FromUtf8(fields->Keys[j]);
                        var v = fields->Values[j];
                        if (key == "desc" && v.Format == Format.String) desc = FromUtf8(v.U) ?? "";
                        else if (key == "last" && v.Format == Format.Int64) last = (long)v.U;
                        else if (key == "samples" && v.Format == Format.NodeArray)
                        {
                            var list = (MpvNodeList*)v.U;
                            samples = new List<long>(list->Num);
                            for (int k = 0; k < list->Num; k++)
                                if (list->Values[k].Format == Format.Int64) samples.Add((long)list->Values[k].U);
                        }
                    }
                    if (samples == null || samples.Count == 0) samples = new List<long> { last };
                    result.Add((desc, samples));
                }
                return result.Count > 0 ? result : null;
            }
            finally { mpv_free_node_contents(&node); }
        }
        finally { Marshal.FreeHGlobal(name); }
    }

    public void Observe(string name, Format format)
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return;
        ulong id;
        lock (_observed) _observed[id = _nextObserveId++] = name;
        var n = AllocUtf8(name);
        try { mpv_observe_property(handle, id, (byte*)n, format); }
        finally { Marshal.FreeHGlobal(n); }
    }

    // --------------------------------------------------------- event loop

    private void EventLoop()
    {
        using var client = Acquire();
        var handle = client.Pointer;
        if (handle == IntPtr.Zero) return;
        while (!_disposed)
        {
            Event* ev = mpv_wait_event(handle, -1);
            if (ev == null) continue;
            // Never fold properties of a new stream into a dispatcher batch queued
            // before its StartFile, or a post-seek update into the old position.
            if (ev->EventId is EventId.StartFile or EventId.EndFile or EventId.FileLoaded or EventId.PlaybackRestart)
            {
                lock (_pendingLock)
                {
                    if (_flushScheduled) _pendingProps = new();
                    _flushScheduled = false;
                }
            }
            switch (ev->EventId)
            {
                case EventId.None:
                    break;
                case EventId.Shutdown:
                    Post(() => Shutdown?.Invoke());
                    return;
                case EventId.PropertyChange:
                    HandleProperty(ev);
                    break;
                case EventId.FileLoaded:
                    PostForSelection(() => FileLoaded?.Invoke());
                    break;
                case EventId.StartFile:
                    PostForSelection(() => StartFile?.Invoke());
                    break;
                case EventId.EndFile:
                    {
                        var ef = (EventEndFile*)ev->Data;
                        var reason = ef->Reason; var err = ef->Error;
                        PostForSelection(() => EndFile?.Invoke(reason, err));
                        break;
                    }
                case EventId.PlaybackRestart:
                    PostForSelection(() => PlaybackRestart?.Invoke());
                    break;
                case EventId.VideoReconfig:
                    Post(() => VideoReconfig?.Invoke());
                    break;
                case EventId.ClientMessage:
                    {
                        var cm = (EventClientMessage*)ev->Data;
                        var args = new string[cm->NumArgs];
                        for (int i = 0; i < cm->NumArgs; i++)
                            args[i] = FromUtf8(((IntPtr*)cm->Args)[i]) ?? "";
                        Post(() => ClientMessage?.Invoke(args));
                        break;
                    }
                case EventId.LogMessage:
                    {
                        var lm = (EventLogMessage*)ev->Data;
                        var prefix = FromUtf8(lm->Prefix) ?? "";
                        var level = FromUtf8(lm->Level) ?? "";
                        var text = (FromUtf8(lm->Text) ?? "").TrimEnd();
                        Debug.WriteLine(Services.Log.Redact($"[mpv/{prefix}] {level}: {text}"));
                        if (LogMessage != null) Post(() => LogMessage?.Invoke(prefix, level, text));
                        break;
                    }
            }
        }
    }

    private void HandleProperty(Event* ev)
    {
        var prop = (EventProperty*)ev->Data;
        string? name;
        lock (_observed) _observed.TryGetValue(ev->ReplyUserdata, out name);
        name ??= FromUtf8(prop->Name);
        if (name == null) return;

        object? value = null;
        if (prop->Data != IntPtr.Zero)
        {
            value = prop->Format switch
            {
                Format.Flag => *(int*)prop->Data != 0,
                Format.Int64 => *(long*)prop->Data,
                Format.Double => *(double*)prop->Data,
                Format.String or Format.OsdString => FromUtf8(*(IntPtr*)prop->Data),
                _ => null,
            };
        }

        Dictionary<string, object?> pending;
        lock (_pendingLock)
        {
            pending = _pendingProps;
            _pendingProps[name] = value;
            if (_flushScheduled) return;
            _flushScheduled = true;
        }
        Post(() => FlushProperties(pending));
    }

    private void FlushProperties(Dictionary<string, object?> pending)
    {
        KeyValuePair<string, object?>[] batch;
        lock (_pendingLock)
        {
            batch = pending.ToArray();
            pending.Clear();
            if (ReferenceEquals(pending, _pendingProps)) _flushScheduled = false;
        }
        foreach (var kv in batch) PropertyChanged?.Invoke(kv.Key, kv.Value);
    }

    private void Post(Action a)
    {
        if (_disposed) return;
        _dispatcher.BeginInvoke(DispatcherPriority.Normal, () => { if (!_disposed) a(); });
    }

    public void Dispose()
    {
        lock (_lifetime)
        {
            if (_disposed) return;
            _disposed = true;
        }
        mpv_wakeup(_handle);
        // The event loop also has a lease. A timeout must never free a live native client.
        if (_eventThread.IsAlive && Thread.CurrentThread != _eventThread) _eventThread.Join(300);
        Release();
    }
}
