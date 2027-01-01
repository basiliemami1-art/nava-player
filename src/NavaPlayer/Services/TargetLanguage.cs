using System.Windows;

namespace NavaPlayer.Services;

/// <summary>A language subtitles can be translated into.</summary>
/// <param name="Code">Google Translate / BCP-47 code ("fa", "en", "zh-CN").</param>
/// <param name="Name">English name, used in prompts for the language models.</param>
/// <param name="Native">The language's own name, shown in Settings.</param>
/// <param name="Rtl">Written right to left.</param>
/// <param name="Tags">Track language tags that mean this language (ISO 639-1/2, as files and mpv report them).</param>
/// <param name="Voices">Edge neural voices for the AI voice-over: a female one, then a male one.</param>
public sealed record TargetLang(string Code, string Name, string Native, bool Rtl, string[] Tags, string[] Voices)
{
    /// <summary>The two-letter code (zh-CN → zh), for file names such as <c>film.zh.srt</c> and for subtitle sites.</summary>
    public string Short => Code.Split('-')[0];

    /// <summary>Google Translate BCP-47 language code.</summary>
    public string Google => Code;
}

/// <summary>
/// The language smart subtitles are translated into (Settings › Smart subtitles). Persian is the default
/// for the Persian interface and English for the English one; any language in <see cref="All"/> can be chosen.
/// </summary>
public static class TargetLanguage
{
    public static readonly TargetLang[] All =
    {
        new("en", "English", "English", false, new[] { "en", "eng" }, new[] { "en-US-JennyNeural", "en-US-GuyNeural" }),
        new("fa", "Persian (Farsi)", "فارسی", true, new[] { "fa", "per", "fas", "prs" }, new[] { "fa-IR-DilaraNeural", "fa-IR-FaridNeural" }),
        new("ar", "Arabic", "العربية", true, new[] { "ar", "ara" }, new[] { "ar-SA-ZariyahNeural", "ar-SA-HamedNeural" }),
        new("es", "Spanish", "Español", false, new[] { "es", "spa" }, new[] { "es-ES-ElviraNeural", "es-ES-AlvaroNeural" }),
        new("fr", "French", "Français", false, new[] { "fr", "fre", "fra" }, new[] { "fr-FR-DeniseNeural", "fr-FR-HenriNeural" }),
        new("de", "German", "Deutsch", false, new[] { "de", "ger", "deu" }, new[] { "de-DE-KatjaNeural", "de-DE-ConradNeural" }),
        new("it", "Italian", "Italiano", false, new[] { "it", "ita" }, new[] { "it-IT-ElsaNeural", "it-IT-DiegoNeural" }),
        new("pt", "Portuguese", "Português", false, new[] { "pt", "por" }, new[] { "pt-BR-FranciscaNeural", "pt-BR-AntonioNeural" }),
        new("ru", "Russian", "Русский", false, new[] { "ru", "rus" }, new[] { "ru-RU-SvetlanaNeural", "ru-RU-DmitryNeural" }),
        new("uk", "Ukrainian", "Українська", false, new[] { "uk", "ukr" }, new[] { "uk-UA-PolinaNeural", "uk-UA-OstapNeural" }),
        new("pl", "Polish", "Polski", false, new[] { "pl", "pol" }, new[] { "pl-PL-ZofiaNeural", "pl-PL-MarekNeural" }),
        new("nl", "Dutch", "Nederlands", false, new[] { "nl", "dut", "nld" }, new[] { "nl-NL-ColetteNeural", "nl-NL-MaartenNeural" }),
        new("tr", "Turkish", "Türkçe", false, new[] { "tr", "tur" }, new[] { "tr-TR-EmelNeural", "tr-TR-AhmetNeural" }),
        new("hi", "Hindi", "हिन्दी", false, new[] { "hi", "hin" }, new[] { "hi-IN-SwaraNeural", "hi-IN-MadhurNeural" }),
        new("ur", "Urdu", "اردو", true, new[] { "ur", "urd" }, new[] { "ur-PK-UzmaNeural", "ur-PK-AsadNeural" }),
        new("id", "Indonesian", "Bahasa Indonesia", false, new[] { "id", "ind" }, new[] { "id-ID-GadisNeural", "id-ID-ArdiNeural" }),
        new("vi", "Vietnamese", "Tiếng Việt", false, new[] { "vi", "vie" }, new[] { "vi-VN-HoaiMyNeural", "vi-VN-NamMinhNeural" }),
        new("zh-CN", "Simplified Chinese", "简体中文", false, new[] { "zh", "chi", "zho", "chs", "zh-cn", "zh-hans" }, new[] { "zh-CN-XiaoxiaoNeural", "zh-CN-YunxiNeural" }),
        new("ja", "Japanese", "日本語", false, new[] { "ja", "jpn" }, new[] { "ja-JP-NanamiNeural", "ja-JP-KeitaNeural" }),
        new("ko", "Korean", "한국어", false, new[] { "ko", "kor" }, new[] { "ko-KR-SunHiNeural", "ko-KR-InJoonNeural" }),
    };

    public static TargetLang Find(string? code) =>
        All.FirstOrDefault(l => string.Equals(l.Code, code, StringComparison.OrdinalIgnoreCase)) ?? All[0];

    /// <summary>The chosen language; when none was chosen, the interface language.</summary>
    public static TargetLang Current
    {
        get
        {
            var code = SettingsService.Current.TranslateTo;
            if (string.IsNullOrEmpty(code)) code = L.Code;
            return Find(code);
        }
    }

    public static string Code => Current.Code;

    /// <summary>Persian: the Persian-specific steps apply (orthography clean-up, the Persian prompts' extra rules).</summary>
    public static bool IsFa => Current.Code == "fa";

    /// <summary>English name for prompts, e.g. "Persian (Farsi)".</summary>
    public static string Name => Current.Name;

    public static FlowDirection Flow => Current.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    /// <summary>A track whose language tag means the target language (so it needs no translation).</summary>
    public static TargetLang? FromTag(string? tag) =>
        string.IsNullOrWhiteSpace(tag) ? null : Array.Find(All, lang => Matches(lang, tag));

    public static bool Matches(string? trackLang) => Matches(Current, trackLang);

    public static bool Matches(TargetLang lang, string? trackLang)
    {
        if (string.IsNullOrWhiteSpace(trackLang)) return false;
        var t = trackLang.Trim().ToLowerInvariant().Replace('_', '-');
        if (lang.Code == "zh-CN" && t.Split('-').Any(part => part is "hant" or "tw" or "hk" or "mo")) return false;
        return lang.Tags.Contains(t) || lang.Tags.Contains(t.Split('-')[0]);
    }

    /// <summary>Clean-up of a translated line: Persian orthography for Persian, trimming for everything else.</summary>
    public static string Normalize(string text) =>
        Normalize(text, Current);

    internal static string Normalize(string text, TargetLang target) =>
        target.Code == "fa" ? Translation.PersianText.Normalize(text) : text.Trim();

    /// <summary>
    /// Added to translation cache keys. Empty for Persian, so translations made before the language
    /// could be chosen stay valid.
    /// </summary>
    public static string CacheSuffix => IsFa ? "" : "|tl=" + Code;

    /// <summary>A short badge for the language (FA, EN, 中文 …) on subtitle buttons.</summary>
    public static string Badge => Current.Code switch
    {
        "fa" => L.T("فا", "FA"),
        "zh-CN" => "中文",
        "ja" => "日本",
        "ko" => "한",
        _ => Current.Short.ToUpperInvariant(),
    };

    /// <summary>The language's name for the interface ("Persian" in English, «فارسی» in Persian).</summary>
    public static string DisplayName(TargetLang lang) =>
        L.En ? lang.Name : lang.Code switch
        {
            "fa" => "فارسی", "en" => "انگلیسی", "ar" => "عربی", "es" => "اسپانیایی", "fr" => "فرانسوی", "de" => "آلمانی",
            "it" => "ایتالیایی", "pt" => "پرتغالی", "ru" => "روسی", "uk" => "اوکراینی", "pl" => "لهستانی", "nl" => "هلندی",
            "tr" => "ترکی", "hi" => "هندی", "ur" => "اردو", "id" => "اندونزیایی", "vi" => "ویتنامی", "zh-CN" => "چینی (ساده)",
            "ja" => "ژاپنی", "ko" => "کره‌ای", _ => lang.Name,
        };
}
