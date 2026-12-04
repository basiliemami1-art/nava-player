using System.Diagnostics;

namespace NavaPlayer.Services;

/// <summary>
/// Opens a web address in the viewer's browser. Only http(s) is handed to the shell: a playlist entry,
/// an IPTV source or a page popup could otherwise name a file path, a network share or another app's
/// protocol, which the shell would run.
/// </summary>
public static class WebLinks
{
    public static bool IsWeb(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    public static bool Open(string? url)
    {
        if (!IsWeb(url)) { Log.Warn("not opened (not a web address): " + url); return false; }
        try { Process.Start(new ProcessStartInfo(url!.Trim()) { UseShellExecute = true }); return true; }
        catch (Exception ex) { Log.Warn("cannot open link: " + ex.Message); return false; }
    }
}
