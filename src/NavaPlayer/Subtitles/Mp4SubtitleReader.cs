using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace NavaPlayer.Subtitles;

/// <summary>
/// Reads 3GPP timed text (mov_text / tx3g) subtitle tracks from MP4/MOV files using the sample
/// tables in the 'moov' box — no need to scan the media data or to have ffmpeg installed.
/// </summary>
public static class Mp4SubtitleReader
{
    public static bool IsMp4(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mp4" or ".m4v" or ".mov" or ".3gp" or ".3g2";

    private sealed class Trak
    {
        public string Handler = "";
        public string Codec = "";
        public uint Timescale;
        public long EditShift;           // in media timescale units, subtracted from sample times
        public double EditDelaySeconds;  // empty edit at the start (presentation delay)
        public List<(uint Count, uint Delta)> Stts = new();
        public List<(uint FirstChunk, uint PerChunk)> Stsc = new();
        public List<uint> Sizes = new();
        public uint ConstantSize;
        public uint SampleCount;
        public List<long> ChunkOffsets = new();
    }

    /// <summary>Extracts the text track that is the <paramref name="streamIndex"/>-th track (ffmpeg stream order).</summary>
    public static List<SubtitleCue>? ReadTrack(string path, int streamIndex)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 14);
        var moov = FindBox(fs, 0, fs.Length, "moov");
        if (moov == null) return null;
        var (moovStart, moovEnd) = moov.Value;

        uint movieTimescale = 1000;
        var traks = new List<Trak>();
        foreach (var (type, start, end) in Children(fs, moovStart, moovEnd))
        {
            if (type == "mvhd") movieTimescale = ReadMvhdTimescale(fs, start);
            else if (type == "trak") traks.Add(ReadTrak(fs, start, end, () => movieTimescale));
        }
        if (streamIndex < 0 || streamIndex >= traks.Count) return null;
        var t = traks[streamIndex];
        if (t.Codec != "tx3g" || t.Timescale == 0) return null;

        // Sample → chunk mapping, then file offset of every sample.
        var cues = new List<SubtitleCue>();
        int sample = 0;
        long time = 0;
        int sttsRun = 0; uint sttsLeft = t.Stts.Count > 0 ? t.Stts[0].Count : 0;
        for (int c = 0; c < t.ChunkOffsets.Count && sample < t.SampleCount; c++)
        {
            uint chunkNo = (uint)c + 1;
            uint perChunk = 0;
            foreach (var run in t.Stsc) { if (run.FirstChunk <= chunkNo) perChunk = run.PerChunk; else break; }
            long offset = t.ChunkOffsets[c];
            for (uint k = 0; k < perChunk && sample < t.SampleCount; k++, sample++)
            {
                uint size = t.ConstantSize != 0 ? t.ConstantSize : (sample < t.Sizes.Count ? t.Sizes[sample] : 0);
                while (sttsLeft == 0 && sttsRun + 1 < t.Stts.Count) sttsLeft = t.Stts[++sttsRun].Count;
                uint delta = sttsRun < t.Stts.Count ? t.Stts[sttsRun].Delta : 0;
                if (sttsLeft > 0) sttsLeft--;

                if (size > 2 && size < 1 << 20)
                {
                    var text = ReadSampleText(fs, offset, size);
                    if (text.Length > 0)
                    {
                        double start = (time - t.EditShift) / (double)t.Timescale + t.EditDelaySeconds;
                        double end = start + delta / (double)t.Timescale;
                        text = SubtitleParser.CleanCueText(text, false);
                        if (text.Length > 0 && end > start) cues.Add(new SubtitleCue(start, end, text));
                    }
                }
                offset += size;
                time += delta;
            }
        }
        return cues;
    }

    private static string ReadSampleText(Stream s, long offset, uint size)
    {
        s.Position = offset;
        Span<byte> len = stackalloc byte[2];
        s.ReadExactly(len);
        int n = Math.Min(BinaryPrimitives.ReadUInt16BigEndian(len), (int)size - 2);
        if (n <= 0) return "";
        var buf = new byte[n];
        s.ReadExactly(buf);
        if (n >= 2 && buf[0] == 0xFE && buf[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(buf, 2, n - 2);
        return Encoding.UTF8.GetString(buf);
    }

    private static Trak ReadTrak(Stream s, long start, long end, Func<uint> movieTimescale)
    {
        var t = new Trak();
        long editMediaTime = 0; ulong emptyEditDuration = 0;
        foreach (var (type, cs, ce) in Children(s, start, end))
        {
            switch (type)
            {
                case "edts":
                    foreach (var (et, es, _) in Children(s, cs, ce))
                        if (et == "elst") (emptyEditDuration, editMediaTime) = ReadElst(s, es);
                    break;
                case "mdia":
                    foreach (var (mt, ms, me) in Children(s, cs, ce))
                    {
                        if (mt == "mdhd") t.Timescale = ReadMdhdTimescale(s, ms);
                        else if (mt == "hdlr") { s.Position = ms + 8; t.Handler = ReadType(s); }
                        else if (mt == "minf")
                            foreach (var (nt, ns, ne) in Children(s, ms, me))
                                if (nt == "stbl") ReadStbl(s, ns, ne, t);
                    }
                    break;
            }
        }
        t.EditShift = editMediaTime > 0 ? editMediaTime : 0;
        uint mts = movieTimescale();
        t.EditDelaySeconds = mts > 0 ? emptyEditDuration / (double)mts : 0;
        return t;
    }

    private static void ReadStbl(Stream s, long start, long end, Trak t)
    {
        foreach (var (type, cs, _) in Children(s, start, end))
        {
            s.Position = cs + 4; // version + flags
            switch (type)
            {
                case "stsd":
                    if (U32(s) > 0) { U32(s); t.Codec = ReadType(s); }
                    break;
                case "stts":
                    for (uint i = 0, n = U32(s); i < n; i++) t.Stts.Add((U32(s), U32(s)));
                    break;
                case "stsc":
                    for (uint i = 0, n = U32(s); i < n; i++) { var first = U32(s); var per = U32(s); U32(s); t.Stsc.Add((first, per)); }
                    break;
                case "stsz":
                    t.ConstantSize = U32(s);
                    t.SampleCount = U32(s);
                    if (t.ConstantSize == 0) for (uint i = 0; i < t.SampleCount; i++) t.Sizes.Add(U32(s));
                    break;
                case "stco":
                    for (uint i = 0, n = U32(s); i < n; i++) t.ChunkOffsets.Add(U32(s));
                    break;
                case "co64":
                    for (uint i = 0, n = U32(s); i < n; i++) t.ChunkOffsets.Add((long)U64(s));
                    break;
            }
        }
    }

    private static (ulong EmptyDuration, long MediaTime) ReadElst(Stream s, long start)
    {
        s.Position = start;
        int version = s.ReadByte();
        s.Position = start + 4;
        uint n = U32(s);
        ulong empty = 0;
        for (uint i = 0; i < n; i++)
        {
            ulong dur = version == 1 ? U64(s) : U32(s);
            long media = version == 1 ? (long)U64(s) : (int)U32(s);
            U32(s); // rate
            if (media == -1) { empty += dur; continue; }
            return (empty, media);
        }
        return (empty, 0);
    }

    private static uint ReadMdhdTimescale(Stream s, long start)
    {
        s.Position = start;
        int version = s.ReadByte();
        s.Position = start + 4 + (version == 1 ? 16 : 8);
        return U32(s);
    }

    private static uint ReadMvhdTimescale(Stream s, long start) => ReadMdhdTimescale(s, start);

    private static (long Start, long End)? FindBox(Stream s, long start, long end, string type)
    {
        foreach (var (t, cs, ce) in Children(s, start, end))
            if (t == type) return (cs, ce);
        return null;
    }

    /// <summary>Child boxes as (type, payloadStart, payloadEnd).</summary>
    private static IEnumerable<(string Type, long Start, long End)> Children(Stream s, long start, long end)
    {
        long pos = start;
        while (pos + 8 <= end)
        {
            s.Position = pos;
            ulong size = U32(s);
            string type = ReadType(s);
            long header = 8;
            if (size == 1) { size = U64(s); header = 16; }
            else if (size == 0) size = (ulong)(end - pos);
            if (size < (ulong)header || pos + (long)size > end) yield break;
            yield return (type, pos + header, pos + (long)size);
            pos += (long)size;
        }
    }

    private static string ReadType(Stream s)
    {
        Span<byte> b = stackalloc byte[4];
        s.ReadExactly(b);
        return Encoding.ASCII.GetString(b);
    }

    private static uint U32(Stream s)
    {
        Span<byte> b = stackalloc byte[4];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadUInt32BigEndian(b);
    }

    private static ulong U64(Stream s)
    {
        Span<byte> b = stackalloc byte[8];
        s.ReadExactly(b);
        return BinaryPrimitives.ReadUInt64BigEndian(b);
    }
}
