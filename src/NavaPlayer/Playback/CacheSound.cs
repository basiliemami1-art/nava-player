using System.Globalization;
using System.IO;
using System.IO.Pipes;
using NavaPlayer.Services;

namespace NavaPlayer.Playback;

/// <summary>
/// The sound of what the player has already downloaded, seconds before it is heard: a channel or film from the network
/// can be listened to ahead without a second connection, which many TV accounts forbid. mpv copies the wanted part of its
/// memory (<c>dump-cache</c>) into a pipe of this process, so nothing is written to the disk either.
/// </summary>
internal static class CacheSound
{
    public const int Rate = 16000;
    private const int MostBytes = 160 * 1024 * 1024;

    /// <summary>
    /// The samples between two times of the playback clock, both within what is downloaded. Starts later than
    /// <paramref name="from"/> when the sound does. Null when there is nothing (the stream was replaced, or has no sound).
    /// <paramref name="reach"/> is the latest time one can jump to (the last key frame, seconds old on many channels).
    /// </summary>
    public static (double Start, float[] Pcm)? Read(MpvPlayer mpv, double from, double to, CancellationToken ct, double reach = double.PositiveInfinity)
    {
        // A little more at the front: a decoder's first moments are not clean. And mpv copies nothing at all when the
        // copy would begin after the last key frame.
        float[]? all = null;
        foreach (var kind in _kind == Kinds[0] ? Kinds : [Kinds[1], Kinds[0]])
        {
            var media = Dump(mpv, Math.Min(from - 0.3, reach - 0.1), to, kind, ct);
            if (ct.IsCancellationRequested) return null;
            if (media == null) continue;
            all = AudioClipper.SamplesOf(media, ct);
            if (ct.IsCancellationRequested) return null;
            if (all != null) { _kind = kind; break; }
            Log.Info($"sound from memory: {media.Length} bytes ({kind}) could not be read");
        }
        if (all == null) return null;
        // The copy begins at the picture's last key frame before the wanted time, and its clock at 0. Where it ends is
        // known exactly, so the times are counted back from there.
        int sound = WithoutTail(all), wanted = (int)Math.Round((to - from) * Rate);
        int skip = Math.Max(0, sound - wanted);
        var pcm = all[skip..sound];
        return pcm.Length == 0 ? null : (to - pcm.Length / (double)Rate, pcm);
    }

    /// <summary>
    /// The encoder fills its last block of 16384 samples (a second!) with zeros. They are told from a silence in the
    /// film by the tiny shift <see cref="AudioClipper.SamplesOf"/> gives to all real sound.
    /// </summary>
    internal static int WithoutTail(float[] pcm)
    {
        int end = pcm.Length, stop = Math.Max(0, pcm.Length - Tail);
        while (end > stop && pcm[end - 1] == 0) end--;
        return end;
    }

    private const int Tail = 16384;

    /// <summary>
    /// What the copy is packed in; unlike mkv both can be written without going back. "nut" holds every picture and sound
    /// but not the captions and teletext of TV channels, which are copied along; "ts" holds those, but not every sound.
    /// </summary>
    private static readonly string[] Kinds = [".nut", ".ts"];
    /// <summary>The one that worked last: most likely right for the next piece of the same channel too.</summary>
    private static volatile string _kind = Kinds[0];

    private static byte[]? Dump(MpvPlayer mpv, double from, double to, string kind, CancellationToken ct)
    {
        if (ct.IsCancellationRequested) return null;
        string name = "nava-sound-" + Guid.NewGuid().ToString("N") + kind;
        // Hardly any buffer: mpv can then not write a short piece and close the pipe again before the reader is there.
        var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly, 4096, 0);
        // mpv writes with its memory locked, so a reader that is late or walks away stops the player and with it the whole
        // window. Hence a thread of its own (the shared ones can all be busy), which reads to the end even when nobody
        // wants the sound any more.
        var got = new MemoryStream();
        var reader = new Thread(() =>
        {
            try
            {
                using (pipe)
                {
                    pipe.WaitForConnection();
                    var buffer = new byte[1 << 18];
                    int n;
                    while ((n = pipe.Read(buffer, 0, buffer.Length)) > 0)
                        if (got.Length < MostBytes) got.Write(buffer, 0, n);
                }
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { }
        }) { IsBackground = true, Name = "sound from memory", Priority = ThreadPriority.AboveNormal };
        reader.Start();
        static string Num(double x) => x.ToString("0.###", CultureInfo.InvariantCulture);
        int result = mpv.Command("dump-cache", Num(from), Num(to), @"\\.\pipe\" + name);
        if (result < 0 || !reader.Join(3000))
        {
            // mpv has not opened the pipe: nobody else will, so the reader is let go from here
            try { using var nobody = new NamedPipeClientStream(".", name, PipeDirection.Out); nobody.Connect(0); }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException) { }
            if (!reader.Join(1000)) { Log.Warn("sound from memory: the pipe stayed open"); return null; }
        }
        if (ct.IsCancellationRequested) return null;
        if (result < 0 || got.Length < 200) { Log.Info($"sound from memory: nothing for {Num(from)}-{Num(to)} as {kind} (mpv {result}, {got.Length} bytes)"); return null; }
        return got.ToArray();
    }
}
