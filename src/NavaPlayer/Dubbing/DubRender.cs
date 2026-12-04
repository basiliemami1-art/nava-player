using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NavaPlayer.Services;

namespace NavaPlayer.Dubbing;

/// <summary>
/// Turning a dubbed copy into a dub file for the video: the Persian track taken out of the copy
/// (any file or link mpv plays) as Opus, and — when the copy was cut differently or runs at another
/// speed — a new file laid out on the video's own timeline: the dub's pieces in order, its missing
/// stretches filled with silence, its speed brought to the video's (atempo keeps the pitch). Both
/// with a silent libmpv in encoding mode: no ffmpeg, no other program.
/// </summary>
public static class DubRender
{
    private static readonly Regex PersianTitle = new(@"farsi|persian|parsi|دوبله|فارسی|\bfa\b|\bper\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The dubbed track of a dubbed copy, in the viewer's language (Persian by default): by language,
    /// then by title, else the one that is not English.</summary>
    public static MpvAudioTrack? PickPersian(IReadOnlyList<MpvAudioTrack> tracks)
    {
        if (tracks.Count == 0) return null;
        var target = TargetLanguage.Current;
        return tracks.FirstOrDefault(t => TargetLanguage.Matches(target, t.Lang) || (target.Code == "fa" && t.Lang == "far"))
            ?? tracks.FirstOrDefault(t => t.Title != null && TitleNames(target, t.Title))
            ?? (tracks.Count > 1 && target.Code != "en" ? tracks.FirstOrDefault(t => t.Lang is not ("en" or "eng")) : null)
            ?? tracks[0];
    }

    /// <summary>A track title naming the language ("Farsi", "Español", "dubbed").</summary>
    internal static bool TitleNames(TargetLang target, string title) => target.Code == "fa"
        ? PersianTitle.IsMatch(title)
        : title.Contains(target.Name.Split(' ').Last(), StringComparison.OrdinalIgnoreCase) || title.Contains(target.Native, StringComparison.OrdinalIgnoreCase);

    /// <summary>Opus bitrate that keeps the copy's quality: 80 kbps a channel for stereo, less per channel for more.</summary>
    public static int Bitrate(int channels) => channels switch { <= 1 => 96_000, 2 => 160_000, <= 6 => 320_000, _ => 384_000 };

    /// <summary>
    /// The copy's Persian track as Opus at <paramref name="output"/>. Reads the whole copy (for a
    /// link: downloads it) — the sound of a video file is woven through its picture.
    /// </summary>
    public static async Task<string?> ExtractAsync(string source, IReadOnlyDictionary<string, string>? headers, string output,
        IProgress<double>? progress, CancellationToken ct)
    {
        var probe = await Task.Run(() => { using var j = new MpvJob(headers); return j.Probe(source, ct); }, ct);
        if (probe == null) return L.T("فایل دوبله باز نشد", "The dub file couldn't be opened");
        var track = PickPersian(probe.Value.Tracks);
        if (track == null) return L.T("فایل صدا ندارد", "The file has no audio");
        Log.Info($"dubsync: copy has {probe.Value.Tracks.Count} audio track(s); taking #{track.Id} ({track.Lang ?? "-"}, {track.Title ?? "-"}, {track.Codec}, {track.Channels} ch)");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var tmp = output + ".part.opus";
        string? error = await Task.Factory.StartNew(() =>
        {
            using var job = new MpvJob(headers);
            job.Set("vid", "no").Set("aid", track.Id.ToString(CultureInfo.InvariantCulture))
               .Set("o", tmp).Set("of", "ogg").Set("oac", "libopus")
               .Set("oacopts", "b=" + Bitrate(track.Channels).ToString(CultureInfo.InvariantCulture))
               .Set("audio-samplerate", "48000")
               .Set("cache", "yes").Set("demuxer-max-bytes", "64MiB");
            double total = probe.Value.Duration;
            return job.Run(source, ct, (pos, dur) => progress?.Report(Math.Clamp(pos / Math.Max(1, dur > 0 ? dur : total), 0, 1)), TimeSpan.FromHours(6));
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        if (error != null) { TryDelete(tmp); return error == "cancelled" ? error : L.T("خواندن صدای دوبله ناتمام ماند: ", "Reading the dub audio didn't finish: ") + error; }
        if (!File.Exists(tmp) || new FileInfo(tmp).Length < 10_000) { TryDelete(tmp); return L.T("صدایی از فایل دوبله بیرون نیامد", "No audio came out of the dub file"); }
        return Replace(tmp, output);
    }

    /// <summary>
    /// The dub laid out on the video's timeline as a new Opus file, in one pass of one filter graph:
    /// the dub is split at the exact samples where its pieces begin and end (asegment), the pieces
    /// kept are joined in order with the silence each gap needs after them (apad; adelay before the
    /// first), and the speed is matched last (atempo, which keeps the pitch). The pieces arrive in
    /// the dub's own order, so nothing has to be held in memory.
    /// </summary>
    public static async Task<string?> ConformAsync(string dub, int channels, DubMap map, string output, IProgress<double>? progress, CancellationToken ct)
    {
        var graph = ConformGraph(map, 48000);
        if (graph == null) return L.T("نقشهٔ هم‌زمانی خالی است", "The sync map is empty");
        double total = map.Segments.Count == 0 ? 1 : map.Segments[^1].VideoEnd * map.Ratio;
        var tmp = output + ".part.opus";
        string? error = await Task.Factory.StartNew(() =>
        {
            using var job = new MpvJob();
            job.Set("vid", "no").Set("o", tmp).Set("of", "ogg").Set("oac", "libopus")
               .Set("oacopts", "b=" + Bitrate(channels).ToString(CultureInfo.InvariantCulture)).Set("audio-samplerate", "48000")
               .Set("af", "lavfi=[" + graph + "]");
            return job.Run(dub, ct, (pos, _) => progress?.Report(Math.Clamp(pos / Math.Max(1, total), 0, 1)), TimeSpan.FromHours(2));
        }, ct, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        if (error != null) { TryDelete(tmp); return error == "cancelled" ? error : L.T("ساختن فایل هم‌زمان ناتمام ماند: ", "Building the synced file didn't finish: ") + error; }
        return Replace(tmp, output);
    }

    /// <summary>The lavfi graph of <see cref="ConformAsync"/> (the dub resampled to <paramref name="rate"/>).</summary>
    internal static string? ConformGraph(DubMap map, int rate)
    {
        double r = map.Ratio;
        var segs = map.Segments.Where(s => s.VideoEnd - s.VideoStart > 0.01).ToList();
        if (segs.Count == 0) return null;
        long At(double dubTime) => (long)Math.Round(Math.Max(0, dubTime) * rate);
        // the dub's split points, and for each piece between them: kept or not
        var points = new SortedSet<long>();
        var kept = new List<(long From, long To, double PadAfter)>();
        for (int i = 0; i < segs.Count; i++)
        {
            var s = segs[i];
            long from = At(s.DubStart), to = At(s.DubStart + (s.VideoEnd - s.VideoStart) * r);
            if (to <= from) continue;
            // silence until the next piece (in dub time: atempo comes after)
            double gap = i + 1 < segs.Count ? Math.Max(0, segs[i + 1].VideoStart - s.VideoEnd) * r : 0;
            kept.Add((from, to, gap));
            if (from > 0) points.Add(from);
            points.Add(to);
        }
        if (kept.Count == 0) return null;
        var bounds = new List<long> { 0 };
        bounds.AddRange(points);
        int outputs = bounds.Count; // [b0,b1) … [b_last, end)
        var sb = new StringBuilder();
        sb.Append("aresample=").Append(rate.ToString(CultureInfo.InvariantCulture));
        if (points.Count > 0)
        {
            sb.Append(",asegment=samples=").Append(string.Join("|", points.Select(p => p.ToString(CultureInfo.InvariantCulture))));
            for (int k = 0; k < outputs; k++) sb.Append("[o").Append(k).Append(']');
        }
        else sb.Append("[o0]");
        sb.Append(';');
        int n = 0;
        var labels = new List<string>();
        for (int k = 0; k < outputs; k++)
        {
            long a = bounds[k];
            var piece = kept.FirstOrDefault(p => p.From <= a && a < p.To);
            if (piece == default) { sb.Append("[o").Append(k).Append("]anullsink;"); continue; }
            sb.Append("[o").Append(k).Append("]asetpts=PTS-STARTPTS");
            if (n == 0 && segs[0].VideoStart > 0.0005)
                sb.Append(",adelay=delays=").Append(MpvJob.Num(segs[0].VideoStart * r * 1000)).Append(":all=1");
            // the gap after this piece, when the piece ends where a kept stretch ends
            var endsHere = kept.FirstOrDefault(p => p.To == (k + 1 < outputs ? bounds[k + 1] : long.MaxValue));
            if (endsHere != default && endsHere.PadAfter > 0.0005)
                sb.Append(",apad=pad_dur=").Append(MpvJob.Num(endsHere.PadAfter));
            var label = "p" + n++;
            sb.Append('[').Append(label).Append("];");
            labels.Add(label);
        }
        foreach (var l in labels) sb.Append('[').Append(l).Append(']');
        sb.Append("concat=n=").Append(labels.Count.ToString(CultureInfo.InvariantCulture)).Append(":v=0:a=1");
        if (Math.Abs(r - 1) > 1e-7) sb.Append(",atempo=").Append(MpvJob.Num(r));
        return sb.ToString();
    }

    /// <summary>Puts a finished file in place, waiting a little when the player still holds the old one.</summary>
    internal static string? Replace(string tmp, string output)
    {
        for (int i = 0; ; i++)
        {
            try { File.Move(tmp, output, true); return null; }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && i < 15) { Thread.Sleep(200); }
            catch (Exception ex) { TryDelete(tmp); return L.T("فایل دوبله ذخیره نشد: ", "The dub file couldn't be saved: ") + ex.Message; }
        }
    }

    // ------------------------------------------------------------ the gaps, beside the dub file

    private static string GapsFile(string dub) => dub + ".gaps.json";

    /// <summary>Stretches where the dub has nothing; the player plays the video's own sound there.</summary>
    public static void SaveGaps(string dub, IReadOnlyList<DubGap> gaps)
    {
        try
        {
            if (gaps.Count == 0) { TryDelete(GapsFile(dub)); return; }
            File.WriteAllText(GapsFile(dub), JsonSerializer.Serialize(gaps.Select(g => new[] { Math.Round(g.Start, 3), Math.Round(g.End, 3) })), new UTF8Encoding(false));
        }
        catch (Exception ex) { Log.Info("dubsync: gaps not saved: " + ex.Message); }
    }

    public static List<DubGap> LoadGaps(string dub)
    {
        try
        {
            var f = GapsFile(dub);
            if (!File.Exists(f)) return new();
            var arr = JsonSerializer.Deserialize<double[][]>(File.ReadAllText(f)) ?? Array.Empty<double[]>();
            return arr.Where(a => a.Length == 2 && a[1] > a[0]).Select(a => new DubGap(a[0], a[1])).ToList();
        }
        catch { return new(); }
    }

    private static void TryDelete(string f)
    {
        try { if (File.Exists(f)) File.Delete(f); } catch { /* best effort */ }
    }
}
