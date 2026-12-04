using System.Text.RegularExpressions;

namespace NavaPlayer.Subtitles;

/// <summary>
/// Subtitles for the hearing impaired describe sounds and name speakers: "[door slams]", "(sighs)", "♪ music ♪",
/// "JOHN: Hi". Without them a line reads (and translates) as dialogue only.
/// </summary>
public static class SdhCleaner
{
    private static readonly Regex Brackets = new(@"\[[^\]\n]{0,80}\]|\([^)\n]{0,80}\)|\{[^}\n]{0,80}\}|＜[^＞\n]{0,80}＞", RegexOptions.Compiled);
    private static readonly Regex Music = new(@"^[\s\-–]*[♪♫#]+.*?([♪♫#]+\s*)?$", RegexOptions.Compiled);
    private static readonly Regex SpeakerName = new(@"^(\s*-?\s*)[A-Z][A-Z0-9.'\- ]{0,24}[A-Z.]\s*:\s+", RegexOptions.Compiled);
    private static readonly Regex Spaces = new(@"[ \t]{2,}", RegexOptions.Compiled);

    public static string Clean(string text)
    {
        var lines = new List<string>();
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var l = Brackets.Replace(raw, "");
            if (Music.IsMatch(l)) continue;
            l = SpeakerName.Replace(l, "$1");
            l = Spaces.Replace(l, " ").Trim();
            if (l is "" or "-" or "–" or "..." or "…") continue;
            lines.Add(l);
        }
        // a dash is only needed while two speakers share the cue
        if (lines.Count == 1) lines[0] = lines[0].TrimStart('-', '–', ' ');
        return string.Join("\n", lines);
    }

    public static List<SubtitleCue> Clean(List<SubtitleCue> cues) =>
        cues.Select(c => c with { Text = Clean(c.Text) }).Where(c => c.Text.Length > 0).ToList();
}
