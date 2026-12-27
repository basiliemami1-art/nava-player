package nava.player.ui.player

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.Text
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
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shadow
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.text.TextLayoutResult
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import nava.player.core.Languages
import nava.player.core.Settings
import nava.player.core.t
import nava.player.subs.GoogleTranslate
import nava.player.subs.SubtitleParser
import nava.player.subs.SubtitleSession
import nava.player.ui.components.NavaWave
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Txt
import nava.player.ui.components.overGlass
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Over
import nava.player.ui.theme.Type
import nava.player.ui.theme.Vazirmatn

/** The lines of now: the translation large, the film's own words under it. A word of the original can be tapped. */
@Composable
fun SubtitleLayer(subs: SubtitleSession, position: State<Double>, s: Settings, delay: Float, modifier: Modifier = Modifier, onWord: ((String) -> Unit)? = null) {
    if (subs.mode != SubtitleSession.Mode.Cues && subs.mode != SubtitleSession.Mode.Live) return
    val shift by rememberUpdatedState(delay)
    val at by remember(subs.cues) { derivedStateOf { SubtitleParser.indexAt(subs.cues, position.value - shift) } }
    val original = if (subs.mode == SubtitleSession.Mode.Live) subs.liveText else subs.cues.getOrNull(at)?.text ?: ""
    if (original.isEmpty()) return
    val translated = if (!s.translate || subs.needsNone) null else if (subs.mode == SubtitleSession.Mode.Live) subs.liveTranslation.ifEmpty { null } else subs.translated[at]
    BoxWithConstraints(modifier.fillMaxWidth()) { SubtitleText(original, translated, s, basis(maxWidth, maxHeight), onWord = onWord) }
}

private fun basis(width: Dp, height: Dp): Dp = (if (height.value.isFinite() && height < 2000.dp) minOf(height * 0.062f, width * 0.05f) else width * 0.05f).coerceIn(14.5.dp, 34.dp)

@Composable
fun SubtitleText(original: String, translated: String?, s: Settings, base: Dp, modifier: Modifier = Modifier, onWord: ((String) -> Unit)? = null) {
    val shape = RoundedCornerShape(12.dp)
    Column(
        modifier.fillMaxWidth().padding(horizontal = 20.dp), horizontalAlignment = Alignment.CenterHorizontally,
    ) {
        Column(Modifier.clip(shape).background(Color.Black.copy(alpha = s.subBackground * 0.9f)).padding(horizontal = 14.dp, vertical = 6.dp), horizontalAlignment = Alignment.CenterHorizontally) {
            Outlined(translated ?: original, base * s.subScale, Color(s.subColor), onWord = if (translated == null) onWord else null)
            if (translated != null && s.showOriginal) Outlined(original, base * s.subScale * 0.70f, Color(0xE6D7E3FF), FontWeight.Medium, onWord)
        }
    }
}

@Composable
private fun Outlined(text: String, size: Dp, color: Color, weight: FontWeight = FontWeight.Bold, onWord: ((String) -> Unit)? = null) {
    var layout by remember { mutableStateOf<TextLayoutResult?>(null) }; val word by rememberUpdatedState(onWord)
    val sp = with(LocalDensity.current) { size.toSp() }; val stroke = with(LocalDensity.current) { (size * 0.13f).toPx() }
    val style = TextStyle(fontFamily = Vazirmatn, fontSize = sp, fontWeight = weight, lineHeight = 1.5.em, textAlign = TextAlign.Center, textDirection = TextDirection.Content)
    Box {
        Text(text, style = style.copy(color = Color(0xD9000000), drawStyle = Stroke(stroke, join = StrokeJoin.Round), shadow = Shadow(Color(0xB3000000), Offset(0f, 2f), 8f)))
        Text(text, Modifier.then(if (onWord == null) Modifier else Modifier.pointerInput(text) {
            detectTapGestures { p ->
                val l = layout ?: return@detectTapGestures; val near = l.getOffsetForPosition(p).coerceIn(0, (text.length - 1).coerceAtLeast(0))
                // between two words the finger means the one before
                val at = if (text[near].isLetterOrDigit() || near == 0) near else near - 1; val r = l.getWordBoundary(at)
                text.substring(r.start, r.end).trim { !it.isLetterOrDigit() }.takeIf { w -> w.any { it.isLetter() } }?.let { word?.invoke(it) }
            }
        }), style = style.copy(color = color), onTextLayout = { layout = it })
    }
}

/** A tapped word with what it means here. */
@Composable
fun WordCard(word: String, s: Settings, modifier: Modifier = Modifier, onClose: () -> Unit) {
    var found by remember(word) { mutableStateOf<GoogleTranslate.Word?>(null) }; var failed by remember(word) { mutableStateOf(false) }
    val target = Languages.target(s)
    LaunchedEffect(word) { runCatching { GoogleTranslate.look(word, target) }.onSuccess { found = it }.onFailure { failed = true } }
    Column(modifier.widthIn(max = 380.dp).fillMaxWidth().overGlass(RoundedCornerShape(24.dp)).background(Color(0xF20B0F1A)).padding(start = 20.dp, end = 10.dp, top = 10.dp, bottom = 18.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) { Txt(word, Type.headline, Over.text, raw = true, modifier = Modifier.fillMaxWidth()); found?.sound?.takeIf { it.isNotEmpty() }?.let { Txt(it, Type.small, Over.dim, raw = true, modifier = Modifier.fillMaxWidth()) } }
            RoundButton(nava.player.R.drawable.ic_close, t("بستن", "Close"), size = 42.dp, glyph = 18.dp, over = true, plain = true, onClick = onClose)
        }
        val f = found
        when {
            failed -> Txt(t("معنی پیدا نشد؛ اینترنت را بررسی کنید.", "No meaning found. Check the internet."), Type.body, Over.dim)
            f == null -> NavaWave(Modifier.padding(vertical = 14.dp).size(48.dp, 24.dp))
            else -> {
                Txt(f.main, Type.display, Nava.c.accent, Modifier.fillMaxWidth().padding(top = 4.dp, end = 10.dp), raw = true)
                f.groups.take(3).forEach { (kind, words) -> Column(Modifier.padding(top = 10.dp, end = 10.dp)) { Txt(part(kind), Type.tiny, Over.dim); Txt(words.joinToString(t("، ", ", ")), Type.body, Over.text, lines = 2, raw = true, modifier = Modifier.fillMaxWidth()) } }
            }
        }
    }
}

private fun part(p: String) = when (p) {
    "noun" -> t("اسم", "noun"); "verb" -> t("فعل", "verb"); "adjective" -> t("صفت", "adjective"); "adverb" -> t("قید", "adverb"); "pronoun" -> t("ضمیر", "pronoun"); "preposition" -> t("حرف اضافه", "preposition")
    "conjunction" -> t("حرف ربط", "conjunction"); "interjection" -> t("صوت", "interjection"); else -> p
}

/** How subtitles will look, on a small scene, while they are being set. */
@Composable
fun SubtitleSample(s: Settings, modifier: Modifier = Modifier) {
    val shape = RoundedCornerShape(Nava.c.radiusLarge)
    Box(modifier.fillMaxWidth().aspectRatio(1.95f).clip(shape).background(Brush.linearGradient(listOf(Color(0xFF16324F), Color(0xFF3C5E78), Color(0xFFC98F62), Color(0xFF2A2333)))).border(1.dp, Nava.c.edge, shape), Alignment.BottomCenter) {
        BoxWithConstraints { SubtitleText(if (Languages.target(s).code == "en") "ما هنوز به خانه نرسیده‌ایم." else "We are not home yet.", if (s.translate || true) (if (Languages.target(s).code == "fa") "هنوز به خانه نرسیده‌ایم." else if (Languages.target(s).code == "en") "We are not home yet." else null) else null, s, 18.dp, Modifier.padding(bottom = (maxWidth / 1.95f * s.subBottom) + 6.dp)) }
    }
}
