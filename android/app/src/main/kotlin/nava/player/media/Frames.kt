package nava.player.media

import android.content.Context
import android.graphics.Bitmap
import android.media.MediaMetadataRetriever
import android.os.Build
import android.util.LruCache
import androidx.compose.ui.graphics.Color
import androidx.core.graphics.get
import androidx.core.graphics.scale
import androidx.core.net.toUri
import coil3.ImageLoader
import coil3.decode.DataSource
import coil3.decode.ImageSource
import coil3.fetch.FetchResult
import coil3.fetch.Fetcher
import coil3.fetch.SourceFetchResult
import coil3.key.Keyer
import coil3.request.Options
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import okio.FileSystem
import okio.Path.Companion.toOkioPath
import java.io.File
import java.security.MessageDigest

/** A picture out of a film: the frame a poster, a card or the seek bar shows. */
data class Frame(val uri: String, val stamp: Long = 0, val at: Float = -1f)

/** Takes a telling frame out of a video once, and keeps it. */
class FrameFetcher(private val data: Frame, private val options: Options) : Fetcher {
    override suspend fun fetch(): FetchResult? {
        val file = file(options.context, data)
        if (!file.exists()) gate.withPermit { if (!file.exists()) make(options.context, data, file) }
        if (file.length() == 0L) return null
        return SourceFetchResult(ImageSource(file.toOkioPath(), FileSystem.SYSTEM), "image/jpeg", DataSource.DISK)
    }

    class Factory : Fetcher.Factory<Frame> { override fun create(data: Frame, options: Options, imageLoader: ImageLoader): Fetcher = FrameFetcher(data, options) }
    class Key : Keyer<Frame> { override fun key(data: Frame, options: Options) = "frame:${data.uri}:${data.stamp}:${data.at}" }

    companion object {
        private val gate = Semaphore(3)

        fun file(context: Context, f: Frame): File {
            val name = MessageDigest.getInstance("SHA-1").digest(("${f.uri}|${f.stamp}" + if (f.at >= 0) "|${f.at}" else "").encodeToByteArray()).take(12).joinToString("") { "%02x".format(it) }
            return File(context.cacheDir, "thumbs/$name.jpg")
        }

        private suspend fun make(context: Context, f: Frame, file: File) = withContext(Dispatchers.IO) {
            file.parentFile?.mkdirs()
            val r = MediaMetadataRetriever()
            val best = runCatching {
                if (f.uri.startsWith("content")) r.setDataSource(context, f.uri.toUri()) else r.setDataSource(f.uri.toUri().path ?: f.uri)
                val whole = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull() ?: 0L
                // a scene with light and colour in it, not the titles or a fade
                if (f.at >= 0) grab(r, (whole * f.at * 1000).toLong(), 480) else listOf(0.22, 0.38, 0.12).mapNotNull { at -> grab(r, (whole * at * 1000).toLong(), 960)?.let { it to worth(it) } }
                    .let { list -> list.firstOrNull { it.second > 0.35 } ?: list.maxByOrNull { it.second } }?.first
            }.getOrNull()
            runCatching { r.release() }
            // an empty file remembers that this one has no picture to give
            if (best == null) file.createNewFile() else file.outputStream().use { best.compress(Bitmap.CompressFormat.JPEG, 88, it) }
        }

        fun grab(r: MediaMetadataRetriever, us: Long, width: Int): Bitmap? {
            val w = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_WIDTH)?.toIntOrNull() ?: 0
            val h = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_HEIGHT)?.toIntOrNull() ?: 0
            val rot = r.extractMetadata(MediaMetadataRetriever.METADATA_KEY_VIDEO_ROTATION)?.toIntOrNull() ?: 0
            if (w == 0 || h == 0) return null
            val (sw, sh) = if (rot % 180 == 0) w to h else h to w
            val target = minOf(width, sw)
            return if (Build.VERSION.SDK_INT >= 27) r.getScaledFrameAtTime(us, MediaMetadataRetriever.OPTION_CLOSEST_SYNC, target, (target.toLong() * sh / sw).toInt().coerceAtLeast(1)) else r.getFrameAtTime(us, MediaMetadataRetriever.OPTION_CLOSEST_SYNC)
        }

        private fun worth(b: Bitmap): Double {
            val s = b.scale(24, 14); var light = 0.0; var spread = 0.0; val v = DoubleArray(24 * 14)
            for (i in v.indices) { val c = s[i % 24, i / 24]; v[i] = ((c shr 16 and 255) * 0.3 + (c shr 8 and 255) * 0.59 + (c and 255) * 0.11) / 255; light += v[i] }
            light /= v.size; for (x in v) spread += (x - light) * (x - light)
            return minOf(light * 1.6, 0.6) + minOf(kotlin.math.sqrt(spread / v.size) * 2, 0.6)
        }
    }
}

/** The two colours a picture leaves in the room, as on Windows: its strongest hue, and the next one that is really another colour. */
object Palette {
    /** Two colours to paint with, and a small map of where in the picture its light stands. */
    class Light(val a: Color, val b: Color, val map: FloatArray? = null) {
        /** How far another light is from this one: 0 the same, 1 black against white. */
        fun apart(o: Light): Float { val m = map ?: return 1f; val n = o.map ?: return 1f; if (m.size != n.size) return 1f; var sum = 0f; for (i in m.indices) sum += kotlin.math.abs(m[i] - n[i]); return sum / m.size }
    }
    const val MAP = 12
    private val cache = LruCache<String, Light>(200)

    fun cached(key: String): Light? = cache.get(key)

    fun of(key: String, picture: Bitmap): Light? {
        cache.get(key)?.let { return it }
        return sample(picture)?.also { cache.put(key, it) }
    }

    private val tones = LruCache<String, Float>(600)
    fun tone(key: String): Float? = tones.get(key)

    /** How bright a logo without a ground of its own is: 0 black, 1 white; 0.5 for one that brings its ground and needs none from us. */
    fun tone(key: String, logo: Bitmap): Float {
        tones.get(key)?.let { return it }
        val s = (if (logo.config == Bitmap.Config.HARDWARE) logo.copy(Bitmap.Config.ARGB_8888, false) else logo).scale(32, 32)
        var sum = 0f; var solid = 0f
        for (y in 0 until 32) for (x in 0 until 32) { val c = s[x, y]; val a = (c ushr 24) / 255f; sum += a * (0.30f * (c shr 16 and 255) + 0.59f * (c shr 8 and 255) + 0.11f * (c and 255)) / 255f; solid += a }
        return (if (solid > 1024 * 0.86f || solid < 1f) 0.5f else sum / solid).also { tones.put(key, it) }
    }

    fun sample(picture: Bitmap): Light? {
        val soft = if (picture.config == Bitmap.Config.HARDWARE) picture.copy(Bitmap.Config.ARGB_8888, false) else picture
        val s = soft.scale(40, 40)
        val weight = DoubleArray(18); val hs = DoubleArray(18); val hx = DoubleArray(18); val hy = DoubleArray(18); var all = 0.0
        val hsv = FloatArray(3)
        for (y in 0 until 40) for (x in 0 until 40) {
            android.graphics.Color.colorToHSV(s[x, y], hsv); all++
            if (hsv[2] <= 0.12f) continue
            val w = (hsv[1] * hsv[1] * hsv[2]).toDouble(); val bin = (hsv[0] / 20).toInt().coerceIn(0, 17)
            weight[bin] += w; hs[bin] += w * hsv[1]
            val rad = Math.toRadians(hsv[0].toDouble()); hx[bin] += w * kotlin.math.cos(rad); hy[bin] += w * kotlin.math.sin(rad)
        }
        val sum = weight.sum(); if (sum / all < 0.004) return null
        fun lit(bin: Int): Color {
            val hue = (Math.toDegrees(kotlin.math.atan2(hy[bin], hx[bin])) + 360) % 360
            return Color.hsv(hue.toFloat(), (hs[bin] / weight[bin]).toFloat().coerceIn(0.42f, 0.82f), 0.92f)
        }
        val first = weight.indices.maxBy { weight[it] }
        val second = weight.indices.filter { val d = kotlin.math.abs(it - first); minOf(d, 18 - d) >= 2 && weight[it] > sum * 0.06 }.maxByOrNull { weight[it] }
        val a = lit(first); return Light(a, second?.let(::lit) ?: a, map(s))
    }

    /** 12 × 12 soft fields of colour, a little more vivid than the picture: light through glass, not through fog. */
    private fun map(small: Bitmap): FloatArray {
        val n = MAP; val hsv = FloatArray(3); val sum = FloatArray(n * n * 3); val count = IntArray(n * n)
        for (y in 0 until small.height) for (x in 0 until small.width) {
            val at = y * n / small.height * n + x * n / small.width; val c = small[x, y]; count[at]++
            sum[at * 3] += (c shr 16 and 255) / 255f; sum[at * 3 + 1] += (c shr 8 and 255) / 255f; sum[at * 3 + 2] += (c and 255) / 255f
        }
        for (i in 0 until n * n) {
            android.graphics.Color.RGBToHSV((sum[i * 3] / count[i] * 255).toInt(), (sum[i * 3 + 1] / count[i] * 255).toInt(), (sum[i * 3 + 2] / count[i] * 255).toInt(), hsv)
            hsv[1] = (hsv[1] * 1.45f).coerceAtMost(0.92f); val c = android.graphics.Color.HSVToColor(hsv)
            sum[i * 3] = (c shr 16 and 255) / 255f; sum[i * 3 + 1] = (c shr 8 and 255) / 255f; sum[i * 3 + 2] = (c and 255) / 255f
        }
        var from = sum
        repeat(2) {
            val to = FloatArray(from.size)
            for (y in 0 until n) for (x in 0 until n) for (k in 0..2) {
                fun v(xx: Int, yy: Int) = from[(yy.coerceIn(0, n - 1) * n + xx.coerceIn(0, n - 1)) * 3 + k]
                to[(y * n + x) * 3 + k] = (v(x, y - 1) + v(x, y + 1) + v(x - 1, y) + v(x + 1, y) + 4 * v(x, y)) / 8
            }
            from = to
        }
        return from
    }
}
