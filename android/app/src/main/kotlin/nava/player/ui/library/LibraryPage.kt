package nava.player.ui.library

import androidx.compose.ui.unit.Constraints
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.core.net.toUri
import nava.player.ui.components.rememberInfo
import nava.player.ui.components.pinchSteps
import nava.player.ui.components.artOf
import nava.player.ui.components.TopShade
import nava.player.ui.components.Picture
import nava.player.ui.components.NamePlate
import nava.player.ui.components.GridHandle
import nava.player.ui.components.Columns
import kotlinx.coroutines.launch
import androidx.compose.runtime.derivedStateOf
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.layout.layout
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.HistoryEntry
import nava.player.media.Kind
import nava.player.media.MediaEntry
import nava.player.media.MediaNameParser
import nava.player.media.Title
import nava.player.ui.LocalApp
import nava.player.ui.Screen
import nava.player.ui.components.Chip
import nava.player.ui.components.Empty
import nava.player.ui.components.Field
import nava.player.ui.components.FrameCard
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.NavaWave
import nava.player.ui.components.PageHeader
import nava.player.ui.components.Poster
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Sheet
import nava.player.ui.components.Txt
import nava.player.ui.components.card
import nava.player.ui.components.press
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

private enum class Shelf { All, Films, Series, Videos, Folders }

@Composable
fun LibraryPage(bottom: Dp) {
    val app = LocalApp.current; val c = Nava.c; val haptic = LocalHapticFeedback.current
    val content by app.graph.library.content.collectAsState(); val history by app.graph.history.state.collectAsState(); val settings by app.graph.settings.state.collectAsState()
    var shelf by rememberSaveable { mutableStateOf(Shelf.All) }; var sorting by remember { mutableStateOf(false) }; var held by remember { mutableStateOf<Title?>(null) }
    val past = remember(history) { history.items.associateBy { it.entry.uri } }
    val list = remember(content, shelf, settings.librarySort) {
        content.titles.filter { x -> when (shelf) { Shelf.All, Shelf.Folders -> true; Shelf.Films -> x.recognised && !x.isSeries; Shelf.Series -> x.isSeries; Shelf.Videos -> !x.recognised } }
            .let { l -> when (settings.librarySort) { "name" -> l.sortedBy { it.name.lowercase() }; "size" -> l.sortedByDescending { it.size }; "year" -> l.sortedByDescending { it.year ?: 0 }; else -> l } }
    }
    val folders = remember(content) { content.videos.groupBy { it.folder }.toList().sortedByDescending { f -> f.second.maxOf { it.added } } }
    // the newest arrival opens the page, as on a front page
    val first = if (shelf == Shelf.All && settings.librarySort == "recent" && list.size > 4) list.firstOrNull { it.recognised } ?: list[0] else null
    val rest = if (first != null) list - first else list; val videos = shelf == Shelf.Videos
    val step = { by: Int -> val now = app.graph.settings.value.columns; val next = (now + by).coerceIn(2, 5); if (next != now) { app.graph.settings.update { it.copy(columns = next) }; haptic.performHapticFeedback(HapticFeedbackType.SegmentTick) } }
    val whole: (androidx.compose.foundation.lazy.grid.LazyGridItemSpanScope.() -> GridItemSpan) = { GridItemSpan(maxLineSpan) }
    val shelves = @Composable {
        val has = { s: Shelf -> content.titles.any { x -> when (s) { Shelf.Films -> x.recognised && !x.isSeries; Shelf.Series -> x.isSeries; Shelf.Videos -> !x.recognised; else -> true } } }
        fun to(s: Shelf) { shelf = s; app.graph.scope.launch { if (app.library.firstVisibleItemIndex > 0) app.library.scrollToItem(1) } }
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp)) {
            Chip(t("همه", "All"), shelf == Shelf.All) { to(Shelf.All) }
            if (has(Shelf.Films)) Chip(t("فیلم", "Films"), shelf == Shelf.Films) { to(Shelf.Films) }
            if (has(Shelf.Series)) Chip(t("سریال", "Series"), shelf == Shelf.Series) { to(Shelf.Series) }
            if (has(Shelf.Videos)) Chip(t("ویدیو", "Videos"), shelf == Shelf.Videos) { to(Shelf.Videos) }
            Chip(t("پوشه‌ها", "Folders"), shelf == Shelf.Folders) { to(Shelf.Folders) }
        }
    }
    val under by remember { derivedStateOf { app.library.firstVisibleItemIndex > 1 || app.library.firstVisibleItemIndex == 1 && app.library.firstVisibleItemScrollOffset > 0 } }

    Box(Modifier.fillMaxSize().then(if (shelf == Shelf.Folders) Modifier else Modifier.pinchSteps(step))) {
        LazyVerticalGrid(Columns(if (videos) minOf(2, settings.columns) else settings.columns), Modifier.fillMaxSize(), app.library, PaddingValues(start = 20.dp, end = 20.dp, bottom = bottom), horizontalArrangement = Arrangement.spacedBy(if (settings.columns > 3) 8.dp else 12.dp), verticalArrangement = Arrangement.spacedBy(if (settings.columns > 3) 8.dp else 12.dp)) {
            item("head", whole, "head") {
                PageHeader(t("کتابخانه", "Library"), if (content.loaded && content.videos.isNotEmpty()) summary(content.titles) else null, Modifier.offsetOut().statusBarsPadding()) {
                    if (content.titles.size > 1) {
                        RoundButton(R.drawable.ic_grid, t("اندازهٔ پوسترها", "Poster size"), size = 46.dp, plain = true) { if (settings.columns >= 4) app.graph.settings.update { it.copy(columns = 2) } else step(1) }
                        RoundButton(R.drawable.ic_sort, t("ترتیب", "Sort"), size = 46.dp, plain = true) { sorting = true }
                        RoundButton(R.drawable.ic_search, t("جستجو", "Search"), size = 46.dp, plain = true) { app.go(Screen.Search) }
                    } else RoundButton(R.drawable.ic_add, t("باز کردن فایل", "Open a file"), size = 46.dp) { app.pickFiles() }
                }
            }
            if (content.videos.isNotEmpty()) item("shelves", whole, "head") { Box(Modifier.offsetOut()) { shelves() } }
            when {
                !app.canRead -> item(span = whole) { Empty(t("کتابخانه‌تان خودش ساخته می‌شود", "Your library builds itself"), t("نوا نام فایل‌ها را می‌خواند و فیلم‌ها، سریال‌ها و قسمت‌ها را مرتب می‌کند. فقط اجازهٔ دیدن ویدیوها را لازم دارد.", "Nava reads file names and sorts films, series and episodes. It only needs to see your videos."), action = t("اجازهٔ دسترسی", "Allow access"), icon = R.drawable.ic_unlock) { app.askPermission() } }
                !content.loaded -> item(span = whole) { Box(Modifier.fillMaxWidth().height(260.dp), Alignment.Center) { NavaWave(Modifier.size(74.dp, 40.dp)) } }
                content.videos.isEmpty() -> item(span = whole) { Empty(t("ویدیویی در گوشی نیست", "No videos on this phone"), t("هر فیلمی که به گوشی برسد خودش این‌جا پیدا می‌شود.", "Any film that reaches this phone shows up here by itself."), action = t("باز کردن پوشه", "Open a folder"), icon = R.drawable.ic_folder) { app.pickFolder() } }
                shelf == Shelf.Folders -> items(folders, { "f:" + it.first }, span = { GridItemSpan(maxLineSpan) }, contentType = { "folder" }) { (name, files) -> FolderRow(name, files) { app.go(Screen.Folder(name)) } }
                list.isEmpty() -> item(span = whole) { Empty(t("این قفسه خالی است", "This shelf is empty"), t("قفسهٔ دیگری را انتخاب کنید.", "Choose another shelf.")) }
                videos -> items(list, { it.key }, contentType = { "video" }) { x -> FrameCard(x.cover, Modifier.animateItem(), past[x.cover.uri], onLong = { held = x }) { app.play(list.flatMap { it.items }, list.takeWhile { it !== x }.sumOf { it.items.size }) } }
                else -> {
                    if (first != null) item("first", whole, "first") { First(first, Modifier.animateItem(), { held = first }) { if (first.recognised || first.items.size > 1) app.go(Screen.Details(first.key, "first")) else app.play(first.cover) } }
                    items(rest, { it.key }, contentType = { "poster" }) { x ->
                        Box(Modifier.animateItem().press(onLong = { held = x }) { if (x.recognised || x.items.size > 1) app.go(Screen.Details(x.key)) else app.play(x.cover) }) { Poster(x, Modifier.sharedPoster("library", x.key), x.items.firstNotNullOfOrNull { past[it.uri]?.takeIf { h -> !h.finished } }, small = settings.columns > 2) }
                    }
                }
            }
        }
        TopShade(under) { shelves() }
        if (shelf != Shelf.Folders) GridHandle(app.library, rest.size, if (first != null) 3 else 2, 110.dp, bottom) { i ->
            rest.getOrNull(i)?.let { x -> when (settings.librarySort) { "name" -> x.name.trim().take(1).uppercase(); "year" -> x.year?.let { Fa.num(it) } ?: ""; "size" -> Fa.size(x.size); else -> Fa.ago(x.added * 1000) } } ?: ""
        }
    }
    if (sorting) Sheet({ sorting = false }, t("ترتیب کتابخانه", "Sort the library")) {
        for ((id, name) in listOf("recent" to t("تازه‌ترین‌ها اول", "Newest first"), "name" to t("به نام", "By name"), "year" to t("به سال ساخت", "By year"), "size" to t("بزرگ‌ترین‌ها اول", "Largest first")))
            Line(name, chosen = settings.librarySort == id) { app.graph.settings.update { it.copy(librarySort = id) }; sorting = false }
    }
    held?.let { x -> EntrySheet(x.cover, past[x.cover.uri], if (x.recognised) x else null) { held = null } }
}

/** The newest film, as wide as the page. */
@Composable
private fun First(x: Title, modifier: Modifier, onLong: () -> Unit, onClick: () -> Unit) {
    val c = Nava.c; val info = rememberInfo(x.key); var light by remember(x.key) { mutableStateOf(nava.player.media.Palette.cached(x.key)) }; val name = info?.name?.takeIf { it.isNotEmpty() } ?: x.name
    // on a phone on its side the card leaves half the height to the films below it
    val most = LocalWindowInfo.current.containerSize.height * 0.5f
    Box(modifier.fillMaxWidth().padding(bottom = 4.dp).press(scale = 0.98f, onLong = onLong, onClick = onClick).sharedPoster("first", x.key).layout { m, limits -> val p = m.measure(Constraints.fixed(limits.maxWidth, minOf(limits.maxWidth / 1.62f, most).toInt())); layout(p.width, p.height) { p.place(0, 0) } }.clip(RoundedCornerShape(c.radiusLarge)).background(c.raised)) {
        Picture(artOf(x.cover, info), x.key, Modifier.fillMaxSize(), onLight = { light = it }) { NamePlate(x.name, R.drawable.ic_film) }
        val ground = androidx.compose.ui.graphics.lerp(light?.a ?: c.accent2, androidx.compose.ui.graphics.Color(0xFF05070E), 0.80f)
        Spacer(Modifier.fillMaxSize().background(androidx.compose.ui.graphics.Brush.verticalGradient(0.34f to androidx.compose.ui.graphics.Color.Transparent, 1f to ground.copy(alpha = 0.94f))))
        Column(Modifier.align(Alignment.BottomStart).padding(18.dp)) {
            Txt(name, Type.display, androidx.compose.ui.graphics.Color.White, lines = 2, raw = true, modifier = Modifier.fillMaxWidth())
            Txt(t("تازه رسیده، ", "Just in, ") + Fa.ago(x.added * 1000), Type.small, androidx.compose.ui.graphics.Color(0xD9FFFFFF), lines = 1)
        }
    }
}

/** A folder shows what lies in it: its first films, one behind the other. */
@Composable
private fun FolderRow(name: String, files: List<MediaEntry>, onClick: () -> Unit) = Row(Modifier.fillMaxWidth().press(scale = 0.98f, onClick = onClick).padding(vertical = 5.dp), Arrangement.spacedBy(16.dp), Alignment.CenterVertically) {
    val c = Nava.c
    Box(Modifier.size(112.dp, 66.dp)) {
        files.take(3).let { l -> l.indices.reversed().forEach { i ->
            Box(Modifier.align(Alignment.CenterStart).padding(start = (i * 13).dp).size(86.dp, 66.dp - (i * 9).dp).clip(RoundedCornerShape(11.dp)).background(c.night)) { Picture(artOf(l[i]), l[i].uri, Modifier.fillMaxSize().graphicsLayer { alpha = 1f - i * 0.28f }) { NamePlate(l[i].name, R.drawable.ic_folder) } }
        } }
    }
    Column(Modifier.weight(1f)) { Txt(name.ifEmpty { t("حافظهٔ اصلی", "Main storage") }, Type.title, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); Txt(Fa.count(files.size, "ویدیو", "video") + t("، ", ", ") + Fa.size(files.sumOf { it.size }), Type.small, c.dim) }
    Ic(R.drawable.ic_forward, c.dim, 18.dp)
}

private fun summary(titles: List<Title>): String = listOfNotNull(
    titles.count { it.recognised && !it.isSeries }.takeIf { it > 0 }?.let { Fa.count(it, "فیلم", "film") }, titles.count { it.isSeries }.takeIf { it > 0 }?.let { Fa.count(it, "سریال", "series", "series") }, titles.count { !it.recognised }.takeIf { it > 0 }?.let { Fa.count(it, "ویدیو", "video") },
).joinToString(t("، ", ", "))

/** Lets a row inside a padded grid reach the edges of the screen. */
fun Modifier.offsetOut(by: Dp = 20.dp) = layout { m, constraints ->
    val x = by.roundToPx(); val p = m.measure(constraints.copy(minWidth = constraints.maxWidth + 2 * x, maxWidth = constraints.maxWidth + 2 * x))
    layout(constraints.maxWidth, p.height) { p.place(-x, 0) }
}

/** What can be done with a file, from anywhere it is shown. */
@Composable
fun EntrySheet(e: MediaEntry, past: HistoryEntry? = null, title: Title? = null, onClose: () -> Unit) {
    val app = LocalApp.current
    val facts = listOfNotNull(e.quality, if (e.seconds > 0) Fa.duration(e.seconds) else null, if (e.size > 0) Fa.size(e.size) else null).joinToString(Fa.SEP)
    Sheet(onClose, e.title, listOf(e.subtitle, facts).filter { it.isNotEmpty() }.joinToString("\n")) {
        if (past != null && !past.finished && past.position > 8) Line(t("ادامه از ", "Resume at ") + Fa.time(past.position), icon = R.drawable.ic_play) { onClose(); app.resume(past) }
        Line(if (past != null) t("پخش از ابتدا", "Play from the start") else t("پخش", "Play"), icon = R.drawable.ic_restart) { onClose(); app.play(e, 0.0) }
        if (title != null) Line(t("جزئیات", "Details"), icon = R.drawable.ic_info) { onClose(); app.go(Screen.Details(title.key)) }
        if (e.kind == Kind.Video && past?.finished != true) Line(t("دیده‌ام", "Mark as watched"), icon = R.drawable.ic_check) { onClose(); app.mark(e, true) }
        if (past?.finished == true) Line(t("هنوز ندیده‌ام", "Mark as not watched"), icon = R.drawable.ic_eye) { onClose(); app.mark(e, false) }
        if (e.uri.startsWith("content")) Line(t("هم‌رسانی فایل", "Share the file"), icon = R.drawable.ic_share) { onClose(); app.share(e.uri.toUri(), if (e.kind == Kind.Audio) "audio/*" else "video/*") }
        if (past != null) Line(t("پاک کردن از تاریخچه", "Remove from history"), icon = R.drawable.ic_delete, danger = true) { onClose(); app.forget(e) }
    }
}

@Composable
fun FolderPage(name: String, bottom: Dp) {
    val app = LocalApp.current; val content by app.graph.library.content.collectAsState(); val history by app.graph.history.state.collectAsState()
    val past = remember(history) { history.items.associateBy { it.entry.uri } }; var held by remember { mutableStateOf<MediaEntry?>(null) }
    val files = remember(content) { content.videos.filter { it.folder == name }.sortedWith(compareBy(nava.player.media.NaturalOrder) { it.name }) }
    LazyVerticalGrid(GridCells.Adaptive(170.dp), Modifier.fillMaxSize(), contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = bottom), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
        item(span = { GridItemSpan(maxLineSpan) }) { PageHeader(name.ifEmpty { t("حافظهٔ اصلی", "Main storage") }, Fa.count(files.size, "ویدیو", "video"), Modifier.statusBarsPadding().offsetOut(), onBack = app::back) }
        items(files, { it.uri }) { e -> FrameCard(e, watched = past[e.uri], title = if (e.parsed?.isSeries == true) e.title else e.name.substringBeforeLast('.'), onLong = { held = e }) { app.play(files, files.indexOf(e), past[e.uri]?.takeIf { !it.finished }?.position) } }
    }
    held?.let { EntrySheet(it, past[it.uri]) { held = null } }
}
