using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Old-film restore: for small, soft, blocky sources (old TV and VHS transfers, 240p–576p web copies).
/// Everything runs on the GPU while the film plays, nothing is downloaded or kept: RTX/Intel VSR
/// rebuilds the picture at up to 4× (it is forced on even when the general switch is off), one
/// shader of ours sharpens edges without halos, lifts mid-detail and colour that fade took away and
/// smooths flat areas when VSR is not there, debanding hides the steps in skies and shadows, and
/// the black frame that web copies put around the picture (often carrying a site's watermark) is
/// found in a few frames and cut away, so the film itself fills the screen.
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>Sources this tall or smaller are restored by themselves (setting on).</summary>
    private const double RestoreMaxHeight = 576;
    /// <summary>…and up to this height when the file is starved of bitrate (small web copies of 720p).</summary>
    private const double RestoreMaxHeightCompressed = 720;

    [ObservableProperty] private bool _filmRestoreAuto = SettingsService.Current.FilmRestoreAuto;
    [ObservableProperty] private bool _filmRestoreCrop = SettingsService.Current.FilmRestoreCrop;
    /// <summary>Restore this video whatever its size (the viewer asked; not kept for the next file).</summary>
    [ObservableProperty] private bool _filmRestore;
    [ObservableProperty] private string _filmRestoreState = "";

    private bool _restoreActive;
    private string[]? _restoreShaders; // the shader files in use, or null
    private RestoreChain.Plan _restorePlan;
    private bool RestoreUsesNet => _restoreActive && _restorePlan.UsesNet;
    private string _shadersApplied = "";
    private (double L, double T, double R, double B)? _crop; // the picture inside its black frame, as fractions (applied)
    private (double L, double T, double R, double B)? _cropFound; // what this file's frames showed, kept while restore is switched off
    private readonly List<(double L, double T, double R, double B)> _cropSamples = new();
    private DispatcherTimer? _cropTimer;
    private int _cropTries;
    private bool _cropBusy;
    private string _cropApplied = "x";

    public bool RestoreActive => _restoreActive;

    partial void OnFilmRestoreAutoChanged(bool value)
    {
        if (SettingsService.Current.FilmRestoreAuto != value)
        {
            SettingsService.Current.FilmRestoreAuto = value;
            SettingsService.Save(notify: false);
        }
        ScheduleVsr();
    }

    partial void OnFilmRestoreCropChanged(bool value)
    {
        if (SettingsService.Current.FilmRestoreCrop != value)
        {
            SettingsService.Current.FilmRestoreCrop = value;
            SettingsService.Save(notify: false);
        }
        if (!value) SetCrop(null);
        else if (_restoreActive && !IsChannelMode) StartBorderDetection();
        ScheduleVsr();
    }

    partial void OnFilmRestoreChanged(bool value)
    {
        Osd?.Invoke("", value ? L.T("بازسازی تصویر برای این ویدیو روشن", "Picture restore for this video on") : L.T("بازسازی تصویر برای این ویدیو خاموش", "Picture restore for this video off"));
        ScheduleVsr();
    }

    /// <summary>A new file: its frame and size are not known yet.</summary>
    private void ResetRestore()
    {
        _cropTimer?.Stop();
        _netDeferred = _netBlockedForFile = _waitForPause = false;
        _netCheckKey = null;
        _cropSamples.Clear();
        _cropTries = 0;
        _cropFound = null;
        if (_restoreActive) SetRestoreActive(false);
        _cropApplied = "x"; // a new file: clear it for certain
        SetCrop(null);
        if (FilmRestore) FilmRestore = false;
    }

    /// <summary>Decides from the source and the switches; runs with every VSR decision (size, window, decoder changes).</summary>
    private void UpdateRestore()
    {
        double srcH = Mpv.GetDouble("video-params/h") ?? 0;
        // the choice kept for this series or film comes first; "this video" still forces it on for the file
        string choice = FilmRestoreChoice;
        bool autoWants = FilmRestoreAuto && !IsChannelMode && !TemporalClean && !ProfileProtectsDetail && (srcH <= RestoreMaxHeight || (srcH <= RestoreMaxHeightCompressed && _compressedAtOpen));
        bool want = HasMedia && !IsAudioOnly && srcH > 0
                    && (FilmRestore || choice == "on" || (choice != "off" && autoWants));
        string state = "";
        bool active = false;
        if (!want) state = "";
        else if (Anime4KActive) state = L.T("به‌جای آن «ارتقای کارتون و انیمه» کار می‌کند", "“Cartoon and anime upscaling” works instead");
        else if (Lightened(RenderBudget.Shed.Minimal)) state = L.T("برای پخش روان‌تر، موقتاً خاموش است", "Temporarily off for smoother playback");
        else active = true;

        if (active != _restoreActive)
        {
            SetRestoreActive(active);
            Log.Info($"restore: {(active ? "on" : "off")} src={srcH}p");
        }
        FilmRestoreState = state; // the active text is written with the VSR result (below)
    }

    private void SetRestoreActive(bool active)
    {
        _restoreActive = active;
        ApplyPictureQuality(); // restore asks for the best scaler and debanding; without it the viewer's level decides
        if (active && FilmRestoreCrop && !IsChannelMode) StartBorderDetection();
        if (active && _vhsCut > 0) ApplyCrop(true);
        if (!active)
        {
            _cropTimer?.Stop();
            if (_cropFound == null) { _cropTries = 0; _cropSamples.Clear(); } // an unfinished look starts over next time
            if (_crop != null) SetCrop(null);
            else if (_vhsCut > 0) ApplyCrop(true);
            _restorePlan = default;
            if (_restoreShaders != null) { _restoreShaders = null; ApplyShaders(); }
        }
        OnPropertyChanged(nameof(RestoreActive));
    }

    /// <summary>The source size restore works from: the picture inside the black frame, once found.</summary>
    private (double W, double H) RestoreSourceSize(double srcW, double srcH) =>
        EffectiveCrop is { } c ? (srcW * (c.R - c.L), srcH * (c.B - c.T)) : (srcW, srcH);

    private static string RestoreNetShader => Path.Combine(ArtCnnDir, "ArtCNN_C4F16_DS.glsl");

    /// <summary>
    /// Which chain restores this file (see <see cref="RestoreChain"/>). The network counts only once it is
    /// compiled for this card; until then (once, about a minute after the first start) the chain without
    /// it plays and the network is built by a hidden mpv in the background, then taken in.
    /// </summary>
    private RestoreChain.Plan PlanRestore(double srcW, double srcH, double outW, double outH, bool vsrReady)
    {
        var (w, h) = RestoreSourceSize(srcW, srcH);
        if (w <= 0 || h <= 0 || outW <= 0 || outH <= 0) return default;
        double fit = Math.Min(outW / w, outH / h);
        bool hdr = _sourceGamma is "pq" or "hlg" || _trueHdrActive;
        bool net = !_netBlockedForFile && !hdr && !Lightened(RenderBudget.Shed.RestoreNetOff) && RestoreNetReady(startIfMissing: true);
        // NVIDIA's VSR is the measured base of chains 1 and 2; Intel's carries the picture only when the network cannot
        RestoreChain.Plan Choose(bool withNet) => RestoreChain.Choose(fit, h, srcH, vsrReady && (VsrVendor == "nvidia" || !withNet), withNet);
        if (net && _waitForPause && !IsPaused) return Choose(false);
        if (IsPaused) _waitForPause = false;
        var plan = Choose(net);
        // taken in only while the picture renders steadily (or at the start, or paused): switching the network
        // in loads it into the renderer, which must not land on a scene that is already struggling
        if (plan.UsesNet && !RestoreChain.NetSwitchAllowed(RestoreUsesNet && _restoreShaders != null, Adaptive, IsPaused, _budget.Starting,
                _budget.Level == RenderBudget.Quality.Full, (Environment.TickCount64 - _lastDropTick) / 1000.0))
        {
            if (!_netDeferred) Log.Info("restore network: ready, waiting for steady rendering to switch it in");
            _netDeferred = true;
            return Choose(false);
        }
        _netDeferred = false;
        return plan;
    }

    private static string[] RestoreNetFiles() =>
        new[] { RestoreNetShader, KrigShader, WriteFilmRestore(RestoreChain.Tuning(new(RestoreChain.Kind.Net, 0))) ?? "" };

    private string? _netKey;
    private bool _netDeferred, _netBlockedForFile, _waitForPause;
    private long _lastDropTick;
    // the first switch to the network in this run is watched: a stall means the prepared shaders did not hold
    private string? _netCheckKey, _netConfirmedKey;
    private long _netCheckUntil;
    private long _netCheckDrops;

    /// <summary>Health sample (twice a second while playing): deferred switch, and the check after the first one.</summary>
    private void WatchRestoreNet(long now, long drops, double fps, bool steady)
    {
        if (drops > 0) _lastDropTick = now;
        // switched in while paused (or at the start): the first seconds of playing with it are the check
        if (_netCheckKey == null && RestoreUsesNet && _restoreShaders != null && _netKey != null && _netKey != _netConfirmedKey)
        {
            _netCheckKey = _netKey;
            _netCheckUntil = now + 5000;
            _netCheckDrops = 0;
            return;
        }
        if (_netCheckKey != null)
        {
            if (!RestoreUsesNet || _restoreShaders == null)
            {
                _netCheckKey = null;
                return;
            }
            if (now <= _netCheckUntil) _netCheckDrops += drops;
            if (now > _netCheckUntil || _netCheckDrops > 2)
            {
                if (_netCheckDrops > 2)
                {
                    Log.Info($"restore network: {_netCheckDrops} drops, reverting for this item");
                    if (_netCheckDrops >= Math.Max(12, fps)) NetWarmup.Invalidate(_netCheckKey);
                    _netBlockedForFile = true;
                    _netCheckKey = null;
                    ApplyVsr();
                    return;
                }
                else
                {
                    Log.Info($"restore network: confirmed by the player ({_netCheckDrops} frames dropped while switching)");
                    _netConfirmedKey = _netCheckKey;
                }
                _netCheckKey = null;
            }
        }
        // re-planned directly (ScheduleVsr waits for a quiet moment, and these samples come every 500 ms)
        if (_netDeferred && steady && _restoreActive && RestoreChain.NetSwitchAllowed(false, Adaptive, IsPaused, _budget.Starting,
                _budget.Level == RenderBudget.Quality.Full, (now - _lastDropTick) / 1000.0))
        {
            Log.Info("restore network: rendering is steady, switching it in");
            ApplyVsr();
        }
    }

    private bool RestoreNetReady(bool startIfMissing)
    {
        if (!File.Exists(RestoreNetShader) || !File.Exists(KrigShader)) return false;
        var files = RestoreNetFiles();
        if (files.Any(f => f.Length == 0)) return false;
        // the driver is part of the key: after an update the cache may not hold what the new one wants
        var key = _netKey = NetWarmup.Key(_gpuName + "|" + GpuInfo.DriverVersion(_gpuName), files);
        if (NetWarmup.IsReady(key)) return true;
        if (startIfMissing && _gpuName.Length > 0 && !NetWarmup.IsRunning && !NetWarmup.Failed(key))
        {
            Log.Info("restore network: preparing it in the background");
            NetWarmup.Start(key, files, _gpuName).ContinueWith(t => _ui.BeginInvoke(() =>
            {
                Log.Info("restore network: " + (t.Result ? "ready" : "not available"));
                if (t.Result && HasMedia && _restoreActive && !RestoreUsesNet && !IsPaused)
                {
                    _waitForPause = true;
                    _netDeferred = false;
                    Log.Info("restore network: prepared during playback, deferred until pause or next item");
                }
                ScheduleVsr();
            }), TaskScheduler.Default);
        }
        return false;
    }

    /// <summary>FilmRestore with the chain's settings, written to the cache (the shipped file when null).</summary>
    private static string? WriteFilmRestore((double Step, double Sharp, double Clarity, double Denoise, double Cas)? t)
    {
        var shipped = Path.Combine(AppContext.BaseDirectory, "shaders", "nava", "FilmRestore.glsl");
        if (t is not { } v) return shipped;
        try
        {
            var inv = CultureInfo.InvariantCulture;
            string F(double x) => x.ToString("0.00", inv);
            var src = File.ReadAllText(shipped);
            var text = src.Replace("#define STEP 1.0", "#define STEP " + F(v.Step)).Replace("#define SHARP 0.75", "#define SHARP " + F(v.Sharp))
                .Replace("#define CLARITY 0.2", "#define CLARITY " + F(v.Clarity)).Replace("#define DENOISE 0.55", "#define DENOISE " + F(v.Denoise))
                .Replace("#define CAS 0.0", "#define CAS " + F(v.Cas));
            if (text == src) { Log.Warn("restore: FilmRestore.glsl has changed; its settings were not applied"); return shipped; }
            return WriteShader(string.Create(inv, $"nava-restore-{v.Step:0.00}-{v.Sharp:0.00}-{v.Clarity:0.00}-{v.Denoise:0.00}-{v.Cas:0.00}.glsl"), text);
        }
        catch (Exception ex) { Log.Warn("restore: " + ex.Message); return shipped; }
    }

    /// <summary>After VSR picked its factor: the shaders for that chain and the state line.</summary>
    private void FinishRestore(double srcW, double srcH, double factor, string vsrState)
    {
        string[]? shaders = null;
        var plan = _restoreActive ? _restorePlan : default;
        if (_restoreActive)
        {
            // kept while the render budget is lightened (restore is off only at its lowest level): dropping it and
            // bringing it back whenever the budget moves made the detail come and go
            if (_sourceGamma is not ("pq" or "hlg") && !_trueHdrActive)
            {
                if (plan.UsesNet) shaders = RestoreNetFiles();
                // chain 1 tuned for the VSR factor actually running (the plan's, unless VSR was refused meanwhile)
                else if (factor > 0) shaders = WriteFilmRestore(RestoreChain.Tuning(new(RestoreChain.Kind.Vsr, factor))) is { } f ? new[] { f } : null;
                else shaders = WriteFilmRestore(null) is { } f0 ? new[] { f0 } : null;
            }
            var (w, h) = RestoreSourceSize(srcW, srcH);
            string Size(double x, double y) => Fa.Digits($"{(int)Math.Round(x)}×{(int)Math.Round(y)}");
            var parts = new List<string> { L.T("فعال، ", "Active · ") + Size(w, h) };
            if (factor > 0) parts[0] += L.T(" ← ", " → ") + Size(w * factor, h * factor) + L.T(" با هوش مصنوعی کارت گرافیک", " with the graphics card's AI");
            if (plan.UsesNet && shaders != null)
            {
                double vf = factor > 0 ? factor : 1;
                parts[0] += L.T(" ← ", " → ") + Size(w * vf * 2, h * vf * 2) + L.T(" با شبکهٔ عصبی ArtCNN", " with the ArtCNN neural network");
                parts.Add(L.T("حذف نویز، تیز کردن و بازسازی رنگ و جزئیات", "Denoising, sharpening and restoring color and detail"));
            }
            else if (shaders != null) parts.Add(factor > 0 ? L.T("کاهش نویز و بازسازی جزئیات پس از هوش مصنوعی", "Noise reduction and detail restore after the AI") : L.T("بازسازی جزئیات و کاهش نویز", "Detail restore and noise reduction"));
            parts.Add(L.T("نرم کردن نوارهای رنگی", "Smoothing color banding"));
            if (plan.Kind == RestoreChain.Kind.Shader && factor <= 0 && vsrState.Length > 0) parts.Add(L.T("هوش مصنوعی کارت گرافیک: ", "Graphics card AI: ") + vsrState);
            if (!plan.UsesNet && NetWarmup.IsRunning) parts.Add(L.T("شبکهٔ عصبی بازسازی برای نخستین بار در پس‌زمینه آماده می‌شود…", "The restore network is getting ready in the background for the first time…"));
            if (_waitForPause) parts.Add(L.T("بازسازی پیشرفته با مکث یا فیلم بعدی فعال می‌شود", "Enhanced restoration starts at pause or the next item"));
            if (_netBlockedForFile) parts.Add(L.T("برای جلوگیری از افت فریم، بازسازی سبک فعال شد", "Using lighter restoration after frame drops"));
            if (_crop != null) parts.Add(L.T("قاب سیاه دور تصویر حذف شد", "Black borders around the picture removed"));
            if (_vhsCut > 0 && FilmRestoreCrop) parts.Add(L.T("نوار پارازیت VHS پایین تصویر بریده شد", "VHS noise bar at the bottom cropped"));
            else if (FilmRestoreCrop && _cropTimer?.IsEnabled == true) parts.Add(L.T("در حال یافتن قاب سیاه دور تصویر…", "Looking for black borders around the picture…"));
            FilmRestoreState = string.Join(L.Sep, parts);
        }
        bool same = shaders == null ? _restoreShaders == null : _restoreShaders != null && shaders.SequenceEqual(_restoreShaders);
        if (!same)
        {
            // the frames dropped while the renderer takes the new chain are the switch, not the load: counted afresh
            _budget.Settle();
            if (plan.UsesNet && shaders != null && _netKey != null && _netKey != _netConfirmedKey && _netCheckKey == null && !IsPaused)
            {
                _netCheckKey = _netKey;
                _netCheckUntil = Environment.TickCount64 + 5000;
                _netCheckDrops = 0;
            }
            _restoreShaders = shaders;
            Log.Info($"restore: chain {plan.Kind} vsr={factor} shaders={(shaders == null ? "none" : string.Join(",", shaders.Select(Path.GetFileName)))}");
            ApplyShaders();
            UpdateTechInfo();
        }
    }

    /// <summary>
    /// glsl-shaders is one list: the colour shader (it works on the colour planes, before everything
    /// else) or the live-action networks (brightness doubled, colour from it), then one of: the cartoon
    /// networks, restore's shader, or the detail shader.
    /// </summary>
    private string? _appliedDeblock;

    private void ApplyShaders()
    {
        // deblocking, denoising and tone first: on the planes as decoded, before anything enlarges them
        var files = new List<string>(CleanShaders());
        if (_cflActive) files.Add(CflShader);
        else files.AddRange(LiveUpscaleShaders()); // never with the cartoon networks or CfL (see DecideLiveUpscale)
        if (_anime4KFiles != null) files.AddRange(_anime4KFiles);
        else if (_restoreShaders != null) files.AddRange(_restoreShaders); // the network's files hook LUMA and CHROMA: they run before MAIN
        else if (_detailShader != null) files.Add(_detailShader);
        var list = string.Join(";", files); // ';' is mpv's path-list separator on Windows
        if (list == _shadersApplied) return;
        if (!Mpv.SetString("glsl-shaders", list)) return;
        _shadersApplied = list;
        if (_appliedDeblock != _deblockShader)
        {
            _appliedDeblock = _deblockShader;
            ScheduleVsr(); // refresh both the status line and companion picture filters
        }
    }


    // ------------------------------------------------------------ the black frame

    private void StartBorderDetection()
    {
        if (_cropFound != null) { SetCrop(_cropFound); return; }
        if (_cropTries > 0 && _cropTimer?.IsEnabled != true) return; // already looked: no frame
        _cropTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(4), DispatcherPriority.Background, async (_, _) => await SampleBorderAsync(), _ui);
        _cropTimer.Start();
    }

    /// <summary>
    /// One frame (a few a film, ~4 s apart while playing): rows and columns that are dark with almost
    /// nothing bright in them are frame — a watermark's thin text is allowed. Three frames that agree
    /// decide; the widest picture of them is kept, so a dark scene never cuts into the film.
    /// </summary>
    private async Task SampleBorderAsync()
    {
        if (!_restoreActive || !FilmRestoreCrop || IsChannelMode || _crop != null) { _cropTimer?.Stop(); return; }
        if (_cropBusy || !FullEffects || IsPaused || IsBuffering || IsSeeking || Position < 2) return;
        if (++_cropTries > 10) { _cropTimer?.Stop(); Log.Info("restore: no stable frame found"); ScheduleVsr(); return; }
        _cropBusy = true;
        var media = _current;
        try
        {
            // the decoded frame read in memory (as the clean pass does), thinned to ~384 pixels across: no PNG of a
            // VSR-enlarged 4K frame to encode (that took seconds and held the frame lock against every other check)
            var box = await Task.Run(() =>
            {
                byte[]? luma = null;
                int lw = 0, lh = 0;
                lock (_sampleGate)
                {
                    if (_healthClosed) return null;
                    Mpv.SetString("screenshot-sw", "yes");
                    try
                    {
                        Mpv.ReadFrame((w, h, stride, data) =>
                        {
                            (luma, lw, lh) = Thin(w, h, stride, data, 384);
                            return true;
                        });
                    }
                    finally { Mpv.SetString("screenshot-sw", "no"); }
                }
                return luma == null ? null : FindPicture(luma, lw, lh);
            });
            if (media != _current || !_restoreActive) return;
            if (box == null) return;
            _cropSamples.Add(box.Value);
            Log.Info(string.Create(CultureInfo.InvariantCulture, $"restore: frame sample {box.Value.L:0.000},{box.Value.T:0.000} - {box.Value.R:0.000},{box.Value.B:0.000}"));
            if (_cropSamples.Count < 3) return;
            _cropTimer?.Stop();
            var c = (L: _cropSamples.Min(b => b.L), T: _cropSamples.Min(b => b.T), R: _cropSamples.Max(b => b.R), B: _cropSamples.Max(b => b.B));
            bool frame = c.L > 0.015 || c.T > 0.015 || c.R < 0.985 || c.B < 0.985;
            if (frame) SetCrop(_cropFound = c);
            else Log.Info("restore: no black frame");
            ScheduleVsr();
        }
        catch (Exception ex) { Log.Info("restore: frame check: " + ex.Message); }
        finally { _cropBusy = false; }
    }

    /// <summary>bgr0 pixels to brightness, one pixel of every n×n so the result is about <paramref name="width"/> across.</summary>
    private static unsafe (byte[] Luma, int W, int H) Thin(int w, int h, int stride, IntPtr data, int width)
    {
        int n = Math.Max(1, w / width), tw = w / n, th = h / n;
        var luma = new byte[tw * th];
        byte* p0 = (byte*)data;
        for (int y = 0; y < th; y++)
        {
            byte* row = p0 + (long)(y * n) * stride;
            for (int x = 0; x < tw; x++)
            {
                byte* px = row + 4 * x * n;
                luma[y * tw + x] = (byte)((px[2] * 54 + px[1] * 183 + px[0] * 19) >> 8);
            }
        }
        return (luma, tw, th);
    }

    /// <summary>The picture's box in a frame as fractions, or null when the frame says nothing (dark, a fade).</summary>
    private static (double L, double T, double R, double B)? FindPicture(byte[] luma, int w, int h)
    {
        bool Border(int start, int count, int stride)
        {
            int sum = 0, bright = 0;
            for (int k = 0, i = start; k < count; k++, i += stride) { sum += luma[i]; if (luma[i] > 40) bright++; }
            return sum / (double)count < 25 && bright < count * 0.12;
        }
        int top = 0, bottom = h - 1, left = 0, right = w - 1;
        while (top < h / 2 && Border(top * w, w, 1)) top++;
        while (bottom > h / 2 && Border(bottom * w, w, 1)) bottom--;
        while (left < w / 2 && Border(top * w + left, bottom - top + 1, w)) left++;
        while (right > w / 2 && Border(top * w + right, bottom - top + 1, w)) right--;
        double area = (right - left + 1) * (double)(bottom - top + 1) / (w * h);
        if (area < 0.4) return null;
        long inside = 0;
        for (int y = top; y <= bottom; y++) for (int x = left; x <= right; x++) inside += luma[y * w + x];
        if (inside / ((right - left + 1) * (double)(bottom - top + 1)) < 28) return null; // a dark frame can't tell frame from film
        // one pixel in: the edge row is often a soft mix of picture and black
        return ((left + 1.0) / w, (top + 1.0) / h, right / (double)w, bottom / (double)h);
    }

    /// <summary>
    /// mpv's video-crop is in pixels of the picture the renderer gets — after the filters, so after VSR
    /// has enlarged it; it is set again whenever the VSR factor changes.
    /// </summary>
    private void SetCrop((double L, double T, double R, double B)? c)
    {
        bool changed = c != _crop;
        _crop = c;
        ApplyCrop(changed);
    }

    /// <summary>The black frame's box, with the VHS head-switching band cut off its bottom (restore with the crop switch on).</summary>
    private (double L, double T, double R, double B)? EffectiveCrop
    {
        get
        {
            double vhs = _vhsCut > 0 && _restoreActive && FilmRestoreCrop && !IsChannelMode ? _vhsCut : 0;
            if (vhs <= 0) return _crop;
            var c = _crop ?? (0, 0, 1, 1);
            return (c.L, c.T, c.R, Math.Min(c.B, 1 - vhs));
        }
    }

    private void ApplyCrop(bool changed)
    {
        var c = EffectiveCrop;
        double scale = _vsrFactor > 0 ? _vsrFactor : 1;
        double w = (Mpv.GetDouble("video-params/w") ?? 0) * scale, h = (Mpv.GetDouble("video-params/h") ?? 0) * scale;
        if (c == null || w <= 0 || h <= 0)
        {
            if (c != null) { _crop = null; c = null; }
            if (_cropApplied != "") { _cropApplied = ""; Mpv.SetString("video-crop", ""); }
            if (changed) UpdateTechInfo();
            return;
        }
        int x = (int)Math.Round(c.Value.L * w), y = (int)Math.Round(c.Value.T * h);
        int cw = (int)Math.Round((c.Value.R - c.Value.L) * w), ch = (int)Math.Round((c.Value.B - c.Value.T) * h);
        cw -= cw % 2; ch -= ch % 2;
        var crop = $"{cw}x{ch}+{x}+{y}";
        if (crop == _cropApplied) return;
        _cropApplied = crop;
        Mpv.SetString("video-crop", crop);
        Log.Info($"restore: black frame cut, video-crop={crop} of {w}x{h}");
        UpdateTechInfo();
    }

    private IEnumerable<string> RestoreTags()
    {
        if (!_restoreActive) yield break;
        string chain = _restorePlan.Kind switch
        {
            RestoreChain.Kind.Vsr => "VSR",
            RestoreChain.Kind.VsrNet => "VSR+ArtCNN",
            RestoreChain.Kind.Net => "ArtCNN",
            _ => "",
        };
        yield return (_crop != null ? "Restore+Crop" : "Restore") + (_restoreShaders != null && chain.Length > 0 ? "(" + chain + ")" : "");
    }
}
