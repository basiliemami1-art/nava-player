using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// Cuts a stretch of a video's sound out with a short-lived libmpv in encoding mode: no ffmpeg needed, and the same
/// network handling as the player (user agent, referer, proxy). It runs much faster than real time. For a service on
/// the internet the sound becomes a small Opus clip (16 kHz mono, ≈ 3 KB a second); for the recognizer on this
/// computer it stays plain samples.
/// </summary>
public static unsafe class AudioClipper
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "NavaPlayer-speech");

    /// <summary>The clip's bytes (OGG/Opus), or null when the source could not be read.</summary>
    public static Task<byte[]?> CutAsync(string url, double start, double length, long? audioId, IReadOnlyDictionary<string, string>? headers, CancellationToken ct) =>
        Task.Run(() => Cut(url, null, start, length, audioId, headers, opus: true, ct) is { Length: > 600 } clip ? clip : null, ct);

    /// <summary>The samples of a stretch (16 kHz mono, -1…1), or null when the source could not be read.</summary>
    public static Task<float[]?> SamplesAsync(string url, double start, double length, long? audioId, IReadOnlyDictionary<string, string>? headers, CancellationToken ct) =>
        Task.Run(() => Samples(Cut(url, null, start, length, audioId, headers, opus: false, ct), (int)(length * 16000)), ct);

    /// <summary>
    /// All the sound of a piece of a stream held in memory. Null when it has none that can be read. Every real sample is
    /// shifted by a few units, far below anything audible, so that only what the encoder adds at the end is exactly 0.
    /// </summary>
    public static float[]? SamplesOf(byte[] media, CancellationToken ct) => Samples(Cut("navamem://piece", media, 0, 0, null, null, opus: false, ct), int.MaxValue);

    /// <summary>A 16-bit mono WAV as samples.</summary>
    internal static float[]? Samples(byte[]? wav, int most)
    {
        if (wav == null || wav.Length < 44 || BitConverter.ToUInt32(wav, 0) != 0x46464952) return null; // "RIFF"
        for (long at = 12; at + 8 <= wav.Length;)
        {
            uint id = BitConverter.ToUInt32(wav, (int)at), size = BitConverter.ToUInt32(wav, (int)at + 4);
            at += 8;
            if (id == 0x61746164) // "data", the last one here; its size may not have been filled in
            {
                int n = (int)Math.Min(most, Math.Min(size, wav.Length - at) / 2);
                var pcm = new float[n];
                for (int i = 0; i < n; i++) pcm[i] = BitConverter.ToInt16(wav, (int)at + i * 2) / 32768f;
                return pcm;
            }
            at += size + (size & 1);
        }
        return null;
    }

    private static byte[]? Cut(string url, byte[]? memory, double start, double length, long? audioId, IReadOnlyDictionary<string, string>? headers, bool opus, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, Guid.NewGuid().ToString("N") + (opus ? ".ogg" : ".wav"));
        var h = mpv_create();
        if (h == IntPtr.Zero) return null;
        bool ok = false;
        GCHandle held = default;
        try
        {
            void O(string k, string v)
            {
                var n = AllocUtf8(k); var d = AllocUtf8(v);
                try { mpv_set_option_string(h, (byte*)n, (byte*)d); }
                finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(d); }
            }
            string Num(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
            O("config", "no");
            O("terminal", "no");
            O("idle", "no");
            O("vid", "no");
            O("sid", "no");
            O("ytdl", "no");
            O("load-scripts", "no");
            O("input-default-bindings", "no");
            O("o", file);
            O("oac", opus ? "libopus" : "pcm_s16le");
            if (opus) O("oacopts", "b=16000");
            O("audio-samplerate", "16000");
            O("audio-channels", "mono");
            if (memory == null)
            {
                O("start", Num(Math.Max(0, start)));
                O("length", Num(length));
                O("network-timeout", "20");
                ClipExporter.ApplyHeaders(O, url, headers);
            }
            else O("af", "lavfi=[aeval=val(ch)+0.0002:c=same]");
            if (audioId != null) O("aid", audioId.Value.ToString(CultureInfo.InvariantCulture));
            if (mpv_initialize(h) < 0) return null;
            if (memory != null)
            {
                held = GCHandle.Alloc(memory);
                var name = AllocUtf8("navamem");
                try { if (mpv_stream_cb_add_ro(h, (byte*)name, GCHandle.ToIntPtr(held), &OpenMemory) < 0) return null; }
                finally { Marshal.FreeHGlobal(name); }
            }

            var args = new[] { AllocUtf8("loadfile"), AllocUtf8(url), IntPtr.Zero };
            try { fixed (IntPtr* p = args) mpv_command(h, p); }
            finally { foreach (var a in args) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }

            long deadline = Environment.TickCount64 + 120_000;
            while (!ct.IsCancellationRequested && Environment.TickCount64 < deadline)
            {
                var ev = mpv_wait_event(h, 0.25);
                if (ev->EventId == EventId.Shutdown) break;
                if (ev->EventId != EventId.EndFile) continue;
                var end = (int*)ev->Data; // mpv_event_end_file: reason, error
                ok = end == null || end[0] != (int)EndFileReason.Error;
                if (!ok) Log.Info("speech: clip failed: " + ErrorString(end![1]));
                break;
            }
        }
        finally
        {
            mpv_terminate_destroy(h); // writes the file's end
            if (held.IsAllocated) held.Free();
        }
        try { return ok && !ct.IsCancellationRequested && File.Exists(file) ? File.ReadAllBytes(file) : null; }
        catch (IOException) { return null; }
        finally { try { File.Delete(file); } catch { /* removed next time */ } }
    }

    // ------------------------------------------------------------------ a stream that is in memory

    private sealed class Reading(byte[] data) { public readonly byte[] Data = data; public long At; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int OpenMemory(IntPtr user, byte* uri, StreamInfo* info)
    {
        if (GCHandle.FromIntPtr(user).Target is not byte[] data) return -13; // MPV_ERROR_LOADING_FAILED
        info->Cookie = GCHandle.ToIntPtr(GCHandle.Alloc(new Reading(data)));
        info->Read = &ReadMemory;
        info->Seek = &SeekMemory;
        info->Size = &SizeOfMemory;
        info->Close = &CloseMemory;
        return 0;
    }

    private static Reading Of(IntPtr cookie) => (Reading)GCHandle.FromIntPtr(cookie).Target!;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static long ReadMemory(IntPtr cookie, byte* to, ulong most)
    {
        var r = Of(cookie);
        int n = (int)Math.Min((long)Math.Min(most, int.MaxValue), r.Data.Length - r.At);
        if (n <= 0) return 0;
        r.Data.AsSpan((int)r.At, n).CopyTo(new Span<byte>(to, n));
        r.At += n;
        return n;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static long SeekMemory(IntPtr cookie, long offset)
    {
        var r = Of(cookie);
        if (offset < 0 || offset > r.Data.Length) return -4; // any negative number means no
        return r.At = offset;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static long SizeOfMemory(IntPtr cookie) => Of(cookie).Data.Length;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void CloseMemory(IntPtr cookie) => GCHandle.FromIntPtr(cookie).Free();
}
