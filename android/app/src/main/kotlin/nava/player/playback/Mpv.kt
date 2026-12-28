package nava.player.playback

import android.content.Context
import android.util.Log
import android.view.Surface
import dev.jdtech.mpv.MPVLib
import nava.player.core.Net
import nava.player.core.Note
import java.io.File
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** The engine of the Windows app, mpv, through its Android build. One instance lives as long as the process. */
class Mpv(context: Context, sessionId: Int, hardware: Boolean, private val listener: MPVLib.EventObserver, log: MPVLib.LogObserver) {
    private val lib: MPVLib = checkNotNull(MPVLib.create(context)) { "libmpv could not start" }
    val shaderDir = File(context.filesDir, "shaders")
    @Volatile private var attached = false

    init {
        val fonts = File(context.filesDir, "fonts").apply { mkdirs() }
        copyFonts(context, fonts)
        copyShaders(context)
        val options = mapOf(
            "config" to "no",
            "idle" to "yes",
            "force-window" to "no",
            "keep-open" to "yes",
            // a film goes on from the last whole picture before the place it was left at: mostly the start of that shot, and it
            // is there at once. Exact, the decoder would first work through up to ten seconds nobody sees. Jumps ask for exactness themselves
            "hr-seek" to "no",
            "input-default-bindings" to "no",
            "osc" to "no",
            "osd-level" to "0",
            "terminal" to "no",
            "ytdl" to "no",
            "vo" to "null",
            "gpu-context" to "android",
            "opengl-es" to "yes",
            "gpu-shader-cache-dir" to context.cacheDir.path,
            "icc-cache-dir" to context.cacheDir.path,
            "hwdec" to hwdec(hardware),
            "hwdec-codecs" to "h264,hevc,mpeg4,mpeg2video,vp8,vp9,av1",
            "ao" to "audiotrack,opensles",
            "audiotrack-session-id" to "$sessionId",
            "audio-channels" to "stereo",
            "audio-display" to "no",
            "volume-max" to "150",
            "tls-verify" to "yes",
            "tls-ca-file" to runCatching { Net.trustFile(context.filesDir).path }.getOrDefault(""),
            "user-agent" to Net.AGENT,
            "network-timeout" to "25",
            "demuxer-max-bytes" to "${64 shl 20}",
            "demuxer-max-back-bytes" to "${32 shl 20}",
            "cache" to "auto",
            "sub-auto" to "no",
            "sub-fonts-dir" to fonts.path,
            "sub-font" to "Vazirmatn",
            "sub-font-provider" to "none",
            "osd-fonts-dir" to fonts.path,
            "sub-ass-override" to "scale",
            "sub-use-margins" to "yes",
            "sub-border-size" to "2",
            "sub-shadow-offset" to "1",
            "alang" to "",
            "slang" to "",
        )
        for ((k, v) in options) lib.setOptionString(k, v)
        lib.addObserver(listener)
        lib.addLogObserver(log)
        lib.init()
        // adb shell setprop log.tag.Nava.mpv VERBOSE makes the engine tell everything
        lib.requestLogMessages(if (Log.isLoggable("Nava.mpv", Log.VERBOSE)) "v" else "warn")
    }

    private fun copyFonts(context: Context, dir: File) {
        for ((name, id) in listOf("regular" to nava.player.R.font.vazirmatn_medium, "bold" to nava.player.R.font.vazirmatn_bold)) {
            val f = File(dir, "vazirmatn-$name.ttf")
            if (!f.exists()) context.resources.openRawResource(id).use { i -> f.outputStream().use { i.copyTo(it) } }
        }
    }

    private fun copyShaders(context: Context) {
        // every installed build brings its own copies: an update must never run on the old ones
        val stamp = File(shaderDir, "of-" + context.packageManager.getPackageInfo(context.packageName, 0).lastUpdateTime)
        if (stamp.exists()) return
        shaderDir.deleteRecursively()
        for (group in context.assets.list("shaders").orEmpty()) for (name in context.assets.list("shaders/$group").orEmpty()) {
            val f = File(shaderDir, "$group/$name").apply { parentFile?.mkdirs() }
            context.assets.open("shaders/$group/$name").use { i -> f.outputStream().use { i.copyTo(it) } }
        }
        shaderDir.mkdirs(); stamp.createNewFile()
    }

    /**
     * Orders reach the engine one after another from this thread. mpv answers an order only when its core is free, and while it
     * opens a file or a decoder that can take seconds: the page must never wait for it.
     */
    private val lane = Executors.newSingleThreadExecutor { Thread(it, "nava-mpv") }
    private var wantsPicture = false
    private var videoChoice = "auto"

    fun videoTrack(id: Int?) = order {
        videoChoice = id?.toString() ?: "auto"
        if (attached && wantsPicture) lib.setPropertyString("vid", videoChoice)
    }
    private fun order(what: () -> Unit) = lane.submit { runCatching(what).onFailure { Note.w("Nava.mpv", "order: ${it.message}") } }

    fun attach(surface: Surface, width: Int, height: Int) {
        if (attached) detach()
        attached = true
        order {
            lib.attachSurface(surface)
            lib.setOptionString("force-window", "yes")
            lib.setPropertyString("android-surface-size", "${width}x$height")
            lib.setPropertyString("vo", "gpu")
            if (wantsPicture) lib.setPropertyString("vid", videoChoice)
        }
    }

    private var nudge = false
    /** Draws the frame that is on the screen once more. A hair's breadth of moving it is what makes the engine do so. */
    fun redraw() { if (attached) order { nudge = !nudge; lib.setPropertyString("video-align-x", if (nudge) "0.0001" else "0") } }

    fun resize(width: Int, height: Int) { if (attached) order { lib.setPropertyString("android-surface-size", "${width}x$height") } }

    /**
     * The surface dies when this returns, so this one order is waited for. The picture is let go before its output: without an
     * output mpv would start a second decoder that never delivers, and stand still. It also saves the battery while only the sound goes on.
     */
    fun detach() {
        if (!attached) return
        attached = false
        val done = order {
            lib.setPropertyString("vid", "no")
            lib.setPropertyString("vo", "null")
            lib.setOptionString("force-window", "no")
            lib.detachSurface()
        }
        runCatching { done.get(1500, TimeUnit.MILLISECONDS) }.onFailure { Note.w("Nava.mpv", "the engine let go of the surface late") }
    }

    /** Whether the file has a picture worth decoding. It is decoded only while there is a surface to show it on. */
    fun picture(on: Boolean) = order { wantsPicture = on; videoChoice = "auto"; lib.setPropertyString("vid", if (on && attached) videoChoice else "no") }

    /**
     * Another way of decoding, also in the middle of a film. The picture is let go before and taken up again after it: that starts
     * the new decoder at a whole picture. Swapped while it runs, it is fed from the middle of a shot, delivers nothing and stands still for good.
     */
    fun decoder(way: String) = order {
        val running = attached && wantsPicture
        if (running) lib.setPropertyString("vid", "no")
        lib.setPropertyString("hwdec", way)
        if (running) lib.setPropertyString("vid", videoChoice)
    }

    fun observe(name: String, format: Int) = lib.observeProperty(name, format)
    fun command(vararg args: String) { order { lib.command(arrayOf(*args)) } }
    fun set(name: String, value: String) { order { lib.setPropertyString(name, value) } }
    fun set(name: String, value: Boolean) { order { lib.setPropertyBoolean(name, value) } }
    fun set(name: String, value: Double) { order { lib.setPropertyDouble(name, value) } }
    fun string(name: String): String? = runCatching { lib.getPropertyString(name) }.getOrNull()
    fun int(name: String): Int? = runCatching { lib.getPropertyInt(name) }.getOrNull()
    fun double(name: String): Double? = runCatching { lib.getPropertyDouble(name) }.getOrNull()
    fun flag(name: String): Boolean? = runCatching { lib.getPropertyBoolean(name) }.getOrNull()

    companion object {
        /** The straight way shows frames as finished colours, which the neural shaders cannot work on: for them the frames are copied, with light and colour apart. */
        fun hwdec(on: Boolean, forShaders: Boolean = false) = if (!on) "no" else if (forShaders) "mediacodec-copy" else "mediacodec,mediacodec-copy"
    }
}
