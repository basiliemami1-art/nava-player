package nava.player.ui.welcome

import androidx.compose.animation.AnimatedContent
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import nava.player.R
import nava.player.core.Lang
import nava.player.core.t
import nava.player.ui.LocalApp
import nava.player.ui.components.EchoMark
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.MainButton
import nava.player.ui.components.Txt
import nava.player.ui.components.card
import nava.player.ui.components.press
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

/** The first minute: a language, what may leave the phone, and access to the films. Three pages, each with one decision. */
@Composable
fun Welcome() {
    val app = LocalApp.current; val context = LocalContext.current; val c = Nava.c; val moves = LocalMotion.current; val s by app.graph.settings.state.collectAsState()
    var page by rememberSaveable { mutableIntStateOf(0) }; var better by rememberSaveable { mutableStateOf(true) }
    fun done(ask: Boolean) { app.graph.settings.update { nava.player.core.Languages.settle(it, Lang.fa).copy(welcomed = true, enhance = if (better) "auto" else "off") }; if (ask) app.askPermission() }
    Column(Modifier.fillMaxSize().safeDrawingPadding().padding(horizontal = 26.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        AnimatedContent(page, Modifier.weight(1f).widthIn(max = 520.dp), transitionSpec = { val side = if (Lang.fa) -1 else 1; if (moves) (slideInHorizontally(Motion.soft()) { it / 4 * side } + fadeIn(tween(260))) togetherWith (slideOutHorizontally(tween(200)) { -it / 5 * side } + fadeOut(tween(140))) else fadeIn(tween(0)) togetherWith fadeOut(tween(0)) }, label = "welcome") { p ->
            Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()), Arrangement.Center, Alignment.CenterHorizontally) {
                when (p) {
                    0 -> {
                        EchoMark(Modifier.size(188.dp)); Spacer(Modifier.height(26.dp))
                        Txt(t("نوا", "Nava"), Type.hero, align = TextAlign.Center); Txt(t("هر فیلمی، به زبان خودتان", "Any film, in your own language"), Type.body, c.dim, align = TextAlign.Center); Spacer(Modifier.height(34.dp))
                        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            for ((code, name) in listOf("fa" to "فارسی", "en" to "English")) { val on = (code == "fa") == Lang.fa
                                Box(Modifier.weight(1f).press { app.graph.settings.update { it.copy(language = code) }; Lang.set(context, code) }.card(RoundedCornerShape(22.dp)).then(if (on) Modifier.background(c.softGradient) else Modifier).padding(vertical = 20.dp), Alignment.Center) { Row(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) { if (on) Ic(R.drawable.ic_check, c.ink, 18.dp); Txt(name, Type.headline, if (on) c.ink else c.text) } }
                            }
                        }
                    }
                    1 -> {
                        Txt(t("فیلم را به زبان خودتان ببینید", "Watch films in your own language"), Type.display, align = TextAlign.Center); Spacer(Modifier.height(22.dp))
                        Column(Modifier.fillMaxWidth().card(RoundedCornerShape(24.dp)).padding(vertical = 8.dp)) {
                            Line(t("ترجمهٔ زیرنویس هنگام تماشا", "Translate subtitles while watching"), line = t("متن زیرنویس برای گوگل فرستاده می‌شود.", "The subtitle text is sent to Google."), icon = R.drawable.ic_translate, on = s.translate) { app.graph.settings.update { it.copy(translate = !it.translate) } }
                            Line(t("پوستر و امتیاز فیلم‌ها", "Posters and ratings"), line = t("نام فیلم برای TVmaze و IMDb فرستاده می‌شود.", "The film's name is sent to TVmaze and IMDb."), icon = R.drawable.ic_film, on = s.metadata) { app.graph.settings.update { it.copy(metadata = !it.metadata) } }
                        }
                        Spacer(Modifier.height(16.dp)); Row(horizontalArrangement = Arrangement.spacedBy(9.dp)) { Ic(R.drawable.ic_shield, c.ink, 18.dp); Txt(t("هر دو خاموش‌اند تا خودتان بخواهید. نوا آمار جمع نمی‌کند.", "Both stay off until you want them. Nava collects no statistics."), Type.small, c.dim) }
                        Spacer(Modifier.height(18.dp)); Column(Modifier.fillMaxWidth().card(RoundedCornerShape(24.dp)).padding(vertical = 8.dp)) {
                            Line(t("بهبود خودکار تصویر", "Enhance the picture by itself"), line = t("روی خود گوشی و متناسب با توان آن؛ فیلم‌های کم‌کیفیت تمیزتر و واضح‌تر می‌شوند.", "On the phone itself and as much as it can carry. Low-quality films become cleaner and clearer."), icon = R.drawable.ic_sparkle_line, on = better) { better = !better }
                        }
                    }
                    else -> {
                        Box(Modifier.size(104.dp).clip(CircleShape).background(c.softGradient), Alignment.Center) { Ic(R.drawable.ic_library_on, c.ink, 46.dp) }; Spacer(Modifier.height(24.dp))
                        Txt(t("فیلم‌های گوشی را پیدا کنم؟", "Shall Nava find your films?"), Type.display, align = TextAlign.Center); Spacer(Modifier.height(8.dp))
                        Txt(t("نوا نام فایل‌ها را می‌خواند و فیلم‌ها، سریال‌ها و آهنگ‌ها را مرتب می‌کند. همه‌چیز روی گوشی می‌ماند.", "Nava reads the names of your files and sorts films, series and songs. It all stays on this phone."), Type.body, c.dim, align = TextAlign.Center)
                    }
                }
            }
        }
        Row(Modifier.padding(vertical = 18.dp), Arrangement.spacedBy(7.dp)) { repeat(3) { Spacer(Modifier.size(if (it == page) 22.dp else 7.dp, 7.dp).clip(CircleShape).background(if (it == page) c.gradientH else androidx.compose.ui.graphics.SolidColor(c.dim.copy(alpha = 0.4f)))) } }
        Row(Modifier.widthIn(max = 520.dp).fillMaxWidth().padding(bottom = 22.dp), Arrangement.spacedBy(12.dp)) {
            if (page == 2) GlassButton(t("بعداً", "Later"), null, Modifier.weight(0.6f)) { done(false) }
            MainButton(when (page) { 0 -> t("شروع", "Begin"); 1 -> t("ادامه", "Continue"); else -> t("اجازه می‌دهم", "Allow") }, null, Modifier.weight(1f)) { if (page < 2) page++ else done(true) }
        }
    }
}
