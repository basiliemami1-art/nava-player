using System.IO;
using System.Text;
using System.Buffers.Binary;
using NavaPlayer.Services;

namespace NavaPlayer.Library;

/// <summary>Bounded ID3v2/FLAC reads. Unsupported tag variants retain the file's display name.</summary>
public static class MusicTagReader
{
    private const int MaxTag = 16 * 1024 * 1024;
    public static void Read(CatalogEntry entry)
    {
        try
        {
            using var s = File.OpenRead(entry.Path);
            Span<byte> head = stackalloc byte[10];
            if (s.Read(head) < 10) return;
            if (head[..3].SequenceEqual("ID3"u8))
            {
                int version = head[3], length = Sync(head[6..10]);
                if (version is not (3 or 4) || length <= 0 || length > MaxTag || (head[5] & 0xC0) != 0) return;
                var tag = new byte[Math.Min(length, (int)Math.Min(int.MaxValue, s.Length - 10))]; s.ReadExactly(tag);
                for (int p = 0; p + 10 <= tag.Length;)
                {
                    string id = Encoding.ASCII.GetString(tag, p, 4);
                    int size = version == 4 ? Sync(tag.AsSpan(p + 4, 4)) : BinaryPrimitives.ReadInt32BigEndian(tag.AsSpan(p + 4, 4));
                    if (size <= 0 || size > tag.Length - p - 10) break;
                    var frame = tag.AsSpan(p + 10, size);
                    if (tag[p + 8] == 0 && tag[p + 9] == 0)
                    {
                        if (id.StartsWith('T')) Assign(entry, id, Text(frame));
                        else if (id == "APIC") ReadPicture(entry, frame);
                    }
                    p += 10 + size;
                }
            }
            else if (head[..4].SequenceEqual("fLaC"u8))
            {
                s.Position = 4;
                for (int blocks = 0; blocks < 100 && s.Position + 4 <= s.Length; blocks++)
                {
                    var h = new byte[4]; s.ReadExactly(h); int length = (h[1] << 16) | (h[2] << 8) | h[3];
                    if (length > MaxTag || length > s.Length - s.Position) break;
                    int type = h[0] & 0x7F;
                    if (type == 4)
                    {
                        var bytes = new byte[length]; s.ReadExactly(bytes); ReadVorbis(entry, bytes);
                    }
                    else if (type == 6)
                    {
                        var bytes = new byte[length]; s.ReadExactly(bytes); ReadFlacPicture(entry, bytes);
                    }
                    else s.Position += length;
                    if ((h[0] & 0x80) != 0) break;
                }
            }
            else if (Path.GetExtension(entry.Path).ToLowerInvariant() is ".m4a" or ".alac" or ".mp4") ReadMp4(entry, s);
            if (entry.Cover == null)
            {
                var folder = Path.GetDirectoryName(entry.Path)!;
                entry.Cover = new[] { "cover.jpg", "folder.jpg", "cover.png", "folder.png" }.Select(f => Path.Combine(folder, f)).FirstOrDefault(File.Exists);
            }
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or OverflowException) { Log.Info("music tags: " + ex.Message); }
    }
    private static int Sync(ReadOnlySpan<byte> b) => ((b[0] & 127) << 21) | ((b[1] & 127) << 14) | ((b[2] & 127) << 7) | (b[3] & 127);
    private static string Text(ReadOnlySpan<byte> data)
    {
        if (data.Length <= 1) return "";
        var encoding = data[0] switch { 1 => Encoding.Unicode, 2 => Encoding.BigEndianUnicode, 3 => Encoding.UTF8, _ => Encoding.Latin1 };
        var body = data[1..];
        if (data[0] == 1 && body.Length >= 2)
        {
            if (body[0] == 0xFE && body[1] == 0xFF) encoding = Encoding.BigEndianUnicode;
            if (body[0] is 0xFE or 0xFF) body = body[2..];
        }
        return encoding.GetString(body).Trim('\0', '\uFEFF', ' ').Replace('\0', '،');
    }
    private static void Assign(CatalogEntry e, string key, string value)
    {
        if (value.Length == 0) return;
        switch (key.ToUpperInvariant())
        {
            case "TIT2": case "TITLE": e.Title = value; break;
            case "TPE1": case "ARTIST": e.Artist = value; break;
            case "TALB": case "ALBUM": e.Album = value; break;
            case "TCON": case "GENRE": e.Genre = value; break;
            case "TRCK": case "TRACKNUMBER": if (int.TryParse(value.Split('/')[0], out int n)) e.Track = n; break;
            case "TYER": case "TDRC": case "DATE": if (int.TryParse(value[..Math.Min(4, value.Length)], out int year)) e.Year = year; break;
        }
    }
    private static void ReadVorbis(CatalogEntry e, byte[] data)
    {
        int p = 0;
        int Number() { if (p + 4 > data.Length) throw new IOException("Truncated FLAC tags"); int n = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p, 4)); p += 4; return n; }
        int vendor = Number(); if (vendor < 0 || vendor > data.Length - p) return; p += vendor;
        int count = Number();
        for (int i = 0; i < Math.Min(count, 10000); i++)
        {
            int len = Number(); if (len < 0 || len > data.Length - p) return;
            string text = Encoding.UTF8.GetString(data, p, len); p += len;
            int eq = text.IndexOf('='); if (eq > 0) Assign(e, text[..eq], text[(eq + 1)..]);
        }
    }
    private static void ReadPicture(CatalogEntry e, ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 6) return;
        int p = 1; while (p < frame.Length && frame[p] != 0) p++; p += 2;
        if (p >= frame.Length) return;
        if (frame[0] is 1 or 2) { while (p + 1 < frame.Length && (frame[p] != 0 || frame[p + 1] != 0)) p += 2; p += 2; }
        else { while (p < frame.Length && frame[p] != 0) p++; p++; }
        if (p < frame.Length) SaveCover(e, frame[p..]);
    }
    private static void ReadFlacPicture(CatalogEntry e, byte[] bytes)
    {
        int p = 4;
        int Number() { if (p + 4 > bytes.Length) throw new IOException("Truncated cover"); int n = BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(p, 4)); p += 4; return n; }
        int mime = Number(); if (mime < 0 || mime > bytes.Length - p) return; p += mime;
        int desc = Number(); if (desc < 0 || desc > bytes.Length - p - 16) return; p += desc + 16;
        int size = Number(); if (size > 0 && size <= bytes.Length - p) SaveCover(e, bytes.AsSpan(p, size));
    }
    private static void SaveCover(CatalogEntry e, ReadOnlySpan<byte> data)
    {
        if (data.Length < 8 || data.Length > MaxTag || !(data[..3].SequenceEqual(new byte[] { 255, 216, 255 }) || data[..4].SequenceEqual(new byte[] { 137, 80, 78, 71 }))) return;
        var dir = Path.Combine(AppPaths.CacheDir, "music-covers"); Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, e.Fingerprint + ".img");
        if (!File.Exists(path)) File.WriteAllBytes(path, data.ToArray()); e.Cover = path;
    }
    private static void ReadMp4(CatalogEntry entry, Stream stream)
    {
        int atoms = 0;
        void Walk(long end, int depth, string? tag = null)
        {
            if (depth > 8) return;
            var header = new byte[8];
            while (stream.Position + 8 <= end && atoms++ < 20000)
            {
                long start = stream.Position; stream.ReadExactly(header);
                long size = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
                string kind = Encoding.Latin1.GetString(header, 4, 4);
                if (size == 1) { var big = new byte[8]; stream.ReadExactly(big); ulong large = BinaryPrimitives.ReadUInt64BigEndian(big); if (large > long.MaxValue) return; size = (long)large; }
                else if (size == 0) size = end - start;
                if (size < stream.Position - start || size > end - start) return;
                long next = start + size;
                if (kind is "moov" or "udta" or "ilst") Walk(next, depth + 1);
                else if (kind == "meta" && stream.Position + 4 <= next) { stream.Position += 4; Walk(next, depth + 1); }
                else if (kind is "©nam" or "©ART" or "aART" or "©alb" or "©gen" or "©day" or "trkn" or "covr") Walk(next, depth + 1, kind);
                else if (kind == "data" && tag != null && next - stream.Position is > 8 and <= MaxTag)
                {
                    stream.Position += 8; var bytes = new byte[(int)(next - stream.Position)]; stream.ReadExactly(bytes);
                    if (tag == "covr") SaveCover(entry, bytes);
                    else if (tag == "trkn" && bytes.Length >= 4) entry.Track = BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2, 2));
                    else Assign(entry, tag switch { "©nam" => "TITLE", "©ART" or "aART" => "ARTIST", "©alb" => "ALBUM", "©gen" => "GENRE", "©day" => "DATE", _ => "" }, Encoding.UTF8.GetString(bytes).Trim('\0'));
                }
                stream.Position = next;
            }
        }
        stream.Position = 0; Walk(stream.Length, 0);
    }

    /// <summary>Extracts embedded lyrics (ID3v2 SYLT/USLT, FLAC/Vorbis LYRICS/UNSYNCEDLYRICS, MP4 ©lyr), or null if none.</summary>
    public static string? ReadLyrics(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            using var s = File.OpenRead(path);
            Span<byte> head = stackalloc byte[10];
            if (s.Read(head) < 10) return null;
            if (head[..3].SequenceEqual("ID3"u8))
            {
                int version = head[3], length = Sync(head[6..10]);
                if (version is not (3 or 4) || length <= 0 || length > MaxTag || (head[5] & 0xC0) != 0) return null;
                var tag = new byte[Math.Min(length, (int)Math.Min(int.MaxValue, s.Length - 10))];
                s.ReadExactly(tag);
                string? uslt = null;
                for (int p = 0; p + 10 <= tag.Length;)
                {
                    string id = Encoding.ASCII.GetString(tag, p, 4);
                    int size = version == 4 ? Sync(tag.AsSpan(p + 4, 4)) : BinaryPrimitives.ReadInt32BigEndian(tag.AsSpan(p + 4, 4));
                    if (size <= 0 || size > tag.Length - p - 10) break;
                    var frame = tag.AsSpan(p + 10, size);
                    if (tag[p + 8] == 0 && tag[p + 9] == 0)
                    {
                        if (id == "SYLT" && DecodeSylt(frame) is { Length: > 0 } sylt) return sylt;
                        if (id == "USLT" && uslt == null) uslt = DecodeUslt(frame);
                    }
                    p += 10 + size;
                }
                return uslt;
            }
            if (head[..4].SequenceEqual("fLaC"u8))
            {
                s.Position = 4;
                for (int blocks = 0; blocks < 100 && s.Position + 4 <= s.Length; blocks++)
                {
                    var h = new byte[4]; s.ReadExactly(h);
                    int length = (h[1] << 16) | (h[2] << 8) | h[3];
                    if (length > MaxTag || length > s.Length - s.Position) break;
                    if ((h[0] & 0x7F) == 4)
                    {
                        var bytes = new byte[length]; s.ReadExactly(bytes);
                        return ReadVorbisLyrics(bytes);
                    }
                    s.Position += length;
                    if ((h[0] & 0x80) != 0) break;
                }
            }
            else if (Path.GetExtension(path).ToLowerInvariant() is ".m4a" or ".alac" or ".mp4")
            {
                return ReadMp4Lyrics(s);
            }
        }
        catch { /* ignore malformed tags */ }
        return null;
    }

    private static string? DecodeUslt(ReadOnlySpan<byte> frame)
    {
        if (frame.Length <= 5) return null;
        byte encByte = frame[0];
        var enc = encByte switch { 1 => Encoding.Unicode, 2 => Encoding.BigEndianUnicode, 3 => Encoding.UTF8, _ => Encoding.Latin1 };
        int p = 4; // skip encoding (1) + language (3)
        if (encByte is 1 or 2)
        {
            while (p + 1 < frame.Length && (frame[p] != 0 || frame[p + 1] != 0)) p += 2;
            p += 2;
        }
        else
        {
            while (p < frame.Length && frame[p] != 0) p++;
            p++;
        }
        if (p >= frame.Length) return null;
        var body = frame[p..];
        if (encByte == 1 && body.Length >= 2)
        {
            if (body[0] == 0xFE && body[1] == 0xFF) enc = Encoding.BigEndianUnicode;
            if (body[0] is 0xFE or 0xFF) body = body[2..];
        }
        var text = enc.GetString(body).Trim('\0', '\uFEFF', ' ');
        return text.Length > 0 ? text : null;
    }

    private static string? DecodeSylt(ReadOnlySpan<byte> frame)
    {
        if (frame.Length <= 7) return null;
        byte encByte = frame[0];
        if (frame[4] != 2) return null; // 2 = milliseconds timestamp format
        var enc = encByte switch { 1 => Encoding.Unicode, 2 => Encoding.BigEndianUnicode, 3 => Encoding.UTF8, _ => Encoding.Latin1 };
        int p = 6; // enc(1) + lang(3) + timeFormat(1) + contentType(1)
        if (encByte is 1 or 2) { while (p + 1 < frame.Length && (frame[p] != 0 || frame[p + 1] != 0)) p += 2; p += 2; }
        else { while (p < frame.Length && frame[p] != 0) p++; p++; }
        var sb = new StringBuilder();
        while (p < frame.Length)
        {
            int start = p;
            if (encByte is 1 or 2) { while (p + 1 < frame.Length && (frame[p] != 0 || frame[p + 1] != 0)) p += 2; }
            else { while (p < frame.Length && frame[p] != 0) p++; }
            var line = enc.GetString(frame.Slice(start, p - start)).Trim('\0', '\uFEFF', '\r', '\n');
            p += encByte is 1 or 2 ? 2 : 1;
            if (p + 4 > frame.Length) break;
            uint ms = BinaryPrimitives.ReadUInt32BigEndian(frame.Slice(p, 4));
            p += 4;
            var ts = TimeSpan.FromMilliseconds(ms);
            sb.Append($"[{(int)ts.TotalMinutes:00}:{ts.Seconds:00}.{ts.Milliseconds / 10:00}]").Append(line).Append('\n');
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static string? ReadVorbisLyrics(byte[] data)
    {
        int p = 0;
        int Number() { if (p + 4 > data.Length) throw new IOException(); int n = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(p, 4)); p += 4; return n; }
        int vendor = Number(); if (vendor < 0 || vendor > data.Length - p) return null; p += vendor;
        int count = Number();
        string? unsynced = null;
        for (int i = 0; i < Math.Min(count, 10000); i++)
        {
            int len = Number(); if (len < 0 || len > data.Length - p) break;
            string text = Encoding.UTF8.GetString(data, p, len); p += len;
            int eq = text.IndexOf('=');
            if (eq <= 0) continue;
            var k = text[..eq].ToUpperInvariant();
            var v = text[(eq + 1)..].Trim();
            if (v.Length == 0) continue;
            if (k is "LYRICS" or "SYNCEDLYRICS") return v;
            if (k == "UNSYNCEDLYRICS") unsynced ??= v;
        }
        return unsynced;
    }

    private static string? ReadMp4Lyrics(Stream stream)
    {
        int atoms = 0;
        string? found = null;
        void Walk(long end, int depth, string? tag = null)
        {
            if (depth > 8 || found != null) return;
            var header = new byte[8];
            while (stream.Position + 8 <= end && atoms++ < 20000 && found == null)
            {
                long start = stream.Position; stream.ReadExactly(header);
                long size = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(0, 4));
                string kind = Encoding.Latin1.GetString(header, 4, 4);
                if (size == 1) { var big = new byte[8]; stream.ReadExactly(big); ulong large = BinaryPrimitives.ReadUInt64BigEndian(big); if (large > long.MaxValue) return; size = (long)large; }
                else if (size == 0) size = end - start;
                if (size < stream.Position - start || size > end - start) return;
                long next = start + size;
                if (kind is "moov" or "udta" or "ilst") Walk(next, depth + 1);
                else if (kind == "meta" && stream.Position + 4 <= next) { stream.Position += 4; Walk(next, depth + 1); }
                else if (kind == "©lyr") Walk(next, depth + 1, kind);
                else if (kind == "data" && tag == "©lyr" && next - stream.Position is > 8 and <= MaxTag)
                {
                    stream.Position += 8;
                    var bytes = new byte[(int)(next - stream.Position)];
                    stream.ReadExactly(bytes);
                    var s = Encoding.UTF8.GetString(bytes).Trim('\0', ' ');
                    if (s.Length > 0) found = s;
                }
                stream.Position = next;
            }
        }
        stream.Position = 0; Walk(stream.Length, 0);
        return found;
    }
}
