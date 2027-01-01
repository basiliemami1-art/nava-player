using System.IO;
using System.Text.Json;

namespace NavaPlayer.Services;

public sealed class MusicPlaylist
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Name { get; set; } = "";
    public List<string> Tracks { get; set; } = new();
    public DateTime UpdatedAt { get; set; } = DateTime.Now;
}

/// <summary>Named user music playlists persisted via <see cref="PrivateStore"/> (DPAPI), with M3U/M3U8 import &amp; export.</summary>
public static class MusicPlaylistService
{
    private static readonly object Sync = new();
    private static List<MusicPlaylist>? _items;

    public static event Action? Changed;

    private static List<MusicPlaylist> EnsureLoaded()
    {
        lock (Sync)
        {
            if (_items != null) return _items;
            try
            {
                if (File.Exists(AppPaths.MusicPlaylistsFile))
                    _items = PrivateStore.ReadJson<List<MusicPlaylist>>(AppPaths.MusicPlaylistsFile);
            }
            catch (Exception ex) { Log.Warn("music playlists load: " + ex.Message); }
            return _items ??= new List<MusicPlaylist>();
        }
    }

    private static void SaveLocked()
    {
        if (_items == null) return;
        try { PrivateStore.Write(AppPaths.MusicPlaylistsFile, JsonSerializer.Serialize(_items)); }
        catch (Exception ex) { Log.Warn("music playlists save: " + ex.Message); }
    }

    public static List<MusicPlaylist> All()
    {
        lock (Sync)
        {
            return EnsureLoaded()
                .Select(p => new MusicPlaylist { Id = p.Id, Name = p.Name, Tracks = new List<string>(p.Tracks), UpdatedAt = p.UpdatedAt })
                .ToList();
        }
    }

    public static MusicPlaylist? Find(string id)
    {
        lock (Sync)
        {
            var p = EnsureLoaded().FirstOrDefault(x => x.Id == id);
            return p == null ? null : new MusicPlaylist { Id = p.Id, Name = p.Name, Tracks = new List<string>(p.Tracks), UpdatedAt = p.UpdatedAt };
        }
    }

    public static MusicPlaylist Create(string name, IEnumerable<string>? initialTracks = null)
    {
        var clean = string.IsNullOrWhiteSpace(name) ? L.T("پلی‌لیست جدید", "New playlist") : name.Trim();
        var item = new MusicPlaylist
        {
            Id = Guid.NewGuid().ToString("N")[..10],
            Name = clean,
            Tracks = initialTracks?.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct(StringComparer.OrdinalIgnoreCase).ToList() ?? new List<string>(),
            UpdatedAt = DateTime.Now,
        };
        lock (Sync)
        {
            EnsureLoaded().Add(item);
            SaveLocked();
        }
        Changed?.Invoke();
        return item;
    }

    public static bool Rename(string id, string newName)
    {
        if (string.IsNullOrWhiteSpace(newName)) return false;
        bool ok = false;
        lock (Sync)
        {
            if (EnsureLoaded().FirstOrDefault(p => p.Id == id) is { } p)
            {
                p.Name = newName.Trim();
                p.UpdatedAt = DateTime.Now;
                SaveLocked();
                ok = true;
            }
        }
        if (ok) Changed?.Invoke();
        return ok;
    }

    public static bool Delete(string id)
    {
        bool ok;
        lock (Sync)
        {
            ok = EnsureLoaded().RemoveAll(p => p.Id == id) > 0;
            if (ok) SaveLocked();
        }
        if (ok) Changed?.Invoke();
        return ok;
    }

    public static int AddTracks(string id, IEnumerable<string> paths)
    {
        int added = 0;
        lock (Sync)
        {
            if (EnsureLoaded().FirstOrDefault(p => p.Id == id) is { } p)
            {
                var set = new HashSet<string>(p.Tracks, StringComparer.OrdinalIgnoreCase);
                foreach (var path in paths)
                {
                    if (!string.IsNullOrWhiteSpace(path) && set.Add(path))
                    {
                        p.Tracks.Add(path);
                        added++;
                    }
                }
                if (added > 0)
                {
                    p.UpdatedAt = DateTime.Now;
                    SaveLocked();
                }
            }
        }
        if (added > 0) Changed?.Invoke();
        return added;
    }

    public static int RemoveTracks(string id, IEnumerable<string> paths)
    {
        var removeSet = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
        int removed = 0;
        lock (Sync)
        {
            if (EnsureLoaded().FirstOrDefault(p => p.Id == id) is { } p)
            {
                removed = p.Tracks.RemoveAll(t => removeSet.Contains(t));
                if (removed > 0)
                {
                    p.UpdatedAt = DateTime.Now;
                    SaveLocked();
                }
            }
        }
        if (removed > 0) Changed?.Invoke();
        return removed;
    }

    /// <summary>Moves one track up or down in its list; false at the ends.</summary>
    public static bool Move(string id, string path, int by)
    {
        lock (Sync)
        {
            if (EnsureLoaded().FirstOrDefault(p => p.Id == id) is not { } p) return false;
            int at = p.Tracks.FindIndex(t => t.Equals(path, StringComparison.OrdinalIgnoreCase)), to = at + by;
            if (at < 0 || to < 0 || to >= p.Tracks.Count) return false;
            (p.Tracks[at], p.Tracks[to]) = (p.Tracks[to], p.Tracks[at]);
            p.UpdatedAt = DateTime.Now;
            SaveLocked();
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>Lets the checks read the lists from disk again.</summary>
    internal static void Reload() { lock (Sync) _items = null; }

    public static void ExportM3u8(MusicPlaylist playlist, string filePath) =>
        M3uFile.Write(filePath, playlist.Name, playlist.Tracks.Select(t => (t, Path.GetFileNameWithoutExtension(t))));

    /// <summary>
    /// A list made by another player. Only music files on this computer's drives belong in it: web links and films are
    /// left out and counted, so the page can say so.
    /// </summary>
    public static (MusicPlaylist Playlist, int Skipped) ImportM3u8(string filePath)
    {
        var (name, entries) = M3uFile.Read(filePath, 10000);
        var tracks = entries.Where(e => e.IsFile && Playback.PlayerViewModel.IsAudioFile(e.Source)).Select(e => e.Source).ToList();
        if (tracks.Count == 0) throw new InvalidDataException(L.T("در این فهرست آهنگی از روی این کامپیوتر نیست.", "This list has no songs from this computer."));
        return (Create(name, tracks), entries.Count - tracks.Count);
    }
}
