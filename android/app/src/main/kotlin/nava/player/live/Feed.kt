package nava.player.live

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Deferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.Job
import kotlinx.coroutines.asExecutor
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.supervisorScope
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.selects.onTimeout
import kotlinx.coroutines.selects.select
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withTimeoutOrNull
import okhttp3.Cookie
import okhttp3.CookieJar
import okhttp3.HttpUrl
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import nava.player.core.Note
import java.util.concurrent.ConcurrentHashMap
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import java.io.IOException
import java.net.InetAddress
import java.net.ServerSocket
import java.net.Socket
import java.util.concurrent.TimeUnit
import javax.crypto.Cipher
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

/** The requests of one stream: its own headers and cookies, and never longer than a stream can wait. */
class Fetcher(base: OkHttpClient, private val agent: String, private val referer: String) {
    private val jar = object : CookieJar {
        private val kept = LinkedHashMap<String, Cookie>()
        @Synchronized override fun loadForRequest(url: HttpUrl) = kept.values.filter { it.matches(url) }
        @Synchronized override fun saveFromResponse(url: HttpUrl, cookies: List<Cookie>) { cookies.forEach { kept[it.domain + it.path + it.name] = it } }
    }
    private val http = base.newBuilder().cookieJar(jar).connectTimeout(8, TimeUnit.SECONDS).readTimeout(10, TimeUnit.SECONDS).build()

    class Refused(val code: Int) : IOException("HTTP $code")

    suspend fun <T> get(url: String, from: Long = -1, length: Long = -1, read: (Response) -> T): T = suspendCancellableCoroutine { cont ->
        val call = try {
            http.newCall(Request.Builder().url(url).header("User-Agent", agent).apply { if (referer.isNotEmpty()) header("Referer", referer); if (from >= 0 && length > 0) header("Range", "bytes=$from-${from + length - 1}") }.build())
        } catch (e: IllegalArgumentException) { cont.resumeWithException(IOException("not an address")); return@suspendCancellableCoroutine }
        cont.invokeOnCancellation { call.cancel() }
        lane.execute {
            val result = runCatching { call.execute().use { if (!it.isSuccessful) throw Refused(it.code); read(it) } }
            if (cont.isActive) result.fold({ cont.resume(it) }, { cont.resumeWithException(it) })
        }
    }

    /** A playlist and the address it came from in the end. Null when it is none: a film or an endless stream is not read further than its first bytes. */
    suspend fun text(url: String, most: Long = 2L shl 20): Pair<String, String>? = get(url) { r ->
        val source = r.body.source(); source.request(16)
        val head = source.peek().let { p -> p.request(16); p.buffer.readByteArray(minOf(p.buffer.size, 16L)).decodeToString() }
        if (!head.removePrefix("\uFEFF").trimStart().startsWith("#EXT")) return@get null
        val out = okio.Buffer(); while (out.size <= most && source.read(out, 65536) >= 0) Unit
        if (out.size > most) null else out.readUtf8() to r.request.url.toString()
    }

    private companion object { val lane = Dispatchers.IO.asExecutor() }
}

/**
 * Live television as one stream without an end. The engine reads a transport stream from this phone and never hears of another
 * quality: a newly chosen one is looked up beside the one that plays, and the segment that goes on exactly where the stream is
 * takes over. Time stamps in the segments prove that, not their numbers. Until then the old quality goes on, and it stays when the new one fails.
 *
 * Only a few seconds are given to the engine in advance. The rest waits here, so that a choice of the viewer is seen soon: what waits is let go for it.
 */
@OptIn(ExperimentalCoroutinesApi::class)
class Feed(
    private val fetch: Fetcher, val qualities: List<Quality>, start: Quality, first: Hls.Media, private val pace: Pace,
    /** The lines the screen can show. */
    private val most: () -> Int,
    /** The place the engine plays at, and the seconds it has waiting. */
    private val position: () -> Double, private val buffer: () -> Double, private val scope: CoroutineScope, behind: Double = 0.0,
    /** Whether the picture may go from the size of the one to that of the other while the decoder runs. */
    private val joins: (Quality, Quality) -> Boolean = { _, _ -> true },
) {
    /** What the viewer may want to know. [wanted] differs from [sending] while a change is under way. */
    data class Status(
        val sending: Quality, val wanted: Quality, val auto: Boolean = true, val waiting: Boolean = false, val strained: Boolean = false,
        /** Seconds of the past the station keeps, and the place of the newest one on this stream's own clock. */
        val window: Double = 0.0, val edge: Double = 0.0, val over: Boolean = false, val rate: Long = 0, val changes: Int = 0,
        /** This quality cannot go on where the stream is: it has to be opened anew. */
        val apart: Quality? = null,
    )

    private class Lost(why: String) : IOException(why)
    private class Source(val q: Quality) {
        var list: Hls.Media? = null; var readAt = 0L
        /** The first segment that was not sent yet, in this playlist's own numbers; null until a time stamp has shown it. */
        var next: Long? = null
        /** How far this encoder's clock is from the one the stream began with. */
        var clock = 0L
        var misses = 0; var failures = 0; var retryAt = 0L; var refusedUntil = 0L; var refusals = 0; var apart = false; var way = 0
        val url: String get() = (listOf(q.url) + q.backups).let { it[way % it.size] }
    }
    private class Part(val of: Source, val list: Hls.Media, val segment: Hls.Segment, val bytes: ByteArray, val from: Int, val to: Int, val pts: Long, val length: Long, val jumped: Boolean) {
        val seconds get() = length / Ts.CLOCK.toDouble(); val end: Long get() = if (pts < 0) -1 else (pts + length) and CLOCKS
    }
    /** One segment on its way: the [place]th of the stream. [at] is the time stamp it has to begin with, when it [joins] from another quality. */
    private class Work(val from: Source, val joins: Boolean, val place: Long, val at: Long, val number: Long?, val any: Boolean, val started: Long) {
        val proven = CompletableDeferred<Long>(); lateinit var job: Deferred<Part>; @Volatile var got = 0L; @Volatile var whole = 0L; @Volatile var since = 0L; @Volatile var took = 0L
    }

    private val sources = qualities.map(::Source)
    @Volatile private var playing = sources.first { it.q == start }.also { s ->
        s.list = first
        val want = when { behind > 0 -> behind; pace.estimate in 1..(start.bitrate * 8 / 5) -> 16.0; else -> 8.0 }
        var i = first.segments.lastIndex; var sum = first.segments[i].duration
        while (i > 0 && (sum < want || first.segments.size - i < 2)) sum += first.segments[--i].duration
        s.next = first.segments[i].number
    }
    private val _status = MutableStateFlow(Status(playing.q, playing.q, window = first.seconds))
    val status: StateFlow<Status> = _status
    @Volatile private var target = playing; @Volatile private var auto = true
    private val turned = Channel<Unit>(Channel.CONFLATED)
    @Volatile private var stalls = 0; @Volatile private var hurry = false
    private val keys = ConcurrentHashMap<String, ByteArray>(); private val heads = ConcurrentHashMap<Hls.Init, Mp4>()
    private val sounds = qualities.map { it.sound }.filter { it.isNotEmpty() }.distinct().associateWith(::Sound)
    private val server = ServerSocket(0, 2, InetAddress.getByName("127.0.0.1"))
    private val path = "/" + java.security.SecureRandom().let { r -> ByteArray(16).also(r::nextBytes) }.joinToString("") { "%02x".format(it) } + ".ts"
    val address = "http://127.0.0.1:${server.localPort}$path"
    private var job: Job? = null
    /** The newest list of the quality that plays: another place in time begins from it. */
    val latest: Hls.Media? get() = playing.list

    /** Which quality begins where on the clock of the stream. */
    private val marks = java.util.concurrent.CopyOnWriteArrayList<Pair<Double, Quality>>()
    /** The quality of the picture at that moment: what is on the screen, not what is being fetched. */
    fun shownAt(seconds: Double): Quality? = (marks.lastOrNull { it.first <= seconds + 0.05 } ?: marks.firstOrNull())?.second

    fun open(): Feed {
        job = scope.launch(Dispatchers.IO) { try { serve() } catch (e: CancellationException) { throw e } catch (e: Exception) { Note.i(TAG, "feed ends: ${e.javaClass.simpleName}") } }
        return this
    }
    fun close() { job?.cancel(); runCatching { server.close() } }

    /** Null is "Auto". Another quality is taken as soon as it can go on; it is never left for a poorer one without the viewer. */
    fun choose(q: Quality?) {
        auto = q == null
        if (q != null) sources.firstOrNull { it.q.id == q.id }?.let { target = it; it.retryAt = 0; it.refusedUntil = 0 }
        _status.update { it.copy(auto = auto, wanted = target.q, strained = false, apart = null) }
        turned.trySend(Unit)
    }

    /** The engine ran dry. */
    fun stalled() { stalls++; turned.trySend(Unit) }
    /** The internet is back: do not wait for the next try. */
    fun again() { sources.forEach { it.retryAt = 0 }; hurry = true; turned.trySend(Unit) }

    // ------------------------------------------------------------------ the engine's side

    private suspend fun serve() = coroutineScope {
        val me = this; var client: Socket? = null
        val closer = launch { try { awaitCancellation() } finally { runCatching { server.close() }; runCatching { client?.close() } } }
        try {
            while (isActive) {
                val s = runCatching { server.accept() }.getOrNull() ?: break
                client = s
                try {
                    s.tcpNoDelay = true; s.soTimeout = 8000; s.sendBufferSize = 256 * 1024
                    val head = StringBuilder(); val input = s.getInputStream()
                    while (!head.endsWith("\r\n\r\n") && head.length < 8192) { val c = input.read(); if (c < 0) break; head.append(c.toChar()) }
                    val out = s.getOutputStream()
                    if (!head.startsWith("GET $path HTTP/1.")) { out.write("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n".toByteArray()); out.flush(); continue }
                    // one listener, and nobody after it
                    runCatching { server.close() }
                    out.write("HTTP/1.1 200 OK\r\nContent-Type: video/mp2t\r\nConnection: close\r\n\r\n".toByteArray()); out.flush()
                    val lane = Channel<ByteSlice>(1); val busy = java.util.concurrent.atomic.AtomicInteger()
                    val writer = me.launch {
                        // while there is nothing to send, packets of nothing keep the engine waiting instead of giving up
                        while (true) {
                            val p = withTimeoutOrNull(5000) { lane.receiveCatching() }
                            if (p == null) out.write(Ts.silence) else { val b = p.getOrNull() ?: break; out.write(b.bytes, b.from, b.to - b.from); busy.decrementAndGet(); turned.trySend(Unit) }
                        }
                    }
                    try { go({ busy.get() == 0 }) { check(writer.isActive) { "the engine left" }; busy.incrementAndGet(); lane.send(it) }; lane.close(); writer.join() }
                    finally { writer.cancel() }
                    _status.update { it.copy(over = true) }
                } catch (e: CancellationException) { throw e } catch (e: Exception) { Note.i(TAG, "feed ends: ${e.javaClass.simpleName} ${e.message}") } finally { runCatching { s.close() } }
                break
            }
        } finally { closer.cancel() }
    }
    private class ByteSlice(val bytes: ByteArray, val from: Int, val to: Int)

    // ------------------------------------------------------------------ the station's side

    private suspend fun load(s: Source): Hls.Media {
        val (text, base) = fetch.text(s.url) ?: throw Lost("no playlist")
        val m = Hls.media(base, text) ?: throw Lost("no segments"); if (!m.plain) throw Lost("not a transport stream")
        s.readAt = now(); return m
    }

    private suspend fun take(w: Work): Part {
        val s = w.from; var list = s.list; var number: Long; var jumped = false
        if (w.number != null) {
            number = w.number
            // someone who watches the past still wants to know how far away the present is
            if (list == null || w.joins && number > list.last || list.live && now() - s.readAt > list.target * 1500) list = load(s)
            var idle = 0
            while (number > list!!.last) {
                if (!list.live) throw End()
                // a live list only grows; far behind means that its numbers began again
                if (number - list.last > list.segments.size + 2) throw Lost("numbers began again")
                delay((list.segments.last().duration * 1000 / if (idle++ == 0) 2 else 4).toLong().coerceIn(300, 2500))
                list = load(s)
            }
        } else { val old = playing.list!!; list = load(s); number = Hls.guess(old, playing.next!! + (w.place - count), list) }
        if (number < list.first) { if (w.joins) throw Lost("too late"); number = list.first + if (list.segments.size > 4) 1 else 0; jumped = true }
        val seg = list[number] ?: throw Lost("no such segment")
        w.since = System.nanoTime()
        return part(w, list, seg, jumped)
    }

    private suspend fun part(w: Work, list: Hls.Media, seg: Hls.Segment, jumped: Boolean): Part {
        seg.init?.let { return pieces(w, list, seg, head(it), jumped) }
        val key = seg.key?.let { k -> keys.getOrPut(k.url) { fetch.get(k.url) { it.body.bytes() }.also { if (it.size != 16) throw Lost("no key") } } }
        return fetch.get(seg.url, seg.from, seg.length) { r -> read(w, r, list, seg, key, jumped) }
    }

    private suspend fun head(i: Hls.Init): Mp4 = heads.getOrPut(i) { Mp4(fetch.get(i.url, i.from, i.length) { it.body.bytes() }) }

    /** A segment of MP4: what is in it goes on as a transport stream. */
    private suspend fun pieces(w: Work, list: Hls.Media, seg: Hls.Segment, head: Mp4, jumped: Boolean): Part {
        val number = seg.number; val picture = head.picture ?: throw Plain(); var pts = -1L
        val (b, all) = fetch.get(seg.url, seg.from, seg.length) { r ->
            val whole = r.body.contentLength(); if (whole > MOST) throw Lost("too large"); w.whole = whole
            var b = ByteArray(if (whole > 0) whole.toInt() + 1 else 1 shl 18); var n = 0; val input = r.body.byteStream(); var looked = 0
            while (true) {
                if (n == b.size) { if (n >= MOST) throw Lost("too large"); b = b.copyOf(n * 2) }
                val got = input.read(b, n, minOf(32 * 1024, b.size - n)); if (got < 0) break
                n += got; w.got += got
                if (pts < 0 && n - looked >= 24 * 1024) {
                    looked = n; val first = head.samples(b, n).firstOrNull { it.track === picture } ?: continue
                    pts = first.pts and CLOCKS; if (w.joins) if (w.any || Ts.same(w.at, pts)) w.proven.complete(number) else throw Elsewhere(list, number, pts)
                }
            }
            if (whole > 0 && w.got < whole) throw Lost("cut off")
            b to head.samples(b, n)
        }
        w.took = System.nanoTime() - w.since
        val pictures = all.filter { it.track === picture }; if (pictures.isEmpty()) throw Lost("no picture")
        if (pts < 0) { pts = pictures[0].pts and CLOCKS; if (w.joins) if (w.any || Ts.same(w.at, pts)) w.proven.complete(number) else throw Elsewhere(list, number, pts) }
        val told = (seg.duration * Ts.CLOCK).toLong(); val n = pictures.size
        val length = (if (n < 2) 0 else (pictures[n - 1].dts - pictures[0].dts) * n / (n - 1)).takeIf { it in told / 2..told * 2 } ?: told
        val sound = if (w.from.q.sound.isEmpty()) b to all else sounds.getValue(w.from.q.sound).between(pictures[0].dts - if (w.place == 0L || seg.cut || jumped) 0 else LATE, pictures[0].dts + length - LATE, list, number)
        val t = Mp4.write(b to pictures, sound)
        return Part(w.from, list, seg, t, 0, t.size, pts, length, jumped)
    }

    /** Sound that has a playlist of its own. Its segments need not begin where those of the picture do. */
    private inner class Sound(private val url: String) {
        private var list: Hls.Media? = null; private val kept = LinkedHashMap<Long, Pair<ByteArray, List<Mp4.Sample>>>(); private val lock = Mutex()

        private suspend fun read(): Hls.Media { val (text, base) = fetch.text(url) ?: throw Lost("no sound"); return (Hls.media(base, text) ?: throw Lost("no sound")).also { list = it } }
        private suspend fun piece(number: Long): Pair<ByteArray, List<Mp4.Sample>> {
            kept[number]?.let { return it }
            var l = list ?: read(); var tries = 0
            while (number > l.last) { if (!l.live || number - l.last > 3 || ++tries > 12) throw Lost("no sound yet"); if (tries > 1) delay((l.target * 250).toLong().coerceIn(200, 1500)); l = read() }
            val seg = l[number] ?: throw Lost("sound is gone"); val head = head(seg.init ?: throw Plain())
            val b = fetch.get(seg.url, seg.from, seg.length) { it.body.bytes() }; val s = head.samples(b, b.size).filter { it.track === head.sound }; if (s.isEmpty()) throw Lost("empty sound")
            kept[number] = b to s; while (kept.size > 6) kept.remove(kept.keys.first())
            return b to s
        }
        /** The end of a piece: its last sample is as long as the others. */
        private fun end(s: List<Mp4.Sample>) = s.last().dts + if (s.size > 1) (s.last().dts - s[0].dts) / (s.size - 1) else 1920

        /** The piece the moment [from] is in. Where the clock of the station jumps, the next ones in the list are looked at. */
        private suspend fun find(from: Long, guess: Long): Long {
            val seen = HashSet<Long>(); val near = ArrayDeque(listOf(guess + 1, guess - 1, guess + 2)); var n = guess
            repeat(8) {
                n = n.coerceAtLeast(list!!.first); if (!seen.add(n)) { n = near.firstOrNull { it !in seen && it >= list!!.first } ?: throw Lost("sound elsewhere"); seen += n }
                val s = piece(n).second; val off = from - s[0].dts; val long = maxOf(1, list!!.target.toInt()) * Ts.CLOCK
                if (off >= -4500 && from < end(s)) return n
                n = if (kotlin.math.abs(off) > 60 * Ts.CLOCK) near.firstOrNull { it !in seen } ?: throw Lost("sound elsewhere") else if (off < 0) n - maxOf(1L, -off / long) else n + maxOf(1L, off / long)
            }
            throw Lost("sound elsewhere")
        }

        suspend fun between(from: Long, to: Long, like: Hls.Media, number: Long): Pair<ByteArray, List<Mp4.Sample>> = lock.withLock {
            val n = kept.entries.firstOrNull { (_, p) -> from >= p.second[0].dts && from < end(p.second) }?.key ?: find(from, Hls.guess(like, number, list?.takeIf { number <= it.last } ?: read()))
            val out = ArrayList<Pair<ByteArray, List<Mp4.Sample>>>(); var k = n
            while (true) { val p = piece(k++); p.second.filter { it.dts in from until to }.let { if (it.isNotEmpty()) out += p.first to it }; if (end(p.second) >= to || out.size > 8) break }
            if (out.isEmpty()) throw Lost("no sound here")
            Mp4.join(out)
        }
    }

    private fun read(w: Work, r: Response, list: Hls.Media, seg: Hls.Segment, key: ByteArray?, jumped: Boolean): Part {
        val whole = r.body.contentLength(); if (whole > MOST) throw Lost("too large"); w.whole = whole; val number = seg.number
        val cipher = key?.let { Cipher.getInstance("AES/CBC/PKCS5Padding").apply { init(Cipher.DECRYPT_MODE, SecretKeySpec(it, "AES"), IvParameterSpec(seg.key!!.iv ?: ByteArray(16) { i -> if (i < 8) 0 else (number ushr (8 * (15 - i))).toByte() })) } }
        var b = ByteArray(if (whole > 0) (whole + 64).toInt() else 1 shl 18); var n = 0; val chunk = ByteArray(32 * 1024); val input = r.body.byteStream()
        var from = -1; var seen = 0; var pts = -1L
        fun put(d: ByteArray, count: Int) { if (n + count > b.size) { if (n + count > MOST) throw Lost("too large"); b = b.copyOf(maxOf(b.size * 2, n + count)) }; System.arraycopy(d, 0, b, n, count); n += count }
        fun look(end: Boolean) {
            if (pts >= 0) return
            if (from < 0) { if (n < 188 * 5 && !end) return; from = Ts.begin(b, n); if (from < 0) throw Plain(); seen = from }
            val to = from + (n - from) / 188 * 188
            pts = Ts.first(b, seen, to, silent); seen = to
            // the first packets tell whether this is the place: when it is not, the rest is not worth fetching
            if (pts >= 0 && w.joins) if (w.any || Ts.same(w.at, pts)) w.proven.complete(number) else throw Elsewhere(list, number, pts)
        }
        while (true) {
            val got = input.read(chunk); if (got < 0) break
            w.got += got
            if (cipher == null) put(chunk, got) else cipher.update(chunk, 0, got)?.let { put(it, it.size) }
            look(false)
        }
        if (whole > 0 && w.got < whole) throw Lost("cut off")
        cipher?.doFinal()?.let { put(it, it.size) }
        look(true)
        val to = from + (n - from) / 188 * 188; val told = (seg.duration * Ts.CLOCK).toLong()
        return Part(w.from, list, seg, b, from, to, pts, Ts.length(b, from, to, silent).takeIf { it in told / 2..told * 2 } ?: told, jumped)
    }

    private class End : IOException("the end")
    private class Plain : IOException("not a transport stream")
    private class Elsewhere(val list: Hls.Media, val number: Long, val pts: Long) : IOException("another place")

    private fun now() = System.nanoTime() / 1_000_000
    /** Segments sent so far. The next one is [Source.next] in each playlist's own numbers. */
    private var count = 0L; private var silent = false; private var sentEnd = 0.0; private var expected = -1L

    private suspend fun go(idle: () -> Boolean, send: suspend (ByteSlice) -> Unit) = supervisorScope {
        val held = ArrayDeque<Part>(); var keep: Work? = null; var join: Work? = null; var beaten = 0; var troubles = 0; var lostAt = 0L; var retryAt = 0L; var seenStalls = 0; var steady = now()
        var joint: Ts.Joint? = null; var plays: Ts.Layout? = null; var sender: Source? = null; var opened = false

        fun begin(s: Source, joins: Boolean, place: Long, at: Long, any: Boolean = false): Work {
            val w = Work(s, joins, place, at, s.next?.plus(place - count), any, now()); val length = playing.list?.target ?: 6.0
            w.job = async(Dispatchers.IO) { withTimeoutOrNull(((if (joins) 14 else 30) + length).toLong() * 1000) { take(w) } ?: throw Lost("too slow") }
            return w
        }
        /** What the engine has and what waits here. */
        fun ahead() = (sentEnd - position()).coerceIn(0.0, 60.0)
        fun whole() = ahead() + held.sumOf { it.seconds }
        /** The time stamp at which the [k]th unsent segment begins, on the clock the stream began with; -1 when nobody knows. */
        fun begins(k: Int): Long { val (raw, of) = if (k < held.size) held[k].pts to held[k].of else held.lastOrNull()?.let { it.end to it.of } ?: (expected to sender); return if (raw < 0) -1 else (raw - (of?.clock ?: 0)) and CLOCKS }

        suspend fun deliver(part: Part) {
            val from = part.of; var b = part.bytes; var start = part.from; var to = part.to
            val layout = Ts.layout(b, start, to); val switched = sender != null && from !== sender
            if (layout != null) {
                if (joint == null) {
                    joint = Ts.Joint(layout); plays = layout; silent = layout.picture == null
                } else if (switched || layout.streams != plays?.streams) {
                    if (!joint!!.turn(layout)) { if (switched) { count++; sources.forEach { it.next = it.next?.plus(1) }; apart(from); return }; joint = Ts.Joint(layout).also { it.shift = joint!!.shift } }
                    plays = layout
                }
            }
            val j = joint
            if (j != null && part.pts >= 0 && expected >= 0) {
                // the clock of the station jumped: ours runs on
                val by = Ts.ahead(expected, part.pts)
                if (kotlin.math.abs(by) > if (part.segment.cut || part.jumped || switched) 4500 else Ts.CLOCK / 2) j.shift -= by
            }
            j?.pass(b, start, to); send(ByteSlice(b, start, to))
            if (sender !== from) { marks += sentEnd to from.q; if (marks.size > 60) marks.removeAt(0) }
            sentEnd += part.seconds; expected = part.end; count++; sender = from
            // the place moves on by one segment in every list that is known; after a jump the clocks have to be compared anew
            sources.forEach { s -> s.next = if (s === from) part.segment.number + 1 else if (part.jumped && s !== playing) null else s.next?.plus(1) }
            troubles = 0; lostAt = 0
            val rest = part.list.segments.filter { it.number > part.segment.number }.sumOf { it.duration }
            if (switched) Note.i(TAG, "now ${from.q.height}p at segment ${part.segment.number}")
            _status.update { it.copy(sending = from.q, waiting = false, window = part.list.seconds, edge = sentEnd + rest, rate = pace.estimate, changes = it.changes + if (switched) 1 else 0) }
        }

        fun usable() = sources.filter { !it.apart && joins(playing.q, it.q) && (it.refusedUntil <= now() || it === playing) }.map { it.q }.ifEmpty { listOf(playing.q) }
        fun want(q: Quality) { if (target.q != q) { target = sources.first { it.q == q }; _status.update { it.copy(wanted = q) } } }
        fun decide(stalled: Boolean = false) {
            if (!auto) {
                val q = target.q; val poor = q.bitrate > 0 && pace.estimate in 1..(q.bitrate * 95 / 100)
                if (target === playing && (stalled || poor && whole() < 2.5)) { steady = now(); if (!_status.value.strained) _status.update { it.copy(strained = true) } }
                else if (_status.value.strained && now() - steady > 25_000 && pace.estimate > q.bitrate * 5 / 4) _status.update { it.copy(strained = false) }
                return
            }
            // a change that is under way counts as made, or every segment would call it off again
            if (stalled && target.q.bitrate < playing.q.bitrate) return
            want(pace.next(target.q, usable(), most(), whole(), playing.list?.target ?: 6.0, stalled))
        }
        fun drop(w: Work?) { w?.job?.cancel() }

        while (true) {
            if (stalls != seenStalls) { seenStalls = stalls; decide(true) }
            if (hurry) { hurry = false; retryAt = 0 }
            val time = now()
            if (join != null && (join!!.from !== target || target === playing || join!!.place < count)) { if (join!!.place < count && !join!!.job.isCompleted) beaten++; drop(join); join = null }
            if (target === playing) beaten = 0
            else if (join == null && time >= target.retryAt && playing.next != null && opened) {
                val s = target
                if (!joins(playing.q, s.q)) apart(s)
                else {
                    // a choice of the viewer takes the place of what waits here; Auto lets nothing go that has been fetched already
                    val k = if (auto) held.size else 0; val at = begins(k)
                    if (at >= 0 && (!s.apart || !auto)) join = begin(s, true, count + k, (at + s.clock) and CLOCKS, s.apart)
                }
            }
            val j = join
            // while enough is waiting, the line belongs to the new quality alone
            val patient = j != null && (j.proven.isCompleted || whole() > 3.0 && time - j.started < 5000 || beaten >= 2 && time - j.started < 2000 + (playing.list!!.target * 1000).toLong())
            if (keep == null && !patient && time >= retryAt && held.sumOf { it.seconds } < 30 && held.sumOf { it.bytes.size.toLong() } < 32 shl 20) keep = begin(playing, false, count + held.size, -1)

            // the engine gets what it needs for the next seconds, and what the viewer asked for is given its chance first
            val spare = j != null && j.place == count && ahead() > 1.8 && (j.proven.isCompleted || now() - j.started < 6000)
            if (held.isNotEmpty() && idle() && !spare && (!opened || ahead() < LEAD)) { opened = true; deliver(held.removeFirst()); decide(); continue }

            val k = keep
            select<Unit> {
                turned.onReceive {}
                k?.job?.onJoin {}
                j?.job?.onJoin {}
                if (j != null && !j.proven.isCompleted) j.proven.onAwait {}
                onTimeout(if (k == null && j == null && held.isEmpty()) maxOf(40L, minOf(500L, retryAt - now())) else 250L) {}
            }

            // the new quality has come, or says why not
            if (j != null && j === join && j.job.isCompleted) {
                join = null; val s = j.from; val why = j.job.getCompletionExceptionOrNull(); val at = (j.place - count).toInt()
                if (why == null) {
                    if (at < 0) continue
                    val part = j.job.getCompleted(); drop(keep); keep = null; beaten = 0; measure(j)
                    while (held.size > at) held.removeLast()
                    if (j.any) { s.clock = Ts.ahead((j.at - s.clock) and CLOCKS, part.pts); s.apart = false }
                    s.next = part.segment.number - held.size; s.list = part.list; s.failures = 0; s.misses = 0; playing = s; held += part; troubles = 0; lostAt = 0; decide(); continue
                }
                if (why is Elsewhere) {
                    val next = if (j.at < 0) null else Hls.step(why.list, why.number, Ts.ahead(why.pts, j.at) / Ts.CLOCK.toDouble())
                    s.list = why.list; s.next = next?.takeIf { it != why.number }?.minus(at)
                    // a cut the list did not tell of yet can look like this as well: only the third time it is the quality itself
                    if (s.next == null) { s.misses += if (at < held.size) 2 else 1; s.retryAt = now() + 1200 } else s.misses++
                    if (s.misses > 5) { s.apart = true; s.next = null; Note.i(TAG, "${s.q.height}p has a clock of its own"); if (auto) want(playing.q) }
                } else if (why !is CancellationException) {
                    s.list = null; s.next = null; s.way++; s.retryAt = now() + 1000L * ++s.failures
                    Note.i(TAG, "${s.q.height}p not ready (${why.message}), ${playing.q.height}p goes on")
                    if (why is Plain) apart(s)
                    else if (s.failures >= 3) { s.failures = 0; s.refusals++; s.refusedUntil = now() + 60_000L * minOf(10, s.refusals * s.refusals); if (auto) want(playing.q) else s.retryAt = now() + 15_000 }
                }
                continue
            }
            if (j != null && j === join && j.proven.isCompleted) {
                if (!j.any) j.from.next = j.proven.getCompleted() - (j.place - count)
                val running = keep
                // the same place is on its way twice: the old one is let go, unless little is waiting and it will be here first
                if (running != null && !running.job.isCompleted && (j.from.q.bitrate <= playing.q.bitrate || whole() > playing.list!!.target * 1.2)) { drop(running); keep = null }
            }
            if (k != null && k === keep && k.job.isCompleted) {
                keep = null; val why = k.job.getCompletionExceptionOrNull()
                if (why == null) {
                    val part = k.job.getCompleted(); measure(k); playing.list = part.list; playing.failures = 0
                    if (part.jumped) { playing.next = part.segment.number - held.size; sources.forEach { if (it !== playing) it.next = null } }
                    held += part; decide(); continue
                }
                if (why is End) { for (p in held.toList()) { while (!idle()) delay(100); deliver(p) }; return@supervisorScope }
                if (why is CancellationException) continue
                if (why is Plain) throw why
                // nothing comes: try again after a growing while, from another address when there is one, and with another quality when Auto may choose
                troubles++; playing.way++; val t = now(); if (lostAt == 0L) lostAt = t
                Note.i(TAG, "segment did not come (${why.message}), try $troubles")
                if (why is Fetcher.Refused && why.code in intArrayOf(404, 410) && troubles >= 3) playing.next = playing.next!! + 1
                if (why is Fetcher.Refused && why.code in intArrayOf(401, 403) && troubles >= 3) throw why
                if (why is Lost && why.message == "numbers began again") runCatching { load(playing) }.getOrNull()?.let { m -> playing.list = m; playing.next = m.segments[maxOf(0, m.segments.size - 3)].number - held.size; sources.forEach { if (it !== playing) it.next = null } }
                retryAt = t + minOf(8000L, 400L shl minOf(troubles, 5))
                _status.update { it.copy(waiting = troubles > 1 || whole() < 1) }
                if (auto && troubles >= 2) pace.next(playing.q, usable(), most(), 0.0, playing.list?.target ?: 6.0, true).let { q -> if (q != playing.q) { want(q); target.retryAt = 0 } }
                if (t - lostAt > 75_000) throw Lost("gone")
                continue
            }
            // the better quality turns out to be too much for the line while it is on its way: the old one goes on
            if (auto && j != null && j === join && j.since > 0 && j.from.q.bitrate > playing.q.bitrate && whole() < 2.0 && now() - j.started > 1500) {
                drop(j); join = null; pace.came(j.got, (System.nanoTime() - j.since) / 1_000_000); pace.fell(j.from.q); want(playing.q)
            }
            // a segment that will not be here before the picture runs dry is not waited for
            if (auto && k != null && k === keep && target === playing && k.since > 0 && k.took == 0L) {
                val ran = (System.nanoTime() - k.since) / 1e6
                if (ran > 1300 && k.got > 0) {
                    val rate = k.got * 8000.0 / ran; val size = if (k.whole > 0) k.whole.toDouble() else playing.q.bitrate / 8.0 * playing.list!!.target
                    val left = (size - k.got) * 8 / rate
                    if (left > maxOf(0.9, whole() - 0.7)) {
                        pace.came(k.got, ran.toLong())
                        val lower = usable().filter { it.bitrate < playing.q.bitrate }.let { l -> l.firstOrNull { it.bitrate <= rate * 0.75 } ?: l.lastOrNull() }
                        if (lower != null) { pace.fell(playing.q); want(lower) }
                    }
                }
            }
        }
    }

    private fun measure(w: Work) { if (w.since > 0) { pace.came(w.got, (if (w.took > 0) w.took else System.nanoTime() - w.since) / 1_000_000); _status.update { it.copy(rate = pace.estimate) } } }

    /** Auto simply leaves such a quality out; for a viewer who asked for it the stream is opened anew with it. */
    private fun apart(s: Source) {
        Note.i(TAG, "${s.q.height}p cannot take over here"); s.apart = true; target = playing
        if (auto) _status.update { it.copy(wanted = playing.q) } else _status.update { it.copy(apart = s.q) }
    }

    companion object {
        private const val TAG = "Nava.live"; private const val MOST = 48 shl 20; private const val CLOCKS = (1L shl 33) - 1
        /** So many seconds the engine is ahead: enough for a hiccup, few enough that a new quality is seen soon. */
        private const val LEAD = 4.0
        /** Sound of its own playlist goes a little behind the picture: the last moment of it often stands in a segment that is not published yet. */
        private const val LATE = Ts.CLOCK * 3L / 10
    }
}
