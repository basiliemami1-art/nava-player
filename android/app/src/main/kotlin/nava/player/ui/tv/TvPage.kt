package nava.player.ui.tv

import nava.player.ui.components.TopShade
import nava.player.ui.components.GridHandle
import nava.player.ui.Screen
import nava.player.media.Kind
import kotlinx.coroutines.launch
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.derivedStateOf
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.grid.LazyGridItemSpanScope
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.LazyRow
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
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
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
import nava.player.core.TvSource
import nava.player.core.t
import nava.player.tv.Channel
import nava.player.tv.Groups
import nava.player.ui.LocalApp
import nava.player.ui.components.Chip
import nava.player.ui.components.Empty
import nava.player.ui.components.Field
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.MainButton
import nava.player.ui.components.NavaWave
import nava.player.ui.components.PageHeader
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Sheet
import nava.player.ui.components.Txt
import nava.player.ui.home.ChannelTile
import nava.player.ui.library.offsetOut
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

@Composable
fun TvPage(bottom: Dp) {
    val app = LocalApp.current; val tv = app.graph.television; val c = Nava.c
    LaunchedEffect(Unit) { tv.open() }
    val state by tv.state.collectAsState(); val settings by app.graph.settings.state.collectAsState(); val playing by app.graph.player.state.collectAsState()
    var group by rememberSaveable(state.source?.url) { mutableStateOf("") }
    var choosing by remember { mutableStateOf(false) }; var adding by remember { mutableStateOf(false) }; var held by remember { mutableStateOf<Channel?>(null) }
    val groups = remember(state.channels) { state.channels.groupingBy { it.group }.eachCount().toList().sortedByDescending { it.second }.map { it.first } }
    val list = remember(state.channels, group) { state.channels.filter { group.isEmpty() || it.group == group } }
    // what this viewer watches stands first and larger: the favourites, then what was on lately
    val history by app.graph.history.state.collectAsState()
    val mine = remember(state.channels, settings.tvFavorites, history) {
        val favourite = state.channels.filter { it.url in settings.tvFavorites }.map { it.entry() }
        (favourite + history.items.filter { it.entry.kind == Kind.Channel && it.entry.uri !in settings.tvFavorites }.map { it.entry }).distinctBy { it.uri }.take(16)
    }
    val scope = rememberCoroutineScope(); val whole: (LazyGridItemSpanScope.() -> GridItemSpan) = { GridItemSpan(maxLineSpan) }; val before = if (mine.isNotEmpty()) 3 else 2
    val shelves = @Composable {
        fun to(g: String) { group = g; if (app.tv.firstVisibleItemIndex >= before) scope.launch { app.tv.scrollToItem(before - 1) } }
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp)) { Chip(t("همه", "All"), group.isEmpty()) { to("") }; if (groups.size > 1) groups.take(24).forEach { g -> Chip(Groups.name(g), group == g) { to(g) } } }
    }
    val under by remember(before) { derivedStateOf { app.tv.firstVisibleItemIndex >= before } }

    Box(Modifier.fillMaxSize()) {
    LazyVerticalGrid(GridCells.Adaptive(104.dp), Modifier.fillMaxSize(), app.tv, PaddingValues(start = 20.dp, end = 20.dp, bottom = bottom), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
        item("head", whole, "head") {
            Column(Modifier.offsetOut().statusBarsPadding()) {
                PageHeader(t("تلویزیون زنده", "Live TV"), state.source?.let { it.name + if (state.channels.isNotEmpty()) t("، ", ", ") + Fa.count(state.channels.size, "شبکه", "channel") else "" }) {
                    RoundButton(R.drawable.ic_list, t("فهرست‌ها", "Lists"), size = 46.dp, plain = true) { choosing = true }
                    RoundButton(R.drawable.ic_search, t("جستجو", "Search"), size = 46.dp, plain = true) { app.go(Screen.Search) }
                }
                if (state.problem.isNotEmpty() && state.channels.isNotEmpty()) Row(Modifier.padding(horizontal = 20.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) { Ic(R.drawable.ic_info, c.dim, 16.dp); Txt(state.problem, Type.small, c.dim) }
            }
        }
        if (state.channels.isNotEmpty()) {
            if (mine.isNotEmpty()) item("mine", whole, "mine") {
                LazyRow(Modifier.offsetOut(), contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    items(mine, { it.uri }) { e -> ChannelTile(e, Modifier.width(158.dp), on = playing.entry?.uri == e.uri, heart = e.uri in settings.tvFavorites, onLong = { held = state.channels.firstOrNull { it.url == e.uri } }) { app.play(mine, mine.indexOf(e)) } }
                }
            }
            item("groups", whole, "groups") { Box(Modifier.offsetOut()) { shelves() } }
        }
        when {
            state.channels.isEmpty() && state.loading -> item(span = { GridItemSpan(maxLineSpan) }) { Box(Modifier.fillMaxWidth().height(300.dp), Alignment.Center) { NavaWave(Modifier.size(74.dp, 40.dp)) } }
            state.channels.isEmpty() -> item(span = { GridItemSpan(maxLineSpan) }) { Empty(t("فهرستی باز نیست", "No list is open"), state.problem.ifEmpty { t("یک فهرست شبکه انتخاب کنید یا فهرست خودتان را اضافه کنید.", "Choose a channel list, or add your own.") }, action = t("دوباره", "Try again"), icon = R.drawable.ic_refresh) { tv.open(refresh = true) } }
            else -> items(list, { it.url }, contentType = { "channel" }) { ch ->
                ChannelTile(ch.entry(), on = playing.entry?.uri == ch.url, heart = ch.url in settings.tvFavorites, badge = Fa.ltr(ch.quality), dead = ch.url in app.graph.player.failedChannels, onLong = { held = ch }) { app.play(list.map { it.entry() }, list.indexOf(ch)) }
            }
        }
    }

    TopShade(under && state.channels.isNotEmpty()) { shelves() }
    GridHandle(app.tv, list.size, before, 110.dp, bottom) { list.getOrNull(it)?.name?.take(16) ?: "" }
    }

    if (choosing) Sheet({ choosing = false }, t("فهرست‌های شبکه", "Channel lists")) {
        tv.sources.forEach { s ->
            val mine = s in settings.tvSources
            Line(s.name, line = if (mine) s.url.substringAfter("://").substringBefore('/') else t("شبکه‌هایی که خود پخش‌کننده‌ها آزاد گذاشته‌اند", "Channels their broadcasters made freely available"), icon = if (mine) R.drawable.ic_link else R.drawable.ic_globe, chosen = s.url == state.source?.url,
                trailing = if (mine) ({ RoundButton(R.drawable.ic_delete, t("حذف فهرست", "Remove the list"), size = 40.dp, glyph = 18.dp, plain = true) { tv.remove(s) } }) else null) { tv.open(s); choosing = false }
        }
        Line(t("به‌روزرسانی فهرست", "Refresh the list"), icon = R.drawable.ic_refresh) { tv.open(refresh = true); choosing = false }
        Line(t("افزودن فهرست خودم", "Add my own list"), icon = R.drawable.ic_add) { choosing = false; adding = true }
    }
    if (adding) AddList({ adding = false }, { app.pickList() }) { name, url -> tv.add(name, url); adding = false }
    held?.let { ch ->
        Sheet({ held = null }, ch.name, listOf(ch.groupName, if (ch.geoBlocked) t("فقط در بعضی کشورها", "Only in some countries") else "", if (ch.notAlways) t("شبانه‌روزی نیست", "Not on air all day") else "").filter { it.isNotEmpty() }.joinToString(t("، ", ", "))) {
            Line(t("پخش", "Play"), icon = R.drawable.ic_play) { held = null; app.play(list.map { it.entry() }, list.indexOf(ch)) }
            val fav = ch.url in settings.tvFavorites
            Line(if (fav) t("برداشتن از دلخواه‌ها", "Remove from favourites") else t("افزودن به دلخواه‌ها", "Add to favourites"), icon = if (fav) R.drawable.ic_heart_on else R.drawable.ic_heart) { held = null; tv.favorite(ch) }
        }
    }
}

@Composable
private fun AddList(onClose: () -> Unit, onFile: () -> Unit, onAdd: (String, String) -> Unit) {
    var name by remember { mutableStateOf("") }; var url by remember { mutableStateOf("") }; val ok = url.trim().matches(Regex("(?i)https?://\\S+"))
    Sheet(onClose, t("فهرست تازه", "A new list"), t("لینک M3U سرویس تلویزیون خود را بگذارید.", "Paste the M3U address of your television service.")) {
        Column(Modifier.padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(12.dp)) {
            Field(url, { url = it }, t("لینک فهرست", "List address"), icon = R.drawable.ic_link, latin = true)
            Field(name, { name = it }, t("نام (اختیاری)", "Name (optional)"), icon = R.drawable.ic_edit)
            Spacer(Modifier.height(2.dp))
            MainButton(t("افزودن", "Add"), R.drawable.ic_check, Modifier.fillMaxWidth(), enabled = ok) { onAdd(name, url) }
            GlassButton(t("انتخاب از فایل", "Choose a file"), R.drawable.ic_file, Modifier.fillMaxWidth()) { onClose(); onFile() }
        }
    }
}
