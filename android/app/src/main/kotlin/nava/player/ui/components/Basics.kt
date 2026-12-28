package nava.player.ui.components

import androidx.annotation.DrawableRes
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsFocusedAsState
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.RowScope
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Icon
import androidx.compose.material3.Text
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import nava.player.R
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.unit.LayoutDirection
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Over
import nava.player.ui.theme.Type

/** The interface runs from right to left. */
val rtl: Boolean @Composable get() = LocalLayoutDirection.current == LayoutDirection.Rtl

/** Text that always hangs from the side the interface starts on. [raw] is for names out of files, which bring their own direction. [fit] lets a heading grow smaller before it loses its end. */
@Suppress("ModifierParameter") // nearly every call gives text, style and colour in this order; a modifier is the rarer guest
@Composable
fun Txt(text: String, style: TextStyle = Type.body, color: Color = Nava.c.text, modifier: Modifier = Modifier, lines: Int = Int.MAX_VALUE, align: TextAlign? = null, raw: Boolean = false, shadow: Boolean = false, fit: Boolean = false) = Text(
    text, modifier, color, maxLines = lines, overflow = TextOverflow.Ellipsis, autoSize = if (fit) androidx.compose.foundation.text.TextAutoSize.StepBased(style.fontSize * 0.6f, style.fontSize, 0.5.sp) else null, textAlign = align ?: if (rtl) TextAlign.Right else TextAlign.Left,
    style = style.copy(textDirection = if (raw) TextDirection.Content else if (rtl) TextDirection.Rtl else TextDirection.Ltr, shadow = if (shadow) androidx.compose.ui.graphics.Shadow(Color(0x99000000), Offset(0f, 2f), 14f) else null),
)

@Suppress("ModifierParameter") // as in Txt: an icon is its picture, colour and size
@Composable
fun Ic(@DrawableRes id: Int, tint: Color = Nava.c.text, size: Dp = 22.dp, modifier: Modifier = Modifier, label: String? = null) =
    Icon(painterResource(id), label, modifier.size(size), tint)

/** Everything that can be pressed answers the finger: it gives way a little and springs back. */
@Composable
fun Modifier.press(enabled: Boolean = true, scale: Float = 0.96f, role: Role? = Role.Button, label: String? = null, focus: Shape = RoundedCornerShape(16.dp), onLong: (() -> Unit)? = null, onClick: () -> Unit): Modifier {
    val source = remember { MutableInteractionSource() }
    val pressed by source.collectIsPressedAsState(); val focused by source.collectIsFocusedAsState()
    val k by animateFloatAsState(if (pressed) scale else 1f, if (pressed) Motion.quick() else Motion.lively(), label = "press")
    val haptic = LocalHapticFeedback.current; val c = Nava.c
    return this.graphicsLayer { scaleX = k; scaleY = k }
        .then(if (focused) Modifier.border(2.dp, c.accent, focus) else Modifier)
        .then(if (label != null) Modifier.semantics { contentDescription = label } else Modifier)
        .combinedClickable(source, null, enabled, null, role, onLongClick = onLong?.let { { haptic.performHapticFeedback(HapticFeedbackType.LongPress); it() } }, onClick = onClick)
}

@Composable fun Modifier.glass(shape: Shape = RoundedCornerShape(Nava.c.radius)): Modifier = clip(shape).background(Nava.c.glass).border(1.dp, Nava.c.edge, shape)
@Composable fun Modifier.card(shape: Shape = RoundedCornerShape(Nava.c.radius)): Modifier = clip(shape).background(Nava.c.card).border(1.dp, Nava.c.edge, shape)
fun Modifier.overGlass(shape: Shape): Modifier = clip(shape).background(Over.glass).border(1.dp, Over.edge, shape)

/** The one main action of a view: the accent gradient, and its light on what lies under it. */
@Composable
fun MainButton(text: String, @DrawableRes icon: Int?, modifier: Modifier = Modifier, enabled: Boolean = true, onClick: () -> Unit) {
    val c = Nava.c; val shape = RoundedCornerShape(50)
    Row(
        modifier.graphicsLayer { alpha = if (enabled) 1f else 0.45f }.press(enabled, focus = shape, onClick = onClick)
            .drawBehind { drawCircleGlow(c.accent, 0.42f) }
            .clip(shape).background(c.gradient).border(1.dp, Brush.verticalGradient(listOf(Color(0x66FFFFFF), Color(0x00FFFFFF))), shape)
            .heightIn(min = 50.dp).padding(horizontal = 24.dp),
        Arrangement.spacedBy(10.dp, Alignment.CenterHorizontally), Alignment.CenterVertically,
    ) { if (icon != null) Ic(icon, c.onAccent, 20.dp); Txt(text, Type.title, c.onAccent, lines = 1, fit = true) }
}

/** The light a lit button throws on the glass below it. */
fun androidx.compose.ui.graphics.drawscope.DrawScope.drawCircleGlow(color: Color, alpha: Float) {
    val r = size.width * 0.56f; val at = Offset(size.width / 2, size.height * 0.92f)
    withTransform({ scale(1f, (size.height * 0.95f / r).coerceAtMost(1f), at) }) { drawCircle(Brush.radialGradient(0f to color.copy(alpha = alpha), 0.55f to color.copy(alpha = alpha * 0.32f), 1f to Color.Transparent, center = at, radius = r), r, at) }
}

@Composable
fun GlassButton(text: String, @DrawableRes icon: Int?, modifier: Modifier = Modifier, over: Boolean = false, enabled: Boolean = true, onClick: () -> Unit) {
    val shape = RoundedCornerShape(50)
    Row(
        modifier.graphicsLayer { alpha = if (enabled) 1f else 0.45f }.press(enabled, focus = shape, onClick = onClick).then(if (over) Modifier.clip(shape).background(Color(0x3DFFFFFF)).border(1.dp, Over.edge, shape) else Modifier.glass(shape)).heightIn(min = 50.dp).padding(horizontal = 20.dp),
        Arrangement.spacedBy(9.dp, Alignment.CenterHorizontally), Alignment.CenterVertically,
    ) { val tint = if (over) Over.text else Nava.c.text; if (icon != null) Ic(icon, tint, 19.dp); Txt(text, Type.item, tint, lines = 1) }
}

@Composable
fun RoundButton(@DrawableRes icon: Int, label: String, modifier: Modifier = Modifier, size: Dp = 46.dp, glyph: Dp = 21.dp, over: Boolean = false, on: Boolean = false, plain: Boolean = false, onLong: (() -> Unit)? = null, onClick: () -> Unit) {
    val c = Nava.c
    val tint = when { on -> if (over) c.accent else c.ink; over -> Over.text; else -> c.text }
    Box(
        modifier.press(label = label, scale = 0.88f, focus = CircleShape, onLong = onLong, onClick = onClick).size(size)
            .then(if (plain) Modifier.clip(CircleShape).then(if (on) Modifier.background(c.soft) else Modifier) else if (over) Modifier.overGlass(CircleShape) else Modifier.glass(CircleShape)),
        Alignment.Center,
    ) { Ic(icon, tint, glyph) }
}

@Composable
fun Chip(text: String, on: Boolean, modifier: Modifier = Modifier, @DrawableRes icon: Int? = null, over: Boolean = false, onLong: (() -> Unit)? = null, onClick: () -> Unit) {
    val c = Nava.c; val shape = RoundedCornerShape(50)
    val tint = if (on) (if (over) c.accent else c.ink) else if (over) Over.text else c.dim
    Row(
        modifier.press(role = Role.Tab, focus = shape, onLong = onLong, onClick = onClick).clip(shape).background(if (on) c.soft else if (over) Color(0x1FFFFFFF) else c.glass)
            .border(1.dp, if (on) androidx.compose.ui.graphics.SolidColor(tint.copy(alpha = 0.55f)) else if (over) Over.edge else c.edge, shape).heightIn(min = 40.dp).padding(horizontal = 15.dp),
        Arrangement.spacedBy(7.dp), Alignment.CenterVertically,
    ) { if (icon != null) Ic(icon, tint, 17.dp); Txt(text, Type.label, if (on) tint else if (over) Over.text else c.text, lines = 1) }
}

/** A page's own heading: large, on the page itself, with room for what the page can do. */
@Composable
fun PageHeader(title: String, line: String?, modifier: Modifier = Modifier, onBack: (() -> Unit)? = null, actions: @Composable RowScope.() -> Unit = {}) = Row(
    modifier.fillMaxWidth().padding(horizontal = 20.dp, vertical = 12.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically,
) {
    if (onBack != null) RoundButton(R.drawable.ic_back, nava.player.core.t("بازگشت", "Back"), onClick = onBack)
    Column(Modifier.weight(1f)) {
        Txt(title, if (onBack == null) Type.display else Type.headline, modifier = Modifier.semantics { heading() }, lines = 1, fit = true)
        if (line != null) Txt(line, Type.small, Nava.c.dim, lines = 1)
    }
    actions()
}

@Composable
fun Section(title: String, modifier: Modifier = Modifier, more: String? = null, onMore: () -> Unit = {}) = Row(modifier.fillMaxWidth().padding(start = 20.dp, end = 12.dp, top = 26.dp, bottom = 10.dp).heightIn(min = 32.dp), verticalAlignment = Alignment.CenterVertically) {
    Txt(title, Type.headline, modifier = Modifier.weight(1f).semantics { heading() })
    if (more != null) Row(Modifier.press(onClick = onMore).padding(horizontal = 8.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically) { Txt(more, Type.label, Nava.c.ink); Spacer(Modifier.width(2.dp)); Ic(R.drawable.ic_forward, Nava.c.ink, 15.dp) }
}

/** A page with nothing on it says what belongs there, and gives one way to begin. */
@Composable
fun Empty(title: String, line: String, modifier: Modifier = Modifier, action: String? = null, @DrawableRes icon: Int? = null, extra: @Composable () -> Unit = {}, onAction: () -> Unit = {}) = Column(
    modifier.fillMaxWidth().padding(horizontal = 36.dp, vertical = 30.dp), horizontalAlignment = Alignment.CenterHorizontally,
) {
    EchoMark(Modifier.size(124.dp)); Spacer(Modifier.height(22.dp))
    Txt(title, Type.headline, align = TextAlign.Center); Spacer(Modifier.height(6.dp))
    Txt(line, Type.body, Nava.c.dim, align = TextAlign.Center)
    if (action != null) { Spacer(Modifier.height(22.dp)); MainButton(action, icon, onClick = onAction) }
    extra()
}

@Composable
fun ProgressLine(progress: Float, modifier: Modifier = Modifier, over: Boolean = true, height: Dp = 4.dp) {
    val c = Nava.c; val track = if (over) Color(0x4DFFFFFF) else c.stroke
    Spacer(modifier.fillMaxWidth().height(height).clip(CircleShape).drawBehind {
        drawRect(track); val w = size.width * progress.coerceIn(0f, 1f); val rtl = layoutDirection == androidx.compose.ui.unit.LayoutDirection.Rtl
        drawRoundRect(Brush.horizontalGradient(if (rtl) listOf(c.accent2, c.accent) else listOf(c.accent, c.accent2), if (rtl) size.width - w else 0f, if (rtl) size.width else w.coerceAtLeast(1f)), Offset(if (rtl) size.width - w else 0f, 0f), androidx.compose.ui.geometry.Size(w, size.height), androidx.compose.ui.geometry.CornerRadius(size.height / 2))
    })
}

val PageInsets = PaddingValues(horizontal = 20.dp)
