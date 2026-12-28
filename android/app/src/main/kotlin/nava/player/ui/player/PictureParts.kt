package nava.player.ui.player

import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import kotlinx.coroutines.delay
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.playback.Enhance
import nava.player.playback.Look
import nava.player.playback.PlayerController
import nava.player.playback.PlayerState
import nava.player.ui.components.Group
import nava.player.ui.components.Line
import nava.player.ui.components.Slide
import nava.player.ui.settings.Choice
import nava.player.ui.settings.Labelled

/** What really happens to the picture now, in words and numbers, and what holds it back. */
@Composable
fun PictureNow(player: PlayerController, state: PlayerState) {
    var tick by remember { mutableIntStateOf(0) }; LaunchedEffect(Unit) { while (true) { delay(2000); tick++ } }
    val plan = player.plan; val care = player.care
    Group(t("کاری که الان انجام می‌شود", "What is done now")) {
        val works = plan.does.joinToString(Fa.SEP) { it.text }.replaceFirstChar { it.uppercase() }; val (from, to) = plan.size
        val title = when { works.isEmpty() -> t("تصویر همان است که در فایل هست", "The picture is as it is in the file"); from <= 0 -> t("تصویر بهتر می‌شود", "The picture is being improved"); to > from * 1.05f -> t("از ${Fa.ltr("${from}p")} به ${Fa.ltr("${to}p")}", "${from}p to ${to}p"); else -> t("در اندازهٔ ${Fa.ltr("${from}p")}", "At ${from}p") }
        Line(title, line = listOfNotNull(works.ifEmpty { null }, care.reason?.text).joinToString("\n"), icon = R.drawable.ic_sparkle_line)
        val lost = remember(tick, state.entry?.uri) { care.lost to care.due }
        if (lost.second > 100) Line(t("فریم‌های ازدست‌رفته: ", "Frames lost: ") + if (lost.first == 0) t("هیچ", "none") else t("${Fa.num(lost.first)} از ${Fa.num(lost.second.toInt())}", "${lost.first} of ${lost.second.toInt()}"), icon = R.drawable.ic_speed)
    }
}

/** Every part of the work on the picture under its own slider. */
@Composable
fun OwnLook(look: Look, set: (Look) -> Unit) = Group(t("تنظیم دستی تصویر", "Your own picture")) {
    @Composable fun one(name: String, v: Float, from: Float = 0f, put: (Float) -> Look) {
        // the film follows when the finger lets go: every value is a shader of its own
        var held by remember(v) { mutableFloatStateOf(v) }; val shown = Fa.ltr(Fa.digits("${(held * 100).toInt()}"))
        Labelled(name, shown) { Slide(held, { held = it }, range = from..1f, label = name, shown = shown, mark = if (from < 0) 0.5f else null) { set(put((held * 20).toInt() / 20f)) } }
    }
    one(t("حذف بلوک‌های فشرده‌سازی", "Remove compression blocks"), look.blocks) { look.copy(blocks = it) }
    one(t("کاهش نویز", "Reduce noise"), look.noise) { look.copy(noise = it) }
    one(t("جزئیات", "Detail"), look.detail) { look.copy(detail = it, depth = it * 0.22f) }
    one(t("وضوح لبه‌ها", "Edge sharpness"), look.sharp) { look.copy(sharp = it) }
    one(t("کنتراست متناسب با صحنه", "Contrast fitted to the scene"), look.contrast * 4) { look.copy(contrast = it / 4) }
    one(t("روشن کردن بخش‌های تاریک", "Open the dark parts"), look.shadows * 3) { look.copy(shadows = it / 3) }
    one(t("زندگی رنگ‌ها، با حفظ رنگ پوست", "Livelier colour, skin kept natural"), look.colour * 2.5f) { look.copy(colour = it / 2.5f) }
    one(t("سردی و گرمی", "Cool to warm"), look.warmth, -1f) { look.copy(warmth = it) }
    Choice(t("صاف کردن پله‌های رنگ", "Smooth colour banding"), listOf(0 to t("خاموش", "Off"), 1 to t("کم", "Some"), 2 to t("زیاد", "More")), look.bands) { set(look.copy(bands = it)) }
    if (look != Enhance.OWN) Line(t("برگشت به مقدارهای اولیه", "Back to the first values"), icon = R.drawable.ic_restart) { set(Enhance.OWN) }
}
