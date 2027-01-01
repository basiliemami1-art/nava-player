using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NavaPlayer.Services;

/// <summary>One scene bookmark on a media timeline.</summary>
public sealed partial class BookmarkItem : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    [ObservableProperty] private double _time;
    [ObservableProperty] private string _label = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    /// <summary>Size of the file (bytes) and length of the film (seconds): how a moved file is told from another one of the same name.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FileSize { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public double Length { get; set; }

    [JsonIgnore] public string TimeText => Fa.Time(Time, Time >= 3600);
    [JsonIgnore] public string DisplayLine => string.IsNullOrWhiteSpace(Label) ? TimeText : TimeText + L.Sep + Label;

    partial void OnTimeChanged(double value)
    {
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(DisplayLine));
    }

    partial void OnLabelChanged(string value) => OnPropertyChanged(nameof(DisplayLine));
}

/// <summary>
/// Scene bookmarks of each film, kept by its full path or address (<see cref="PrivateStore"/>, only on this PC).
/// Films that merely share a file name never share bookmarks; a file that was moved takes its own along
/// (<see cref="AdoptMoved"/>).
/// </summary>
public static class BookmarkService
{
    private static readonly object Sync = new();
    private static Dictionary<string, List<BookmarkItem>>? _store;

    public static event Action<string>? Changed;

    // parts of a link that differ on every visit although the film is the same
    private static readonly HashSet<string> Passing = new(StringComparer.OrdinalIgnoreCase)
    {
        "token", "access_token", "auth", "auth_key", "expires", "expire", "exp", "e", "st", "sig", "signature", "sign", "md5", "hash", "hmac", "hdnts", "hdnea",
        "policy", "key-pair-id", "nonce", "session", "sessionid", "api_key", "deviceid", "playsessionid", "ts", "timestamp", "ip",
    };

    public static string NormalizeKey(string? source)
    {
        if (string.IsNullOrWhiteSpace(source)) return "";
        source = source.Trim();
        if (Uri.TryCreate(source, UriKind.Absolute, out var u) && !u.IsFile)
        {
            if (YouTubeUrl.VideoId(source) is { } id) return "yt:" + id;
            var kept = u.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !Passing.Contains(p.Split('=')[0]) && !p.StartsWith("X-Amz-", StringComparison.OrdinalIgnoreCase)).ToArray();
            return u.Scheme + "://" + u.Authority.ToLowerInvariant() + u.AbsolutePath + (kept.Length > 0 ? "?" + string.Join("&", kept) : "");
        }
        try { return Path.GetFullPath(u is { IsFile: true } ? u.LocalPath : source).ToUpperInvariant(); }
        catch { return source.ToUpperInvariant(); }
    }

    private static Dictionary<string, List<BookmarkItem>> EnsureLoaded()
    {
        lock (Sync)
        {
            if (_store != null) return _store;
            try
            {
                if (File.Exists(AppPaths.BookmarksFile))
                    _store = PrivateStore.ReadJson<Dictionary<string, List<BookmarkItem>>>(AppPaths.BookmarksFile);
            }
            catch (Exception ex) { Log.Warn("bookmarks load: " + ex.Message); }
            return _store ??= new Dictionary<string, List<BookmarkItem>>(StringComparer.Ordinal);
        }
    }

    /// <summary>Forgets what is in memory, as a restart would (for the checks).</summary>
    internal static void Reload() { lock (Sync) _store = null; }

    private static void SaveLocked()
    {
        if (_store == null) return;
        try
        {
            PrivateStore.Write(AppPaths.BookmarksFile, JsonSerializer.Serialize(_store));
        }
        catch (Exception ex) { Log.Warn("bookmarks save: " + ex.Message); }
    }

    public static List<BookmarkItem> GetFor(string? source)
    {
        var key = NormalizeKey(source);
        if (key.Length == 0) return new List<BookmarkItem>();
        lock (Sync)
            return EnsureLoaded().TryGetValue(key, out var list) ? list.OrderBy(b => b.Time).Select(Clone).ToList() : new List<BookmarkItem>();
    }

    /// <summary>
    /// The film was moved to another folder, or its link has a new address: its bookmarks follow. Only when it is surely the
    /// same film: the old file is gone (and its drive is there to say so), the size is equal, and nothing else fits.
    /// Looks at files, so not for the interface thread. True when bookmarks came along.
    /// </summary>
    public static bool AdoptMoved(string source, double length)
    {
        var key = NormalizeKey(source);
        if (key.Length == 0) return false;
        List<(string Key, long Size, double Length)> others;
        lock (Sync)
        {
            var map = EnsureLoaded();
            if (map.TryGetValue(key, out var own) && own.Count > 0) return false;
            others = map.Where(p => p.Key != key && p.Value.Count > 0).Select(p => (p.Key, p.Value.Max(b => b.FileSize), p.Value.Max(b => b.Length))).ToList();
        }
        if (others.Count == 0) return false;

        string[] matches;
        if (IsLocal(key))
        {
            var name = Path.GetFileName(key);
            others.RemoveAll(o => !IsLocal(o.Key) || Path.GetFileName(o.Key) != name);
            if (others.Count == 0) return false;
            long size = SizeOf(source);
            if (size <= 0) return false;
            matches = others.Where(o => o.Size == size || o.Size == 0 && SameLength(o.Length, length)).Where(o => Gone(o.Key)).Select(o => o.Key).ToArray();
        }
        else
        {
            if (HistoryService.MediaIdentity(source) is not { } identity) return false;
            matches = others.Where(o => !IsLocal(o.Key) && SameLength(o.Length, length) && HistoryService.MediaIdentity(o.Key) == identity).Select(o => o.Key).ToArray();
        }
        if (matches.Length != 1) return false;
        lock (Sync)
        {
            var map = EnsureLoaded();
            if (!map.Remove(matches[0], out var moved)) return false;
            if (map.TryGetValue(key, out var added)) moved.AddRange(added); // set while this was looking
            moved.Sort((a, b) => a.Time.CompareTo(b.Time));
            map[key] = moved;
            SaveLocked();
        }
        Changed?.Invoke(key);
        return true;
    }

    private static bool IsLocal(string key) => !key.Contains("://", StringComparison.Ordinal) && !key.StartsWith("yt:", StringComparison.Ordinal);

    private static bool SameLength(double a, double b) => a > 0 && b > 0 && Math.Abs(a - b) <= 1;

    private static long SizeOf(string path)
    {
        try { return new FileInfo(path) is { Exists: true } f ? f.Length : 0; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return 0; }
    }

    /// <summary>The file is not there any more; an unplugged drive or a network that is off says nothing about it.</summary>
    private static bool Gone(string path) => !File.Exists(path) && Path.GetPathRoot(path) is { Length: > 0 } root && Directory.Exists(root);

    public static BookmarkItem Add(string source, double time, string label, double length = 0)
    {
        var key = NormalizeKey(source);
        var item = new BookmarkItem
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Time = Math.Max(0, Math.Round(time, 2)),
            Label = (label ?? "").Trim(),
            CreatedAt = DateTime.Now,
            FileSize = IsLocal(key) ? SizeOf(source) : 0,
            Length = Math.Round(length, 1),
        };
        if (key.Length == 0) return item;
        lock (Sync)
        {
            var map = EnsureLoaded();
            if (!map.TryGetValue(key, out var list)) map[key] = list = new List<BookmarkItem>();
            list.Add(Clone(item));
            list.Sort((a, b) => a.Time.CompareTo(b.Time));
            SaveLocked();
        }
        Changed?.Invoke(key);
        return item;
    }

    public static bool Remove(string source, string id)
    {
        var key = NormalizeKey(source);
        if (key.Length == 0) return false;
        bool removed;
        lock (Sync)
        {
            var map = EnsureLoaded();
            if (!map.TryGetValue(key, out var list)) return false;
            removed = list.RemoveAll(b => b.Id == id) > 0;
            if (list.Count == 0) map.Remove(key);
            if (removed) SaveLocked();
        }
        if (removed) Changed?.Invoke(key);
        return removed;
    }

    public static bool Rename(string source, string id, string newLabel)
    {
        var key = NormalizeKey(source);
        if (key.Length == 0) return false;
        bool updated = false;
        lock (Sync)
        {
            var map = EnsureLoaded();
            if (map.TryGetValue(key, out var list) && list.FirstOrDefault(b => b.Id == id) is { } b)
            {
                b.Label = (newLabel ?? "").Trim();
                updated = true;
                SaveLocked();
            }
        }
        if (updated) Changed?.Invoke(key);
        return updated;
    }

    public static void Clear(string source) => Replace(source, Array.Empty<BookmarkItem>());

    /// <summary>Sets the whole list of a film: empty to clear it, or an earlier one to take a deletion back.</summary>
    public static void Replace(string source, IEnumerable<BookmarkItem> items)
    {
        var key = NormalizeKey(source);
        if (key.Length == 0) return;
        lock (Sync)
        {
            var map = EnsureLoaded();
            var list = items.OrderBy(b => b.Time).Select(Clone).ToList();
            if (list.Count > 0) map[key] = list;
            else if (!map.Remove(key)) return;
            SaveLocked();
        }
        Changed?.Invoke(key);
    }

    private static BookmarkItem Clone(BookmarkItem b) => new()
    {
        Id = b.Id,
        Time = b.Time,
        Label = b.Label,
        CreatedAt = b.CreatedAt,
        FileSize = b.FileSize,
        Length = b.Length,
    };
}
