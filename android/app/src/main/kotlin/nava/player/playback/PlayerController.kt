package nava.player.playback

import android.content.BroadcastReceiver
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.graphics.Bitmap
import android.media.AudioAttributes
import android.media.AudioFocusRequest
import android.media.AudioManager
import android.media.MediaExtractor
import android.media.MediaFormat
import android.net.Uri
import android.os.Handler
import android.os.Looper
import android.util.Log
import android.view.Surface
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.core.graphics.get
import androidx.core.graphics.scale
import androidx.core.net.toUri
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken
import com.google.common.util.concurrent.ListenableFuture
import dev.jdtech.mpv.MPVLib
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.async
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import nava.player.core.Fa
import nava.player.core.JsonStore
import nava.player.core.Languages
import nava.player.core.Net
import nava.player.core.Note
import kotlinx.coroutines.CancellationException
import nava.player.live.Quality
import nava.player.core.Settings
import nava.player.core.Say
import nava.player.core.t
import nava.player.media.History
import nava.player.media.HistoryEntry
import nava.player.media.Kind
import nava.player.media.Library
import nava.player.media.MediaEntry
import nava.player.subs.Cue
import nava.player.subs.MkvSubtitles
import nava.player.subs.OnlineSubtitles
import nava.player.subs.SubtitleParser
import nava.player.subs.SubtitleSession
import nava.player.voice.VoiceOver
import java.io.File
import java.io.FileInputStream
import java.security.MessageDigest

data class Track(val id: Int, val type: String, val title: String?, val language: String?, val codec: String, val source: Int, val external: Boolean, val file: String?, val forced: Boolean, val channels: Int) {
    val isText: Boolean get() = codec in setOf("subrip", "ass", "ssa", "webvtt", "mov_text", "text")
    val label: String get() {
        val lang = Languages.nameOf(language)
        val name = title?.takeIf { it.isNotBlank() && !it.equals(lang, true) }
        return listOfNotNull(lang, name?.let(Fa::ltr)).joinToString(Fa.SEP).ifEmpty { t("شمارهٔ ${Fa.num(id)}", "Track $id") }
    }
}

data class PlayerState(
    val entry: MediaEntry? = null,
    val queue: List<MediaEntry> = emptyList(),
    val index: Int = 0,
    val loading: Boolean = false,
    val buffering: Boolean = false,
    val paused: Boolean = true,
    val ended: Boolean = false,
    val error: Say? = null,
    val duration: Double = 0.0,
    val seekable: Boolean = true,
    val width: Int = 0,
    val height: Int = 0,
    val tracks: List<Track> = emptyList(),
    /** What the stream says of itself: true, false, or null when it says nothing. */
    val live: Boolean? = null,
    /** The qualities the stream really has, the best first; which one was chosen ("auto", "high" or its key), is on its way and is being fetched. */
    val qualities: List<Quality> = emptyList(),
    val choice: String = "auto",
    val wanted: Quality? = null,
    val sending: Quality? = null,
    /** The quality of the picture on the screen, when it is known; a decoder may tell another size than it shows. */
    val showing: Quality? = null,
    /** The line cannot carry the quality the viewer insists on. */
    val strained: Boolean = false,
    val waiting: Boolean = false,
    val reconnecting: Int = 0,
    /** Seconds of the past a station keeps (0: none), how far behind it the picture is, and whether that is more than usual. */
    val window: Double = 0.0,
    val behind: Double = 0.0,
    val late: Boolean = false,
    /** Bits per second the line carried lately. */
    val lineRate: Long = 0,
    val audio: Int = 0,
    val sub: Int = 0,
    val speed: Double = 1.0,
    val codec: String = "",
    val fps: Double = 0.0,
    val hdr: Boolean = false,
    val hardware: String = "",
    val repeat: Int = 0,           // 0 off, 1 all, 2 one
    val shuffle: Boolean = false,
    val loopA: Double? = null,
    val loopB: Double? = null,
    val chapters: List<Pair<String, Double>> = emptyList(),
) {
    val isVideo: Boolean get() = entry != null && entry.kind != Kind.Audio
    val isLive: Boolean get() = live ?: ((entry?.kind == Kind.Channel || entry?.kind == Kind.Stream && !loading) && duration <= 0)
    /** A live stream its viewer can go back in. */
    val canRewind: Boolean get() = isLive && window > 0
    val audioTracks: List<Track> get() = tracks.filter { it.type == "audio" }
    val subTracks: List<Track> get() = tracks.filter { it.type == "sub" }
    val hasNext: Boolean get() = index < queue.lastIndex || repeat == 1
    val aspect: Float get() = if (width > 0 && height > 0) width / height.toFloat() else 16f / 9f
}

/** Everything that plays goes through here: the queue, the engine, resuming, tracks, sound, picture and subtitles. */
class PlayerController(
    private val context: Context, private val scope: CoroutineScope,
    private val settings: JsonStore<Settings>, private val history: JsonStore<History>, private val library: Library,
) : MPVLib.EventObserver, MPVLib.LogObserver {
    private val _state = MutableStateFlow(PlayerState())
    val state: StateFlow<PlayerState> = _state
    private val _position = MutableStateFlow(0.0)
    val position: StateFlow<Double> = _position
    private val _shown = MutableStateFlow(0.0)
    /** The position for eyes: no more often than a time line can show it, four times a second for a long film. */
    val shown: StateFlow<Double> = _shown
    private val _jumps = MutableStateFlow(0)
    /** Counts the jumps: the lock screen and the notification draw their own line and must hear of each. */
    val jumps: StateFlow<Int> = _jumps
    var buffered by mutableFloatStateOf(0f); private set

    private val audio = context.getSystemService(AudioManager::class.java)
    private val session = audio.generateAudioSessionId()
    private var engine: Mpv? = null
    private val sound = SoundTools(session)
    val subs = SubtitleSession(context, scope, settings.state)
    val voice = VoiceOver(context, scope, subs, { settings.value }, { _position.value }, { !_state.value.paused }, { k -> duck = k; volume() })

    /** The player page lends a way to copy the picture that is on the screen. */
    var grab: (suspend (width: Int) -> Bitmap?)? = null
    /** Where the picture is in the window: the floating window grows out of that place. */
    val place = MutableStateFlow<android.graphics.Rect?>(null)
    var enhance by mutableStateOf(Enhance.Off); private set
    /** The original picture is shown for as long as a finger rests on "compare". */
    var comparing by mutableStateOf(false); private set
    var adjustments by mutableStateOf(mapOf<String, Int>()); private set
    var subDelay by mutableFloatStateOf(0f); private set
    var audioDelay by mutableFloatStateOf(0f); private set
    var zoom by mutableStateOf("fit"); private set
    var sleepAt by mutableStateOf<Long?>(null); private set
    var sleepAtEnd by mutableStateOf(false); private set
    val failedChannels = HashSet<String>()
    val live = LiveControl(context, scope, settings, _state, { _position.value }, { engine }, { open(null) })

    private var surface: Triple<Surface, Int, Int>? = null
    private var duck = 1f; private var fade = 1f; private var boost = 100.0
    private var restoreSpeed: Double? = null
    private var pendingTracks: HistoryEntry? = null
    private var pausedByFocus = false; @Volatile private var stoodSince = 0L
    private var saver: Job? = null; private var sleeper: Job? = null; private var cueJob: Job? = null
    private var media: ListenableFuture<MediaController>? = null
    private var order: List<MediaEntry> = emptyList()
    private val main = Handler(Looper.getMainLooper())

    init {
        scope.launch { settings.state.map { Triple(it.equalizer, it.dialogue, it.loudness) }.distinctUntilChanged().collect { if (engine != null) sound.apply(it.first, it.second, it.third) } }
        scope.launch { settings.state.map { it.hardware }.distinctUntilChanged().collect { if (engine != null) decode() } }
        scope.launch { _position.collect { p -> val whole = _state.value.duration; if (kotlin.math.abs(p - _shown.value) >= (if (whole > 0) minOf(0.25, whole / 1500) else 0.25) || p == 0.0) _shown.value = p } }
        scope.launch { settings.state.map { it.look }.distinctUntilChanged().collect { if (enhance == Enhance.Manual) tune() } }
        // the size of the film, its frames in a second and its kind of light decide what is done to it
        scope.launch { _state.map { listOf(it.showing?.height ?: it.height, it.fps.toInt(), it.hdr, it.live) }.distinctUntilChanged().collect { tune() } }
    }

    private fun mpv(): Mpv = engine ?: Mpv(context, session, settings.value.hardware, this, this).also { m ->
        engine = m; decoding = Mpv.hwdec(settings.value.hardware)
        m.observe("time-pos", 5); m.observe("duration", 5); m.observe("pause", 3); m.observe("paused-for-cache", 3); m.observe("seeking", 3)
        m.observe("eof-reached", 3); m.observe("track-list", 0); m.observe("aid", 1); m.observe("sid", 1); m.observe("speed", 5)
        m.observe("video-params/dw", 4); m.observe("video-params/dh", 4); m.observe("sub-text", 1); m.observe("seekable", 3)
        m.observe("demuxer-cache-time", 5); m.observe("hwdec-current", 1); m.observe("container-fps", 5); m.observe("video-codec", 1); m.observe("video-params/gamma", 1)
        surface?.let { (s, w, h) -> m.attach(s, w, h) }
        settings.value.let { sound.apply(it.equalizer, it.dialogue, it.loudness) }
    }

    // ------------------------------------------------------------------ what plays

    fun play(list: List<MediaEntry>, index: Int = 0, from: Double? = null) {
        if (list.isEmpty()) return
        order = list
        val s = _state.value
        val queue = if (s.shuffle && list.size > 1) listOf(list[index]) + (list - list[index]).shuffled() else list
        _state.update { it.copy(queue = queue, index = if (s.shuffle) 0 else index) }
        open(from)
    }

    fun play(entry: MediaEntry, from: Double? = null) = play(listOf(entry), 0, from)

    fun jump(index: Int) { if (index in _state.value.queue.indices) { remember(); _state.update { it.copy(index = index) }; open(null) } }

    fun next() {
        val s = _state.value
        when { s.index < s.queue.lastIndex -> jump(s.index + 1); (s.repeat == 1 || s.isLive) && s.queue.isNotEmpty() -> jump(0) }
    }

    fun previous() {
        val s = _state.value
        // a station has no beginning to go back to: the one before it is meant, and before the first stands the last
        if (s.isLive) { if (s.queue.size > 1) jump(if (s.index == 0) s.queue.lastIndex else s.index - 1) }
        else if (_position.value > 5 || s.index == 0) seek(0.0) else jump(s.index - 1)
    }

    private fun open(from: Double?) {
        val s = _state.value; val e = s.queue.getOrNull(s.index) ?: return
        val m = mpv(); connect()
        saver?.cancel(); cueJob?.cancel(); subs.clear(); if (voice.on) voice.stop()
        val again = s.entry?.uri == e.uri && s.isLive; if (!again) { if (s.isLive) m.command("stop"); live.leave() }
        val past = history.value.items.firstOrNull { it.entry.uri == e.uri }
        val start = from ?: past?.takeIf { settings.value.resume && !it.finished && it.position > 8 && e.kind == Kind.Video }?.position ?: 0.0
        pendingTracks = past
        _position.value = start; buffered = 0f; subDelay = 0f; audioDelay = 0f
        _state.update { PlayerState(entry = e, queue = it.queue, index = it.index, loading = true, paused = false, duration = e.seconds, speed = if (e.kind == Kind.Channel) 1.0 else it.speed, repeat = it.repeat, shuffle = it.shuffle, reconnecting = if (again) it.reconnecting else 0, live = if (again) it.live else null) }
        opening?.cancel(); opening = scope.launch {
            if (again) m.command("stop")
            val url = runCatching { if (e.uri.startsWith("http", true)) live.prepare(e) else withContext(Dispatchers.IO) { address(e) } }.getOrElse { ex ->
                if (ex is CancellationException) throw ex
                Note.w("Nava", "open: ${ex.message}")
                _state.update { it.copy(loading = false, paused = true, error = Say("این فایل باز نشد؛ شاید جابه‌جا یا پاک شده باشد.", "This file couldn't be opened. It may have been moved or deleted.")) }
                return@launch
            }
            // the page of the player is on its way: sound and picture start together
            if (e.kind != Kind.Audio) for (i in 0 until 30) { if (surface != null) break; delay(20) }
            if (_state.value.entry?.uri != e.uri) return@launch
            // the film before lets go first: a decoder rebuilt for settings meant for the next film can wait forever for its picture
            m.command("stop")
            m.set("user-agent", e.agent.ifEmpty { Net.AGENT }); m.set("referrer", e.referer)
            m.set("start", if (start > 0) "%.2f".format(java.util.Locale.ROOT, start) else "none")
            m.picture(e.kind != Kind.Audio); m.set("sid", "no"); m.set("aid", "auto")
            m.set("sub-delay", 0.0); m.set("audio-delay", 0.0); m.set("ab-loop-a", "no"); m.set("ab-loop-b", "no")
            m.set("cache", if (e.uri.startsWith("http")) "yes" else "auto"); m.set("cache-pause-wait", if (_state.value.live == true) 2.0 else 1.0)
            copying = misses >= 2
            applyEnhance(Enhance.of(settings.value.enhanceShows[e.groupKey] ?: settings.value.enhance))
            m.command("loadfile", url, "replace"); if (e.kind != Kind.Audio) care.begin() else care.end()
            focus(); m.set("pause", false); fade = 1f; volume()
        }
        if (Log.isLoggable("Nava.meter", Log.DEBUG)) meter()
        saver = scope.launch { while (isActive) { delay(8000); if (!_state.value.paused) remember() } }
    }

    private var opening: Job? = null
    private var measuring: Job? = null

    /** For tests: "adb shell setprop log.tag.Nava.meter DEBUG" writes the numbers of the playback four times a second, and nothing that names it. */
    private fun meter() {
        measuring?.cancel(); measuring = scope.launch(Dispatchers.Default) {
            while (isActive) {
                val s = _state.value; val m = engine
                Log.d("Nava.meter", "%d %.2f h=%d send=%d want=%d buf=%.1f wait=%d drop=%s dec=%s av=%.3f line=%d behind=%.1f live=%s load=%d try=%d work=%d".format(java.util.Locale.ROOT, android.os.SystemClock.elapsedRealtime(), _position.value, s.showing?.height ?: s.height, s.sending?.height ?: 0, s.wanted?.height ?: 0,
                    live.cached - _position.value, if (s.buffering) 1 else 0, m?.string("frame-drop-count"), m?.string("decoder-frame-drop-count"), m?.double("avsync") ?: 0.0, s.lineRate / 1000, s.behind, s.live, if (s.loading) 1 else 0, s.reconnecting, plan.load))
                delay(250)
            }
        }
    }

    private fun address(e: MediaEntry): String {
        val uri = e.uri.toUri()
        return when (uri.scheme) {
            "content" -> "fdclose://" + checkNotNull(context.contentResolver.openFileDescriptor(uri, "r")).detachFd()
            "file" -> uri.path!!
            else -> e.uri
        }
    }

    fun retry() { live.leave(); if (_state.value.entry != null) open(_position.value.takeIf { it > 5 && !_state.value.isLive }) }

    fun stop() {
        remember(); care.end(); saver?.cancel(); opening?.cancel(); subs.clear(); if (voice.on) voice.stop(); cancelSleep()
        engine?.command("stop"); live.leave()
        _state.value = PlayerState(repeat = _state.value.repeat, shuffle = _state.value.shuffle); _position.value = 0.0
        unfocus()
        media?.let { MediaController.releaseFuture(it) }; media = null
    }

    // ------------------------------------------------------------------ transport

    fun toggle() { val s = _state.value; if (s.ended) seek(0.0) else if (s.paused) resume() else pause() }
    fun pause() { pausedByFocus = false; engine?.set("pause", true); remember() }
    fun resume() { if (_state.value.entry == null) return; focus(); connect()
        val stood = if (stoodSince > 0) (System.nanoTime() - stoodSince) / 1e9 else 0.0
        if (!live.resumed(stood)) engine?.set("pause", false)
    }

    fun seek(to: Double, exact: Boolean = true) {
        val d = _state.value.duration; val at = if (d > 0) to.coerceIn(0.0, (d - 0.5).coerceAtLeast(0.0)) else to.coerceAtLeast(0.0)
        val ended = _state.value.ended
        _position.value = at; _state.update { it.copy(ended = false) }; _jumps.value++
        engine?.command("seek", "%.3f".format(java.util.Locale.ROOT, at), if (exact) "absolute+exact" else "absolute+keyframes")
        // the engine pauses at the end of a film: who goes back from there wants to see that place again
        if (ended) resume()
    }

    fun skip(seconds: Double) { if (_state.value.canRewind) live.back(-seconds) else seek(_position.value + seconds) }

    fun speed(v: Double) { engine?.set("speed", v.coerceIn(0.25, 4.0)); _state.update { it.copy(speed = v) } }
    fun holdFast(on: Boolean) {
        if (on && restoreSpeed == null) { restoreSpeed = _state.value.speed; speed(settings.value.holdSpeed.toDouble()) }
        else if (!on) restoreSpeed?.let { speed(it); restoreSpeed = null }
    }

    fun repeat(mode: Int) { engine?.set("loop-file", if (mode == 2) "inf" else "no"); _state.update { it.copy(repeat = mode) } }
    fun shuffle(on: Boolean) {
        val s = _state.value; val now = s.entry ?: return _state.update { it.copy(shuffle = on) }
        val queue = if (on) listOf(now) + (order - now).shuffled() else order.ifEmpty { s.queue }
        _state.update { it.copy(shuffle = on, queue = queue, index = queue.indexOf(now).coerceAtLeast(0)) }
    }

    fun loopMark() {
        val s = _state.value; val at = _position.value
        when {
            s.loopA == null -> { engine?.set("ab-loop-a", at); _state.update { it.copy(loopA = at) } }
            s.loopB == null && at > s.loopA + 0.5 -> { engine?.set("ab-loop-b", at); _state.update { it.copy(loopB = at) } }
            else -> { engine?.set("ab-loop-a", "no"); engine?.set("ab-loop-b", "no"); _state.update { it.copy(loopA = null, loopB = null) } }
        }
    }

    /** 100 is the file's own loudness; up to 150 for quiet films. */
    fun boost(percent: Double) { boost = percent; volume() }
    val boosted: Double get() = boost
    private fun volume() { engine?.set("volume", boost * duck * fade) }

    // ------------------------------------------------------------------ picture

    fun attach(s: Surface, width: Int, height: Int) { surface = Triple(s, width, height); engine?.attach(s, width, height); tune() }
    fun resize(width: Int, height: Int) {
        if (surface?.let { it.second == width && it.third == height } == true) return
        surface = surface?.copy(second = width, third = height); engine?.resize(width, height); tune()
        // the first picture after a turn still goes into a buffer of the old size. A running film is right with its next frame; a
        // resting one has no next frame, so it is drawn again
        resizing?.cancel(); resizing = scope.launch { for (wait in longArrayOf(60, 160, 400)) { delay(wait); if (_state.value.paused) engine?.redraw() } }
    }
    private var resizing: Job? = null
    fun detach() { surface = null; engine?.detach() }

    fun enhance(e: Enhance) {
        val entry = _state.value.entry
        settings.update { if (entry?.parsed != null) it.copy(enhanceShows = it.enhanceShows + (entry.groupKey to e.id)) else it.copy(enhance = e.id) }
        applyEnhance(e)
    }

    private fun applyEnhance(e: Enhance) { enhance = e; tune() }

    val care = Care(context, scope, { engine }, { _state.value }) { tune() }
    /** What is done to the picture at the moment; the panel tells it. */
    var plan by mutableStateOf(Plan.NONE); private set
    private var applied = ""; private var refusing = false

    private fun source(): Source {
        val s = _state.value; val q = s.showing; val e = s.entry; val w = q?.width ?: s.width.takeIf { it > 0 } ?: e?.width ?: 0; val h = q?.height ?: s.height.takeIf { it > 0 } ?: e?.height ?: 0
        // a film taken upright is told by its longer side
        return Source(maxOf(w, h), minOf(w, h).takeIf { it > 0 } ?: maxOf(w, h), s.fps, s.isLive, s.hdr, surface?.second ?: 0, surface?.third ?: 0).let { if (h > w) it.copy(screenWidth = it.screenHeight, screenHeight = it.screenWidth) else it }
    }

    /** Works out again what is done to the picture: another mode, film or screen, or a phone that needs a rest. */
    private fun tune() {
        val m = engine ?: return; if (refusing || _state.value.entry?.kind == Kind.Audio) return
        val s = source(); val made = Plan.of(enhance, settings.value.look, s, care.most(s, enhance.network.isNotEmpty()), m.shaderDir)
        if (made.copies != plan.copies) { plan = made; decode() } else plan = made
        val told = if (comparing) Plan.NONE else made
        if (told.key == applied) return
        applied = told.key; for ((k, v) in told.options) m.set(k, if (k == "deband" && smooth) "yes" else v); m.set("glsl-shaders", told.shaders.joinToString(":")); care.runs(told.load)
        Note.i("Nava.picture", "${enhance.id}: load ${told.load}, ${told.shaders.size} shaders, ${s.height}p to ${s.shown.second}")
    }

    private var decoding = ""
    /** Frames that never came the straight way leave a blue picture. The film then goes on with copied frames; after two such films, every film does. */
    private var copying = false
    private var misses = 0
    private fun missed() { if (!copying) { copying = true; misses++; decode() } }
    private fun decode() { val m = engine ?: return; val way = Mpv.hwdec(settings.value.hardware && !live.soft, plan.copies || copying); if (way != decoding) { decoding = way; m.decoder(way) } }

    fun compare(on: Boolean) {
        comparing = on; tune()
        adjustments.forEach { (k, v) -> engine?.set(k, if (on) "0" else "$v") }
    }

    fun adjust(name: String, value: Int) { adjustments = adjustments + (name to value); engine?.set(name, "$value") }
    fun resetPicture() { adjustments.keys.forEach { engine?.set(it, "0") }; adjustments = emptyMap(); deband(false); enhance(Enhance.Off) }
    /** Steps of colour are smoothed whatever the mode does. */
    var smooth by mutableStateOf(false); private set
    fun deband(on: Boolean) { smooth = on; engine?.set("deband", if (on) "yes" else plan.options["deband"] ?: "no") }

    /** fit: the whole picture. fill: no black bars. stretch: neither cut nor bars. Or a zoom made with two fingers. */
    fun zoom(mode: String) {
        zoom = mode; val m = engine ?: return
        m.set("panscan", if (mode == "fill") 1.0 else 0.0); m.set("keepaspect", mode != "stretch"); m.set("video-zoom", 0.0)
        m.set("video-pan-x", 0.0); m.set("video-pan-y", 0.0)
    }

    fun pinch(log2: Double, panX: Double, panY: Double) { zoom = "free"; engine?.run { set("panscan", 0.0); set("video-zoom", log2); set("video-pan-x", panX); set("video-pan-y", panY) } }

    /** The film's picture at this moment. This build of the engine cannot write pictures, so the frame comes from the file, or else from the screen. */
    suspend fun screenshot(): Snapshot? {
        val s = _state.value; val e = s.entry ?: return null; val at = _position.value
        val reading = if (s.isLive || e.uri.startsWith("http")) null else scope.async(Dispatchers.IO) { Snapshot.fromFile(context, e.uri.toUri(), at, s.aspect) }
        val picture = reading?.let { withTimeoutOrNull(4000) { it.await() } } ?: grab?.invoke(s.width.coerceIn(640, 1920)) ?: return null
        return withContext(Dispatchers.IO) { runCatching { Snapshot.save(context, picture, e.parsed?.title ?: e.title, at) }.getOrNull() }
    }

    // ------------------------------------------------------------------ tracks

    fun audioTrack(id: Int) { engine?.set("aid", "$id") }

    fun subtitle(id: Int) {
        engine?.set("sid", if (id == 0) "no" else "$id")
        _state.update { it.copy(sub = id) }
        val track = _state.value.subTracks.firstOrNull { it.id == id }
        if (track == null) { cueJob?.cancel(); subs.clear() } else openCues(track)
    }

    /** A subtitle file the viewer chose, downloaded or found beside the film. */
    fun addSubtitle(file: File, title: String?, language: String?, select: Boolean = true) {
        engine?.command("sub-add", file.path, "auto", title ?: file.nameWithoutExtension, language ?: guess(file.nameWithoutExtension))
        if (select) scope.launch {
            for (i in 0 until 30) { delay(60); _state.value.subTracks.lastOrNull { it.file == file.path }?.let { subtitle(it.id); return@launch } }
        }
    }

    suspend fun addSubtitle(uri: Uri) {
        val e = library.describe(uri)
        val f = File(context.cacheDir, "subs/" + e.name.ifEmpty { "subtitle.srt" }.replace('/', '_')).apply { parentFile?.mkdirs() }
        withContext(Dispatchers.IO) { context.contentResolver.openInputStream(uri)?.use { i -> f.outputStream().use { i.copyTo(it) } } }
        addSubtitle(f, null, null)
    }

    suspend fun addOnline(found: OnlineSubtitles.Found) {
        val bytes = OnlineSubtitles.download(found)
        val f = File(context.filesDir, "subtitles/" + sha(_state.value.entry?.uri ?: "") + "-" + found.name.replace(Regex("[^\\w.\\- ]"), "_")).apply { parentFile?.mkdirs() }
        withContext(Dispatchers.IO) { f.writeBytes(SubtitleParser.decode(bytes).encodeToByteArray()) }
        addSubtitle(f, found.name.substringBeforeLast('.'), found.language)
    }

    suspend fun fingerprint(): Pair<Long, String>? = withContext(Dispatchers.IO) {
        val e = _state.value.entry?.takeIf { it.kind == Kind.Video && !it.uri.startsWith("http") } ?: return@withContext null
        runCatching { stream(e)?.use { OnlineSubtitles.fingerprint(it.channel) } }.getOrNull()
    }

    fun shiftSubtitles(by: Float) { subDelay = if (by == 0f) 0f else subDelay + by; engine?.set("sub-delay", subDelay.toDouble()) }
    fun shiftAudio(by: Float) { audioDelay = if (by == 0f) 0f else audioDelay + by; engine?.set("audio-delay", audioDelay.toDouble()) }

    private fun guess(name: String): String {
        val tail = name.lowercase().split('.', '_', '-', ' ').takeLast(3)
        return tail.firstNotNullOfOrNull { p -> Languages.all.firstOrNull { p == it.name.lowercase() || p in it.tags || p == "farsi" && it.code == "fa" } }?.tags?.last() ?: ""
    }

    private fun stream(e: MediaEntry): FileInputStream? =
        if (e.uri.startsWith("content")) context.contentResolver.openFileDescriptor(e.uri.toUri(), "r")?.let { android.os.ParcelFileDescriptor.AutoCloseInputStream(it) } else File(e.uri.toUri().path ?: e.uri).takeIf { it.exists() }?.inputStream()

    private fun openCues(track: Track) {
        cueJob?.cancel()
        val e = _state.value.entry ?: return
        val styled = track.codec == "ass" || track.codec == "ssa"
        if (!track.isText || (styled && !settings.value.translate)) { subs.native(); engine?.set("sub-visibility", true); return }
        engine?.set("sub-visibility", false)
        cueJob = scope.launch {
            val cues = withContext(Dispatchers.IO) {
                runCatching {
                    when {
                        track.external && track.file != null && !track.file.startsWith("http") -> File(track.file).takeIf { it.exists() }?.let { SubtitleParser.parse(it.readBytes(), it.name) }
                        track.external || e.uri.startsWith("http") -> null
                        track.codec == "mov_text" -> movText(e, track)
                        else -> stream(e)?.use { MkvSubtitles(it.channel).read(track.source) { !isActive } }
                    }
                }.onFailure { Note.w("Nava", "subtitles: ${it.message}") }.getOrNull()
            }
            if (_state.value.sub != track.id) return@launch
            if (cues.isNullOrEmpty()) { subs.live(track.language); engine?.string("sub-text")?.let(subs::liveLine) }
            else { subs.load(cues, track.language, e.title); subs.follow(_position.value) }
        }
    }

    /** Text tracks of MP4 files, through Android's own reader. */
    private fun movText(e: MediaEntry, track: Track): List<Cue>? {
        val x = MediaExtractor()
        try {
            if (e.uri.startsWith("content")) x.setDataSource(context, e.uri.toUri(), null) else x.setDataSource(e.uri.toUri().path ?: e.uri)
            val texts = (0 until x.trackCount).filter { x.getTrackFormat(it).getString(MediaFormat.KEY_MIME)?.startsWith("text/") == true }
            val at = texts.getOrNull(_state.value.subTracks.filter { !it.external }.indexOfFirst { it.id == track.id }) ?: return null
            x.selectTrack(at)
            val buffer = java.nio.ByteBuffer.allocate(1 shl 16); val raw = ArrayList<Pair<Double, String>>()
            while (true) {
                val n = x.readSampleData(buffer, 0); if (n < 0) break
                val len = if (n >= 2) ((buffer.get(0).toInt() and 0xFF) shl 8) or (buffer.get(1).toInt() and 0xFF) else 0
                val b = ByteArray(minOf(len, n - 2).coerceAtLeast(0)); buffer.position(2.coerceAtMost(n)); if (b.isNotEmpty()) buffer.get(b); buffer.clear()
                raw += x.sampleTime / 1e6 to SubtitleParser.clean(b.decodeToString(), false)
                x.advance()
            }
            // an empty sample is the pause after a line
            return raw.mapIndexedNotNull { i, (start, text) -> if (text.isEmpty()) null else Cue(start, raw.getOrNull(i + 1)?.first ?: (start + 4), text) }
        } finally { x.release() }
    }

    // ------------------------------------------------------------------ what the engine says (its own thread)

    override fun eventProperty(name: String) { if (name == "track-list") readTracks() }
    override fun eventProperty(name: String, value: Long) {
        when (name) { "video-params/dw" -> _state.update { it.copy(width = value.toInt()) }; "video-params/dh" -> _state.update { it.copy(height = value.toInt()) } }
    }
    override fun eventProperty(name: String, value: Double) {
        when (name) {
            "time-pos" -> if (!_state.value.loading) { _position.value = value; subs.follow(value + -subDelay) }
            "duration" -> _state.update { it.copy(duration = if (it.live == true) 0.0 else value) }
            "speed" -> _state.update { it.copy(speed = value) }
            "demuxer-cache-time" -> { live.cached = value; val d = _state.value.duration; buffered = if (d > 0) (value / d).toFloat().coerceIn(0f, 1f) else 0f }
            "container-fps" -> _state.update { it.copy(fps = value) }
        }
    }
    override fun eventProperty(name: String, value: Boolean) {
        when (name) {
            "pause" -> { stoodSince = if (value) System.nanoTime() else 0; _state.update { it.copy(paused = value) } }
            "paused-for-cache" -> { _state.update { it.copy(buffering = value) }; if (value) live.stalled() }
            "seekable" -> _state.update { it.copy(seekable = value) }
            "eof-reached" -> if (value) main.post(::finished)
        }
    }
    override fun eventProperty(name: String, value: String) {
        when (name) {
            "aid" -> _state.update { it.copy(audio = value.toIntOrNull() ?: 0) }
            "sub-text" -> main.post { subs.liveLine(value) }
            "hwdec-current" -> _state.update { it.copy(hardware = value) }
            "video-codec" -> _state.update { it.copy(codec = value) }
            "video-params/gamma" -> _state.update { it.copy(hdr = value == "pq" || value == "hlg") }
        }
    }

    override fun event(event: Int) {
        when (event) {
            MPVLib.MpvEvent.MPV_EVENT_FILE_LOADED -> { readTracks(); main.post(::loaded) }
            MPVLib.MpvEvent.MPV_EVENT_PLAYBACK_RESTART -> _state.update { it.copy(loading = false, buffering = false, error = null) }
        }
    }

    override fun eventEndFile(reason: Int, error: Int) {
        if (reason != MPVLib.MpvEndFileReason.MPV_END_FILE_REASON_ERROR) return
        val e = _state.value.entry ?: return
        main.post { if (_state.value.entry?.uri == e.uri && !live.dropped()) failed(e) }
    }

    private fun failed(e: MediaEntry) {
        if (e.kind == Kind.Channel) failedChannels += e.uri
        _state.update {
            it.copy(loading = false, buffering = false, paused = true, reconnecting = 0, error = when (if (e.kind != Kind.Channel && e.uri.startsWith("http")) Kind.Stream else e.kind) {
                Kind.Channel -> Say("این شبکه الان پخش نمی‌شود.", "This channel isn't on the air right now.")
                Kind.Stream -> Say("این لینک پخش نشد؛ اینترنت و درستی لینک را بررسی کنید.", "This link didn't play. Check the internet and the address.")
                else -> Say("این فایل پخش نشد؛ شاید ناقص باشد.", "This file didn't play. It may be incomplete.")
            })
        }
    }

    override fun logMessage(prefix: String, level: Int, text: String) {
        Note.w("Nava.mpv", "[$prefix] ${text.trim()}")
        if (prefix.startsWith("vo/gpu") && "(status=0)" in text) scope.launch { refuse() }
        if (prefix.endsWith("aimagereader") && "failed" in text) scope.launch { missed() }
    }

    /** Counts the times this phone's graphics chip refused a network; the page says so. */
    var refusals by mutableIntStateOf(0); private set

    /**
     * A shader the chip cannot run leaves mpv with a blue picture. A mode that was running a network goes on without it, on this phone for
     * good; a mode that is nothing but a network, or one refused even without, is switched off, and the film comes back.
     */
    private fun refuse() {
        val e = enhance; if (e == Enhance.Off || plan.shaders.isEmpty()) return
        if (refusing) return
        if (plan.copies) {
            care.refused()
            // one refusal is told in several lines: first the bare film, and what is said after a moment is about the lighter plan
            if (!e.special) { refusing = true; applied = ""; engine?.set("glsl-shaders", ""); scope.launch { delay(900); refusing = false; tune() }; return }
        }
        settings.update { s -> s.copy(enhance = if (s.enhance == e.id) Enhance.Off.id else s.enhance, enhanceShows = s.enhanceShows.filterValues { it != e.id }) }
        applyEnhance(Enhance.Off); refusals++
    }

    private fun readTracks() {
        val m = engine ?: return; val n = m.int("track-list/count") ?: 0
        val list = (0 until n).mapNotNull { i ->
            fun s(k: String) = m.string("track-list/$i/$k")
            val type = s("type") ?: return@mapNotNull null
            Track(m.int("track-list/$i/id") ?: 0, type, s("title"), s("lang"), s("codec") ?: "", m.int("track-list/$i/src-id") ?: 0, m.flag("track-list/$i/external") ?: false, s("external-filename"), m.flag("track-list/$i/forced") ?: false, m.int("track-list/$i/demux-channel-count") ?: 0)
        }
        val chapters = (0 until (m.int("chapter-list/count") ?: 0)).map { (m.string("chapter-list/$it/title") ?: "") to (m.double("chapter-list/$it/time") ?: 0.0) }
        _state.update { it.copy(tracks = list, chapters = chapters) }
    }

    private fun loaded() {
        val e = _state.value.entry ?: return
        failedChannels -= e.uri
        engine?.let(live::loaded); if (_state.value.live == true && _state.value.speed != 1.0) speed(1.0)
        if (e.kind == Kind.Audio) { _state.update { it.copy(loading = false) }; return }
        engine?.set("panscan", if (zoom == "fill") 1.0 else 0.0)
        val past = pendingTracks
        past?.audio?.takeIf { a -> a > 0 && _state.value.audioTracks.any { it.id == a } }?.let(::audioTrack)
        scope.launch {
            val files = withContext(Dispatchers.IO) { library.sidecars(e) + (File(context.filesDir, "subtitles").listFiles { f -> f.name.startsWith(sha(e.uri)) }?.toList() ?: emptyList()) }
            files.forEach { addSubtitle(it, null, null, select = false) }
            if (files.isNotEmpty()) for (i in 0 until 20) { if (_state.value.subTracks.count { it.external } >= files.size) break; delay(50) }
            if (_state.value.entry?.uri != e.uri) return@launch
            val tracks = _state.value.subTracks
            if (past?.sub == 0 && past.position > 60) return@launch
            val target = subs.target
            val pick = past?.sub?.let { s -> tracks.firstOrNull { it.id == s } }
                ?: tracks.firstOrNull { target.matches(it.language) && !it.forced }
                ?: tracks.firstOrNull { it.external && it.isText }
                ?: tracks.firstOrNull { settings.value.translate && it.isText && !it.forced }
                ?: tracks.firstOrNull { !it.forced && it.isText }
            pick?.let { subtitle(it.id) }
        }
    }

    private fun finished() {
        val s = _state.value; if (s.entry == null) return
        // a live stream that stops was cut off: it is taken up again. What came before the new opening does not count
        if (s.isLive) { if (!s.loading && !live.trying && !live.dropped()) _state.update { it.copy(paused = true, error = Say("این پخش زنده تمام شد.", "This live broadcast has ended.")) }; return }
        _state.update { it.copy(ended = true) }
        remember()
        when {
            sleepAtEnd -> cancelSleep()
            // the page counts down to the next episode; music just goes on
            s.entry.kind == Kind.Audio && s.hasNext -> next()
        }
    }

    // ------------------------------------------------------------------ memory

    fun remember() {
        val s = _state.value; val e = s.entry ?: return
        if (e.kind == Kind.Audio || s.error != null) return
        val at = _position.value; val whole = s.duration
        if (e.kind == Kind.Video && at < 3) return
        val done = s.ended || (whole > 60 && at > whole * 0.94)
        val name = "frames/" + sha(e.uri) + ".jpg"
        history.update { h ->
            val old = h.items.firstOrNull { it.entry.uri == e.uri }
            val now = HistoryEntry(e.copy(seconds = whole, width = s.width, height = s.height), if (s.isLive) 0.0 else at, whole, System.currentTimeMillis(), done, if (File(context.filesDir, name).exists()) name else old?.frame ?: "", s.audio, s.sub)
            History((listOf(now) + h.items.filter { it.entry.uri != e.uri }).take(200))
        }
        val copy = grab ?: return
        if (s.isVideo && !s.loading) scope.launch {
            val b = copy(1280) ?: return@launch
            withContext(Dispatchers.IO) {
                if (!dark(b)) runCatching { val f = File(context.filesDir, name).apply { parentFile?.mkdirs() }; val temp = File(f.path + ".tmp"); temp.outputStream().use { b.compress(Bitmap.CompressFormat.JPEG, 86, it) }; temp.renameTo(f) }
            }
            history.update { h -> History(h.items.map { if (it.entry.uri == e.uri && it.frame.isEmpty() && File(context.filesDir, name).exists()) it.copy(frame = name) else it }) }
        }
    }

    /** A black frame, or one of a single colour, says nothing about the film. */
    private fun dark(b: Bitmap): Boolean {
        val small = b.scale(16, 9); var sum = 0; val low = intArrayOf(255, 255, 255); val high = IntArray(3)
        for (y in 0 until 9) for (x in 0 until 16) {
            val c = small[x, y]; val rgb = intArrayOf(c shr 16 and 255, c shr 8 and 255, c and 255); sum += rgb.max()
            for (k in 0..2) { low[k] = minOf(low[k], rgb[k]); high[k] = maxOf(high[k], rgb[k]) }
        }
        return sum / 144 < 14 || (0..2).all { high[it] - low[it] < 8 }
    }

    private fun sha(s: String) = MessageDigest.getInstance("SHA-1").digest(s.encodeToByteArray()).take(10).joinToString("") { "%02x".format(it) }

    // ------------------------------------------------------------------ sleep timer

    fun sleep(minutes: Int) {
        cancelSleep()
        if (minutes < 0) { sleepAtEnd = true; return }
        if (minutes == 0) return
        sleepAt = System.currentTimeMillis() + minutes * 60_000L
        sleeper = scope.launch {
            delay(minutes * 60_000L - 12_000)
            for (i in 0..60) { fade = 1f - i / 60f; volume(); delay(200) }
            pause(); fade = 1f; volume(); sleepAt = null
        }
    }

    fun cancelSleep() { sleeper?.cancel(); sleepAt = null; sleepAtEnd = false; fade = 1f; volume() }

    // ------------------------------------------------------------------ the phone around us

    private val focusRequest = AudioFocusRequest.Builder(AudioManager.AUDIOFOCUS_GAIN)
        .setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_MOVIE).build())
        .setOnAudioFocusChangeListener({ change ->
            when (change) {
                AudioManager.AUDIOFOCUS_LOSS -> { pause(); focused = false }
                AudioManager.AUDIOFOCUS_LOSS_TRANSIENT -> if (!_state.value.paused) { pause(); pausedByFocus = true }
                AudioManager.AUDIOFOCUS_LOSS_TRANSIENT_CAN_DUCK -> { duck = 0.3f; volume() }
                AudioManager.AUDIOFOCUS_GAIN -> { duck = 1f; volume(); if (pausedByFocus) resume(); pausedByFocus = false }
            }
        }, main).build()
    private var focused = false
    private val unplugged = object : BroadcastReceiver() { override fun onReceive(c: Context, i: Intent) = pause() }

    private fun focus() {
        if (focused) return
        focused = audio.requestAudioFocus(focusRequest) == AudioManager.AUDIOFOCUS_REQUEST_GRANTED
        ContextCompat.registerReceiver(context, unplugged, IntentFilter(AudioManager.ACTION_AUDIO_BECOMING_NOISY), ContextCompat.RECEIVER_NOT_EXPORTED)
    }

    private fun unfocus() { if (!focused) return; focused = false; audio.abandonAudioFocusRequest(focusRequest); runCatching { context.unregisterReceiver(unplugged) } }

    /** The media notification, lock screen, headset buttons and watches talk to [PlaybackService]. */
    @androidx.annotation.OptIn(androidx.media3.common.util.UnstableApi::class)
    private fun connect() {
        if (media == null) media = MediaController.Builder(context, SessionToken(context, ComponentName(context, PlaybackService::class.java))).buildAsync()
    }
}

