using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// Writes a copy of a video with subtitles burned into the picture, with a short-lived libmpv in encoding
/// mode (the same decoder and subtitle renderer as the player, so the text looks as it does on screen).
/// The graphics card's encoder is used when there is one (NVENC, AMF, Quick Sync): the processor stays free.
/// </summary>
public static unsafe class VideoBurner
{
    private static readonly (string Codec, string Opts, string Label)[] Encoders =
    {
        ("h264_nvenc", "preset=p5,rc=vbr,cq=20,b=0", "NVIDIA"),
        ("h264_amf", "quality=quality,rc=cqp,qp_i=20,qp_p=22", "AMD"),
        ("h264_qsv", "preset=medium,global_quality=21", "Intel"),
        ("libx264", "preset=veryfast,crf=20", "x264"),
        ("h264_mf", "rate_control=quality,quality=75", "Media Foundation"),
    };

    /// <summary>Progress 0..1 is reported as it goes. Returns the encoder used, or throws with the reason.</summary>
    public static Task<string> BurnAsync(string source, string? audioFile, string subtitleFile, string output, long? audioId, double duration,
        IReadOnlyDictionary<string, string>? headers, IProgress<double> progress, CancellationToken ct) =>
        Task.Run(() =>
        {
            string? last = null;
            foreach (var (codec, opts, label) in Encoders)
            {
                ct.ThrowIfCancellationRequested();
                var r = Run(source, audioFile, subtitleFile, output, audioId, duration, headers, codec, opts, progress, ct);
                if (r == null)
                {
                    Log.Info($"burn: done with {codec}");
                    return label;
                }
                last = r;
                Log.Info($"burn: {codec} failed ({r})");
                try { File.Delete(output); } catch { }
                if (r == "cancelled") throw new OperationCanceledException(ct);
                if (r.StartsWith("source:")) break; // the video itself can't be read: another encoder won't help
            }
            throw new InvalidOperationException(last ?? "encoder");
        }, ct);

    /// <summary>Null when the file was written; otherwise why not.</summary>
    private static string? Run(string source, string? audioFile, string subtitleFile, string output, long? audioId, double duration,
        IReadOnlyDictionary<string, string>? headers, string codec, string opts, IProgress<double> progress, CancellationToken ct)
    {
        var h = mpv_create();
        if (h == IntPtr.Zero) return "mpv";
        double reached = 0;
        string? result = "no end";
        try
        {
            void O(string k, string v)
            {
                var n = AllocUtf8(k); var d = AllocUtf8(v);
                try { mpv_set_option_string(h, (byte*)n, (byte*)d); }
                finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(d); }
            }
            O("config", "no");
            O("terminal", "no");
            O("idle", "no");
            O("ytdl", "no");
            O("load-scripts", "no");
            O("input-default-bindings", "no");
            O("hwdec", "auto-copy");
            O("o", output);
            O("ovc", codec);
            O("ovcopts", opts + (codec == "libx264" ? ",threads=" + Math.Max(2, Environment.ProcessorCount / 2) : ""));
            O("oac", "aac");
            O("oacopts", "b=192000");
            O("sub-fonts-dir", Path.Combine(AppPaths.AppDir, "fonts"));
            O("sub-font", "Vazirmatn Medium"); // fuller strokes than Regular hold up over bright, busy pictures
            O("sub-auto", "no"); // a subtitle beside the video must not take the place of ours
            O("sub-ass-override", "no");
            O("network-timeout", "30");
            if (audioFile != null) O("audio-file", audioFile);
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
            if (mpv_initialize(h) < 0) return "mpv init";

            var args = new[] { AllocUtf8("loadfile"), AllocUtf8(source), IntPtr.Zero };
            try { fixed (IntPtr* p = args) mpv_command(h, p); }
            finally { foreach (var a in args) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }

            bool loaded = false;
            var timePos = AllocUtf8("time-pos");
            try
            {
                while (true)
                {
                    if (ct.IsCancellationRequested) { result = "cancelled"; break; }
                    var ev = mpv_wait_event(h, 0.5);
                    if (ev->EventId == EventId.Shutdown) break;
                    if (ev->EventId == EventId.FileLoaded)
                    {
                        loaded = true;
                        // ours, selected over the video's own subtitle tracks
                        var add = new[] { AllocUtf8("sub-add"), AllocUtf8(subtitleFile), AllocUtf8("select"), IntPtr.Zero };
                        try { fixed (IntPtr* p = add) mpv_command(h, p); }
                        finally { foreach (var a in add) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }
                    }
                    var tp = mpv_get_property_string(h, (byte*)timePos);
                    if (tp != IntPtr.Zero)
                    {
                        if (double.TryParse(FromUtf8(tp), NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) reached = Math.Max(reached, t);
                        mpv_free(tp);
                        if (duration > 0) progress.Report(Math.Clamp(reached / duration, 0, 1));
                    }
                    if (ev->EventId != EventId.EndFile) continue;
                    var end = (int*)ev->Data; // mpv_event_end_file: reason, error
                    bool error = end != null && end[0] == (int)EndFileReason.Error;
                    if (!error) result = null;
                    else result = (loaded ? "" : "source: ") + ErrorString(end![1]);
                    break;
                }
            }
            finally { Marshal.FreeHGlobal(timePos); }
        }
        finally { mpv_terminate_destroy(h); } // writes the file's end
        if (result != null) return result;
        // an encoder that can't open ends the file at once, as if it were done
        var size = File.Exists(output) ? new FileInfo(output).Length : 0;
        if (size < 20_000 || (duration > 30 && reached < Math.Min(duration * 0.9, duration - 5))) return $"stopped at {reached:0}s ({size} bytes)";
        return null;
    }
}
