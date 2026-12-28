package nava.player.ui.library

import nava.player.ui.theme.Motion
import nava.player.ui.theme.LocalTokens
import nava.player.ui.components.panes
import nava.player.ui.components.ResumeButton
import nava.player.ui.components.Facts
import nava.player.ui.StageLight
import nava.player.ui.AppUi
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.platform.LocalWindowInfo
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Brush
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.animation.fadeOut
import androidx.compose.animation.fadeIn
import androidx.compose.animation.core.tween
import androidx.compose.animation.SharedTransitionScope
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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.navigation3.ui.LocalNavAnimatedContentScope
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.HistoryEntry
import nava.player.media.MediaEntry
import nava.player.media.Palette
import nava.player.media.Title
import nava.player.ui.LocalApp
import nava.player.ui.components.Badge
import nava.player.ui.components.Chip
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
import nava.player.ui.components.press
import nava.player.ui.components.rememberInfo
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

val LocalShared = compositionLocalOf<SharedTransitionScope?> { null }

/** The picture itself travels from the shelf to the page of its film, and back. */
@Composable
fun Modifier.sharedPoster(from: String, key: String): Modifier {
    val shared = LocalShared.current ?: return this
    val scope = LocalNavAnimatedContentScope.current; val shape = RoundedCornerShape(Nava.c.radius)
    return with(shared) { this@sharedPoster.sharedBounds(rememberSharedContentState("poster:$key:$from"), scope, enter = fadeIn(tween(160)), exit = fadeOut(tween(220)), boundsTransform = { _, _ -> Motion.quick() }, resizeMode = SharedTransitionScope.ResizeMode.scaleToBounds(ContentScale.Crop, Alignment.TopCenter), clipInOverlayDuringTransition = OverlayClip(shape)) }
}

@Composable
fun DetailsPage(key: String, bottom: Dp, from: String) {
    val app = LocalApp.current; val c = Nava.c
    val content by app.graph.library.content.collectAsState(); val history by app.graph.history.state.collectAsState()
    val title = remember(content, key) { content.titles.firstOrNull { it.key == key } }
    if (title == null) { LaunchedEffect(content.loaded) { if (content.loaded) app.back() }; return }
    var light by remember(key) { mutableStateOf(Palette.cached("back:$key") ?: Palette.cached(key) ?: Palette.cached(title.cover.uri)) }
    CompositionLocalProvider(LocalTokens provides c.lit(light)) { Details(app, title, bottom, from, content, history, light) { light = it; app.light = it } }
}

@Composable
private fun Details(app: AppUi, title: Title, bottom: Dp, from: String, content: nava.player.media.Library.Content, history: nava.player.media.History, light: Palette.Light?, onLight: (Palette.Light) -> Unit) {
    val c = Nava.c; val key = title.key
    val info = rememberInfo(key); val past = remember(history) { history.items.associateBy { it.entry.uri } }
    LaunchedEffect(key, nava.player.core.Lang.fa) { app.graph.metadata.want(title); light?.let { app.light = it } }
    val current = remember(history, title) { history.items.firstOrNull { it.entry.groupKey == key } }
    // what the main button plays: where the viewer stopped, else the episode after the last one seen, else the first
    val go = remember(current, title) {
        if (current != null && !current.finished) title.items.firstOrNull { it.uri == current.entry.uri } ?: title.cover
        else if (current != null) title.items.getOrNull(title.items.indexOfFirst { it.uri == current.entry.uri } + 1) ?: title.items.first() else title.items.first()
    }
    val seasons = title.seasons.keys.toList(); var season by rememberSaveable(key) { mutableIntStateOf(go.parsed?.season ?: seasons.first()) }
    val list = rememberLazyListState(); var held by remember { mutableStateOf<MediaEntry?>(null) }
    val goPast = past[go.uri]

    val window = LocalWindowInfo.current.containerSize; val wide = window.width > window.height
    val tall = with(LocalDensity.current) { (if (wide) window.height * 0.74f else minOf(window.height * 0.60f, window.width * 1.30f)).toDp() }
    val poster = info?.poster?.takeIf { it.isNotEmpty() }; val name = info?.name?.takeIf { it.isNotEmpty() } ?: title.name
    // the room is lit from the foot of the picture
    val px = with(LocalDensity.current) { tall.toPx() }
    DisposableEffect(px) { val here = app.here; app.stages[here] = StageLight({ emptyList() }, { null }) { px * 0.60f - (if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset.toFloat() else px) * 0.66f }; onDispose { app.stages.remove(here) } }

    LazyColumn(Modifier.fillMaxSize(), list, PaddingValues(bottom = bottom)) {
        item("back") {
            Box(Modifier.fillMaxWidth()) {
                Box(Modifier.fillMaxWidth().height(tall).then(if (poster == null) Modifier.sharedPoster(from, key) else Modifier).panes(light) { 0.54f - (if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset else 0) / 3000f }) {
                    Picture(artOf(title.cover, info, goPast?.frame ?: ""), "back:$key", Modifier.fillMaxSize().graphicsLayer { translationY = if (list.firstVisibleItemIndex == 0) list.firstVisibleItemScrollOffset * 0.4f else 0f }, onLight = onLight) { NamePlate(title.name, R.drawable.ic_film) }
                }
                Spacer(Modifier.fillMaxWidth().height(tall).background(Brush.verticalGradient(0f to c.night.copy(alpha = 0.45f), 0.18f to c.night.copy(alpha = 0f), 0.52f to c.night.copy(alpha = 0f), 0.80f to c.night.copy(alpha = if (c.light) 0.70f else 0.42f), 1f to c.night.copy(alpha = 0f))))
                RoundButton(R.drawable.ic_back, t("بازگشت", "Back"), Modifier.statusBarsPadding().padding(horizontal = 16.dp, vertical = 8.dp), size = 48.dp) { app.back() }
                Row(Modifier.align(Alignment.BottomStart).padding(horizontal = 22.dp).padding(top = tall * 0.60f), Arrangement.spacedBy(16.dp), Alignment.Bottom) {
                    if (poster != null) Poster(title, Modifier.width(116.dp).sharedPoster(from, key), small = true)
                    Column(Modifier.weight(1f)) {
                        Txt(name, if (poster != null && name.length < 14) Type.display else Type.fit(name), lines = 3, raw = true, shadow = !c.light, modifier = Modifier.fillMaxWidth().semantics { heading() })
                        Facts(Modifier.padding(top = 6.dp), info?.rating ?: 0.0, listOfNotNull((title.year ?: info?.year?.takeIf { it > 0 })?.let { Fa.num(it) }, if (title.isSeries) Fa.count(title.items.size, "قسمت", "episode") else title.cover.seconds.takeIf { it > 0 }?.let { Fa.duration(it) }), title.cover.quality)
                    }
                }
            }
        }
        item("play") {
            Column(Modifier.widthIn(max = 620.dp).padding(horizontal = 22.dp).padding(top = 20.dp)) {
                val half = goPast != null && !goPast.finished && goPast.position > 1
                Row(Modifier.fillMaxWidth(), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
                    if (half) ResumeButton(t("ادامه از ", "Resume at ") + Fa.time(goPast!!.position), R.drawable.ic_play, goPast.progress, Modifier.weight(1f)) { app.play(go, goPast.position) }
                    else MainButton(if (title.isSeries && go !== title.items.first()) t("پخش قسمت بعدی", "Play the next episode") else t("پخش", "Play"), R.drawable.ic_play, Modifier.weight(1f).height(56.dp)) { app.play(go) }
                    if (half) RoundButton(R.drawable.ic_restart, t("پخش از ابتدا", "Play from the start"), size = 56.dp) { app.play(go, 0.0) }
                    val seen = goPast?.finished == true
                    RoundButton(R.drawable.ic_check, if (seen) t("هنوز ندیده‌ام", "Mark as not watched") else t("دیده‌ام", "Mark as watched"), size = 56.dp, on = seen) { app.mark(go, !seen); app.say(if (seen) t("به ندیده‌ها برگشت", "Marked as not watched") else t("در دیده‌ها ثبت شد", "Marked as watched"), R.drawable.ic_check) }
                }
                if (title.isSeries && go.parsed != null) Txt(go.subtitle, Type.small, c.dim, Modifier.fillMaxWidth().padding(top = 10.dp), lines = 1)
                if (!info?.summary.isNullOrEmpty()) Txt(info.summary, Type.body, c.text.copy(alpha = 0.86f), Modifier.fillMaxWidth().padding(top = 18.dp), raw = true)
                if (!info?.genres.isNullOrEmpty()) Row(Modifier.padding(top = 12.dp).horizontalScroll(rememberScrollState()), Arrangement.spacedBy(8.dp)) { info.genres.forEach { Txt(it, Type.small, c.ink, Modifier.clip(RoundedCornerShape(50)).background(c.soft).padding(horizontal = 12.dp, vertical = 5.dp), 1, raw = true) } }
            }
        }
        if (!title.isSeries && title.cover.seconds > 40 && !title.cover.uri.startsWith("http")) item("scenes") { Scenes(app, title.cover, past[title.cover.uri]) }
        if (title.isSeries) {
            if (seasons.size > 1) item("seasons") { Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(top = 22.dp), Arrangement.spacedBy(8.dp)) { seasons.forEach { s -> Chip(t("فصل ${Fa.num(s)}", "Season $s"), s == season) { season = s } } } }
            else item("seasons") { Section(t("قسمت‌ها", "Episodes")) }
            val gone = title.missing(season)
            if (gone.isNotEmpty()) item("missing") {
                Row(Modifier.padding(horizontal = 20.dp).padding(top = 14.dp), Arrangement.spacedBy(9.dp), Alignment.CenterVertically) { Ic(R.drawable.ic_info, c.dim, 17.dp); Txt(t("در گوشی نیست: قسمت ", "Not on this phone: episode ") + gone.joinToString(t("، ", ", ")) { Fa.num(it) }, Type.small, c.dim) }
            }
            items(title.seasons[season].orEmpty(), { it.uri }) { e -> Episode(e, past[e.uri], e.uri == go.uri, { held = e }) { app.play(e, past[e.uri]?.takeIf { !it.finished }?.position) } }
        } else if (title.items.size > 1) {
            item("versions title") { Section(t("نسخه‌ها", "Versions")) }
            items(title.items, { it.uri }) { e -> Episode(e, past[e.uri], false, { held = e }, e.name) { app.play(e, past[e.uri]?.takeIf { !it.finished }?.position) } }
        } else item("file") {
            val e = title.cover
            Section(t("فایل", "File"))
            Column(Modifier.padding(horizontal = 22.dp).fillMaxWidth().press(scale = 0.99f) { held = e }, Arrangement.spacedBy(4.dp)) {
                Txt(e.name, Type.item, c.text, raw = true, modifier = Modifier.fillMaxWidth())
                Txt(listOfNotNull(e.folder.ifEmpty { null }?.let { t("پوشهٔ ", "In ") + Fa.ltr(it) }, Fa.size(e.size), if (e.width > 0) Fa.ltr("${e.width}×${e.height}") else null).joinToString(t("، ", ", ")), Type.small, c.dim)
            }
        }
    }
    held?.let { EntrySheet(it, past[it.uri]) { held = null } }
}

/**
 * Places in the film to begin from. What the viewer has not reached yet shows its colours only, until it is asked for: a page
 * about a film should not tell how it ends.
 */
@Composable
private fun Scenes(app: AppUi, e: MediaEntry, past: HistoryEntry?) {
    val c = Nava.c; val known = if (past?.finished == true) 1f else maxOf(past?.progress ?: 0f, 0.2f); val open = remember(e.uri) { mutableStateListOf<Int>() }; val shape = RoundedCornerShape(c.radius)
    Section(t("صحنه‌ها", "Scenes"))
    LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        items(10) { i ->
            val at = 0.03f + i * 0.096f; val veiled = at > known && i !in open
            Box(Modifier.press(label = Fa.time(at * e.seconds)) { if (veiled) open += i else app.play(e, (at * e.seconds).toDouble()) }.size(168.dp, 96.dp).clip(shape).background(c.raised)) {
                Picture(nava.player.media.Frame(e.uri, e.added, at), "scene:${e.uri}:$i", Modifier.fillMaxSize(), veiled = veiled)
                Spacer(Modifier.fillMaxSize().background(Brush.verticalGradient(0.5f to Color.Transparent, 1f to Color(0xB3000000))))
                if (veiled) Ic(R.drawable.ic_eye, Color.White, 22.dp, Modifier.align(Alignment.Center))
                Txt(Fa.time(at * e.seconds), Type.label, Color.White, Modifier.align(Alignment.BottomStart).padding(horizontal = 11.dp, vertical = 7.dp), 1)
            }
        }
    }
    if (known < 0.95f) Txt(t("صحنه‌هایی که هنوز به آن‌ها نرسیده‌اید پوشیده‌اند؛ با یک لمس دیده می‌شوند.", "Scenes you haven't reached are covered. Tap one to see it."), Type.small, c.dim, Modifier.padding(horizontal = 22.dp).padding(top = 10.dp))
}

@Composable
private fun Episode(e: MediaEntry, past: HistoryEntry?, next: Boolean, onLong: () -> Unit, name: String? = null, onClick: () -> Unit) {
    val c = Nava.c; val p = e.parsed; val shape = RoundedCornerShape(14.dp)
    Row(Modifier.fillMaxWidth().press(scale = 0.98f, onLong = onLong, onClick = onClick).padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
        Box(Modifier.width(140.dp).aspectRatio(16f / 9f).clip(shape).background(c.raised)) {
            Picture(artOf(e, frame = past?.frame ?: ""), e.uri, Modifier.fillMaxSize()) { NamePlate(e.title, R.drawable.ic_series) }
            if (past != null && past.progress > 0) ProgressLine(if (past.finished) 1f else past.progress, Modifier.align(Alignment.BottomCenter).padding(7.dp), height = 3.dp)
            if (past?.finished == true) Badge(t("دیده شد", "Watched"), Modifier.align(Alignment.TopStart).padding(6.dp), R.drawable.ic_check)
        }
        Column(Modifier.weight(1f)) {
            Txt(name ?: t("قسمت ${Fa.num(p?.episode ?: 0)}", "Episode ${p?.episode ?: 0}"), Type.item, if (next) c.ink else c.text, lines = 2, raw = name != null, modifier = Modifier.fillMaxWidth())
            p?.episodeTitle?.takeIf { name == null }?.let { Txt(it, Type.small, c.text, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()) }
            Txt(listOfNotNull(if (e.seconds > 0) Fa.duration(e.seconds) else null, e.quality?.let(Fa::ltr), if (name != null) Fa.size(e.size) else null).joinToString(t("، ", ", ")), Type.small, c.dim, lines = 1)
        }
        if (next) Ic(R.drawable.ic_play, c.ink, 19.dp)
    }
}
