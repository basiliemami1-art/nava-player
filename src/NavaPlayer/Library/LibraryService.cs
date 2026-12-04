using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Services;

namespace NavaPlayer.Library;

/// <summary>One poster on the home page: a movie, or a show with every episode watched so far.</summary>
public sealed partial class ShelfItem : ObservableObject
{
    public required string Key { get; init; }
    public required MediaMeta Meta { get; init; }
    public required List<HistoryEntry> Entries { get; init; }

    public HistoryEntry Latest => Entries[0];
    public bool IsSeries => Meta.IsSeries;
    public string Title => Meta.DisplayTitle;
    public string? Poster => Meta.PosterFile;
    public string RatingText => Meta.RatingText;
    public double Progress => Latest.Progress;
    public string KindGlyph => IsSeries ? "\uE7F4" : "\uE8B2";

    public string Line2
    {
        get
        {
            if (IsSeries)
            {
                // where the viewer is; the full episode list is one click away
                var e = Latest;
                return e.Season is { } s && e.Episode is { } n ? L.T($"فصل {Fa.Num(s)} · قسمت {Fa.Num(n)}", $"Season {Fa.Num(s)} · Episode {Fa.Num(n)}") : Meta.YearText;
            }
            return Fa.Join(new[] { Meta.YearText, Meta.GenresFa.FirstOrDefault() });
        }
    }

    /// <summary>"سریال" / finished check on the poster corner.</summary>
    public string? Badge => IsSeries ? L.T("سریال", "Series") : Latest.IsFinished ? L.T("دیده شد", "Watched") : null;
}

public static class LibraryService
{
    private const int MaxShelf = 40;
    private static DispatcherTimer? _rebuildTimer;
    private static bool _backfillStarted;

    public static ObservableCollection<ShelfItem> Shelf { get; } = new();
    public static event Action? ShelfChanged;

    private static Dispatcher Ui => Application.Current.Dispatcher;

    public static void Initialize()
    {
        HistoryService.Items.CollectionChanged += (_, _) => ScheduleRebuild();
        MetadataService.Changed += m => Ui.BeginInvoke(() => OnMetaChanged(m));
        Rebuild();
        // Entries watched before recognition existed (or while offline) are recognised quietly.
        Ui.BeginInvoke(() => _ = BackfillAsync(), DispatcherPriority.ApplicationIdle);
    }

    /// <summary>Links a history entry to what it was recognised as.</summary>
    public static void Attach(HistoryEntry e, ParsedName p, MediaMeta? m)
    {
        e.MetaKey = p.Key;
        e.Season = p.Season;
        e.Episode = p.Episode;
        e.EpisodeLabel = p.IsSeries ? EpisodeLabel(p.Season, p.Episode, p.EpisodeEnd) : null;
        if (m != null)
        {
            e.DisplayTitle = m.DisplayTitle;
            e.Poster = m.PosterFile;
        }
        HistoryService.Save();
        ScheduleRebuild();
    }

    public static string EpisodeLabel(int? season, int? episode, int? episodeEnd = null) =>
        L.T($"فصل {Fa.Num(season ?? 1)} · قسمت {Fa.Num(episode ?? 0)}", $"Season {Fa.Num(season ?? 1)} · Episode {Fa.Num(episode ?? 0)}") + (episodeEnd is { } e2 ? "–" + Fa.Num(e2) : "");

    private static void OnMetaChanged(MediaMeta m)
    {
        // a definite "no match" also clears a title remembered from an earlier (wrong) match
        foreach (var e in HistoryService.Items.Where(h => h.MetaKey == m.Key))
        {
            e.DisplayTitle = m.Found ? m.DisplayTitle : null;
            e.Poster = m.Found ? m.PosterFile : null;
        }
        HistoryService.Save();
        ScheduleRebuild();
    }

    /// <summary>Titles or the Persian-title preference changed.</summary>
    public static void Refresh()
    {
        foreach (var e in HistoryService.Items.Where(h => h.MetaKey != null))
            if (MetadataService.Peek(e.MetaKey!) is { } m) { e.DisplayTitle = m.DisplayTitle; e.Poster = m.PosterFile; }
            else { e.DisplayTitle = null; e.Poster = null; }
        Rebuild();
    }

    private static void ScheduleRebuild()
    {
        _rebuildTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) =>
        {
            _rebuildTimer!.Stop();
            Rebuild();
        }, Ui);
        _rebuildTimer.Stop();
        _rebuildTimer.Start();
    }

    public static void Rebuild()
    {
        var items = new List<ShelfItem>();
        if (MetadataService.Enabled)
        {
            foreach (var g in HistoryService.Items.Where(h => h.Kind == "file" && h.MetaKey != null).GroupBy(h => h.MetaKey!))
            {
                if (MetadataService.Peek(g.Key) is not { } meta) continue;
                var entries = g.OrderByDescending(h => h.LastPlayed).ToList();
                items.Add(new ShelfItem { Key = g.Key, Meta = meta, Entries = entries });
            }
        }
        items = items.OrderByDescending(i => i.Latest.LastPlayed).Take(MaxShelf).ToList();
        Shelf.Clear();
        foreach (var i in items) Shelf.Add(i);
        ShelfChanged?.Invoke();
    }

    /// <summary>Recognise the history again (after clearing the cache or turning recognition back on).</summary>
    public static void Rescan()
    {
        if (_backfillStarted) { _rescanRequested = true; return; }
        _ = BackfillAsync();
    }

    private static bool _rescanRequested;

    private static async Task BackfillAsync()
    {
        if (_backfillStarted || !MetadataService.Enabled) return;
        _backfillStarted = true;
        try
        {
            do
            {
                _rescanRequested = false;
                await BackfillPassAsync();
            } while (_rescanRequested && MetadataService.Enabled);
        }
        catch (Exception ex) { Log.Warn("library backfill stopped: " + ex.Message); }
        finally { _backfillStarted = false; }
    }

    private static async Task BackfillPassAsync()
    {
        var todo = HistoryService.Items.Where(h => h.Kind is "file" or "url").ToList();
        var unanswered = new List<(HistoryEntry Entry, ParsedName Parsed)>();
        foreach (var e in todo)
        {
            var p = MetadataService.ParseFile(e.Source);
            if (p == null)
            {
                if (e.MetaKey != null || e.DisplayTitle != null) Detach(e);
                continue;
            }
            var m = MetadataService.Peek(p.Key);
            if (e.MetaKey != p.Key || m != null) Attach(e, p, m);
            if (m != null && !m.EnrichPending) continue;
            if (!await FetchGentlyAsync(e, p)) unanswered.Add((e, p));
        }
        // offline or rate-limited on the first pass: one more try once the sources are willing
        if (unanswered.Count == 0) return;
        await Task.Delay(MetadataService.SourcesCooldown + TimeSpan.FromSeconds(20));
        foreach (var (e, p) in unanswered) await FetchGentlyAsync(e, p);
    }

    /// <summary>The file being played goes first; then one title at a time. false = no answer (offline).</summary>
    private static async Task<bool> FetchGentlyAsync(HistoryEntry e, ParsedName p)
    {
        while (MetadataService.IsFetching) await Task.Delay(500);
        var m = await MetadataService.GetAsync(p);
        bool answered = m != null || MetadataService.HasAnswer(p.Key);
        if (m != null) Attach(e, p, m);
        else if (answered && (e.DisplayTitle != null || e.Poster != null))
        {
            // definitely not a known title (any earlier match was wrong)
            e.DisplayTitle = null;
            e.Poster = null;
            HistoryService.Save();
            ScheduleRebuild();
        }
        await Task.Delay(1500);
        return answered;
    }

    public static void Detach(HistoryEntry e)
    {
        e.MetaKey = null;
        e.Season = e.Episode = null;
        e.EpisodeLabel = null;
        e.DisplayTitle = null;
        e.Poster = null;
        HistoryService.Save();
        ScheduleRebuild();
    }

    // ------------------------------------------------------------ episodes on disk

    /// <summary>A local episode file of a show, with what is known about it.</summary>
    public sealed record EpisodeFile(string Path, int Season, int Episode, int? EpisodeEnd, string? NameHint);

    /// <summary>
    /// Episode files of the show that <paramref name="anyEpisode"/> belongs to: its folder, and the
    /// other season folders next to it ("Show/Season 1", "Show/Season 2").
    /// </summary>
    public static List<EpisodeFile> FindEpisodes(string anyEpisode, string showKey)
    {
        var result = new List<EpisodeFile>();
        try
        {
            var dir = Path.GetDirectoryName(anyEpisode);
            if (dir == null || !Directory.Exists(dir)) return result;
            var dirs = new List<string> { dir };
            var parent = Path.GetDirectoryName(dir);
            if (parent != null && MediaNameParser.IsSeasonFolder(Path.GetFileName(dir)))
            {
                // "Show/Season 2/…": the other seasons sit next to it
                foreach (var d in Directory.EnumerateDirectories(parent))
                    if (MediaNameParser.IsSeasonFolder(Path.GetFileName(d)) && !dirs.Contains(d, StringComparer.OrdinalIgnoreCase)) dirs.Add(d);
            }
            foreach (var d in dirs)
            {
                foreach (var f in Directory.EnumerateFiles(d))
                {
                    var ext = Path.GetExtension(f);
                    if (!Playback.PlayerViewModel.MediaExtensions.Contains(ext) || Playback.PlayerViewModel.IsAudioFile(f)) continue;
                    var p = MediaNameParser.Parse(f);
                    if (p is not { IsSeries: true } || p.Key != showKey) continue;
                    result.Add(new EpisodeFile(f, p.Season ?? 1, p.Episode!.Value, p.EpisodeEnd, p.EpisodeTitle));
                }
            }
        }
        catch (Exception ex) { Log.Info("episode scan failed: " + ex.Message); }
        return result.GroupBy(e => (e.Season, e.Episode)).Select(g => g.First())
                     .OrderBy(e => e.Season).ThenBy(e => e.Episode).ToList();
    }
}
