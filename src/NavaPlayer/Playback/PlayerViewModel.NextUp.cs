using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// "Up next": near the end of an item that has a successor, a card counts down to it (play now /
/// cancel). For series watched from a website — ".../episode/koori-part-11/" — the successor is
/// found by trying the next number in the link, checked on the server before it is offered.
/// </summary>
public sealed partial class PlayerViewModel
{
    [ObservableProperty] private bool _upNextVisible;
    [ObservableProperty] private string _upNextTitle = "";
    [ObservableProperty] private string _upNextCountdown = "";

    /// <summary>Seconds before the end at which the card appears.</summary>
    private const double UpNextLead = 20;

    private bool _upNextCancelled;
    private int _upNextShownSecond = -1;
    private PlaylistItem? _discoveredFor;

    /// <summary>
    /// The episode number in a link: "part-11", "episode_3", "ep05", "qesmat-7", "S01E05". The last
    /// match wins (a series id earlier in the path is left alone).
    /// </summary>
    internal static readonly Regex EpisodeInUrl = new(
        @"(?:(?<![a-z])(?:part|episode|ep|e|qesmat|ghesmat|gh|ghesmate|qesmate|قسمت)[-_ ]?|S\d{1,2}E)(?<n>\d{1,4})(?!\d)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.RightToLeft);

    public PlaylistItem? NextItem
    {
        get
        {
            if (_current == null || Playlist.Count < 2) return null;
            int i = Playlist.IndexOf(_current);
            if (i < 0) return null;
            if (i < Playlist.Count - 1 && !Shuffle) return Playlist[i + 1];
            return LoopPlaylist && !Shuffle ? Playlist[0] : null;
        }
    }

    private void ResetUpNext()
    {
        _upNextCancelled = false;
        _upNextShownSecond = -1;
        UpNextVisible = false;
    }

    /// <summary>Called with every position update (UI rate): shows, counts down and hides the card.</summary>
    private void UpdateUpNext()
    {
        bool want = HasMedia && !IsLive && !IsPaused && !_upNextCancelled && SettingsService.Current.AutoPlayNext
                    && SleepMinutes != -1 && Duration > 300 && Duration - Position <= UpNextLead && Duration - Position > 0.5
                    && NextItem is not null;
        if (!want)
        {
            if (UpNextVisible) UpNextVisible = false;
            return;
        }
        int secs = (int)Math.Ceiling(Duration - Position);
        if (secs != _upNextShownSecond)
        {
            _upNextShownSecond = secs;
            UpNextCountdown = L.T("شروع در ", "Starting in ") + Fa.Num(secs) + L.T(" ثانیه", " s");
        }
        if (!UpNextVisible)
        {
            UpNextTitle = NextItem!.Title;
            UpNextVisible = true;
        }
    }

    public void PlayUpNextNow()
    {
        UpNextVisible = false;
        if (NextItem is { } next) PlayItem(next);
    }

    /// <summary>Stay on this item: no card, and its end does not start the next one.</summary>
    public void CancelUpNext()
    {
        _upNextCancelled = true;
        UpNextVisible = false;
        Osd?.Invoke(Controls.Glyphs.Next, L.T("پخش خودکار قسمت بعد لغو شد", "Autoplay of the next episode canceled"));
    }

    // ------------------------------------------------------------ discovering the next web episode

    /// <summary>
    /// The same link with the episode number one higher, keeping its zero padding
    /// ("koori-part-11" → "koori-part-12", "S01E09" → "S01E10"), or null.
    /// </summary>
    public static string? NextEpisodeUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var u) || u.IsFile || YouTubeUrl.IsYouTube(url)) return null;
        var path = u.AbsolutePath;
        var m = EpisodeInUrl.Match(path);
        if (!m.Success) return null;
        var g = m.Groups["n"];
        if (!int.TryParse(g.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n >= 9999) return null;
        var next = (n + 1).ToString(CultureInfo.InvariantCulture).PadLeft(g.Value.Length, '0');
        var newPath = path[..g.Index] + next + path[(g.Index + g.Length)..];
        return new UriBuilder(u) { Path = newPath }.Uri.AbsoluteUri;
    }

    /// <summary>The current title with the episode number moved on, or one made from the link.</summary>
    private static string NextEpisodeTitle(string currentTitle, string currentUrl, string nextUrl)
    {
        var m = EpisodeInUrl.Match(new Uri(currentUrl).AbsolutePath);
        if (m.Success && int.TryParse(m.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n))
        {
            var t = Regex.Replace(currentTitle, $@"(?<!\d)0*{n}(?!\d)", (n + 1).ToString(CultureInfo.InvariantCulture), RegexOptions.None, TimeSpan.FromSeconds(1));
            if (t != currentTitle) return t;
        }
        var slug = new Uri(nextUrl).Segments.LastOrDefault(s => s.Trim('/').Length > 0)?.Trim('/') ?? nextUrl;
        slug = Uri.UnescapeDataString(slug);
        slug = Regex.Replace(slug, @"\.[a-z0-9]{2,4}$", "", RegexOptions.IgnoreCase);
        slug = Regex.Replace(slug, @"[-_.]+", " ").Trim();
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(slug);
    }

    /// <summary>After a web episode starts: if nothing is queued after it, look for the next one.</summary>
    private void DiscoverNextEpisodeSoon()
    {
        var item = _current;
        if (item == null || item.Kind != MediaKind.Url || _discoveredFor == item || NextItem != null) return;
        _discoveredFor = item;
        var nextUrl = NextEpisodeUrl(item.Source);
        // One episode's file link opened on its own: the whole series goes into the playlist.
        if (Playlist.Count == 1 && SeriesLinkFinder.CanExpand(item.Source))
        {
            _ = ExpandSeriesAsync(item, nextUrl);
            return;
        }
        if (nextUrl == null || Playlist.Any(p => p.Source == nextUrl)) return;
        _ = DiscoverAsync(item, nextUrl);
    }

    /// <summary>
    /// The other episodes of the series around the one playing, in order (the one playing keeps its
    /// place and its playback). Without them, falls back to finding just the next one.
    /// </summary>
    private async Task ExpandSeriesAsync(PlaylistItem item, string? nextUrl)
    {
        await Task.Delay(TimeSpan.FromSeconds(2)); // let the stream open first
        if (_current != item) return;
        SeriesLinkFinder.Series? series = null;
        try { series = await SeriesLinkFinder.FindAsync(item.Source, CancellationToken.None); }
        catch (Exception ex) { Log.Info("series: lookup failed: " + ex.Message); }
        if (_current != item) return;
        if (series == null)
        {
            Log.Info("series: no other episodes found for " + item.Source);
            if (nextUrl != null && !Playlist.Any(p => p.Source == nextUrl)) _ = DiscoverAsync(item, nextUrl);
            return;
        }
        _ui.Invoke(() =>
        {
            int at = Playlist.IndexOf(item);
            if (at < 0) return;
            var known = new HashSet<string>(Playlist.Select(p => p.Source), StringComparer.OrdinalIgnoreCase);
            var eps = series.Episodes;
            PlaylistItem Make(SeriesLinkFinder.Episode e) => PlaylistItem.FromUrl(e.Url, Path.GetFileNameWithoutExtension(e.Name));
            var before = eps.Take(series.CurrentIndex).Where(e => known.Add(e.Url)).Select(Make).ToList();
            var after = eps.Skip(series.CurrentIndex + 1).Where(e => known.Add(e.Url)).Select(Make).ToList();
            for (int i = 0; i < before.Count; i++) Playlist.Insert(at + i, before[i]);
            int end = at + before.Count + 1;
            for (int i = 0; i < after.Count; i++) Playlist.Insert(end + i, after[i]);
            int added = before.Count + after.Count;
            Log.Info($"series: {eps.Count} episodes ({(series.FromListing ? "folder listing" : "probed")}), {added} added around episode {eps[series.CurrentIndex].Number}");
            if (added == 0) return;
            OnPropertyChanged(nameof(NextItem));
            Osd?.Invoke(Controls.Glyphs.Code(0xE8FD), L.T("همهٔ ", "All ") + Fa.Digits(eps.Count.ToString()) + L.T(" قسمت این سریال در فهرست پخش قرار گرفت", " episodes of this series were added to the play queue"));
        });
    }

    private async Task DiscoverAsync(PlaylistItem item, string nextUrl)
    {
        await Task.Delay(TimeSpan.FromSeconds(15)); // let the current stream fill its buffer first
        if (_current != item) return;
        bool exists = await LinkExistsAsync(nextUrl, MediaEpisodeNumber(nextUrl));
        if (!exists || _current != item) { Log.Info($"next episode: {nextUrl} not found"); return; }
        _ui.Invoke(() =>
        {
            if (Playlist.Any(p => p.Source == nextUrl)) return;
            int i = Playlist.IndexOf(item);
            var next = PlaylistItem.FromUrl(nextUrl, NextEpisodeTitle(item.Title, item.Source, nextUrl));
            if (i < 0 || i >= Playlist.Count - 1) Playlist.Add(next); else Playlist.Insert(i + 1, next);
            Log.Info($"next episode: queued {nextUrl}");
            OnPropertyChanged(nameof(NextItem));
        });
    }

    private static string? MediaEpisodeNumber(string url)
    {
        var m = EpisodeInUrl.Match(new Uri(url).AbsolutePath);
        return m.Success ? m.Groups["n"].Value : null;
    }

    /// <summary>
    /// The page or file answers with success and was not redirected somewhere else (sites send a
    /// missing episode to their home page).
    /// </summary>
    private static async Task<bool> LinkExistsAsync(string url, string? mustContain)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
            using var resp = await Net.Client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (resp.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.PartialContent)) return false;
            var final = resp.RequestMessage?.RequestUri?.AbsolutePath ?? "";
            return mustContain == null || final.Contains(mustContain, StringComparison.Ordinal);
        }
        catch (Exception ex)
        {
            Log.Info("next episode check failed: " + ex.Message);
            return false;
        }
    }
}
