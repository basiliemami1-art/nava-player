using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Threading;
using NavaPlayer.Playback;
using NavaPlayer.Services;

namespace NavaPlayer.Library;

public sealed class CatalogEntry
{
    public string Path { get; set; } = "";
    public string Title { get; set; } = "";
    public string Artist { get; set; } = "";
    public string Album { get; set; } = "";
    public string Genre { get; set; } = "";
    public string? Cover { get; set; }
    public int? Year { get; set; }
    public int Track { get; set; }
    public int? Season { get; set; }
    public int? Episode { get; set; }
    public int? EpisodeEnd { get; set; }
    public string? SeriesKey { get; set; }
    public string? MetaKey { get; set; }
    public string Quality { get; set; } = "";
    public bool Audio { get; set; }
    public bool Missing { get; set; }
    public long Bytes { get; set; }
    public long Modified { get; set; }
    public string Fingerprint { get; set; } = "";
    public DateTime AddedAt { get; set; } = DateTime.UtcNow;
    [JsonIgnore] public string FileName => System.IO.Path.GetFileName(Path);
    [JsonIgnore] public string Kind => Audio ? L.T("موسیقی", "Music") : SeriesKey != null ? L.T("سریال", "Series") : L.T("فیلم", "Movie");
    [JsonIgnore] public string EpisodeText => Season.HasValue ? $"S{Season:00}E{Episode:00}" : "";
    [JsonIgnore] public string SizeText => Fa.Num(Bytes / 1048576.0, "0") + " MB";

    /// <summary>A copy (every field is a value or an immutable string, so a shallow copy is a full one).</summary>
    public CatalogEntry Clone() => (CatalogEntry)MemberwiseClone();
}

/// <summary>
/// Incremental local index; no media is moved, renamed or deleted by the catalog.
/// A folder added or the refresh button scans everything (files whose size and date did not change are
/// not read again). After that, the folder watchers report which files changed, and only those are
/// looked at: a new episode in a library of tens of thousands of files is indexed in milliseconds.
/// A folder moved or renamed, or a watcher that lost track (too many changes at once), falls back to a
/// full scan. The index is read and written off the UI thread.
/// </summary>
public static class MediaCatalog
{
    private static readonly List<FileSystemWatcher> Watchers = new();
    private static CancellationTokenSource? _scan;
    private static DispatcherTimer? _debounce;
    private static bool _stopping, _loaded;
    private static readonly object PendingGate = new();
    private static readonly HashSet<string> Pending = new(StringComparer.OrdinalIgnoreCase);
    private static bool _fullPending;
    private static int _saveGeneration;
    private static string IndexFile => System.IO.Path.Combine(AppPaths.DataDir, "media-catalog.json");
    public static IReadOnlyList<CatalogEntry> Entries { get; private set; } = Array.Empty<CatalogEntry>();
    public static bool IsScanning { get; private set; }
    public static string Status { get; private set; } = L.T("برای شروع، پوشهٔ فیلم یا موسیقی را اضافه کنید.", "To start, add a movie or music folder.");
    public static event Action? Changed;

    private static Task _load = Task.CompletedTask;

    public static void Initialize()
    {
        ConfigureWatchers();
        _load = LoadAsync();
        if (SettingsService.Current.MediaFolders.Count > 0) _ = RefreshAsync();
    }

    private static async Task LoadAsync()
    {
        try
        {
            var file = IndexFile;
            var loaded = await Task.Run(() => File.Exists(file) ? PrivateStore.ReadJson<List<CatalogEntry>>(file) : null);
            if (loaded != null && Entries.Count == 0 && !_stopping)
            {
                Entries = loaded;
                Status = StatusFor(loaded);
                Changed?.Invoke();
            }
        }
        catch (Exception ex) { Log.Warn("catalog load: " + ex.Message); }
        _loaded = true;
    }

    public static void AddFolder(string folder)
    {
        var full = System.IO.Path.GetFullPath(folder);
        if (full != System.IO.Path.GetPathRoot(full)) full = full.TrimEnd(System.IO.Path.DirectorySeparatorChar);
        if (!Directory.Exists(full)) throw new DirectoryNotFoundException(folder);
        if (!SettingsService.Current.MediaFolders.Contains(full, StringComparer.OrdinalIgnoreCase)) SettingsService.Current.MediaFolders.Add(full);
        SettingsService.Save(false); ConfigureWatchers(); _ = RefreshAsync();
    }
    public static void RemoveFolder(string folder)
    {
        SettingsService.Current.MediaFolders.RemoveAll(p => p.Equals(folder, StringComparison.OrdinalIgnoreCase));
        SettingsService.Save(false); ConfigureWatchers(); _ = RefreshAsync();
    }
    internal static bool Within(string file, string root) => file.StartsWith(root.TrimEnd('\\', '/') + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    internal static bool IsMedia(string path)
    {
        var ext = System.IO.Path.GetExtension(path);
        return PlayerViewModel.MediaExtensions.Contains(ext) && ext.ToLowerInvariant() is not (".m3u" or ".m3u8" or ".pls");
    }

    private static int _watchRound;

    private static void ConfigureWatchers()
    {
        int round;
        lock (Watchers) { round = ++_watchRound; DropWatchers(); }
        foreach (var folder in SettingsService.Current.MediaFolders.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            // a folder on another computer: with that computer off, Windows takes half a minute to say so, and this runs before the window is shown
            if (FileProbe.NetworkPlace(folder) == null) Watch(folder, round);
            else _ = Task.Factory.StartNew(() => Watch(folder, round), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }
    }

    private static void DropWatchers()
    {
        foreach (var watcher in Watchers) watcher.Dispose();
        Watchers.Clear();
    }

    private static void Watch(string folder, int round)
    {
        FileSystemWatcher? w = null;
        try
        {
            if (!Directory.Exists(folder)) return;
            w = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true, InternalBufferSize = 64 * 1024,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            w.Created += (_, e) => Note(e.FullPath, Directory.Exists(e.FullPath));
            w.Deleted += (_, e) => Note(e.FullPath, false);
            w.Changed += (_, e) => { if (IsMedia(e.FullPath)) Note(e.FullPath, false); };
            w.Renamed += (_, e) => { bool dir = Directory.Exists(e.FullPath); Note(e.OldFullPath, dir); Note(e.FullPath, dir); };
            w.Error += (_, e) => { Log.Info("catalog watch: " + e.GetException().Message + "; full scan"); Note(null, true); };
            w.EnableRaisingEvents = true;
            lock (Watchers)
                if (round == _watchRound && !_stopping) { Watchers.Add(w); w = null; }
        }
        catch (Exception ex) { Log.Info("catalog watch: " + ex.Message); }
        finally { w?.Dispose(); } // the folders were changed meanwhile, or it could not be watched
    }

    /// <summary>A watcher saw <paramref name="path"/> change (null with <paramref name="full"/>: start over).</summary>
    private static void Note(string? path, bool full)
    {
        lock (PendingGate)
        {
            if (full) _fullPending = true;
            else if (path != null && Pending.Count < 5000) Pending.Add(path);
            else if (path != null) _fullPending = true; // a flood: one scan is cheaper than thousands of looks
        }
        Schedule();
    }

    private static void Schedule()
    {
        if (_stopping) return;
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            if (_stopping) return;
            _debounce ??= new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => OnDebounce(), Application.Current.Dispatcher);
            _debounce.Stop(); _debounce.Start();
        });
    }

    private static void OnDebounce()
    {
        _debounce!.Stop();
        // the index is not loaded yet, or a scan is running: look again when it is done
        if (!_loaded || _scan != null || _updating) { _debounce.Start(); return; }
        List<string> paths;
        bool full;
        lock (PendingGate)
        {
            paths = Pending.ToList();
            full = _fullPending;
            Pending.Clear();
            _fullPending = false;
        }
        if (full) _ = RefreshAsync();
        else if (paths.Count > 0) _ = UpdateAsync(paths);
    }

    private static bool _updating;

    /// <summary>Only the files the watchers named are looked at.</summary>
    private static async Task UpdateAsync(List<string> paths)
    {
        _updating = true;
        try
        {
            var before = Entries;
            var roots = SettingsService.Current.MediaFolders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var update = await Task.Run(() => ApplyChanges(before, roots, paths));
            if (_stopping || update == null) return;
            if (!ReferenceEquals(Entries, before)) { Note(null, true); return; } // replaced meanwhile: scan again
            Entries = update.Entries;
            ApplyRenames(update.Renames);
            Status = StatusFor(update.Entries);
            Log.Info($"catalog: {paths.Count} changed path(s) looked at in {sw.ElapsedMilliseconds} ms ({update.Entries.Count} entries)");
            Changed?.Invoke();
            await SaveAsync(update.Entries);
        }
        catch (Exception ex) { Log.Warn("catalog update: " + ex.Message); Note(null, true); }
        finally { _updating = false; }
    }

    internal sealed record Update(List<CatalogEntry> Entries, List<(string From, string To)> Renames);

    /// <summary>
    /// The catalog after the named paths changed: media files that exist are indexed (unless unchanged),
    /// ones that are gone are kept as missing (or dropped when the same file turned up under a new name),
    /// and a path that is not a media file (a folder deleted) marks what was inside it missing.
    /// Null when nothing changed. <paramref name="current"/> is not modified.
    /// </summary>
    internal static Update? ApplyChanges(IReadOnlyList<CatalogEntry> current, string[] roots, IEnumerable<string> paths)
    {
        var list = current.ToList();
        var at = new Dictionary<string, int>(list.Count, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < list.Count; i++) at.TryAdd(list[i].Path, i);
        var added = new List<CatalogEntry>();
        var drop = new HashSet<int>();
        bool changed = false;

        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!roots.Any(r => Within(path, r))) continue;
            bool known = at.TryGetValue(path, out int i) && i >= 0;
            if (IsMedia(path) && File.Exists(path))
            {
                FileInfo info;
                try { info = new FileInfo(path); _ = info.Length; } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                if (known && !list[i].Missing && list[i].Bytes == info.Length && list[i].Modified == info.LastWriteTimeUtc.Ticks && (list[i].Audio || list[i].MetaKey != null)) continue;
                CatalogEntry entry;
                try { entry = Index(path, info); } catch (IOException) { continue; } catch (UnauthorizedAccessException) { continue; }
                if (known) { entry.AddedAt = list[i].AddedAt; list[i] = entry; }
                else { added.Add(entry); at[path] = -1; }
                changed = true;
            }
            else if (IsMedia(path))
            {
                if (known && !list[i].Missing) { list[i] = CopyMissing(list[i]); changed = true; }
            }
            else
            {
                // a folder (or another file) went away: what the catalog had inside it, if it is gone too
                for (int k = 0; k < list.Count; k++)
                    if (!list[k].Missing && Within(list[k].Path, path) && !File.Exists(list[k].Path)) { list[k] = CopyMissing(list[k]); changed = true; }
            }
        }

        // a file that turned up under a new name, with the same content as one that went missing, is that file
        var renames = new List<(string, string)>();
        if (added.Count > 0)
        {
            var missingByPrint = new Dictionary<string, List<int>>();
            for (int k = 0; k < list.Count; k++)
                if (list[k].Missing && list[k].Fingerprint.Length > 0)
                {
                    if (!missingByPrint.TryGetValue(list[k].Fingerprint, out var l)) missingByPrint[list[k].Fingerprint] = l = new List<int>();
                    l.Add(k);
                }
            foreach (var entry in added)
            {
                if (entry.Fingerprint.Length == 0 || !missingByPrint.TryGetValue(entry.Fingerprint, out var prior) || prior.Count != 1 || drop.Contains(prior[0])) continue;
                var old = list[prior[0]];
                if (File.Exists(old.Path)) continue;
                entry.AddedAt = old.AddedAt;
                drop.Add(prior[0]);
                renames.Add((old.Path, entry.Path));
            }
        }
        if (!changed && drop.Count == 0) return null;

        var result = new List<CatalogEntry>(list.Count + added.Count);
        for (int k = 0; k < list.Count; k++) if (!drop.Contains(k)) result.Add(list[k]);
        if (added.Count > 16) { result.AddRange(added); result.Sort((a, b) => NaturalComparer.Instance.Compare(a.Path, b.Path)); }
        else
            foreach (var entry in added)
            {
                int pos = result.BinarySearch(entry, EntryOrder.Instance);
                result.Insert(pos < 0 ? ~pos : pos, entry);
            }
        return new Update(result, renames);
    }

    private sealed class EntryOrder : IComparer<CatalogEntry>
    {
        public static readonly EntryOrder Instance = new();
        public int Compare(CatalogEntry? a, CatalogEntry? b) => NaturalComparer.Instance.Compare(a?.Path, b?.Path);
    }

    private static int _refreshGeneration;
    private static Task _latestRefresh = Task.CompletedTask;

    /// <summary>
    /// Rescans the folders. The newest request wins: an older one that has not started yet steps aside, and
    /// every caller's task completes only when the newest scan has finished.
    /// </summary>
    public static Task RefreshAsync()
    {
        int generation = Interlocked.Increment(ref _refreshGeneration);
        var task = RefreshCoreAsync(generation);
        _latestRefresh = task;
        return UntilLatestAsync(task);
    }

    private static async Task UntilLatestAsync(Task task)
    {
        await task;
        while (_latestRefresh != task) { task = _latestRefresh; await task; }
    }

    private static async Task RefreshCoreAsync(int generation)
    {
        // what was indexed before is the base of the scan (unchanged files are not read again)
        if (!_load.IsCompleted) await _load;
        // a newer request came in while this one waited: that one scans
        if (generation != Volatile.Read(ref _refreshGeneration)) return;
        _scan?.Cancel();
        var cts = _scan = new CancellationTokenSource();
        var roots = SettingsService.Current.MediaFolders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var old = Entries.GroupBy(e => e.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        IsScanning = true; Status = L.T("در حال بررسی پوشه‌ها…", "Scanning folders…"); Changed?.Invoke();
        // the watchers' changes are part of this scan
        lock (PendingGate) { Pending.Clear(); _fullPending = false; }
        try
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var (result, renames) = await Task.Run(() => Scan(roots, old, cts.Token), cts.Token);
            if (cts.IsCancellationRequested || _stopping) return;
            Entries = result;
            ApplyRenames(renames);
            Log.Info($"catalog: full scan in {sw.ElapsedMilliseconds} ms ({result.Count} entries)");
            Status = StatusFor(result);
            if (_scan == cts) { _scan = null; IsScanning = false; }
            Changed?.Invoke();
            await SaveAsync(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Status = L.T("بررسی پوشه کامل نشد: ", "The folder scan didn't finish: ") + ex.Message; Log.Warn("catalog scan: " + ex.Message); }
        finally { if (_scan == cts) { _scan = null; IsScanning = false; Changed?.Invoke(); } cts.Dispose(); }
    }

    private static string StatusFor(IReadOnlyList<CatalogEntry> entries)
    {
        int missing = entries.Count(e => e.Missing);
        return Fa.Num(entries.Count - missing) + L.T(" رسانه، ", " items · ") + Fa.Num(missing) + L.T(" فایل در دسترس نیست", " files unavailable");
    }

    /// <summary>A file renamed inside an indexed folder keeps its watch position.</summary>
    private static void ApplyRenames(List<(string From, string To)> renames)
    {
        foreach (var (from, to) in renames)
        {
            var history = HistoryService.Items.FirstOrDefault(h => h.Source.Equals(from, StringComparison.OrdinalIgnoreCase));
            MediaProgressStore.Rename(from, to);
            if (history != null) { history.Source = to; history.Key = HistoryService.KeyFor(to); HistoryService.Save(); }
        }
    }

    /// <summary>Written off the UI thread; a newer save replaces one not yet written.</summary>
    private static Task SaveAsync(List<CatalogEntry> entries)
    {
        int generation = Interlocked.Increment(ref _saveGeneration);
        var file = IndexFile;
        return Task.Run(() =>
        {
            if (generation != Volatile.Read(ref _saveGeneration)) return;
            var json = JsonSerializer.Serialize(entries);
            lock (IndexWriteGate)
            {
                if (generation != Volatile.Read(ref _saveGeneration)) return;
                try { PrivateStore.Write(file, json); }
                catch (Exception ex) { Log.Warn("catalog save: " + ex.Message); }
            }
        });
    }

    private static CatalogEntry Index(string path, FileInfo info)
    {
        var parsed = PlayerViewModel.IsAudioFile(path) ? null : MediaNameParser.Parse(path);
        var entry = new CatalogEntry { Path = path, Title = parsed?.Title ?? System.IO.Path.GetFileNameWithoutExtension(path), Audio = PlayerViewModel.IsAudioFile(path),
            Bytes = info.Length, Modified = info.LastWriteTimeUtc.Ticks, Year = parsed?.Year, Season = parsed?.Season, Episode = parsed?.Episode,
            EpisodeEnd = parsed?.EpisodeEnd, SeriesKey = parsed?.IsSeries == true ? parsed.Key : null, MetaKey = parsed?.Key, Quality = parsed?.Resolution ?? "", Fingerprint = Fingerprint(path) };
        if (entry.Audio) MusicTagReader.Read(entry);
        return entry;
    }

    /// <summary>One file from outside the library's folders (a song in a play list), without adding it to the library.</summary>
    internal static CatalogEntry Describe(string path)
    {
        try { if (new FileInfo(path) is { Exists: true } info) return Index(path, info); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { Log.Info("describe: " + ex.GetType().Name); }
        return new CatalogEntry { Path = path, Title = System.IO.Path.GetFileNameWithoutExtension(path), Audio = true, Missing = true };
    }

    private static (List<CatalogEntry>, List<(string, string)>) Scan(string[] roots, Dictionary<string, CatalogEntry> old, CancellationToken ct)
    {
        var result = new Dictionary<string, CatalogEntry>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System };
        foreach (var root in roots)
        {
            ct.ThrowIfCancellationRequested();
            if (!Directory.Exists(root))
            {
                foreach (var previous in old.Values.Where(e => Within(e.Path, root))) result[previous.Path] = CopyMissing(previous);
                continue;
            }
            try
            {
                foreach (var path in Directory.EnumerateFiles(root, "*", options))
                {
                    ct.ThrowIfCancellationRequested();
                    if (!IsMedia(path)) continue;
                    try
                    {
                        var info = new FileInfo(path);
                        if (old.TryGetValue(path, out var previous) && previous.Bytes == info.Length && previous.Modified == info.LastWriteTimeUtc.Ticks && (previous.Audio || previous.MetaKey != null))
                        {
                            var copy = previous.Clone(); copy.Missing = false;
                            if (copy.Audio && copy.Cover != null && !File.Exists(copy.Cover)) { copy.Cover = null; MusicTagReader.Read(copy); }
                            result[path] = copy; continue;
                        }
                        result[path] = Index(path, info);
                    }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        // files new to the catalog, by content: a missing record whose content turned up again is a rename
        var newByPrint = new Dictionary<string, List<CatalogEntry>>();
        foreach (var e in result.Values)
            if (!e.Missing && !old.ContainsKey(e.Path) && e.Fingerprint.Length > 0)
            {
                if (!newByPrint.TryGetValue(e.Fingerprint, out var l)) newByPrint[e.Fingerprint] = l = new List<CatalogEntry>();
                l.Add(e);
            }
        var gone = old.Values.Where(e => roots.Any(r => Within(e.Path, r)) && !result.ContainsKey(e.Path)).ToList();
        var goneByPrint = gone.Where(e => e.Fingerprint.Length > 0).GroupBy(e => e.Fingerprint).ToDictionary(g => g.Key, g => g.Count());
        var renames = new List<(string, string)>();
        foreach (var previous in gone)
        {
            // keep missing records only when no renamed copy has been found
            if (previous.Fingerprint.Length > 0 && newByPrint.TryGetValue(previous.Fingerprint, out var copies))
            {
                if (copies.Count == 1 && goneByPrint[previous.Fingerprint] == 1 && !File.Exists(previous.Path))
                {
                    copies[0].AddedAt = previous.AddedAt;
                    renames.Add((previous.Path, copies[0].Path));
                }
                continue;
            }
            result[previous.Path] = CopyMissing(previous);
        }
        return (result.Values.OrderBy(e => e.Path, NaturalComparer.Instance).ToList(), renames);
    }
    private static CatalogEntry CopyMissing(CatalogEntry entry)
    {
        var copy = entry.Clone(); copy.Missing = true; return copy;
    }
    private static readonly object IndexWriteGate = new();
    private static string Fingerprint(string path)
    {
        using var stream = File.OpenRead(path);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var data = new byte[65536]; int n = stream.Read(data); sha.AppendData(data, 0, n);
        if (stream.Length > data.Length) { stream.Position = Math.Max(data.Length, stream.Length - data.Length); n = stream.Read(data); sha.AppendData(data, 0, n); }
        sha.AppendData(BitConverter.GetBytes(stream.Length)); return Convert.ToHexString(sha.GetHashAndReset());
    }
    public static void Shutdown()
    {
        _stopping = true; _scan?.Cancel(); _debounce?.Stop(); lock (Watchers) DropWatchers();
    }
}
