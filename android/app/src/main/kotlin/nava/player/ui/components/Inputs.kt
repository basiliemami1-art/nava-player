package nava.player.ui.components

import androidx.annotation.DrawableRes
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.horizontalDrag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ModalBottomSheet
import androidx.compose.material3.rememberModalBottomSheetState
import androidx.compose.foundation.relocation.BringIntoViewRequester
import androidx.compose.foundation.relocation.bringIntoViewRequester
import androidx.compose.ui.geometry.Rect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberUpdatedState
import androidx.compose.runtime.setValue
import androidx.compose.ui.AbsoluteAlignment
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.progressBarRangeInfo
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.setProgress
import androidx.compose.ui.semantics.stateDescription
import androidx.compose.ui.semantics.toggleableState
import androidx.compose.ui.state.ToggleableState
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.VisualTransformation
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import nava.player.R
import nava.player.core.t
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

/** A slider in the accent gradient. It grows from the side the interface starts on. */
@Composable
fun Slide(value: Float, onChange: (Float) -> Unit, modifier: Modifier = Modifier, range: ClosedFloatingPointRange<Float> = 0f..1f, label: String = "", shown: String = "", mark: Float? = null, over: Boolean = false, onDone: () -> Unit = {}) {
    val c = Nava.c; val rtl = LocalLayoutDirection.current == LayoutDirection.Rtl
    val now = ((value - range.start) / (range.endInclusive - range.start)).coerceIn(0f, 1f)
    val change by rememberUpdatedState(onChange); val done by rememberUpdatedState(onDone)
    var held by remember { mutableStateOf(false) }
    val grow by animateFloatAsState(if (held) 1f else 0f, Motion.quick(), label = "held")
    val track = if (over) Color(0x40FFFFFF) else c.skin.bg4
    Box(
        modifier.fillMaxWidth().height(40.dp)
            .semantics { contentDescription = label; stateDescription = shown; progressBarRangeInfo = androidx.compose.ui.semantics.ProgressBarRangeInfo(value, range); setProgress { change(it.coerceIn(range)); done(); true } }
            .pointerInput(range, rtl) {
                fun at(x: Float): Float { val pad = 11.dp.toPx(); val f = ((x - pad) / (size.width - 2 * pad)).coerceIn(0f, 1f); return range.start + (if (rtl) 1 - f else f) * (range.endInclusive - range.start) }
                awaitEachGesture {
                    val d = awaitFirstDown(); d.consume(); held = true; change(at(d.position.x))
                    horizontalDrag(d.id) { it.consume(); change(at(it.position.x)) }
                    held = false; done()
                }
            }
            .drawBehind {
                val pad = 11.dp.toPx(); val h = (5.dp.toPx() + 2.dp.toPx() * grow); val y = size.height / 2; val w = size.width - 2 * pad
                fun x(f: Float) = pad + (if (rtl) 1 - f else f) * w
                drawRoundRect(track, Offset(pad, y - h / 2), Size(w, h), CornerRadius(h / 2))
                val from = x(mark ?: 0f); val to = x(now)
                drawRoundRect(Brush.horizontalGradient(if (rtl) listOf(c.accent2, c.accent) else listOf(c.accent, c.accent2), pad, pad + w), Offset(minOf(from, to), y - h / 2), Size(kotlin.math.abs(to - from), h), CornerRadius(h / 2))
                if (mark != null) drawCircle(track, 3.dp.toPx(), Offset(from, y))
                drawCircle(Brush.radialGradient(listOf(c.accent.copy(alpha = 0.35f * (0.4f + grow)), Color.Transparent), Offset(to, y), 22.dp.toPx()), 22.dp.toPx(), Offset(to, y))
                drawCircle(Color.White, (9.dp.toPx() + 2.dp.toPx() * grow), Offset(to, y))
                drawCircle(c.accent, 3.5.dp.toPx(), Offset(to, y))
            },
    )
}

@Composable
fun Toggle(on: Boolean, modifier: Modifier = Modifier) {
    val c = Nava.c; val k by animateFloatAsState(if (on) 1f else 0f, Motion.quick(), label = "switch"); val rtl = LocalLayoutDirection.current == LayoutDirection.Rtl
    Box(modifier.size(46.dp, 28.dp).clip(CircleShape).drawBehind {
        drawRect(c.skin.bg4); drawRect(c.gradientH, alpha = k)
        val r = 10.dp.toPx() + 1.dp.toPx() * k; val inset = 14.dp.toPx(); val x = inset + (size.width - 2 * inset) * if (rtl) 1 - k else k
        drawCircle(if (on) Color.White else c.dim, r, Offset(x, size.height / 2))
    })
}

/** One line of settings or of a sheet. */
@Composable
fun Line(
    title: String, modifier: Modifier = Modifier, line: String? = null, @DrawableRes icon: Int? = null, value: String? = null, on: Boolean? = null, chosen: Boolean = false, danger: Boolean = false, raw: Boolean = false,
    onLong: (() -> Unit)? = null, trailing: (@Composable () -> Unit)? = null, onClick: (() -> Unit)? = null,
) {
    val c = Nava.c; val tint = if (danger) c.danger else if (chosen) c.ink else c.text
    Row(
        modifier.fillMaxWidth()
            .then(if (onClick != null) Modifier.press(scale = 0.985f, role = if (on != null) Role.Switch else Role.Button, onLong = onLong, onClick = onClick) else Modifier)
            .then(if (on != null) Modifier.semantics { toggleableState = if (on) ToggleableState.On else ToggleableState.Off } else Modifier)
            .heightIn(min = 58.dp).padding(horizontal = 16.dp, vertical = 9.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically,
    ) {
        if (icon != null) Box(Modifier.size(38.dp).clip(RoundedCornerShape(12.dp)).background(if (danger) c.danger.copy(alpha = 0.14f) else c.soft), Alignment.Center) { Ic(icon, if (danger) c.danger else c.ink, 20.dp) }
        Column(Modifier.weight(1f)) {
            Txt(title, Type.item, tint, lines = 2, raw = raw, modifier = Modifier.fillMaxWidth())
            if (!line.isNullOrEmpty()) Txt(line, Type.small, c.dim, modifier = Modifier.fillMaxWidth())
        }
        if (value != null) Txt(value, Type.label, c.ink, lines = 1, modifier = Modifier.widthIn(max = 150.dp))
        if (on != null) Toggle(on)
        if (chosen) Ic(R.drawable.ic_check, c.ink, 20.dp)
        trailing?.invoke()
    }
}

/** Lines that belong together, on one pane. */
@Composable
fun Group(title: String?, modifier: Modifier = Modifier, content: @Composable ColumnScope.() -> Unit) = Column(modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 7.dp)) {
    if (title != null) Txt(title, Type.label, Nava.c.dim, Modifier.padding(start = 6.dp, end = 6.dp, bottom = 8.dp, top = 8.dp))
    Column(Modifier.fillMaxWidth().card(RoundedCornerShape(Nava.c.radiusLarge)).padding(vertical = 5.dp), content = content)
}

@Composable
fun Field(value: String, onValue: (String) -> Unit, hint: String, modifier: Modifier = Modifier, @DrawableRes icon: Int? = null, secret: Boolean = false, latin: Boolean = false, action: ImeAction = ImeAction.Done, onAction: () -> Unit = {}, trailing: @Composable () -> Unit = {}) {
    val c = Nava.c; val shape = RoundedCornerShape(50); var focused by remember { mutableStateOf(false) }
    // when the keyboard comes, the page moves until the button under the field can be seen too
    val sight = remember { BringIntoViewRequester() }; val keyboard = WindowInsets.ime.getBottom(LocalDensity.current); val room = with(LocalDensity.current) { 122.dp.toPx() }
    LaunchedEffect(focused, keyboard) { if (focused && keyboard > 0) sight.bringIntoView(Rect(0f, 0f, 1f, room)) }
    BasicTextField(
        value, onValue, modifier.bringIntoViewRequester(sight).fillMaxWidth().semantics { contentDescription = hint }.onFocusChanged { focused = it.isFocused }, singleLine = true, cursorBrush = SolidColor(c.accent),
        // an address is written from the left in either interface, with its beginning at the left edge
        textStyle = Type.body.copy(color = c.text, textDirection = if (latin) TextDirection.Ltr else TextDirection.Content, textAlign = if (latin) TextAlign.Left else TextAlign.Start),
        keyboardOptions = KeyboardOptions(imeAction = action, keyboardType = if (secret) KeyboardType.Password else if (latin) KeyboardType.Uri else KeyboardType.Text, autoCorrectEnabled = false),
        keyboardActions = KeyboardActions { onAction(); defaultKeyboardAction(action) }, visualTransformation = if (secret) PasswordVisualTransformation() else VisualTransformation.None,
        decorationBox = { field ->
            Row(Modifier.clip(shape).background(c.glass).border(1.dp, if (focused) SolidColor(c.accent) else c.edge, shape).heightIn(min = 50.dp).padding(start = 18.dp, end = 6.dp), Arrangement.spacedBy(11.dp), Alignment.CenterVertically) {
                if (icon != null) Ic(icon, c.dim, 19.dp)
                Box(Modifier.weight(1f), if (latin) AbsoluteAlignment.CenterLeft else Alignment.CenterStart, propagateMinConstraints = true) { if (value.isEmpty()) Txt(if (hint.startsWith("http")) nava.player.core.Fa.ltr(hint) else hint, Type.body, c.dim, lines = 1, align = if (hint.startsWith("http")) TextAlign.Left else null); field() }
                if (value.isNotEmpty()) RoundButton(R.drawable.ic_close, t("پاک کردن", "Clear"), size = 40.dp, glyph = 16.dp, plain = true) { onValue("") }
                trailing()
            }
        },
    )
}

/** A pane that rises from the bottom, for a choice that belongs to what is on the page. */
@Composable
fun Sheet(onClose: () -> Unit, title: String? = null, line: String? = null, scroll: Boolean = true, content: @Composable ColumnScope.() -> Unit) {
    val c = Nava.c; val dir = LocalLayoutDirection.current
    // as high as the page under the status bar, no higher; above the keyboard while one is open
    val most = with(LocalDensity.current) { (LocalWindowInfo.current.containerSize.height - WindowInsets.statusBars.getTop(this)).toDp() }
    // a phone on its side with its keyboard open has room for the form and little else
    val short = most < 480.dp && WindowInsets.ime.getBottom(LocalDensity.current) > 0
    ModalBottomSheet(
        onClose, sheetState = rememberModalBottomSheetState(skipPartiallyExpanded = true), containerColor = Color.Transparent, contentColor = c.text, dragHandle = null, shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp), tonalElevation = 0.dp,
        scrimColor = Color(0x99000000), contentWindowInsets = { WindowInsets(0) },
    ) {
        CompositionLocalProvider(LocalLayoutDirection provides dir) {
            val shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp)
            Column(Modifier.fillMaxWidth().heightIn(max = most).clip(shape).background(c.solid).background(Brush.verticalGradient(listOf(c.accent2.copy(alpha = 0.10f), Color.Transparent), endY = 600f)).border(1.dp, c.edge, shape).windowInsetsPadding(WindowInsets.ime.union(WindowInsets.navigationBars))) {
                Spacer(Modifier.align(Alignment.CenterHorizontally).padding(top = 10.dp, bottom = 6.dp).size(38.dp, 4.dp).clip(CircleShape).background(c.dim.copy(alpha = 0.5f)))
                if (title != null && !short) Column(Modifier.padding(horizontal = 22.dp, vertical = 8.dp)) { Txt(title, Type.headline, raw = true, lines = 2, modifier = Modifier.fillMaxWidth()); if (!line.isNullOrEmpty()) Txt(line, Type.small, c.dim, raw = true, lines = 3, modifier = Modifier.fillMaxWidth()) }
                Column(Modifier.fillMaxWidth().then(if (scroll) Modifier.weight(1f, false).verticalScroll(rememberScrollState()) else Modifier).padding(bottom = 14.dp), content = content)
            }
        }
    }
}
