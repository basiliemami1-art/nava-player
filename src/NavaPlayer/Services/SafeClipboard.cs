using System.Windows;

namespace NavaPlayer.Services;

/// <summary>
/// Reading the clipboard to suggest a link. Test and capture runs (NAVA_TEST=1) never read it,
/// so whatever the person running them has copied can't show up in screenshots, videos or logs.
/// </summary>
public static class SafeClipboard
{
    private static readonly bool Off = Environment.GetEnvironmentVariable("NAVA_TEST") == "1";

    /// <summary>The clipboard text, trimmed; null when empty, busy, or in a test run.</summary>
    public static string? Text()
    {
        if (Off) return null;
        try { return Clipboard.ContainsText() ? Clipboard.GetText().Trim() : null; }
        catch { return null; } // clipboard busy
    }
}
