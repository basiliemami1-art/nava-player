package nava.player.live

import java.io.ByteArrayOutputStream

/**
 * Newer stations send their segments as pieces of MP4 (CMAF). An MP4 cannot change its picture's size on the way, a transport stream can.
 * This writes the one as the other: nothing is decoded, only the wrapping changes.
 */
class Mp4(init: ByteArray) {
    class Track(val id: Int, val scale: Long, val kind: Int, val lead: ByteArray, val nal: Int, val config: IntArray, val length: Int, val size: Int)
    class Sample(val track: Track, val at: Int, val size: Int, val dts: Long, val pts: Long, val key: Boolean)

    val tracks: List<Track>
    /** False when there is a picture or a sound in it that a transport stream of ours cannot carry. */
    var whole = true; private set

    init {
        val b = init; val found = ArrayList<Track>(); val defaults = HashMap<Int, Pair<Int, Int>>()
        boxes(b, 0, b.size) { type, from, to -> if (type == MOOV) boxes(b, from, to) { t, f, e ->
            if (t == TRAK) track(b, f, e)?.let { found += it }
            if (t == MVEX) boxes(b, f, e) { x, p, _ -> if (x == TREX) defaults[i32(b, p + 4)] = i32(b, p + 12) to i32(b, p + 16) }
        } }
        tracks = found.map { t -> defaults[t.id]?.let { (l, s) -> Track(t.id, t.scale, t.kind, t.lead, t.nal, t.config, l, s) } ?: t }
    }

    val picture: Track? get() = tracks.firstOrNull { it.kind == AVC || it.kind == HEVC }
    val sound: Track? get() = tracks.firstOrNull { it.kind != AVC && it.kind != HEVC }

    private fun track(b: ByteArray, from: Int, to: Int): Track? {
        var id = 0; var scale = 90_000L; var made: Track? = null
        boxes(b, from, to) { t, f, e ->
            if (t == TKHD) id = i32(b, f + if (b[f].toInt() == 1) 20 else 12)
            if (t == MDIA) boxes(b, f, e) { m, mf, me ->
                if (m == MDHD) scale = (i32(b, mf + if (b[mf].toInt() == 1) 20 else 12).toLong() and 0xFFFFFFFFL).coerceAtLeast(1)
                if (m == MINF) boxes(b, mf, me) { n, nf, ne -> if (n == STBL) boxes(b, nf, ne) { s, sf, se -> if (s == STSD) boxes(b, sf + 8, se) { entry, ef, ee -> if (made == null) { made = sample(b, entry, ef, ee, id, scale); if (made == null && name(entry) !in SILENT) whole = false } } } }
            }
        }
        return made
    }

    private fun sample(b: ByteArray, entry: Int, from: Int, to: Int, id: Int, scale: Long): Track? {
        val name = name(entry)
        if (name in setOf("encv", "enca")) throw java.io.IOException("encrypted")
        when (name) {
            "avc1", "avc3", "hvc1", "hev1", "dvh1", "dvhe" -> {
                var track: Track? = null
                boxes(b, from + 78, to) { t, f, _ ->
                    val out = ByteArrayOutputStream(); fun unit(p: Int, n: Int) { out.write(MARK); out.write(b, p, n) }
                    if (name(t) == "avcC") {
                        var p = f + 6; repeat(b[f + 5].toInt() and 31) { val n = i16(b, p); unit(p + 2, n); p += 2 + n }
                        val more = b[p++].toInt() and 255; repeat(more) { val n = i16(b, p); unit(p + 2, n); p += 2 + n }
                        track = Track(id, scale, AVC, out.toByteArray(), (b[f + 4].toInt() and 3) + 1, IntArray(0), 0, 0)
                    } else if (name(t) == "hvcC") {
                        var p = f + 23; repeat(b[f + 22].toInt() and 255) { p++; val count = i16(b, p); p += 2; repeat(count) { val n = i16(b, p); unit(p + 2, n); p += 2 + n } }
                        track = Track(id, scale, HEVC, out.toByteArray(), (b[f + 21].toInt() and 3) + 1, IntArray(0), 0, 0)
                    }
                }
                return track
            }
            "mp4a" -> {
                var track: Track? = null
                boxes(b, from + 28, to) { t, f, e -> if (name(t) == "esds") {
                    // the decoder's own description lies behind a few nested tags of variable length
                    var p = f + 4
                    while (p < e) {
                        val tag = b[p++].toInt() and 255; var n = 0; do { val x = b[p++].toInt() and 255; n = n shl 7 or (x and 127) } while (x and 128 != 0)
                        when (tag) { 3 -> { val flags = b[p + 2].toInt(); p += 3; if (flags and 0x80 != 0) p += 2; if (flags and 0x40 != 0) p += 1 + (b[p].toInt() and 255); if (flags and 0x20 != 0) p += 2 }
                            4 -> { if (b[p].toInt() and 255 != 0x40) return@boxes; p += 13 }
                            5 -> {
                                val x = (b[p].toInt() and 255 shl 8) or (b[p + 1].toInt() and 255); val kind = x shr 11; val rate = x shr 7 and 15; val channels = x shr 3 and 15
                                if (rate < 13) track = Track(id, scale, AAC, ByteArray(0), 0, intArrayOf(if (kind in 1..4) kind - 1 else 1, rate, channels), 0, 0)
                                return@boxes
                            }
                            else -> p += n }
                    }
                } }
                return track
            }
            "ac-3" -> return Track(id, scale, AC3, ByteArray(0), 0, IntArray(0), 0, 0)
            "ec-3" -> return Track(id, scale, EAC3, ByteArray(0), 0, IntArray(0), 0, 0)
        }
        return null
    }

    /** The samples between 0 and [end] that are described there; those whose bytes have not come yet are left out. */
    fun samples(b: ByteArray, end: Int): List<Sample> {
        val out = ArrayList<Sample>()
        boxes(b, 0, end) { type, moof, stop -> if (type == MOOF) boxes(b, moof, stop) { t, f, e -> if (t == TRAF) {
            var track: Track? = null; var base = moof - 8; var length = 0; var size = 0; var flags = 0; var time = 0L; var at = -1; var known = true
            boxes(b, f, e) { x, p, _ -> when (x) {
                TFHD -> { val g = i32(b, p) and 0xFFFFFF; track = tracks.firstOrNull { it.id == i32(b, p + 4) }; var q = p + 8; if (g and 1 != 0) { base = (i32(b, q).toLong() shl 32 or (i32(b, q + 4).toLong() and 0xFFFFFFFFL)).toInt(); known = base in 0..end; q += 8 }; if (g and 2 != 0) q += 4
                    length = track?.length ?: 0; size = track?.size ?: 0; if (g and 8 != 0) { length = i32(b, q); q += 4 }; if (g and 16 != 0) { size = i32(b, q); q += 4 }; if (g and 32 != 0) flags = i32(b, q) }
                TFDT -> time = if (b[p].toInt() == 1) i32(b, p + 4).toLong() shl 32 or (i32(b, p + 8).toLong() and 0xFFFFFFFFL) else i32(b, p + 4).toLong() and 0xFFFFFFFFL
                TRUN -> track?.takeIf { known }?.let { tr ->
                    val g = i32(b, p) and 0xFFFFFF; val n = i32(b, p + 4); var q = p + 8; if (g and 1 != 0) { at = base + i32(b, q); q += 4 } else if (at < 0) at = base
                    var first: Int? = null; if (g and 4 != 0) { first = i32(b, q); q += 4 }
                    for (i in 0 until n) {
                        var l = length; var s = size; var fl = if (i == 0) first ?: flags else flags; var c = 0
                        if (g and 0x100 != 0) { l = i32(b, q); q += 4 }; if (g and 0x200 != 0) { s = i32(b, q); q += 4 }; if (g and 0x400 != 0) { fl = i32(b, q); q += 4 }; if (g and 0x800 != 0) { c = i32(b, q); q += 4 }
                        val picture = tr.kind == AVC || tr.kind == HEVC
                        if (at >= 0 && s > 0 && at + s <= end) out += Sample(tr, at, s, ticks(time, tr.scale), ticks(time + c, tr.scale), !picture || fl and 0x10000 == 0)
                        at += s; time += l
                    }
                }
            } }
        } } }
        return out
    }

    companion object {
        const val AVC = 0x1B; const val HEVC = 0x24; const val AAC = 0x0F; const val AC3 = 0x81; const val EAC3 = 0x87
        /** Room before the first picture, so that no time stamp falls below zero. */
        private const val START = 900_000L
        /** Stations count from 1970 sometimes: the multiplication alone would not fit. */
        private fun ticks(time: Long, scale: Long) = time.floorDiv(scale) * 90_000 + time.mod(scale) * 90_000 / scale + START
        private val SILENT = setOf("stpp", "wvtt", "tx3g", "sbtt", "metx", "mett", "urim", "tmcd", "c608", "c708")
        private val MARK = byteArrayOf(0, 0, 0, 1)
        private fun code(s: String) = (s[0].code shl 24) or (s[1].code shl 16) or (s[2].code shl 8) or s[3].code
        private fun name(t: Int) = "" + (t ushr 24).toChar() + (t shr 16 and 255).toChar() + (t shr 8 and 255).toChar() + (t and 255).toChar()
        private val MOOV = code("moov"); private val TRAK = code("trak"); private val MVEX = code("mvex"); private val TREX = code("trex"); private val TKHD = code("tkhd"); private val MDIA = code("mdia"); private val MDHD = code("mdhd")
        private val MINF = code("minf"); private val STBL = code("stbl"); private val STSD = code("stsd"); private val MOOF = code("moof"); private val TRAF = code("traf"); private val TFHD = code("tfhd"); private val TFDT = code("tfdt"); private val TRUN = code("trun")
        private fun i16(b: ByteArray, p: Int) = (b[p].toInt() and 255 shl 8) or (b[p + 1].toInt() and 255)
        private fun i32(b: ByteArray, p: Int) = (i16(b, p) shl 16) or i16(b, p + 2)

        /** Several pieces of sound as one. */
        fun join(all: List<Pair<ByteArray, List<Sample>>>): Pair<ByteArray, List<Sample>> {
            if (all.size == 1) return all[0]
            val out = ByteArrayOutputStream(all.sumOf { p -> p.second.sumOf { it.size } }); val list = ArrayList<Sample>()
            for ((b, samples) in all) for (s in samples) { list += Sample(s.track, out.size(), s.size, s.dts, s.pts, s.key); out.write(b, s.at, s.size) }
            return out.toByteArray() to list
        }

        private inline fun boxes(b: ByteArray, from: Int, to: Int, each: (type: Int, from: Int, to: Int) -> Unit) {
            var p = from
            while (p + 8 <= to) {
                var size = i32(b, p).toLong() and 0xFFFFFFFFL; var head = 8
                if (size == 1L && p + 16 <= to) { size = i32(b, p + 8).toLong() shl 32 or (i32(b, p + 12).toLong() and 0xFFFFFFFFL); head = 16 } else if (size == 0L) size = (to - p).toLong()
                if (size < head) return
                val end = p + size
                // a box that has not come whole is only worth looking into when it holds pictures and sound
                if (end > to) return
                each(i32(b, p + 4), p + head, end.toInt()); p = end.toInt()
            }
        }

        /** One segment as a transport stream: what was read from its files, in the order of its time stamps. */
        fun write(pictures: Pair<ByteArray, List<Sample>>?, sounds: Pair<ByteArray, List<Sample>>?): ByteArray {
            val video = pictures?.second?.filter { it.track.kind == AVC || it.track.kind == HEVC } ?: emptyList(); val audio = sounds?.second?.filter { it.track.kind != AVC && it.track.kind != HEVC } ?: emptyList()
            val out = Writer(((pictures?.first?.size ?: 0) + (sounds?.first?.size ?: 0)) * 11 / 10 + 4096); val v = video.firstOrNull()?.track; val a = audio.firstOrNull()?.track
            out.tables(v?.kind, a?.kind)
            var j = 0
            fun sound(until: Long) { while (j < audio.size && audio[j].dts <= until) { val n = minOf(4, audio.size - j); out.sound(sounds!!.first, audio.subList(j, j + n)); j += n } }
            for (s in video) { sound(s.dts); out.picture(pictures!!.first, s) }
            sound(Long.MAX_VALUE)
            return out.bytes()
        }

        private class Writer(size: Int) {
            private var b = ByteArray(size); private var n = 0; private val counts = IntArray(3); private val body = object : ByteArrayOutputStream(1 shl 16) { fun raw(): ByteArray = buf }
            private val table = 0x1000; private val pids = intArrayOf(0x100, 0x101)
            fun bytes() = b.copyOf(n)
            private fun room() { if (n + 188 > b.size) b = b.copyOf(b.size * 3 / 2 + 188) }

            fun tables(video: Int?, audio: Int?) {
                section(0, byteArrayOf(0, 0xB0.toByte(), 13, 0, 1, 0xC1.toByte(), 0, 0, 0, 1, (0xE0 or (table shr 8)).toByte(), table.toByte()))
                val s = ByteArrayOutputStream(); val list = listOfNotNull(video?.let { it to pids[0] }, audio?.let { it to pids[1] }); val clock = list.first().second
                s.write(byteArrayOf(2, 0xB0.toByte(), (13 + 5 * list.size).toByte(), 0, 1, 0xC1.toByte(), 0, 0, (0xE0 or (clock shr 8)).toByte(), clock.toByte(), 0xF0.toByte(), 0))
                list.forEach { (k, p) -> s.write(byteArrayOf(k.toByte(), (0xE0 or (p shr 8)).toByte(), p.toByte(), 0xF0.toByte(), 0)) }
                section(table, s.toByteArray())
            }

            private fun section(pid: Int, s: ByteArray) {
                room(); b.fill(-1, n, n + 188); b[n] = 0x47; b[n + 1] = (0x40 or (pid shr 8)).toByte(); b[n + 2] = pid.toByte(); b[n + 3] = 0x10; b[n + 4] = 0; s.copyInto(b, n + 5)
                var c = -1; for (x in s) { c = c xor (x.toInt() shl 24); repeat(8) { c = if (c < 0) c shl 1 xor 0x04C11DB7 else c shl 1 } }
                for (i in 0..3) b[n + 5 + s.size + i] = (c ushr (24 - 8 * i)).toByte(); n += 188
            }

            fun picture(from: ByteArray, s: Sample) {
                val t = s.track; body.reset(); header(0xE0, 0, s.pts, s.dts)
                body.write(if (t.kind == AVC) byteArrayOf(0, 0, 0, 1, 9, 0xF0.toByte()) else byteArrayOf(0, 0, 0, 1, 0x46, 1, 0x50)); if (s.key) body.write(t.lead)
                var p = s.at; val end = s.at + s.size
                while (p + t.nal <= end) { var size = 0; repeat(t.nal) { size = size shl 8 or (from[p++].toInt() and 255) }; if (size <= 0 || p + size > end) break
                    val kind = if (t.kind == AVC) from[p].toInt() and 31 else from[p].toInt() shr 1 and 63; if (kind != if (t.kind == AVC) 9 else 35) { body.write(MARK); body.write(from, p, size) }; p += size }
                packets(0, s.dts)
            }

            fun sound(from: ByteArray, all: List<Sample>) {
                body.reset(); val t = all[0].track; val whole = all.sumOf { it.size + if (t.kind == AAC) 7 else 0 }; header(if (t.kind == AAC) 0xC0 else 0xBD, whole, all[0].pts, null)
                for (s in all) {
                    if (t.kind == AAC) { val (profile, rate, channels) = t.config; val l = s.size + 7
                        body.write(byteArrayOf(-1, 0xF1.toByte(), (profile shl 6 or (rate shl 2) or (channels shr 2)).toByte(), ((channels and 3 shl 6) or (l shr 11)).toByte(), (l shr 3).toByte(), ((l and 7 shl 5) or 0x1F).toByte(), 0xFC.toByte())) }
                    body.write(from, s.at, s.size)
                }
                packets(1, null)
            }

            private fun header(id: Int, size: Int, pts: Long, dts: Long?) {
                val both = dts != null && dts != pts; val extra = if (both) 10 else 5; val l = if (size == 0) 0 else (size + 3 + extra).takeIf { it < 65536 } ?: 0
                body.write(byteArrayOf(0, 0, 1, id.toByte(), (l shr 8).toByte(), l.toByte(), 0x84.toByte(), (if (both) 0xC0 else 0x80).toByte(), extra.toByte())); stamp(if (both) 3 else 2, pts); if (both) stamp(1, dts!!)
            }
            private fun stamp(mark: Int, time: Long) { val t = time and ((1L shl 33) - 1); body.write(byteArrayOf((mark shl 4 or ((t shr 29).toInt() and 14) or 1).toByte(), (t shr 22).toByte(), ((t shr 14).toInt() and 0xFE or 1).toByte(), (t shr 7).toByte(), ((t shl 1).toInt() and 0xFE or 1).toByte())) }

            private fun packets(which: Int, clock: Long?) {
                val d = body.raw(); val size = body.size(); var p = 0; val pid = pids[which]
                while (p < size) {
                    room(); val pcr = p == 0 && clock != null; var extra = if (pcr) 8 else 0; val left = size - p; if (left < 184 - extra) extra = 184 - left
                    b[n] = 0x47; b[n + 1] = ((if (p == 0) 0x40 else 0) or (pid shr 8)).toByte(); b[n + 2] = pid.toByte(); b[n + 3] = ((if (extra > 0) 0x30 else 0x10) or (counts[which]++ and 15)).toByte()
                    if (extra > 0) { b[n + 4] = (extra - 1).toByte(); if (extra > 1) { b.fill(-1, n + 5, n + 4 + extra); b[n + 5] = if (pcr) 0x10 else 0; if (pcr) { val t = clock!! and ((1L shl 33) - 1); b[n + 6] = (t shr 25).toByte(); b[n + 7] = (t shr 17).toByte(); b[n + 8] = (t shr 9).toByte(); b[n + 9] = (t shr 1).toByte(); b[n + 10] = ((t and 1).toInt() shl 7 or 0x7E).toByte(); b[n + 11] = 0 } } }
                    val take = 184 - extra; System.arraycopy(d, p, b, n + 4 + extra, take); p += take; n += 188
                }
            }
        }
    }
}
