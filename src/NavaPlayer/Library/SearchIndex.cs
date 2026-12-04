using System.Text;

namespace NavaPlayer.Library;

/// <summary>
/// Search over a large library without scanning every title on each keystroke. Each item's text is
/// folded once (case, Arabic and Persian letter forms, diacritics, Persian and Arabic digits, and every
/// space, half-space and punctuation removed), and every three letters of it point back to the items
/// that contain them. A query word is looked up by its three-letter pieces: only the items holding all
/// of them are checked, so "می‌خواهم", "می خواهم" and "میخواهم" find the same titles, and so do
/// "Breaking.Bad" and "breaking bad". Words shorter than three letters are checked against every item
/// (still on the folded text). Results keep the order the items were given in.
/// </summary>
public sealed class SearchIndex
{
    private readonly string[] _texts;
    private readonly Dictionary<long, int[]> _postings;

    public int Count => _texts.Length;

    public SearchIndex(IReadOnlyList<string> texts)
    {
        _texts = new string[texts.Count];
        var build = new Dictionary<long, List<int>>();
        var seen = new HashSet<long>();
        for (int i = 0; i < texts.Count; i++)
        {
            var t = _texts[i] = Fold(texts[i]);
            seen.Clear();
            for (int k = 0; k + 3 <= t.Length; k++)
            {
                long g = Gram(t, k);
                if (!seen.Add(g)) continue;
                if (!build.TryGetValue(g, out var list)) build[g] = list = new List<int>();
                list.Add(i); // items come in order, so every list stays sorted
            }
        }
        _postings = build.ToDictionary(p => p.Key, p => p.Value.ToArray());
    }

    /// <summary>Indexes (ascending) of the items matching every word of <paramref name="query"/>; null = no query (all items).</summary>
    public List<int>? Find(string query)
    {
        var words = Words(query);
        if (words.Count == 0) return null;
        // the longest word first: its pieces narrow the candidates most
        words.Sort((a, b) => b.Length.CompareTo(a.Length));
        List<int>? candidates = null;
        foreach (var w in words)
        {
            if (w.Length < 3) continue;
            var lists = new List<int[]>();
            for (int k = 0; k + 3 <= w.Length; k++)
            {
                if (!_postings.TryGetValue(Gram(w, k), out var p)) return new List<int>();
                lists.Add(p);
            }
            lists.Sort((a, b) => a.Length.CompareTo(b.Length));
            IEnumerable<int> set = candidates ?? (IEnumerable<int>)lists[0];
            var next = new List<int>();
            foreach (int i in set)
            {
                bool all = true;
                foreach (var p in lists)
                    if (Array.BinarySearch(p, i) < 0) { all = false; break; }
                if (all) next.Add(i);
            }
            candidates = next;
            if (candidates.Count == 0) return candidates;
        }
        var result = new List<int>();
        if (candidates != null)
        {
            foreach (int i in candidates)
                if (words.All(w => _texts[i].Contains(w, StringComparison.Ordinal))) result.Add(i);
        }
        else
        {
            for (int i = 0; i < _texts.Length; i++)
                if (words.All(w => _texts[i].Contains(w, StringComparison.Ordinal))) result.Add(i);
        }
        return result;
    }

    /// <summary>The words of a query, each folded (empty ones dropped).</summary>
    internal static List<string> Words(string query)
    {
        var list = new List<string>();
        foreach (var part in query.Split(new[] { ' ', '\t', '‌', '‏', '‎', ' ' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var w = Fold(part);
            if (w.Length > 0 && !list.Contains(w)) list.Add(w);
        }
        return list;
    }

    private static long Gram(string s, int k) => ((long)s[k] << 32) | ((long)s[k + 1] << 16) | s[k + 2];

    /// <summary>
    /// Lower case, one form per letter (ي ى → ی, ك → ک, ة ۀ → ه, أ إ آ ٱ → ا, ؤ → و, ئ → ی), no diacritics
    /// or tatweel, Persian and Arabic digits as 0–9, and only letters and digits kept.
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (char raw in text)
        {
            char c = raw switch
            {
                'ي' or 'ى' or 'ئ' => 'ی',
                'ك' => 'ک',
                'ة' or 'ۀ' => 'ه',
                'أ' or 'إ' or 'آ' or 'ٱ' => 'ا',
                'ؤ' => 'و',
                >= '۰' and <= '۹' => (char)('0' + (raw - '۰')),
                >= '٠' and <= '٩' => (char)('0' + (raw - '٠')),
                _ => raw,
            };
            if (c is >= 'ً' and <= 'ٟ' or 'ٰ' or 'ـ') continue; // diacritics, superscript alef, tatweel
            if (!char.IsLetterOrDigit(c)) continue;
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
