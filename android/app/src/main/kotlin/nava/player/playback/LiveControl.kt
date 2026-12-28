package nava.player.playback

import android.content.Context
import android.net.ConnectivityManager
import android.net.Network
import android.net.NetworkCapabilities
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import nava.player.core.JsonStore
import nava.player.core.Note
import nava.player.core.Settings
import nava.player.live.Feed
import nava.player.live.Fetcher
import nava.player.live.LiveStream
import nava.player.live.Opened
import nava.player.live.Pace
import nava.player.live.Quality
import nava.player.media.Kind
import nava.player.media.MediaEntry

/** Live streams and links with several qualities: which there are, which plays, what the viewer wants, and what to do when the line breaks. */
class LiveControl(
    private val context: Context, private val scope: CoroutineScope, private val settings: JsonStore<Settings>, private val state: MutableStateFlow<PlayerState>,
    private val position: () -> Double, private val engine: () -> Mpv?, private val reopen: () -> Unit,
) {
    private val net = context.getSystemService(ConnectivityManager::class.java)
    /** No finer picture than the screen has lines is fetched on its own accord. */
    private val lines = context.resources.displayMetrics.let { minOf(it.widthPixels, it.heightPixels) }.coerceAtLeast(720)
    private val pace = Pace()
    private var opened: Opened? = null; private var feed: Feed? = null
    private var watch: Job? = null; private var ticks: Job? = null; private var retry: Job? = null; private var retries = 0
    private var chosen: Quality? = null
    /** The engine reads the stream on its own. There each quality is an "edition", and another one means that it opens the stream again: a short pause. */
    var alone = false; private set
    /** Set for the next opening only: another place in time, or a quality that cannot be joined to the one before. */
    private var from: Pair<Quality?, Double>? = null
    /** This phone's decoder cannot follow a picture that changes its size: the processor does that work while several sizes are at hand. */
    var soft = false; private set
    private var usual = 0.0; private var playedSince = 0L

    /** The place of the end of what is loaded, on the engine's clock. */
    @Volatile var cached = 0.0
    private fun buffer() = (cached - position()).coerceAtLeast(0.0)

    fun keyOf(uri: String): String = Integer.toHexString(uri.hashCode()) + uri.length
    fun wish(uri: String): String = settings.value.let { it.qualityOf[keyOf(uri)] ?: it.quality.ifEmpty { if (it.highestLiveQuality) "high" else "auto" } }

    // ------------------------------------------------------------------ opening

    /** Looks at what the address holds. Returns the address the engine is to open: Nava's own feed, or the one given. */
    suspend fun prepare(e: MediaEntry): String {
        val again = from; from = null; val before = opened
        leave(false)
        if (e.kind != Kind.Channel && e.kind != Kind.Stream || !e.uri.startsWith("http", true)) return e.uri
        listen()
        if (pace.estimate <= 0) hint()
        val wish = wish(e.uri)
        val o = if (again != null && before?.media != null) before.fresh()
            else LiveStream.look(e.uri, e.agent, e.referer, { LiveStream.wish(wish, it, Decoders::plays) }, pace, lines)
        if (state.value.entry?.uri != e.uri) return e.uri
        opened = o
        if (o == null) return e.uri
        val fixed = again?.first ?: LiveStream.wish(wish, o.qualities, Decoders::plays)
        chosen = fixed
        state.update { it.copy(live = o.live, qualities = o.qualities.filter { q -> q.height > 0 || o.qualities.size > 1 }, choice = wish, wanted = fixed ?: o.start, sending = null, showing = null, strained = false) }
        engine()?.set("edition", "auto")
        val follows = o.media == null || o.qualities.distinctBy { it.height }.size < 2 || Decoders.follows(context, o.qualities.first().codecs)
        soft = !follows && (o.start?.height ?: 0) <= SOFT
        val f = o.feed(pace, { lines }, position, ::buffer, scope, fixed, again?.second ?: 0.0) { a, b -> follows || a.height == b.height || maxOf(a.height, b.height) <= SOFT }
        if (f == null) {
            alone = o.qualities.size > 1
            if (alone) (fixed ?: o.start)?.let { q -> engine()?.set("edition", "${q.index}"); state.update { it.copy(sending = q, wanted = q) } }
            return e.uri
        }
        feed = f; if (again == null) usual = 0.0; follow(f, e)
        return f.address
    }

    private fun follow(f: Feed, e: MediaEntry) {
        watch = scope.launch {
            launch {
                // how far behind the station the picture is: the first quiet moment says what is usual here
                while (isActive) {
                    delay(500); val s = state.value; if (s.loading) continue
                    val b = (f.status.value.edge - position()).coerceAtLeast(0.0); if (usual == 0.0 && position() > 1 && !s.buffering) usual = b
                    state.update { it.copy(behind = b, late = usual > 0 && b > usual + maxOf(10.0, (f.latest?.target ?: 6.0) * 2), showing = f.shownAt(position())) }
                }
            }
            f.status.collect { s ->
                if (state.value.entry?.uri != e.uri) return@collect
                state.update { it.copy(sending = s.sending, wanted = s.wanted, strained = s.strained, waiting = s.waiting, window = if (s.window >= 90) s.window else 0.0, lineRate = s.rate) }
                s.apart?.let { q -> if (chosen?.id == q.id) { Note.i("Nava.live", "opened anew for ${q.height}p"); from = q to 0.0; again() } }
            }
        }
    }

    /** The engine knows the stream now. When it reads it on its own, each quality is one of its tracks. */
    fun loaded(m: Mpv) {
        playedSince = System.nanoTime()
        if (state.value.reconnecting > 0) state.update { it.copy(reconnecting = 0) }
        if (feed != null) return
        if (opened == null) { val found = editions(m); if (found.size > 1) { val uri = state.value.entry?.uri ?: return; opened = Opened(Fetcher(nava.player.core.Net.client, "", ""), found, state.value.isLive, null, null); alone = true; state.update { s -> s.copy(qualities = found, choice = wish(uri), sending = found.firstOrNull { it.index == m.int("current-edition") }) }; val q = LiveStream.wish(wish(uri), found, Decoders::plays); chosen = q; if (q != null && q != state.value.sending) take(q) } }
        val o = opened ?: return; if (!alone) return
        ticks?.cancel(); ticks = scope.launch {
            val speeds = ArrayDeque<Double>(); var dry = 0
            while (isActive) {
                delay(1000)
                val s = state.value; val v = engine()?.double("cache-speed") ?: 0.0; speeds.addLast(v); if (speeds.size > 12) speeds.removeFirst()
                // segments come in bursts: the fastest second of the last dozen is nearest to what the line can do
                val best = speeds.max(); if (v > 0 && v >= best * 0.8) pace.came(best.toLong(), 1000)
                state.update { it.copy(lineRate = pace.estimate) }
                val now = s.sending ?: continue; if (s.loading || s.paused) continue
                dry = if (s.buffering) dry + 1 else 0
                if (dry < 2) continue
                // every change costs a pause here, so Auto makes one only when the picture stands still already
                if (chosen != null) { if (!s.strained) state.update { it.copy(strained = true) } }
                else o.qualities.filter { it.bitrate < now.bitrate }.let { l -> l.firstOrNull { it.bitrate < pace.estimate * 0.7 } ?: l.lastOrNull() }?.let { dry = 0; take(it) }
            }
        }
    }

    /** The qualities of a stream only the engine can read, as it names them: "Bitrate: 2.900 Mbps (h264 [Main] 1280x720 25 fps …". */
    private fun editions(m: Mpv): List<Quality> = (0 until (m.int("edition-list/count") ?: 0)).mapNotNull { i ->
        val t = m.string("edition-list/$i/title")?.takeIf { it.startsWith("Bitrate") } ?: return@mapNotNull null
        val size = Regex("(\\d{2,5})x(\\d{2,5})").find(t) ?: return@mapNotNull null; val rate = Regex("([\\d.]+) ([kM])bps").find(t)
        Quality(i + 1, size.groupValues[1].toInt(), size.groupValues[2].toInt(), rate?.let { (it.groupValues[1].toDouble() * if (it.groupValues[2] == "M") 1e6 else 1e3).toLong() } ?: 0, Regex("([\\d.]+) fps").find(t)?.groupValues?.get(1)?.toDoubleOrNull() ?: 0.0, index = i)
    }.sortedByDescending { it.width.toLong() * it.height }

    private fun take(q: Quality) {
        val m = engine() ?: return; val at = position()
        m.set("start", if (state.value.isLive || at < 1) "none" else "%.2f".format(java.util.Locale.ROOT, at)); m.set("edition", "${q.index}")
        state.update { it.copy(sending = q, wanted = q, showing = null) }
    }

    // ------------------------------------------------------------------ what the viewer wants

    /** [key] is "auto", "high" or the key of a quality. [everywhere] makes it the wish for all stations that have none of their own. */
    fun choose(key: String, everywhere: Boolean) {
        val s = state.value; val uri = s.entry?.uri ?: ""
        settings.update { if (everywhere || uri.isEmpty()) it.copy(quality = key, qualityOf = it.qualityOf - keyOf(uri)) else it.copy(qualityOf = (it.qualityOf + (keyOf(uri) to key)).entries.toList().takeLast(400).associate { x -> x.key to x.value }) }
        val o = opened; val q = o?.let { LiveStream.wish(key, it.qualities, Decoders::plays) }
        chosen = q; state.update { it.copy(choice = key, strained = false) }
        val f = feed
        if (f != null) f.choose(q) else if (alone && o != null) (q ?: pace.first(o.qualities, lines)).let { if (it != s.sending) take(it) }
    }

    fun back(seconds: Double) = place((state.value.behind + seconds))
    /** Goes to a moment that many seconds before the newest one. */
    fun place(behind: Double) {
        val f = feed ?: return again(); val media = f.latest ?: return; val o = opened ?: return
        val at = behind.coerceIn(0.0, (media.seconds - media.target).coerceAtLeast(0.0)); val now = f.status.value
        opened = Opened(o.fetch, o.qualities, true, media, now.sending); from = chosen to if (at < usual + 2) 0.0 else at
        again()
    }

    private fun again() { retry?.cancel(); reopen() }

    /** Playing goes on after a stop of [seconds]. A station that keeps nothing to go back to has moved on in the meantime: join it where it is. */
    fun resumed(seconds: Double): Boolean {
        val s = state.value; if (!s.isLive || s.window > 0 || s.loading || seconds < 25) return false
        if (feed != null) place(0.0) else again(); return true
    }

    // ------------------------------------------------------------------ when the line breaks

    /** The engine ran dry in the middle. */
    fun stalled() { if (playedSince > 0 && System.nanoTime() - playedSince > 3_000_000_000L) feed?.stalled() }

    /**
     * The stream ended or could not be opened. True when it will be tried again: soon at first, then less often. A station that
     * never played is asked only once more, so its viewer hears of it.
     */
    fun dropped(): Boolean {
        val s = state.value; if (!s.isLive || s.entry == null) return false
        if (feed?.status?.value?.over == true) return false
        if (playedSince > 0 && System.nanoTime() - playedSince > 20_000_000_000L) retries = 0
        val most = if (playedSince > 0) WAITS.size else 1
        if (online && retries >= most) { retries = 0; return false }
        val wait = WAITS[minOf(retries, WAITS.lastIndex)]; retries++
        state.update { it.copy(reconnecting = retries, loading = true, buffering = false, error = null) }
        retry?.cancel(); retry = scope.launch { var left = wait; while (left > 0 || !online) { delay(250); left -= 250; if (!online && left < -90_000) break }; reopen() }
        return true
    }
    val trying: Boolean get() = retry?.isActive == true

    @Volatile private var online = true; private var listening = false
    private val callback = object : ConnectivityManager.NetworkCallback() {
        private var last: Network? = null
        override fun onAvailable(network: Network) { val new = last != null && last != network || !online; last = network; online = true; if (new) scope.launch { pace.forget(); hint(); feed?.again() } }
        override fun onLost(network: Network) { online = false }
    }
    private fun listen() { if (listening) return; listening = runCatching { net.registerDefaultNetworkCallback(callback) }.isSuccess; online = net.activeNetwork != null }
    /** Before anything was measured: half of what the phone believes, and never much. */
    private fun hint() { val c = runCatching { net.getNetworkCapabilities(net.activeNetwork) }.getOrNull() ?: return; if (c.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) pace.forget((c.linkDownstreamBandwidthKbps * 500L).coerceIn(900_000, 6_000_000)) }

    /** Lets go of the stream. [whole] also forgets the tries: another film begins. */
    fun leave(whole: Boolean = true) {
        watch?.cancel(); ticks?.cancel(); feed?.close(); feed = null; alone = false; soft = false; cached = 0.0
        if (whole) { retry?.cancel(); retries = 0; playedSince = 0; opened = null; from = null; if (listening) { listening = false; runCatching { net.unregisterNetworkCallback(callback) } } }
    }

    private companion object { const val SOFT = 1088; val WAITS = longArrayOf(700, 1500, 3000, 6000, 10_000, 15_000, 20_000, 30_000) }
}
