package nava.player.subs

import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.channels.FileChannel
import java.util.zip.InflaterInputStream

/**
 * Text subtitles straight out of a Matroska file, so a film's own subtitles can be translated ahead of time. Files that
 * list their subtitles in the index (almost all do) are read in a few hundred small steps; the others are walked through,
 * skipping the picture and sound.
 */
class MkvSubtitles(private val file: FileChannel) {
    private val size = file.size()
    private val buf: ByteBuffer = ByteBuffer.allocate(4096)
    private var bufAt = -1L
    private var pos = 0L

    private class Track(var number: Int = 0, var type: Int = 0, var codec: String = "", var compression: Int = -1, var header: ByteArray? = null)
    private class Raw(val time: Long, val duration: Long, val data: ByteArray)

    /** The text track with Matroska number [number], or null when it is not a text track. */
    fun read(number: Int, cancelled: () -> Boolean = { false }): List<Cue>? {
        if (id() != 0x1A45DFA3L) return null
        skip(vint())
        if (id() != 0x18538067L) return null
        val segSize = vint(); val seg = pos
        val end = if (segSize < 0) size else minOf(size, seg + segSize)
        var scale = 1_000_000.0; var track: Track? = null; var cuesAt = -1L; val raw = ArrayList<Raw>()

        while (pos < end) {
            if (cancelled()) return null
            val at = pos; val id = id(); val len = vint()
            if (id == 0L) break
            val stop = if (len < 0) end else pos + len
            when (id) {
                0x114D9B74L -> seekHead(stop) { target, where -> if (target == 0x1C53BB6BL) cuesAt = seg + where }
                0x1549A966L -> children(stop) { cid, cs -> if (cid == 0x2AD7B1L) { scale = uint(cs).toDouble(); true } else false }
                0x1654AE6BL -> { track = tracks(stop).firstOrNull { it.number == number }; if (track == null || track!!.type != 0x11 || !track!!.codec.startsWith("S_TEXT/")) return null }
                0x1F43B675L -> {
                    val t = track ?: return null
                    if (cuesAt > 0) indexed(cuesAt, seg, t, raw, cancelled)
                    if (raw.isEmpty()) walk(at, end, t, raw, cancelled)
                    return finish(t, raw, scale)
                }
            }
            if (len < 0) return null
            pos = stop
        }
        return track?.let { finish(it, raw, scale) }
    }

    private fun indexed(at: Long, seg: Long, t: Track, out: MutableList<Raw>, cancelled: () -> Boolean) {
        pos = at
        if (id() != 0x1C53BB6BL) return
        val stop = pos + vint(); val places = ArrayList<Pair<Long, Long>>()
        children(stop) { point, plen ->
            if (point != 0xBBL) false else {
                children(pos + plen) { cid, cs ->
                    if (cid != 0xB7L) false else {
                        var trackNo = 0L; var cluster = 0L; var rel = -1L
                        children(pos + cs) { x, xs -> when (x) { 0xF7L -> { trackNo = uint(xs); true } 0xF1L -> { cluster = uint(xs); true } 0xF0L -> { rel = uint(xs); true } else -> false } }
                        if (trackNo == t.number.toLong() && rel >= 0) places += seg + cluster to rel
                        true
                    }
                }
                true
            }
        }
        for ((cluster, rel) in places) {
            if (cancelled()) return
            pos = cluster
            if (id() != 0x1F43B675L) continue
            vint(); val data = pos; var tc = 0L
            // the cluster's own time stands at its beginning
            for (i in 0 until 4) { val cid = id(); val cs = vint(); if (cid == 0xE7L) { tc = uint(cs); break } else skip(cs) }
            pos = data + rel
            block(id(), vint(), t, tc, out)
        }
    }

    private fun walk(from: Long, end: Long, t: Track, out: MutableList<Raw>, cancelled: () -> Boolean) {
        pos = from; var tc = 0L
        while (pos < end) {
            if (cancelled()) return
            val id = id(); val len = vint()
            when {
                id == 0L -> return
                id == 0x1F43B675L -> {}                       // step into the cluster
                id == 0xE7L -> tc = uint(len)
                id == 0xA3L || id == 0xA0L -> { val stop = pos + len; block(id, len, t, tc, out); pos = stop }
                len < 0 -> return
                else -> skip(len)
            }
        }
    }

    private fun block(id: Long, len: Long, t: Track, tc: Long, out: MutableList<Raw>) {
        if (id == 0xA3L) { payload(len, t, tc, -1, out); return }
        if (id != 0xA0L) return
        val stop = pos + len; var dur = -1L; var at = -1L; var bs = 0L
        children(stop) { cid, cs -> when (cid) { 0xA1L -> { at = pos; bs = cs; false } 0x9BL -> { dur = uint(cs); true } else -> false } }
        if (at >= 0) { pos = at; payload(bs, t, tc, dur, out) }
        pos = stop
    }

    private fun payload(len: Long, t: Track, tc: Long, dur: Long, out: MutableList<Raw>) {
        val stop = pos + len
        if (vint() != t.number.toLong()) { pos = stop; return }
        val rel = ((byte() shl 8) or byte()).toShort(); val flags = byte()
        if (flags and 0x06 == 0 && stop - pos in 1..(1 shl 20)) out += Raw(tc + rel, dur, bytes(stop - pos))
        pos = stop
    }

    private fun finish(t: Track, raw: List<Raw>, scale: Double): List<Cue> {
        val sorted = raw.sortedBy { it.time }; val ass = t.codec != "S_TEXT/UTF8" && "ASS" in t.codec || "SSA" in t.codec
        val out = ArrayList<Cue>(raw.size)
        sorted.forEachIndexed { i, r ->
            val data = runCatching { when (t.compression) { 0 -> InflaterInputStream(r.data.inputStream()).use { z -> ByteArrayOutputStream().also { z.copyTo(it) }.toByteArray() }; 3 -> (t.header ?: ByteArray(0)) + r.data; else -> r.data } }.getOrNull() ?: return@forEachIndexed
            var text = data.decodeToString()
            if (ass) text = text.split(',', limit = 9).let { if (it.size == 9) it[8] else text }
            text = SubtitleParser.clean(text, ass)
            if (text.isEmpty()) return@forEachIndexed
            val start = r.time * scale / 1e9
            val end = if (r.duration > 0) (r.time + r.duration) * scale / 1e9 else minOf(sorted.getOrNull(i + 1)?.let { it.time * scale / 1e9 } ?: (start + 4), start + 6)
            out += Cue(start, end, text)
        }
        return SubtitleParser.merge(out)
    }

    private fun seekHead(stop: Long, found: (Long, Long) -> Unit) = children(stop) { cid, cs ->
        if (cid != 0x4DBBL) false else {
            var target = 0L; var where = 0L
            children(pos + cs) { x, xs -> when (x) { 0x53ABL -> { target = uint(xs); true } 0x53ACL -> { where = uint(xs); true } else -> false } }
            found(target, where); true
        }
    }

    private fun tracks(stop: Long): List<Track> {
        val out = ArrayList<Track>()
        children(stop) { cid, cs ->
            if (cid != 0xAEL) false else {
                val t = Track()
                children(pos + cs) { x, xs ->
                    when (x) {
                        0xD7L -> { t.number = uint(xs).toInt(); true }
                        0x83L -> { t.type = uint(xs).toInt(); true }
                        0x86L -> { t.codec = bytes(xs).decodeToString().trimEnd('\u0000'); true }
                        0x6D80L -> { encodings(pos + xs, t); true }
                        else -> false
                    }
                }
                out += t; true
            }
        }
        return out
    }

    private fun encodings(stop: Long, t: Track) {
        while (pos < stop) {
            val id = id(); val len = vint()
            when (id) {
                0x6240L, 0x5034L -> if (id == 0x5034L && t.compression < 0) t.compression = 0
                0x4254L -> t.compression = uint(len).toInt()
                0x4255L -> t.header = bytes(len)
                else -> skip(len)
            }
        }
    }

    /** Visits the elements up to [stop]; [visit] says whether it has read the element itself. */
    private inline fun children(stop: Long, visit: (Long, Long) -> Boolean) {
        while (pos < stop) {
            val id = id(); val len = vint(); val next = pos + len
            if (id == 0L || len < 0) { pos = stop; return }
            visit(id, len)
            pos = next
        }
    }

    // ---- bytes
    private fun byte(): Int {
        if (bufAt < 0 || pos < bufAt || pos >= bufAt + buf.limit()) {
            buf.clear(); bufAt = pos
            if (file.read(buf, pos) <= 0) { bufAt = -1; buf.limit(0); return -1 }
            buf.flip()
        }
        return buf.get((pos++ - bufAt).toInt()).toInt() and 0xFF
    }

    private fun lengthOf(first: Int): Int { for (i in 0 until 8) if (first and (0x80 shr i) != 0) return i + 1; return 0 }

    private fun id(): Long {
        val b = byte(); if (b < 0) return 0
        val n = lengthOf(b); if (n == 0 || n > 4) return 0
        var v = b.toLong(); repeat(n - 1) { v = (v shl 8) or byte().toLong() }
        return v
    }

    /** A size; -1 when the file does not say. */
    private fun vint(): Long {
        val b = byte(); if (b < 0) return 0
        val n = lengthOf(b); if (n == 0) return 0
        val mask = 0xFF shr n; var v = (b and mask).toLong(); var ones = v == mask.toLong()
        repeat(n - 1) { val x = byte(); v = (v shl 8) or x.toLong(); ones = ones && x == 0xFF }
        return if (ones) -1 else v
    }

    private fun uint(len: Long): Long { var v = 0L; for (i in 0 until len) v = (v shl 8) or byte().toLong(); return v }
    private fun skip(len: Long) { if (len > 0) pos += len }
    private fun bytes(len: Long): ByteArray {
        val out = ByteBuffer.allocate(len.toInt()); var at = pos
        while (out.hasRemaining()) { val n = file.read(out, at); if (n <= 0) break; at += n }
        pos += len
        return out.array()
    }
}
