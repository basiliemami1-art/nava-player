namespace NavaPlayer.Services;

/// <summary>
/// Frame-level editing of a short MP3 (no decoding): the silence a speech service puts at both ends
/// is cut off and long pauses inside are shortened, so a spoken line starts at once and its length is
/// the length of the speech. A frame counts as silent when it carries no sound data or its gain is
/// far below speech (≈ −70 dB and quieter).
/// </summary>
public static class Mp3Frames
{
    private static readonly int[] Mpeg1Kbps = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
    private static readonly int[] Mpeg2Kbps = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };
    private const int VoicedGain = 145;
    /// <summary>Kept before the first sound: a frame may start its data up to two frames back (bit reservoir).</summary>
    private const int Lead = 2;
    /// <summary>Kept after the last sound (the voice fading out).</summary>
    private const int Tail = 4;
    /// <summary>Longest pause kept inside a line (≈ 0.26 s at 24 kHz).</summary>
    private const int MaxPause = 11;

    private readonly record struct Frame(int Offset, int Size, bool Voiced);

    /// <summary>The trimmed MP3 and its playing time in seconds; null when it holds no speech at all.</summary>
    public static (byte[] Data, double Seconds)? Trim(byte[] mp3)
    {
        var frames = Parse(mp3, out int samplesPerFrame, out int sampleRate);
        if (frames == null || frames.Count == 0 || sampleRate <= 0)
            return mp3.Length == 0 ? null : (mp3, mp3.Length * 8 / 48000.0); // not a stream we know: as it is
        int first = frames.FindIndex(f => f.Voiced), last = frames.FindLastIndex(f => f.Voiced);
        if (first < 0) return null;
        int from = Math.Max(0, first - Lead), to = Math.Min(frames.Count - 1, last + Tail);

        var keep = new List<Frame>(to - from + 1);
        int i = from;
        while (i <= to)
        {
            if (frames[i].Voiced) { keep.Add(frames[i++]); continue; }
            int runEnd = i;
            while (runEnd <= to && !frames[runEnd].Voiced) runEnd++;
            int run = runEnd - i;
            if (run <= MaxPause || runEnd > to) for (int k = i; k < runEnd; k++) keep.Add(frames[k]);
            else
            {
                // the start of the pause (the voice fading out) and the frames just before the next sound
                for (int k = i; k < i + MaxPause - Lead; k++) keep.Add(frames[k]);
                for (int k = runEnd - Lead; k < runEnd; k++) keep.Add(frames[k]);
            }
            i = runEnd;
        }

        var data = new byte[keep.Sum(f => f.Size)];
        int at = 0;
        foreach (var f in keep)
        {
            Buffer.BlockCopy(mp3, f.Offset, data, at, f.Size);
            at += f.Size;
        }
        return (data, keep.Count * (double)samplesPerFrame / sampleRate);
    }

    private static List<Frame>? Parse(byte[] b, out int samplesPerFrame, out int sampleRate)
    {
        samplesPerFrame = 576;
        sampleRate = 0;
        int i = 0;
        if (b.Length > 10 && b[0] == 'I' && b[1] == 'D' && b[2] == '3')
            i = 10 + (b[6] << 21 | b[7] << 14 | b[8] << 7 | b[9]);
        var frames = new List<Frame>();
        while (i + 4 <= b.Length)
        {
            uint h = (uint)(b[i] << 24 | b[i + 1] << 16 | b[i + 2] << 8 | b[i + 3]);
            if (h >> 21 != 0x7FF) break;
            int ver = (int)(h >> 19) & 3, layer = (int)(h >> 17) & 3;
            if (ver == 1 || layer != 1) return null; // Layer III only
            bool crc = ((h >> 16) & 1) == 0;
            int brIdx = (int)(h >> 12) & 15, srIdx = (int)(h >> 10) & 3, pad = (int)(h >> 9) & 1;
            bool mono = ((h >> 6) & 3) == 3;
            if (brIdx is 0 or 15 || srIdx == 3) break;
            bool mpeg1 = ver == 3;
            int baseRate = srIdx switch { 0 => 44100, 1 => 48000, _ => 32000 };
            sampleRate = mpeg1 ? baseRate : ver == 2 ? baseRate / 2 : baseRate / 4;
            samplesPerFrame = mpeg1 ? 1152 : 576;
            int kbps = (mpeg1 ? Mpeg1Kbps : Mpeg2Kbps)[brIdx];
            int size = (mpeg1 ? 144 : 72) * kbps * 1000 / sampleRate + pad;
            int side = i + 4 + (crc ? 2 : 0);
            if (size < 16 || i + size > b.Length || side + 6 > b.Length) break;

            // side information up to the first granule's part2_3_length and global_gain
            int skip = mpeg1 ? (mono ? 18 : 20) : (mono ? 9 : 10);
            ulong bits = 0;
            for (int k = 0; k < 8 && side + k < b.Length; k++) bits |= (ulong)b[side + k] << (56 - 8 * k);
            int part23 = (int)(bits >> (64 - skip - 12)) & 0xFFF;
            int gain = (int)(bits >> (64 - skip - 12 - 9 - 8)) & 0xFF;
            frames.Add(new Frame(i, size, part23 > 0 && gain >= VoicedGain));
            i += size;
        }
        return frames;
    }
}
