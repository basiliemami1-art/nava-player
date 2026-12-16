using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NavaPlayer.Subtitles;

public sealed record SubtitleCue(double Start, double End, string Text);

public static class SubtitleParser
{
    private static readonly Regex TimingRe = new(
        @"(?<s>(\d+:)?\d{1,2}:\d{1,2}[.,]\d{1,3})\s*-->\s*(?<e>(\d+:)?\d{1,2}:\d{1,2}[.,]\d{1,3})",
        RegexOptions.Compiled);
    private static readonly Regex TagRe = new(@"<[^>]{1,80}>", RegexOptions.Compiled);
    private static readonly Regex AssOverrideRe = new(@"\{[^}]*\}", RegexOptions.Compiled);
    private static readonly Regex SpacesRe = new(@"[ \t]{2,}", RegexOptions.Compiled);

    static SubtitleParser()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static List<SubtitleCue> ParseFile(string path, string? language = null)
    {
        var target = TargetLanguage.FromTag(language) ??
            TargetLanguage.FromTag(Path.GetExtension(Path.GetFileNameWithoutExtension(path)).TrimStart('.'));
        var text = DecodeBytes(File.ReadAllBytes(path), target);
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return Parse(text, ext);
    }

    public static List<SubtitleCue> Parse(string text, string hint = "")
    {
        text = text.TrimStart('﻿');
        var trimmed = text.TrimStart();
        List<SubtitleCue> cues;
        if (hint is ".json3" or ".json" || trimmed.StartsWith("{"))
            cues = ParseJson3(trimmed);
        else if (hint is ".ass" or ".ssa" || trimmed.StartsWith("[Script Info]", StringComparison.OrdinalIgnoreCase))
            cues = ParseAss(text);
        else
            cues = ParseSrtOrVtt(text, hint == ".vtt" || trimmed.StartsWith("WEBVTT"));
        return Normalize(cues);
    }

    /// <summary>Reads a subtitle file detecting UTF-8/UTF-16 and language-specific legacy encodings.</summary>
    public static string ReadText(string path) => DecodeBytes(File.ReadAllBytes(path));

    /// <summary>
    /// Subtitle bytes as text: UTF-16/UTF-8 by BOM, else UTF-8 when valid, else legacy Persian
    /// (Windows-1256). Files edited by several people can mix the two line by line — an old
    /// Windows-1256 header in front of UTF-8 lines — so each line is decoded on its own.
    /// </summary>
    public static string DecodeBytes(byte[] bytes, TargetLang? language = null)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var strict = new UTF8Encoding(false, true);
        try
        {
            return strict.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            // A known language is a better hint than the frequency of high bytes. Keep
            // the old Persian heuristic only for untagged files, never for UTF-8 lines.
            int codePage = language?.Code switch
            {
                "fa" or "ar" or "ur" => 1256,
                "ru" or "uk" => 1251,
                "tr" => 1254, "pl" => 1250, "vi" => 1258,
                "zh-CN" => 936, "ja" => 932, "ko" => 949,
                null => bytes.Count(b => b >= 0xC0) > bytes.Length / 50 ? 1256 : 1252,
                _ => 1252,
            };
            var legacy = Encoding.GetEncoding(codePage);
            var sb = new StringBuilder(bytes.Length);
            int start = 0;
            for (int i = 0; i <= bytes.Length; i++)
            {
                if (i < bytes.Length && bytes[i] != (byte)'\n') continue;
                int len = Math.Min(i + 1, bytes.Length) - start;
                try { sb.Append(strict.GetString(bytes, start, len)); }
                catch (DecoderFallbackException) { sb.Append(legacy.GetString(bytes, start, len)); }
                start = i + 1;
            }
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ SRT/VTT

    private static List<SubtitleCue> ParseSrtOrVtt(string text, bool vtt)
    {
        var cues = new List<SubtitleCue>();
        var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            var m = TimingRe.Match(lines[i]);
            if (!m.Success) continue;
            double s = ParseTime(m.Groups["s"].Value), e = ParseTime(m.Groups["e"].Value);
            var sb = new StringBuilder();
            int j = i + 1;
            for (; j < lines.Length; j++)
            {
                var l = lines[j];
                if (l.Trim().Length == 0) break;
                if (TimingRe.IsMatch(l)) { j--; break; }
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(l.Trim());
            }
            i = j;
            var t = Clean(sb.ToString());
            if (t.Length > 0 && e > s) cues.Add(new SubtitleCue(s, e, t));
        }
        if (vtt) cues = DedupeRolling(cues);
        return cues;
    }

    /// <summary>YouTube-style VTT repeats the previous line on top of every new cue.</summary>
    private static List<SubtitleCue> DedupeRolling(List<SubtitleCue> cues)
    {
        var outList = new List<SubtitleCue>();
        string[] prevLines = Array.Empty<string>();
        foreach (var c in cues)
        {
            var lines = c.Text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            while (lines.Count > 0 && prevLines.Contains(lines[0])) lines.RemoveAt(0);
            prevLines = c.Text.Split('\n').Select(l => l.Trim()).ToArray();
            if (lines.Count == 0) continue;
            if (c.End - c.Start < 0.05) continue; // 10 ms "transition" cues
            outList.Add(c with { Text = string.Join("\n", lines) });
        }
        return outList;
    }

    private static double ParseTime(string s)
    {
        s = s.Replace(',', '.');
        var parts = s.Split(':');
        double sec = double.Parse(parts[^1], CultureInfo.InvariantCulture);
        double min = parts.Length >= 2 ? double.Parse(parts[^2], CultureInfo.InvariantCulture) : 0;
        double hr = parts.Length >= 3 ? double.Parse(parts[^3], CultureInfo.InvariantCulture) : 0;
        return hr * 3600 + min * 60 + sec;
    }

    // ------------------------------------------------------------------ ASS/SSA

    private static List<SubtitleCue> ParseAss(string text)
    {
        var cues = new List<SubtitleCue>();
        int startIdx = 1, endIdx = 2, textIdx = 9, fieldCount = 10;
        bool inEvents = false;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("[")) { inEvents = line.Equals("[Events]", StringComparison.OrdinalIgnoreCase); continue; }
            if (!inEvents) continue;
            if (line.StartsWith("Format:", StringComparison.OrdinalIgnoreCase))
            {
                var fields = line[7..].Split(',').Select(f => f.Trim().ToLowerInvariant()).ToList();
                startIdx = fields.IndexOf("start");
                endIdx = fields.IndexOf("end");
                textIdx = fields.IndexOf("text");
                fieldCount = fields.Count;
                continue;
            }
            if (!line.StartsWith("Dialogue:", StringComparison.OrdinalIgnoreCase)) continue;
            var parts = line[9..].Split(',', fieldCount);
            if (parts.Length < fieldCount || startIdx < 0 || endIdx < 0 || textIdx < 0) continue;
            double s = ParseTime(parts[startIdx].Trim()), e = ParseTime(parts[endIdx].Trim());
            var t = parts[textIdx];
            if (t.Contains("\\p1")) continue; // vector drawing
            t = AssOverrideRe.Replace(t, "").Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ");
            t = Clean(t);
            if (t.Length > 0 && e > s) cues.Add(new SubtitleCue(s, e, t));
        }
        cues.Sort((a, b) => a.Start.CompareTo(b.Start));
        // Typesetting often duplicates the same line in several styles at once.
        return cues.Where((c, i) => i == 0 || !(Math.Abs(cues[i - 1].Start - c.Start) < 0.01 && cues[i - 1].Text == c.Text)).ToList();
    }

    // ------------------------------------------------------------------ YouTube json3

    private static List<SubtitleCue> ParseJson3(string json)
    {
        var cues = new List<SubtitleCue>();
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("events", out var events)) return cues;
        foreach (var ev in events.EnumerateArray())
        {
            if (!ev.TryGetProperty("segs", out var segs) || segs.ValueKind != JsonValueKind.Array) continue;
            if (ev.TryGetProperty("aAppend", out _)) continue; // newline-only append events
            var sb = new StringBuilder();
            foreach (var seg in segs.EnumerateArray())
                if (seg.TryGetProperty("utf8", out var u)) sb.Append(u.GetString());
            var t = Clean(sb.ToString());
            if (t.Length == 0) continue;
            double start = ev.TryGetProperty("tStartMs", out var ts) ? ts.GetDouble() / 1000 : 0;
            double dur = ev.TryGetProperty("dDurationMs", out var d) ? d.GetDouble() / 1000 : 2;
            cues.Add(new SubtitleCue(start, start + Math.Max(0.3, dur), t));
        }
        // ASR windows overlap: end each cue when the next one starts.
        for (int i = 0; i < cues.Count - 1; i++)
            if (cues[i].End > cues[i + 1].Start && cues[i + 1].Start > cues[i].Start)
                cues[i] = cues[i] with { End = cues[i + 1].Start };
        return cues;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Plain text of one cue: ASS override tags and HTML-ish tags removed.</summary>
    public static string CleanCueText(string t, bool ass)
    {
        if (ass)
        {
            if (t.Contains("\\p1")) return "";
            t = AssOverrideRe.Replace(t, "").Replace("\\N", "\n").Replace("\\n", "\n").Replace("\\h", " ");
        }
        return Clean(t.Replace("\r\n", "\n"));
    }

    private static string Clean(string t)
    {
        t = TagRe.Replace(t, "");
        t = System.Net.WebUtility.HtmlDecode(t);
        t = SpacesRe.Replace(t, " ");
        var lines = t.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
        return string.Join("\n", lines).Trim();
    }

    private static List<SubtitleCue> Normalize(List<SubtitleCue> cues)
    {
        cues.Sort((a, b) => a.Start.CompareTo(b.Start));
        return cues;
    }

    public static string ToSrt(IEnumerable<SubtitleCue> cues)
    {
        var sb = new StringBuilder();
        int n = 1;
        foreach (var c in cues)
        {
            sb.Append(n++).Append('\n');
            sb.Append(SrtTime(c.Start)).Append(" --> ").Append(SrtTime(c.End)).Append('\n');
            sb.Append(c.Text).Append("\n\n");
        }
        return sb.ToString();
    }

    private static string SrtTime(double s)
    {
        var t = TimeSpan.FromSeconds(Math.Max(0, s));
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00},{t.Milliseconds:000}";
    }
}
