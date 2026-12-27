package nava.player.ui.components

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Canvas
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.scale
import androidx.compose.ui.graphics.drawscope.translate
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.vector.PathParser
import kotlinx.coroutines.launch
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import kotlin.math.PI
import kotlin.math.sin

private class Ring(d: String, val top: Color, val bottom: Color, val x0: Float, val y0: Float, val x1: Float, val y1: Float) { val path = PathParser().parsePathString(d).toPath() }

/** The four shapes of the Echo icon, outermost first. */
private val rings by lazy {
    listOf(
        Ring("M34,81.18 A46,46 0 0 1 102.34,40.97 L186.62,87.79 A46,46 0 0 1 186.62,168.21 L102.34,215.03 A46,46 0 0 1 34,174.82 Z", Color(0xFF3148D8), Color(0xFF101A5C), 34f, 35f, 210f, 221f),
        Ring("M53.44,91.18 A36,36 0 0 1 106.92,59.71 L173.19,96.53 A36,36 0 0 1 173.19,159.47 L106.92,196.29 A36,36 0 0 1 53.44,164.82 Z", Color(0xFF2F86F5), Color(0xFF2340C8), 53f, 55f, 192f, 201f),
        Ring("M72.88,99.49 A25,25 0 0 1 110.02,77.63 L161.34,106.15 A25,25 0 0 1 161.34,149.85 L110.02,178.37 A25,25 0 0 1 72.88,156.51 Z", Color(0xFF4FF0DA), Color(0xFF27A6EA), 73f, 74f, 175f, 182f),
        Ring("M93.04,105.39 A12,12 0 0 1 110.87,94.90 L151.56,117.51 A12,12 0 0 1 151.56,138.49 L110.87,161.10 A12,12 0 0 1 93.04,150.61 Z", Color.White, Color(0xFFE2FBFF), 93f, 93f, 158f, 163f),
    )
}

/** Nava's mark. When it appears it sounds once: the play sign first, then the rings it sends out. */
@Composable
fun EchoMark(modifier: Modifier = Modifier, sound: Boolean = true) {
    val moves = LocalMotion.current
    val grow = remember { List(4) { Animatable(if (sound && moves) 0f else 1f) } }
    LaunchedEffect(Unit) { if (sound && moves) grow.reversed().forEachIndexed { i, a -> launch { kotlinx.coroutines.delay(90L * i); a.animateTo(1f, Motion.lively()) } } }
    Canvas(modifier) {
        val k = size.minDimension / 192f
        withTransform({ translate(size.width / 2 - 122 * k, size.height / 2 - 128 * k); scale(k, k, Offset.Zero) }) {
            rings.forEachIndexed { i, r ->
                val g = grow[i].value; if (g <= 0f) return@forEachIndexed
                scale(0.4f + 0.6f * g, Offset(122f, 128f)) {
                    drawPath(r.path, Brush.linearGradient(listOf(r.top, r.bottom), Offset(r.x0, r.y0), Offset(r.x0 + 0.6f * (r.x1 - r.x0), r.y1)), alpha = g.coerceIn(0f, 1f))
                    if (i < 3) drawPath(r.path, Brush.verticalGradient(0f to Color(0xBFFFFFFF), 0.5f to Color(0x1FFFFFFF), 1f to Color(0x0FFFFFFF), startY = r.y0, endY = r.y1), alpha = g.coerceIn(0f, 1f), style = Stroke(1.8f))
                }
            }
        }
    }
}

/** Work going on: a line of sound in the accent colours. */
@Composable
fun NavaWave(modifier: Modifier = Modifier, bars: Int = 7) {
    val c = Nava.c; val moves = LocalMotion.current
    val t by if (moves) rememberInfiniteTransition(label = "wave").animateFloat(0f, 1f, infiniteRepeatable(tween(1150, easing = LinearEasing), RepeatMode.Restart), label = "wave") else remember { androidx.compose.runtime.mutableFloatStateOf(0.2f) }
    Canvas(modifier) {
        val gap = size.width / (bars * 2f - 1)
        for (i in 0 until bars) {
            val k = 0.32f + 0.68f * ((sin((t + i * 0.13f) * 2 * PI).toFloat() + 1) / 2); val h = size.height * k
            drawRoundRect(Brush.verticalGradient(listOf(c.accent, c.accent2), 0f, size.height), Offset(i * gap * 2, (size.height - h) / 2), Size(gap, h), CornerRadius(gap / 2))
        }
    }
}
