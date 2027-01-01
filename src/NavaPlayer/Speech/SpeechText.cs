using System.Text;

namespace NavaPlayer.Speech;

/// <summary>A sentence, or as much of a long one as is read at once.</summary>
public sealed record SpokenLine(double Start, double End, string Text);

/// <summary>Turns recognized words into the lines that are translated and shown.</summary>
public static class SpeechText
{
    private const double LongPause = 0.9;  // someone else speaks, or a new thought
    // longer than this a sentence is divided where the speaker takes a breath, and beyond the second pair anywhere:
    // half a sentence is hard to translate
    private const double LongSeconds = 8, TooLongSeconds = 11;
    private const int LongLetters = 100, TooManyLetters = 150;

    private static bool EndsSentence(string word)
    {
        var w = word.TrimEnd('"', '\'', '”', '’', '»', ')', ']');
        if (w.Length == 0 || w.EndsWith("...", StringComparison.Ordinal)) return false; // left open
        if (w[^1] is '?' or '!' or '؟' or '。' or '？' or '！' or '…' or '۔' or '।') return true;
        return w[^1] == '.' && !Abbreviation(w);
    }

    private static bool Abbreviation(string w) =>
        w.Length == 2 && char.IsLetter(w[0]) || w is "Mr." or "Mrs." or "Ms." or "Dr." or "St." or "vs." or "Prof." || w.Length >= 4 && w[^3] == '.';

    private static bool Breath(string word) => word.Length > 1 && word[^1] is ',' or '،' or ';' or '؛' or ':' or '、' or '，' or '—';

    /// <summary>
    /// Lines end where a sentence does or at a long pause. A sentence too long to be read at once is divided at a
    /// comma or at its longest pause, in parts of like length.
    /// </summary>
    public static List<SpokenLine> Lines(IReadOnlyList<SpokenWord> words)
    {
        var lines = new List<SpokenLine>();
        int from = 0;
        for (int i = 0; i < words.Count; i++)
        {
            bool last = i == words.Count - 1;
            if (!last && !EndsSentence(words[i].Text) && words[i + 1].Start - words[i].End < LongPause) continue;
            Divide(words, from, i, lines);
            from = i + 1;
        }
        return lines;
    }

    private static void Divide(IReadOnlyList<SpokenWord> words, int from, int to, List<SpokenLine> lines)
    {
        int letters = -1;
        for (int i = from; i <= to; i++) letters += words[i].Text.Length + 1;
        double seconds = words[to].End - words[from].Start;
        if (to - from >= 3 && (letters > LongLetters || seconds > LongSeconds))
        {
            int best = -1;
            double score = double.MinValue;
            int soFar = 0;
            for (int i = from; i < to; i++)
            {
                soFar += words[i].Text.Length + 1;
                double half = Math.Abs(soFar / (double)(letters + 1) - 0.5); // 0 in the middle, 0.5 at an end
                if (half > 0.32) continue;
                bool breath = Breath(words[i].Text) || words[i + 1].Start - words[i].End > 0.3;
                if (!breath && letters <= TooManyLetters && seconds <= TooLongSeconds) continue;
                double s = (Breath(words[i].Text) ? 0.6 : 0) + Math.Min(0.6, words[i + 1].Start - words[i].End) - half;
                if (s > score) { score = s; best = i; }
            }
            if (best >= from)
            {
                Divide(words, from, best, lines);
                Divide(words, best + 1, to, lines);
                return;
            }
        }
        var text = new StringBuilder();
        for (int i = from; i <= to; i++)
        {
            if (text.Length > 0) text.Append(' ');
            text.Append(words[i].Text);
        }
        lines.Add(new SpokenLine(words[from].Start, Math.Max(words[to].End, words[from].Start + 0.4), text.ToString()));
    }

    /// <summary>
    /// Sound that is still coming in: how many of the words heard so far are settled. A sentence is once a little has
    /// followed it; after <paramref name="longest"/> seconds without one, the words up to the best pause are.
    /// </summary>
    /// <param name="heardTo">Where the sound given to the recognizer ended.</param>
    public static int Settled(IReadOnlyList<SpokenWord> words, double heardTo, double longest = 9)
    {
        const double After = 0.7; // the recognizer may still change a word this close to the end
        for (int i = words.Count - 1; i >= 0; i--)
        {
            double next = i + 1 < words.Count ? words[i + 1].Start : heardTo;
            if (heardTo - words[i].End < After) continue;
            if (EndsSentence(words[i].Text) || next - words[i].End >= LongPause) return i + 1;
        }
        if (words.Count < 2 || heardTo - words[0].Start < longest) return 0;
        int best = 0;
        double score = double.MinValue;
        for (int i = 0; i < words.Count - 1; i++)
        {
            if (heardTo - words[i].End < 1.2 || words[i].End - words[0].Start < longest / 3) continue;
            double s = (Breath(words[i].Text) ? 0.5 : 0) + Math.Min(0.6, words[i + 1].Start - words[i].End) + (words[i].End - words[0].Start) / longest * 0.3;
            if (s > score) { score = s; best = i + 1; }
        }
        return best;
    }
}
