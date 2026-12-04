using System.Globalization;
using NavaPlayer.Services;

namespace NavaPlayer.Dubbing;

/// <summary>A stretch of the video and where it starts in the dub: dub time = DubStart + (v − VideoStart) × ratio.</summary>
public sealed record DubSegment(double VideoStart, double VideoEnd, double DubStart);

/// <summary>A stretch of the video the dub has no sound for (a cut in the dubbed version, or before it begins).</summary>
public sealed record DubGap(double Start, double End)
{
    public double Length => End - Start;
}

/// <summary>How the dub's sound maps onto the video.</summary>
public sealed record DubMap(double Ratio, List<DubSegment> Segments, List<DubGap> Gaps, double Score, double Coverage)
{
    /// <summary>One piece at the same speed: a plain audio delay does it, no new file needed.</summary>
    public bool IsPlainShift => Segments.Count == 1 && Math.Abs(Ratio - 1) < 2e-5;

    /// <summary>For a plain shift: mpv's audio-delay (positive = the dub plays later).</summary>
    public double Delay => -(Segments[0].DubStart - Segments[0].VideoStart);
}

/// <summary>
/// Lines a dub up with the video by their soundtracks (see <see cref="AudioPrint"/>): each minute of
/// the video is looked for in the whole dub (normalised correlation of the prints), at the speed
/// differences a PAL or 24-frame transfer brings (25/23.976, 24/25, …). Minutes that agree form runs;
/// a step between two runs is a cut — material one version has and the other lacks, which
/// censored dubs often have — and its exact place is found frame by frame (20 ms). The result is
/// the map of dub pieces to video stretches, with the gaps where the dub has nothing.
/// </summary>
public static class DubAligner
{
    private static readonly double[] Ratios = { 1.0, 25 / 23.976, 23.976 / 25, 25.0 / 24, 24.0 / 25, 24 / 23.976, 23.976 / 24 };
    private const int Coarse = 10;                    // 50 Hz → 5 Hz for the search
    private const double CStep = AudioPrint.Step * Coarse;
    private const double ChunkSeconds = 60;
    // tuned on test films (see DubSyncTests): a true match scores 0.3–0.8, wrong placements stay under 0.15
    private const double MinScore = 0.22, MinMargin = 0.07;
    /// <summary>Test switch: log the cut search.</summary>
    public static bool Diagnostics;

    public sealed record Chunk(double V0, int Frames, double Score, double Margin, double Offset, bool Confident);

    public sealed class Result
    {
        public DubMap? Map { get; init; }
        public string? Failure { get; init; }
        /// <summary>Video stretches whose sound is needed to place a cut exactly (links are read in parts).</summary>
        public List<(double Start, double End)> Needs { get; init; } = new();
        public List<Chunk> Chunks { get; init; } = new();
        public bool UsedSides { get; init; }
    }

    private sealed class Track
    {
        public required double Start;
        public required int Frames;
        public required float[] F;       // 50 Hz, [frame × dims]
        public required float[] C;       // 5 Hz
        public int CFrames => C.Length / Dims;
        public required int Dims;
        public required AudioPrint P;    // for features measured within limits (beside a cut)
        public required AudioPrint.Scale S;
        public double End => Start + Frames * AudioPrint.Step;
    }

    public static Result Align(IReadOnlyList<AudioPrint> video, AudioPrint dub, double videoDuration, double dubDuration)
    {
        double vSide = video.Count == 0 ? -99 : video.Max(v => v.SideLevel()), dSide = dub.SideLevel();
        bool sides = vSide > -24 && dSide > -24;
        Log.Info(Inv($"dubsync: sides {vSide:0.0} dB (video) / {dSide:0.0} dB (dub) → matching on {(sides ? "the sides (music and effects)" : "the middle")}"));

        var vt = video.Select(p => Prepare(p, sides)).ToList();
        var dt = Prepare(dub, sides);
        int dims = dt.Dims;

        // the minutes of the video to look for
        var chunks = new List<(Track T, int C0, int Len)>();
        foreach (var t in vt)
        {
            int per = (int)(ChunkSeconds / CStep);
            for (int c0 = 0; c0 + per / 2 <= t.CFrames; c0 += per)
            {
                int len = Math.Min(per, t.CFrames - c0);
                if (SoundFraction(t.C, dims, c0, len) >= 0.3) chunks.Add((t, c0, len));
            }
        }
        if (chunks.Count < 2) return new Result { Failure = L.T("صدای کافی برای مقایسه خوانده نشد", "Not enough audio could be read to compare"), UsedSides = sides };

        // the speed: a few minutes spread over the film, tried at every ratio
        var probes = Enumerable.Range(0, Math.Min(8, chunks.Count)).Select(i => chunks[(int)((i + 0.5) * chunks.Count / Math.Min(8, chunks.Count))]).ToList();
        double bestRatio = 1, bestSum = -1;
        var resampled = new Dictionary<double, float[]>();
        foreach (var r in Ratios)
        {
            var e = Resample(dt.C, dims, r);
            resampled[r] = e;
            double sum = 0;
            foreach (var (t, c0, len) in probes)
            {
                var (_, s1, s2) = Search(t.C, c0, len, e, dims, t.Start / CStep, int.MinValue, int.MaxValue);
                if (s1 - s2 >= MinMargin * 0.5) sum += s1;
            }
            Log.Info(Inv($"dubsync: speed {r:0.00000}: {sum:0.000}"));
            if (sum > bestSum * (r == 1 ? 1 : 1.08)) { bestSum = sum; bestRatio = r; } // a speed change has to earn it
        }
        double ratio = bestRatio;
        var er = resampled[ratio];

        // every minute, its best placement (in the dub, at this speed)
        var found = new List<Chunk>();
        foreach (var (t, c0, len) in chunks)
        {
            var (lag, s1, s2) = Search(t.C, c0, len, er, dims, t.Start / CStep, int.MinValue, int.MaxValue);
            double v0 = t.Start + c0 * CStep;
            bool ok = s1 >= MinScore && s1 - s2 >= MinMargin;
            double offset = lag * CStep; // video-scale: dub time = ratio × (v + offset)
            if (ok) offset = Refine(t, c0 * Coarse, len * Coarse, dt, ratio, offset);
            found.Add(new Chunk(v0, len * Coarse, s1, s1 - s2, offset * ratio, ok));
        }
        foreach (var c in found)
            Log.Info(Inv($"dubsync: {c.V0,7:0} s: {(c.Confident ? "match" : "  -  ")} offset {c.Offset:+0.000;-0.000} s, r={c.Score:0.000}, margin={c.Margin:0.000}"));

        var good = found.Where(c => c.Confident).OrderBy(c => c.V0).ToList();
        double coverage = (double)good.Count / found.Count;
        if (good.Count < Math.Min(3, found.Count) || coverage < 0.35)
            return new Result
            {
                Failure = good.Count == 0 ? L.T("صدای این دوبله با این ویدیو جور نشد (شاید فیلم یا قسمت دیگری است)", "This dub's audio didn't match this video (maybe it's another film or episode)")
                    : L.T("فقط بخش کمی از دوبله با ویدیو جور شد؛ هم‌زمانی مطمئن نیست", "Only a small part of the dub matched the video; the sync isn't reliable"),
                Chunks = found, UsedSides = sides,
            };

        // runs of minutes that agree; a lone minute that disagrees with both sides is noise
        var runs = new List<List<Chunk>>();
        foreach (var c in good)
        {
            if (runs.Count > 0 && Math.Abs(c.Offset - Predict(runs[^1], c.V0)) < 0.3) runs[^1].Add(c);
            else runs.Add(new List<Chunk> { c });
        }
        for (int i = runs.Count - 1; i >= 0 && runs.Count > 1; i--)
        {
            if (runs[i].Count > 1) continue;
            var c = runs[i][0];
            bool between = i > 0 && i < runs.Count - 1 && Math.Abs(Predict(runs[i - 1], c.V0) - Predict(runs[i + 1], c.V0)) < 0.3;
            if (between || c.Score < 0.4) runs.RemoveAt(i);
        }
        // neighbours that now agree again join up
        for (int i = runs.Count - 1; i > 0; i--)
            if (Math.Abs(Predict(runs[i - 1], runs[i][0].V0) - runs[i][0].Offset) < 0.3) { runs[i - 1].AddRange(runs[i]); runs.RemoveAt(i); }

        // the exact speed: a drift shared by all runs (rounding of the transfer's frame rate). Each
        // pass measures the drift, re-places every matched minute at the corrected speed, and so on.
        var where = new Dictionary<double, (Track T, int C0, int Len)>();
        foreach (var c in chunks) where[c.T.Start + c.C0 * CStep] = c;
        double rc = ratio, drift = 0;
        for (int pass = 0; pass < 3; pass++)
        {
            drift = Slope(runs);
            if (Math.Abs(drift) > 0.003) { drift = 0; break; }
            double rf2 = rc + drift;
            runs = runs.Select(run => run.Select(c =>
            {
                var (t, c0, len) = where[c.V0];
                double vc = c.V0 + len * CStep / 2;
                double guess = (rc * vc + c.Offset) / rf2 - vc;
                double off = Refine(t, c0 * Coarse, len * Coarse, dt, rf2, guess);
                return c with { Offset = off * rf2 };
            }).ToList()).ToList();
            rc = rf2;
            if (Math.Abs(drift) < 2e-6) break;
        }
        drift = Slope(runs);
        double rf = rc + drift;
        // a standard speed (or none) it is, when the difference is within what the measure can tell
        // over the stretch it saw (40 ms from end to end): transfers use these exact ratios
        double span = Math.Max(60, good[^1].V0 - good[0].V0);
        foreach (var std in Ratios)
            if (Math.Abs(rf - std) < Math.Max(5e-6, 0.04 / span)) { rf = std; break; }
        var a = runs.Select(run => run.Sum(c => c.Score * c.Score * (c.Offset + (rc - rf) * (c.V0 + ChunkSeconds / 2))) / run.Sum(c => c.Score * c.Score)).ToList();
        Log.Info(Inv($"dubsync: speed {rf:0.000000} ({runs.Count} run(s), measured {rc + drift:0.000000})"));

        // the cuts between runs, frame by frame
        var needs = new List<(double, double)>();
        var bounds = new List<(double EndA, double StartB)>();
        for (int k = 0; k + 1 < runs.Count; k++)
        {
            double lo = runs[k][^1].V0, hi = runs[k + 1][0].V0 + ChunkSeconds;
            double delta = a[k + 1] - a[k];
            double gap = delta < 0 ? -delta / rf : 0;
            if (hi - lo < gap + 2) hi = lo + gap + 2;
            if (!Covered(vt, lo, hi)) needs.Add((lo, hi));
            bounds.Add(FindCut(vt, dt, rf, a[k], a[k + 1], lo, hi, gap));
        }

        // the pieces, from the start of the video to its end
        var segments = new List<DubSegment>();
        var gaps = new List<DubGap>();
        double end = videoDuration > 0 ? videoDuration : video.Max(v => v.End);
        for (int k = 0; k < runs.Count; k++)
        {
            double v0 = k == 0 ? 0 : bounds[k - 1].StartB;
            double v1 = k == runs.Count - 1 ? end : bounds[k].EndA;
            double d0 = a[k] + rf * v0;
            if (d0 < 0) { double skip = -d0 / rf; v0 += skip; d0 = 0; }                  // the dub begins later
            double d1 = a[k] + rf * v1;
            if (dubDuration > 0 && d1 > dubDuration) v1 = (dubDuration - a[k]) / rf;      // the dub ends sooner
            if (v1 - v0 < 0.05) continue;
            segments.Add(new DubSegment(v0, v1, d0));
        }
        double cursor = 0;
        foreach (var s in segments)
        {
            if (s.VideoStart - cursor > 0.05) gaps.Add(new DubGap(cursor, s.VideoStart));
            cursor = s.VideoEnd;
        }
        if (end - cursor > 0.5) gaps.Add(new DubGap(cursor, end));
        foreach (var s in segments) Log.Info(Inv($"dubsync: video {s.VideoStart:0.00}–{s.VideoEnd:0.00} s ← dub {s.DubStart:0.00} s"));
        foreach (var g in gaps) Log.Info(Inv($"dubsync: no dub for {g.Start:0.00}–{g.End:0.00} s ({g.Length:0.00} s)"));

        return new Result
        {
            Map = new DubMap(rf, segments, gaps, good.Average(c => c.Score), coverage),
            Needs = needs, Chunks = found, UsedSides = sides,
        };
    }

    /// <summary>The drift shared by the runs: least squares of offset against time, each run around its own mean.</summary>
    private static double Slope(List<List<Chunk>> runs)
    {
        // weighted by how clearly each minute matched: one that holds part of a cut has a weaker,
        // slightly pulled placement
        double sxx = 0, sxy = 0;
        foreach (var run in runs)
        {
            if (run.Count < 2) continue;
            double sw = run.Sum(c => c.Score * c.Score);
            double mv = run.Sum(c => c.Score * c.Score * c.V0) / sw, mo = run.Sum(c => c.Score * c.Score * c.Offset) / sw;
            foreach (var c in run)
            {
                double w = c.Score * c.Score;
                sxx += w * (c.V0 - mv) * (c.V0 - mv);
                sxy += w * (c.V0 - mv) * (c.Offset - mo);
            }
        }
        return sxx > 0 ? sxy / sxx : 0;
    }

    /// <summary>A run's offset extended to time v (its own drift, when it is long enough to show one).</summary>
    private static double Predict(List<Chunk> run, double v)
    {
        if (run.Count < 3) return run[^1].Offset;
        double mv = run.Average(c => c.V0), mo = run.Average(c => c.Offset);
        double sxx = run.Sum(c => (c.V0 - mv) * (c.V0 - mv)), sxy = run.Sum(c => (c.V0 - mv) * (c.Offset - mo));
        double k = sxx > 0 ? Math.Clamp(sxy / sxx, -0.003, 0.003) : 0;
        return mo + k * (v - mv);
    }

    private static Track Prepare(AudioPrint p, bool sides)
    {
        var f = p.Features(sides, out int dims, out var scale);
        int frames = p.Frames, cf = frames / Coarse;
        var c = new float[cf * dims];
        for (int i = 0; i < cf; i++)
            for (int d = 0; d < dims; d++)
            {
                float s = 0;
                for (int k = 0; k < Coarse; k++) s += f[(i * Coarse + k) * dims + d];
                c[i * dims + d] = s / Coarse;
            }
        return new Track { Start = p.Start, Frames = frames, F = f, C = c, Dims = dims, P = p, S = scale };
    }

    private static double SoundFraction(float[] x, int dims, int from, int len)
    {
        int on = 0;
        for (int i = from; i < from + len; i++)
        {
            bool any = false;
            for (int d = 0; d < dims; d++) if (x[i * dims + d] != 0) { any = true; break; }
            if (any) on++;
        }
        return (double)on / len;
    }

    /// <summary>The dub's prints at video speed: sample j is the dub at ratio × j steps (linear interpolation).</summary>
    private static float[] Resample(float[] src, int dims, double ratio)
    {
        int n = src.Length / dims;
        if (Math.Abs(ratio - 1) < 1e-9) return src;
        int m = (int)((n - 1) / ratio);
        var dst = new float[m * dims];
        for (int j = 0; j < m; j++)
        {
            double x = j * ratio;
            int i = (int)x;
            float w = (float)(x - i);
            for (int d = 0; d < dims; d++)
                dst[j * dims + d] = src[i * dims + d] * (1 - w) + src[Math.Min(n - 1, i + 1) * dims + d] * w;
        }
        return dst;
    }

    /// <summary>
    /// Where the stretch [from, from+len) of x best fits in e: normalised correlation per dimension,
    /// averaged, for every lag (e index = base + i + lag). Returns the lag, its score and the best
    /// score more than 2 s away.
    /// </summary>
    private static (int Lag, double Score, double Second) Search(float[] x, int from, int len, float[] e, int dims, double baseIndex, int lagMin, int lagMax)
    {
        int en = e.Length / dims;
        int b0 = (int)Math.Round(baseIndex) + from;
        int jMin = Math.Max(0, lagMin == int.MinValue ? 0 : b0 + lagMin), jMax = Math.Min(en - len, lagMax == int.MaxValue ? en - len : b0 + lagMax);
        if (jMax < jMin) return (0, 0, 0);
        // the stretch: zero mean per dimension
        var c = new double[len * dims];
        var cc = new double[dims];
        for (int d = 0; d < dims; d++)
        {
            double m = 0;
            for (int i = 0; i < len; i++) m += x[(from + i) * dims + d];
            m /= len;
            for (int i = 0; i < len; i++) { double v = x[(from + i) * dims + d] - m; c[i * dims + d] = v; cc[d] += v * v; }
        }
        // running sums of e for each window's spread
        var s1 = new double[(en + 1) * dims];
        var s2 = new double[(en + 1) * dims];
        for (int j = 0; j < en; j++)
            for (int d = 0; d < dims; d++)
            {
                double v = e[j * dims + d];
                s1[(j + 1) * dims + d] = s1[j * dims + d] + v;
                s2[(j + 1) * dims + d] = s2[j * dims + d] + v * v;
            }
        var score = new double[jMax - jMin + 1];
        var num = new double[dims];
        for (int j = jMin; j <= jMax; j++)
        {
            Array.Clear(num);
            int eo = j * dims;
            for (int i = 0, ci = 0; i < len; i++, eo += dims, ci += dims)
                for (int d = 0; d < dims; d++) num[d] += c[ci + d] * e[eo + d];
            double sum = 0; int used = 0;
            for (int d = 0; d < dims; d++)
            {
                if (cc[d] < 1e-6) continue;
                double se = s1[(j + len) * dims + d] - s1[j * dims + d];
                double var = s2[(j + len) * dims + d] - s2[j * dims + d] - se * se / len;
                if (var < 1e-6) continue;
                sum += num[d] / Math.Sqrt(cc[d] * var);
                used++;
            }
            score[j - jMin] = used > 0 ? sum / used : 0;
        }
        int best = 0;
        for (int i = 1; i < score.Length; i++) if (score[i] > score[best]) best = i;
        int far = (int)(2 / CStep);
        double second = 0;
        for (int i = 0; i < score.Length; i++) if (Math.Abs(i - best) > far && score[i] > second) second = score[i];
        return (jMin + best - b0, score[best], second);
    }

    /// <summary>The placement of a matched minute to a fraction of a frame (±0.6 s around the coarse one, at 50 Hz).</summary>
    private static double Refine(Track t, int f0, int len, Track dub, double ratio, double offset)
    {
        int dims = t.Dims;
        len = Math.Min(len, t.Frames - f0);
        const int reach = 30;
        var scores = new double[2 * reach + 1];
        for (int k = -reach; k <= reach; k++)
        {
            double off = offset + k * AudioPrint.Step;
            double num = 0, nv = 0, nd = 0;
            for (int i = 0; i < len; i++)
            {
                double v = t.Start + (f0 + i) * AudioPrint.Step;
                double dIdx = ratio * (v + off) / AudioPrint.Step - dub.Start / AudioPrint.Step;
                int di = (int)Math.Floor(dIdx);
                if (di < 0 || di + 1 >= dub.Frames) continue;
                float w = (float)(dIdx - di);
                for (int d = 0; d < dims; d++)
                {
                    double a = t.F[(f0 + i) * dims + d];
                    double b = dub.F[di * dims + d] * (1 - w) + dub.F[(di + 1) * dims + d] * w;
                    num += a * b; nv += a * a; nd += b * b;
                }
            }
            scores[k + reach] = nv > 0 && nd > 0 ? num / Math.Sqrt(nv * nd) : 0;
        }
        int best = 0;
        for (int i = 1; i < scores.Length; i++) if (scores[i] > scores[best]) best = i;
        double frac = 0;
        if (best > 0 && best < scores.Length - 1)
        {
            double y0 = scores[best - 1], y1 = scores[best], y2 = scores[best + 1];
            double den = y0 - 2 * y1 + y2;
            if (Math.Abs(den) > 1e-12) frac = Math.Clamp(0.5 * (y0 - y2) / den, -0.5, 0.5);
        }
        return offset + (best - reach + frac) * AudioPrint.Step;
    }

    private static bool Covered(List<Track> vt, double lo, double hi)
    {
        double at = lo;
        foreach (var t in vt.OrderBy(t => t.Start))
        {
            if (t.Start > at + 0.1) continue;
            at = Math.Max(at, t.Start + t.Frames * AudioPrint.Step);
            if (at >= hi) return true;
        }
        return at >= hi;
    }

    /// <summary>
    /// The exact place of a cut between two runs (offsets a1, a2 in dub seconds, dub = rf·v + a).
    /// Every frame scores how well the video matches the dub under each run's mapping; the cut is
    /// where switching from the first mapping to the second (with the gap between, when the dub lacks
    /// material) collects the most agreement.
    /// </summary>
    private static (double EndA, double StartB) FindCut(List<Track> vt, Track dub, double rf, double a1, double a2, double lo, double hi, double gap)
    {
        int n = (int)((hi - lo) / AudioPrint.Step) + 1;
        var c1 = new double[n + 1];
        var c2 = new double[n + 1];
        for (int i = 0; i < n; i++)
        {
            double v = lo + i * AudioPrint.Step;
            c1[i + 1] = c1[i] + Sim(vt, dub, rf, a1, v);
            c2[i + 1] = c2[i] + Sim(vt, dub, rf, a2, v);
        }
        if (Diagnostics)
            for (int i = 0; i + 250 <= n; i += 250)
                Log.Info(Inv($"dubsync: cut search {lo + i * AudioPrint.Step:0}s: A {(c1[i + 250] - c1[i]) / 250:+0.000;-0.000}  B {(c2[i + 250] - c2[i]) / 250:+0.000;-0.000}"));
        int g = (int)Math.Round(gap / AudioPrint.Step);
        double best = double.NegativeInfinity; int at = 0;
        for (int t = 0; t + g <= n; t++)
        {
            double s = c1[t] + (c2[n] - c2[t + g]);
            if (s > best) { best = s; at = t; }
        }
        if (Diagnostics)
            for (int t = Math.Max(0, at - 1000); t + g <= n && t <= at + 1000; t += 100)
                Log.Info(Inv($"dubsync: cut at {lo + t * AudioPrint.Step:0.0}s: {c1[t] + (c2[n] - c2[t + g]):0.0}{(t == at ? " ←" : "")}"));
        // then to the frame: each candidate measured with every frame's level taken on its own side of
        // that candidate only (the video's and the dub's), so the sound across the cut cannot blur it
        const int reach = 75, margin = 30; // ±1.5 s; and the 0.5 s a level reaches, plus a little
        int r0 = Math.Max(0, at - reach - margin), r1 = Math.Min(n, at + g + reach + margin);
        double bestFine = double.NegativeInfinity; int fine = at;
        for (int t = Math.Max(r0, at - reach); t <= at + reach && t + g <= r1; t++)
        {
            double cut = lo + t * AudioPrint.Step, resume = cut + g * AudioPrint.Step, s = 0;
            for (int i = r0; i < t; i++) s += LocalSim(vt, dub, rf, a1, lo + i * AudioPrint.Step, double.NegativeInfinity, cut);
            for (int i = t + g; i < r1; i++) s += LocalSim(vt, dub, rf, a2, lo + i * AudioPrint.Step, resume, double.PositiveInfinity);
            if (s > bestFine) { bestFine = s; fine = t; }
        }
        if (Diagnostics) Log.Info(Inv($"dubsync: cut {lo + at * AudioPrint.Step:0.00}s → {lo + fine * AudioPrint.Step:0.00}s within the cut's own sides"));
        double endA = lo + fine * AudioPrint.Step;
        return (endA, endA + g * AudioPrint.Step);
    }

    /// <summary>Agreement of the video and the dub at video time v under dub = rf·v + a (0 where either is missing or silent).</summary>
    private static double Sim(List<Track> vt, Track dub, double rf, double a, double v)
    {
        var t = TrackAt(vt, v);
        if (t == null) return 0;
        int fi = (int)((v - t.Start) / AudioPrint.Step);
        double dIdx = (rf * v + a - dub.Start) / AudioPrint.Step;
        int di = (int)Math.Floor(dIdx);
        if (di < 0 || di + 1 >= dub.Frames) return 0;
        float w = (float)(dIdx - di);
        // the cosine of the two frames: bounded, so a few loud frames cannot outvote the rest
        double s = 0, na = 0, nb = 0;
        int dims = t.Dims;
        for (int d = 0; d < dims; d++)
        {
            double x = t.F[fi * dims + d], y = dub.F[di * dims + d] * (1 - w) + dub.F[(di + 1) * dims + d] * w;
            s += x * y; na += x * x; nb += y * y;
        }
        return na > 1e-6 && nb > 1e-6 ? s / Math.Sqrt(na * nb) : 0;
    }

    /// <summary>The piece of the video's sound that holds time v, the one with v farthest from its ends (read windows overlap).</summary>
    private static Track? TrackAt(List<Track> vt, double v)
    {
        Track? best = null;
        double room = -1;
        foreach (var x in vt)
        {
            if (v < x.Start || v >= x.End) continue;
            double r = Math.Min(v - x.Start, x.End - v);
            if (r > room) { room = r; best = x; }
        }
        return best;
    }

    /// <summary>
    /// <see cref="Sim"/> with each frame's level measured only between the limits (video seconds;
    /// on the dub, where they fall under dub = rf·v + a).
    /// </summary>
    private static double LocalSim(List<Track> vt, Track dub, double rf, double a, double v, double from, double to)
    {
        var t = TrackAt(vt, v);
        if (t == null) return 0;
        const double step = AudioPrint.Step;
        int fi = (int)((v - t.Start) / step);
        int vlo = double.IsInfinity(from) ? int.MinValue : (int)Math.Round((from - t.Start) / step);
        int vhi = double.IsInfinity(to) ? int.MaxValue : (int)Math.Round((to - t.Start) / step);
        double dIdx = (rf * v + a - dub.Start) / step;
        int di = (int)Math.Floor(dIdx);
        if (di < 0 || di + 1 >= dub.Frames) return 0;
        int dlo = double.IsInfinity(from) ? int.MinValue : (int)Math.Round((rf * from + a - dub.Start) / step);
        int dhi = double.IsInfinity(to) ? int.MaxValue : (int)Math.Round((rf * to + a - dub.Start) / step);
        float w = (float)(dIdx - di);
        double s = 0, na = 0, nb = 0;
        for (int d = 0; d < t.Dims; d++)
        {
            double x = t.P.LocalFeature(t.S, fi, d, vlo, vhi);
            double y = dub.P.LocalFeature(dub.S, di, d, dlo, dhi) * (1 - w) + dub.P.LocalFeature(dub.S, di + 1, d, dlo, dhi) * w;
            s += x * y; na += x * x; nb += y * y;
        }
        return na > 1e-6 && nb > 1e-6 ? s / Math.Sqrt(na * nb) : 0;
    }

    private static string Inv(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
