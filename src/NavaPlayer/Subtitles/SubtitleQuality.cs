using System.Text;
using System.Globalization;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Subtitles;

/// <summary>
/// Checks a subtitle track against the usual reading rules (Netflix-style): lines short enough to read
/// (characters per second), no more than two lines of about 42 characters, on screen long enough, no
/// overlapping or repeated cues, nothing empty. <see cref="Fix"/> repairs what can be repaired without
/// changing a word: timing is stretched into free time, long lines are wrapped into two balanced lines,
/// and a cue too long for two lines is split in two.
/// </summary>
public static class SubtitleQuality
{
    public const int MaxLine = 42;
    private const double MinDuration = 0.83;   // 5/6 s
    private const double MaxCps = 20;          // Latin script
    private const double MaxCpsPersian = 17;   // Persian/Arabic letters are read a little slower
    private const double Gap = 0.084;          // two frames between cues

    public sealed record Report(int Total, int Empty, int Duplicates, int Overlaps, int TooShort, int TooFast, int LongLines)
    {
        public int Issues => Empty + Duplicates + Overlaps + TooShort + TooFast + LongLines;

        public string Summary()
        {
            if (Total == 0) return L.T("این زیرنویس خطی ندارد.", "These subtitles have no lines.");
            var parts = new List<string>();
            if (Overlaps > 0) parts.Add(L.T($"{Fa.Num(Overlaps)} خط هم‌پوشان (دو خط هم‌زمان روی هم)", $"{Fa.Num(Overlaps)} overlapping lines (two lines on screen at once)"));
            if (TooFast > 0) parts.Add(L.T($"{Fa.Num(TooFast)} خط تندتر از سرعت خواندن", $"{Fa.Num(TooFast)} lines faster than reading speed"));
            if (TooShort > 0) parts.Add(L.T($"{Fa.Num(TooShort)} خط خیلی کوتاه‌مدت (کمتر از ۰٫۸ ثانیه)", $"{Fa.Num(TooShort)} lines shown too briefly (under 0.8 seconds)"));
            if (LongLines > 0) parts.Add(L.T($"{Fa.Num(LongLines)} خط بلندتر از {Fa.Num(MaxLine)} حرف یا بیش از دو سطر", $"{Fa.Num(LongLines)} lines longer than {Fa.Num(MaxLine)} characters or over two rows"));
            if (Duplicates > 0) parts.Add(L.T($"{Fa.Num(Duplicates)} خط تکراری پشت‌سرهم", $"{Fa.Num(Duplicates)} repeated lines in a row"));
            if (Empty > 0) parts.Add(L.T($"{Fa.Num(Empty)} خط خالی", $"{Fa.Num(Empty)} empty lines"));
            return parts.Count == 0
                ? L.T($"هر {Fa.Num(Total)} خط زیرنویس استاندارد است ✓", $"All {Fa.Num(Total)} subtitle lines meet the standard ✓")
                : L.T($"از {Fa.Num(Total)} خط: ", $"Of {Fa.Num(Total)} lines: ") + string.Join(L.T("، ", ", "), parts) + ".";
        }
    }

    private static readonly Regex Tags = new(@"<[^>]{1,40}>|\{\\[^}]{0,80}\}", RegexOptions.Compiled);
    private static readonly Regex PersianLetters = new(@"[؀-ۿ]", RegexOptions.Compiled);

    private static string Visible(string text) => Tags.Replace(text, "");

    private static double Cps(string text) => PersianLetters.IsMatch(text) ? MaxCpsPersian : MaxCps;

    private static int Length(string text) => StringInfo.ParseCombiningCharacters(text).Length;
    private static int Chars(string text) => Length(Visible(text).Replace("\n", "").Trim());

    private static bool TooLong(string text)
    {
        var lines = Visible(text).Split('\n');
        return lines.Length > 2 || lines.Any(l => Length(l.Trim()) > MaxLine);
    }

    public static Report Analyze(IReadOnlyList<SubtitleCue> cues)
    {
        var list = cues.OrderBy(c => c.Start).ToList();
        int empty = 0, dup = 0, overlap = 0, shortC = 0, fast = 0, longL = 0;
        for (int i = 0; i < list.Count; i++)
        {
            var c = list[i];
            if (Visible(c.Text).Trim().Length == 0) { empty++; continue; }
            double dur = c.End - c.Start;
            if (i + 1 < list.Count)
            {
                var n = list[i + 1];
                if (n.Start < c.End - 0.01) overlap++;
                if (n.Text.Trim() == c.Text.Trim() && n.Start - c.End < 0.3) dup++;
            }
            if (dur < MinDuration) shortC++;
            if (dur > 0 && Chars(c.Text) / dur > Cps(c.Text) + 0.5) fast++;
            if (TooLong(c.Text)) longL++;
        }
        return new Report(list.Count, empty, dup, overlap, shortC, fast, longL);
    }

    public static List<SubtitleCue> Fix(IReadOnlyList<SubtitleCue> cues)
    {
        // 1. nothing empty, repeats joined
        var list = new List<SubtitleCue>();
        foreach (var c in cues.OrderBy(c => c.Start))
        {
            var text = c.Text.Replace("\r", "").Trim();
            if (Visible(text).Trim().Length == 0) continue;
            if (list.Count > 0 && list[^1].Text == text && c.Start - list[^1].End < 0.3)
            {
                list[^1] = list[^1] with { End = Math.Max(list[^1].End, c.End) };
                continue;
            }
            list.Add(c with { Text = text });
        }

        // 2. too long for two lines: wrapped, or split in two cues
        var wrapped = new List<SubtitleCue>();
        foreach (var c in list)
        {
            if (!TooLong(c.Text) || Tags.IsMatch(c.Text)) { wrapped.Add(c); continue; }
            if (IsDialogue(c.Text)) { wrapped.Add(c with { Text = string.Join("\n", c.Text.Split('\n').Select(l => l.Trim())) }); continue; }
            var flat = Regex.Replace(c.Text.Replace('\n', ' '), @"[ \t]+", " ").Trim();
            if (Length(flat) <= MaxLine) { wrapped.Add(c with { Text = flat }); continue; }
            if (Length(flat) <= MaxLine * 2 + 2) { wrapped.Add(c with { Text = Balance(flat) }); continue; }
            // split at the sentence (or comma, or space) nearest the middle; time shared by length
            int cut = BestBreak(flat, flat.Length / 2);
            if (cut <= 0) { wrapped.Add(c); continue; }
            var a = flat[..cut].Trim();
            var b = flat[cut..].Trim();
            double mid = c.Start + (c.End - c.Start) * Length(a) / Math.Max(1, Length(a) + Length(b));
            wrapped.Add(new SubtitleCue(c.Start, mid - Gap / 2, Length(a) > MaxLine ? Balance(a) : a));
            wrapped.Add(new SubtitleCue(mid + Gap / 2, c.End, Length(b) > MaxLine ? Balance(b) : b));
        }

        // 3. timing: no overlap, long enough to read, stretched only into free time
        var outList = new List<SubtitleCue>(wrapped.Count);
        for (int i = 0; i < wrapped.Count; i++)
        {
            var c = wrapped[i];
            double next = i + 1 < wrapped.Count ? wrapped[i + 1].Start : double.MaxValue;
            double start = c.Start, end = c.End;
            if (outList.Count > 0 && start < outList[^1].End + 0.001) start = Math.Max(start, outList[^1].End + 0.001);
            double need = Math.Max(MinDuration, Chars(c.Text) / Cps(c.Text));
            if (end - start < need) end = Math.Min(start + need, Math.Max(end, next - Gap));
            if (end > next - 0.01) end = Math.Max(start + 0.3, next - Gap); // overlapping the next cue
            if (end <= start) end = start + 0.3;
            outList.Add(new SubtitleCue(start, end, c.Text));
        }
        return outList;
    }

    private static bool IsDialogue(string text)
    {
        var lines = text.Split('\n');
        return lines.Length == 2 && lines.All(l => l.TrimStart().StartsWith('-')) && lines.All(l => Length(l.Trim()) <= MaxLine + 8);
    }

    /// <summary>Two lines of about the same length (the top one a little shorter reads best), broken after punctuation when it is near.</summary>
    private static string Balance(string flat)
    {
        int cut = BestBreak(flat, flat.Length / 2);
        if (cut <= 0 || cut >= flat.Length) return flat;
        return flat[..cut].TrimEnd() + "\n" + flat[cut..].TrimStart();
    }

    private static int BestBreak(string s, int around)
    {
        int best = -1;
        double bestScore = double.MaxValue;
        // Never split a combining sequence, emoji, joiner, nonbreaking space or a Latin word.
        foreach (int i in StringInfo.ParseCombiningCharacters(s))
        {
            if (i == 0) continue;
            var left = s[i - 1];
            var right = s[i];
            if (left != ' ' && !(Cjk(left) && Cjk(right))) continue;
            char before = left == ' ' && i > 1 ? s[i - 2] : left;
            if ("«“‘¿¡([{（「『【《〈".Contains(before) || "»”’、。，．？！：；…」』】）》〉)]},.!?؛،؟۔।".Contains(right)) continue;
            double bonus = ".!?؟…。？！۔।".Contains(before) ? 12 : ",،;؛:，、：；".Contains(before) ? 6 : 0;
            double score = Math.Abs(i - around) - bonus;
            if (score < bestScore) { bestScore = score; best = i; }
        }
        return best;
    }

    private static bool Cjk(char c) => c is >= '\u3000' and <= '\u30ff' or >= '\u3400' and <= '\u9fff'
        or >= '\uff01' and <= '\uff65';

    public static string ToAssTime(double t)
    {
        if (t < 0) t = 0;
        var ts = TimeSpan.FromSeconds(t);
        return $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 10:00}";
    }

    /// <summary>Text safe inside an ASS dialogue line.</summary>
    public static string AssText(string text) =>
        new StringBuilder(Tags.Replace(text.Replace("\r", ""), "")).Replace("{", "(").Replace("}", ")").Replace("\n", "\\N").ToString();
}
