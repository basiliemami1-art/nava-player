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
import nava.player.core.Settings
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
    val error: String? = null,
    val duration: Double = 0.0,
    val seekable: Boolean = true,
    val width: Int = 0,
    val height: Int = 0,
    val tracks: List<Track> = emptyList(),
    val variants: List<LiveVariant> = emptyList(),
    val videoId: Int = 0,
    val audio: Int = 0,
    val sub: Int = 0,
    val speed: Double = 1.0,
    val codec: String = "",
    val fps: Double = 0.0,
    val hardware: String = "",
    val repeat: Int = 0,           // 0 off, 1 all, 2 one
    val shuffle: Boolean = false,
    val loopA: Double? = null,
    val loopB: Double? = null,
    val chapters: List<Pair<String, Double>> = emptyList(),
) {
    val isVideo: Boolean get() = entry != null && entry.kind != Kind.Audio
    val isLive: Boolean get() = entry?.kind == Kind.Channel || (entry?.kind == Kind.Stream && duration <= 0)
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

    private var surface: Triple<Surface, Int, Int>? = null
    private var duck = 1f; private var fade = 1f; private var boost = 100.0
    private var restoreSpeed: Double? = null
    private var pendingTracks: HistoryEntry? = null
    private var pausedByFocus = false
    private var saver: Job? = null; private var sleeper: Job? = null; private var cueJob: Job? = null
    private var media: ListenableFuture<MediaController>? = null
    private var order: List<MediaEntry> = emptyList()
    private val main = Handler(Looper.getMainLooper())

    init {
        scope.launch { settings.state.map { Triple(it.equalizer, it.dialogue, it.loudness) }.distinctUntilChanged().collect { if (engine != null) sound.apply(it.first, it.second, it.third) } }
        scope.launch { settings.state.map { it.hardware }.distinctUntilChanged().collect { if (engine != null) decode() } }
    }

    private fun mpv(): Mpv = engine ?: Mpv(context, session, settings.value.hardware, this, this).also { m ->
        engine = m; decoding = Mpv.hwdec(settings.value.hardware)
        m.observe("vid", 1)
        m.observe("time-pos", 5); m.observe("duration", 5); m.observe("pause", 3); m.observe("paused-for-cache", 3); m.observe("seeking", 3)
        m.observe("eof-reached", 3); m.observe("track-list", 0); m.observe("aid", 1); m.observe("sid", 1); m.observe("speed", 5)
        m.observe("video-params/dw", 4); m.observe("video-params/dh", 4); m.observe("sub-text", 1); m.observe("seekable", 3)
        m.observe("demuxer-cache-time", 5); m.observe("hwdec-current", 1); m.observe("container-fps", 5); m.observe("video-codec", 1)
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
        when { s.index < s.queue.lastIndex -> jump(s.index + 1); s.repeat == 1 && s.queue.isNotEmpty() -> jump(0) }
    }

    fun previous() { if (_position.value > 5 || _state.value.index == 0) seek(0.0) else jump(_state.value.index - 1) }

    private fun open(from: Double?) {
        val s = _state.value; val e = s.queue.getOrNull(s.index) ?: return
        val m = mpv(); connect()
        saver?.cancel(); cueJob?.cancel(); subs.clear(); if (voice.on) voice.stop()
        val past = history.value.items.firstOrNull { it.entry.uri == e.uri }
        val start = from ?: past?.takeIf { settings.value.resume && !it.finished && it.position > 8 && e.kind == Kind.Video }?.position ?: 0.0
        pendingTracks = past
        _position.value = start; buffered = 0f; subDelay = 0f; audioDelay = 0f
        _state.update { PlayerState(entry = e, queue = it.queue, index = it.index, loading = true, paused = false, duration = e.seconds, speed = if (e.kind == Kind.Channel) 1.0 else it.speed, repeat = it.repeat, shuffle = it.shuffle) }
        scope.launch {
            val url = runCatching { withContext(Dispatchers.IO) { address(e) } }.getOrElse { ex ->
                Log.w("Nava", "open: ${ex.message}")
                _state.update { it.copy(loading = false, paused = true, error = t("این فایل باز نشد؛ شاید جابه‌جا یا پاک شده باشد.", "This file couldn't be opened. It may have been moved or deleted.")) }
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
            m.set("cache", if (e.uri.startsWith("http")) "yes" else "auto")
            copying = misses >= 2
            applyEnhance(Enhance.of(settings.value.enhanceShows[e.groupKey] ?: settings.value.enhance))
            m.command("loadfile", url, "replace")
            focus(); m.set("pause", false); fade = 1f; volume()
        }
        saver = scope.launch { while (isActive) { delay(8000); if (!_state.value.paused) remember() } }
    }

    private fun address(e: MediaEntry): String {
        val uri = Uri.parse(e.uri)
        return when (uri.scheme) {
            "content" -> "fdclose://" + checkNotNull(context.contentResolver.openFileDescriptor(uri, "r")).detachFd()
            "file" -> uri.path!!
            else -> e.uri
        }
    }

    fun retry() { if (_state.value.entry != null) open(_position.value.takeIf { it > 5 }) }

    fun stop() {
        remember(); saver?.cancel(); subs.clear(); if (voice.on) voice.stop(); cancelSleep()
        engine?.command("stop")
        _state.value = PlayerState(repeat = _state.value.repeat, shuffle = _state.value.shuffle); _position.value = 0.0
        unfocus()
        media?.let { MediaController.releaseFuture(it) }; media = null
    }

    // ------------------------------------------------------------------ transport

    fun toggle() { val s = _state.value; if (s.ended) seek(0.0) else if (s.paused) resume() else pause() }
    fun pause() { pausedByFocus = false; engine?.set("pause", true); remember() }
    fun resume() { if (_state.value.entry == null) return; focus(); connect(); engine?.set("pause", false) }

    fun seek(to: Double, exact: Boolean = true) {
        val d = _state.value.duration; val at = if (d > 0) to.coerceIn(0.0, (d - 0.5).coerceAtLeast(0.0)) else to.coerceAtLeast(0.0)
        val ended = _state.value.ended
        _position.value = at; _state.update { it.copy(ended = false) }; _jumps.value++
        engine?.command("seek", "%.3f".format(java.util.Locale.ROOT, at), if (exact) "absolute+exact" else "absolute+keyframes")
        // the engine pauses at the end of a film: who goes back from there wants to see that place again
        if (ended) resume()
    }

    fun skip(seconds: Double) = seek(_position.value + seconds)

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

    fun attach(s: Surface, width: Int, height: Int) { surface = Triple(s, width, height); engine?.attach(s, width, height) }
    fun resize(width: Int, height: Int) { surface = surface?.copy(second = width, third = height); engine?.resize(width, height) }
    fun detach() { surface = null; engine?.detach() }

    fun enhance(e: Enhance) {
        val entry = _state.value.entry
        settings.update { if (entry?.parsed != null) it.copy(enhanceShows = it.enhanceShows + (entry.groupKey to e.id)) else it.copy(enhance = e.id) }
        applyEnhance(e)
    }

    private fun applyEnhance(e: Enhance) { enhance = e; decode(); engine?.let { it.set("glsl-shaders", if (comparing) "" else e.chain(it.shaderDir)) } }

    private var decoding = ""
    /** Frames that never came the straight way leave a blue picture. The film then goes on with copied frames; after two such films, every film does. */
    private var copying = false
    private var misses = 0
    private fun missed() { if (!copying) { copying = true; misses++; decode() } }
    private fun decode() { val m = engine ?: return; val way = Mpv.hwdec(settings.value.hardware, enhance != Enhance.Off || copying); if (way != decoding) { decoding = way; m.decoder(way) } }

    fun compare(on: Boolean) {
        comparing = on; applyEnhance(enhance)
        adjustments.forEach { (k, v) -> engine?.set(k, if (on) "0" else "$v") }
    }

    fun adjust(name: String, value: Int) { adjustments = adjustments + (name to value); engine?.set(name, "$value") }
    fun resetPicture() { adjustments.keys.forEach { engine?.set(it, "0") }; adjustments = emptyMap(); enhance(Enhance.Off) }
    fun deband(on: Boolean) { engine?.set("deband", on) }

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
        val reading = if (s.isLive || e.uri.startsWith("http")) null else scope.async(Dispatchers.IO) { Snapshot.fromFile(context, Uri.parse(e.uri), at, s.aspect) }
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
        if (e.uri.startsWith("content")) context.contentResolver.openFileDescriptor(Uri.parse(e.uri), "r")?.let { android.os.ParcelFileDescriptor.AutoCloseInputStream(it) } else File(Uri.parse(e.uri).path ?: e.uri).takeIf { it.exists() }?.inputStream()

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
                }.onFailure { Log.w("Nava", "subtitles: ${it.message}") }.getOrNull()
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
            if (e.uri.startsWith("content")) x.setDataSource(context, Uri.parse(e.uri), null) else x.setDataSource(Uri.parse(e.uri).path ?: e.uri)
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
            "duration" -> _state.update { it.copy(duration = if (it.entry?.kind == Kind.Channel) 0.0 else value) }
            "speed" -> _state.update { it.copy(speed = value) }
            "demuxer-cache-time" -> { val d = _state.value.duration; buffered = if (d > 0) (value / d).toFloat().coerceIn(0f, 1f) else 0f }
            "container-fps" -> _state.update { it.copy(fps = value) }
        }
    }
    override fun eventProperty(name: String, value: Boolean) {
        when (name) {
            "pause" -> _state.update { it.copy(paused = value) }
            "paused-for-cache" -> _state.update { it.copy(buffering = value) }
            "seekable" -> _state.update { it.copy(seekable = value) }
            "eof-reached" -> if (value) main.post(::finished)
        }
    }
    override fun eventProperty(name: String, value: String) {
        when (name) {
            "vid" -> _state.update { it.copy(videoId = value.toIntOrNull() ?: 0) }
            "aid" -> _state.update { it.copy(audio = value.toIntOrNull() ?: 0) }
            "sub-text" -> main.post { subs.liveLine(value) }
            "hwdec-current" -> _state.update { it.copy(hardware = value) }
            "video-codec" -> _state.update { it.copy(codec = value) }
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
        if (e.kind == Kind.Channel) failedChannels += e.uri
        _state.update {
            it.copy(loading = false, buffering = false, paused = true, error = when (if (e.kind != Kind.Channel && e.uri.startsWith("http")) Kind.Stream else e.kind) {
                Kind.Channel -> t("این شبکه الان پخش نمی‌شود.", "This channel isn't on the air right now.")
                Kind.Stream -> t("این لینک پخش نشد؛ اینترنت و درستی لینک را بررسی کنید.", "This link didn't play. Check the internet and the address.")
                else -> t("این فایل پخش نشد؛ شاید ناقص باشد.", "This file didn't play. It may be incomplete.")
            })
        }
    }

    override fun logMessage(prefix: String, level: Int, text: String) {
        Log.w("Nava.mpv", "[$prefix] ${text.trim()}")
        if (prefix.startsWith("vo/gpu") && "(status=0)" in text) scope.launch { refuse() }
        if (prefix.endsWith("aimagereader") && "failed" in text) scope.launch { missed() }
    }

    /** Counts the times this phone's graphics chip refused a network; the page says so. */
    var refusals by mutableIntStateOf(0); private set

    /** A network the chip cannot run leaves mpv with a blue picture: it is switched off for good, and the film comes back. */
    private fun refuse() {
        val e = enhance; if (e == Enhance.Off) return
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
        val variants = (0 until n).mapNotNull { i ->
            val key = "track-list/$i/"
            if (m.string(key + "type") != "video" || m.flag(key + "albumart") == true) return@mapNotNull null
            val id = m.int(key + "id") ?: return@mapNotNull null
            LiveVariant(id, m.int(key + "demux-w") ?: 0, m.int(key + "demux-h") ?: 0,
                m.int(key + "hls-bitrate") ?: m.int(key + "demux-bitrate") ?: 0)
        }.sortedWith(liveQualityOrder)
        _state.update { it.copy(tracks = list, chapters = chapters, variants = variants) }
    }

    fun liveQuality(highest: Boolean) {
        settings.update { it.copy(highestLiveQuality = highest) }
        val s = _state.value
        if (s.isLive && s.variants.size > 1) engine?.videoTrack(if (highest) s.variants.first().id else null)
    }

    private fun loaded() {
        val e = _state.value.entry ?: return
        failedChannels -= e.uri
        val current = _state.value
        if (current.isLive && settings.value.highestLiveQuality && current.variants.size > 1)
            engine?.videoTrack(current.variants.first().id)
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
        val s = _state.value; if (s.entry == null || s.isLive) return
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
        val small = Bitmap.createScaledBitmap(b, 16, 9, true); var sum = 0; val low = intArrayOf(255, 255, 255); val high = IntArray(3)
        for (y in 0 until 9) for (x in 0 until 16) {
            val c = small.getPixel(x, y); val rgb = intArrayOf(c shr 16 and 255, c shr 8 and 255, c and 255); sum += rgb.max()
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
    private fun connect() {
        if (media == null) media = MediaController.Builder(context, SessionToken(context, ComponentName(context, PlaybackService::class.java))).buildAsync()
    }
}

