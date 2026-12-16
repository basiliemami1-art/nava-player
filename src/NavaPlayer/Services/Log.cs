using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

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

    // Apply one policy to exceptions, native messages, the debugger and the rolling file.
    private static readonly Regex PrivateText = new(
        @"(?:[a-z][a-z0-9+.-]{1,20}://|[a-z]:[\\/]|\\\\)[^\r\n]*|" +
        @"(?:authorization|cookie|x-nava-key|(?:x-goog-)?api[-_]?key|password|username|access_token|token|signature|proxy|bearer|(?:[?#&])k)[""'\s]*[:= ]+[^\r\n]*|" +
        @"/(?:live|movie|series|timeshift)/[^\r\n]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking,
        TimeSpan.FromMilliseconds(80));

    internal static string Redact(string message)
    {
        try
        {
            var text = PrivateText.Replace(message, "[private]");
            var s = SettingsService.Current;
            foreach (string? value in new[] { s.RemoteKey, s.GeminiApiKey, s.CerebrasApiKey, s.GroqApiKey,
                s.SubdlApiKey, s.SubSourceApiKey, s.TmdbApiKey, s.ProxyUrl })
                if (!string.IsNullOrEmpty(value)) text = text.Replace(value, "[private]", StringComparison.Ordinal);
            return text.Replace('\r', ' ').Replace('\n', ' ');
        }
        catch { return "[private]"; }
    }

    private static void Write(string level, string message)
    {
        message = Redact(message);
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        Debug.WriteLine(line);
        lock (Gate)
        {
            try { File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8); }
            catch { /* logging must never throw */ }
        }
    }
}
