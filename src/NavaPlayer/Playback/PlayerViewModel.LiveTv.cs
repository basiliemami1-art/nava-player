using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Live TV in the player, behaving like a TV set: the channels of the list being browsed become the
/// playlist, so channel up/down (↑↓, N/P, PageUp/PageDown, the phone) zap through them; typing a
/// number tunes that channel; Backspace returns to the previous one; each tune shows a banner with
/// the channel, what is on and next, and its sound and subtitle languages. A channel's chosen audio
/// language and subtitle are remembered and picked again the next time it is tuned.
/// </summary>
public sealed partial class PlayerViewModel
{
    private DispatcherTimer? _programTimer;
    private DispatcherTimer? _bannerTimer;
    private DispatcherTimer? _numberTimer;
    private string _typedNumber = "";
    private string? _lastChannelKey;

    // ---- the banner
    [ObservableProperty] private bool _bannerVisible;
    [ObservableProperty] private string _bannerNumber = "";
    [ObservableProperty] private string _bannerName = "";
    [ObservableProperty] private string? _bannerLogo;
    [ObservableProperty] private string _bannerNow = "";
    [ObservableProperty] private string _bannerTime = "";
    [ObservableProperty] private string _bannerNext = "";
    [ObservableProperty] private double _bannerProgress;
    [ObservableProperty] private string _bannerTracks = "";
    [ObservableProperty] private string _bannerInput = "";
    /// <summary>"همین شبکه با کیفیت FHD هم هست: شمارهٔ ۱۲" — a better copy of the channel in the same list.</summary>
    [ObservableProperty] private string _bannerBetter = "";

    /// <summary>What is on (and next) on the channel playing; empty when unknown.</summary>
    [ObservableProperty] private string _channelProgram = "";

    public bool IsChannelMode => _current?.Channel != null;

    /// <summary>Plays a channel with its list as the playlist.</summary>
    public void PlayChannels(IReadOnlyList<IptvChannel> channels, IptvChannel chosen)
    {
        if (Playlist.Count == channels.Count && Playlist.Select(i => i.Channel).SequenceEqual(channels))
        {
            var existing = Playlist.FirstOrDefault(i => i.Channel?.Key == chosen.Key);
            if (existing != null) { PlayItem(existing); return; }
        }
        var preparedChannels = new List<PlaylistItem>();
        PlaylistItem? start = null;
        foreach (var c in channels)
        {
            var item = PlaylistItem.FromUrl(c.Url, c.Name);
            item.Channel = c;
            item.Thumbnail = c.Logo;
            preparedChannels.Add(item);
            if (c == chosen) start = item;
        }
        if (start == null) return;
        Playlist.ReplaceWith(preparedChannels);
        SettingsService.Current.IptvLastChannel = chosen.Key; // the key: an account's stream address carries its password
        SettingsService.Save(notify: false);
        UpdateChannelDetails();
        PlayItem(start);
    }

    /// <summary>Plays prepared items (an IPTV film, a series' episodes) as the playlist.</summary>
    public void PlayItems(IReadOnlyList<PlaylistItem> items, int index)
    {
        if (items.Count == 0) return;
        Playlist.Clear();
        foreach (var i in items) Playlist.Add(i);
        PlayItem(items[Math.Clamp(index, 0, items.Count - 1)]);
    }

    /// <summary>Called by PlayItemAsync before a channel is switched to.</summary>
    private void OnTuningChannel(PlaylistItem item)
    {
        if (_current?.Channel is { } was && _current != item) _lastChannelKey = was.Key;
        SettingsService.Current.IptvLastChannel = item.Channel!.Key;
        SettingsService.Save(notify: false);
        ShowBanner(item);
    }

    // ------------------------------------------------------------ zapping

    /// <summary>Channel up (+1) / down (−1) in the list being watched, round the ends.</summary>
    public void ChannelStep(int delta)
    {
        if (!IsChannelMode) return;
        var list = Playlist.Where(p => p.Channel != null).ToList();
        int i = list.IndexOf(_current!);
        if (i < 0 || list.Count < 2) return;
        PlayItem(list[((i + delta) % list.Count + list.Count) % list.Count]);
    }

    /// <summary>Back to the channel watched before (a TV's "recall").</summary>
    public void LastChannel()
    {
        var item = Playlist.FirstOrDefault(p => p.Channel?.Key == _lastChannelKey);
        if (item == null) { Osd?.Invoke("", L.T("شبکهٔ قبلی‌ای نیست", "There's no previous channel")); return; }
        PlayItem(item);
    }

    /// <summary>A digit of a channel number: tuned when typing pauses.</summary>
    public void TypeChannelDigit(int digit)
    {
        if (!IsChannelMode || _typedNumber.Length >= 5) return;
        _typedNumber += (char)('0' + digit);
        BannerInput = Fa.Digits(_typedNumber) + "‒";
        ShowBanner(_current, keep: true);
        _numberTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(1400), DispatcherPriority.Normal, (_, _) => { _numberTimer!.Stop(); TuneTypedNumber(); }, _ui);
        _numberTimer.Stop();
        _numberTimer.Start();
    }

    private void TuneTypedNumber()
    {
        var typed = _typedNumber;
        _typedNumber = "";
        BannerInput = "";
        if (!int.TryParse(typed, NumberStyles.None, CultureInfo.InvariantCulture, out var n)) return;
        var item = Playlist.FirstOrDefault(p => p.Channel?.Number == n);
        if (item == null) { Osd?.Invoke("", L.T("شبکهٔ ", "Channel ") + Fa.Digits(n.ToString()) + L.T(" در این فهرست نیست", " isn't in this list")); return; }
        if (item != _current) PlayItem(item);
    }

    // ------------------------------------------------------------ banner

    /// <summary>The channel banner for a few seconds (I shows it again).</summary>
    public void ShowBanner(PlaylistItem? item = null, bool keep = false)
    {
        item ??= _current;
        if (item?.Channel is not { } ch) return;
        BannerNumber = Fa.Digits(ch.Number.ToString());
        BannerName = ch.Name;
        BannerLogo = ch.Logo;
        var now = DateTime.Now;
        var (cur, next) = EpgService.NowNext(ch, now);
        BannerNow = cur?.Title ?? L.T("راهنمای برنامه برای این شبکه در دسترس نیست", "No program guide is available for this channel");
        BannerTime = cur != null ? Fa.Digits(cur.Start.ToString("HH:mm")) + L.T(" تا ", " to ") + Fa.Digits(cur.Stop.ToString("HH:mm")) : "";
        BannerProgress = cur?.Progress(now) ?? 0;
        BannerNext = next != null ? L.T("بعدی، ", "Next, ") + Fa.Digits(next.Start.ToString("HH:mm")) + ": " + next.Title : "";
        if (item != _current) BannerTracks = L.T("در حال اتصال…", "Connecting…");
        BannerBetter = BetterCopy(ch, item == _current ? (int)(Mpv.GetDouble("video-params/h") ?? 0) : 0);
        BannerVisible = true;
        _bannerTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background, (_, _) =>
        {
            if (_typedNumber.Length > 0) return;
            _bannerTimer!.Stop();
            BannerVisible = false;
        }, _ui);
        _bannerTimer.Stop();
        _bannerTimer.Start();
    }

    /// <summary>"صدا: فارسی، انگلیسی · زیرنویس: فارسی" — what a multi-language channel offers.</summary>
    private void UpdateBannerTracks()
    {
        if (!IsChannelMode) return;
        string Lang(TrackItem t) => TrackItem.LanguageName(t.Lang) ?? (string.IsNullOrWhiteSpace(t.Title) ? L.T("نامشخص", "Unknown") : t.Title!);
        var parts = new List<string>();
        var audio = AudioTracks.Select(Lang).Distinct().ToList();
        if (audio.Count > 1) parts.Add(L.T("صدا: ", "Audio: ") + string.Join(L.T("، ", ", "), audio) + " (A)");
        var subs = SubtitleTracks.Select(Lang).Distinct().ToList();
        if (subs.Count > 0) parts.Add(L.T("زیرنویس: ", "Subtitles: ") + string.Join(L.T("، ", ", "), subs) + " (V)");
        // read now: the property still holds the previous channel until its video starts
        if (Mpv.GetDouble("video-params/h") is > 0 and var h)
        {
            var res = Fa.Digits(((int)h).ToString()) + "p";
            // the provider's server decides a channel's picture, not the player: say so when it sends less than the name says
            int claimed = ClaimedHeight(_current!.Channel!.Name);
            if (claimed > 0 && h < claimed * 0.9) res += L.T(" (نامش ", " (named ") + QualityTagOf(claimed) + L.T(" است، اما سرور کمتر می‌فرستد)", ", but the server sends less)");
            parts.Add(res);
            BannerBetter = BetterCopy(_current.Channel, (int)h);
        }
        BannerTracks = Fa.Join(parts);
    }

    // ------------------------------------------------------------ copies of a channel in other qualities

    private static readonly Regex QualityTag = new(@"(?<![\p{L}\p{N}])(4K|UHD|2160P?|FHD|1080P?|HD|720P?|SD|HEVC|H\.?265|RAW|LQ)(?![\p{L}\p{N}])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly Dictionary<string, (string Base, int Claimed)> _channelNames = new();

    /// <summary>The picture a channel's name promises: 4K/UHD 2160, FHD 1080, HD 720, SD 576; 0 when it says nothing.</summary>
    private static int ClaimedHeight(string name)
    {
        int best = 0;
        foreach (Match m in QualityTag.Matches(name))
            best = Math.Max(best, m.Value.ToUpperInvariant() switch
            {
                "4K" or "UHD" or "2160" or "2160P" => 2160,
                "FHD" or "1080" or "1080P" => 1080,
                "HD" or "720" or "720P" => 720,
                "SD" => 576,
                _ => 0,
            });
        return best;
    }

    private static string QualityTagOf(int height) => height switch { >= 2160 => "4K", >= 1080 => "FHD", >= 720 => "HD", _ => "SD" };

    private (string Base, int Claimed) NameInfo(IptvChannel c)
    {
        if (!_channelNames.TryGetValue(c.Key, out var info))
        {
            var bare = Regex.Replace(QualityTag.Replace(c.Name, " "), @"[\s\-|()\[\]]+", " ").Trim().ToLowerInvariant();
            _channelNames[c.Key] = info = (bare, ClaimedHeight(c.Name));
        }
        return info;
    }

    /// <summary>
    /// The same channel in a better quality in the list being watched ("Iran International HD" → its
    /// "FHD" entry), with the number to type. <paramref name="measured"/> is the height actually arriving
    /// (0 = not known yet), which beats what the name says.
    /// </summary>
    private string BetterCopy(IptvChannel ch, int measured)
    {
        var (key, claimed) = NameInfo(ch);
        int have = measured > 0 ? measured : claimed;
        if (key.Length == 0 || have >= 2160) return "";
        IptvChannel? best = null;
        int bestClaim = 0;
        foreach (var p in Playlist)
        {
            if (p.Channel is not { } c || c == ch) continue;
            var (k, cl) = NameInfo(c);
            if (k == key && cl > Math.Max(have, claimed) && cl > bestClaim) { best = c; bestClaim = cl; }
        }
        return best == null ? "" : L.T($"همین شبکه با کیفیت {QualityTagOf(bestClaim)} هم هست: شمارهٔ {Fa.Digits(best.Number.ToString())}", $"This channel is also available in {QualityTagOf(bestClaim)}: number {Fa.Digits(best.Number.ToString())}");
    }

    // ------------------------------------------------------------ on a channel's start

    private void OnChannelLoaded(PlaylistItem item)
    {
        _liveAt = -1;
        _channelLoadedAt = DateTime.UtcNow;
        NoteTvPlaying(item);
        RefreshGenre();
        _historyEntry = null; // a channel is not something to "continue watching"
        IptvService.MarkWorking(item.Channel!.Url);
        StartWatch(item.Channel);
        ApplyChannelTracks(item.Channel);
        if (_tvLock != 0 && TvVariants.FirstOrDefault(t => t.Id == _tvLock) is { } locked) SwitchTvTrack(locked);
        UpdateChannelTitle();
        UpdateBannerTracks();
        if (BannerVisible) ShowBanner(item);
        _programTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(30), DispatcherPriority.Background, (_, _) => { UpdateChannelTitle(); UpdateChannelDetails(); RefreshGenre(); }, _ui);
        _programTimer.Start();
    }

    /// <summary>"Channel · programme" while a channel plays.</summary>
    private void UpdateChannelTitle()
    {
        if (_current?.Channel is not { } ch || !HasMedia) { _programTimer?.Stop(); return; }
        var (now, next) = EpgService.NowNext(ch, DateTime.Now);
        var title = now != null ? ch.Name + L.Sep + now.Title : ch.Name;
        if (Title != title) Title = title;
        ChannelProgram = now == null ? ""
            : L.T("اکنون: ", "Now: ") + now.Title + (next != null ? L.Sep + Fa.Digits(next.Start.ToString("HH:mm")) + " " + next.Title : "");
    }

    /// <summary>The playlist's second lines: what is on on each channel (the channel list in the side panel).</summary>
    private void UpdateChannelDetails()
    {
        var now = DateTime.Now;
        foreach (var p in Playlist)
            if (p.Channel is { } c) p.Detail = EpgService.NowNext(c, now).Now?.Title;
    }

    // ------------------------------------------------------------ pausing and rewinding live TV

    /// <summary>"● زنده", or how far behind live a paused / rewound channel is.</summary>
    [ObservableProperty] private string _liveChipText = L.T("● زنده", "● LIVE");
    [ObservableProperty] private bool _isTimeShifted;

    /// <summary>Where live was, on the playback clock, when the channel settled (-1: not yet), and when.</summary>
    private double _liveAt = -1;
    private DateTime _liveAtTime;
    private DateTime _channelLoadedAt;

    /// <summary>Where live is now: the settled position plus the time since (a live channel runs in real time).</summary>
    private double LivePosition => _liveAt < 0 ? -1 : _liveAt + (DateTime.UtcNow - _liveAtTime).TotalSeconds;

    /// <summary>
    /// A channel can be paused and rewound within what mpv keeps in memory (a few minutes). How far
    /// behind live it is comes from the clock: once playing settles, live = that position + the time
    /// since; pauses, rewinds and stalls all add up by themselves (the end of the download is no guide:
    /// HLS arrives in segments of seconds). The chip only changes when its words do (each change
    /// redraws the player overlay).
    /// </summary>
    private void UpdateTimeShift()
    {
        string text = L.T("● زنده", "● LIVE");
        bool shifted = false;
        if (IsChannelMode && HasMedia)
        {
            if (_liveAt < 0 && !IsPaused && !IsBuffering && (DateTime.UtcNow - _channelLoadedAt).TotalSeconds > 5 && _lastTimePos > 0)
            {
                _liveAt = _lastTimePos;
                _liveAtTime = DateTime.UtcNow;
            }
            double behind = _liveAt < 0 ? 0 : Math.Max(0, LivePosition - _lastTimePos);
            if (IsPaused) { text = L.T("⏸ مکث، ", "⏸ Paused · ") + (behind >= 1 ? "−" + Fa.Time(behind) : L.T("زنده", "LIVE")); shifted = true; }
            else if (behind > 6) { text = "−" + Fa.Time(behind) + L.T("، بازگشت به زنده", " · back to live"); shifted = true; }
        }
        if (LiveChipText != text) LiveChipText = text;
        if (IsTimeShifted != shifted) IsTimeShifted = shifted;
    }

    /// <summary>Back to live, within what is downloaded (no reconnect).</summary>
    public void GoLive()
    {
        if (!IsChannelMode || !HasMedia) return;
        if (IsPaused) PlayPause();
        if (_liveAt < 0) return;
        double target = BufferedEnd > 0 ? Math.Min(LivePosition, BufferedEnd - 1.0) : LivePosition;
        if (target > _lastTimePos + 2) Mpv.CommandAsync("seek", target.ToString("0.###", CultureInfo.InvariantCulture), "absolute+keyframes");
        Osd?.Invoke("\uE768", L.T("بازگشت به پخش زنده", "Back to live"));
    }

    // ------------------------------------------------------------ what is watched when (kept on this PC only)

    private string? _watchKey;
    private DateTime _watchSince;

    /// <summary>A channel started: it heads "recently watched".</summary>
    private void StartWatch(IptvChannel ch)
    {
        CommitWatch();
        _watchKey = ch.Key;
        _watchSince = DateTime.Now;
        var recent = SettingsService.Current.IptvRecent;
        recent.Remove(ch.Key);
        recent.Insert(0, ch.Key);
        if (recent.Count > 40) recent.RemoveRange(40, recent.Count - 40);
        SettingsService.Save(notify: false);
    }

    /// <summary>The minutes spent on the channel being left go to the hours they covered ("usually at this hour").</summary>
    public void CommitWatch()
    {
        if (_watchKey is not { } key) return;
        _watchKey = null;
        var end = DateTime.Now;
        if ((end - _watchSince).TotalMinutes < 2) return; // zapping past it
        var hours = SettingsService.Current.IptvWatchHours;
        if (!hours.TryGetValue(key, out var slots) || slots.Length != 24) hours[key] = slots = new int[24];
        for (var t = _watchSince; t < end;)
        {
            var next = t.Date.AddHours(t.Hour + 1);
            if (next > end) next = end;
            slots[t.Hour] += (int)Math.Round((next - t).TotalMinutes);
            t = next;
        }
        if (hours.Count > 300) // the least watched go
            foreach (var k in hours.OrderBy(kv => kv.Value.Sum()).Take(hours.Count - 300).Select(kv => kv.Key).ToList()) hours.Remove(k);
        SettingsService.Save(notify: false);
    }

    // ------------------------------------------------------------ remembered languages per channel

    /// <summary>The viewer picked a sound or subtitle on a channel: remembered for that channel.</summary>
    private void RememberChannelTrack(string kind, TrackItem? t)
    {
        if (_current?.Channel is not { } ch) return;
        var prefs = SettingsService.Current.IptvTrackPrefs;
        var key = kind + ":" + ch.Key;
        var value = t == null ? "off" : (t.Lang ?? "") + "|" + (t.Title ?? "");
        if (prefs.TryGetValue(key, out var old) && old == value) return;
        prefs[key] = value;
        SettingsService.Save(notify: false);
    }

    private void ApplyChannelTracks(IptvChannel ch)
    {
        var prefs = SettingsService.Current.IptvTrackPrefs;
        if (prefs.TryGetValue("a:" + ch.Key, out var a) && a != "off" && Find(AudioTracks, a) is { } at && !at.IsSelected)
            Mpv.SetString("aid", at.Id.ToString(CultureInfo.InvariantCulture));
        if (prefs.TryGetValue("s:" + ch.Key, out var s))
        {
            if (s == "off") Mpv.SetString("sid", "no");
            else if (Find(SubtitleTracks, s) is { } st && !st.IsSelected) Mpv.SetString("sid", st.Id.ToString(CultureInfo.InvariantCulture));
        }

        static TrackItem? Find(IEnumerable<TrackItem> tracks, string pref)
        {
            var parts = pref.Split('|', 2);
            string lang = parts[0], title = parts.Length > 1 ? parts[1] : "";
            return tracks.FirstOrDefault(t => (t.Lang ?? "") == lang && (t.Title ?? "") == title)
                ?? (lang.Length > 0 ? tracks.FirstOrDefault(t => string.Equals(t.Lang, lang, StringComparison.OrdinalIgnoreCase)) : null);
        }
    }
}
