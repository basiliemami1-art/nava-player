using System.Text.RegularExpressions;

namespace NavaPlayer.Translation;

/// <summary>
/// Closed captions as a stream of sentences. Roll-up captions (news, talk, sport: two or three rows that
/// scroll up as the words are typed in) and paint-on captions arrive a few letters at a time, and a row on
/// screen is seldom a sentence: translated as they stand they come out in pieces ("Kn", "او", "حدود").
/// The screens are joined back into the running text, which is cut where a sentence ends, a speaker
/// changes or the speech pauses, so each translated line is a whole thought. Pop-on captions go the same
/// way: a caption that stops mid-sentence joins the next one.
/// </summary>
internal sealed class CaptionAssembler
{
    /// <summary>A sentence ending with its terminator at the very end is cut once the text holds still this long.</summary>
    private const double EndHold = 0.7;
    /// <summary>Speech stopped: what is left is cut even without a full stop.</summary>
    private const double PauseCut = 2.5;
    /// <summary>A run of speech without a full stop is cut at a comma (or a space) past this length.</summary>
    private const int LongRun = 120;

    private List<string> _screen = new();
    /// <summary>The screen was cleared: its rows stay pending until the next screen shows whether it carries on from them.</summary>
    private bool _cleared;
    /// <summary>Text that has left the screen, each piece followed by a space; the stream is this followed by the rows on screen.</summary>
    private string _final = "";
    /// <summary>Where <see cref="_final"/> starts in the stream, and how much of the stream has been cut.</summary>
    private long _base, _cut;
    private double _changedAt;

    private static readonly Regex SentenceEnd = new(@"[.!?…]+[""'’”)\]]*\s+(?=\S)", RegexOptions.Compiled);
    private static readonly Regex EndsSentence = new(@"[.!?…][""'’”)\]]*$", RegexOptions.Compiled);
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase)
    {
        "mr", "mrs", "ms", "dr", "st", "jr", "sr", "vs", "prof", "gen", "sen", "rep", "gov", "lt", "col", "sgt",
        "capt", "no", "us", "uk", "am", "pm", "inc", "co", "corp", "ft", "mt", "ave", "dept", "est", "approx",
    };

    /// <summary>The rows now on screen (empty: cleared). Returns the sentences finished, with the time they finished.</summary>
    public List<(double At, string Text)> Feed(IReadOnlyList<string> rows, double now)
    {
        if (rows.Count == 0)
        {
            _cleared = _screen.Count > 0;
            return Cut(now);
        }
        // a row that the next one starts with is the same row twice (an older caption event still up)
        rows = rows.Where((r, i) => i + 1 >= rows.Count || !rows[i + 1].StartsWith(r, StringComparison.Ordinal)).ToList();
        int gone = Overlap(_screen, rows);
        if (gone < 0) Finalize(_screen.Count);  // a new caption: the old one has left
        else Finalize(gone);                     // rows scrolled off the top
        if (gone != 0 || !rows.SequenceEqual(_screen)) _changedAt = now;
        _screen = rows.ToList();
        _cleared = false;
        return Cut(now);
    }

    /// <summary>Time passes without new captions: a pause ends the sentence being spoken.</summary>
    public List<(double At, string Text)> Tick(double now) => Cut(now);

    /// <summary>
    /// How many rows of the previous screen scrolled off, when the new screen carries on from it (the rows
    /// that stayed are the same, the last one may have grown); -1 when it is a different caption.
    /// </summary>
    private static int Overlap(List<string> prev, IReadOnlyList<string> cur)
    {
        for (int j = 0; j < prev.Count; j++)
        {
            int m = prev.Count - j;
            if (m > cur.Count) continue;
            bool same = true;
            for (int k = 0; k < m && same; k++)
                same = k == m - 1 ? cur[k].StartsWith(prev[j + k], StringComparison.Ordinal) : cur[k] == prev[j + k];
            if (same) return j;
        }
        return -1;
    }

    private void Finalize(int rows)
    {
        if (rows <= 0) return;
        _final += string.Join(" ", _screen.Take(rows)) + " ";
    }

    private string Stream() => _final + string.Join(" ", _screen);

    private List<(double At, string Text)> Cut(double now)
    {
        var done = new List<(double, string)>();
        while (true)
        {
            var s = Stream();
            int from = (int)Math.Clamp(_cut - _base, 0, s.Length);
            while (from < s.Length && char.IsWhiteSpace(s[from])) from++;
            var rest = s[from..];
            if (rest.Length == 0) break;
            int take = Boundary(rest, now);
            if (take <= 0) break;
            var sentence = rest[..take].Trim();
            _cut = _base + from + take;
            if (sentence.Any(char.IsLetter)) done.Add((now, sentence));
        }
        // what has been cut and left the screen is not needed any more
        long drop = Math.Min(_cut - _base, _final.Length);
        if (drop > 0)
        {
            _final = _final[(int)drop..];
            _base += drop;
        }
        return done;
    }

    /// <summary>How many characters of <paramref name="rest"/> make the next finished sentence (0: none yet).</summary>
    private int Boundary(string rest, double now)
    {
        int speaker = rest.IndexOf(">>", 1, StringComparison.Ordinal); // a new speaker on news captions
        for (var m = SentenceEnd.Match(rest); m.Success; m = m.NextMatch())
        {
            if (speaker > 0 && speaker < m.Index) break;
            if (IsAbbreviation(rest, m.Index)) continue;
            return m.Index + m.Length;
        }
        if (speaker > 0) return speaker;
        double still = now - _changedAt;
        bool settled = still >= EndHold || _cleared;
        if (settled && EndsSentence.IsMatch(rest)) return rest.Length;
        if (rest.Length > LongRun)
        {
            int comma = Math.Max(rest.LastIndexOf(", ", LongRun, StringComparison.Ordinal), rest.LastIndexOf("; ", LongRun, StringComparison.Ordinal));
            if (comma >= 40) return comma + 1;
            int space = rest.LastIndexOf(' ', LongRun - 20);
            if (space >= 40) return space;
        }
        if (still >= PauseCut) return rest.Length;
        return 0;
    }

    /// <summary>"Mr. Smith", "U.S. troops", "J. Lo": a full stop that does not end the sentence.</summary>
    private static bool IsAbbreviation(string text, int dot)
    {
        if (text[dot] != '.') return false;
        int start = dot;
        while (start > 0 && (char.IsLetter(text[start - 1]) || text[start - 1] == '.')) start--;
        var word = text[start..dot].Replace(".", "");
        return word.Length == 1 || Abbreviations.Contains(word);
    }
}
