package nava.player.ui.settings

import nava.player.ui.player.OwnLook
import nava.player.ui.theme.Tokens
import nava.player.ui.theme.Orosi
import kotlinx.coroutines.withContext
import kotlinx.coroutines.Dispatchers
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.verticalDrag
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ColumnScope
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import nava.player.BuildConfig
import nava.player.R
import nava.player.core.Fa
import nava.player.core.Lang
import nava.player.core.Languages
import nava.player.core.Secrets
import nava.player.core.Settings
import nava.player.core.t
import nava.player.media.History
import nava.player.playback.Enhance
import nava.player.playback.SoundTools
import nava.player.ui.AppUi
import nava.player.ui.LocalApp
import nava.player.ui.Screen
import nava.player.ui.components.Chip
import nava.player.ui.components.EchoMark
import nava.player.ui.components.Field
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Group
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.MainButton
import nava.player.ui.components.PageHeader
import nava.player.ui.components.Sheet
import nava.player.ui.components.Slide
import nava.player.ui.components.Txt
import nava.player.ui.components.press
import nava.player.ui.player.SubtitleSample
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Skin
import nava.player.ui.theme.Skins
import nava.player.ui.theme.Type
import kotlin.math.roundToInt

@Composable
fun SettingsPage(bottom: Dp) {
    val app = LocalApp.current; val s by app.graph.settings.state.collectAsState(); val target = Languages.target(s)
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).statusBarsPadding().padding(bottom = bottom)) {
        PageHeader(t("تنظیمات", "Settings"), null)
        SkinRow(app, s)
        Group(null) {
            Line(t("زبان برنامه", "Interface language"), icon = R.drawable.ic_language, value = if (Lang.fa) "فارسی" else "English") { app.go(Screen.Section("language")) }
            Line(t("زیرنویس و ترجمه", "Subtitles and translation"), if (s.translate) t("ترجمه به ${target.label} روشن است", "Translating into ${target.label}") else t("ظاهر، ترجمهٔ هوشمند، جستجوی آنلاین", "Look, translation, online search"), icon = R.drawable.ic_captions) { app.go(Screen.Section("subtitles")) }
            Line(t("پخش و لمس", "Playback and gestures"), t("ادامه از همان‌جا، پرش، پخش در پس‌زمینه", "Resuming, skipping, background play"), icon = R.drawable.ic_play_line) { app.go(Screen.Section("playback")) }
            Line(t("تصویر و صدا", "Picture and sound"), t("بهبود تصویر، گفتار واضح، حالت شب", "Enhancement, clear dialogue, night mode"), icon = R.drawable.ic_sparkle_line) { app.go(Screen.Section("picture")) }
            Line(t("کتابخانه", "Library"), t("پوستر و امتیاز، دسترسی به فایل‌ها", "Posters and ratings, access to files"), icon = R.drawable.ic_library) { app.go(Screen.Section("library")) }
            Line(t("حریم خصوصی", "Privacy"), t("چه چیزی از گوشی بیرون می‌رود، و پاک کردن رد پاها", "What leaves this phone, and clearing your traces"), icon = R.drawable.ic_shield) { app.go(Screen.Section("privacy")) }
            Line(t("راهنما", "Guide"), t("حرکت‌های انگشت، زیرنویس، شبکه‌ها، بهبود تصویر", "Gestures, subtitles, channels, enhancement"), icon = R.drawable.ic_book) { app.go(Screen.Section("guide")) }
            Line(t("دربارهٔ نوا", "About Nava"), icon = R.drawable.ic_info, value = Fa.ltr(BuildConfig.VERSION_NAME)) { app.go(Screen.Section("about")) }
        }
    }
}

@Composable
private fun Line(title: String, line: String, icon: Int, onClick: () -> Unit) = Line(title, Modifier, line = line, icon = icon, onClick = onClick)

/** The skins as they look: a small page in each one's own colours. */
@Composable
private fun SkinRow(app: AppUi, s: Settings) {
    val context = LocalContext.current; val c = Nava.c
    val list = remember(c.skin) { listOfNotNull(Skins.system(context, !c.light)) + Skins.all }
    LazyRow(contentPadding = PaddingValues(horizontal = 20.dp, vertical = 8.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        items(list, { it.id }) { skin -> SkinCard(skin, skin.id == s.skin) { app.graph.settings.update { it.copy(skin = skin.id) }; app.light = null } }
    }
}

@Composable
private fun SkinCard(skin: Skin, on: Boolean, onClick: () -> Unit) {
    val c = Nava.c; val shape = RoundedCornerShape(20.dp)
    Column(Modifier.width(112.dp).press(onClick = onClick), horizontalAlignment = Alignment.CenterHorizontally) {
        // the skin's own light, as it falls into its rooms
        val room by androidx.compose.runtime.produceState(Orosi.kept("card:" + skin.id), skin) { if (value == null) value = withContext(Dispatchers.Default) { Orosi.paint(null, Tokens(skin), 168, 219, 1f, 1.30f, nava.player.core.Lang.fa).asImageBitmap() }.also { Orosi.keep("card:" + skin.id, it) } }
        Box(Modifier.size(112.dp, 146.dp).clip(shape).background(skin.bg0).drawBehind { room?.let { drawImage(it, dstSize = androidx.compose.ui.unit.IntSize(size.width.toInt() + 1, size.height.toInt() + 1)) } }.border(if (on) 2.dp else 1.dp, if (on) c.gradient else SolidColor(c.stroke), shape).padding(11.dp)) {
            Column(Modifier.fillMaxSize(), Arrangement.spacedBy(6.dp)) {
                Spacer(Modifier.size(46.dp, 7.dp).clip(CircleShape).background(skin.text)); Spacer(Modifier.size(30.dp, 5.dp).clip(CircleShape).background(skin.dim.copy(alpha = 0.7f)))
                Row(Modifier.padding(top = 3.dp), Arrangement.spacedBy(6.dp)) { repeat(2) { Spacer(Modifier.weight(1f).height(42.dp).clip(RoundedCornerShape((skin.radius / 2).dp)).background(skin.bg3.copy(alpha = 0.9f)).border(0.5.dp, skin.stroke, RoundedCornerShape((skin.radius / 2).dp))) } }
                Spacer(Modifier.weight(1f)); Spacer(Modifier.fillMaxWidth().height(18.dp).clip(CircleShape).background(Brush.horizontalGradient(listOf(skin.accent, skin.accent2))))
            }
            if (on) Box(Modifier.align(Alignment.TopEnd).size(24.dp).clip(CircleShape).background(c.gradient), Alignment.Center) { Ic(R.drawable.ic_check, c.onAccent, 14.dp) }
        }
        Txt(skin.name, Type.label, if (on) c.ink else c.text, Modifier.padding(top = 8.dp), 1)
    }
}

@Composable
fun SectionPage(id: String, bottom: Dp) {
    val app = LocalApp.current; val s by app.graph.settings.state.collectAsState(); val context = LocalContext.current
    fun set(change: (Settings) -> Settings) = app.graph.settings.update(change)
    val title = when (id) { "language" -> t("زبان برنامه", "Interface language"); "subtitles" -> t("زیرنویس و ترجمه", "Subtitles and translation"); "playback" -> t("پخش و لمس", "Playback and gestures"); "picture" -> t("تصویر و صدا", "Picture and sound"); "library" -> t("کتابخانه", "Library"); "privacy" -> t("حریم خصوصی", "Privacy"); "guide" -> t("راهنما", "Guide"); else -> t("دربارهٔ نوا", "About Nava") }
    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        PageHeader(title, null, onBack = app::back)
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = bottom)) {
            when (id) {
                "language" -> Group(null) { Line("فارسی", chosen = Lang.fa) { set { Languages.settle(it, Lang.fa).copy(language = "fa") }; Lang.set(context, "fa") }; Line("English", chosen = !Lang.fa) { set { Languages.settle(it, Lang.fa).copy(language = "en") }; Lang.set(context, "en") } }
                "subtitles" -> Subtitles(app, s, ::set)
                "playback" -> Playback(s, ::set)
                "picture" -> PictureAndSound(app, s, ::set)
                "library" -> LibrarySettings(app, s, ::set)
                "privacy" -> Privacy(app)
                "guide" -> Guide(s)
                else -> About(app)
            }
        }
    }
}

@Composable
private fun ColumnScope.Subtitles(app: AppUi, s: Settings, set: ((Settings) -> Settings) -> Unit) {
    var choosing by remember { mutableStateOf(false) }; val target = Languages.target(s)
    SubtitleSample(s, Modifier.padding(horizontal = 16.dp, vertical = 6.dp))
    Group(t("ظاهر", "Look")) {
        Labelled(t("اندازه", "Size"), Fa.percent(s.subScale.toDouble())) { Slide(s.subScale, { v -> set { it.copy(subScale = v) } }, range = 0.6f..1.9f, label = t("اندازه", "Size"), shown = Fa.percent(s.subScale.toDouble())) }
        Labelled(t("زمینهٔ تیره", "Dark backing"), Fa.percent(s.subBackground.toDouble())) { Slide(s.subBackground, { v -> set { it.copy(subBackground = v) } }, label = t("زمینهٔ تیره", "Dark backing")) }
        Labelled(t("فاصله از پایین", "Distance from the bottom"), Fa.percent(s.subBottom.toDouble())) { Slide(s.subBottom, { v -> set { it.copy(subBottom = v) } }, range = 0f..0.35f, label = t("فاصله از پایین", "Distance from the bottom")) }
        Row(Modifier.padding(horizontal = 16.dp, vertical = 10.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
            Txt(t("رنگ", "Colour"), Type.item, modifier = Modifier.weight(1f))
            for ((v, name) in listOf(0xFFFFFFFF to t("سفید", "White"), 0xFFFFE9A8 to t("کرم", "Cream"), 0xFFFFD54A to t("زرد", "Yellow"), 0xFFA8F0E6 to t("فیروزه‌ای روشن", "Light turquoise"), 0xFFBFD4FF to t("آبی روشن", "Light blue"))) Box(Modifier.semantics { selected = s.subColor == v }.press(scale = 0.85f, label = name, focus = CircleShape) { set { it.copy(subColor = v) } }.size(34.dp).clip(CircleShape).background(Color(v)).border(if (s.subColor == v) 3.dp else 1.dp, if (s.subColor == v) Nava.c.gradient else SolidColor(Nava.c.stroke), CircleShape))
        }
    }
    Group(t("ترجمهٔ هوشمند", "Translation")) {
        Line(t("ترجمه هنگام تماشا", "Translate while watching"), line = t("زیرنویس فیلم خط‌به‌خط ترجمه می‌شود و جلوتر از فیلم آماده است.", "The film's subtitles are translated line by line, ahead of the picture."), icon = R.drawable.ic_translate, on = s.translate) { set { it.copy(translate = !it.translate) } }
        Line(t("به زبان", "Into"), icon = R.drawable.ic_language, value = target.label) { choosing = true }
        Line(t("نمایش متن اصلی زیر ترجمه", "Show the original under the translation"), icon = R.drawable.ic_text, on = s.showOriginal) { set { it.copy(showOriginal = !it.showOriginal) } }
    }
    Group(t("موتور ترجمه", "Translation engine")) {
        Line(t("گوگل", "Google"), line = t("رایگان و بدون کلید", "Free, no key needed"), chosen = s.engine != "gemini") { set { it.copy(engine = "google") } }
        Line(t("جمینای", "Gemini"), line = t("روان‌تر و با درک داستان؛ کلید رایگان خودتان را لازم دارد", "More natural and aware of the story; needs your own free key"), chosen = s.engine == "gemini") { set { it.copy(engine = "gemini") } }
        if (s.engine == "gemini") {
            KeyField(s.geminiKey, t("کلید Gemini", "Gemini key"), "https://aistudio.google.com/apikey") { v -> set { it.copy(geminiKey = v) } }
            Row(Modifier.padding(horizontal = 16.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp)) { for ((v, name) in listOf("natural" to t("روان", "Natural"), "casual" to t("خودمانی", "Casual"), "formal" to t("رسمی", "Formal"))) Chip(name, s.formalStyle == v) { set { it.copy(formalStyle = v) } } }
        }
    }
    Group(t("جستجوی آنلاین", "Online search")) { Line(t("زیرنویس از OpenSubtitles", "Subtitles from OpenSubtitles"), line = t("وقتی خودتان جستجو کنید، نام فیلم و اثر انگشت فایل فرستاده می‌شود.", "When you search, the film's name and the file's fingerprint are sent."), icon = R.drawable.ic_search, on = s.openSubtitles) { set { it.copy(openSubtitles = !it.openSubtitles) } } }
    Group(t("دوبلهٔ هم‌زمان", "Voice-over")) {
        Line(t("گوینده", "Voice"), icon = R.drawable.ic_voice, value = if (s.voiceMale) t("مرد", "Male") else t("زن", "Female")) { set { it.copy(voiceMale = !it.voiceMale) } }
        Labelled(t("صدای فیلم زیر گوینده", "Film's sound under the voice"), Fa.percent(s.voiceDuck.toDouble())) { Slide(s.voiceDuck, { v -> set { it.copy(voiceDuck = v) } }, label = t("صدای فیلم زیر گوینده", "Film's sound under the voice")) }
    }
    if (choosing) Sheet({ choosing = false }, t("ترجمه به", "Translate into")) { Languages.all.forEach { l -> Line(l.label, line = l.native.takeIf { it != l.label }, chosen = l.code == target.code) { set { it.copy(translateTo = l.code) }; choosing = false } } }
}

@Composable
fun Labelled(title: String, value: String, slider: @Composable () -> Unit) = Column(Modifier.padding(horizontal = 16.dp, vertical = 6.dp)) {
    Row { Txt(title, Type.item, modifier = Modifier.weight(1f)); Txt(value, Type.label, Nava.c.ink) }; Box(Modifier.padding(horizontal = 0.dp)) { slider() }
}

@Composable
private fun KeyField(sealed: String, hint: String, where: String, onSave: (String) -> Unit) {
    val app = LocalApp.current; var text by remember { mutableStateOf("") }
    Column(Modifier.padding(horizontal = 16.dp, vertical = 8.dp), Arrangement.spacedBy(10.dp)) {
        if (sealed.isEmpty()) {
            Field(text, { text = it }, hint, icon = R.drawable.ic_key, secret = true)
            Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) { MainButton(t("ذخیره", "Save"), null, Modifier.weight(1f), text.trim().length > 15) { onSave(Secrets.seal(text)); text = "" }; GlassButton(t("گرفتن کلید", "Get a key"), R.drawable.ic_open, Modifier.weight(1f)) { app.browse(where) } }
        } else Row(verticalAlignment = Alignment.CenterVertically) { Ic(R.drawable.ic_lock, Nava.c.good, 18.dp); Spacer(Modifier.width(10.dp)); Txt(t("کلید رمزشده روی همین گوشی است.", "Your key is encrypted on this phone."), Type.small, Nava.c.dim, Modifier.weight(1f)); GlassButton(t("حذف", "Remove"), null) { onSave("") } }
    }
}

@Composable
private fun Playback(s: Settings, set: ((Settings) -> Settings) -> Unit) {
    Group(t("پخش", "Playback")) {
        Line(t("ادامه از همان‌جا", "Resume where I stopped"), icon = R.drawable.ic_history, on = s.resume) { set { it.copy(resume = !it.resume) } }
        Line(t("پخش خودکار قسمت بعدی", "Play the next episode by itself"), icon = R.drawable.ic_next, on = s.autoNext) { set { it.copy(autoNext = !it.autoNext) } }
        Line(t("ادامهٔ صدا در پس‌زمینه", "Keep the sound in the background"), line = t("با خاموش شدن صفحه یا رفتن به برنامه‌ای دیگر", "When the screen turns off or you open another app"), icon = R.drawable.ic_headphones, on = s.background) { set { it.copy(background = !it.background) } }
        Line(t("پنجرهٔ شناور هنگام خروج", "Floating window when I leave"), icon = R.drawable.ic_pip, on = s.autoPip) { set { it.copy(autoPip = !it.autoPip) } }
        Line(t("رمزگشایی سخت‌افزاری", "Hardware decoding"), line = t("خنک‌تر و کم‌مصرف‌تر؛ اگر تصویر ایراد داشت خاموش کنید.", "Cooler and easier on the battery. Turn it off if the picture is wrong."), icon = R.drawable.ic_phone, on = s.hardware) { set { it.copy(hardware = !it.hardware) } }
    }
    Group(t("لمس", "Gestures")) {
        Line(t("حرکت انگشت روی تصویر", "Finger gestures on the picture"), line = t("بالا و پایین: نور و صدا. چپ و راست: جلو و عقب.", "Up and down for brightness and volume, sideways to seek."), icon = R.drawable.ic_phone, on = s.gestures) { set { it.copy(gestures = !it.gestures) } }
        Line(t("لرزش کوتاه", "Haptic feedback"), icon = R.drawable.ic_signal, on = s.haptics) { set { it.copy(haptics = !it.haptics) } }
        Choice(t("پرش با دو ضربه", "Double-tap skips"), listOf(5, 10, 15, 30).map { it to t("${Fa.num(it)} ثانیه", "$it s") }, s.seekStep) { v -> set { it.copy(seekStep = v) } }
        Choice(t("سرعت با نگه داشتن انگشت", "Speed while holding"), listOf(1.5f, 2f, 3f).map { it to Fa.num(it.toDouble(), 1) + "×" }, s.holdSpeed) { v -> set { it.copy(holdSpeed = v) } }
    }
}

@Composable
fun <T> Choice(title: String, options: List<Pair<T, String>>, now: T, over: Boolean = false, onPick: (T) -> Unit) = Column(Modifier.padding(horizontal = 16.dp, vertical = 9.dp)) {
    Txt(title, Type.item, if (over) Color.White else Nava.c.text); Spacer(Modifier.height(8.dp))
    androidx.compose.foundation.layout.FlowRow(horizontalArrangement = Arrangement.spacedBy(8.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) { options.forEach { (v, name) -> Chip(name, v == now, over = over) { onPick(v) } } }
}

@Composable
private fun PictureAndSound(app: AppUi, s: Settings, set: ((Settings) -> Settings) -> Unit) {
    Group(t("بهبود تصویر", "Picture enhancement")) { Enhance.entries.forEach { e -> Line(e.label, line = e.hint, chosen = Enhance.of(s.enhance) == e) { set { it.copy(enhance = e.id) } } } }
    if (Enhance.of(s.enhance) == Enhance.Manual) OwnLook(s.look) { l -> set { it.copy(look = l) } }
    Group(t("نور فضا", "Ambient light")) { Line(t("نور فیلم دور تصویر", "The film's light around the picture"), icon = R.drawable.ic_sparkle_line, on = s.ambient) { set { it.copy(ambient = !it.ambient) } } }
    Group(t("صدا", "Sound")) { SoundControls(s, false, set) }
}

@Composable
fun SoundControls(s: Settings, over: Boolean, set: ((Settings) -> Settings) -> Unit) {
    Choice(t("گفتار واضح", "Clear dialogue"), listOf("off" to t("خاموش", "Off"), "on" to t("روشن", "On"), "strong" to t("قوی", "Strong")), s.dialogue, over) { v -> set { it.copy(dialogue = v) } }
    Choice(t("یکدست کردن بلندی صدا", "Even loudness"), listOf("off" to t("خاموش", "Off"), "standard" to t("ملایم", "Gentle"), "night" to t("حالت شب", "Night mode")), s.loudness, over) { v -> set { it.copy(loudness = v) } }
    Choice(t("اکولایزر", "Equalizer"), SoundTools.PRESETS.map { it.second to t(it.first.first, it.first.second) }, s.equalizer.ifEmpty { List(10) { 0f } }, over) { v -> set { it.copy(equalizer = v) } }
    Row(Modifier.fillMaxWidth().padding(horizontal = 12.dp, vertical = 8.dp)) {
        SoundTools.BANDS.forEachIndexed { i, f ->
            Column(Modifier.weight(1f), horizontalAlignment = Alignment.CenterHorizontally) {
                Band(s.equalizer.getOrNull(i) ?: 0f, over) { v -> set { val now = it.equalizer.ifEmpty { List(10) { 0f } }; it.copy(equalizer = now.mapIndexed { j, x -> if (j == i) v else x }) } }
                Txt(if (f >= 1000) Fa.num((f / 1000).toInt()) + t(" ک", "k") else Fa.num(f.toInt()), Type.tiny, if (over) nava.player.ui.theme.Over.dim else Nava.c.dim)
            }
        }
    }
}

@Composable
private fun LibrarySettings(app: AppUi, s: Settings, set: ((Settings) -> Settings) -> Unit) {
    Group(t("اطلاعات فیلم‌ها", "Film information")) {
        Line(t("پوستر، امتیاز و داستان", "Posters, ratings and stories"), line = t("فقط نام فیلم فرستاده می‌شود: سریال به TVmaze، فیلم به IMDb یا TMDB.", "Only the title is sent: shows to TVmaze, films to IMDb or TMDB."), icon = R.drawable.ic_cloud, on = s.metadata) { set { it.copy(metadata = !it.metadata) } }
        if (s.metadata) KeyField(s.tmdbKey, t("کلید TMDB (اختیاری)", "TMDB key (optional)"), "https://www.themoviedb.org/settings/api") { v -> set { it.copy(tmdbKey = v) } }
    }
    Group(t("دسترسی", "Access")) {
        Line(t("ویدیوها و آهنگ‌ها", "Videos and songs"), icon = R.drawable.ic_film, value = if (app.canRead) t("مجاز", "Allowed") else t("اجازه بدهید", "Allow")) { app.askPermission() }
        if (android.os.Build.VERSION.SDK_INT >= 30) Line(t("زیرنویس‌های کنار فیلم", "Subtitle files beside films"), line = t("اندروید فایل زیرنویس را فقط با «دسترسی به همهٔ فایل‌ها» نشان می‌دهد. بدون آن هم می‌توانید زیرنویس را دستی باز کنید.", "Android shows subtitle files only with “all files access”. Without it you can still open one by hand."), icon = R.drawable.ic_captions, on = app.canReadAll) { app.askAllFiles() }
        Line(t("خواندن دوبارهٔ گوشی", "Read the phone again"), icon = R.drawable.ic_refresh) { app.graph.library.refresh(); app.say(t("کتابخانه تازه شد.", "The library is up to date."), R.drawable.ic_check) }
    }
}

@Composable
private fun Privacy(app: AppUi) {
    val context = LocalContext.current; var sure by remember { mutableStateOf(false) }
    Group(t("چه چیزی از گوشی بیرون می‌رود", "What leaves this phone")) {
        Line(t("هیچ آمار و حسابی در کار نیست", "No statistics, no account"), Modifier, line = t("نوا سروری ندارد و چیزی دربارهٔ شما جمع نمی‌کند.", "Nava has no server and collects nothing about you."), icon = R.drawable.ic_shield)
        Line(t("ترجمه", "Translation"), Modifier, line = t("متن زیرنویس به گوگل یا جمینای می‌رود، فقط وقتی ترجمه روشن است.", "Subtitle text goes to Google or Gemini, only while translation is on."), icon = R.drawable.ic_translate)
        Line(t("دوبلهٔ هم‌زمان", "Voice-over"), Modifier, line = t("خط ترجمه‌شده برای گویندهٔ مایکروسافت فرستاده می‌شود.", "The translated line goes to Microsoft's voice."), icon = R.drawable.ic_voice)
        Line(t("پوستر و زیرنویس آنلاین", "Posters and online subtitles"), Modifier, line = t("فقط نام فیلم؛ و برای جستجوی زیرنویس، اثر انگشت فایل.", "Only the title, and a fingerprint of the file when you search for subtitles."), icon = R.drawable.ic_cloud)
    }
    Group(t("پاک کردن", "Clearing")) {
        Line(t("پاک کردن تاریخچه", "Clear history"), line = t("جای توقف فیلم‌ها و عکس آخرین صحنه‌ها", "Where you stopped, and the pictures of those moments"), icon = R.drawable.ic_delete, danger = true) { sure = true }
        Line(t("پاک کردن ترجمه‌ها و زیرنویس‌های دانلودشده", "Clear saved translations and subtitles"), icon = R.drawable.ic_translate, danger = true) { listOf("translations", "subtitles").forEach { java.io.File(context.filesDir, it).deleteRecursively() }; app.say(t("پاک شد.", "Cleared."), R.drawable.ic_check) }
    }
    if (sure) Sheet({ sure = false }, t("تاریخچه پاک شود؟", "Clear the history?"), t("جای توقف همهٔ فیلم‌ها فراموش می‌شود. خود فیلم‌ها دست نمی‌خورند.", "Nava forgets where you stopped in every film. The films themselves aren't touched.")) {
        Row(Modifier.padding(horizontal = 20.dp, vertical = 10.dp), Arrangement.spacedBy(10.dp)) {
            MainButton(t("پاک شود", "Clear"), R.drawable.ic_delete, Modifier.weight(1f)) { app.graph.history.update { History() }; java.io.File(context.filesDir, "frames").deleteRecursively(); sure = false; app.say(t("تاریخچه پاک شد.", "History cleared."), R.drawable.ic_check) }
            GlassButton(t("بماند", "Keep it"), null, Modifier.weight(1f)) { sure = false }
        }
    }
}

/** How things are done, in the direction the interface runs. */
@Composable
private fun Guide(s: Settings) {
    @Composable fun Tip(icon: Int, title: String, text: String) = Row(Modifier.padding(horizontal = 16.dp, vertical = 11.dp), Arrangement.spacedBy(14.dp)) {
        Ic(icon, Nava.c.ink, 22.dp, Modifier.padding(top = 2.dp))
        Column(Modifier.weight(1f), Arrangement.spacedBy(2.dp)) { Txt(title, Type.item, modifier = Modifier.fillMaxWidth()); Txt(text, Type.small, Nava.c.dim, Modifier.fillMaxWidth()) }
    }
    val step = Fa.num(s.seekStep)
    Group(t("دست روی تصویر", "Fingers on the picture")) {
        Tip(R.drawable.ic_play_line, t("یک ضربه", "One tap"), t("دکمه‌ها را نشان می‌دهد یا پنهان می‌کند.", "Shows or hides the buttons."))
        // forward is on the side the film runs to
        Tip(R.drawable.ic_skip_forward, t("دو ضربه در کنار تصویر", "Two taps at the side"), t("سمت چپ $step ثانیه جلو و سمت راست $step ثانیه عقب می‌رود. ضربه‌های بعدی بیشتر می‌برند.", "The right side goes $step seconds forward, the left side $step seconds back. More taps go further."))
        Tip(R.drawable.ic_history, t("کشیدن به چپ یا راست", "Dragging sideways"), t("به چپ جلو و به راست عقب می‌رود، همان‌طور که نوار زمان پر می‌شود.", "Right goes forward and left goes back, the way the time line fills."))
        Tip(R.drawable.ic_brightness, t("کشیدن به بالا یا پایین", "Dragging up or down"), t("نیمهٔ چپ تصویر نور صفحه است و نیمهٔ راست صدا.", "The left half is the screen's brightness, the right half is the volume."))
        Tip(R.drawable.ic_speed, t("نگه داشتن انگشت", "Holding a finger"), t("تا وقتی انگشت روی تصویر است، فیلم با سرعت ${Fa.num(s.holdSpeed.toDouble(), 1)}× پخش می‌شود.", "The film plays at ${Fa.num(s.holdSpeed.toDouble(), 1)}× for as long as you hold."))
        Tip(R.drawable.ic_fullscreen, t("باز کردن دو انگشت", "Spreading two fingers"), t("تصویر کل صفحه را می‌گیرد؛ جمع کردن دو انگشت همهٔ کادر را نشان می‌دهد.", "The picture fills the screen; pinching shows the whole frame again."))
    }
    Group(t("زیرنویس و ترجمه", "Subtitles and translation")) {
        Tip(R.drawable.ic_translate, t("ترجمه هنگام تماشا", "Translation while you watch"), t("هنگام پخش، دکمهٔ زیرنویس را بزنید و ترجمه را روشن کنید. زبان ترجمه از زبان برنامه جداست.", "While a film plays, open the subtitles and turn translation on. Its language is separate from the app's."))
        Tip(R.drawable.ic_text, t("دو زبان با هم", "Two languages at once"), t("«نمایش متن اصلی زیر ترجمه» هر دو خط را کنار هم نشان می‌دهد.", "“Show the original under the translation” keeps both lines on the screen."))
        Tip(R.drawable.ic_sync, t("زیرنویس جلو یا عقب است", "Subtitles are early or late"), t("در بخش زیرنویس، زمان آن را جابه‌جا کنید.", "Move their timing in the subtitles panel."))
        Tip(R.drawable.ic_book, t("متن کامل", "The whole script"), t("همهٔ گفتگوها را پشت سر هم می‌بینید؛ با لمس هر خط، فیلم به همان‌جا می‌رود.", "Every line of dialogue in one list; tap one and the film goes there."))
    }
    Group(t("تلویزیون و لینک", "Live TV and links")) {
        Tip(R.drawable.ic_link, t("پخش از لینک", "Playing a link"), t("در صفحهٔ خانه «لینک» را بزنید و نشانی فیلم، پخش زنده یا فهرست M3U را بچسبانید.", "Tap “Link” on the home page and paste the address of a film, a live stream or an M3U list."))
        Tip(R.drawable.ic_add, t("فهرست خودتان", "Your own list"), t("در صفحهٔ تلویزیون، فهرست‌ها را باز کنید و «افزودن فهرست خودم» را بزنید.", "On the Live TV page, open the lists and tap “Add my own list”."))
        Tip(R.drawable.ic_heart, t("دلخواه‌ها", "Favourites"), t("انگشت را روی یک شبکه نگه دارید.", "Hold a finger on a channel."))
        Tip(R.drawable.ic_sparkle_line, t("کیفیت پخش زنده", "Quality of a live stream"), t("هنگام پخش، بخش کیفیت همهٔ کیفیت‌های شبکه را نشان می‌دهد. «خودکار» با سرعت اینترنت عوض می‌شود و تعویض، پخش را قطع نمی‌کند.", "While a channel plays, the quality panel lists every quality it has. “Auto” follows the speed of the internet, and a change does not interrupt the picture."))
        Tip(R.drawable.ic_history, t("برنامهٔ شبکه‌ها", "Programme guide"), t("اگر فهرست شما راهنمای برنامه (EPG) داشته باشد، برنامهٔ الان و بعدی زیر نام هر شبکه نوشته می‌شود.", "If your list comes with a programme guide (EPG), what is on now and next is written under each channel."))
    }
    Group(t("تصویر", "Picture")) {
        Tip(R.drawable.ic_sparkle_line, t("بهبود تصویر", "Enhancement"), t("هنگام پخش، بخش تصویر را باز کنید. «خودکار» با کیفیت فیلم و توان گوشی هماهنگ می‌شود و اگر گوشی داغ شود یا فریمی عقب بماند، خودش سبک‌تر می‌شود.", "Open the picture panel while a film plays. “Auto” follows the film's quality and the phone's power, and becomes lighter by itself when the phone gets hot or frames are lost."))
        Tip(R.drawable.ic_compare, t("مقایسه با تصویر اصلی", "Comparing with the original"), t("دکمهٔ بالای بخش تصویر را نگه دارید؛ تا وقتی انگشت روی آن است، فیلم بدون هیچ تغییری دیده می‌شود.", "Hold the button at the top of the picture panel: the film is shown untouched for as long as your finger rests there."))
        Tip(R.drawable.ic_pip, t("پنجرهٔ شناور", "Floating window"), t("با بیرون رفتن از برنامه، فیلم در پنجره‌ای کوچک ادامه می‌یابد.", "Leave the app and the film goes on in a small window."))
    }
}

@Composable
private fun About(app: AppUi) {
    Column(Modifier.fillMaxWidth().padding(vertical = 22.dp), horizontalAlignment = Alignment.CenterHorizontally) {
        EchoMark(Modifier.size(132.dp)); Spacer(Modifier.height(14.dp)); Txt(t("نوا", "Nava"), Type.hero); Txt(t("نسخهٔ ", "Version ") + Fa.ltr(BuildConfig.VERSION_NAME), Type.small, Nava.c.dim)
        Txt(t("هر فیلمی، به زبان خودتان", "Any film, in your own language"), Type.body, Nava.c.dim, Modifier.padding(top = 8.dp))
    }
    Group(null) {
        Line(t("صفحهٔ برنامه در گیت‌هاب", "Nava on GitHub"), icon = R.drawable.ic_globe) { app.browse("https://github.com/basiliemami1-art/nava-player") }
        Line(t("ساخته شده با", "Built with"), Modifier, line = Fa.ltr("mpv, FFmpeg, libass, Anime4K, ArtCNN, FSRCNNX, Vazirmatn, Fluent UI System Icons"), icon = R.drawable.ic_heart)
        Line(t("مجوزها و کد برنامه", "Licences and source code"), icon = R.drawable.ic_text, line = t("نرم‌افزار آزاد با مجوز ", "Free software under the ") + Fa.ltr("GNU GPL v3")) { app.browse("https://github.com/basiliemami1-art/nava-player/blob/main/android/THIRD-PARTY-NOTICES.md") }
    }
}

/** One band of the equalizer: up is louder. */
@Composable
private fun Band(value: Float, over: Boolean, onChange: (Float) -> Unit) {
    val c = Nava.c; val change by androidx.compose.runtime.rememberUpdatedState(onChange); val track = if (over) Color(0x33FFFFFF) else c.skin.bg4
    Spacer(Modifier.fillMaxWidth().height(116.dp).pointerInput(Unit) {
        fun at(y: Float) = (((0.5f - (y - 10.dp.toPx()) / (size.height - 20.dp.toPx())) * 24).coerceIn(-12f, 12f) * 2).roundToInt() / 2f
        awaitEachGesture { val d = awaitFirstDown(); d.consume(); change(at(d.position.y)); verticalDrag(d.id) { it.consume(); change(at(it.position.y)) } }
    }.drawBehind {
        val x = size.width / 2; val pad = 10.dp.toPx(); val h = size.height - 2 * pad; val y = pad + h * (0.5f - value / 24f); val w = 4.dp.toPx()
        drawRoundRect(track, Offset(x - w / 2, pad), Size(w, h), CornerRadius(w))
        drawRoundRect(Brush.verticalGradient(listOf(c.accent, c.accent2), pad, pad + h), Offset(x - w / 2, minOf(y, pad + h / 2)), Size(w, kotlin.math.abs(y - pad - h / 2)), CornerRadius(w))
        drawCircle(Color.White, 7.5.dp.toPx(), Offset(x, y)); drawCircle(c.accent, 3.dp.toPx(), Offset(x, y))
    })
}
