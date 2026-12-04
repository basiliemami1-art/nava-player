using System.Text.Json.Serialization;
using NavaPlayer.Services;

namespace NavaPlayer.Library;

/// <summary>What is known about a movie or show. Cached as JSON per <see cref="ParsedName.Key"/>.</summary>
public sealed class MediaMeta
{
    public const int CurrentVersion = 1;

    public int Version { get; set; } = CurrentVersion;
    public string Key { get; set; } = "";
    /// <summary>false = looked up and not found (a short-lived negative cache entry).</summary>
    public bool Found { get; set; }
    /// <summary>movie | series</summary>
    public string Kind { get; set; } = "movie";
    /// <summary>tmdb | tvmaze | imdb | wikidata</summary>
    public string Provider { get; set; } = "";
    public string? ProviderId { get; set; }
    public string? ImdbId { get; set; }

    public string Title { get; set; } = "";
    public string? PersianTitle { get; set; }
    public int? Year { get; set; }
    public int? EndYear { get; set; }
    public string? Overview { get; set; }
    public string? OverviewFa { get; set; }
    /// <summary>OverviewFa is a machine translation of Overview (shown with a small note).</summary>
    public bool OverviewFaMachine { get; set; }
    public double? Rating { get; set; }
    public int? Votes { get; set; }
    public List<string> Genres { get; set; } = new();
    public int? Runtime { get; set; }
    public List<string> Cast { get; set; } = new();
    public string? Director { get; set; }
    public string? Network { get; set; }
    public string? PosterUrl { get; set; }
    public string? BackdropUrl { get; set; }
    public string? PosterFile { get; set; }
    public string? BackdropFile { get; set; }
    public string? WikiFa { get; set; }
    public string? WikiEn { get; set; }
    /// <summary>Human-readable credit: "TVmaze · ویکی‌پدیا".</summary>
    public string Sources { get; set; } = "";
    public DateTime FetchedAt { get; set; }
    /// <summary>Wikipedia/Wikidata could not be asked (rate limit, offline): try the Persian details again later.</summary>
    public bool EnrichPending { get; set; }

    /// <summary>Episodes by "season:number".</summary>
    public Dictionary<string, EpisodeMeta> Episodes { get; set; } = new();
    /// <summary>Seasons whose episode list has been fetched (TMDB fetches a season at a time).</summary>
    public List<int> SeasonsLoaded { get; set; } = new();

    [JsonIgnore] public bool IsSeries => Kind == "series";

    [JsonIgnore]
    public string DisplayTitle =>
        !L.En && SettingsService.Current.PreferPersianTitles && !string.IsNullOrWhiteSpace(PersianTitle) ? PersianTitle! : Title;

    /// <summary>The synopsis in the interface language when there is one: Persian (also machine-translated) for the
    /// Persian interface, the original for the English one.</summary>
    internal static string? Pick(string? overview, string? overviewFa) => L.En
        ? (!string.IsNullOrWhiteSpace(overview) ? overview : overviewFa)
        : (!string.IsNullOrWhiteSpace(overviewFa) ? overviewFa : overview);

    /// <summary>The other-language title under the main one (original when Persian is shown).</summary>
    [JsonIgnore]
    public string? AltTitle
    {
        get
        {
            var alt = DisplayTitle == Title ? (L.En ? null : PersianTitle) : Title;
            return string.IsNullOrWhiteSpace(alt) || MediaNameParser.Normalize(alt) == MediaNameParser.Normalize(DisplayTitle) ? null : alt;
        }
    }

    [JsonIgnore] public string? DisplayOverview => MediaMeta.Pick(Overview, OverviewFa);

    [JsonIgnore]
    public string YearText => Year is not { } y ? "" :
        IsSeries && EndYear is { } e && e != y ? Fa.Digits($"{y}–{e}") : IsSeries && EndYear == null ? Fa.Digits($"{y}–") : Fa.Digits(y.ToString());

    [JsonIgnore] public string RatingText => Rating is { } r and > 0 ? Fa.Num(r, "0.0") : "";

    [JsonIgnore] public IEnumerable<string> GenresFa => Genres.Select(GenreNames.Persian).Distinct();

    /// <summary>Credits a source once ("TVmaze · ویکی‌پدیا").</summary>
    public void AddSource(string name)
    {
        var parts = Sources.Split('·', StringSplitOptions.RemoveEmptyEntries)
                           .Select(s => s.Trim().Trim((char)0x200F).Trim()).Where(s => s.Length > 0).ToList();
        if (!parts.Contains(name)) parts.Add(name);
        Sources = Fa.Join(parts);
    }

    public EpisodeMeta? Episode(int? season, int? number) =>
        season is { } s && number is { } n && Episodes.TryGetValue(EpisodeKey(s, n), out var e) ? e : null;

    public static string EpisodeKey(int season, int number) => season + ":" + number;
}

public sealed class EpisodeMeta
{
    public int Season { get; set; }
    public int Number { get; set; }
    public string? Name { get; set; }
    public string? Overview { get; set; }
    public string? OverviewFa { get; set; }
    public string? AirDate { get; set; }
    public int? Runtime { get; set; }
    public double? Rating { get; set; }
    public string? StillUrl { get; set; }
    public string? StillFile { get; set; }

    [JsonIgnore] public string? DisplayOverview => MediaMeta.Pick(Overview, OverviewFa);
}

/// <summary>A user correction for one movie/show: search for this instead, or don't look it up.</summary>
public sealed class RecognitionOverride
{
    public string? Title { get; set; }
    public int? Year { get; set; }
    public bool Ignore { get; set; }
}

public static class GenreNames
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Action"] = L.T("اکشن", "Action"), ["Adventure"] = L.T("ماجراجویی", "Adventure"), ["Action & Adventure"] = L.T("اکشن و ماجراجویی", "Action & Adventure"),
        ["Animation"] = L.T("انیمیشن", "Animation"), ["Anime"] = L.T("انیمه", "Anime"), ["Biography"] = L.T("زندگی‌نامه", "Biography"), ["Children"] = L.T("کودک", "Kids"),
        ["Comedy"] = L.T("کمدی", "Comedy"), ["Crime"] = L.T("جنایی", "Crime"), ["Documentary"] = L.T("مستند", "Documentary"), ["Drama"] = L.T("درام", "Drama"),
        ["Espionage"] = L.T("جاسوسی", "Espionage"), ["Family"] = L.T("خانوادگی", "Family"), ["Fantasy"] = L.T("فانتزی", "Fantasy"), ["Food"] = L.T("آشپزی", "Food"),
        ["History"] = L.T("تاریخی", "History"), ["Horror"] = L.T("وحشت", "Horror"), ["Kids"] = L.T("کودک", "Kids"), ["Legal"] = L.T("حقوقی", "Legal"), ["Medical"] = L.T("پزشکی", "Medical"),
        ["Music"] = L.T("موسیقی", "Music"), ["Musical"] = L.T("موزیکال", "Musical"), ["Mystery"] = L.T("معمایی", "Mystery"), ["Nature"] = L.T("طبیعت", "Nature"), ["News"] = L.T("خبری", "News"),
        ["Reality"] = L.T("واقع‌نما", "Reality"), ["Romance"] = L.T("عاشقانه", "Romance"), ["Science Fiction"] = L.T("علمی‌تخیلی", "Science Fiction"), ["Science-Fiction"] = L.T("علمی‌تخیلی", "Science Fiction"),
        ["Sci-Fi"] = L.T("علمی‌تخیلی", "Science Fiction"), ["Sci-Fi & Fantasy"] = L.T("علمی‌تخیلی و فانتزی", "Sci-Fi & Fantasy"), ["Soap"] = L.T("سریال روزانه", "Soap"),
        ["Sports"] = L.T("ورزشی", "Sports"), ["Sport"] = L.T("ورزشی", "Sports"), ["Supernatural"] = L.T("ماورایی", "Supernatural"), ["Talk"] = L.T("گفت‌وگومحور", "Talk"),
        ["Thriller"] = L.T("هیجان‌انگیز", "Thriller"), ["Travel"] = L.T("سفر", "Travel"), ["TV Movie"] = L.T("فیلم تلویزیونی", "TV Movie"), ["War"] = L.T("جنگی", "War"),
        ["War & Politics"] = L.T("جنگ و سیاست", "War & Politics"), ["Western"] = L.T("وسترن", "Western"), ["Short"] = L.T("کوتاه", "Short"), ["Game Show"] = L.T("مسابقه", "Game Show"),
    };

    public static string Persian(string genre) => Map.TryGetValue(genre.Trim(), out var f) ? f : genre;
}
