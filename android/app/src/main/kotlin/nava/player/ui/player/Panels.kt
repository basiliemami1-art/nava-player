package nava.player.ui.player

import android.net.Uri
import androidx.compose.foundation.background
import androidx.compose.foundation.gestures.awaitEachGesture
import androidx.compose.foundation.gestures.awaitFirstDown
import androidx.compose.foundation.gestures.waitForUpOrCancellation
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.key
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.core.content.FileProvider
import kotlinx.coroutines.launch
import androidx.compose.ui.semantics.onClick
import androidx.compose.ui.semantics.role
import androidx.compose.ui.semantics.semantics
import nava.player.R
import nava.player.core.Fa
import nava.player.core.Languages
import nava.player.core.Say
import nava.player.core.t
import nava.player.media.Kind
import nava.player.playback.Enhance
import nava.player.playback.PlayerState
import nava.player.subs.OnlineSubtitles
import nava.player.subs.SubtitleParser
import nava.player.subs.SubtitleSession
import nava.player.ui.home.ChannelLogo
import nava.player.ui.AppUi
import nava.player.ui.components.Chip
import nava.player.ui.components.Cover
import nava.player.ui.components.Empty
import nava.player.ui.components.Field
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Group
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.NamePlate
import nava.player.ui.components.NavaWave
import nava.player.ui.components.Picture
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Slide
import nava.player.ui.components.Txt
import nava.player.ui.components.artOf
import nava.player.ui.components.press
import nava.player.ui.settings.Choice
import nava.player.ui.settings.Labelled
import nava.player.ui.settings.SoundControls
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type
import java.util.Locale

enum class Panel(val icon: Int) {
    Quality(R.drawable.ic_signal), Text(R.drawable.ic_book), Subtitles(R.drawable.ic_captions), Sound(R.drawable.ic_equalizer), Picture(R.drawable.ic_sparkle_line), Pace(R.drawable.ic_speed), Queue(R.drawable.ic_queue), Info(R.drawable.ic_info);
    fun title(live: Boolean) = if (live && this == Queue) t("شبکه‌ها", "Channels") else label
    val label: String get() = when (this) {
        Quality -> t("کیفیت", "Quality"); Text -> t("متن فیلم", "Script"); Subtitles -> t("زیرنویس", "Subtitles"); Sound -> t("صدا", "Sound"); Picture -> t("تصویر", "Picture"); Pace -> t("سرعت و زمان", "Speed and time"); Queue -> t("صف پخش", "Queue"); Info -> t("مشخصات", "File details")
    }
}

/** The tools that make sense for what is playing now. */
fun panelsFor(s: PlayerState, subs: SubtitleSession): List<Panel> = buildList {
    if (s.isLive && s.queue.size > 1) add(Panel.Queue)
    if (s.isVideo && (s.isLive || s.qualities.size > 1)) add(Panel.Quality)
    if (subs.mode == SubtitleSession.Mode.Cues) add(Panel.Text)
    if (s.isVideo) { add(Panel.Subtitles) }
    add(Panel.Sound)
    if (s.isVideo) add(Panel.Picture)
    if (!s.isLive) add(Panel.Pace)
    if (!s.isLive && s.queue.size > 1) add(Panel.Queue)
    add(Panel.Info)
}

@Composable
fun PanelBody(panel: Panel, app: AppUi, state: PlayerState, position: State<Double>, modifier: Modifier = Modifier, below: Dp = 0.dp) = key(panel) {
    when (panel) {
        Panel.Text -> Script(app, position, modifier, below)
        Panel.Queue -> Queue(app, state, modifier, below)
        else -> Column(modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = below + 24.dp)) {
            when (panel) { Panel.Quality -> QualityPanel(app, state); Panel.Subtitles -> SubtitleTools(app, state); Panel.Sound -> SoundPanel(app, state); Panel.Picture -> PicturePanel(app, state); Panel.Pace -> PacePanel(app, state); else -> InfoPanel(app, state) }
        }
    }
}

@Composable
private fun SubtitleTools(app: AppUi, state: PlayerState) {
    val player = app.graph.player; val subs = player.subs; val s by app.graph.settings.state.collectAsState(); val scope = rememberCoroutineScope()
    var searching by remember { mutableStateOf(false) }; val target = Languages.target(s)
    if (searching) { Online(app, state) { searching = false }; return }
    Group(null) {
        Line(t("ترجمه به ${target.label}", "Translate into ${target.label}"), line = when { subs.needsNone -> t("این زیرنویس از پیش به همین زبان است.", "These subtitles are already in that language."); subs.status.isNotEmpty() && s.translate -> subs.status; subs.mode == SubtitleSession.Mode.Native && !s.translate -> t("با روشن شدن، نوا خودش زیرنویس را می‌نویسد.", "Nava draws the subtitles itself once this is on."); else -> null }, icon = R.drawable.ic_translate, on = s.translate) {
            app.graph.settings.update { it.copy(translate = !it.translate) }; state.subTracks.firstOrNull { it.id == state.sub }?.let { player.subtitle(it.id) }
        }
        if (subs.mode == SubtitleSession.Mode.Cues) Line(t("دوبلهٔ هم‌زمان", "Voice-over"), line = player.voice.problem.ifEmpty { t("گوینده ترجمه را روی فیلم می‌خواند.", "A voice reads the translation over the film.") }, icon = R.drawable.ic_voice, on = player.voice.on) { player.voice.toggle() }
    }
    Group(t("زیرنویس فیلم", "The film's subtitles")) {
        Line(t("خاموش", "Off"), chosen = state.sub == 0) { player.subtitle(0) }
        state.subTracks.forEach { x -> Line(x.label, line = listOfNotNull(if (x.external) t("فایل جدا", "Separate file") else null, if (!x.isText) t("تصویری", "Picture-based") else null, if (x.forced) t("فقط خط‌های ضروری", "Forced lines only") else null).joinToString(Fa.SEP), chosen = state.sub == x.id, raw = true) { player.subtitle(x.id) } }
        Line(t("باز کردن فایل زیرنویس", "Open a subtitle file"), icon = R.drawable.ic_file) { app.pickSubtitle() }
        if (s.openSubtitles && !state.isLive) Line(t("جستجوی آنلاین", "Search online"), icon = R.drawable.ic_search) { searching = true }
    }
    if (state.sub != 0) Group(t("هماهنگی", "Timing")) { Delay(player.subDelay, 0.25f) { player.shiftSubtitles(it) } }
    if (subs.mode == SubtitleSession.Mode.Cues) Group(t("ظاهر", "Look")) {
        Labelled(t("اندازه", "Size"), Fa.percent(s.subScale.toDouble())) { Slide(s.subScale, { v -> app.graph.settings.update { it.copy(subScale = v) } }, range = 0.6f..1.9f, label = t("اندازه", "Size")) }
        Labelled(t("فاصله از پایین", "Distance from the bottom"), Fa.percent(s.subBottom.toDouble())) { Slide(s.subBottom, { v -> app.graph.settings.update { it.copy(subBottom = v) } }, range = 0f..0.35f, label = t("فاصله از پایین", "Distance from the bottom")) }
        if (s.translate) Line(t("متن اصلی زیر ترجمه", "Original under the translation"), on = s.showOriginal) { app.graph.settings.update { it.copy(showOriginal = !it.showOriginal) } }
        val context = LocalContext.current
        Line(t("فرستادن زیرنویس دوزبانه", "Share both languages as a file"), icon = R.drawable.ic_share) {
            scope.launch { val f = java.io.File(context.cacheDir, (state.entry?.title ?: "nava").replace(Regex("[^\\w\\- \u0600-\u06FF]"), "") + ".srt"); f.writeText(subs.export()); app.share(FileProvider.getUriForFile(context, context.packageName + ".files", f), "application/x-subrip") }
        }
    }
}

@Composable
private fun Delay(now: Float, step: Float, onShift: (Float) -> Unit) = Row(Modifier.fillMaxWidth().padding(horizontal = 14.dp, vertical = 8.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
    GlassButton(t("زودتر", "Earlier"), R.drawable.ic_remove, Modifier.weight(1f)) { onShift(-step) }
    Column(Modifier.width(74.dp).press { onShift(0f) }, horizontalAlignment = Alignment.CenterHorizontally) { Txt(Fa.ltr(Fa.digits(if (now == 0f) "0" else String.format(Locale.ROOT, "%+.2f", now))), Type.title, if (now == 0f) Nava.c.dim else Nava.c.ink); Txt(if (now == 0f) t("ثانیه", "seconds") else t("صفر شود", "Reset"), Type.tiny, Nava.c.dim) }
    GlassButton(t("دیرتر", "Later"), R.drawable.ic_add, Modifier.weight(1f)) { onShift(step) }
}

@Composable
private fun Online(app: AppUi, state: PlayerState, onDone: () -> Unit) {
    val scope = rememberCoroutineScope(); val s by app.graph.settings.state.collectAsState(); val target = Languages.target(s)
    var query by remember { mutableStateOf(state.entry?.title ?: "") }; var found by remember { mutableStateOf<List<OnlineSubtitles.Found>?>(null) }; var busy by remember { mutableStateOf(false) }; var problem by remember { mutableStateOf<Say?>(null) }; var getting by remember { mutableStateOf("") }
    fun search() { scope.launch { busy = true; problem = null; runCatching { OnlineSubtitles.search(query, state.entry, app.graph.player.fingerprint(), target) }.onSuccess { found = it }.onFailure { problem = Say("OpenSubtitles جواب نداد؛ کمی بعد دوباره امتحان کنید.", "OpenSubtitles didn't answer. Try again in a moment.") }; busy = false } }
    LaunchedEffect(Unit) { search() }
    Column(Modifier.padding(horizontal = 16.dp), Arrangement.spacedBy(10.dp)) {
        Row(Modifier.press(scale = 0.98f, onClick = onDone).padding(vertical = 8.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) { Ic(R.drawable.ic_back, Nava.c.ink, 17.dp); Txt(t("برگشت به زیرنویس‌ها", "Back to subtitles"), Type.label, Nava.c.ink) }
        Field(query, { query = it }, t("نام فیلم به انگلیسی", "The film's name"), icon = R.drawable.ic_search, action = androidx.compose.ui.text.input.ImeAction.Search, onAction = { search() })
    }
    when {
        busy -> Box(Modifier.fillMaxWidth().height(140.dp), Alignment.Center) { NavaWave(Modifier.size(64.dp, 34.dp)) }
        problem != null -> Txt(problem?.text ?: "", Type.body, Nava.c.dim, Modifier.padding(22.dp))
        found?.isEmpty() == true -> Txt(t("زیرنویسی پیدا نشد. نام فیلم را کوتاه‌تر بنویسید.", "No subtitles found. Try a shorter name."), Type.body, Nava.c.dim, Modifier.padding(22.dp))
        else -> found?.let { list ->
            Group(null) {
                list.take(40).forEach { f ->
                    Line(f.name, line = listOfNotNull(Languages.nameOf(f.language) ?: f.languageName, if (f.exact) t("برای همین فایل", "Made for this file") else null, Fa.count(f.downloads, "دانلود", "download")).joinToString(Fa.SEP), chosen = f.exact, raw = true, trailing = if (getting == f.url) ({ NavaWave(Modifier.size(22.dp, 16.dp), 4) }) else null) {
                        scope.launch { getting = f.url; runCatching { app.graph.player.addOnline(f) }.onSuccess { onDone() }.onFailure { problem = Say("دانلود نشد؛ دوباره امتحان کنید.", "It couldn't be downloaded. Try again.") }; getting = "" }
                    }
                }
            }
        }
    }
}

@Composable
private fun SoundPanel(app: AppUi, state: PlayerState) {
    val player = app.graph.player; val s by app.graph.settings.state.collectAsState(); var boost by remember { mutableFloatStateOf(player.boosted.toFloat()) }
    if (state.audioTracks.size > 1) Group(t("صدای فیلم", "Audio track")) { state.audioTracks.forEach { x -> Line(x.label, line = listOfNotNull(Fa.ltr(x.codec.uppercase()), when (x.channels) { 0 -> null; 1 -> t("تک‌کاناله", "Mono"); 2 -> t("استریو", "Stereo"); else -> Fa.ltr("${x.channels - 1}.1") }).joinToString(Fa.SEP), chosen = state.audio == x.id, raw = true) { player.audioTrack(x.id) } } }
    Group(null) {
        Labelled(t("تقویت صدا", "Louder than the file"), Fa.percent(boost / 100.0)) { Slide(boost, { boost = it; player.boost(it.toDouble()) }, range = 50f..150f, label = t("تقویت صدا", "Louder than the file")) }
        SoundControls(s, false) { app.graph.settings.update(it) }
    }
    if (state.isVideo && !state.isLive) Group(t("هماهنگی صدا و تصویر", "Sound against picture")) { Delay(player.audioDelay, 0.05f) { player.shiftAudio(it) } }
}

@Composable
private fun PicturePanel(app: AppUi, state: PlayerState) {
    val player = app.graph.player; val c = Nava.c
    if (player.enhance != Enhance.Off || player.adjustments.any { it.value != 0 }) {
        // held down, the film shows itself as it is
        Row(Modifier.padding(horizontal = 16.dp, vertical = 6.dp).fillMaxWidth().clip(RoundedCornerShape(50)).background(if (player.comparing) c.soft else c.glass).pointerInput(Unit) { awaitEachGesture { awaitFirstDown().consume(); player.compare(true); waitForUpOrCancellation(); player.compare(false) } }.semantics(mergeDescendants = true) { role = androidx.compose.ui.semantics.Role.Button; onClick { player.compare(!player.comparing); true } }.heightIn(min = 50.dp).padding(horizontal = 20.dp), Arrangement.spacedBy(10.dp, Alignment.CenterHorizontally), Alignment.CenterVertically) {
            Ic(R.drawable.ic_compare, if (player.comparing) c.ink else c.text, 20.dp); Txt(if (player.comparing) t("تصویر اصلی", "The original") else t("نگه دارید تا تصویر اصلی را ببینید", "Hold to see the original"), Type.item, if (player.comparing) c.ink else c.text)
        }
    }
    if (player.enhance != Enhance.Off) PictureNow(player, state)
    Group(t("بهبود تصویر", "Enhance")) {
        Enhance.entries.filter { !it.special }.forEach { e -> Line(e.label, line = e.hint, chosen = player.enhance == e) { player.enhance(e) } }
    }
    if (player.enhance == Enhance.Manual) { val s by app.graph.settings.state.collectAsState(); OwnLook(s.look) { l -> app.graph.settings.update { it.copy(look = l) } } }
    Group(t("برای نقاشی متحرک و فیلم کهنه", "For animation and old films")) { Enhance.entries.filter { it.special }.forEach { e -> Line(e.label, line = e.hint, chosen = player.enhance == e) { player.enhance(e) } } }
    Group(t("اندازهٔ تصویر", "Size")) { Choice(t("قاب", "Fit"), listOf("fit" to t("کامل", "Whole"), "fill" to t("پر کردن صفحه", "Fill"), "stretch" to t("کشیده", "Stretch")), player.zoom) { player.zoom(it) } }
    Group(t("نور و رنگ", "Light and colour")) {
        for ((id, name) in listOf("brightness" to t("روشنایی", "Brightness"), "contrast" to t("کنتراست", "Contrast"), "saturation" to t("شدت رنگ", "Saturation"), "gamma" to t("گاما", "Gamma"))) {
            val v = player.adjustments[id] ?: 0
            Labelled(name, Fa.ltr(Fa.digits(if (v > 0) "+$v" else "$v"))) { Slide(v.toFloat(), { player.adjust(id, it.toInt()) }, range = -50f..50f, label = name, mark = 0.5f) }
        }
        Line(t("صاف کردن پله‌های رنگ", "Smooth colour banding"), line = t("برای آسمان‌ها و سایه‌های پله‌پله", "For skies and shadows that show steps"), on = player.smooth) { player.deband(!player.smooth) }
        Line(t("برگشت به حالت اول", "Back to normal"), icon = R.drawable.ic_restart) { player.resetPicture() }
    }
}

@Composable
private fun PacePanel(app: AppUi, state: PlayerState) {
    val player = app.graph.player; var now by remember { mutableLongStateOf(System.currentTimeMillis()) }
    LaunchedEffect(player.sleepAt) { while (player.sleepAt != null) { now = System.currentTimeMillis(); kotlinx.coroutines.delay(5000) } }
    Group(null) {
        Labelled(t("سرعت پخش", "Speed"), Fa.num(state.speed, 2) + "×") { Slide(state.speed.toFloat(), { player.speed((it * 20).toInt() / 20.0) }, range = 0.25f..3f, label = t("سرعت پخش", "Speed")) }
        Choice(t("سرعت‌های آماده", "Presets"), listOf(0.75, 1.0, 1.25, 1.5, 2.0).map { it to Fa.num(it, 2) + "×" }, state.speed) { player.speed(it) }
    }
    Group(t("تکرار", "Repeat")) {
        Line(when { state.loopA == null -> t("تکرار یک تکه: شروع همین‌جا", "Loop a part: start here"); state.loopB == null -> t("پایان تکه همین‌جا", "End the part here"); else -> t("تکرار تکه را بردار", "Stop looping the part") }, line = state.loopA?.let { a -> Fa.ltr(Fa.time(a) + " – " + (state.loopB?.let { Fa.time(it) } ?: "…")) } ?: t("برای تمرین یک جمله یا دیدن دوبارهٔ یک صحنه", "To practise a line or watch a scene again"), icon = R.drawable.ic_loop_ab, chosen = state.loopB != null) { player.loopMark() }
        Choice(t("در پایان", "At the end"), listOf(0 to t("ادامهٔ صف", "Go on"), 1 to t("تکرار صف", "Repeat the queue"), 2 to t("تکرار همین", "Repeat this")), state.repeat) { player.repeat(it) }
    }
    Group(t("خواب", "Sleep timer")) {
        val left = player.sleepAt?.let { ((it - now) / 60000.0).coerceAtLeast(0.0) }
        if (left != null) Line(t("تا خاموشی: ${Fa.duration(left * 60)}", "Stops in ${Fa.duration(left * 60)}"), line = t("صدا آرام‌آرام کم می‌شود.", "The sound fades out gently."), icon = R.drawable.ic_moon)
        Choice(t("خاموش شود", "Stop playing"), listOf(0 to t("هیچ‌وقت", "Never")) + listOf(15, 30, 45, 60, 90).map { it to t("${Fa.num(it)} دقیقه", "$it min") } + (-1 to t("پایان همین", "When this ends")), if (player.sleepAtEnd) -1 else if (player.sleepAt == null) 0 else 1) { player.sleep(it); now = System.currentTimeMillis() }
    }
    if (state.chapters.size > 1) Group(t("بخش‌ها", "Chapters")) { state.chapters.forEachIndexed { i, (name, at) -> Line(name.ifBlank { t("بخش ${Fa.num(i + 1)}", "Chapter ${i + 1}") }, value = Fa.time(at), raw = true) { player.seek(at) } } }
}

@Composable
private fun InfoPanel(app: AppUi, state: PlayerState) {
    val e = state.entry ?: return
    val rows = buildList {
        add(t("نام", "Name") to e.name)
        if (e.folder.isNotEmpty() && e.kind != Kind.Channel) add(t("پوشه", "Folder") to e.folder)
        if (state.width > 0) add(t("تصویر", "Picture") to "${state.width}×${state.height}" + if (state.fps > 0) "  ${"%.3f".format(Locale.ROOT, state.fps).trimEnd('0').trimEnd('.')} fps" else "")
        if (state.codec.isNotEmpty()) add(t("کدک", "Codec") to state.codec)
        if (state.isVideo) add(t("رمزگشایی", "Decoding") to if (state.hardware.isEmpty() || state.hardware == "no") t("نرم‌افزاری", "Software") else t("سخت‌افزاری", "Hardware") + " (${state.hardware})")
        state.audioTracks.firstOrNull { it.id == state.audio }?.let { add(t("صدا", "Audio") to it.codec.uppercase() + if (it.channels > 0) "  ${it.channels}ch" else "") }
        if (state.isLive) add(t("نوع پخش", "Kind of stream") to t("زنده", "Live") + if (state.window > 0) t("، با ${Fa.duration(state.window)} گذشته", ", with the last ${Fa.duration(state.window)}") else "")
        if (state.isLive && state.behind > 0) add(t("فاصله تا لحظهٔ پخش", "Behind the station") to Fa.duration(state.behind))
        if (state.duration > 0) add(t("مدت", "Length") to Fa.time(state.duration))
        if (e.size > 0) add(t("حجم", "Size") to Fa.size(e.size))
    }
    Group(null) { rows.forEach { (k, v) -> Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp)) { Txt(k, Type.tiny, Nava.c.dim); Txt(v, Type.item, raw = true, modifier = Modifier.fillMaxWidth()) } } }
}

@Composable
private fun Queue(app: AppUi, state: PlayerState, modifier: Modifier, below: Dp) {
    val list = rememberLazyListState(maxOf(0, state.index - 2)); val c = Nava.c
    LazyColumn(modifier.fillMaxSize(), list, PaddingValues(top = 8.dp, bottom = below + 8.dp)) {
        itemsIndexed(state.queue, { i, e -> "$i:${e.uri}" }) { i, e ->
            val on = i == state.index
            Row(Modifier.fillMaxWidth().press(scale = 0.985f) { app.graph.player.jump(i) }.padding(horizontal = 12.dp, vertical = 3.dp).clip(RoundedCornerShape(14.dp)).background(if (on) c.soft else androidx.compose.ui.graphics.Color.Transparent).padding(8.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                when (e.kind) {
                    Kind.Audio -> Cover(e, 46.dp)
                    Kind.Channel -> ChannelLogo(e, Modifier.size(78.dp, 46.dp), inset = 7.dp)
                    else -> Box(Modifier.size(78.dp, 46.dp).clip(RoundedCornerShape(9.dp)).background(c.raised)) { Picture(artOf(e), "q:" + e.uri, Modifier.fillMaxSize()) { NamePlate(e.title, R.drawable.ic_play) } }
                }
                Column(Modifier.weight(1f)) {
                    val p = e.parsed
                    Txt(if (p?.isSeries == true) p.episodeTitle ?: nava.player.media.MediaEntry.episodeLabel(p) else e.title, Type.item, if (on) c.ink else c.text, lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
                    Txt(if (p?.isSeries == true && p.episodeTitle != null) nava.player.media.MediaEntry.episodeLabel(p) else underName(app, e), Type.small, c.dim, lines = 1, modifier = Modifier.fillMaxWidth())
                }
                if (on && !state.paused) NavaWave(Modifier.size(18.dp, 15.dp), 4) else if (e.seconds > 0) Txt(Fa.time(e.seconds), Type.small, c.dim)
            }
        }
    }
}

/** The whole text of the film, following it. A touched line plays from there. */
@Composable
fun Script(app: AppUi, position: State<Double>, modifier: Modifier = Modifier, below: Dp = 0.dp) {
    val player = app.graph.player; val subs = player.subs; val c = Nava.c; val s by app.graph.settings.state.collectAsState(); val list = rememberLazyListState()
    var query by remember { mutableStateOf("") }; var finding by remember { mutableStateOf(false) }
    val now by remember(subs.cues) { derivedStateOf { SubtitleParser.lastStarted(subs.cues, position.value - player.subDelay) } }
    // one and the same list for the numbers and the lines: the next film may empty the live one while this page is still drawn
    val cues = subs.cues
    val shown = remember(cues, query, subs.translated.size.takeIf { query.isNotEmpty() }) { cues.indices.filter { query.isBlank() || cues[it].text.contains(query, true) || subs.translated[it]?.contains(query, true) == true } }
    var touched by remember { mutableLongStateOf(0L) }
    LaunchedEffect(now, query) { if (query.isBlank() && now >= 0 && !list.isScrollInProgress && System.currentTimeMillis() > touched) { val h = list.layoutInfo.viewportSize.height; list.animateScrollToItem(now, -(h * 0.30f).toInt()) } }
    LaunchedEffect(list) { androidx.compose.runtime.snapshotFlow { list.firstVisibleItemIndex }.collect { if (query.isBlank() && list.isScrollInProgress) shown.getOrNull(it)?.let(subs::lookAt) } }
    Column(modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth().padding(start = 20.dp, end = 10.dp), verticalAlignment = Alignment.CenterVertically) {
            if (finding) Field(query, { query = it }, t("جستجو در متن فیلم", "Search the script"), Modifier.weight(1f), R.drawable.ic_search)
            else Txt(if (s.translate && !subs.needsNone) subs.status.ifEmpty { t("ترجمه", "Translation") } else Fa.count(subs.cues.size, "خط", "line"), Type.small, if (subs.failed) c.danger else c.dim, Modifier.weight(1f), 1)
            RoundButton(if (finding) R.drawable.ic_close else R.drawable.ic_search, t("جستجو", "Search"), size = 42.dp, glyph = 18.dp, plain = true) { finding = !finding; query = "" }
        }
        LazyColumn(Modifier.fillMaxSize().pointerInput(Unit) { awaitEachGesture { awaitFirstDown(false); touched = System.currentTimeMillis() + 6000 } }, list, PaddingValues(top = 4.dp, bottom = below + 60.dp)) {
            itemsIndexed(shown, { _, i -> i }) { _, i ->
                val on = i == now; val cue = cues[i]; val mine = if (s.translate) subs.translated[i] else null
                Row(Modifier.fillMaxWidth().press(scale = 0.985f) { player.seek(cue.start + player.subDelay); touched = 0 }.padding(horizontal = 12.dp).clip(RoundedCornerShape(14.dp)).background(if (on) c.soft else androidx.compose.ui.graphics.Color.Transparent).padding(horizontal = 10.dp, vertical = 8.dp), Arrangement.spacedBy(12.dp)) {
                    Txt(Fa.time(cue.start), Type.tiny, if (on) c.ink else c.dim, Modifier.width(46.dp).padding(top = 4.dp), 1)
                    Column(Modifier.weight(1f)) {
                        Txt((mine ?: cue.text).replace('\n', ' '), if (on) Type.title else Type.body, if (on) c.text else c.text.copy(alpha = 0.86f), raw = true, modifier = Modifier.fillMaxWidth())
                        if (mine != null && s.showOriginal) Txt(cue.text.replace('\n', ' '), Type.small, c.dim, raw = true, modifier = Modifier.fillMaxWidth(), align = null)
                    }
                }
            }
        }
    }
}
