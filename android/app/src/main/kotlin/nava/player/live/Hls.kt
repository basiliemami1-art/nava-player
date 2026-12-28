package nava.player.live

import nava.player.core.Fa
import nava.player.core.t
import java.net.URI

/** One quality of a stream, as its master playlist describes it. [backups] are other addresses of the very same quality. */
data class Quality(
    val id: Int, val width: Int, val height: Int, val bitrate: Long, val fps: Double = 0.0, val codecs: String = "", val url: String = "",
    val groups: Map<String, String> = emptyMap(), val backups: List<String> = emptyList(),
    /** Its place in the master playlist: the engine counts them that way. */
    val index: Int = 0,
    /** The playlist of its sound, when that is not in the same segments; [SEVERAL] when there are more of them to choose from. */
    val sound: String = "",
) {
    /** What the choice of the viewer is kept as: qualities change their place in the list, not their height. */
    val key: String get() = if (height > 0) "$height" + (if (fps > 40) "p${fps.toInt()}" else "") else "b$bitrate"
    val label: String get() = when {
        height <= 0 -> rate
        height >= 2000 -> "4K"
        else -> "${height}p"
    } + if (height > 0 && fps > 40) " ${fps.toInt()}" else ""
    val rate: String get() = if (bitrate >= 950_000) Fa.num(bitrate / 1e6, 1) + t(" مگابیت", " Mbps") else Fa.num((bitrate / 1000).toInt()) + t(" کیلوبیت", " kbps")
}

/** Reads HLS playlists. Only text goes in and only data comes out, so all of it can be tested on a desk. */
object Hls {
    class Master(val qualities: List<Quality>, val media: List<Map<String, String>>)
    data class Key(val url: String, val iv: ByteArray?) { override fun equals(other: Any?) = other is Key && other.url == url && other.iv.contentEquals(iv); override fun hashCode() = url.hashCode() }
    /** What stands before the segments of an MP4 stream and tells what is in them. */
    data class Init(val url: String, val from: Long, val length: Long)
    data class Segment(val number: Long, val duration: Double, val url: String, val key: Key? = null, val cut: Boolean = false, val time: Long? = null, val from: Long = -1, val length: Long = -1, val init: Init? = null)
    /** [plain] is false when the segments are neither a transport stream nor pieces of MP4, or locked in a way only the engine itself may know. */
    class Media(val segments: List<Segment>, val target: Double, val live: Boolean, val plain: Boolean) {
        val seconds: Double = segments.sumOf { it.duration }
        operator fun get(number: Long): Segment? = segments.getOrNull((number - (segments.firstOrNull()?.number ?: 0)).toInt())
        val first: Long get() = segments.first().number
        val last: Long get() = segments.last().number
    }

    private val attribute = Regex("([A-Z0-9-]+)=(\"[^\"]*\"|[^,]*)")
    fun attributes(line: String): Map<String, String> = attribute.findAll(line.substringAfter(':')).associate { it.groupValues[1] to it.groupValues[2].trim('"') }

    fun isPlaylist(text: String) = text.removePrefix("\uFEFF").trimStart().startsWith("#EXTM3U")
    /** A channel list is an M3U file as well: it has names, a stream has none of these tags. */
    fun isStream(text: String) = isPlaylist(text) && ("#EXT-X-STREAM-INF" in text || "#EXT-X-TARGETDURATION" in text || "#EXT-X-MEDIA-SEQUENCE" in text)

    fun resolve(base: String, path: String): String = try { URI(base).resolve(path.trim().replace(" ", "%20").replace("|", "%7C")).toString() } catch (e: Exception) { if (path.contains("://")) path else base.substringBeforeLast('/') + "/" + path }

    private val video = Regex("(?i)(avc|hvc|hev|dvh|av01|vp0?9|mp4v)")

    /** The qualities from the best to the poorest; null when the text is no master playlist. */
    fun master(base: String, text: String): Master? {
        val lines = text.removePrefix("\uFEFF").lineSequence().map { it.trim() }.filter { it.isNotEmpty() }.toList()
        if (lines.firstOrNull()?.startsWith("#EXTM3U") != true || lines.none { it.startsWith("#EXT-X-STREAM-INF") }) return null
        val found = ArrayList<Quality>(); val media = ArrayList<Map<String, String>>()
        var info: Map<String, String>? = null; var index = -1
        for (l in lines) when {
            l.startsWith("#EXT-X-MEDIA:") -> media += attributes(l).let { a -> a["URI"]?.let { a + ("URI" to resolve(base, it)) } ?: a }
            l.startsWith("#EXT-X-STREAM-INF:") -> info = attributes(l)
            l.startsWith("#") -> {}
            else -> {
                val a = info ?: continue; info = null; index++
                val codecs = a["CODECS"] ?: ""; val size = a["RESOLUTION"]?.lowercase()?.split('x')?.mapNotNull { it.trim().toIntOrNull() }?.takeIf { it.size == 2 }
                // a stream of sound alone is no quality of the picture
                if (size == null && codecs.isNotEmpty() && !video.containsMatchIn(codecs)) continue
                found += Quality(0, size?.get(0) ?: 0, size?.get(1) ?: 0, (a["BANDWIDTH"] ?: a["AVERAGE-BANDWIDTH"])?.toLongOrNull() ?: 0, a["FRAME-RATE"]?.toDoubleOrNull() ?: 0.0, codecs, resolve(base, l), a.filterKeys { it in setOf("AUDIO", "SUBTITLES") }, index = index)
            }
        }
        // the same quality twice is one with a second address, not two to choose from
        val whole = found.groupBy { listOf(it.width, it.height, it.fps, it.bitrate, it.codecs) }.values.map { same -> same[0].copy(backups = same.drop(1).map { it.url }.filter { it != same[0].url }.distinct()) }
            .groupBy { it.url }.values.map { it.maxBy { q -> q.bitrate } }
            .map { q ->
                val sounds = media.filter { it["TYPE"] == "AUDIO" && it["GROUP-ID"] == q.groups["AUDIO"] }.map { it["URI"] ?: "" }
                q.copy(sound = if (sounds.all { it.isEmpty() }) "" else sounds.singleOrNull() ?: SEVERAL)
            }
        return Master(whole.sortedWith(compareByDescending<Quality> { it.width.toLong() * it.height }.thenByDescending { it.bitrate }).mapIndexed { i, q -> q.copy(id = i + 1) }, media)
    }

    /** The list of segments of one quality; null when the text is none. */
    fun media(base: String, text: String): Media? {
        if (!isPlaylist(text)) return null
        var number = 0L; var target = 0.0; var over = false; var plain = true
        var duration = -1.0; var key: Key? = null; var cut = false; var time: Long? = null; var from = -1L; var length = -1L; var next = 0L; var sample = false; var init: Init? = null
        val out = ArrayList<Segment>()
        for (raw in text.removePrefix("\uFEFF").lineSequence()) {
            val l = raw.trim()
            when {
                l.isEmpty() -> {}
                l.startsWith("#EXT-X-MEDIA-SEQUENCE:") -> number = l.substringAfter(':').trim().toLongOrNull() ?: return null
                l.startsWith("#EXT-X-TARGETDURATION:") -> target = l.substringAfter(':').trim().toDoubleOrNull() ?: 0.0
                l.startsWith("#EXTINF:") -> duration = l.substring(8).substringBefore(',').trim().toDoubleOrNull() ?: return null
                l.startsWith("#EXT-X-ENDLIST") -> over = true
                l.startsWith("#EXT-X-DISCONTINUITY-SEQUENCE") -> {}
                l.startsWith("#EXT-X-DISCONTINUITY") -> cut = true
                l.startsWith("#EXT-X-MAP:") -> {
                    val a = attributes(l); val range = a["BYTERANGE"]?.split('@'); val size = range?.get(0)?.toLongOrNull() ?: -1
                    init = a["URI"]?.let { Init(resolve(base, it), if (size > 0) range?.getOrNull(1)?.toLongOrNull() ?: 0 else -1, size) }; if (init == null || key != null) plain = false
                }
                l.startsWith("#EXT-X-PROGRAM-DATE-TIME:") -> time = moment(l.substringAfter(':').trim())
                l.startsWith("#EXT-X-BYTERANGE:") -> { val p = l.substringAfter(':').trim().split('@'); length = p[0].toLongOrNull() ?: return null; from = p.getOrNull(1)?.toLongOrNull() ?: next; next = from + length }
                l.startsWith("#EXT-X-KEY:") -> {
                    val a = attributes(l)
                    when (a["METHOD"]) {
                        "NONE" -> key = null
                        "AES-128" -> { if ((a["KEYFORMAT"] ?: "identity") != "identity" || a["URI"] == null) plain = false else key = Key(resolve(base, a["URI"]!!), a["IV"]?.let(::hex)) }
                        else -> { plain = false; sample = true }
                    }
                }
                l.startsWith("#") -> {}
                else -> {
                    if (duration < 0) return null
                    val url = resolve(base, l); if (other.containsMatchIn(url.substringBefore('?')) || init == null && mp4.containsMatchIn(url.substringBefore('?')) || init != null && key != null) plain = false
                    out += Segment(number++, duration, url, key, cut, time, from, length, init)
                    time = time?.plus((duration * 1000).toLong()); duration = -1.0; cut = false; from = -1; length = -1
                }
            }
        }
        if (out.isEmpty()) return null
        return Media(out, target.takeIf { it > 0 } ?: out.maxOf { it.duration }, !over, plain && !sample)
    }

    /** Stands for "several sounds": the engine lets the viewer choose among them. */
    const val SEVERAL = "?"
    private val mp4 = Regex("(?i)\\.(m4s|mp4|m4v|m4a|cmfv|cmfa)$"); private val other = Regex("(?i)\\.(aac|ac3|ec3|mp3|vtt|webvtt)$")
    private fun hex(s: String): ByteArray? = s.removePrefix("0x").removePrefix("0X").padStart(32, '0').takeIf { it.length == 32 }?.let { h -> runCatching { ByteArray(16) { h.substring(it * 2, it * 2 + 2).toInt(16).toByte() } }.getOrNull() }
    private fun moment(s: String): Long? = runCatching { java.time.OffsetDateTime.parse(s.replace(Regex("([+-]\\d{2})(\\d{2})$"), "$1:$2")).toInstant().toEpochMilli() }.recoverCatching { java.time.Instant.parse(s + "Z").toEpochMilli() }.getOrNull()

    /** The number of the segment that begins [seconds] after segment [number]: it may still have to be published. Null when that is too far away to be the same timeline. */
    fun step(m: Media, number: Long, seconds: Double): Long? {
        if (kotlin.math.abs(seconds) > 90) return null
        var left = seconds; var i = number - m.first
        fun length(k: Long) = m.segments[k.coerceIn(0, m.segments.size - 1L).toInt()].duration
        while (left > length(i) / 2) { left -= length(i); i++ }
        while (-left > length(i - 1) / 2) { left += length(i - 1); i-- }
        return m.first + i
    }

    /** A first guess at the segment of [to] that begins where segment [number] of [from] does: by the clock, by its number, or by its distance from the live edge. A time stamp decides. */
    fun guess(from: Media, number: Long, to: Media): Long {
        val at = from[number]?.time
        if (at != null) to.segments.filter { it.time != null }.minByOrNull { kotlin.math.abs(it.time!! - at) }?.takeIf { kotlin.math.abs(it.time!! - at) < it.duration * 500 }?.let { return it.number }
        if (number in to.first..to.last) return number
        return (to.last - (from.last - number)).coerceIn(to.first, to.last)
    }
}
