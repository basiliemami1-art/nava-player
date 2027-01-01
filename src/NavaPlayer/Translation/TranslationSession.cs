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
public sealed partial class TranslationSession : IDisposable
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

    private string _sourceLang;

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

    /// <summary>A live session whose lines are written down from the sound (<see cref="AddHeard"/>).</summary>
    public bool Hears { get; init; }
    private string? _heardLanguage;

    /// <summary>The language that is spoken now (null: not known yet).</summary>
    public void HeardIn(string? language)
    {
        _heardLanguage = language;
        _sourceLang = NormalizeLang(language);
        _ctx.SourceLangName = GeminiTranslator.LangName(language);
        StatusIsError = false;
        ReportProgress();
    }

    /// <summary>Sentences written down from the sound. Speech that is in the viewer's language already is shown as it is.</summary>
    public void AddHeard(IReadOnlyList<Speech.SpokenLine> lines)
    {
        bool own = TargetLanguage.Matches(_heardLanguage);
        lock (_gate)
        {
            foreach (var l in lines)
            {
                int at = _units.Count;
                while (at > 0 && _units[at - 1].Start > l.Start) at--;
                // heard a second time (after a jump back): the line that is there stays
                double there = 0;
                for (int k = Math.Max(0, at - 2); k < Math.Min(_units.Count, at + 2); k++)
                    there += Math.Max(0, Math.Min(_units[k].End, l.End) - Math.Max(_units[k].Start, l.Start));
                if (there > 0.5 * (l.End - l.Start)) continue;
                _units.Insert(at, new TranslationUnit
                {
                    Start = l.Start,
                    End = l.End,
                    Source = l.Text,
                    Fa = own ? TargetLanguage.Normalize(l.Text, Target) : null,
                    GoogleTried = own,
                    Engine = own ? "speech" : null,
                    ChangedAt = Environment.TickCount64 - LiveSettleMs, // complete: translated at once
                });
            }
            if (_units.Count > LiveMaxUnits) _units.RemoveRange(0, LiveMaxUnits / 4);
            for (int k = 0; k < _units.Count; k++) _units[k].Index = k;
        }
        _wake.Release();
        if (own) ReportProgress();
    }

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

    internal static string NormalizeLang(string? l)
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
