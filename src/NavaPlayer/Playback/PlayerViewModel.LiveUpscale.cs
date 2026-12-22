using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Which live-action upscaler runs, decided from facts alone (no mpv, no UI) so it can be tested.
/// </summary>
internal static class LiveUpscaler
{
    internal enum Network { None, Light, Full }

    internal enum Reason { Off, Idle, Hdr, Cartoon, Vsr, Lightened, NotNeeded, Active, Restore }

    /// <summary>FSRCNNX switches itself off below this enlargement (its own WHEN line), RAVU below √2.</summary>
    internal const double FullMinFactor = 1.3, LightMinFactor = 1.4143;

    /// <param name="level">The picture level in force: high | eco | min.</param>
    /// <param name="fullEffects">The render budget allows the network now.</param>
    /// <param name="lighten">The render budget asks for the light network (RAVU) instead of FSRCNNX.</param>
    /// <param name="cartoon">Anime4K/ArtCNN or CfL already rebuild this picture.</param>
    /// <param name="restoreNet">Old-film restore enlarges the picture with its own network (ArtCNN).</param>
    internal static (Network Net, Reason Why) Choose(bool enabled, bool playing, string level, bool fullEffects,
        bool hdr, bool cartoon, bool vsrActive, double srcW, double srcH, double outW, double outH, bool restoreNet = false, bool lighten = false)
    {
        if (!enabled) return (Network.None, Reason.Off);
        if (!playing || srcW <= 0 || srcH <= 0 || outW <= 0 || outH <= 0) return (Network.None, Reason.Idle);
        if (hdr) return (Network.None, Reason.Hdr);
        if (cartoon) return (Network.None, Reason.Cartoon);
        if (restoreNet) return (Network.None, Reason.Restore);
        if (vsrActive) return (Network.None, Reason.Vsr);
        if (level == "min" || !fullEffects) return (Network.None, Reason.Lightened);
        double fit = Math.Min(outW / srcW, outH / srcH);
        var net = level == "high" && !lighten ? Network.Full : Network.Light;
        if (fit < (net == Network.Full ? FullMinFactor : LightMinFactor)) return (Network.None, Reason.NotNeeded);
        return (net, Reason.Active);
    }
}

/// <summary>
/// Live-action upscaling on any graphics card. RTX/Intel VSR needs a particular GPU and zero-copy
/// decoding; everywhere else (AMD, older cards, copy decoding, VSR switched off) a filmed video smaller
/// than the screen used to be enlarged by Lanczos alone. Small neural networks run as shaders instead:
///   high: FSRCNNX x2 (8 filters) doubles the brightness channel, KrigBilateral rebuilds colour from it;
///   eco:  RAVU-lite (r3) doubles brightness at a fraction of the cost, KrigBilateral for colour.
/// The rest of the way to the screen size is the usual scaler. Measured on 4 frames shown at 1008×567
/// against the full-resolution original (PSNR over RGB): from 640×360, ewa_lanczossharp 34.75 dB,
/// FSRCNNX+Krig 36.41 dB, RAVU+Krig 35.94 dB; from 426×240 32.21 → 33.75 / 33.48 dB; from a heavily
/// compressed 360p 33.11 → 33.76 / 33.62 dB. The 16-filter FSRCNNX added 0.15 dB for about twice the
/// GPU time, so it is not used. Old-film restore keeps working on top (SSIM 0.893 → 0.903 at 240p).
/// Cartoon networks, CfL, VSR and HDR sources keep their own paths; dropped frames remove it.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private bool _liveUpscale = SettingsService.Current.LiveUpscale;
    [ObservableProperty] private string _liveUpscaleState = "";

    private LiveUpscaler.Network _liveNet;
    private bool _liveMissing;

    private static string UpscaleDir => Path.Combine(AppContext.BaseDirectory, "shaders", "upscale");
    private static string FsrcnnxShader => Path.Combine(UpscaleDir, "FSRCNNX_x2_8-0-4-1.glsl");
    private static string RavuShader => Path.Combine(UpscaleDir, "ravu-lite-ar-r3.hook");
    private static string KrigShader => Path.Combine(UpscaleDir, "KrigBilateral.glsl");

    public bool LiveUpscaleActive => _liveNet != LiveUpscaler.Network.None;

    partial void OnLiveUpscaleChanged(bool value)
    {
        if (SettingsService.Current.LiveUpscale != value)
        {
            SettingsService.Current.LiveUpscale = value;
            SettingsService.Save(notify: false);
            Osd?.Invoke(Controls.Glyphs.Quality, value ? L.T("بزرگ‌نمایی هوشمند فیلم روشن", "Smart film upscaling on") : L.T("بزرگ‌نمایی هوشمند فیلم خاموش", "Smart film upscaling off"));
        }
        SchedulePictureQuality();
    }

    /// <summary>Decided with the rest of the picture (ApplyPictureQuality); true when the shader list must change.</summary>
    private bool DecideLiveUpscale(string level, bool playing, bool hdrSource, bool cfl)
    {
        double srcW = playing ? Mpv.GetDouble("video-params/w") ?? 0 : 0, srcH = playing ? Mpv.GetDouble("video-params/h") ?? 0 : 0;
        double outW = Mpv.GetDouble("osd-dimensions/w") ?? 0, outH = Mpv.GetDouble("osd-dimensions/h") ?? 0;
        // Keep the lightweight chain on one continuous TV input. Attaching it when
        // the startup budget expires causes a cold shader compile in mid-playback.
        // A measured overload (explicit LiveOff or Minimal) always wins.
        bool startLight = _continuous != null && Adaptive && level == "eco" &&
            _budget.Has(RenderBudget.Shed.Balanced, exact: true) && !_budget.Has(RenderBudget.Shed.LiveOff, exact: true);
        var (net, why) = LiveUpscaler.Choose(LiveUpscale, playing && !IsAudioOnly, level, startLight || !Lightened(RenderBudget.Shed.LiveOff),
            hdrSource || _trueHdrActive, CartoonActive || cfl, VsrActive, srcW, srcH, outW, outH, RestoreUsesNet,
            lighten: Lightened(RenderBudget.Shed.LiveLight));

        if (net != LiveUpscaler.Network.None && !(File.Exists(KrigShader) && File.Exists(net == LiveUpscaler.Network.Full ? FsrcnnxShader : RavuShader)))
        {
            if (!_liveMissing) Log.Warn("live upscale: shader files missing in " + UpscaleDir);
            _liveMissing = true;
            net = LiveUpscaler.Network.None;
            LiveUpscaleState = L.T("فایل‌های شیدر بزرگ‌نمایی در پوشهٔ برنامه پیدا نشد؛ برنامه را دوباره نصب کنید", "The upscaling shader files weren't found in the app folder; reinstall the app");
        }
        else
        {
            LiveUpscaleState = why switch
            {
                LiveUpscaler.Reason.Active => (net == LiveUpscaler.Network.Full ? L.T("فعال، شبکهٔ FSRCNNX", "Active · FSRCNNX network") : L.T("فعال، شبکهٔ سبک RAVU", "Active · light RAVU network"))
                    + L.T($"، {Fa.Digits(((int)srcH).ToString())}p دو برابر می‌شود و رنگ از روی روشنایی بازسازی می‌شود", $" · {Fa.Digits(((int)srcH).ToString())}p is doubled and color is rebuilt from brightness"),
                LiveUpscaler.Reason.Hdr => L.T("برای ویدیوی HDR به کار نمی‌رود", "Not used for HDR video"),
                LiveUpscaler.Reason.Cartoon => L.T("ارتقای کارتون و انیمه خودش تصویر را بازسازی می‌کند", "Cartoon and anime upscaling restores the picture itself"),
                LiveUpscaler.Reason.Vsr => L.T("هوش مصنوعی کارت گرافیک (VSR) به‌جای آن کار می‌کند", "The graphics card's AI (VSR) works instead"),
                LiveUpscaler.Reason.Restore => L.T("بازسازی تصویر با شبکهٔ عصبی ArtCNN به‌جای آن کار می‌کند", "Picture restore with the ArtCNN neural network works instead"),
                LiveUpscaler.Reason.Lightened => L.T("برای پخش روان‌تر، موقتاً خاموش است", "Temporarily off for smoother playback"),
                LiveUpscaler.Reason.NotNeeded => L.T("وضوح ویدیو به اندازهٔ صفحه نزدیک است؛ نیازی نیست", "The video is close to the screen's resolution; not needed"),
                _ => "",
            };
        }

        if (net == _liveNet) return false;
        _liveNet = net;
        Log.Info($"live upscale: {net} src={srcW}x{srcH} out={outW}x{outH} level={level}");
        OnPropertyChanged(nameof(LiveUpscaleActive));
        return true;
    }

    /// <summary>
    /// The brightness network (a LUMA hook), then colour (CHROMA), both on the planes before restore's MAIN
    /// pass. In this order Krig follows the doubled brightness: 36.41 dB against 36.34 the other way round.
    /// </summary>
    private IEnumerable<string> LiveUpscaleShaders()
    {
        if (_liveNet == LiveUpscaler.Network.None) yield break;
        yield return _liveNet == LiveUpscaler.Network.Full ? FsrcnnxShader : RavuShader;
        yield return KrigShader;
    }

    private IEnumerable<string> LiveUpscaleTags()
    {
        if (_liveNet == LiveUpscaler.Network.Full) yield return "FSRCNNX";
        else if (_liveNet == LiveUpscaler.Network.Light) yield return "RAVU";
    }
}
