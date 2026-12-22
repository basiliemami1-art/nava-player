using System.Globalization;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Cleaning old and poor video, decided from the video's own frames. A few frames at the start
/// (six, 1.5 s apart, read from mpv before our shaders) are measured on the CPU (see
/// <see cref="FrameAnalysis"/>):
///  - noise (grain, tape and sensor noise) → a non-local-means denoiser on the GPU, for brightness and
///    colour, as strong as the noise measured (on degraded test clips +1.8 dB at σ≈4; clean video is
///    left untouched; a temporal denoiser was tried and gained nothing on moving pictures);
///  - the compression block grid, including a grid enlarged with the video before it was compressed
///    again → a deblocking filter on that grid, brightness and colour, as strong as the blocks;
///  - combing in frames not flagged as interlaced → deinterlacing; for 29.97 fps SD it is first
///    checked whether it is 3:2 telecine (film transferred to NTSC), which is undone instead
///    (inverse telecine, back to the film's 23.976 frames);
///  - the torn bottom lines of VHS transfers (head switching) → cut with the black frame;
///  - for restored old films, black and white points, a colour cast and faded contrast and colour → measured over
///    the whole film (not scene by scene, so a dark or warm scene changes nothing) and corrected in a slow glide.
/// The viewer can also set the colour matrix (BT.601/709) and range (TV/PC) of a badly tagged file.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private string _noiseMode = SettingsService.Current.NoiseReduction;
    [ObservableProperty] private string _deblockMode = SettingsService.Current.Deblock;
    [ObservableProperty] private bool _autoInterlace = SettingsService.Current.AutoInterlace;
    [ObservableProperty] private bool _autoTone = SettingsService.Current.AutoTone;
    /// <summary>For this video only: auto | bt.601 | bt.709.</summary>
    [ObservableProperty] private string _colorMatrix = "auto";
    /// <summary>For this video only: auto | limited | full.</summary>
    [ObservableProperty] private string _colorRange = "auto";
    [ObservableProperty] private string _cleanState = "";
    [ObservableProperty] private string _sourceColorInfo = "";
    [ObservableProperty] private string _aspectHint = "";

    private const int AnalysisFrames = 6;

    private DispatcherTimer? _cleanTimer;
    [Flags]
    private enum Measurements { None = 0, Noise = 1, Blocks = 2, Fields = 4, Tape = 8 }
    private Measurements _measurements;
    private bool _cleanBusy, _analysisDone, _cleanReady;
    private CancellationTokenSource? _cadenceJob;
    private bool _localCadenceChecked, _confirmedCadence;
    private string? _previousDecoder;
    private int _cleanGeneration, _cleanTicks;
    private readonly List<double> _noiseSamples = new();
    private double[]? _gradX, _gradY;
    private (int W, int H) _gradSize;
    private double _gradScaleX = 1, _gradScaleY = 1;
    private int _gradFrames, _analysedFrames, _combChecked, _combed;
    private readonly List<double> _vhsSamples = new();

    private double _noiseSigma = -1;               // measured, 8-bit units; -1 = not yet
    private FrameAnalysis.Blocking _blocking;       // Period 0 = none found (or not yet)
    private double _vhsCut;                         // bottom fraction torn by the VHS head switch

    // The local probe leaves the playback decoder alone until a cadence is confirmed.
    private string _interlace = "";
    private long _probeSince;
    private int _probeTries;
    private bool _cleanCopyDecoding;                // our idet/IVTC needs frames in memory: VSR is off meanwhile
    private string _idetVf = "", _ivtcVf = "";

    // tone: the film's statistics added up frame after frame; the shown values glide toward the target
    private const int ToneFirstSamples = 5;        // frames (with something in them) before anything changes
    private const double ToneDeadband = 0.012;     // smaller changes of the film-wide target are not worth a glide
    private FrameAnalysis.Tone _tone = FrameAnalysis.Tone.Neutral;        // what the shader shows now
    private FrameAnalysis.Tone _toneTarget = FrameAnalysis.Tone.Neutral;  // where it is going
    private FrameAnalysis.ToneStats _tonePool = new();
    private int _toneSamples;
    private DispatcherTimer? _toneGlide;
    private string? _toneShader;
    private string _toneOptsApplied = "";
    private bool _toneKnown;

    private string? _deblockShader, _denoiseShader;
    private string _colorsVf = "";
    private double _denoiseSigmaUsed;

    // ------------------------------------------------------------ settings

    partial void OnNoiseModeChanged(string value)
    {
        if (value is not ("off" or "auto" or "light" or "medium" or "strong")) { NoiseMode = "auto"; return; }
        if (SettingsService.Current.NoiseReduction != value) { SettingsService.Current.NoiseReduction = value; SettingsService.Save(notify: false); }
        ApplyClean();
    }

    partial void OnDeblockModeChanged(string value)
    {
        if (value is not ("off" or "auto" or "strong")) { DeblockMode = "auto"; return; }
        if (SettingsService.Current.Deblock != value) { SettingsService.Current.Deblock = value; SettingsService.Save(notify: false); }
        ApplyClean();
        ScheduleVsr(); // its state line mentions block removal
    }

    partial void OnAutoInterlaceChanged(bool value)
    {
        if (SettingsService.Current.AutoInterlace != value) { SettingsService.Current.AutoInterlace = value; SettingsService.Save(notify: false); }
        if (!value) { _cadenceJob?.Cancel(); UndoInterlaceFix(); }
        else if (_interlace == "" || _interlace == "off") { _interlace = ""; RestartAnalysis(); }
        UpdateSampling();
        UpdateCleanState();
    }

    partial void OnAutoToneChanged(bool value)
    {
        if (SettingsService.Current.AutoTone != value) { SettingsService.Current.AutoTone = value; SettingsService.Save(notify: false); }
        ApplyClean();
    }

    partial void OnColorMatrixChanged(string value)
    {
        if (value is not ("auto" or "bt.601" or "bt.709")) { ColorMatrix = "auto"; return; }
        ApplyColorOverride();
    }

    partial void OnColorRangeChanged(string value)
    {
        if (value is not ("auto" or "limited" or "full")) { ColorRange = "auto"; return; }
        ApplyColorOverride();
    }

    public void SetNoiseMode(string mode)
    {
        NoiseMode = mode;
        Osd?.Invoke(Controls.Glyphs.Quality, L.T("کاهش نویز: ", "Noise reduction: ") + NoiseLabel(mode));
    }

    public void SetDeblockMode(string mode)
    {
        DeblockMode = mode;
        Osd?.Invoke(Controls.Glyphs.Quality, L.T("رفع آثار بلوکی: ", "Deblocking: ") + mode switch { "off" => L.T("خاموش", "Off"), "strong" => L.T("قوی", "Strong"), _ => L.T("خودکار", "Auto") });
    }

    public void SetColorMatrix(string m) => ColorMatrix = m;
    public void SetColorRange(string r) => ColorRange = r;

    private static string NoiseLabel(string mode) => mode switch
    {
        "off" => L.T("خاموش", "Off"), "light" => L.T("ملایم", "Light"), "medium" => L.T("متوسط", "Medium"), "strong" => L.T("قوی", "Strong"), _ => L.T("خودکار", "Auto"),
    };

    // ------------------------------------------------------------ file life

    /// <summary>mpv is about to open another file: our software filters must not meet its first frames.</summary>
    private void ClearCleanFilters()
    {
        _temporalRejected = false;
        if (!_temporalActive && _idetVf.Length == 0 && _ivtcVf.Length == 0 && _colorsVf.Length == 0) return;
        _temporalActive = false;
        _idetVf = _ivtcVf = _colorsVf = "";
        ApplyVideoFilters();
    }

    /// <summary>A new file starts: nothing is known about its frames.</summary>
    private void ResetClean()
    {
        _cadenceJob?.Cancel();
        _cleanReady = false;
        _localCadenceChecked = false;
        _confirmedCadence = false;
        _previousDecoder = null;
        _measurements = Measurements.None;
        _cleanGeneration++;
        _cleanTimer?.Stop();
        _cleanTicks = 0;
        _analysisDone = false;
        _noiseSamples.Clear();
        _vhsSamples.Clear();
        _gradX = _gradY = null;
        _gradSize = default;
        _gradFrames = _analysedFrames = _combChecked = _combed = 0;
        _noiseSigma = -1;
        _blocking = default;
        _vhsCut = 0;
        _interlace = "";
        _probeTries = 0;
        _cleanCopyDecoding = false;
        _tone = _toneTarget = FrameAnalysis.Tone.Neutral;
        _toneKnown = false;
        _tonePool = new FrameAnalysis.ToneStats();
        _toneSamples = 0;
        _toneGlide?.Stop();
        _toneOptsApplied = "";
        ClearCleanFilters();
        ColorMatrix = "auto"; // per video (the filter is already cleared)
        ColorRange = "auto";
        SourceColorInfo = AspectHint = "";
        CleanState = "";
    }

    /// <summary>The file is loaded: look at its frames once it plays.</summary>
    private void StartClean()
    {
        _cleanReady = true;
        UpdateSourceColorInfo();
        ApplyClean();
    }

    private bool CleanEligible()
    {
        if (!HasMedia || IsAudioOnly || IsChannelMode) return false;
        if (_sourceGamma is "pq" or "hlg") return false;
        double h = Mpv.GetDouble("video-params/h") ?? 0;
        return h is > 0 and <= 1088;
    }

    private void StartCleanTimer()
    {
        if (!HasMedia || IsAudioOnly) return;
        _cleanTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1.5), DispatcherPriority.Background, async (_, _) => await CleanTickAsync(), _ui);
        if (!_cleanTimer.IsEnabled) _cleanTimer.Start();
    }

    private Measurements PendingMeasurements => _analysisDone ? Measurements.None :
        _interlace == "" ? _measurements : _measurements & ~Measurements.Fields;

    private void UpdateSampling()
    {
        Measurements next = Measurements.None;
        if (_cleanReady && !_healthClosed && !_trueHdrActive && CleanEligible())
        {
            if (NoiseMode != "off") next |= Measurements.Noise;
            if (DeblockMode != "off") next |= Measurements.Blocks;
            if (AutoInterlace) next |= Measurements.Fields;
            if (_restoreActive && FilmRestoreCrop && Mpv.GetDouble("video-params/h") <= 576) next |= Measurements.Tape;
        }
        if (next != _measurements)
        {
            bool newWork = (next & ~_measurements) != 0;
            _measurements = next;
            _cleanGeneration++; // discard a read requested with the previous settings
            if (newWork) RestartAnalysis();
        }
        if (_cleanReady && !_healthClosed && HasMedia && !IsAudioOnly &&
            (PendingMeasurements != Measurements.None || ToneWanted || _interlace is "probe-copy" or "probe"))
            StartCleanTimer();
        else _cleanTimer?.Stop();
    }

    private void RestartAnalysis()
    {
        _analysisDone = false;
        _noiseSamples.Clear();
        _vhsSamples.Clear();
        _gradX = _gradY = null;
        _gradFrames = _analysedFrames = _combChecked = _combed = 0;
    }

    // one texture read a pixel: it stays while the render budget is lightened, so the look never jumps when effects come and go
    private bool ToneWanted => AutoTone && _restoreActive && _sourceGamma is not ("pq" or "hlg") && !CartoonActive && !_trueHdrActive;

    // ------------------------------------------------------------ sampling

    private async Task CleanTickAsync()
    {
        if (!HasMedia || IsAudioOnly) { _cleanTimer?.Stop(); return; }
        if (_healthClosed || IsAtEnd) { _cleanTimer?.Stop(); return; }
        // A refused decoder switch may itself stop playback from advancing.
        if (_interlace == "probe-copy") CheckTelecineProbe();
        if (_cleanBusy || IsPaused || IsBuffering || IsSeeking || IsResolving || Position < 2) return;
        _cleanTicks++;
        if (_interlace == "probe") CheckTelecineProbe();
        var work = PendingMeasurements;
        if (Lightened(RenderBudget.Shed.Minimal)) work = Measurements.None;
        if ((work & Measurements.Fields) != 0)
        {
            if (!_localCadenceChecked && _interlace == "" && IsNtscCandidate() && Current is { Kind: MediaKind.File } file)
                _ = ProbeLocalCadenceAsync(file);
            if (_interlace != "" || Mpv.GetFlag("deinterlace-active") == true)
                work &= ~Measurements.Fields;
        }
        bool analyse = work != Measurements.None;
        // every tick (1.5 s) until the film's tone is known, then a frame every 6 s keeps adding to it
        bool tone = ToneWanted && (!_toneKnown || _cleanTicks % 4 == 0);
        if (!analyse && !tone)
        {
            if (!ToneWanted && _interlace is not ("probe-copy" or "probe")) _cleanTimer?.Stop();
            return;
        }
        if (analyse && _cropApplied.Length > 0 && _cropApplied != "x") // the cut picture's pixels no longer line up with the source grid
        {
            if (_analysedFrames >= 3) FinishAnalysis(); else _analysisDone = true;
            if (!tone) return;
            analyse = false;
        }
        double srcW = Mpv.GetDouble("video-params/w") ?? 0, srcH = Mpv.GetDouble("video-params/h") ?? 0;
        if (srcW <= 0 || srcH <= 0) return;
        bool checkComb = analyse && (work & Measurements.Fields) != 0;
        int generation = _cleanGeneration;
        _cleanBusy = true;
        try
        {
            var result = await Task.Run(() =>
            {
                FrameAnalysis.Frame? frame = null;
                lock (_sampleGate)
                {
                    if (_healthClosed) return null;
                    // the frame as decoded (and filtered), before our shaders; user screenshots keep them (see below)
                    Mpv.SetString("screenshot-sw", "yes");
                    try
                    {
                        Mpv.ReadFrame((w, h, stride, data) =>
                        {
                            frame = FrameAnalysis.FromBgr0(w, h, stride, data, w / srcW, h / srcH, tone);
                            return true;
                        });
                    }
                    finally { Mpv.SetString("screenshot-sw", "no"); }
                }
                if (frame == null) return null;
                if (analyse && frame.Height > srcH * 1.2)
                {
                    // enlarged by VSR: measured back on the source's lines (what is left after VSR is what our shaders face)
                    int w = (int)Math.Round(frame.Width * srcH / frame.Height);
                    frame = FrameAnalysis.Shrink(frame, w, (int)srcH, w / srcW, 1);
                }
                var r = new Sample { Frame = frame };
                if (analyse)
                {
                    r.Comb = checkComb ? FrameAnalysis.Comb(frame) : null;
                    if ((work & Measurements.Noise) != 0) r.Noise = FrameAnalysis.Noise(frame);
                    if ((work & Measurements.Blocks) != 0) (r.Gx, r.Gy) = FrameAnalysis.Gradients(frame);
                    if ((work & Measurements.Tape) != 0) r.HeadSwitch = FrameAnalysis.HeadSwitchRows(frame) / (double)frame.Height;
                }
                return r;
            });
            if (result == null || generation != _cleanGeneration || !HasMedia) return;
            if (analyse) AddAnalysisSample(result);
            if (tone && result.Frame.Tone != null) UpdateTone(result.Frame.Tone);
        }
        catch (Exception ex) { Log.Info("clean: frame check: " + ex.Message); }
        finally { _cleanBusy = false; }
    }

    private sealed class Sample
    {
        public required FrameAnalysis.Frame Frame;
        public (double C1, double C2)? Comb;
        public double? Noise;
        public double[]? Gx, Gy;
        public double HeadSwitch;
    }

    private void AddAnalysisSample(Sample s)
    {
        var f = s.Frame;
        _analysedFrames++;
        bool combed = false;
        if (s.Comb is { } c)
        {
            _combChecked++;
            combed = FrameAnalysis.IsCombed(c);
            if (combed) _combed++;
        }
        if (!combed && s.Noise is double noise) _noiseSamples.Add(noise); // combing reads as noise
        if (s.Gx != null && ((f.Width, f.Height) != _gradSize || _gradX == null))
        {
            // a new size (VSR switched on or off): the grid is counted again
            _gradX = s.Gx; _gradY = s.Gy; _gradSize = (f.Width, f.Height); _gradFrames = 1;
            _gradScaleX = f.ScaleX; _gradScaleY = f.ScaleY;
        }
        else if (s.Gx != null && _gradX != null)
        {
            for (int i = 0; i < _gradX.Length; i++) _gradX[i] += s.Gx![i];
            for (int i = 0; i < _gradY!.Length; i++) _gradY[i] += s.Gy![i];
            _gradFrames++;
        }
        if ((_measurements & Measurements.Tape) != 0) _vhsSamples.Add(s.HeadSwitch);
        Log.Info(string.Create(CultureInfo.InvariantCulture,
            $"clean: frame {_analysedFrames} {f.Width}x{f.Height} noise={s.Noise:0.00} comb={(s.Comb is { } cc ? $"{cc.C1:0.000}/{cc.C2:0.000}" : "-")} vhs={s.HeadSwitch:0.000}"));
        if (_combChecked > 0 && _interlace == "") DecideInterlace(final: false);
        if (_analysedFrames >= AnalysisFrames && ((_measurements & Measurements.Noise) == 0 || _noiseSamples.Count >= 3 || _analysedFrames >= AnalysisFrames * 2)) FinishAnalysis();
    }

    private void FinishAnalysis()
    {
        _analysisDone = true;
        if (_noiseSamples.Count > 0)
        {
            var n = _noiseSamples.OrderBy(v => v).ToList();
            _noiseSigma = n[n.Count / 2];
        }
        if (_gradX != null && _gradFrames >= 2)
            _blocking = FrameAnalysis.DetectBlocking(_gradX, _gradY!, _gradScaleX, _gradScaleY, allowRescaled: _gradScaleY < 1.5);
        int torn = _vhsSamples.Count(v => v > 0);
        if (torn >= Math.Max(3, _vhsSamples.Count * 2 / 3))
            _vhsCut = Math.Min(0.05, _vhsSamples.Where(v => v > 0).OrderBy(v => v).ElementAt(torn / 2) + 1.0 / Math.Max(1, Mpv.GetDouble("video-params/h") ?? 1));
        if (_interlace == "") DecideInterlace(final: true);
        Log.Info(string.Create(CultureInfo.InvariantCulture,
            $"clean: noise σ={_noiseSigma:0.00} blocks={_blocking.Score:0.000}/{_blocking.Average:0.000} grid={_blocking.Period:0.##} strength={_blocking.Strength:0.00} vhs={_vhsCut:0.000} ({torn}/{_vhsSamples.Count}) combed={_combed}/{_combChecked} interlace={_interlace}"));
        _gradX = _gradY = null;
        if (_vhsCut > 0) ApplyCrop(true);
        ApplyClean();
        ScheduleVsr(); // the cut changes the size VSR fills the screen from
    }

    // ------------------------------------------------------------ interlacing and telecine

    private bool IsNtscCandidate() =>
        Math.Abs((Mpv.GetDouble("container-fps") ?? 0) - 30000d / 1001) < 0.012 &&
        Mpv.GetDouble("video-params/h") is > 0 and <= 576;

    private async Task ProbeLocalCadenceAsync(PlaylistItem file)
    {
        _localCadenceChecked = true;
        _interlace = "local-probe";
        using var job = new CancellationTokenSource();
        _cadenceJob = job;
        var position = Position;
        var track = Mpv.GetString("vid");
        string result = "unknown";
        try
        {
            result = await Task.Run(() =>
            {
                using var probe = new Dubbing.MpvJob();
                return probe.ProbeCadence(file.Source, position, track, job.Token);
            });
        }
        catch (Exception ex) { Log.Info("clean: cadence probe: " + ex.Message); }
        finally { if (ReferenceEquals(_cadenceJob, job)) _cadenceJob = null; }
        if (job.IsCancellationRequested || _healthClosed || Current != file || !HasMedia || !AutoInterlace) return;
        Log.Info($"clean: consecutive field scan: {result}");
        _interlace = result;
        if (result == "telecine")
        {
            _confirmedCadence = true;
            StartTelecineProbe();
        }
        else if (result is "interlaced" or "unknown")
        {
            // Fine progressive detail can look interlaced to idet. Confirm actual combing
            // on the displayed video before forcing the deinterlacer.
            _interlace = "";
            RestartAnalysis();
        }
        UpdateSampling();
        UpdateCleanState();
        UpdateTechInfo();
    }

    private void DecideInterlace(bool final)
    {
        if (!AutoInterlace) return;
        if (!_localCadenceChecked && IsNtscCandidate() && (_combed >= 1 || final && _combed > 0)) { StartTelecineProbe(); return; }
        if (_combed >= 3)
        {
            _interlace = "interlaced";
            Mpv.SetString("file-local-options/deinterlace", "yes");
            Log.Info($"clean: combing in {_combed}/{_combChecked} frames without an interlace flag: deinterlacing");
            RestartNoiseAfterDeinterlace();
        }
        else if (final) _interlace = _combChecked > 0 ? "progressive" : "";
        UpdateCleanState();
    }

    /// <summary>The frames measured so far were combed; the noise is measured again on whole frames.</summary>
    private void RestartNoiseAfterDeinterlace()
    {
        _noiseSamples.Clear();
        if (_analysisDone) RestartAnalysis();
    }

    private static bool ZeroCopy(string hwdec) => hwdec.Length > 0 && hwdec != "no" && !hwdec.EndsWith("-copy", StringComparison.Ordinal);

    /// <summary>
    /// ffmpeg's idet tells 3:2 telecine (fields repeated in a pattern) from true interlacing. It needs
    /// the frames in memory: with zero-copy GPU decoding, decoding switches to the copying mode for
    /// this file (mpv returns to the viewer's choice with the next one).
    /// </summary>
    private void StartTelecineProbe()
    {
        _interlace = "probe-copy";
        _probeTries = 0;
        _probeSince = Environment.TickCount64;
        if (ZeroCopy(HwdecCurrent))
        {
            _previousDecoder = Mpv.GetString("hwdec") ?? SettingsService.Current.HwDec;
            _cleanCopyDecoding = true;
            ApplyVsr(); // VSR (a GPU-frame filter) out of the chain first
            if (!Mpv.SetString("file-local-options/hwdec", HwdecCurrent.StartsWith("d3d11", StringComparison.Ordinal) ? "d3d11va-copy" : "auto-copy"))
            {
                AbortCadenceProbe();
                return;
            }
        }
        Log.Info(_confirmedCadence ? "clean: preparing confirmed inverse telecine" : "clean: checking consecutive NTSC fields");
        UpdateCleanState();
        StartCleanTimer();
    }

    private void CheckTelecineProbe()
    {
        if (_interlace == "probe-copy")
        {
            if (ZeroCopy(Mpv.GetString("hwdec-current") ?? HwdecCurrent))
            {
                if (Environment.TickCount64 - _probeSince >= 4500) AbortCadenceProbe();
                return;
            }
            if (_confirmedCadence)
            {
                ApplyInverseTelecine();
                UpdateCleanState();
                UpdateTechInfo();
                return;
            }
            _idetVf = "@idet:lavfi=[idet]";
            if (!ApplyVideoFilters()) { AbortCadenceProbe(); return; }
            _interlace = "probe";
            _probeSince = Environment.TickCount64;
            return;
        }
        if (Environment.TickCount64 - _probeSince < 5000) return;
        double Get(string key) => double.TryParse(Mpv.GetString("vf-metadata/idet/lavfi.idet." + key), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        double tff = Get("multiple.tff"), bff = Get("multiple.bff"), prog = Get("multiple.progressive");
        double neither = Get("repeated.neither"), top = Get("repeated.top"), bottom = Get("repeated.bottom");
        double total = tff + bff + prog, rep = neither + top + bottom;
        if (total < 30 && ++_probeTries < 3) { _probeSince = Environment.TickCount64; return; }
        _idetVf = "";
        double repeated = rep > 0 ? (top + bottom) / rep : 0;
        Log.Info(string.Create(CultureInfo.InvariantCulture, $"clean: idet tff={tff} bff={bff} progressive={prog} repeated top={top} bottom={bottom} of {rep}"));
        if (total >= 30 && repeated is >= 0.2 and <= 0.6 && Math.Min(top, bottom) >= rep * 0.07 && tff + bff > prog)
        {
            ApplyInverseTelecine();
        }
        else
        {
            bool interlaced = total >= 30 && _combed >= 3 && repeated < 0.1 && tff + bff > 2 * prog;
            EndCopyDecoding();
            _interlace = interlaced ? "interlaced" : total < 30 ? "unknown" : "progressive";
            if (interlaced)
            {
                Mpv.SetString("file-local-options/deinterlace", "yes");
                RestartNoiseAfterDeinterlace();
            }
            else ApplyVideoFilters();
            Log.Info(interlaced ? "clean: true interlacing: deinterlacing" : "clean: not telecine nor interlaced");
        }
        UpdateCleanState();
        UpdateTechInfo();
    }

    private void ApplyInverseTelecine()
    {
        _ivtcVf = "@ivtc:lavfi=[fieldmatch,bwdif=mode=send_frame:deint=interlaced,decimate]";
        if (!ApplyVideoFilters()) { AbortCadenceProbe(); return; }
        _interlace = "telecine";
        Log.Info("clean: 3:2 telecine: inverse telecine to 23.976 fps");
    }

    private void AbortCadenceProbe()
    {
        _interlace = "unknown";
        _confirmedCadence = false;
        _ivtcVf = "";
        EndCopyDecoding();
        UpdateCleanState();
        UpdateTechInfo();
        Log.Info("clean: field correction unavailable; restored playback settings");
    }

    private void EndCopyDecoding()
    {
        _idetVf = "";
        ApplyVideoFilters(); // the software filter out before the decoder hands GPU frames again
        if (_cleanCopyDecoding)
        {
            _cleanCopyDecoding = false;
            if (!Mpv.SetString("file-local-options/hwdec", _previousDecoder ?? SettingsService.Current.HwDec))
                Log.Warn("clean: decoder refused the previous hardware-decoding setting");
            _previousDecoder = null;
            ScheduleVsr();
        }
    }

    private void UndoInterlaceFix()
    {
        if (_interlace == "interlaced") Mpv.SetString("file-local-options/deinterlace", Deinterlace ? "yes" : "auto");
        _ivtcVf = "";
        EndCopyDecoding();
        _localCadenceChecked = _confirmedCadence = false;
        _interlace = "off";
        UpdateTechInfo();
    }

    /// <summary>Copy decoding of ours (telecine check, inverse telecine): VSR can't run on it.</summary>
    private bool CleanBlocksVsr => _cleanCopyDecoding;

    /// <summary>The software part of the filter chain (colour override first, then our field filters).</summary>
    private IEnumerable<string> CleanFilters()
    {
        if (_colorsVf.Length > 0) yield return _colorsVf;
        if (_ivtcVf.Length > 0) yield return _ivtcVf;
        else if (_idetVf.Length > 0) yield return _idetVf;
        else if (_temporalActive)
            yield return "@nava_temporal:lavfi=[atadenoise=s=5:0a=0.012:0b=0.025:1a=0.015:1b=0.03:2a=0.015:2b=0.03]";
    }

    // ------------------------------------------------------------ colour matrix and range

    private void ApplyColorOverride()
    {
        var parts = new List<string>();
        if (ColorMatrix != "auto") parts.Add("colormatrix=" + ColorMatrix);
        if (ColorRange != "auto") parts.Add("colorlevels=" + ColorRange);
        var vf = parts.Count > 0 ? "@colors:format=" + string.Join(":", parts) : "";
        if (vf == _colorsVf) return;
        _colorsVf = vf;
        if (HasMedia) ApplyVideoFilters();
        Log.Info("clean: colour override " + (vf.Length > 0 ? vf : "off"));
        UpdateSourceColorInfo();
    }

    /// <summary>What the file says (or mpv guesses) about its colours, and a hint about its pixel shape.</summary>
    private void UpdateSourceColorInfo()
    {
        if (!HasMedia || IsAudioOnly) { SourceColorInfo = AspectHint = ""; return; }
        var m = Mpv.GetString("video-params/colormatrix") ?? "";
        var l = Mpv.GetString("video-params/colorlevels") ?? "";
        string M(string v) => v switch { "bt.601" => "BT.601", "bt.709" => "BT.709", "bt.2020-ncl" => "BT.2020", "" => L.T("؟", "?"), _ => v };
        string Rng(string v) => v switch { "limited" => L.T("محدود (TV)", "Limited (TV)"), "full" => L.T("کامل (PC)", "Full (PC)"), "" => L.T("؟", "?"), _ => v };
        SourceColorInfo = m.Length == 0 && l.Length == 0 ? "" : L.T($"این فایل: ماتریس رنگ {M(m)}، محدودهٔ {Rng(l)}. اگر رنگ پوست مایل به زرد/سبز یا سیاهی‌ها خاکستری است، حالت دیگر را امتحان کنید.", $"This file: color matrix {M(m)} · range {Rng(l)}. If skin looks yellow/green or blacks look grey, try the other setting.");
        double w = Mpv.GetDouble("video-params/w") ?? 0, h = Mpv.GetDouble("video-params/h") ?? 0;
        double dw = Mpv.GetDouble("video-params/dw") ?? 0, dh = Mpv.GetDouble("video-params/dh") ?? 0;
        bool sd = w is 720 or 704 or 352 or 480 && h is 576 or 480 or 288 or 240;
        bool square = dw > 0 && dh > 0 && Math.Abs(dw / dh - w / h) < 0.01;
        AspectHint = sd && square && Aspect == "auto"
            ? L.T("این ویدیوی تلویزیونی بدون نسبت تصویر ذخیره شده و ممکن است کمی کشیده یا فشرده دیده شود. اگر چهره‌ها باریک یا پهن به نظر می‌رسند، ۴:۳ یا ۱۶:۹ را انتخاب کنید.", "This TV video was saved without an aspect ratio and may look slightly stretched or squeezed. If faces look narrow or wide, choose 4:3 or 16:9.")
            : "";
    }

    // ------------------------------------------------------------ the shaders

    /// <summary>Deblocking, denoising and tone, decided from what was measured; runs with every picture decision.</summary>
    private void ApplyClean()
    {
        bool playing = HasMedia && !IsAudioOnly;
        bool hdr = _sourceGamma is "pq" or "hlg" || _trueHdrActive;
        bool lightened = Lightened(RenderBudget.Shed.Minimal);
        double vsr = _vsrFactor > 0 ? _vsrFactor : 1;

        // --- deblocking: the grid found; before the frames are measured, a starved stream gets a gentle pass
        string? deblock = null;
        if (playing && !hdr && !lightened && !Lightened(RenderBudget.Shed.DeblockOff) && DeblockMode != "off" && (CleanEligible() || (IsChannelMode && VideoHeight is > 0 and <= 1088 && !CartoonActive && !VsrActive)))
        {
            double period = 0, strength = 0;
            if (_blocking.Found) { period = _blocking.Period; strength = _blocking.Strength; }
            else if ((!_analysisDone && _compressedAtOpen) || (IsChannelMode && (_autoDeband || VideoHeight <= 480))) { period = 8; strength = 0.3; }
            if (DeblockMode == "strong") { if (period == 0) period = 8; strength = Math.Max(strength, 0.7); }
            if (ProfileProtectsDetail && DeblockMode == "auto") strength = Math.Min(strength, 0.2);
            if (period > 0) deblock = WriteDeblockShader(period * vsr, Math.Round(strength * 20) / 20, period / 8 * vsr);
        }

        // --- denoising: as strong as the noise measured
        string? denoise = null;
        double sigmaUsed = 0;
        // a restored film without VSR is denoised at its own small size: cheap, so it stays while the budget is lightened;
        // restore chain 1 (VSR) has its denoise as part of the chain; the network chains denoise by themselves
        bool restoreVsr = _restoreActive && _restorePlan.Kind == RestoreChain.Kind.Vsr && _vsrFactor > 0;
        // (the start-of-file lightening leaves those restore chains their denoise; a step the frames asked for does not)
        bool restoreKeeps = (_restoreActive && _vsrFactor <= 0) || restoreVsr;
        bool denoiseAffordable = restoreKeeps ? !_budget.Has(RenderBudget.Shed.DenoiseOff, exact: true) || !Adaptive
                                              : !Lightened(RenderBudget.Shed.DenoiseOff);
        bool denoiseLight = restoreKeeps ? Adaptive && _budget.Has(RenderBudget.Shed.DenoiseLight, exact: true)
                                         : Lightened(RenderBudget.Shed.DenoiseLight);
        if (playing && !_temporalActive && !hdr && !lightened && denoiseAffordable && !RestoreUsesNet && NoiseMode != "off" && CleanEligible())
        {
            double s = _noiseSigma;
            sigmaUsed = NoiseMode switch
            {
                "auto" => s >= 1.3 ? Math.Min(s, 8) : 0,
                "light" => Math.Clamp(s < 0 ? 1.5 : s, 1.5, 3) * 0.8,
                "medium" => Math.Clamp(s < 0 ? 2.5 : s, 2.5, 6),
                "strong" => Math.Clamp(s < 0 ? 4 : 1.3 * s, 4, 10),
                _ => 0,
            };
            if (NoiseMode == "auto" && ProfileProtectsDetail) sigmaUsed *= 0.55;
            // after VSR: at least the strength the chain was tuned with, following the noise measured above it
            if (restoreVsr) sigmaUsed = RestoreChain.VsrDenoiseSigma(sigmaUsed, NoiseMode == "auto");
            sigmaUsed = Math.Round(sigmaUsed * 4) / 4;
            if (sigmaUsed > 0) denoise = WriteDenoiseShader(sigmaUsed, Math.Max(1, Math.Round(vsr)), denoiseLight);
        }
        _denoiseSigmaUsed = denoise != null ? sigmaUsed : 0;

        // --- tone (restored old films)
        string? tone = null;
        if (playing && ToneWanted && _toneKnown && (_toneShader != null || !IsNeutral(_toneTarget))) tone = WriteToneShader();
        if (tone == null) _toneOptsApplied = "";

        bool changed = deblock != _deblockShader || denoise != _denoiseShader || tone != _toneShader;
        _deblockShader = deblock;
        _denoiseShader = denoise;
        _toneShader = tone;
        if (tone != null) PushToneOptions();
        if (changed || _appliedDeblock != deblock)
        {
            ApplyShaders();
            UpdateTechInfo();
            Log.Info($"clean: deblock={(deblock != null ? Path.GetFileName(deblock) : "off")} denoise={(denoise != null ? Path.GetFileName(denoise) : "off")} tone={(tone != null ? "on" : "off")}");
        }
        UpdateSampling();
        UpdateCleanState();
    }

    /// <summary>Our shaders that go first in the list, on the planes as decoded.</summary>
    private IEnumerable<string> CleanShaders()
    {
        if (_deblockShader != null) yield return _deblockShader;
        if (_denoiseShader != null) yield return _denoiseShader;
        if (_toneShader != null) yield return _toneShader;
    }

    private static string? WriteShader(string name, string text)
    {
        var file = Path.Combine(AppPaths.Ensure(Path.Combine(AppPaths.CacheDir, "shaders")), name);
        try
        {
            if (!File.Exists(file) || File.ReadAllText(file) != text) File.WriteAllText(file, text);
            return file;
        }
        catch (Exception ex)
        {
            Log.Warn($"clean: cannot write {name}: " + ex.Message);
            return File.Exists(file) ? file : null;
        }
    }

    /// <summary>
    /// <paramref name="period"/>: the block size in the hooked plane's pixels (8 × rescale × VSR);
    /// <paramref name="enlarge"/>: how many hooked pixels a coded pixel spans (more taps filtered).
    /// </summary>
    private static string? WriteDeblockShader(double period, double strength, double enlarge)
    {
        var inv = CultureInfo.InvariantCulture;
        int taps = enlarge < 1.5 ? 2 : Math.Min(6, 2 * (int)Math.Round(enlarge));
        var sb = new System.Text.StringBuilder();
        foreach (var (plane, cs) in new[] { ("LUMA", 1.0), ("CHROMA", 0.75) })
        {
            double a = (0.06 + 0.19 * strength) * cs, b = (0.02 + 0.06 * strength) * cs;
            foreach (var (axis, dir) in new[] { ("x", "vec2(1.0, 0.0)"), ("y", "vec2(0.0, 1.0)") })
                sb.Append(DeblockPass.Replace("%PLANE%", plane).Replace("%AXIS%", axis).Replace("%DIR%", dir)
                    .Replace("%P%", period.ToString("0.0000", inv)).Replace("%N%", taps.ToString(inv))
                    .Replace("%A%", a.ToString("0.0000", inv)).Replace("%B%", b.ToString("0.0000", inv))).Append('\n');
        }
        return WriteShader(string.Create(inv, $"nava-deblock-{period:0.###}-{strength:0.00}-{taps}.glsl"), sb.ToString());
    }

    internal static string DenoiseSource(double sigma, double step, bool light)
    {
        var inv = CultureInfo.InvariantCulture;
        double hl = 1.25 * sigma / 255, hc = 1.15 * sigma / 255;
        string r = light ? "1" : "2";
        return DenoisePass.Replace("%PLANE%", "LUMA").Replace("%H%", hl.ToString("0.00000", inv)).Replace("%S%", step.ToString("0.0", inv)).Replace("%R%", r).Replace("%DY%", "d2.x")
               + "\n" +
               DenoisePass.Replace("%PLANE%", "CHROMA").Replace("%H%", hc.ToString("0.00000", inv)).Replace("%S%", step.ToString("0.0", inv)).Replace("%R%", r).Replace("%DY%", "d2.y");
    }

    private static string? WriteDenoiseShader(double sigma, double step, bool light = false) =>
        WriteShader(string.Create(CultureInfo.InvariantCulture, $"nava-denoise-{sigma:0.00}-{step:0}{(light ? "-r1" : "")}.glsl"), DenoiseSource(sigma, step, light));

    private static string? WriteToneShader() => WriteShader("nava-tone.glsl", ToneSource);

    // ------------------------------------------------------------ tone

    private static bool IsNeutral(FrameAnalysis.Tone t) =>
        t.Low < 0.004 && t.High > 0.996 && Math.Abs(t.R - 1) < 0.01 && Math.Abs(t.G - 1) < 0.01 && Math.Abs(t.B - 1) < 0.01
        && t.Curve < 0.01 && t.Vibrance < 0.01;

    /// <summary>
    /// One more frame of the film: added to everything seen so far, so the target follows the film, not the
    /// scene. Frames too dark to say anything (fades, night) are left out. Nothing changes until a few frames
    /// agree; then the picture glides there over a few seconds, and later only a real change moves it.
    /// </summary>
    private void UpdateTone(FrameAnalysis.ToneStats stats)
    {
        if (stats.Count < 2000 || stats.Mean < 28) return;
        _tonePool.Add(stats);
        if (++_toneSamples < ToneFirstSamples) return;
        var target = FrameAnalysis.TargetTone(_tonePool);
        bool first = !_toneKnown;
        _toneKnown = true;
        if (!first && target.Distance(_toneTarget) < ToneDeadband) return;
        _toneTarget = target;
        if (first) Log.Info(string.Create(CultureInfo.InvariantCulture,
            $"tone: film-wide target lo={target.Low:0.000} hi={target.High:0.000} wb={target.R:0.000},{target.G:0.000},{target.B:0.000} curve={target.Curve:0.000} vib={target.Vibrance:0.000} from {_toneSamples} frames"));
        if (_toneShader == null) ApplyClean(); // the shader starts from neutral (what is on screen) and glides from there
        StartToneGlide();
    }

    private void StartToneGlide()
    {
        if (_toneShader == null || _tone == _toneTarget) return;
        _toneGlide ??= new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => ToneGlideStep(), _ui);
        if (!_toneGlide.IsEnabled) _toneGlide.Start();
    }

    /// <summary>A tenth of a second of the glide: 6 % of the remaining way (about five seconds in all), too small a step to see.</summary>
    private void ToneGlideStep()
    {
        if (_toneShader == null) { _toneGlide?.Stop(); return; }
        _tone = _tone.StepToward(_toneTarget, 0.06, 0.0008);
        PushToneOptions();
        if (_tone == _toneTarget) _toneGlide?.Stop();
    }

    private void PushToneOptions()
    {
        var t = _tone;
        string Q(double v) => (Math.Round(v * 1000) / 1000).ToString("0.000", CultureInfo.InvariantCulture); // steps of 0.001
        var opts = $"nava_lo={Q(t.Low)},nava_hi={Q(t.High)},nava_wr={Q(t.R)},nava_wg={Q(t.G)},nava_wb={Q(t.B)},nava_curve={Q(t.Curve)},nava_vib={Q(t.Vibrance)}";
        if (opts == _toneOptsApplied) return;
        _toneOptsApplied = opts;
        Mpv.SetString("glsl-shader-opts", opts);
    }

    // ------------------------------------------------------------ state

    private void UpdateCleanState()
    {
        var parts = new List<string>();
        bool playing = HasMedia && !IsAudioOnly;
        if (playing && PendingMeasurements != Measurements.None)
            parts.Add(L.T("در حال بررسی تصویر…", "Analyzing the picture…"));
        if (playing && NoiseMode != "off" && _analysisDone && _noiseSigma >= 0)
        {
            var noise = L.T("نویز ", "Noise ") + (_noiseSigma < 1.3 ? L.T("ناچیز", "negligible") : _noiseSigma < 3 ? L.T("کم", "low") : _noiseSigma < 6 ? L.T("متوسط", "medium") : L.T("زیاد", "high"));
            if (_denoiseShader != null) noise += L.T("، کاهش نویز ", " · noise reduction ") + (NoiseMode == "auto" ? L.T("خودکار", "auto") : NoiseLabel(NoiseMode)) + L.T(" فعال", " active");
            parts.Add(noise);
        }
        else if (playing && _denoiseShader != null) parts.Add(L.T("کاهش نویز ", "Noise reduction ") + NoiseLabel(NoiseMode) + L.T(" فعال", " active"));
        if (playing && _appliedDeblock != null)
            parts.Add(_blocking.Found
                ? L.T("آثار بلوکی فشرده‌سازی", "Compression blocking") + (Math.Abs(_blocking.Period - 8) > 0.01 ? L.T($" (ویدیوی بزرگ‌شده، بلوک {Fa.Num(_blocking.Period, "0.#")} پیکسلی)", $" (upscaled video, {Fa.Num(_blocking.Period, "0.#")}-pixel blocks)") : "") + L.T(" صاف می‌شود", " is smoothed")
                : L.T("صاف کردن ملایم لبهٔ بلوک‌ها", "Gentle smoothing of block edges"));
        else if (playing && _analysisDone && !_blocking.Found && DeblockMode == "auto" && CleanEligible()) parts.Add(L.T("بدون آثار بلوکی", "No compression blocking"));
        switch (_interlace)
        {
            case "interlaced": parts.Add(L.T("درهم‌آمیختگیِ بی‌علامت پیدا و صاف شد", "Unflagged interlacing detected and smoothed")); break;
            case "local-probe" or "probe-copy" or "probe": parts.Add(L.T("بررسی تله‌سینه (فیلم سینمایی تبدیل‌شده به ۳۰ فریم)…", "Checking for telecine (film converted to 30 frames)…")); break;
            case "telecine": parts.Add(L.T("تله‌سینهٔ ۳:۲ برگردانده شد: ۲۳٫۹۷۶ فریم اصلی فیلم، بدون لرزش و شانه‌ای شدن", "3:2 telecine reversed: the film's original 23.976 frames, without judder or combing")); break;
        }
        if (playing && _vhsCut > 0) parts.Add(_restoreActive && FilmRestoreCrop ? L.T("نوار پارازیت پایین تصویر VHS حذف شد", "VHS noise bar at the bottom removed") : L.T("نوار پارازیت VHS پایین تصویر هست (با «حذف قاب سیاه» بریده می‌شود)", "There's a VHS noise bar at the bottom (cropped with “Remove black borders”)"));
        if (playing && _toneShader != null)
            parts.Add(_toneTarget.Curve > 0.01 || _toneTarget.Vibrance > 0.01 ? L.T("سیاهی، سفیدی، توازن و زندگی رنگ رفته برگردانده می‌شود (برای کل فیلم، آرام)", "Blacks, whites, balance and faded color are brought back (for the whole film, gently)")
                : IsNeutral(_toneTarget) ? L.T("رنگ و روشنایی فیلم درست است؛ دست نمی‌خورد", "The film's color and brightness are right; left untouched") : L.T("سیاهی، سفیدی و توازن رنگ تنظیم می‌شود (برای کل فیلم، آرام)", "Blacks, whites and color balance are adjusted (for the whole film, gently)"));
        else if (playing && ToneWanted && !_toneKnown) parts.Add(L.T("بررسی رنگ و روشنایی فیلم…", "Checking the film's color and brightness…"));
        if (playing && Lightened(RenderBudget.Shed.Minimal) && (NoiseMode != "off" || DeblockMode != "off")) parts.Add(L.T("برای پخش روان‌تر، موقتاً خاموش", "Temporarily off for smoother playback"));
        else if (playing && _denoiseShader?.EndsWith("-r1.glsl") == true) parts.Add(L.T("کاهش نویز برای پخش روان‌تر موقتاً سبک شده", "Noise reduction temporarily lightened for smoother playback"));
        var state = string.Join(L.Sep, parts);
        if (state != CleanState) CleanState = state;
    }

    private IEnumerable<string> CleanTags()
    {
        if (_appliedDeblock != null) yield return "Deblock";
        if (_denoiseShader != null) yield return string.Create(CultureInfo.InvariantCulture, $"NR {_denoiseSigmaUsed:0.#}");
        if (_interlace == "telecine") yield return "IVTC";
        else if (_interlace == "interlaced" && !_deinterlaceActive) yield return "Deint";
        if (_toneShader != null) yield return "Tone";
        if (_vhsCut > 0 && _restoreActive && FilmRestoreCrop) yield return "VHS";
    }

    /// <summary>Test hook: one line with everything.</summary>
    public string CleanDump() => string.Create(CultureInfo.InvariantCulture,
        $"clean: samples={_analysedFrames} noise={NoiseMode} σ={_noiseSigma:0.00} used={_denoiseSigmaUsed:0.00} deblock={DeblockMode} grid={_blocking.Period:0.##}/{_blocking.Strength:0.00} interlace={_interlace} vhs={_vhsCut:0.000} tone={_tone.Low:0.000}/{_tone.High:0.000}/{_tone.R:0.000},{_tone.G:0.000},{_tone.B:0.000}/{_tone.Curve:0.000}/{_tone.Vibrance:0.000} target={_toneTarget.Low:0.000}/{_toneTarget.High:0.000}/{_toneTarget.Curve:0.000}/{_toneTarget.Vibrance:0.000} toneFrames={_toneSamples} opts='{_toneOptsApplied}' matrix={ColorMatrix} range={ColorRange} state='{CleanState}' colours='{SourceColorInfo}' aspectHint={(AspectHint.Length > 0)} vf='{Mpv.GetString("vf")}' hwdec={HwdecCurrent} fps={Mpv.GetDouble("estimated-vf-fps"):0.###} out={Mpv.GetString("video-out-params/colormatrix")}/{Mpv.GetString("video-out-params/colorlevels")} shaders='{Mpv.GetString("glsl-shaders")}' tech='{TechInfo}'");

    // ------------------------------------------------------------ shader sources

    /// <summary>
    /// One pass of the deblocking filter, across the block boundaries of one axis: the step at the
    /// boundary is spread over NTAP pixels each side, but only where both sides are flat (BETA) and the
    /// step is small (ALPHA) — a real edge stays. Periods need not be whole pixels (rescaled grids).
    /// </summary>
    private const string DeblockPass = """
//!HOOK %PLANE%
//!BIND HOOKED
//!DESC Nava deblock (%PLANE% %AXIS%)
#define PERIOD %P%
#define NTAP %N%
#define ALPHA %A%
#define BETA %B%
vec4 hook() {
    vec4 c = HOOKED_texOff(vec2(0.0));
    const vec2 D = %DIR%;
    float size = dot(HOOKED_size, D);
    float i = floor(dot(HOOKED_pos * HOOKED_size, D));
    float k = floor((i + 0.5) / PERIOD + 0.5);
    float b = floor(k * PERIOD + 0.5);
    bool q = i >= b;
    float j = q ? i - b : b - 1.0 - i;
    if (k < 1.0 || j >= float(NTAP) || b < float(NTAP) + 1.0 || b + float(NTAP) + 1.0 > size) return c;
    float o = b - i;
    vec2 p0 = HOOKED_texOff(D * (o - 1.0)).xy, p1 = HOOKED_texOff(D * (o - 2.0)).xy;
    vec2 q0 = HOOKED_texOff(D * o).xy, q1 = HOOKED_texOff(D * (o + 1.0)).xy;
    vec2 fl = max(abs(p0 - p1), abs(q1 - q0));
    vec2 pa = p1, qa = q1;
    for (int m = 1; m < NTAP; m++) {
        vec2 pb = HOOKED_texOff(D * (o - 2.0 - float(m))).xy, qb = HOOKED_texOff(D * (o + 1.0 + float(m))).xy;
        fl = max(fl, max(abs(pa - pb), abs(qb - qa)));
        pa = pb; qa = qb;
    }
    vec2 s = (q0 - p0) - 0.5 * ((p0 - p1) + (q1 - q0));
    vec2 w = (1.0 - smoothstep(vec2(ALPHA * 0.5), vec2(ALPHA), abs(q0 - p0))) * (1.0 - smoothstep(vec2(BETA * 0.5), vec2(BETA), fl));
    float ff = (2.0 * (float(NTAP) - j) - 1.0) / (4.0 * float(NTAP));
    c.xy += (q ? -1.0 : 1.0) * s * ff * w;
    return c;
}

""";

    /// <summary>
    /// Non-local means: each pixel becomes the average of its 5×5 neighbours (3×3 when the render budget
    /// lightens it: about a third of the GPU time), weighted by how alike a
    /// small cross-shaped patch around each is to the one around it — noise averages away, detail that
    /// repeats is kept, a lone edge keeps its own value. H follows the measured noise.
    /// </summary>
    private const string DenoisePass = """
//!HOOK %PLANE%
//!BIND HOOKED
//!DESC Nava denoise (%PLANE%)
#define H %H%
#define S %S%
#define R %R%
vec4 hook() {
    vec4 c = HOOKED_texOff(vec2(0.0));
    vec2 c0 = c.xy, cl = HOOKED_texOff(vec2(-S, 0.0)).xy, cr = HOOKED_texOff(vec2(S, 0.0)).xy;
    vec2 cu = HOOKED_texOff(vec2(0.0, -S)).xy, cd = HOOKED_texOff(vec2(0.0, S)).xy;
    vec2 acc = vec2(0.0);
    float ws = 0.0, wmax = 0.0;
    for (int dy = -R; dy <= R; dy++)
    for (int dx = -R; dx <= R; dx++) {
        if (dx == 0 && dy == 0) continue;
        vec2 o = vec2(float(dx), float(dy)) * S;
        vec2 s0 = HOOKED_texOff(o).xy;
        vec2 e0 = s0 - c0;
        vec2 e1 = HOOKED_texOff(o + vec2(-S, 0.0)).xy - cl;
        vec2 e2 = HOOKED_texOff(o + vec2(S, 0.0)).xy - cr;
        vec2 e3 = HOOKED_texOff(o + vec2(0.0, -S)).xy - cu;
        vec2 e4 = HOOKED_texOff(o + vec2(0.0, S)).xy - cd;
        vec2 d2 = (e0 * e0 + e1 * e1 + e2 * e2 + e3 * e3 + e4 * e4) * 0.2;
        float w = exp(-max(d2.x, %DY%) / (H * H));
        acc += w * s0; ws += w; wmax = max(wmax, w);
    }
    float cw = max(wmax, 1e-3);
    c.xy = (acc + cw * c0) / (ws + cw);
    return c;
}

""";

    /// <summary>
    /// Levels, white balance, S-curve and vibrance; the values follow the film (glsl-shader-opts), the shader is
    /// compiled once. Neutral values leave every pixel exactly as it was.
    /// </summary>
    private const string ToneSource = """
//!PARAM nava_curve
//!TYPE DYNAMIC float
0.0
//!PARAM nava_vib
//!TYPE DYNAMIC float
0.0
//!PARAM nava_lo
//!TYPE DYNAMIC float
0.0
//!PARAM nava_hi
//!TYPE DYNAMIC float
1.0
//!PARAM nava_wr
//!TYPE DYNAMIC float
1.0
//!PARAM nava_wg
//!TYPE DYNAMIC float
1.0
//!PARAM nava_wb
//!TYPE DYNAMIC float
1.0

//!HOOK MAIN
//!BIND HOOKED
//!DESC Nava film tone (levels, white balance, contrast, colour)
const vec3 LW = vec3(0.2126, 0.7152, 0.0722);
vec4 hook() {
    vec4 c = HOOKED_texOff(vec2(0.0));
    vec3 v = c.rgb * vec3(nava_wr, nava_wg, nava_wb);
    v = clamp((v - vec3(nava_lo)) / max(nava_hi - nava_lo, 0.5), 0.0, 1.0);
    // faded contrast: a gentle S-curve on brightness only (hue and saturation keep)
    float y = dot(v, LW);
    v += mix(y, y * y * (3.0 - 2.0 * y), nava_curve) - y;
    // faded colour: vibrance, strongest on pale colour, none on colour that is already strong
    float sat = max(v.r, max(v.g, v.b)) - min(v.r, min(v.g, v.b));
    y = dot(v, LW);
    v = mix(vec3(y), v, 1.0 + nava_vib * (1.0 - clamp(sat * 2.0, 0.0, 1.0)));
    c.rgb = clamp(v, 0.0, 1.0);
    return c;
}

""";
}
