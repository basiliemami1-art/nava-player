using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;

namespace NavaPlayer.Services;

public sealed class CaptionInfo
{
    public string Lang { get; init; } = "";
    public string Name { get; init; } = "";
    public string Url { get; init; } = "";
    public string Ext { get; init; } = "";
    public bool IsAuto { get; init; }
    /// <summary>An auto-caption in the video's own spoken language (not a machine translation).</summary>
    public bool IsOriginal { get; init; }
}

public sealed class ChapterInfo
{
    public double Start { get; init; }
    public string Title { get; init; } = "";
}

/// <summary>YouTube storyboard: JPEG sprite sheets of Rows×Columns thumbnails used for seek previews.</summary>
public sealed class StoryboardInfo
{
    public int Width { get; init; }
    public int Height { get; init; }
    public int Rows { get; init; }
    public int Columns { get; init; }
    /// <summary>Thumbnails per second of video.</summary>
    public double Fps { get; init; }
    public List<(string Url, double Duration)> Fragments { get; init; } = new();
}

public sealed class ResolvedMedia
{
    public long HttpChunkSize { get; init; }
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Uploader { get; init; }
    public double Duration { get; init; }
    public string? Thumbnail { get; init; }
    public string WebpageUrl { get; init; } = "";
    public string Extractor { get; init; } = "";
    public bool IsLive { get; init; }
    /// <summary>What is playing now — changed when the viewer picks another quality or audio language.</summary>
    public string VideoUrl { get; set; } = "";
    public string? AudioUrl { get; set; }
    public string? VideoFormatId { get; set; }
    public string? AudioFormatId { get; set; }
    /// <summary>Height/HDR/language of what is playing (to mark it in the menus when its exact format isn't a listed choice).</summary>
    public int PlayingHeight { get; set; }
    public bool PlayingHdr { get; set; }
    public string? PlayingLanguage { get; set; }
    /// <summary>Picture streams to choose from: one per height (plus HDR where offered), lowest first.</summary>
    public List<StreamChoice> VideoChoices { get; init; } = new();
    /// <summary>Sound tracks by language (YouTube's dubbed versions), original first.</summary>
    public List<StreamChoice> AudioChoices { get; init; } = new();
    public string? FormatLabel { get; init; }
    public Dictionary<string, string> Headers { get; init; } = new();
    public List<int> Heights { get; init; } = new();
    public List<CaptionInfo> Captions { get; init; } = new();
    public List<ChapterInfo> Chapters { get; init; } = new();
    public StoryboardInfo? Storyboard { get; init; }
    public string? OriginalLanguage { get; init; }
}

/// <summary>One selectable stream of a resolved video (a picture quality or an audio language).</summary>
public sealed class StreamChoice
{
    public string FormatId { get; init; } = "";
    public string Url { get; init; } = "";
    public int Height { get; init; }
    public double Fps { get; init; }
    public bool Hdr { get; init; }
    /// <summary>YouTube's "Premium" high-bitrate version of a height (about 2–3× the data of the regular one).</summary>
    public bool Premium { get; init; }
    public string Codec { get; init; } = "";
    /// <summary>Picture and sound in one stream (live HLS, progressive files): switched by reopening.</summary>
    public bool HasAudio { get; init; }
    /// <summary>Total bitrate in kbit/s (0 when the site does not say).</summary>
    public double Kbps { get; init; }
    public string? Language { get; init; }
    /// <summary>The site's own name for the language ("English (US)").</summary>
    public string? LanguageName { get; init; }
    public bool IsOriginal { get; init; }
}

/// <summary>A YouTube search hit (flat: no stream URLs yet).</summary>
public sealed class SearchResult
{
    public string Id { get; init; } = "";
    public string Url { get; init; } = "";
    public string Title { get; init; } = "";
    public string? Channel { get; init; }
    public double Duration { get; init; }
    public long Views { get; init; }
    public bool IsLive { get; init; }
}

public sealed class PlaylistEntry
{
    public string Title { get; init; } = "";
    public string Url { get; init; } = "";
    public double Duration { get; init; }
}

public sealed class YtDlpException : Exception
{
    public YtDlpException(string message) : base(message) { }
}

public static class YtDlpService
{
    private static readonly SemaphoreSlim UpdateGate = new(1, 1);

    public static string ExePath => Path.Combine(AppPaths.ToolsDir, "yt-dlp.exe");


    public static bool IsAvailable => File.Exists(ExePath);

    /// <summary>Copies the bundled yt-dlp into the writable tools folder (so it can self-update).</summary>
    public static void EnsureInstalled()
    {
        try
        {
            var bundled = Path.Combine(AppPaths.AppDir, "tools", "yt-dlp.exe");
            if (!File.Exists(bundled)) return;
            if (!File.Exists(ExePath) || File.GetLastWriteTimeUtc(bundled) > File.GetLastWriteTimeUtc(ExePath).AddDays(1))
                File.Copy(bundled, ExePath, true);
        }
        catch (Exception ex) { Log.Error("yt-dlp install failed", ex); }
    }

    public static async Task<string> VersionAsync()
    {
        if (!IsAvailable) return "";
        var r = await RunAsync(new[] { "--version" }, TimeSpan.FromSeconds(20), CancellationToken.None);
        return r.Output.Trim();
    }

    /// <summary>Runs "yt-dlp -U" at most every few days (YouTube changes often).</summary>
    public static async Task<string> UpdateAsync(bool force = false)
    {
        if (!IsAvailable) return "";
        var s = SettingsService.Current;
        if (!force && (!s.AutoUpdateYtDlp || DateTime.UtcNow - s.LastYtDlpUpdate < TimeSpan.FromDays(3))) return "";
        if (!await UpdateGate.WaitAsync(0)) return "";
        try
        {
            var r = await RunAsync(new[] { "-U" }, TimeSpan.FromMinutes(3), CancellationToken.None, withNetworkArgs: true);
            s.LastYtDlpUpdate = DateTime.UtcNow;
            SettingsService.Save(notify: false);
            Log.Info("yt-dlp update: " + r.Output.Trim().Replace('\n', ' '));
            return r.Output.Trim();
        }
        catch (Exception ex)
        {
            Log.Warn("yt-dlp update failed: " + ex.Message);
            return ex.Message;
        }
        finally { UpdateGate.Release(); }
    }

    /// <param name="avoidAv1">Pick VP9/H.264 pictures (AV1 stuttered or broke on this video).</param>
    public static async Task<ResolvedMedia> ResolveAsync(string url, int maxHeight, CancellationToken ct, bool avoidAv1 = false)
    {
        EnsureAvailable();
        var v = NoSr + (avoidAv1 ? "[vcodec!^=av01]" : "");
        var fmt = maxHeight > 0
            ? $"bv*[height<={maxHeight}]{v}+ba/b[height<={maxHeight}]/bv*{v}+ba/b"
            : $"bv*{v}+ba/b";
        bool youTube = YouTubeUrl.IsYouTube(url);
        var args = new List<string> { "-J", "--no-playlist", "-f", fmt };
        // YouTube now gives its default clients (tv, visionos) only the 360p file with sound on many videos; asked
        // as Safari too, the same request lists every picture stream (up to 4K) and the choice is the viewer's again
        if (youTube) args.AddRange(new[] { "--extractor-args", "youtube:player_client=default,web_safari" });
        var r = await RunAsync(args.Append(url).ToArray(), TimeSpan.FromSeconds(90), ct, withNetworkArgs: true, withCookies: youTube);
        if (r.ExitCode != 0 || !r.Output.TrimStart().StartsWith("{"))
            throw new YtDlpException(FriendlyError(r.Error));
        var media = Parse(r.Output, avoidAv1);
        if (youTube && MaxHeight(media) is > 0 and <= 360 && maxHeight is 0 or > 360)
        {
            // still only the small file: other clients once more before settling for it
            Log.Warn($"youtube: only {MaxHeight(media)}p offered, asking other clients");
            args[^1] = "youtube:player_client=web_safari,mweb,web_embedded,tv";
            var again = await RunAsync(args.Append(url).ToArray(), TimeSpan.FromSeconds(90), ct, withNetworkArgs: true, withCookies: true);
            if (again.ExitCode == 0 && again.Output.TrimStart().StartsWith("{") && Parse(again.Output, avoidAv1) is { } better && MaxHeight(better) > MaxHeight(media))
                media = better;
        }
        Log.Info($"resolve: playing {media.PlayingHeight}p ({media.VideoFormatId ?? "?"}), offered {string.Join("/", media.VideoChoices.Select(c => c.Height).Distinct().OrderByDescending(h => h))}");
        return media;
    }

    private static int MaxHeight(ResolvedMedia m) => m.VideoChoices.Count > 0 ? m.VideoChoices.Max(c => c.Height) : m.PlayingHeight;

    public static async Task<List<PlaylistEntry>> PlaylistAsync(string url, CancellationToken ct)
    {
        EnsureAvailable();
        var r = await RunAsync(new[] { "-J", "--flat-playlist", url }, TimeSpan.FromSeconds(120), ct, withNetworkArgs: true, withCookies: YouTubeUrl.IsYouTube(url));
        if (r.ExitCode != 0 || !r.Output.TrimStart().StartsWith("{"))
            throw new YtDlpException(FriendlyError(r.Error));
        using var doc = JsonDocument.Parse(r.Output);
        var list = new List<PlaylistEntry>();
        if (doc.RootElement.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
        {
            foreach (var e in entries.EnumerateArray())
            {
                var u = Str(e, "url") ?? Str(e, "webpage_url");
                if (u == null) continue;
                if (!u.StartsWith("http") && Str(e, "ie_key") == "Youtube") u = "https://www.youtube.com/watch?v=" + u;
                list.Add(new PlaylistEntry { Title = Str(e, "title") ?? u, Url = u, Duration = Num(e, "duration") });
            }
        }
        return list;
    }

    /// <summary>YouTube search ("ytsearch"): titles, channels and lengths only, which takes about two seconds.</summary>
    public static async Task<List<SearchResult>> SearchAsync(string query, int count, CancellationToken ct)
    {
        EnsureAvailable();
        query = query.Replace('\n', ' ').Replace('\r', ' ').Trim();
        var r = await RunAsync(new[] { "-J", "--flat-playlist", $"ytsearch{Math.Clamp(count, 1, 50)}:{query}" }, TimeSpan.FromSeconds(45), ct, withNetworkArgs: true);
        if (r.ExitCode != 0 || !r.Output.TrimStart().StartsWith("{"))
            throw new YtDlpException(FriendlyError(r.Error));
        using var doc = JsonDocument.Parse(r.Output);
        var list = new List<SearchResult>();
        if (doc.RootElement.TryGetProperty("entries", out var entries) && entries.ValueKind == JsonValueKind.Array)
            foreach (var e in entries.EnumerateArray())
            {
                var id = Str(e, "id");
                if (id == null || YouTubeUrl.VideoId("https://www.youtube.com/watch?v=" + id) != id) continue;
                list.Add(new SearchResult
                {
                    Id = id,
                    Url = "https://www.youtube.com/watch?v=" + id,
                    Title = Str(e, "title") ?? id,
                    Channel = Str(e, "channel") ?? Str(e, "uploader"),
                    Duration = Num(e, "duration"),
                    Views = (long)Num(e, "view_count"),
                    IsLive = Str(e, "live_status") == "is_live",
                });
            }
        return list;
    }

    /// <summary>Downloads a caption file through yt-dlp itself (handles tokens the plain URL may need).</summary>
    public static async Task<string?> DownloadCaptionAsync(string url, string lang, bool auto, CancellationToken ct)
    {
        EnsureAvailable();
        var dir = Path.Combine(AppPaths.CacheDir, "captions", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var args = new List<string>
        {
            "--skip-download", "--no-playlist", auto ? "--write-auto-subs" : "--write-subs",
            "--sub-langs", lang, "--sub-format", "json3/vtt/srt/best",
            "-o", Path.Combine(dir, "cap.%(ext)s"), url,
        };
        var r = await RunAsync(args.ToArray(), TimeSpan.FromSeconds(90), ct, withNetworkArgs: true, withCookies: YouTubeUrl.IsYouTube(url));
        var file = Directory.EnumerateFiles(dir).FirstOrDefault(f => !f.EndsWith(".part"));
        if (file == null) Log.Warn("caption download produced no file: " + r.Error);
        return file;
    }

    private static void EnsureAvailable()
    {
        if (!IsAvailable) EnsureInstalled();
        if (!IsAvailable) throw new YtDlpException(L.T("ابزار yt-dlp پیدا نشد. از تنظیمات ← شبکه آن را نصب کنید.", "The yt-dlp tool wasn't found. Install it from Settings → Network."));
    }

    // ----------------------------------------------------------------- parsing

    private static ResolvedMedia Parse(string json, bool avoidAv1 = false)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        string videoUrl = "", label = "";
        string? audioUrl = null, videoId = null, audioId = null, playingLang = null;
        int playingHeight = 0;
        bool playingHdr = false;
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void NotePicture(JsonElement f)
        {
            playingHeight = (int)Num(f, "height");
            playingHdr = Str(f, "dynamic_range") is { } dr && dr != "SDR";
        }

        if (root.TryGetProperty("requested_formats", out var rf) && rf.ValueKind == JsonValueKind.Array && rf.GetArrayLength() > 0)
        {
            foreach (var f in rf.EnumerateArray())
            {
                var u = Str(f, "url") ?? "";
                var hasVideo = Str(f, "vcodec") is { } vc && vc != "none";
                if (hasVideo && videoUrl.Length == 0) { videoUrl = u; videoId = Str(f, "format_id"); label = FormatLabel(f); ReadHeaders(f, headers); NotePicture(f); }
                else if (!hasVideo && audioUrl == null) { audioUrl = u; audioId = Str(f, "format_id"); playingLang = Str(f, "language"); }
                else if (videoUrl.Length == 0) { videoUrl = u; videoId = Str(f, "format_id"); NotePicture(f); }
            }
            if (videoUrl.Length == 0 && audioUrl != null) { videoUrl = audioUrl; videoId = audioId; audioUrl = null; audioId = null; }
        }
        else
        {
            videoUrl = Str(root, "url") ?? "";
            videoId = Str(root, "format_id");
            label = FormatLabel(root);
            ReadHeaders(root, headers);
            NotePicture(root);
            playingLang = Str(root, "language");
        }
        if (headers.Count == 0) ReadHeaders(root, headers);
        if (videoUrl.Length == 0) throw new YtDlpException(L.T("لینک قابل پخشی در این صفحه پیدا نشد.", "No playable link was found on this page."));

        var heights = new SortedSet<int>();
        StoryboardInfo? storyboard = null;
        if (root.TryGetProperty("formats", out var formats) && formats.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in formats.EnumerateArray())
            {
                if (Str(f, "format_note") == "storyboard" || (Str(f, "format_id") ?? "").StartsWith("sb"))
                {
                    var sb = ReadStoryboard(f);
                    if (sb != null && (storyboard == null || sb.Width > storyboard.Width)) storyboard = sb;
                    continue;
                }
                if (Str(f, "vcodec") is { } vc && vc != "none" && f.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number
                    && !(Str(f, "format_id") ?? "").Contains("-sr"))
                    heights.Add(h.GetInt32());
            }
        }

        var (videoChoices, audioChoices) = ReadChoices(root, avoidAv1);

        var originalLang = Str(root, "language");
        var captions = new List<CaptionInfo>();
        ReadCaptions(root, "subtitles", false, originalLang, captions);
        ReadCaptions(root, "automatic_captions", true, originalLang, captions);

        var chapters = new List<ChapterInfo>();
        if (root.TryGetProperty("chapters", out var ch) && ch.ValueKind == JsonValueKind.Array)
            foreach (var c in ch.EnumerateArray())
                chapters.Add(new ChapterInfo { Start = Num(c, "start_time"), Title = Str(c, "title") ?? "" });

        return new ResolvedMedia
        {
            HttpChunkSize = root.TryGetProperty("requested_formats", out var requestedChunks)
                ? requestedChunks.EnumerateArray().Select(f => f.TryGetProperty("downloader_options", out var options)
                    ? (long)Num(options, "http_chunk_size") : 0).Where(n => n > 0).DefaultIfEmpty(10 * 1024 * 1024).Min()
                : 10 * 1024 * 1024,
            Id = Str(root, "id") ?? "",
            Title = Str(root, "title") ?? Str(root, "fulltitle") ?? "",
            Uploader = Str(root, "uploader") ?? Str(root, "channel"),
            Duration = Num(root, "duration"),
            Thumbnail = Str(root, "thumbnail"),
            WebpageUrl = Str(root, "webpage_url") ?? "",
            Extractor = Str(root, "extractor_key") ?? Str(root, "extractor") ?? "",
            IsLive = root.TryGetProperty("is_live", out var live) && live.ValueKind == JsonValueKind.True,
            VideoUrl = videoUrl,
            AudioUrl = audioUrl,
            VideoFormatId = videoId,
            AudioFormatId = audioId,
            PlayingHeight = playingHeight,
            PlayingHdr = playingHdr,
            PlayingLanguage = playingLang,
            VideoChoices = videoChoices,
            AudioChoices = audioChoices,
            FormatLabel = label,
            Headers = headers,
            Heights = heights.Reverse().ToList(),
            Captions = captions,
            Chapters = chapters,
            Storyboard = storyboard,
            OriginalLanguage = originalLang,
        };
    }

    /// <summary>
    /// YouTube's "-sr" formats are server-side AI upscales (a 720p original offered as 1080p). They are
    /// not the real picture and their streams answer 403 to external players, so they are never picked.
    /// </summary>
    private const string NoSr = "[format_id!*=-sr]";

    /// <summary>
    /// The streams a viewer can switch between. yt-dlp lists formats worst to best by its own ranking
    /// (codec support, bitrate, "Premium"…), so the last one of each group is the one to offer:
    /// pictures grouped by height and HDR, sound grouped by language.
    /// </summary>
    private static (List<StreamChoice> Video, List<StreamChoice> Audio) ReadChoices(JsonElement root, bool avoidAv1 = false)
    {
        var video = new Dictionary<(int, bool, bool), StreamChoice>();
        var audio = new Dictionary<string, StreamChoice>();
        if (!root.TryGetProperty("formats", out var formats) || formats.ValueKind != JsonValueKind.Array) return (new(), new());

        foreach (var f in formats.EnumerateArray())
        {
            var id = Str(f, "format_id") ?? "";
            var url = Str(f, "url");
            if (url == null || id.Contains("-sr") || id.StartsWith("sb") || Str(f, "format_note") == "storyboard") continue;
            if (f.TryGetProperty("has_drm", out var drm) && drm.ValueKind == JsonValueKind.True) continue;
            var vcodec = Str(f, "vcodec");
            var acodec = Str(f, "acodec");
            bool hasVideo = vcodec is not (null or "none");
            bool hasAudio = acodec is not (null or "none");
            if (hasVideo && avoidAv1 && vcodec!.StartsWith("av01", StringComparison.Ordinal)) continue;
            double kbps = Num(f, "tbr") is > 0 and var t ? t : Num(f, "vbr") + Num(f, "abr");

            if (hasVideo)
            {
                int height = (int)Num(f, "height");
                if (height <= 0) continue;
                bool hdr = Str(f, "dynamic_range") is { } dr && dr != "SDR";
                bool premium = (Str(f, "format_note") ?? "").Contains("Premium", StringComparison.OrdinalIgnoreCase);
                var choice = new StreamChoice
                {
                    FormatId = id, Url = url, Height = height, Fps = Num(f, "fps"), Hdr = hdr, Premium = premium, HasAudio = hasAudio, Kbps = kbps,
                    Codec = (vcodec ?? "").Split('.')[0].Replace("avc1", "H.264").Replace("av01", "AV1").Replace("vp09", "VP9").Replace("vp9", "VP9"),
                };
                // separate picture streams (DASH) are preferred over combined ones of the same height
                if (!video.TryGetValue((height, hdr, premium), out var had) || !choice.HasAudio || had.HasAudio)
                    video[(height, hdr, premium)] = choice;
            }
            else if (hasAudio)
            {
                var lang = Str(f, "language") ?? "";
                var note = Str(f, "format_note") ?? "";
                bool original = Num(f, "language_preference") >= 10 || note.Contains("original", StringComparison.OrdinalIgnoreCase);
                var name = note.Split(',')[0].Replace("original", "").Replace("(default)", "").Trim();
                audio[lang] = new StreamChoice
                {
                    FormatId = id, Url = url, Kbps = kbps, Language = lang.Length > 0 ? lang : null, IsOriginal = original, HasAudio = true,
                    LanguageName = name.Length > 0 && !name.Equals("low", StringComparison.OrdinalIgnoreCase) && !name.Equals("medium", StringComparison.OrdinalIgnoreCase) ? name : null,
                };
            }
        }
        var videoList = video.Values.OrderBy(v => v.Height).ThenBy(v => v.Hdr).ThenBy(v => v.Premium).ToList();
        // kept even with one language: a combined stream switched to a picture-only one needs a sound track
        var audioList = audio.Values.OrderByDescending(a => a.IsOriginal).ThenBy(a => a.Language).ToList();
        return (videoList, audioList);
    }

    private static StoryboardInfo? ReadStoryboard(JsonElement f)
    {
        int I(string n) => f.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? (int)v.GetDouble() : 0;
        if (!f.TryGetProperty("fragments", out var frags) || frags.ValueKind != JsonValueKind.Array) return null;
        var list = new List<(string, double)>();
        foreach (var fr in frags.EnumerateArray())
            if (Str(fr, "url") is { } u) list.Add((u, Num(fr, "duration")));
        int rows = I("rows"), cols = I("columns"), w = I("width"), h = I("height");
        if (list.Count == 0 || rows <= 0 || cols <= 0 || w <= 0 || h <= 0) return null;
        return new StoryboardInfo { Width = w, Height = h, Rows = rows, Columns = cols, Fps = Num(f, "fps"), Fragments = list };
    }

    private static void ReadCaptions(JsonElement root, string prop, bool auto, string? originalLang, List<CaptionInfo> into)
    {
        if (!root.TryGetProperty(prop, out var subs) || subs.ValueKind != JsonValueKind.Object) return;
        foreach (var lang in subs.EnumerateObject())
        {
            if (lang.Name == "live_chat" || lang.Value.ValueKind != JsonValueKind.Array) continue;
            JsonElement? best = null;
            int bestRank = int.MaxValue;
            foreach (var f in lang.Value.EnumerateArray())
            {
                var ext = Str(f, "ext") ?? "";
                int rank = ext switch { "json3" => 0, "srv3" => 1, "vtt" => 2, "srt" => 3, "ttml" => 4, _ => 9 };
                if (rank < bestRank) { bestRank = rank; best = f; }
            }
            if (best is not { } b || Str(b, "url") is not { } url) continue;
            var name = Str(b, "name") ?? lang.Name;
            // yt-dlp marks the spoken-language ASR track with "-orig" or matches the video language
            bool original = auto && (lang.Name.EndsWith("-orig") || (originalLang != null && lang.Name == originalLang));
            into.Add(new CaptionInfo { Lang = lang.Name, Name = name, Url = url, Ext = Str(b, "ext") ?? "", IsAuto = auto, IsOriginal = original });
        }
    }

    private static void ReadHeaders(JsonElement e, Dictionary<string, string> into)
    {
        if (!e.TryGetProperty("http_headers", out var h) || h.ValueKind != JsonValueKind.Object) return;
        foreach (var p in h.EnumerateObject())
            if (p.Value.ValueKind == JsonValueKind.String) into[p.Name] = p.Value.GetString()!;
    }

    private static string FormatLabel(JsonElement f)
    {
        var parts = new List<string>();
        if (f.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number) parts.Add(h.GetInt32() + "p");
        if (f.TryGetProperty("fps", out var fps) && fps.ValueKind == JsonValueKind.Number && fps.GetDouble() > 30) parts.Add(Math.Round(fps.GetDouble()) + "fps");
        var vc = Str(f, "vcodec");
        if (vc != null && vc != "none") parts.Add(vc.Split('.')[0].Replace("avc1", "H.264").Replace("av01", "AV1").Replace("vp09", "VP9").Replace("hev1", "HEVC").Replace("hvc1", "HEVC"));
        return string.Join(L.Sep, parts);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double Num(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    internal static string FriendlyError(string stderr)
    {
        var line = stderr.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith("ERROR", StringComparison.OrdinalIgnoreCase))
                   ?? stderr.Trim().Split('\n').LastOrDefault()?.Trim() ?? "";
        if (line.Contains("Sign in to confirm", StringComparison.OrdinalIgnoreCase))
            return L.T("یوتیوب تأیید ورود خواست. یک بار در بخش یوتیوب وارد حساب خود شوید و دوباره امتحان کنید.", "YouTube asked to confirm the sign-in. Sign in to your account once in the YouTube section and try again.");
        if (line.Contains("Private video", StringComparison.OrdinalIgnoreCase))
            return L.T("این ویدیو خصوصی است.", "This video is private.");
        if (line.Contains("Unsupported URL", StringComparison.OrdinalIgnoreCase))
            return L.T("این لینک پشتیبانی نمی‌شود.", "This link isn't supported.");
        if (line.Contains("Unable to download", StringComparison.OrdinalIgnoreCase) || line.Contains("timed out", StringComparison.OrdinalIgnoreCase) || line.Contains("getaddrinfo", StringComparison.OrdinalIgnoreCase))
            return L.T("اتصال به سرور برقرار نشد (اینترنت یا فیلترشکن را بررسی کنید).", "Couldn't connect to the server (check the internet or your VPN).");
        if (line.Contains("age", StringComparison.OrdinalIgnoreCase) && line.Contains("confirm", StringComparison.OrdinalIgnoreCase))
            return L.T("این ویدیو محدودیت سنی دارد؛ ابتدا در بخش یوتیوب وارد حساب شوید.", "This video is age-restricted; sign in to your account in the YouTube section first.");
        return line.Length > 0 ? line.Replace("ERROR:", "").Trim() : L.T("دریافت اطلاعات لینک ممکن نشد.", "The link's details couldn't be fetched.");
    }

    // ----------------------------------------------------------------- process

    private sealed record RunResult(int ExitCode, string Output, string Error);

    /// <summary>yt-dlp process with our standard options (UTF-8, proxy, JavaScript runtime, cookies).</summary>
    internal static ProcessStartInfo CreateStartInfo(IEnumerable<string> args, bool withNetworkArgs, bool withCookies, out YouTubeCookies.Lease? cookies)
    {
        var psi = new ProcessStartInfo(ExePath)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppPaths.ToolsDir,
        };
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PATH"] = SafePath.Value;
        psi.ArgumentList.Add("--ignore-config");
        psi.ArgumentList.Add("--no-warnings");
        psi.ArgumentList.Add("--encoding");
        psi.ArgumentList.Add("utf-8");
        var options = args.ToArray();
        if (withNetworkArgs)
        {
            // without the option yt-dlp takes the Windows proxy by itself; an empty one means a direct connection
            var page = options.LastOrDefault(a => a.StartsWith("http", StringComparison.OrdinalIgnoreCase)) ?? "https://www.youtube.com/";
            if (Net.ProxyFor(page) is { } proxy) { psi.ArgumentList.Add("--proxy"); psi.ArgumentList.Add(proxy); }
            else if (SettingsService.Current.ProxyMode == "none" || Net.ShouldBypassProxy(page)) { psi.ArgumentList.Add("--proxy"); psi.ArgumentList.Add(""); }
            foreach (var rt in JsRuntimes()) { psi.ArgumentList.Add("--js-runtimes"); psi.ArgumentList.Add(rt); }
        }
        cookies = withCookies ? YouTubeCookies.Attach(psi, options.LastOrDefault()) : null;
        for (int i = 0; i < options.Length; i++)
        {
            if (i == options.Length - 1 && options.Length > 1) psi.ArgumentList.Add("--");
            psi.ArgumentList.Add(options[i]);
        }
        return psi;
    }

    /// <summary>
    /// PATH without the folders Windows refuses to traverse. A folder moved elsewhere and left
    /// behind as a link (e.g. LM Studio's <c>.lmstudio/bin</c>) is an "untrusted mount point" under
    /// Windows 11's redirection guard: Python's os.stat on it raises WinError 448 and yt-dlp aborts
    /// while scanning PATH. yt-dlp gets its tools by explicit path, so dropping them costs nothing.
    /// </summary>
    private static readonly Lazy<string> SafePath = new(() =>
    {
        var kept = new List<string>();
        foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                var dir = new DirectoryInfo(Environment.ExpandEnvironmentVariables(entry));
                if (!dir.Exists) continue;
                bool link = false;
                for (var d = dir; d != null && !link; d = d.Parent) link = d.Attributes.HasFlag(FileAttributes.ReparsePoint);
                if (link) { Log.Info("yt-dlp: leaving linked folder out of PATH: " + entry); continue; }
                if (!kept.Contains(entry, StringComparer.OrdinalIgnoreCase)) kept.Add(entry);
            }
            catch { /* unreadable entry: leave it out */ }
        }
        return string.Join(';', kept);
    });

    private static async Task<RunResult> RunAsync(string[] args, TimeSpan timeout, CancellationToken ct, bool withNetworkArgs = false, bool withCookies = false)
    {
        var psi = CreateStartInfo(args, withNetworkArgs, withCookies, out var cookies);
        using var lease = cookies;
        using var p = new Process { StartInfo = psi };
        var stdout = new StringBuilder();
        var stderr = new StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (stdout) stdout.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (stderr) stderr.AppendLine(e.Data); };
        p.Start();
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await p.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); p.WaitForExit(2000); } catch { /* already gone */ }
            if (ct.IsCancellationRequested) throw;
            throw new YtDlpException(L.T("زمان پاسخ‌گویی تمام شد (اینترنت یا فیلترشکن را بررسی کنید).", "The server took too long to respond (check the internet or your VPN)."));
        }
        p.WaitForExit();
        string o, e2;
        lock (stdout) o = stdout.ToString();
        lock (stderr) e2 = stderr.ToString();
        if (p.ExitCode != 0) Log.Warn($"yt-dlp exit {p.ExitCode}: {e2.Trim()}");
        return new RunResult(p.ExitCode, o, e2);
    }

    /// <summary>
    /// YouTube needs a JavaScript runtime to solve its signature/n challenges (yt-dlp EJS).
    /// yt-dlp ranks them itself (deno › node ≥ 22 › quickjs) and skips versions it can't use, so
    /// every one we can find is offered; the bundled QuickJS-NG guarantees there is at least one.
    /// </summary>
    private static IEnumerable<string> JsRuntimes()
    {
        var deno = Path.Combine(AppPaths.ToolsDir, "deno.exe");
        if (File.Exists(deno)) yield return "deno:" + deno;
        else if (FindOnPath("deno.exe") is { } denoOnPath) yield return "deno:" + denoOnPath;
        var node = FindOnPath("node.exe");
        if (node != null) yield return "node:" + node;
        var qjs = Path.Combine(AppPaths.AppDir, "tools", "qjs.exe");
        if (File.Exists(qjs)) yield return "quickjs:" + qjs;
    }

    private static string? FindOnPath(string exe)
    {
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            try
            {
                var f = Path.Combine(dir.Trim('"'), exe);
                if (File.Exists(f)) return f;
            }
            catch { /* bad PATH entry */ }
        }
        return null;
    }

    public static string? FindFfmpeg()
    {
        var local = Path.Combine(AppPaths.ToolsDir, "ffmpeg.exe");
        if (File.Exists(local)) return local;
        var bundled = Path.Combine(AppPaths.AppDir, "tools", "ffmpeg.exe");
        if (File.Exists(bundled)) return bundled;
        return FindOnPath("ffmpeg.exe");
    }
}
