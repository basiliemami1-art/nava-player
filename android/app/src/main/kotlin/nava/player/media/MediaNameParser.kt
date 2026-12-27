package nava.player.media

import nava.player.core.Fa
import java.text.Normalizer

/** What a file name says about its content. */
data class ParsedName(
    val title: String,
    val year: Int? = null,
    val season: Int? = null,
    val episode: Int? = null,
    val episodeTitle: String? = null,
    val resolution: String? = null,
) {
    val isSeries: Boolean get() = episode != null
    /** Identity of the film or show, not of the episode. */
    val key: String get() = (if (isSeries) "tv:" else "movie:") + MediaNameParser.normalize(title) + (year?.let { ":$it" } ?: "")
}

/**
 * File names → title, year, season and episode. The same rules as the Windows app: "Show.S01E02.Title.1080p…", "Show 1x02",
 * "Season 1 Episode 2", «فصل ۱ قسمت ۲», "[Group] Show - 05 [1080p]", "Movie.Name.2014.2160p.BluRay-GRP", and bare names
 * inside "Show/Season 1/" folders.
 */
object MediaNameParser {
    private const val KEPT_DOT = '\u2024'
    private fun ci(p: String) = Regex(p, RegexOption.IGNORE_CASE)

    private val sxxEyy = ci("""\bS(?<s>\d{1,2})[ -]?E(?<e>\d{1,3})(?:(?:-?E|-)(?<e2>\d{1,3}))?(?!\d)""")
    private val nxnn = ci("""\b(?<s>\d{1,2})x(?<e>\d{2,3})\b""")
    private val words = ci("""\bSeason\s?(?<s>\d{1,2})\W{0,3}(?:Episode|Ep|E)\s?(?<e>\d{1,3})\b""")
    private val persian = ci("""فصل\s*(?<s>\d{1,2})\W{0,3}(?:قسمت|اپیزود)\s*(?<e>\d{1,3})""")
    private val episodeOnly = ci("""(?:\b(?:Episode|Ep|E)|قسمت|اپیزود)\s?(?<e>\d{1,3})(?!\d)""")
    private val anime = ci("""^(?<t>.+?)\s-\s(?<e>\d{1,4})(?:v\d)?(?:\s|$)""")
    private val yearRx = ci("""(?<!\d)(?<y>19[2-9]\d|20[0-4]\d)(?!\d)""")
    private val solarYear = ci("""(?<!\d)(?<y>13[0-9]\d|140\d)(?!\d)""")
    private val seasonFolder = ci("""^(?:season|series|staffel|saison|temporada|s|فصل)\s*(?<s>\d{1,2})\b|^(?:specials?|extras?|featurettes?)$""")

    /** Tags that never occur in a real title: the title ends at the first one. */
    private val hardTag = ci(
        """\b(?:\d{3,4}[pi]|4k|8k|uhd|hdr10\+?|hdr|dovi|dolby ?vision|10 ?bit|x26[45]|h ?26[45]|hevc|avc|av1|xvid|divx|vp9|""" +
            """blu ?ray|brrip|bdrip|bd ?remux|remux|web ?dl|webrip|web ?rip|hdtv|hdrip|dvdrip|dvd ?scr|hdcam|cam ?rip|telesync|""" +
            """aac ?\d?|e?ac3|ddp? ?\d|dts ?(?:hd|x|ma)?|truehd|atmos|flac|""" +
            """yify|yts|rarbg|galaxyrg|tgx|eztv|ettv|psa|pahe|qxr|tigole|mkvcage|""" +
            """amzn|dsnp|hmax|atvp|pcok|proper|repack|internal|multi ?sub|dual ?audio|hardsub|softsub|""" +
            """\d?dubbed|farsi|doble|dooble|zarfilm|doostiha|farsihubz|digimoviez|film2movie|avamovie)\b"""
    )
    private val resolutionRx = ci("""\b(?<r>2160p|4k|uhd|1440p|1080[pi]|720p|576p|480p)\b""")
    private val acronym = ci("""\b(?:[A-Za-z]\.){2,}[A-Za-z]?\b""")
    /** Camera and screen recordings: somebody's own footage, never guessed to be a film. */
    private val footage = ci("""^(?:vid|img|mov|mvi|dsc|dji|gopr|pxl|wa|signal|telegram|screen ?recording|screen ?record|screenrecorder|recording|capture|video)(?:[\s_-]*\d+)+$""")
    private val placeholder = ci("""^(?:video|movie|film|clip|output|untitled|new video|main|feature|فیلم|ویدیو|ویدئو)(?:[\s_-]*\d+)?$""")
    private val plainFolder = ci("""^(?:camera|dcim|downloads?|desktop|documents|videos?|movies?|films?|tv|tv ?shows?|series|shows|anime|media|new folder|temp|tmp|telegram|telegram desktop|telegram video|whatsapp video|instagram|0|فیلم|فیلم ها|فیلم‌ها|سریال|سریال ها|سریال‌ها|دانلود|دانلودها|ویدیو|ویدئو)(?:\s*\(\d+\))?$""")
    private val seriesSuffix = ci("""\s+(?:(?:the\s+)?complete\s+)?(?:tv\s+)?(?:series|serial|سریال)$""")
    private val generic = ci("""^(?:(?:episode|ep|e|part|chapter|disc|cd|track|قسمت|فصل)\s*)?\d{0,3}$""")
    private val sitePrefix = ci("""^\s*(?:www\.)?[a-z0-9-]+\.(?:com|net|org|ir|to|me|tv|cc)\s*[-–]\s*""")
    private val codecDot = Regex("""\b[Hh]\.(26[45])\b""")
    private val audioDot = ci("""\b(DDP?|AAC|DTS|TrueHD|Atmos)(\d)\.(\d)\b""")

    private fun MatchResult.int(name: String): Int? = runCatching { groups[name]?.value?.toInt() }.getOrNull()

    fun isSeasonFolder(name: String) = seasonFolder.containsMatchIn(clean(name))

    /** [path] is a file name, with the folders above it when they are known. */
    fun parse(path: String): ParsedName? {
        val parts = path.replace('\\', '/').split('/').filter { it.isNotEmpty() }
        val file = parts.lastOrNull()?.substringBeforeLast('.') ?: return null
        val parent = parts.getOrNull(parts.size - 2) ?: ""
        val grand = parts.getOrNull(parts.size - 3) ?: ""

        var p = parseName(file)
        val sm = seasonFolder.find(clean(parent))
        if (p != null && !p.isSeries && (footage.containsMatchIn(p.title) || footage.containsMatchIn(clean(file)))) return null
        if (p == null || p.title.length < 2 || generic.containsMatchIn(p.title) || (!p.isSeries && placeholder.containsMatchIn(p.title))) {
            val folder = if (sm != null) grand else parent
            if (plainFolder.containsMatchIn(clean(folder))) return null
            val f = parseName(folder) ?: return null
            if (f.title.length < 2 || generic.containsMatchIn(f.title) || footage.containsMatchIn(f.title) || placeholder.containsMatchIn(f.title)) return null
            p = p?.copy(title = f.title, year = p.year ?: f.year) ?: f
        }
        if (p.isSeries && p.season == null) p = p.copy(season = sm?.int("s") ?: 1)
        return p
    }

    private fun parseName(raw: String): ParsedName? {
        if (raw.isBlank()) return null
        val s = clean(raw)
        val res = resolutionRx.find(s)?.value?.lowercase()

        val m = sxxEyy.find(s) ?: words.find(s) ?: persian.find(s) ?: nxnn.find(s) ?: episodeOnly.find(s)
        if (m != null) {
            val (before, year) = titleBefore(s, m.range.first)
            val bare = seriesSuffix.replace(before, "")
            return ParsedName(
                title = if (bare.length >= 2) bare else before,
                year = year,
                season = m.int("s"),
                episode = m.int("e"),
                episodeTitle = episodeTitle(s.substring(m.range.last + 1)),
                resolution = res,
            )
        }

        if (raw.trimStart().startsWith("[")) anime.find(s)?.let { a ->
            if (!yearRx.containsMatchIn(a.groups["e"]!!.value)) return ParsedName(tidy(a.groups["t"]!!.value), episode = a.int("e"), resolution = res)
        }

        // a film: the title ends at the release year (the last plausible one) or at the first tag
        val tag = hardTag.find(s)?.range?.first ?: s.length
        val year = yearRx.findAll(s).filter { it.range.first in 1..tag }.lastOrNull()
        var value = year?.int("y")
        var end = year?.range?.first ?: tag
        if (year == null) solarYear.findAll(s).filter { it.range.first in 1..tag }.lastOrNull()?.let {
            // Iranian films are often named with the solar year: «جدایی نادر از سیمین ۱۳۸۹» is of 2010
            end = it.range.first; value = it.int("y")!! + 621
        }
        return ParsedName(tidy(s.substring(0, end)), value, resolution = res)
    }

    private fun titleBefore(s: String, index: Int): Pair<String, Int?> {
        var head = s.substring(0, index); var year: Int? = null
        yearRx.findAll(head).lastOrNull()?.let {
            if (it.range.first > 0 && tidy(head.substring(it.range.last + 1)).isEmpty()) { year = it.int("y"); head = head.substring(0, it.range.first) }
        }
        return tidy(head.substring(0, hardTag.find(head)?.range?.first ?: head.length)) to year
    }

    private fun episodeTitle(after: String): String? {
        val end = minOf(hardTag.find(after)?.range?.first ?: after.length, yearRx.find(after)?.range?.first ?: after.length)
        return tidy(after.substring(0, end)).takeIf { it.length >= 2 && !generic.containsMatchIn(it) }
    }

    private val brackets = Regex("""\[[^\]]*\]|\{[^}]*\}""")
    private val parens = Regex("""\(([^)]*)\)""")
    private val dots = Regex("""[._]+""")
    private val spaces = Regex("""\s+""")

    fun clean(raw: String): String {
        var s = sitePrefix.replace(Fa.ascii(raw), "")
        s = brackets.replace(s, " ")
        s = parens.replace(s) { val g = it.groupValues[1]; if (hardTag.containsMatchIn(g)) " " else " $g " }
        s = codecDot.replace(s, "H$1")
        s = audioDot.replace(s, "$1$2$3")
        val src = s
        s = acronym.replace(s) {
            val v = it.value.replace('.', KEPT_DOT); val next = it.range.last + 1
            if (v.last() == KEPT_DOT && next < src.length && src[next].isLetter()) "$v " else v
        }
        return spaces.replace(dots.replace(s, " ").replace(KEPT_DOT, '.'), " ").trim()
    }

    private fun tidy(text: String): String {
        val s = spaces.replace(text, " ").trim(' ', '-', '–', '—', ':', ',', '(', '[', '+', '~', '#')
        val latin = s.any { it in 'a'..'z' || it in 'A'..'Z' }
        return if (s.length > 3 && latin && '.' !in s && (s == s.lowercase() || s == s.uppercase()))
            s.lowercase().split(' ').joinToString(" ") { w -> w.replaceFirstChar { it.uppercase() } } else s
    }

    /** Comparable form: lower case, no accents or punctuation, no leading "the". */
    fun normalize(title: String): String {
        val out = StringBuilder()
        for (c in Normalizer.normalize(title, Normalizer.Form.NFD)) when {
            Character.getType(c) == Character.NON_SPACING_MARK.toInt() || c == '\'' || c == '’' || c == '.' -> {}
            c.isLetterOrDigit() -> out.append(c.lowercaseChar())
            c == '&' -> out.append(" and ")
            else -> out.append(' ')
        }
        return spaces.replace(out, " ").trim().removePrefix("the ")
    }
}
