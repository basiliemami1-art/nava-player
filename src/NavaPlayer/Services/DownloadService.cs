using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NavaPlayer.Services;

public enum DownloadKind { Best, Height, Mp4, Audio }

public enum DownloadState { Queued, Running, Done, Failed, Canceled }

/// <summary>What to download: best quality, a height limit, broadly compatible MP4, or audio only.</summary>
public sealed record DownloadOption(DownloadKind Kind, int Height = 0)
{
    public string Label => Kind switch
    {
        DownloadKind.Best => L.T("بیشترین کیفیت", "Best quality"),
        DownloadKind.Height => Fa.Digits(Height.ToString(CultureInfo.InvariantCulture)) + "p",
        DownloadKind.Mp4 => L.T("MP4 سازگار", "Compatible MP4"),
        _ => L.T("فقط صدا", "Audio only"),
    };
}

public sealed partial class DownloadJob : ObservableObject
{
    public string Url { get; init; } = "";
    public DownloadOption Option { get; init; } = new(DownloadKind.Best);
    /// <summary>Persian translation to save next to the file as ".fa.srt" (optional).</summary>
    public string? PersianSrt { get; init; }

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _status = L.T("در صف دانلود", "Queued");
    [ObservableProperty] private double _progress;
    [ObservableProperty] private DownloadState _state = DownloadState.Queued;
    [ObservableProperty] private string? _filePath;

    internal Process? Process;
    internal readonly List<string> Destinations = new();
    internal readonly StringBuilder Errors = new();
    internal int Parts = 1;
    internal bool CancelRequested;
    /// <summary>yt-dlp writes the final file name here once the file is in place.</summary>
    internal readonly string PathFile = Path.Combine(Path.GetTempPath(), "nava-dl-" + Guid.NewGuid().ToString("N") + ".txt");

    public bool IsActive => State is DownloadState.Queued or DownloadState.Running;
    public bool IsDone => State == DownloadState.Done;
    public bool IsFinished => !IsActive;
    public string ProgressText => Fa.Percent(Progress);

    partial void OnStateChanged(DownloadState value)
    {
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(IsDone));
        OnPropertyChanged(nameof(IsFinished));
    }

    partial void OnProgressChanged(double value) => OnPropertyChanged(nameof(ProgressText));
}

/// <summary>
/// Saves online videos with yt-dlp: the best video and audio streams are fetched separately and
/// merged by ffmpeg (as YouTube only serves up to 360p as a single file). Without ffmpeg the best
/// single-file version is downloaded instead.
/// </summary>
public static class DownloadService
{
    private const int MaxParallel = 2;
    private static readonly Regex ProgressRe = new(@"^\[nava\](?<pct>[\d.]+)%\|(?<speed>[^|]*)\|(?<eta>.*)$", RegexOptions.Compiled);

    public static ObservableCollection<DownloadJob> Jobs { get; } = new();

    /// <summary>A job finished (successfully or not) — raised on the UI thread.</summary>
    public static event Action<DownloadJob>? Finished;
    /// <summary>Progress or state of any job changed — for summary indicators.</summary>
    public static event Action? Changed;

    public static string Folder
    {
        get
        {
            var f = SettingsService.Current.DownloadFolder;
            if (string.IsNullOrWhiteSpace(f)) f = Path.Combine(KnownDownloadsFolder(), "Nava Player");
            Directory.CreateDirectory(f);
            return f;
        }
    }

    public static bool HasFfmpeg => YtDlpService.FindFfmpeg() != null;

    public static int ActiveCount => Jobs.Count(j => j.IsActive);

    /// <summary>Average progress of the running/queued downloads (0..1).</summary>
    public static double ActiveProgress
    {
        get
        {
            var active = Jobs.Where(j => j.IsActive).ToList();
            return active.Count == 0 ? 0 : active.Average(j => j.Progress);
        }
    }

    public static DownloadJob Enqueue(string url, string title, DownloadOption option, string? persianSrt = null)
    {
        var job = new DownloadJob { Url = url, Title = string.IsNullOrWhiteSpace(title) ? url : title, Option = option, PersianSrt = persianSrt };
        Jobs.Insert(0, job);
        Log.Info($"download queued: {option.Kind} {option.Height} {url}");
        Pump();
        Changed?.Invoke();
        return job;
    }

    public static void Cancel(DownloadJob job)
    {
        job.CancelRequested = true;
        if (job.State == DownloadState.Queued) { Finish(job, DownloadState.Canceled, L.T("لغو شد", "Canceled")); return; }
        try { job.Process?.Kill(true); } catch { /* already exited */ }
    }

    public static void Remove(DownloadJob job)
    {
        if (job.IsActive) Cancel(job);
        Jobs.Remove(job);
        Changed?.Invoke();
    }

    public static void ClearFinished()
    {
        foreach (var j in Jobs.Where(j => j.IsFinished).ToList()) Jobs.Remove(j);
        Changed?.Invoke();
    }

    public static void OpenFolder(string? selectFile = null)
    {
        try
        {
            if (selectFile != null && File.Exists(selectFile))
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{selectFile}\"") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(Folder) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("open download folder: " + ex.Message); }
    }

    // ------------------------------------------------------------------ running

    private static void Pump()
    {
        while (Jobs.Count(j => j.State == DownloadState.Running) < MaxParallel)
        {
            var next = Jobs.LastOrDefault(j => j.State == DownloadState.Queued);
            if (next == null) return;
            Start(next);
        }
    }

    private static void Start(DownloadJob job)
    {
        var ffmpeg = YtDlpService.FindFfmpeg();
        var args = BuildArgs(job, ffmpeg);
        YouTubeCookies.Lease? cookies = null;
        try
        {
            if (!YtDlpService.IsAvailable) YtDlpService.EnsureInstalled();
            var psi = YtDlpService.CreateStartInfo(args, withNetworkArgs: true, withCookies: YouTubeUrl.IsYouTube(job.Url), cookies: out cookies);
            var p = new Process { StartInfo = psi, EnableRaisingEvents = true };
            job.Process = p;
            job.State = DownloadState.Running;
            job.Status = L.T("در حال آماده‌سازی…", "Preparing…");
            var ui = Application.Current.Dispatcher;
            p.OutputDataReceived += (_, e) => { if (e.Data != null) ui.BeginInvoke(() => OnLine(job, e.Data)); };
            p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (job.Errors) job.Errors.AppendLine(e.Data); };
            p.Exited += (_, _) => { cookies?.Dispose(); ui.BeginInvoke(() => OnExited(job)); };
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
        }
        catch (Exception ex)
        {
            cookies?.Dispose();
            Log.Error("download start failed", ex);
            Finish(job, DownloadState.Failed, L.T("شروع دانلود ممکن نشد: ", "The download couldn't start: ") + ex.Message);
        }
    }

    private static List<string> BuildArgs(DownloadJob job, string? ffmpeg)
    {
        bool merge = ffmpeg != null;
        const string noSr = "[format_id!*=-sr]"; // skip YouTube's AI-upscaled copies
        string format;
        string? container = null;
        switch (job.Option.Kind)
        {
            case DownloadKind.Height:
                int h = job.Option.Height;
                format = merge ? $"bv*[height<={h}]{noSr}+ba/b[height<={h}]" : $"b[height<={h}]/b";
                container = "mkv";
                break;
            case DownloadKind.Mp4:
                // H.264 + AAC plays on phones, TVs and old players alike.
                format = merge ? $"bv*[vcodec^=avc1]{noSr}+ba[ext=m4a]/b[ext=mp4]/bv*{noSr}+ba/b" : "b[ext=mp4]/b";
                container = "mp4";
                break;
            case DownloadKind.Audio:
                format = "ba[ext=m4a]/ba/b";
                break;
            default:
                format = merge ? $"bv*{noSr}+ba/b" : "b";
                container = "mkv"; // holds any codec mix (AV1/VP9 + Opus) without re-encoding
                break;
        }
        job.Parts = merge && format.Contains('+') ? 2 : 1;

        var args = new List<string>
        {
            "-f", format,
            "--no-playlist", "--newline", "--progress", "--no-mtime", "--windows-filenames",
            "--concurrent-fragments", "4",
            "--progress-template", "download:[nava]%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
            // (--print would switch yt-dlp to quiet mode and hide the stage lines parsed below)
            "--print-to-file", "after_move:%(filepath)s", job.PathFile,
            "-P", Folder,
            "-o", "%(title).120B [%(id)s].%(ext)s",
        };
        if (merge)
        {
            args.Add("--ffmpeg-location");
            args.Add(ffmpeg!);
            if (container != null) { args.Add("--merge-output-format"); args.Add(container); }
            args.Add("--embed-metadata");
            if (container == "mkv") args.Add("--embed-chapters");
        }
        args.Add(job.Url);
        return args;
    }

    private static void OnLine(DownloadJob job, string line)
    {
        line = line.Trim();
        if (job.State != DownloadState.Running) return;
        var m = ProgressRe.Match(line);
        if (m.Success)
        {
            double pct = double.TryParse(m.Groups["pct"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v / 100 : 0;
            int part = Math.Clamp(job.Destinations.Count - 1, 0, job.Parts - 1);
            job.Progress = Math.Clamp((part + pct) / job.Parts, 0, 1);
            var what = job.Parts > 1 ? (part == 0 ? L.T("تصویر", "Video") : L.T("صدا", "Audio")) + " " : "";
            var speed = m.Groups["speed"].Value.Trim();
            var eta = m.Groups["eta"].Value.Trim();
            job.Status = what + Fa.Percent(pct)
                         + (speed.Length > 0 && !speed.Contains("Unknown") ? " · " + Fa.Digits(speed.Replace("MiB/s", L.T(" مگابایت/ثانیه", " MB/s")).Replace("KiB/s", L.T(" کیلوبایت/ثانیه", " KB/s"))) : "")
                         + (eta.Length > 0 && !eta.Contains("Unknown") ? " · " + Fa.Digits(eta) + L.T(" مانده", " left") : "");
            Changed?.Invoke();
            return;
        }
        if (line.StartsWith("[download] Destination:", StringComparison.Ordinal))
        {
            job.Destinations.Add(line["[download] Destination:".Length..].Trim());
        }
        else if (line.StartsWith("[download]", StringComparison.Ordinal) && line.Contains("has already been downloaded"))
        {
            job.Progress = 1;
            job.Status = L.T("قبلاً دانلود شده است", "Already downloaded");
        }
        else if (line.StartsWith("[Merger]", StringComparison.Ordinal) || line.StartsWith("[VideoRemuxer]", StringComparison.Ordinal))
        {
            job.Progress = Math.Max(job.Progress, 0.99);
            job.Status = L.T("یکی کردن تصویر و صدا…", "Merging video and audio…");
        }
        else if (line.StartsWith("[Metadata]", StringComparison.Ordinal) || line.StartsWith("[EmbedThumbnail]", StringComparison.Ordinal))
        {
            job.Status = L.T("افزودن مشخصات فایل…", "Adding file details…");
        }
    }

    private static void OnExited(DownloadJob job)
    {
        int code;
        try { code = job.Process?.ExitCode ?? -1; } catch { code = -1; }
        try { job.Process?.WaitForExit(); } catch { /* disposed */ } // lets the last output lines arrive
        job.Process?.Dispose();
        job.Process = null;
        try
        {
            if (File.Exists(job.PathFile))
            {
                job.FilePath = File.ReadAllLines(job.PathFile, Encoding.UTF8).LastOrDefault(l => l.Trim().Length > 0)?.Trim();
                File.Delete(job.PathFile);
            }
        }
        catch (Exception ex) { Log.Warn("download path file: " + ex.Message); }
        if (job.CancelRequested)
        {
            CleanupPartial(job);
            Finish(job, DownloadState.Canceled, L.T("لغو شد", "Canceled"));
        }
        else if (code == 0 && job.FilePath != null && File.Exists(job.FilePath))
        {
            SavePersianSubtitle(job);
            var size = new FileInfo(job.FilePath).Length;
            job.Progress = 1;
            Finish(job, DownloadState.Done, L.T("دانلود شد · ", "Downloaded · ") + Fa.Size(size) + (job.PersianSrt != null ? L.T(" · با زیرنویس فارسی", " · with translated subtitles") : ""));
        }
        else
        {
            string err;
            lock (job.Errors) err = job.Errors.ToString();
            Log.Warn($"download failed ({code}): {err.Trim()}");
            Finish(job, DownloadState.Failed, YtDlpService.FriendlyError(err.Length > 0 ? err : L.T("دانلود کامل نشد.", "The download didn't finish.")));
        }
        Pump();
    }

    private static void Finish(DownloadJob job, DownloadState state, string status)
    {
        job.State = state;
        job.Status = status;
        Changed?.Invoke();
        Finished?.Invoke(job);
    }

    /// <summary>"Movie [id].mkv" gets "Movie [id].fa.srt" (the target language's code): players (and Nava) pick it up automatically.</summary>
    private static void SavePersianSubtitle(DownloadJob job)
    {
        if (job.PersianSrt == null || job.FilePath == null || job.Option.Kind == DownloadKind.Audio) return;
        try
        {
            var srt = Path.Combine(Path.GetDirectoryName(job.FilePath)!, Path.GetFileNameWithoutExtension(job.FilePath) + "." + TargetLanguage.Current.Short + ".srt");
            File.WriteAllText(srt, job.PersianSrt, new UTF8Encoding(true));
        }
        catch (Exception ex) { Log.Warn("saving Persian subtitle next to download failed: " + ex.Message); }
    }

    private static void CleanupPartial(DownloadJob job)
    {
        foreach (var d in job.Destinations)
        {
            foreach (var f in new[] { d, d + ".part", d + ".ytdl" })
            {
                try { if (File.Exists(f)) File.Delete(f); } catch { /* in use */ }
            }
        }
    }

    // ------------------------------------------------------------------ folders

    private static string KnownDownloadsFolder()
    {
        try
        {
            var id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            if (SHGetKnownFolderPath(ref id, 0, IntPtr.Zero, out var p) == 0)
            {
                try { return Marshal.PtrToStringUni(p)!; }
                finally { Marshal.FreeCoTaskMem(p); }
            }
        }
        catch { /* fall back */ }
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid id, uint flags, IntPtr token, out IntPtr path);
}
