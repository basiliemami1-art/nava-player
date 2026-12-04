using System.IO;
using System.Text.Json;

namespace NavaPlayer.Services;

/// <summary>The library's watch state outlives the short recent-history list.</summary>
public static class MediaProgressStore
{
    public sealed record Progress(string Source, string Title, double Position, double Duration, DateTime LastPlayed);
    private static readonly object Gate = new();
    private static Dictionary<string, Progress> _items = new(StringComparer.Ordinal);
    private static Timer? _save;
    private static string FilePath => Path.Combine(AppPaths.DataDir, "media-progress.json");
    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath)) _items = (JsonSerializer.Deserialize<List<Progress>>(File.ReadAllText(FilePath)) ?? new()).GroupBy(p => HistoryService.KeyFor(p.Source)).ToDictionary(g => g.Key, g => g.OrderByDescending(p => p.LastPlayed).First(), StringComparer.Ordinal);
            foreach (var history in HistoryService.Items) Remember(history);
        }
        catch (Exception ex) { Log.Warn("library progress load: " + ex.Message); }
    }
    public static void Remember(HistoryEntry entry)
    {
        lock (Gate) _items[HistoryService.KeyFor(entry.Source)] = new(entry.Source, entry.Title, entry.Position, entry.Duration, entry.LastPlayed);
        _save ??= new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
        _save.Change(800, Timeout.Infinite);
    }
    public static HistoryEntry? Find(string source)
    {
        lock (Gate) return _items.TryGetValue(HistoryService.KeyFor(source), out var p)
            ? new HistoryEntry { Key = HistoryService.KeyFor(source), Source = source, Title = p.Title, Position = p.Position, Duration = p.Duration, LastPlayed = p.LastPlayed } : null;
    }
    public static void Rename(string before, string after)
    {
        lock (Gate)
        {
            if (_items.Remove(HistoryService.KeyFor(before), out var p)) _items[HistoryService.KeyFor(after)] = p with { Source = after };
        }
    }
    public static void SaveNow()
    {
        lock (Gate)
        {
            try { var tmp = FilePath + ".tmp"; File.WriteAllText(tmp, JsonSerializer.Serialize(_items.Values.OrderByDescending(p => p.LastPlayed).Take(20000))); File.Move(tmp, FilePath, true); }
            catch (Exception ex) { Log.Warn("library progress save: " + ex.Message); }
        }
    }
}
