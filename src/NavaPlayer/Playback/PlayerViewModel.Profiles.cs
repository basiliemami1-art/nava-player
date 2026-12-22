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
    private bool _rememberedEco;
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
        _rememberedEco = false;
        _easySamples = _slowSamples = 0;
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
        string key = FormattableString.Invariant($"{_gpuName}|{VideoHeight:0}|{Math.Round(output / 120)}|{Math.Round(s.Fps)}|{_onBattery}|{VideoProfile}|{IsChannelMode}|{CurrentScene == Scene.Hdr}");
        var hints = SettingsService.Current.RenderHints;
        if (key != _renderKey)
        {
            _renderKey = key;
            _easySamples = _slowSamples = 0;
            _rememberedEco = hints?.GetValueOrDefault(key) == 1;
            SchedulePictureQuality();
        }
        bool slow = s.P99Ms.Value * s.Fps > 800 || drops >= 2;
        _slowSamples = slow ? _slowSamples + 1 : 0;
        _easySamples = !slow && s.P99Ms.Value * s.Fps < 450 && drops == 0 ? _easySamples + 1 : 0;
        if (_slowSamples >= 3 && _temporalActive)
        {
            _temporalRejected = true;
            ApplyTemporal();
        }
        if (hints == null || PictureQuality != "auto" || (_slowSamples < 4 && _easySamples < 120)) return;
        bool eco = _slowSamples >= 4;
        if (_rememberedEco == eco) return;
        _rememberedEco = eco;
        if (eco)
        {
            if (hints.Count >= 64) hints.Remove(hints.Keys.First());
            hints[key] = 1;
        }
        else hints.Remove(key);
        SettingsService.Save(false);
        SchedulePictureQuality();
    }
}
