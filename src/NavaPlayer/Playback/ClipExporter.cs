using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

public enum ClipKind { VideoMp4, AudioM4a, AudioMp3, AudioWav, AnimatedGif }

/// <summary>
/// Exports an A-B time slice of the playing media into a Video clip (with optional burned bilingual/Persian
/// subtitles), an Audio clip (M4A / MP3 / WAV), or a looping Animated GIF (libmpv → ffmpeg palette → native GIF89a).
/// The film itself is never written to, and a file of the chosen name stays as it is until the new one is complete.
/// </summary>
public static unsafe class ClipExporter
{
    private static readonly (string Codec, string Opts, string Label)[] VideoEncoders =
    {
        ("h264_nvenc", "preset=p5,rc=vbr,cq=20,b=0", "NVIDIA NVENC"),
        ("h264_amf", "quality=quality,rc=cqp,qp_i=20,qp_p=22", "AMD AMF"),
        ("h264_qsv", "preset=medium,global_quality=21", "Intel QSV"),
        ("libx264", "preset=veryfast,crf=20", "x264"),
        ("h264_mf", "rate_control=quality,quality=75", "Media Foundation"),
    };

    public static Task<string> ExportAsync(
        ClipKind kind,
        string source,
        string? audioFile,
        string? subtitleAssOrSrt,
        string output,
        double start,
        double end,
        long? audioId,
        int gifWidth,
        int gifFps,
        IReadOnlyDictionary<string, string>? headers,
        IProgress<double>? progress,
        CancellationToken ct)
    {
        double length = Math.Max(0.2, end - start);
        return Task.Run(() =>
        {
            SafeOutput.Refuse(output, source, audioFile);
            return SafeOutput.Write(output, part => kind switch
            {
                ClipKind.VideoMp4 => ExportVideo(source, audioFile, subtitleAssOrSrt, part, start, length, audioId, headers, progress, ct),
                ClipKind.AudioM4a => ExportAudio(source, audioFile, part, start, length, audioId, "aac", "b=192000", headers, progress, ct),
                ClipKind.AudioMp3 => ExportAudioWithFallback(source, audioFile, part, start, length, audioId, new[] { ("libmp3lame", "b=192000"), ("mp3_mf", "b=192000") }, headers, progress, ct),
                ClipKind.AudioWav => ExportAudio(source, audioFile, part, start, length, audioId, "pcm_s16le", "", headers, progress, ct),
                ClipKind.AnimatedGif => ExportGif(source, subtitleAssOrSrt, part, start, length, gifWidth, gifFps, headers, progress, ct),
                _ => throw new ArgumentOutOfRangeException(nameof(kind)),
            });
        }, ct);
    }

    private static string ExportVideo(string source, string? audioFile, string? subtitleFile, string output, double start, double length,
        long? audioId, IReadOnlyDictionary<string, string>? headers, IProgress<double>? progress, CancellationToken ct)
    {
        string? last = null;
        foreach (var (codec, opts, label) in VideoEncoders)
        {
            ct.ThrowIfCancellationRequested();
            var err = RunMpvEncode(source, audioFile, subtitleFile, output, start, length, audioId, headers,
                videoCodec: codec,
                videoOpts: opts + (codec == "libx264" ? ",threads=" + Math.Max(2, Environment.ProcessorCount / 2) : ""),
                audioCodec: "aac",
                audioOpts: "b=192000",
                format: null,
                vf: null,
                progress: progress,
                ct: ct);
            if (err == null) return label;
            last = err;
            try { File.Delete(output); } catch { }
            if (err == "cancelled") throw new OperationCanceledException(ct);
            if (err.StartsWith("source:", StringComparison.Ordinal)) break;
        }
        throw new InvalidOperationException(last ?? "video encoder");
    }

    private static string ExportAudioWithFallback(string source, string? audioFile, string output, double start, double length,
        long? audioId, (string Codec, string Opts)[] codecs, IReadOnlyDictionary<string, string>? headers, IProgress<double>? progress, CancellationToken ct)
    {
        string? last = null;
        foreach (var (codec, opts) in codecs)
        {
            ct.ThrowIfCancellationRequested();
            var err = RunMpvEncode(audioFile ?? source, null, null, output, start, length, audioFile != null ? null : audioId, headers,
                videoCodec: null, videoOpts: null, audioCodec: codec, audioOpts: opts, format: null, vf: null, progress: progress, ct: ct);
            if (err == null) return codec;
            last = err;
            try { File.Delete(output); } catch { }
            if (err == "cancelled") throw new OperationCanceledException(ct);
        }
        throw new InvalidOperationException(last ?? "audio encoder");
    }

    private static string ExportAudio(string source, string? audioFile, string output, double start, double length,
        long? audioId, string codec, string opts, IReadOnlyDictionary<string, string>? headers, IProgress<double>? progress, CancellationToken ct)
    {
        var err = RunMpvEncode(audioFile ?? source, null, null, output, start, length, audioFile != null ? null : audioId, headers,
            videoCodec: null, videoOpts: null, audioCodec: codec, audioOpts: opts, format: null, vf: null, progress: progress, ct: ct);
        if (err == null)
        {
            if (codec == "pcm_s16le") CutWav(output, length);
            return codec;
        }
        try { File.Delete(output); } catch { }
        if (err == "cancelled") throw new OperationCanceledException(ct);
        throw new InvalidOperationException(err);
    }

    /// <summary>The encoder fills its last block with up to a third of a second of silence; a WAV has to end where the clip ends.</summary>
    internal static void CutWav(string file, double length)
    {
        using var f = new FileStream(file, FileMode.Open, FileAccess.ReadWrite);
        using var r = new BinaryReader(f);
        if (f.Length < 44 || r.ReadUInt32() != 0x46464952) return; // "RIFF"
        f.Position = 12;
        int bytesPerSecond = 0, block = 0;
        while (f.Position + 8 <= f.Length)
        {
            uint id = r.ReadUInt32(); long size = r.ReadUInt32(), start = f.Position;
            if (id == 0x20746D66) { f.Position = start + 8; bytesPerSecond = r.ReadInt32(); block = r.ReadUInt16(); } // "fmt "
            else if (id == 0x61746164) // "data", the last one here
            {
                if (bytesPerSecond <= 0 || block <= 0) return;
                long wanted = (long)(length * bytesPerSecond / block) * block;
                if (Math.Min(size, f.Length - start) <= wanted) return;
                f.SetLength(start + wanted);
                using var w = new BinaryWriter(f, System.Text.Encoding.ASCII, leaveOpen: true);
                f.Position = start - 4; w.Write((uint)wanted);
                f.Position = 4; w.Write((uint)(f.Length - 8));
                return;
            }
            f.Position = start + size + (size & 1);
        }
    }

    private static string ExportGif(string source, string? subtitleFile, string output, double start, double length,
        int width, int fps, IReadOnlyDictionary<string, string>? headers, IProgress<double>? progress, CancellationToken ct)
    {
        width = Math.Clamp(width, 240, 960);
        fps = Math.Clamp(fps, 6, 24);

        // 1) Try ffmpeg two-pass palette GIF if ffmpeg is installed and no ASS subtitle burn is required (or burn via mpv first -> ffmpeg palette!)
        var ffmpeg = YtDlpService.FindFfmpeg();
        if (ffmpeg != null && (headers == null || headers.Count == 0) && File.Exists(source) && subtitleFile == null)
        {
            if (TryFfmpegPaletteGif(ffmpeg, source, output, start, length, width, fps, ct))
            {
                progress?.Report(1);
                return "FFmpeg Palette";
            }
        }

        // 2) If subtitle burn is requested and ffmpeg is available: render quick temp MP4 with burned subtitles via libmpv, then palette GIF via ffmpeg!
        if (ffmpeg != null && subtitleFile != null)
        {
            var tmpMp4 = Path.Combine(Path.GetTempPath(), "nava-gifsrc-" + Guid.NewGuid().ToString("N")[..8] + ".mp4");
            try
            {
                ExportVideo(source, null, subtitleFile, tmpMp4, start, length, null, headers,
                    progress != null ? new Progress<double>(p => progress.Report(p * 0.7)) : null, ct);
                if (TryFfmpegPaletteGif(ffmpeg, tmpMp4, output, 0, length, width, fps, ct))
                {
                    progress?.Report(1);
                    return "libmpv + FFmpeg Palette";
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Log.Info("gif via temp mp4 fallback: " + ex.Message); }
            finally { try { File.Delete(tmpMp4); } catch { } }
        }

        // 3) Direct libmpv GIF muxer/encoder (works with zero external binaries)
        var vf = string.Create(CultureInfo.InvariantCulture, $"fps={fps},scale={width}:-2:flags=lanczos");
        var err = RunMpvEncode(source, null, subtitleFile, output, start, length, null, headers,
            videoCodec: "gif", videoOpts: "", audioCodec: null, audioOpts: null, format: "gif", vf: vf, progress: progress, ct: ct);
        if (err == null) return "libmpv GIF";
        try { File.Delete(output); } catch { }
        if (err == "cancelled") throw new OperationCanceledException(ct);

        // 4) Guaranteed fallback: extract frames via libmpv screenshot-to-file and assemble looping GIF89a with WPF GifBitmapEncoder
        if (TryNativeWpfGif(source, subtitleFile, output, start, length, width, fps, headers, progress, ct))
            return "WPF GIF89a";

        throw new InvalidOperationException(err);
    }

    private static bool TryFfmpegPaletteGif(string ffmpeg, string input, string output, double start, double length, int width, int fps, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo(ffmpeg)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
            };
            string Num(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
            var filter = string.Create(CultureInfo.InvariantCulture,
                $"fps={fps},scale={width}:-1:flags=lanczos,split[s0][s1];[s0]palettegen=stats_mode=diff[p];[s1][p]paletteuse=dither=bayer:bayer_scale=5");
            foreach (var a in new[] { "-nostdin", "-v", "error", "-y", "-ss", Num(start), "-t", Num(length), "-i", input, "-vf", filter, "-loop", "0", output })
                psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p == null) return false;
            while (!p.WaitForExit(200))
            {
                if (ct.IsCancellationRequested) { try { p.Kill(true); } catch { } ct.ThrowIfCancellationRequested(); }
            }
            return p.ExitCode == 0 && File.Exists(output) && new FileInfo(output).Length > 512;
        }
        catch (OperationCanceledException) { throw; }
        catch { return false; }
    }

    private static bool TryNativeWpfGif(string source, string? subtitleFile, string output, double start, double length,
        int width, int fps, IReadOnlyDictionary<string, string>? headers, IProgress<double>? progress, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "nava-gif-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var h = mpv_create();
        if (h == IntPtr.Zero) return false;
        var frames = new List<string>();
        try
        {
            void O(string k, string v)
            {
                var n = AllocUtf8(k); var d = AllocUtf8(v);
                try { mpv_set_option_string(h, (byte*)n, (byte*)d); }
                finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(d); }
            }
            O("config", "no"); O("terminal", "no"); O("ao", "null"); O("vo", "null");
            O("ytdl", "no"); O("pause", "yes"); O("sub-auto", "no");
            O("sub-fonts-dir", Path.Combine(AppPaths.AppDir, "fonts"));
            O("sub-font", "Vazirmatn Medium");
            ApplyHeaders(O, source, headers);
            if (mpv_initialize(h) < 0) return false;

            Cmd(h, "loadfile", source);
            bool loaded = false;
            long deadline = Environment.TickCount64 + 25_000;
            while (!loaded && Environment.TickCount64 < deadline && !ct.IsCancellationRequested)
            {
                var ev = mpv_wait_event(h, 0.2);
                if (ev->EventId == EventId.FileLoaded) loaded = true;
                else if (ev->EventId is EventId.EndFile or EventId.Shutdown) return false;
            }
            if (!loaded) return false;
            if (subtitleFile != null) Cmd(h, "sub-add", subtitleFile, "select");

            int totalFrames = Math.Clamp((int)Math.Round(length * fps), 2, 180);
            double step = length / totalFrames;
            for (int i = 0; i < totalFrames; i++)
            {
                ct.ThrowIfCancellationRequested();
                double t = start + i * step;
                Cmd(h, "seek", t.ToString("0.###", CultureInfo.InvariantCulture), "absolute+exact");
                // Wait briefly for seek completion
                long seekWait = Environment.TickCount64 + 2000;
                while (Environment.TickCount64 < seekWait)
                {
                    var ev = mpv_wait_event(h, 0.05);
                    if (ev->EventId == EventId.PlaybackRestart) break;
                }
                var shot = Path.Combine(dir, $"f{i:0000}.png");
                Cmd(h, "screenshot-to-file", shot, subtitleFile != null ? "subtitles" : "video");
                if (File.Exists(shot)) frames.Add(shot);
                progress?.Report((i + 1.0) / (totalFrames + 2));
            }
        }
        finally
        {
            mpv_terminate_destroy(h);
        }

        try
        {
            if (frames.Count == 0) return false;
            ushort delayCs = (ushort)Math.Clamp((int)Math.Round(100.0 / fps), 2, 100);
            WriteAnimatedGifFromPngs(frames, output, width, delayCs);
            progress?.Report(1);
            return File.Exists(output) && new FileInfo(output).Length > 256;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>Assembles PNG frames into a looping GIF89a with per-frame Graphic Control Extension delays.</summary>
    internal static void WriteAnimatedGifFromPngs(IReadOnlyList<string> pngFiles, string output, int targetWidth, ushort delayCentiseconds)
    {
        var encoder = new GifBitmapEncoder();
        foreach (var file in pngFiles)
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(file);
            if (targetWidth > 0) bmp.DecodePixelWidth = targetWidth;
            bmp.EndInit();
            bmp.Freeze();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
        }
        using var raw = new MemoryStream();
        encoder.Save(raw);
        File.WriteAllBytes(output, WithTiming(raw.ToArray(), delayCentiseconds));
    }

    /// <summary>
    /// Windows writes a GIF's pictures without their timing. This walks the file block by block (the packed picture
    /// data can hold any bytes, so nothing is searched for), repeats the animation forever and gives every picture its delay.
    /// </summary>
    internal static byte[] WithTiming(byte[] gif, ushort delayCentiseconds)
    {
        if (gif.Length < 14 || gif[0] != 'G' || gif[1] != 'I' || gif[2] != 'F') return gif;
        var result = new MemoryStream(gif.Length + 1024);
        int Table(int flags) => (flags & 0x80) != 0 ? 3 << ((flags & 7) + 1) : 0;
        int at = 13 + Table(gif[10]);
        if (at > gif.Length) return gif;
        result.Write(gif, 0, at);
        result.Write(new byte[] { 0x21, 0xFF, 11 });
        result.Write("NETSCAPE2.0"u8);
        result.Write(new byte[] { 3, 1, 0, 0, 0 });
        while (at < gif.Length)
        {
            int start = at;
            byte kind = gif[at];
            if (kind == 0x3B) { result.WriteByte(0x3B); return result.ToArray(); }
            if (kind == 0x21) at += 2;                                                       // extension: a label, then data blocks
            else if (kind == 0x2C && at + 9 < gif.Length) at += 10 + Table(gif[at + 9]) + 1; // picture: its place, colours, code size, data blocks
            else return gif;
            while (at < gif.Length && gif[at] != 0) at += gif[at] + 1;
            at++;
            if (at > gif.Length) return gif;
            byte label = kind == 0x21 ? gif[start + 1] : (byte)0;
            if (label is 0xF9 or 0xFF) continue; // old timing and repeat blocks: replaced by ours
            if (kind == 0x2C) result.Write(new byte[] { 0x21, 0xF9, 4, 4, (byte)delayCentiseconds, (byte)(delayCentiseconds >> 8), 0, 0 });
            result.Write(gif, start, at - start);
        }
        return gif;
    }

    private static string? RunMpvEncode(
        string source, string? audioFile, string? subtitleFile, string output,
        double start, double length, long? audioId, IReadOnlyDictionary<string, string>? headers,
        string? videoCodec, string? videoOpts, string? audioCodec, string? audioOpts,
        string? format, string? vf, IProgress<double>? progress, CancellationToken ct)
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
            string Num(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);

            O("config", "no");
            O("terminal", "no");
            O("idle", "no");
            O("ytdl", "no");
            O("load-scripts", "no");
            O("input-default-bindings", "no");
            O("o", output);
            if (format != null) O("of", format);
            O("start", Num(Math.Max(0, start)));
            O("length", Num(Math.Max(0.2, length)));
            O("network-timeout", "30");

            if (videoCodec == null)
            {
                O("vid", "no");
                O("sid", "no");
            }
            else
            {
                O("hwdec", "auto-copy");
                O("ovc", videoCodec);
                if (!string.IsNullOrEmpty(videoOpts)) O("ovcopts", videoOpts);
                if (!string.IsNullOrEmpty(vf)) O("vf", vf);
                if (subtitleFile != null)
                {
                    O("sub-fonts-dir", Path.Combine(AppPaths.AppDir, "fonts"));
                    O("sub-font", "Vazirmatn Medium");
                    O("sub-auto", "no");
                    O("sub-ass-override", "no");
                }
                else O("sid", "no");
            }

            if (audioCodec == null)
            {
                O("aid", "no");
            }
            else
            {
                O("oac", audioCodec);
                if (!string.IsNullOrEmpty(audioOpts)) O("oacopts", audioOpts);
                if (audioFile != null) O("audio-file", audioFile);
                if (audioId != null) O("aid", audioId.Value.ToString(CultureInfo.InvariantCulture));
            }

            ApplyHeaders(O, source, headers);
            if (mpv_initialize(h) < 0) return "mpv init";

            Cmd(h, "loadfile", source);

            bool loaded = false;
            var timePos = AllocUtf8("time-pos");
            try
            {
                while (true)
                {
                    if (ct.IsCancellationRequested) { result = "cancelled"; break; }
                    var ev = mpv_wait_event(h, 0.35);
                    if (ev->EventId == EventId.Shutdown) break;
                    if (ev->EventId == EventId.FileLoaded)
                    {
                        loaded = true;
                        if (subtitleFile != null && videoCodec != null)
                            Cmd(h, "sub-add", subtitleFile, "select");
                    }
                    var tp = mpv_get_property_string(h, (byte*)timePos);
                    if (tp != IntPtr.Zero)
                    {
                        if (double.TryParse(FromUtf8(tp), NumberStyles.Float, CultureInfo.InvariantCulture, out var t))
                        {
                            double rel = t >= start - 0.5 ? t - start : t;
                            reached = Math.Max(reached, rel);
                        }
                        mpv_free(tp);
                        if (length > 0) progress?.Report(Math.Clamp(reached / length, 0, 1));
                    }
                    if (ev->EventId != EventId.EndFile) continue;
                    var end = (int*)ev->Data;
                    bool error = end != null && end[0] == (int)EndFileReason.Error;
                    result = !error ? null : (loaded ? "" : "source: ") + ErrorString(end![1]);
                    break;
                }
            }
            finally { Marshal.FreeHGlobal(timePos); }
        }
        finally { mpv_terminate_destroy(h); }

        if (result != null) return result;
        var size = File.Exists(output) ? new FileInfo(output).Length : 0;
        if (size < 512) return $"empty output ({size} bytes)";
        progress?.Report(1);
        return null;
    }

    /// <summary>What a second connection to the film's server needs: the same headers, and the proxy meant for that address.</summary>
    internal static void ApplyHeaders(Action<string, string> setOpt, string source, IReadOnlyDictionary<string, string>? headers)
    {
        string ua = Net.ChromeUserAgent;
        var fields = new List<KeyValuePair<string, string>>();
        if (headers != null)
            foreach (var h in headers)
            {
                if (h.Key.Equals("User-Agent", StringComparison.OrdinalIgnoreCase)) ua = h.Value;
                else if (!h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase)) fields.Add(h);
            }
        setOpt("user-agent", ua);
        if (MpvHeaders.List(fields) is { Length: > 0 } list) setOpt("http-header-fields", list);
        if (Net.MpvHttpProxyFor(source) is { } proxy) setOpt("http-proxy", proxy);
    }

    private static void Cmd(IntPtr h, params string[] parts)
    {
        var ptrs = new IntPtr[parts.Length + 1];
        try
        {
            for (int i = 0; i < parts.Length; i++) ptrs[i] = AllocUtf8(parts[i]);
            fixed (IntPtr* p = ptrs) mpv_command(h, p);
        }
        finally
        {
            foreach (var a in ptrs) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a);
        }
    }
}
