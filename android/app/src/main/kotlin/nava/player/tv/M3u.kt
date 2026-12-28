package nava.player.tv

import kotlinx.serialization.Serializable
import nava.player.core.t
import nava.player.media.Kind
import nava.player.media.MediaEntry

@Serializable
data class Channel(
    val url: String, val name: String, val logo: String = "", val group: String = "", val quality: String = "",
    val geoBlocked: Boolean = false, val notAlways: Boolean = false, val agent: String = "", val referer: String = "", val number: Int = 0,
    /** The name of the station in television guides. */
    val id: String = "",
) {
    val groupName: String get() = Groups.name(group)
    fun entry() = MediaEntry(url, name, Kind.Channel, folder = group, logo = logo, agent = agent, referer = referer)
}

/** Channel lists: M3U with the attributes television services put on their #EXTINF lines. */
object M3u {
    private val attr = Regex("([\\w-]+)=\"([^\"]*)\"")
    private val tags = Regex("\\s*[\\[(]([^\\])]{1,30})[\\])]\\s*")
    private val size = Regex("^\\d{3,4}[pi]$")

    /** The address of the television guide that belongs to the list, when its first line names one. */
    fun guide(text: String): String = text.removePrefix("\uFEFF").lineSequence().map { it.trim() }.firstOrNull { it.isNotEmpty() }?.takeIf { it.startsWith("#EXTM3U", true) }
        ?.let { l -> attr.findAll(l).firstOrNull { it.groupValues[1].lowercase() in GUIDES }?.groupValues?.get(2) }?.split(',')?.map { it.trim() }?.firstOrNull { it.startsWith("http", true) } ?: ""
    private val GUIDES = setOf("url-tvg", "x-tvg-url", "tvg-url")

    fun parse(text: String): List<Channel> {
        val out = ArrayList<Channel>(); val seen = HashSet<String>()
        var attrs: Map<String, String>? = null; var name: String? = null; var group: String? = null; var agent = ""; var referer = ""
        for (raw in text.removePrefix("\uFEFF").lineSequence()) {
            val line = raw.trim()
            when {
                line.isEmpty() || line.startsWith("#EXTM3U", true) -> {}
                line.startsWith("#EXTINF", true) -> {
                    attrs = attr.findAll(line).associate { it.groupValues[1].lowercase() to it.groupValues[2] }
                    // the name follows the first comma outside the quoted attributes
                    val comma = line.indexOf(',', line.lastIndexOf('"').coerceAtLeast(0)).let { if (it < 0) line.lastIndexOf(',') else it }
                    name = if (comma >= 0) line.substring(comma + 1).trim() else null
                    group = null; agent = ""; referer = ""
                }
                line.startsWith("#EXTGRP:", true) -> group = line.substring(8).trim()
                line.startsWith("#EXTVLCOPT:", true) -> {
                    val opt = line.substring(11)
                    if (opt.startsWith("http-user-agent=", true)) agent = opt.substring(16).trim()
                    else if (opt.startsWith("http-referrer=", true)) referer = opt.substring(14).trim()
                }
                line.startsWith("#") -> {}
                name == null && attrs == null -> {}
                !seen.add(line) -> { attrs = null; name = null }
                else -> {
                    val a = attrs ?: emptyMap(); var quality = ""; var geo = false; var notAlways = false
                    val shown = tags.replace(name ?.ifEmpty { null } ?: a["tvg-name"] ?: line.substringBefore('|')) { m ->
                        val x = m.groupValues[1]
                        when { size.matches(x) -> { quality = x; " " }; x.contains("geo", true) -> { geo = true; " " }; "24/7" in x -> { notAlways = true; " " }; else -> m.value }
                    }.trim()
                    // some lists hang what the station wants to be told on the address itself
                    val (address, told) = if (Regex("\\|[\\w-]+=").containsMatchIn(line)) line.substringBefore('|') to line.substringAfter('|').split('&').associate { it.substringBefore('=').lowercase() to java.net.URLDecoder.decode(it.substringAfter('=').replace("+", "%2B").replace(Regex("%(?![0-9a-fA-F]{2})"), "%25"), "UTF-8") } else line to emptyMap()
                    if (address != line && !seen.add(address)) { attrs = null; name = null; continue }
                    out += Channel(
                        address, shown.ifEmpty { address }, a["tvg-logo"] ?: "", (a["group-title"] ?: group ?: "").substringBefore(';').trim(), quality, geo, notAlways,
                        agent.ifEmpty { a["http-user-agent"] ?: told["user-agent"] ?: "" }, referer.ifEmpty { a["http-referrer"] ?: told["referer"] ?: told["referrer"] ?: "" }, a["tvg-chno"]?.toIntOrNull() ?: (out.size + 1), a["tvg-id"]?.trim() ?: "",
                    )
                    attrs = null; name = null
                }
            }
        }
        return out
    }
}

object Groups {
    private val fa = mapOf(
        "news" to "اخبار", "entertainment" to "سرگرمی", "music" to "موسیقی", "sports" to "ورزش", "sport" to "ورزش", "kids" to "کودک", "children" to "کودک", "animation" to "انیمیشن",
        "movies" to "فیلم", "movie" to "فیلم", "series" to "سریال", "religious" to "مذهبی", "general" to "عمومی", "documentary" to "مستند", "culture" to "فرهنگی", "education" to "آموزشی",
        "business" to "اقتصادی", "lifestyle" to "سبک زندگی", "cooking" to "آشپزی", "comedy" to "کمدی", "legislative" to "مجلس", "outdoor" to "طبیعت", "travel" to "سفر", "classic" to "کلاسیک",
        "family" to "خانواده", "weather" to "هوا", "shop" to "خرید", "science" to "علمی", "relax" to "آرامش", "auto" to "خودرو", "public" to "عمومی", "local" to "استانی",
    )
    fun name(group: String): String = if (group.isEmpty() || group.equals("undefined", true)) t("سایر", "Other") else t(fa[group.lowercase()] ?: group, group)
}
