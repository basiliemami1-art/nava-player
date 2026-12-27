package nava.player.ui.theme

import android.content.Context
import android.os.Build
import androidx.compose.runtime.Immutable
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.graphics.luminance
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import nava.player.core.t
import nava.player.media.Palette
import androidx.compose.ui.graphics.toArgb

/** The skins of the Windows app, value for value. */
@Immutable
data class Skin(
    val id: String, private val fa: String, private val en: String, private val faLine: String, private val enLine: String, val light: Boolean,
    val bg0: Color, val bg1: Color, val bg2: Color, val bg3: Color, val bg4: Color, val stroke: Color, val text: Color, val dim: Color, val faint: Color,
    val accent: Color, val accent2: Color, val glowA: Color, val glowB: Color, val radius: Int = 14, val glow: Boolean = true,
) {
    val name: String get() = t(fa, en)
    val line: String get() = t(faLine, enLine)
}

private fun c(rgb: Long) = Color(0xFF000000 or rgb)
private fun skin(id: String, fa: String, en: String, faLine: String, enLine: String, light: Boolean, vararg v: Long, radius: Int = 14, glow: Boolean = true) =
    Skin(id, fa, en, faLine, enLine, light, c(v[0]), c(v[1]), c(v[2]), c(v[3]), c(v[4]), c(v[5]), c(v[6]), c(v[7]), c(v[8]), c(v[9]), c(v[10]), c(v[11]), c(v[12]), radius, glow)

object Skins {
    const val SYSTEM = "system"
    val all = listOf(
        skin("nava", "نوا", "Nava", "فیروزه و لاجورد، رنگ کاشی", "Turquoise and lapis tiles", false, 0x050811, 0x0A101E, 0x121A2C, 0x1B2540, 0x283455, 0x202B46, 0xF3F6FD, 0xB0BBD3, 0x8B97B4, 0x35D6C5, 0x5B8CFF, 0x12A594, 0x2F56D9, radius = 16),
        skin("midnight", "نیمه‌شب", "Midnight", "بنفش و فیروزه‌ای روی سرمه‌ای", "Violet and teal on deep navy", false, 0x08090E, 0x0E1017, 0x151822, 0x1D2130, 0x262B3D, 0x232838, 0xF3F5FA, 0xA4AABC, 0x6A7188, 0x8E72FF, 0x22D3EE, 0x6D4DFF, 0x0EA5C6),
        skin("aurora", "شفق قطبی", "Aurora", "سبز زمردی و آبی یخی", "Emerald green and icy blue", false, 0x060D0C, 0x0B1513, 0x111E1B, 0x182824, 0x20342F, 0x1C2C28, 0xEEF7F4, 0x9DB5AE, 0x657D76, 0x10B981, 0x38BDF8, 0x059669, 0x0284C7),
        skin("sunset", "غروب", "Sunset", "مرجانی گرم و کهربایی", "Warm coral and amber", false, 0x0E0909, 0x160F0F, 0x1F1515, 0x2A1C1C, 0x362424, 0x2C1E1E, 0xFBF3F1, 0xBFA8A4, 0x86706C, 0xFF5E62, 0xFFB347, 0xE4405F, 0xF59E0B),
        skin("ocean", "اقیانوس", "Ocean", "آبی عمیق با درخشش فیروزه‌ای", "Deep blue with a turquoise glow", false, 0x050B14, 0x09121F, 0x0E1A2B, 0x142338, 0x1B2E48, 0x172740, 0xEEF4FC, 0x9CB0C9, 0x627690, 0x3B82F6, 0x06B6D4, 0x2563EB, 0x0891B2),
        skin("rose", "رز شب", "Night Rose", "صورتی و ارغوانی", "Pink and purple", false, 0x0D080C, 0x150D13, 0x1E131B, 0x291A25, 0x352231, 0x2B1B27, 0xFAF1F6, 0xBEA2B3, 0x86697A, 0xF43F5E, 0xA855F7, 0xDB2777, 0x7C3AED),
        skin("gold", "طلایی", "Gold", "کهربایی کلاسیک روی ذغالی", "Classic amber on charcoal", false, 0x0C0B08, 0x14120D, 0x1C1913, 0x26221A, 0x312C21, 0x29241A, 0xFAF6EC, 0xBDB39B, 0x857B64, 0xF59E0B, 0xFDE047, 0xD97706, 0xCA8A04, radius = 10, glow = false),
        skin("graphite", "گرافیت", "Graphite", "مینیمال و تک‌رنگ", "Minimal and monochrome", false, 0x0B0B0C, 0x121214, 0x19191C, 0x222226, 0x2C2C31, 0x26262A, 0xF4F4F5, 0xA1A1AA, 0x6B6B74, 0xE4E4E7, 0xA1A1AA, 0x3F3F46, 0x27272A, radius = 8, glow = false),
        skin("pearl", "مروارید", "Pearl", "روشن، تمیز و آرام", "Light, clean and calm", true, 0xF3F4F8, 0xFFFFFF, 0xFFFFFF, 0xECEEF4, 0xE1E4EE, 0xE2E5EE, 0x12141C, 0x565D70, 0x8A90A2, 0x5646EC, 0xD3257A, 0xA5B4FC, 0xF9A8D4),
        skin("sakura", "شکوفه", "Blossom", "روشن با صورتی ملایم", "Light with a soft pink", true, 0xFBF5F7, 0xFFFFFF, 0xFFFFFF, 0xF6E9EE, 0xEFDCE4, 0xEFDFE6, 0x1F1519, 0x6E5560, 0x9C8490, 0xD11A6B, 0xC2470A, 0xFBCFE8, 0xFED7AA),
    )

    /** The phone's own colours: Material You's palette on Nava's layout. */
    fun system(context: Context, dark: Boolean): Skin? {
        if (Build.VERSION.SDK_INT < 31) return null
        fun r(id: Int) = Color(context.getColor(id))
        val base = all.first { it.id == if (dark) "midnight" else "pearl" }
        val one = r(if (dark) android.R.color.system_accent1_200 else android.R.color.system_accent1_600)
        val two = r(if (dark) android.R.color.system_accent3_200 else android.R.color.system_accent3_600)
        return if (dark) base.copy(
            id = SYSTEM, bg0 = r(android.R.color.system_neutral1_1000).let { lerp(it, r(android.R.color.system_neutral1_900), 0.4f) }, bg1 = r(android.R.color.system_neutral1_900), bg2 = lerp(r(android.R.color.system_neutral1_900), r(android.R.color.system_neutral1_800), 0.5f),
            bg3 = r(android.R.color.system_neutral1_800), bg4 = r(android.R.color.system_neutral1_700), stroke = r(android.R.color.system_neutral1_800), text = r(android.R.color.system_neutral1_50),
            dim = r(android.R.color.system_neutral2_200), faint = r(android.R.color.system_neutral2_400), accent = one, accent2 = two, glowA = r(android.R.color.system_accent1_600), glowB = r(android.R.color.system_accent3_600),
        ).named() else base.copy(
            id = SYSTEM, bg0 = r(android.R.color.system_neutral1_50), bg3 = r(android.R.color.system_neutral1_100), bg4 = r(android.R.color.system_neutral1_200), stroke = r(android.R.color.system_neutral1_200),
            text = r(android.R.color.system_neutral1_900), dim = r(android.R.color.system_neutral2_600), faint = r(android.R.color.system_neutral2_500), accent = one, accent2 = two, glowA = r(android.R.color.system_accent1_200), glowB = r(android.R.color.system_accent3_200),
        ).named()
    }

    private fun Skin.named() = Skin(id, "رنگ گوشی", "Your phone", "هماهنگ با کاغذدیواری شما", "Follows your wallpaper", light, bg0, bg1, bg2, bg3, bg4, stroke, text, dim, faint, accent, accent2, glowA, glowB, 18, glow)

    fun find(context: Context, id: String, dark: Boolean): Skin = (if (id == SYSTEM) system(context, dark) else null) ?: all.firstOrNull { it.id == id } ?: all[0]
}

/** What a page draws with. Computed from a skin with the contrast rules of the Windows theme service. */
@Immutable
class Tokens(val skin: Skin) {
    private fun contrast(a: Color, b: Color): Float { val x = a.luminance(); val y = b.luminance(); return (maxOf(x, y) + 0.05f) / (minOf(x, y) + 0.05f) }

    /** The colour itself, or the nearest step towards the text colour that reads well on every surface. */
    private fun readable(color: Color, on: List<Color>): Color {
        for (i in 0..20) { val step = lerp(color, skin.text, i / 20f); if (on.all { contrast(step, it) >= 4.55f }) return step }
        return skin.text
    }

    val light = skin.light
    val night = skin.bg0
    val page = skin.bg1.copy(alpha = if (light) 0.70f else 0.65f)
    val solid = skin.bg2
    val raised = skin.bg3
    val card = skin.bg2.copy(alpha = if (light) 0.85f else 0.77f)
    val glass = if (light) Color(0xB8FFFFFF) else lerp(skin.bg3, Color.White, 0.06f).copy(alpha = 0.69f)
    val pressed = if (light) Color(0xF2FFFFFF) else lerp(skin.bg4, Color.White, 0.08f).copy(alpha = 0.85f)
    val stroke = skin.stroke
    val text = skin.text
    val dim = readable(skin.dim, listOf(skin.bg1, skin.bg2, skin.bg3, skin.bg4))
    val faint = readable(skin.faint, listOf(skin.bg1, skin.bg2, skin.bg3))
    val accent = skin.accent
    val accent2 = skin.accent2
    val ink = readable(skin.accent, listOf(skin.bg1, skin.bg2, skin.bg3, lerp(skin.bg2, skin.accent, 0.165f)))
    val ink2 = readable(skin.accent2, listOf(skin.bg1, skin.bg2, skin.bg3, lerp(skin.bg2, skin.accent, 0.165f)))
    val soft = skin.accent.copy(alpha = 0.165f)
    val softer = skin.accent.copy(alpha = 0.086f)
    val onAccent = Color(0xFF070B16).let { ink -> if (minOf(contrast(Color.White, accent), contrast(Color.White, accent2)) >= minOf(contrast(ink, accent), contrast(ink, accent2))) Color.White else ink }
    /** Ratings, and nothing else. */
    val saffron = if (light) Color(0xFFA35F00) else Color(0xFFFFC24B)
    val danger = if (light) Color(0xFFC81240) else Color(0xFFFF7A92)
    val good = if (light) Color(0xFF047857) else Color(0xFF34D399)

    val gradient = Brush.linearGradient(listOf(accent, accent2))
    val gradientH = Brush.horizontalGradient(listOf(accent, accent2))
    val softGradient = Brush.linearGradient(listOf(accent.copy(alpha = 0.25f), accent2.copy(alpha = 0.19f)))
    /** Light catches the upper edge of a pane. */
    val edge = Brush.verticalGradient(listOf(if (light) skin.stroke else lerp(skin.stroke, skin.text, 0.30f).copy(alpha = 0.75f), skin.stroke.copy(alpha = if (light) 1f else 0.65f)))

    /**
     * The same skin in the light of a film: its colour is on what can be pressed. A film with no colour of its own leaves the
     * skin as it is.
     */
    fun lit(by: Palette.Light?): Tokens = if (by == null || !skin.glow) this else lit[by] ?: run {
        val h = FloatArray(3); android.graphics.Color.colorToHSV(by.a.toArgb(), h); val o = FloatArray(3); android.graphics.Color.colorToHSV(by.b.toArgb(), o)
        // the second colour stays in the neighbourhood of the first: a ramp across the wheel turns to mud in the middle
        val turn = ((o[0] - h[0] + 540) % 360 - 180).let { if (kotlin.math.abs(it) < 6) 22f else it.coerceIn(-34f, 34f) }
        fun tone(hue: Float, s: Float, v: Float) = Color.hsv((hue + 360) % 360, s, v)
        // on paper a yellow light would turn olive: it is said in amber
        if (light && h[0] in 42f..82f) h[0] = 36f + (h[0] - 42f) * 0.10f
        val one = if (light) tone(h[0], h[1].coerceIn(0.62f, 0.85f), 0.62f) else tone(h[0], (h[1] * 0.86f).coerceIn(0.34f, 0.66f), 0.98f)
        val two = if (light) tone(h[0] + turn, h[1].coerceIn(0.62f, 0.85f), 0.56f) else tone(h[0] + turn, (h[1] * 0.92f).coerceIn(0.38f, 0.70f), 0.92f)
        Tokens(skin.copy(accent = one, accent2 = two)).also { lit[by] = it }
    }
    private val lit = java.util.WeakHashMap<Palette.Light, Tokens>()

    val radius: Dp = skin.radius.dp
    val radiusLarge: Dp = (skin.radius + 6).dp
}

/** Above a picture everything is dark glass, whatever the skin. */
object Over {
    val glass = Brush.verticalGradient(listOf(Color(0xC71A2030), Color(0xDB080A11)))
    val solid = Color(0xF20B0D13)
    val edge = Brush.verticalGradient(listOf(Color(0x4DFFFFFF), Color(0x17FFFFFF)))
    val text = Color.White
    val dim = Color(0xC7FFFFFF)
    val hover = Color(0x26FFFFFF)
}
