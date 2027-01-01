using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// Dubbed sound in a separate file — "Movie.2020.Farsi.mka" next to "Movie.2020.mkv", a dub
/// downloaded on its own, or the sound of another (e.g. a small dubbed) copy of the same film —
/// played over the video as one more audio track. Added from the audio panel, by dropping the file
/// on a playing video, or found next to the video. It stays with the item (a quality switch or a
/// reconnect keeps it) and in the history (the next viewing has it again, with its sync offset).
/// </summary>
public sealed partial class PlayerViewModel
{
    /// <summary>"…Farsi…", "…Persian…", "….fa.…", "…Dubbed…", "دوبله", "فارسی".</summary>
    private static readonly Regex PersianDubName = new(
        @"(?:^|[^a-z])(?:farsi|persian|fa|per|fas|dub|dubbed|doble|dooble)(?:[^a-z]|$)|دوبله|فارسی",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>A video is playing that a dub can be put on.</summary>
    public bool CanTakeDub => HasMedia && !IsAudioOnly && _current != null;

    public bool HasDubs => _current is { DubFiles.Count: > 0 };

    /// <summary>Puts dub files on the playing video and switches to the first one.</summary>
    public void AddDubFiles(IEnumerable<string> paths)
    {
        var item = _current;
        if (!CanTakeDub || item == null) return;
        var existing = paths.Where(File.Exists).ToList();
        var added = existing.Where(p => !item.DubFiles.Contains(p, StringComparer.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (added.Count == 0)
        {
            Osd?.Invoke(Controls.Glyphs.Speaker, existing.Count == 0 ? L.T("فایل دوبله پیدا نشد", "Dub file not found") : L.T("این دوبله از قبل روی ویدیو هست", "This dub is already on the video"));
            return;
        }
        if (item.ActiveDub == null) item.DubDelay = 0; // a new dub starts in sync with the picture; the viewer adjusts it
        item.DubFiles.AddRange(added);
        for (int i = 0; i < added.Count; i++) AttachDub(added[i], select: i == 0);
        item.ActiveDub = added[0];
        Mpv.SetDouble("audio-delay", item.DubDelay);
        RememberDubs();
        OnPropertyChanged(nameof(HasDubs));
        Log.Info($"dub: added {added.Count} file(s): {string.Join(" | ", added.Select(Path.GetFileName))}");
        Osd?.Invoke(Controls.Glyphs.Speaker, added.Count == 1
            ? L.T("دوبله روی ویدیو قرار گرفت: ", "Dub added to the video: ") + Fa.Ltr(Path.GetFileNameWithoutExtension(added[0]))
            : Fa.Digits(added.Count.ToString()) + L.T(" فایل دوبله روی ویدیو قرار گرفت", " dub files added to the video"));
    }

    /// <summary>Back to the video's own sound; the dub files are taken off and forgotten for it.</summary>
    public void RemoveDubs()
    {
        var item = _current;
        if (item == null || item.DubFiles.Count == 0) return;
        var own = AudioTracks.FirstOrDefault(t => !IsDubTrack(t, item));
        Mpv.SetString("aid", own == null ? "auto" : own.Id.ToString(CultureInfo.InvariantCulture));
        foreach (var t in AudioTracks.Where(t => IsDubTrack(t, item)).ToList())
            Mpv.Command("audio-remove", t.Id.ToString(CultureInfo.InvariantCulture));
        item.DubFiles.Clear();
        item.ActiveDub = null;
        item.DubDelay = 0;
        Mpv.SetDouble("audio-delay", 0);
        RememberDubs();
        OnPropertyChanged(nameof(HasDubs));
        Log.Info("dub: removed");
        Osd?.Invoke(Controls.Glyphs.Speaker, L.T("دوبله برداشته شد؛ صدای خود ویدیو پخش می‌شود", "Dub removed; the video's own audio plays"));
    }

    private static bool IsDubTrack(TrackItem t, PlaylistItem item) =>
        t.IsExternal && t.ExternalFile != null && item.DubFiles.Contains(t.ExternalFile, StringComparer.OrdinalIgnoreCase);

    private void AttachDub(string path, bool select)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        // flags, title, language: a Persian-looking name is marked Persian so the track list says so
        if (PersianDubName.IsMatch(name)) Mpv.Command("audio-add", path, select ? "select" : "auto", name, "fa");
        else Mpv.Command("audio-add", path, select ? "select" : "auto", name);
    }

    /// <summary>
    /// The viewer picked a sound. The audio delay belongs to the dub (it synced that file), so the
    /// video's own sound plays without it, and the dub gets it back.
    /// </summary>
    private void OnAudioTrackChosen(TrackItem? t)
    {
        var item = _current;
        if (item == null || item.DubFiles.Count == 0) return;
        var dub = t != null && IsDubTrack(t, item) ? t.ExternalFile : null;
        if (dub == item.ActiveDub) return;
        item.ActiveDub = dub;
        Mpv.SetDouble("audio-delay", dub != null ? item.DubDelay : 0);
        RememberDubs();
    }

    /// <summary>On every (re)open: the item's dubs, the ones remembered for it, and dubs lying next to a local video.</summary>
    private void OnFileLoadedDub()
    {
        var item = _current;
        if (item == null || IsAudioOnly) return;
        if (item.DubFiles.Count == 0 && _historyEntry?.DubFiles is { Count: > 0 } saved)
        {
            item.DubFiles.AddRange(saved.Where(File.Exists));
            if (item.DubFiles.Count > 0)
            {
                item.ActiveDub = item.DubFiles.FirstOrDefault(f => string.Equals(f, _historyEntry.ActiveDub, StringComparison.OrdinalIgnoreCase));
                item.DubDelay = _historyEntry.DubDelay;
                Log.Info($"dub: {item.DubFiles.Count} remembered file(s) for this video");
            }
        }
        if (!item.DubScanned && item.Kind == MediaKind.File)
        {
            item.DubScanned = true;
            foreach (var f in DubsBeside(item.Source))
            {
                if (item.DubFiles.Contains(f, StringComparer.OrdinalIgnoreCase)) continue;
                item.DubFiles.Add(f);
                // a Persian dub beside a film without Persian sound of its own: that is what the viewer wants to hear
                if (item.ActiveDub == null && PersianDubName.IsMatch(Path.GetFileNameWithoutExtension(f)) && !AudioTracks.Any(t => t.IsPersian))
                {
                    item.ActiveDub = f;
                    _ = _ui.BeginInvoke(() => Osd?.Invoke(Controls.Glyphs.Speaker, L.T("دوبلهٔ کنار فیلم پیدا و پخش شد: ", "Found and playing the dub next to the film: ") + Fa.Ltr(Path.GetFileNameWithoutExtension(f))));
                }
                Log.Info("dub: found beside the video: " + Path.GetFileName(f));
            }
        }
        OnPropertyChanged(nameof(HasDubs));
        if (item.DubFiles.Count == 0) return;
        foreach (var f in item.DubFiles.Where(File.Exists))
            AttachDub(f, select: string.Equals(f, item.ActiveDub, StringComparison.OrdinalIgnoreCase));
        if (item.ActiveDub != null && Math.Abs(item.DubDelay) > 0.0005) Mpv.SetDouble("audio-delay", item.DubDelay);
    }

    /// <summary>Sound files in the video's folder named after it ("Movie.2020.mkv" → "Movie.2020.Farsi.mka").</summary>
    private static List<string> DubsBeside(string videoPath)
    {
        try
        {
            var dir = Path.GetDirectoryName(videoPath);
            if (dir == null) return new();
            var stem = Normalize(Path.GetFileNameWithoutExtension(videoPath));
            if (stem.Length < 3) return new();
            return Directory.EnumerateFiles(dir)
                .Where(f => IsAudioFile(f) && Normalize(Path.GetFileNameWithoutExtension(f)).StartsWith(stem, StringComparison.Ordinal))
                .OrderBy(f => f, NaturalComparer.Instance)
                .Take(4)
                .ToList();
        }
        catch { return new(); }

        static string Normalize(string s) => Regex.Replace(s.ToLowerInvariant(), @"[\s._\-+()\[\]]+", ".").Trim('.');
    }

    private bool _dubTailEnded;

    /// <summary>
    /// A dub longer than the video (credits, a different cut) would keep mpv playing a frozen last
    /// frame until the dub's tail ends, and "next episode" would wait for it. The film is over when
    /// its picture is.
    /// </summary>
    private void CheckDubTail(double t)
    {
        if (_current?.ActiveDub == null || Duration <= 0) { _dubTailEnded = false; return; }
        if (t < Duration - 1) { _dubTailEnded = false; return; }
        if (_dubTailEnded || t < Duration + 0.4 || IsAtEnd) return;
        _dubTailEnded = true;
        Log.Info($"dub: longer than the video ({t:0.0} s > {Duration:0.0} s), ending the item with the picture");
        Mpv.SetFlag("pause", true);
        OnEof();
    }

    /// <summary>Keeps the dubs and their offset with the history entry, for the next viewing.</summary>
    private void RememberDubs()
    {
        var item = _current;
        if (_historyEntry == null || item == null) return;
        if (item.DubFiles.Count == 0 && _historyEntry.DubFiles == null) return;
        _historyEntry.DubFiles = item.DubFiles.Count > 0 ? item.DubFiles.ToList() : null;
        _historyEntry.ActiveDub = item.ActiveDub;
        _historyEntry.DubDelay = item.DubDelay;
        HistoryService.Save();
    }
}
