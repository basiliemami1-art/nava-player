using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace NavaPlayer.Services;

/// <summary>yt-dlp needs a writable Netscape jar. Only the child job gets a temporary copy.</summary>
internal static class YouTubeCookies
{
    private static readonly object Gate = new();
    private static string Store => Path.Combine(AppPaths.DataDir, "youtube-cookies.dpapi");
    private static string Legacy => Path.Combine(AppPaths.DataDir, "youtube-cookies.txt");
    private static string Jobs => Path.Combine(AppPaths.DataDir, "cookie-jobs");
    private static readonly HashSet<string> Active = new();
    private static int _revision;
    internal static int Revision => Volatile.Read(ref _revision);
    private static bool Allowed => SettingsService.Current.YouTubeUseCookies &&
        !File.Exists(Path.Combine(AppPaths.DataDir, "clear-webview.flag"));

    internal static void Initialize()
    {
        lock (Gate)
        try
        {
            if (!Allowed) Clear();
            else if (File.Exists(Legacy))
            {
                if (!File.Exists(Store)) PrivateStore.Write(Store, File.ReadAllText(Legacy));
                File.Delete(Legacy);
            }
            if (!Directory.Exists(Jobs) || (File.GetAttributes(Jobs) & FileAttributes.ReparsePoint) != 0) return;
            foreach (var file in Directory.EnumerateFiles(Jobs, "*.txt"))
            {
                var parts = Path.GetFileNameWithoutExtension(file).Split('-');
                if (parts.Length != 2 || !int.TryParse(parts[0], out var pid) || !Guid.TryParseExact(parts[1], "N", out _)) continue;
                try { using var owner = Process.GetProcessById(pid); if (!owner.HasExited) continue; }
                catch (ArgumentException) { }
                File.Delete(file);
            }
        }
        catch (Exception ex) { Log.Warn("YouTube private storage: " + ex.GetType().Name); }
    }

    internal static void StoreExport(string contents, int revision)
    {
        lock (Gate)
        {
            if (revision != _revision || !Allowed) return;
            PrivateStore.Write(Store, contents);
        }
    }

    internal static void Clear()
    {
        lock (Gate)
        {
            _revision++;
            foreach (var path in Active.Append(Legacy).Append(Store)) Remove(path);
        }
    }

    private static void Remove(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) { Log.Warn("YouTube cookie cleanup: " + ex.GetType().Name); }
    }

    internal sealed class Lease(string path) : IDisposable
    {
        public void Dispose()
        {
            lock (Gate)
            {
                if (Active.Remove(path)) Remove(path);
            }
        }
    }

    internal static Lease? Attach(ProcessStartInfo psi, string? url)
    {
        if (!YouTubeUrl.IsYouTube(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0) return null;
        lock (Gate)
        {
            if (!Allowed || !File.Exists(Store)) return null;
            Directory.CreateDirectory(Jobs);
            if ((File.GetAttributes(Jobs) & FileAttributes.ReparsePoint) != 0) return null;
            var file = Path.Combine(Jobs, $"{Environment.ProcessId}-{Guid.NewGuid():N}.txt");
            try
            {
                var data = PrivateStore.Read(Store, allowLegacy: false);
                using var account = WindowsIdentity.GetCurrent();
                var acl = new FileSecurity();
                acl.SetAccessRuleProtection(true, false);
                acl.AddAccessRule(new FileSystemAccessRule(account.User!, FileSystemRights.FullControl, AccessControlType.Allow));
                using (var stream = new FileInfo(file).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, acl))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(data);
                Active.Add(file);
                psi.ArgumentList.Add("--cookies");
                psi.ArgumentList.Add(file);
                return new Lease(file);
            }
            catch (Exception ex)
            {
                Remove(file);
                Log.Warn("YouTube sign-in unavailable: " + ex.GetType().Name);
                return null;
            }
        }
    }
}
