package nava.player.ui.player

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.horizontalDrag
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.withFrameNanos
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.Dp
import nava.player.ui.components.rtl
import androidx.compose.ui.unit.dp
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.Wave
import nava.player.playback.PlayerController
import nava.player.playback.PlayerState
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import kotlin.math.abs
import kotlin.math.exp

/** The song's own time, gliding between the player's reports. It only runs while the song does. */
@Composable
fun rememberClock(position: State<Double>, state: PlayerState): State<Float> {
    val clock = remember { mutableFloatStateOf(position.value.toFloat()) }; val runs = !state.paused && !state.ended && LocalMotion.current
    LaunchedEffect(runs, state.speed) {
        if (!runs) snapshotFlow { position.value }.collect { clock.floatValue = it.toFloat() }
        var last = 0L
        while (true) withFrameNanos { now ->
            val next = clock.floatValue + (if (last == 0L) 0f else (now - last) / 1e9f * state.speed.toFloat()); last = now; val off = position.value.toFloat() - next
            clock.floatValue = next + if (abs(off) > 0.4f) off else off * 0.05f
        }
    }
    return clock
}

/**
 * The echo of the icon, made by the song: what is heard now lights the ring at the cover, and the older a sound is the further
 * out it has travelled.
 */
fun Modifier.echoes(wave: Wave?, clock: State<Float>, one: Color, two: Color, corner: Dp, shown: () -> Float) = drawBehind {
    val live = shown(); if (live <= 0.01f) return@drawBehind
    val t = clock.value; val n = 7
    for (i in 0 until n) {
        val e = if (wave == null) 0.34f else { val at = t - i * 0.075f; (wave.band(0, at) * 0.72f + wave.band(1, at) * 0.36f).coerceAtMost(1f).let { it * it } }
        val out = (9 + i * 12.5f).dp.toPx() + 5.dp.toPx() * e; val a = (0.95f - i * 0.125f) * (0.10f + 0.90f * e) * live
        drawRoundRect(lerp(one, two, i / (n - 1f)), Offset(-out, -out), Size(size.width + out * 2, size.height + out * 2), CornerRadius(corner.toPx() + out * 0.92f), Stroke((0.9f + 2.6f * e).dp.toPx()), alpha = a.coerceIn(0f, 1f))
    }
}

/** The song itself is the line to seek on: loud places are tall, and under the finger it opens up. */
@Composable
fun WaveSeek(player: PlayerController, state: PlayerState, position: State<Double>, wave: Wave?, modifier: Modifier = Modifier, height: Dp = 68.dp) {
    val c = Nava.c; var drag by remember { mutableStateOf<Float?>(null) }; val whole by rememberUpdatedState(state.duration); val held by animateFloatAsState(if (drag != null) 1f else 0f, Motion.quick(), label = "held")
    val rise = remember { Animatable(0f) }; val moves = LocalMotion.current; LaunchedEffect(wave != null) { if (wave == null) rise.snapTo(0f) else { if (moves) rise.animateTo(1f, Motion.soft()) else rise.snapTo(1f) } }
    var last by remember { mutableFloatStateOf(0.5f) }; val turned = rtl
    run {
        BoxWithConstraints(modifier.fillMaxWidth()) {
            val n = with(LocalDensity.current) { (maxWidth.toPx() / 4.6.dp.toPx()).toInt().coerceIn(20, 220) }; val strokes = remember(wave, n) { wave?.strokes(n) }
            Spacer(
                Modifier.fillMaxWidth().height(height)
                    .semantics { contentDescription = t("زمان آهنگ", "Position"); stateDescription = Fa.time(position.value); progressBarRangeInfo = ProgressBarRangeInfo((position.value / whole.coerceAtLeast(1.0)).toFloat().coerceIn(0f, 1f), 0f..1f); setProgress { player.seek(it * whole); true } }
                    .pointerInput(turned) {
                        fun at(x: Float) = (x / size.width).coerceIn(0f, 1f).let { if (turned) 1 - it else it }.also { last = it }
                        awaitEachGesture { val d = awaitFirstDown(); if (whole <= 0) return@awaitEachGesture; d.consume(); drag = at(d.position.x); horizontalDrag(d.id) { it.consume(); drag = at(it.position.x) }; player.seek(drag!! * whole); drag = null }
                    }
                    .drawBehind {
                        val now = drag ?: if (whole > 0) (position.value / whole).toFloat().coerceIn(0f, 1f) else 0f
                        val step = size.width / n; val w = step * 0.58f; val mid = size.height / 2; val r = CornerRadius(w / 2); val rest = c.text.copy(alpha = 0.26f); val k = rise.value
                        // the strokes are counted from where the song begins; [place] is where they stand on the page
                        fun place(x: Float) = if (turned) size.width - x else x
                        for (i in 0 until n) {
                            val x = (i + 0.5f) * step; val near = (x / size.width - last) * size.width / 30.dp.toPx(); val lens = 1f + 0.42f * held * exp(-near * near)
                            val h = (w + (size.height * 0.68f - w) * (strokes?.get(i) ?: 0f) * k) * lens; val past = ((now * size.width - (x - step / 2)) / step).coerceIn(0f, 1f)
                            drawRoundRect(if (past <= 0f) rest else lerp(rest, lerp(c.accent, c.accent2, x / size.width), past), Offset(place(x) - w / 2, mid - h / 2), Size(w, h), r)
                        }
                        // the place itself, for the eye that looks for it
                        val x = place(now * size.width); val h = size.height * (0.80f + 0.12f * held); drawRoundRect(c.text, Offset(x - 1.dp.toPx(), mid - h / 2), Size(2.dp.toPx(), h), CornerRadius(1.dp.toPx()))
                    },
            )
        }
    }
}
