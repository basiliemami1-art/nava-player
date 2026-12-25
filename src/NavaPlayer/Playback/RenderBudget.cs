namespace NavaPlayer.Playback;

/// <summary>
/// Reserve render headroom, one filter at a time. When frames come late, the player does not drop every
/// improvement at once: it lightens the filters in a fixed order of importance (sharpening first, colour
/// restore never), skipping any whose measured GPU time would save nothing, until the measured time fits
/// the frame again. When rendering has been steady for a while, the last step is undone, then the one
/// before it (each recovery waits longer after a relapse). A single seek, late frame or slow sample does
/// not change anything. The steps stack, so <see cref="Level"/> still reads Full / Balanced / Minimal.
/// </summary>
internal sealed class RenderBudget
{
    internal enum Quality { Minimal, Balanced, Full }

    /// <summary>One lightening step, in the order they are taken (least visible loss first).</summary>
    internal enum Shed
    {
        DetailOff,      // screen-size sharpening
        DenoiseLight,   // the denoise searches a 3×3 neighbourhood instead of 5×5 (about a third of the cost)
        DebandGentle,   // one debanding pass instead of two
        LiveLight,      // FSRCNNX → RAVU
        DenoiseOff,
        LiveOff,        // no live-action upscaling network
        CflOff,         // colour from brightness (animation)
        CartoonLight,   // the cartoon networks wait for a pause
        RestoreNetOff,  // restore without its network (VSR or its own shader carries it)
        ScalerFast,     // Lanczos instead of the polar scaler
        DeblockOff,
        VsrOff,         // RTX/Intel VSR off; restore goes on with its own shader (VSR's cost is not in the GPU timers)
        Minimal,        // the lowest level: restore and VSR off, plain scaling
        Balanced,       // only at the start of a file: everything optional off until the frames prove steady
    }

    /// <summary>What a frame's GPU time is spent on, grouped from mpv's pass names.</summary>
    internal enum Filter { Base, Detail, Denoise, Deblock, Deband, LiveNet, Chroma, Cfl, RestoreNet, Restore, Tone, Cartoon, Scaler }

    /// <summary>The steps the start-of-file Balanced step stands for.</summary>
    private static readonly HashSet<Shed> BalancedSteps = new()
    {
        Shed.DetailOff, Shed.DenoiseLight, Shed.DebandGentle, Shed.LiveLight, Shed.DenoiseOff, Shed.LiveOff,
        Shed.CflOff, Shed.CartoonLight, Shed.ScalerFast,
    };

    private static readonly Shed[] Order =
    {
        Shed.DetailOff, Shed.DenoiseLight, Shed.DebandGentle, Shed.LiveLight, Shed.DenoiseOff, Shed.LiveOff,
        Shed.CflOff, Shed.CartoonLight, Shed.RestoreNetOff, Shed.ScalerFast, Shed.DeblockOff, Shed.VsrOff, Shed.Minimal,
    };

    /// <summary>A step saving less than this (ms of GPU time per frame) is not worth what it takes away.</summary>
    internal const double MinSavingMs = 0.15;
    /// <summary>After lightening, the frame should take at most this share of its time.</summary>
    internal const double TargetLoad = 0.70;

    private readonly List<Shed> _steps = new();
    public IReadOnlyList<Shed> Steps => _steps;
    public Quality Level => _steps.Contains(Shed.Minimal) ? Quality.Minimal : _steps.Count == 0 ? Quality.Full : Quality.Balanced;
    public bool Starting { get; private set; } = true;
    private int _slow, _stable, _recoverySamples = 2;
    /// <summary>Samples left in which dropped frames and single slow frames are the last change settling, not load.</summary>
    private int _settle;
    /// <summary>What a frame took (ms) before a step that was taken alone, and once it was in force.</summary>
    private readonly Dictionary<Shed, (double Before, double After)> _weighed = new();
    private double _overload;

    public RenderBudget() => Reset();

    public void Reset()
    {
        _steps.Clear();
        _steps.Add(Shed.Balanced);
        _steps.Add(Shed.Minimal);
        Starting = true;
        _recoverySamples = 2;
        _settle = 0;
        _weighed.Clear();
        MinimalNeeded = false;
        Interrupt();
    }

    /// <summary>Nothing held back at the start of this file. An overload is still measured and lightened, from the first second on.</summary>
    public void StartFull()
    {
        _steps.Clear();
        Starting = false;
        Settle();
    }

    /// <summary>Measured in this file: with every optional filter off already, only the lowest level fitted.</summary>
    public bool MinimalNeeded { get; private set; }

    public void Interrupt() => _slow = _stable = 0;

    /// <summary>The picture chain changed outside the budget: its first second of drops and slow frames is the change.</summary>
    public void Settle() { Interrupt(); _settle = 2; }

    /// <summary>Whether this step is in force (directly, or as part of the start-of-file Balanced step unless <paramref name="exact"/>).</summary>
    public bool Has(Shed step, bool exact = false) =>
        _steps.Contains(step) || (!exact && _steps.Contains(Shed.Balanced) && BalancedSteps.Contains(step));

    /// <summary>
    /// Samples are taken at 500 ms intervals. <paramref name="renderMs"/> is the usual (median) GPU time of the
    /// recent frames, <paramref name="p99Ms"/> their slowest one in a hundred, <paramref name="costs"/> what each
    /// filter took (null when mpv's GPU timers are unavailable: output drops are the fallback).
    /// <paramref name="active"/> says whether a step would change anything now. True when the steps changed.
    /// </summary>
    public bool Sample(double? renderMs, double fps, long outputDrops, double? p99Ms = null,
        IReadOnlyDictionary<Filter, double>? costs = null, Func<Shed, bool>? active = null)
    {
        double frame = fps > 0 && double.IsFinite(fps) ? 1000 / fps : 0;
        double load = frame > 0 ? (renderMs ?? 0) / frame : 0;
        double spike = frame > 0 && p99Ms is double p ? p / frame : 0;
        // a change of filters rebuilds the renderer's shaders: the frames it drops then are not the load
        if (_settle > 0) { _settle--; outputDrops = 0; spike = 0; }
        bool slow = load >= 0.82 || spike >= 0.80 || outputDrops >= 2;
        _slow = slow ? _slow + 1 : 0;
        if (slow) _overload = _slow == 1 ? renderMs ?? 0 : Math.Min(_overload, renderMs ?? 0);
        _stable = !slow && load < 0.62 && spike < 0.72 && outputDrops == 0 ? _stable + 1 : 0;
        if (_slow >= 2 && (Level != Quality.Minimal || Starting))
        {
            // the first frames ran at the start-of-file level (the lowest one waits for real drops): with the
            // filters' costs known, lighten from there; without them, fall back to the lowest level as before
            if (Starting && costs != null) _steps.Remove(Shed.Minimal);
            if (Level != Quality.Minimal)
            {
                double need = renderMs is double r && frame > 0 ? r - TargetLoad * frame : 0;
                // without word from the player, a step the start-of-file set stands for is taken to be in force
                var taken = Lighten(need, costs, active ?? (st => !Has(st)));
                _steps.AddRange(taken);
                _weighed.Clear();
                if (taken.Count == 1 && _overload > 0)
                {
                    _weighed[taken[0]] = (_overload, 0);
                    MinimalNeeded |= taken[0] == Shed.Minimal && _overload >= 0.82 * frame;
                }
            }
            _recoverySamples = Math.Clamp(_recoverySamples * 2, 32, 240);
        }
        else if (_stable >= _recoverySamples && _steps.Count > 0)
        {
            if (TooHeavyAgain(_steps[^1], renderMs, frame)) { _stable = 0; return false; }
            var given = _steps[^1];
            _steps.RemoveAt(_steps.Count - 1);
            if (given == Shed.Balanced && renderMs is > 0 && costs != null && costs.TryGetValue(Filter.Scaler, out double scaler) && active?.Invoke(Shed.LiveOff) != true)
                KeepWhatCannotFit(renderMs.Value, scaler, frame);
        }
        else
        {
            if (_stable == 3 && _steps.Count > 0 && renderMs is > 0 && _weighed.TryGetValue(_steps[^1], out var w) && w.After == 0)
                _weighed[_steps[^1]] = (w.Before, renderMs.Value);
            return false;
        }
        Starting = false;
        Interrupt();
        _settle = 2;
        return true;
    }

    /// <summary>
    /// The start-of-file set is given back, but not the filters that cannot fit: trying them cost a 1080p film on
    /// graphics built into the processor three seconds of dropped frames each time it was opened. Measured on Intel UHD
    /// and an RTX 4070, from 720p and 1080p to 3540×2038: against the light scaler alone, the light network takes
    /// 3.0-4.3 times as long, the polar scaler 2.6-5.8 times. The lowest figures count, so nothing that may fit is held back.
    /// </summary>
    private void KeepWhatCannotFit(double renderMs, double scalerMs, double frame)
    {
        const double network = 3.0, polar = 2.5;
        void Keep(Shed step, double times)
        {
            double forecast = renderMs + scalerMs * (times - 1);
            if (forecast < frame) return;
            _steps.Add(step);
            _weighed[step] = (forecast, renderMs); // tried once a frame takes less (a smaller window)
        }
        Keep(Shed.LiveOff, network);
        Keep(Shed.ScalerFast, polar);
    }

    /// <summary>
    /// Giving a step back is a trial that costs a second of dropped frames when it fails. What it took before is
    /// known: scaled to what a frame takes now (a smaller window, a graphics card that is free again), it has to fit.
    /// </summary>
    private bool TooHeavyAgain(Shed step, double? renderMs, double frame) =>
        frame > 0 && renderMs is > 0 && _weighed.TryGetValue(step, out var w) && w.After > 0 &&
        renderMs.Value * Math.Clamp(w.Before / w.After, 1, 4) >= 0.82 * frame;

    /// <summary>
    /// The steps to take for an overload of <paramref name="needMs"/>: in order, those that would change
    /// something and save at least <see cref="MinSavingMs"/>, until the saving covers the need. Without
    /// costs, one step. With nothing left to lighten, the lowest level.
    /// </summary>
    internal List<Shed> Lighten(double needMs, IReadOnlyDictionary<Filter, double>? costs, Func<Shed, bool> active)
    {
        var take = new List<Shed>();
        double saved = 0;
        foreach (var step in Order)
        {
            // a step the start-of-file set stands for still counts when its filter runs anyway (a restore chain keeps
            // its denoise then): "active" says what would change, so only steps taken in their own right are skipped
            if (step == Shed.Minimal || Has(step, exact: true) || !active(step)) continue;
            if (costs != null)
            {
                // the costs were measured before this round: what a lighter variant already took is not saved twice
                double s = step switch
                {
                    Shed.DenoiseOff when take.Contains(Shed.DenoiseLight) => Saving(step, costs) * 0.4,
                    Shed.LiveOff when take.Contains(Shed.LiveLight) => Saving(step, costs) - Saving(Shed.LiveLight, costs),
                    _ => Saving(step, costs),
                };
                if (s < MinSavingMs) continue;
                saved += s;
            }
            take.Add(step);
            if (costs == null || saved >= needMs) break;
        }
        if (take.Count == 0) take.Add(Shed.Minimal);
        return take;
    }

    /// <summary>What a step saves per frame, from the measured cost of what it switches off or lightens.</summary>
    internal static double Saving(Shed step, IReadOnlyDictionary<Filter, double> costs)
    {
        double C(Filter f) => costs.TryGetValue(f, out var v) ? v : 0;
        return step switch
        {
            Shed.DetailOff => C(Filter.Detail),
            Shed.DenoiseLight => C(Filter.Denoise) * 0.6,   // 45 taps instead of 125
            Shed.DenoiseOff => C(Filter.Denoise),          // what is left of it (after DenoiseLight, its measured cost is already the light one)
            Shed.DebandGentle => C(Filter.Deband) * 0.5,
            Shed.LiveLight => C(Filter.LiveNet) * 0.7,
            Shed.LiveOff => C(Filter.LiveNet) + C(Filter.Chroma),
            Shed.CflOff => C(Filter.Cfl),
            Shed.CartoonLight => C(Filter.Cartoon),
            Shed.RestoreNetOff => C(Filter.RestoreNet) + C(Filter.Chroma),
            Shed.ScalerFast => C(Filter.Scaler) * 0.6,
            Shed.DeblockOff => C(Filter.Deblock),
            // runs in the video processor, outside mpv's timers: taken only once everything measured has been tried
            _ => double.PositiveInfinity,
        };
    }

    /// <summary>What FSRCNNX calls its passes: they do not carry its name.</summary>
    private static readonly string[] NetworkPasses =
        ["feature map ", "mapping 1_", "mapping 2_", "mapping 3_", "mapping 4_", "sub-band residuals", "sub-pixel convolution", "aggregation"];

    /// <summary>Which filter a render pass belongs to, from the description mpv gives it.</summary>
    internal static Filter Classify(string desc)
    {
        bool Has(string s) => desc.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (Has("ArtCNN")) return Filter.RestoreNet;
        if (Has("Anime4K")) return Filter.Cartoon;
        if (Has("Nava denoise")) return Filter.Denoise;
        if (Has("deblock")) return Filter.Deblock;
        if (Has("Nava detail")) return Filter.Detail;
        if (Has("Nava film tone")) return Filter.Tone;
        if (Has("Nava film restore")) return Filter.Restore;
        if (Has("Krig")) return Filter.Chroma;
        if (Has("FSRCNNX") || Has("RAVU") || NetworkPasses.Any(Has)) return Filter.LiveNet;
        if (Has("CfL")) return Filter.Cfl;
        if (Has("deband")) return Filter.Deband;
        if (Has("scal") || Has("ewa_") || Has("lanczos") || Has("polar") || Has("sampl")) return Filter.Scaler;
        return Filter.Base;
    }

    /// <summary>
    /// From each pass's recent per-frame times (ns, newest last): the mean frame, the slowest frame in a
    /// hundred, and the mean per filter. Frames are lined up from the newest, over the last
    /// <paramref name="recent"/> (the frames since the previous sample: a slow frame counts once, not in
    /// every sample its history is still kept for) or as many as every pass has.
    /// </summary>
    internal static (double MeanMs, double P99Ms, Dictionary<Filter, double> Costs, double MedianMs, int Frames) Summarise(
        IReadOnlyList<(string Desc, IReadOnlyList<long> Samples)> passes, int recent = int.MaxValue)
    {
        var costs = new Dictionary<Filter, double>();
        int n = passes.Count == 0 ? 0 : Math.Min(Math.Max(1, recent), passes.Min(p => p.Samples.Count));
        if (n == 0) return (0, 0, costs, 0, 0);
        var frames = new double[n];
        foreach (var (desc, samples) in passes)
        {
            var f = Classify(desc);
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double ms = Math.Max(0, samples[samples.Count - n + i]) / 1e6;
                frames[i] += ms;
                sum += ms;
            }
            costs[f] = (costs.TryGetValue(f, out var c) ? c : 0) + sum / n;
        }
        Array.Sort(frames);
        double p99 = frames[Math.Min(n - 1, (int)Math.Ceiling(0.99 * n) - 1)];
        return (frames.Average(), p99, costs, frames[n / 2], n);
    }
}
