package nava.player.ui.music

import nava.player.ui.theme.Motion
import nava.player.ui.theme.LocalTokens
import nava.player.ui.theme.Between
import nava.player.ui.player.PlayButton
import nava.player.ui.components.panes
import nava.player.ui.components.artOf
import nava.player.ui.components.TopShade
import nava.player.ui.components.Picture
import nava.player.ui.components.NamePlate
import nava.player.ui.components.ListHandle
import nava.player.ui.components.Facts
import nava.player.ui.StageLight
import nava.player.media.Palette
import kotlinx.coroutines.launch
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlin.math.absoluteValue
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.Brush
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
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
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.MediaEntry
import nava.player.ui.AppUi
import nava.player.ui.LocalApp
import nava.player.ui.Screen
import nava.player.ui.components.Chip
import nava.player.ui.components.Cover
import nava.player.ui.components.Empty
import nava.player.ui.components.Ic
import nava.player.ui.components.MainButton
import nava.player.ui.components.NavaWave
import nava.player.ui.components.PageHeader
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Section
import nava.player.ui.components.Txt
import nava.player.ui.components.press
import nava.player.ui.library.EntrySheet
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

private class Now(val uri: String?, val plays: Boolean)

/** Which song is on. The rows ask this once for the page, not each for itself. */
@Composable
private fun rememberNow(app: AppUi): Now {
    val now by remember { app.graph.player.state.map { it.entry?.uri to !it.paused }.distinctUntilChanged().map { Now(it.first, it.second) } }.collectAsState(Now(null, false)); return now
}

@Composable
fun MusicPage(bottom: Dp) {
    val app = LocalApp.current; val content by app.graph.library.content.collectAsState(); val now = rememberNow(app)
    var by by rememberSaveable { mutableStateOf("songs") }; var held by remember { mutableStateOf<MediaEntry?>(null) }
    val songs = remember(content) { content.songs.sortedBy { it.title.lowercase() } }
    val albums = remember(content) { content.songs.filter { it.albumId > 0 }.groupBy { it.albumId }.values.sortedByDescending { l -> l.maxOf { it.added } } }
    val artists = remember(content) { content.songs.filter { it.artist.isNotEmpty() }.groupBy { it.artist }.toList().sortedBy { it.first.lowercase() } }
    val stage = albums.size > 2; val scope = rememberCoroutineScope()
    val shelves = @Composable {
        fun to(x: String) { by = x; val top = if (stage) 3 else 2; if (app.music.firstVisibleItemIndex >= top) scope.launch { app.music.scrollToItem(top - 1) } }
        Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp)) {
            Chip(t("آهنگ‌ها", "Songs"), by == "songs") { to("songs") }; Chip(t("آلبوم‌ها", "Albums"), by == "albums") { to("albums") }; Chip(t("خواننده‌ها", "Artists"), by == "artists") { to("artists") }
        }
    }
    val under by remember(stage) { derivedStateOf { app.music.firstVisibleItemIndex > (if (stage) 2 else 1) } }

    // the page is in the light of the record in the middle, its buttons too
    CompositionLocalProvider(LocalTokens provides if (stage) Nava.c.lit(app.light) else Nava.c) { Box(Modifier.fillMaxSize()) {
        LazyColumn(Modifier.fillMaxSize(), app.music, PaddingValues(bottom = bottom)) {
            item("head", "head") {
                PageHeader(t("موسیقی", "Music"), if (content.songs.isNotEmpty()) Fa.count(content.songs.size, "آهنگ", "song") + t("، ", ", ") + Fa.count(albums.size, "آلبوم", "album") else null, Modifier.statusBarsPadding()) {
                    if (songs.isNotEmpty()) { RoundButton(R.drawable.ic_shuffle, t("پخش درهم همه", "Shuffle everything"), size = 46.dp, plain = true) { app.graph.player.shuffle(true); app.play(songs, songs.indices.random()) }; RoundButton(R.drawable.ic_search, t("جستجو", "Search"), size = 46.dp, plain = true) { app.go(Screen.Search) } }
                }
            }
            when {
                !app.graph.library.canReadAudio && !content.loaded || !app.canRead && content.songs.isEmpty() -> item { Empty(t("آهنگ‌های گوشی این‌جا می‌آیند", "The songs on this phone go here"), t("به ترتیب آلبوم و خواننده، با همان صدایی که برای فیلم‌ها تنظیم کرده‌اید.", "By album and artist, with the sound you set for your films."), action = t("اجازهٔ دسترسی", "Allow access"), icon = R.drawable.ic_unlock) { app.askPermission() } }
                !content.loaded -> item { Box(Modifier.fillMaxWidth().height(260.dp), Alignment.Center) { NavaWave(Modifier.size(74.dp, 40.dp)) } }
                content.songs.isEmpty() -> item { Empty(t("آهنگی در گوشی نیست", "No songs on this phone"), t("هر آهنگی که به گوشی برسد خودش این‌جا پیدا می‌شود.", "Any song that reaches this phone shows up here by itself."), action = t("باز کردن فایل", "Open a file"), icon = R.drawable.ic_open) { app.pickFiles() } }
                else -> {
                    if (stage) item("stage", "stage") { Records(app, albums) }
                    item("by", "by") { Box(Modifier.padding(top = 10.dp)) { shelves() } }
                    when (by) {
                        "songs" -> itemsIndexed(songs, { _, e -> e.uri }, { _, _ -> "song" }) { i, e -> Song(e, now, onLong = { held = e }) { app.play(songs, i) } }
                        "albums" -> items(albums.chunked(2), { it[0][0].albumId }, { "albums" }) { pair -> Row(Modifier.padding(horizontal = 20.dp, vertical = 9.dp), Arrangement.spacedBy(16.dp)) { pair.forEach { AlbumCard(app, it, Modifier.weight(1f)) }; if (pair.size == 1) Spacer(Modifier.weight(1f)) } }
                        else -> items(artists, { it.first }, { "artist" }) { (name, list) ->
                            Row(Modifier.fillMaxWidth().press(scale = 0.98f) { app.go(Screen.Artist(name)) }.padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
                                Cover(list[0], 58.dp, radius = 29.dp); Column(Modifier.weight(1f)) { Txt(name, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); Txt(Fa.count(list.size, "آهنگ", "song"), Type.small, Nava.c.dim) }; Ic(R.drawable.ic_forward, Nava.c.dim, 17.dp, mirror = true)
                            }
                        }
                    }
                }
            }
        }
        TopShade(under) { shelves() }
        val before = if (stage) 3 else 2
        if (by != "albums") ListHandle(app.music, before + (if (by == "songs") songs.size else artists.size), 110.dp, bottom) { i -> (if (by == "songs") songs.getOrNull(i - before)?.title else artists.getOrNull(i - before)?.first)?.trim()?.take(1)?.uppercase() ?: "" }
    } }
    held?.let { EntrySheet(it) { held = null } }
}

/** The newest records in a row to leaf through. The one in the middle lights the room. */
@Composable
private fun Records(app: AppUi, albums: List<List<MediaEntry>>) {
    val shown = remember(albums) { albums.take(16) }; val pager = rememberPagerState { shown.size }; val scope = rememberCoroutineScope()
    val lights = remember(shown) { mutableStateMapOf<Int, Palette.Light>() }; val at = pager.settledPage.coerceIn(shown.indices)
    LaunchedEffect(at, lights[at]) { lights[at]?.let { app.light = it } }
    val room = remember(shown) {
        StageLight({ lights.values.toList() }, {
            val now = pager.currentPage; val off = pager.currentPageOffsetFraction; val one = lights[now]; val two = lights[now + if (off > 0) 1 else -1]
            if (one == null) null else Between(one, if (off == 0f || two == null) one else two, off.absoluteValue)
        }) { val l = app.music; -(if (l.firstVisibleItemIndex == 0) l.firstVisibleItemScrollOffset.toFloat() else 900f) * 0.5f }
    }
    DisposableEffect(room) { app.stages[Screen.Music] = room; onDispose { app.stages.remove(Screen.Music) } }
    val high = with(LocalDensity.current) { LocalWindowInfo.current.containerSize.height.toDp() }
    BoxWithConstraints(Modifier.fillMaxWidth()) {
        val side = minOf(maxWidth * 0.62f, 300.dp, high * 0.44f); val gap = (maxWidth - side) / 2
        Column {
            HorizontalPager(pager, Modifier.fillMaxWidth().padding(vertical = 8.dp), contentPadding = PaddingValues(horizontal = gap), beyondViewportPageCount = 2, key = { shown[it.coerceIn(shown.indices)][0].albumId }) { i ->
                Cover(shown[i][0], null, Modifier.graphicsLayer {
                    val off = (pager.currentPage - i) + pager.currentPageOffsetFraction; val far = off.absoluteValue.coerceAtMost(2f)
                    val k = 1f - 0.20f * far.coerceAtMost(1f) - 0.08f * (far - 1f).coerceAtLeast(0f); scaleX = k; scaleY = k; alpha = 1f - 0.42f * far.coerceAtMost(1f)
                }.press(scale = 0.97f, label = shown[i][0].album) { if (i == pager.currentPage) app.go(Screen.Album(shown[i][0].albumId)) else scope.launch { pager.animateScrollToPage(i, animationSpec = Motion.soft()) } }, 26.dp) { lights[i] = it }
            }
            val album = shown[pager.currentPage.coerceIn(shown.indices)]
            CompositionLocalProvider(LocalTokens provides Nava.c.lit(lights[pager.currentPage])) {
                Row(Modifier.fillMaxWidth().padding(start = 22.dp, end = 20.dp, top = 10.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) { Txt(album[0].album, Type.display, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); Txt(album[0].artist, Type.item, Nava.c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()) }
                    PlayButton(true, false, 58.dp) { app.graph.player.shuffle(false); app.play(album.sortedBy { it.track }) }
                }
            }
        }
    }
}

@Composable
private fun AlbumCard(app: AppUi, songs: List<MediaEntry>, modifier: Modifier) = Column(modifier.press { app.go(Screen.Album(songs[0].albumId)) }) {
    Cover(songs[0], null, Modifier.fillMaxWidth(), Nava.c.radius)
    Txt(songs[0].album, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth().padding(top = 8.dp)); Txt(songs[0].artist, Type.small, Nava.c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
}

@Composable
private fun Song(e: MediaEntry, now: Now, number: Int? = null, onLong: () -> Unit = {}, onClick: () -> Unit) {
    val c = Nava.c; val on = now.uri == e.uri
    Row(Modifier.fillMaxWidth().press(scale = 0.985f, onLong = onLong, onClick = onClick).padding(horizontal = 20.dp, vertical = 7.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
        if (number != null) Box(Modifier.width(26.dp), Alignment.Center) { Txt(Fa.num(number), Type.label, if (on) c.ink else c.dim) } else Cover(e, 52.dp)
        Column(Modifier.weight(1f)) {
            Txt(e.title, Type.item, if (on) c.ink else c.text, lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
            Txt(if (number == null) listOf(e.artist, e.album).filter { it.isNotBlank() }.joinToString(t("، ", ", ")) else e.artist, Type.small, c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
        }
        if (on && now.plays) NavaWave(Modifier.size(20.dp, 16.dp), 4) else Txt(Fa.time(e.seconds), Type.small, c.dim)
    }
}

/** An album, or everything of one artist. */
@Composable
fun AlbumPage(album: Long?, artist: String?, bottom: Dp) {
    val app = LocalApp.current; val content by app.graph.library.content.collectAsState(); var held by remember { mutableStateOf<MediaEntry?>(null) }; val now = rememberNow(app)
    val songs = remember(content) { content.songs.filter { if (album != null) it.albumId == album else it.artist == artist }.sortedWith(compareBy({ it.album }, { it.track }, { it.title })) }
    if (songs.isEmpty()) { LaunchedEffect(content.loaded) { if (content.loaded) app.back() }; return }
    val albums = remember(songs) { songs.groupBy { it.albumId }.values.toList() }; val list = rememberLazyListState()
    var light by remember { mutableStateOf(Palette.cached("album:${songs[0].albumId}:")) }; LaunchedEffect(light) { light?.let { app.light = it } }
    val window = LocalWindowInfo.current.containerSize; val px = minOf(window.width.toFloat(), window.height * 0.62f); val tall = with(LocalDensity.current) { px.toDp() }
    DisposableEffect(px) { val here = app.here; app.stages[here] = StageLight({ emptyList() }, { null }) { px * 0.62f - (if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset.toFloat() else px) * 0.66f }; onDispose { app.stages.remove(here) } }
    val c = Nava.c.lit(light)
    CompositionLocalProvider(LocalTokens provides c) {
        LazyColumn(Modifier.fillMaxSize(), list, PaddingValues(bottom = bottom)) {
            item("cover") {
                Box(Modifier.fillMaxWidth()) {
                    Box(Modifier.fillMaxWidth().height(tall).panes(light) { 0.58f - (if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset else 0) / 3000f }) {
                        Picture(artOf(songs[0]), "album:${songs[0].albumId}:", Modifier.fillMaxSize().graphicsLayer { translationY = if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset * 0.4f else 0f }, onLight = { light = it }) { NamePlate(songs[0].album, R.drawable.ic_music) }
                    }
                    Spacer(Modifier.fillMaxWidth().height(tall).background(Brush.verticalGradient(0f to c.night.copy(alpha = 0.45f), 0.18f to c.night.copy(alpha = 0f), 0.52f to c.night.copy(alpha = 0f), 0.86f to c.night.copy(alpha = if (c.light) 0.70f else 0.46f), 1f to c.night.copy(alpha = 0f))))
                    RoundButton(R.drawable.ic_back, t("بازگشت", "Back"), Modifier.statusBarsPadding().padding(horizontal = 16.dp, vertical = 8.dp), size = 48.dp) { app.back() }
                    Column(Modifier.padding(horizontal = 22.dp).padding(top = tall * 0.70f).fillMaxWidth()) {
                        val name = if (album != null) songs[0].album else artist!!
                        Txt(name, Type.fit(name), lines = 2, raw = true, shadow = !c.light, modifier = Modifier.fillMaxWidth().semantics { heading() })
                        Facts(Modifier.padding(top = 4.dp), 0.0, listOf(if (album != null) songs[0].artist else "", Fa.count(songs.size, "آهنگ", "song"), Fa.duration(songs.sumOf { it.seconds })))
                        Row(Modifier.padding(top = 18.dp, bottom = 12.dp), Arrangement.spacedBy(10.dp)) {
                            MainButton(t("پخش همه", "Play all"), R.drawable.ic_play, Modifier.weight(1f).height(56.dp)) { app.graph.player.shuffle(false); app.play(songs) }
                            RoundButton(R.drawable.ic_shuffle, t("درهم", "Shuffle"), size = 56.dp) { app.graph.player.shuffle(true); app.play(songs, songs.indices.random()) }
                        }
                    }
                }
            }
            if (album == null && albums.size > 1) { item { Section(t("آلبوم‌ها", "Albums")) }; item { LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) { items(albums, { it[0].albumId }) { AlbumCard(app, it, Modifier.width(142.dp)) } } }; item { Section(t("آهنگ‌ها", "Songs")) } }
            itemsIndexed(songs, { _, e -> e.uri }, { _, _ -> "song" }) { i, e -> Song(e, now, if (album != null) i + 1 else null, { held = e }) { app.play(songs, i) } }
        }
    }
    held?.let { EntrySheet(it) { held = null } }
}
