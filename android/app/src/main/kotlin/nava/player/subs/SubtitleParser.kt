package nava.player.subs

import java.nio.ByteBuffer
import java.nio.charset.Charset
import java.nio.charset.CodingErrorAction

/** One line on the screen. */
data class Cue(val start: Double, val end: Double, val text: String)

object SubtitleParser {
    private val arrow = Regex("""(\d{1,3}:)?(\d{1,2}):(\d{1,2})[.,](\d{1,3})\s*-->\s*(\d{1,3}:)?(\d{1,2}):(\d{1,2})[.,](\d{1,3})""")
    private val html = Regex("""</?[a-zA-Z][^>]*>|<\d+:\d+[^>]*>""")
    private val override = Regex("""\{[^}]*\}""")
    private val drawing = Regex("""\\p[1-9]""")
    private val blank = Regex("""[ \t\u00A0]+""")

    fun parse(bytes: ByteArray, name: String): List<Cue> = parse(decode(bytes), name)

    fun parse(content: String, name: String): List<Cue> {
        val text = content.removePrefix("\uFEFF").replace("\r\n", "\n").replace('\r', '\n')
        val ass = name.endsWith(".ass", true) || name.endsWith(".ssa", true) || "\n[Events]" in text
        val cues = if (ass) ass(text) else arrows(text)
        return merge(cues.sortedBy { it.start })
    }

    private fun arrows(text: String): List<Cue> {
        val lines = text.split('\n'); val out = ArrayList<Cue>(); var i = 0
        while (i < lines.size) {
            val m = arrow.find(lines[i])
            if (m == null) { i++; continue }
            val g = m.groupValues; i++
            val body = StringBuilder()
            while (i < lines.size && lines[i].isNotBlank() && !arrow.containsMatchIn(lines[i])) { if (body.isNotEmpty()) body.append('\n'); body.append(lines[i]); i++ }
            // a file without empty lines: the next number belongs to the next cue
            if (i < lines.size && arrow.containsMatchIn(lines[i])) body.toString().substringAfterLast('\n').let { if (it.trim().all(Char::isDigit)) body.setLength((body.length - it.length - 1).coerceAtLeast(0)) }
            val clean = clean(body.toString(), false)
            if (clean.isNotEmpty()) out += Cue(stamp(g[1], g[2], g[3], g[4]), stamp(g[5], g[6], g[7], g[8]), clean)
        }
        return out
    }

    private fun stamp(h: String, m: String, s: String, f: String) =
        (h.trimEnd(':').toIntOrNull() ?: 0) * 3600.0 + m.toInt() * 60 + s.toInt() + f.padEnd(3, '0').toInt() / 1000.0

    private fun ass(text: String): List<Cue> {
        var format = listOf("Layer", "Start", "End", "Style", "Name", "MarginL", "MarginR", "MarginV", "Effect", "Text"); var events = false
        val out = ArrayList<Cue>()
        for (line in text.lineSequence()) {
            if (line.startsWith("[")) events = line.trim().equals("[Events]", true)
            else if (events && line.startsWith("Format:", true)) format = line.substringAfter(':').split(',').map { it.trim() }
            else if (events && line.startsWith("Dialogue:", true)) {
                val f = line.substringAfter(':').trim().split(',', limit = format.size)
                if (f.size < format.size) continue
                fun v(n: String) = f.getOrNull(format.indexOfFirst { it.equals(n, true) }) ?: ""
                val clean = clean(v("Text"), true)
                if (clean.isNotEmpty()) out += Cue(assTime(v("Start")), assTime(v("End")), clean)
            }
        }
        return out
    }

    private fun assTime(s: String): Double = s.trim().split(':').let { p -> if (p.size < 3) 0.0 else (p[0].toIntOrNull() ?: 0) * 3600.0 + (p[1].toIntOrNull() ?: 0) * 60 + (p[2].toDoubleOrNull() ?: 0.0) }

    fun clean(raw: String, ass: Boolean): String {
        var s = raw
        if (ass) { if (drawing.containsMatchIn(s)) return ""; s = s.replace("\\N", "\n").replace("\\n", " ").replace("\\h", " ") }
        s = override.replace(s, "")
        s = html.replace(s, "")
        s = s.replace("&amp;", "&").replace("&lt;", "<").replace("&gt;", ">").replace("&nbsp;", " ").replace("&quot;", "\"").replace("&#39;", "'").replace("\u200B", "").replace("\u202A", "").replace("\u202B", "").replace("\u202C", "")
        return s.lines().map { blank.replace(it, " ").trim() }.filter { it.isNotEmpty() }.joinToString("\n")
    }

    /** Styled files repeat a line in several layers; two speakers at the same moment become one cue. */
    fun merge(cues: List<Cue>): List<Cue> {
        val out = ArrayList<Cue>(cues.size)
        for (c in cues) {
            val end = if (c.end > c.start) c.end else c.start + 2
            val last = out.lastOrNull()
            if (last != null && c.start - last.start < 0.02) {
                if (c.text !in last.text) out[out.lastIndex] = last.copy(end = maxOf(last.end, end), text = last.text + "\n" + c.text)
            } else out += c.copy(end = end)
        }
        return out
    }

    /** UTF-8 or UTF-16 when the bytes say so; else the old Persian and Arabic code page, or the Western one. */
    fun decode(b: ByteArray): String {
        if (b.size >= 2 && b[0] == 0xFF.toByte() && b[1] == 0xFE.toByte()) return String(b, Charsets.UTF_16LE)
        if (b.size >= 2 && b[0] == 0xFE.toByte() && b[1] == 0xFF.toByte()) return String(b, Charsets.UTF_16BE)
        runCatching {
            return Charsets.UTF_8.newDecoder().onMalformedInput(CodingErrorAction.REPORT).onUnmappableCharacter(CodingErrorAction.REPORT).decode(ByteBuffer.wrap(b)).toString()
        }
        val arabic = String(b, Charset.forName("windows-1256"))
        val letters = arabic.count { it in '\u0621'..'\u06CC' }
        return if (letters > arabic.count { it in 'a'..'z' || it in 'A'..'Z' } / 2) arabic else String(b, Charset.forName("windows-1252"))
    }

    /** The cue shown at a moment; -1 between lines. */
    fun indexAt(cues: List<Cue>, time: Double): Int {
        val i = lastStarted(cues, time)
        return if (i >= 0 && time < cues[i].end) i else -1
    }

    fun lastStarted(cues: List<Cue>, time: Double): Int {
        var lo = 0; var hi = cues.size - 1; var at = -1
        while (lo <= hi) { val mid = (lo + hi) ushr 1; if (cues[mid].start <= time) { at = mid; lo = mid + 1 } else hi = mid - 1 }
        return at
    }

    fun toSrt(cues: List<Cue>, text: (Int) -> String): String = buildString {
        fun f(s: Double): String { val ms = (s * 1000).toLong(); return String.format(java.util.Locale.ROOT, "%02d:%02d:%02d,%03d", ms / 3600000, ms / 60000 % 60, ms / 1000 % 60, ms % 1000) }
        cues.forEachIndexed { i, c -> append(i + 1).append('\n').append(f(c.start)).append(" --> ").append(f(c.end)).append('\n').append(text(i)).append("\n\n") }
    }
}
