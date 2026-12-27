package nava.player.subs

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonPrimitive
import nava.player.core.AppJson
import nava.player.core.Net
import nava.player.core.TargetLang
import nava.player.media.MediaEntry
import java.net.URLEncoder
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.channels.FileChannel
import java.util.zip.GZIPInputStream

/** Subtitle files from OpenSubtitles, found by the film's fingerprint first and by its name after that. */
object OnlineSubtitles {
    data class Found(val name: String, val language: String, val languageName: String, val downloads: Int, val rating: Double, val url: String, val exact: Boolean)

    private const val BASE = "https://rest.opensubtitles.org/search/"
    private val CODES = mapOf("fa" to "per", "en" to "eng", "ar" to "ara", "es" to "spa", "fr" to "fre", "de" to "ger", "it" to "ita", "pt" to "por,pob", "ru" to "rus", "uk" to "ukr", "pl" to "pol", "nl" to "dut", "tr" to "tur", "hi" to "hin", "ur" to "urd", "id" to "ind", "vi" to "vie", "zh-CN" to "chi", "ja" to "jpn", "ko" to "kor")

    suspend fun search(query: String, entry: MediaEntry?, fingerprint: Pair<Long, String>?, target: TargetLang): List<Found> = withContext(Dispatchers.IO) {
        // the service takes one language at a time
        val languages = (CODES[target.code]?.split(',').orEmpty() + "eng").distinct()
        val p = entry?.parsed; val out = LinkedHashMap<String, Found>(); var failure: Exception? = null
        val paths = languages.flatMap { l -> buildList {
            fingerprint?.let { add(true to "moviebytesize-${it.first}/moviehash-${it.second}/sublanguageid-$l") }
            val q = URLEncoder.encode(query.lowercase(), "UTF-8")
            if (query.isNotBlank()) add(false to if (p?.isSeries == true) "episode-${p.episode}/query-$q/season-${p.season ?: 1}/sublanguageid-$l" else "query-$q/sublanguageid-$l")
        } }
        val answers = paths.map { (exact, path) -> exact to async { runCatching { AppJson.parseToJsonElement(Net.text(BASE + path, headers = mapOf("X-User-Agent" to "TemporaryUserAgent"))) } } }
        for ((exact, answer) in answers) try {
            val list = answer.await().getOrThrow() as? JsonArray ?: continue
            for (o in list) {
                val e = o as? JsonObject ?: continue
                fun s(k: String) = e[k]?.jsonPrimitive?.contentOrNull ?: ""
                val url = s("SubDownloadLink"); if (url.isEmpty() || s("SubFormat").lowercase() !in setOf("srt", "ass", "ssa", "vtt")) continue
                out.getOrPut(url) { Found(s("SubFileName"), s("ISO639"), s("LanguageName"), s("SubDownloadsCnt").toIntOrNull() ?: 0, s("SubRating").toDoubleOrNull() ?: 0.0, url, exact) }
            }
        } catch (e: java.io.IOException) { failure = e }
        if (out.isEmpty()) failure?.let { throw it }
        out.values.sortedWith(compareByDescending<Found> { target.matches(it.language) }.thenByDescending { it.exact }.thenByDescending { it.downloads })
    }

    suspend fun download(found: Found): ByteArray = withContext(Dispatchers.IO) {
        val raw = Net.bytes(found.url)
        if (raw.size > 2 && raw[0] == 0x1F.toByte() && raw[1] == 0x8B.toByte()) GZIPInputStream(raw.inputStream()).use { it.readBytes() } else raw
    }

    /** OpenSubtitles' fingerprint: the size plus the sum of the first and last 64 KB. */
    fun fingerprint(file: FileChannel): Pair<Long, String>? {
        val size = file.size(); if (size < 131072) return null
        var hash = size
        for (at in longArrayOf(0, size - 65536)) {
            val b = ByteBuffer.allocate(65536).order(ByteOrder.LITTLE_ENDIAN); var pos = at
            while (b.hasRemaining()) { val n = file.read(b, pos); if (n <= 0) break; pos += n }
            b.flip(); while (b.remaining() >= 8) hash += b.long
        }
        return size to String.format("%016x", hash)
    }
}
