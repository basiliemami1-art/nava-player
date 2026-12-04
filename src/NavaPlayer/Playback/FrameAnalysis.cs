namespace NavaPlayer.Playback;

/// <summary>
/// What one decoded frame says about the source, measured on the CPU from the frame as decoded
/// (mpv's software screenshot: before our shaders, after its own aspect scaling, so a 704×576
/// PAL frame arrives 770 wide). Everything here is plain arithmetic on 8-bit brightness and was
/// tuned against degraded copies of clean test clips (xiph.org "soccer" and "harbour"):
///  - noise: the median absolute 2-D Laplacian (Immerkær), which ignores edges and is blind to
///    compression error — only grain and sensor/tape noise count;
///  - blocking: the gradient across columns/rows folded onto the 8-pixel coding grid; the grid
///    columns stand out by 10–70 % in blocky video and by less than 2 % in clean video;
///  - combing: a pixel that differs in the same direction from the lines above and below at a
///    one-line step, but not at a two-line step, is a field of another moment (interlace);
///  - the VHS head-switching band: the few bottom lines that tear sideways on tape transfers;
///  - tone: black and white points and the colour of near-neutral pixels.
/// </summary>
public static class FrameAnalysis
{
    public sealed class Frame
    {
        public required int Width { get; init; }
        public required int Height { get; init; }
        /// <summary>Brightness, 0–255, row after row.</summary>
        public required byte[] Luma { get; init; }
        /// <summary>The frame's pixels per source pixel (aspect scaling, VSR).</summary>
        public double ScaleX { get; init; } = 1;
        public double ScaleY { get; init; } = 1;
        public ToneStats? Tone { get; init; }
    }

    /// <summary>
    /// The frame shrunk by area averaging to <paramref name="w"/>×<paramref name="h"/> (exact fractional coverage).
    /// A frame enlarged by the GPU (VSR) is brought back to the source's own lines, so the block grid,
    /// the line pairs of interlacing and the grain are measured where they were coded.
    /// </summary>
    public static Frame Shrink(Frame f, int w, int h, double scaleX, double scaleY)
    {
        if (w >= f.Width && h >= f.Height) return f;
        w = Math.Clamp(w, 1, f.Width); h = Math.Clamp(h, 1, f.Height);
        var rows = new float[f.Width * h];
        double ry = (double)f.Height / h;
        for (int y = 0; y < h; y++)
        {
            double y0 = y * ry, y1 = y0 + ry;
            for (int sy = (int)y0; sy < Math.Min(f.Height, (int)Math.Ceiling(y1)); sy++)
            {
                double wt = Math.Min(y1, sy + 1) - Math.Max(y0, sy);
                if (wt <= 0) continue;
                int src = sy * f.Width, dst = y * f.Width;
                for (int x = 0; x < f.Width; x++) rows[dst + x] += (float)(f.Luma[src + x] * wt);
            }
        }
        var luma = new byte[w * h];
        double rx = (double)f.Width / w;
        for (int x = 0; x < w; x++)
        {
            double x0 = x * rx, x1 = x0 + rx;
            int a = (int)x0, b = Math.Min(f.Width, (int)Math.Ceiling(x1));
            for (int y = 0; y < h; y++)
            {
                double sum = 0;
                int row = y * f.Width;
                for (int sx = a; sx < b; sx++)
                {
                    double wt = Math.Min(x1, sx + 1) - Math.Max(x0, sx);
                    if (wt > 0) sum += rows[row + sx] * wt;
                }
                luma[y * w + x] = (byte)Math.Clamp(Math.Round(sum / (rx * ry)), 0, 255);
            }
        }
        return new Frame { Width = w, Height = h, Luma = luma, ScaleX = scaleX, ScaleY = scaleY, Tone = f.Tone };
    }

    /// <summary>
    /// Histogram of brightness, the average colour of near-grey pixels and the colourfulness of the rest —
    /// of one frame, or of many added together (<see cref="Add"/>): a whole film's tone, which one dark or
    /// warm scene barely moves.
    /// </summary>
    public sealed class ToneStats
    {
        public readonly long[] Histogram = new long[256];
        /// <summary>The brightest channel of each pixel: where the white point really is. Saturated colour can be at
        /// full strength with a luma far from white; lifting the whites by luma would clip it.</summary>
        public readonly long[] Peak = new long[256];
        public long Count;
        public double NeutralR, NeutralG, NeutralB;
        public long Neutral;
        /// <summary>Sum of (max − min)/255 over the mid-tone pixels, and how many.</summary>
        public double Saturation;
        public long SaturationCount;

        public double Mean
        {
            get
            {
                if (Count == 0) return 0;
                double m = 0;
                for (int i = 0; i < 256; i++) m += i * (double)Histogram[i];
                return m / Count;
            }
        }

        /// <summary>Spread of brightness, 0–1 (contrast).</summary>
        public double Deviation
        {
            get
            {
                if (Count == 0) return 0;
                double m = Mean, v = 0;
                for (int i = 0; i < 256; i++) v += (i - m) * (i - m) * Histogram[i];
                return Math.Sqrt(v / Count) / 255;
            }
        }

        public double MeanSaturation => SaturationCount > 0 ? Saturation / SaturationCount : 0;

        public void Add(ToneStats o)
        {
            for (int i = 0; i < 256; i++) { Histogram[i] += o.Histogram[i]; Peak[i] += o.Peak[i]; }
            Count += o.Count;
            NeutralR += o.NeutralR; NeutralG += o.NeutralG; NeutralB += o.NeutralB; Neutral += o.Neutral;
            Saturation += o.Saturation; SaturationCount += o.SaturationCount;
        }
    }

    /// <summary>bgr0 pixels to brightness (BT.709 weights), plus tone statistics (every other pixel) inside the black bars.</summary>
    public static unsafe Frame FromBgr0(int w, int h, int stride, IntPtr data, double scaleX, double scaleY, bool tone)
    {
        var luma = new byte[w * h];
        byte* p0 = (byte*)data;
        for (int y = 0; y < h; y++)
        {
            byte* row = p0 + (long)y * stride;
            int o = y * w;
            for (int x = 0; x < w; x++)
                luma[o + x] = (byte)((row[4 * x + 2] * 54 + row[4 * x + 1] * 183 + row[4 * x] * 19) >> 8);
        }
        ToneStats? stats = null;
        if (tone)
        {
            // letterbox and pillarbox bars are not the film's blacks: they would hide raised blacks
            var (top, bottom, left, right) = PictureBox(luma, w, h);
            stats = new ToneStats();
            for (int y = top; y <= bottom; y += 2)
            {
                byte* row = p0 + (long)y * stride;
                for (int x = left; x <= right; x += 2)
                {
                    int b = row[4 * x], g = row[4 * x + 1], r = row[4 * x + 2];
                    int l = luma[y * w + x];
                    int mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                    stats.Histogram[l]++;
                    stats.Peak[mx]++;
                    stats.Count++;
                    if (l is >= 40 and <= 220 && mx - mn < 20)
                    {
                        stats.NeutralR += r; stats.NeutralG += g; stats.NeutralB += b; stats.Neutral++;
                    }
                    if (l is >= 30 and <= 230) { stats.Saturation += (mx - mn) / 255.0; stats.SaturationCount++; }
                }
            }
        }
        return new Frame { Width = w, Height = h, Luma = luma, ScaleX = scaleX, ScaleY = scaleY, Tone = stats };
    }

    /// <summary>The picture inside uniform dark bars (rows and columns almost all below 24), inclusive bounds.</summary>
    internal static (int Top, int Bottom, int Left, int Right) PictureBox(byte[] luma, int w, int h)
    {
        bool Bar(int start, int count, int step)
        {
            int bright = 0;
            for (int k = 0, i = start; k < count; k++, i += step) if (luma[i] > 24) bright++;
            return bright < count * 0.02;
        }
        int top = 0, bottom = h - 1, left = 0, right = w - 1;
        while (top < h / 3 && Bar(top * w, w, 1)) top++;
        while (bottom > h * 2 / 3 && Bar(bottom * w, w, 1)) bottom--;
        while (left < w / 3 && Bar(top * w + left, bottom - top + 1, w)) left++;
        while (right > w * 2 / 3 && Bar(top * w + right, bottom - top + 1, w)) right--;
        // a frame that is dark all over (a fade, a night scene) is measured whole
        if (top >= h / 3 || bottom <= h * 2 / 3 || left >= w / 3 || right <= w * 2 / 3) return (0, h - 1, 0, w - 1);
        return (top, bottom, left, right);
    }

    // ------------------------------------------------------------ noise

    /// <summary>
    /// Noise standard deviation in 8-bit source code values (0 = none). Pixels in clipped or
    /// near-black areas (letterbox bars, blown skies) carry no noise and are left out. The frame's
    /// own resampling smooths noise, so a frame enlarged sideways by its aspect is corrected for it
    /// (measured: ×0.68 at 1.09×, ×0.47 at 1.42×), and a VSR-enlarged frame is read every n-th pixel.
    /// </summary>
    public static double Noise(Frame f)
    {
        int sy = Math.Max(1, (int)Math.Round(f.ScaleY));
        int sx = Math.Max(1, (int)Math.Round(f.ScaleX));
        double r = f.ScaleX / sx;
        int w = f.Width, h = f.Height;
        var hist = new int[1100];
        long n = 0;
        var L = f.Luma;
        for (int y = sy * 2; y < h - sy * 2; y += sy * 2)
        {
            for (int x = sx * 2; x < w - sx * 2; x += sx * 2)
            {
                int c = L[y * w + x];
                if (c < 20 || c > 235) continue;
                int up = (y - sy) * w, dn = (y + sy) * w, mid = y * w;
                int v = L[up + x - sx] - 2 * L[up + x] + L[up + x + sx]
                        - 2 * L[mid + x - sx] + 4 * c - 2 * L[mid + x + sx]
                        + L[dn + x - sx] - 2 * L[dn + x] + L[dn + x + sx];
                hist[Math.Min(Math.Abs(v), hist.Length - 1)]++;
                n++;
            }
        }
        if (n < 1000) return 0;
        long half = n / 2, acc = 0;
        int med = 0;
        for (; med < hist.Length; med++) { acc += hist[med]; if (acc >= half) break; }
        // interpolate inside the median bin: the values are integers
        double below = acc - hist[med];
        double median = med - 0.5 + (half - below) / Math.Max(1, hist[med]);
        double sigma = Math.Max(0, median) / 0.6745 / 6.0;
        double corr = r > 1.02 ? 0.72 / Math.Pow(r, 1.15) : r < 0.98 ? 0.76 : 1.0;
        return sigma / corr * (219.0 / 255.0); // the frame is full-range RGB; the shader works on limited-range codes
    }

    // ------------------------------------------------------------ blocking

    /// <summary>Mean absolute gradient across each column boundary and each row boundary.</summary>
    public static (double[] X, double[] Y) Gradients(Frame f)
    {
        int w = f.Width, h = f.Height;
        var gx = new double[w - 1];
        var gy = new double[h - 1];
        var L = f.Luma;
        for (int y = 0; y < h; y++)
        {
            int o = y * w;
            for (int x = 0; x < w - 1; x++) gx[x] += Math.Abs(L[o + x + 1] - L[o + x]);
        }
        for (int y = 0; y < h - 1; y++)
        {
            int o = y * w, o2 = o + w;
            long s = 0;
            for (int x = 0; x < w; x++) s += Math.Abs(L[o2 + x] - L[o + x]);
            gy[y] = s;
        }
        for (int x = 0; x < gx.Length; x++) gx[x] /= h;
        for (int y = 0; y < gy.Length; y++) gy[y] /= w;
        return (gx, gy);
    }

    /// <summary>
    /// How much the boundaries of a <paramref name="period"/>-pixel grid (in source pixels, phase 0)
    /// stand out against the columns 2–3 pixels away: 1 = not at all.
    /// </summary>
    public static double GridRatio(double[] g, double period, double scale)
    {
        int nb = (int)Math.Round(period);
        var sum = new double[nb];
        var cnt = new int[nb];
        for (int i = 0; i < g.Length; i++)
        {
            double xs = (i + 1) / scale; // g[i] is the boundary between pixels i and i+1
            double ph = xs - Math.Floor(xs / period) * period;
            int b = Math.Min((int)ph, nb - 1);
            sum[b] += g[i]; cnt[b]++;
        }
        var bins = new double[nb];
        for (int b = 0; b < nb; b++) bins[b] = cnt[b] > 0 ? sum[b] / cnt[b] : 0;
        double peak = Math.Max(bins[0], bins[nb - 1]);
        double sc = period / 8.0, nbr = 0;
        foreach (var d in new[] { -3, -2, 2, 3 }) nbr += bins[(((int)Math.Round(d * sc)) % nb + nb) % nb];
        nbr /= 4;
        return peak / (nbr + 1e-6);
    }

    /// <summary>Source sizes the 8-pixel grid is looked for at, beyond 1×: video that was enlarged before it was compressed again.</summary>
    public static readonly double[] RescaleFactors = { 4.0 / 3, 1.5, 2, 2.25, 8.0 / 3, 3 };

    public readonly record struct Blocking(double Score, double Average, double Period, double Strength)
    {
        public bool Found => Period > 0;
    }

    /// <summary>
    /// From gradients summed over a few frames: the coding grid (8 source pixels, or 8×k for a video
    /// that was enlarged and compressed again) and the deblocking strength it needs. The k = 1 grid
    /// is taken at a 6 % lift (clean video stays under 2 %); a rescaled grid needs 20 % and is not
    /// looked for when the frame is a VSR enlargement.
    /// </summary>
    public static Blocking DetectBlocking(double[] gx, double[] gy, double scaleX, double scaleY, bool allowRescaled)
    {
        Blocking At(double period)
        {
            double rx = GridRatio(gx, period, scaleX), ry = GridRatio(gy, period, scaleY);
            double m = Math.Min(rx, ry), a = (rx + ry) / 2;
            // the frame's sideways aspect scaling blurs the vertical grid lines: a strong grid on
            // one axis and a trace of it on the other is blocking too
            if (Math.Max(rx, ry) >= 1.2 && m >= 1.02) m = Math.Max(m, 1.06);
            return new Blocking(m, a, period, Math.Clamp((a - 1.05) / 0.45, 0.15, 1.0));
        }
        var one = At(8);
        if (allowRescaled)
        {
            // an 8-pixel fold also catches part of a 12- or 16-pixel grid, and a 16- or 24-pixel fold
            // all of an 8-pixel one
            Blocking best = default;
            var all = RescaleFactors.Select(k => At(8 * k)).ToArray();
            foreach (var b in all)
                if (b.Score >= 1.2 && b.Score > best.Score) best = b;
            // a fold at a multiple of the grid (24 for a 12-pixel grid) scores high as well: take
            // the smallest period that comes close to the best
            if (best.Found)
                best = all.First(b => b.Score >= 1.2 && b.Score - 1 >= 0.7 * (best.Score - 1));
            // a true rescaled grid puts all its edges in one bin of the 8-pixel fold only part of the
            // time, so it stands out there by about half as much; a plain 8-pixel grid stands out as
            // much in both
            if (best.Found && best.Score - 1 >= 1.5 * Math.Max(0, one.Score - 1) + 0.08) return best;
        }
        return one.Score >= 1.06 ? one : one with { Period = 0 };
    }

    // ------------------------------------------------------------ interlace

    /// <summary>
    /// Share of pixels combed at a one-line step and at a two-line step (lines of the frame given,
    /// <paramref name="step"/> frame lines per source line). A combed frame: c1 &gt; 3 % and c1/c2 &gt; 1.1
    /// (interlaced 1.3–1.9, progressive under 0.9 in the test clips).
    /// </summary>
    public static (double C1, double C2) Comb(Frame f)
    {
        int step = Math.Max(1, (int)Math.Round(f.ScaleY));
        double M(int s)
        {
            int w = f.Width, h = f.Height;
            long hits = 0, n = 0;
            var L = f.Luma;
            for (int y = s; y < h - s; y += 2)
            {
                int o = y * w, up = (y - s) * w, dn = (y + s) * w;
                for (int x = 0; x < w; x += 2)
                {
                    int a = L[o + x];
                    if ((a - L[up + x]) * (a - L[dn + x]) > 100) hits++;
                    n++;
                }
            }
            return n > 0 ? hits / (double)n : 0;
        }
        return (M(step), M(2 * step));
    }

    public static bool IsCombed((double C1, double C2) c) => c.C1 > 0.03 && c.C1 / (c.C2 + 1e-4) > 1.1;

    // ------------------------------------------------------------ the VHS head-switching band

    /// <summary>
    /// Lines at the bottom (in frame lines) torn by the tape's head switch: rows that differ from the
    /// row above far more than rows inside the picture do, counted up from the last row that is not
    /// black; at most 5 % of the height. 0 when there is none.
    /// </summary>
    public static int HeadSwitchRows(Frame f)
    {
        int w = f.Width, h = f.Height;
        var L = f.Luma;
        double RowDiff(int y)
        {
            long s = 0;
            int o = y * w, up = (y - 1) * w;
            for (int x = 0; x < w; x++) s += Math.Abs(L[o + x] - L[up + x]);
            return s / (double)w;
        }
        double RowMean(int y)
        {
            long s = 0;
            int o = y * w;
            for (int x = 0; x < w; x++) s += L[o + x];
            return s / (double)w;
        }
        var inner = new List<double>();
        for (int y = h / 10; y < h * 9 / 10; y += 3) inner.Add(RowDiff(y));
        inner.Sort();
        double baseDiff = inner[inner.Count / 2];
        int bottom = h - 1;
        while (bottom > h * 9 / 10 && RowMean(bottom) < 18) bottom--; // a black bar under the picture
        int limit = (int)(h * 0.05), rows = 0;
        // detail near the bottom (grass, floors) differs more between rows than the picture's
        // middle: compare with the lines just above the band too
        var near = new List<double>();
        for (int y = bottom - limit - 1; y > bottom - limit - 1 - Math.Max(8, limit); y--) near.Add(RowDiff(y));
        near.Sort();
        double threshold = Math.Max(baseDiff * 2, near[near.Count / 2] * 1.6) + 3;
        for (int y = bottom; y > bottom - limit && y > 1; y--)
        {
            if (RowDiff(y) > threshold) rows = bottom - y + 1;
            else if (bottom - y + 1 - rows > Math.Max(2, (int)Math.Round(f.ScaleY))) break; // a clean gap ends the band
        }
        int minRows = (int)Math.Ceiling(3 * f.ScaleY);
        return rows >= minRows ? rows + (h - 1 - bottom) : 0;
    }

    // ------------------------------------------------------------ tone

    /// <summary>Levels (black/white points), white balance, an S-curve and vibrance — the restore tone pass.</summary>
    public readonly record struct Tone(double Low, double High, double R, double G, double B, double Curve = 0, double Vibrance = 0)
    {
        public static readonly Tone Neutral = new(0, 1, 1, 1, 1);

        public double Distance(Tone o) => new[]
        {
            Math.Abs(Low - o.Low), Math.Abs(High - o.High), Math.Abs(R - o.R), Math.Abs(G - o.G), Math.Abs(B - o.B),
            Math.Abs(Curve - o.Curve), Math.Abs(Vibrance - o.Vibrance),
        }.Max();

        /// <summary>One step of a slow glide toward <paramref name="to"/>: a share of the way, at least a hair, never past it.</summary>
        public Tone StepToward(Tone to, double share, double least)
        {
            static double S(double a, double b, double share, double least)
            {
                double d = b - a;
                double step = Math.Max(Math.Abs(d) * share, least);
                return Math.Abs(d) <= step ? b : a + Math.Sign(d) * step;
            }
            return new Tone(S(Low, to.Low, share, least), S(High, to.High, share, least), S(R, to.R, share, least), S(G, to.G, share, least),
                S(B, to.B, share, least), S(Curve, to.Curve, share, least), S(Vibrance, to.Vibrance, share, least));
        }
    }

    /// <summary>
    /// Levels, white balance and colour for a faded, washed-out or tinted old transfer — and nothing for a
    /// picture that is already right. Meant for statistics of many frames added together (a film's tone,
    /// not a scene's). Raised blacks (lowest 0.5 % above 22/255, i.e. grey rather than black) are pulled
    /// down; dull whites in a film that is not dark are lifted, at most 1.25× in all; a clear cast (over
    /// 2.5 %) in the near-grey pixels is corrected by 60 %, at most 7 % per channel. Only as far as the
    /// blacks and whites show fading, a flat film gets a gentle S-curve and a pale one vibrance (which
    /// leaves strong colour alone): a vivid, well-exposed video gets neither.
    /// </summary>
    public static Tone TargetTone(ToneStats s)
    {
        if (s.Count < 2000) return Tone.Neutral;
        int Percentile(long[] histogram, double q)
        {
            long target = (long)(s.Count * q), acc = 0;
            for (int i = 0; i < 256; i++) { acc += histogram[i]; if (acc > target) return i; }
            return 255;
        }
        // the white point is where the brightest channel tops out, not the brightness: a vivid film whose colours
        // already reach full strength is not dull, however dark its luma (statistics without it fall back to luma)
        bool peaks = s.Peak.Any(n => n > 0);
        int lo = Percentile(s.Histogram, 0.005), hi = Percentile(peaks ? s.Peak : s.Histogram, 0.995);
        double mean = 0;
        for (int i = 0; i < 256; i++) mean += i * (double)s.Histogram[i];
        mean /= s.Count;
        double low = lo is > 22 and < 70 ? Math.Min((lo - 12) / 255.0, 0.12) : 0;
        double high = hi < 235 && hi > 120 && mean > 60 ? Math.Max((hi + 6) / 255.0, 0.85) : 1;
        if (high - low < 0.8) high = low + 0.8;
        if (high > 1) high = 1;
        double gr = 1, gg = 1, gb = 1;
        if (s.Neutral > s.Count * 0.02)
        {
            double r = s.NeutralR / s.Neutral, g = s.NeutralG / s.Neutral, b = s.NeutralB / s.Neutral, m = (r + g + b) / 3;
            double G(double c) => Math.Clamp(1 + 0.6 * (m / Math.Max(c, 1) - 1), 0.93, 1.07);
            gr = G(r); gg = G(g); gb = G(b);
            if (Math.Max(Math.Abs(gr - 1), Math.Max(Math.Abs(gg - 1), Math.Abs(gb - 1))) < 0.025) gr = gg = gb = 1;
        }
        // how faded: grey blacks (0.06 = 15/255 lifted) or dull whites (0.10 short of white)
        double fade = Math.Clamp(Math.Max(low / 0.06, (1 - high) / 0.10), 0, 1);
        double curve = 0.18 * fade * Math.Clamp((0.20 - s.Deviation) / 0.08, 0, 1);
        double vibrance = s.SaturationCount < 1000 ? 0 : 0.25 * fade * Math.Clamp((0.22 - s.MeanSaturation) / 0.12, 0, 1);
        return new Tone(low, high, gr, gg, gb, Math.Round(curve, 3), Math.Round(vibrance, 3));
    }

    /// <summary>Half the summed absolute difference of two normalised brightness histograms (0 = same, 1 = disjoint): a scene change.</summary>
    public static double HistogramDistance(ToneStats a, ToneStats b)
    {
        if (a.Count == 0 || b.Count == 0) return 1;
        double d = 0;
        for (int i = 0; i < 256; i += 4)
        {
            long x = 0, y = 0;
            for (int j = i; j < i + 4; j++) { x += a.Histogram[j]; y += b.Histogram[j]; }
            d += Math.Abs(x / (double)a.Count - y / (double)b.Count);
        }
        return d / 2;
    }
}
