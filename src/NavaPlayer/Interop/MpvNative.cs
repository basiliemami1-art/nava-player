using System.Runtime.InteropServices;
using System.Text;

namespace NavaPlayer.Interop;

/// <summary>Raw libmpv client + render API (libmpv-2.dll, API 2.x).</summary>
public static unsafe class MpvNative
{
    private const string Lib = "libmpv-2.dll";

    public enum Format
    {
        None = 0, String = 1, OsdString = 2, Flag = 3, Int64 = 4, Double = 5,
        Node = 6, NodeArray = 7, NodeMap = 8, ByteArray = 9,
    }

    public enum EventId
    {
        None = 0, Shutdown = 1, LogMessage = 2, GetPropertyReply = 3, SetPropertyReply = 4,
        CommandReply = 5, StartFile = 6, EndFile = 7, FileLoaded = 8, Idle = 11, Tick = 14,
        ClientMessage = 16, VideoReconfig = 17, AudioReconfig = 18, Seek = 20,
        PlaybackRestart = 21, PropertyChange = 22, QueueOverflow = 24, Hook = 25,
    }

    public enum EndFileReason { Eof = 0, Stop = 2, Quit = 3, Error = 4, Redirect = 5 }

    public enum RenderParam
    {
        Invalid = 0, ApiType = 1, OpenGlInitParams = 2, OpenGlFbo = 3, FlipY = 4, Depth = 5,
        IccProfile = 6, AmbientLight = 7, AdvancedControl = 10, NextFrameInfo = 11,
        BlockForTargetTime = 12, SkipRendering = 13,
        SwSize = 17, SwFormat = 18, SwStride = 19, SwPointer = 20,
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct Event
    {
        public EventId EventId;
        public int Error;
        public ulong ReplyUserdata;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventProperty
    {
        public IntPtr Name;
        public Format Format;
        public IntPtr Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventLogMessage
    {
        public IntPtr Prefix;
        public IntPtr Level;
        public IntPtr Text;
        public int LogLevel;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventEndFile
    {
        public EndFileReason Reason;
        public int Error;
        public long PlaylistEntryId;
        public long PlaylistInsertId;
        public int PlaylistInsertNumEntries;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct EventClientMessage
    {
        public int NumArgs;
        public IntPtr Args;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RenderParamItem
    {
        public RenderParam Type;
        public IntPtr Data;
        public RenderParamItem(RenderParam type, IntPtr data) { Type = type; Data = data; }
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlInitParams
    {
        public IntPtr GetProcAddress;
        public IntPtr GetProcAddressCtx;
        public IntPtr ExtraExts; // removed in newer API versions, harmless when NULL
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct OpenGlFbo
    {
        public int Fbo;
        public int W;
        public int H;
        public int InternalFormat;
    }

    /// <summary>mpv_node: a union (string, flag, int64, double, list, byte array) and its format.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct MpvNode
    {
        public IntPtr U;
        public Format Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvNodeList
    {
        public int Num;
        public MpvNode* Values;
        public IntPtr* Keys;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MpvByteArray
    {
        public IntPtr Data;
        public UIntPtr Size;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate void RenderUpdateFn(IntPtr ctx);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    public delegate IntPtr GetProcAddressFn(IntPtr ctx, [MarshalAs(UnmanagedType.LPStr)] string name);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern ulong mpv_client_api_version();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr mpv_create();
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_initialize(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_terminate_destroy(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_set_option_string(IntPtr ctx, byte* name, byte* data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_set_property_string(IntPtr ctx, byte* name, byte* data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_set_property(IntPtr ctx, byte* name, Format format, void* data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_set_property_async(IntPtr ctx, ulong reply, byte* name, Format format, void* data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr mpv_get_property_string(IntPtr ctx, byte* name);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_get_property(IntPtr ctx, byte* name, Format format, void* data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_command(IntPtr ctx, IntPtr* args);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_command_async(IntPtr ctx, ulong reply, IntPtr* args);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_command_string(IntPtr ctx, byte* args);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_command_ret(IntPtr ctx, IntPtr* args, MpvNode* result);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_free_node_contents(MpvNode* node);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_observe_property(IntPtr ctx, ulong reply, byte* name, Format format);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_request_log_messages(IntPtr ctx, byte* minLevel);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern Event* mpv_wait_event(IntPtr ctx, double timeout);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_wakeup(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_set_wakeup_callback(IntPtr ctx, IntPtr callback, IntPtr d);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_free(IntPtr data);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern IntPtr mpv_error_string(int error);

    /// <summary>mpv_stream_cb_info: how mpv reads a stream that the program itself provides.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct StreamInfo
    {
        public IntPtr Cookie;
        public delegate* unmanaged[Cdecl]<IntPtr, byte*, ulong, long> Read;
        public delegate* unmanaged[Cdecl]<IntPtr, long, long> Seek;
        public delegate* unmanaged[Cdecl]<IntPtr, long> Size;
        public delegate* unmanaged[Cdecl]<IntPtr, void> Close;
        public delegate* unmanaged[Cdecl]<IntPtr, void> Cancel;
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    public static extern int mpv_stream_cb_add_ro(IntPtr ctx, byte* protocol, IntPtr userData, delegate* unmanaged[Cdecl]<IntPtr, byte*, StreamInfo*, int> open);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_render_context_create(out IntPtr res, IntPtr mpv, RenderParamItem* parameters);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_render_context_set_update_callback(IntPtr ctx, IntPtr callback, IntPtr callbackCtx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern ulong mpv_render_context_update(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern int mpv_render_context_render(IntPtr ctx, RenderParamItem* parameters);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_render_context_report_swap(IntPtr ctx);
    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)] public static extern void mpv_render_context_free(IntPtr ctx);

    public const ulong RenderUpdateFrame = 1;

    // ------------------------------------------------------------------ helpers

    /// <summary>Null-terminated UTF-8 copy on the unmanaged heap (caller frees).</summary>
    public static IntPtr AllocUtf8(string s)
    {
        var bytes = Encoding.UTF8.GetBytes(s);
        var mem = Marshal.AllocHGlobal(bytes.Length + 1);
        Marshal.Copy(bytes, 0, mem, bytes.Length);
        ((byte*)mem)[bytes.Length] = 0;
        return mem;
    }

    public static string? FromUtf8(IntPtr p) => p == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(p);

    public static string ErrorString(int code) => FromUtf8(mpv_error_string(code)) ?? code.ToString();
}
