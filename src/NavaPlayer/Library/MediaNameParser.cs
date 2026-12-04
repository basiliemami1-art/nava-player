using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace NavaPlayer.Library;

/// <summary>What a media file name says about its content.</summary>
public sealed record ParsedName
{
    public string Title { get; init; } = "";
    public int? Year { get; init; }
    public int? Season { get; init; }
    public int? Episode { get; init; }
    public int? EpisodeEnd { get; init; }
    /// <summary>Text between the episode marker and the release tags ("Pilot").</summary>
    public string? EpisodeTitle { get; init; }
    public string? Resolution { get; init; }
    public string? Source { get; init; }
    public bool IsSeries => Episode != null;

    /// <summary>Identity of the movie or show (not the episode): cache and grouping key.</summary>
    public string Key => (IsSeries ? "tv:" : "movie:") + MediaNameParser.Normalize(Title) + (Year is { } y ? ":" + y : "");
}

/// <summary>
/// Scene/streaming style file names → title, year, season/episode. Handles "Show.S01E02.Title.1080p…",
/// "Show 1x02", "Show - Season 1 Episode 2", Persian "فصل ۱ قسمت ۲", anime "[Group] Show - 05 [1080p]",
/// "Movie.Name.2014.2160p.UHD.BluRay.x265-GRP", generic names inside "Show/Season 1/" folders.
/// </summary>
public static class MediaNameParser
{
    private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    /// <summary>Stand-in for a dot that belongs to the title while separators are turned into spaces.</summary>
    private const char KeptDot = (char)0x2024;

    private static readonly Regex SxxEyy = new(@"\bS(?<s>\d{1,2})[ -]?E(?<e>\d{1,3})(?:(?:-?E|-)(?<e2>\d{1,3}))?(?!\d)", Ci);
    private static readonly Regex NxNN = new(@"\b(?<s>\d{1,2})x(?<e>\d{2,3})\b", Ci);
    private static readonly Regex SeasonEpisodeWords = new(@"\bSeason\s?(?<s>\d{1,2})\W{0,3}(?:Episode|Ep|E)\s?(?<e>\d{1,3})\b", Ci);
    private static readonly Regex PersianSE = new(@"فصل\s*(?<s>\d{1,2})\W{0,3}(?:قسمت|اپیزود)\s*(?<e>\d{1,3})", Ci);
    private static readonly Regex EpisodeOnly = new(@"(?:\b(?:Episode|Ep|E)|قسمت|اپیزود)\s?(?<e>\d{1,3})(?!\d)", Ci);
    private static readonly Regex AnimeDash = new(@"^(?<t>.+?)\s-\s(?<e>\d{1,4})(?:v\d)?(?:\s|$)", Ci);
    private static readonly Regex Year = new(@"(?<![\d])(?<y>19[2-9]\d|20[0-4]\d)(?![\d])", Ci);
    private static readonly Regex SeasonFolder = new(@"^(?:season|series|staffel|saison|temporada|s|فصل)\s*(?<s>\d{1,2})\b|^(?:specials?|extras?|featurettes?)$", Ci);

    /// <summary>Tags that never occur in a real title: the title ends at the first one.</summary>
    private static readonly Regex HardTag = new(
        @"\b(?:\d{3,4}[pi]|4k|8k|uhd|hdr10\+?|hdr|dovi|dolby ?vision|10 ?bit|x26[45]|h ?26[45]|hevc|avc|av1|xvid|divx|vp9|" +
        @"blu ?ray|brrip|bdrip|bd ?remux|remux|web ?dl|webrip|web ?rip|hdtv|hdrip|dvdrip|dvd ?scr|hdcam|cam ?rip|telesync|" +
        @"aac ?\d?|e?ac3|ddp? ?\d|dts ?(?:hd|x|ma)?|truehd|atmos|flac|" +
        @"yify|yts|rarbg|galaxyrg|tgx|eztv|ettv|psa|pahe|qxr|tigole|mkvcage|" +
        @"amzn|dsnp|hmax|atvp|pcok|proper|repack|internal|multi ?sub|dual ?audio|hardsub|softsub|" +
        // Persian release sites and dubbing tags ("…Farsi.Dubbed", "…2Dubbed.ZarFilm")
        @"\d?dubbed|farsi|doble|dooble|zarfilm|doostiha|farsihubz|digimoviez|film2movie|avamovie)\b", Ci);

    private static readonly Regex Resolution = new(@"\b(?<r>2160p|4k|uhd|1440p|1080[pi]|720p|576p|480p)\b", Ci);
    private static readonly Regex SourceTag = new(@"\b(?<s>blu ?ray|bd ?remux|remux|web ?dl|webrip|hdtv|dvdrip|hdrip)\b", Ci);
    private static readonly Regex Acronym = new(@"\b(?:[A-Za-z]\.){2,}[A-Za-z]?\b", Ci);
    private static readonly Regex SolarYear = new(@"(?<![\d])(?<y>13[0-9]\d|140\d)(?![\d])", Ci);
    /// <summary>Camera and screen-capture names: personal footage, not a movie or show — don't guess.</summary>
    private static readonly Regex Junk = new(@"^(?:vid|img|mov|mvi|dsc|dji|gopr|pxl|wa|signal|telegram|screen ?recording|screen ?record|recording|capture)(?:[\s_-]*\d+)+$", Ci);
    /// <summary>Placeholder names ("movie.mkv"): the folder says what it is.</summary>
    private static readonly Regex Placeholder = new(@"^(?:video|movie|film|clip|output|untitled|new video|main|feature|فیلم|ویدیو|ویدئو)(?:[\s_-]*\d+)?$", Ci);
    /// <summary>Folder names that say nothing about the content.</summary>
    private static readonly Regex JunkFolder = new(@"^(?:camera|dcim|downloads?|desktop|documents|videos?|movies?|films?|tv|tv ?shows?|series|shows|anime|media|new folder|temp|tmp|telegram desktop|فیلم|فیلم ها|فیلم‌ها|سریال|سریال ها|سریال‌ها|دانلود|دانلودها|ویدیو|ویدئو)(?:\s*\(\d+\))?$", Ci);
    /// <summary>"The Flintstones Series", "Koori Serial": the word says what it is, not what it is called.</summary>
    private static readonly Regex SeriesSuffix = new(@"\s+(?:(?:the\s+)?complete\s+)?(?:tv\s+)?(?:series|serial|سریال)$", Ci);
    /// <summary>A web address or channel handle: an ad the uploader wrote into the file's title tag.</summary>
    private static readonly Regex AdTitle = new(
        @"(?:^|[\s.:@(\[|])(?:www\.)?[a-z0-9-]{2,}\.(?:com|net|org|ir|info|biz|co|me|tv|to|xyz|site|online|cc|top|club|pro|app|io|film|movie|click|link)\b" +
        @"|t\.me/|^\s*@\w|(?:encoded|ripped|uploaded|downloaded|subbed|translated) by|telegram|تلگرام|کانال|دانلود از", Ci);
    private static readonly Regex Generic = new(@"^(?:(?:episode|ep|e|part|chapter|disc|cd|track|قسمت|فصل)\s*)?\d{0,3}$", Ci);

    /// <summary>
    /// A title tag that is really an advertisement ("Doostiha.NET", ".:: ZarFilm.CoM ::.", "@channel"):
    /// the file name says more than it does.
    /// </summary>
    public static bool IsAdTitle(string? title) =>
        !string.IsNullOrWhiteSpace(title) && (AdTitle.IsMatch(title) || !title.Any(char.IsLetter));

    /// <summary>"Season 2", "S02", "فصل ۲", "Specials".</summary>
    public static bool IsSeasonFolder(string folderName) => SeasonFolder.IsMatch(Clean(folderName));

    public static ParsedName? Parse(string path)
    {
        string file, parent = "", grand = "";
        try
        {
            file = Path.GetFileNameWithoutExtension(path);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                parent = Path.GetFileName(dir);
                grand = Path.GetFileName(Path.GetDirectoryName(dir) ?? "") ?? "";
            }
        }
        catch { return null; }

        var p = ParseName(file);
        int? folderSeason = null;
        var sm = SeasonFolder.Match(Clean(parent));
        bool parentIsSeason = sm.Success;
        if (parentIsSeason && sm.Groups["s"].Success) folderSeason = int.Parse(sm.Groups["s"].Value, CultureInfo.InvariantCulture);

        if (p != null && !p.IsSeries && Junk.IsMatch(p.Title)) return null;
        if (p == null || p.Title.Length < 2 || Generic.IsMatch(p.Title) || (!p.IsSeries && Placeholder.IsMatch(p.Title)))
        {
            // "Show (2008)/Season 1/S01E01.mkv", "Movie (2014)/movie.mkv"
            var folder = parentIsSeason ? grand : parent;
            if (JunkFolder.IsMatch(Clean(folder))) return null;
            var f = ParseName(folder);
            if (f == null || f.Title.Length < 2 || Generic.IsMatch(f.Title) || Junk.IsMatch(f.Title) || Placeholder.IsMatch(f.Title)) return null;
            p = p == null ? f : p with { Title = f.Title, Year = p.Year ?? f.Year };
        }
        if (p.IsSeries && p.Season == null) p = p with { Season = folderSeason ?? 1 };
        return p;
    }

    private static ParsedName? ParseName(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = Clean(raw);
        string? res = Resolution.Match(s) is { Success: true } rm ? rm.Groups["r"].Value.ToLowerInvariant() : null;
        string? src = SourceTag.Match(s) is { Success: true } sm2 ? sm2.Groups["s"].Value : null;

        Match m = SxxEyy.Match(s);
        if (!m.Success) m = SeasonEpisodeWords.Match(s);
        if (!m.Success) m = PersianSE.Match(s);
        if (!m.Success) m = NxNN.Match(s);
        if (!m.Success)
        {
            // "Show E05 …", or a bare "Episode 04" whose show comes from the folder
            var e = EpisodeOnly.Match(s);
            if (e.Success) m = e;
        }
        if (m.Success)
        {
            var title = TitleBefore(s, m.Index, out var titleYear);
            if (SeriesSuffix.Replace(title, "") is { Length: >= 2 } bare) title = bare;
            var after = s[(m.Index + m.Length)..];
            return new ParsedName
            {
                Title = title,
                Year = titleYear,
                Season = m.Groups["s"].Success ? int.Parse(m.Groups["s"].Value, CultureInfo.InvariantCulture) : null,
                Episode = int.Parse(m.Groups["e"].Value, CultureInfo.InvariantCulture),
                EpisodeEnd = m.Groups["e2"].Success ? int.Parse(m.Groups["e2"].Value, CultureInfo.InvariantCulture) : null,
                EpisodeTitle = EpisodeTitleFrom(after),
                Resolution = res,
                Source = src,
            };
        }

        // anime: "[Group] Show Name - 05 [1080p]" (brackets already removed)
        var a = AnimeDash.Match(s);
        if (a.Success && !Year.IsMatch(a.Groups["e"].Value) && raw.TrimStart().StartsWith('['))
            return new ParsedName
            {
                Title = Tidy(a.Groups["t"].Value),
                Episode = int.Parse(a.Groups["e"].Value, CultureInfo.InvariantCulture),
                Season = null,
                Resolution = res,
            };

        // movie: title ends at the release year (the last plausible one) or the first hard tag
        int tag = HardTag.Match(s) is { Success: true } t ? t.Index : s.Length;
        Match? year = null;
        foreach (Match y in Year.Matches(s))
        {
            if (y.Index > tag) break;
            if (y.Index == 0) continue; // "2012 (2009)" — a leading number is part of the title
            year = y;
        }
        int? yearValue = year != null ? int.Parse(year.Groups["y"].Value, CultureInfo.InvariantCulture) : null;
        int end = year?.Index ?? tag;
        if (year == null)
        {
            // Iranian films are often named with the solar year: «جدایی نادر از سیمین 1389» → 2010
            foreach (Match y in SolarYear.Matches(s))
            {
                if (y.Index > tag || y.Index == 0) continue;
                end = y.Index;
                yearValue = int.Parse(y.Groups["y"].Value, CultureInfo.InvariantCulture) + 621;
            }
        }
        var movieTitle = Tidy(s[..end]);
        if (movieTitle.Length == 0 && year != null) movieTitle = Tidy(s[..(year.Index + year.Length)]);
        return new ParsedName
        {
            Title = movieTitle,
            Year = yearValue,
            Resolution = res,
            Source = src,
        };
    }

    private static string TitleBefore(string s, int index, out int? year)
    {
        var head = s[..index];
        year = null;
        var ys = Year.Matches(head);
        if (ys.Count > 0)
        {
            var last = ys[^1];
            var rest = Tidy(head[(last.Index + last.Length)..]);
            // "Doctor Who 2005 S01E01" → year of the show; keep it out of the title
            if (last.Index > 0 && rest.Length == 0)
            {
                year = int.Parse(last.Groups["y"].Value, CultureInfo.InvariantCulture);
                head = head[..last.Index];
            }
        }
        int tag = HardTag.Match(head) is { Success: true } t ? t.Index : head.Length;
        return Tidy(head[..tag]);
    }

    private static string? EpisodeTitleFrom(string after)
    {
        int tag = HardTag.Match(after) is { Success: true } t ? t.Index : after.Length;
        var y = Year.Match(after);
        if (y.Success && y.Index < tag) tag = y.Index;
        var et = Tidy(after[..tag]);
        return et.Length >= 2 && !Generic.IsMatch(et) ? et : null;
    }

    /// <summary>Separators to spaces, brackets and site prefixes removed, digits made ASCII.</summary>
    private static string Clean(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var ch in raw)
        {
            if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));
            else if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));
            else sb.Append(ch);
        }
        var s = sb.ToString();
        s = Regex.Replace(s, @"^\s*(?:www\.)?[a-z0-9-]+\.(?:com|net|org|ir|to|me|tv|cc)\s*[-–]\s*", "", Ci.WithoutCompiled());
        s = Regex.Replace(s, @"\[[^\]]*\]|\{[^}]*\}", " ");
        // "(2014)" keeps the year, other parenthesised tags go
        s = Regex.Replace(s, @"\(([^)]*)\)", m => Year.IsMatch(m.Groups[1].Value) && m.Groups[1].Value.Trim().Length == 4 ? " " + m.Groups[1].Value + " "
            : HardTag.IsMatch(m.Groups[1].Value) ? " " : " " + m.Groups[1].Value + " ");
        s = Regex.Replace(s, @"\b[Hh]\.(26[45])\b", "H$1");
        s = Regex.Replace(s, @"\b(DDP?|AAC|DTS|TrueHD|Atmos)(\d)\.(\d)\b", "$1$2$3", RegexOptions.IgnoreCase);
        // keep acronym dots ("S.W.A.T.", "E.T."), and split "E.T.the" after the acronym
        var src = s;
        s = Acronym.Replace(s, m =>
        {
            var v = m.Value.Replace('.', KeptDot);
            int after = m.Index + m.Length;
            return v[^1] == KeptDot && after < src.Length && char.IsLetter(src[after]) ? v + " " : v;
        });
        s = Regex.Replace(s, @"[._]+", " ");
        s = s.Replace(KeptDot, '.');
        s = Regex.Replace(s, @"\s+", " ").Trim();
        return s;
    }

    private static string Tidy(string s)
    {
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', '–', '—', ':', ',', '(', '[', '+', '~', '#');
        if (s.Length > 3 && (s == s.ToLowerInvariant() || s == s.ToUpperInvariant()) && s.Any(char.IsAsciiLetter) && !s.Contains('.'))
            s = CultureInfo.InvariantCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());
        return s;
    }

    /// <summary>Comparable form of a title: lower-case, no accents or punctuation, "&" = "and".</summary>
    public static string Normalize(string title)
    {
        var d = title.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var ch in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(ch)) sb.Append(char.ToLowerInvariant(ch));
            else if (ch == '&') sb.Append(" and ");
            else if (ch is '\'' or '’' or '.') continue; // "Grey's" = "Greys", "S.W.A.T." = "SWAT"
            else sb.Append(' ');
        }
        var n = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        if (n.StartsWith("the ", StringComparison.Ordinal)) n = n[4..];
        return n;
    }
}

internal static class RegexOptionsExtensions
{
    public static RegexOptions WithoutCompiled(this RegexOptions o) => o & ~RegexOptions.Compiled;
}
