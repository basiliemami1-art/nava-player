using System.IO;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Playback;

/// <summary>What the video assistant is told about what plays: the transcript (subtitle lines) up to now.</summary>
public sealed record AssistantContext(
    string Title, string About, double Position, bool IsLive, bool WholeVideo, string Transcript, int Lines);

/// <summary>
/// The video assistant's knowledge of what plays: the subtitle lines heard so far (from the Persian
/// translation, a text subtitle track, or the video's own captions), with their times — never what
/// comes later, so its answers can't spoil the story.
/// </summary>
public sealed partial class PlayerViewModel
{
    private PlaylistItem? _assistItem;
    private List<SubtitleCue>? _assistCues;
    private bool _aiChapters;
    private const int MaxTranscript = 150_000;

    /// <summary>A talk, a lesson, a YouTube video: chapters may cover the whole of it (a film's would spoil it).</summary>
    public bool AssistantMayReadAhead => _current is { Kind: MediaKind.YouTube } && !IsLive;

    public async Task<AssistantContext?> BuildAssistantContextAsync(bool wholeVideo)
    {
        var item = _current;
        if (item == null || !HasMedia) return null;
        wholeVideo &= AssistantMayReadAhead;
        double now = _lastTimePos > 0 ? _lastTimePos : Position;
        double until = wholeVideo ? double.MaxValue : DubClock(now) + 1;

        List<(double T, string Text)> lines;
        if (_session != null && (_session.IsLive || _session.Units.Count > 0))
            lines = _session.TranscriptUntil(until).Select(l => (l.Start, l.Source)).ToList();
        else
        {
            if (_assistItem != item)
            {
                _assistItem = item;
                _assistCues = await LoadTranscriptCuesAsync(item);
                if (_current != item) return null;
            }
            lines = (_assistCues ?? new List<SubtitleCue>()).Where(c => c.Start <= until).Select(c => (c.Start, c.Text)).ToList();
        }

        var sb = new StringBuilder();
        string? last = null;
        int count = 0;
        foreach (var (t, raw) in lines)
        {
            var text = CleanLine(raw);
            if (text.Length == 0 || text == last) continue; // live captions repeat a line as it grows
            last = text;
            sb.Append('[').Append(Stamp(t)).Append("] ").Append(text).Append('\n');
            count++;
        }
        var transcript = sb.ToString();
        if (transcript.Length > MaxTranscript)
            transcript = transcript[..30_000] + "\n[… part of the middle omitted for length …]\n" + transcript[^(MaxTranscript - 30_000)..];

        var about = new StringBuilder();
        if (MediaInfo is { } m)
        {
            about.Append(m.Title);
            if (m.Year is { } y) about.Append(" (").Append(y).Append(')');
            if (CurrentEpisode is { } ep)
                about.Append($" — season {ep.Season}, episode {ep.Number}" + (string.IsNullOrWhiteSpace(ep.Name) ? "" : ": " + ep.Name));
            if (!string.IsNullOrWhiteSpace(m.Overview)) about.Append("\nPremise (from the catalogue, no spoilers): ").Append(Trim(m.Overview, 600));
        }
        else if (item.Resolved?.Uploader is { Length: > 0 } up) about.Append("Channel: ").Append(up);
        if (item.Channel != null) about.Append("A live TV channel; the transcript covers only what was seen since tuning in.");
        return new AssistantContext(Title, about.ToString(), DubClock(now), IsLive, wholeVideo, transcript, count);
    }

    /// <summary>The words of a text subtitle track (the selected one first), or the video's own captions.</summary>
    private async Task<List<SubtitleCue>?> LoadTranscriptCuesAsync(PlaylistItem item)
    {
        var tracks = SubtitleTracks.Where(t => t.IsText)
            .OrderByDescending(t => t.IsSelected).ThenByDescending(t => t.IsEnglish).ThenBy(t => t.IsPersian).ToList();
        foreach (var t in tracks.Take(3))
        {
            var cues = await LoadTrackCuesAsync(t);
            if (cues is { Count: > 0 }) return cues.OrderBy(c => c.Start).ToList();
        }
        if (item.Resolved?.Captions is { Count: > 0 } caps)
        {
            var cap = PickCaption(caps, item.Resolved.OriginalLanguage) ?? caps.FirstOrDefault(c => IsFaLang(c.Lang));
            if (cap != null) return await FetchCaptionAsync(cap, item);
        }
        return null;
    }

    private static readonly Regex Markup = new(@"<[^>]+>|\{[^}]*\}", RegexOptions.Compiled);

    private static string CleanLine(string s) => Regex.Replace(Markup.Replace(s, ""), @"\s+", " ").Trim();

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max] + "…";

    /// <summary>"12:05" or "1:02:05" (Latin digits: the assistant cites these and they become seek links).</summary>
    public static string Stamp(double t)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, Math.Floor(t)));
        return ts.TotalHours >= 1
            ? ((int)ts.TotalHours).ToString(CultureInfo.InvariantCulture) + ":" + ts.ToString(@"mm\:ss", CultureInfo.InvariantCulture)
            : ((int)ts.TotalMinutes).ToString(CultureInfo.InvariantCulture) + ":" + ts.ToString(@"ss", CultureInfo.InvariantCulture);
    }

    /// <summary>A time the assistant cited, on the subtitle clock: playback jumps there.</summary>
    public void SeekToCited(double t)
    {
        if (!HasMedia) return;
        double target = t + SubDelay + (_dubCues == null && _session != null ? SettingsService.Current.PersianDelay : 0);
        Seek(Math.Max(0, target - 0.5));
    }

    /// <summary>Chapters the assistant made, shown on the seek bar when the video has none of its own.</summary>
    public bool SetAiChapters(IReadOnlyList<(double Time, string Title)> chapters)
    {
        if (chapters.Count < 2 || (Chapters.Count > 0 && !_aiChapters)) return false;
        Chapters.Clear();
        int i = 0;
        foreach (var (t, title) in chapters.OrderBy(c => c.Time))
            Chapters.Add(new ChapterItem { Index = i++, Time = t + SubDelay, Title = title });
        _aiChapters = true;
        Log.Info($"assistant: {Chapters.Count} AI chapters on the seek bar");
        return true;
    }

    /// <summary>
    /// The picture on screen as a JPEG for Gemini to look at (no subtitles burnt in), at most
    /// <paramref name="maxWidth"/> pixels wide (≈ 150–300 KB). Null when there is no picture.
    /// </summary>
    public async Task<byte[]?> CaptureFrameJpegAsync(int maxWidth = 1280)
    {
        if (!HasMedia || IsAudioOnly) return null;
        var file = Path.Combine(Path.GetTempPath(), "nava-frame-" + Guid.NewGuid().ToString("N") + ".jpg");
        if (Mpv.Command("screenshot-to-file", file, "video") < 0) return null; // the format follows the extension
        return await Task.Run(() =>
        {
            try
            {
                if (!File.Exists(file)) return null;
                var img = new System.Windows.Media.Imaging.BitmapImage();
                img.BeginInit();
                img.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                img.UriSource = new Uri(file);
                img.DecodePixelWidth = maxWidth;
                img.EndInit();
                img.Freeze();
                var enc = new System.Windows.Media.Imaging.JpegBitmapEncoder { QualityLevel = 85 };
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(img));
                using var ms = new MemoryStream();
                enc.Save(ms);
                return ms.ToArray();
            }
            catch (Exception ex) { Log.Info("assistant: frame capture failed: " + ex.Message); return null; }
            finally { try { File.Delete(file); } catch { /* temp */ } }
        });
    }

    /// <summary>A new file: what the assistant read belongs to the old one.</summary>
    private void ResetAssistantFor(PlaylistItem? item)
    {
        if (_assistItem == item) return;
        _assistItem = null;
        _assistCues = null;
        _aiChapters = false;
    }
}
