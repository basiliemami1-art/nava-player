using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Controls;
using NavaPlayer.Services;
using static NavaPlayer.Interop.MpvNative;

namespace NavaPlayer.Playback;

/// <summary>
/// Recording of live TV. The packets already coming in for the picture are written to a file as they are (mpv's
/// <c>stream-record</c>): no loss of quality, and no second connection, which many TV accounts forbid. After a break in the
/// connection the recording goes on in a new part, because a file that was closed can't be continued. It ends by itself,
/// saved, before the drive is full.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private bool _isRecording;
    [ObservableProperty] private string _recordingStatusText = "";
    [ObservableProperty] private string? _lastRecordingPath;

    /// <summary>Always left free on the drive.</summary>
    internal const long DvrReserve = 500_000_000;
    private const long DvrLowSpace = 2_000_000_000;
    /// <summary>A stand-in for the free space of the drive (checks).</summary>
    internal static Func<string, long?>? TestFreeSpace;

    private enum DvrMode { Stream, Background }

    private readonly Stopwatch _dvrTime = new();
    private readonly List<string> _dvrParts = new();
    private DispatcherTimer? _dvrTimer;
    private PlaylistItem? _dvrItem;
    private string _dvrBase = "";
    private DvrMode _dvrMode;
    private bool _dvrWaiting, _dvrLowSpace;
    private string _dvrExtension = ".ts";
    private long _dvrPartSince;
    private int _dvrTries;
    private CancellationTokenSource? _dvrBgCts;

    public bool CanRecordLive => HasMedia && (IsLive || IsChannelMode);

    internal IReadOnlyList<string> RecordingParts => _dvrParts;

    public void ToggleLiveRecording()
    {
        if (IsRecording) StopLiveRecording();
        else StartLiveRecording();
    }

    public void StartLiveRecording()
    {
        if (IsRecording) return;
        if (!CanRecordLive || _current is not { } item)
        {
            Osd?.Invoke(Glyphs.Record, HasMedia
                ? L.T("ضبط برای پخش زنده است؛ برای فیلم از «ذخیرهٔ بخشی از فیلم» استفاده کنید", "Recording is for live channels. For a film, use “Save a clip”")
                : L.T("اول یک شبکه را پخش کنید", "Play a channel first"));
            return;
        }
        if (item.Resolved?.AudioUrl != null)
        {
            // picture and sound come as two streams, and only one of them would be written
            Osd?.Invoke(Glyphs.Warning, L.T("این پخش زنده را نمی‌شود ضبط کرد", "This live stream can't be recorded"));
            return;
        }
        string dir;
        try { dir = AppPaths.RecordingsDir; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Osd?.Invoke(Glyphs.Warning, L.T("پوشهٔ ضبط ساخته نشد", "The recordings folder couldn't be created"));
            return;
        }
        if (FreeSpace(dir) is { } free && free < DvrReserve + 100_000_000)
        {
            Osd?.Invoke(Glyphs.Warning, L.T("ضبط شروع نشد؛ روی درایو فقط این‌قدر جا مانده: ", "Recording didn't start. Space left on the drive: ") + Fa.Size(free));
            return;
        }

        var name = SafeName(item.Channel?.Name ?? Title, 36);
        if (item.Channel is { } ch && EpgService.NowNext(ch, DateTime.Now).Now is { } now && !string.IsNullOrWhiteSpace(now.Title)) name += "_" + SafeName(now.Title, 28);
        _dvrBase = Path.Combine(dir, name + "_" + DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture));
        _dvrItem = item;
        _dvrParts.Clear();
        _dvrMode = DvrMode.Stream;
        _dvrExtension = ".ts";
        _dvrWaiting = _dvrLowSpace = false;
        _dvrTries = 0;
        _dvrTime.Restart();
        IsRecording = true;
        BeginRecordingPart();
        _dvrTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => WatchRecording(), _ui);
        _dvrTimer.Start();
        UpdateKeepAwake();
        Log.Info("dvr: recording started");
        Osd?.Invoke(Glyphs.Record, L.T("ضبط شروع شد", "Recording"));
        WatchRecording();
    }

    /// <summary>Opens the next file: the first one, or a new part after a break.</summary>
    private void BeginRecordingPart()
    {
        int part = _dvrParts.Count + 1;
        var file = _dvrBase + (part > 1 ? "_part" + part.ToString(System.Globalization.CultureInfo.InvariantCulture) : "") + _dvrExtension;
        _dvrParts.Add(file);
        _dvrPartSince = Environment.TickCount64;
        _dvrWaiting = false;
        if (!_dvrTime.IsRunning) _dvrTime.Start();
        if (_dvrMode == DvrMode.Stream) { Mpv.SetString("stream-record", file); return; }

        var cts = _dvrBgCts = new CancellationTokenSource();
        var item = _dvrItem!;
        var (url, headers) = item.Readable;
        _ = Task.Run(() => RecordInBackground(url, file, item.Channel?.UserAgent, item.Channel?.Referer, headers, cts.Token))
            .ContinueWith(_ => _ui.BeginInvoke(() => { if (_dvrBgCts == cts && !cts.IsCancellationRequested) OnBackgroundPartEnded(file); }), TaskScheduler.Default);
    }

    /// <summary>The second connection ended by itself: once more, with growing pauses, and an honest end when it never brings anything.</summary>
    private void OnBackgroundPartEnded(string file)
    {
        _dvrBgCts = null;
        if (!IsRecording) return;
        if (Size(file) > 0) _dvrTries = 0;
        else { _dvrParts.Remove(file); TryDelete(file); }
        if (++_dvrTries > MaxReconnects) { StopLiveRecording(); return; }
        _dvrWaiting = true;
        _dvrTime.Stop();
        var item = _dvrItem;
        var wait = new DispatcherTimer(DispatcherPriority.Background, _ui) { Interval = TimeSpan.FromSeconds(Math.Min(30, 2 << Math.Min(4, _dvrTries - 1))) };
        wait.Tick += (_, _) => { wait.Stop(); if (IsRecording && _dvrWaiting && _dvrItem == item && _dvrBgCts == null) BeginRecordingPart(); };
        wait.Start();
    }

    /// <summary>The stream is opened again: a reconnect (or another feed) of the recorded channel goes on recording; anything else ends it.</summary>
    private void OnOpeningWhileRecording(PlaylistItem next)
    {
        if (!IsRecording) return;
        bool same = next == _dvrItem || next.Channel is { } a && _dvrItem?.Channel is { } b && (a.Url == b.Url || SameStation(b, a));
        if (!same) { StopLiveRecording(); return; }
        _dvrItem = next;
        if (_dvrMode == DvrMode.Background) return; // has its own connection
        Mpv.SetString("stream-record", ""); // closes this part; left on, the new stream would overwrite it
        DropEmptyPart();
        _dvrWaiting = true;
        _dvrTime.Stop();
        ShowRecordingStatus();
    }

    /// <summary>The channel plays again.</summary>
    private void ResumeRecording()
    {
        if (!IsRecording || !_dvrWaiting || _dvrMode != DvrMode.Stream || _current != _dvrItem) return;
        BeginRecordingPart();
        Log.Info($"dvr: goes on in part {_dvrParts.Count}");
    }

    private void DropEmptyPart()
    {
        if (_dvrParts.Count == 0 || Size(_dvrParts[^1]) > 0) return;
        TryDelete(_dvrParts[^1]);
        _dvrParts.RemoveAt(_dvrParts.Count - 1);
    }

    public void StopLiveRecording(bool announce = true)
    {
        if (!IsRecording) return;
        _dvrTimer?.Stop();
        _dvrTime.Stop();
        if (_dvrMode == DvrMode.Stream && !_dvrWaiting) Mpv.SetString("stream-record", "");
        _dvrBgCts?.Cancel();
        _dvrBgCts = null;
        _dvrWaiting = false;
        IsRecording = false;
        RecordingStatusText = "";
        _dvrItem = null;
        if (_dvrMode == DvrMode.Stream) DropEmptyPart();
        var saved = _dvrParts.Where(p => Size(p) > 0).ToList();
        if (saved.Count > 0) LastRecordingPath = saved[^1];
        UpdateKeepAwake();
        Log.Info($"dvr: recording stopped, {saved.Count} part(s)");
        if (!announce) return;
        if (saved.Count == 0) Osd?.Invoke(Glyphs.Warning, L.T("چیزی ضبط نشد؛ این پخش داده‌ای برای ضبط نداد", "Nothing was recorded. The stream gave no data to save"));
        else Osd?.Invoke(Glyphs.Record, saved.Count == 1
            ? L.T("ضبط ذخیره شد", "Recording saved") + L.Sep + Fa.Size(Size(saved[0]))
            : L.T($"ضبط در {Fa.Num(saved.Count)} بخش ذخیره شد", $"Recording saved in {saved.Count} parts") + L.Sep + Fa.Size(saved.Sum(Size)));
    }

    public void OpenRecordingsFolder()
    {
        try
        {
            if (LastRecordingPath != null && File.Exists(LastRecordingPath)) Process.Start("explorer.exe", "/select,\"" + LastRecordingPath + "\"");
            else Process.Start(new ProcessStartInfo("explorer.exe", "\"" + AppPaths.RecordingsDir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Warn("open recordings folder: " + ex.GetType().Name); }
    }

    /// <summary>Once a second: is data arriving, is there still room, and what the chip says.</summary>
    private void WatchRecording()
    {
        if (!IsRecording) return;
        if (_dvrMode == DvrMode.Stream && !_dvrWaiting && !IsPaused && !IsBuffering && Size(_dvrParts[^1]) == 0 && Environment.TickCount64 - _dvrPartSince > 12_000)
        {
            // nothing written: this stream doesn't fit into the file format; the other one, then a connection of its own
            Mpv.SetString("stream-record", "");
            DropEmptyPart();
            if (_dvrExtension == ".ts") _dvrExtension = ".mkv";
            else _dvrMode = DvrMode.Background;
            Log.Info("dvr: no data yet, trying " + (_dvrMode == DvrMode.Stream ? _dvrExtension : "a second connection"));
            BeginRecordingPart();
        }
        if (FreeSpace(Path.GetDirectoryName(_dvrBase)!) is { } free)
        {
            if (free < DvrReserve)
            {
                StopLiveRecording(announce: false);
                Osd?.Invoke(Glyphs.Warning, L.T("درایو تقریباً پر است؛ ضبط پایان یافت و ذخیره شد", "The drive is almost full. The recording was ended and saved"));
                return;
            }
            double rate = RecordedBytes / Math.Max(5, _dvrTime.Elapsed.TotalSeconds);
            double minutes = rate > 1000 ? (free - DvrReserve) / rate / 60 : double.MaxValue;
            if (!_dvrLowSpace && (free < DvrLowSpace || _dvrTime.Elapsed.TotalSeconds > 20 && minutes < 15))
            {
                _dvrLowSpace = true;
                Osd?.Invoke(Glyphs.Warning, L.T("جای درایو رو به پایان است: ", "The drive is running out of space: ") + (minutes < 600
                    ? L.T($"حدود {Fa.Num(Math.Max(1, Math.Floor(minutes)))} دقیقهٔ دیگر ضبط می‌شود", $"room for about {Math.Max(1, Math.Floor(minutes)):0} more minutes")
                    : Fa.Size(free)));
            }
        }
        ShowRecordingStatus();
    }

    private long RecordedBytes => _dvrParts.Sum(Size);

    private void ShowRecordingStatus()
    {
        var clock = Fa.Time(_dvrTime.Elapsed.TotalSeconds, _dvrTime.Elapsed.TotalHours >= 1);
        long bytes = RecordedBytes;
        RecordingStatusText = clock
            + (bytes > 1024 ? L.Sep + Fa.Size(bytes) : "")
            + (_dvrWaiting ? L.Sep + L.T("منتظر برگشتن پخش", "waiting for the channel") : _dvrLowSpace ? L.Sep + L.T("جای کم", "low space") : "");
    }

    private static long Size(string file)
    {
        try { return new FileInfo(file) is { Exists: true } f ? f.Length : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static long? FreeSpace(string folder) =>
        TestFreeSpace != null ? TestFreeSpace(folder) : GetDiskFreeSpaceEx(folder, out var free, out _, out _) ? (long)Math.Min(free, long.MaxValue) : null;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetDiskFreeSpaceExW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetDiskFreeSpaceEx(string folder, out ulong free, out ulong total, out ulong allFree);

    private static unsafe void RecordInBackground(string url, string output, string? agent, string? referer, IReadOnlyDictionary<string, string>? headers, CancellationToken ct)
    {
        var h = mpv_create();
        if (h == IntPtr.Zero) return;
        try
        {
            void O(string k, string v)
            {
                var n = AllocUtf8(k); var d = AllocUtf8(v);
                try { mpv_set_option_string(h, (byte*)n, (byte*)d); }
                finally { Marshal.FreeHGlobal(n); Marshal.FreeHGlobal(d); }
            }
            O("config", "no"); O("terminal", "no"); O("idle", "no"); O("ytdl", "no");
            O("vo", "null"); O("ao", "null");
            O("stream-record", output);
            ClipExporter.ApplyHeaders(O, url, headers);
            if (!string.IsNullOrEmpty(agent)) O("user-agent", agent);
            if (!string.IsNullOrEmpty(referer)) O("referrer", referer);
            if (mpv_initialize(h) < 0) return;

            var args = new[] { AllocUtf8("loadfile"), AllocUtf8(url), IntPtr.Zero };
            try { fixed (IntPtr* p = args) mpv_command(h, p); }
            finally { foreach (var a in args) if (a != IntPtr.Zero) Marshal.FreeHGlobal(a); }

            while (!ct.IsCancellationRequested)
                if (mpv_wait_event(h, 0.4)->EventId is EventId.Shutdown or EventId.EndFile) break;
        }
        finally { mpv_terminate_destroy(h); }
    }

    private static readonly HashSet<char> BadNameChars = new(Path.GetInvalidFileNameChars());

    private static string SafeName(string? raw, int length)
    {
        var s = new string((raw ?? "").Trim().Select(c => BadNameChars.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray());
        if (s.Length > length) s = s[..(char.IsHighSurrogate(s[length - 1]) ? length - 1 : length)];
        s = s.Trim('_', '.');
        return s.Length > 0 ? s : "Live";
    }
}
