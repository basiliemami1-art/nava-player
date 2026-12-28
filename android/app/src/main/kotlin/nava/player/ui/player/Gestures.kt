package nava.player.ui.player

import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculatePan
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.ui.Modifier
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Job
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlin.math.abs

/** What fingers can say to a film. Fractions are of the picture's width or height. */
interface PlayerHands {
    fun tap()
    /** -1 on the left, 0 in the middle, 1 on the right. */
    fun doubleTap(side: Int, count: Int)
    fun hold(down: Boolean)
    fun seek(fraction: Float)
    fun seekDone(cancelled: Boolean)
    fun slide(left: Boolean, by: Float)
    fun slideDone()
    fun pinch(zoom: Float, pan: Offset)
    fun pinchDone()
    fun down(by: Float)
    fun downDone(by: Float)
}

private enum class Move { None, Seek, Left, Right, Pinch, Hold, Down }

/** [pull]: dragging down puts the film away, as in the upright layout; otherwise up and down are light and volume. */
fun Modifier.playerHands(key: Any?, enabled: Boolean, pull: Boolean, seekable: () -> Boolean, hands: PlayerHands) = pointerInput(key, enabled, pull) {
    if (!enabled) { awaitEachGesture { awaitFirstDown().consume(); while (true) { val e = awaitPointerEvent(); if (e.changes.none { it.pressed }) break }; hands.tap() }; return@pointerInput }
    coroutineScope {
        var lastAt = 0L; var lastSide = 0; var count = 0; var single: Job? = null
        val edge = 28.dp.toPx()
        awaitEachGesture {
            val down = awaitFirstDown(); val start = down.position; var mode = Move.None; var fall = 0f
            val near = start.y < edge || start.y > size.height - edge / 2
            val long = launch { delay(viewConfiguration.longPressTimeoutMillis); if (mode == Move.None) { mode = Move.Hold; hands.hold(true) } }
            var previous = start; var cancelled = false; var upAt = down.uptimeMillis
            while (true) {
                val ev = awaitPointerEvent(); val fingers = ev.changes.count { it.pressed }
                if (fingers >= 2 && (mode == Move.None || mode == Move.Pinch)) { mode = Move.Pinch; long.cancel(); hands.pinch(ev.calculateZoom(), ev.calculatePan().let { Offset(it.x / size.width, it.y / size.height) }); ev.changes.forEach { it.consume() }; continue }
                val ch = ev.changes.firstOrNull { it.id == down.id }
                if (ch == null) { cancelled = true; break }
                if (!ch.pressed) { upAt = ch.uptimeMillis; if (ch.isConsumed && mode == Move.None) cancelled = true; break }
                if (mode == Move.Pinch || mode == Move.Hold) { ch.consume(); continue }
                val d = ch.position - start
                if (mode == Move.None && d.getDistance() > viewConfiguration.touchSlop * 1.4f && !near) {
                    long.cancel()
                    mode = if (abs(d.x) > abs(d.y) * 1.2f) { if (seekable()) Move.Seek else Move.None } else if (pull) Move.Down else if (start.x < size.width / 2) Move.Left else Move.Right
                    previous = ch.position
                }
                when (mode) {
                    Move.Seek -> hands.seek((ch.position.x - start.x) / size.width)
                    Move.Left, Move.Right -> { hands.slide(mode == Move.Left, (previous.y - ch.position.y) / size.height); previous = ch.position }
                    Move.Down -> { fall = (ch.position.y - start.y).coerceAtLeast(0f); hands.down(fall) }
                    else -> {}
                }
                if (mode != Move.None) ch.consume()
            }
            long.cancel()
            when (mode) {
                Move.Seek -> hands.seekDone(cancelled); Move.Left, Move.Right -> hands.slideDone(); Move.Pinch -> hands.pinchDone(); Move.Hold -> hands.hold(false); Move.Down -> hands.downDone(fall)
                Move.None -> if (!cancelled) {
                    val side = if (start.x < size.width * 0.36f) -1 else if (start.x > size.width * 0.64f) 1 else 0
                    val again = if (count > 1) 650L else 290L
                    if (side == lastSide && again > upAt - lastAt) { single?.cancel(); count++; hands.doubleTap(side, count - 1) }
                    else { count = 1; single = launch { delay(230); hands.tap() } }
                    lastAt = upAt; lastSide = side
                }
            }
        }
    }
}
