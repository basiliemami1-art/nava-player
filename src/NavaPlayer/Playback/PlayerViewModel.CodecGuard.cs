using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// AV1 guard for streams (YouTube and other yt-dlp sites): when the AV1 picture breaks (corrupt packets),
/// the decoder can't keep up (dropped frames) or a large AV1 picture is decoded on the processor, the same
/// quality is asked for again in VP9/H.264 and playback continues from the same second. After two such
/// switches in a session, later videos are asked for without AV1 from the start.
/// </summary>
public sealed partial class PlayerViewModel
{
    private int _av1Fallbacks;
    private readonly Queue<long> _av1Errors = new();
    private long _dropsAt, _dropsBase = -1;

    private bool Av1Stream => _current is { Kind: not MediaKind.File, Resolved: not null, AvoidAv1: false }
                              && HasMedia && Mpv.GetString("video-format") == "av1";

    /// <summary>mpv log lines: AV1 packets that could not be decoded.</summary>
    private void WatchCodecLog(string text)
    {
        if (!text.Contains("Invalid OBU", StringComparison.Ordinal) && !text.Contains("Failed to parse temporal unit", StringComparison.Ordinal)) return;
        int epoch = _playbackEpoch;
        _ui.BeginInvoke(() =>
        {
            if (epoch != _playbackEpoch || !_playbackReady || !Av1Stream) return;
            long now = Environment.TickCount64;
            _av1Errors.Enqueue(now);
            while (_av1Errors.Count > 0 && now - _av1Errors.Peek() > 60_000) _av1Errors.Dequeue();
            if (_av1Errors.Count >= 3) FallBackFromAv1(L.T("بسته‌های خراب AV1", "broken AV1 packets"));
        });
    }

    /// <summary>Every 2 s while playing (from the smart picture poll): decoder drops and software decoding.</summary>
    private void CheckAv1Health()
    {
        if (!_playbackReady || IsBuffering || IsSeeking || IsResolving || IsRecoveringVideo || !Av1Stream) { _dropsBase = -1; return; }
        if (Mpv.GetString("hwdec-current") is null or "no" && VideoHeight >= 1400)
        {
            FallBackFromAv1(L.T("رمزگشایی نرم‌افزاری AV1 با وضوح بالا", "high-resolution AV1 software decoding"));
            return;
        }
        long drops = Mpv.GetLong("decoder-frame-drop-count") ?? 0, now = Environment.TickCount64;
        if (_dropsBase < 0 || now - _dropsAt > 12_000) { _dropsBase = drops; _dropsAt = now; return; }
        if (drops - _dropsBase > 25) FallBackFromAv1(L.T($"{drops - _dropsBase} فریم افتاده", $"{drops - _dropsBase} dropped frames"));
    }

    private void FallBackFromAv1(string why)
    {
        var item = _current;
        if (item == null || item.AvoidAv1) return;
        item.AvoidAv1 = true;
        item.Resolved = null; // asked again: the same height, without AV1
        _av1Fallbacks++;
        _av1Errors.Clear();
        _dropsBase = -1;
        Log.Info($"codec: AV1 trouble ({why}), switching to VP9/H.264 (fallback {_av1Fallbacks} this session)");
        Osd?.Invoke(Controls.Glyphs.Quality, L.T("پخش AV1 روان نبود — همین کیفیت با کدک VP9 ادامه می‌یابد", "AV1 playback wasn't smooth — continuing at the same quality with the VP9 codec"));
        Reopen(item, L.T("تغییر کدک تصویر…", "Switching video codec…"));
    }
}
