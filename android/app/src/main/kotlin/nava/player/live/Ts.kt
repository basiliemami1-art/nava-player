package nava.player.live

/** What Nava has to know of an MPEG transport stream: when its picture begins, what it carries, and how two of them are joined. */
object Ts {
    const val PACKET = 188
    const val CLOCK = 90_000L

    /** What a stream carries: the packet numbers of its picture and its sound, by kind. */
    class Layout(val table: Int, val streams: List<Pair<Int, Int>>) {
        val picture: Pair<Int, Int>? get() = streams.firstOrNull { it.first in PICTURE }
        val sound: Pair<Int, Int>? get() = streams.firstOrNull { it.first in SOUND }
    }
    private val PICTURE = setOf(0x01, 0x02, 0x10, 0x1B, 0x24, 0x33)
    private val SOUND = setOf(0x03, 0x04, 0x0F, 0x11, 0x81, 0x87)

    private fun u(b: ByteArray, i: Int) = b[i].toInt() and 0xFF

    /** Where in this packet a time stamp of the picture (or, with [sound], of the sound) stands; -1 when it holds none. */
    private fun stamp(b: ByteArray, i: Int, sound: Boolean): Long {
        if (u(b, i + 1) and 0x40 == 0 || u(b, i + 3) and 0x10 == 0) return -1
        val p = i + 4 + if (u(b, i + 3) and 0x20 != 0) 1 + u(b, i + 4) else 0
        if (p + 14 > i + PACKET || u(b, p) != 0 || u(b, p + 1) != 0 || u(b, p + 2) != 1 || u(b, p + 7) and 0x80 == 0) return -1
        val kind = u(b, p + 3); if (if (sound) kind and 0xE0 != 0xC0 && kind != 0xBD else kind and 0xF0 != 0xE0) return -1
        return ((u(b, p + 9) and 14).toLong() shl 29) + (u(b, p + 10).toLong() shl 22) + ((u(b, p + 11) shr 1).toLong() shl 15) + (u(b, p + 12).toLong() shl 7) + (u(b, p + 13) shr 1)
    }

    /** The time stamp (33 bits, 90 kHz) of the first picture between [from] and [to]; -1 when there is none yet. */
    fun first(b: ByteArray, from: Int, to: Int, sound: Boolean = false): Long {
        var i = from
        while (i + PACKET <= to) { if (u(b, i) != 0x47) return -1; stamp(b, i, sound).let { if (it >= 0) return it }; i += PACKET }
        return -1
    }

    /**
     * How long a segment really lasts (90 kHz), from its first picture to the first of the next one: playlists round their lengths,
     * some to whole seconds. 0 when it cannot be told.
     */
    fun length(b: ByteArray, from: Int, to: Int, sound: Boolean = false): Long {
        var i = from; var base = -1L; var low = 0L; var high = 0L; var n = 0
        while (i + PACKET <= to) {
            val t = stamp(b, i, sound)
            if (t >= 0) { if (base < 0) base = t; val d = ahead(base, t); low = minOf(low, d); high = maxOf(high, d); n++ }
            i += PACKET
        }
        return if (n < 2) 0 else (high - low) * n / (n - 1)
    }

    /** How far time stamp [to] lies after [from], across the place where the counter begins again. */
    fun ahead(from: Long, to: Long): Long { val d = (to - from) % (1L shl 33); return if (d > 1L shl 32) d - (1L shl 33) else if (d < -(1L shl 32)) d + (1L shl 33) else d }

    /** A tenth of a second apart is the same place. */
    fun same(a: Long, b: Long) = a >= 0 && b >= 0 && kotlin.math.abs(ahead(a, b)) <= CLOCK / 10

    /** Reads the two tables at the head of a segment; null when they are not whole between [from] and [to]. */
    fun layout(b: ByteArray, from: Int, to: Int): Layout? {
        var table = -1; val section = java.io.ByteArrayOutputStream(); var want = -1; var i = from
        while (i + PACKET <= to) {
            if (u(b, i) != 0x47) return null
            val pid = (u(b, i + 1) and 31) shl 8 or u(b, i + 2); val begins = u(b, i + 1) and 0x40 != 0
            var p = i + 4 + if (u(b, i + 3) and 0x20 != 0) 1 + u(b, i + 4) else 0; val end = i + PACKET
            if (u(b, i + 3) and 0x10 != 0 && p < end) {
                if (pid == 0 && begins && table < 0) {
                    p += 1 + u(b, p); if (p + 8 > end) return null
                    val last = minOf(end, p + 3 + ((u(b, p + 1) and 15) shl 8 or u(b, p + 2)) - 4); var q = p + 8
                    while (q + 4 <= last) { if ((u(b, q) shl 8 or u(b, q + 1)) != 0) { table = (u(b, q + 2) and 31) shl 8 or u(b, q + 3); break }; q += 4 }
                } else if (pid == table && table > 0) {
                    if (begins) { p += 1 + u(b, p); if (p + 3 > end) return null; section.reset(); want = 3 + ((u(b, p + 1) and 15) shl 8 or u(b, p + 2)) }
                    if (want > 0) { section.write(b, p, minOf(end - p, want - section.size())); if (section.size() >= want) return Layout(table, streams(section.toByteArray())) }
                }
            }
            i += PACKET
        }
        return null
    }

    private fun streams(s: ByteArray): List<Pair<Int, Int>> {
        val out = ArrayList<Pair<Int, Int>>(); var q = 12 + ((u(s, 10) and 15) shl 8 or u(s, 11))
        while (q + 5 <= s.size - 4) { out += u(s, q) to ((u(s, q + 1) and 31) shl 8 or u(s, q + 2)); q += 5 + ((u(s, q + 3) and 15) shl 8 or u(s, q + 4)) }
        return out
    }

    /** Where whole packets begin: some servers put a few foreign bytes before them. -1 when this is no transport stream. */
    fun begin(b: ByteArray, to: Int): Int {
        for (i in 0 until minOf(to, 4096)) if (u(b, i) == 0x47 && (1..3).all { i + it * PACKET >= to || u(b, i + it * PACKET) == 0x47 }) return if (i + PACKET < to) i else -1
        return -1
    }

    /** Packets of nothing: they keep a waiting engine from giving up. */
    val silence = ByteArray(PACKET * 7) { i -> when (i % PACKET) { 0 -> 0x47; 1 -> 0x1F; 2 -> 0xFF.toByte(); 3 -> 0x10; else -> 0xFF.toByte() } }

    /**
     * Makes one stream of the segments of several encoders. Each counts its packets on its own and may give its picture and sound other
     * numbers. Here everything keeps the numbers of the first one: the engine goes on with the same decoder and never hears of the change.
     * [shift] is added to every time stamp: where a station's clock jumps, at an advertisement perhaps, the clock of the stream runs on.
     */
    class Joint(private val first: Layout) {
        var shift = 0L
        private val last = IntArray(8192) { -1 }; private val offset = IntArray(8192) { -1 }; private var way: IntArray? = null

        /** The next segment comes from an encoder with this [layout]. False when its picture or sound is of another kind: those cannot be joined. */
        fun turn(layout: Layout): Boolean {
            if (first.picture?.first != layout.picture?.first || first.sound?.first != layout.sound?.first) return false
            way = if (layout.table == first.table && layout.streams == first.streams) null else IntArray(8192) { NONE }.also { w ->
                layout.picture?.let { w[it.second] = first.picture!!.second }; layout.sound?.let { w[it.second] = first.sound!!.second }
                layout.streams.filter { it != layout.picture && it != layout.sound }.forEach { s -> first.streams.firstOrNull { it.first == s.first && it != first.picture && it != first.sound && it.second !in w }?.let { w[s.second] = it.second } }
            }
            return true
        }

        /** Rewrites one segment in place. Some stations count its packets from nought again; a gap inside it stays visible to the decoder. */
        fun pass(b: ByteArray, from: Int, to: Int) {
            var i = from; offset.fill(-1)
            while (i + PACKET <= to) {
                if (u(b, i) == 0x47) {
                    var pid = (u(b, i + 1) and 31) shl 8 or u(b, i + 2)
                    way?.let { pid = it[pid]; b[i + 1] = ((u(b, i + 1) and 0xE0) or (pid shr 8)).toByte(); b[i + 2] = pid.toByte() }
                    if (pid != NONE) {
                        val flags = u(b, i + 3); val count = flags and 15
                        if (offset[pid] < 0) offset[pid] = if (last[pid] < 0) 0 else (last[pid] + (flags shr 4 and 1) - count) and 15
                        last[pid] = (count + offset[pid]) and 15; b[i + 3] = (flags and 0xF0 or last[pid]).toByte()
                        if (shift != 0L) move(b, i)
                    }
                }
                i += PACKET
            }
        }

        private fun move(b: ByteArray, i: Int) {
            val extra = u(b, i + 3) and 0x20 != 0; val size = if (extra) u(b, i + 4) else 0
            // the clock of the programme itself: 33 bits, then six spare ones and a finer part that stays
            if (extra && size >= 7 && u(b, i + 5) and 0x10 != 0) {
                val p = i + 6; val t = ((u(b, p).toLong() shl 25) or (u(b, p + 1).toLong() shl 17) or (u(b, p + 2).toLong() shl 9) or (u(b, p + 3).toLong() shl 1) or (u(b, p + 4) shr 7).toLong()) + shift and CLOCKS
                b[p] = (t shr 25).toByte(); b[p + 1] = (t shr 17).toByte(); b[p + 2] = (t shr 9).toByte(); b[p + 3] = (t shr 1).toByte(); b[p + 4] = ((u(b, p + 4) and 0x7F) or ((t and 1).toInt() shl 7)).toByte()
            }
            if (u(b, i + 1) and 0x40 == 0 || u(b, i + 3) and 0x10 == 0) return
            val p = i + 4 + if (extra) 1 + size else 0
            if (p + 14 > i + PACKET || u(b, p) != 0 || u(b, p + 1) != 0 || u(b, p + 2) != 1 || u(b, p + 3) !in 0xBD..0xEF || u(b, p + 3) in 0xBE..0xBF || u(b, p + 6) and 0xC0 != 0x80) return
            if (u(b, p + 7) and 0x80 != 0) stampAt(b, p + 9)
            if (u(b, p + 7) and 0x40 != 0 && p + 19 <= i + PACKET) stampAt(b, p + 14)
        }
        private fun stampAt(b: ByteArray, q: Int) {
            val t = ((u(b, q) and 14).toLong() shl 29) + (u(b, q + 1).toLong() shl 22) + ((u(b, q + 2) shr 1).toLong() shl 15) + (u(b, q + 3).toLong() shl 7) + (u(b, q + 4) shr 1) + shift and CLOCKS
            b[q] = ((u(b, q) and 0xF1) or ((t shr 29).toInt() and 14)).toByte(); b[q + 1] = (t shr 22).toByte(); b[q + 2] = ((t shr 14).toInt() and 0xFE or 1).toByte(); b[q + 3] = (t shr 7).toByte(); b[q + 4] = ((t shl 1).toInt() and 0xFE or 1).toByte()
        }
        private companion object { const val NONE = 0x1FFF; const val CLOCKS = (1L shl 33) - 1 }
    }
}
