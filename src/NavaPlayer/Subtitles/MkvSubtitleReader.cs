using System.IO;
using System.IO.Compression;
using System.Text;

namespace NavaPlayer.Subtitles;

/// <summary>
/// Reads text subtitle tracks (SRT/ASS/SSA/WebVTT) straight out of Matroska/WebM files, so embedded
/// subtitles can be translated as a whole without ffmpeg. Only element headers of other tracks are
/// read; their payloads are skipped.
/// </summary>
public static class MkvSubtitleReader
{
    private const uint IdEbml = 0x1A45DFA3, IdSegment = 0x18538067, IdInfo = 0x1549A966, IdTimecodeScale = 0x2AD7B1;
    private const uint IdTracks = 0x1654AE6B, IdTrackEntry = 0xAE, IdTrackNumber = 0xD7, IdTrackType = 0x83, IdCodecId = 0x86;
    private const uint IdLanguage = 0x22B59C, IdLanguageIetf = 0x22B59D, IdName = 0x536E;
    private const uint IdContentEncodings = 0x6D80, IdContentEncoding = 0x6240, IdContentCompression = 0x5034;
    private const uint IdContentCompAlgo = 0x4254, IdContentCompSettings = 0x4255;
    private const uint IdCluster = 0x1F43B675, IdTimecode = 0xE7, IdSimpleBlock = 0xA3, IdBlockGroup = 0xA0;
    private const uint IdBlock = 0xA1, IdBlockDuration = 0x9B;

    public sealed class TrackInfo
    {
        public int Number { get; set; }
        public int Type { get; set; }
        public string Codec { get; set; } = "";
        public string? Language { get; set; }
        public string? Name { get; set; }
        /// <summary>0 = zlib, 3 = header stripping, -1 = none.</summary>
        public int Compression { get; set; } = -1;
        public byte[]? StrippedHeader { get; set; }
        public bool IsText => Type == 0x11 && Codec.StartsWith("S_TEXT/", StringComparison.Ordinal);
        public bool IsAss => Codec is "S_TEXT/ASS" or "S_TEXT/SSA";
    }

    public static bool IsMatroska(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".mkv" or ".mka" or ".mk3d" or ".webm";

    /// <summary>
    /// Extracts the text track with Matroska track number <paramref name="trackNumber"/> (mpv's "src-id").
    /// Returns null when the file isn't Matroska or the track isn't a text subtitle track.
    /// </summary>
    public static List<SubtitleCue>? ReadTrack(string path, int trackNumber, CancellationToken ct = default)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
        var r = new Reader(fs);

        if (r.ReadId() != IdEbml) return null;
        r.Skip(r.ReadSize());
        if (r.ReadId() != IdSegment) return null;
        long segSize = r.ReadSize();
        long segEnd = segSize < 0 ? fs.Length : Math.Min(fs.Length, fs.Position + segSize);

        double scale = 1_000_000; // ns per timecode tick
        TrackInfo? track = null;
        var raw = new List<(long Tc, long Dur, byte[] Data)>();
        long clusterTc = 0;

        while (fs.Position < segEnd)
        {
            ct.ThrowIfCancellationRequested();
            uint id = r.ReadId();
            long size = r.ReadSize();
            if (id == 0) break;
            long end = size < 0 ? segEnd : fs.Position + size;
            switch (id)
            {
                case IdInfo:
                    while (fs.Position < end)
                    {
                        uint cid = r.ReadId(); long cs = r.ReadSize();
                        if (cid == IdTimecodeScale) scale = r.ReadUInt(cs); else r.Skip(cs);
                    }
                    break;
                case IdTracks:
                    foreach (var t in ReadTracks(r, end))
                        if (t.Number == trackNumber) track = t;
                    if (track == null || !track.IsText) return null;
                    break;
                case IdCluster:
                    if (track == null) { r.Skip(size); break; }
                    // Clusters may have unknown size (live-written files): walk children until the next top-level ID.
                    while (fs.Position < end)
                    {
                        long childStart = fs.Position;
                        uint cid = r.ReadId(); long cs = r.ReadSize();
                        if (cid == IdCluster || cid == IdTracks || cid == IdInfo || cs < 0 && cid != IdBlockGroup)
                        {
                            fs.Position = childStart; // next cluster / top-level element
                            break;
                        }
                        switch (cid)
                        {
                            case IdTimecode: clusterTc = (long)r.ReadUInt(cs); break;
                            case IdSimpleBlock:
                                ReadBlock(r, cs, track.Number, clusterTc, -1, raw);
                                break;
                            case IdBlockGroup:
                                ReadBlockGroup(r, fs.Position + cs, track.Number, clusterTc, raw);
                                break;
                            default: r.Skip(cs); break;
                        }
                    }
                    break;
                default:
                    if (size < 0) return null; // unknown-size element we don't understand
                    r.Skip(size);
                    break;
            }
            if (size >= 0 && fs.Position != end && id != IdCluster) fs.Position = end;
        }
        if (track == null) return null;

        var cues = new List<SubtitleCue>(raw.Count);
        raw.Sort((a, b) => a.Tc.CompareTo(b.Tc));
        for (int i = 0; i < raw.Count; i++)
        {
            var (tc, dur, data) = raw[i];
            var bytes = Decode(track, data);
            if (bytes == null) continue;
            var text = Encoding.UTF8.GetString(bytes);
            if (track.IsAss)
            {
                // Matroska ASS blocks: ReadOrder,Layer,Style,Name,MarginL,MarginR,MarginV,Effect,Text
                var parts = text.Split(',', 9);
                text = parts.Length == 9 ? parts[8] : text;
            }
            text = SubtitleParser.CleanCueText(text, track.IsAss);
            if (text.Length == 0) continue;
            double start = tc * scale / 1e9;
            double end = dur > 0 ? (tc + dur) * scale / 1e9
                : i + 1 < raw.Count ? Math.Min(raw[i + 1].Tc * scale / 1e9, start + 6) : start + 4;
            if (end <= start) end = start + 2;
            cues.Add(new SubtitleCue(start, end, text));
        }
        // Styled ASS often repeats a line in several layers at the same time.
        return cues.Where((c, i) => i == 0 || !(Math.Abs(cues[i - 1].Start - c.Start) < 0.01 && cues[i - 1].Text == c.Text)).ToList();
    }

    /// <summary>All tracks of the file (used to map mpv tracks when src-id is missing).</summary>
    public static List<TrackInfo> ReadTrackList(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 14);
        var r = new Reader(fs);
        if (r.ReadId() != IdEbml) return new();
        r.Skip(r.ReadSize());
        if (r.ReadId() != IdSegment) return new();
        long segSize = r.ReadSize();
        long segEnd = segSize < 0 ? fs.Length : Math.Min(fs.Length, fs.Position + segSize);
        while (fs.Position < segEnd)
        {
            uint id = r.ReadId(); long size = r.ReadSize();
            if (id == 0 || size < 0) break;
            if (id == IdTracks) return ReadTracks(r, fs.Position + size);
            if (id == IdCluster) break; // tracks always precede clusters
            r.Skip(size);
        }
        return new();
    }

    private static List<TrackInfo> ReadTracks(Reader r, long end)
    {
        var list = new List<TrackInfo>();
        while (r.Position < end)
        {
            uint id = r.ReadId(); long size = r.ReadSize();
            if (id != IdTrackEntry) { r.Skip(size); continue; }
            long entryEnd = r.Position + size;
            var t = new TrackInfo();
            while (r.Position < entryEnd)
            {
                uint cid = r.ReadId(); long cs = r.ReadSize();
                switch (cid)
                {
                    case IdTrackNumber: t.Number = (int)r.ReadUInt(cs); break;
                    case IdTrackType: t.Type = (int)r.ReadUInt(cs); break;
                    case IdCodecId: t.Codec = r.ReadString(cs); break;
                    case IdLanguage: t.Language ??= r.ReadString(cs); break;
                    case IdLanguageIetf: t.Language = r.ReadString(cs); break;
                    case IdName: t.Name = r.ReadString(cs); break;
                    case IdContentEncodings: ReadEncodings(r, r.Position + cs, t); break;
                    default: r.Skip(cs); break;
                }
            }
            list.Add(t);
        }
        return list;
    }

    private static void ReadEncodings(Reader r, long end, TrackInfo t)
    {
        while (r.Position < end)
        {
            uint id = r.ReadId(); long size = r.ReadSize();
            if (id == IdContentEncoding || id == IdContentCompression)
            {
                if (id == IdContentCompression && t.Compression < 0) t.Compression = 0; // zlib is the default algorithm
                continue; // descend into the master element
            }
            if (id == IdContentCompAlgo) t.Compression = (int)r.ReadUInt(size);
            else if (id == IdContentCompSettings) t.StrippedHeader = r.ReadBytes(size);
            else r.Skip(size);
        }
    }

    private static void ReadBlockGroup(Reader r, long end, int track, long clusterTc, List<(long, long, byte[])> into)
    {
        long dur = -1;
        byte[]? block = null;
        while (r.Position < end)
        {
            uint id = r.ReadId(); long size = r.ReadSize();
            if (id == IdBlock) block = r.ReadBytes(size);
            else if (id == IdBlockDuration) dur = (long)r.ReadUInt(size);
            else r.Skip(size);
        }
        if (block != null) ParseBlock(block, track, clusterTc, dur, into);
    }

    private static void ReadBlock(Reader r, long size, int track, long clusterTc, long dur, List<(long, long, byte[])> into)
    {
        // Peek the track number before reading the (possibly large) payload of video/audio blocks.
        long start = r.Position;
        int n = (int)r.ReadVint(out _);
        if (n != track) { r.Position = start + size; return; }
        r.Position = start;
        ParseBlock(r.ReadBytes(size), track, clusterTc, dur, into);
    }

    private static void ParseBlock(byte[] b, int track, long clusterTc, long dur, List<(long, long, byte[])> into)
    {
        int len = VintLength(b[0]);
        if (len == 0 || b.Length < len + 3) return;
        long n = b[0] & (0xFF >> len);
        for (int i = 1; i < len; i++) n = (n << 8) | b[i];
        if (n != track) return;
        short rel = (short)((b[len] << 8) | b[len + 1]);
        byte flags = b[len + 2];
        if ((flags & 0x06) != 0) return; // laced frames never carry subtitles in practice
        into.Add((clusterTc + rel, dur, b[(len + 3)..]));
    }

    private static byte[]? Decode(TrackInfo t, byte[] data)
    {
        try
        {
            switch (t.Compression)
            {
                case 0:
                    using (var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress))
                    using (var ms = new MemoryStream())
                    {
                        z.CopyTo(ms);
                        return ms.ToArray();
                    }
                case 3 when t.StrippedHeader != null:
                    return t.StrippedHeader.Concat(data).ToArray();
                case -1:
                case 3:
                    return data;
                default:
                    return null; // bzlib / lzo1x: not used for text in practice
            }
        }
        catch (Exception ex) { Log.Warn($"mkv subtitle block could not be decompressed: {ex.GetType().Name}"); return null; }
    }

    private static int VintLength(byte first)
    {
        for (int i = 0; i < 8; i++) if ((first & (0x80 >> i)) != 0) return i + 1;
        return 0;
    }

    private sealed class Reader
    {
        private readonly Stream _s;
        public Reader(Stream s) => _s = s;

        public long Position { get => _s.Position; set => _s.Position = value; }

        public uint ReadId()
        {
            int b = _s.ReadByte();
            if (b < 0) return 0;
            int len = VintLength((byte)b);
            if (len == 0 || len > 4) return 0;
            uint id = (uint)b;
            for (int i = 1; i < len; i++)
            {
                int n = _s.ReadByte();
                if (n < 0) return 0;
                id = (id << 8) | (uint)n;
            }
            return id;
        }

        /// <summary>Element size; -1 for "unknown" (all value bits set).</summary>
        public long ReadSize()
        {
            long v = ReadVint(out bool allOnes);
            return allOnes ? -1 : v;
        }

        public long ReadVint(out bool allOnes)
        {
            allOnes = false;
            int b = _s.ReadByte();
            if (b < 0) return 0;
            int len = VintLength((byte)b);
            if (len == 0) return 0;
            long mask = 0xFF >> len;
            long v = b & mask;
            bool ones = v == mask;
            for (int i = 1; i < len; i++)
            {
                int n = _s.ReadByte();
                if (n < 0) return 0;
                v = (v << 8) | (uint)n;
                ones &= n == 0xFF;
            }
            allOnes = ones;
            return v;
        }

        public ulong ReadUInt(long size)
        {
            ulong v = 0;
            for (long i = 0; i < size; i++) v = (v << 8) | (byte)_s.ReadByte();
            return v;
        }

        public string ReadString(long size) => Encoding.UTF8.GetString(ReadBytes(size)).TrimEnd('\0');

        public byte[] ReadBytes(long size)
        {
            if (size < 0 || size > 64 << 20) throw new InvalidDataException("element too large");
            var buf = new byte[size];
            _s.ReadExactly(buf);
            return buf;
        }

        public void Skip(long size)
        {
            if (size > 0) _s.Seek(size, SeekOrigin.Current);
        }
    }
}
