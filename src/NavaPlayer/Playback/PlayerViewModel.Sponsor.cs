using System.Collections.ObjectModel;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>SponsorBlock: skip community-marked sponsor segments of YouTube videos.</summary>
public sealed partial class PlayerViewModel
{
    private CancellationTokenSource? _sponsorCts;
    private readonly HashSet<SkipSegment> _skipped = new();

    /// <summary>Segments of the current video (shown on the seek bar).</summary>
    public ObservableCollection<SkipSegment> SkipSegments { get; } = new();

    private void LoadSkipSegments()
    {
        _sponsorCts?.Cancel();
        SkipSegments.Clear();
        _skipped.Clear();
        var item = _current;
        if (!SettingsService.Current.SponsorBlock || item?.Kind != MediaKind.YouTube || item.Resolved?.Id is not { Length: > 0 } id) return;
        var cts = _sponsorCts = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            var segs = await SponsorBlockService.GetAsync(id, cts.Token);
            if (cts.IsCancellationRequested || segs.Count == 0) return;
            _ = _ui.BeginInvoke(() =>
            {
                if (cts.IsCancellationRequested || _current != item) return;
                foreach (var s in segs) SkipSegments.Add(s);
                Log.Info($"sponsorblock: {segs.Count} segment(s) for {id}");
            });
        });
    }

    /// <summary>Called on every time update: jump over a segment the first time playback enters it.</summary>
    private void CheckSkipSegments(double t)
    {
        if (SkipSegments.Count == 0 || IsPaused || IsSeeking) return;
        foreach (var s in SkipSegments)
        {
            if (t < s.Start || t >= s.End - 0.5) continue;
            if (!_skipped.Add(s)) return; // the user went back into it on purpose
            Seek(s.End);
            Osd?.Invoke("", s.CategoryName + L.T(" رد شد (", " skipped (") + Fa.Duration(s.End - s.Start) + ")");
            return;
        }
    }
}
