package nava.player.ui.theme

import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import android.graphics.Bitmap
import androidx.collection.LruCache
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.ImageBitmap
import androidx.compose.ui.graphics.ImageShader
import androidx.compose.ui.graphics.ShaderBrush
import androidx.compose.ui.graphics.TileMode
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.DrawScope
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import kotlin.math.abs
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.sin
import kotlin.math.sqrt
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import nava.player.media.Palette

/**
 * The picture is the light source, and it falls into the room through an orosi: the wooden window of star and cross that old
 * Persian houses filled with coloured glass. Every pane takes the colour the film has at that place.
 *
 * The fall of light is worked out once for a film, small and off the main thread, and kept as a picture. Showing, moving and
 * mixing it afterwards costs the phone two textures, whatever its age.
 */
object Orosi {
    /** Half the side of the star's squares when the pattern repeats every 1: the stars then touch at their points. */
    private const val STAR = 0.35355f

    private fun smooth(from: Float, to: Float, x: Float): Float { val t = ((x - from) / (to - from)).coerceIn(0f, 1f); return t * t * (3 - 2 * t) }

    /** The light of a skin, where no film gives any. */
    private fun map(t: Tokens): FloatArray {
        val n = Palette.MAP; val out = FloatArray(n * n * 3); val s = t.skin
        val stops = listOf(s.glowA, androidx.compose.ui.graphics.lerp(s.glowA, s.glowB, 0.55f), s.glowB, s.glowB)
        for (y in 0 until n) for (x in 0 until n) {
            val f = (((n - 1 - x) * 0.45f + y * 0.9f) / (n - 1)).coerceIn(0f, 0.999f) * 3; val i = f.toInt(); val c = androidx.compose.ui.graphics.lerp(stops[i], stops[i + 1], f - i)
            val at = (y * n + x) * 3; out[at] = c.red; out[at + 1] = c.green; out[at + 2] = c.blue
        }
        return out
    }

    /**
     * [w] × [h] pixels of a room that is [wide] × [high] units large; a unit is about the width of a phone. The window stands
     * above, on the side away from where the words begin.
     */
    fun paint(light: Palette.Light?, t: Tokens, w: Int, h: Int, wide: Float, high: Float, mirrored: Boolean): Bitmap {
        val map = light?.map?.takeIf { t.skin.glow } ?: map(t); val n = Palette.MAP; val px = IntArray(w * h)
        val power = if (!t.skin.glow) 0.5f else if (light == null) 0.72f else 1f; val paper = t.light
        val br = t.night.red; val bg = t.night.green; val bb = t.night.blue
        val c = FloatArray(3)
        fun film(u: Float, v: Float) {
            val x = u.coerceIn(0f, 1f) * (n - 1); val y = v.coerceIn(0f, 1f) * (n - 1); val i = x.toInt().coerceAtMost(n - 2); val j = y.toInt().coerceAtMost(n - 2)
            var a = x - i; var b = y - j; a = a * a * (3 - 2 * a); b = b * b * (3 - 2 * b); val p = (j * n + i) * 3; val q = p + n * 3
            for (k in 0..2) c[k] = (map[p + k] * (1 - a) + map[p + 3 + k] * a) * (1 - b) + (map[q + k] * (1 - a) + map[q + 3 + k] * a) * b
        }
        for (yy in 0 until h) {
            val v = yy * high / h; val far = 1 / (1 + 0.34f * v); val soft = 0.040f + 0.085f * v.coerceAtMost(1.6f); val vh = v / high
            for (xx in 0 until w) {
                // measured from the window's side, in units
                val u = (if (mirrored) xx else w - 1 - xx) * wide / w
                val s = 0.38f - u; val wx = (s + 0.42f * v) * far * 4.2f; val wy = (v * 0.94f - 0.10f * s) * far * 4.2f
                val ix = floor(wx + 0.5f); val iy = floor(wy + 0.5f); val ax = abs(wx - ix); val ay = abs(wy - iy)
                val d = minOf(maxOf(ax, ay), (ax + ay) * 0.70711f) - STAR; val star = d < 0
                val cx = if (star) ix else floor(wx) + 0.5f; val cy = if (star) iy else floor(wy) + 0.5f
                val own = abs(sin(cx * 12.9898f + cy * 78.233f) * 43758.547f).let { it - floor(it) }
                val lead = smooth(0.014f, 0.014f + soft, abs(d))
                val e = u - 0.18f; val fall = exp(-(e * e * 1.0f + (v + 0.05f) * (v + 0.05f) * 0.95f)) * power
                val near = (0.42f * exp(-((u - 0.1f) * (u - 0.1f) * 0.7f + v * v * 0.6f)) + 0.24f * exp(-((u - wide - 0.1f).let { it * it } * 1.2f + (v - high * 0.95f).let { it * it } * 0.8f))) * power
                val across = if (mirrored) u / wide else 1 - u / wide
                film(across * 0.8f + 0.1f, vh); val r0 = c[0]; val g0 = c[1]; val b0 = c[2]
                film(across + (if (mirrored) wx - cx else cx - wx) * 0.27f / wide, (vh + (cy - wy) * 0.27f / high) * 1.25f)
                val pane = lead * (0.42f + 0.58f * own) * (if (star) 1f else 0.62f) * 0.46f * fall
                var r: Float; var g: Float; var b: Float
                if (paper) {
                    // on paper light is a tint: the wood throws no shadow, the glass colours
                    val k = (near * 0.55f + pane * 0.95f).coerceAtMost(0.7f)
                    r = br * (1 - k) + (0.45f + 0.55f * c[0]) * k; g = bg * (1 - k) + (0.45f + 0.55f * c[1]) * k; b = bb * (1 - k) + (0.45f + 0.55f * c[2]) * k
                } else {
                    r = br + r0 * near + c[0] * pane; g = bg + g0 * near + c[1] * pane; b = bb + b0 * near + c[2] * pane
                    // words lie on it: never brighter than white text can stand
                    val lum = 0.30f * r + 0.59f * g + 0.11f * b; if (lum > 0.30f) { val k = (0.30f + (lum - 0.30f) * 0.25f) / lum; r *= k; g *= k; b *= k }
                }
                px[yy * w + xx] = (255 shl 24) or ((r.coerceIn(0f, 1f) * 255 + 0.5f).toInt() shl 16) or ((g.coerceIn(0f, 1f) * 255 + 0.5f).toInt() shl 8) or (b.coerceIn(0f, 1f) * 255 + 0.5f).toInt()
            }
        }
        return Bitmap.createBitmap(px, w, h, Bitmap.Config.ARGB_8888)
    }

    /** Too little to see, enough to keep dark colours from falling into steps. */
    val grain: ShaderBrush by lazy {
        val side = 96; val r = java.util.Random(7); val px = IntArray(side * side) { (r.nextInt(5) shl 24) or 0xFFFFFF }
        ShaderBrush(ImageShader(Bitmap.createBitmap(px, side, side, Bitmap.Config.ARGB_8888).asImageBitmap(), TileMode.Repeated, TileMode.Repeated))
    }

    // the same film lights the home page, its own page and the player
    private val kept = LruCache<String, ImageBitmap>(26)
    fun kept(key: String): ImageBitmap? = kept[key]
    fun keep(key: String, picture: ImageBitmap) { kept.put(key, picture) }
}

/** Two films between which the finger is just now moving. */
class Between(val one: Palette.Light?, val two: Palette.Light?, val k: Float)

@Stable
private class Rooms(val t: Tokens, val size: IntSize, val unit: Float, val mirrored: Boolean) {
    val ready = mutableStateMapOf<Any, ImageBitmap>()
    private fun name(l: Palette.Light?) = "${System.identityHashCode(l)}:${t.skin.id}:${size.width}x${size.height}:$mirrored"
    fun of(l: Palette.Light?): ImageBitmap? = ready[l ?: Unit]
    suspend fun need(l: Palette.Light?): ImageBitmap = of(l) ?: (Orosi.kept(name(l)) ?: withContext(Dispatchers.Default) {
        val k = sqrt(170_000f / (size.width.toFloat() * size.height)).coerceAtMost(0.5f)
        Orosi.paint(l, t, (size.width * k).toInt().coerceAtLeast(8), (size.height * k).toInt().coerceAtLeast(8), size.width / unit, size.height / unit, mirrored).asImageBitmap()
    }.also { Orosi.keep(name(l), it) }).also { if (ready.size > 8) ready.clear(); ready[l ?: Unit] = it }
}

/**
 * The room behind a page. [offset] says, in pixels and only while drawing, how far down the window stands. While a finger moves
 * between two films [between] mixes their light.
 */
@Composable
fun LightField(light: Palette.Light?, modifier: Modifier = Modifier, offset: () -> Float = { 0f }, around: List<Palette.Light> = emptyList(), between: (() -> Between?)? = null) {
    val t = Nava.c; val density = LocalDensity.current; val moves = LocalMotion.current; val rtl = LocalLayoutDirection.current == LayoutDirection.Rtl
    var size by remember { mutableStateOf(IntSize.Zero) }
    val rooms = remember(size, t.skin, rtl) { if (size.width < 8 || size.height < 8) null else Rooms(t, size, with(density) { minOf(size.width, size.height).toDp().value.coerceIn(360f, 760f).dp.toPx() }, rtl) }
    var one by remember { mutableStateOf<ImageBitmap?>(null) }; var two by remember { mutableStateOf<ImageBitmap?>(null) }; val k = remember { Animatable(1f) }
    // what the last frame showed, so that a change starts from there
    val shown = remember { arrayOfNulls<ImageBitmap>(1) }
    LaunchedEffect(rooms, light) {
        val next = rooms?.need(light) ?: return@LaunchedEffect
        if (next === shown[0] || shown[0] == null || !moves) { one = null; two = next; k.snapTo(1f) }
        else { one = shown[0]; two = next; k.snapTo(0f); k.animateTo(1f, tween(750, easing = FastOutSlowInEasing)); one = null }
    }
    // the neighbours wait until the page itself stands
    LaunchedEffect(rooms, around) { kotlinx.coroutines.delay(700); rooms?.let { r -> around.forEach { r.need(it) } } }
    Spacer(modifier.fillMaxSize().onSizeChanged { size = it }.clipToBounds().drawBehind {
        drawRect(t.night)
        val y = offset(); if (y >= this.size.height || y <= -this.size.height) { drawRect(Orosi.grain); return@drawBehind }
        val finger = if (between != null && !k.isRunning) between() else null; val a = finger?.let { rooms?.of(it.one) }; val b = finger?.let { rooms?.of(it.two) }
        translate(0f, y) {
            if (a != null && b != null) { room(a, 1f); if (finger.k > 0.002f && a !== b) room(b, finger.k); shown[0] = if (finger.k > 0.5f) b else a }
            else { one?.let { room(it, 1f) }; two?.let { room(it, if (one == null) 1f else k.value); shown[0] = it } }
        }
        // a window that stands lower on the page has no upper edge
        if (y > 0f) { val h = 150.dp.toPx(); drawRect(Brush.verticalGradient(listOf(t.night, t.night.copy(alpha = 0f)), y, y + h), Offset(0f, y - 1f), Size(this.size.width, h + 1f)) }
        drawRect(Orosi.grain)
    })
}

private fun DrawScope.room(picture: ImageBitmap, alpha: Float) = drawImage(picture, IntOffset.Zero, IntSize(picture.width, picture.height), IntOffset.Zero, IntSize(size.width.toInt() + 1, size.height.toInt() + 1), alpha)
