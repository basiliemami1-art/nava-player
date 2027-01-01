using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NavaPlayer.Services;

/// <summary>One "continue watching" entry.</summary>
public sealed partial class HistoryEntry : ObservableObject
{
    public string Key { get; set; } = "";
    public string Source { get; set; } = "";
    public string Kind { get; set; } = "file"; // file | url | youtube
    [ObservableProperty] private string _title = "";
    [ObservableProperty] private double _position;
    [ObservableProperty] private double _duration;
    [ObservableProperty] private DateTime _lastPlayed = DateTime.Now;
    [ObservableProperty] private string? _thumbnail;

    // ---- recognised movie / series (null until recognised)
    /// <summary><see cref="Library.ParsedName.Key"/>: groups the episodes of one show.</summary>
    public string? MetaKey { get; set; }
    public int? Season { get; set; }
    public int? Episode { get; set; }
    [ObservableProperty] private string? _displayTitle;
    [ObservableProperty] private string? _poster;
    [ObservableProperty] private string? _episodeLabel;

    // ---- dub sound in separate files, brought back with the video next time
    public List<string>? DubFiles { get; set; }
    public string? ActiveDub { get; set; }
    /// <summary>The audio-delay that synced <see cref="ActiveDub"/>.</summary>
    public double DubDelay { get; set; }

    /// <summary>Older versions stored one online subtitle path per video.</summary>
    public List<string>? SubtitleFiles { get; set; } // untagged pre-migration history
    public Dictionary<string, string>? SubtitlesByLanguage { get; set; }

    internal string? SubtitleFor(TargetLang target) =>
        SubtitlesByLanguage?.GetValueOrDefault(target.Code) ??
        SubtitleFiles?.FirstOrDefault(f => !string.IsNullOrEmpty(f) &&
            TargetLanguage.Matches(target, Path.GetExtension(Path.GetFileNameWithoutExtension(f)).TrimStart('.')));

    public string ShownTitle => !string.IsNullOrWhiteSpace(DisplayTitle) ? DisplayTitle! : NameTitle ?? Title;

    private string? _nameTitle;
    private bool _nameTitleDone;

    /// <summary>
    /// A video file that is not (yet) recognised online still reads better by its parsed name
    /// ("The Flintstones") than by "The.Flintstones.Series.E36.720p.Farsi.Dubbed" — the same title the
    /// player shows for it.
    /// </summary>
    private string? NameTitle
    {
        get
        {
            if (_nameTitleDone) return _nameTitle;
            _nameTitleDone = true;
            try
            {
                if (Kind != "youtube" && Library.MetadataService.NamePath(Source) is { } path && !Playback.PlayerViewModel.IsAudioFile(path)
                    && Library.MediaNameParser.Parse(path)?.Title is { Length: > 1 } t)
                    _nameTitle = t;
            }
            catch { /* odd path: keep the plain title */ }
            return _nameTitle;
        }
    }
    public double Progress => Duration > 0 ? Math.Clamp(Position / Duration, 0, 1) : 0;
    public string Subtitle
    {
        get
        {
            var when = IsFinished ? L.T($"کامل تماشا شد، {Fa.Ago(LastPlayed)}", $"Watched to the end, {Fa.Ago(LastPlayed)}") : Duration > 0 ? L.T($"{Fa.Time(Position)} از {Fa.Time(Duration)}، {Fa.Ago(LastPlayed)}", $"{Fa.Time(Position)} of {Fa.Time(Duration)} · {Fa.Ago(LastPlayed)}") : Fa.Ago(LastPlayed);
            return string.IsNullOrEmpty(EpisodeLabel) ? when : EpisodeLabel + L.Sep + when;
        }
    }

    partial void OnTitleChanged(string value) => OnPropertyChanged(nameof(ShownTitle));
    partial void OnDisplayTitleChanged(string? value) => OnPropertyChanged(nameof(ShownTitle));
    partial void OnEpisodeLabelChanged(string? value) => OnPropertyChanged(nameof(Subtitle));
    public string KindGlyph => Kind switch { "youtube" => "\uE768", "url" => "\uE774", _ => "\uE714" };
    public bool IsFinished => Duration > 0 && Position >= Duration - 15;

    partial void OnPositionChanged(double value) { OnPropertyChanged(nameof(Progress)); OnPropertyChanged(nameof(Subtitle)); }
    partial void OnDurationChanged(double value) { OnPropertyChanged(nameof(Progress)); OnPropertyChanged(nameof(Subtitle)); }
}

public static class HistoryService
{
    private const int MaxEntries = 60;
    private static Timer? _saveTimer;

    public static ObservableCollection<HistoryEntry> Items { get; } = new();

    public static void Load()
    {
        try
        {
            if (!File.Exists(AppPaths.HistoryFile)) return;
            var list = PrivateStore.ReadJson<List<HistoryEntry>>(AppPaths.HistoryFile);
            if (list == null) return;
            bool changed = false;
            var byName = new Dictionary<string, HistoryEntry>();
            foreach (var e in list.OrderByDescending(e => e.LastPlayed))
            {
                if (Library.MediaNameParser.IsAdTitle(e.Title) && FileName(e.Source) is { } name)
                {
                    e.Title = Path.GetFileNameWithoutExtension(name);
                    changed = true;
                }
                // Earlier versions keyed links by the full URL, so every fresh link of a film started a
                // new entry from 0:00. Fold those together; the furthest unfinished point is where the
                // viewer really was.
                if (MediaIdentity(e.Source) is { } id)
                {
                    if (byName.TryGetValue(id, out var newer))
                    {
                        if (!e.IsFinished && e.Position > newer.Position) { newer.Position = e.Position; newer.Duration = Math.Max(newer.Duration, e.Duration); }
                        newer.Thumbnail ??= e.Thumbnail;
                        if (e.Thumbnail != newer.Thumbnail) DeleteThumb(e);
                        changed = true;
                        continue;
                    }
                    byName[id] = e;
                }
                if (Items.Count < MaxEntries) Items.Add(e);
            }
            if (changed) { Log.Info("history: merged duplicate links / repaired ad titles"); Save(); }
        }
        catch (Exception ex) { Log.Error("history load failed", ex); }
    }

    /// <summary>File name of a local path or of a link's path ("…/Wishmaster.1997.1080p.mkv?md5=…").</summary>
    private static string? FileName(string source)
    {
        try
        {
            if (Uri.TryCreate(source, UriKind.Absolute, out var u) && !u.IsFile)
                return Uri.UnescapeDataString(Path.GetFileName(u.AbsolutePath)) is { Length: > 0 } n ? n : null;
            return Path.GetFileName(source) is { Length: > 0 } f ? f : null;
        }
        catch { return null; }
    }

    private static readonly System.Text.RegularExpressions.Regex GenericName = new(
        @"^(?:video|movie|film|index|master|playlist|output|file|download|stream|media|clip|play|watch|source|get)(?:\.|$)",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>
    /// What a media file is regardless of where it is: its normalized file name, for local files and
    /// for links that point straight at a file. Download links carry tokens that change on every
    /// visit (md5=…&amp;expires=…) and the file may later be downloaded — the name stays the same.
    /// Null for names too plain to identify a film ("index.m3u8", "video.mp4").
    /// </summary>
    public static string? MediaIdentity(string source)
    {
        var name = FileName(source);
        if (name == null) return null;
        var ext = Path.GetExtension(name);
        if (ext.Length == 0 || !Playback.PlayerViewModel.MediaExtensions.Contains(ext) || ext is ".m3u" or ".m3u8" or ".pls") return null;
        var stem = System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(name).ToLowerInvariant(), @"[\s._\-+]+", ".").Trim('.');
        if (stem.Length < 12 || stem.Count(char.IsLetter) < 4 || GenericName.IsMatch(stem)) return null;
        return "name:" + stem;
    }

    public static string KeyFor(string source)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var u) && !u.IsFile)
        {
            var yt = YouTubeUrl.VideoId(source);
            return yt != null ? "yt:" + yt : source.Trim();
        }
        try { return Path.GetFullPath(source).ToLowerInvariant(); } catch { return source.ToLowerInvariant(); }
    }

    /// <summary>The entry for this source: the same link/file, else the same film under another link or as a download.</summary>
    public static HistoryEntry? Find(string source)
    {
        var key = KeyFor(source);
        return Items.FirstOrDefault(i => i.Key == key) ?? FindSameMedia(source);
    }

    private static HistoryEntry? FindSameMedia(string source)
    {
        var id = MediaIdentity(source);
        return id == null ? null : Items.FirstOrDefault(i => MediaIdentity(i.Source) == id);
    }

    /// <summary>Same length within 3 % (or 30 s): a copy of the same film, not another one that happens to share its name.</summary>
    public static bool SameLength(double a, double b) => a <= 0 || b <= 0 || Math.Abs(a - b) <= Math.Max(30, Math.Max(a, b) * 0.03);

    public static HistoryEntry Touch(string source, string title, string kind, double duration = 0)
    {
        var key = KeyFor(source);
        var e = Items.FirstOrDefault(i => i.Key == key);
        if (e == null && FindSameMedia(source) is { } same && SameLength(same.Duration, duration))
        {
            // Same film, new link (or now downloaded): continue that entry. A downloaded copy stays the
            // entry's source when the film is streamed again — the file does not expire.
            bool keepLocalFile = same.Kind == "file" && kind != "file" && (FileProbe.NetworkPlace(same.Source) != null || File.Exists(same.Source));
            if (!keepLocalFile)
            {
                same.Key = key;
                same.Source = source;
                same.Kind = kind;
            }
            e = same;
        }
        if (e == null)
        {
            e = new HistoryEntry { Key = key, Source = source, Kind = kind, Title = title };
            Items.Insert(0, e);
            while (Items.Count > MaxEntries)
            {
                var old = Items[^1];
                Items.RemoveAt(Items.Count - 1);
                DeleteThumb(old);
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(title)) e.Title = title;
            var idx = Items.IndexOf(e);
            if (idx > 0) Items.Move(idx, 0);
        }
        e.LastPlayed = DateTime.Now;
        Save();
        return e;
    }

    public static void Remove(HistoryEntry e)
    {
        Items.Remove(e);
        DeleteThumb(e);
        Save();
        if (!MainWindow.IsTestMode) JumpListService.UpdateSoon();
    }

    public static void Clear()
    {
        foreach (var e in Items) DeleteThumb(e);
        Items.Clear();
        Save();
        if (!MainWindow.IsTestMode) JumpListService.UpdateSoon();
    }

    private static void DeleteThumb(HistoryEntry e) => DeleteThumbnail(e.Thumbnail);

    internal static void DeleteThumbnail(string? thumbnail)
    {
        try
        {
            if (thumbnail == null) return;
            var file = Path.GetFullPath(thumbnail);
            var folder = Path.GetFullPath(Path.Combine(AppPaths.CacheDir, "thumbs"));
            if (string.Equals(Path.GetDirectoryName(file), folder, StringComparison.OrdinalIgnoreCase)
                && System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file), @"^t_[a-fA-F0-9]{32}\.jpg$")
                && (File.GetAttributes(folder) & FileAttributes.ReparsePoint) == 0)
                File.Delete(file);
        }
        catch { /* ignore */ }
    }

    public static void Save()
    {
        _saveTimer?.Dispose();
        _saveTimer = new Timer(_ => SaveNow(), null, 800, Timeout.Infinite);
    }

    private static readonly object SaveGate = new();

    public static void SaveNow()
    {
        lock (SaveGate)
        try
        {
            List<HistoryEntry> snapshot;
            lock (Items) snapshot = Items.ToList();
            PrivateStore.Write(AppPaths.HistoryFile, JsonSerializer.Serialize(snapshot, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) { Log.Error("history save failed", ex); }
    }
}
