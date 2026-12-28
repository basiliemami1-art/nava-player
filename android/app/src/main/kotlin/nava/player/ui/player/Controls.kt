package nava.player.ui.player

import androidx.compose.ui.layout.layout
import android.content.Context
import android.graphics.Bitmap
import android.media.MediaMetadataRetriever
import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.FastOutSlowInEasing
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.horizontalDrag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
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
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.Dp
import androidx.core.net.toUri
import nava.player.ui.components.rtl
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.FrameFetcher
import nava.player.media.Kind
import nava.player.media.MediaEntry
import nava.player.playback.PlayerController
import nava.player.playback.PlayerState
import nava.player.ui.components.Ic
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Txt
import nava.player.ui.components.overGlass
import nava.player.ui.components.press
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Over
import nava.player.ui.theme.Type
import kotlin.math.roundToInt

/** The one button everything turns on. Pressing it sends out rings, like the icon. */
@Composable
fun PlayButton(paused: Boolean, ended: Boolean, size: Dp, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val c = Nava.c; val moves = LocalMotion.current; val ring = remember { Animatable(1f) }; var before by remember { mutableStateOf(paused) }
    LaunchedEffect(paused) { if (paused != before) { before = paused; if (moves) { ring.snapTo(0f); ring.animateTo(1f, tween(900, easing = FastOutSlowInEasing)) } } }
    Box(modifier.size(size).drawBehind {
        val k = ring.value; val r = this.size.minDimension / 2
        if (k < 1f) for (i in 0..1) { val p = ((k - i * 0.16f) / 0.84f).coerceIn(0f, 1f); if (p > 0f && p < 1f) drawCircle(if (i == 0) c.accent else c.accent2, r * (1f + p * (0.75f - i * 0.2f)), alpha = (1 - p) * 0.55f, style = Stroke(3.dp.toPx() * (1 - p) + 1f)) }
        drawCircle(Brush.radialGradient(listOf(c.accent.copy(alpha = 0.38f), Color.Transparent), radius = r * 1.5f), r * 1.5f)
    }.press(scale = 0.9f, label = if (paused) t("پخش", "Play") else t("مکث", "Pause"), focus = CircleShape, onClick = onClick).clip(CircleShape).background(c.gradient).border(1.dp, Brush.verticalGradient(listOf(Color(0x80FFFFFF), Color(0x0DFFFFFF))), CircleShape), Alignment.Center) {
        AnimatedContent(if (ended) 2 else if (paused) 0 else 1, transitionSpec = { (scaleIn(Motion.lively(), 0.5f) + fadeIn(tween(120))) togetherWith (scaleOut(targetScale = 0.6f) + fadeOut(tween(90))) }, label = "play") { s ->
            Ic(when (s) { 0 -> R.drawable.ic_play; 1 -> R.drawable.ic_pause; else -> R.drawable.ic_restart }, c.onAccent, size * 0.42f, label = when (s) { 0 -> t("پخش", "Play"); 1 -> t("مکث", "Pause"); else -> t("از ابتدا", "Play again") })
        }
    }
}

/** Pictures of the film for the seek bar: only the newest request is worth answering. */
class Preview(private val context: Context, val entry: MediaEntry?) {
    private val uri = entry?.takeIf { it.kind == Kind.Video && !it.uri.startsWith("http") }?.uri
    private val asks = Channel<Double>(Channel.CONFLATED)
    var picture by mutableStateOf<Bitmap?>(null); private set
    val possible: Boolean get() = uri != null
    fun ask(seconds: Double) { asks.trySend(seconds) }
    fun done() { picture = null }

    suspend fun run() {
        if (uri == null) return
        withContext(Dispatchers.IO) {
            var r: MediaMetadataRetriever? = null
            try { for (at in asks) { val m = r ?: MediaMetadataRetriever().also { x -> x.setDataSource(context, uri.toUri()); r = x }; picture = FrameFetcher.grab(m, (at * 1e6).toLong(), 360) } } catch (e: RuntimeException) { if (e is kotlinx.coroutines.CancellationException) throw e; android.util.Log.w("Nava", "preview: ${e.message}") } finally { runCatching { r?.release() } }
        }
    }
}

/** Time runs the way the interface is read: from the right in Persian, from the left in English. */
@Composable
fun SeekBar(player: PlayerController, state: PlayerState, position: State<Double>, preview: Preview, modifier: Modifier = Modifier, onHold: (Boolean) -> Unit = {}) {
    val c = Nava.c; var drag by remember { mutableStateOf<Float?>(null) }; val whole by rememberUpdatedState(state.duration); val turned = rtl
    val grow by animateFloatAsState(if (drag != null) 1f else 0f, Motion.quick(), label = "seek")
    BoxWithConstraints(modifier.fillMaxWidth()) {
        val width = maxWidth
        Spacer(
            Modifier.fillMaxWidth().height(40.dp)
                .semantics { contentDescription = t("زمان فیلم", "Position"); stateDescription = Fa.time(position.value); progressBarRangeInfo = ProgressBarRangeInfo((position.value / whole.coerceAtLeast(1.0)).toFloat().coerceIn(0f, 1f), 0f..1f); setProgress { player.seek(it * whole); true } }
                .pointerInput(turned) {
                    val pad = 10.dp.toPx(); fun at(x: Float) = ((x - pad) / (size.width - 2 * pad)).coerceIn(0f, 1f).let { if (turned) 1 - it else it }
                    awaitEachGesture {
                        val d = awaitFirstDown(); if (whole <= 0) return@awaitEachGesture
                        d.consume(); drag = at(d.position.x); onHold(true); preview.ask(drag!! * whole)
                        horizontalDrag(d.id) { it.consume(); drag = at(it.position.x); preview.ask(drag!! * whole) }
                        player.seek(drag!! * whole); drag = null; preview.done(); onHold(false)
                    }
                }
                .drawBehind {
                    val pad = 10.dp.toPx(); val h = 4.5.dp.toPx() + 3.dp.toPx() * grow; val y = size.height / 2; val w = size.width - 2 * pad; val r = CornerRadius(h / 2)
                    val now = drag ?: if (whole > 0) (position.value / whole).toFloat().coerceIn(0f, 1f) else 0f
                    drawRoundRect(Color(0x33FFFFFF), Offset(pad, y - h / 2), Size(w, h), r)
                    // a place in the film on the line, and a stretch of it that lies on the line from one place to another
                    fun x(f: Float) = pad + w * if (turned) 1 - f else f
                    fun from(a: Float, b: Float) = if (turned) x(b) else x(a)
                    drawRoundRect(Color(0x40FFFFFF), Offset(from(0f, player.buffered), y - h / 2), Size(w * player.buffered, h), r)
                    drawRoundRect(Brush.horizontalGradient(if (turned) listOf(c.accent2, c.accent) else listOf(c.accent, c.accent2), pad, pad + w), Offset(from(0f, now), y - h / 2), Size(w * now, h), r)
                    if (whole > 0) {
                        state.chapters.drop(1).forEach { (_, at) -> drawRect(Color(0xFF0B0D13), Offset(x((at / whole).toFloat()) - 1.dp.toPx(), y - h / 2), Size(2.dp.toPx(), h)) }
                        state.loopA?.let { a -> val one = (a / whole).toFloat(); val two = state.loopB?.let { (it / whole).toFloat() } ?: one; drawRoundRect(Color.White.copy(alpha = 0.9f), Offset(from(one, two), y - h / 2 - 5.dp.toPx()), Size((w * (two - one)).coerceAtLeast(3.dp.toPx()), 2.5.dp.toPx()), r) }
                    }
                    val x = x(now)
                    drawCircle(Brush.radialGradient(listOf(c.accent2.copy(alpha = 0.45f), Color.Transparent), Offset(x, y), 20.dp.toPx()), 20.dp.toPx(), Offset(x, y))
                    drawCircle(Color.White, 7.dp.toPx() + 3.dp.toPx() * grow, Offset(x, y)); drawCircle(c.accent, 2.8.dp.toPx() + 1.dp.toPx() * grow, Offset(x, y))
                },
        )
        drag?.let { f -> if (preview.possible && whole > 40) Strip(preview.entry!!, f, state.aspect, Modifier.above(2.dp).padding(horizontal = 10.dp)) }
        drag?.let { f -> PreviewCard(preview, f * whole, state, Modifier.above(if (preview.possible && whole > 40) 18.dp else 4.dp).offset(x = ((width - 20.dp) * f + 10.dp - 84.dp).coerceIn(0.dp, (width - 168.dp).coerceAtLeast(0.dp)))) }
    }
}

/** Stands on top of the place it is written in, and takes no room there: nothing moves when it comes. */
private fun Modifier.above(gap: Dp) = layout { m, limits -> val p = m.measure(limits.copy(minHeight = 0, maxHeight = androidx.compose.ui.unit.Constraints.Infinity)); layout(p.width, 0) { p.place(0, -p.height - gap.roundToPx()) } }

/** The whole film as a strip, to look over while the finger searches. The same pictures as the scenes on the film's page. */
@Composable
private fun Strip(e: MediaEntry, at: Float, aspect: Float, modifier: Modifier) = Row(modifier.fillMaxWidth().clip(RoundedCornerShape(9.dp))) {
    for (i in 0 until 10) Box(Modifier.weight(1f).aspectRatio(aspect.coerceIn(0.9f, 1.8f)).background(Color(0xFF12161F))) {
        nava.player.ui.components.Picture(nava.player.media.Frame(e.uri, e.added, 0.03f + i * 0.096f), "scene:${e.uri}:$i", Modifier.fillMaxSize().graphicsLayer { alpha = if ((at * 10).toInt().coerceAtMost(9) == i) 1f else 0.5f })
    }
}

@Composable
fun PreviewCard(preview: Preview, at: Double, state: PlayerState, modifier: Modifier = Modifier) = Column(modifier.width(168.dp).clip(RoundedCornerShape(14.dp)).background(Over.solid).border(1.dp, Over.edge, RoundedCornerShape(14.dp)), horizontalAlignment = Alignment.CenterHorizontally) {
    val b = preview.picture
    if (preview.possible) Box(Modifier.fillMaxWidth().aspectRatio(state.aspect.coerceIn(1.2f, 2.4f)).background(Color.Black)) { if (b != null) Image(remember(b) { b.asImageBitmap() }, null, Modifier.fillMaxSize(), contentScale = ContentScale.Crop) }
    val chapter = state.chapters.lastOrNull { it.second <= at }?.first?.takeIf { it.isNotBlank() && state.chapters.size > 1 }
    if (chapter != null) Txt(chapter, Type.tiny, Over.dim, Modifier.padding(horizontal = 8.dp).padding(top = 5.dp), 1, raw = true)
    Txt(Fa.time(at), Type.title, Over.text, Modifier.padding(vertical = 4.dp))
}

@Composable
fun Times(state: PlayerState, position: State<Double>, modifier: Modifier = Modifier) {
    var left by remember { mutableStateOf(false) }
    val now by remember { derivedStateOf { Fa.time(position.value.toInt().toDouble()) } }
    val end by remember(state.duration, left) { derivedStateOf { if (left) "-" + Fa.time(((state.duration - position.value).coerceAtLeast(0.0) / state.speed).toInt().toDouble()) else Fa.time(state.duration) } }
    Row(modifier.fillMaxWidth(), Arrangement.SpaceBetween) { Txt(now, Type.label, Over.text); Txt(Fa.ltr(end), Type.label, Over.dim, Modifier.press(scale = 0.95f) { left = !left }) }
}

/** So many seconds back or on: the arrow turns with the interface, the number is the one from the settings, in its own digits. */
@Composable
fun SkipMark(forward: Boolean, step: Int, tint: Color, size: Dp) = Box(Modifier.size(size), Alignment.Center) {
    Ic(if (forward) R.drawable.ic_skip_forward else R.drawable.ic_skip_back, tint, size)
    val sp = with(androidx.compose.ui.platform.LocalDensity.current) { (size * 0.46f).toSp() }
    Txt(Fa.num(step), Type.title.copy(fontSize = sp, lineHeight = sp), tint, Modifier.align(Alignment.BottomCenter).offset(y = size * 0.03f), 1, androidx.compose.ui.text.style.TextAlign.Center)
}

@Composable
private fun SkipButton(forward: Boolean, step: Int, big: Dp, over: Boolean, onClick: () -> Unit) = Box(
    Modifier.press(label = if (forward) t("${Fa.num(step)} ثانیه جلو", "Forward $step seconds") else t("${Fa.num(step)} ثانیه عقب", "Back $step seconds"), scale = 0.88f, focus = CircleShape, onClick = onClick).size(big * 0.76f).clip(CircleShape), Alignment.Center,
) { SkipMark(forward, step, if (over) Over.text else Nava.c.text, big * 0.42f) }

/** Film, or channel: what the big buttons beside "play" do. In Persian what comes next stands on the left, as the film runs there. */
@Composable
fun Transport(player: PlayerController, state: PlayerState, step: Int, big: Dp, modifier: Modifier = Modifier, over: Boolean = true) {
    Row(modifier, Arrangement.spacedBy(big * 0.30f, Alignment.CenterHorizontally), Alignment.CenterVertically) {
        val many = state.queue.size > 1
        if (many) RoundButton(R.drawable.ic_previous, if (state.isLive) t("شبکهٔ قبلی", "Previous channel") else t("قبلی", "Previous"), size = big * 0.66f, glyph = big * 0.31f, over = over, plain = true) { player.previous() }
        if (!state.isLive || state.canRewind) SkipButton(false, step, big, over) { player.skip(-step.toDouble()) }
        PlayButton(state.paused, state.ended, big) { player.toggle() }
        if (!state.isLive || state.canRewind) SkipButton(true, step, big, over) { player.skip(step.toDouble()) }
        if (many) RoundButton(R.drawable.ic_next, if (state.isLive) t("شبکهٔ بعدی", "Next channel") else t("بعدی", "Next"), size = big * 0.66f, glyph = big * 0.31f, over = over, plain = true) { player.next() }
    }
}

/** The answer to a sliding finger: how bright, or how loud. */
@Composable
fun Level(icon: Int, value: Float, modifier: Modifier = Modifier, max: Float = 1f) = Column(modifier.width(52.dp).height(190.dp).overGlass(RoundedCornerShape(26.dp)).padding(vertical = 14.dp), Arrangement.spacedBy(10.dp), Alignment.CenterHorizontally) {
    val c = Nava.c
    Txt(Fa.num((value * 100).roundToInt()), Type.label, Over.text)
    Box(Modifier.weight(1f).width(6.dp).clip(CircleShape).background(Color(0x33FFFFFF)), Alignment.BottomCenter) { Spacer(Modifier.fillMaxWidth().fillMaxHeight((value / max).coerceIn(0f, 1f)).clip(CircleShape).background(Brush.verticalGradient(if (value > 1f) listOf(c.saffron, c.accent) else listOf(c.accent, c.accent2)))) }
    Ic(icon, Over.text, 20.dp)
}

/** Seconds skipped with two taps on the left (-1) or the right (1) of the picture, growing with every further tap. */
@Composable
fun SkipFlash(side: Int, forward: Boolean, step: Int, seconds: Int, at: Long, modifier: Modifier = Modifier) {
    val k = remember { Animatable(0f) }; LaunchedEffect(at) { k.snapTo(0f); k.animateTo(1f, tween(650)) }
    if (k.value >= 1f || seconds == 0) return
    Column(modifier.graphicsLayer { alpha = if (k.value < 0.6f) 1f else (1 - k.value) / 0.4f; translationX = side * 18.dp.toPx() * k.value }.background(Brush.radialGradient(listOf(Color(0x4DFFFFFF), Color.Transparent))).padding(34.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        SkipMark(forward, step, Color.White, 36.dp); Txt(Fa.ltr((if (forward) "+" else "−") + Fa.num(seconds)), Type.title, Color.White, shadow = true)
    }
}
