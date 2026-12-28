package nava.player.ui.components

import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import android.graphics.Bitmap
import android.graphics.BitmapShader
import android.graphics.RenderEffect
import android.graphics.RuntimeShader
import android.graphics.Shader
import android.os.Build
import androidx.annotation.RequiresApi
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.remember
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.asComposeRenderEffect
import androidx.compose.ui.graphics.drawscope.clipRect
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.dp
import nava.player.media.Palette
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

/**
 * Below [from] the picture comes apart into the panes of the window: first single stars and crosses of coloured glass, then the
 * last of them, then the dark. The same pattern, from the same light, as the room behind the page.
 */
/** Whether the ways through the app stand at the side of the page instead of under it. */
val LocalRail = androidx.compose.runtime.staticCompositionLocalOf { false }

private const val PANES = """
uniform shader content; uniform shader light;
uniform float2 size; uniform float cell; uniform float from; uniform float to; uniform float paper;
half4 main(float2 p) {
    half4 photo = content.eval(p);
    if (p.y < from * size.y - cell) return photo;
    float2 w = (p - float2(size.x * 0.5, 0.0)) / cell; float2 i = floor(w + 0.5); float2 a = abs(w - i);
    float d = min(max(a.x, a.y), (a.x + a.y) * 0.70711) - 0.35355;
    float2 c = d < 0.0 ? i : floor(w) + 0.5; float2 q = w - c;
    float own = fract(abs(sin(dot(c, float2(12.9898, 78.233))) * 43758.547));
    float2 at = (c * cell + float2(size.x * 0.5, 0.0)) / size;
    float t = (at.y - from) / (to - from);
    float turned = smoothstep(own * 0.50, own * 0.50 + 0.12, t);
    float gone = smoothstep(0.26 + own * 0.46, 0.60 + own * 0.46, t);
    half3 glass = light.eval(clamp(at, 0.02, 0.98) * 12.0).rgb;
    float bevel = clamp(-(q.x + q.y) * 0.9, -0.5, 0.5);
    // light comes through it, so it is brighter than the picture was, and brightest where the pane is cut
    glass = mix(photo.rgb, glass, 0.70); glass = glass * half(0.86 + 0.62 * own + 0.55 * bevel) + half(0.030 + 0.05 * own);
    float rim = 1.0 - smoothstep(0.030, 0.062, abs(d)); glass += half3(0.10, 0.11, 0.13) * half(rim * (0.35 + max(bevel, 0.0) * 1.8));
    glass = mix(glass, half3(1.0), half(paper * 0.35));
    float lead = smoothstep(0.008, 0.030, abs(d));
    half3 rgb = mix(photo.rgb, glass, half(turned));
    half alpha = photo.a * half(mix(1.0, lead * (1.0 - gone), turned));
    return half4(rgb * alpha, alpha);
}
"""

@RequiresApi(33)
private class Panes(light: Palette.Light?) {
    val shader = RuntimeShader(PANES).apply {
        val n = Palette.MAP; val m = light?.map
        val px = IntArray(n * n) { i -> if (m == null) 0xFF223049.toInt() else (255 shl 24) or ((m[i * 3] * 255).toInt() shl 16) or ((m[i * 3 + 1] * 255).toInt() shl 8) or (m[i * 3 + 2] * 255).toInt() }
        setInputShader("light", BitmapShader(Bitmap.createBitmap(px, n, n, Bitmap.Config.ARGB_8888), Shader.TileMode.CLAMP, Shader.TileMode.CLAMP).apply { filterMode = BitmapShader.FILTER_MODE_LINEAR })
    }
}

/** The picture ends in coloured glass. Phones before Android 13 let it fade instead. [from] is read while drawing. */
@Composable
fun Modifier.panes(light: Palette.Light?, cell: Dp = 58.dp, to: Float = 1f, from: () -> Float): Modifier {
    val room = if (LocalRail.current) meltStart() else this
    if (Build.VERSION.SDK_INT < 33) return room.melt(0.5f)
    val paper = if (Nava.c.light) 1f else 0f; val p = remember(light) { Panes(light) }
    return room.graphicsLayer {
        p.shader.setFloatUniform("size", size.width, size.height); p.shader.setFloatUniform("cell", cell.toPx()); p.shader.setFloatUniform("from", from()); p.shader.setFloatUniform("to", to); p.shader.setFloatUniform("paper", paper)
        renderEffect = RenderEffect.createRuntimeShaderEffect(p.shader, "content").asComposeRenderEffect()
    }
}

/**
 * The main button of something half watched: the button itself is the line that says how far. Its words are written twice, for
 * the lit part and the unlit one.
 */
@Composable
fun ResumeButton(text: String, icon: Int, progress: Float, modifier: Modifier = Modifier, height: Dp = 56.dp, onClick: () -> Unit) {
    val c = Nava.c; val shape = RoundedCornerShape(50); val part = progress.coerceIn(0.05f, 1f)
    val words = @Composable { tint: Color -> Row(Modifier.fillMaxSize().padding(horizontal = 22.dp), Arrangement.spacedBy(10.dp, Alignment.CenterHorizontally), Alignment.CenterVertically) { Ic(icon, tint, 21.dp); Txt(text, Type.title, tint, lines = 1, fit = true) } }
    val dark = if (c.light) Color(0xE6FFFFFF) else c.night.copy(alpha = 0.62f)
    Box(modifier.press(focus = shape, onClick = onClick).height(height).clip(shape).drawBehind {
        drawRect(dark); drawRect(c.accent, alpha = 0.24f)
        // where it stands now, it glows; under the words, so they stay readable
        val rtl = layoutDirection == LayoutDirection.Rtl; val x = if (rtl) size.width * (1 - part) else size.width * part; val r = size.height * 0.8f
        if (part < 0.985f) drawRect(Brush.horizontalGradient(listOf(c.accent.copy(alpha = 0.34f), Color.Transparent), x, if (rtl) x - r else x + r), Offset(if (rtl) x - r else x, 0f), Size(r, size.height))
    }.border(1.dp, c.accent.copy(alpha = 0.45f), shape)) {
        words(c.text)
        Box(Modifier.fillMaxSize().clearAndSetSemantics { }.drawWithContent {
            val w = size.width * part; val rtl = layoutDirection == LayoutDirection.Rtl
            clipRect(if (rtl) size.width - w else 0f, 0f, if (rtl) size.width else w, size.height) { drawRect(c.gradientH); this@drawWithContent.drawContent() }
            if (part < 0.985f) drawRect(Color(0xCCFFFFFF), Offset((if (rtl) size.width - w else w) - 1.dp.toPx(), 0f), Size(2.dp.toPx(), size.height))
        }) { words(c.onAccent) }
    }
}

/** Behind the phone's own buttons nothing stays to be read, and behind its clock nothing of a page that was scrolled ([read], from 0 to 1). */
@Composable
fun Modifier.sink(below: Dp, more: Dp = 34.dp, above: Dp = 0.dp, read: () -> Float = { 0f }): Modifier {
    val night = Nava.c.night
    return drawWithCache {
        val h = (below + more).toPx(); val top = size.height - h; val full = (more / (below + more)).coerceIn(0f, 1f)
        val dark = Brush.verticalGradient(0f to night.copy(alpha = 0f), full * 0.9f to night.copy(alpha = 0.86f), 1f to night.copy(alpha = 0.96f), startY = top, endY = size.height)
        val head = (above + 20.dp).toPx(); val solid = (above / (above + 20.dp)) * 0.9f
        val sky = Brush.verticalGradient(0f to night.copy(alpha = 0.94f), solid to night.copy(alpha = 0.84f), 1f to night.copy(alpha = 0f), startY = 0f, endY = head)
        onDrawWithContent { drawContent(); drawRect(dark, Offset(0f, top), Size(size.width, h)); val k = read(); if (above > 0.dp && k > 0f) drawRect(sky, Offset.Zero, Size(size.width, head), alpha = k) }
    }
}
