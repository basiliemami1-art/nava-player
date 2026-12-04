using System.Globalization;
using System.IO;
using System.Numerics;
using System.Runtime.InteropServices;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Subtitles;

/// <summary>
/// "How much does this sound like dialogue", one value every <see cref="Step"/> seconds from
/// <see cref="Start"/> (dB of centre-panned voice-band energy over the wide part; see the scanner).
/// </summary>
public sealed record SpeechTrack(double Start, double Step, float[] Speech)
{
    public double End => Start + Speech.Length * Step;
}

/// <summary>How to move a subtitle onto the speech: time' = time × Ratio + Offset.</summary>
/// <param name="Score">Correlation of the subtitle with the speech at the best placement.</param>
/// <param name="Margin">How far that beats the best placement more than 2 s away.</param>
public sealed record AlignResult(double Offset, double Ratio, double Score, double Margin)
{
    public bool IsChange => Math.Abs(Offset) >= 0.12 || Math.Abs(Ratio - 1) > 1e-6;
    /// <summary>The placement clearly stands out (tested on a film with official subtitles).</summary>
    public bool Confident => Score >= 0.12 && Margin >= 0.04;
}

/// <summary>
/// Reads the speech in a film's sound with a second, silent mpv: audio only, decoded as fast as the
/// CPU allows, through a voice-band filter, written as 8 kHz stereo PCM to a temporary file. Film
/// dialogue sits in the middle of the mix (the centre channel of a 5.1 track lands equally in both
/// sides of the downmix) while music and effects spread wide, so the energy of L+R against L−R —
/// counted only where there is sound at all — tells dialogue from the rest far better than
/// loudness does. (libmpv routes FFmpeg's own messages to the first player of a process only, so
/// the samples themselves are the channel.)
/// </summary>
public static unsafe class SpeechScanner
{
    public const double Step = 0.05;
    private const int Rate = 8000;
    /// <summary>Test switch: log the scanner's mpv messages.</summary>
    public static bool Diagnostics;

    public static Task<SpeechTrack?> ScanAsync(string source, double start, double duration, IReadOnlyDictionary<string, string>? headers, CancellationToken ct) =>
        Task.Factory.StartNew(() => Scan(source, start, duration, headers, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private static SpeechTrack? Scan(string source, double start, double duration, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        var wav = Path.Combine(AppPaths.CacheDir, "subsync-" + Guid.NewGuid().ToString("N") + ".wav");
        var mpv = mpv_create();
        if (mpv == IntPtr.Zero) return null;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool ok = false;
        try
        {
            Directory.CreateDirectory(AppPaths.CacheDir);
            void O(string k, string v)
            {
                var kp = AllocUtf8(k); var vp = AllocUtf8(v);
                try { mpv_set_option_string(mpv, (byte*)kp, (byte*)vp); }
                finally { Marshal.FreeHGlobal(kp); Marshal.FreeHGlobal(vp); }
            }
            O("config", "no");
            O("terminal", "no");
            O("load-scripts", "no");
            O("ytdl", "no");
            O("vo", "null");
            O("vid", "no");
            O("sid", "no");
            O("audio-display", "no");
            O("ao", "pcm");                 // writes as fast as it is fed: no playback clock
            O("ao-pcm-file", wav);
            O("ao-pcm-waveheader", "yes");
            O("audio-format", "s16");
            O("audio-samplerate", Rate.ToString(CultureInfo.InvariantCulture));
            O("audio-channels", "stereo");  // 5.1 is downmixed: its dialogue channel ends up in the middle
            O("af", "lavfi=[highpass=f=300,lowpass=f=3400]"); // the voice band
            O("idle", "yes");
            O("keep-open", "no");
            O("cache", "yes");
            O("demuxer-max-bytes", "32MiB");
            O("start", start.ToString("0.###", CultureInfo.InvariantCulture));
            if (duration > 0) O("length", duration.ToString("0.###", CultureInfo.InvariantCulture));
            if (headers != null)
            {
                if (headers.TryGetValue("User-Agent", out var ua)) O("user-agent", ua);
                if (headers.TryGetValue("Referer", out var rf)) O("referrer", rf);
            }
            if (mpv_initialize(mpv) < 0) return null;
            var lvl = AllocUtf8(Diagnostics ? "v" : "warn");
            try { mpv_request_log_messages(mpv, (byte*)lvl); } finally { Marshal.FreeHGlobal(lvl); }

            var args = new[] { AllocUtf8("loadfile"), AllocUtf8(source), IntPtr.Zero };
            try { fixed (IntPtr* p = args) mpv_command(mpv, p); }
            finally { foreach (var a in args) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }

            bool started = false;
            int logged = 0;
            while (!ct.IsCancellationRequested && sw.Elapsed < TimeSpan.FromMinutes(5))
            {
                var ev = mpv_wait_event(mpv, 0.5);
                if (ev->EventId == EventId.None) continue;
                if (ev->EventId == EventId.StartFile) started = true;
                else if (ev->EventId == EventId.EndFile && started)
                {
                    var ef = (EventEndFile*)ev->Data;
                    if (ef->Reason == EndFileReason.Error) Log.Info("subsync: the sound could not be read: " + ErrorString(ef->Error));
                    else ok = true;
                    break;
                }
                else if (ev->EventId == EventId.Shutdown) break;
                else if (ev->EventId == EventId.LogMessage && logged++ < 300)
                {
                    var lm = (EventLogMessage*)ev->Data;
                    Log.Info($"subsync mpv[{FromUtf8(lm->Prefix)}] {FromUtf8(lm->Level)}: {(FromUtf8(lm->Text) ?? "").TrimEnd()}");
                }
            }
        }
        catch (Exception ex)
        {
            Log.Warn("subsync: scan failed: " + ex.Message);
        }
        finally
        {
            mpv_terminate_destroy(mpv); // closes the file (and writes the WAV sizes)
        }

        try
        {
            if (!ok || ct.IsCancellationRequested || !File.Exists(wav)) return null;
            var speech = Features(wav);
            if (speech.Length < 400) // under 20 s of sound: nothing to align with
            {
                Log.Info($"subsync: too little sound read ({speech.Length} blocks)");
                return null;
            }
            Log.Info($"subsync: read {speech.Length * Step / 60:0.0} min of sound from {start:0} s in {sw.Elapsed.TotalSeconds:0.0} s");
            return new SpeechTrack(start, Step, speech);
        }
        catch (Exception ex)
        {
            Log.Warn("subsync: reading the sound failed: " + ex.Message);
            return null;
        }
        finally
        {
            try { File.Delete(wav); } catch { /* best effort */ }
        }
    }

    /// <summary>Per 50 ms block of a 16-bit stereo WAV: centre-vs-wide energy (dB) where there is sound, lightly smoothed.</summary>
    private static float[] Features(string wav)
    {
        using var f = new FileStream(wav, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
        using var r = new BinaryReader(f);
        if (f.Length < 44 || new string(r.ReadChars(4)) != "RIFF") return Array.Empty<float>();
        r.ReadInt32();
        if (new string(r.ReadChars(4)) != "WAVE") return Array.Empty<float>();
        long dataStart = -1, dataLen = 0;
        while (f.Position + 8 <= f.Length)
        {
            var id = new string(r.ReadChars(4));
            uint size = r.ReadUInt32();
            if (id == "data") { dataStart = f.Position; dataLen = size; break; }
            f.Seek(size + (size & 1), SeekOrigin.Current);
        }
        if (dataStart < 0) return Array.Empty<float>();
        // a header not rewritten at the end says 0 or too much: the file's length is the truth
        if (dataLen <= 0 || dataStart + dataLen > f.Length) dataLen = f.Length - dataStart;
        int block = (int)(Rate * Step);
        int blocks = (int)(dataLen / 4 / block);
        if (blocks == 0) return Array.Empty<float>();
        var mid = new float[blocks];
        var ratio = new float[blocks];
        var buf = new byte[block * 4];
        for (int b = 0; b < blocks; b++)
        {
            f.ReadExactly(buf);
            double em = 0, es = 0;
            for (int i = 0; i < block; i++)
            {
                double l = (short)(buf[4 * i] | (buf[4 * i + 1] << 8)) / 32768.0;
                double rr = (short)(buf[4 * i + 2] | (buf[4 * i + 3] << 8)) / 32768.0;
                double m = (l + rr) * 0.5, s = (l - rr) * 0.5;
                em += m * m; es += s * s;
            }
            mid[b] = (float)(10 * Math.Log10(em / block + 1e-10));
            ratio[b] = (float)(10 * Math.Log10((em + 1e-10) / (es + 1e-10)));
        }
        // silence says nothing either way: it gets a low, neutral value
        var sortedMid = (float[])mid.Clone(); Array.Sort(sortedMid);
        var sortedRatio = (float[])ratio.Clone(); Array.Sort(sortedRatio);
        float floor = sortedMid[(int)(blocks * 0.15)] + 6, quiet = sortedRatio[(int)(blocks * 0.10)];
        var gated = new float[blocks];
        for (int i = 0; i < blocks; i++) gated[i] = mid[i] > floor ? Math.Min(ratio[i], 40) : quiet;
        // 250 ms centred moving average: a word is longer than a block
        var smooth = new float[blocks];
        for (int i = 0; i < blocks; i++)
        {
            double acc = 0; int cnt = 0;
            for (int k = Math.Max(0, i - 2); k <= Math.Min(blocks - 1, i + 2); k++) { acc += gated[k]; cnt++; }
            smooth[i] = (float)(acc / cnt);
        }
        return smooth;
    }
}

/// <summary>
/// Finds where a subtitle's lines fall on the speech: for every shift (all at once, by FFT) the
/// Pearson correlation between the subtitle's on-screen track and the dialogue track, inside the
/// part of the film that was read. A placement is trusted only when it clearly beats every other
/// placement more than 2 s away; the usual frame-rate mix-ups (23.976 ↔ 25 ↔ 24) are tried as
/// stretches and must clearly beat the plain shift. Tuned on Tears of Steel with its official
/// subtitles: the right placement at r≈0.3 with a margin of ≈0.1, wrong windows below 0.01.
/// </summary>
public static class SubtitleAligner
{
    private static readonly double[] Ratios = { 1.0, 25 / 23.976, 23.976 / 25, 25.0 / 24, 24.0 / 25, 24 / 23.976, 23.976 / 24 };

    /// <summary>
    /// The placement, then — when at least 10 minutes were read — a finer one: the two halves are
    /// aligned on their own (±6 s) and the drift between them gives the exact stretch. Standard
    /// frame-rate pairs differ by as little as 0.1 %, which is still 7 s by the end of a 2-hour film.
    /// </summary>
    public static AlignResult? Align(IReadOnlyList<SubtitleCue> cues, SpeechTrack speech, double maxShift = 120)
    {
        var result = AlignCore(cues, speech, maxShift, plainOnly: false, log: true);
        if (result is not { Confident: true } || speech.Speech.Length * speech.Step < 600) return result;
        int half = speech.Speech.Length / 2;
        var first = new SpeechTrack(speech.Start, speech.Step, speech.Speech[..half]);
        var second = new SpeechTrack(speech.Start + half * speech.Step, speech.Step, speech.Speech[half..]);
        double c1 = first.Start + first.Speech.Length * first.Step / 2, c2 = second.Start + second.Speech.Length * second.Step / 2;
        // a few rounds: each removes most of the drift that is left (a drift blurs the halves' own placement)
        for (int round = 0; round < 3; round++)
        {
            var moved = Apply(cues, result);
            var a = AlignCore(moved, first, 6, plainOnly: true, log: false);
            var b = AlignCore(moved, second, 6, plainOnly: true, log: false);
            if (a is not { Score: >= 0.1, Margin: >= 0.02 } || b is not { Score: >= 0.1, Margin: >= 0.02 }) break;
            // below ~0.35 s the halves disagree by measuring noise, not by a drift
            if (Math.Abs(b.Offset - a.Offset) < 0.35) break;
            double k = (b.Offset - a.Offset) / (c2 - c1);
            if (Math.Abs(k) > 0.01) break; // more than 1 %: not a drift, something odd
            result = result with { Ratio = result.Ratio * (1 + k), Offset = result.Offset * (1 + k) + a.Offset - k * c1 };
            Log.Info(string.Create(CultureInfo.InvariantCulture,
                $"subsync: refined by halves ({a.Offset:+0.00;-0.00} s / {b.Offset:+0.00;-0.00} s) → shift {result.Offset:+0.00;-0.00} s × {result.Ratio:0.00000}"));
        }
        return result;
    }

    private static AlignResult? AlignCore(IReadOnlyList<SubtitleCue> cues, SpeechTrack speech, double maxShift, bool plainOnly, bool log)
    {
        if (cues.Count < 15) return null;
        double step = speech.Step;
        int shiftFrames = (int)(maxShift / step);
        double horizon = Math.Max(speech.End, cues[^1].End * 1.05) + maxShift;
        int len = (int)(horizon / step) + 1;
        int n = 1;
        while (n < len + shiftFrames) n <<= 1;

        // dialogue track centred within the window read; the window's own mask for the per-shift statistics
        int w0 = (int)Math.Round(speech.Start / step), nw = speech.Speech.Length;
        double mean = 0;
        foreach (var v in speech.Speech) mean += v;
        mean /= nw;
        double sumF2 = 0;
        var a = new Complex[n];
        var mask = new Complex[n];
        for (int i = 0; i < nw && w0 + i < n; i++)
        {
            double v = speech.Speech[i] - mean;
            a[w0 + i] = v;
            mask[w0 + i] = 1;
            sumF2 += v * v;
        }
        if (sumF2 <= 0) return null;
        Fft(a, false);
        Fft(mask, false);

        var perRatio = new List<AlignResult>();
        foreach (var ratio in plainOnly ? Ratios[..1] : Ratios)
        {
            var s = new Complex[n];
            foreach (var c in cues)
            {
                int from = (int)(c.Start * ratio / step), to = (int)(c.End * ratio / step);
                for (int k = Math.Max(0, from); k <= to && k < len; k++) s[k] = 1;
            }
            Fft(s, false);
            var fs = new Complex[n];
            var ms = new Complex[n];
            for (int k = 0; k < n; k++)
            {
                var sc = Complex.Conjugate(s[k]);
                fs[k] = a[k] * sc;
                ms[k] = mask[k] * sc;
            }
            Fft(fs, true);
            Fft(ms, true);

            // r[d]: the subtitle moved by d frames against the dialogue, inside the window
            var r = new double[2 * shiftFrames + 1];
            for (int d = -shiftFrames; d <= shiftFrames; d++)
            {
                int idx = (d + n) % n;
                double on = ms[idx].Real;          // subtitle frames inside the window at this shift
                double frac = on / nw;
                if (frac < 0.06 || frac > 0.94) continue; // all on or all off: says nothing
                double variance = on - on * on / nw;
                r[d + shiftFrames] = fs[idx].Real / Math.Sqrt(sumF2 * variance);
            }
            int best = 0;
            for (int i = 1; i < r.Length; i++) if (r[i] > r[best]) best = i;
            double second = 0;
            int far = (int)(2 / step);
            for (int i = 0; i < r.Length; i++) if (Math.Abs(i - best) > far && r[i] > second) second = r[i];
            perRatio.Add(new AlignResult((best - shiftFrames) * step, ratio, r[best], r[best] - second));
        }

        var plain = perRatio[0];
        if (plainOnly) return plain;
        var stretched = perRatio.Skip(1).MaxBy(x => x.Score)!;
        // a stretch has to earn it: frame-rate mix-ups are rarer than a plain offset
        var result = stretched.Score >= plain.Score + 0.015 && stretched.Margin >= 0.04 ? stretched : plain;
        if (log) Log.Info(string.Create(CultureInfo.InvariantCulture,
            $"subsync: shift {result.Offset:+0.00;-0.00} s × {result.Ratio:0.0000}, r={result.Score:0.000}, margin={result.Margin:0.000} (plain {plain.Offset:+0.00;-0.00} s r={plain.Score:0.000}; best stretch {stretched.Ratio:0.0000} r={stretched.Score:0.000}) → {(result.Confident ? "confident" : "not confident")}"));
        return result;
    }

    /// <summary>
    /// The stretch of a film with the most dialogue (by the subtitle's own lines): what to read when
    /// only part of a streamed film is read.
    /// </summary>
    public static double DensestWindow(IReadOnlyList<SubtitleCue> cues, double length, double duration)
    {
        double end = duration > 0 ? duration : cues.Count > 0 ? cues[^1].End : 0;
        if (cues.Count == 0 || end <= length + 30) return 0;
        double bestStart = 30, bestCover = -1;
        for (double t = 30; t + length <= end; t += 15)
        {
            double cover = 0;
            foreach (var c in cues)
            {
                double s = Math.Max(c.Start, t), e = Math.Min(c.End, t + length);
                if (e > s) cover += e - s;
            }
            if (cover > bestCover) { bestCover = cover; bestStart = t; }
        }
        return bestStart;
    }

    public static List<SubtitleCue> Apply(IEnumerable<SubtitleCue> cues, AlignResult r) =>
        cues.Select(c => c with { Start = Math.Max(0, c.Start * r.Ratio + r.Offset), End = Math.Max(0.05, c.End * r.Ratio + r.Offset) })
            .Where(c => c.End > 0.05).ToList();

    /// <summary>In-place radix-2 FFT (inverse when <paramref name="inverse"/>, scaled by 1/n).</summary>
    private static void Fft(Complex[] x, bool inverse)
    {
        int n = x.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) (x[i], x[j]) = (x[j], x[i]);
        }
        for (int size = 2; size <= n; size <<= 1)
        {
            double angle = 2 * Math.PI / size * (inverse ? 1 : -1);
            var w = new Complex(Math.Cos(angle), Math.Sin(angle));
            for (int i = 0; i < n; i += size)
            {
                var wk = Complex.One;
                for (int k = 0; k < size / 2; k++)
                {
                    var u = x[i + k];
                    var t = x[i + k + size / 2] * wk;
                    x[i + k] = u + t;
                    x[i + k + size / 2] = u - t;
                    wk *= w;
                }
            }
        }
        if (inverse) for (int i = 0; i < n; i++) x[i] /= n;
    }
}
