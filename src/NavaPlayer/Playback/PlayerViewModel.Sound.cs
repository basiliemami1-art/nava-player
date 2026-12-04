using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Speech clarity and loudness leveling.
///
/// Where the voice sits depends on the mix: the centre channel of 5.1/7.1, the phantom centre of a
/// stereo mix, only the speech band of a mono one — so the dialogue chain is rebuilt whenever the
/// source layout changes. Measured on a test mix (speech centred under louder wide music,
/// phase-inversion method, downmixed to stereo like mpv does), dialogue-to-music gain for
/// mild / strong: stereo +5.3 / +6.9 dB, 5.1 +5.3 / +11.4 dB, mono +2.3 / +3.7 dB, with peaks held
/// at −1 dBFS. Loudness range of a quiet-dialogue / loud-effects clip: 18.8 LU → 9.7 (standard),
/// 5.7 (night).
/// </summary>
public sealed partial class PlayerViewModel
{
    private const string Limiter = "alimiter=limit=0.891:attack=5:release=80:level=disabled";
    private const string SpeechEq = "equalizer=f=70:t=o:w=1.5:g=-6,equalizer=f=250:t=o:w=1.2:g=-2,equalizer=f=2700:t=o:w=1.6:g=3";
    /// <summary>dialoguenhance adds a front-centre channel; fold it back so a stereo source stays stereo.</summary>
    private const string StereoFold = "pan=stereo|FL=FL+0.707*FC|FR=FR+0.707*FC";

    /// <summary>FFmpeg layouts whose third channel is the front centre.</summary>
    private static readonly HashSet<string> CentreLayouts = new(StringComparer.OrdinalIgnoreCase)
    {
        "3.0", "3.1", "4.0", "4.1", "5.0", "5.0(side)", "5.1", "5.1(side)", "6.0", "6.1", "6.1(back)",
        "7.0", "7.0(front)", "7.1", "7.1(wide)", "7.1(wide-side)", "5.1.2", "5.1.4", "7.1.2", "7.1.4", "22.2",
    };

    private string _audioLayout = "";
    private int _audioChannels;
    private string _dialogueLayout = "";
    private int _layoutRetries;

    [ObservableProperty] private string _dialogueBoost = "off";
    [ObservableProperty] private string _loudnessMode = "off";

    /// <summary>What the dialogue filter does for the current source (drawer hint).</summary>
    public string DialogueState
    {
        get
        {
            if (DialogueBoost == "off" || _audioChannels <= 0) return "";
            if (_audioChannels == 2) return L.T("منبع استریو — صدای وسط صحنه (گفتار) جدا و تقویت می‌شود و موسیقیِ دو طرف کمی عقب می‌رود.", "Stereo source — the center (dialogue) is separated and boosted, and the music on the sides steps back a little.");
            if (_audioChannels >= 3 && CentreLayouts.Contains(_audioLayout))
                return L.T($"منبع {LayoutName(_audioLayout, _audioChannels)} — کانال مرکزی (گفتار) تقویت و بقیهٔ کانال‌ها کمی آرام‌تر می‌شوند.", $"{LayoutName(_audioLayout, _audioChannels)} source — the center channel (dialogue) is boosted and the other channels are a little quieter.");
            return L.T("منبع تک‌کاناله — محدودهٔ فرکانسی گفتار برجسته و بم‌های مزاحم کم می‌شود.", "Mono source — the speech frequencies are lifted and boomy bass is reduced.");
        }
    }

    public string LoudnessState => LoudnessMode switch
    {
        "standard" => L.T("فاصلهٔ صدای گفتار و صحنه‌های پرسروصدا کم می‌شود (بلندی استاندارد EBU R128).", "The gap between dialogue and loud scenes is narrowed (EBU R128 standard loudness)."),
        "night" => L.T("انفجار و موسیقی مهار و گفتار بلند می‌شود — مناسب شب، هدفون و بلندگوی لپ‌تاپ.", "Explosions and music are tamed and dialogue is raised — good for nights, headphones and laptop speakers."),
        _ => "",
    };

    partial void OnDialogueBoostChanged(string value)
    {
        if (SettingsService.Current.DialogueBoost != value)
        {
            SettingsService.Current.DialogueBoost = value;
            SettingsService.Save(notify: false);
        }
        OnPropertyChanged(nameof(DialogueState));
        ScheduleAudioFilters();
    }

    partial void OnLoudnessModeChanged(string value)
    {
        if (SettingsService.Current.LoudnessMode != value)
        {
            SettingsService.Current.LoudnessMode = value;
            SettingsService.Save(notify: false);
        }
        OnPropertyChanged(nameof(LoudnessState));
        ScheduleAudioFilters();
    }

    public void SetDialogueBoost(string mode)
    {
        DialogueBoost = mode is "mild" or "strong" ? mode : "off";
        Osd?.Invoke("\uE720", DialogueBoost switch { "mild" => L.T("تقویت دیالوگ: ملایم", "Dialogue boost: mild"), "strong" => L.T("تقویت دیالوگ: قوی", "Dialogue boost: strong"), _ => L.T("تقویت دیالوگ خاموش", "Dialogue boost off") });
    }

    public void SetLoudnessMode(string mode)
    {
        LoudnessMode = mode is "standard" or "night" ? mode : "off";
        Osd?.Invoke("\uE767", LoudnessMode switch { "standard" => L.T("یکسان‌سازی بلندی صدا", "Loudness leveling"), "night" => L.T("حالت شب", "Night mode"), _ => L.T("یکسان‌سازی صدا خاموش", "Loudness leveling off") });
    }

    public void CycleDialogueBoost() => SetDialogueBoost(DialogueBoost switch { "off" => "mild", "mild" => "strong", _ => "off" });
    public void CycleLoudnessMode() => SetLoudnessMode(LoudnessMode switch { "off" => "standard", "standard" => "night", _ => "off" });

    /// <summary>The decoded source layout changed (new file or audio track): re-fit the dialogue chain.</summary>
    private void OnAudioLayout(string? layout)
    {
        if (string.IsNullOrEmpty(layout)) return; // unavailable between files
        bool refit = DialogueBoost != "off" && layout != _dialogueLayout;
        if (layout == _audioLayout && !refit) return;
        int channels = (int)(Mpv.GetLong("audio-params/channel-count") ?? 0);
        if (channels <= 0 && _layoutRetries < 6)
        {
            // the decoder is restarting (another track, a bitstream switched to decoded sound): the count comes a moment later
            _layoutRetries++;
            _ = _ui.BeginInvoke(async () => { await Task.Delay(300); OnAudioLayout(Mpv.GetString("audio-params/channels")); },
                System.Windows.Threading.DispatcherPriority.Background);
            return;
        }
        _layoutRetries = 0;
        _audioLayout = layout;
        _audioChannels = channels;
        Log.Info($"audio layout: {layout} ({_audioChannels} ch){(refit ? ", dialogue chain refitted" : "")}");
        OnPropertyChanged(nameof(DialogueState));
        if (refit) ApplyAudioFilters();
    }

    private string? DialogueFilter()
    {
        _dialogueLayout = _audioLayout;
        if (DialogueBoost == "off" || _audioChannels <= 0) return null;
        bool strong = DialogueBoost == "strong";
        string graph;
        if (_audioChannels == 2)
        {
            // Mid/side: shrink the side (wide music, ambience), then lift the centre where speech is.
            graph = strong
                ? $"stereotools=slev=0.5,dialoguenhance=enhance=2:voice=16,{StereoFold},{SpeechEq},volume=-3dB,{Limiter}"
                : $"stereotools=slev=0.7,dialoguenhance=enhance=1.5:voice=12,{StereoFold},volume=-3dB,{Limiter}";
        }
        else if (_audioChannels >= 3 && CentreLayouts.Contains(_audioLayout))
        {
            double front = strong ? 0.6 : 0.8, centre = strong ? 2.0 : 1.5, rest = strong ? 0.5 : 0.7;
            var sb = new StringBuilder("pan=").Append(_audioLayout);
            for (int c = 0; c < _audioChannels; c++)
            {
                double g = c < 2 ? front : c == 2 ? centre : rest;
                sb.Append(CultureInfo.InvariantCulture, $"|c{c}={g:0.##}*c{c}");
            }
            graph = sb + (strong ? $",{SpeechEq},volume=-2dB" : "") + "," + Limiter;
        }
        else
        {
            graph = strong
                ? $"highpass=f=120,equalizer=f=250:t=o:w=1.2:g=-4,equalizer=f=2600:t=o:w=1.6:g=7,equalizer=f=9000:t=o:w=1:g=-3,{Limiter}"
                : $"highpass=f=90,equalizer=f=250:t=o:w=1.2:g=-2,equalizer=f=2600:t=o:w=1.6:g=4,{Limiter}";
        }
        return "@dialogue:lavfi=[" + graph + "]";
    }

    /// <summary>loudnorm works at 192 kHz internally; resample once back to a device rate.</summary>
    private string? LoudnessFilter() => LoudnessMode switch
    {
        "standard" => "@loudness:lavfi=[acompressor=threshold=-20dB:ratio=2:attack=20:release=300:makeup=3dB,loudnorm=I=-16:LRA=7:TP=-1.5,aresample=48000]",
        "night" => "@loudness:lavfi=[acompressor=threshold=-30dB:ratio=6:attack=5:release=200:makeup=10dB,loudnorm=I=-17:LRA=3:TP=-2,aresample=48000]",
        _ => null,
    };

    internal static string LayoutName(string layout, int channels) => layout switch
    {
        "mono" => L.T("تک‌کاناله", "mono"),
        "stereo" => L.T("استریو", "stereo"),
        "5.1" or "5.1(side)" => L.T("۵٫۱", "5.1"),
        "7.1" or "7.1(wide)" or "7.1(wide-side)" => L.T("۷٫۱", "7.1"),
        _ => Fa.AlwaysDigits(channels.ToString(CultureInfo.InvariantCulture)) + L.T(" کاناله", "-channel"),
    };
}
