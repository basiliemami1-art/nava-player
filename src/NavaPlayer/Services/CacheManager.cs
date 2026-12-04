using System.IO;

namespace NavaPlayer.Services;

/// <summary>Only generated cache files are managed here. Active stream files and library metadata are preserved.</summary>
public static class CacheManager
{
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Timer? _timer;
    public static string LastStatus { get; private set; } = "";
    public static void Start()
    {
        _timer ??= new Timer(_ => _ = TrimAsync(), null, TimeSpan.FromSeconds(20), TimeSpan.FromMinutes(5));
    }
    public static void Stop() { _timer?.Dispose(); _timer = null; }
    public static long Size(string directory)
    {
        try { return Files(directory).Sum(f => f.Length); } catch { return 0; }
    }
    private static IEnumerable<FileInfo> Files(string directory) => new DirectoryInfo(directory).EnumerateFiles("*",
        new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint });
    public static async Task<long> TrimAsync(bool clear = false)
    {
        if (!await Gate.WaitAsync(0)) return 0;
        try
        {
            return await Task.Run(() =>
            {
                var root = Path.GetFullPath(AppPaths.CacheDir) + Path.DirectorySeparatorChar;
                var files = Files(root).OrderBy(f => f.LastWriteTimeUtc).ToList();
                long total = files.Sum(f => f.Length), removed = 0;
                long limit = Math.Clamp(SettingsService.Current.CacheLimitMb, 128, 32768) * 1024L * 1024;
                var cutoff = DateTime.UtcNow.AddDays(-Math.Clamp(SettingsService.Current.CacheRetentionDays, 1, 365));
                foreach (var f in files)
                {
                    var relative = Path.GetRelativePath(root, f.FullName);
                    // Metadata has references from history. Do not silently invalidate it by pruning it.
                    if (relative.StartsWith("library" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                        || relative.StartsWith("artwork" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!f.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase) || (f.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    bool stream = relative.StartsWith("stream" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                    if (!clear && total <= limit && f.LastWriteTimeUtc > cutoff) continue;
                    // Recent stream files belong to a running player, even if briefly unlocked.
                    if (stream && f.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-1)) continue;
                    try
                    {
                        long bytes = f.Length;
                        using (new FileStream(f.FullName, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                        f.Delete(); total -= bytes; removed += bytes;
                    }
                    catch (IOException) { } catch (UnauthorizedAccessException) { }
                }
                LastStatus = L.T($"کش: {Fa.Num(total / 1048576)} مگابایت", $"Cache: {Fa.Num(total / 1048576)} MB");
                return removed;
            });
        }
        catch (Exception ex) { Log.Warn("cache maintenance: " + ex.Message); return 0; }
        finally { Gate.Release(); }
    }
    public static bool CanUseDisk(long usedBytes)
    {
        try
        {
            var drive = new DriveInfo(Path.GetPathRoot(AppPaths.CacheDir)!);
            return usedBytes < Math.Clamp(SettingsService.Current.CacheLimitMb, 128, 32768) * 1048576L
                && drive.AvailableFreeSpace > 2L * 1024 * 1024 * 1024;
        }
        catch { return false; }
    }
}
