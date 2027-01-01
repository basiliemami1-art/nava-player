using System.IO;
using System.Windows;
using System.Windows.Shell;

namespace NavaPlayer.Services;

/// <summary>Taskbar / Start jump list: quick tasks plus the most recently played items.</summary>
public static class JumpListService
{
    public const string OpenUrlSwitch = "--open-url";
    public const string YouTubeSwitch = "--youtube";
    public const string OpenFileSwitch = "--open-file";

    private static System.Windows.Threading.DispatcherTimer? _timer;
    private static string _applied = "";

    /// <summary>
    /// Updates the list a few seconds after the last call. Every started video and every TV channel
    /// asks for it; handing the shell a new list each time is wasted work, and doing it many times in
    /// quick succession has crashed inside the shell's own code (an access violation, which .NET cannot
    /// catch). So calls are gathered, and a list that would come out the same is not sent at all.
    /// </summary>
    public static void UpdateSoon()
    {
        if (Application.Current == null) return;
        if (_timer == null)
        {
            _timer = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromSeconds(6) };
            _timer.Tick += (_, _) => { _timer!.Stop(); Update(); };
        }
        _timer.Stop();
        _timer.Start();
    }

    public static void Update()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null || Application.Current == null) return;
            // what the list would hold: nothing is sent when that has not changed
            var recent = SettingsService.Current.ShowRecentFilesOnTaskbar
                ? HistoryService.Items.Where(h => h.Kind == "file" && Path.IsPathFullyQualified(h.Source)
                    && FileProbe.NetworkPlace(h.Source) == null && File.Exists(h.Source)).Take(8).ToArray() // a drive that is switched off would hold the interface
                : Array.Empty<HistoryEntry>();
            var signature = L.Code + "|" + string.Join(";;", recent.Select(h => h.Title + "|" + h.Source));
            if (signature == _applied) return;
            var list = new JumpList { ShowRecentCategory = false, ShowFrequentCategory = false };

            JumpTask Task(string title, string args, string description) => new()
            {
                Title = title,
                Description = description,
                Arguments = args,
                ApplicationPath = exe,
                IconResourcePath = exe,
            };
            list.JumpItems.Add(Task(L.T("باز کردن فایل…", "Open file…"), OpenFileSwitch, L.T("انتخاب فایل ویدیو یا صدا", "Choose a video or audio file")));
            list.JumpItems.Add(Task(L.T("پخش لینک آنلاین…", "Play an online link…"), OpenUrlSwitch, L.T("یوتیوب، آپارات، اینستاگرام و هر لینک ویدیو", "YouTube, Aparat, Instagram and any video link")));
            list.JumpItems.Add(Task(L.T("یوتیوب", "YouTube"), YouTubeSwitch, L.T("یوتیوب با زیرنویس فارسی", "YouTube with translated subtitles")));

            foreach (var h in recent)
            {
                var title = h.Title.Length > 60 ? h.Title[..57] + "…" : h.Title;
                list.JumpItems.Add(new JumpTask
                {
                    Title = string.IsNullOrWhiteSpace(title) ? Path.GetFileName(h.Source) : title,
                    Description = h.Source,
                    Arguments = "\"" + h.Source + "\"",
                    ApplicationPath = exe,
                    IconResourcePath = exe,
                    CustomCategory = L.T("اخیراً پخش‌شده", "Recently played"),
                });
            }
            JumpList.SetJumpList(Application.Current, list); // this also hands the list to the shell: no second Apply
            _applied = signature;
        }
        catch (Exception ex) { Log.Warn("jump list update failed: " + ex.Message); }
    }
}
