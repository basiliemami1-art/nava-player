using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// Cuts a stretch of a video's sound into a small Opus clip (16 kHz mono, ≈ 3 KB a second) with a
/// short-lived libmpv in encoding mode: no ffmpeg needed, and the same network handling as the player
/// (user agent, referer, proxy). It runs faster than real time and the clip is deleted once read.
/// </summary>
public static unsafe class AudioClipper
{
    private static readonly string Dir = Path.Combine(Path.GetTempPath(), "NavaPlayer-speech");

    /// <summary>The clip's bytes (OGG/Opus), or null when the source could not be read.</summary>
    public static Task<byte[]?> CutAsync(string url, double start, double length, long? audioId, IReadOnlyDictionary<string, string>? headers, CancellationToken ct) =>
        Task.Run(() => Cut(url, start, length, audioId, headers, ct), ct);

    private static byte[]? Cut(string url, double start, double length, long? audioId, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        Directory.CreateDirectory(Dir);
        var file = Path.Combine(Dir, Guid.NewGuid().ToString("N") + ".ogg");
        var h = mpv_create();
        if (h == IntPtr.Zero) return null;
        bool ok = false;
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
            O("oac", "libopus");
            O("oacopts", "b=16000");
            O("audio-samplerate", "16000");
            O("audio-channels", "mono");
            O("start", Num(Math.Max(0, start)));
            O("length", Num(length));
            O("network-timeout", "20");
            if (audioId != null) O("aid", audioId.Value.ToString(CultureInfo.InvariantCulture));
            string ua = Net.ChromeUserAgent;
            var fields = new List<string>();
            if (headers != null)
                foreach (var (k, v) in headers)
                {
                    if (k.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) ua = v;
                    else if (!k.Equals("Cookie", StringComparison.OrdinalIgnoreCase) && !v.Contains(',')) fields.Add(k + ": " + v);
                }
            O("user-agent", ua);
            if (fields.Count > 0) O("http-header-fields", string.Join(",", fields));
            if (Net.ProxyUrl is { } proxy && proxy.StartsWith("http", StringComparison.OrdinalIgnoreCase)) O("http-proxy", proxy);
            if (mpv_initialize(h) < 0) return null;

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
        finally { mpv_terminate_destroy(h); } // writes the file's end
        try
        {
            if (!ok || ct.IsCancellationRequested || !File.Exists(file)) return null;
            var bytes = File.ReadAllBytes(file);
            return bytes.Length > 600 ? bytes : null;
        }
        catch (IOException) { return null; }
        finally { try { File.Delete(file); } catch { /* removed next time */ } }
    }
}
