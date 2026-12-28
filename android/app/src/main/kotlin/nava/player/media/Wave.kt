package nava.player.media

import android.content.Context
import android.media.AudioFormat
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat
import android.os.Process
import android.util.LruCache
import androidx.core.net.toUri
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.asCoroutineDispatcher
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import java.io.File
import java.nio.ByteOrder
import java.security.MessageDigest
import java.util.concurrent.Executors
import kotlin.math.PI
import kotlin.math.pow
import kotlin.math.sqrt

/** What a song sounds like, written down once: 25 times a second, how much of it is low, middle and high. */
class Wave(private val data: ByteArray, private val length: Double, val whole: Boolean) {
    private val frames = data.size / 3

    private fun at(frame: Int, band: Int) = (data[frame.coerceIn(0, frames - 1) * 3 + band].toInt() and 255) / 255f

    /** 0 low, 1 middle, 2 high; between two readings it glides. */
    fun band(band: Int, seconds: Float): Float {
        if (frames == 0 || seconds < 0) return 0f
        val x = seconds * RATE; val i = x.toInt(); if (i >= frames) return 0f
        return at(i, band) * (1 - (x - i)) + at(i + 1, band) * (x - i)
    }

    /** The whole song in [n] strokes, the loudest of them 1. */
    fun strokes(n: Int): FloatArray {
        val out = FloatArray(n); if (frames == 0) return out; val all = if (whole) frames.toDouble() else maxOf(length * RATE, frames.toDouble()); val known = (n * frames / all).toInt().coerceIn(1, n)
        for (i in 0 until n) {
            // while the song is still being read, what is not known yet stays a dot
            val from = (i * all / n).toInt(); val to = ((i + 1) * all / n).toInt().coerceIn(from + 1, maxOf(from + 1, frames)); var sum = 0f; if (from >= frames) break
            for (f in from until to) { val v = at(f, 0) * 0.45f + at(f, 1) * 0.42f + at(f, 2) * 0.13f; sum += v * v }
            out[i] = sqrt(sum / (to - from))
        }
        var low = 1f; var high = 0f; for (i in 0 until known) { low = minOf(low, out[i]); high = maxOf(high, out[i]) }; if (high <= 0f) return out
        // even a loud song has a shape: the quietest stroke stays low, so the difference can be seen
        for (i in 0 until known) out[i] = 0.10f + 0.90f * ((out[i] - low * 0.75f) / (high - low * 0.75f).coerceAtLeast(0.001f)).coerceIn(0f, 1f).pow(1.25f)
        return out
    }

    companion object {
        const val RATE = 25
        private val kept = LruCache<String, MutableStateFlow<Wave?>>(12)
        // one song at a time, behind everything the phone does for the ear and the eye
        private val quiet = Executors.newSingleThreadExecutor { r -> Thread({ Process.setThreadPriority(6); r.run() }, "nava-wave").apply { isDaemon = true } }.asCoroutineDispatcher()
        private var job: Job? = null
        @Volatile private var reading: String? = null

        private fun place(e: MediaEntry) = kept[e.uri] ?: MutableStateFlow<Wave?>(null).also { kept.put(e.uri, it) }

        /**
         * The wave of a song, growing while it is read. The song after it is read next, so it is there when it begins. Streams, and
         * recordings of more than twenty minutes, stay without one. Called from the main thread.
         */
        fun follow(context: Context, scope: CoroutineScope, e: MediaEntry, next: MediaEntry?): StateFlow<Wave?> {
            val here = place(e); if (reading == e.uri || here.value?.whole == true && (next == null || kept[next.uri]?.value?.whole == true)) return here
            val after = next?.let { it to place(it) }; job?.cancel(); reading = e.uri
            job = scope.launch(quiet) { fill(context, e, here); after?.let { (x, there) -> reading = x.uri; fill(context, x, there) }; reading = null }
            return here
        }

        private suspend fun fill(context: Context, e: MediaEntry, to: MutableStateFlow<Wave?>) {
            if (to.value?.whole == true || e.uri.startsWith("http") || e.seconds > 1200) return
            val name = MessageDigest.getInstance("SHA-1").digest("${e.uri}|${e.added}|${e.size}".encodeToByteArray()).take(12).joinToString("") { "%02x".format(it) }
            val file = File(context.cacheDir, "waves/$name"); val here = currentCoroutineContext()
            val bytes = if (file.exists()) file.readBytes() else runCatching { read(context, e.uri, { here.isActive }) { to.value = Wave(it, e.seconds, false) } }.onFailure { nava.player.core.Note.w("Nava", "wave: ${it.message}") }.getOrNull()?.also { file.parentFile?.mkdirs(); file.writeBytes(it) }
            if (bytes != null && bytes.size >= 3 * RATE) to.value = Wave(bytes, e.seconds, true)
        }

        private fun read(context: Context, uri: String, alive: () -> Boolean, soFar: (ByteArray) -> Unit): ByteArray? {
            val source = MediaExtractor(); var codec: MediaCodec? = null
            try {
                source.setDataSource(context, uri.toUri(), null)
                val track = (0 until source.trackCount).firstOrNull { source.getTrackFormat(it).getString(MediaFormat.KEY_MIME)?.startsWith("audio/") == true } ?: return null
                val format = source.getTrackFormat(track); source.selectTrack(track)
                val m = MediaCodec.createDecoderByType(format.getString(MediaFormat.KEY_MIME)!!).also { codec = it }; m.configure(format, null, null, 0); m.start()
                val info = MediaCodec.BufferInfo(); val ear = Ear(); var fed = false; var told = System.nanoTime()
                while (alive()) {
                    // the decoder is kept full, and emptied in one go: waiting for every small piece would cost most of the time
                    while (!fed) {
                        val i = m.dequeueInputBuffer(0); if (i < 0) break
                        val n = source.readSampleData(m.getInputBuffer(i)!!, 0)
                        if (n < 0) { m.queueInputBuffer(i, 0, 0, 0, MediaCodec.BUFFER_FLAG_END_OF_STREAM); fed = true } else { m.queueInputBuffer(i, 0, n, source.sampleTime, 0); source.advance() }
                    }
                    var wait = 4000L
                    while (true) {
                        val o = m.dequeueOutputBuffer(info, wait); wait = 0
                        if (o == MediaCodec.INFO_OUTPUT_FORMAT_CHANGED) { ear.tune(m.outputFormat); continue }
                        if (o < 0) break
                        if (info.size > 0) { if (!ear.tuned) ear.tune(m.outputFormat); val b = m.getOutputBuffer(o)!!; b.position(info.offset); b.limit(info.offset + info.size); ear.hear(b.slice().order(ByteOrder.nativeOrder())) }
                        m.releaseOutputBuffer(o, false); if (info.flags and MediaCodec.BUFFER_FLAG_END_OF_STREAM != 0) return ear.written()
                    }
                    if (System.nanoTime() - told > 350_000_000L) { told = System.nanoTime(); soFar(ear.written()) }
                }
                return null
            } finally { runCatching { codec?.stop() }; runCatching { codec?.release() }; source.release() }
        }
    }

    /** Three bands and their strength, from the samples as they come. */
    private class Ear {
        private var channels = 2; private var float = false; private var frame = 1764; private var kl = 0f; private var kh = 0f; private var step = 1
        var tuned = false; private set
        private var l1 = 0f; private var l2 = 0f; private var h1 = 0f; private var sl = 0f; private var sm = 0f; private var sh = 0f; private var count = 0
        private var out = FloatArray(3 * RATE * 300); private var size = 0; private var pcm = ShortArray(8192)

        fun tune(f: MediaFormat) {
            val rate = f.getInteger(MediaFormat.KEY_SAMPLE_RATE); channels = f.getInteger(MediaFormat.KEY_CHANNEL_COUNT).coerceAtLeast(1)
            float = f.containsKey(MediaFormat.KEY_PCM_ENCODING) && f.getInteger(MediaFormat.KEY_PCM_ENCODING) == AudioFormat.ENCODING_PCM_FLOAT
            // every second sample is enough to know how loud it is
            step = if (rate >= 32000) 2 else 1; val r = rate.toFloat() / step; frame = (r / RATE).toInt().coerceAtLeast(1)
            fun k(hz: Float) = 1 - kotlin.math.exp(-2 * PI.toFloat() * hz / r)
            kl = k(170f); kh = k(2600f); tuned = true
        }

        fun hear(b: java.nio.ByteBuffer) {
            if (float) { val s = b.asFloatBuffer(); val n = s.remaining() / channels; var i = 0; while (i < n) { one(s.get(i * channels)); i += step } }
            else {
                val s = b.asShortBuffer(); val all = s.remaining(); if (all > pcm.size) pcm = ShortArray(all); s.get(pcm, 0, all); val n = all / channels; var i = 0
                while (i < n) { val a = pcm[i * channels]; one((if (channels > 1) (a + pcm[i * channels + 1]) * 0.5f else a.toFloat()) / 32768f); i += step }
            }
        }

        private fun one(x: Float) {
            l1 += kl * (x - l1); l2 += kl * (l1 - l2); h1 += kh * (x - h1); val mid = h1 - l2; val high = x - h1
            sl += l2 * l2; sm += mid * mid; sh += high * high
            if (++count >= frame) {
                if (size + 3 > out.size) out = out.copyOf(out.size * 2)
                out[size++] = sqrt(sl / count); out[size++] = sqrt(sm / count); out[size++] = sqrt(sh / count); sl = 0f; sm = 0f; sh = 0f; count = 0
            }
        }

        fun written(): ByteArray {
            val n = size / 3; val bytes = ByteArray(n * 3)
            for (band in 0..2) {
                val v = FloatArray(n) { out[it * 3 + band] }; val top = v.copyOf().also { it.sort() }.let { if (n == 0) 1f else it[(n * 0.98f).toInt().coerceAtMost(n - 1)] }.coerceAtLeast(0.0005f)
                for (i in 0 until n) bytes[i * 3 + band] = ((v[i] / top).coerceAtMost(1f).pow(0.85f) * 255).toInt().toByte()
            }
            return bytes
        }
    }
}
