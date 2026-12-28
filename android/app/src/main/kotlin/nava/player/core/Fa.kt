package nava.player.core

import java.time.Instant
import java.time.LocalDate
import java.time.ZoneId
import java.time.format.DateTimeFormatter
import java.util.Locale
import kotlin.math.roundToInt

/** Digits, durations, sizes and dates in the interface language. */
object Fa {
    private const val PERSIAN = "۰۱۲۳۴۵۶۷۸۹"
    val SEP: String get() = if (Lang.fa) "، " else ", "

    fun digits(s: String): String {
        if (!Lang.fa) return s
        val out = StringBuilder(s.length)
        for (i in s.indices) {
            val c = s[i]
            out.append(
                when {
                    c in '0'..'9' -> PERSIAN[c - '0']
                    c == '.' && i > 0 && i < s.length - 1 && s[i - 1] in '0'..'9' && s[i + 1] in '0'..'9' -> '٫'
                    else -> c
                }
            )
        }
        return out.toString()
    }

    fun num(n: Number): String = digits(n.toString())
    fun num(v: Double, decimals: Int): String = digits(String.format(Locale.ROOT, "%.${decimals}f", v).let { if ('.' in it) it.trimEnd('0').trimEnd('.') else it })
    fun percent(fraction: Double): String = digits((fraction * 100).roundToInt().toString()) + if (Lang.fa) "٪" else "%"

    /** Western digits from Persian or Arabic ones. */
    fun ascii(s: String): String = buildString(s.length) {
        for (c in s) append(when (c) { in '۰'..'۹' -> '0' + (c - '۰'); in '٠'..'٩' -> '0' + (c - '٠'); else -> c })
    }

    /** 1:02:03 or 02:03. */
    fun time(seconds: Double): String {
        val s = if (seconds.isNaN() || seconds.isInfinite() || seconds < 0) 0 else seconds.toLong()
        val h = s / 3600; val m = s / 60 % 60; val r = s % 60
        return digits(if (h > 0) String.format(Locale.ROOT, "%d:%02d:%02d", h, m, r) else String.format(Locale.ROOT, "%02d:%02d", m, r))
    }

    fun duration(seconds: Double): String {
        if (seconds.isNaN() || seconds <= 0) return ""
        val s = seconds.toLong(); val h = s / 3600; val m = s / 60 % 60
        return if (Lang.fa) when {
            h > 0 -> digits("$h") + " ساعت" + if (m > 0) " و " + digits("$m") + " دقیقه" else ""
            m > 0 -> digits("$m") + " دقیقه"
            else -> digits("$s") + " ثانیه"
        } else when {
            h > 0 -> "$h h" + if (m > 0) " $m min" else ""
            m > 0 -> "$m min"
            else -> "$s s"
        }
    }

    fun size(bytes: Long): String {
        val units = if (Lang.fa) listOf("بایت", "کیلوبایت", "مگابایت", "گیگابایت") else listOf("bytes", "KB", "MB", "GB")
        var v = bytes.toDouble(); var u = 0
        while (v >= 1024 && u < units.size - 1) { v /= 1024; u++ }
        return num(v, if (u < 2) 0 else 1) + " " + units[u]
    }

    fun count(n: Int, fa: String, one: String, many: String = one + "s"): String = if (Lang.fa) digits("$n") + " " + fa else "$n " + if (n == 1) one else many

    /** A name out of a file inside a sentence of ours: it keeps its own direction and does not turn what stands around it. */
    fun own(s: String): String {
        val first = s.firstOrNull { it.isLetter() }
        // Android draws the numbers of a name in the wrong place when it is shut off inside text of the same direction: a mark at each end is enough there
        val mark = if (Lang.fa) '\u200F' else '\u200E'
        return if (first == null || isRtl(first) == Lang.fa) "$mark$s$mark" else "\u2068$s\u2069"
    }

    /** The time of day, as a clock on the wall shows it. */
    fun clock(epochMs: Long): String = Instant.ofEpochMilli(epochMs).atZone(ZoneId.systemDefault()).let { ltr(digits(String.format(Locale.ROOT, "%02d:%02d", it.hour, it.minute))) }

    fun ago(epochMs: Long): String {
        val min = (System.currentTimeMillis() - epochMs) / 60_000; val h = min / 60; val d = h / 24
        return when {
            min < 1 -> t("همین حالا", "just now")
            h < 1 -> if (Lang.fa) digits("$min") + " دقیقه پیش" else "$min min ago"
            d < 1 -> if (Lang.fa) digits("$h") + " ساعت پیش" else if (h == 1L) "1 hour ago" else "$h hours ago"
            d < 30 -> if (Lang.fa) digits("$d") + " روز پیش" else if (d == 1L) "yesterday" else "$d days ago"
            else -> date(Instant.ofEpochMilli(epochMs).atZone(ZoneId.systemDefault()).toLocalDate())
        }
    }

    private val MONTHS = listOf("فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور", "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند")

    fun date(d: LocalDate): String {
        if (!Lang.fa) return d.format(DateTimeFormatter.ofPattern("MMM d, yyyy", Locale.ENGLISH))
        val (y, m, day) = jalali(d.year, d.monthValue, d.dayOfMonth)
        return digits("$day") + " " + MONTHS[m - 1] + " " + digits("$y")
    }

    /** Gregorian to Solar Hijri. */
    fun jalali(gy: Int, gm: Int, gd: Int): Triple<Int, Int, Int> {
        val offsets = intArrayOf(0, 31, 59, 90, 120, 151, 181, 212, 243, 273, 304, 334)
        val y2 = if (gm > 2) gy + 1 else gy
        var days = 355666 + 365 * gy + (y2 + 3) / 4 - (y2 + 99) / 100 + (y2 + 399) / 400 + gd + offsets[gm - 1]
        var jy = -1595 + 33 * (days / 12053); days %= 12053
        jy += 4 * (days / 1461); days %= 1461
        if (days > 365) { jy += (days - 1) / 365; days = (days - 1) % 365 }
        return if (days < 186) Triple(jy, 1 + days / 31, 1 + days % 31) else Triple(jy, 7 + (days - 186) / 30, 1 + (days - 186) % 30)
    }

    fun greeting(hour: Int = java.time.LocalTime.now().hour): String = when (hour) {
        in 5..10 -> t("صبح بخیر", "Good morning")
        in 11..15 -> t("روز بخیر", "Good afternoon")
        in 16..19 -> t("عصر بخیر", "Good evening")
        else -> t("شب بخیر", "Good night")
    }

    /** Keeps a Latin name, path or "4K/8K" in one piece inside Persian text. */
    fun ltr(s: String): String {
        if (!Lang.fa) return s
        val first = s.firstOrNull { it.isLetter() } ?: return if (s.isEmpty()) s else "\u2066$s\u2069"
        return if (isRtl(first)) s else "\u2066$s\u2069"
    }

    fun isRtl(c: Char): Boolean = c in '\u0590'..'\u08FF' || c in '\uFB1D'..'\uFEFC'
    fun isRtl(s: String): Boolean = s.firstOrNull { it.isLetter() }?.let(::isRtl) ?: false

    // ---- the orthography a machine translation leaves out
    private val SUFFIX = Regex("(?<=[\u0600-\u06FF]) (ها|های|هایی|هایم|هایت|هایش|هایمان|هایتان|هایشان|تر|ترین|ای)(?=$|[\\s.،؛!؟:»)\\]])")
    private val PREFIX = Regex("(?<=^|[\\s«(\\[])(ن?می) (?=[\u0600-\u06FF]{2,})")
    private val SPACE_PUNCT = Regex("[ \\t]+([،؛؟!.:])")
    private val LATIN_PUNCT = Regex("(?<=[\u0621-\u063A\u0641-\u065F\u0671-\u06D3\u200C»])[,?;]")

    fun orthography(text: String): String {
        var s = text.replace('ك', 'ک').replace('ي', 'ی').replace('ى', 'ی').replace("\u200C ", " ").replace(" \u200C", " ")
        s = SPACE_PUNCT.replace(s, "$1")
        s = LATIN_PUNCT.replace(s) { when (it.value) { "," -> "،"; "?" -> "؟"; else -> "؛" } }
        s = SUFFIX.replace(s, "\u200C$1")
        return PREFIX.replace(s, "$1\u200C").trim()
    }
}
