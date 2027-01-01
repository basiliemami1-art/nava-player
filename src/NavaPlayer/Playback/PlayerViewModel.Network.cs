using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Streams over flaky connections: say what went wrong in words (an expired download link is not "a
/// broken file"), try again when a server is only slow to answer, and when the connection drops in
/// the middle of a film, reconnect and carry on from the same moment instead of treating it as the end.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private bool _isReconnecting;

    private static readonly Regex HttpStatus = new(@"(?:HTTP error|Server returned|HTTP/\d(?:\.\d)?)\s*(?<code>[45]\d\d)", RegexOptions.CultureInvariant);

    private int? _lastHttpStatus;
    private DateTime _lastHttpAt;
    private DateTime _lastTimeoutAt;
    private DateTime _lastDropAt;
    private DateTime _lastCertAt;

    /// <summary>Where the current item was asked to start (a retry starts there too).</summary>
    private double? _pendingStart;
    /// <summary>The history entry the start point came from (checked against the file once it is open).</summary>
    private HistoryEntry? _resumeEntry;

    /// <summary>
    /// A resume point from history that does not fit the file that opened — another film sharing its
    /// name, or a point past its end: start from the beginning instead of jumping to the end.
    /// </summary>
    private void CheckResumePoint()
    {
        var entry = _resumeEntry;
        _resumeEntry = null;
        if (entry == null || _pendingStart is not double at || at <= 0 || Duration <= 0) return;
        if (HistoryService.SameLength(entry.Duration, Duration) && at < Duration - 10) return;
        Log.Info($"resume: {at:0}s from history does not fit this file ({Duration:0}s); starting from the beginning");
        Mpv.Command("seek", "0", "absolute");
        Mpv.SetFlag("pause", false); // a start past the end has already left mpv paused at the end (keep-open)
        Osd?.Invoke(Controls.Glyphs.History, L.T("این فایل با نسخه‌ای که قبلاً دیده بودید فرق دارد؛ از ابتدا پخش می‌شود", "This file differs from the version you watched before; playing from the start"));
    }
    private PlaylistItem? _openRetryItem;
    private int _openRetries;
    private int _reconnects;
    private DateTime _firstReconnectAt, _lastReconnectAt, _networkLoadedAt;
    private bool _announceReconnected;
    private DispatcherTimer? _reconnectTimer;

    private const int MaxOpenRetries = 2;
    private const int MaxReconnects = 5;

    /// <summary>Folder for mpv's on-disk stream cache (files are removed when playback closes).</summary>
    private static string StreamCacheDir
    {
        get
        {
            var dir = Path.Combine(AppPaths.CacheDir, "stream");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>Leftovers of a crashed session.</summary>
    private static void CleanStreamCache()
    {
        try
        {
            foreach (var f in Directory.EnumerateFiles(StreamCacheDir))
                try { File.Delete(f); } catch { /* in use by another instance */ }
        }
        catch { /* ignore */ }
    }

    /// <summary>
    /// Per-file options for network streams: the demuxer cache lives on disk, so it can hold far more
    /// than RAM would allow — minutes of read-ahead to ride out a slow patch, and a long back buffer so
    /// rewinding doesn't download again.
    /// </summary>
    private static void AddStreamCacheOptions(List<(string, string)> opts)
    {
        bool disk = SettingsService.Current.StreamDiskCache && CacheManager.CanUseDisk(CacheManager.Size(StreamCacheDir));
        opts.Add(("cache-on-disk", disk ? "yes" : "no"));
        opts.Add(("demuxer-max-bytes", Math.Clamp(SettingsService.Current.StreamMemoryMb, 32, 512) + "MiB"));
        opts.Add(("demuxer-max-back-bytes", "32MiB"));
        opts.Add(("cache-secs", "120"));
        opts.Add(("cache-pause-wait", "3"));
    }

    /// <summary>Runs on every mpv warning/error, before the log rate limit.</summary>
    private void WatchNetworkLog(string prefix, string text)
    {
        if (prefix is not ("curl" or "stream" or "ffmpeg" or "lavf" or "cplayer")) return;
        var m = HttpStatus.Match(text);
        if (m.Success)
        {
            _lastHttpStatus = int.Parse(m.Groups["code"].Value, CultureInfo.InvariantCulture);
            _lastHttpAt = DateTime.UtcNow;
        }
        if (text.Contains("certificate verification failed", StringComparison.OrdinalIgnoreCase) || text.Contains("certificate verify failed", StringComparison.OrdinalIgnoreCase))
            _lastCertAt = DateTime.UtcNow;
        if (text.Contains("Timeout was reached", StringComparison.Ordinal) || text.Contains("timed out", StringComparison.OrdinalIgnoreCase))
            _lastTimeoutAt = DateTime.UtcNow;
        if (text.StartsWith("transfer failed", StringComparison.Ordinal) || text.Contains("Failure when receiving data", StringComparison.Ordinal)
            || text.Contains("partial file", StringComparison.OrdinalIgnoreCase) || text.Contains("Connection reset", StringComparison.OrdinalIgnoreCase) || text.Contains("Couldn't connect", StringComparison.Ordinal))
            _lastDropAt = DateTime.UtcNow;
    }

    private static bool Recent(DateTime t, int seconds) => DateTime.UtcNow - t < TimeSpan.FromSeconds(seconds);

    private bool IsNetworkItem => _current != null && _current.Kind != MediaKind.File;

    /// <summary>A message that says what the server said, or null when there is nothing specific.</summary>
    private string? NetworkErrorText()
    {
        if (!IsNetworkItem) return null;
        if (_lastHttpStatus is { } code && Recent(_lastHttpAt, 20))
            return code switch
            {
                410 => L.T("این لینک منقضی شده است. لینک تازه را از سایت بگیرید و در نوا باز کنید؛ پخش از همان جایی که بودید ادامه پیدا می‌کند.", "This link has expired. Get a fresh link from the site and open it in Nava; playback continues where you were."),
                403 => L.T("سرور اجازهٔ دسترسی نداد (خطای ۴۰۳). معمولاً یعنی لینک منقضی شده است: لینک تازه را از سایت بگیرید؛ پخش از همان جا ادامه پیدا می‌کند.", "The server refused access (error 403). It usually means the link has expired: get a fresh link from the site; playback continues where you were."),
                404 => L.T("فایل روی سرور پیدا نشد (خطای ۴۰۴). ممکن است لینک اشتباه باشد یا فایل حذف شده باشد.", "The file wasn't found on the server (error 404). The link may be wrong or the file deleted."),
                401 => L.T("این لینک به ورود به حساب نیاز دارد (خطای ۴۰۱).", "This link needs you to sign in (error 401)."),
                429 => L.T("سرور موقتاً درخواست‌ها را محدود کرده است (خطای ۴۲۹). کمی بعد دوباره امتحان کنید.", "The server is limiting requests for now (error 429). Try again a little later."),
                >= 500 => L.T($"سرور با خطا پاسخ داد (خطای {Fa.Digits(code.ToString(CultureInfo.InvariantCulture))}). کمی بعد دوباره امتحان کنید.", $"The server replied with an error (error {Fa.Digits(code.ToString(CultureInfo.InvariantCulture))}). Try again a little later."),
                _ => null,
            };
        if (Recent(_lastCertAt, 20))
            return L.T("گواهی امنیتی این سرور معتبر نیست (منقضی یا خودامضا است، یا برنامه‌ای مثل فیلتر تبلیغات یا آنتی‌ویروس وسط اتصال قرار گرفته). نوا برای امنیت شما به چنین سروری وصل نمی‌شود.", "This server's security certificate isn't valid (expired or self-signed, or a program such as an ad filter or antivirus sits in the middle of the connection). For your safety Nava won't connect to such a server.");
        if (Recent(_lastTimeoutAt, 45))
            return L.T("سرور پاسخ نداد (مهلت اتصال تمام شد). اینترنت یا فیلترشکن را بررسی کنید و دوباره امتحان کنید.", "The server didn't respond (connection timed out). Check the internet or your VPN and try again.");
        return null;
    }

    /// <summary>
    /// Opening failed. A server that only timed out gets two more chances before we give up; true when
    /// a retry was scheduled (the caller then shows nothing yet).
    /// </summary>
    private bool TryRetryOpen()
    {
        var item = _current;
        if (item == null || !IsNetworkItem || !Recent(_lastTimeoutAt, 45) || Recent(_lastHttpAt, 20)) return false;
        if (_openRetryItem != item) { _openRetryItem = item; _openRetries = 0; }
        if (_openRetries >= MaxOpenRetries) return false;
        _openRetries++;
        double? resumeAt = _pendingStart;
        Log.Info($"network: open timed out, retry {_openRetries}/{MaxOpenRetries}");
        IsResolving = true;
        ResolvingText = L.T($"سرور دیر جواب داد؛ تلاش دوباره ({Fa.Digits(_openRetries.ToString(CultureInfo.InvariantCulture))} از {Fa.Digits(MaxOpenRetries.ToString(CultureInfo.InvariantCulture))})…", $"The server was slow to answer; retrying ({Fa.Digits(_openRetries.ToString(CultureInfo.InvariantCulture))} of {Fa.Digits(MaxOpenRetries.ToString(CultureInfo.InvariantCulture))})…");
        _ = RetryLaterAsync(item, TimeSpan.FromSeconds(2), resumeAt);
        return true;
    }

    private async Task RetryLaterAsync(PlaylistItem item, TimeSpan delay, double? startAt)
    {
        var original = _resolveCts;
        await Task.Delay(delay);
        if (_current != item || original != _resolveCts || original?.IsCancellationRequested == true) return;
        PlayItem(item, startAt);
    }

    /// <summary>
    /// End of a network stream long before its end: the connection gave out, not the film. Reconnect
    /// and continue from the same point (true = handled, don't treat it as the end).
    /// </summary>
    private bool TryReconnectAtEof()
    {
        var item = _current;
        if (item == null || !IsNetworkItem || !HasMedia) return false;
        bool premature = IsLive || (Duration > 0 && Position < Duration - 45);
        if (!premature) return false;
        // Without a logged failure only a clearly early end counts (some servers just close the socket).
        if (!IsLive && !Recent(_lastDropAt, 600) && !(Duration > 0 && Position < Duration - 120)) return false;
        if (TryTvBackup()) return true;
        return ScheduleReconnect(item, "end of stream at " + Position.ToString("0", CultureInfo.InvariantCulture) + "s");
    }

    private bool ScheduleReconnect(PlaylistItem item, string why)
    {
        // Tries are counted per interruption: a film that played on for a while after the last one starts afresh.
        bool playedOn = _networkLoadedAt > _lastReconnectAt && !Recent(_networkLoadedAt, 60);
        if (playedOn || !Recent(_firstReconnectAt, 600)) { _firstReconnectAt = DateTime.UtcNow; _reconnects = 0; }
        _lastReconnectAt = DateTime.UtcNow;
        if (_reconnects >= MaxReconnects)
        {
            Log.Warn("network: giving up reconnecting (" + why + ")");
            Osd?.Invoke(Controls.Glyphs.Warning, L.T("اتصال بارها قطع شد و برقرار نشد — اینترنت را بررسی کنید و دوباره پخش کنید.", "The connection kept dropping and couldn't be restored — check the internet and play again."));
            return false;
        }
        _reconnects++;
        int[] delays = { 2, 4, 8, 15, 30 };
        var delay = TimeSpan.FromSeconds(delays[Math.Min(_reconnects - 1, delays.Length - 1)]);
        double? at = IsLive ? null : Math.Max(0, Position - 2);
        Log.Warn($"network: {why}; reconnecting in {delay.TotalSeconds:0}s (attempt {_reconnects}) at {at?.ToString("0", CultureInfo.InvariantCulture) ?? "live"}");
        SaveProgress();
        IsReconnecting = true;
        ResolvingText = L.T("اتصال قطع شد؛ اتصال دوباره…", "Connection lost; reconnecting…");
        _reconnectTimer ??= new DispatcherTimer(DispatcherPriority.Background, _ui);
        _reconnectTimer.Stop();
        _reconnectTimer.Interval = delay;
        var from = _current; // another feed of the same station may have been tried last
        EventHandler? tick = null;
        tick = (_, _) =>
        {
            _reconnectTimer.Stop();
            _reconnectTimer.Tick -= tick;
            if (_current != from || !IsReconnecting) return;
            if (from != item) _automaticBackup = item;
            _announceReconnected = true;
            PlayItem(item, at);
        };
        _reconnectTimer.Tick += tick;
        _reconnectTimer.Start();
        return true;
    }

    private readonly StreamWatchdog _watchdog = new();

    /// <summary>A connection that stays open but sends nothing more: reopen the stream at the same moment.</summary>
    private bool WatchSilentStream(NetworkSample net)
    {
        if (_current is not { } item || !IsNetworkItem || !HasMedia || IsPaused || IsResolving || IsReconnecting || IsAtEnd || IsRecoveringVideo)
        {
            _watchdog.Reset();
            return false;
        }
        // Mid-seek mpv has no packet time, which counts as "nothing yet".
        if (!_watchdog.Sample(Environment.TickCount64, net.End ?? -1, net.Left, IsBuffering, IsSeeking, net.Idle)) return false;
        Log.Warn("network: the connection is open but silent");
        NoteTvDrop(openFailed: false);
        if (RetryNativeTv() || TryTvBackup() || ScheduleReconnect(item, "no data")) return true;
        _watchdog.Stop();
        return false;
    }

    private readonly StreamPace _pace = new();
    /// <summary>Sites whose single connections were too slow for their films (until Nava closes).</summary>
    private readonly HashSet<string> _slowHosts = new(StringComparer.OrdinalIgnoreCase);
    private ParallelDownload? _parallel;
    private PlaylistItem? _paceTried;
    public bool IsParallelDownload => _parallel != null;

    /// <summary>One connection delivers less than the film uses: carry on over several before the buffer is empty.</summary>
    private bool WatchSlowServer(NetworkSample net)
    {
        if (_current is not { Kind: MediaKind.Url, Channel: null, Resolved: null } item || item == _paceTried || _parallel != null || IsLive || Duration <= 0 ||
            !HasMedia || IsPaused || IsSeeking || IsResolving || IsReconnecting || IsAtEnd || IsRecoveringVideo ||
            !Uri.TryCreate(item.Source, UriKind.Absolute, out var address) || address.Scheme is not ("http" or "https") || IsPlaylistFile(address))
        {
            _pace.Reset();
            return false;
        }
        if (net.End is not double end || !_pace.Sample(Environment.TickCount64, end, net.Left, net.Speed, net.Idle)) return false;
        _pace.Reset();
        _paceTried = item;
        _ = ContinueInParallel(item, address);
        return false;
    }

    private async Task ContinueInParallel(PlaylistItem item, Uri address)
    {
        if (_resolveCts is not { } session || !await ParallelDownload.Possible(address, session.Token)) return;
        if (session != _resolveCts || session.IsCancellationRequested || _current != item || !HasMedia || IsReconnecting || IsAtEnd) return;
        if (IsPaused || IsSeeking) { _paceTried = null; return; } // look again once it plays
        _slowHosts.Add(address.Authority);
        Log.Info("network: one connection is slower than playback; continuing over several");
        _carryOver = new CarryOver(PersianOn, SubDelay, AudioDelay, Mpv.GetString("sid"));
        _reopenText = L.T("سرعت هر اتصال این سرور کم است؛ دریافت با چند اتصال هم‌زمان…", "This server is slow per connection; downloading over several at once…");
        PlayItem(item, Position);
    }

    private static bool IsPlaylistFile(Uri address) =>
        Path.GetExtension(address.AbsolutePath).ToLowerInvariant() is ".m3u8" or ".m3u" or ".mpd";

    /// <summary>An address on this computer that serves the link over several connections, or null to open the link itself.</summary>
    private async Task<string?> OpenParallel(PlaylistItem item, string target, CancellationToken stop)
    {
        if (item is not { Kind: MediaKind.Url, Channel: null, Resolved: null } || item.Headers is { Count: > 0 } ||
            !Uri.TryCreate(target, UriKind.Absolute, out var address) ||
            IsPlaylistFile(address) || !_slowHosts.Contains(address.Authority)) return null;
        _paceTried = item;
        var download = await ParallelDownload.Open(address, stop);
        if (stop.IsCancellationRequested) return null;
        if (download == null) _slowHosts.Remove(address.Authority);
        _parallel = download;
        return download?.Address;
    }

    /// <summary>The user opened something else or stopped: forget pending reconnects.</summary>
    private void CancelReconnect()
    {
        _reconnectTimer?.Stop();
        IsReconnecting = false;
    }

    private void OnFileLoadedNetwork()
    {
        IsReconnecting = false;
        _networkLoadedAt = DateTime.UtcNow;
        _openRetries = 0;
        if (_announceReconnected)
        {
            _announceReconnected = false;
            Osd?.Invoke(Controls.Glyphs.Globe, L.T("اتصال دوباره برقرار شد", "Reconnected"));
        }
    }
}
