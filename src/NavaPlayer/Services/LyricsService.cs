using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using NavaPlayer.Library;
using NavaPlayer.Subtitles;
using NavaPlayer.Translation;

namespace NavaPlayer.Services;

/// <summary>One synced (or plain) lyric line with live active highlight and bilingual translation.</summary>
public sealed partial class LyricLineItem : ObservableObject
{
    public double Time { get; init; }
    public bool IsSynced { get; init; }
    public string Original { get; init; } = "";
    [ObservableProperty] private string? _translation;
    [ObservableProperty] private bool _isActive;

    public string TimeText => IsSynced ? Fa.Time(Time) : "";
    public bool HasTranslation => !string.IsNullOrWhiteSpace(Translation) && !string.Equals(Translation.Trim(), Original.Trim(), StringComparison.OrdinalIgnoreCase);

    partial void OnTranslationChanged(string? value) => OnPropertyChanged(nameof(HasTranslation));
}

public sealed record ParsedLyrics(List<LyricLineItem> Lines, bool IsSynced);

/// <summary>
/// Lyrics of a song: a text the user added, the .lrc file beside the song, the one inside its tags, and, only when the user
/// allowed it, LRCLIB on the internet. Can also translate them, again only when allowed. What was found or translated is kept
/// on this PC (<see cref="PrivateStore"/>). The user's own files are only read, never written.
/// </summary>
public static class LyricsService
{
    private static readonly Regex TagRe = new(@"\[(?<m>\d{1,3}):(?<s>\d{1,2})(?:[.:](?<f>\d{1,3}))?\]", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex WordTimeRe = new(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private static readonly Regex OffsetRe = new(@"\[offset:\s*(?<ms>[+-]?\d+)\s*\]", RegexOptions.IgnoreCase | RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Parses an LRC (or plain lyric) text, handling multi-timestamp lines, [offset:], and bilingual pairs.</summary>
    public static ParsedLyrics ParseLrc(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return new ParsedLyrics(new List<LyricLineItem>(), false);
        double offsetSec = 0;
        var om = OffsetRe.Match(text);
        if (om.Success && int.TryParse(om.Groups["ms"].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int offsetMs))
            offsetSec = offsetMs / 1000.0;

        var rawSynced = new List<(double Time, string Text)>();
        var plainLines = new List<string>();

        foreach (var rawLine in text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0) continue;
            var matches = TagRe.Matches(line);
            if (matches.Count > 0)
            {
                var content = Regex.Replace(WordTimeRe.Replace(TagRe.Replace(line, ""), ""), @"\s{2,}", " ").Trim(); // word-by-word times are not used
                foreach (Match m in matches)
                {
                    int min = int.Parse(m.Groups["m"].Value, CultureInfo.InvariantCulture);
                    int sec = int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture);
                    double frac = 0;
                    if (m.Groups["f"].Success)
                    {
                        var fs = m.Groups["f"].Value;
                        int fv = int.Parse(fs, CultureInfo.InvariantCulture);
                        frac = fs.Length switch { 1 => fv / 10.0, 2 => fv / 100.0, _ => fv / 1000.0 };
                    }
                    double t = Math.Max(0, min * 60 + sec + frac - offsetSec);
                    rawSynced.Add((t, content));
                }
            }
            else if (!line.StartsWith('[') || !line.EndsWith(']'))
            {
                plainLines.Add(line);
            }
        }

        if (rawSynced.Count > 0)
        {
            // OrderBy keeps lines of the same moment in the file's order: the original first, then its translation
            var merged = new List<LyricLineItem>();
            foreach (var (t, txt) in rawSynced.OrderBy(l => l.Time))
            {
                bool together = merged.Count > 0 && Math.Abs(merged[^1].Time - t) < 0.02;
                if (txt.Length == 0)
                {
                    // an empty timed line ends the one before it: a break in the singing
                    if (merged.Count > 0 && !together && merged[^1].Original.Length > 0) merged.Add(new LyricLineItem { Time = t, IsSynced = true });
                    continue;
                }
                if (together && merged[^1].Original.Length > 0 && merged[^1].Translation == null)
                {
                    merged[^1].Translation = txt;
                    continue;
                }
                if (together && merged[^1].Original.Length == 0) merged.RemoveAt(merged.Count - 1);
                string orig = txt;
                string? trans = null;
                int slash = txt.IndexOf(" // ", StringComparison.Ordinal); // "original // translation" on one line
                if (slash > 0) { orig = txt[..slash].Trim(); trans = txt[(slash + 4)..].Trim(); }
                merged.Add(new LyricLineItem { Time = t, IsSynced = true, Original = orig, Translation = trans });
            }
            return new ParsedLyrics(merged, merged.Count > 0);
        }

        var plain = plainLines
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Select(l => new LyricLineItem { Time = 0, IsSynced = false, Original = l.Trim() })
            .ToList();
        return new ParsedLyrics(plain, false);
    }

    public static int ActiveIndexAt(IReadOnlyList<LyricLineItem> lines, double timeSeconds)
    {
        if (lines.Count == 0 || !lines[0].IsSynced) return -1;
        int lo = 0, hi = lines.Count - 1, ans = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (lines[mid].Time <= timeSeconds + 0.12) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return ans;
    }

    /// <summary>LRCLIB, or a stand-in during tests (which never go online).</summary>
    internal static Func<string, string, double, CancellationToken, Task<string?>>? TestLookup;
    /// <summary>The translators, or a stand-in during tests.</summary>
    internal static Func<IReadOnlyList<string>, CancellationToken, Task<string?[]>>? TestTranslate;

    /// <summary>Lyrics on this PC: added by the user, beside the song, inside its tags, or found online earlier.</summary>
    public static async Task<ParsedLyrics?> FindLocalAsync(string source, CancellationToken ct)
    {
        return await Task.Run(() =>
        {
            bool local = !source.Contains("://", StringComparison.Ordinal);
            var places = new List<Func<string?>> { () => Stored(OwnFile(source)) };
            if (local)
            {
                places.Add(() => Path.ChangeExtension(source, ".lrc") is var beside && File.Exists(beside) && new FileInfo(beside).Length < MaxFile ? SubtitleParser.ReadText(beside) : null);
                places.Add(() => File.Exists(source) ? MusicTagReader.ReadLyrics(source) : null);
            }
            places.Add(() => Stored(FoundFile(source)));
            foreach (var place in places)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    if (place() is { } text && ParseLrc(text) is { Lines.Count: > 0 } parsed) return parsed;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException or ArgumentException) { Log.Info("lyrics: one place unreadable, " + ex.GetType().Name); }
            }
            return null;
        }, ct);
    }

    /// <summary>
    /// Asks LRCLIB. Sends the song's title and artist, so only with the user's permission (<see cref="AppSettings.OnlineLyrics"/>).
    /// </summary>
    public static async Task<ParsedLyrics?> FindOnlineAsync(string source, string title, string? artist, double duration, CancellationToken ct)
    {
        if (!SettingsService.Current.OnlineLyrics || MainWindow.IsTestMode && TestLookup == null) return null;
        var (name, singer) = Query(title, artist);
        if (name.Length < 2) return null;
        var text = await (TestLookup ?? FetchLrclibAsync)(name, singer, duration, ct);
        if (string.IsNullOrWhiteSpace(text) || ParseLrc(text) is not { Lines.Count: > 0 } parsed) return null;
        try { PrivateStore.Write(FoundFile(source), text); }
        catch (Exception ex) { Log.Info("lyrics not kept: " + ex.GetType().Name); }
        return parsed;
    }

    private const int MaxFile = 2_000_000;

    // the user's own choice belongs to the data, not to the cache that can be emptied
    private static string OwnFile(string source) => Path.Combine(AppPaths.LyricsDir, CacheKey(source) + ".lrc");
    private static string FoundFile(string source) => Path.Combine(AppPaths.LyricsCacheDir, CacheKey(source) + ".lrc");
    private static string? Stored(string file) => File.Exists(file) ? PrivateStore.Read(file) : null;

    public static bool HasOwn(string source) => File.Exists(OwnFile(source));

    /// <summary>Reads a lyrics file the user chose and keeps a copy for this song. Null when it has no lyrics.</summary>
    public static ParsedLyrics? Import(string source, string file)
    {
        if (new FileInfo(file).Length > MaxFile) return null;
        var text = SubtitleParser.ReadText(file);
        if (ParseLrc(text) is not { Lines.Count: > 0 } parsed) return null;
        PrivateStore.Write(OwnFile(source), text);
        return parsed;
    }

    /// <summary>Forgets the text the user added; the song's own lyrics count again.</summary>
    public static void RemoveOwn(string source) => File.Delete(OwnFile(source));

    /// <summary>
    /// Fills in the translation of each line: from this PC, and for new lines from the translators. That sends the lyrics out,
    /// so only with the user's permission (<see cref="AppSettings.TranslateLyrics"/>).
    /// </summary>
    public static async Task TranslateAsync(IReadOnlyList<LyricLineItem> lines, string title, CancellationToken ct)
    {
        if (lines.Count == 0 || !SettingsService.Current.TranslateLyrics) return;
        var target = TargetLanguage.Current;
        var todo = lines
            .Where(l => string.IsNullOrWhiteSpace(l.Translation) && NeedsTranslation(l.Original, target.Code))
            .ToList();
        if (todo.Count == 0) return;

        var cacheFile = Path.Combine(AppPaths.LyricsCacheDir,
            "tr-" + target.Code + "-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", lines.Select(l => l.Original)))))[..24] + ".json");

        Dictionary<string, string>? map = null;
        if (File.Exists(cacheFile))
        {
            try { map = PrivateStore.ReadJson<Dictionary<string, string>>(cacheFile); } catch { }
        }
        map ??= new Dictionary<string, string>(StringComparer.Ordinal);

        var missing = new List<string>();
        foreach (var l in todo)
        {
            if (map.TryGetValue(l.Original, out var cached) && !string.IsNullOrWhiteSpace(cached)) l.Translation = cached;
            else if (!missing.Contains(l.Original, StringComparer.Ordinal)) missing.Add(l.Original);
        }
        if (missing.Count == 0 || MainWindow.IsTestMode && TestTranslate == null) return;

        // 25 lines at a time: the AI translator when the user has set one up, otherwise Google Translate
        const int batchSize = 25;
        bool added = false;
        try
        {
            for (int i = 0; i < missing.Count; i += batchSize)
            {
                ct.ThrowIfCancellationRequested();
                var batch = missing.Skip(i).Take(batchSize).ToList();
                string?[]? result = null;
                if (TestTranslate != null) result = await TestTranslate(batch, ct);
                else if (GeminiTranslator.HasTextEngine && !GeminiTranslator.TextBlocked)
                {
                    try
                    {
                        var ctx = new TranslationContext { Target = target, Title = title, Topic = "song lyrics", Style = "literary" };
                        result = await GeminiTranslator.TranslateAsync(batch, ctx, ct);
                    }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { Log.Info("lyrics: AI translation failed, " + ex.GetType().Name); }
                }
                if (TestTranslate == null && (result == null || result.All(string.IsNullOrWhiteSpace)))
                    result = (await GoogleTranslator.TranslateAsync(batch, "auto", target.Google, ct)).Cast<string?>().ToArray();

                for (int j = 0; result != null && j < batch.Count && j < result.Length; j++)
                {
                    var tr = result[j]?.Trim();
                    if (string.IsNullOrWhiteSpace(tr)) continue;
                    map[batch[j]] = tr;
                    added = true;
                    foreach (var item in todo.Where(x => x.Original == batch[j])) item.Translation = tr;
                }
            }
        }
        finally
        {
            // also after a break in the connection: the lines that did arrive are not asked for again
            if (added)
                try { PrivateStore.Write(cacheFile, JsonSerializer.Serialize(map)); }
                catch (Exception ex) { Log.Info("lyrics translation not kept: " + ex.GetType().Name); }
        }
    }

    private static bool NeedsTranslation(string line, string targetCode)
    {
        if (string.IsNullOrWhiteSpace(line)) return false;
        bool hasLetters = line.Any(char.IsLetter);
        if (!hasLetters) return false;
        if (targetCode == "fa")
        {
            int persian = line.Count(c => c is >= '\u0600' and <= '\u06FF');
            int latin = line.Count(c => (c is >= 'A' and <= 'Z') || (c is >= 'a' and <= 'z'));
            return persian <= latin;
        }
        return true;
    }

    private static async Task<string?> FetchLrclibAsync(string title, string artist, double duration, CancellationToken ct)
    {
        var q = artist.Length > 0
            ? $"https://lrclib.net/api/search?track_name={Uri.EscapeDataString(title)}&artist_name={Uri.EscapeDataString(artist)}"
            : $"https://lrclib.net/api/search?q={Uri.EscapeDataString(title)}";
        using var res = await Net.Client.GetAsync(q, ct);
        res.EnsureSuccessStatusCode();
        return Best(await res.Content.ReadAsStringAsync(ct), duration);
    }

    /// <summary>The answer that fits this recording: timed lyrics of the same length first, else plain ones. Another version's times would run ahead or behind.</summary>
    internal static string? Best(string json, double duration)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        string? synced = null, plain = null;
        double syncedOff = 3.01, plainOff = 30;
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            string? Text(string name) => el.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { } t && !string.IsNullOrWhiteSpace(t) ? t : null;
            double length = el.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetDouble() : 0;
            double off = duration > 0 && length > 0 ? Math.Abs(duration - length) : 3; // unknown length: only when nothing better is there
            if (off < syncedOff && Text("syncedLyrics") is { } s) { syncedOff = off; synced = s; }
            if (off < plainOff && Text("plainLyrics") is { } p) { plainOff = off; plain = p; }
        }
        return synced ?? plain;
    }

    private static string CacheKey(string source) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(BookmarkService.NormalizeKey(source))))[..24];

    /// <summary>What to look for: "03. Singer - Song (Official Video)" without tags is a singer and a song.</summary>
    internal static (string Title, string Artist) Query(string title, string? artist)
    {
        title = CleanQuery(title);
        artist = CleanQuery(artist ?? "");
        if (artist.Length == 0 && title.IndexOf(" - ", StringComparison.Ordinal) is > 0 and var dash)
            (artist, title) = (title[..dash].Trim(), title[(dash + 3)..].Trim());
        return (title, artist);
    }

    private static string CleanQuery(string s)
    {
        s = Regex.Replace(s, @"^\s*\d{1,3}[\s.\-_]+", "");
        s = Regex.Replace(s, @"\s*[\(\[](?:Official|Audio|Video|Lyrics?|HD|HQ|4K|Remaster)[^)\]]*[\)\]]", "", RegexOptions.IgnoreCase);
        return s.Trim();
    }
}
