using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using NavaPlayer.Playback;

namespace NavaPlayer.Services;

/// <summary>Per-user "Open with" / default-apps registration (no admin rights needed).</summary>
public static class FileAssociation
{
    private const string ProgId = "NavaPlayer.Media";
    private const string AppKey = @"Software\NavaPlayer\Capabilities";

    [DllImport("shell32.dll")] private static extern void SHChangeNotify(int eventId, int flags, IntPtr item1, IntPtr item2);

    public static string ExePath => Environment.ProcessPath ?? System.IO.Path.Combine(AppPaths.AppDir, "NavaPlayer.exe");

    public static bool IsRegistered()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ProgId + @"\shell\open\command");
        return k?.GetValue(null) is string cmd && cmd.Contains(ExePath, StringComparison.OrdinalIgnoreCase);
    }

    public static void Register()
    {
        var exe = ExePath;
        var cmd = $"\"{exe}\" \"%1\"";
        using (var prog = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId))
        {
            prog.SetValue(null, L.T("رسانهٔ نوا پلیر", "Nava Player media"));
            prog.SetValue("FriendlyTypeName", "Nava Player media");
            using (var icon = prog.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{exe}\",0");
            using (var open = prog.CreateSubKey(@"shell\open")) open.SetValue(null, L.T("پخش با نوا", "Play with Nava"));
            using (var c = prog.CreateSubKey(@"shell\open\command")) c.SetValue(null, cmd);
        }
        using (var app = Registry.CurrentUser.CreateSubKey(@"Software\Classes\Applications\NavaPlayer.exe"))
        {
            app.SetValue("FriendlyAppName", L.T("Nava Player — نوا پلیر", "Nava Player"));
            using (var c = app.CreateSubKey(@"shell\open\command")) c.SetValue(null, cmd);
            using var types = app.CreateSubKey("SupportedTypes");
            foreach (var ext in PlayerViewModel.MediaExtensions) types.SetValue(ext, "");
        }
        using (var caps = Registry.CurrentUser.CreateSubKey(AppKey))
        {
            caps.SetValue("ApplicationName", "Nava Player");
            caps.SetValue("ApplicationDescription", L.T("پخش‌کنندهٔ همه‌کاره با یوتیوب و زیرنویس فارسی هوشمند", "All-in-one player with YouTube and smart translated subtitles"));
            using var fa = caps.CreateSubKey("FileAssociations");
            foreach (var ext in PlayerViewModel.MediaExtensions) fa.SetValue(ext, ProgId);
        }
        using (var reg = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            reg.SetValue("NavaPlayer", AppKey);
        foreach (var ext in PlayerViewModel.MediaExtensions)
        {
            using var k = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids");
            k.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        SHChangeNotify(0x08000000 /*SHCNE_ASSOCCHANGED*/, 0, IntPtr.Zero, IntPtr.Zero);
    }

    public static void Unregister()
    {
        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\" + ProgId, false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\Applications\NavaPlayer.exe", false);
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\NavaPlayer", false);
            using (var reg = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true)) reg?.DeleteValue("NavaPlayer", false);
            foreach (var ext in PlayerViewModel.MediaExtensions)
            {
                using var k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\" + ext + @"\OpenWithProgids", true);
                k?.DeleteValue(ProgId, false);
            }
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }
        catch (Exception ex) { Log.Warn("unregister: " + ex.Message); }
    }

    /// <summary>Windows only lets the user pick defaults; open the right settings page.</summary>
    public static void OpenDefaultAppsSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=NavaPlayer") { UseShellExecute = true }); }
        catch { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
    }
}
