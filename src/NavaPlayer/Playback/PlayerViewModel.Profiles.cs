using CommunityToolkit.Mvvm.ComponentModel;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    internal enum Scene { Auto, Natural, Cinema, Sport, Detail, News, Animation, Hdr, Classic }

    public string[] ProfileNames { get; } = [L.T("خودکار", "Automatic"), L.T("طبیعی", "Natural"),
        L.T("سینمایی", "Cinema"), L.T("ورزشی", "Sports"), L.T("حداکثر جزئیات", "Maximum detail")];

    [ObservableProperty] private string _pictureMonitor = "";
    [ObservableProperty] private string _temporalStatus = "";
    private bool _temporalActive, _temporalRejected;
    /// <summary>What this video needs on this graphics card (see <see cref="SeedRenderLevel"/>): 0 not known, 1 one light scaler, 2 the lightest level.</summary>
    private int _renderHint;
    /// <summary>The hint is a careful guess: a second of easy frames takes it back.</summary>
    private bool _hintGuessed;
    private const int LightestLevel = 2;
    private int _heldSamples;
    /// <summary>10-bit video whose first frame has not said yet whether it is HDR; prepared as if it were.</summary>
    private bool _awaitsColour;
    /// <summary>Set while the first film of its kind plays (see <see cref="FastGpu"/>), until its shaders are surely in the cache.</summary>
    private string _buildingKind = "";
    private string _renderKey = "";
    private int _slowSamples, _easySamples;
    private readonly GpuMeter _gpuMeter = new();

    public int VideoProfile
    {
        get => Math.Clamp(SettingsService.Current.VideoProfile, 0, 4);
        set
        {
            if (value is < 0 or > 4 || value == VideoProfile) return;
            SettingsService.Current.VideoProfile = value;
            SettingsService.Save(false);
            OnPropertyChanged();
            ApplyVsr();
            SchedulePictureQuality();
        }
    }

    public bool TemporalClean
    {
        get => SettingsService.Current.TemporalClean;
        set
        {
            if (TemporalClean == value) return;
            SettingsService.Current.TemporalClean = value;
            SettingsService.Save(false);
            _temporalRejected = false;
            OnPropertyChanged();
            ApplyVsr();
            SchedulePictureQuality();
        }
    }

    internal static Scene ClassifyChannel(string text)
    {
        bool Has(params string[] terms) => terms.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase));
        if (Has("ورزش", "فوتبال", "بسکتبال", "والیبال", "sport", "soccer", "football", "tennis")) return Scene.Sport;
        if (Has("خبر", "اخبار", "news")) return Scene.News;
        if (Has("انیمه", "پویانمایی", "کارتون", "animation", "anime", "cartoon")) return Scene.Animation;
        if (Has("فیلم", "سینما", "cinema", "movies")) return Scene.Cinema;
        return Scene.Auto;
    }

    private Scene ChannelGenre { get; set; }
    private void RefreshGenre()
    {
        if (_current?.Channel is not { } channel) return;
        var scene = ClassifyChannel(channel.Name + " " + channel.Group + " " + EpgService.NowNext(channel, DateTime.Now).Item1?.Title);
        if (ChannelGenre == scene) return;
        ChannelGenre = scene;
        ApplyAnime4K();
        SchedulePictureQuality();
    }

    private Scene CurrentScene => _sourceGamma is "pq" or "hlg" ? Scene.Hdr
        : VideoProfile != 0 ? (Scene)VideoProfile
        : IsChannelMode && ChannelGenre != Scene.Auto ? ChannelGenre
        : IsAnimation ? Scene.Animation
        : _playbackFps >= 48 ? Scene.Sport
        : _restoreActive ? Scene.Classic
        : _playbackFps is >= 23 and <= 25 && !IsLive ? Scene.Cinema : Scene.Auto;

    private bool ProfileProtectsDetail => CurrentScene is Scene.Sport or Scene.News or Scene.Natural;
    private void ApplyTemporal()
    {
        bool supported = HasMedia && !IsAudioOnly && _current?.Kind == MediaKind.File &&
            VideoHeight is > 0 and <= 1088 && _playbackFps is > 0 and <= 30.1 &&
            !IsAnimation && !CartoonActive && !VsrActive && !_trueHdrActive && !_restoreActive &&
            CurrentScene is not (Scene.Hdr or Scene.Sport or Scene.News) &&
            _idetVf.Length == 0 && _ivtcVf.Length == 0 && !_onBattery;
        bool copy = ZeroCopy(HwdecCurrent);
        bool enable = TemporalClean && supported && !copy && !_temporalRejected && !Lightened(RenderBudget.Shed.DenoiseOff);
        if (enable != _temporalActive)
        {
            _temporalActive = enable;
            if (!ApplyVideoFilters() && enable)
            {
                _temporalRejected = true;
                _temporalActive = false;
                ApplyVideoFilters();
            }
            Log.Info("temporal: " + (_temporalActive ? "5-frame adaptive" : "off"));
        }
        TemporalStatus = !TemporalClean ? "" : _temporalRejected ? L.T("برای حفظ پخش روان غیرفعال شد", "Disabled to keep playback smooth")
            : _temporalActive ? L.T("فعال، ۵ فریم با حذف اختلاف‌های شدید", "Active · 5 frames with outlier rejection")
            : copy ? L.T("برای فعال‌سازی فایل را دوباره باز کنید", "Reopen the file to enable copy-back decoding")
            : L.T("برای فایل SDR تا ۱۰۸۰p و ۳۰ فریم، هنگام اتصال به برق", "For local SDR up to 1080p30 on AC power");
    }

    private void ResetProfileSample()
    {
        _renderKey = "";
        // the level stays until the next file is known (SeedRenderLevel): changing it twice would rebuild the renderer twice
        _easySamples = _slowSamples = _heldSamples = 0;
        ChannelGenre = Scene.Auto;
        PictureMonitor = "";
    }

    /// <summary>Persian is read from the right, so there the arrow from the source to the output points left.</summary>
    internal static string MonitorText(string type, double input, double output, double? gpu, double? p99) => Fa.Join(
    [
        type,
        Fa.Num(input) + "p" + (output > 1 ? L.T(" ← ", " → ") + Fa.Num(output) + "p" : ""),
        gpu is { } load ? "GPU " + Fa.Percent(load / 100) : null,
        p99 is { } ms ? "P99 " + Fa.Num(ms, "0.0") + " ms" : null,
    ]);

    private bool IntegratedGpu =>
        (_gpuName.Contains("Intel", StringComparison.OrdinalIgnoreCase) && !_gpuName.Contains("Arc", StringComparison.OrdinalIgnoreCase)) ||
        _gpuName.Contains("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) || _gpuName.Contains("Vega", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A graphics card for which every filter is a small part of a frame. The first film of a kind gets its final
    /// picture before the first frame: adding the filters two seconds later froze it for up to a second while their
    /// shaders were built. From then on they come from the cache, and starting light opens faster.
    /// </summary>
    internal static bool FastGpu(string name) => new[] { "RTX", "Radeon RX", "Arc(TM) A", "Arc(TM) B" }.Any(n => name.Contains(n, StringComparison.OrdinalIgnoreCase));

    /// <summary>More pixels a second than graphics on the processor can scale finely: 4K at 50 frames and up.</summary>
    internal static bool HeavyForIntegrated(double width, double height, double fps) => width * height * fps >= 3.5e8;

    private string RenderKey(double height, double output, double fps, bool hdr) =>
        FormattableString.Invariant($"{_gpuName}|{height:0}|{Math.Round(output / 120)}|{Math.Round(fps)}|{_onBattery}|{VideoProfile}|{IsChannelMode}|{hdr}");

    /// <summary>
    /// Chooses the picture level before the first frame. Waiting for dropped frames to show that a scaler is too
    /// heavy costs about a second of a 4K film each time one is opened; what an earlier video of the same size and
    /// rate needed on this graphics card is remembered, and without that, graphics built into the processor start
    /// at the lightest level with 4K at 50 frames and with HDR (10-bit until its colour is known).
    /// </summary>
    private void SeedRenderLevel()
    {
        (_renderHint, _hintGuessed) = (0, false);
        (_awaitsColour, _buildingKind) = (false, "");
        var track = VideoTracks.FirstOrDefault(t => t.IsSelected);
        if (!Adaptive || PictureQuality != "auto" || SoftwareRenderedTest || IsAudioOnly || track is not { Width: > 0, Height: > 0 }) return;
        double fps = Mpv.GetDouble("container-fps") ?? Mpv.GetDouble("current-tracks/video/demux-fps") ?? 0;
        if (fps is <= 0 or > 1000 || !double.IsFinite(fps)) return;
        _playbackFps = fps;
        double output = OutputSize().H;
        bool tenBit = track.Profile is "Main 10" or "Profile 2"; // HEVC, VP9
        int Known(bool hdr) => SettingsService.Current.RenderHints?.GetValueOrDefault(RenderKey(track.Height.Value, output, fps, hdr)) ?? 0;
        _renderHint = Known(false);
        if (tenBit && Known(true) is var bright && bright > _renderHint) (_renderHint, _hintGuessed) = (bright, true); // if it turns out to be HDR
        if (_renderHint == 0 && IntegratedGpu && (tenBit || HeavyForIntegrated(track.Width.Value, track.Height.Value, fps)))
            (_renderHint, _hintGuessed) = (LightestLevel, true);
        if (_renderHint == 0 && FastGpu(_gpuName) && !_onBattery)
        {
            string kind = "built|" + RenderKey(track.Height.Value, output, fps, tenBit);
            if (SettingsService.Current.RenderHints?.ContainsKey(kind) != false) return;
            _budget.StartFull();
            _awaitsColour = tenBit;
            _buildingKind = kind;
        }
    }

    /// <summary>The size the picture is drawn at. mpv knows it from the first frame on; until then it is the video window's.</summary>
    private (double W, double H) OutputSize() =>
        Mpv.GetDouble("osd-dimensions/w") is >= 100 and var w && Mpv.GetDouble("osd-dimensions/h") is >= 100 and var h
            ? (w, h) : Interop.NativeVideoHost.ClientSize(_videoHwnd);

    /// <summary>The colour of the first frame is known: a guess made for HDR holds or is taken back at once.</summary>
    private void ReviewGuess(bool hdr)
    {
        if (!Adaptive || PictureQuality != "auto" || SoftwareRenderedTest || !IntegratedGpu || !_budget.Starting) return;
        bool heavy = hdr || HeavyForIntegrated(VideoWidth, VideoHeight, _playbackFps);
        if (_hintGuessed && !heavy) (_renderHint, _hintGuessed) = (0, false);
        else if (_renderHint == 0 && heavy) (_renderHint, _hintGuessed) = (LightestLevel, true);
    }

    private void RememberRenderLevel(int level)
    {
        _heldSamples = _easySamples = 0;
        if (_renderHint == level && !_hintGuessed) return;
        (_renderHint, _hintGuessed) = (level, false);
        if (_renderKey.Length == 0 || SettingsService.Current.RenderHints == null) return;
        StoreHint(_renderKey, level);
        Log.Info($"picture: this size and rate {(level == LightestLevel ? "needs the lightest level" : level == 1 ? "gets the light scaler" : "is easy")} on this graphics card");
    }

    private static void StoreHint(string key, int value)
    {
        if (SettingsService.Current.RenderHints is not { } hints) return;
        if (value == 0) hints.Remove(key);
        else
        {
            if (hints.Count >= 128 && !hints.ContainsKey(key)) hints.Remove(hints.Keys.First());
            hints[key] = value;
        }
        SettingsService.Save(false);
    }

    private void ObserveProfile(HealthSample s, long drops)
    {
        if (VideoHeight <= 0 || s.Fps <= 0 || !double.IsFinite(s.Fps)) return;
        string type = CurrentScene switch
        {
            Scene.News => L.T("اخبار", "News"), Scene.Animation => L.T("انیمیشن", "Animation"),
            Scene.Hdr => "HDR", Scene.Classic => L.T("فیلم قدیمی", "Classic film"),
            _ => ProfileNames[(int)CurrentScene]
        };
        double output = Mpv.GetDouble("osd-dimensions/h") ?? 0;
        double input = VideoTracks.FirstOrDefault(t => t.IsSelected)?.Height ?? VideoHeight;
        PictureMonitor = MonitorText(type, input, output, s.Gpu, s.P99Ms);
        if (TemporalClean && !_temporalActive && !_temporalRejected && _easySamples == 0) ApplyTemporal();
        if (!Adaptive || SoftwareRenderedTest || output < 100 || s.P99Ms == null) return;
        if (_buildingKind.Length > 0 && ++_heldSamples >= 4)
        {
            StoreHint(_buildingKind, 1);
            (_buildingKind, _heldSamples) = ("", 0);
        }
        string key = RenderKey(VideoHeight, output, s.Fps, CurrentScene == Scene.Hdr);
        var hints = SettingsService.Current.RenderHints;
        if (key != _renderKey)
        {
            _renderKey = key;
            _easySamples = _slowSamples = _heldSamples = 0;
            int known = hints?.GetValueOrDefault(key) ?? 0;
            if (known != 0 || !_hintGuessed) (_renderHint, _hintGuessed) = (known, false); // nothing known: the guess stands
            SchedulePictureQuality();
        }
        double usual = (s.MedianMs ?? s.P99Ms.Value) * s.Fps; // thousandths of the frame
        bool slow = s.P99Ms.Value * s.Fps > 800 || drops >= 2;
        // the light scaler takes up to about three times what the lightest level does: leave that much room before it is tried
        bool easy = !slow && drops == 0 && s.P99Ms.Value * s.Fps < 450 && (_renderHint < LightestLevel || usual < 250);
        _slowSamples = slow ? _slowSamples + 1 : 0;
        _easySamples = easy ? _easySamples + 1 : 0;
        if (_slowSamples >= 3 && _temporalActive)
        {
            _temporalRejected = true;
            ApplyTemporal();
        }
        if (hints == null || PictureQuality != "auto") return;
        if (_hintGuessed)
        {
            if (_easySamples >= 4)
            {
                (_renderHint, _hintGuessed) = (0, false);
                _easySamples = 0;
                SchedulePictureQuality();
            }
            else if (!easy && ++_heldSamples >= 8) RememberRenderLevel(LightestLevel); // measured now, no longer a guess
            return;
        }
        if (_renderHint == LightestLevel ? _easySamples < 120 : _slowSamples < 4 && _easySamples < 120) return;
        int level = _renderHint == LightestLevel ? 1 : _slowSamples >= 4 ? 1 : 0;
        if (_renderHint == level) return;
        RememberRenderLevel(level);
        SchedulePictureQuality();
    }
}
