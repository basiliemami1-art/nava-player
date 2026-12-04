namespace NavaPlayer.Playback;

/// <summary>
/// Which old-film restore chain runs, decided from facts alone (no mpv, no UI) so it can be tested.
/// Measured on softened, grainy x264 copies of four 1080p frames shown at 1920×1080 (VMAF / VMAF NEG,
/// vmaf_v0.6.1, against the originals; 1.9.6's chain in brackets):
///   Vsr    (chain 1) RTX VSR to the screen, denoise at VSR scale, FilmRestore tuned for after VSR:
///          540p 88.2 / 80.0 [59.6 / 58.6], 720p 88.3 / 82.3 [73.8 / 71.4];
///   VsrNet (chain 2) for weak sources: VSR half way, then ArtCNN ×2 (denoise + sharpen) and colour from
///          brightness: 360p 70.1 / 66.2 [55.8 / 54.2];
///   Net    (chain 3) without VSR (other graphics cards, or below 360p where VSR does worse than plain
///          scaling: 240p 15.4 against Lanczos 24.1): ArtCNN ×2 directly: 240p 50.3 / 44.7, 360p 70.9 / 65.1.
///   Shader the picture already fills the screen (or nothing else can run): FilmRestore at source size.
/// </summary>
internal static class RestoreChain
{
    internal enum Kind { Shader, Vsr, VsrNet, Net }

    /// <summary>Below this enlargement VSR is not worth its GPU time (the same rule as the VSR switch).</summary>
    internal const double MinVsrFit = 1.2;
    /// <summary>ArtCNN switches itself off below this (its own WHEN line).</summary>
    internal const double MinNetFit = 1.3;
    /// <summary>VSR's documented smallest input; below it the result is softer than Lanczos.</summary>
    internal const double MinVsrSource = 352;
    /// <summary>Weak sources: the picture this tall or smaller gets VSR + the network (chain 2).</summary>
    internal const double WeakSource = 480;
    /// <summary>In chain 2 VSR enlarges to about this height at most: the network's cost grows with what it is given.</summary>
    internal const double NetInputMax = 760;
    /// <summary>Without VSR the network works on the decoded picture: up to about 720p (1080p would cost 2.25× as much).</summary>
    internal const double NetSourceMax = 768;

    internal readonly record struct Plan(Kind Kind, double Vsr)
    {
        public bool UsesNet => Kind is RestoreChain.Kind.Net or RestoreChain.Kind.VsrNet;
    }

    /// <param name="fit">How much the picture (inside a cut black frame) is enlarged to fill the output.</param>
    /// <param name="pictureH">The picture's height inside the frame.</param>
    /// <param name="decodedH">The decoded frame's height (what VSR is given).</param>
    /// <param name="vsrUsable">NVIDIA RTX VSR can run on this file now.</param>
    /// <param name="netUsable">The ArtCNN network is installed, compiled for this card, and allowed now.</param>
    internal static Plan Choose(double fit, double pictureH, double decodedH, bool vsrUsable, bool netUsable)
    {
        if (!(fit >= MinVsrFit) || pictureH <= 0 || decodedH <= 0) return new(Kind.Shader, 0);
        bool vsrGood = vsrUsable && decodedH >= MinVsrSource;
        if (decodedH > NetSourceMax && !(vsrGood && pictureH <= WeakSource)) netUsable = false;
        if (netUsable && fit >= MinNetFit)
        {
            if (vsrGood && pictureH <= WeakSource)
            {
                double vsr = Math.Min(Quarter(fit / 2), Math.Floor(NetInputMax / decodedH * 4) / 4);
                if (vsr >= MinVsrFit) return new(Kind.VsrNet, vsr);
            }
            if (!vsrGood) return new(Kind.Net, 0);
        }
        // below 360p VSR alone is poor, but with the denoise and restore after it it still beats plain
        // scaling (240p: 32.4 against 24.1), so it carries the picture while the network is not ready
        if (vsrUsable) return new(Kind.Vsr, Math.Min(4, Quarter(fit)));
        return new(Kind.Shader, 0);
    }

    private static double Quarter(double x) => Math.Round(x * 4) / 4;

    /// <summary>Seconds without dropped frames before the network is switched in during playback.</summary>
    internal const double SteadySeconds = 5;

    /// <summary>
    /// Whether the network may be switched in now: it is already running, or the picture is not under
    /// pressure: adaptive playback off, paused, the file just starting, or full quality with no dropped
    /// frames for a few seconds.
    /// </summary>
    internal static bool NetSwitchAllowed(bool alreadyOn, bool adaptive, bool paused, bool starting, bool fullQuality, double secondsSinceDrop) =>
        alreadyOn || !adaptive || paused || starting || (fullQuality && secondsSinceDrop >= SteadySeconds);

    /// <summary>FilmRestore's settings per chain: (STEP, SHARP, CLARITY, DENOISE, CAS); null = the file as shipped.</summary>
    internal static (double Step, double Sharp, double Clarity, double Denoise, double Cas)? Tuning(Plan plan) => plan.Kind switch
    {
        // after VSR the picture is soft at screen size: wider detail steps, more sharpening and clarity,
        // light own denoising (the denoise pass before it does the bulk), and CAS at screen size
        Kind.Vsr => (Math.Max(1, plan.Vsr * 0.6), 1.2, 0.45, 0.3, 0.5),
        // after the network: it already sharpened and cleaned, a gentler finish at twice the source size
        Kind.VsrNet or Kind.Net => (1.2, 0.9, 0.3, 0.45, 0.3),
        _ => null,
    };

    /// <summary>The denoise strength before the restore shader in chain 1 (the chain was tuned with σ 3).</summary>
    internal static double VsrDenoiseSigma(double chosen, bool auto) => Math.Max(3, auto ? Math.Min(chosen, 6) : chosen);
}
