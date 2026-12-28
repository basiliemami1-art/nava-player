package nava.player.ui.home

import nava.player.ui.theme.Motion
import nava.player.ui.theme.LocalTokens
import nava.player.ui.theme.Between
import nava.player.ui.components.panes
import nava.player.ui.components.ResumeButton
import nava.player.ui.components.Monogram
import nava.player.ui.components.Facts
import nava.player.ui.components.Chip
import nava.player.ui.StageLight
import kotlinx.coroutines.launch
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.clickable
import androidx.compose.foundation.border
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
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
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.pager.PagerState
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import nava.player.R
import nava.player.ui.components.NavaWave
import nava.player.tv.Programme
import androidx.compose.foundation.layout.BoxScope
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.HistoryEntry
import nava.player.media.Kind
import nava.player.media.Library
import nava.player.media.MediaEntry
import nava.player.media.Palette
import nava.player.media.Title
import nava.player.tv.Channel
import nava.player.ui.AppUi
import nava.player.ui.LocalApp
import nava.player.ui.Screen
import nava.player.ui.components.Badge
import nava.player.ui.components.EchoMark
import nava.player.ui.components.Empty
import nava.player.ui.components.FrameCard
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Ic
import nava.player.ui.components.MainButton
import nava.player.ui.components.NamePlate
import nava.player.ui.components.Picture
import nava.player.ui.components.Poster
import nava.player.ui.components.ProgressLine
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Section
import nava.player.ui.components.Txt
import nava.player.ui.components.artOf
import nava.player.ui.components.card
import nava.player.ui.components.melt
import nava.player.ui.components.meltSides
import nava.player.ui.components.press
import nava.player.ui.components.rememberInfo
import nava.player.ui.library.EntrySheet
import nava.player.ui.library.sharedPoster
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type
import kotlin.math.absoluteValue

@Composable
fun HomePage(bottom: Dp) {
    val app = LocalApp.current
    val history by app.graph.history.state.collectAsState(); val content by app.graph.library.content.collectAsState()
    val watched = remember(history) { history.items.filter { it.entry.kind != Kind.Channel } }
    val stage = remember(watched, content) { stage(watched, content) }
    val nextUp = remember(watched, content) { nextUp(watched, content) }
    val channels = remember(history) { history.items.filter { it.entry.kind == Kind.Channel }.take(12) }
    val fresh = remember(content) { content.titles.filter { it.recognised }.take(14).ifEmpty { content.titles.take(14) } }
    var menu by remember { mutableStateOf<HistoryEntry?>(null) }
    val density = LocalDensity.current; val window = LocalWindowInfo.current.containerSize
    val wide = window.width > window.height * 0.9f
    val height = with(density) { if (wide) (window.height * 0.86f).toDp().coerceIn(320.dp, 620.dp) else minOf(window.height * 0.74f, window.width * 1.66f).toDp() }

    LazyColumn(Modifier.fillMaxSize(), app.home, PaddingValues(bottom = bottom)) {
        item("top") {
            if (stage.isEmpty()) First(app, height, content)
            else Stage(app, stage, height, wide)
        }
        item("ways") { Ways(app, content, watched) }
        if (nextUp.isNotEmpty()) {
            item("next title") { Section(t("قسمت بعدی", "Next episode")) }
            item("next") { LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) { items(nextUp, { it.uri }) { e -> FrameCard(e, Modifier.width(232.dp)) { app.play(e) } } } }
        }
        // what the stage already offers is not said twice
        val rest = watched.filter { h -> stage.none { it.past?.entry?.uri == h.entry.uri } }
        if (rest.isNotEmpty()) {
            item("past title") { Section(t("تازه دیده‌اید", "Recently watched")) }
            item("past") { LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) { items(rest.take(20), { it.entry.uri }) { h -> FrameCard(h.entry, Modifier.width(232.dp), h, onLong = { menu = h }) { app.resume(h) } } } }
        }
        if (fresh.isNotEmpty()) {
            item("new title") { Section(t("تازه در گوشی", "New on this phone"), more = t("همه", "All")) { app.go(Screen.LibraryPage) } }
            item("new") {
                LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    items(fresh, { it.key }) { title -> Box(Modifier.width(128.dp).press { app.go(Screen.Details(title.key, "home")) }) { Poster(title, Modifier.sharedPoster("home", title.key), small = true) } }
                }
            }
        }
        if (channels.isNotEmpty()) {
            item("tv title") { Section(t("شبکه‌هایی که دیده‌اید", "Channels you watched"), more = t("تلویزیون", "Live TV")) { app.go(Screen.Tv) } }
            item("tv") { LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) { items(channels, { it.entry.uri }) { h -> ChannelTile(h.entry, Modifier.width(132.dp)) { app.play(listOf(h.entry)) } } } }
        }
    }
    menu?.let { h -> EntrySheet(h.entry, h, onClose = { menu = null }) }
}

/** One picture of the stage: something to go on with, or something new. */
class Slide(val entry: MediaEntry, val past: HistoryEntry?, val title: Title?)

private fun stage(watched: List<HistoryEntry>, content: Library.Content): List<Slide> {
    val titles = content.titles.associateBy { it.key }; val out = ArrayList<Slide>(); val seen = HashSet<String>()
    for (h in watched) if (h.entry.kind == Kind.Video && !h.finished && h.progress < 0.95f && seen.add(h.entry.groupKey) && out.size < 4) out += Slide(h.entry, h, titles[h.entry.groupKey])
    val done = watched.mapTo(HashSet()) { it.entry.groupKey }
    for (title in content.titles) if (out.size < 5 && title.recognised && title.key !in done && seen.add(title.key)) out += Slide(title.cover, null, title)
    if (out.isEmpty()) content.titles.take(3).forEach { out += Slide(it.cover, null, it) }
    return out
}

private fun nextUp(watched: List<HistoryEntry>, content: Library.Content): List<MediaEntry> {
    val titles = content.titles.filter { it.isSeries }.associateBy { it.key }; val seen = HashSet<String>(); val by = watched.associateBy { it.entry.uri }
    return watched.filter { it.entry.parsed?.isSeries == true && seen.add(it.entry.groupKey) && it.finished }.mapNotNull { h ->
        val items = titles[h.entry.groupKey]?.items ?: return@mapNotNull null
        items.getOrNull(items.indexOfFirst { it.uri == h.entry.uri } + 1)?.takeIf { by[it.uri]?.finished != true && it.uri != h.entry.uri }
    }.take(10)
}

@Composable
private fun Stage(app: AppUi, slides: List<Slide>, height: Dp, wide: Boolean) {
    val pager = rememberPagerState { slides.size }; val scope = rememberCoroutineScope()
    val lights = remember(slides) { androidx.compose.runtime.mutableStateMapOf<Int, Palette.Light>() }
    val at = pager.settledPage.coerceIn(slides.indices); val tall = with(LocalDensity.current) { height.toPx() }
    LaunchedEffect(at, lights[at]) { lights[at]?.let { app.light = it } }
    // the room takes its light from the finger itself: between two films it has the colours of both
    val room = remember(slides, tall) {
        StageLight({ lights.values.toList() }, {
            val now = pager.currentPage; val off = pager.currentPageOffsetFraction; val one = lights[now]; val two = lights[now + if (off > 0) 1 else -1]
            if (one == null) null else Between(one, if (off == 0f || two == null) one else two, off.absoluteValue)
        }) {
            // it falls from the foot of the picture, and stays at the top of the page when the picture has gone
            val list = app.home; val gone = if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset.toFloat() else tall
            tall * 0.56f - gone * 0.62f
        }
    }
    DisposableEffect(room) { app.stages[Screen.Home] = room; onDispose { app.stages.remove(Screen.Home) } }
    Box(Modifier.fillMaxWidth().height(height)) {
        HorizontalPager(pager, Modifier.fillMaxSize(), beyondViewportPageCount = 1, key = { slides[it.coerceIn(slides.indices)].entry.uri }) { i ->
            CompositionLocalProvider(LocalTokens provides Nava.c.lit(lights[i])) { StagePicture(app, slides[i], pager, i, wide, lights[i], if (slides.size > 1) 74.dp else 14.dp) { lights[i] = it } }
        }
        TopBar(app, Modifier.align(Alignment.TopCenter))
        if (slides.size > 1) Reel(slides, pager, lights, Modifier.align(Alignment.BottomStart).padding(start = 22.dp, end = 22.dp, bottom = 10.dp)) { scope.launch { pager.animateScrollToPage(it, animationSpec = Motion.soft()) } }
    }
}

/** The films of the stage as a strip of film: which one is on, and what else there is. */
@Composable
private fun Reel(slides: List<Slide>, pager: PagerState, lights: Map<Int, Palette.Light>, modifier: Modifier, onPick: (Int) -> Unit) = Row(modifier.height(46.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) {
    slides.forEachIndexed { i, slide ->
        val on = i == pager.currentPage; val w by animateDpAsState(if (on) 78.dp else 42.dp, Motion.quick(), label = "reel"); val shape = RoundedCornerShape(11.dp)
        val rim = Nava.c.lit(lights[i]).accent
        Box(Modifier.press(label = slide.entry.title, scale = 0.92f, focus = shape) { onPick(i) }.size(w, 44.dp).clip(shape).background(Nava.c.raised).then(if (on) Modifier.border(1.5.dp, rim, shape) else Modifier)) {
            Picture(artOf(slide.entry, rememberInfo(slide.entry.groupKey), slide.past?.frame ?: ""), "reel:" + slide.entry.uri, Modifier.fillMaxSize().graphicsLayer { alpha = if (on) 1f else 0.62f }) { NamePlate(slide.entry.title, R.drawable.ic_film) }
        }
    }
}

@Composable
private fun StagePicture(app: AppUi, slide: Slide, pager: PagerState, index: Int, wide: Boolean, light: Palette.Light?, below: Dp, onLight: (Palette.Light) -> Unit) {
    val c = Nava.c; val e = slide.entry; val info = rememberInfo(e.groupKey); val past = slide.past
    LaunchedEffect(slide.title?.key, nava.player.core.Lang.fa) { slide.title?.let(app.graph.metadata::want) }
    val page = c.night; val side = if (nava.player.ui.components.rtl) -1 else 1
    val open = { if (slide.title != null) app.go(Screen.Details(slide.title.key, "stage")) else if (past != null) app.resume(past) else app.play(e) }
    Box(Modifier.fillMaxSize().clip(androidx.compose.ui.graphics.RectangleShape).clickable(null, null, onClickLabel = t("جزئیات", "Details"), onClick = open)) {
        // the picture lags behind the finger, and behind the page when it scrolls: it is further away than the words on it
        Box(Modifier.fillMaxSize().then(if (slide.title != null) Modifier.sharedPoster("stage", slide.title.key) else Modifier).then(if (wide) Modifier.melt(0.52f).meltSides() else Modifier.panes(light) { val y = if (app.home.firstVisibleItemIndex == 0) app.home.firstVisibleItemScrollOffset else 0; 0.50f - y / 3400f })) {
            Picture(
                artOf(e, info, past?.frame ?: ""), if (past?.frame.isNullOrEmpty()) e.uri else "w:" + e.uri,
                Modifier.fillMaxSize().graphicsLayer {
                    val off = (pager.currentPage - index) + pager.currentPageOffsetFraction
                    translationX = off * size.width * 0.32f * side
                    if (app.home.firstVisibleItemIndex == 0) { val y = app.home.firstVisibleItemScrollOffset; translationY = y * 0.38f; val k = 1.04f + y / size.height * 0.10f; scaleX = k; scaleY = k }
                }, onLight = onLight,
            ) { NamePlate(e.title, R.drawable.ic_film) }
        }
        Spacer(Modifier.fillMaxSize().then(if (wide) Modifier.meltSides() else Modifier).background(Brush.verticalGradient(0f to page.copy(alpha = if (c.light) 0.70f else 0.50f), 0.15f to page.copy(alpha = 0f), 0.48f to page.copy(alpha = 0f), 0.70f to page.copy(alpha = if (c.light) 0.72f else 0.40f), 0.90f to page.copy(alpha = if (c.light) 0.60f else 0.34f), 1f to page.copy(alpha = 0f))))
        Column(
            Modifier.align(Alignment.BottomStart).widthIn(max = 620.dp).padding(start = 22.dp, end = 22.dp, bottom = below).graphicsLayer { val off = (pager.currentPage - index) + pager.currentPageOffsetFraction; alpha = 1f - (off.absoluteValue * 1.7f).coerceIn(0f, 1f) },
        ) {
            val name = info?.name?.takeIf { it.isNotEmpty() } ?: e.title
            Txt(name, Type.fit(name), lines = 2, raw = true, shadow = !c.light, modifier = Modifier.fillMaxWidth())
            Facts(Modifier.padding(top = 6.dp), info?.rating ?: 0.0, buildList {
                if (e.parsed?.isSeries == true) add(MediaEntry.episodeLabel(e.parsed!!)) else e.parsed?.year?.let { add(Fa.num(it)) }
                if (past == null && slide.title?.isSeries == true) add(Fa.count(slide.title.items.size, "قسمت", "episode"))
                if (past != null && past.seconds > 0) add(Fa.duration(past.left) + t(" مانده", " left")) else if (e.seconds > 0) add(Fa.duration(e.seconds))
            }, e.quality)
            Row(Modifier.padding(top = 16.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
                if (past != null) ResumeButton(t("ادامه از ", "Resume at ") + Fa.time(past.position), R.drawable.ic_play, past.progress, Modifier.weight(1f)) { app.resume(past) }
                else MainButton(t("پخش", "Play"), R.drawable.ic_play, Modifier.weight(1f).height(56.dp)) { app.play(e) }
                if (past != null) RoundButton(R.drawable.ic_restart, t("پخش از ابتدا", "Play from the start"), size = 56.dp) { app.play(e, 0.0) }
                if (slide.title != null) RoundButton(R.drawable.ic_info, t("جزئیات", "Details"), size = 56.dp) { app.go(Screen.Details(slide.title.key, "stage")) }
            }
        }
    }
}

@Composable
private fun TopBar(app: AppUi, modifier: Modifier = Modifier) = Row(modifier.fillMaxWidth().statusBarsPadding().padding(start = 20.dp, end = 14.dp, top = 6.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
    EchoMark(Modifier.size(36.dp), sound = false)
    Txt(Fa.greeting(), Type.title, modifier = Modifier.weight(1f), lines = 1, shadow = !Nava.c.light)
    RoundButton(R.drawable.ic_search, t("جستجو", "Search"), size = 46.dp) { app.go(Screen.Search) }
}

/** The first evening: what Nava is waiting for. */
@Composable
private fun First(app: AppUi, height: Dp, content: Library.Content) = Column(Modifier.fillMaxWidth().heightIn(min = height)) {
    TopBar(app)
    when {
        !app.canRead -> Empty(t("فیلم‌های گوشی، همین‌جا", "Your films, right here"), t("اجازه بدهید نوا ویدیوها و آهنگ‌های گوشی را ببیند. چیزی از گوشی بیرون نمی‌رود.", "Let Nava see the videos and songs on this phone. Nothing leaves it."), Modifier.padding(top = 40.dp), t("اجازهٔ دسترسی", "Allow access"), R.drawable.ic_unlock) { app.askPermission() }
        !content.loaded -> Box(Modifier.fillMaxWidth().height(height * 0.8f), Alignment.Center) { nava.player.ui.components.NavaWave(Modifier.size(74.dp, 40.dp)) }
        else -> Empty(t("هنوز فیلمی در گوشی نیست", "No films on this phone yet"), t("یک فایل یا پوشه باز کنید، یا لینک یک فیلم را بچسبانید.", "Open a file or a folder, or paste the address of a film."), Modifier.padding(top = 40.dp), t("باز کردن فایل", "Open a file"), R.drawable.ic_open) { app.pickFiles() }
    }
}

/** Other ways in: a file, a folder, an address. And one for an evening without a plan. */
@Composable
private fun Ways(app: AppUi, content: Library.Content, watched: List<HistoryEntry>) = Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(top = 14.dp), Arrangement.spacedBy(8.dp)) {
    Chip(t("فایل", "File"), false, icon = R.drawable.ic_file) { app.pickFiles() }
    Chip(t("پوشه", "Folder"), false, icon = R.drawable.ic_folder) { app.pickFolder() }
    Chip(t("لینک", "Link"), false, icon = R.drawable.ic_link) { app.linkSheet = app.clipboard()?.trim()?.takeIf { it.matches(Regex("(?i)(https?|rtsp|rtmp)://\\S+")) } ?: "" }
    if (content.titles.size > 3) Chip(t("چی ببینم؟", "What shall I watch?"), false, icon = R.drawable.ic_wand) {
        val seen = watched.filter { it.finished }.mapTo(HashSet()) { it.entry.groupKey }
        content.titles.filter { it.recognised && it.key !in seen }.ifEmpty { content.titles.filter { it.recognised } }.randomOrNull()?.let { app.go(Screen.Details(it.key, "home")) }
    }
}

/** The logo of a channel on its own pane; without one, its name. */
@Composable
fun ChannelLogo(e: MediaEntry, modifier: Modifier = Modifier, on: Boolean = false, inset: Dp = 16.dp, content: @Composable BoxScope.(plain: Boolean) -> Unit = {}) {
    val c = Nava.c
    Box(modifier.card().then(if (on) Modifier.background(c.soft).border(1.5.dp, c.accent, RoundedCornerShape(c.radius)) else Modifier), Alignment.Center) {
        // without a logo the whole tile is the channel's own pane
        var plain by remember(e.uri) { mutableStateOf(e.logo.isEmpty()) }; var tone by remember(e.uri) { mutableFloatStateOf(Palette.tone("logo:" + e.uri) ?: 0.5f) }
        if (plain) Monogram(e.name)
        // logos are drawn for white paper as often as for a dark screen: a dark one gets paper behind it, a white one on a light skin gets night
        else when {
            !c.light && tone < 0.34f -> Spacer(Modifier.fillMaxSize().background(Brush.radialGradient(listOf(Color(0xFFF1F4FA), Color(0xFFC9D2E2)))))
            c.light && tone > 0.86f -> Spacer(Modifier.fillMaxSize().background(Brush.radialGradient(listOf(Color(0xFF33405F), Color(0xFF1B2440)))))
            else -> Spacer(Modifier.fillMaxSize().background(Brush.radialGradient(listOf(Color.White.copy(alpha = if (c.light) 0f else 0.20f), Color.Transparent))))
        }
        if (!plain) Picture(e.logo, "logo:" + e.uri, Modifier.fillMaxSize().padding(horizontal = inset, vertical = inset * 0.8f), androidx.compose.ui.layout.ContentScale.Fit, onTone = { tone = it }) { LaunchedEffect(Unit) { plain = true } }
        content(plain)
    }
}

/** A channel on its logo, with what it shows at the moment when a guide knows that. */
@Composable
fun ChannelTile(e: MediaEntry, modifier: Modifier = Modifier, on: Boolean = false, heart: Boolean = false, badge: String = "", dead: Boolean = false, now: Programme? = null, time: Long = 0, line: Boolean = now != null, onLong: (() -> Unit)? = null, onClick: () -> Unit) {
    val c = Nava.c
    Column(modifier.press(onLong = onLong, onClick = onClick).graphicsLayer { alpha = if (dead) 0.5f else 1f }) {
        ChannelLogo(e, Modifier.fillMaxWidth().height(78.dp), on) { plain ->
            if (heart) Ic(R.drawable.ic_heart_on, if (plain) Color.White else c.ink, 15.dp, Modifier.align(Alignment.TopStart).padding(8.dp).size(15.dp))
            if (on) NavaWave(Modifier.align(Alignment.TopEnd).padding(9.dp).size(17.dp, 13.dp), 4)
            if (badge.isNotEmpty()) Badge(badge, Modifier.align(Alignment.BottomEnd).padding(bottom = if (now != null) 9.dp else 6.dp, end = 6.dp))
            if (now != null) ProgressLine(now.progress(time), Modifier.align(Alignment.BottomCenter).padding(horizontal = 10.dp).padding(bottom = 4.dp), over = !c.light, height = 2.5.dp)
        }
        Txt(e.name, Type.small, if (on) c.ink else c.text, lines = 1, raw = true, modifier = Modifier.fillMaxWidth().padding(top = 6.dp))
        if (line) Txt(now?.title ?: "", Type.tiny, c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
    }
}
