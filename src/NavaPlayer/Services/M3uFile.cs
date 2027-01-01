using System.IO;
using System.Text;

namespace NavaPlayer.Services;

/// <summary>
/// Play lists on disk (M3U, M3U8) as other players write them: paths relative to the list, <c>file:///</c> links,
/// UTF-8 or the old Windows code pages.
/// </summary>
internal static class M3uFile
{
    internal sealed record Entry(string Source, string? Title, bool IsFile);

    internal static (string Name, List<Entry> Entries) Read(string path, int max = 5000)
    {
        string name = Path.GetFileNameWithoutExtension(path), folder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        if (new FileInfo(path).Length > 16 * 1024 * 1024) throw new InvalidDataException(L.T("این پرونده برای یک فهرست پخش خیلی بزرگ است.", "This file is too large to be a play list."));
        var text = Subtitles.SubtitleParser.DecodeBytes(File.ReadAllBytes(path));
        var entries = new List<Entry>();
        string? title = null;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim().TrimStart('\uFEFF');
            if (line.StartsWith("#EXTINF:", StringComparison.OrdinalIgnoreCase))
            {
                int comma = line.IndexOf(',');
                title = comma > 0 && line[(comma + 1)..].Trim() is { Length: > 0 } t ? t : null;
                continue;
            }
            if (line.StartsWith("#PLAYLIST:", StringComparison.OrdinalIgnoreCase))
            {
                if (line["#PLAYLIST:".Length..].Trim() is { Length: > 0 } n) name = n;
                continue;
            }
            if (line.Length == 0 || line[0] == '#') continue;
            if (Resolve(line, folder) is { } found) entries.Add(new Entry(found.Source, title, found.IsFile));
            title = null;
            if (entries.Count >= max) break;
        }
        return (name, entries);
    }

    /// <summary>A line as a full path or a web link; null for what is neither.</summary>
    private static (string Source, bool IsFile)? Resolve(string line, string folder)
    {
        if (Uri.TryCreate(line, UriKind.Absolute, out var uri))
        {
            if (uri.IsFile) return (Path.GetFullPath(uri.LocalPath), true); // C:\…, \\server\… and file:///C:/My%20music/…
            return uri.Scheme is "http" or "https" or "rtsp" or "rtmp" ? (line, false) : null;
        }
        try { return (Path.GetFullPath(Path.Combine(folder, line)), true); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }

    internal static void Write(string path, string name, IEnumerable<(string Source, string Title)> entries)
    {
        static string Line(string s) => s.ReplaceLineEndings(" ").Trim();
        var sb = new StringBuilder("#EXTM3U\n").Append("#PLAYLIST:").Append(Line(name)).Append('\n');
        foreach (var (source, title) in entries)
            sb.Append("#EXTINF:-1,").Append(Line(title)).Append('\n').Append(source).Append('\n');
        File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
    }
}
