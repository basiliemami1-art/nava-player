using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public sealed record AudioDevice(string Name, string Description);

public sealed partial class PlayerViewModel
{
    private DispatcherTimer? _afTimer;

    // ------------------------------------------------------------ video
    [ObservableProperty] private double _brightness;
    [ObservableProperty] private double _contrast;
    [ObservableProperty] private double _saturation;
    [ObservableProperty] private double _gamma;
    [ObservableProperty] private double _hue;
    [ObservableProperty] private string _aspect = "auto";
    [ObservableProperty] private double _zoom;
    [ObservableProperty] private int _rotation;
    [ObservableProperty] private bool _deinterlace;
    [ObservableProperty] private bool _mirror;

    partial void OnBrightnessChanged(double value) => Mpv.SetLong("brightness", (long)Math.Round(value));
    partial void OnContrastChanged(double value) => Mpv.SetLong("contrast", (long)Math.Round(value));
    partial void OnSaturationChanged(double value) => Mpv.SetLong("saturation", (long)Math.Round(value));
    partial void OnGammaChanged(double value) => Mpv.SetLong("gamma", (long)Math.Round(value));
    partial void OnHueChanged(double value) => Mpv.SetLong("hue", (long)Math.Round(value));
    partial void OnZoomChanged(double value) => Mpv.SetDouble("video-zoom", value);
    partial void OnRotationChanged(int value) => Mpv.SetLong("video-rotate", ((value % 360) + 360) % 360);
    // on: every frame (a source that is interlaced but not marked so); off: smart picture's "auto"
    partial void OnDeinterlaceChanged(bool value) => Mpv.SetString("deinterlace", value ? "yes" : "auto");
    partial void OnMirrorChanged(bool value) => ApplyVideoFilters();

    partial void OnAspectChanged(string value)
    {
        switch (value)
        {
            case "fill":
                Mpv.SetFlag("keepaspect", true);
                Mpv.SetString("video-aspect-override", "-1");
                Mpv.SetDouble("panscan", 1.0);
                break;
            case "stretch":
                Mpv.SetDouble("panscan", 0);
                Mpv.SetString("video-aspect-override", "-1");
                Mpv.SetFlag("keepaspect", false);
                break;
            default:
                Mpv.SetDouble("panscan", 0);
                Mpv.SetFlag("keepaspect", true);
                Mpv.SetString("video-aspect-override", value == "auto" ? "-1" : value);
                break;
        }
        if (HasMedia) UpdateSourceColorInfo(); // the hint about the pixel shape is for "auto" only
    }

    [RelayCommand]
    public void SetAspectRatio(string value)
    {
        Aspect = value;
        Osd?.Invoke("", L.T("نسبت تصویر: ", "Aspect ratio: ") + value switch { "auto" => L.T("خودکار", "Auto"), "fill" => L.T("پر کردن صفحه", "Fill the screen"), "stretch" => L.T("کشیده", "Stretch"), _ => Fa.Digits(value) });
    }

    [RelayCommand]
    public void Rotate()
    {
        Rotation = (Rotation + 90) % 360;
        Osd?.Invoke("", L.T("چرخش ", "Rotate ") + Fa.Num(Rotation) + "°");
    }

    [RelayCommand]
    public void ChangeZoom(double delta)
    {
        Zoom = delta == 0 ? 0 : Math.Clamp(Math.Round(Zoom + delta, 2), -1.5, 2);
        Osd?.Invoke("", L.T("بزرگ‌نمایی ", "Zoom ") + Fa.Percent(Math.Pow(2, Zoom)));
    }

    [RelayCommand]
    public void ResetVideo()
    {
        Brightness = Contrast = Saturation = Gamma = Hue = 0;
        Zoom = 0;
        Rotation = 0;
        Aspect = "auto";
        Mirror = false;
    }

    public void SetHwdec(bool on)
    {
        var mode = on ? "auto-safe" : "no";
        _hwdecFaulted = false;
        Mpv.SetString("hwdec", mode);
        SettingsService.Current.HwDec = mode;
        SettingsService.Save(notify: false);
        Osd?.Invoke("", on ? L.T("رمزگشایی سخت‌افزاری روشن", "Hardware decoding on") : L.T("رمزگشایی نرم‌افزاری", "Software decoding"));
    }

    // ------------------------------------------------------------ audio

    public static readonly double[] EqFrequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

    public ObservableCollection<EqBand> EqBands { get; } = new();
    public ObservableCollection<AudioDevice> AudioDevices { get; } = new();

    [ObservableProperty] private string _eqPreset = "flat";

    public static readonly (string Id, string Name, double[] Gains)[] EqPresets =
    {
        ("headphones", L.T("هدفون", "Headphones"), new double[] { -1, -1, 0, 0, 0, 1, 1, 0, -1, -1 }),
        ("tv", L.T("تلویزیون", "TV"), new double[] { -4, -3, -2, -1, 0, 1, 2, 1, 0, -1 }),
        ("speakers", L.T("بلندگو", "Speakers"), new double[] { -2, 0, 1, 0, -1, 0, 0, 1, 0, -1 }),
        ("flat", L.T("بدون تغییر", "Flat"), new double[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 }),
        ("bass", L.T("تقویت بم", "Bass boost"), new double[] { 7, 6, 5, 3, 1, 0, 0, 0, 0, 0 }),
        ("treble", L.T("تقویت زیر", "Treble boost"), new double[] { 0, 0, 0, 0, 0, 1, 3, 5, 6, 7 }),
        ("vocal", L.T("صدای گفتار", "Voice"), new double[] { -3, -2, -1, 1, 4, 5, 4, 2, 0, -1 }),
        ("movie", L.T("سینمایی", "Cinema"), new double[] { 4, 3, 1, 0, -1, 1, 2, 3, 3, 2 }),
        ("rock", L.T("راک", "Rock"), new double[] { 5, 4, 2, -1, -2, -1, 2, 4, 5, 5 }),
        ("pop", L.T("پاپ", "Pop"), new double[] { -1, 1, 3, 4, 3, 1, -1, -1, 0, 1 }),
        ("classic", L.T("کلاسیک", "Classical"), new double[] { 0, 0, 0, 0, 0, 0, -2, -3, -3, -4 }),
        ("electronic", L.T("الکترونیک", "Electronic"), new double[] { 6, 5, 2, 0, -2, 1, 0, 2, 5, 6 }),
        ("night", L.T("نرم و کم‌بم", "Soft, less bass"), new double[] { -4, -3, -1, 0, 2, 3, 2, 0, -2, -4 }),
    };

    private void InitEqualizer()
    {
        var saved = SettingsService.Current.Equalizer;
        for (int i = 0; i < EqFrequencies.Length; i++)
        {
            var band = new EqBand { Index = i, Frequency = EqFrequencies[i], Gain = saved.Length > i ? saved[i] : 0 };
            band.PropertyChanged += OnEqBandChanged;
            EqBands.Add(band);
        }
        DialogueBoost = SettingsService.Current.DialogueBoost;
        LoudnessMode = SettingsService.Current.LoudnessMode;
        AudioPassthrough = SettingsService.Current.AudioPassthrough;
        ApplyAudioFilters();
    }

    private void OnEqBandChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(EqBand.Gain)) return;
        SettingsService.Current.Equalizer = EqBands.Select(b => b.Gain).ToArray();
        SettingsService.Save(notify: false);
        KeepSoundAhead(ShortSound); // the slider is heard while it moves
        ScheduleAudioFilters();
    }

    [RelayCommand]
    public void ApplyEqPreset(string id)
    {
        var preset = EqPresets.FirstOrDefault(p => p.Id == id);
        if (preset.Gains == null) return;
        EqPreset = id;
        for (int i = 0; i < EqBands.Count; i++)
        {
            EqBands[i].PropertyChanged -= OnEqBandChanged;
            EqBands[i].Gain = preset.Gains[i];
            EqBands[i].PropertyChanged += OnEqBandChanged;
        }
        SettingsService.Current.Equalizer = EqBands.Select(b => b.Gain).ToArray();
        SettingsService.Save(notify: false);
        ApplyAudioFilters();
    }

    private void ScheduleAudioFilters()
    {
        _afTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(180), DispatcherPriority.Background, (_, _) =>
        {
            _afTimer!.Stop();
            ApplyAudioFilters();
        }, _ui);
        _afTimer.Stop();
        _afTimer.Start();
    }

    /// <summary>The whole -af chain: speech clarity (per source layout), 10-band equalizer, leveling, peak protection and ducking.</summary>
    private void ApplyAudioFilters()
    {
        if (_spdif != null) { Mpv.SetString("af", ""); return; } // a bitstream goes out as it is
        var filters = new List<string>();
        if (DialogueFilter() is { } dialogue) filters.Add(dialogue);
        var eq = EqBands.Where(b => Math.Abs(b.Gain) >= 0.1 && InAudioBand(b.Frequency, _audioRate)).ToList();
        if (eq.Count > 0)
        {
            var sb = new StringBuilder("@eq:lavfi=[");
            sb.Append(string.Join(",", eq.Select(b =>
                string.Create(CultureInfo.InvariantCulture, $"equalizer=f={b.Frequency}:t=o:w=1:g={b.Gain:0.#}:precision=f64"))));
            sb.Append(']');
            filters.Add(sb.ToString());
        }
        if (LoudnessFilter() is { } loudness) filters.Add(loudness);
        // Protect the processed mix once, including boosts introduced after dialogue enhancement.
        if (filters.Count > 0 && (DialogueBoost != "off" || eq.Any(b => b.Gain > 0)))
            filters.Add($"@guard:lavfi=[{Limiter}]");
        if (DuckFilter() is { } duck) filters.Add(duck); // last: the loudness filter must not undo the lowering
        Mpv.SetString("af", string.Join(",", filters));
    }

    public void RefreshAudioDevices()
    {
        AudioDevices.Clear();
        var json = Mpv.GetString("audio-device-list");
        if (string.IsNullOrEmpty(json)) return;
        try
        {
            using var doc = JsonDocument.Parse(json);
            foreach (var d in doc.RootElement.EnumerateArray())
            {
                var name = d.GetProperty("name").GetString() ?? "";
                var desc = d.TryGetProperty("description", out var ds) ? ds.GetString() ?? name : name;
                if (name == "auto") desc = L.T("خودکار (پیش‌فرض ویندوز)", "Auto (Windows default)");
                AudioDevices.Add(new AudioDevice(name, desc));
            }
        }
        catch (Exception ex) { Log.Warn("audio-device-list parse failed: " + ex.Message); }
    }

    public void SetAudioDevice(string name)
    {
        CancelAudioRepair();
        Mpv.SetString("audio-device", name);
        RepairAudioTrackSoon();
        _spdifRefused.Clear(); // another device may take what this one refused
        SettingsService.Current.AudioDevice = name;
        SettingsService.Current.AudioDeviceLabel = name == "auto" ? null : _deviceNames.TryGetValue(name, out var label) ? label : null;
        SetAudioFallback(false);
        SettingsService.Save(notify: false);
    }
}
