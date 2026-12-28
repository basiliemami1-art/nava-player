package nava.player.core

/** A language subtitles can be translated into: Google's code, names, track tags, and Edge's neural voices (female, male). */
data class TargetLang(val code: String, val name: String, val native: String, val fa: String, val rtl: Boolean, val tags: List<String>, val voices: List<String>) {
    val label: String get() = if (Lang.fa) fa else name
    val badge: String get() = when (code) { "fa" -> t("فا", "FA"); "zh-CN" -> "中文"; "ja" -> "日本"; "ko" -> "한"; else -> code.uppercase() }
    fun matches(tag: String?): Boolean {
        val s = tag?.trim()?.lowercase()?.replace('_', '-') ?: return false
        if (code == "zh-CN" && s.split('-').any { it in setOf("hant", "tw", "hk", "mo") }) return false
        return s in tags || s.substringBefore('-') in tags
    }
}

object Languages {
    private fun l(code: String, name: String, native: String, fa: String, tags: String, voices: String, rtl: Boolean = false) =
        TargetLang(code, name, native, fa, rtl, tags.split(' '), voices.split(' ').map { "${it}Neural" })

    val all = listOf(
        l("en", "English", "English", "انگلیسی", "en eng", "en-US-Jenny en-US-Guy"),
        l("fa", "Persian", "فارسی", "فارسی", "fa per fas prs", "fa-IR-Dilara fa-IR-Farid", true),
        l("ar", "Arabic", "العربية", "عربی", "ar ara", "ar-SA-Zariyah ar-SA-Hamed", true),
        l("es", "Spanish", "Español", "اسپانیایی", "es spa", "es-ES-Elvira es-ES-Alvaro"),
        l("fr", "French", "Français", "فرانسوی", "fr fre fra", "fr-FR-Denise fr-FR-Henri"),
        l("de", "German", "Deutsch", "آلمانی", "de ger deu", "de-DE-Katja de-DE-Conrad"),
        l("it", "Italian", "Italiano", "ایتالیایی", "it ita", "it-IT-Elsa it-IT-Diego"),
        l("pt", "Portuguese", "Português", "پرتغالی", "pt por", "pt-BR-Francisca pt-BR-Antonio"),
        l("ru", "Russian", "Русский", "روسی", "ru rus", "ru-RU-Svetlana ru-RU-Dmitry"),
        l("uk", "Ukrainian", "Українська", "اوکراینی", "uk ukr", "uk-UA-Polina uk-UA-Ostap"),
        l("pl", "Polish", "Polski", "لهستانی", "pl pol", "pl-PL-Zofia pl-PL-Marek"),
        l("nl", "Dutch", "Nederlands", "هلندی", "nl dut nld", "nl-NL-Colette nl-NL-Maarten"),
        l("tr", "Turkish", "Türkçe", "ترکی", "tr tur", "tr-TR-Emel tr-TR-Ahmet"),
        l("hi", "Hindi", "हिन्दी", "هندی", "hi hin", "hi-IN-Swara hi-IN-Madhur"),
        l("ur", "Urdu", "اردو", "اردو", "ur urd", "ur-PK-Uzma ur-PK-Asad", true),
        l("id", "Indonesian", "Bahasa Indonesia", "اندونزیایی", "id ind", "id-ID-Gadis id-ID-Ardi"),
        l("vi", "Vietnamese", "Tiếng Việt", "ویتنامی", "vi vie", "vi-VN-HoaiMy vi-VN-NamMinh"),
        l("zh-CN", "Simplified Chinese", "简体中文", "چینی (ساده)", "zh chi zho chs zh-cn zh-hans", "zh-CN-Xiaoxiao zh-CN-Yunxi"),
        l("ja", "Japanese", "日本語", "ژاپنی", "ja jpn", "ja-JP-Nanami ja-JP-Keita"),
        l("ko", "Korean", "한국어", "کره‌ای", "ko kor", "ko-KR-SunHi ko-KR-InJoon"),
    )

    /** Settles the language of the translation before the interface gets another one: the two are chosen apart. */
    fun settle(settings: Settings, fa: Boolean): Settings = if (settings.translateTo.isEmpty()) settings.copy(translateTo = if (fa) "fa" else "en") else settings

    /** The chosen language; before the first choice, the interface language. */
    fun target(settings: Settings): TargetLang {
        val code = settings.translateTo.ifEmpty { if (Lang.fa) "fa" else "en" }
        return all.firstOrNull { it.code == code } ?: all[0]
    }

    fun fromTag(tag: String?): TargetLang? = all.firstOrNull { it.matches(tag) }

    /** "eng" → "English", for the names of tracks. */
    fun nameOf(tag: String?): String? {
        if (tag.isNullOrBlank() || tag == "und") return null
        fromTag(tag)?.let { return it.label }
        return java.util.Locale.forLanguageTag(tag).getDisplayLanguage(Lang.locale).ifEmpty { tag }
    }
}
