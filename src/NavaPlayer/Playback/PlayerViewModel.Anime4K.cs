using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Anime4K (bloc97, MIT): small neural networks as mpv GLSL shaders that rebuild the lines of drawn
/// animation and upscale it — made for cartoons and anime, on any GPU. The three modes target
/// different damage (Anime4K's own guidance): A for blurry sources — most 1080p anime and old SD
/// cartoons; B for most 720p, where downscaling left ringing and aliasing; C for clean sources
/// downscaled to 480p. The choice is remembered per show, so every episode of a series gets it.
///
/// ArtCNN (João Chrisóstomo, MIT), modes N and ND: a newer network that doubles the brightness
/// channel only and keeps to what the source shows — no redrawn or thinned lines, fewer artefacts on
/// detailed backgrounds. N is for clean HD sources; ND also removes compression noise and sharpens.
/// The 16-filter networks are used: the 32-filter ones take about 100 seconds to build the first
/// time on Direct3D (the player stands still meanwhile) for a difference hard to see, these take
/// about 15. Compared on an old 240p cartoon, Anime4K's mode A is far clearer (it redraws the
/// lines), so the automatic choice stays with Anime4K.
/// </summary>
public sealed partial class PlayerViewModel
{
    // The "HQ" chains of Anime4K's high-end mpv template (v4.0.1).
    private static readonly string[] ModeA = { "Clamp_Highlights", "Restore_CNN_VL", "Upscale_CNN_x2_VL", "AutoDownscalePre_x2", "AutoDownscalePre_x4", "Upscale_CNN_x2_M" };
    private static readonly string[] ModeB = { "Clamp_Highlights", "Restore_CNN_Soft_VL", "Upscale_CNN_x2_VL", "AutoDownscalePre_x2", "AutoDownscalePre_x4", "Upscale_CNN_x2_M" };
    private static readonly string[] ModeC = { "Clamp_Highlights", "Upscale_Denoise_CNN_x2_VL", "AutoDownscalePre_x2", "AutoDownscalePre_x4", "Upscale_CNN_x2_M" };

    private static string ShaderDir => Path.Combine(AppContext.BaseDirectory, "shaders", "anime4k");
    private static string ArtCnnDir => Path.Combine(AppContext.BaseDirectory, "shaders", "artcnn");

    /// <summary>The cartoon networks (Anime4K or ArtCNN) are running: VSR, restore and the detail shader step aside.</summary>
    public bool CartoonActive => _anime4KApplied != null;

    /// <summary>The viewer's choice for what plays: off, auto, A, B, C.</summary>
    [ObservableProperty] private string _anime4KMode = "off";
    [ObservableProperty] private string _anime4KState = "";
    /// <summary>Switch on by itself for shows recognised as animation (setting).</summary>
    [ObservableProperty] private bool _anime4KAuto;

    /// <summary>The mode the shaders run in now (A/B/C), or null.</summary>
    private string? _anime4KApplied;
    private string? _anime4KItemMode; // choice for an item without a show key (YouTube, links…)
    private bool _anime4KMissing;
    private readonly HashSet<(string Mode, string Adapter, int Width, int Height)> _readyNetworks = new();
    private bool _warmingNetwork, _pausedFrameReady;
    private string[]? _anime4KFiles;

    public bool Anime4KActive => _anime4KApplied != null;

    partial void OnAnime4KAutoChanged(bool value)
    {
        if (SettingsService.Current.Anime4KAuto == value) return;
        SettingsService.Current.Anime4KAuto = value;
        SettingsService.Save(notify: false);
        ApplyAnime4K();
    }

    /// <summary>The viewer picked a mode: kept for the whole show (or this item), applied now.</summary>
    public void SetAnime4KMode(string mode)
    {
        var key = _parsed?.Key;
        if (key != null)
        {
            SettingsService.Current.Anime4KShows[key] = mode;
            SettingsService.Save(notify: false);
        }
        else _anime4KItemMode = mode;
        ApplyAnime4K();
        Osd?.Invoke("", mode switch
        {
            "off" => L.T("ارتقای کارتون خاموش", "Cartoon upscaling off"),
            "auto" => L.T("ارتقای کارتون: خودکار", "Cartoon upscaling: auto") + (_anime4KApplied != null ? L.T(" (حالت ", " (mode ") + ModeLabel(_anime4KApplied) + ")" : ""),
            _ => L.T("ارتقای کارتون: حالت ", "Cartoon upscaling: mode ") + ModeLabel(mode),
        } + (key != null && mode != "off" ? L.T(" — برای همهٔ قسمت‌های این سریال", " — for every episode of this series") : ""));
    }

    private static string ModeLabel(string mode) => mode switch { "N" => "ArtCNN", "ND" => "ArtCNN+\u200E", _ => mode }; // LRM: the plus stays after the name in right-to-left text

    private bool IsAnimation => MediaInfo?.Genres.Any(g => g.Contains("Anim", StringComparison.OrdinalIgnoreCase)) == true;

    /// <summary>Runs when a file opens, when recognition finishes and when the choice changes.</summary>
    private void ApplyAnime4K()
    {
        var key = _parsed?.Key;
        string choice = key != null && SettingsService.Current.Anime4KShows.TryGetValue(key, out var m) ? m
            : _anime4KItemMode ?? (Anime4KAuto && IsAnimation ? "auto" : "off");
        if (Anime4KMode != choice) Anime4KMode = choice;

        double srcH = Mpv.GetDouble("video-params/h") ?? 0;
        string? mode = null;
        string state = "";
        if (choice != "off" && HasMedia && !IsAudioOnly && (!Lightened(RenderBudget.Shed.Minimal) || IsPaused))
        {
            // Anime4K: A for blur (most 1080p, old SD), B for 720p-type ringing/aliasing
            mode = choice == "auto" ? (srcH >= 600 && srcH < 900 ? "B" : "A") : choice;
            if (srcH <= 0) mode = null; // size not known yet; video-params will call again
        }
        var network = (Mode: mode ?? "", Adapter: _gpuName, Width: (int)VideoWidth, Height: (int)VideoHeight);
        bool prepare = false;
        if (Adaptive && mode != null && !_readyNetworks.Contains(network))
        {
            prepare = _pausedFrameReady && IsPaused && !IsSeeking && !IsBuffering && !IsResolving;
            if (!prepare) mode = "light";
        }
        if (!IsPaused && Lightened(RenderBudget.Shed.CartoonLight) && mode != null) mode = "light";
        var chain = mode switch { "A" => ModeA, "B" => ModeB, "C" => ModeC, _ => null };
        string[]? files = mode switch
        {
            "light" => Array.Empty<string>(),
            "N" => new[] { Path.Combine(ArtCnnDir, "ArtCNN_C4F16.glsl") },
            "ND" => new[] { Path.Combine(ArtCnnDir, "ArtCNN_C4F16_DS.glsl") },
            _ => chain?.Select(n => Path.Combine(ShaderDir, "Anime4K_" + n + ".glsl")).ToArray(),
        };
        if (files != null && !files.All(File.Exists))
        {
            if (!_anime4KMissing) Log.Warn("anime4k: shader files missing in " + (mode is "N" or "ND" ? ArtCnnDir : ShaderDir));
            _anime4KMissing = true;
            files = null;
            mode = null;
            state = L.T("فایل‌های شیدر کارتون در پوشهٔ برنامه پیدا نشد؛ برنامه را دوباره نصب کنید", "The cartoon shader files weren't found in the app folder; reinstall the app");
        }
        else if (mode != null)
        {
            var what = mode switch
            {
                "light" => L.T("مقیاس‌گذاری سبک", "Light scaling"),
                "A" => L.T("بازسازی خطوط و رفع تاری", "Line reconstruction and deblurring"),
                "B" => L.T("رفع لبه‌های دندانه‌ای و هالهٔ دور خطوط", "Fixes jagged edges and halos around lines"),
                "N" => L.T("شبکهٔ ArtCNN: بزرگ‌نمایی وفادار به تصویر اصلی", "ArtCNN network: upscaling faithful to the original"),
                "ND" => L.T("شبکهٔ ArtCNN با حذف نویز و تیز کردن", "ArtCNN network with denoising and sharpening"),
                _ => L.T("بزرگ‌نمایی با حذف نویز", "Upscaling with denoising"),
            };
            state = L.T($"فعال · حالت {ModeLabel(mode)} ({what}) · {Fa.Digits(((int)srcH).ToString())}p", $"Active · mode {ModeLabel(mode)} ({what}) · {Fa.Digits(((int)srcH).ToString())}p") + (choice == "auto" ? L.T(" · انتخاب خودکار", " · chosen automatically") : "");
        }
        Anime4KState = mode == "light" ? L.T("مقیاس‌گذاری سبک · شبکهٔ سنگین در زمان مکث آماده می‌شود", "Light scaling · the heavy network gets ready while paused") : state;

        if (mode == _anime4KApplied)
        {
            if (prepare && mode == network.Mode && !_warmingNetwork) _ = WarmPausedNetworkAsync(network);
            return;
        }
        _anime4KApplied = mode;
        _anime4KFiles = files;
        ApplyShaders();
        if (prepare && mode == network.Mode) _ = WarmPausedNetworkAsync(network);
        Log.Info($"anime4k: mode={mode ?? "off"} choice={choice} src={srcH}p show={key}");
        OnPropertyChanged(nameof(Anime4KActive));
        ScheduleVsr(); // VSR and RTX HDR step aside while the shaders run
        SchedulePictureQuality(); // so does the detail shader
        UpdateTechInfo();
    }

    private async Task WarmPausedNetworkAsync((string Mode, string Adapter, int Width, int Height) key)
    {
        if (_warmingNetwork || !IsPaused) return;
        _warmingNetwork = true;
        int generation = _sampleGeneration;
        try
        {
            // Ask the actual renderer to finish a scaled paused frame. A file's presence or
            // setting the shader property alone says nothing about driver compilation.
            bool ok = await Task.Run(() =>
            {
                lock (_sampleGate)
                    return !_healthClosed && Mpv.ReadFrame((_, _, _, _) => true, window: true) == true;
            });
            if (ok && generation == _sampleGeneration && _anime4KApplied == key.Mode)
                _readyNetworks.Add(key);
        }
        catch (Exception ex) { Log.Info("anime shader preparation: " + ex.Message); }
        finally { _warmingNetwork = false; }
    }
}
