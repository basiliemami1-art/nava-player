package nava.player.ui.theme

import android.provider.Settings.Global
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.Typography
import androidx.compose.material3.darkColorScheme
import androidx.compose.material3.lightColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.remember
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalLayoutDirection
import androidx.compose.ui.text.PlatformTextStyle
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.Font
import androidx.compose.ui.text.font.FontFamily
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.LineHeightStyle
import androidx.compose.ui.text.style.TextDirection
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.unit.sp
import nava.player.R
import nava.player.core.Lang

val Vazirmatn = FontFamily(
    Font(R.font.vazirmatn_regular, FontWeight.Normal), Font(R.font.vazirmatn_medium, FontWeight.Medium), Font(R.font.vazirmatn_semibold, FontWeight.SemiBold),
    Font(R.font.vazirmatn_bold, FontWeight.Bold), Font(R.font.vazirmatn_extrabold, FontWeight.ExtraBold), Font(R.font.vazirmatn_black, FontWeight.Black),
)

private fun style(size: Int, line: Int, weight: FontWeight, spacing: Double = 0.0) = TextStyle(
    fontFamily = Vazirmatn, fontSize = size.sp, lineHeight = line.sp, fontWeight = weight, letterSpacing = spacing.sp, textDirection = TextDirection.ContentOrLtr,
    platformStyle = PlatformTextStyle(includeFontPadding = false), lineHeightStyle = LineHeightStyle(LineHeightStyle.Alignment.Center, LineHeightStyle.Trim.None),
)

object Type {
    val hero = style(34, 44, FontWeight.Black)
    val display = style(30, 42, FontWeight.Black)
    /** A film's own name, as large as it can be said in two lines. Latin letters stand closer at this size; Persian ones must keep touching. */
    fun fit(name: String): TextStyle {
        val latin = !nava.player.core.Fa.isRtl(name); val n = name.length
        val size = if (n <= 12) 46 else if (n <= 20) 40 else if (n <= 34) 33 else 27
        return style(size, if (latin) size * 108 / 100 else size * 138 / 100, FontWeight.Black, if (latin) -size * 0.022 else 0.0)
    }
    val headline = style(21, 31, FontWeight.ExtraBold)
    val title = style(16, 25, FontWeight.Bold)
    val item = style(14, 22, FontWeight.SemiBold)
    val body = style(14, 24, FontWeight.Normal)
    val label = style(13, 20, FontWeight.SemiBold)
    val small = style(12, 19, FontWeight.Medium)
    val tiny = style(11, 16, FontWeight.SemiBold)
}

val LocalTokens = staticCompositionLocalOf<Tokens> { error("no theme") }
/** False when the phone's animations are off: then things arrive instead of moving. */
val LocalMotion = staticCompositionLocalOf { true }

object Nava { val c: Tokens @Composable get() = LocalTokens.current }

object Motion {
    fun <T> quick() = spring<T>(dampingRatio = 0.86f, stiffness = 700f)
    fun <T> soft() = spring<T>(dampingRatio = 0.9f, stiffness = 300f)
    fun <T> lively() = spring<T>(dampingRatio = 0.62f, stiffness = 420f)
    fun <T> slow() = spring<T>(dampingRatio = Spring.DampingRatioNoBouncy, stiffness = 60f)
}

@Composable
fun NavaTheme(skinId: String, content: @Composable () -> Unit) {
    val context = LocalContext.current; val dark = isSystemInDarkTheme()
    val tokens = remember(skinId, dark) { Tokens(Skins.find(context, skinId, dark)) }
    val s = tokens.skin
    val scheme = if (s.light) lightColorScheme(
        primary = tokens.ink, onPrimary = tokens.onAccent, secondary = tokens.ink2, background = s.bg0, onBackground = s.text, surface = s.bg1, onSurface = s.text, surfaceVariant = s.bg3, onSurfaceVariant = tokens.dim, outline = s.stroke, error = tokens.danger,
    ) else darkColorScheme(
        primary = tokens.ink, onPrimary = tokens.onAccent, secondary = tokens.ink2, background = s.bg0, onBackground = s.text, surface = s.bg1, onSurface = s.text, surfaceVariant = s.bg3, onSurfaceVariant = tokens.dim, outline = s.stroke, error = tokens.danger,
    )
    val moves = remember { Global.getFloat(context.contentResolver, Global.ANIMATOR_DURATION_SCALE, 1f) != 0f }
    val type = remember { Typography(bodyLarge = Type.body, bodyMedium = Type.body, bodySmall = Type.small, labelLarge = Type.label, labelMedium = Type.small, labelSmall = Type.tiny, titleLarge = Type.headline, titleMedium = Type.title, titleSmall = Type.item, headlineMedium = Type.display) }
    val config = LocalConfiguration.current; val own = remember(context, config, Lang.fa) { Lang.wrap(context) }
    CompositionLocalProvider(
        LocalContext provides own, LocalConfiguration provides own.resources.configuration, LocalTokens provides tokens, LocalMotion provides moves,
        LocalLayoutDirection provides if (Lang.fa) LayoutDirection.Rtl else LayoutDirection.Ltr,
    ) { MaterialTheme(colorScheme = scheme, typography = type, content = content) }
}
