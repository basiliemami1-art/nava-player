package nava.player.ui.components

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.calculateZoom
import androidx.compose.foundation.gestures.verticalDrag
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.pointer.PointerEventPass
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.layout
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.Density
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

/** As many columns as the viewer chose on a phone held upright, and as many more as a wider page has room for. */
class Columns(private val chosen: Int) : GridCells {
    override fun Density.calculateCrossAxisCellSizes(availableSize: Int, spacing: Int): List<Int> {
        val n = maxOf(chosen, (availableSize / (360.dp.toPx() / chosen)).toInt()); val all = availableSize - spacing * (n - 1)
        return List(n) { all / n + if (it < all % n) 1 else 0 }
    }
    override fun equals(other: Any?) = other is Columns && other.chosen == chosen
    override fun hashCode() = chosen
}

/** Two fingers apart: larger. Together: more at once. One finger still scrolls. */
fun Modifier.pinchSteps(onStep: (Int) -> Unit) = pointerInput(Unit) {
    awaitEachGesture {
        awaitFirstDown(false, PointerEventPass.Initial); var sum = 1f
        do {
            val e = awaitPointerEvent(PointerEventPass.Initial)
            if (e.changes.count { it.pressed } >= 2) {
                sum *= e.calculateZoom(); e.changes.forEach { it.consume() }
                if (sum > 1.28f) { onStep(-1); sum = 1f } else if (sum < 0.78f) { onStep(1); sum = 1f }
            }
        } while (e.changes.any { it.pressed })
    }
}

/** What stays at the top when the heading has gone: the page sinks into the dark behind it. */
@Composable
fun BoxScope.TopShade(shown: Boolean, content: @Composable () -> Unit) {
    val c = Nava.c
    AnimatedVisibility(shown, Modifier.align(Alignment.TopCenter), enter = fadeIn(tween(140)), exit = fadeOut(tween(120))) {
        Column(Modifier.fillMaxWidth().background(Brush.verticalGradient(0f to c.night.copy(alpha = 0.96f), 0.66f to c.night.copy(alpha = 0.86f), 1f to Color.Transparent)).statusBarsPadding().padding(bottom = 16.dp)) { content() }
    }
}

/**
 * A handle for long lists, on the side the thumb does not read from. It comes with the first scroll, says where it is while it
 * is held, and goes away by itself.
 */
@Composable
private fun BoxScope.Handle(total: Int, first: () -> Int, seen: () -> Int, moving: () -> Boolean, top: Dp, bottom: Dp, label: (Int) -> String, onTo: suspend (Int) -> Unit) {
    val c = Nava.c; val scope = rememberCoroutineScope(); val haptic = LocalHapticFeedback.current; var held by remember { mutableStateOf(false) }; var at by remember { mutableFloatStateOf(0f) }; var awake by remember { mutableStateOf(false) }
    val long by remember(total) { derivedStateOf { seen() in 1..(total / 3) } }; val busy = moving() || held
    LaunchedEffect(busy) { if (busy) awake = true else { delay(1300); awake = false } }
    val show by animateFloatAsState(if (awake && long) 1f else 0f, tween(180), label = "handle"); val grow by animateFloatAsState(if (held) 1f else 0f, Motion.quick(), label = "held")
    val name by rememberUpdatedState(label); val to by rememberUpdatedState(onTo); val count by rememberUpdatedState(total)
    if (show <= 0.01f) return
    fun part() = if (held) at else (first().toFloat() / (count - seen()).coerceAtLeast(1)).coerceIn(0f, 1f)
    Box(Modifier.align(Alignment.CenterEnd).fillMaxHeight().padding(top = top, bottom = bottom).width(150.dp).graphicsLayer { alpha = show }.clearAndSetSemantics { }) {
        Box(Modifier.align(Alignment.CenterEnd).fillMaxHeight().width(30.dp)
            .pointerInput(Unit) {
                val h = 54.dp.toPx(); var last = ""
                fun move(y: Float) { at = ((y - h / 2) / (size.height - h)).coerceIn(0f, 1f); val i = (at * (count - 1)).toInt(); val l = name(i); if (l != last) { last = l; haptic.performHapticFeedback(HapticFeedbackType.SegmentFrequentTick) }; scope.launch { to(i) } }
                awaitEachGesture { val d = awaitFirstDown(); d.consume(); held = true; move(d.position.y); verticalDrag(d.id) { it.consume(); move(it.position.y) }; held = false }
            }
            .drawBehind {
                val h = 54.dp.toPx(); val w = 4.dp.toPx() + 4.dp.toPx() * grow; val x = if (layoutDirection == LayoutDirection.Rtl) 5.dp.toPx() else size.width - 5.dp.toPx() - w
                drawRoundRect(if (held) c.accent else c.dim.copy(alpha = 0.75f), Offset(x, part() * (size.height - h)), Size(w, h), CornerRadius(w / 2))
            })
        if (grow > 0.02f) {
            val text = name((at * (total - 1)).toInt())
            if (text.isNotEmpty()) Box(Modifier.align(Alignment.CenterEnd).padding(end = 34.dp).graphicsLayer { alpha = grow }.layout { m, limits ->
                val p = m.measure(limits.copy(minWidth = 0, minHeight = 0)); val h = 54.dp.toPx(); layout(p.width, limits.maxHeight) { p.place(0, (at * (limits.maxHeight - h) + h / 2 - p.height / 2).toInt()) }
            }) { Txt(text, Type.title, c.text, Modifier.clip(CircleShape).background(c.raised).border(1.dp, c.edge, CircleShape).padding(horizontal = 18.dp, vertical = 9.dp), 1) }
        }
    }
}

@Composable
fun BoxScope.ListHandle(list: LazyListState, total: Int, top: Dp, bottom: Dp, label: (Int) -> String) = Handle(total, { list.firstVisibleItemIndex }, { list.layoutInfo.visibleItemsInfo.size }, { list.isScrollInProgress }, top, bottom, label) { list.scrollToItem(it) }

/** [before] items of the grid stand above the ones that are counted. */
@Composable
fun BoxScope.GridHandle(grid: LazyGridState, total: Int, before: Int, top: Dp, bottom: Dp, label: (Int) -> String) = Handle(total, { (grid.firstVisibleItemIndex - before).coerceAtLeast(0) }, { grid.layoutInfo.visibleItemsInfo.size }, { grid.isScrollInProgress }, top, bottom, label) { grid.scrollToItem(if (it == 0) 0 else it + before) }
