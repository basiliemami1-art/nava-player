using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Translation;

/// <summary>Closed captions rejoined into sentences before translation.</summary>
public sealed partial class TranslationSession
{
    // ------------------------------------------------------------------ closed captions as sentences

    /// <summary>The source is closed captions (EIA-608): screens are joined into sentences before translating.</summary>
    public bool CaptionStream { get; init; }
    private readonly CaptionAssembler _assembler = new();
    /// <summary>The caption clock minus playback position (to time sentences cut by a pause, between screens).</summary>
    private double _captionClockOffset;

    private void AddCaptionScreen(double at, string text)
    {
        var rows = CaptionBlocks.Replace(text, " ").Replace('\r', '\n').Split('\n')
            .Select(l => Regex.Replace(l, @"\s+", " ").Trim()).Where(l => l.Length > 0).ToList();
        if (rows.Count > 0 && !LooksLikeText(string.Join(" ", rows)))
        {
            if (++_junkLines == 5 && _goodLines == 0) ReportProgress();
            return; // junk must not join the running text
        }
        _captionClockOffset = at - _position;
        AddSentences(_assembler.Feed(rows, at));
    }

    private void AddSentences(List<(double At, string Text)> sentences)
    {
        if (sentences.Count == 0) return;
        long now = Environment.TickCount64;
        lock (_gate)
        {
            foreach (var (at, raw) in sentences)
            {
                var text = CaptionCase(Speaker(SettingsService.Current.SubtitleCleanSdh ? SdhCleaner.Clean(raw) : raw));
                if (text.Length == 0 || !LooksLikeText(text)) continue;
                int first = text.IndexOf(text.FirstOrDefault(char.IsLetter));
                if (first >= 0 && char.IsLower(text[first])) text = text[..first] + char.ToUpperInvariant(text[first]) + text[(first + 1)..];
                _goodLines++;
                if (MainWindow.IsTestMode) Log.Info($"live sentence {at:0.00}: {text}");
                double start = Math.Max(at, _units.Count > 0 ? _units[^1].Start + 0.05 : at);
                _units.Add(new TranslationUnit
                {
                    Start = start,
                    End = start + Estimate(text),
                    Source = text,
                    ChangedAt = now,
                    Index = _units.Count,
                });
            }
            if (_units.Count > LiveMaxUnits)
            {
                _units.RemoveRange(0, LiveMaxUnits / 4);
                for (int k = 0; k < _units.Count; k++) _units[k].Index = k;
            }
        }
        _wake.Release();
    }

    /// <summary>Live: the line on screen went away; lines whose end was unknown end now.</summary>
    public void EndLive(double time)
    {
        if (CaptionStream)
        {
            AddSentences(_assembler.Feed(Array.Empty<string>(), time));
            return;
        }
        lock (_gate)
            for (int k = _units.Count - 1; k >= 0 && k >= _units.Count - 4; k--)
                if (_units[k].OpenEnd && _units[k].Start < time)
                {
                    _units[k].End = Math.Max(_units[k].Start + 0.3, time);
                    _units[k].OpenEnd = false;
                }
    }

    private static void Retext(TranslationUnit u, string text, long now)
    {
        u.Source = text;
        u.ChangedAt = now;
        u.GoogleTried = false;
        u.GeminiAttempts = 0;
        if (u.Fa != null) u.Stale = true; // the old words stay up until the new ones arrive
    }

    // Distinct: HLS WebVTT repeats a cue in each segment it overlaps, and both copies show at once.
    /// <summary>Closed captions' block characters (▉ █ ▮: the decoder's "solid space" and cursor) and music notes alone carry no words.</summary>
    private static readonly Regex CaptionBlocks = new(@"[\u2580-\u259F\u25AE\u25AF]+", RegexOptions.Compiled);

    private static string CleanLive(string text) =>
        CaptionCase(SettingsService.Current.SubtitleCleanSdh ? SdhCleaner.Clean(RawLive(text)) : RawLive(text));

    private static string RawLive(string text) => (string.Join('\n', CaptionBlocks.Replace(text, " ").Replace('\r', '\n').Split('\n').Select(l => Speaker(Regex.Replace(l, @"\s+", " ").Trim())).Where(l => l.Length > 0).Distinct()));

    /// <summary>"&gt;&gt;" (a new speaker on news captions) and a speaker's name ("BOTH:", "MAN:", "DR. LEE:") become the
    /// dash subtitles use: translated, the name reads as part of the sentence ("هر دو: آره").</summary>
    private static readonly Regex SpeakerMark = new(@"^(?:>{2,}\s*|-?\s*\(?[A-Z][A-Z0-9.'\- ]{0,22}[A-Z.]\)?:\s+)", RegexOptions.Compiled);

    private static string Speaker(string line)
    {
        var m = SpeakerMark.Match(line);
        if (!m.Success || m.Length >= line.Length) return line;
        if (!m.Value.StartsWith(">>") && m.Value.Trim().TrimEnd(':').Split(' ').Length > 3) return line;
        return "- " + line[m.Length..].TrimStart();
    }

    private static readonly Regex SentenceStart = new(@"(^|[.!?♪]\s+|\n|- )(\p{Ll})", RegexOptions.Compiled);
    private static readonly Regex LoneI = new(@"\bi\b", RegexOptions.Compiled);

    /// <summary>Captions written in capitals (most US news and older shows) in ordinary case: translators take
    /// words in capitals for names and abbreviations, and the translation comes out broken.</summary>
    private static string CaptionCase(string text)
    {
        int upper = 0, lower = 0;
        foreach (char c in text)
        {
            if (char.IsUpper(c)) upper++;
            else if (char.IsLower(c)) lower++;
        }
        if (upper < 4 || lower * 10 > upper) return text;
        var s = text.ToLowerInvariant();
        s = SentenceStart.Replace(s, m => m.Groups[1].Value + char.ToUpperInvariant(m.Groups[2].Value[0]));
        return LoneI.Replace(s, "I");
    }

    private static string DropRepeatedLines(string prev, string text)
    {
        var n = text.Split('\n');
        if (n.Length < 2) return text;
        var p = prev.Split('\n');
        for (int k = Math.Min(p.Length, n.Length); k >= 1; k--)
            if (p.AsSpan(p.Length - k).SequenceEqual(n.AsSpan(0, k))) return string.Join('\n', n.Skip(k));
        return text;
    }

    private const string PlainPunctuation = ".,!?'\"-–—:;()[]{}…♪♫’‘“”«»/&%$#*+=_،؛؟";

    /// <summary>
    /// False for caption data that is not language: broken closed captions arrive as "@V@C@V@C@C…"
    /// (FFmpeg logs "columns exceeding screen width"), and translating them only puts the junk on screen.
    /// </summary>
    public static bool LooksLikeText(string text)
    {
        var chars = text.Where(c => !char.IsWhiteSpace(c)).ToList();
        if (chars.Count(char.IsLetter) < 2) return false;
        int odd = chars.Count(c => !char.IsLetterOrDigit(c) && PlainPunctuation.IndexOf(c) < 0);
        if (odd * 5 > chars.Count) return false;                          // a fifth odd symbols
        if (chars.Count >= 10 && chars.Distinct().Count() <= 4) return false; // "VCVCCVCC…"
        if (chars.Count(c => c == '@') >= 2) return false;                    // "CBS#B@@H@"
        // a long run of a few letters over and over: "Pacasecasecasehd…", "Dscwdscwhddscw…" (a German compound has many)
        foreach (var word in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            if (word.Length >= 14 && word.Length * 2 >= 5 * word.Where(char.IsLetter).Select(char.ToLowerInvariant).Distinct().Count()) return false;
        return true;
    }

    /// <summary>How long a line whose end is not known yet is assumed to stay.</summary>
    private static double Estimate(string text) => Math.Clamp(1.2 + text.Length / 14.0, 1.5, 7);

    /// <summary>A live line still changing is translated once it holds still (or once it is due).</summary>
    private bool Settled(TranslationUnit u) => Environment.TickCount64 - u.ChangedAt >= LiveSettleMs || u.Start - _position < 0.8;
}
