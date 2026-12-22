namespace NavaPlayer.Playback;

/// <summary>
/// A server or a router can leave a connection open and stop sending. Nothing fails and nothing is logged: the
/// buffer runs out and the picture stands still for good. Packets that stop arriving while the player needs them
/// are the only sign, so that is what is measured (a slow connection still delivers one now and then).
/// </summary>
internal sealed class StreamWatchdog
{
    internal const long SilentMs = 15_000, SeekMs = 25_000;
    private double _end = double.NaN;
    private long _since;
    private bool _off;

    /// <summary>True once when the stream is dead: nothing new for a while and nothing left to play.</summary>
    /// <param name="bufferedEnd">The time of the last packet received (demuxer-cache-time).</param>
    /// <param name="idle">The reader wants nothing: the buffer is full or the file is complete.</param>
    public bool Sample(long now, double bufferedEnd, double bufferLeft, bool buffering, bool seeking, bool idle)
    {
        if (_off) return false;
        if (idle || _since == 0 || !bufferedEnd.Equals(_end))
        {
            _end = bufferedEnd;
            _since = now;
            return false;
        }
        if (!buffering && !seeking && bufferLeft >= 1) return false;
        if (now - _since < (seeking ? SeekMs : SilentMs)) return false;
        Reset();
        return true;
    }

    public void Reset() { _end = double.NaN; _since = 0; _off = false; }

    /// <summary>Reconnecting did not help; stay quiet until the next file.</summary>
    public void Stop() => _off = true;
}
