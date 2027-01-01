using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NavaPlayer.Playback;

// Only compare renditions of a single adaptive stream. A regular transport stream can
// have several unrelated TV stations in its program list.
internal sealed class TvRateControl
{
    private double _last = -1, _peakRate;
    private long _steadySince, _lastChange, _lastRise;
    private int _falling;
    private int _holdSeconds = 25;

    public int Choose(long now, double buffer, double bytesPerSecond, bool stalled, int current, long[] rates)
    {
        if (current < 0 || current >= rates.Length || rates.Length < 2) return current;
        _falling = _last > buffer + 0.12 ? _falling + 1 : 0;
        // At the live edge the demuxer may drain just before each new segment,
        // while decoded frames are still playing. One such sample isn't a stall.
        if (stalled || (buffer < 0.08 && _last < 0.08)) _steadySince = 0;
        else if (_steadySince == 0 && buffer >= 0.08) _steadySince = now;
        _last = buffer;
        if (_lastChange != 0 && now - _lastChange < (_lastRise == _lastChange ? 6500 : 3500)) return current;
        double capacity = bytesPerSecond * 8 * 0.78;
        _peakRate = Math.Max(_peakRate, capacity);
        if (current > 0 && (stalled || (buffer < 3.2 && _falling >= 5 &&
            (capacity < rates[current] || buffer < 1.3))))
        {
            if (_lastRise != 0 && now - _lastRise < 15000) _holdSeconds = Math.Min(180, _holdSeconds * 2);
            _lastChange = now;
            _steadySince = 0;
            _peakRate = 0;
            _falling = 0;
            int lower = current - 1;
            if (capacity > 0) while (lower > 0 && rates[lower] > capacity) lower--;
            return lower;
        }
        // The average of a live source is capped at its encoding rate, even on a very fast
        // link. Probe one rung after a full stable interval, backing off failed probes.
        if (current + 1 < rates.Length && _steadySince != 0 && now - _steadySince >= 1000L * _holdSeconds &&
            _falling == 0 && (buffer >= 1.6 || (_peakRate >= rates[current + 1] && buffer >= 1)))
        {
            _lastRise = _lastChange = now;
            _steadySince = 0;
            _peakRate = 0;
            return current + 1;
        }
        return current;
    }
}

public sealed partial class PlayerViewModel
{
    private TvRateControl _tvRate = new();
    private TrackItem[] _tvVariants = [];
    private long _tvLock;
    public const long HighestTvQuality = -1;
    private ContinuousHls? _continuous;
    private PlaylistItem? _nativeOnly;
    private long _lastLockAttempt;
    public bool IsContinuousTv => _continuous != null;
    public bool PreferHighestTv => SettingsService.Current.IptvHighestQuality;
    private readonly HashSet<string> _failedCopies = new(StringComparer.Ordinal);
    private PlaylistItem? _automaticBackup;
    /// <summary>The channel item that last actually played, and the one an outage interrupted (reconnecting returns to it).</summary>
    private PlaylistItem? _tvPlayed, _tvInterrupted;
    private bool _tvRefused;
    [ObservableProperty] private string _tvSignal = "";
    public long LockedTvTrack => _tvLock;
    public IReadOnlyList<TrackItem> TvVariants => _tvVariants;
    public bool HasTvVariants => _tvVariants.Length > 1;

    private void ResetTvQuality(PlaylistItem item)
    {
        _continuous = null;
        _lastLockAttempt = 0;
        if (item != _nativeOnly) _nativeOnly = null;
        _tvVariants = [];
        _tvRate = new();
        TvSignal = "";
        if (_current != item)
        {
            _tvLock = item.Channel != null && PreferHighestTv ? HighestTvQuality : 0;
            if (_automaticBackup != item)
            {
                _failedCopies.Clear();
                _tvPlayed = _tvInterrupted = null;
            }
            IsTimeShifted = false;
        }
        _automaticBackup = null;
        OnPropertyChanged(nameof(TvVariants));
    }

    private void ReadTvVariants()
    {
        if (!IsChannelMode) return;
        if (_continuous is { } feed)
        {
            _tvVariants = feed.Tracks;
            RefreshContinuousChoice(feed);
            return;
        }
        bool dash = Mpv.GetString("file-format") == "dash" ||
                    (Uri.TryCreate(_current!.Source, UriKind.Absolute, out var uri) &&
                     uri.AbsolutePath.EndsWith(".mpd", StringComparison.OrdinalIgnoreCase));
        var available = VideoTracks.Where(t => !t.IsExternal && t.Height > 0 && (t.HlsRate > 0 || dash))
            .OrderBy(t => t.Height).ThenBy(t => t.HlsRate).ToArray();
        _tvVariants = available.Length > 1 ? available : [];
        if (_tvLock > 0 && _tvVariants.Length > 0 && !_tvVariants.Any(t => t.Id == _tvLock)) _tvLock = 0;
        UpdateStreamChoices();
        OnPropertyChanged(nameof(TvVariants));
    }

    private void RefreshContinuousChoice(ContinuousHls feed)
    {
        foreach (var t in feed.Tracks) t.IsSelected = t.Id == feed.TargetId;
        UpdateStreamChoices();
        OnPropertyChanged(nameof(TvVariants));
    }

    private bool RetryNativeTv()
    {
        if (_continuous == null || _current?.Channel == null || _resolveCts?.IsCancellationRequested != false) return false;
        _nativeOnly = _current;
        PlayItem(_current);
        return true;
    }

    public void SetTvQuality(long id)
    {
        if (id < HighestTvQuality) return;
        if (id > 0 && (!IsChannelMode || IsResolving || !HasMedia || !_tvVariants.Any(t => t.Id == id))) return;
        if (id != 0 && HasTvVariants && IsChannelMode && HasMedia && !IsResolving &&
            !SwitchTvTrack(id == HighestTvQuality ? _tvVariants[^1] : _tvVariants.First(t => t.Id == id)))
        {
            Osd?.Invoke(Controls.Glyphs.Warning, _continuous != null ? QualityNotAnswering : L.T("این کیفیت با صدای انتخابی سازگار نیست", "Quality unavailable with this track"));
            return;
        }
        SettingsService.Current.IptvHighestQuality = id == HighestTvQuality;
        SettingsService.Save(false);
        OnPropertyChanged(nameof(PreferHighestTv));
        _tvLock = id;
        _tvRate = new();
        OnPropertyChanged(nameof(QualityOptions));
        OnPropertyChanged(nameof(TvVariants));
    }

    private static string QualityNotAnswering => L.T("این کیفیت الان در دسترس نیست", "This quality isn't available right now");

    private bool SwitchTvTrack(TrackItem next)
    {
        if (next.IsSelected) return true;
        if (_continuous is { } feed)
        {
            if (!feed.Select(next.Id)) return false;
            RefreshContinuousChoice(feed);
            Osd?.Invoke(Controls.Glyphs.Quality, Fa.Num(next.Height!.Value) + "p");
            return true;
        }
        // Muxed HLS audio must follow the new video. Shared renditions stay selected.
        TrackItem? Matching(IEnumerable<TrackItem> tracks, TrackItem? old)
        {
            if (old == null || old.IsExternal || old.Programs.Length == 0 || next.Programs.Length == 0 ||
                old.Programs.Intersect(next.Programs).Any()) return old;
            return tracks.Where(t => !t.IsExternal && t.Programs.Intersect(next.Programs).Any())
                .OrderByDescending(t => t.Lang == old.Lang).ThenByDescending(t => t.IsDefault).FirstOrDefault();
        }
        var audio = AudioTracks.FirstOrDefault(t => t.IsSelected);
        var subs = SubtitleTracks.FirstOrDefault(t => t.IsSelected);
        var newAudio = Matching(AudioTracks, audio);
        var newSubs = Matching(SubtitleTracks, subs);
        if (audio != null && (newAudio == null || (audio.Lang != null && audio.Lang != newAudio.Lang))) return false;
        if (subs != null && (newSubs == null || (subs.Lang != null && subs.Lang != newSubs.Lang))) return false;
        if (!Mpv.SetString("vid", next.Id.ToString(CultureInfo.InvariantCulture))) return false;
        if (newAudio != null && newAudio != audio) Mpv.SetLong("aid", newAudio.Id);
        if (newSubs != null && newSubs != subs) Mpv.SetLong("sid", newSubs.Id);
        Log.Info($"tv: switching to {next.Height}p, video {next.Id}, audio {newAudio?.Id}");
        Osd?.Invoke(Controls.Glyphs.Quality, Fa.Digits(next.Height.ToString()!) + "p");
        return true;
    }

    private void SampleTv(long now, double buffer, double rate, double fps)
    {
        if (!IsChannelMode) return;
        double source = _continuous != null && VideoHeight > 0 ? VideoHeight : _tvVariants.FirstOrDefault(t => t.IsSelected)?.Height ?? VideoHeight;
        TvSignal = source > 0 ? Fa.Join([Fa.Num(source) + "p", fps > 0 ? Fa.Num(fps, "0.#") + " fps" : null]) : "";
        if (!HasTvVariants || IsTimeShifted) return;
        if (_continuous is { } feed && _tvVariants.FirstOrDefault(t => t.IsSelected)?.Id != feed.TargetId)
        {
            // the chosen quality did not answer and the stream went on in the one before it
            RefreshContinuousChoice(feed);
            if (_tvLock != 0) Osd?.Invoke(Controls.Glyphs.Warning, QualityNotAnswering);
        }
        if (_tvLock != 0)
        {
            var pinned = _tvLock == HighestTvQuality ? _tvVariants[^1] : _tvVariants.FirstOrDefault(t => t.Id == _tvLock);
            if (pinned is { IsSelected: false } && now - _lastLockAttempt > 3000)
            {
                _lastLockAttempt = now;
                SwitchTvTrack(pinned);
            }
            return;
        }
        int selected = Array.FindIndex(_tvVariants, t => t.IsSelected);
        var rates = _tvVariants.Select(t => t.HlsRate > 0 ? t.HlsRate : (long)t.Height!.Value * t.Height.Value * 5).ToArray();
        int index = _tvRate.Choose(now, buffer, rate, IsBuffering || _continuous?.Late(now, buffer) == true, selected, rates);
        if (index == selected || index < 0) return;
        // on a starved line, a quality that does not answer must not hide the ones below it
        while (!SwitchTvTrack(_tvVariants[index]) && _continuous != null && index < selected && index > 0) index--;
    }

    public void SetTvBuffer(int mode)
    {
        SettingsService.Current.IptvBufferMode = Math.Clamp(mode, 0, 2);
        SettingsService.Save(false);
        if (!IsChannelMode) return;
        ApplyTvCache();
        _tvRate = new();
    }

    private void ApplyTvCache()
    {
        foreach (var (key, value) in TvCacheOptions()) Mpv.SetString("file-local-options/" + key, value);
    }

    private IEnumerable<(string, string)> TvCacheOptions()
    {
        int seconds = new[] { 3, 8, 20 }[Math.Clamp(SettingsService.Current.IptvBufferMode, 0, 2)];
        var duration = (Hearing ? 30 : seconds).ToString(CultureInfo.InvariantCulture); // subtitles from the sound keep the channel some seconds back
        yield return ("cache-secs", duration);
        yield return ("demuxer-readahead-secs", duration);
        yield return ("cache-pause-wait", seconds > 10 ? "3" : seconds < 5 ? "0.4" : "1");
    }

    internal static bool SameStation(IptvChannel a, IptvChannel b)
    {
        static string Stem(string s) => string.Join(" ", QualityTag.Replace(s, " ").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return !string.IsNullOrWhiteSpace(a.TvgId) && a.TvgId == b.TvgId && a.Group == b.Group &&
            a.Url != b.Url && Stem(a.Name).Length > 0 && Stem(a.Name).Equals(Stem(b.Name), StringComparison.OrdinalIgnoreCase);
    }

    private void NoteTvPlaying(PlaylistItem item)
    {
        _tvPlayed = item;
        _tvInterrupted = null;
    }

    /// <summary>A channel that was playing ended or could not be reopened: remember it before trying other feeds.</summary>
    private void NoteTvDrop(bool openFailed)
    {
        if (_current?.Channel == null) return;
        if (_current == _tvPlayed) _tvInterrupted = _current;
        // The server itself said no (expired link, removed channel): reconnecting would only repeat that.
        if (_current == _tvInterrupted) _tvRefused = openFailed && Recent(_lastHttpAt, 20);
        // Feeds that failed long ago may work again; a channel that ends right after opening keeps the limit.
        if (!openFailed && !Recent(_channelLoadedAt, 60)) _failedCopies.Clear();
    }

    /// <summary>
    /// No feed of the station answers although it was playing: the connection is down, not the channel.
    /// Go back to the interrupted feed with the usual growing delays instead of reporting a dead channel.
    /// </summary>
    private bool TryResumeStation()
    {
        if (_current?.Channel == null || _tvInterrupted is not { } item || _tvRefused) return false;
        foreach (var url in _failedCopies) IptvService.MarkWorking(url);
        _failedCopies.Clear();
        _nativeOnly = null;
        if (ScheduleReconnect(item, "no feed of the station answers")) return true;
        _tvInterrupted = null;
        return false;
    }

    private bool TryTvBackup()
    {
        if (!SettingsService.Current.IptvFailover || _current?.Channel is not { } from ||
            _failedCopies.Count >= 3 || IsTimeShifted || _tvLock > 0) return false;
        _failedCopies.Add(from.Url);
        var alternate = Playlist.FirstOrDefault(p => p.Channel is { } c && !_failedCopies.Contains(c.Url) && SameStation(from, c));
        if (alternate == null) return false;
        _automaticBackup = alternate;
        _announceReconnected = false;
        IptvService.MarkFailed(from.Url);
        Osd?.Invoke(Controls.Glyphs.Globe, L.T("اتصال به پخش جایگزین همین شبکه", "Trying another feed of this station"));
        PlayItem(alternate);
        return true;
    }
}
