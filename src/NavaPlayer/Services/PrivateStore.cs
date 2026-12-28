using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NavaPlayer.Services;

/// <summary>Private application state, scoped to this Windows user. User exports never pass through here.</summary>
/// <remarks>
/// A file this Windows account cannot read (another PC, a reinstalled Windows, a damaged file) is never
/// overwritten and never deleted: it is renamed to <c>name.unreadable-yyyyMMdd-HHmmss.ext</c> next to the
/// original, and the app starts that part fresh so later changes are saved again. Only when the rename
/// itself fails does the path stay locked for the session, so nothing is lost.
/// </remarks>
internal static class PrivateStore
{
    private static readonly byte[] Magic = "Nava.DPAPI.1\n"u8.ToArray();
    private static readonly ConcurrentDictionary<string, byte> Locked = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentQueue<Notice> Notices = new();

    /// <summary>One problem to show the user: the file was set aside (fresh start), left untouched (not saved this session),
    /// or could not be saved because the disk is full.</summary>
    internal readonly record struct Notice(string File, bool SetAside, bool DiskFull = false);

    /// <summary>1 after the user was told about a full disk, until something could be saved again.</summary>
    private static int _toldFull;

    /// <summary>Lets the checks play a disk without room.</summary>
    internal static Action? BeforeWrite;
    private static byte[] Purpose(string path) => Encoding.UTF8.GetBytes("NavaPlayer.private.v1/" + Path.GetFileName(path).ToLowerInvariant());

    /// <summary>Raised (on any thread) when a new <see cref="Notice"/> is waiting.</summary>
    internal static event Action? NoticeAdded;

    /// <summary>Problems since the last call, one per file; the main window shows them once.</summary>
    internal static IReadOnlyList<Notice> TakeNotices()
    {
        var list = new List<Notice>();
        while (Notices.TryDequeue(out var n)) if (!list.Any(x => x.File == n.File)) list.Add(n);
        return list;
    }

    private static bool IsCache(string path)
    {
        // Not AppPaths.CacheDir: that getter remembers its folder on first use, and this can run while the
        // settings (which may name another cache folder) are still being read.
        string full = Path.GetFullPath(path);
        bool Under(string dir) => full.StartsWith(Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        string custom = SettingsService.Current.CacheFolder;
        return Under(Path.Combine(AppPaths.DataDir, "cache")) || Under(Path.Combine(AppPaths.DataDir, "iptv"))
            || !string.IsNullOrWhiteSpace(custom) && Under(Path.Combine(custom, "NavaPlayer-cache"));
    }

    /// <summary>Only the user's own state in the data folder (settings, history, queue, progress, library) is worth a message.</summary>
    private static bool IsUserState(string path) =>
        string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), Path.GetFullPath(AppPaths.DataDir).TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase);

    private static void Report(string path, bool setAside, bool diskFull = false)
    {
        if (!IsUserState(path)) return;
        if (diskFull && Interlocked.Exchange(ref _toldFull, 1) == 1) return;
        Notices.Enqueue(new Notice(Path.GetFileName(path), setAside, diskFull));
        NoticeAdded?.Invoke();
    }

    internal static string Read(string path, bool allowLegacy = true)
    {
        var bytes = ReadAllBytesPatiently(path);
        if (!bytes.AsSpan().StartsWith(Magic))
        {
            if (!allowLegacy || bytes.AsSpan().StartsWith("Nava.DPAPI."u8))
                throw Unreadable(path, new InvalidDataException("Unsupported private file format."));
            using var reader = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
            var legacy = reader.ReadToEnd();
            if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
            {
                try { using var json = JsonDocument.Parse(legacy); }
                catch (JsonException ex) { throw Unreadable(path, ex); }
            }
            // Existing local state is upgraded in place, without a plaintext backup or temp file.
            try { Write(path, legacy); }
            catch (Exception ex) { Log.Warn("Private state upgrade deferred: " + ex.GetType().Name); }
            return legacy;
        }
        byte[] plain;
        try { plain = ProtectedData.Unprotect(bytes[Magic.Length..], Purpose(path), DataProtectionScope.CurrentUser); }
        catch (CryptographicException ex) { throw Unreadable(path, ex); }
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    /// <summary>
    /// A virus scanner or backup tool can hold a file for a moment. A file that stays busy is not read as
    /// "empty" (the next save would replace it): the path is locked for this session instead.
    /// </summary>
    private static byte[] ReadAllBytesPatiently(string path)
    {
        for (int attempt = 1; ; attempt++)
        {
            try { return File.ReadAllBytes(path); }
            catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                if (attempt < 4) { Thread.Sleep(60 * attempt); continue; }
                Locked[path] = 0;
                Log.Warn($"Private state {Path.GetFileName(path)} is in use by another program; it is left untouched this session.");
                Report(path, setAside: false);
                throw;
            }
            catch (UnauthorizedAccessException)
            {
                Locked[path] = 0;
                Log.Warn($"Private state {Path.GetFileName(path)} cannot be opened (access denied); it is left untouched this session.");
                Report(path, setAside: false);
                throw;
            }
        }
    }

    /// <summary>Reads and deserializes; a file that decrypts but does not parse is set aside like an unreadable one.</summary>
    internal static T? ReadJson<T>(string path, JsonSerializerOptions? options = null)
    {
        var text = Read(path);
        try { return JsonSerializer.Deserialize<T>(text, options); }
        catch (JsonException ex) { throw Unreadable(path, ex); }
    }

    /// <summary>Moves an unreadable file out of the way so the next save starts a fresh one.</summary>
    private static Exception Unreadable(string path, Exception cause)
    {
        string name = Path.GetFileName(path);
        if (IsCache(path))
        {
            // A cache is rebuilt from its source: no copy to keep and nothing to tell the user.
            try { File.Delete(path); Locked.TryRemove(path, out _); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Locked[path] = 0; }
            Log.Info($"Unreadable cache {name} ({cause.GetType().Name}) removed.");
            return new InvalidDataException("Private cache could not be read: " + name, cause);
        }
        string aside = Path.Combine(Path.GetDirectoryName(path)!,
            $"{Path.GetFileNameWithoutExtension(path)}.unreadable-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(path)}");
        try
        {
            if (File.Exists(aside)) aside = Path.ChangeExtension(aside, Guid.NewGuid().ToString("N")[..6] + Path.GetExtension(path));
            File.Move(path, aside);
            Locked.TryRemove(path, out _);
            Log.Warn($"Private state {name} could not be read ({cause.GetType().Name}); kept as {Path.GetFileName(aside)} and started fresh.");
            Report(path, setAside: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Never overwrite what could not be moved aside.
            Locked[path] = 0;
            Log.Warn($"Private state {name} could not be read or moved aside ({ex.GetType().Name}); it is left untouched.");
            Report(path, setAside: false);
        }
        return new InvalidDataException("Private state could not be read: " + name, cause);
    }

    internal static void Write(string path, string text)
    {
        if (Locked.ContainsKey(path)) throw new IOException("Private state is left untouched after a read failure.");
        var plain = Encoding.UTF8.GetBytes(text);
        byte[] cipher;
        try { cipher = ProtectedData.Protect(plain, Purpose(path), DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            BeforeWrite?.Invoke();
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Magic);
                stream.Write(cipher);
                stream.Flush(true);
            }
            File.Move(tmp, path, true);
            Interlocked.Exchange(ref _toldFull, 0);
        }
        catch (IOException ex) when (IsDiskFull(ex))
        {
            // The old file is untouched (only the temporary one was being written). Saving is tried again at the next change.
            Report(path, setAside: false, diskFull: true);
            throw;
        }
        finally { try { File.Delete(tmp); } catch (IOException) { } }
    }

    /// <summary>ERROR_DISK_FULL or ERROR_HANDLE_DISK_FULL.</summary>
    private static bool IsDiskFull(IOException ex) => (ex.HResult & 0xFFFF) is 0x70 or 0x27;

    internal static Task<string> ReadAsync(string path, CancellationToken ct) => Task.Run(() => Read(path), ct);
    internal static Task WriteAsync(string path, string text, CancellationToken ct) => Task.Run(() => Write(path, text), ct);
}
