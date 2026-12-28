package nava.player.ui

import android.net.Uri
import androidx.compose.foundation.lazy.LazyListState
import androidx.compose.foundation.lazy.grid.LazyGridState
import androidx.compose.runtime.Stable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.staticCompositionLocalOf
import androidx.core.net.toUri
import androidx.navigation3.runtime.NavKey
import dev.chrisbanes.haze.HazeState
import kotlinx.coroutines.launch
import kotlinx.serialization.Serializable
import nava.player.AppGraph
import nava.player.core.Net
import nava.player.core.t
import nava.player.media.HistoryEntry
import nava.player.media.Kind
import nava.player.media.Library
import nava.player.media.MediaEntry
import nava.player.media.Palette
import nava.player.media.Title

@Serializable sealed interface Screen : NavKey {
    @Serializable data object Home : Screen
    @Serializable data object LibraryPage : Screen
    @Serializable data object Music : Screen
    @Serializable data object Tv : Screen
    @Serializable data object SettingsPage : Screen
    @Serializable data object Search : Screen
    @Serializable data class Details(val key: String, val from: String = "library") : Screen
    @Serializable data class Album(val id: Long) : Screen
    @Serializable data class Artist(val name: String) : Screen
    @Serializable data class Folder(val name: String) : Screen
    @Serializable data class Section(val id: String) : Screen
    val tab: Boolean get() = this is Home || this is LibraryPage || this is Music || this is Tv || this is SettingsPage
}

/** What has just left the screen, and what is about to come, stays ready: turning back costs nothing. */
@OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
private val rows = androidx.compose.foundation.lazy.layout.LazyLayoutCacheWindow(ahead = androidx.compose.ui.unit.Dp(700f), behind = androidx.compose.ui.unit.Dp(1100f))
@OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
private val tiles = androidx.compose.foundation.lazy.layout.LazyLayoutCacheWindow(ahead = androidx.compose.ui.unit.Dp(420f), behind = androidx.compose.ui.unit.Dp(420f))

/** A page whose light follows a finger: every light it may need, the two it is between, and how far down the window stands. */
class StageLight(val around: () -> List<Palette.Light>, val between: () -> nava.player.ui.theme.Between?, val offset: () -> Float)

data class Notice(val text: String, val icon: Int, val action: String? = null, val run: () -> Unit = {}, val at: Long = System.nanoTime())

/** What the whole interface shares: where we are, what lights the room, and the ways out to the system. */
@Stable
@OptIn(androidx.compose.foundation.ExperimentalFoundationApi::class)
class AppUi(val graph: AppGraph, val appContext: android.content.Context) {
    val stack = mutableStateListOf<Screen>(Screen.Home)
    val here: Screen get() = stack.last()
    val tab: Screen get() = stack.last { it.tab }

    var playerOpen by mutableStateOf(false)
    var pip by mutableStateOf(false)
    var light by mutableStateOf<Palette.Light?>(null)
    val stages = androidx.compose.runtime.mutableStateMapOf<Screen, StageLight>()
    /** The bar at the bottom makes itself small while the page is read. */
    var small by mutableStateOf(false)
    var notice by mutableStateOf<Notice?>(null)
    var linkSheet by mutableStateOf<String?>(null)
    val haze = HazeState()
    var canRead by mutableStateOf(graph.library.canReadVideo)
    var canReadAll by mutableStateOf(graph.library.canReadAll)

    // pages keep their place when another tab is opened
    val home = LazyListState(rows); val library = LazyGridState(tiles); val music = LazyListState(rows); val tv = LazyGridState(tiles)

    // ways out to Android, filled in by the activity
    var askPermission: () -> Unit = {}
    var askAllFiles: () -> Unit = {}
    var pickFiles: () -> Unit = {}
    var pickFolder: () -> Unit = {}
    var pickSubtitle: () -> Unit = {}
    var pickList: () -> Unit = {}
    var enterPip: () -> Unit = {}
    var share: (Uri, String) -> Unit = { _, _ -> }
    var browse: (String) -> Unit = {}
    var clipboard: () -> String? = { null }

    fun go(screen: Screen) {
        if (screen == here) return
        if (screen.tab) { while (stack.size > 1) stack.removeAt(stack.lastIndex); if (screen != Screen.Home) stack.add(screen) } else stack.add(screen)
    }
    fun toTop(screen: Screen) { graph.scope.launch { when (screen) { Screen.Home -> home.scrollToItem(0); Screen.LibraryPage -> library.scrollToItem(0); Screen.Music -> music.scrollToItem(0); Screen.Tv -> tv.scrollToItem(0); else -> {} } } }
    fun back() { if (stack.size > 1) stack.removeAt(stack.lastIndex) }

    fun play(list: List<MediaEntry>, index: Int = 0, from: Double? = null, open: Boolean = true) { graph.player.play(list, index, from); if (open) playerOpen = true }
    fun play(e: MediaEntry, from: Double? = null) = play(siblings(e).let { it.first }, siblings(e).second, from)
    fun resume(h: HistoryEntry) = play(h.entry, if (h.finished) 0.0 else h.position)

    /** An episode brings the rest of its show along, so the next one can follow. */
    fun siblings(e: MediaEntry): Pair<List<MediaEntry>, Int> {
        val title = graph.library.content.value.titles.firstOrNull { it.key == e.groupKey && it.isSeries } ?: return listOf(e) to 0
        val at = title.items.indexOfFirst { it.uri == e.uri }
        return if (at < 0) listOf(e) to 0 else title.items to at
    }

    fun openLink(raw: String) {
        val url = raw.trim(); if (!url.matches(Regex("(?i)(https?|rtsp|rtmp|mms)://\\S+"))) { say(t("این یک لینک پخش نیست.", "That isn't an address Nava can play."), nava.player.R.drawable.ic_warning); return }
        if (Regex("(?i)\\.m3u(?!8)|[?&]type=m3u").containsMatchIn(url)) { graph.television.add("", url); go(Screen.Tv); return }
        val name = Uri.decode(url.substringBefore('?').trimEnd('/').substringAfterLast('/')).ifEmpty { url.toUri().host ?: url }
        play(listOf(MediaEntry(url, name, if (Library.kindOf(name) == Kind.Audio) Kind.Audio else if (Library.kindOf(name) == Kind.Video) Kind.Video else Kind.Stream, name, agent = Net.AGENT)))
    }

    fun openUris(uris: List<Uri>, from: Double? = null) { graph.scope.launch { val list = uris.map { graph.library.describe(it) }; if (list.isNotEmpty()) play(list, 0, from) } }
    fun openFolder(tree: Uri) {
        graph.scope.launch {
            val list = graph.library.folder(tree)
            if (list.isEmpty()) say(t("در این پوشه فیلم یا آهنگی نیست.", "There are no films or songs in this folder."), nava.player.R.drawable.ic_folder)
            else play(list.filter { it.kind == Kind.Video }.ifEmpty { list })
        }
    }

    fun say(text: String, icon: Int = nava.player.R.drawable.ic_info, action: String? = null, run: () -> Unit = {}) { notice = Notice(text, icon, action, run) }

    fun mark(e: MediaEntry, seen: Boolean) = graph.history.update { h ->
        val old = h.items.firstOrNull { it.entry.uri == e.uri }
        val now = (old ?: HistoryEntry(e, seconds = e.seconds)).copy(finished = seen, position = if (seen) e.seconds else 0.0, at = System.currentTimeMillis())
        nava.player.media.History(if (old == null) listOf(now) + h.items else h.items.map { if (it === old) now else it })
    }
    fun forget(e: MediaEntry) = graph.history.update { h -> nava.player.media.History(h.items.filter { it.entry.uri != e.uri }) }

    fun title(key: String): Title? = graph.library.content.value.titles.firstOrNull { it.key == key }
}

val LocalApp = staticCompositionLocalOf<AppUi> { error("no app") }
