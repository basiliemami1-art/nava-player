using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Picture quality in one place: how a video is brought to the screen's size, how its colour is
/// rebuilt, and what is added on top — everything on the GPU while it plays, nothing kept on disk.
///
/// The level ("high", "eco", "min") follows the viewer's choice — automatic, light or high. Automatic
/// is high on mains power and light on battery; frames dropped again and again step it down for the
/// rest of that video (and say so).
///   high: polar Lanczos (ewa_lanczossharp) with anti-ringing for picture and colour, gentle debanding
///         for 8-bit sources; for HD animation the colour planes (a quarter of the picture in almost
///         every video) are rebuilt from the brightness channel (CfL). Measured against a full-colour
///         original: on sharp drawn edges CfL is closer (+0.6 dB, +2.4 dB at colour edges); on filmed
///         pictures the polar scaler is (CfL −0.3 dB, and it copies noise into colour), so films keep it;
///   eco:  separable Lanczos, plain colour scaling;
///   min:  bilinear, nothing else (the playback-health guard).
/// On top, by choice: a detail level (contrast-adaptive sharpening at screen size, SDR only) and,
/// on an HDR screen, expanding ordinary video into the screen's range without the driver's AI.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private string _pictureQuality = "auto";
    [ObservableProperty] private string _pictureDetail = "off";
    /// <summary>Peak brightness (nits) ordinary video is expanded to on an HDR screen; 0 = off.</summary>
    [ObservableProperty] private int _hdrBoost;
    [ObservableProperty] private string _pictureQualityState = "";
    [ObservableProperty] private string _hdrBoostState = "";

    private string _pictureLevel = "";
    private string _pictureApplied = "";
    private bool _cflActive, _boostActive, _onBattery;
    private string? _detailShader;
    private DispatcherTimer? _pictureTimer;

    private static string CflShader => Path.Combine(AppContext.BaseDirectory, "shaders", "cfl", "CfL_Prediction.glsl");

    /// <summary>The level in force now.</summary>
    private string PictureLevel()
    {
        if (Lightened(RenderBudget.Shed.Minimal)) return "min";
        // Too heavy for anything finer on this graphics card: known from an earlier video, or a careful start.
        if (Adaptive && PictureQuality == "auto" && _renderHint == LightestLevel) return "min";
        // Keep automatic 50/60p on one inexpensive scaler. Switching to a cold polar
        // scaler during a pan can stall the driver even with ample steady-state headroom.
        if (Adaptive && PictureQuality == "auto" && (_playbackFps >= 48 || CurrentScene == Scene.Sport || _renderHint == 1)) return "eco";
        if (Lightened(RenderBudget.Shed.ScalerFast)) return "eco";
        return PictureQuality switch
        {
            "eco" => "eco",
            "high" => "high",
            _ => _onBattery ? "eco" : "high",
        };
    }

    private void InitPictureQuality()
    {
        var s = SettingsService.Current;
        _onBattery = System.Windows.SystemParameters.PowerLineStatus == System.Windows.PowerLineStatus.Offline;
        PictureQuality = s.PictureQuality;
        PictureDetail = s.PictureDetail;
        HdrBoost = s.HdrBoostNits;
        Microsoft.Win32.SystemEvents.PowerModeChanged += (_, e) =>
        {
            if (e.Mode != Microsoft.Win32.PowerModes.StatusChange) return;
            _ui.BeginInvoke(() =>
            {
                bool battery = System.Windows.SystemParameters.PowerLineStatus == System.Windows.PowerLineStatus.Offline;
                if (battery == _onBattery) return;
                _onBattery = battery;
                Log.Info("picture: now on " + (battery ? "battery" : "mains power"));
                ApplyPictureQuality();
                if (!battery) PrepareRestoreNetSoon();
            }, DispatcherPriority.Background);
        };
        ApplyPictureQuality();
    }

    partial void OnPictureQualityChanged(string value)
    {
        if (value is not ("auto" or "eco" or "high")) { PictureQuality = "auto"; return; }
        if (SettingsService.Current.PictureQuality != value)
        {
            SettingsService.Current.PictureQuality = value;
            SettingsService.Save(notify: false);
        }
        SchedulePictureQuality();
    }

    partial void OnPictureDetailChanged(string value)
    {
        if (value is not ("off" or "mild" or "strong")) { PictureDetail = "off"; return; }
        if (SettingsService.Current.PictureDetail != value)
        {
            SettingsService.Current.PictureDetail = value;
            SettingsService.Save(notify: false);
        }
        SchedulePictureQuality();
    }

    partial void OnHdrBoostChanged(int value)
    {
        if (SettingsService.Current.HdrBoostNits != value)
        {
            SettingsService.Current.HdrBoostNits = value;
            SettingsService.Save(notify: false);
        }
        SchedulePictureQuality();
    }

    public void SetPictureQuality(string mode)
    {
        PictureQuality = mode;
        Osd?.Invoke(Controls.Glyphs.Quality, L.T("کیفیت تصویر: ", "Picture quality: ") + mode switch { "eco" => L.T("سبک", "Light"), "high" => L.T("بالا", "High"), _ => L.T("خودکار", "Auto") });
    }

    public void SetPictureDetail(string level)
    {
        PictureDetail = level;
        Osd?.Invoke(Controls.Glyphs.Quality, L.T("وضوح بیشتر: ", "Extra detail: ") + level switch { "mild" => L.T("ملایم", "Mild"), "strong" => L.T("قوی", "Strong"), _ => L.T("خاموش", "Off") });
    }

    public void SetHdrBoost(int nits)
    {
        HdrBoost = nits;
        Osd?.Invoke(Controls.Glyphs.Quality, nits > 0 ? L.T($"نور HDR برای ویدیوی معمولی: تا {Fa.Num(nits)} نیت", $"HDR highlights for regular video: up to {Fa.Num(nits)} nits") : L.T("نور HDR برای ویدیوی معمولی خاموش", "HDR highlights for regular video off"));
    }

    /// <summary>Debounced: several things change together when a file opens.</summary>
    private void SchedulePictureQuality()
    {
        _pictureTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) =>
        {
            _pictureTimer!.Stop();
            ApplyPictureQuality();
        }, _ui);
        _pictureTimer.Stop();
        _pictureTimer.Start();
    }

    /// <summary>
    /// The one place that sets the scalers, debanding, the colour shader, the detail shader and the
    /// HDR expansion. Called when the level, the source, restore, the cartoon shaders or the screen change.
    /// </summary>
    private void ApplyPictureQuality()
    {
        var level = PictureLevel();
        bool playing = HasMedia && !IsAudioOnly;
        bool hdrSource = _sourceGamma is "pq" or "hlg" || _awaitsColour;
        bool eightBit = playing && Math.Max(BitDepth(Mpv.GetString("video-params/hw-pixelformat")), BitDepth(Mpv.GetString("video-params/pixelformat"))) <= 8;

        // --- scalers (old-film restore keeps the best one whatever the level, except when frames drop)
        bool best = level == "high" || (!Adaptive && _restoreActive && level != "min");
        string scale = best ? "ewa_lanczossharp" : level == "eco" ? "lanczos" : "bilinear";
        var scene = _awaitsColour ? Scene.Hdr : CurrentScene;
        if (best && scene is Scene.Natural or Scene.Cinema) scale = "ewa_lanczos";
        string antiring = ProfileProtectsDetail ? "0.85" : best ? "0.6" : "0";
        // --- debanding: a starved stream, a restored old film, or any 8-bit source at the high level
        bool adaptiveDeblock = Adaptive && NativeDeblockActive && (_autoDeband || _compressedAtOpen);
        // (kept after VSR for a restored film: its chains were measured with it)
        bool deband = !((Adaptive && VsrActive && !_restoreActive) || adaptiveDeblock) && level != "min" && (_autoDeband || _restoreActive || (level == "high" && eightBit && !hdrSource));
        bool strong = !ProfileProtectsDetail && !Lightened(RenderBudget.Shed.DebandGentle) && (_autoDeband || _restoreActive);
        // --- colour from brightness: HD animation only (see the summary); the shader steps aside by itself
        //     when colour is not subsampled
        double sourceHeight = playing ? Mpv.GetDouble("video-params/h") ?? 0 : 0;
        bool cfl = level == "high" && !Lightened(RenderBudget.Shed.CflOff) && playing && (IsAnimation || CartoonActive) && sourceHeight >= 700 && !_autoDeband && !RestoreUsesNet && File.Exists(CflShader);
        // --- filmed video smaller than the screen, without VSR: the brightness networks and colour from brightness
        bool liveChanged = DecideLiveUpscale(level, playing, hdrSource, cfl);
        // --- detail: SDR only (the shader works in display-referred 0–1), not on top of restore or the cartoon networks
        // (after VSR or the live networks it is gentler: the picture was already sharpened as it was enlarged)
        var effectiveDetail = PictureDetail;
        if (scene == Scene.Detail) effectiveDetail = "strong";
        else if (scene == Scene.News && effectiveDetail == "off") effectiveDetail = "mild";
        else if (scene is Scene.Sport or Scene.Natural) effectiveDetail = "off";
        string? detail = !Lightened(RenderBudget.Shed.DetailOff) && !adaptiveDeblock && effectiveDetail != "off" && level != "min" && playing && !hdrSource && !_trueHdrActive && !_restoreActive && !CartoonActive
            ? WriteDetailShader(effectiveDetail == "strong", VsrActive || LiveUpscaleActive)
            : null;

        ApplyTemporal(); // a video filter: mpv answers whether it took it, so it can't wait for the others
        using var together = Mpv.Together(); // scalers, shaders and tone in one step, or mpv builds the chain several times
        bool linear = best && !hdrSource && !_trueHdrActive;
        // only what is written below: setting the same values again would rebuild the renderer in the first second of a film
        var applied = string.Join("|", level, scale, antiring, linear, deband ? (strong ? "D2" : "D1") : "D0", cfl ? "cfl" : "", detail ?? "", _liveNet);
        if (applied != _pictureApplied)
        {
            _pictureApplied = applied;
            Mpv.SetString("scale", scale);
            Mpv.SetString("cscale", scale);
            Mpv.SetString("scale-antiring", antiring);
            Mpv.SetString("cscale-antiring", antiring);
            Mpv.SetString("dscale", best ? "lanczos" : level == "min" ? "bilinear" : "hermite");
            Mpv.SetString("dscale-antiring", best ? "0.45" : "0");
            Mpv.SetFlag("correct-downscaling", level != "min");
            Mpv.SetFlag("linear-downscaling", linear);
            Mpv.SetFlag("deband", deband);
            if (deband)
            {
                // a starved stream needs wider, stronger smoothing; a good 8-bit source only the faint steps of skies
                Mpv.SetString("deband-iterations", strong ? "2" : "1");
                Mpv.SetString("deband-threshold", strong ? "56" : "32");
                Mpv.SetString("deband-range", strong ? "20" : "16");
                Mpv.SetString("deband-grain", strong ? "24" : "12");
            }
            // frames that drop while the renderer builds a new chain are the change, not the load
            _budget.Settle();
            bool shadersChanged = cfl != _cflActive || detail != _detailShader || liveChanged;
            _cflActive = cfl;
            _detailShader = detail;
            if (shadersChanged) ApplyShaders();
            if (level != _pictureLevel)
            {
                Log.Info($"picture: level {level} (choice {PictureQuality}{(_onBattery ? ", on battery" : "")}{(Lightened(RenderBudget.Shed.Minimal) ? ", lightened after dropped frames" : "")})");
                _pictureLevel = level;
            }
            Log.Info($"picture: scale={scale} deband={(deband ? (strong ? "strong" : "gentle") : "off")} cfl={cfl} live={_liveNet} detail={(detail != null ? PictureDetail : "off")}");
            if (liveChanged) UpdateTechInfo();
        }
        ApplyClean();
        ApplyHdrBoost(playing, hdrSource, level);
        UpdatePictureQualityState(level, playing, deband, hdrSource);
    }

    private void UpdatePictureQualityState(string level, bool playing, bool deband, bool hdrSource)
    {
        var parts = new List<string>();
        parts.Add(level switch
        {
            "high" => PictureQuality == "auto" ? L.T("خودکار: بالا", "Auto: high") : L.T("بالا", "High"),
            "eco" => _onBattery && PictureQuality == "auto" ? L.T("خودکار: سبک (روی باتری)", "Auto: light (on battery)") : L.T("مقیاس‌گذاری سبک", "Light scaling"),
            _ => _renderHint == LightestLevel && !Lightened(RenderBudget.Shed.Minimal)
                ? L.T("خودکار: سبک‌ترین حالت، تا این ویدیو روی این کارت گرافیک روان پخش شود", "Auto: the lightest mode, so this video plays smoothly on this graphics card")
                : L.T("موقتاً سبک‌ترین حالت — کارت گرافیک به پخش روان نمی‌رسید", "Temporarily the lightest mode — the graphics card couldn't keep playback smooth"),
        });
        if (playing && level == "high")
        {
            double srcH = Mpv.GetDouble("video-params/h") ?? 0, outH = Mpv.GetDouble("osd-dimensions/h") ?? 0;
            if (srcH > 0 && outH > 0)
                parts.Add(outH > srcH * 1.05 ? L.T($"بزرگ‌نمایی دقیق {Fa.Digits(((int)srcH).ToString())}p → {Fa.Digits(((int)outH).ToString())}p بدون هاله دور لبه‌ها", $"Precise upscaling {Fa.Digits(((int)srcH).ToString())}p → {Fa.Digits(((int)outH).ToString())}p without halos around edges")
                    : outH < srcH * 0.95 ? L.T("کوچک‌نمایی دقیق", "Precise downscaling") : L.T("هم‌اندازهٔ صفحه", "Same size as the screen"));
            // with hardware decoding the frame's own layout is in hw-pixelformat (nv12, p010: colour at half size)
            var pf = (Mpv.GetString("video-params/hw-pixelformat") ?? "") + " " + (Mpv.GetString("video-params/pixelformat") ?? "");
            if (_cflActive && !_trueHdrActive && (pf.Contains("420") || pf.Contains("nv12") || pf.Contains("p010") || pf.Contains("p016") || pf.Contains("422")))
                parts.Add(L.T("رنگ از روی روشنایی بازسازی می‌شود (CfL)", "Color rebuilt from brightness (CfL)"));
            if (deband && !_autoDeband && !_restoreActive) parts.Add(L.T("نوارهای رنگی محو", "Color banding smoothed"));
        }
        if (playing && _detailShader != null) parts.Add(L.T("وضوح بیشتر: ", "Extra detail: ") + (PictureDetail == "strong" ? L.T("قوی", "strong") : L.T("ملایم", "mild")));
        else if (playing && PictureDetail != "off" && level != "min")
            parts.Add(hdrSource || _trueHdrActive ? L.T("وضوح بیشتر برای تصویر HDR به کار نمی‌رود", "Extra detail isn't used for HDR pictures") : CartoonActive ? L.T("وضوح بیشتر: ارتقای کارتون خودش لبه‌ها را تیز می‌کند", "Extra detail: cartoon upscaling sharpens the edges itself") : _restoreActive ? L.T("وضوح بیشتر: بازسازی فیلم خودش انجام می‌دهد", "Extra detail: the film restore does it itself") : "");
        if (playing && hdrSource && _hdrToneMapped && !_trueHdrActive)
            parts.Add("HDR → SDR · " + SelectToneCurve(false, true, level));
        var state = string.Join(L.Sep, parts.Where(p => p.Length > 0));
        if (state != PictureQualityState) PictureQualityState = state;
    }

    internal static string SelectToneCurve(bool expand, bool mapped, string level) =>
        expand ? "bt.2446a" : !mapped || level == "min" ? "auto" : level == "high" ? "spline" : "bt.2390";

    // ------------------------------------------------------------ HDR light for ordinary video

    /// <summary>
    /// On a screen in HDR mode, ordinary (SDR) video sits at the brightness of white paper and never
    /// uses the screen's highlights. The renderer can stretch it (ITU-R BT.2446 method A, made for
    /// exactly this): mid-tones stay where they are and highlights reach the chosen peak. No AI, no
    /// extra GPU work; the driver's RTX Video HDR, when the viewer has that on, takes its place.
    /// </summary>
    private void ApplyHdrBoost(bool playing, bool hdrSource, string level)
    {
        bool hdrScreen = _targetGamma is "pq" or "hlg";
        bool on = false;
        string state = "";
        if (HdrBoost <= 0) state = "";
        else if (!playing) state = "";
        else if (hdrSource) state = L.T("این ویدیو خودش HDR است و همان‌طور نمایش داده می‌شود", "This video is already HDR and is shown as it is");
        else if (_trueHdrActive) state = L.T("به‌جای آن «تبدیل هوشمند به HDR» کارت گرافیک کار می‌کند", "The graphics card's “Smart HDR conversion” works instead");
        else if (!hdrScreen) state = L.T("HDR ویندوز برای این نمایشگر خاموش است؛ با روشن شدنش به کار می‌افتد", "Windows HDR is off for this display; it starts working once it's on");
        else
        {
            on = true;
            state = HdrBoost <= 500
                ? L.T($"فعال، نورهای درخشان تا {Fa.Num(HdrBoost)} نیت باز می‌شوند؛ سایه‌ها و میان‌مایه‌ها سر جایشان می‌مانند", $"Active · bright highlights open up to {Fa.Num(HdrBoost)} nits; shadows and midtones stay where they are")
                : L.T($"فعال، نورهای درخشان تا {Fa.Num(HdrBoost)} نیت باز می‌شوند و کل تصویر کمی روشن‌تر می‌شود", $"Active · bright highlights open up to {Fa.Num(HdrBoost)} nits and the whole picture gets a little brighter");
        }
        if (state != HdrBoostState) HdrBoostState = state;
        string peak = on ? HdrBoost.ToString(CultureInfo.InvariantCulture) : "auto";
        bool mapped = playing && hdrSource && _hdrToneMapped && !_trueHdrActive;
        string curve = SelectToneCurve(on, mapped, level);
        string key = $"{peak}|{curve}|{mapped}|{level}";
        if (on == _boostActive && key == _boostKey) return;
        _boostActive = on;
        _boostKey = key;
        Mpv.SetFlag("inverse-tone-mapping", on);
        Mpv.SetString("tone-mapping", curve);
        Mpv.SetString("gamut-mapping-mode", mapped ? "perceptual" : "auto");
        Mpv.SetString("hdr-compute-peak", mapped && level != "min" ? "yes" : "auto");
        Mpv.SetString("hdr-contrast-recovery", level == "min" ? "0" : "0.30");
        Mpv.SetString("target-peak", peak);
        // the screen is told the range actually used; otherwise its own peak (often 1000+ nits) would be the target
        Mpv.SetFlag("target-colorspace-hint-strict", !on);
        Log.Info(on ? $"picture: SDR expanded to {HdrBoost} nits (bt.2446a)" : "picture: HDR expansion off");
        UpdateTechInfo();
    }

    private string _boostKey = "";

    // ------------------------------------------------------------ the detail shader

    /// <summary>
    /// Contrast-adaptive sharpening at screen size (AMD FidelityFX CAS, MIT): it adds least where an
    /// edge already has contrast, so text and outlines get no halo, and nothing in flat areas, so
    /// compression noise is not lifted. Written to the cache once per strength.
    /// </summary>
    private static string? WriteDetailShader(bool strong, bool afterVsr = false) =>
        afterVsr ? WriteCasShader(strong ? 0.6 : 0.2, strong ? 0.8 : 0.5, strong ? "nava-detail1-vsr-strong.glsl" : "nava-detail1-vsr-mild.glsl")
                 : WriteCasShader(strong ? 1.0 : 0.35, strong ? 1.0 : 0.6, strong ? "nava-detail1-strong.glsl" : "nava-detail1-mild.glsl");

    private static string? WriteCasShader(double cas, double mix, string name)
    {
        var inv = CultureInfo.InvariantCulture;
        var file = Path.Combine(AppPaths.Ensure(Path.Combine(AppPaths.CacheDir, "shaders")), name);
        var text = DetailShaderSource.Replace("%CAS%", cas.ToString("0.00", inv)).Replace("%MIX%", mix.ToString("0.00", inv));
        try
        {
            if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text);
            return file;
        }
        catch (Exception ex)
        {
            Log.Warn("picture: cannot write the detail shader: " + ex.Message);
            return File.Exists(file) ? file : null;
        }
    }

    private const string DetailShaderSource = """
//!HOOK SCALED
//!BIND HOOKED
//!DESC Nava detail (contrast-adaptive sharpening)
#define CAS %CAS%
#define AMOUNT %MIX%
vec4 hook() {
    vec4 c = HOOKED_texOff(vec2(0.0));
    vec3 a = HOOKED_texOff(vec2(-1.0, 0.0)).rgb, b = HOOKED_texOff(vec2(1.0, 0.0)).rgb;
    vec3 d = HOOKED_texOff(vec2(0.0, -1.0)).rgb, e = HOOKED_texOff(vec2(0.0, 1.0)).rgb;
    vec3 mn = min(c.rgb, min(min(a, b), min(d, e))), mx = max(c.rgb, max(max(a, b), max(d, e)));
    vec3 amp = sqrt(clamp(min(mn, 1.0 - mx) / max(mx, 1e-4), 0.0, 1.0));
    vec3 w = -amp * mix(0.125, 0.2, CAS);
    vec3 r = (c.rgb + (a + b + d + e) * w) / (1.0 + 4.0 * w);
    // never outside what the neighbourhood already holds: no overshoot, no halo
    r = clamp(r, mn, mx);
    return vec4(mix(c.rgb, r, AMOUNT), c.a);
}
""";

    private IEnumerable<string> PictureTags()
    {
        if (_pictureLevel == "min") yield return "Light";
        if (_detailShader != null) yield return "Detail";
        if (_boostActive) yield return "SDR→HDR";
    }
}
