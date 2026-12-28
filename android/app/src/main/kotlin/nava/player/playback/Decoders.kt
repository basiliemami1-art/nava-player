package nava.player.playback

import android.content.Context
import android.graphics.ImageFormat
import android.hardware.HardwareBuffer
import android.media.ImageReader
import android.media.MediaCodec
import android.media.MediaCodecInfo
import android.media.MediaCodecList
import android.media.MediaFormat
import android.os.Build
import androidx.core.content.edit
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeoutOrNull
import nava.player.core.Note
import nava.player.live.Quality
import java.nio.ByteBuffer

/** What this phone's decoders can keep up with. A quality it cannot play is not what a viewer means by "highest". */
object Decoders {
    private val list by lazy { runCatching { MediaCodecList(MediaCodecList.REGULAR_CODECS).codecInfos.filter { !it.isEncoder } }.getOrDefault(emptyList()) }
    private val known = HashMap<Quality, Boolean>()

    private fun mime(codecs: String): String = when {
        Regex("(?i)hvc|hev|dvh").containsMatchIn(codecs) -> "video/hevc"
        "av01" in codecs -> "video/av01"
        Regex("(?i)vp0?9").containsMatchIn(codecs) -> "video/x-vnd.on2.vp9"
        else -> "video/avc"
    }

    @Synchronized fun plays(q: Quality): Boolean = q.height <= 720 || known.getOrPut(q) {
        val able = list.mapNotNull { runCatching { it.getCapabilitiesForType(mime(q.codecs)) }.getOrNull()?.videoCapabilities }
        // a phone that tells nothing about itself is trusted
        able.isEmpty() && mime(q.codecs) == "video/avc" || able.any { sized(it, q) }
    }

    private val asked = Mutex()
    /**
     * Whether the decoder of this phone follows a picture that changes its size on the way. Most do; some go on with the old size and
     * say nothing, and what is shown then is a corner or a pattern of stripes. So it is tried once, with eighteen tiny pictures cut like those of a station (a delimiter before each), and remembered
     * until the phone's own software changes.
     */
    suspend fun follows(context: Context, codecs: String): Boolean = asked.withLock {
        val mime = mime(codecs); if (mime != "video/avc" && mime != "video/hevc") return false
        val kept = context.getSharedPreferences("decoders", Context.MODE_PRIVATE); val key = mime + ":" + Build.FINGERPRINT
        if (kept.contains(key)) return kept.getBoolean(key, false)
        val result = withContext(Dispatchers.IO) { withTimeoutOrNull(4000) { runInterruptible { runCatching { tried(context, mime) }.onFailure { Note.i("Nava.decoder", "$mime: ${it.javaClass.simpleName}") }.getOrDefault(false) } } ?: false }
        Note.i("Nava.decoder", "$mime follows a changing size: $result")
        kept.edit { clear(); kept.all.forEach { (k, v) -> if (k.endsWith(Build.FINGERPRINT) && v is Boolean) putBoolean(k, v) }; putBoolean(key, result) }
        result
    }

    private fun tried(context: Context, mime: String): Boolean {
        val hevc = mime == "video/hevc"; val b = context.assets.open(if (hevc) "nava/sizes.265" else "nava/sizes.264").use { it.readBytes() }
        val marks = (0..b.size - 4).filter { b[it].toInt() == 0 && b[it + 1].toInt() == 0 && b[it + 2].toInt() == 1 }.map { if (it > 0 && b[it - 1].toInt() == 0) it - 1 else it }
        // each picture with what stands before it
        val pictures = ArrayList<IntRange>(); var from = 0; val heads = ArrayList<IntRange>()
        for ((i, m) in marks.withIndex()) {
            val end = marks.getOrElse(i + 1) { b.size }; val at = if (b[m + 2].toInt() == 1) m + 3 else m + 4; val kind = if (hevc) b[at].toInt() shr 1 and 63 else b[at].toInt() and 31
            if (if (hevc) kind < 32 else kind == 1 || kind == 5) { pictures += from until end; from = end } else if (pictures.isEmpty() && (if (hevc) kind in 32..34 else kind == 7 || kind == 8)) heads += m until end
        }
        // the same decoder the engine takes: the first one that is not a program of Android's own
        val codec = list.first { c -> c.supportedTypes.any { it.equals(mime, true) } && !c.name.startsWith("OMX.google.") && !c.name.startsWith("c2.android.") && !c.name.endsWith(".secure") && (Build.VERSION.SDK_INT < 29 || !c.isSoftwareOnly) }.name.let(MediaCodec::createByCodecName)
        val reader = if (Build.VERSION.SDK_INT >= 29) ImageReader.newInstance(16, 16, ImageFormat.PRIVATE, 4, HardwareBuffer.USAGE_GPU_SAMPLED_IMAGE) else ImageReader.newInstance(16, 16, ImageFormat.PRIVATE, 4)
        try {
            val format = MediaFormat.createVideoFormat(mime, 320, 180)
            if (hevc) format.setByteBuffer("csd-0", ByteBuffer.wrap(heads.flatMap { b.slice(it) }.toByteArray())) else heads.forEachIndexed { i, h -> format.setByteBuffer("csd-$i", ByteBuffer.wrap(b.copyOfRange(h.first, h.last + 1))) }
            codec.configure(format, reader.surface, null, 0); codec.start()
            val info = MediaCodec.BufferInfo(); var next = 0; var shown = 0; var size = 0 to 0
            val end = System.nanoTime() + 3_000_000_000L
            while (System.nanoTime() < end && !Thread.interrupted()) {
                if (next <= pictures.size) { val i = codec.dequeueInputBuffer(2000); if (i >= 0) { if (next < pictures.size) { val p = pictures[next]; codec.getInputBuffer(i)!!.put(b, p.first, p.last - p.first + 1); codec.queueInputBuffer(i, 0, p.last - p.first + 1, next * 40_000L, 0) } else codec.queueInputBuffer(i, 0, 0, next * 40_000L, MediaCodec.BUFFER_FLAG_END_OF_STREAM); next++ } }
                val o = codec.dequeueOutputBuffer(info, 5000)
                if (o == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) { val f = codec.outputFormat; size = if (f.containsKey("crop-right")) f.getInteger("crop-right") + 1 - f.getInteger("crop-left") to f.getInteger("crop-bottom") + 1 - f.getInteger("crop-top") else f.getInteger("width") to f.getInteger("height") }
                if (o < 0) continue
                val at = (info.presentationTimeUs / 40_000).toInt(); val expected = if (at in pictures.size / 3 until pictures.size * 2 / 3) 640 to 360 else 320 to 180
                codec.releaseOutputBuffer(o, info.size > 0)
                if (info.size > 0) {
                    if (size != expected) return false
                    var image = reader.acquireNextImage(); var waits = 0; while (image == null && waits++ < 60) { Thread.sleep(5); image = reader.acquireNextImage() }; if (image == null) return false
                    // the picture has to fill its buffer: the engine draws the whole of it
                    val (w, h) = image.use { if (Build.VERSION.SDK_INT >= 28) it.hardwareBuffer?.use { x -> x.width to x.height } ?: (0 to 0) else it.width to it.height }
                    if (w !in expected.first until expected.first + 32 || h !in expected.second until expected.second + 32) return false
                    shown++
                }
                if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) return shown >= pictures.size - 1
            }
            return false
        } finally { runCatching { codec.stop() }; codec.release(); reader.close() }
    }

    private fun sized(c: MediaCodecInfo.VideoCapabilities, q: Quality): Boolean = runCatching { val fps = q.fps.takeIf { it > 1 } ?: 25.0; c.areSizeAndRateSupported(q.width, q.height, fps) || c.areSizeAndRateSupported(q.height, q.width, fps) }.getOrDefault(true)
}
