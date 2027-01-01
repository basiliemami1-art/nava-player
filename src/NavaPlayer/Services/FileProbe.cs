using System.Collections.Concurrent;
using System.IO;

namespace NavaPlayer.Services;

/// <summary>
/// "Is this file there?" without holding up the interface. A file on this computer is asked at once. One on another
/// computer or a network drive is asked in the background: with that computer switched off, Windows takes 6 to 30
/// seconds to say no, and it does so again for every file.
/// </summary>
public static class FileProbe
{
    private const int ForgetMs = 30_000;
    private static readonly ConcurrentDictionary<string, long> Silent = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>For the automated checks: stands in for asking the disk, and makes every path a network one.</summary>
    internal static Func<string, bool>? TestNetwork;

    /// <summary>The computer or network drive a path is on ("\\nas", "Z:"), or null for a disk of this computer.</summary>
    public static string? NetworkPlace(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) path = @"\\" + path[8..];
        else if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) path = path[4..];
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
        {
            int end = path.IndexOfAny(['\\', '/'], 2);
            string server = end < 0 ? path[2..] : path[2..end];
            return server.Length == 0 || server.Equals("localhost", StringComparison.OrdinalIgnoreCase) || server.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                ? null : @"\\" + server;
        }
        if (path.Length < 2 || path[1] != ':' || !char.IsAsciiLetter(path[0])) return null;
        try { return new DriveInfo(path[..1]).DriveType == DriveType.Network ? path[..2].ToUpperInvariant() : null; } // answered by Windows itself, not by the network
        catch (Exception ex) when (ex is ArgumentException or IOException) { return null; }
    }

    /// <summary>Finished already for a file on this computer.</summary>
    public static Task<bool> ExistsAsync(string path)
    {
        if (NetworkPlace(path) is not { } place) return Task.FromResult(File.Exists(path));
        if (IsSilent(place)) return Task.FromResult(false);
        // a thread of its own: it may stand still for half a minute
        return Task.Factory.StartNew(() => Ask(path, place), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>The computer or drive did not answer a moment ago, so its files are not merely moved or deleted.</summary>
    public static bool IsAway(string path) => NetworkPlace(path) is { } place && IsSilent(place);

    /// <summary>
    /// The first <paramref name="count"/> of <paramref name="items"/> whose file is there. <paramref name="show"/> gets
    /// what this computer can say at once, and again when a network place has answered with more.
    /// </summary>
    public static async Task FirstReachableAsync<T>(IReadOnlyList<T> items, Func<T, string?> file, int count, Action<IReadOnlyList<T>> show)
    {
        var there = new bool?[items.Count];
        List<T> Now() => items.Where((_, i) => there[i] == true).Take(count).ToList();
        // no further than needed: with this many files of our own found, older ones cannot be among the first
        int local = 0, last = items.Count;
        for (int i = 0; i < items.Count && local < count; i++)
        {
            if (file(items[i]) is not { } path) there[i] = true;
            else if (NetworkPlace(path) == null) there[i] = File.Exists(path);
            if (there[i] != true) continue;
            if (++local == count) last = i;
        }
        var shown = Now();
        show(shown);

        var asked = Enumerable.Range(0, last).Where(i => there[i] == null).GroupBy(i => NetworkPlace(file(items[i])!) ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(async place =>
            {
                int found = 0;
                foreach (int i in place)
                {
                    there[i] = await ExistsAsync(file(items[i])!);
                    if (there[i] == true && ++found == count) break;
                    if (IsSilent(place.Key)) break; // the others there would take as long to say no
                }
            }).ToList();
        while (asked.Count > 0)
        {
            asked.Remove(await Task.WhenAny(asked));
            var now = Now();
            if (now.SequenceEqual(shown)) continue;
            show(shown = now);
        }
    }

    private static bool IsSilent(string place) => Silent.TryGetValue(place, out long at) && Environment.TickCount64 - at < ForgetMs;

    private static bool Ask(string path, string place)
    {
        long from = Environment.TickCount64;
        if (TestNetwork is { } test ? test(path) : File.Exists(path)) { Silent.TryRemove(place, out _); return true; }
        // "no" from a computer that is on comes at once; after a long wait, or with its shared folder missing too, it is off
        string? folder = Path.GetPathRoot(path);
        bool away = Environment.TickCount64 - from > 2500 || TestNetwork == null && folder != null && !Directory.Exists(folder);
        if (away) { Silent[place] = Environment.TickCount64; Log.Info("a network place does not answer"); }
        return false;
    }
}
