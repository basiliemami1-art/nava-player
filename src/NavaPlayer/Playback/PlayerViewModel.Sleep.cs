using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Sleep timer: "after this episode" or after N minutes the sound fades out over ~20 s, playback
/// pauses, and — if the viewer chose so — the screen turns off or the PC goes to sleep.
/// The fade uses mpv's volume-gain, so the saved volume is never touched.
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>Minutes chosen (0 = off, -1 = end of the current item).</summary>
    [ObservableProperty] private int _sleepMinutes;
    /// <summary>"۲۴:۱۰" / "پایان این قسمت" while active, empty when off.</summary>
    [ObservableProperty] private string _sleepText = "";

    public bool SleepActive => SleepMinutes != 0;

    private DateTime _sleepAt;
    private DispatcherTimer? _sleepTimer;
    private bool _sleepWarned;
    private bool _fading;

    private const double FadeSeconds = 20;

    public static readonly int[] SleepPresets = { 15, 30, 45, 60, 90, 120 };

    /// <summary>0 = off, -1 = when the current item ends, otherwise minutes from now.</summary>
    public void SetSleepTimer(int minutes)
    {
        CancelFade();
        SleepMinutes = minutes;
        _sleepWarned = false;
        if (minutes > 0) _sleepAt = DateTime.UtcNow.AddMinutes(minutes);
        if (minutes == 0) { _sleepTimer?.Stop(); SleepText = ""; Osd?.Invoke(Controls.Glyphs.Moon, L.T("تایمر خواب خاموش شد", "Sleep timer off")); return; }
        _sleepTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => OnSleepTick(), _ui);
        _sleepTimer.Start();
        OnSleepTick();
        Osd?.Invoke(Controls.Glyphs.Moon, minutes < 0
            ? L.T("تایمر خواب: پخش در پایان همین قسمت متوقف می‌شود", "Sleep timer: playback stops at the end of this episode")
            : L.T($"تایمر خواب: پخش {Fa.Num(minutes)} دقیقهٔ دیگر متوقف می‌شود", $"Sleep timer: playback stops in {Fa.Num(minutes)} minutes"));
        Log.Info($"sleep timer: {(minutes < 0 ? "end of item" : minutes + " min")}, then {SettingsService.Current.SleepAction}");
    }

    /// <summary>Key T: off → end of item → 15 → 30 → … → 120 → off; while fading, +15 minutes.</summary>
    public void CycleSleepTimer()
    {
        if (_fading) { SetSleepTimer(15); return; }
        int next = SleepMinutes switch
        {
            0 => -1,
            -1 => SleepPresets[0],
            _ => SleepPresets.FirstOrDefault(p => p > SleepMinutes),
        };
        SetSleepTimer(next);
    }

    partial void OnSleepMinutesChanged(int value) => OnPropertyChanged(nameof(SleepActive));

    private void OnSleepTick()
    {
        if (SleepMinutes == 0) return;
        double left;
        if (SleepMinutes < 0)
        {
            // the end of the current item: fade over its last seconds (not for live streams)
            left = HasMedia && Duration > 0 && !IsLive ? Duration - Position : double.MaxValue;
            SleepText = L.T("پایان این قسمت", "End of this episode");
        }
        else
        {
            left = (_sleepAt - DateTime.UtcNow).TotalSeconds;
            // minutes until the last one: the label lives in the overlay, whose every change is a redraw
            SleepText = left > 60 ? Fa.Num(Math.Ceiling(left / 60)) + L.T(" دقیقه", " min") : Fa.Time(Math.Max(0, left));
        }

        if (!_sleepWarned && left <= 60 && left > FadeSeconds && HasMedia && !IsPaused)
        {
            _sleepWarned = true;
            Osd?.Invoke(Controls.Glyphs.Moon, L.T("پخش تا یک دقیقهٔ دیگر متوقف می‌شود · برای ۱۵ دقیقه ادامه، T را بزنید", "Playback stops in a minute · press T for 15 more minutes"));
        }

        if (left <= FadeSeconds && HasMedia && !IsPaused)
        {
            // fade: 0 dB → −40 dB over the last FadeSeconds
            _fading = true;
            double gain = -40 * (1 - Math.Clamp(left / FadeSeconds, 0, 1));
            Mpv.SetString("volume-gain", gain.ToString("0.#", CultureInfo.InvariantCulture));
        }
        if (left <= 0 && SleepMinutes > 0) FireSleep();
    }

    /// <summary>End of the current item in "end of item" mode (called from OnEof instead of playing the next one).</summary>
    private bool SleepAtEndOfItem()
    {
        if (SleepMinutes != -1) return false;
        FireSleep();
        return true;
    }

    private void FireSleep()
    {
        _sleepTimer?.Stop();
        SleepMinutes = 0;
        SleepText = "";
        if (HasMedia && !IsPaused) Mpv.SetFlag("pause", true);
        CancelFade();
        SaveProgress();
        var action = SettingsService.Current.SleepAction;
        Log.Info("sleep timer fired: " + action);
        Osd?.Invoke(Controls.Glyphs.Moon, L.T("تایمر خواب: پخش متوقف شد", "Sleep timer: playback stopped"));
        switch (action)
        {
            case "display":
                // HDMI TVs usually go to standby when the signal stops
                _ui.BeginInvoke(() => PostMessage(new IntPtr(0xFFFF), 0x0112, new IntPtr(0xF170), new IntPtr(2)), DispatcherPriority.Background);
                break;
            case "sleep":
                _ui.BeginInvoke(async () => { await Task.Delay(1500); SetSuspendState(false, false, false); }, DispatcherPriority.Background);
                break;
        }
    }

    private void CancelFade()
    {
        if (!_fading) return;
        _fading = false;
        Mpv.SetString("volume-gain", "0");
    }

    public void SetSleepAction(string action)
    {
        SettingsService.Current.SleepAction = action;
        SettingsService.Save(notify: false);
    }

    [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    [DllImport("powrprof.dll", SetLastError = true)] private static extern bool SetSuspendState(bool hibernate, bool forceCritical, bool disableWakeEvent);
}
