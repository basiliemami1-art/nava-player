using System.IO;
using System.Text;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Playback;

/// <summary>Helpers on <see cref="PlayerViewModel"/> for exporting an A-B clip with burned bilingual or single-language subtitles.</summary>
public sealed partial class PlayerViewModel
{
    /// <summary>Smart subtitles have at least one translated line that a clip could carry.</summary>
    public bool HasTranslatedLines => _session?.Units.Any(u => !string.IsNullOrWhiteSpace(u.Fa)) == true;

    /// <summary>A part can be written to a file of its own: a file or an online film, not a live channel.</summary>
    public bool CanSaveClip => HasMedia && !IsLive && Duration > 0 && _current is { Channel: null } item && item.Resolved?.VideoUrl?.StartsWith("edl://", StringComparison.Ordinal) != true;

    public bool HasAbRange => AbLoopA is double a && AbLoopB is double b && b > a + 0.2;

    public (double Start, double End) CurrentClipRange()
    {
        if (AbLoopA is double a && AbLoopB is double b && Math.Abs(b - a) > 0.2)
            return a < b ? (a, b) : (b, a);
        if (AbLoopA is double onlyA)
        {
            double b2 = Position > onlyA + 0.5 ? Position : Math.Min(Duration > 0 ? Duration : onlyA + 15, onlyA + 15);
            return (onlyA, Math.Max(onlyA + 1, b2));
        }
        double s = Math.Max(0, Position - 5);
        double e = Duration > 0 ? Math.Min(Duration, s + 15) : s + 15;
        return (s, Math.Max(s + 1, e));
    }

    public (string Video, string? Audio, IReadOnlyDictionary<string, string>? Headers)? ClipSource()
    {
        if (BurnSource() is { } b) return b;
        var item = _current;
        if (item == null || IsLive || Duration <= 0 || item.Channel != null) return null;
        if (item.Kind == MediaKind.Url && !string.IsNullOrWhiteSpace(item.Source))
            return (item.Readable.Url, null, item.Readable.Headers);
        return null;
    }

    /// <summary>
    /// Builds an ASS subtitle document for [start..end] in one of three modes:
    /// "bilingual" (Persian + Original), "persian" (translated only), or "active" (currently selected subtitle track).
    /// Note: timestamps stay on the source file's clock because libmpv --start keeps the source timeline!
    /// </summary>
    public async Task<string?> BuildClipSubtitleAssAsync(string mode, double start, double end)
    {
        if (mode == "none") return null;
        var sb = new StringBuilder();
        sb.Append("[Script Info]\nTitle: Nava Clip\nScriptType: v4.00+\nPlayResX: 1920\nPlayResY: 1080\nWrapStyle: 0\nScaledBorderAndShadow: yes\n\n");
        sb.Append("[V4+ Styles]\nFormat: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding\n");
        var font = TargetLanguage.Code switch
        {
            "zh-CN" => "Microsoft YaHei", "ja" => "Yu Gothic", "ko" => "Malgun Gothic",
            "hi" => "Nirmala UI", "ar" or "fa" or "ur" => "Vazirmatn", _ => "Segoe UI",
        };
        sb.Append($"Style: Fa,{font},64,&H00FFFFFF,&H00FFFFFF,&H00000000,&H80000000,-1,0,0,0,100,100,0,0,1,3.2,1.2,2,90,90,60,1\n");
        sb.Append("Style: Orig,Arial,42,&H00E6E6E6,&H00FFFFFF,&H00000000,&H80000000,0,-1,0,0,100,100,0,0,1,2.4,1,2,90,90,175,1\n\n");
        sb.Append("[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\n");

        double offset = SubDelay + SettingsService.Current.PersianDelay;
        int written = 0;

        if (mode is "bilingual" or "persian" && _session?.Units is { } units)
        {
            foreach (var u in units)
            {
                double s = u.Start + offset;
                double e = Math.Max(u.End, u.Start + 0.8) + offset;
                if (e < start - 0.5 || s > end + 0.5) continue;
                var faText = !string.IsNullOrWhiteSpace(u.Fa) ? u.Fa!.Trim() : null;
                var origText = u.Source.Replace('\n', ' ').Trim();
                if (faText != null)
                {
                    var fa = SubtitleQuality.AssText(faText);
                    sb.Append("Dialogue: 0,").Append(SubtitleQuality.ToAssTime(Math.Max(0, s))).Append(',').Append(SubtitleQuality.ToAssTime(e)).Append(",Fa,,0,0,0,,").Append(fa).Append('\n');
                    written++;
                    if (mode == "bilingual" && origText.Length > 0 && origText != faText)
                    {
                        int faLines = fa.Split("\\N").Length;
                        int origMargin = 60 + 78 * Math.Max(1, faLines) + 12;
                        sb.Append("Dialogue: 0,").Append(SubtitleQuality.ToAssTime(Math.Max(0, s))).Append(',').Append(SubtitleQuality.ToAssTime(e)).Append(",Orig,,0,0,")
                          .Append(origMargin).Append(",,").Append(SubtitleQuality.AssText(origText)).Append('\n');
                    }
                }
                else if (origText.Length > 0)
                {
                    sb.Append("Dialogue: 0,").Append(SubtitleQuality.ToAssTime(Math.Max(0, s))).Append(',').Append(SubtitleQuality.ToAssTime(e)).Append(",Fa,,0,0,0,,").Append(SubtitleQuality.AssText(origText)).Append('\n');
                    written++;
                }
            }
            if (written > 0) return sb.ToString();
        }

        var cues = await ReadEditableSubtitlesAsync();
        if (cues is { Count: > 0 })
        {
            foreach (var c in cues)
            {
                double s = c.Start + SubDelay;
                double e = c.End + SubDelay;
                if (e < start - 0.5 || s > end + 0.5) continue;
                var txt = SubtitleQuality.AssText(c.Text.Trim());
                if (txt.Length == 0) continue;
                sb.Append("Dialogue: 0,").Append(SubtitleQuality.ToAssTime(Math.Max(0, s))).Append(',').Append(SubtitleQuality.ToAssTime(e)).Append(",Fa,,0,0,0,,").Append(txt).Append('\n');
                written++;
            }
        }
        return written > 0 ? sb.ToString() : null;
    }

    /// <summary>Builds a bilingual WebVTT subtitle file for Phone Handoff HTML5 &lt;video&gt; playback.</summary>
    public async Task<string?> BuildHandoffWebVttAsync()
    {
        var sb = new StringBuilder("WEBVTT\n\n");
        double offset = SubDelay + SettingsService.Current.PersianDelay;
        int written = 0;

        static string VttTime(double sec)
        {
            var ts = TimeSpan.FromSeconds(Math.Max(0, sec));
            return $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds:000}";
        }

        if (_session?.Units is { Count: > 0 } units)
        {
            foreach (var u in units)
            {
                double s = Math.Max(0, u.Start + offset);
                double e = Math.Max(s + 0.6, u.End + offset);
                var fa = u.Fa?.Trim();
                var orig = u.Source.Replace("\r", "").Trim();
                string line = !string.IsNullOrEmpty(fa) && SettingsService.Current.Bilingual && !string.IsNullOrEmpty(orig) && orig != fa
                    ? orig + "\n" + fa
                    : !string.IsNullOrEmpty(fa) ? fa : orig;
                if (string.IsNullOrWhiteSpace(line)) continue;
                sb.Append(VttTime(s)).Append(" --> ").Append(VttTime(e)).Append('\n').Append(line).Append("\n\n");
                written++;
            }
            if (written > 0) return sb.ToString();
        }

        var cues = await ReadEditableSubtitlesAsync();
        if (cues is { Count: > 0 })
        {
            foreach (var c in cues)
            {
                double s = Math.Max(0, c.Start + SubDelay);
                double e = Math.Max(s + 0.6, c.End + SubDelay);
                var txt = c.Text.Replace("\r", "").Trim();
                if (string.IsNullOrWhiteSpace(txt)) continue;
                sb.Append(VttTime(s)).Append(" --> ").Append(VttTime(e)).Append('\n').Append(txt).Append("\n\n");
                written++;
            }
        }
        return written > 0 ? sb.ToString() : null;
    }
}
