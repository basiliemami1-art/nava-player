using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NavaPlayer.Services;
using NavaPlayer.Subtitles;

namespace NavaPlayer.Translation;

public sealed class TranslationUnit
{
    public int Index { get; set; }
    public double Start { get; init; }
    public double End { get; set; }
    public string Source { get; set; } = "";
    public string? Fa { get; set; }
    /// <summary>Google draft still waiting for the Gemini version (instant mode).</summary>
    public bool Draft { get; set; }
    public int GeminiAttempts { get; set; }
    public bool GoogleTried { get; set; }
    /// <summary>"gemini" or "google" — which engine produced <see cref="Fa"/>.</summary>
    public string? Engine { get; set; }

    // ---- live streams
    /// <summary>The source text changed after <see cref="Fa"/> was made (a caption still being typed out).</summary>
    public bool Stale { get; set; }
    /// <summary>When the source text last changed (Environment.TickCount64).</summary>
    public long ChangedAt { get; set; }
    /// <summary>The end is a guess until the line leaves the screen.</summary>
    public bool OpenEnd { get; set; }

    // ---- what the viewer is reading (so a better translation does not replace a line half read)
    public string? ShownFa { get; set; }
    public string? ShownSource { get; set; }
    public double ShownAt { get; set; }
}

/// <summary>
/// Translates one subtitle track to Persian and answers "what should be on screen at time t".
/// Mirrors the extension's pipeline: sentence units, playback-first scheduling,
/// an instant Google draft that Gemini later replaces, glossary, and a disk cache.
/// A live session (TV channels, streams) starts empty and is fed lines as they are read ahead
/// of playback; Gemini gets them in small batches, timed to arrive before each line is due.
/// </summary>
public sealed class TranslationSession : IDisposable
{
    private const int GeminiBatch = 32;
    private const int GeminiFirstBatch = 3;
    private const int GoogleBatch = 60;
    private const double DraftWindowAhead = 180;

    // Reading time: a Persian line stays up until it can be read, even after the spoken line ends;
    // when the next line comes sooner, the unfinished one stays above it, dimmed.
    private const double ReadCps = 13;          // characters per second read comfortably
    private const double ReactTime = 0.4;       // to notice a new line
    private const double MinOnScreen = 1.6;
    private const double MaxHoldAfterEnd = 4.0;
    private const double BridgeGap = 0.45;      // shorter blanks between lines are not shown (no flicker)

    // Live
    private const int GeminiLiveBatch = 8;
    private const double GeminiLiveLead = 4.5;  // send a line this long before it is due (Gemini answers in ~1–3 s)
    private const int GeminiLiveGapMs = 3500;   // the free quota counts requests: lines due later wait to share one
    private const double LiveWindowAhead = 120;
    private const int LiveSettleMs = 450;       // a caption still growing is translated once it holds this long
    private const int LiveMaxUnits = 4000;

    private readonly List<SubtitleCue> _cues;
    private readonly List<TranslationUnit> _units;
    private readonly bool _live;
    private readonly string _mode;
    private readonly TranslationContext _ctx;
    private readonly CancellationTokenSource _cts = new();
    private readonly string _geminiCacheFile;
    private readonly string _googleCacheFile;
    /// <summary>Gemini runs only in instant/gemini mode and with an API key.</summary>
    private readonly bool _useGemini;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0, int.MaxValue);
    private volatile bool _geminiStopped;
    private double _position;
    private Task? _glossaryTask;
    private Task? _geminiTask;
    private int _saveQueued;
    private SeriesMemory? _memory;
    /// <summary>The viewer's own glossary (settings) is not copied into a series' memory.</summary>
    private readonly HashSet<string> _customTerms =
        new(ParseCustomGlossary(SettingsService.Current.ActiveGlossary).Select(g => g.Term), StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<TranslationUnit> Units => _units;
    public IReadOnlyList<SubtitleCue> Cues => _cues;
    public string Mode => _mode;
    internal TargetLang Target => _ctx.Target;
    public bool IsLive => _live;

    /// <summary>A line read this long is not swapped for a better translation. Longer for live lines that
    /// can't be read ahead (closed captions), where Gemini can only answer after the line is up.</summary>
    public double KeepDraftAfter { get; set; } = 1.1;

    /// <summary>Live: the source sends only junk ("@V@C@V@C…": broken closed captions), nothing to translate.</summary>
    public bool SourceLooksBroken => _junkLines >= 5 && _goodLines == 0;
    private int _junkLines, _goodLines;
    public bool IsComplete { get; private set; }
    public string StatusText { get; private set; } = "";
    public bool StatusIsError { get; private set; }
    public double Progress { get; private set; }

    /// <summary>Raised (from a worker thread) whenever translations or status change.</summary>
    public event Action? Changed;

    public TranslationSession(List<SubtitleCue> cues, string title, string? sourceLang, string mode, bool isAsr)
    {
        if (SettingsService.Current.SubtitleCleanSdh) cues = SdhCleaner.Clean(cues);
        _cues = cues;
        _mode = mode;
        var s = SettingsService.Current;
        _ctx = new TranslationContext
        {
            Title = title,
            SourceLangName = GeminiTranslator.LangName(sourceLang),
            Style = s.TranslationStyle,
        };
        foreach (var g in ParseCustomGlossary(s.ActiveGlossary)) _ctx.Glossary.Add(g);
        _units = BuildUnits(cues, isAsr);
        _sourceLang = NormalizeLang(sourceLang);
        _useGemini = mode != "google" && GeminiTranslator.HasTextEngine;
        _geminiCacheFile = Path.Combine(AppPaths.SubtitleCacheDir, CacheKey("gemini") + ".json");
        _googleCacheFile = Path.Combine(AppPaths.SubtitleCacheDir, CacheKey("google") + ".json");
        LoadCache();
    }

    /// <summary>A live session: lines arrive with <see cref="AddLive"/> as the stream plays (kept in memory only).</summary>
    public TranslationSession(string title, string? sourceLang, string mode)
    {
        _live = true;
        _cues = new List<SubtitleCue>();
        _units = new List<TranslationUnit>();
        _mode = mode;
        var s = SettingsService.Current;
        _ctx = new TranslationContext
        {
            Title = title,
            SourceLangName = GeminiTranslator.LangName(sourceLang),
            Style = s.TranslationStyle,
        };
        foreach (var g in ParseCustomGlossary(s.ActiveGlossary)) _ctx.Glossary.Add(g);
        _sourceLang = NormalizeLang(sourceLang);
        _useGemini = mode != "google" && GeminiTranslator.HasTextEngine;
        _geminiCacheFile = _googleCacheFile = "";
    }

    private readonly string _sourceLang;

    public void Start(double position)
    {
        _position = position;
        var ct = _cts.Token;
        if (_live && FromSpeech)
        {
            IsComplete = true; // the lines come translated from the speech pass
            return;
        }
        if (_live)
        {
            IsComplete = true; // nothing to finish: lines keep coming
            ReportProgress();
            // Google drafts cover every line at once; Gemini rewrites them before they are due.
            _ = Task.Run(() => GoogleLoop(draftOnly: true, ct), ct);
            if (_useGemini) _ = Task.Run(() => GeminiLiveLoop(ct), ct);
            return;
        }
        if (_units.Count == 0) { SetStatus(L.T("این زیرنویس متنی برای ترجمه ندارد", "These subtitles have no text to translate"), 0, true); return; }
        if (_units.All(u => u.Fa != null && !u.Draft))
        {
            IsComplete = true;
            SetStatus(L.T("ترجمهٔ زیرنویس آماده است (از حافظه) ✓", "Translated subtitles are ready (from memory) ✓"), 1, false);
            return;
        }
        if (!_useGemini || GeminiTranslator.TextBlocked)
        {
            // Google only (chosen, no Gemini key yet, or today's free Gemini quota used up): everything with Google.
            if (_useGemini)
            {
                _geminiStopped = true;
                lock (_gate) foreach (var u in _units) u.Draft = false;
            }
            _ = Task.Run(() => GoogleLoop(draftOnly: false, ct), ct);
            return;
        }
        switch (_mode)
        {
            case "gemini":
                _geminiTask = Task.Run(() => GeminiLoop(ct), ct);
                break;
            default: // instant
                _ = Task.Run(() => GoogleLoop(draftOnly: true, ct), ct);
                _geminiTask = Task.Run(() => GeminiLoop(ct), ct);
                break;
        }
    }

    /// <summary>Tell the scheduler where playback is, so the next batch starts there.</summary>
    public void UpdatePosition(double position, bool seeked)
    {
        _position = position;
        if (CaptionStream && _live) AddSentences(_assembler.Tick(position + _captionClockOffset)); // a pause ends a sentence
        if (seeked) _wake.Release();
    }

    // ------------------------------------------------------------------ memory, corrections, style

    /// <summary>
    /// What earlier episodes (or an earlier viewing) taught: names and terms, forms of address and the viewer's
    /// corrections. Lines the viewer corrected before keep their wording. Call before <see cref="Start"/>.
    /// </summary>
    public void UseMemory(SeriesMemory memory)
    {
        _memory = memory;
        lock (memory)
        {
            foreach (var t in memory.Glossary)
                if (!_ctx.Glossary.Any(x => string.Equals(x.Term, t.Term, StringComparison.OrdinalIgnoreCase)))
                    _ctx.Glossary.Add(new GlossaryEntry { Term = t.Term, Fa = t.Fa });
            if (!string.IsNullOrWhiteSpace(memory.Address)) _ctx.Address = memory.Address;
            if (!string.IsNullOrWhiteSpace(memory.Topic)) _ctx.Topic = memory.Topic;
            if (!string.IsNullOrWhiteSpace(memory.Register)) _ctx.Register = memory.Register;
            lock (_ctx.Preferred)
                foreach (var c in memory.Corrections.TakeLast(15)) _ctx.Preferred.Add((c.Source, c.Fa));
        }
        int applied = 0;
        lock (_gate)
            foreach (var u in _units)
                if (memory.CorrectionFor(u.Source) is { } fa)
                {
                    u.Fa = fa; u.Draft = false; u.Engine = "user"; applied++;
                }
        Log.Info($"translation memory: terms={memory.Glossary.Count} address={(memory.Address != null ? "yes" : "no")} corrections={memory.Corrections.Count} applied={applied}");
    }

    /// <summary>The line on screen at a time (or the one before it, while it is still being read).</summary>
    public TranslationUnit? UnitOnScreen(double t)
    {
        lock (_gate)
        {
            int i = UnitAt(t);
            if (i < 0) return null;
            var u = _units[i];
            if (u.Fa != null && t < DisplayEnd(u, u.Fa) + 0.5) return u;
            return i > 0 && _units[i - 1].Fa is { } pf && t < DisplayEnd(_units[i - 1], pf) + 0.5 ? _units[i - 1] : u.Fa != null ? u : null;
        }
    }

    /// <summary>
    /// The viewer rewrote a line: it is final, every identical line gets it too, later lines follow its wording,
    /// and the series' memory keeps it for the next episodes. Returns how many lines changed.
    /// </summary>
    public int Correct(TranslationUnit unit, string fa)
    {
        fa = TargetLanguage.Normalize(fa.Trim(), Target);
        if (fa.Length == 0) return 0;
        var norm = SeriesMemory.Normalize(unit.Source);
        int n = 0;
        lock (_gate)
            foreach (var u in _units)
                if (u == unit || SeriesMemory.Normalize(u.Source) == norm)
                {
                    u.Fa = fa; u.Draft = false; u.Stale = false; u.Engine = "user"; u.ShownFa = null; n++;
                }
        lock (_ctx.Preferred)
        {
            _ctx.Preferred.RemoveAll(p => SeriesMemory.Normalize(p.Source) == norm);
            _ctx.Preferred.Add((unit.Source, fa));
        }
        if (_memory != null)
        {
            _memory.AddCorrection(unit.Source, fa);
            _memory.Save();
        }
        Log.Info($"correction: {n} line(s) | {unit.Source.Replace('\n', ' ')} => {fa}");
        QueueSave();
        Changed?.Invoke();
        return n;
    }

    /// <summary>The style translation now follows ("auto", "casual", "formal", "literary").</summary>
    public string Style => _ctx.Style;

    /// <summary>
    /// Translate again in another style, the whole film or only the lines between two times. Lines the viewer
    /// corrected stay. False when no AI engine can do it now (no key, today's quota used up) or nothing matched.
    /// </summary>
    public bool Restyle(string style, double from = double.NegativeInfinity, double to = double.PositiveInfinity)
    {
        if (_live || !_useGemini || GeminiTranslator.TextBlocked) return false;
        int n = 0;
        lock (_gate)
        {
            _ctx.Style = style;
            foreach (var u in _units)
                if (u.End >= from && u.Start <= to && u.Engine != "user")
                {
                    if (u.Fa != null) u.Draft = true;
                    u.GeminiAttempts = 0;
                    n++;
                }
        }
        if (n == 0) return false;
        _geminiStopped = false;
        IsComplete = false;
        StatusIsError = false;
        Log.Info($"restyle: {style} {n} line(s) {(double.IsInfinity(from) ? "whole" : $"{from:0.0}-{to:0.0}")}");
        if (_geminiTask == null || _geminiTask.IsCompleted) _geminiTask = Task.Run(() => GeminiLoop(_cts.Token), _cts.Token);
        else _wake.Release();
        ReportProgress();
        return true;
    }

    // ------------------------------------------------------------------ live lines

    /// <summary>
    /// YouTube's own Persian machine translation of the same captions, laid over the lines before anything is
    /// asked: they show at once and cost nothing. In Google mode they are final (Google only fills gaps);
    /// with Gemini they are drafts it rewrites while its quota lasts. Returns how many lines got one.
    /// </summary>
    public int SeedFromYouTube(IReadOnlyList<SubtitleCue> fa)
    {
        var sorted = fa.Where(c => !string.IsNullOrWhiteSpace(c.Text)).OrderBy(c => c.Start).ToList();
        int seeded = 0, j = 0;
        bool draft = _useGemini && _mode != "google" && !GeminiTranslator.TextBlocked;
        lock (_gate)
        {
            foreach (var u in _units)
            {
                if (u.Fa != null) continue; // a cached translation is better
                while (j < sorted.Count && (sorted[j].Start + sorted[j].End) / 2 < u.Start - 0.05) j++;
                var parts = new List<string>();
                for (int k = j; k < sorted.Count && (sorted[k].Start + sorted[k].End) / 2 < u.End + 0.05; k++)
                    parts.Add(sorted[k].Text.Replace('\n', ' ').Trim());
                if (parts.Count == 0) continue;
                u.Fa = TargetLanguage.Normalize(string.Join(Target.Code is "zh-CN" or "ja" ? "" : " ", parts), Target);
                u.Draft = draft;
                u.Engine = "youtube";
                seeded++;
            }
        }
        return seeded;
    }

    /// <summary>Subtitles made from the video's speech: lines arrive already translated, nothing runs in the background.</summary>
    public bool FromSpeech { get; init; }

    /// <summary>Speech subtitles: a finished line (heard and translated by Gemini), kept in time order.</summary>
    public void AddFinished(double start, double end, string source, string fa)
    {
        lock (_gate)
        {
            int at = _units.Count;
            while (at > 0 && _units[at - 1].Start > start) at--;
            _units.Insert(at, new TranslationUnit
            {
                Start = start,
                End = end,
                Source = source,
                Fa = fa,
                Engine = "gemini",
                ChangedAt = Environment.TickCount64,
            });
            for (int k = at; k < _units.Count; k++) _units[k].Index = k;
        }
        Changed?.Invoke();
    }

    /// <summary>Speech subtitles: what is being made (the status chip and the panel show it).</summary>
    public void SetSpeechStatus(string text, bool error = false) => SetStatus(text, 1, error);

    /// <summary>Live: a subtitle line seen ahead of playback (times on the subtitle clock; end null while unknown).</summary>
    public void AddLive(double start, double? end, string text)
    {
        if (!_live) return;
        if (CaptionStream)
        {
            AddCaptionScreen(start, text);
            return;
        }
        text = CleanLive(text);
        if (text.Length == 0) return;
        if (!LooksLikeText(text))
        {
            if (++_junkLines == 5 && _goodLines == 0) ReportProgress();
            return;
        }
        _goodLines++;
        long now = Environment.TickCount64;
        lock (_gate)
        {
            // the same line again: sent twice, its end now known, or its text grown or corrected
            int same = _units.FindLastIndex(u => Math.Abs(u.Start - start) < 0.08);
            if (same >= 0)
            {
                var s = _units[same];
                if (end != null) { s.End = end.Value; s.OpenEnd = false; }
                if (s.Source == text) return;
                Retext(s, text, now);
            }
            else if (!Continues(start, end, ref text, now))
            {
                int at = _units.FindLastIndex(u => u.Start < start);
                if (at >= 0 && _units[at] is { OpenEnd: true } open && open.End > start) open.End = start;
                _units.Insert(at + 1, new TranslationUnit
                {
                    Start = start,
                    End = end ?? start + Estimate(text),
                    OpenEnd = end == null,
                    Source = text,
                    ChangedAt = now,
                });
                if (_units.Count > LiveMaxUnits) _units.RemoveRange(0, LiveMaxUnits / 4);
                for (int k = 0; k < _units.Count; k++) _units[k].Index = k;
            }
        }
        _wake.Release();
    }

    /// <summary>
    /// Captions written out a few words at a time (the new text extends the last line) and roll-up
    /// captions (the lines already on screen are repeated above the new one) join the line before.
    /// Returns true when the text was merged into it; otherwise <paramref name="text"/> keeps only what is new.
    /// </summary>
    private bool Continues(double start, double? end, ref string text, long now)
    {
        int at = _units.FindLastIndex(u => u.Start < start);
        if (at < 0) return false;
        var prev = _units[at];
        if (start - prev.Start > 10 || start - prev.End > 1.5) return false;
        if (text.Length > prev.Source.Length && text.StartsWith(prev.Source, StringComparison.Ordinal))
        {
            Retext(prev, text, now);
            prev.End = Math.Max(prev.End, end ?? start + Estimate(text));
            prev.OpenEnd = end == null;
            return true;
        }
        var fresh = DropRepeatedLines(prev.Source, text);
        if (fresh.Length == 0)
        {
            prev.End = Math.Max(prev.End, end ?? start + 1);
            return true;
        }
        text = fresh;
        return false;
    }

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

    // ------------------------------------------------------------------ display

    /// <summary>What to show at <paramref name="t"/>: the Persian line, the previous one while it is still
    /// being read (shown dimmed above it), and the original text.</summary>
    public (string? Fa, string? Prev, string? Source) At(double t)
    {
        lock (_gate) // a live session's lines are added from the player thread
        {
            var (fa, prev) = FaAt(t);
            return (fa, prev, SourceAt(t));
        }
    }

    /// <summary>The translated lines that start between two times (for the voice dub).</summary>
    public List<Playback.DubLine> FaLines(double from, double to)
    {
        var list = new List<Playback.DubLine>();
        lock (_gate)
        {
            for (int i = Math.Max(0, UnitAt(from)); i < _units.Count && _units[i].Start <= to; i++)
            {
                var u = _units[i];
                if (u.Start < from || string.IsNullOrWhiteSpace(u.Fa)) continue;
                double end = u.OpenEnd ? Math.Max(u.End, u.Start + 2.5) : u.End;
                list.Add(new Playback.DubLine(u.Start, end, u.Fa!, u.Draft && !_geminiStopped));
            }
        }
        return list;
    }

    /// <summary>What has been said up to a time, original and Persian (for the video assistant).</summary>
    public List<(double Start, string Source, string? Fa)> TranscriptUntil(double t)
    {
        lock (_gate) return _units.Where(u => u.Start <= t).Select(u => (u.Start, u.Source, u.Fa)).ToList();
    }

    private int UnitAt(double t)
    {
        int lo = 0, hi = _units.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_units[mid].Start <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        return found;
    }

    /// <summary>Until when a line stays up: its own end, or longer while it still needs reading time.</summary>
    private static double DisplayEnd(TranslationUnit u, string fa)
    {
        double read = Math.Max(MinOnScreen, ReactTime + fa.Length / ReadCps);
        return Math.Max(u.End, Math.Min(u.Start + read, u.End + MaxHoldAfterEnd));
    }

    /// <summary>The words to show for a line that is on screen (null while it has none worth showing).</summary>
    private string? Shown(TranslationUnit u, double t)
    {
        var fa = u.Fa;
        if (fa == null) return null;
        // Gemini mode on a stream: Gemini normally answers before the line is due; Google covers a late one.
        if (_live && u.Draft && _mode == "gemini" && t < u.Start + 1.0) return null;
        bool sameReading = u.ShownFa != null && t >= u.ShownAt && t < u.ShownAt + 30;
        // A line read for a while keeps its words when a better translation of the same text arrives:
        // starting it again is worse than a slightly rougher wording.
        if (sameReading && u.ShownFa != fa && u.ShownSource == u.Source && t - u.ShownAt >= KeepDraftAfter)
            return u.ShownFa;
        if (!sameReading || u.ShownFa != fa) { u.ShownFa = fa; u.ShownSource = u.Source; u.ShownAt = t; }
        return fa;
    }

    private (string? Fa, string? Prev) FaAt(double t)
    {
        int i = UnitAt(t);
        if (i < 0) return (null, null);
        var u = _units[i];
        var p = i > 0 ? _units[i - 1] : null;
        bool prevUp = p?.Fa is { } pRaw && t < DisplayEnd(p, pRaw);
        if (u.Fa is { } raw)
        {
            double end = DisplayEnd(u, raw);
            // a blank shorter than a blink before the next line is not shown
            bool bridge = t >= end && i + 1 < _units.Count && _units[i + 1].Start - end < BridgeGap;
            if (t >= end && !bridge) return (null, null); // the newer line has gone: an older one does not come back
            if (Shown(u, t) is { } fa)
            {
                var page = Page(fa, u.Start, Math.Max(u.End, end - 0.2), t);
                string? prev = null;
                if (prevUp && !bridge && Shown(p!, t) is { } pf)
                {
                    // the previous line came down too soon to be read: it stays above, until read
                    double pEnd = DisplayEnd(p!, pf);
                    var pp = Page(pf, p!.Start, Math.Max(p.End, pEnd - 0.2), t);
                    if (pp.Length + page.Length <= 150 || t - p.Start < 0.6 * (pEnd - p.Start)) prev = pp;
                }
                return (page, prev);
            }
        }
        // this line has no translation yet: the previous one while it is still being read
        if (prevUp && Shown(p!, t) is { } only)
            return (Page(only, p!.Start, Math.Max(p.End, DisplayEnd(p, only) - 0.2), t), null);
        return (null, null);
    }

    private string? SourceAt(double t)
    {
        if (_live)
        {
            int u = UnitAt(t);
            return u >= 0 && t < _units[u].End ? _units[u].Source : null;
        }
        int lo = 0, hi = _cues.Count - 1, found = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) / 2;
            if (_cues[mid].Start <= t) { found = mid; lo = mid + 1; } else hi = mid - 1;
        }
        if (found < 0) return null;
        var c = _cues[found];
        return t < c.End ? c.Text : null;
    }

    /// <summary>Splits long Persian text into one/two-line pages timed by length.</summary>
    private static string Page(string fa, double start, double end, double t)
    {
        int lines = Math.Clamp(SettingsService.Current.PersianLines, 1, 2);
        int max = lines == 2 ? 92 : 50;
        if (fa.Length <= max) return fa;
        var words = fa.Replace('\n', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var pages = new List<string>();
        var sb = new StringBuilder();
        foreach (var w in words)
        {
            if (sb.Length > 0 && sb.Length + 1 + w.Length > max)
            {
                pages.Add(sb.ToString());
                sb.Clear();
            }
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(w);
            // prefer to break after punctuation once the page is reasonably full
            if (sb.Length > max * 0.6 && Regex.IsMatch(w, "[.،؛!؟:…]$")) { pages.Add(sb.ToString()); sb.Clear(); }
        }
        if (sb.Length > 0) pages.Add(sb.ToString());
        if (pages.Count == 1) return pages[0];
        double total = pages.Sum(p => p.Length);
        double span = Math.Max(0.5, end - start);
        double acc = start;
        foreach (var p in pages)
        {
            acc += span * p.Length / total;
            if (t < acc) return p;
        }
        return pages[^1];
    }

    // ------------------------------------------------------------------ scheduling

    private List<TranslationUnit> NextBatch(Func<TranslationUnit, bool> want, int maxUnits, int maxChars, double? windowAhead)
    {
        lock (_gate)
        {
            double pos = _position;
            int startIdx = _units.FindIndex(u => u.End >= pos - 2);
            if (startIdx < 0) startIdx = _units.Count;
            var order = Enumerable.Range(startIdx, _units.Count - startIdx);
            if (windowAhead == null) order = order.Concat(Enumerable.Range(0, startIdx));
            var batch = new List<TranslationUnit>();
            int chars = 0;
            foreach (var i in order)
            {
                var u = _units[i];
                if (windowAhead != null && u.Start > pos + windowAhead) break;
                if (!want(u))
                {
                    if (batch.Count > 0 && windowAhead == null) continue;
                    continue;
                }
                if (batch.Count > 0 && (chars + u.Source.Length > maxChars || batch.Count >= maxUnits)) break;
                // keep batches contiguous so neighbouring lines give each other context
                if (batch.Count > 0 && u.Index != batch[^1].Index + 1 && batch.Count >= Math.Min(maxUnits, 4)) break;
                batch.Add(u);
                chars += u.Source.Length;
            }
            return batch;
        }
    }

    private async Task GoogleLoop(bool draftOnly, CancellationToken ct)
    {
        int failures = 0;
        while (!ct.IsCancellationRequested)
        {
            var batch = _live
                ? NextBatch(u => (u.Fa == null || u.Stale) && !u.GoogleTried && Settled(u), GoogleBatch, GoogleTranslator.MaxCharsPerRequest, LiveWindowAhead)
                : NextBatch(u => u.Fa == null && !u.GoogleTried, GoogleBatch, GoogleTranslator.MaxCharsPerRequest,
                    draftOnly ? DraftWindowAhead : null);
            if (batch.Count == 0)
            {
                if (_live) { await WaitWake(TimeSpan.FromMilliseconds(300), ct); continue; }
                if (!draftOnly) { Finish(); return; }
                bool allDone;
                lock (_gate) allDone = _units.All(u => u.Fa != null);
                if (allDone) return;
                await WaitWake(TimeSpan.FromSeconds(3), ct);
                continue;
            }
            try
            {
                var sent = batch.Select(u => u.Source).ToList();
                var tr = await GoogleTranslator.TranslateAsync(sent.Select(s => s.Replace('\n', ' ')).ToList(), _sourceLang, Target.Code, ct);
                ct.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        if (batch[i].Source != sent[i]) continue; // the live line changed meanwhile: translated again
                        batch[i].GoogleTried = true;
                        if (batch[i].Fa != null && !batch[i].Draft && !batch[i].Stale) continue; // Gemini got there first
                        batch[i].Fa = TargetLanguage.Normalize(tr[i], Target);
                        batch[i].Engine = "google";
                        batch[i].Draft = _useGemini && !_geminiStopped;
                        batch[i].Stale = false;
                    }
                }
                failures = 0;
                QueueSave();
                ReportProgress();
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex)
            {
                Log.Warn("google translate failed: " + ex.Message);
                if (++failures >= 3)
                {
                    foreach (var u in batch) u.GoogleTried = true;
                    if (_mode == "google") SetStatus(L.T("ترجمهٔ گوگل ممکن نشد (اینترنت یا فیلترشکن را بررسی کنید)", "Google translation failed (check the internet or your VPN)"), Progress, true);
                    failures = 0;
                }
                await Task.Delay(1500 * failures, ct);
            }
        }
    }

    private async Task GeminiLoop(CancellationToken ct)
    {
        if (_units.Count > 40 && _glossaryTask == null)
            _glossaryTask = Task.Run(() => BuildGlossary(ct), ct);

        bool first = true;
        int consecutiveFailures = 0;
        while (!ct.IsCancellationRequested)
        {
            if (!first && _glossaryTask != null && !_glossaryTask.IsCompleted)
            {
                SetStatus(L.T("ساخت واژه‌نامهٔ ویدیو برای یکدستی ترجمه…", "Building the video's glossary for consistent translation…"), Progress, false);
                await Task.WhenAny(_glossaryTask, Task.Delay(25000, ct));
            }

            var batch = NextBatch(u => (u.Fa == null || u.Draft) && u.GeminiAttempts < 2,
                first ? GeminiFirstBatch : GeminiBatch, 9000, null);
            if (batch.Count == 0) { Finish(); return; }
            first = false;

            try
            {
                lock (_gate)
                {
                    int s = batch[0].Index, e = batch[^1].Index;
                    _ctx.PrevContext = string.Join("\n", _units.Skip(Math.Max(0, s - 3)).Take(Math.Min(3, s))
                        .Select(u => u.Fa != null && !u.Draft ? $"{u.Source} → {u.Fa}" : u.Source));
                    _ctx.NextContext = string.Join("\n", _units.Skip(e + 1).Take(2).Select(u => u.Source));
                }
                ReportProgress(L.T("ترجمه با ", "Translating with ") + GeminiTranslator.LastEngine);
                var tr = await GeminiTranslator.TranslateAsync(batch.Select(u => u.Source).ToList(), _ctx, ct);
                lock (_gate)
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        batch[i].GeminiAttempts++;
                        if (tr[i] != null) { batch[i].Fa = tr[i]; batch[i].Draft = false; batch[i].Engine = "gemini"; }
                    }
                }
                consecutiveFailures = 0;
                QueueSave();
                ReportProgress();
            }
            catch (OperationCanceledException) { return; }
            catch (GeminiException ex) when (ex.Fatal)
            {
                Log.Warn("gemini stopped: " + ex.Message);
                StopGemini(ex.Message, ct);
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("gemini batch failed: " + ex.Message);
                foreach (var u in batch) u.GeminiAttempts++;
                if (++consecutiveFailures >= 3)
                {
                    StopGemini(ex.Message, ct);
                    return;
                }
                await Task.Delay(2000 * consecutiveFailures, ct);
            }
        }
    }

    /// <summary>
    /// Live: lines go to Gemini in small batches with the lines around them as context. A batch is sent
    /// when its first line is due within <see cref="GeminiLiveLead"/> seconds (lines are read ahead of
    /// playback, so usually several share a request), and requests are spaced: the free quota counts them.
    /// </summary>
    private async Task GeminiLiveLoop(CancellationToken ct)
    {
        int failures = 0;
        long lastCall = -GeminiLiveGapMs;
        while (!ct.IsCancellationRequested)
        {
            if (GeminiTranslator.TextBlocked)
            {
                // today's free quota is used up: Google lines are final until it resets, then Gemini again
                if (!_geminiStopped)
                {
                    _geminiStopped = true;
                    lock (_gate) foreach (var u in _units) u.Draft = false;
                    ReportProgress();
                }
                await Task.Delay(30000, ct);
                continue;
            }
            if (_geminiStopped)
            {
                _geminiStopped = false;
                ReportProgress();
            }

            int count;
            lock (_gate) count = _units.Count;
            if (_glossaryTask == null && count >= 30)
                _glossaryTask = Task.Run(() => BuildGlossary(ct), ct); // the programme's terms, once enough has been said

            var batch = NextBatch(u => (u.Fa == null || u.Draft || u.Stale) && u.GeminiAttempts < 2 && u.End > _position - 1 && Settled(u),
                GeminiLiveBatch, 4000, LiveWindowAhead);
            if (batch.Count == 0) { await WaitWake(TimeSpan.FromMilliseconds(400), ct); continue; }
            double due = batch[0].Start - _position;
            if (batch.Count < GeminiLiveBatch && due > GeminiLiveLead)
            {
                await WaitWake(TimeSpan.FromMilliseconds(Math.Clamp((due - GeminiLiveLead) * 1000, 100, 800)), ct);
                continue;
            }
            long gap = Environment.TickCount64 - lastCall;
            if (gap < GeminiLiveGapMs)
            {
                await Task.Delay((int)Math.Min(GeminiLiveGapMs - gap, 400), ct);
                continue; // pick again: more lines may have arrived to share the request
            }
            lastCall = Environment.TickCount64;

            var sent = batch.Select(u => u.Source).ToList();
            try
            {
                lock (_gate)
                {
                    int s = batch[0].Index, e = batch[^1].Index;
                    _ctx.PrevContext = string.Join("\n", _units.Skip(Math.Max(0, s - 4)).Take(Math.Min(4, s))
                        .Select(u => u.Fa != null && !u.Draft ? $"{u.Source.Replace('\n', ' ')} → {u.Fa}" : u.Source.Replace('\n', ' ')));
                    _ctx.NextContext = string.Join("\n", _units.Skip(e + 1).Take(2).Select(u => u.Source.Replace('\n', ' ')));
                }
                var tr = await GeminiTranslator.TranslateAsync(sent, _ctx, ct);
                lock (_gate)
                {
                    for (int i = 0; i < batch.Count; i++)
                    {
                        if (batch[i].Source != sent[i]) continue; // changed meanwhile: translated again
                        batch[i].GeminiAttempts++;
                        if (tr[i] == null) continue;
                        batch[i].Fa = tr[i];
                        batch[i].Draft = false;
                        batch[i].Stale = false;
                        batch[i].Engine = "gemini";
                    }
                }
                failures = 0;
                ReportProgress();
            }
            catch (OperationCanceledException) { return; }
            catch (GeminiException ex) when (ex.Kind == GeminiErrorKind.QuotaExhausted)
            {
                Log.Info("gemini: " + ex.Message); // the loop waits for the quota (IsBlocked)
                lock (_gate) foreach (var u in batch) u.GeminiAttempts = 0;
            }
            catch (GeminiException ex) when (ex.Fatal)
            {
                Log.Warn("gemini stopped: " + ex.Message);
                StopGemini(ex.Message, ct);
                return;
            }
            catch (Exception ex)
            {
                Log.Warn("gemini live batch failed: " + ex.Message);
                lock (_gate) foreach (var u in batch) u.GeminiAttempts++;
                if (++failures >= 3)
                {
                    // a live programme goes on for hours: rest a while on Google, then try Gemini again
                    SetStatus(L.T("Gemini موقتاً پاسخ نمی‌دهد — زیرنویس با گوگل ادامه دارد و کمی بعد دوباره امتحان می‌شود", "Gemini isn't responding for now — subtitles continue with Google and it'll be retried shortly"), 1, true);
                    await Task.Delay(45000, ct);
                    failures = 0;
                    ReportProgress();
                }
                else await Task.Delay(1500 * failures, ct);
            }
        }
    }

    /// <summary>Gemini can't continue (no key, quota…): keep the viewer covered with Google.</summary>
    private void StopGemini(string reason, CancellationToken ct)
    {
        _geminiStopped = true;
        lock (_gate) foreach (var u in _units) if (u.Draft) u.Draft = false;
        if (GeminiTranslator.TextBlocked) ReportProgress(); // used-up quota: Google carries on, nothing is wrong
        else SetStatus(reason + L.T(" — ادامه با ترجمهٔ گوگل", " — continuing with Google translation"), Progress, true);
        if (_mode == "gemini" && !_live) _ = Task.Run(() => GoogleLoop(draftOnly: false, ct), ct);
        else _wake.Release();
    }

    private async Task BuildGlossary(CancellationToken ct)
    {
        try
        {
            List<string> sources;
            lock (_gate) sources = _units.Select(u => u.Source).ToList();
            var lines = new List<string>();
            int step = Math.Max(1, sources.Count / 220);
            for (int i = 0; i < sources.Count && lines.Count < 220; i += step) lines.Add(sources[i].Replace('\n', ' '));
            var sample = string.Join("\n", lines);
            await GeminiTranslator.BuildGlossaryAsync(sample.Length > 11000 ? sample[..11000] : sample, _ctx, ct);
            ct.ThrowIfCancellationRequested();
            Log.Info($"glossary ready: topic={_ctx.Topic} register={_ctx.Register} terms={_ctx.Glossary.Count}");
            if (_memory != null)
            {
                _memory.Learn(_ctx, _customTerms);
                _memory.Save();
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Log.Warn("glossary failed: " + ex.Message); }
    }

    private async Task WaitWake(TimeSpan timeout, CancellationToken ct)
    {
        try { await _wake.WaitAsync(timeout, ct); } catch (OperationCanceledException) { }
    }

    private void Finish()
    {
        bool done;
        lock (_gate) done = _units.All(u => u.Fa != null && !u.Draft);
        if (!done) { ReportProgress(); return; }
        IsComplete = true;
        bool anyGoogle;
        lock (_gate) anyGoogle = _units.Any(u => u.Engine == "google");
        var engine = anyGoogle ? L.T("گوگل", "Google") : GeminiTranslator.LastEngine;
        if (!_useGemini && _mode != "google")
            SetStatus(L.T("ترجمهٔ زیرنویس (گوگل) آماده است — برای ترجمهٔ روان‌تر، کلید رایگان Gemini را در تنظیمات وارد کنید", "Translated subtitles (Google) are ready — for a more fluent translation, enter a free Gemini key in Settings"), 1, false);
        else if (_geminiStopped && GeminiTranslator.TextBlocked)
            SetStatus(L.T($"ترجمهٔ زیرنویس ({engine}) آماده است — ", $"Translated subtitles ({engine}) are ready — ") + GeminiTranslator.QuotaNote, 1, false);
        else if (!StatusIsError)
            SetStatus(L.T($"ترجمهٔ زیرنویس ({engine}) آماده است ✓", $"Translated subtitles ({engine}) are ready ✓"), 1, false);
        QueueSave();
    }

    private void ReportProgress(string? label = null)
    {
        if (_live)
        {
            bool quotaOut = _useGemini && _geminiStopped && GeminiTranslator.TextBlocked;
            if (StatusIsError && _geminiStopped && !quotaOut) { Changed?.Invoke(); return; }
            int lines;
            lock (_gate) lines = _units.Count(u => u.Fa != null);
            if (lines == 0 && SourceLooksBroken)
            {
                SetStatus(L.T("زیرنویس این شبکه دادهٔ خراب و بی‌معنی است (مثل @V@C…) و ترجمه‌شدنی نیست", "This channel's captions are corrupt, meaningless data (like @V@C…) and can't be translated"), 1, true);
                return;
            }
            string engine = _useGemini && !_geminiStopped ? GeminiTranslator.LastEngine : L.T("گوگل", "Google");
            string live = lines == 0
                ? L.T($"ترجمهٔ زندهٔ زیرنویس با {engine} — منتظر نخستین جمله…", $"Live caption translation with {engine} — waiting for the first sentence…")
                : L.T($"ترجمهٔ زندهٔ زیرنویس با {engine} · {Fa.Digits(lines.ToString())} جمله", $"Live caption translation with {engine} · {Fa.Digits(lines.ToString())} sentences");
            if (!_useGemini && _mode != "google") live += L.T(" — برای ترجمهٔ روان‌تر، کلید رایگان Gemini را در تنظیمات وارد کنید", " — for a more fluent translation, enter a free Gemini key in Settings");
            if (quotaOut) live += " — " + GeminiTranslator.QuotaNote;
            SetStatus(live, 1, false);
            return;
        }
        int total, finals, drafts;
        lock (_gate)
        {
            total = _units.Count;
            finals = _units.Count(u => u.Fa != null && !u.Draft);
            drafts = _units.Count(u => u.Fa != null && u.Draft);
        }
        double p = total == 0 ? 1 : (double)finals / total;
        bool quota = _useGemini && _geminiStopped && GeminiTranslator.TextBlocked;
        if (StatusIsError && _geminiStopped && !quota)
        {
            Progress = p;
            Changed?.Invoke();
            return;
        }
        string text = quota ? L.T($"ترجمه با گوگل… {Fa.Percent(p)} — {GeminiTranslator.QuotaNote}", $"Translating with Google… {Fa.Percent(p)} — {GeminiTranslator.QuotaNote}") : (_useGemini ? _mode : "google") switch
        {
            "google" => L.T($"ترجمه با گوگل… {Fa.Percent(p)}", $"Translating with Google… {Fa.Percent(p)}"),
            "gemini" => $"{label ?? L.T("ترجمه با ", "Translating with ") + GeminiTranslator.LastEngine}… {Fa.Percent(p)}",
            _ => drafts > 0 || finals < total
                ? L.T($"پیش‌نویس فوری گوگل · بازنویسی با {GeminiTranslator.LastEngine} {Fa.Percent(p)}", $"Instant Google draft · rewriting with {GeminiTranslator.LastEngine} {Fa.Percent(p)}")
                : L.T($"ترجمه با {GeminiTranslator.LastEngine}… {Fa.Percent(p)}", $"Translating with {GeminiTranslator.LastEngine}… {Fa.Percent(p)}"),
        };
        SetStatus(text, p, false);
    }

    private void SetStatus(string text, double progress, bool error)
    {
        StatusText = text;
        StatusIsError = error;
        Progress = progress;
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ units

    private static List<TranslationUnit> BuildUnits(List<SubtitleCue> cues, bool isAsr)
    {
        var units = new List<TranslationUnit>();
        if (cues.Count == 0) return units;
        int punctuated = cues.Count(c => Regex.IsMatch(c.Text, @"[.!?…؟""”')\]]\s*$"));
        bool asr = isAsr || punctuated < cues.Count * 0.15;
        if (!asr)
        {
            foreach (var c in cues)
            {
                if (units.Count > 0 && units[^1].Source == c.Text && c.Start - units[^1].End < 0.3)
                {
                    units[^1].End = c.End;
                    continue;
                }
                units.Add(new TranslationUnit { Index = units.Count, Start = c.Start, End = c.End, Source = c.Text });
            }
            return units;
        }

        // Auto captions: glue fragments into sentences so the translator sees whole thoughts.
        var sb = new StringBuilder();
        double s = 0, e = 0;
        void Flush()
        {
            if (sb.Length == 0) return;
            units.Add(new TranslationUnit { Index = units.Count, Start = s, End = e, Source = sb.ToString() });
            sb.Clear();
        }
        foreach (var c in cues)
        {
            var text = c.Text.Replace('\n', ' ').Trim();
            if (text.Length == 0) continue;
            bool canJoin = sb.Length > 0
                           && c.Start - e <= 1.6
                           && sb.Length + 1 + text.Length <= 220
                           && c.End - s <= 12
                           && !(sb.Length >= 60 && Regex.IsMatch(sb.ToString(), @"[.!?…؟][""”')\]]?\s*$"));
            if (!canJoin)
            {
                Flush();
                s = c.Start;
            }
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(text);
            e = c.End;
        }
        Flush();
        return units;
    }

    private static IEnumerable<GlossaryEntry> ParseCustomGlossary(string text)
    {
        foreach (var raw in (text ?? "").Split('\n'))
        {
            var m = Regex.Match(raw, @"^\s*(.+?)\s*(=|:|→|->)\s*(.+?)\s*$");
            if (m.Success) yield return new GlossaryEntry { Term = m.Groups[1].Value, Fa = m.Groups[3].Value };
        }
    }

    private static string NormalizeLang(string? l)
    {
        if (string.IsNullOrWhiteSpace(l)) return "auto";
        if (TargetLanguage.FromTag(l) is { } known) return known.Code;
        l = l.ToLowerInvariant().Split('-', '_')[0];
        return l switch
        {
            "eng" => "en", "ger" or "deu" => "de", "fre" or "fra" => "fr", "spa" => "es", "ita" => "it",
            "por" => "pt", "rus" => "ru", "ara" => "ar", "tur" => "tr", "jpn" => "ja", "kor" => "ko",
            "chi" or "zho" => "zh-CN", "hin" => "hi", "dut" or "nld" => "nl", "und" => "auto",
            _ => l.Length is 2 or 3 ? l : "auto",
        };
    }

    // ------------------------------------------------------------------ cache

    private string CacheKey(string family)
    {
        var sb = new StringBuilder("nava-v2|").Append(family).Append('|')
            .Append(SettingsService.Current.TranslationStyle).Append('|')
            .Append(SettingsService.Current.ActiveGlossary).Append('|').Append(Target.Code).Append('|').Append(_sourceLang).Append('|');
        foreach (var u in _units) sb.Append(u.Start.ToString("F1")).Append('').Append(u.Source).Append('');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))).ToLowerInvariant();
    }

    /// <summary>
    /// Gemini and Google results are cached separately: a Google translation (e.g. made while no
    /// Gemini key was set) never blocks a later, better Gemini pass — it is only a draft for it.
    /// </summary>
    private void LoadCache()
    {
        var google = ReadCache(_googleCacheFile);
        var gemini = ReadCache(_geminiCacheFile);
        foreach (var u in _units)
        {
            if (gemini != null && gemini.TryGetValue(u.Index, out var g) && !string.IsNullOrWhiteSpace(g))
            {
                u.Fa = g; u.Engine = "gemini"; u.Draft = false;
            }
            else if (google != null && google.TryGetValue(u.Index, out var t) && !string.IsNullOrWhiteSpace(t))
            {
                u.Fa = t; u.Engine = "google"; u.Draft = _useGemini; u.GoogleTried = true;
            }
        }
    }

    private static Dictionary<int, string>? ReadCache(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var dict = JsonSerializer.Deserialize<Dictionary<int, string>>(PrivateStore.Read(file));
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);
            return dict;
        }
        catch (Exception ex)
        {
            Log.Warn("translation cache load failed: " + ex.Message);
            return null;
        }
    }

    private void QueueSave()
    {
        if (_live) return; // a live programme is not kept
        if (Interlocked.Exchange(ref _saveQueued, 1) == 1) return;
        _ = Task.Delay(1500).ContinueWith(_ =>
        {
            Interlocked.Exchange(ref _saveQueued, 0);
            try
            {
                Dictionary<int, string> gemini, google;
                lock (_gate)
                {
                    gemini = _units.Where(u => u.Fa != null && u.Engine is "gemini" or "user").ToDictionary(u => u.Index, u => u.Fa!);
                    google = _units.Where(u => u.Fa != null && u.Engine == "google").ToDictionary(u => u.Index, u => u.Fa!);
                }
                if (gemini.Count > 0) PrivateStore.Write(_geminiCacheFile, JsonSerializer.Serialize(gemini));
                if (google.Count > 0) PrivateStore.Write(_googleCacheFile, JsonSerializer.Serialize(google));
                PruneCache();
            }
            catch (Exception ex) { Log.Warn("translation cache save failed: " + ex.Message); }
        });
    }

    private static void PruneCache()
    {
        var files = new DirectoryInfo(AppPaths.SubtitleCacheDir).GetFiles("*.json").OrderByDescending(f => f.LastWriteTimeUtc).ToList();
        foreach (var f in files.Skip(200)) { try { f.Delete(); } catch { } }
    }

    public void Dispose() => _cts.Cancel();
}
