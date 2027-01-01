using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    public static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mkv", ".mp4", ".m4v", ".avi", ".mov", ".wmv", ".webm", ".flv", ".ts", ".m2ts", ".mts", ".mpg", ".mpeg", ".vvc", ".266",
        ".vob", ".3gp", ".3g2", ".ogv", ".divx", ".xvid", ".rm", ".rmvb", ".asf", ".f4v", ".hevc", ".h264", ".y4m",
        ".mp3", ".flac", ".m4a", ".aac", ".ogg", ".oga", ".opus", ".wav", ".wma", ".ape", ".alac", ".aiff", ".aif",
        ".mka", ".ac3", ".dts", ".eac3", ".wv", ".tta", ".mpc", ".mid", ".midi", ".amr",
        ".m3u", ".m3u8", ".pls", ".iso", ".mxf", ".dv", ".nut", ".gif",
    };

    public static readonly HashSet<string> SubtitleExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".srt", ".ass", ".ssa", ".vtt", ".sub", ".idx", ".sup", ".smi", ".txt", ".json3",
    };

    private PlaylistItem? _current;
    private CancellationTokenSource? _resolveCts;
    private readonly Random _rng = new();

    public RangeObservableCollection<PlaylistItem> Playlist { get; } = new();

    public PlaylistItem? Current => _current;

    [ObservableProperty] private bool _shuffle;
    [ObservableProperty] private bool _loopPlaylist;
    [ObservableProperty] private bool _repeatOne;

    public string RepeatGlyph => RepeatOne ? "" : "";

    partial void OnRepeatOneChanged(bool value)
    {
        Mpv.SetString("loop-file", value ? "inf" : "no");
        OnPropertyChanged(nameof(RepeatGlyph));
    }

    partial void OnLoopPlaylistChanged(bool value)
    {
        SettingsService.Current.LoopPlaylist = value;
        SettingsService.Save(notify: false);
    }

    [RelayCommand]
    public void CycleRepeat()
    {
        // off → playlist → one → off
        if (!LoopPlaylist && !RepeatOne) { LoopPlaylist = true; Osd?.Invoke("", L.T("تکرار فهرست پخش", "Repeat the play queue")); }
        else if (LoopPlaylist && !RepeatOne) { LoopPlaylist = false; RepeatOne = true; Osd?.Invoke("", L.T("تکرار همین مورد", "Repeat this item")); }
        else { RepeatOne = false; LoopPlaylist = false; Osd?.Invoke("", L.T("تکرار خاموش", "Repeat off")); }
    }

    [RelayCommand]
    public void ToggleShuffle()
    {
        Shuffle = !Shuffle;
        Osd?.Invoke("", Shuffle ? L.T("پخش تصادفی روشن", "Shuffle on") : L.T("پخش تصادفی خاموش", "Shuffle off"));
    }

    // ------------------------------------------------------------ opening

    /// <summary>Opens files and/or folders. Subtitle files are attached to the current video instead.</summary>
    private void OpenPathsCore(IEnumerable<string> paths, bool append = false)
    {
        var list = paths.ToList();
        var lrcs = list.Where(p => Path.GetExtension(p).Equals(".lrc", StringComparison.OrdinalIgnoreCase) && File.Exists(p)).ToList();
        if (lrcs.Count > 0 && list.Count == lrcs.Count)
        {
            if (HasMedia && IsAudioOnly) _ = ImportLyricsFileAsync(Path.GetFullPath(lrcs[0]));
            else foreach (var path in lrcs) AddSubtitleFile(Path.GetFullPath(path));
            return;
        }
        var subs = list.Where(p => SubtitleExtensions.Contains(Path.GetExtension(p)) && File.Exists(p))
            .Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (subs.Count > 0 && list.All(p => SubtitleExtensions.Contains(Path.GetExtension(p))))
        {
            foreach (var path in subs) AddSubtitleFile(path);
            return;
        }

        var items = new List<PlaylistItem>();
        foreach (var path in list)
        {
            if (Uri.TryCreate(path, UriKind.Absolute, out var url) && !url.IsFile)
                items.Add(PlaylistItem.FromUrl(path));
            else if (!SubtitleExtensions.Contains(Path.GetExtension(path)) && File.Exists(path))
                items.Add(PlaylistItem.FromPath(Path.GetFullPath(path)));
            else if (list.Count == 1)
            {
                ErrorText = L.T("فایل در دسترس نیست", "File unavailable");
                return;
            }
        }
        if (items.Count == 0) return;
        var videos = items.Where(i => i.Kind == MediaKind.File && !IsAudioFile(i.Source) &&
            MediaExtensions.Contains(Path.GetExtension(i.Source)) &&
            Path.GetExtension(i.Source).ToLowerInvariant() is not (".m3u" or ".m3u8" or ".pls")).ToList();
        if (!append && videos.Count == 1 && items.Count > 1 &&
            items.All(i => i == videos[0] || i.Kind == MediaKind.File && IsAudioFile(i.Source)))
        {
            var film = videos[0];
            film.DubFiles.AddRange(items.Where(i => i != film).Select(i => i.Source));
            film.ActiveDub = film.DubFiles[0];
            items = videos;
        }
        foreach (var sub in subs)
        {
            var match = LocalQueue.Match(videos, sub);
            if (match == null && videos.Count > 1) match = ChooseSubtitleTarget?.Invoke(videos, sub);
            match?.AttachedSubtitles.Add(sub);
        }
        if (append) Playlist.ReplaceWith(Playlist.Concat(items));
        else Playlist.ReplaceWith(items);
        if (!append || !HasMedia)
        {
            PlayItem(items[0]);
            if (!append && items.Count == 1 && items[0].Kind == MediaKind.File)
                _ = PopulateNeighborsAsync(items[0], _resolveCts!.Token);
        }
        else Osd?.Invoke("", Fa.Digits(items.Count.ToString()) + L.T(" مورد به فهرست پخش اضافه شد", " items added to the play queue"));
    }

    public Func<IReadOnlyList<PlaylistItem>, string, PlaylistItem?>? ChooseSubtitleTarget { get; set; }

    private async Task PopulateNeighborsAsync(PlaylistItem selected, CancellationToken token)
    {
        try
        {
            var items = await Task.Run(() => LocalQueue.Neighbors(selected, token), token);
            if (!token.IsCancellationRequested && _current == selected && Playlist.Count == 1 &&
                Playlist[0] == selected && items.Count > 1)
            {
                Playlist.ReplaceWith(items);
                OnPropertyChanged(nameof(NextItem));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn($"folder not listed: {ex.GetType().Name}"); }
    }

    private static List<string> ExpandFolder(string dir, CancellationToken token)
    {
        try
        {
            return Directory.EnumerateFiles(dir, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                .Where(f => { token.ThrowIfCancellationRequested(); return MediaExtensions.Contains(Path.GetExtension(f)); })
                .OrderBy(f => f, NaturalComparer.Instance)
                .Take(5000)
                .ToList();
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Warn("folder scan failed: " + ex.Message);
            return new List<string>();
        }
    }

    public static bool IsAudioFile(string path) => IsAudioExt(Path.GetExtension(path));

    private static bool IsAudioExt(string ext) => ext.ToLowerInvariant() is ".mp3" or ".flac" or ".m4a" or ".aac" or ".ogg" or ".oga" or ".opus"
        or ".wav" or ".wma" or ".ape" or ".alac" or ".aiff" or ".aif" or ".mka" or ".ac3" or ".dts" or ".eac3" or ".wv" or ".tta" or ".mpc" or ".mid" or ".midi" or ".amr";

    /// <summary>Opens a network link (YouTube, any yt-dlp site, HLS/DASH, direct files, rtsp…).</summary>
    public async Task OpenUrlAsync(string url, int? maxHeight = null, bool append = false, double? startAt = null, string? title = null)
    {
        url = url.Trim();
        if (url.Length == 0) return;
        if (!url.Contains("://") && !File.Exists(url)) url = "https://" + url;
        RememberUrl(url);

        if (YouTubeUrl.IsPlaylist(url) || (YouTubeUrl.IsYouTube(url) && url.Contains("/playlist")))
        {
            await OpenPlaylistUrlAsync(url, append);
            return;
        }
        if (AparatService.PlaylistId(url) is { } aparatList)
        {
            await OpenAparatPlaylistAsync(url, aparatList, append);
            return;
        }
        var item = PlaylistItem.FromUrl(url, string.IsNullOrWhiteSpace(title) ? null : title);
        item.MaxHeight = maxHeight;
        if (!append) Playlist.Clear();
        Playlist.Add(item);
        if (!append || !HasMedia) PlayItem(item, startAt ?? YouTubeUrl.StartTime(url));
    }

    private async Task OpenPlaylistUrlAsync(string url, bool append)
    {
        IsResolving = true;
        ResolvingText = L.T("دریافت فهرست پخش…", "Fetching the playlist…");
        try
        {
            var entries = await YtDlpService.PlaylistAsync(url, CancellationToken.None);
            if (entries.Count == 0) throw new YtDlpException(L.T("فهرست پخش خالی است.", "The playlist is empty."));
            if (!append) Playlist.Clear();
            foreach (var e in entries) Playlist.Add(PlaylistItem.FromUrl(e.Url, e.Title, e.Duration));
            Osd?.Invoke("", Fa.Digits(entries.Count.ToString()) + L.T(" ویدیو به فهرست پخش اضافه شد", " videos added to the play queue"));
            if (!append || !HasMedia) PlayItem(Playlist[Playlist.Count - entries.Count]);
        }
        catch (Exception ex)
        {
            IsResolving = false;
            ErrorText = ex.Message;
            Osd?.Invoke("", ex.Message);
        }
    }

    /// <summary>
    /// An Aparat playlist (a cartoon series, a course…), or a video opened from one: every episode goes
    /// into the playlist in order and the chosen one plays, so "next" is the next episode.
    /// </summary>
    private async Task OpenAparatPlaylistAsync(string url, string playlistId, bool append)
    {
        var videoHash = AparatService.VideoHash(url);
        IsResolving = true;
        ResolvingText = L.T("دریافت فهرست پخش آپارات…", "Fetching the Aparat playlist…");
        try
        {
            var (name, entries) = await AparatService.PlaylistAsync(playlistId, CancellationToken.None);
            if (entries.Count == 0) throw new YtDlpException(L.T("فهرست پخش آپارات خالی است.", "The Aparat playlist is empty."));
            if (!append) Playlist.Clear();
            int first = Playlist.Count;
            foreach (var e in entries) Playlist.Add(PlaylistItem.FromUrl(e.Url, e.Title, e.Duration));
            int start = videoHash != null ? entries.FindIndex(e => e.Url.EndsWith("/" + videoHash, StringComparison.Ordinal)) : 0;
            Osd?.Invoke(Controls.Glyphs.Code(0xE8FD), Fa.Digits(entries.Count.ToString()) + L.T(" ویدیو", " videos") + (name.Length > 0 ? L.T(" از «", " from “") + name + "»" : "") + L.T(" به فهرست پخش اضافه شد", "” added to the play queue"));
            if (!append || !HasMedia) PlayItem(Playlist[first + Math.Max(0, start)]);
            else IsResolving = false;
        }
        catch (Exception ex)
        {
            Log.Warn("aparat playlist failed: " + ex.Message);
            if (videoHash != null)
            {
                // the playlist is a bonus: the video itself can still play
                var item = PlaylistItem.FromUrl(AparatService.VideoUrl(videoHash));
                if (!append) Playlist.Clear();
                Playlist.Add(item);
                if (!append || !HasMedia) PlayItem(item);
                return;
            }
            IsResolving = false;
            ErrorText = ex.Message;
            Osd?.Invoke(Controls.Glyphs.Warning, ex.Message);
        }
    }

    /// <summary>The links of a download page were found (more than one): the view lets the viewer choose.</summary>
    public event Action<PlaylistItem, PageLinkFinder.Result>? PageLinksFound;

    /// <summary>
    /// The viewer picked a link from a download page. A file brings its whole group (e.g. all 720p
    /// episodes, in order) into the playlist in place of the page; an Aparat/YouTube link opens as usual.
    /// </summary>
    public void PlayFoundLinks(PlaylistItem pageItem, FoundLink chosen, List<FoundLink> group)
    {
        if (chosen.Kind != FoundLinkKind.File)
        {
            _ = OpenUrlAsync(chosen.Url);
            return;
        }
        var items = group.Where(l => l.Kind == FoundLinkKind.File)
            .Select(l => PlaylistItem.FromUrl(l.Url, Path.GetFileNameWithoutExtension(l.Name))).ToList();
        int at = Playlist.IndexOf(pageItem);
        if (at < 0) { Playlist.Clear(); at = 0; }
        else Playlist.RemoveAt(at);
        for (int i = 0; i < items.Count; i++) Playlist.Insert(at + i, items[i]);
        if (items.Count > 1) Osd?.Invoke(Controls.Glyphs.Code(0xE8FD), Fa.Digits(items.Count.ToString()) + L.T(" فایل از این صفحه به فهرست پخش اضافه شد", " files from this page added to the play queue"));
        PlayItem(items.FirstOrDefault(i => i.Source == chosen.Url) ?? items[0]);
    }

    private static void RememberUrl(string url)
    {
        var list = SettingsService.Current.RecentUrls;
        list.RemoveAll(u => u == url);
        list.Insert(0, url);
        while (list.Count > 15) list.RemoveAt(list.Count - 1);
        SettingsService.Save(notify: false);
    }

    private static bool LooksDirect(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u)) return true;
        if (u.IsFile) return true;
        if (u.Scheme is "rtsp" or "rtmp" or "rtmps" or "rtp" or "udp" or "srt" or "mms" or "tcp" or "smb" or "ftp") return true;
        var ext = Path.GetExtension(u.AbsolutePath);
        return MediaExtensions.Contains(ext) || ext.Equals(".mpd", StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------ playing

    public void PlayItem(PlaylistItem item, double? startAt = null) => _ = PlayItemAsync(item, startAt);

    private async Task PlayItemAsync(PlaylistItem item, double? startAt)
    {
        Mpv.BeginSelection();
        _folderOpenCts?.Cancel();
        _resolveCts?.Cancel();
        _compressedAtOpen = false;
        ResetPlaybackRecovery();
        ResetPlaybackPerformance();
        var cts = _resolveCts = new CancellationTokenSource();
        CancelReconnect();

        OnOpeningWhileRecording(item);
        if (HasMedia)
        {
            SaveProgress();
            if (_current?.Channel == null) CaptureThumbnail();
        }
        CancelOnlineSubtitles();
        StopPersian();
        CommitWatch();
        if (_current != null) _current.IsCurrent = false;
        ResetTvQuality(item);
        if (item.Channel != null) OnTuningChannel(item);
        if (_current != item)
        {
            _lastNetworkSwitch = 0;
            _anime4KItemMode = null; // a choice for a show-less item does not follow to the next one
            _parsed = null;          // until the new file opens, nothing may act on the previous show
        }
        _current = item;
        item.IsCurrent = true;
        OnPropertyChanged(nameof(Current));
        OnPropertyChanged(nameof(IsChannelMode));
        UpdateStreamChoices(); // the quality button must not keep showing the previous video's choices
        Title = item.Title;
        ErrorText = "";
        IsAtEnd = false;
        ResetPerFile();
        ResetUpNext();
        OnPropertyChanged(nameof(NextItem));

        // Resume point from history (only when not explicitly given)
        _resumeEntry = null;
        if (item.Channel == null && startAt == null && SettingsService.Current.ResumePlayback)
        {
            var h = HistoryService.Find(item.Source) ?? MediaProgressStore.Find(item.Source);
            if (h != null && h.Position > 10 && !h.IsFinished)
            {
                startAt = h.Position;
                _resumeEntry = h;
                _ = _ui.BeginInvoke(() => Osd?.Invoke("", L.T("ادامه از ", "Resuming from ") + Fa.Time(h.Position)));
            }
        }

        _pendingStart = startAt;
        if (item.Kind == MediaKind.Url && item.Channel == null && item.Resolved == null)
        {
            try { await MediaServerService.PrepareAsync(item, cts.Token); }
            catch (OperationCanceledException) { return; }
            if (cts.IsCancellationRequested || cts != _resolveCts) return;
        }
        var opts = new List<(string, string)>();
        if (TemporalClean && item.Kind == MediaKind.File && SettingsService.Current.HwDec != "no")
            opts.Add(("hwdec", "auto-copy"));
        if (startAt is > 0) opts.Add(("start", startAt.Value.ToString("0.###", CultureInfo.InvariantCulture)));
        // a live channel: a small memory cache (a few minutes to pause and rewind), not the films' disk cache; it is RAM, so no more
        if (item.Channel != null)
        {
            opts.Add(("cache", "yes"));
            opts.Add(("demuxer-max-bytes", "48MiB"));
            opts.Add(("demuxer-max-back-bytes", "96MiB"));
            if (Mpv.GetString("options/flatten-editions") != null) opts.Add(("flatten-editions", "yes"));
            opts.AddRange(TvCacheOptions());
            if (SettingsService.Current.IptvBufferMode == 2) opts.Add(("cache-pause-initial", "yes"));
            // FFmpeg counts backwards from the playlist edge. The server may expose fewer segments.
            if (Uri.TryCreate(item.Source, UriKind.Absolute, out var address) &&
                address.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase) &&
                SettingsService.Current.IptvBufferMode is 0 or 2)
                opts.Add(("demuxer-lavf-o", SettingsService.Current.IptvBufferMode == 0 ? "live_start_index=-2" : "live_start_index=-6"));
        }
        else if (item.Kind != MediaKind.File) AddStreamCacheOptions(opts);
        if (item.Channel is { } ch && item.Resolved == null)
        {
            // headers the channel list asks for (#EXTVLCOPT)
            if (!string.IsNullOrEmpty(ch.UserAgent)) opts.Add(("user-agent", ch.UserAgent));
            if (!string.IsNullOrEmpty(ch.Referer)) opts.Add(("referrer", ch.Referer));
        }
        if (item.Headers is { Count: > 0 } customHeaders)
        {
            if (item.RedirectedUrl == null && MpvHeaders.List(customHeaders) is { Length: > 0 } fields) opts.Add(("http-header-fields", fields));
            if (!string.IsNullOrWhiteSpace(item.Title)) opts.Add(("force-media-title", item.Title));
        }

        string target = item.RedirectedUrl ?? item.Source;
        if (item.Kind != MediaKind.File && !item.DirectStream && (item.Channel == null || item.Resolved != null || item.Kind == MediaKind.YouTube) && !LooksDirect(item.Source))
        {
            // A download page the open-link dialog already read: straight to its links.
            if (item.Resolved == null && PageLinkFinder.Cached(item.Source) is { Links.Count: > 0 } known)
            {
                Mpv.Command("stop");
                IsResolving = false;
                if (known.Links.Count == 1) PlayFoundLinks(item, known.Links[0], known.Links);
                else PageLinksFound?.Invoke(item, known);
                return;
            }
            if (item.Resolved == null || DateTime.UtcNow - item.ResolvedAt > TimeSpan.FromHours(2))
            {
                IsResolving = true;
                ResolvingText = item.Kind == MediaKind.YouTube ? L.T("آماده‌سازی ویدیوی یوتیوب…", "Preparing the YouTube video…") : L.T("بررسی لینک…", "Checking the link…");
                Mpv.Command("stop");
                var aparat = AparatService.VideoHash(item.Source);
                try
                {
                    int maxHeight = item.MaxHeight ?? ScreenInfo.PreferredVideoHeight();
                    var r = aparat != null
                        ? await AparatService.ResolveAsync(aparat, maxHeight, cts.Token) // yt-dlp's Aparat support is broken
                        : await YtDlpService.ResolveAsync(item.Source, maxHeight, cts.Token, item.AvoidAv1 || _av1Fallbacks >= 2);
                    item.Resolved = r;
                    item.ResolvedAt = DateTime.UtcNow;
                    if (r.Title.Length > 0) item.Title = r.Title;
                    if (r.Duration > 0) item.Duration = r.Duration;
                    item.Thumbnail ??= r.Thumbnail;
                }
                catch (OperationCanceledException) { return; }
                catch (Exception ex)
                {
                    if (cts.IsCancellationRequested) return;
                    Log.Warn("resolve failed, trying direct playback: " + ex.Message);
                    if (item.Kind == MediaKind.YouTube || aparat != null)
                    {
                        IsResolving = false;
                        ErrorText = ex.Message;
                        Osd?.Invoke("", ex.Message);
                        return;
                    }
                    // A download site's page: the videos are links on it, not the page itself.
                    ResolvingText = L.T("جستجوی ویدیو در صفحه…", "Looking for a video on the page…");
                    var scan = await PageLinkFinder.FindAsync(item.Source, cts.Token);
                    if (cts.IsCancellationRequested) return;
                    if (scan is { Links.Count: > 0 })
                    {
                        PageLinkFinder.Remember(item.Source, scan);
                        IsResolving = false;
                        if (scan.Links.Count == 1) PlayFoundLinks(item, scan.Links[0], scan.Links);
                        else PageLinksFound?.Invoke(item, scan);
                        return;
                    }
                    item.Resolved = null; // fall back to letting ffmpeg open it directly
                }
                if (cts.IsCancellationRequested) return;
            }

            if (item.Resolved is { } res)
            {
                ApplyAudioLanguage(item, res);
                target = res.VideoUrl;
                Title = item.Title;
                opts.Add(("force-media-title", item.Title));
                if (res.HttpChunkSize > 0)
                {
                    opts.Add(("stream-lavf-o", "request_size=" + res.HttpChunkSize.ToString(CultureInfo.InvariantCulture)));
                    if (Mpv.GetString("options/curl-max-request-size") != null)
                        opts.Add(("curl-max-request-size", res.HttpChunkSize.ToString(CultureInfo.InvariantCulture)));
                }
                if (res.AudioUrl != null)
                {
                    // Picture and sound in separate streams (YouTube): joined in one EDL timeline, as mpv's own
                    // YouTube support does. As a separate "audio-files" stream the sound could starve unnoticed
                    // (mpv pauses to buffer only for the main stream) and playback stuttered instead of waiting;
                    // live streams need it too (two live demuxers start at different points and never line up).
                    target = JoinedEdl(res.VideoUrl, res.AudioUrl);
                }
                if (!res.IsLive)
                {
                    // a couple of seconds in hand before the picture starts, and again after each stall
                    opts.Add(("cache-pause-initial", "yes"));
                    opts.Add(("cache-pause-wait", "2"));
                }
                // Browser-ish headers (Accept, Accept-Language…) are irrelevant to ffmpeg; only pass the ones
                // that can matter, and skip values with commas (the list separator).
                string[] skip = { "Accept", "Accept-Language", "Accept-Encoding", "Sec-Fetch-Mode", "User-Agent", "Referer" };
                var headers = res.Headers.Where(h => !skip.Contains(h.Key, StringComparer.OrdinalIgnoreCase) && !h.Value.Contains(','))
                    .Select(h => $"{h.Key}: {h.Value}").ToList();
                if (headers.Count > 0) opts.Add(("http-header-fields", string.Join(",", headers)));
                if (res.Headers.TryGetValue("User-Agent", out var ua)) opts.Add(("user-agent", ua));
                if (res.Headers.TryGetValue("Referer", out var referer)) opts.Add(("referrer", referer));
            }
        }

        IsResolving = item.Kind != MediaKind.File;
        if (IsResolving) ResolvingText = _reopenText ?? L.T("در حال اتصال…", "Connecting…");
        _reopenText = null;
        if (item.Channel is { } station && _nativeOnly != item && item.Resolved == null &&
            string.IsNullOrEmpty(station.UserAgent) && string.IsNullOrEmpty(station.Referer) &&
            Uri.TryCreate(target, UriKind.Absolute, out var master) && master.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            var feed = await ContinuousHls.Open(master, _tvLock, SettingsService.Current.IptvBufferMode, cts.Token);
            if (cts.IsCancellationRequested || cts != _resolveCts) return;
            if (feed != null)
            {
                _continuous = feed;
                target = feed.Address;
                opts.RemoveAll(p => p.Item1 == "demuxer-lavf-o");
                opts.Add(("demuxer-lavf-format", "mpegts"));
                opts.Add(("http-proxy", ""));
            }
        }
        if (_parallel is { Failed: true } && Uri.TryCreate(item.Source, UriKind.Absolute, out var refused)) _slowHosts.Remove(refused.Authority);
        _parallel = null;
        if (await OpenParallel(item, target, cts.Token) is { } several)
        {
            target = several;
            opts.Add(("http-proxy", ""));
        }
        if (cts.IsCancellationRequested || cts != _resolveCts) return;
        // each address its own way: a server at home or a domestic site goes past the proxy
        if (item.Kind != MediaKind.File && !opts.Any(o => o.Item1 == "http-proxy"))
        {
            var address = target;
            opts.Add(("http-proxy", await Task.Run(() => Net.MpvHttpProxyFor(address)) ?? "")); // Windows may have to ask a proxy script
            if (cts.IsCancellationRequested || cts != _resolveCts) return;
        }
        var optString = string.Join(",", opts.Select(o => o.Item1 + "=" + Escape(o.Item2)));
        _loadRequestedAt = Environment.TickCount64;
        Log.Info($"loadfile {item.Kind}");
        if (!AiDubOn) KeepSoundAhead(LongSound);
        ClearCleanFilters(); // inverse telecine and the idet probe are software filters: not for the next file's GPU frames
        // mpv ≥ 0.38: loadfile <url> <flags> <index> <options> (index is ignored for "replace").
        if (optString.Length > 0) Mpv.Command("loadfile", target, "replace", "-1", optString);
        else Mpv.Command("loadfile", target, "replace");
        Mpv.SetFlag("pause", false);
    }

    /// <summary>Picture and sound playlists of a live stream as one EDL source (what mpv's own YouTube hook does).</summary>
    private static string JoinedEdl(string videoUrl, string audioUrl) =>
        "edl://!no_clip;!no_chapters;" + Escape(videoUrl) + ";!new_stream;!no_clip;!no_chapters;" + Escape(audioUrl);

    /// <summary>mpv's "%bytes%value" escape: any character is allowed inside.</summary>
    private static string Escape(string v) => "%" + Encoding.UTF8.GetByteCount(v) + "%" + v;

    private void ResetPerFile()
    {
        AudioTracks.Clear();
        SubtitleTracks.Clear();
        VideoTracks.Clear();
        Chapters.Clear();
        Position = 0;
        Duration = 0;
        BufferedEnd = 0;
        VideoBadge = "";
        TechInfo = "";
        IsLive = false;
        _historyEntry = null;
        _sponsorCts?.Cancel();
        SkipSegments.Clear();
        Bookmarks.Clear();
    }

    [RelayCommand]
    public void Next()
    {
        if (Playlist.Count == 0) return;
        int i = _current == null ? -1 : Playlist.IndexOf(_current);
        int next;
        if (Shuffle && Playlist.Count > 1)
        {
            do next = _rng.Next(Playlist.Count); while (next == i);
        }
        else
        {
            next = i + 1;
            if (next >= Playlist.Count)
            {
                if (!LoopPlaylist) { Osd?.Invoke("", L.T("به انتهای فهرست پخش رسیدید", "You've reached the end of the play queue")); return; }
                next = 0;
            }
        }
        PlayItem(Playlist[next]);
    }

    [RelayCommand]
    public void Previous()
    {
        if (Playlist.Count == 0) return;
        if (HasMedia && Position > 5) { Seek(0); return; }
        int i = _current == null ? 0 : Playlist.IndexOf(_current);
        int prev = i - 1;
        if (prev < 0) prev = LoopPlaylist ? Playlist.Count - 1 : 0;
        PlayItem(Playlist[prev]);
    }

    public void RemoveFromPlaylist(PlaylistItem item)
    {
        bool wasCurrent = item == _current;
        Playlist.Remove(item);
        if (wasCurrent) Stop();
    }

    public void ClearPlaylist()
    {
        Stop();
        Playlist.Clear();
        _current = null;
        OnPropertyChanged(nameof(Current));
    }

    public void MovePlaylistItem(PlaylistItem item, int newIndex)
    {
        int old = Playlist.IndexOf(item);
        if (old < 0 || newIndex < 0 || newIndex >= Playlist.Count || old == newIndex) return;
        Playlist.Move(old, newIndex);
    }

    public void SavePlaylistM3u(string path)
    {
        var sb = new StringBuilder("#EXTM3U\n");
        foreach (var i in Playlist)
        {
            sb.Append("#EXTINF:").Append(((int)i.Duration).ToString(CultureInfo.InvariantCulture)).Append(',').Append(i.Title.Replace('\r', ' ').Replace('\n', ' ')).Append('\n');
            sb.Append(i.Source).Append('\n');
        }
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}

/// <summary>"Episode 2" before "Episode 10".</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string x, string y);

    public int Compare(string? x, string? y) => StrCmpLogicalW(x ?? "", y ?? "");
}
