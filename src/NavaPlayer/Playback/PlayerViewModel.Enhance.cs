using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// AI video upscaling: NVIDIA RTX Video Super Resolution / Intel VSR through mpv's d3d11vpp filter.
/// It needs zero-copy D3D11 decoding (frames stay on the GPU) and only helps when the video is
/// smaller than the area it is shown in, so the scale factor follows the window size.
/// </summary>
public sealed partial class PlayerViewModel
{
    private DispatcherTimer? _vsrTimer;
    private double _vsrFactor;
    private bool _compressedAtOpen;
    private bool NativeDeblockActive => _deblockShader != null && _vsrFactor == 0 && !_restoreActive && !Anime4KActive && _appliedDeblock == _deblockShader;
    private bool _driverRefusedVsr;
    private string _gpuName = "";

    [ObservableProperty] private bool _aiUpscale;
    [ObservableProperty] private string _aiUpscaleState = "";

    /// <summary>Set by the view once the renderer knows which adapter it runs on.</summary>
    public string GpuName
    {
        get => _gpuName;
        set { if (_gpuName != value) _driverRefusedVsr = false; _gpuName = value ?? ""; OnPropertyChanged(); OnPropertyChanged(nameof(VsrSupported)); OnPropertyChanged(nameof(RtxHdrSupported)); ScheduleVsr(); PrepareRestoreNetSoon(); }
    }

    private bool _netPrepScheduled;

    /// <summary>
    /// With automatic restore on, the restore network is built once in the background shortly after the
    /// first start (and after an update), so the first old film already gets it. That keeps one core busy
    /// for up to a minute, so on battery it waits for the charger; an old film that needs it still starts it.
    /// </summary>
    private void PrepareRestoreNetSoon()
    {
        if (_netPrepScheduled || !FilmRestoreAuto || _gpuName.Length == 0) return;
        _netPrepScheduled = true;
        var timer = new DispatcherTimer(TimeSpan.FromSeconds(20), DispatcherPriority.ApplicationIdle, (s, _) =>
        {
            ((DispatcherTimer)s!).Stop();
            if (_onBattery)
            {
                _netPrepScheduled = false; // asked again when the charger is back
                return;
            }
            RestoreNetReady(startIfMissing: true);
        }, _ui);
        timer.Start();
    }

    public static string? DetectVsrVendor(string? gpuName)
    {
        if (string.IsNullOrWhiteSpace(gpuName)) return null;
        if (gpuName.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase)) return null;
        if (gpuName.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) return "nvidia";
        if (gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase)) return "intel";
        return null; // AMD: the playback engine has no way to ask its driver for this; Nava's own upscaling does the work there
    }

    public string? VsrVendor => DetectVsrVendor(_gpuName);

    public bool VsrSupported => VsrVendor != null;

    public bool VsrActive => _vsrFactor > 0;

    partial void OnAiUpscaleChanged(bool value)
    {
        if (SettingsService.Current.AiUpscale != value)
        {
            SettingsService.Current.AiUpscale = value;
            SettingsService.Save(notify: false);
            Osd?.Invoke("", value ? L.T("افزایش وضوح هوشمند روشن", "Smart upscaling on") : L.T("افزایش وضوح هوشمند خاموش", "Smart upscaling off"));
        }
        ScheduleVsr();
    }

    /// <summary>A file was just opened, and whether the card's upscaler (VSR) will work on it is not known yet.</summary>
    private bool _vsrUndecided;

    /// <summary>
    /// VSR needs hardware decoding, which is only confirmed about a second into the film. Until then nothing else is
    /// put in its place: the network that used to fill that second (FSRCNNX) was built, shown for a moment and thrown
    /// away again, which made the picture hesitate twice and change its look.
    /// </summary>
    private bool VsrExpected(double srcW, double srcH, double outW, double outH) =>
        _vsrUndecided && (AiUpscale || _restoreActive) && VsrSupported && !_driverRefusedVsr && !_vsrFaulted
        && !Lightened(RenderBudget.Shed.Minimal) && !Lightened(RenderBudget.Shed.VsrOff) && !CleanBlocksVsr
        && HwdecCurrent is ("" or "d3d11va") && SettingsService.Current.HwDec != "no"
        && srcW > 0 && srcH > 0 && Math.Min(outW / srcW, outH / srcH) >= 1.2;

    /// <summary>Debounced: window resizes and video reconfigurations arrive in bursts.</summary>
    private void ScheduleVsr()
    {
        _vsrTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (_, _) =>
        {
            _vsrTimer!.Stop();
            _vsrUndecided = false;
            ApplyVsr();
        }, _ui);
        _vsrTimer.Stop();
        _vsrTimer.Start();
    }

    private void ApplyVsr()
    {
        double factor = 0;
        string state = "";
        double srcW = Mpv.GetDouble("video-params/w") ?? 0, srcH = Mpv.GetDouble("video-params/h") ?? 0;
        double outW = Mpv.GetDouble("osd-dimensions/w") ?? 0, outH = Mpv.GetDouble("osd-dimensions/h") ?? 0;
        UpdateRestore(); // old-film restore uses VSR even with the switch off
        bool compressed = Adaptive && (_autoDeband || _compressedAtOpen) && !IsAnimation && _sourceGamma is not ("pq" or "hlg");
        // Changing vf rebuilds the decoder chain. For a newly detected low bitrate
        // during playback prefer a native-resolution shader; reserve VPP for upscaling
        // requested explicitly or known to be useful when the file opens.
        bool wanted = AiUpscale || _restoreActive || (compressed && _compressedAtOpen);
        var (fitW, fitH) = RestoreSourceSize(srcW, srcH); // a cut black frame leaves a smaller picture to fill the screen
        bool vsrReady = false;

        if (!wanted) state = "";
        else if (!VsrSupported) state = L.T("کارت گرافیک این سیستم پشتیبانی نمی‌کند (فقط NVIDIA RTX و Intel)", "This system's graphics card doesn't support it (NVIDIA RTX and Intel only)");
        else if (_driverRefusedVsr) state = L.T("درایور ارتقای سخت‌افزاری را نپذیرفت", "The driver refused hardware upscaling");
        else if (_vsrFaulted) state = L.T("درایور کارت گرافیک هنگام افزایش وضوح از کار افتاد؛ تا اجرای بعدی برنامه خاموش است", "The graphics driver crashed during upscaling; it's off until the app restarts");
        else if (Lightened(RenderBudget.Shed.Minimal)) state = L.T("برای پخش روان‌تر، موقتاً سبک شده است", "Temporarily lightened for smoother playback");
        else if (Lightened(RenderBudget.Shed.VsrOff)) state = L.T("برای پخش روان‌تر، موقتاً خاموش است", "Temporarily off for smoother playback") + (_restoreActive ? L.T("؛ بازسازی بدون آن ادامه دارد", "; restore continues without it") : "");
        else if (!HasMedia || IsAudioOnly) state = "";
        else if (Anime4KActive) state = L.T("به‌جای آن «ارتقای کارتون و انیمه» کار می‌کند (هر دو با هم تصویر را دوبار بزرگ می‌کنند)", "“Cartoon and anime upscaling” works instead (both together would upscale the picture twice)");
        else if (CleanBlocksVsr) state = L.T("برای بررسی و برگرداندن تله‌سینه، این ویدیو با رمزگشایی کپی پخش می‌شود؛ هوش مصنوعی کارت گرافیک در این حالت کار نمی‌کند", "To check and reverse telecine, this video plays with copy-back decoding; the graphics card's AI doesn't work in this mode");
        else if (HwdecCurrent != "d3d11va") state = L.T("نیازمند رمزگشایی سخت‌افزاری است", "Needs hardware decoding");
        else if (srcH <= 0 || outH <= 0) state = "";
        else
        {
            vsrReady = true;
            // Fit the video into the output; below ~1.2× the gain is not worth the GPU time.
            double fit = Math.Min(outW / fitW, outH / fitH);
            if (fit >= 1.2) factor = Math.Min(4, Math.Round(fit * 4) / 4);
        }

        // old-film restore picks its chain (and with it VSR's factor): see RestoreChain
        _restorePlan = _restoreActive ? PlanRestore(srcW, srcH, outW, outH, vsrReady) : default;
        if (_restoreActive && vsrReady) factor = _restorePlan.Vsr;
        if (vsrReady)
            state = factor > 0
                ? L.T($"فعال، {Fa.Digits(((int)srcH).ToString())}p → {Fa.Digits(((int)Math.Round(srcH * factor)).ToString())}p", $"Active · {Fa.Digits(((int)srcH).ToString())}p → {Fa.Digits(((int)Math.Round(srcH * factor)).ToString())}p")
                  + (_restorePlan.Kind == RestoreChain.Kind.VsrNet ? L.T(" (و دو برابر دیگر با شبکهٔ عصبی بازسازی)", " (and doubled again by the restore network)") : "")
                : _restoreActive && _restorePlan.UsesNet
                    ? srcH < RestoreChain.MinVsrSource
                        ? L.T("زیر ۳۶۰p کارایی ندارد؛ شبکهٔ عصبی بازسازی به‌جای آن کار می‌کند", "Not useful below 360p; the restore network works instead")
                        : L.T("شبکهٔ عصبی بازسازی به‌جای آن کار می‌کند", "The restore network works instead")
                    : L.T("وضوح ویدیو از صفحه بیشتر است؛ نیازی نیست", "The video is sharper than the screen; not needed");

        bool hdr = DecideTrueHdr();
        AiUpscaleState = NativeDeblockActive && factor == 0 ? L.T("کاهش آثار فشرده‌سازی در وضوح اصلی", "Reducing compression artifacts at native resolution") : wanted ? state : "";
        FinishRestore(srcW, srcH, factor, state);

        SchedulePictureQuality(); // restore and the output size have just been decided
        if (Math.Abs(factor - _vsrFactor) < 0.01 && hdr == _trueHdrActive) return;
        _vsrFactor = factor;
        if (hdr != _trueHdrActive) _trueHdrConfirmed = false;
        _trueHdrActive = hdr;
        ApplyVideoFilters();
        if (EffectiveCrop != null) ApplyCrop(false); // its pixels follow the VSR factor
        OnPropertyChanged(nameof(VsrActive));
        OnPropertyChanged(nameof(TrueHdrActive));
        UpdateTechInfo();
        Log.Info($"vsr: factor={factor} truehdr={hdr} src={srcW}x{srcH} out={outW}x{outH} vendor={VsrVendor}");
    }

    // ------------------------------------------------------------ RTX Video HDR

    /// <summary>
    /// NVIDIA RTX Video HDR: the driver turns SDR video into HDR (BT.2020 PQ) inside the same
    /// d3d11vpp video processor that does VSR, and mpv then shows it on an HDR swap chain. It is
    /// only worth it — and only right — when Windows HDR is on for the screen the video is on.
    /// </summary>
    [ObservableProperty] private bool _rtxHdr;
    [ObservableProperty] private string _rtxHdrState = "";
    /// <summary>Windows HDR is off for the player's screen: the panel offers the Windows setting.</summary>
    [ObservableProperty] private bool _displayHdrOff;

    private IntPtr _videoHwnd;
    private bool _trueHdrActive;     // requested from the filter
    private bool _trueHdrConfirmed;  // mpv reported that the driver switched it on
    private bool _trueHdrRefused;    // the driver said no (not supported, or off in the NVIDIA App)
    private GpuInfo.DisplayHdr _display;

    public bool RtxHdrSupported => VsrVendor == "nvidia";
    public bool TrueHdrActive => _trueHdrActive;

    partial void OnRtxHdrChanged(bool value)
    {
        if (SettingsService.Current.RtxHdr != value)
        {
            SettingsService.Current.RtxHdr = value;
            SettingsService.Save(notify: false);
            Osd?.Invoke("", value ? L.T("تبدیل هوشمند به HDR روشن", "Smart HDR conversion on") : L.T("تبدیل هوشمند به HDR خاموش", "Smart HDR conversion off"));
        }
        _trueHdrRefused = false; // the viewer may have just enabled it in the NVIDIA App
        ScheduleVsr();
    }

    private bool DecideTrueHdr()
    {
        _display = RtxHdr && _videoHwnd != IntPtr.Zero ? GpuInfo.HdrFor(_videoHwnd) : default;
        DisplayHdrOff = RtxHdr && _display.Known && !_display.HdrOn;
        var gamma = Mpv.GetString("video-params/gamma") ?? "";
        string state;
        bool on = false;
        if (!RtxHdr) state = "";
        else if (!RtxHdrSupported) state = L.T("فقط کارت‌های NVIDIA RTX (سری ۲۰ به بعد) این قابلیت را دارند", "Only NVIDIA RTX cards (20 series and later) have this feature");
        else if (_vsrFaulted) state = L.T("درایور کارت گرافیک از کار افتاده بود؛ تا اجرای بعدی برنامه خاموش است", "The graphics driver crashed earlier; it's off until the app restarts");
        else if (_trueHdrRefused) state = L.T("درایور NVIDIA آن را نپذیرفت. در NVIDIA App › System › Video گزینهٔ «RTX Video HDR» را روشن کنید (درایور ۵۵۱ یا جدیدتر).", "The NVIDIA driver refused it. In NVIDIA App › System › Video, turn on “RTX Video HDR” (driver 551 or later).");
        else if (!HasMedia || IsAudioOnly) state = "";
        else if (gamma is "pq" or "hlg") state = L.T("این ویدیو خودش HDR است و همان‌طور نمایش داده می‌شود", "This video is already HDR and is shown as it is");
        else if (_display.Known && !_display.HdrOn) state = L.T("HDR ویندوز برای این نمایشگر خاموش است؛ برای دیدن نتیجه آن را روشن کنید", "Windows HDR is off for this display; turn it on to see the result");
        else if (Anime4KActive) state = L.T("هم‌زمان با «ارتقای کارتون و انیمه» کار نمی‌کند (شیدرهای کارتون برای تصویر SDR ساخته شده‌اند)", "Doesn't work together with “Cartoon and anime upscaling” (the cartoon shaders are made for SDR pictures)");
        else if (HwdecCurrent != "d3d11va") state = L.T("نیازمند رمزگشایی سخت‌افزاری است", "Needs hardware decoding");
        else
        {
            on = true;
            var peak = _display.MaxNits > 100 ? L.T("، اوج روشنایی ", " · peak brightness ") + Fa.Num(_display.MaxNits) + L.T(" نیت", " nits") : "";
            state = (_trueHdrConfirmed ? L.T("فعال ✓، SDR → HDR", "Active ✓ · SDR → HDR") : L.T("در حال روشن شدن، SDR → HDR", "Turning on · SDR → HDR")) + peak;
        }
        RtxHdrState = state;
        return on;
    }

    /// <summary>mpv's d3d11vpp tells (as warnings, so they reach us) whether the driver took RTX Video HDR.</summary>
    private void WatchTrueHdrLog(string text)
    {
        if (!_trueHdrActive) return;
        if (text.StartsWith("Tagging image output as HDR", StringComparison.Ordinal))
        {
            if (_trueHdrConfirmed) return;
            _trueHdrConfirmed = true;
            Log.Info("truehdr: the driver switched RTX Video HDR on");
        }
        else if (text.StartsWith("NVIDIA RTX Video HDR not supported", StringComparison.Ordinal)
                 || text.StartsWith("Failed to enable NVIDIA RTX Video HDR", StringComparison.Ordinal))
        {
            _trueHdrRefused = true;
            Log.Warn("truehdr: the driver refused RTX Video HDR: " + text.Trim());
        }
        else return;
        _ui.BeginInvoke(ApplyVsr, DispatcherPriority.Background);
    }

    public void OpenWindowsHdrSettings()
    {
        foreach (var uri in new[] { "ms-settings:display-hdr", "ms-settings:display" })
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true }); return; }
            catch (Exception ex) { Log.Warn($"cannot open {uri}: {ex.Message}"); }
        }
    }

    // ------------------------------------------------------------ smooth motion

    private double _displayFps;

    /// <summary>
    /// A 24 fps film on a 60/144/165 Hz screen shows each frame for an uneven number of refreshes
    /// (3-2-3-2…), which reads as judder in slow pans. display-resample times video to the display
    /// (nudging audio speed by a fraction of a percent) and interpolation blends only the frame that
    /// straddles a refresh — real frames, no generated in-betweens.
    /// </summary>
    [ObservableProperty] private bool _smoothMotion;
    [ObservableProperty] private bool _smoothMotionAuto = SettingsService.Current.SmoothMotionAuto;
    [ObservableProperty] private string _smoothMotionState = "";
    /// <summary>Smooth motion switched on by itself for this video (SmoothMotion off, judder expected).</summary>
    private bool _smoothTiming;

    partial void OnSmoothMotionAutoChanged(bool value)
    {
        _preferAudioClock = false;
        InterruptSync();
        SettingsService.Current.SmoothMotionAuto = value;
        SettingsService.Save(notify: false);
        UpdateSmoothMotionState();
    }
    public bool SmoothMotionActive { get; private set; }

    partial void OnSmoothMotionChanged(bool value)
    {
        if (SettingsService.Current.SmoothMotion != value)
        {
            SettingsService.Current.SmoothMotion = value;
            SettingsService.Save(notify: false);
            Osd?.Invoke("\uE916", value ? L.T("حرکت نرم روشن", "Smooth motion on") : L.T("حرکت نرم خاموش", "Smooth motion off"));
        }
        _preferAudioClock = false;
        InterruptSync();
        UpdateSmoothMotionState();
    }

    private void UpdateSmoothMotionState()
    {
        _displayFps = Mpv.GetDouble("display-fps") ?? 0;
        double fps = Mpv.GetDouble("container-fps") ?? 0;
        bool active = false;
        string state = "";
        // judder: the screen's refresh is not a whole multiple of the frame rate (25 fps on 120 Hz, 24 on 60 Hz);
        // only then, and only for film-like rates, is the automatic mode worth the extra GPU work
        bool judder = HasMedia && !IsAudioOnly && _displayFps > 1 && fps is > 1 and <= 31
                      && Math.Abs(_displayFps / fps - Math.Round(_displayFps / fps)) > 0.04;
        bool wantAuto = !SmoothMotion && SmoothMotionAuto && judder;
        bool requested = SmoothMotion || wantAuto;
        bool useDisplay = requested && !_preferAudioClock && _spdif == null && !IsAudioOnly;
        if (useDisplay != _smoothTiming)
        {
            InterruptSync();
            _smoothTiming = useDisplay;
            Mpv.SetString("video-sync", useDisplay ? "display-resample" : "audio");
            Mpv.SetFlag("interpolation", useDisplay);
        }
        if (requested && _spdif != null)
            state = L.T("هنگام ارسال مستقیم صدا، زمان‌بندی تصویر با صدا هماهنگ می‌شود.", "Using the audio clock during surround passthrough.");
        else if (requested && _preferAudioClock)
            state = L.T("برای حفظ هماهنگی صدا و تصویر، حرکت نرم برای این ویدیو متوقف شد.", "Smooth motion suspended for this video to maintain A/V sync.");
        else if (wantAuto)
        {
            active = true;
            state = L.T($"خودکار، {Fa.Num(fps, "0.###")} فریم روی {Fa.Num(_displayFps, "0")} هرتز — لرزش حذف می‌شود", $"Auto · {Fa.Num(fps, "0.###")} fps on {Fa.Num(_displayFps, "0")} Hz — judder removed");
        }
        else if (SmoothMotion && HasMedia && !IsAudioOnly)
        {
            if (_displayFps <= 1)
                state = L.T("نرخ نوسازی نمایشگر شناخته نشد؛ پخش به روش عادی ادامه دارد.", "The display's refresh rate couldn't be detected; playback continues normally.");
            else
            {
                active = true;
                var hz = Fa.Num(_displayFps, "0") + L.T(" هرتز", " Hz");
                if (fps <= 1) state = L.T("فعال، هماهنگ با نمایشگر ", "Active · matched to the display ") + hz;
                else
                {
                    double ratio = _displayFps / fps;
                    bool even = Math.Abs(ratio - Math.Round(ratio)) < 0.02;
                    state = L.T($"فعال، {Fa.Num(fps, "0.###")} فریم روی {hz} — ", $"Active · {Fa.Num(fps, "0.###")} fps on {hz} — ") + (even ? L.T("هم‌گامی دقیق", "exact sync") : L.T("لرزش حذف می‌شود", "judder removed"));
                }
            }
        }
        SmoothMotionState = state;
        if (active != SmoothMotionActive)
        {
            SmoothMotionActive = active;
            UpdateTechInfo();
        }
    }

    /// <summary>The whole -vf chain in one place: GPU scaler first, then software filters.</summary>
    private string _vfApplied = "";

    private bool ApplyVideoFilters()
    {
        var chain = new List<string>(CleanFilters()); // colour override and field filters work on the frames as decoded
        var vpp = new List<string>();
        if (_vsrFactor > 0 && VsrVendor is { } vendor)
            vpp.Add(string.Create(CultureInfo.InvariantCulture, $"scale={_vsrFactor:0.##}:scaling-mode={vendor}"));
        if (_trueHdrActive) vpp.Add("nvidia-true-hdr");
        // one video processor does both in one GPU pass; the "vsr" label is what the recovery code watches
        if (vpp.Count > 0) chain.Add("@vsr:d3d11vpp=" + string.Join(":", vpp));
        // mpv tags what comes back with a guessed 1000-nit peak; the driver aims at the screen's own peak
        if (_trueHdrActive && _display.MaxNits is > 100 and < 10000)
            chain.Add(string.Create(CultureInfo.InvariantCulture, $"@hdrpeak:format=max-luma={_display.MaxNits:0}"));
        if (Mirror) chain.Add("@mirror:hflip");
        var vf = string.Join(",", chain);
        if (vf != _vfApplied)
        {
            if (!Mpv.SetString("vf", vf)) return false;
            _vfApplied = vf; // reapplying it would restart the field-matching filter
        }
        // the swap chain has to switch to HDR10 for the result to reach the screen as HDR
        Mpv.SetString("target-colorspace-hint", _trueHdrActive ? "yes" : "auto");
        return true;
    }
}
