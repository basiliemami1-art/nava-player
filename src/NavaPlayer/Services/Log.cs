using System.Diagnostics;
using System.IO;
using System.Text;

namespace NavaPlayer.Services;

/// <summary>Tiny rolling file logger (%LOCALAPPDATA%\NavaPlayer\logs\nava.log).</summary>
public static class Log
{
    private static readonly object Gate = new();
    private static readonly string FilePath;

    static Log()
    {
        var dir = Path.Combine(AppPaths.DataDir, "logs");
        Directory.CreateDirectory(dir);
        FilePath = Path.Combine(dir, "nava.log");
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > 2_000_000)
                File.Move(FilePath, FilePath + ".old", true);
        }
        catch { /* ignore */ }
    }

    public static string LogFile => FilePath;

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message) => Write("WARN", message);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", ex == null ? message : $"{message}: {ex}");

    private static void Write(string level, string message)
    {
        // IPTV stream addresses carry the account's user name and password: never in the log
        if (message.Contains("/live/", StringComparison.Ordinal) || message.Contains("/movie/", StringComparison.Ordinal)
            || message.Contains("/series/", StringComparison.Ordinal) || message.Contains("/timeshift/", StringComparison.Ordinal)
            || message.Contains("password=", StringComparison.OrdinalIgnoreCase))
            message = XtreamClient.Mask(message);
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        Debug.WriteLine(line);
        lock (Gate)
        {
            try { File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8); }
            catch { /* logging must never throw */ }
        }
    }
}
