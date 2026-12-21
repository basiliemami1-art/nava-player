using System.IO;

namespace NavaPlayer.Playback;

internal static class LocalQueue
{
    // Keep the exact object that owns progress, dubs and manually supplied subtitles.
    internal static IReadOnlyList<PlaylistItem> Neighbors(PlaylistItem selected, CancellationToken token)
    {
        var dir = Path.GetDirectoryName(selected.Source);
        if (dir == null) return [selected];
        var audio = PlayerViewModel.IsAudioFile(selected.Source);
        var files = new List<string>();
        foreach (var path in Directory.EnumerateFiles(dir))
        {
            token.ThrowIfCancellationRequested();
            if (PlayerViewModel.MediaExtensions.Contains(Path.GetExtension(path)) &&
                PlayerViewModel.IsAudioFile(path) == audio) files.Add(path);
        }
        files.Sort(NaturalComparer.Instance);
        token.ThrowIfCancellationRequested();
        return Around(files, selected);
    }

    internal static IReadOnlyList<PlaylistItem> Around(List<string> files, PlaylistItem selected)
    {
        int index = files.FindIndex(f => string.Equals(f, selected.Source, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return [selected];
        int start = Math.Clamp(index - 500, 0, Math.Max(0, files.Count - 1000));
        return files.Skip(start).Take(1000).Select((path, i) =>
            i + start == index ? selected : PlaylistItem.FromPath(path)).ToList();
    }

    internal static PlaylistItem? Match(IReadOnlyList<PlaylistItem> videos, string subtitle)
    {
        if (videos.Count == 1) return videos[0];
        string stem = Path.GetFileNameWithoutExtension(subtitle);
        var matches = videos.Where(v => (stem + ".").StartsWith(
            Path.GetFileNameWithoutExtension(v.Source) + ".", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(v => Path.GetFileNameWithoutExtension(v.Source).Length).ToList();
        if (matches.Count < 2) return matches.FirstOrDefault();
        if (Path.GetFileNameWithoutExtension(matches[0].Source).Length !=
            Path.GetFileNameWithoutExtension(matches[1].Source).Length) return matches[0];
        var local = matches.Where(v => string.Equals(Path.GetDirectoryName(v.Source),
            Path.GetDirectoryName(subtitle), StringComparison.OrdinalIgnoreCase)).ToList();
        return local.Count == 1 ? local[0] : null;
    }
}
