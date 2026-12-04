using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>A jump over the opening titles of an episode, seen once (Start/End in seconds).</summary>
public sealed record SkipObservation(string Episode, double Start, double End);

/// <summary>
/// "Skip intro": a button over the picture while the opening titles, a recap or the end credits play.
/// They come from the file's own chapters ("Intro", "Opening", "Recap", "Credits", «تیتراژ»…) or are
/// learned from the viewer: once the same stretch near the start was jumped over in two episodes of a
/// series, the following episodes offer the jump by themselves (Enter, or a click).
/// </summary>
public sealed partial class PlayerViewModel
{
    public sealed record SkipSpan(double Start, double End, string Label, bool ToNext);

    /// <summary>The button's text while it is offered (null: no button).</summary>
    [ObservableProperty] private string? _skipLabel;

    private readonly List<SkipSpan> _skipSpans = new();
    private SkipSpan? _skipNow, _skipDismissed;
    private double _jumpFrom = -1, _jumpTo;
    private long _jumpAt;

    private static readonly Regex IntroChapter = new(
        @"^\s*(intro|opening|op|opening credits|opening titles|title sequence|cold open|تیتراژ( ابتدایی| آغازین| اول)?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex RecapChapter = new(
        @"^\s*(recap|previously( on.*)?|summary|خلاصه( قسمت)?( قبل| های قبل)?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex CreditsChapter = new(
        @"^\s*(ed|ending|end credits|credits|closing credits|outro|preview|next episode|تیتراژ( پایانی| انتهایی| آخر)?)\s*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The series this episode belongs to (null for a film or an unrecognised name).</summary>
    private string? SeriesKey() => _parsed is { IsSeries: true } p ? p.Key : null;

    private string EpisodeId() => _parsed is { } p ? $"{p.Season ?? 1}x{p.Episode}" : "";

    /// <summary>After the file loads and its chapters are known.</summary>
    private void BuildSkipSpans()
    {
        _skipSpans.Clear();
        _skipNow = _skipDismissed = null;
        _jumpFrom = -1;
        SkipLabel = null;
        for (int i = 0; i < Chapters.Count; i++)
        {
            var c = Chapters[i];
            double end = i + 1 < Chapters.Count ? Chapters[i + 1].Time : Duration;
            if (end - c.Time is < 5 or > 330) continue;
            if (IntroChapter.IsMatch(c.Title)) _skipSpans.Add(new SkipSpan(c.Time, end, L.T("رد کردن تیتراژ", "Skip intro"), false));
            else if (RecapChapter.IsMatch(c.Title)) _skipSpans.Add(new SkipSpan(c.Time, end, L.T("رد کردن خلاصهٔ قبل", "Skip recap"), false));
            else if (CreditsChapter.IsMatch(c.Title) && end >= Duration - 5)
                _skipSpans.Add(new SkipSpan(c.Time, end, NextItem != null ? L.T("قسمت بعد", "Next episode") : L.T("رد کردن تیتراژ پایانی", "Skip end credits"), NextItem != null));
        }
        if (!_skipSpans.Any(s => !s.ToNext) && SeriesKey() is { } key && LearnedIntro(key) is { } learned)
            _skipSpans.Add(new SkipSpan(learned.Start, learned.End, L.T("رد کردن تیتراژ", "Skip intro"), false));
        if (_skipSpans.Count > 0) Log.Info("skip: " + string.Join(", ", _skipSpans.Select(s => $"{s.Label} {s.Start:0}-{s.End:0}")));
    }

    /// <summary>Every time update: the button shows while playback is inside a span (unless the viewer chose to stay).</summary>
    private void CheckSkipIntro(double t)
    {
        if (_jumpFrom >= 0 && Environment.TickCount64 - _jumpAt > 5000) FinishJump();
        if (_skipSpans.Count == 0) return;
        SkipSpan? now = null;
        foreach (var s in _skipSpans)
            if (t >= s.Start - 0.5 && t < s.End - 1.5) { now = s; break; }
        if (now != null && now == _skipDismissed) now = null;
        if (now == _skipNow) return;
        if (_skipNow != null && now == null && t > _skipNow.Start + 8 && t < _skipNow.End) _skipDismissed = _skipNow;
        _skipNow = now;
        SkipLabel = now?.Label;
    }

    [RelayCommand]
    public void SkipIntro()
    {
        var s = _skipNow;
        if (s == null) return;
        _skipDismissed = s; // offered once per file
        _skipNow = null;
        SkipLabel = null;
        Log.Info($"skip: {s.Label} ({s.Start:0}-{s.End:0})");
        if (s.ToNext && NextItem != null) Next();
        else Seek(s.End);
    }

    /// <summary>
    /// A jump the viewer made (keys, buttons, the seek bar). Jumps a few seconds apart are one jump
    /// (pressing → six times is a 30-second skip); a forward jump of 20–200 s in the first 15 minutes
    /// of an episode is remembered for the series as a possible opening-titles skip.
    /// </summary>
    public void NoteUserJump(double from, double to)
    {
        long now = Environment.TickCount64;
        if (_jumpFrom >= 0 && now - _jumpAt < 4000 && Math.Abs(from - _jumpTo) < 4) _jumpTo = to;
        else
        {
            FinishJump();
            _jumpFrom = from;
            _jumpTo = to;
        }
        _jumpAt = now;
    }

    /// <summary>A relative jump (keys, ±10 buttons): presses in a row add up, counted from where the last one aimed
    /// (mpv may not have moved yet when the next key arrives).</summary>
    private void NoteRelativeJump(double seconds)
    {
        long now = Environment.TickCount64;
        if (_jumpFrom >= 0 && now - _jumpAt < 4000) { _jumpTo += seconds; _jumpAt = now; }
        else NoteUserJump(_lastTimePos, _lastTimePos + seconds);
    }

    private void FinishJump()
    {
        double from = _jumpFrom, to = _jumpTo;
        _jumpFrom = -1;
        if (from < 0 || SeriesKey() is not { } key) return;
        double d = to - from;
        if (from > 900 || d < 20 || d > 200) return;
        var all = SettingsService.Current.SkipLearned;
        if (!all.TryGetValue(key, out var list)) all[key] = list = new List<SkipObservation>();
        var ep = EpisodeId();
        list.RemoveAll(o => o.Episode == ep); // the latest jump in an episode counts
        list.Add(new SkipObservation(ep, Math.Round(from, 1), Math.Round(to, 1)));
        if (list.Count > 8) list.RemoveAt(0);
        if (all.Count > 200) all.Remove(all.Keys.First());
        SettingsService.Save(notify: false);
        Log.Info($"skip: learned a jump {from:0}→{to:0} in {key} {ep} ({list.Count} seen)");
    }

    /// <summary>The opening titles of a series: two episodes jumped over nearly the same stretch.</summary>
    private static (double Start, double End)? LearnedIntro(string key)
    {
        if (!SettingsService.Current.SkipLearned.TryGetValue(key, out var list) || list.Count < 2) return null;
        for (int i = list.Count - 1; i > 0; i--)
            for (int j = i - 1; j >= 0; j--)
            {
                var a = list[i];
                var b = list[j];
                if (a.Episode == b.Episode || Math.Abs(a.Start - b.Start) > 15 || Math.Abs(a.End - b.End) > 15) continue;
                // from the earlier start to the earlier end: never skip into the episode itself
                return (Math.Min(a.Start, b.Start), Math.Min(a.End, b.End));
            }
        return null;
    }
}
