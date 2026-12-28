package nava.player.ui.search

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.produceState
import androidx.compose.runtime.remember
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.withContext
import nava.player.R
import nava.player.core.Fa
import nava.player.core.t
import nava.player.media.Library
import nava.player.media.MediaEntry
import nava.player.media.MediaNameParser
import nava.player.media.Title
import nava.player.tv.Channel
import nava.player.ui.LocalApp
import nava.player.ui.Screen
import nava.player.ui.components.Chip
import nava.player.ui.components.Cover
import nava.player.ui.components.Empty
import nava.player.ui.components.Field
import nava.player.ui.components.Line
import nava.player.ui.components.Poster
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Section
import nava.player.ui.components.Txt
import nava.player.ui.components.press
import nava.player.ui.home.ChannelTile
import nava.player.ui.library.sharedPoster
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type

internal class Found(val titles: List<Title> = emptyList(), val episodes: List<MediaEntry> = emptyList(), val songs: List<MediaEntry> = emptyList(), val albums: List<List<MediaEntry>> = emptyList(), val channels: List<Channel> = emptyList()) {
    val nothing: Boolean get() = titles.isEmpty() && episodes.isEmpty() && songs.isEmpty() && channels.isEmpty()
}

/** The same word from a Persian or an Arabic keyboard, with or without the narrow space, in either kind of digits. */
private fun plain(s: String) = MediaNameParser.normalize(Fa.ascii(s).map { when (it) { 'ك' -> 'ک'; 'ي', 'ى' -> 'ی'; 'ة' -> 'ه'; else -> it } }.filter { it != '\u200C' }.joinToString(""))

/** Letters of both keyboards, both kinds of digits and any order of words. */
internal fun find(q: String, content: Library.Content, channels: List<Channel>): Found {
    val words = plain(q).split(' ').filter { it.isNotEmpty() }; if (words.isEmpty()) return Found()
    fun has(vararg text: String): Boolean { val s = plain(text.joinToString(" ")); return words.all { it in s } }
    // a name that begins with what was typed comes first
    fun rank(name: String) = plain(name).let { if (it.startsWith(words[0])) 0 else if (" ${words[0]}" in " $it") 1 else 2 }
    val titles = content.titles.filter { has(it.name, it.year?.toString() ?: "") }.sortedBy { rank(it.name) }
    val shown = titles.mapTo(HashSet()) { it.key }
    val songs = content.songs.filter { has(it.title, it.artist, it.album) }.sortedBy { rank(it.title) }
    return Found(
        titles.take(30), content.videos.filter { it.groupKey !in shown && has(it.name) || it.parsed?.episodeTitle?.let { e -> has(e) } == true }.take(20),
        songs.take(40), songs.filter { it.albumId > 0 && has(it.album, it.artist) }.groupBy { it.albumId }.values.take(12), channels.filter { has(it.name) }.sortedBy { rank(it.name) }.take(24),
    )
}

/** One place to look for everything: films, episodes, songs, channels, or an address to play. */
@Composable
fun SearchPage(bottom: Dp) {
    val app = LocalApp.current; val content by app.graph.library.content.collectAsState(); val settings by app.graph.settings.state.collectAsState()
    var query by rememberSaveable { mutableStateOf("") }; val focus = remember { FocusRequester() }; val keys = LocalSoftwareKeyboardController.current
    LaunchedEffect(Unit) { if (query.isEmpty()) { delay(120); runCatching { focus.requestFocus() } } }
    val channels by produceState(emptyList<Channel>()) { value = app.graph.television.known() }
    val found by produceState<Found?>(null, query, content, channels) { if (query.isBlank()) value = null else { delay(70); value = withContext(Dispatchers.Default) { find(query, content, channels) } } }
    val link = query.trim().takeIf { it.matches(Regex("(?i)(https?|rtsp|rtmp|mms)://\\S+")) }
    fun keep() { val q = query.trim(); if (q.length > 1 && link == null) app.graph.settings.update { it.copy(searches = (listOf(q) + (it.searches - q)).take(10)) } }

    Column(Modifier.fillMaxSize().statusBarsPadding()) {
        Row(Modifier.fillMaxWidth().padding(start = 14.dp, end = 20.dp, top = 8.dp, bottom = 6.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
            RoundButton(R.drawable.ic_back, t("بازگشت", "Back"), size = 48.dp) { app.back() }
            Field(query, { query = it }, t("فیلم، آهنگ، شبکه یا لینک", "Film, song, channel or link"), Modifier.weight(1f).focusRequester(focus), R.drawable.ic_search, action = ImeAction.Search, onAction = { keep(); keys?.hide() })
        }
        val f = found
        LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = bottom)) {
            if (link != null) item("link") { Line(t("پخش این لینک", "Play this address"), Modifier.padding(horizontal = 4.dp, vertical = 8.dp), line = Fa.ltr(link), icon = R.drawable.ic_link) { app.openLink(link) } }
            else if (f == null) {
                if (settings.searches.isNotEmpty()) item("before") {
                    Section(t("جستجوهای پیش", "Earlier searches"), more = t("پاک کردن", "Clear")) { app.graph.settings.update { it.copy(searches = emptyList()) } }
                    FlowRow(Modifier.padding(horizontal = 20.dp), Arrangement.spacedBy(8.dp), Arrangement.spacedBy(8.dp)) { settings.searches.forEach { q -> Chip(q, false, icon = R.drawable.ic_history) { query = q; keys?.hide() } } }
                }
                val years = content.titles.mapNotNull { it.year }.groupingBy { it }.eachCount().toList().sortedByDescending { it.first }.take(8)
                if (years.size > 1) item("years") {
                    Section(t("سال ساخت", "By year"))
                    FlowRow(Modifier.padding(horizontal = 20.dp), Arrangement.spacedBy(8.dp), Arrangement.spacedBy(8.dp)) { years.forEach { (y, _) -> Chip(Fa.num(y), false) { query = "$y"; keys?.hide() } } }
                }
                val artists = content.songs.filter { it.artist.isNotEmpty() }.groupBy { it.artist }.toList().sortedByDescending { it.second.size }.take(8)
                if (artists.isNotEmpty()) item("artists") {
                    Section(t("خواننده‌ها", "Artists"))
                    LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(16.dp)) { items(artists, { it.first }) { (name, l) -> Column(Modifier.width(84.dp).press { app.go(Screen.Artist(name)) }, horizontalAlignment = Alignment.CenterHorizontally) { Cover(l[0], 84.dp, radius = 42.dp); Txt(name, Type.small, lines = 1, raw = true, modifier = Modifier.padding(top = 7.dp), align = androidx.compose.ui.text.style.TextAlign.Center) } } }
                }
            } else {
                if (f.titles.isNotEmpty()) item("titles") {
                    Section(t("فیلم‌ها و سریال‌ها", "Films and series"))
                    LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                        items(f.titles, { it.key }) { x -> Box(Modifier.width(122.dp).press { keep(); if (x.recognised || x.items.size > 1) app.go(Screen.Details(x.key, "search")) else app.play(x.cover) }) { Poster(x, Modifier.sharedPoster("search", x.key), small = true) } }
                    }
                }
                if (f.episodes.isNotEmpty()) { item("episodes") { Section(t("قسمت‌ها و فایل‌ها", "Episodes and files")) }; items(f.episodes, { "e:" + it.uri }) { e -> Line(e.title, Modifier.padding(horizontal = 4.dp), line = e.subtitle, icon = R.drawable.ic_film, raw = true) { keep(); app.play(e) } } }
                if (f.channels.isNotEmpty()) item("channels") {
                    Section(t("شبکه‌ها", "Channels"))
                    LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) { items(f.channels, { it.url }) { ch -> ChannelTile(ch.entry(), Modifier.width(118.dp), badge = Fa.ltr(ch.quality)) { keep(); app.play(f.channels.map { it.entry() }, f.channels.indexOf(ch)) } } }
                }
                if (f.albums.isNotEmpty()) item("albums") {
                    Section(t("آلبوم‌ها", "Albums"))
                    LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(14.dp)) { items(f.albums, { it[0].albumId }) { l -> Column(Modifier.width(122.dp).press { keep(); app.go(Screen.Album(l[0].albumId)) }) { Cover(l[0], 122.dp, radius = Nava.c.radius); Txt(l[0].album, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth().padding(top = 7.dp)) } } }
                }
                if (f.songs.isNotEmpty()) {
                    item("songs") { Section(t("آهنگ‌ها", "Songs")) }
                    itemsIndexed(f.songs, { _, e -> "s:" + e.uri }) { i, e ->
                        Row(Modifier.fillMaxWidth().press(scale = 0.985f) { keep(); app.play(f.songs, i) }.padding(horizontal = 20.dp, vertical = 7.dp), Arrangement.spacedBy(13.dp), Alignment.CenterVertically) {
                            Cover(e, 50.dp); Column(Modifier.weight(1f)) { Txt(e.title, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); Txt(e.artist, Type.small, Nava.c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()) }; Txt(Fa.time(e.seconds), Type.small, Nava.c.dim)
                        }
                    }
                }
                if (f.nothing) item("nothing") { Empty(t("چیزی پیدا نشد", "Nothing found"), t("نامی شبیه «${query.trim()}» در گوشی یا میان شبکه‌ها نیست.", "Nothing on this phone or among the channels is called anything like “${query.trim()}”.")) }
            }
        }
    }
}
