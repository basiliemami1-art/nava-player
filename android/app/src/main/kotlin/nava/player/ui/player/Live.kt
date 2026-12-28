package nava.player.ui.player

import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.RepeatMode
import androidx.compose.animation.core.animateFloat
import androidx.compose.animation.core.infiniteRepeatable
import androidx.compose.animation.core.rememberInfiniteTransition
import androidx.compose.animation.core.tween
import androidx.compose.animation.expandVertically
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.shrinkVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.horizontalDrag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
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
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.semantics.ProgressBarRangeInfo
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.unit.dp
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.live.Quality
import nava.player.media.Kind
import nava.player.media.MediaEntry
import nava.player.ui.tv.clock
import androidx.compose.runtime.collectAsState
import nava.player.playback.Decoders
import nava.player.playback.PlayerController
import nava.player.playback.PlayerState
import nava.player.ui.AppUi
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Group
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.NavaWave
import nava.player.ui.components.Txt
import nava.player.ui.components.press
import nava.player.ui.components.rtl
import nava.player.ui.settings.Choice
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Over
import nava.player.ui.theme.Type

val LiveRed = Color(0xFFD92B4B)

fun shown(q: Quality): String = Fa.ltr(if (q.label == "4K") "4K" else Fa.digits(q.label))
/** The size of the picture that is on the screen now, whatever was asked for. */
fun actual(s: PlayerState): String = s.showing?.takeIf { it.height > 0 }?.let(::shown) ?: when { s.height <= 0 -> ""; s.height >= 2000 -> "4K"; else -> Fa.ltr(Fa.num(s.height) + "p") }
private fun codec(c: String): String = when { Regex("(?i)hvc|hev").containsMatchIn(c) -> "H.265"; "av01" in c -> "AV1"; Regex("(?i)vp0?9").containsMatchIn(c) -> "VP9"; "avc" in c -> "H.264"; else -> "" }

/** What stands under the name of what plays: for a channel the programme of the moment, when a guide knows it. */
@Composable
fun underName(app: AppUi, e: MediaEntry): String {
    if (e.kind != Kind.Channel) return e.subtitle
    val state by app.graph.television.state.collectAsState(); val time = clock()
    return remember(state.guide, e.uri, time) { app.graph.television.now(e.uri, time) }?.let { Fa.own(it.title) + Fa.SEP + t("تا ", "until ") + Fa.clock(it.to) } ?: e.subtitle
}

/** Red while the newest picture is shown. Behind it: how far, and a touch leads back to now. */
@Composable
fun LiveBadge(player: PlayerController, state: PlayerState) {
    val late = state.late
    val beat = if (LocalMotion.current && !late && !state.paused) rememberInfiniteTransition(label = "live").animateFloat(1f, 0.35f, infiniteRepeatable(tween(900), RepeatMode.Reverse), label = "beat") else null
    Row(
        Modifier.then(if (late) Modifier.press(label = t("رفتن به پخش زنده", "Go to live"), scale = 0.94f) { player.live.place(0.0) } else Modifier).clip(CircleShape).background(if (late) Color(0x59FFFFFF) else LiveRed.copy(alpha = 0.92f)).heightIn(min = if (late) 34.dp else 26.dp).padding(horizontal = 11.dp),
        Arrangement.spacedBy(6.dp), Alignment.CenterVertically,
    ) {
        Spacer(Modifier.size(7.dp).graphicsLayer { alpha = beat?.value ?: 1f }.clip(CircleShape).background(Color.White))
        Txt(if (late) t("برو به زنده", "Go live") else t("زنده", "Live"), Type.tiny, Color.White, lines = 1)
        actual(state).takeIf { it.isNotEmpty() && !late }?.let { Txt(it, Type.tiny, Color.White.copy(alpha = 0.85f), lines = 1) }
    }
}

/** What the viewer has to know about the line: it broke, or it cannot carry the quality that was asked for. */
@Composable
fun LiveNotice(player: PlayerController, state: PlayerState, modifier: Modifier) {
    val broken = state.reconnecting > 0 || state.waiting && (state.buffering || state.loading); val strained = state.strained && !broken
    AnimatedVisibility((broken || strained) && state.error == null, modifier, enter = fadeIn() + expandVertically(), exit = fadeOut() + shrinkVertically()) {
        Row(Modifier.padding(horizontal = 16.dp).widthIn(max = 460.dp).clip(RoundedCornerShape(24.dp)).background(Color(0xE60B0D13)).padding(start = 16.dp, end = if (strained) 8.dp else 18.dp, top = 8.dp, bottom = 8.dp).heightIn(min = 34.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            if (broken) NavaWave(Modifier.size(22.dp, 16.dp), 4) else Ic(R.drawable.ic_signal, Nava.c.saffron, 20.dp)
            Txt(
                if (broken) t("ارتباط قطع شد؛ دوباره وصل می‌شوم", "The connection was lost. Reconnecting") + if (state.reconnecting > 1) t("، تلاش ${Fa.num(state.reconnecting)}", ", try ${state.reconnecting}") else ""
                else t("اینترنت برای ${state.wanted?.let(::shown) ?: "این کیفیت"} کافی نیست.", "The internet is too slow for ${state.wanted?.let(::shown) ?: "this quality"}."),
                Type.small, Over.text, Modifier.weight(1f, false),
            )
            if (strained) GlassButton(t("خودکار", "Use Auto"), null, over = true) { player.live.choose("auto", false) }
        }
    }
}

/** The hours a station keeps, with now at the end of the line. */
@Composable
fun LiveBar(player: PlayerController, state: PlayerState, modifier: Modifier = Modifier, onHold: (Boolean) -> Unit = {}) {
    val c = Nava.c; val turned = rtl; var drag by remember { mutableStateOf<Float?>(null) }; val window by rememberUpdatedState(state.window); val at = drag ?: (1 - state.behind / state.window.coerceAtLeast(1.0)).toFloat().coerceIn(0f, 1f)
    val behind = (1 - at) * state.window
    Column(modifier.fillMaxWidth()) {
        Spacer(Modifier.fillMaxWidth().height(36.dp)
            .semantics { contentDescription = t("زمان پخش زنده", "Position in the live stream"); stateDescription = Fa.time(behind); progressBarRangeInfo = ProgressBarRangeInfo(at, 0f..1f); setProgress { player.live.place((1 - it) * window); true } }
            .pointerInput(turned) {
                val pad = 10.dp.toPx(); fun place(x: Float) = ((x - pad) / (size.width - 2 * pad)).coerceIn(0f, 1f).let { if (turned) 1 - it else it }
                awaitEachGesture { val d = awaitFirstDown(); d.consume(); drag = place(d.position.x); onHold(true); horizontalDrag(d.id) { it.consume(); drag = place(it.position.x) }; player.live.place((1 - drag!!) * window); drag = null; onHold(false) }
            }
            .drawBehind {
                val pad = 10.dp.toPx(); val h = 4.5.dp.toPx(); val y = size.height / 2; val w = size.width - 2 * pad; val r = CornerRadius(h / 2); val x = pad + w * if (turned) 1 - at else at
                drawRoundRect(Color(0x33FFFFFF), Offset(pad, y - h / 2), Size(w, h), r)
                drawRoundRect(Brush.horizontalGradient(if (turned) listOf(LiveRed, c.accent) else listOf(c.accent, LiveRed), pad, pad + w), Offset(if (turned) x else pad, y - h / 2), Size(w * at, h), r)
                drawCircle(Color.White, 7.dp.toPx(), Offset(x, y)); drawCircle(LiveRed, 2.8.dp.toPx(), Offset(x, y))
            })
        Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp), Arrangement.SpaceBetween) {
            Txt(if (behind < 20 && !state.late) t("زنده", "Live") else Fa.ltr("-" + Fa.time(behind)), Type.label, Over.text)
            Txt(t("${Fa.time(state.window)} گذشته", "Last ${Fa.time(state.window)}"), Type.label, Over.dim)
        }
    }
}

/** Every quality the station really has, and what is on the screen now, which may differ from what was chosen. */
@Composable
fun QualityPanel(app: AppUi, state: PlayerState) {
    val live = app.graph.player.live; val all = state.qualities; val station = state.entry?.kind == Kind.Channel; var everywhere by remember(state.entry?.uri) { mutableStateOf(false) }
    val highest = all.firstOrNull(Decoders::plays) ?: all.firstOrNull(); val coming = state.wanted != null && state.sending != null && state.wanted != state.sending
    Group(t("در حال پخش", "Playing now")) {
        val facts = buildList {
            state.sending?.takeIf { it.bitrate > 0 }?.let { add(Fa.ltr(it.rate)) }
            if (state.fps in 1.0..240.0) add(t("${Fa.num(state.fps, 0)} فریم", "${Fa.num(state.fps, 0)} fps"))
            if (state.lineRate > 0 && all.size > 1) add(t("سرعت اینترنت: ", "Internet: ") + Quality(0, 0, 0, state.lineRate).rate)
        }
        Line(actual(state).ifEmpty { t("در حال دریافت", "Loading") }, line = when {
            coming -> t("${shown(state.wanted!!)} در راه است و بی‌وقفه جایگزین می‌شود.", "${shown(state.wanted)} is on its way and takes over without a pause.")
            facts.isNotEmpty() -> facts.joinToString(Fa.SEP)
            else -> null
        }, icon = R.drawable.ic_signal)
    }
    if (all.size < 2) {
        Group(null) { Line(t("فقط یک کیفیت", "One quality only"), line = if (station) t("این شبکه پخش خود را فقط با همین کیفیت می‌فرستد.", "This station sends its programme in this quality only.") else t("این لینک فقط همین کیفیت را دارد.", "This link has only this quality.")) }
        return
    }
    fun pick(key: String) = live.choose(key, everywhere)
    Group(t("کیفیت", "Quality")) {
        Line(t("خودکار", "Auto"), line = t("با سرعت اینترنت بالا و پایین می‌رود تا پخش قطع نشود.", "Follows the speed of the internet, so playback does not stop."), chosen = state.choice == "auto") { pick("auto") }
        Line(t("بالاترین", "Highest"), line = highest?.let { t("همیشه ${shown(it)}؛ بی‌خبر کم نمی‌شود.", "Always ${shown(it)}. It is never lowered without telling you.") }, chosen = state.choice == "high") { pick("high") }
        val twice = all.groupingBy { it.label }.eachCount()
        all.forEach { q ->
            val able = Decoders.plays(q)
            val line = listOfNotNull(q.rate.takeIf { q.bitrate > 0 && q.height > 0 }?.let(Fa::ltr), q.fps.takeIf { it > 1 }?.let { t("${Fa.num(it, 0)} فریم", "${Fa.num(it, 0)} fps") }, codec(q.codecs).takeIf { it.isNotEmpty() }?.let(Fa::ltr)).joinToString(Fa.SEP)
            val key = if ((twice[q.label] ?: 1) > 1 && all.first { it.key == q.key } != q) return@forEach else q.key
            Line(shown(q), line = if (able) line.ifEmpty { null } else t("برای رمزگشای این گوشی سنگین است.", "Too much for this phone's decoder."), chosen = state.choice == key) { pick(key) }
        }
    }
    // said before it is felt: only the streams Nava carries itself change without a stop
    if (live.alone) Txt(t("این منبع را موتور پخش خودش می‌خواند؛ تعویض کیفیت آن مکث کوتاهی دارد.", "The engine reads this source by itself, so changing its quality takes a short pause."), Type.small, Nava.c.dim, Modifier.padding(horizontal = 24.dp, vertical = 4.dp))
    Group(null) { Choice(t("این انتخاب برای", "Use this choice for"), listOf(false to if (station) t("همین شبکه", "This channel") else t("همین لینک", "This link"), true to t("همهٔ پخش‌ها", "Every stream")), everywhere) { everywhere = it; live.choose(state.choice, it) } }
}
