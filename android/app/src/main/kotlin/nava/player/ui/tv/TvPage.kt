package nava.player.ui.tv

import androidx.activity.compose.BackHandler
import androidx.compose.foundation.background
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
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
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.GridItemSpan
import androidx.compose.foundation.lazy.grid.LazyGridItemSpanScope
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.derivedStateOf
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import nava.player.R
import nava.player.core.Fa
import nava.player.core.Lang
import nava.player.core.t
import nava.player.media.Kind
import nava.player.playback.PlayerState
import nava.player.tv.Channel
import nava.player.tv.Groups
import nava.player.tv.Programme
import nava.player.ui.LocalApp
import nava.player.ui.components.Chip
import nava.player.ui.components.Empty
import nava.player.ui.components.Field
import nava.player.ui.components.GlassButton
import nava.player.ui.components.GridHandle
import nava.player.ui.components.Group
import nava.player.ui.components.Ic
import nava.player.ui.components.Line
import nava.player.ui.components.MainButton
import nava.player.ui.components.NavaWave
import nava.player.ui.components.PageHeader
import nava.player.ui.components.ProgressLine
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Sheet
import nava.player.ui.components.TopShade
import nava.player.ui.components.Txt
import nava.player.ui.components.press
import nava.player.ui.home.ChannelLogo
import nava.player.ui.home.ChannelTile
import nava.player.ui.library.offsetOut
import nava.player.ui.player.actual
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

private const val FAVOURITE = "\u0001favourite"; private const val RECENT = "\u0001recent"

/** The time of day for the guide; it moves twice a minute. */
@Composable
fun clock(): Long { val t by produceState(System.currentTimeMillis()) { while (true) { delay(30_000); value = System.currentTimeMillis() } }; return t }

/** How the connection to the channel that plays is doing, with the quality that is really on the screen. */
fun onAir(s: PlayerState): String = when {
    s.error != null -> t("پخش نشد", "Didn't open")
    s.reconnecting > 0 || s.waiting && s.buffering -> t("دوباره وصل می‌شود", "Reconnecting")
    s.loading -> t("وصل می‌شود", "Connecting")
    s.paused -> t("نگه داشته شده", "Paused")
    else -> listOf(t("زنده", "Live"), actual(s)).filter { it.isNotEmpty() }.joinToString(Fa.SEP)
}

@Composable
fun TvPage(bottom: Dp) {
    val app = LocalApp.current; val tv = app.graph.television; val c = Nava.c
    LaunchedEffect(Unit) { tv.open() }
    val state by tv.state.collectAsState(); val settings by app.graph.settings.state.collectAsState(); val playing by app.graph.player.state.collectAsState(); val time = clock()
    var group by rememberSaveable(state.source?.url) { mutableStateOf("") }; var searching by rememberSaveable { mutableStateOf(false) }; var query by rememberSaveable { mutableStateOf("") }
    var more by remember { mutableStateOf(false) }; var adding by remember { mutableStateOf(false) }; var guiding by remember { mutableStateOf(false) }; var held by remember { mutableStateOf<Channel?>(null) }
    val rows = settings.tvView == "list"; val guide = state.guide
    val groups = remember(state.channels) { state.channels.groupingBy { it.group }.eachCount().toList().sortedByDescending { it.second }.map { it.first } }
    // what this viewer watches stands first and larger: the favourites, then what was on lately
    val history by app.graph.history.state.collectAsState()
    val recent = remember(history) { history.items.filter { it.entry.kind == Kind.Channel }.map { it.entry.uri } }
    val list = remember(state.channels, group, query, settings.tvSort, if (group == FAVOURITE) settings.tvFavorites else null, if (group == RECENT || settings.tvSort == "recent") recent else null, if (query.isNotEmpty()) guide else null) {
        val q = fold(query); val order = recent.withIndex().associate { it.value to it.index }
        state.channels.filter { ch ->
            (when (group) { "" -> true; FAVOURITE -> ch.url in settings.tvFavorites; RECENT -> ch.url in order; else -> ch.group == group }) &&
                (q.isEmpty() || q in fold(ch.name) || q in fold(ch.groupName) || q == ch.number.toString() || guide.now(ch, System.currentTimeMillis())?.let { q in fold(it.title) } == true)
        }.let { l -> when { group == RECENT || settings.tvSort == "recent" -> l.sortedBy { order[it.url] ?: Int.MAX_VALUE }; settings.tvSort == "name" -> { val by = java.text.Collator.getInstance(java.util.Locale(if (Lang.fa) "fa" else "en")); l.sortedWith { a, b -> by.compare(a.name, b.name) } }; else -> l } }
    }
    val mine = remember(state.channels, settings.tvFavorites, history) {
        val favourite = state.channels.filter { it.url in settings.tvFavorites }.map { it.entry() }
        (favourite + history.items.filter { it.entry.kind == Kind.Channel && it.entry.uri !in settings.tvFavorites }.map { it.entry }).distinctBy { it.uri }.take(16)
    }
    val scope = rememberCoroutineScope(); val whole: (LazyGridItemSpanScope.() -> GridItemSpan) = { GridItemSpan(maxLineSpan) }; val first = mine.isNotEmpty() && query.isEmpty() && group.isEmpty(); val before = if (first) 3 else 2
    val shelves = @Composable {
        fun to(g: String) { group = g; if (app.tv.firstVisibleItemIndex >= before) scope.launch { app.tv.scrollToItem(1) } }
        Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp)) {
            Chip(t("همه", "All"), group.isEmpty()) { to("") }
            if (settings.tvFavorites.isNotEmpty()) Chip(t("دلخواه‌ها", "Favourites"), group == FAVOURITE, icon = R.drawable.ic_heart) { to(FAVOURITE) }
            if (recent.isNotEmpty()) Chip(t("تازه‌دیده‌ها", "Recent"), group == RECENT, icon = R.drawable.ic_history) { to(RECENT) }
            if (groups.size > 1) groups.take(40).forEach { g -> Chip(Groups.name(g), group == g) { to(g) } }
        }
    }
    val under by remember(before) { derivedStateOf { app.tv.firstVisibleItemIndex >= before } }
    fun open(ch: Channel) { app.play(list.map { it.entry() }, list.indexOf(ch)) }
    BackHandler(searching) { searching = false; query = "" }

    Box(Modifier.fillMaxSize()) {
    LazyVerticalGrid(GridCells.Adaptive(if (rows) 330.dp else 104.dp), Modifier.fillMaxSize(), app.tv, PaddingValues(start = 20.dp, end = 20.dp, bottom = bottom), horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(if (rows) 6.dp else 16.dp)) {
        item("head", whole, "head") {
            Column(Modifier.offsetOut().statusBarsPadding()) {
                PageHeader(t("تلویزیون زنده", "Live TV"), state.source?.let { Fa.own(tv.nameOf(it)) + if (state.channels.isNotEmpty()) t("، ", ", ") + Fa.count(state.channels.size, "شبکه", "channel") else "" }) {
                    RoundButton(if (searching) R.drawable.ic_close else R.drawable.ic_search, if (searching) t("بستن جستجو", "Close the search") else t("جستجو در شبکه‌ها", "Search the channels"), size = 44.dp, plain = true) { searching = !searching; query = "" }
                    RoundButton(if (rows) R.drawable.ic_grid else R.drawable.ic_list, if (rows) t("نمای شبکه‌ای", "Show as a grid") else t("نمای فهرستی", "Show as a list"), size = 44.dp, plain = true) { app.graph.settings.update { it.copy(tvView = if (rows) "grid" else "list") } }
                    RoundButton(R.drawable.ic_more, t("فهرست‌ها، ترتیب و راهنما", "Lists, order and guide"), size = 44.dp, plain = true) { more = true }
                }
                if (searching) { val focus = remember { FocusRequester() }; LaunchedEffect(Unit) { focus.requestFocus() }; Field(query, { query = it }, t("نام شبکه یا برنامه", "Channel or programme"), Modifier.padding(horizontal = 20.dp).padding(bottom = 6.dp).focusRequester(focus), R.drawable.ic_search, action = ImeAction.Search) }
                if (state.problem != null && state.channels.isNotEmpty()) Row(Modifier.padding(horizontal = 20.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) { Ic(R.drawable.ic_info, c.dim, 16.dp); Txt(state.problem?.text ?: "", Type.small, c.dim) }
            }
        }
        if (state.channels.isNotEmpty()) {
            if (first) item("mine", whole, "mine") {
                LazyRow(Modifier.offsetOut(), contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    items(mine, { it.uri }) { e -> val on = playing.entry?.uri == e.uri; ChannelTile(e, Modifier.width(158.dp).animateItem(), on, e.uri in settings.tvFavorites, if (on) actual(playing) else "", now = tv.now(e.uri, time), time = time, line = !guide.isEmpty, onLong = { held = state.channels.firstOrNull { it.url == e.uri } }) { app.play(mine, mine.indexOf(e)) } }
                }
            }
            item("groups", whole, "groups") { Box(Modifier.offsetOut()) { shelves() } }
        }
        when {
            state.channels.isEmpty() && state.loading -> item(span = { GridItemSpan(maxLineSpan) }) { Box(Modifier.fillMaxWidth().height(300.dp), Alignment.Center) { NavaWave(Modifier.size(74.dp, 40.dp)) } }
            state.channels.isEmpty() -> item(span = { GridItemSpan(maxLineSpan) }) { Empty(t("فهرستی باز نیست", "No list is open"), state.problem?.text ?: t("یک فهرست شبکه انتخاب کنید یا فهرست خودتان را اضافه کنید.", "Choose a channel list, or add your own."), action = t("دوباره", "Try again"), icon = R.drawable.ic_refresh) { tv.open(refresh = true) } }
            list.isEmpty() -> item(span = { GridItemSpan(maxLineSpan) }) { Txt(if (query.isNotEmpty()) t("شبکه یا برنامه‌ای با این نام نیست.", "No channel or programme has this name.") else t("اینجا هنوز شبکه‌ای نیست.", "There are no channels here yet."), Type.body, c.dim, Modifier.fillMaxWidth().padding(vertical = 40.dp), align = TextAlign.Center) }
            rows -> items(list, { it.url }, contentType = { "row" }) { ch -> val on = playing.entry?.uri == ch.url
                ChannelRow(ch, Modifier.animateItem(), if (on) playing else null, ch.url in settings.tvFavorites, ch.url in app.graph.player.failedChannels, guide.now(ch, time), guide.next(ch, time), time, { held = ch }) { open(ch) }
            }
            else -> items(list, { it.url }, contentType = { "channel" }) { ch -> val on = playing.entry?.uri == ch.url
                ChannelTile(ch.entry(), Modifier.animateItem(), on, ch.url in settings.tvFavorites, if (on) actual(playing) else Fa.ltr(Fa.digits(ch.quality)), ch.url in app.graph.player.failedChannels, guide.now(ch, time), time, !guide.isEmpty, { held = ch }) { open(ch) }
            }
        }
    }

    TopShade(under && state.channels.isNotEmpty()) { shelves() }
    GridHandle(app.tv, list.size, before, 110.dp, bottom) { list.getOrNull(it)?.name?.take(16) ?: "" }
    }

    if (more) Sheet({ more = false }, t("فهرست‌ها، ترتیب و راهنما", "Lists, order and guide")) {
        Group(t("ترتیب شبکه‌ها", "Order of the channels")) {
            FlowRow(Modifier.padding(horizontal = 14.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp), Arrangement.spacedBy(8.dp)) {
                listOf("list" to t("مثل خود فهرست", "As in the list"), "name" to t("نام", "Name"), "recent" to t("تازه‌دیده‌ها اول", "Recently watched first")).forEach { (k, n) -> Chip(n, settings.tvSort == k) { app.graph.settings.update { it.copy(tvSort = k) } } }
            }
        }
        Group(t("فهرست شبکه‌ها", "Channel lists")) {
            tv.sources.forEach { s ->
                val own = s in settings.tvSources
                Line(s.name, line = if (own) (if (s.url.startsWith("content:")) t("از فایل", "From a file") else s.url.substringAfter("://").substringBefore('/').substringAfterLast('@')) else t("شبکه‌هایی که خود پخش‌کننده‌ها آزاد گذاشته‌اند", "Channels their broadcasters made freely available"), icon = if (own) R.drawable.ic_link else R.drawable.ic_globe, chosen = s.url == state.source?.url,
                    trailing = if (own) ({ RoundButton(R.drawable.ic_delete, t("حذف فهرست", "Remove the list"), size = 48.dp, glyph = 18.dp, plain = true) { tv.remove(s) } }) else null) { tv.open(s); more = false }
            }
            Line(t("افزودن فهرست خودم", "Add my own list"), icon = R.drawable.ic_add) { more = false; adding = true }
            Line(t("به‌روزرسانی فهرست و راهنما", "Refresh the list and the guide"), icon = R.drawable.ic_refresh) { tv.open(refresh = true); more = false }
        }
        Group(t("راهنمای برنامه‌ها", "Programme guide")) {
            Line(t("نشانی راهنما (XMLTV)", "Address of the guide (XMLTV)"), icon = R.drawable.ic_timer, line = when {
                state.guideLoading -> t("در حال دریافت", "Downloading")
                state.guideProblem != null && guide.isEmpty -> state.guideProblem?.text
                !guide.isEmpty -> t("برنامهٔ ${Fa.num(guide.stations)} شبکه آماده است", "Programmes of ${guide.stations} channels are ready")
                state.guideUrl.isEmpty() -> t("این فهرست راهنما ندارد؛ می‌توانید نشانی آن را بدهید.", "This list names no guide. You can give its address.")
                else -> t("هنوز دریافت نشده", "Not downloaded yet")
            }) { more = false; guiding = true }
        }
    }
    if (adding) AddList({ adding = false }, { app.pickList() }) { name, url, epg -> tv.add(name, url, epg); adding = false }
    if (guiding) GuideAddress(settings.tvGuides[state.source?.url] ?: "", { guiding = false }) { tv.setGuide(it); guiding = false }
    held?.let { ch ->
        Sheet({ held = null }, ch.name, listOf(ch.groupName, t("شمارهٔ ${Fa.num(ch.number)}", "Number ${ch.number}"), Fa.ltr(Fa.digits(ch.quality)).takeIf { ch.quality.isNotEmpty() } ?: "", if (ch.geoBlocked) t("فقط در بعضی کشورها", "Only in some countries") else "", if (ch.notAlways) t("شبانه‌روزی نیست", "Not on air all day") else "").filter { it.isNotEmpty() }.joinToString(t("، ", ", "))) {
            Line(t("پخش", "Play"), icon = R.drawable.ic_play) { held = null; if (ch in list) open(ch) else app.play(listOf(ch.entry())) }
            val fav = ch.url in settings.tvFavorites
            Line(if (fav) t("برداشتن از دلخواه‌ها", "Remove from favourites") else t("افزودن به دلخواه‌ها", "Add to favourites"), icon = if (fav) R.drawable.ic_heart_on else R.drawable.ic_heart) { held = null; tv.favorite(ch) }
            val shows = remember(ch, guide) { guide.of(ch).filter { it.to > System.currentTimeMillis() }.take(24) }
            if (shows.isNotEmpty()) Group(t("برنامه‌ها", "Programmes")) { shows.forEach { p -> ProgrammeLine(p, time) } }
        }
    }
}

private fun fold(s: String) = Fa.ascii(s).lowercase().replace('ي', 'ی').replace('ك', 'ک').replace("\u200c", " ").trim()

@Composable
fun ProgrammeLine(p: Programme, time: Long) {
    val c = Nava.c; val on = time in p.from until p.to
    Row(Modifier.fillMaxWidth().semantics(true) {}.padding(horizontal = 16.dp, vertical = 9.dp), Arrangement.spacedBy(14.dp)) {
        Txt(Fa.clock(p.from), Type.label, if (on) c.ink else c.dim, Modifier.width(46.dp), 1)
        Column(Modifier.weight(1f)) {
            Txt(p.title, Type.item, if (on) c.ink else c.text, raw = true, modifier = Modifier.fillMaxWidth())
            if (on) ProgressLine(p.progress(time), Modifier.padding(vertical = 6.dp), over = !c.light, height = 3.dp)
            if (p.about.isNotEmpty()) Txt(p.about, Type.small, c.dim, lines = 3, raw = true, modifier = Modifier.fillMaxWidth())
        }
    }
}

/** A channel as a line: its logo, what is on now and until when, and what follows. */
@Composable
private fun ChannelRow(ch: Channel, modifier: Modifier, playing: PlayerState?, heart: Boolean, dead: Boolean, now: Programme?, next: Programme?, time: Long, onLong: () -> Unit, onClick: () -> Unit) {
    val c = Nava.c; val on = playing != null
    Row(modifier.fillMaxWidth().press(scale = 0.985f, onLong = onLong, onClick = onClick).graphicsLayer { alpha = if (dead && !on) 0.5f else 1f }.clip(RoundedCornerShape(c.radius)).background(if (on) c.soft else Color.Transparent).padding(vertical = 6.dp, horizontal = if (on) 6.dp else 0.dp), Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
        ChannelLogo(ch.entry(), Modifier.size(92.dp, 58.dp), on, 10.dp)
        Column(Modifier.weight(1f)) {
            Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(7.dp)) {
                Txt(ch.name, Type.item, if (on) c.ink else c.text, Modifier.weight(1f, false), 1, raw = true)
                if (heart) Ic(R.drawable.ic_heart_on, c.ink, 13.dp)
            }
            if (now != null) {
                Txt(now.title, Type.small, c.text.copy(alpha = 0.86f), lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
                Row(Modifier.padding(top = 3.dp), Arrangement.spacedBy(9.dp), Alignment.CenterVertically) { ProgressLine(now.progress(time), Modifier.width(54.dp), over = !c.light, height = 3.dp); Txt(t("تا ", "until ") + Fa.clock(now.to) + (next?.let { Fa.SEP + Fa.own(it.title) } ?: ""), Type.tiny, c.dim, lines = 1, modifier = Modifier.weight(1f)) }
            } else if (!on) Txt(if (dead) t("پخش نشد", "Didn't open") else ch.groupName, Type.small, c.dim, lines = 1, modifier = Modifier.fillMaxWidth())
            if (playing != null) Txt(onAir(playing), Type.tiny, if (playing.error != null) c.danger else c.ink, lines = 1, modifier = Modifier.fillMaxWidth())
        }
        if (on) NavaWave(Modifier.padding(end = 6.dp).size(20.dp, 16.dp), 4) else if (ch.quality.isNotEmpty()) Txt(Fa.ltr(Fa.digits(ch.quality)), Type.tiny, c.dim, lines = 1)
    }
}

@Composable
private fun GuideAddress(old: String, onClose: () -> Unit, onDone: (String) -> Unit) {
    var url by remember { mutableStateOf(old) }; val ok = url.isBlank() || url.trim().matches(Regex("(?i)https?://\\S+"))
    Sheet(onClose, t("راهنمای برنامه‌ها", "Programme guide"), t("نشانی یک فایل XMLTV، ساده یا فشرده (gz). اگر خالی بماند، راهنمایی که خود فهرست معرفی کرده به کار می‌رود.", "The address of an XMLTV file, plain or compressed (gz). Left empty, the guide the list itself names is used.")) {
        Column(Modifier.padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(12.dp)) {
            Field(url, { url = it }, "https://example.com/guide.xml.gz", icon = R.drawable.ic_link, latin = true)
            MainButton(t("ذخیره", "Save"), R.drawable.ic_check, Modifier.fillMaxWidth(), enabled = ok) { onDone(url) }
        }
    }
}

@Composable
private fun AddList(onClose: () -> Unit, onFile: () -> Unit, onAdd: (String, String, String) -> Unit) {
    var name by remember { mutableStateOf("") }; var url by remember { mutableStateOf("") }; var epg by remember { mutableStateOf("") }; val address = Regex("(?i)https?://\\S+"); val ok = url.trim().matches(address) && (epg.isBlank() || epg.trim().matches(address))
    Sheet(onClose, t("فهرست تازه", "A new list"), t("لینک M3U سرویس تلویزیون خود را بگذارید. نشانی فقط روی همین گوشی می‌ماند.", "Paste the M3U address of your television service. It stays on this phone.")) {
        Column(Modifier.padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(12.dp)) {
            Field(url, { url = it }, t("لینک فهرست", "List address"), icon = R.drawable.ic_link, latin = true, action = ImeAction.Next)
            Field(name, { name = it }, t("نام (اختیاری)", "Name (optional)"), icon = R.drawable.ic_edit, action = ImeAction.Next)
            Field(epg, { epg = it }, t("راهنمای برنامه‌ها، XMLTV (اختیاری)", "Programme guide, XMLTV (optional)"), icon = R.drawable.ic_timer, latin = true)
            Spacer(Modifier.height(2.dp))
            MainButton(t("افزودن", "Add"), R.drawable.ic_check, Modifier.fillMaxWidth(), enabled = ok) { onAdd(name, url, epg) }
            GlassButton(t("انتخاب از فایل", "Choose a file"), R.drawable.ic_file, Modifier.fillMaxWidth()) { onClose(); onFile() }
        }
    }
}
