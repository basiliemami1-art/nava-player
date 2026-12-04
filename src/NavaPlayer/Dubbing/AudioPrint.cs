using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Numerics;
using NavaPlayer.Services;

namespace NavaPlayer.Dubbing;

/// <summary>
/// A soundtrack's fingerprint for lining two versions of a film up: every 20 ms, the energy of four
/// frequency bands of the middle (L+R) and of the sides (L−R) of the stereo mix. A dub replaces the
/// voices, which sit in the middle; the music and effects — the same in both versions — fill the
/// sides, so the side bands match between the original and the dub even though nobody says the same
/// words. (A mono dub has no sides; then the middle bands carry it.)
/// </summary>
public sealed class AudioPrint
{
    public const double Step = 0.02;
    public const int Bands = 4;
    public const int Dims = Bands * 2;          // mid bands, then side bands
    private const int Rate = 8000;
    private const int Hop = 160;                // 20 ms
    private const int Win = 256;                // 32 ms

    /// <summary>Time of the first frame, in the file's own seconds.</summary>
    public double Start { get; }
    public int Frames { get; }
    /// <summary>dB per frame and dimension: [frame × Dims + d].</summary>
    public float[] Raw { get; }

    public AudioPrint(double start, float[] raw)
    {
        Start = start;
        Raw = raw;
        Frames = raw.Length / Dims;
    }

    public double End => Start + Frames * Step;

    /// <summary>
    /// Median level of the sides against the middle (dB, where there is sound): far below zero means
    /// a mono (or near-mono) mix whose sides say nothing.
    /// </summary>
    public double SideLevel()
    {
        var diffs = new List<float>(Frames / 4);
        for (int f = 0; f < Frames; f += 4)
        {
            double m = 0, s = 0;
            for (int b = 0; b < Bands; b++) { m += Math.Pow(10, Raw[f * Dims + b] / 10); s += Math.Pow(10, Raw[f * Dims + Bands + b] / 10); }
            if (m < 1e-7) continue; // silence
            diffs.Add((float)(10 * Math.Log10((s + 1e-12) / m)));
        }
        if (diffs.Count == 0) return -99;
        diffs.Sort();
        return diffs[diffs.Count / 2];
    }

    /// <summary>Joins prints of neighbouring stretches (decoded piece by piece) into one.</summary>
    public static AudioPrint Join(IReadOnlyList<AudioPrint> parts)
    {
        if (parts.Count == 1) return parts[0];
        int total = (int)Math.Round((parts[^1].End - parts[0].Start) / Step);
        var raw = new float[total * Dims];
        Array.Fill(raw, -90f);
        foreach (var p in parts)
        {
            int at = (int)Math.Round((p.Start - parts[0].Start) / Step);
            int n = Math.Min(p.Frames, total - at);
            if (n > 0) Array.Copy(p.Raw, 0, raw, at * Dims, n * Dims);
        }
        return new AudioPrint(parts[0].Start, raw);
    }

    // ------------------------------------------------------------ reading a soundtrack

    /// <summary>
    /// The print of <paramref name="length"/> seconds from <paramref name="start"/> of a file or link
    /// (its track <paramref name="audioId"/>, or mpv's choice), read in one go: mpv's decoded sound
    /// comes through a pipe and is turned into the print as it arrives — nothing is written to disk,
    /// and one continuous decode keeps every frame in its exact place (separately seeked pieces
    /// would each start a few milliseconds off).
    /// </summary>
    public static Task<AudioPrint?> ReadAsync(string source, long? audioId, double start, double length,
        IReadOnlyDictionary<string, string>? headers, IProgress<double>? progress, CancellationToken ct) =>
        Task.Factory.StartNew(() => ReadStream(source, audioId, start, length, headers, progress, ct), ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    /// <summary>Several separate stretches of a link in one go (an EDL: the file is opened once).</summary>
    public static async Task<List<AudioPrint>?> ReadWindowsAsync(string source, long? audioId, IReadOnlyList<(double Start, double Length)> windows,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        if (windows.Count == 0) return new();
        var edl = "edl://" + string.Join(";", windows.Select(w => Edl(source) + ",start=" + MpvJob.Num(w.Start) + ",length=" + MpvJob.Num(w.Length)));
        var all = await ReadAsync(edl, audioId, 0, windows.Sum(w => w.Length), headers, null, ct);
        if (all == null) return null;
        var list = new List<AudioPrint>();
        int at = 0;
        foreach (var (s, l) in windows)
        {
            int n = Math.Min((int)Math.Round(l / Step), all.Frames - at);
            if (n <= 0) break;
            var raw = new float[n * Dims];
            Array.Copy(all.Raw, at * Dims, raw, 0, n * Dims);
            list.Add(new AudioPrint(s, raw));
            at += (int)Math.Round(l / Step);
        }
        return list;
    }

    /// <summary>A path for an EDL line: "%bytes%path" keeps commas and semicolons in it harmless.</summary>
    public static string Edl(string path) => "%" + System.Text.Encoding.UTF8.GetByteCount(path).ToString(CultureInfo.InvariantCulture) + "%" + path;

    private static AudioPrint? ReadStream(string source, long? audioId, double start, double length, IReadOnlyDictionary<string, string>? headers,
        IProgress<double>? progress, CancellationToken ct)
    {
        var name = "nava-dubsync-" + Guid.NewGuid().ToString("N");
        using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 1 << 20, 0);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        string? error = null;
        var decode = Task.Factory.StartNew(() =>
        {
            using var job = new MpvJob(headers);
            job.Set("vo", "null").Set("vid", "no").Set("audio-display", "no")
               .Set("ao", "pcm").Set("ao-pcm-file", @"\\.\pipe\" + name).Set("ao-pcm-waveheader", "no")
               .Set("audio-format", "s16").Set("audio-samplerate", Rate.ToString(CultureInfo.InvariantCulture)).Set("audio-channels", "stereo")
               .Set("cache", "yes").Set("demuxer-max-bytes", "16MiB").Set("demuxer-readahead-secs", "5");
            if (start > 0) job.Set("start", MpvJob.Num(start));
            if (length > 0) job.Set("length", MpvJob.Num(length + Win / (double)Rate));
            if (audioId != null) job.Set("aid", audioId.Value.ToString(CultureInfo.InvariantCulture));
            error = job.Run(source, cts.Token, limit: TimeSpan.FromHours(1));
            // mpv closes the pipe when it is done; should it never have opened it, stop waiting
            if (!pipe.IsConnected) cts.Cancel();
        }, cts.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        var frames = new List<float>(length > 0 ? (int)Math.Min(int.MaxValue / 2, length / Step * Dims + 64) : 1 << 20);
        try
        {
            pipe.WaitForConnectionAsync(cts.Token).GetAwaiter().GetResult();
            var buf = new byte[1 << 20];
            int have = 0;                 // bytes in buf
            var x = new Complex[Win];
            var row = new float[Dims];
            int maxFrames = length > 0 ? (int)Math.Round(length / Step) : int.MaxValue;
            long lastReport = 0;
            while (frames.Count / Dims < maxFrames)
            {
                int n = pipe.Read(buf, have, buf.Length - have);
                if (n <= 0) break;
                have += n;
                int pos = 0;
                while (have - pos >= Win * 4 && frames.Count / Dims < maxFrames)
                {
                    Frame(buf, pos, x, row);
                    frames.AddRange(row);
                    pos += Hop * 4;
                }
                Buffer.BlockCopy(buf, pos, buf, 0, have - pos);
                have -= pos;
                if (progress != null && length > 0 && Environment.TickCount64 - lastReport > 500)
                {
                    lastReport = Environment.TickCount64;
                    progress.Report(Math.Min(1, frames.Count / (double)Dims * Step / length));
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { /* mpv ended without opening the pipe */ }
        catch (IOException) { /* the pipe closed */ }
        finally
        {
            // enough read (or nothing more coming): closing our end makes a still-writing mpv stop
            cts.Cancel();
            try { pipe.Dispose(); } catch { /* already closed */ }
            try { decode.Wait(TimeSpan.FromSeconds(30)); } catch { /* reported below */ }
        }
        ct.ThrowIfCancellationRequested();
        if (error != null && error != "cancelled") Log.Info($"dubsync: reading the sound failed: {error}");
        int count = frames.Count / Dims;
        if (count < 50) return null;
        progress?.Report(1);
        return new AudioPrint(start, frames.GetRange(0, count * Dims).ToArray());
    }

    private static readonly Complex[] Twiddle = MakeTwiddle();
    private static readonly double[] Hann = Enumerable.Range(0, Win).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / Win)).ToArray();
    // bins of 31.25 Hz: 62–250, 250–600, 600–1500, 1500–3800 Hz
    private static readonly int[] BandEdges = { 2, 8, 19, 48, 122 };

    /// <summary>One frame (Win stereo s16 samples at <paramref name="o"/>): the band levels of the middle and the sides.</summary>
    private static void Frame(byte[] bytes, int o, Complex[] x, float[] row)
    {
        for (int i = 0; i < Win; i++)
        {
            int p = o + i * 4;
            double l = (short)(bytes[p] | (bytes[p + 1] << 8)) / 32768.0;
            double rr = (short)(bytes[p + 2] | (bytes[p + 3] << 8)) / 32768.0;
            // middle and sides in one transform: x = M + iS
            x[i] = new Complex((l + rr) * 0.5 * Hann[i], (l - rr) * 0.5 * Hann[i]);
        }
        Fft(x);
        for (int b = 0; b < Bands; b++)
        {
            double em = 0, es = 0;
            for (int k = BandEdges[b]; k < BandEdges[b + 1]; k++)
            {
                var a = x[k];
                var c = Complex.Conjugate(x[Win - k]);
                var m = (a + c) * 0.5;                       // spectrum of M
                var s = (a - c) * new Complex(0, -0.5);      // spectrum of S
                em += m.Real * m.Real + m.Imaginary * m.Imaginary;
                es += s.Real * s.Real + s.Imaginary * s.Imaginary;
            }
            row[b] = (float)(10 * Math.Log10(em + 1e-9));
            row[Bands + b] = (float)(10 * Math.Log10(es + 1e-9));
        }
    }

    private static Complex[] MakeTwiddle()
    {
        var t = new Complex[Win / 2];
        for (int i = 0; i < t.Length; i++) t[i] = Complex.FromPolarCoordinates(1, -2 * Math.PI * i / Win);
        return t;
    }

    private static void Fft(Complex[] x)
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
            int half = size / 2, stride = n / size;
            for (int i = 0; i < n; i += size)
                for (int k = 0; k < half; k++)
                {
                    var t = x[i + k + half] * Twiddle[k * stride];
                    x[i + k + half] = x[i + k] - t;
                    x[i + k] += t;
                }
        }
    }

    // ------------------------------------------------------------ features for matching

    /// <summary>
    /// The dimensions to match on, prepared: each band's level minus its own average over the
    /// second around it (what changes, not how loud the mix is), limited, scaled to unit spread;
    /// silence is neutral (0). <paramref name="useSides"/>: the four side bands plus the lowest middle
    /// band (music and effects); otherwise the four middle bands.
    /// </summary>
    /// <summary>What <see cref="Features"/> worked out for the whole print, for <see cref="LocalFeature"/>.</summary>
    public sealed class Scale
    {
        public required int[] Pick;
        public required float[] Total;
        public required float Silent;
        public required double[] Sd;
    }

    public float[] Features(bool useSides, out int dims) => Features(useSides, out dims, out _);

    /// <summary>
    /// Feature <paramref name="di"/> of frame <paramref name="f"/> with its local mean taken only from
    /// frames in [<paramref name="lo"/>, <paramref name="hi"/>): beside a cut, the sound across it
    /// must not colour the level a frame is measured against.
    /// </summary>
    public float LocalFeature(Scale s, int f, int di, int lo, int hi)
    {
        if (f < 0 || f >= Frames || f < lo || f >= hi || s.Total[f] < s.Silent) return 0;
        int d = s.Pick[di];
        int a = Math.Max(Math.Max(0, lo), f - 25), b = Math.Min(Math.Min(Frames, hi), f + 26);
        double m = 0;
        for (int k = a; k < b; k++) m += Raw[k * Dims + d];
        m /= b - a;
        return (float)(Math.Clamp(Raw[f * Dims + d] - m, -15, 15) / s.Sd[di]);
    }

    public float[] Features(bool useSides, out int dims, out Scale scale)
    {
        int[] pick = useSides ? new[] { Bands, Bands + 1, Bands + 2, Bands + 3, 0 } : new[] { 0, 1, 2, 3 };
        dims = pick.Length;
        int n = Frames;
        var outp = new float[n * dims];
        // silence: the whole middle far below the film's usual level
        var total = new float[n];
        for (int f = 0; f < n; f++)
        {
            double e = 0;
            for (int b = 0; b < Bands; b++) e += Math.Pow(10, Raw[f * Dims + b] / 10);
            total[f] = (float)(10 * Math.Log10(e + 1e-12));
        }
        var sorted = (float[])total.Clone();
        Array.Sort(sorted);
        float silent = Math.Max(sorted[Math.Min(n - 1, (int)(n * 0.5))] - 35, -80);
        const int half = 25; // ±0.5 s
        var col = new double[n];
        var pre = new double[n + 1];
        var sds = new double[dims];
        for (int di = 0; di < dims; di++)
        {
            int d = pick[di];
            for (int f = 0; f < n; f++) col[f] = Raw[f * Dims + d];
            for (int f = 0; f < n; f++) pre[f + 1] = pre[f] + col[f];
            double sum2 = 0; int cnt = 0;
            for (int f = 0; f < n; f++)
            {
                int a = Math.Max(0, f - half), b = Math.Min(n, f + half + 1);
                double v = col[f] - (pre[b] - pre[a]) / (b - a);
                v = Math.Clamp(v, -15, 15);
                if (total[f] < silent) v = 0;
                outp[f * dims + di] = (float)v;
                if (v != 0) { sum2 += v * v; cnt++; }
            }
            double sd = cnt > 10 ? Math.Sqrt(sum2 / cnt) : 1;
            if (sd < 1e-6) sd = 1;
            sds[di] = sd;
            for (int f = 0; f < n; f++) outp[f * dims + di] = (float)(outp[f * dims + di] / sd);
        }
        scale = new Scale { Pick = pick, Total = total, Silent = silent, Sd = sds };
        return outp;
    }
}
