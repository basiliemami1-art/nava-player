package nava.player.tv

import org.xml.sax.Attributes
import org.xml.sax.InputSource
import org.xml.sax.SAXException
import org.xml.sax.helpers.DefaultHandler
import java.io.BufferedInputStream
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.util.zip.GZIPInputStream
import java.util.zip.GZIPOutputStream
import javax.xml.parsers.SAXParserFactory

/** Something a station shows, in milliseconds since 1970. */
data class Programme(val from: Long, val to: Long, val title: String, val about: String = "") {
    fun progress(time: Long): Float = ((time - from).toFloat() / (to - from).coerceAtLeast(1)).coerceIn(0f, 1f)
}

/**
 * Television guides in the XMLTV format. Such a file can hold thousands of stations for two weeks, so it is read as it comes in,
 * and only the hours around now of the stations somebody has in the list are kept.
 */
class Guide(private val programmes: Map<String, List<Programme>> = emptyMap(), private val names: Map<String, String> = emptyMap()) {
    val isEmpty: Boolean get() = programmes.isEmpty()
    val stations: Int get() = programmes.size
    val end: Long = programmes.values.maxOfOrNull { it.last().to } ?: 0

    fun of(c: Channel): List<Programme> = programmes[c.id.lowercase()].orEmpty().ifEmpty { programmes[names[plain(c.name)]].orEmpty() }
    fun now(c: Channel, time: Long): Programme? = of(c).let { l -> l.binarySearch { when { it.to <= time -> -1; it.from > time -> 1; else -> 0 } }.takeIf { it >= 0 }?.let(l::get) }
    fun next(c: Channel, time: Long): Programme? = of(c).firstOrNull { it.from > time }

    fun save(file: File) {
        val temp = File(file.path + ".tmp"); file.parentFile?.mkdirs()
        GZIPOutputStream(temp.outputStream()).bufferedWriter().use { w ->
            names.forEach { (n, id) -> w.write("@\t$n\t$id\n") }
            programmes.forEach { (id, l) -> w.write("#\t$id\n"); l.forEach { w.write("${it.from}\t${it.to}\t${it.title}\t${it.about}\n") } }
        }
        if (!temp.renameTo(file)) { file.delete(); temp.renameTo(file) }
    }

    companion object {
        fun load(file: File): Guide {
            val names = HashMap<String, String>(); val all = LinkedHashMap<String, MutableList<Programme>>(); var list: MutableList<Programme>? = null
            try {
                GZIPInputStream(file.inputStream()).bufferedReader().useLines { lines -> for (l in lines) { val p = l.split('\t'); when {
                    p[0] == "@" && p.size > 2 -> names[p[1]] = p[2]
                    p[0] == "#" && p.size > 1 -> list = all.getOrPut(p[1]) { ArrayList() }
                    p.size > 3 -> list?.add(Programme(p[0].toLong(), p[1].toLong(), p[2], p[3]))
                } } }
            } catch (e: IOException) { return Guide() } catch (e: NumberFormatException) { return Guide() }
            return Guide(all.filterValues { it.isNotEmpty() }, names)
        }

        /** "BBC One HD (1080p)" and "bbc one" are the same station. */
        fun plain(name: String): String = name.lowercase().replace(Regex("[\\[(][^\\])]*[\\])]"), " ").split(Regex("[^\\p{L}\\p{N}+]+")).filter { it.isNotEmpty() && it !in SIZES }.joinToString("").replace('ي', 'ی').replace('ك', 'ک')
        private val SIZES = setOf("hd", "fhd", "uhd", "sd", "4k", "8k", "hevc", "h265", "h264")

        /** [language] is preferred where a title stands in several. What was read before a mistake in the file is kept. */
        fun read(input: InputStream, channels: List<Channel>, language: String, from: Long, to: Long): Guide {
            val source = BufferedInputStream(input, 1 shl 16); source.mark(4); val zipped = source.read() == 0x1F && source.read() == 0x8B; source.reset()
            val reader = Reader(channels.mapNotNullTo(HashSet()) { it.id.lowercase().ifEmpty { null } }, channels.mapTo(HashSet()) { plain(it.name) }, language, from, to)
            try { SAXParserFactory.newInstance().newSAXParser().parse(if (zipped) GZIPInputStream(source, 1 shl 16) else source, reader) }
            catch (e: SAXException) { if (reader.found.isEmpty()) throw IOException("not a guide") } catch (e: IOException) { if (reader.found.isEmpty()) throw e }
            return Guide(reader.found.mapValues { (_, l) -> tidy(l) }.filterValues { it.isNotEmpty() }, reader.names)
        }

        /** In order, without what is told twice, and with an end where the file has none. */
        private fun tidy(all: List<Programme>): List<Programme> {
            val out = ArrayList<Programme>(all.size); val l = all.sortedBy { it.from }
            for ((i, p) in l.withIndex()) {
                val next = l.getOrNull(i + 1)?.from ?: Long.MAX_VALUE; if (next == p.from) continue
                out += p.copy(to = minOf(if (p.to > p.from) p.to else p.from + 3600_000, next))
            }
            return out
        }

        /** "20261228193000 +0330"; without a zone it is the time in Greenwich. */
        fun moment(s: String): Long {
            val d = s.takeWhile { it.isDigit() }; if (d.length < 8) return 0
            fun n(a: Int, b: Int) = if (d.length >= b) d.substring(a, b).toInt() else 0
            val time = try { java.time.LocalDateTime.of(n(0, 4), n(4, 6), n(6, 8), n(8, 10), n(10, 12), minOf(59, n(12, 14))).toEpochSecond(java.time.ZoneOffset.UTC) } catch (e: java.time.DateTimeException) { return 0 }
            val z = Regex("([+-])(\\d{2}):?(\\d{2})").find(s, d.length)?.groupValues
            return (time - if (z == null) 0 else (z[2].toInt() * 3600 + z[3].toInt() * 60) * if (z[1] == "-") -1 else 1) * 1000
        }
    }

    private class Reader(val ids: Set<String>, val wanted: Set<String>, val language: String, val from: Long, val to: Long) : DefaultHandler() {
        val found = LinkedHashMap<String, MutableList<Programme>>(); val names = HashMap<String, String>()
        private val extra = HashSet<String>(); private var count = 0
        private var channel = ""; private var programme = ""; private var start = 0L; private var stop = 0L; private var title = ""; private var about = ""; private var best = false; private var aboutBest = false
        private var text: StringBuilder? = null; private var right = false

        // a guide has no business opening other files or addresses
        override fun resolveEntity(publicId: String?, systemId: String?) = InputSource(java.io.StringReader(""))

        override fun startElement(uri: String?, local: String?, q: String?, a: Attributes) {
            when (q?.ifEmpty { local } ?: local) {
                "channel" -> channel = a.getValue("id")?.lowercase() ?: ""
                "display-name" -> if (channel.isNotEmpty()) text = StringBuilder()
                "programme" -> {
                    val id = a.getValue("channel")?.lowercase() ?: ""; programme = ""
                    if (id in ids || id in extra) { start = moment(a.getValue("start") ?: ""); stop = moment(a.getValue("stop") ?: ""); if (start in 1..to && (if (stop > 0) stop else start + 3 * 3600_000) >= from) { programme = id; title = ""; about = ""; best = false; aboutBest = false } }
                }
                "title", "desc" -> if (programme.isNotEmpty()) { text = StringBuilder(); right = a.getValue("lang")?.startsWith(language, true) == true }
            }
        }
        override fun characters(ch: CharArray, s: Int, n: Int) { text?.let { if (it.length < 600) it.append(ch, s, n) } }
        override fun endElement(uri: String?, local: String?, q: String?) {
            val t = text?.toString()?.replace(Regex("\\s+"), " ")?.trim() ?: ""
            when (q?.ifEmpty { local } ?: local) {
                "display-name" -> { val n = plain(t); if (n in wanted && channel !in ids) extra += channel; if (n in wanted) names.putIfAbsent(n, channel); text = null }
                "channel" -> channel = ""
                "title" -> { if (programme.isNotEmpty() && (title.isEmpty() || right && !best)) { title = t.take(160); best = right }; text = null }
                "desc" -> { if (programme.isNotEmpty() && (about.isEmpty() || right && !aboutBest)) { about = t.take(400); aboutBest = right }; text = null }
                "programme" -> { if (programme.isNotEmpty() && title.isNotEmpty()) { found.getOrPut(programme) { ArrayList() } += Programme(start, stop, title, about); if (++count > MOST) throw SAXException("enough") }; programme = "" }
            }
        }
        private companion object { const val MOST = 60_000 }
    }
}
