using System.IO;
using System.Text.Json;
using System.Windows.Threading;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

public sealed partial class PlayerViewModel
{
    private DispatcherTimer? _queueSave;
    private sealed record QueueEntry(string Source, string Title, MediaKind Kind, double Duration, List<string>? Subtitles = null);
    private sealed record QueueState(List<QueueEntry> Items, string? Current);

    private void InitPlaylistPersistence()
    {
        _queueSave = new DispatcherTimer(TimeSpan.FromMilliseconds(600), DispatcherPriority.Background, (_, _) => SaveQueueNow(), _ui);
        _queueSave.Stop();
        try
        {
            if (File.Exists(AppPaths.PlaylistFile))
            {
                var saved = PrivateStore.ReadJson<QueueState>(AppPaths.PlaylistFile);
                if (saved != null)
                    foreach (var entry in saved.Items.Take(5000))
                    {
                        var item = entry.Kind == MediaKind.File ? PlaylistItem.FromPath(entry.Source) : PlaylistItem.FromUrl(entry.Source, entry.Title, entry.Duration);
                        item.Title = entry.Title; item.Duration = entry.Duration;
                        if (entry.Subtitles != null)
                            item.AttachedSubtitles.AddRange(entry.Subtitles.Where(s => Path.IsPathFullyQualified(s) &&
                                SubtitleExtensions.Contains(Path.GetExtension(s))).Distinct(StringComparer.OrdinalIgnoreCase));
                        Playlist.Add(item);
                    }
            }
        }
        catch (Exception ex) { Log.Warn("restore queue: " + ex.Message); }
        Playlist.CollectionChanged += (_, _) => { _queueSave.Stop(); _queueSave.Start(); };
    }
    private void SaveQueueNow()
    {
        _queueSave?.Stop();
        if (Playlist.Any(i => i.Channel != null)) return;
        try
        {
            // Live channels are rebuilt from their source and must not leak account links into a saved queue.
            var state = new QueueState(Playlist.Where(i => i.Channel == null).Take(5000)
                .Select(i => new QueueEntry(i.Source, i.Title, i.Kind, i.Duration, i.AttachedSubtitles)).ToList(), _current?.Source);
            PrivateStore.Write(AppPaths.PlaylistFile, JsonSerializer.Serialize(state));
        }
        catch (Exception ex) { Log.Warn("save queue: " + ex.Message); }
    }
    public int RemoveQueueDuplicates()
    {
        static string Identity(PlaylistItem item) => item.Kind == MediaKind.File ? item.Source.ToUpperInvariant() : item.Source;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var duplicates = Playlist.Where(i => !seen.Add(Identity(i))).ToList();
        foreach (var item in duplicates)
        {
            if (item == _current)
            {
                var previous = Playlist.FirstOrDefault(i => i != item && Identity(i) == Identity(item));
                if (previous != null) Playlist.Remove(previous);
            }
            else Playlist.Remove(item);
        }
        return duplicates.Count;
    }
    public void SortQueue(bool byLength = false)
    {
        var ordered = byLength ? Playlist.OrderBy(i => i.Duration).ToList()
            : Playlist.OrderBy(i => i.Title, NaturalComparer.Instance).ToList();
        Playlist.ReplaceWith(ordered);
    }
    public void ImportQueue(string path, bool append = false)
    {
        var entries = new List<PlaylistItem>();
        string? title = null;
        foreach (var raw in File.ReadLines(path).Take(15000))
        {
            var line = raw.Trim();
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase)) { title = line.Contains(',') ? line[(line.IndexOf(',') + 1)..] : null; continue; }
            if (line.Length == 0 || line.StartsWith('#')) continue;
            PlaylistItem item;
            if (Uri.TryCreate(line, UriKind.Absolute, out var uri) && !uri.IsFile)
            {
                if (uri.Scheme is not ("http" or "https" or "rtsp" or "rtmp")) continue;
                item = PlaylistItem.FromUrl(line, title);
            }
            else
            {
                var file = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(path)!, line));
                item = PlaylistItem.FromPath(file);
                if (!string.IsNullOrWhiteSpace(title)) item.Title = title;
            }
            entries.Add(item); title = null;
            if (entries.Count >= 5000) break;
        }
        if (!append) ClearPlaylist();
        foreach (var item in entries) Playlist.Add(item);
        Osd?.Invoke("\uE8FD", Fa.Num(entries.Count) + L.T(" مورد در فهرست آماده است؛ برای پخش انتخاب کنید", " items are ready in the list; choose one to play"));
    }
    public void PlayCatalog(IEnumerable<string> sources, string? start = null, bool append = false)
    {
        var files = sources.Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).Take(5000).ToList();
        if (files.Count == 0) return;
        int index = start == null ? 0 : files.FindIndex(f => f.Equals(start, StringComparison.OrdinalIgnoreCase));
        if (index < 0)
        {
            if (!File.Exists(start)) { ErrorText = L.T("فایل انتخابی در دسترس نیست", "Selected file unavailable"); return; }
            if (files.Count == 5000) files.RemoveAt(files.Count - 1);
            index = files.Count;
            files.Add(start);
        }
        var added = files.Select(PlaylistItem.FromPath).ToList();
        Playlist.ReplaceWith(append ? Playlist.Concat(added) : added);
        if (!append || !HasMedia) PlayItem(added[index]);
    }
}
