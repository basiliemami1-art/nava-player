using System.Globalization;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    private DispatcherTimer? _healthTimer, _seekDispatch;
    private (double Time, bool Exact)? _queuedSeek;
    private readonly RenderBudget _budget = new();
    private readonly AvSyncGuard _syncGuard = new();
    private bool _preferAudioClock;
    private int _timingRevision;
    private long _loadRequestedAt;

    private void InterruptSync()
    {
        _timingRevision++;
        _syncGuard.Reset();
    }

    internal void WatchSync(double? offset, long now)
    {
        if (!Adaptive || !_playbackReady || _preferAudioClock || _spdif != null || !_smoothTiming ||
            IsAudioOnly || _audioOffByChoice || _silentOutput || IsRecoveringVideo || IsAtEnd)
        {
            _syncGuard.Reset();
            return;
        }
        if (!_syncGuard.Sample(offset, now)) return;
        _preferAudioClock = true;
        Log.Warn($"A/V drift persisted ({offset * 1000:0} ms). Using the audio clock for this file.");
        UpdateSmoothMotionState();
        _budget.Settle();
    }
    private readonly object _sampleGate = new();
    private int _sampleGeneration, _starvedSamples;
    private long? _previousDrops;
    private double _playbackFps;
    private long _lastDiskCheck, _lastNetworkSwitch;
    private bool _healthBusy;
    private volatile bool _healthClosed;
    public bool Adaptive
    {
        get => SettingsService.Current.AdaptivePlayback;
        set
        {
            if (Adaptive == value) return;
            SettingsService.Current.AdaptivePlayback = value;
            SettingsService.Save(notify: false);
            _preferAudioClock = false;
            InterruptSync();
            UpdateSmoothMotionState();
            _budget.Reset();
            _previousDrops = null;
            _starvedSamples = 0;
            ApplyAnime4K();
            ApplyVsr();
            ApplyPictureQuality();
            OnPropertyChanged();
        }
    }
    /// <summary>
    /// Automated checks on a machine without a GPU (CI runners, NAVA_TEST_NO_GPU=1): every frame is slow there,
    /// so the guard would lighten everything and the checks could not see what each setting asks for. The guard
    /// then sees the frame times of a fast GPU.
    /// </summary>
    private static bool SoftwareRenderedTest => MainWindow.IsTestMode && Environment.GetEnvironmentVariable("NAVA_TEST_NO_GPU") is "1";
    private bool _performanceLimited => Adaptive && _budget.Level == RenderBudget.Quality.Minimal;
    private bool FullEffects => !Adaptive || _budget.Level == RenderBudget.Quality.Full;

    /// <summary>
    /// Whether the render budget has lightened this filter now. The lowest level lightens everything; in the
    /// first seconds of a file only the optional extras are held back (the lowest level waits for real drops).
    /// </summary>
    private bool Lightened(RenderBudget.Shed step)
    {
        if (!Adaptive) return false;
        if (_budget.Has(RenderBudget.Shed.Minimal) && !_budget.Starting) return true;
        return step != RenderBudget.Shed.Minimal && _budget.Has(step);
    }

    /// <summary>Whether a lightening step would change anything in the picture as it is set up now.</summary>
    private bool ShedWouldChange(RenderBudget.Shed step) => step switch
    {
        RenderBudget.Shed.DetailOff => _detailShader != null,
        RenderBudget.Shed.DenoiseLight => _denoiseShader != null && !_denoiseShader.EndsWith("-r1.glsl", StringComparison.Ordinal),
        RenderBudget.Shed.DenoiseOff => _denoiseShader != null || _temporalActive,
        RenderBudget.Shed.DebandGentle => Mpv.GetFlag("deband") == true && Mpv.GetString("deband-iterations") == "2",
        RenderBudget.Shed.LiveLight => _liveNet == LiveUpscaler.Network.Full,
        RenderBudget.Shed.LiveOff => _liveNet != LiveUpscaler.Network.None,
        RenderBudget.Shed.CflOff => _cflActive,
        RenderBudget.Shed.CartoonLight => CartoonActive,
        RenderBudget.Shed.RestoreNetOff => RestoreUsesNet,
        RenderBudget.Shed.ScalerFast => _pictureLevel == "high",
        RenderBudget.Shed.DeblockOff => _deblockShader != null,
        RenderBudget.Shed.VsrOff => VsrActive,
        _ => true,
    };

    private double? _renderP99;
    public string PlaybackHealth { get; private set; } = "";

    private void InitPlaybackPerformance()
    {
        _seekDispatch = new DispatcherTimer(TimeSpan.FromMilliseconds(80), DispatcherPriority.Input, (_, _) => FlushSeek(), _ui);
        _seekDispatch.Stop();
        _healthTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, async (_, _) => await SamplePlaybackAsync(), _ui);
        _healthTimer.Start();
    }

    private sealed record HealthSample(long Drops, double? RenderMs, double? MedianMs, double? P99Ms, IReadOnlyDictionary<RenderBudget.Filter, double>? Costs,
        double Fps, double Buffer, double Rate, double? Av, bool Disk, double? Gpu);

    private HealthSample? ReadHealth(bool video)
    {
        lock (_sampleGate)
        {
            if (_healthClosed) return null;
            double fps = (Mpv.GetDouble("container-fps") ?? 0) * (Mpv.GetDouble("speed") ?? 1);
            double? mean = null, median = null, p99 = null;
            IReadOnlyDictionary<RenderBudget.Filter, double>? costs = null;
            if (video && Mpv.FreshRenderPasses() is { } passes)
            {
                // the frames rendered since the previous sample (500 ms): a slow frame is counted once
                int recent = fps > 0 && double.IsFinite(fps) ? Math.Max(8, (int)Math.Round(fps * 0.5)) : 30;
                var sum = RenderBudget.Summarise(passes, recent);
                // the first frame or two of a new filter chain are its shaders being built, not its cost
                if (sum.MeanMs > 0 && sum.Frames >= 3) { mean = sum.MeanMs; median = sum.MedianMs; p99 = sum.P99Ms; costs = sum.Costs; }
            }
            return new(Mpv.GetLong("frame-drop-count") ?? 0, mean, median, p99, costs, fps,
                Mpv.GetDouble("demuxer-cache-duration") ?? 0, Mpv.GetDouble("demuxer-cache-state/raw-input-rate") ?? Mpv.GetDouble("cache-speed") ?? 0,
                Mpv.GetDouble("avsync"), Mpv.GetFlag("cache-on-disk") == true, video ? _gpuMeter.Read() : null);
        }
    }

    private static string CostText(IReadOnlyDictionary<RenderBudget.Filter, double>? costs) => costs == null ? "" :
        string.Join(" ", costs.Where(c => c.Value >= 0.05).OrderByDescending(c => c.Value)
            .Select(c => string.Create(CultureInfo.InvariantCulture, $"{c.Key}={c.Value:0.00}")));

    private sealed record NetworkSample(double? End, double Left, double Speed, bool Idle);

    private NetworkSample? ReadNetwork()
    {
        lock (_sampleGate)
            return _healthClosed ? null : new(Mpv.GetDouble("demuxer-cache-time"), Mpv.GetDouble("demuxer-cache-duration") ?? 0,
                Mpv.GetDouble("speed") ?? 1, Mpv.GetFlag("demuxer-cache-idle") == true);
    }

    private async Task SamplePlaybackAsync()
    {
        if (_healthBusy || _healthClosed) return;
        if (HasMedia && IsPaused && !_pausedFrameReady && !IsResolving && !IsSeeking && !IsBuffering && Mpv.GetFlag("pause") == true)
        {
            _pausedFrameReady = true;
            ApplyAnime4K();
        }
        if (IsNetworkItem && HasMedia && !IsPaused && !IsResolving && !IsReconnecting && !IsAtEnd)
        {
            // mpv may answer late while it opens or seeks: ask off the UI thread, like the rest of the sample
            var (watched, session) = (_current, _sampleGeneration);
            NetworkSample? net;
            _healthBusy = true;
            try { net = await Task.Run(ReadNetwork); }
            finally { _healthBusy = false; }
            if (net == null || watched != _current || session != _sampleGeneration || _healthClosed) return;
            if (WatchSilentStream(net) || WatchSlowServer(net)) return;
        }
        else { _watchdog.Reset(); _pace.Reset(); }
        if (!_playbackReady || !HasMedia || IsPaused || IsSeeking || IsResolving || IsAtEnd || IsRecoveringVideo)
        {
            _syncGuard.Reset();
            _budget.Interrupt();
            _previousDrops = null;
            _starvedSamples = 0;
            return;
        }
        _healthBusy = true;
        int generation = _sampleGeneration, timing = _timingRevision;
        try
        {
            bool video = !IsAudioOnly;
            var s = await Task.Run(() => ReadHealth(video));
            if (s == null || generation != _sampleGeneration || timing != _timingRevision || !_playbackReady || !HasMedia || _healthClosed || IsPaused || IsSeeking || IsResolving || IsAtEnd || IsRecoveringVideo) return;
            var priorScene = CurrentScene;
            _playbackFps = s.Fps;
            if (priorScene != CurrentScene) SchedulePictureQuality();
            long delta = Math.Max(0, s.Drops - (_previousDrops ?? s.Drops));
            _previousDrops = s.Drops;
            long now = Environment.TickCount64;
            _renderP99 = s.P99Ms;
            SampleTv(now, s.Buffer, s.Rate, s.Fps);
            if (IsBuffering)
            {
                _syncGuard.Reset();
                _budget.Interrupt();
                _starvedSamples = Adaptive && s.Buffer < 2 ? _starvedSamples + 1 : 0;
                if (_starvedSamples >= 8 && TryLowerStreamQuality(now, s.Rate)) return;
            }
            else
            {
                _starvedSamples = 0;
                WatchSync(s.Av, now);
                if (video) ObserveProfile(s, delta);
                var before = _budget.Steps.ToArray();
                if (SoftwareRenderedTest) { s = s with { RenderMs = 1, MedianMs = 1, P99Ms = 1 }; delta = 0; }
                if (Adaptive && !IsAudioOnly && _budget.Sample(s.MedianMs, s.Fps, delta, s.P99Ms, s.Costs, ShedWouldChange))
                {
                    if (_budget.MinimalNeeded && _pictureLevel == "eco") RememberRenderLevel(LightestLevel);
                    var added = _budget.Steps.Except(before).ToArray();
                    var removed = before.Except(_budget.Steps).ToArray();
                    ApplyAnime4K();
                    ApplyVsr();
                    ApplyPictureQuality();
                    Log.Info(string.Create(CultureInfo.InvariantCulture,
                        $"render budget: {_budget.Level}{(added.Length > 0 ? " +" + string.Join(" +", added) : "")}{(removed.Length > 0 ? " -" + string.Join(" -", removed) : "")}" +
                        $" (in force: {(_budget.Steps.Count == 0 ? "none" : string.Join(",", _budget.Steps))}), render={s.RenderMs:0.00} ms p99={s.P99Ms:0.00} ms," +
                        $" fps={s.Fps:0.0}, dropped={delta}; {CostText(s.Costs)}"));
                }
                // steady: what the budget itself needs before it gives a step back
                double frame = s.Fps > 0 ? 1000 / s.Fps : 0;
                bool steady = delta == 0 && frame > 0 && (s.RenderMs ?? 0) < 0.62 * frame && (s.P99Ms ?? 0) < 0.9 * frame;
                if (!IsAudioOnly) WatchRestoreNet(now, delta, s.Fps, steady);
            }
            string offset = s.Av is double av && double.IsFinite(av) ? Fa.Num(av * 1000, "0") + " ms" : "—";
            PlaybackHealth = IsBuffering ? L.T("در انتظار بافر شبکه", "Waiting for the network buffer") :
                L.T($"بافر {Fa.Num(s.Buffer, "0")} ثانیه، دریافت {Fa.Num(s.Rate / 1024, "0")} KB/s، افت فریم {Fa.Num(delta)}، اختلاف صدا {offset}", $"Buffer {Fa.Num(s.Buffer, "0")} s · download {Fa.Num(s.Rate / 1024, "0")} KB/s · dropped frames {Fa.Num(delta)} · A/V offset {offset}");
            if (s.RenderMs is double ms && !IsBuffering)
            {
                PlaybackHealth += L.T($"، رندر {Fa.Num(ms, "0.0")} ms", $" · render {Fa.Num(ms, "0.0")} ms");
                if (s.P99Ms is double p99) PlaybackHealth += L.T($" (کندترین ۱٪: {Fa.Num(p99, "0.0")} ms)", $" (slowest 1%: {Fa.Num(p99, "0.0")} ms)");
                if (Adaptive && !_budget.Starting && _budget.Steps.Count > 0)
                    PlaybackHealth += L.T($"، سبک‌سازی: {Fa.Num(_budget.Steps.Count(st => st != RenderBudget.Shed.Balanced))} مرحله", $" · lightened: {Fa.Num(_budget.Steps.Count(st => st != RenderBudget.Shed.Balanced))} steps") +
                                      (_budget.Level == RenderBudget.Quality.Minimal ? L.T(" (حداقل)", " (minimum)") : "");
            }
            if (s.Costs is { Count: > 0 }) PlaybackHealth += L.Sep + CostText(s.Costs);
            if (Adaptive && Lightened(RenderBudget.Shed.DeblockOff) && DeblockMode != "off")
                PlaybackHealth += L.T("، کاهش آثار فشرده‌سازی برای حفظ سرعت متوقف شد", " · Deblock suspended to preserve frame rate");
            OnPropertyChanged(nameof(PlaybackHealth));
            if (s.Disk && now - _lastDiskCheck >= 5000)
            {
                _lastDiskCheck = now;
                bool allowed = await Task.Run(() => CacheManager.CanUseDisk(CacheManager.Size(StreamCacheDir)));
                if (!allowed && generation == _sampleGeneration && !_healthClosed) Mpv.SetFlag("cache-on-disk", false);
            }
        }
        catch (Exception ex) { Log.Info("playback health: " + ex.Message); }
        finally { _healthBusy = false; }
    }

    private void ResetPlaybackPerformance()
    {
        _watchdog.Reset();
        _pace.Reset();
        _sampleGeneration++;
        ResetProfileSample();
        _loadRequestedAt = 0;
        _playbackFps = 0;
        _pausedFrameReady = false;
        _queuedSeek = null;
        _seekDispatch?.Stop();
        _previousDrops = null;
        _starvedSamples = 0;
        _budget.Reset();
    }

    private void QueueSeek(double seconds, bool exact)
    {
        _queuedSeek = (seconds, exact);
        if (exact) FlushSeek();
        else if (_seekDispatch?.IsEnabled != true) _seekDispatch?.Start();
    }
    private void FlushSeek()
    {
        _seekDispatch?.Stop();
        var seek = _queuedSeek; _queuedSeek = null;
        if (!HasMedia || seek == null) return;
        Mpv.CommandAsync("seek", seek.Value.Time.ToString("0.###", CultureInfo.InvariantCulture),
            seek.Value.Exact ? "absolute+exact" : "absolute+keyframes");
    }
}

/// <summary>Only sustained, one-sided drift through uninterrupted playback warrants a clock change.</summary>
internal sealed class AvSyncGuard
{
    private long _start, _previous;
    private int _count, _direction;

    internal void Reset() => _count = _direction = 0;

    internal bool Sample(double? seconds, long now)
    {
        if (seconds is not double offset || !double.IsFinite(offset) || Math.Abs(offset) < 0.150)
        {
            Reset();
            return false;
        }
        if (_count == 0 || Math.Sign(offset) != _direction || now - _previous is <= 0 or > 1100)
        {
            _count = 0;
            _start = now;
            _direction = Math.Sign(offset);
        }
        _previous = now;
        return ++_count >= 5 && now - _start >= 2000;
    }
}
