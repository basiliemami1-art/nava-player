package nava.player.live

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import nava.player.core.Net
import nava.player.core.Note

/** What an address turned out to be, before the engine is told to play it. */
class Opened(
    val fetch: Fetcher, val qualities: List<Quality>, val live: Boolean,
    /** Set when Nava itself can feed the engine without a gap. Otherwise the engine reads the stream on its own and is told which quality to take. */
    val media: Hls.Media?, val start: Quality?,
) {
    /** The same with the newest list of segments: another place in time is counted from now. */
    suspend fun fresh(): Opened = try { start?.let { q -> fetch.text(q.url)?.let { (t, b) -> Hls.media(b, t) } }?.takeIf { it.plain }?.let { Opened(fetch, qualities, live, it, start) } ?: this } catch (e: CancellationException) { throw e } catch (e: Exception) { this }

    fun feed(pace: Pace, most: () -> Int, position: () -> Double, buffer: () -> Double, scope: CoroutineScope, from: Quality? = null, behind: Double = 0.0, joins: (Quality, Quality) -> Boolean = { _, _ -> true }): Feed? {
        val first = media ?: return null; val quality = start ?: return null
        return runCatching { Feed(fetch, qualities, quality, first, pace, most, position, buffer, scope, behind, joins).also { f -> if (from != null) f.choose(from); f.open() } }.getOrNull()
    }
}

object LiveStream {
    private val film = Regex("(?i)\\.(mp4|mkv|avi|mov|webm|mp3|m4a|flac|ogg|opus|wav|aac|ts|mpg|mpeg|wmv|flv|m4v)$")

    /** Null when the address is no HLS stream: the engine opens those on its own, as it always did. */
    suspend fun look(url: String, agent: String, referer: String, wish: (List<Quality>) -> Quality?, pace: Pace, most: Int): Opened? {
        if (!url.startsWith("http", true) || film.containsMatchIn(url.substringBefore('?').substringBefore('#'))) return null
        val fetch = Fetcher(Net.client, agent.ifEmpty { Net.AGENT }, referer)
        return try {
            val (text, base) = fetch.text(url) ?: return null
            if (!Hls.isStream(text)) return null
            val master = Hls.master(base, text)
            if (master == null) { val m = Hls.media(base, text) ?: return null; val q = Quality(1, 0, 0, 0, url = url); return Opened(fetch, listOf(q), m.live, m.takeIf { it.plain && it.live && fits(fetch, it, listOf(q)) }, q) }
            if (master.qualities.isEmpty()) return null
            var start = wish(master.qualities) ?: pace.first(master.qualities, most)
            var media: Hls.Media? = null
            // a station may list a quality it does not send at the moment
            for (q in listOf(start) + master.qualities.filter { it != start }.sortedBy { kotlin.math.abs(it.bitrate - start.bitrate) }.take(2)) {
                media = (listOf(q.url) + q.backups).firstNotNullOfOrNull { u -> try { fetch.text(u)?.let { (t, b) -> Hls.media(b, t) } } catch (e: CancellationException) { throw e } catch (e: Exception) { null } }
                if (media != null) { start = q; break }
            }
            if (media == null) return null
            Opened(fetch, master.qualities, media.live, media.takeIf { it.plain && it.live && fits(fetch, it, master.qualities) }, start)
        } catch (e: CancellationException) { throw e } catch (e: Exception) { Note.i("Nava.live", "look: ${e.javaClass.simpleName} ${e.message}"); null }
    }

    /** Whether Nava can carry this stream on its own. Several languages, or codecs a transport stream does not know, are left to the engine. */
    private suspend fun fits(fetch: Fetcher, media: Hls.Media, all: List<Quality>): Boolean {
        if (all.any { it.sound == Hls.SEVERAL }) return false
        val init = media.segments.last().init ?: return all.all { it.sound.isEmpty() }
        return try {
            val head = Mp4(fetch.get(init.url, init.from, init.length) { it.body.bytes() })
            head.whole && head.picture != null && all.map { it.sound }.filter { it.isNotEmpty() }.distinct().all { u ->
                val m = fetch.text(u)?.let { (t, b) -> Hls.media(b, t) }; val i = m?.takeIf { it.plain && it.live }?.segments?.last()?.init
                i != null && Mp4(fetch.get(i.url, i.from, i.length) { it.body.bytes() }).let { it.whole && it.sound != null }
            }
        } catch (e: CancellationException) { throw e } catch (e: Exception) { false }
    }

    /** The quality for a saved wish: "auto", "high", or a height. A height this station does not have means the next one below. */
    fun wish(saved: String, all: List<Quality>, plays: (Quality) -> Boolean = { true }): Quality? {
        val able = all.filter(plays).ifEmpty { all }
        return when {
            saved == "auto" || saved.isEmpty() || all.size < 2 -> null
            saved == "high" -> able.first()
            else -> all.firstOrNull { it.key == saved } ?: saved.substringBefore('p').toIntOrNull()?.let { h -> able.firstOrNull { it.height in 1..h } ?: able.last() }
        }
    }
}
