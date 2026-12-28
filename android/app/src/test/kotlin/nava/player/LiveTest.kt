package nava.player

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.runBlocking
import nava.player.live.Feed
import nava.player.live.Fetcher
import nava.player.live.Hls
import nava.player.live.LiveStream
import nava.player.live.Pace
import nava.player.live.Quality
import nava.player.live.Ts
import okhttp3.OkHttpClient
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.net.URL
import java.util.concurrent.ConcurrentLinkedQueue
import kotlin.concurrent.thread

/** A television station in memory: segments of real transport stream packets with time stamps, published as time goes on. */
private class Station(val shift: Map<String, Long> = emptyMap(), val pids: Map<String, Int> = emptyMap(), val clock: Map<String, Long> = emptyMap(), val length: Double = 0.4, val window: Int = 24, val cut: Long = Long.MAX_VALUE) : AutoCloseable {
    private val server = ServerSocket(0, 50, InetAddress.getByName("127.0.0.1")); private val began = System.nanoTime()
    val url = "http://127.0.0.1:${server.localPort}"; val asked = ConcurrentLinkedQueue<String>()
    @Volatile var speed: Map<String, Long> = emptyMap(); @Volatile var broken: Set<String> = emptySet(); @Volatile var ended = false
    val sizes = mapOf("low" to 60, "mid" to 200, "high" to 600)
    init { thread(isDaemon = true) { while (!server.isClosed) { val s = runCatching { server.accept() }.getOrNull() ?: break; thread(isDaemon = true) { runCatching { s.use(::answer) } } } } }
    fun newest() = window + 8 + ((System.nanoTime() - began) / 1e9 / length).toLong()

    private fun answer(s: Socket) {
        val line = s.getInputStream().bufferedReader().readLine() ?: return; val path = line.split(' ')[1].removePrefix("/"); asked += path; val name = path.substringBefore('-').substringBefore('.')
        val body: ByteArray? = when {
            path == "master.m3u8" -> ("#EXTM3U\n" + sizes.keys.joinToString("") { "#EXT-X-STREAM-INF:BANDWIDTH=${sizes[it]!! * 188 * 8 * 5 / 2},RESOLUTION=${mapOf("low" to "320x180", "mid" to "960x540", "high" to "1280x720")[it]},CODECS=\"avc1.4d401f,mp4a.40.2\"\n$it.m3u8\n" }).toByteArray()
            name in broken -> null
            path.endsWith(".m3u8") -> { val last = newest(); val first = last - window + 1; val by = shift[name] ?: 0
                ("#EXTM3U\n#EXT-X-TARGETDURATION:1\n#EXT-X-MEDIA-SEQUENCE:${first + by}\n" + (first..last).joinToString("") { (if (it == cut) "#EXT-X-DISCONTINUITY\n" else "") + "#EXTINF:$length,\n$name-$it.ts\n" } + if (ended) "#EXT-X-ENDLIST\n" else "").toByteArray() }
            else -> segment(name, path.substringAfter('-').substringBefore('.').toLong())
        }
        val out = s.getOutputStream()
        if (body == null) { out.write("HTTP/1.1 503 No\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray()); return }
        out.write("HTTP/1.1 200 OK\r\nContent-Length: ${body.size}\r\nConnection: close\r\n\r\n".toByteArray())
        val rate = speed[name]
        if (rate == null || path.endsWith("m3u8")) out.write(body) else { var i = 0; while (i < body.size) { val n = minOf(body.size - i, (rate / 50).toInt().coerceAtLeast(188)); out.write(body, i, n); out.flush(); i += n; Thread.sleep(20) } }
        out.flush()
    }

    private val counters = HashMap<Pair<String, Int>, Int>()
    fun segment(name: String, n: Long): ByteArray {
        val v = pids[name] ?: 0x100; val table = 0x1000; val out = java.io.ByteArrayOutputStream(); val frames = 10; val filler = sizes[name]!! / frames
        fun packet(pid: Int, start: Boolean, payload: ByteArray, cc: Int) {
            val p = ByteArray(188) { 0xFF.toByte() }; p[0] = 0x47; p[1] = ((if (start) 0x40 else 0) or (pid shr 8)).toByte(); p[2] = pid.toByte()
            val room = 188 - 4 - payload.size
            if (room == 0) { p[3] = (0x10 or cc).toByte(); payload.copyInto(p, 4) } else { p[3] = (0x30 or cc).toByte(); p[4] = (room - 1).toByte(); if (room > 1) p[5] = 0; payload.copyInto(p, 188 - payload.size) }
            out.write(p)
        }
        val start = (n * length * 90000).toLong() + (clock[name] ?: 0) + (if (n >= cut) 54_000_000 else 0) + (1L shl 33) - 900_000; val base = name.length * 3
        packet(0, true, byteArrayOf(0, 0, 0xB0.toByte(), 13, 0, 1, 0xC1.toByte(), 0, 0, 0, 1, (0xE0 or (table shr 8)).toByte(), table.toByte(), 0, 0, 0, 0), (n % 16).toInt())
        packet(table, true, byteArrayOf(0, 2, 0xB0.toByte(), 18, 0, 1, 0xC1.toByte(), 0, 0, (0xE0 or (v shr 8)).toByte(), v.toByte(), 0xF0.toByte(), 0, 0x1B, (0xE0 or (v shr 8)).toByte(), v.toByte(), 0xF0.toByte(), 0, 0, 0, 0, 0), (n % 16).toInt())
        var cc = (n * frames * (filler + 1)).toInt()
        for (f in 0 until frames) {
            val t = (start + (f * length / frames * 90000).toLong()) and ((1L shl 33) - 1)
            val pes = ByteArray(184) { base.toByte() }
            byteArrayOf(0, 0, 1, 0xE0.toByte(), 0, 0, 0x80.toByte(), 0x80.toByte(), 5, (0x21 or ((t shr 29).toInt() and 14)).toByte(), (t shr 22).toByte(), (((t shr 14).toInt() and 0xFE) or 1).toByte(), (t shr 7).toByte(), (((t shl 1).toInt() and 0xFE) or 1).toByte(), sizes[name]!!.div(10).toByte()).copyInto(pes)
            packet(v, true, pes, cc++ and 15); repeat(filler) { packet(v, false, ByteArray(184) { base.toByte() }, cc++ and 15) }
        }
        return out.toByteArray()
    }
    override fun close() { server.close() }
}

class LiveTest {
    private val body = "#EXTM3U\n#EXT-X-VERSION:6\n#EXT-X-STREAM-INF:PROGRAM-ID=1,BANDWIDTH=300000,RESOLUTION=320x180,CODECS=\"avc1.42c00c,mp4a.40.2\",FRAME-RATE=25.000\nlow/index.m3u8?t=1,2\n\n#EXT-X-STREAM-INF:BANDWIDTH=1200000,AVERAGE-BANDWIDTH=900000,CODECS=\"avc1.4d401f,mp4a.40.2\",RESOLUTION=960x540\nhttps://cdn.example/mid.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=64000,CODECS=\"mp4a.40.2\"\nsound.m3u8\n#EXT-X-STREAM-INF:BANDWIDTH=1200000,CODECS=\"avc1.4d401f,mp4a.40.2\",RESOLUTION=960x540\nhttps://backup.example/mid.m3u8\n"

    @Test fun masterPlaylist() {
        val q = Hls.master("https://tv.example/a/master.m3u8?k=1", body)!!.qualities
        assertEquals(listOf(540, 180), q.map { it.height }); assertEquals("https://tv.example/a/low/index.m3u8?t=1,2", q[1].url)
        assertEquals(listOf("https://backup.example/mid.m3u8"), q[0].backups); assertEquals(25.0, q[1].fps, 0.0); assertTrue("avc1" in q[0].codecs); assertEquals(1_200_000, q[0].bitrate)
        assertNull(Hls.master("https://x/", "#EXTM3U\n#EXTINF:-1,A channel\nhttps://x/y.m3u8")); assertFalse(Hls.isStream("#EXTM3U\n#EXTINF:-1,A channel\nhttps://x/y.m3u8"))
    }

    @Test fun mediaPlaylists() {
        val live = Hls.media("https://x/a/b.m3u8", "#EXTM3U\n#EXT-X-TARGETDURATION:6\n#EXT-X-MEDIA-SEQUENCE:41\n#EXT-X-PROGRAM-DATE-TIME:2026-12-28T10:00:00.000+0330\n#EXTINF:5.5,\n1.ts\n#EXT-X-DISCONTINUITY\n#EXTINF:6,\n/2.ts\n")!!
        assertTrue(live.live); assertTrue(live.plain); assertEquals(41, live.first); assertEquals("https://x/2.ts", live[42]!!.url); assertTrue(live[42]!!.cut); assertEquals(5500, live[42]!!.time!! - live[41]!!.time!!); assertNull(live[43])
        assertFalse(Hls.media("https://x/", "#EXTM3U\n#EXTINF:4,\na.ts\n#EXT-X-ENDLIST")!!.live)
        assertEquals("https://x/i.mp4", Hls.media("https://x/", "#EXTM3U\n#EXT-X-MAP:URI=\"i.mp4\"\n#EXTINF:4,\na.m4s")!!.segments[0].init!!.url)
        val key = Hls.media("https://x/", "#EXTM3U\n#EXT-X-KEY:METHOD=AES-128,URI=\"k\",IV=0x0000000000000000000000000000000A\n#EXTINF:4,\na.ts")!!.segments[0].key!!
        assertEquals("https://x/k", key.url); assertEquals(10, key.iv!![15].toInt())
        assertNull(Hls.media("https://x/", "<html>"))
    }

    @Test fun savedWishes() {
        val all = listOf(1080, 720, 360).mapIndexed { i, h -> Quality(i + 1, h * 16 / 9, h, h * 3000L) }
        assertNull(LiveStream.wish("auto", all)); assertEquals(1080, LiveStream.wish("high", all)!!.height); assertEquals(720, LiveStream.wish("high", all) { it.height < 1000 }!!.height)
        assertEquals(720, LiveStream.wish("720", all)!!.height); assertEquals(360, LiveStream.wish("540", all)!!.height); assertEquals(360, LiveStream.wish("240", all)!!.height)
    }

    @Test fun timeStampsAcrossTheEndOfTheClock() {
        assertEquals(20, Ts.ahead((1L shl 33) - 10, 10)); assertEquals(-20, Ts.ahead(10, (1L shl 33) - 10)); assertTrue(Ts.same(5, (1L shl 33) - 5)); assertFalse(Ts.same(-1, 0))
        Station().use { val s = it.segment("mid", 24); assertEquals(36000, Ts.length(s, 0, s.size)); assertEquals(0x100, Ts.layout(s, 0, s.size)!!.picture!!.second); assertEquals(3, Ts.begin(ByteArray(3) + s, 2000)) }
    }

    @Test fun paceGoesDownAtOnceAndUpSlowly() {
        var t = 0L; val all = listOf(1080 to 5_000_000L, 720 to 2_500_000L, 360 to 700_000L).mapIndexed { i, (h, b) -> Quality(i + 1, h * 16 / 9, h, b) }
        val p = Pace({ t }); fun line(rate: Long, n: Int = 1) = repeat(n) { p.came(rate / 8 * 2, 2000) }
        line(20_000_000, 3); var q = all[2]; t = 1000; assertEquals(1080, p.next(q, all, 2160, 12.0, 4.0).height)
        q = all[0]; line(2_000_000, 3); t = 5000; q = p.next(q, all, 2160, 5.0, 4.0); assertTrue(q.height < 1080)
        // a line that swings: no way back up within a few seconds
        line(20_000_000, 4); t = 9000; assertEquals(q, p.next(q, all, 2160, 12.0, 4.0))
        line(20_000_000, 12); t = 60_000; assertEquals(1080, p.next(q, all, 2160, 12.0, 4.0).height)
        // little is waiting: it does not try for more
        t = 200_000; assertEquals(all[2], p.next(all[2], all, 2160, 1.0, 4.0))
        assertEquals(360, Pace({ t }).first(all, 2160).height); assertEquals(720, Pace({ t }, 4_000_000).first(all, 2160).height)
    }

    /** Reads the stream like the engine does, and hands it out one second after another. */
    private class Viewer(val feed: Feed, val step: Double) {
        val data = java.io.ByteArrayOutputStream(); @Volatile var done = false
        init { thread(isDaemon = true) { runCatching { URL(feed.address).openStream().use { i -> val b = ByteArray(65536); while (true) { val n = i.read(b); if (n < 0) break; synchronized(data) { data.write(b, 0, n) } } } }; done = true } }
        fun bytes(): ByteArray = synchronized(data) { data.toByteArray() }
        /** The size named in every picture, in order. Fails when a time stamp is missing or doubled, or a packet is not counted on. */
        fun pictures(): List<Int> {
            val b = bytes(); val out = ArrayList<Int>(); var last = -1L; val counts = HashMap<Int, Int>(); var i = 0
            while (i + 188 <= b.size) {
                assertEquals(0x47, b[i].toInt()); val pid = (b[i + 1].toInt() and 31) shl 8 or (b[i + 2].toInt() and 255); val c = b[i + 3].toInt() and 15
                if (pid != 0x1FFF) { counts[pid]?.let { assertEquals("packets of $pid at $i", (it + 1) and 15, c) }; counts[pid] = c }
                if (pid == 0x100) { val t = Ts.first(b, i, i + 188); if (t >= 0) { if (last >= 0) assertEquals("picture ${out.size}", step, Ts.ahead(last, t).toDouble(), 2.0); last = t; out += (b[i + 4 + 14].toInt() and 255) * 10 } }
                i += 188
            }
            return out
        }
    }

    /** [watch] plays like the engine does: as fast as time goes, and never further than what has come. */
    private fun watch(station: Station, start: String = "auto", pace: Pace = Pace(), behind: Double = 0.0, test: suspend (Feed, Viewer) -> Unit) {
        val scope = CoroutineScope(SupervisorJob() + Dispatchers.Default); val http = OkHttpClient(); var v: Viewer? = null; var began = 0L
        fun got() = v?.let { it.bytes().size.let { n -> if (n == 0) 0.0 else it.pictures().size * it.step / 90000 } } ?: 0.0
        fun position(): Double { val g = got(); if (g == 0.0) return 0.0; if (began == 0L) began = System.nanoTime(); return minOf(g, (System.nanoTime() - began) / 1e9) }
        try { runBlocking {
            val o = LiveStream.look(station.url + "/master.m3u8", "", "", { LiveStream.wish(start, it) }, pace, 2160); assertNotNull(o); assertTrue(o!!.live); assertEquals(3, o.qualities.size)
            val f = o.feed(pace, { 2160 }, ::position, { got() - position() }, scope, if (start == "auto") null else o.start, behind)!!; try { val x = Viewer(f, station.length * 9000); v = x; test(f, x) } finally { f.close() }
        } } finally { scope.cancel(); http.dispatcher.executorService.shutdown() }
    }
    private fun until(most: Long = 8000, what: () -> Boolean): Boolean { val end = System.nanoTime() + most * 1_000_000; while (System.nanoTime() < end) { if (what()) return true; Thread.sleep(20) }; return what() }

    private fun switches(station: Station) = station.use { s -> watch(s, "180") { f, v ->
        assertTrue(until { v.pictures().size > 30 }); assertEquals(180, f.status.value.sending.height)
        f.choose(f.qualities.first()); assertTrue(until { f.status.value.sending.height == 720 }); assertTrue(until { v.pictures().count { it == 600 } > 20 })
        f.choose(f.qualities[1]); assertTrue(until { f.status.value.sending.height == 540 }); assertTrue(until { v.pictures().count { it == 200 } > 20 })
        val p = v.pictures(); assertEquals("one change each time", listOf(60, 600, 200), p.fold(emptyList<Int>()) { l, x -> if (l.lastOrNull() == x) l else l + x })
    } }

    @Test fun anotherQualityWithoutAGap() = switches(Station())
    @Test fun playlistsThatCountDifferently() = switches(Station(shift = mapOf("high" to 1000, "mid" to -3)))
    @Test fun encodersWithOtherPacketNumbers() = switches(Station(pids = mapOf("high" to 0x1E1, "mid" to 0x44)))

    @Test fun aQualityThatDoesNotAnswerIsLeftAlone() = Station().use { s -> s.broken = setOf("high"); watch(s, "540") { f, v ->
        assertTrue(until { v.pictures().size > 10 }); f.choose(f.qualities.first()); Thread.sleep(2500)
        assertEquals(540, f.status.value.sending.height); val n = v.pictures().size; assertTrue(until { v.pictures().size > n + 10 })
    } }

    @Test fun aQualityWithAClockOfItsOwn() = Station(clock = mapOf("high" to 90_000_000L)).use { s -> watch(s, "540") { f, v ->
        assertTrue(until { v.pictures().size > 10 }); f.choose(f.qualities.first()); assertTrue(until(14_000) { v.pictures().count { it == 600 } > 20 }); assertNull(f.status.value.apart)
        f.choose(f.qualities.last()); assertTrue(until(14_000) { v.pictures().count { it == 60 } > 20 })
    } }

    @Test fun autoFollowsTheLine() = Station(length = 0.6).use { s -> watch(s, "auto", Pace(start = 40_000_000)) { f, v ->
        assertTrue(until { v.pictures().size > 10 }); assertEquals(720, f.status.value.sending.height)
        s.speed = mapOf("high" to 60_000, "mid" to 60_000)
        assertTrue(until(20_000) { f.status.value.sending.height == 180 }); val n = v.pictures().size; assertTrue(until { v.pictures().size > n + 20 })
    } }

    @Test fun highestIsNeverLoweredInSilence() = Station(length = 0.6).use { s -> watch(s, "high", Pace(start = 40_000_000)) { f, v ->
        assertTrue(until { v.pictures().size > 10 }); s.speed = mapOf("high" to 100_000); Thread.sleep(1500); f.stalled()
        assertTrue(until { f.status.value.strained }); Thread.sleep(2000); assertEquals(720, f.status.value.sending.height); assertEquals(setOf(600), v.pictures().toSet())
        s.speed = emptyMap(); f.choose(null); assertFalse(f.status.value.strained)
    } }

    @Test fun aLostStationComesBack() = Station(window = 60).use { s -> watch(s, "540") { f, v ->
        assertTrue(until { v.pictures().size > 10 }); s.broken = setOf("mid"); assertTrue(until(15_000) { f.status.value.waiting }); assertFalse(v.done)
        s.broken = emptySet(); f.again(); val n = v.pictures().size; assertTrue(until(15_000) { v.pictures().size > n + 10 }); assertFalse(f.status.value.waiting)
    } }

    @Test fun aChoiceIsSeenSoon() = Station(window = 60).use { s -> watch(s, "180") { f, v ->
        assertTrue(until { v.pictures().size > 100 }); Thread.sleep(1500); val n = v.pictures().size; f.choose(f.qualities.first()); assertTrue(until { v.pictures().any { it == 600 } })
        assertTrue("what waited was let go", v.pictures().indexOfFirst { it == 600 } - n < 60)
    } }

    @Test fun theEndOfABroadcast() = Station().use { s -> watch(s, "540") { f, v -> assertTrue(until { v.pictures().size > 10 }); s.ended = true; assertTrue(until { v.done }); assertTrue(until { f.status.value.over }) } }

    /** An advertisement brings a clock of its own: the stream's runs on, and a change of quality still finds its place behind it. */
    @Test fun theClockRunsOnOverACut() = Station(cut = 22, window = 12).use { s -> watch(s, "180") { f, v ->
        assertTrue(until(12_000) { f.latest!!.first > 22 && v.pictures().size > 150 }); f.choose(f.qualities.first()); assertTrue(until(12_000) { v.pictures().count { it == 600 } > 20 })
    } }

    @Test fun backInTime() = Station(window = 200).use { s -> watch(s, "540", behind = 40.0) { f, v ->
        assertTrue(until { v.pictures().size > 60 }); assertTrue(f.latest!!.seconds > 70); assertEquals(40.0, f.status.value.edge, 3.0); assertEquals(540, f.shownAt(1.0)!!.height)
    } }

    @Test fun nobodyElseCanListen() = Station().use { s -> watch(s) { f, _ ->
        val c = URL(f.address.substringBeforeLast('/') + "/other.ts").openConnection() as java.net.HttpURLConnection; c.connectTimeout = 2000; c.readTimeout = 2000; assertTrue(runCatching { c.responseCode }.getOrDefault(404) != 200)
    } }

    @Test fun logsHoldNoAddresses() {
        val t = nava.player.core.Note.clean("Failed to open https://user:secret@tv.example/live/abc/123.m3u8?token=9 for x"); assertFalse("secret" in t || "tv.example" in t || "token=9" in t); assertTrue(t.startsWith("Failed to open"))
        assertFalse("tv.example" in nava.player.core.Note.clean("Unable to resolve host \"tv.example\": No address")); assertFalse("abc" in nava.player.core.Note.clean("username=abc&password=abc"))
    }
}
