package nava.player.ui

import nava.player.ui.components.LocalRail
import androidx.compose.ui.layout.layout
import nava.player.ui.search.SearchPage
import nava.player.ui.components.sink
import androidx.compose.animation.shrinkVertically
import androidx.compose.animation.expandVertically
import androidx.compose.ui.unit.LayoutDirection
import androidx.compose.ui.graphics.TransformOrigin
import androidx.compose.ui.input.nestedscroll.nestedScroll
import androidx.compose.ui.input.nestedscroll.NestedScrollSource
import androidx.compose.ui.input.nestedscroll.NestedScrollConnection
import androidx.compose.foundation.layout.union
import androidx.compose.foundation.layout.displayCutout
import androidx.compose.foundation.layout.systemBars
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.imePadding
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.ExitTransition
import androidx.compose.animation.SharedTransitionLayout
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.scaleIn
import androidx.compose.animation.scaleOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.animation.slideOutVertically
import androidx.compose.animation.togetherWith
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.WindowInsetsSides
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.only
import androidx.compose.foundation.layout.safeDrawing
import androidx.compose.foundation.layout.windowInsetsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.safeDrawingPadding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.LaunchedEffect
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
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.selected
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.navigation3.runtime.entryProvider
import androidx.navigation3.runtime.rememberSaveableStateHolderNavEntryDecorator
import androidx.navigation3.ui.NavDisplay
import dev.chrisbanes.haze.blur.HazeBlurStyle
import dev.chrisbanes.haze.blur.HazeColorEffect
import dev.chrisbanes.haze.blur.hazeBlur
import dev.chrisbanes.haze.HazeInput
import dev.chrisbanes.haze.hazeSource
import kotlinx.coroutines.delay
import nava.player.R
import nava.player.core.t
import nava.player.media.Kind
import nava.player.ui.components.Cover
import nava.player.ui.components.EchoMark
import nava.player.ui.components.Field
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Ic
import nava.player.ui.components.MainButton
import nava.player.ui.components.NamePlate
import nava.player.ui.components.Picture
import nava.player.ui.components.ProgressLine
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Sheet
import nava.player.ui.components.Txt
import nava.player.ui.components.artOf
import nava.player.ui.components.press
import nava.player.ui.components.rtl
import nava.player.ui.home.ChannelLogo
import nava.player.ui.home.HomePage
import nava.player.ui.library.DetailsPage
import nava.player.ui.library.FolderPage
import nava.player.ui.library.LibraryPage
import nava.player.ui.library.LocalShared
import nava.player.ui.music.AlbumPage
import nava.player.ui.music.MusicPage
import nava.player.ui.player.PlayerScreen
import nava.player.ui.settings.SectionPage
import nava.player.ui.settings.SettingsPage
import nava.player.ui.theme.LightField
import nava.player.ui.theme.LocalMotion
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.NavaTheme
import nava.player.ui.theme.Type
import nava.player.ui.tv.TvPage
import nava.player.ui.welcome.Welcome

private class Tab(val screen: Screen, val icon: Int, val on: Int, val fa: String, val en: String)
private val tabs = listOf(
    Tab(Screen.Home, R.drawable.ic_home, R.drawable.ic_home_on, "خانه", "Home"), Tab(Screen.LibraryPage, R.drawable.ic_library, R.drawable.ic_library_on, "کتابخانه", "Library"),
    Tab(Screen.Music, R.drawable.ic_music, R.drawable.ic_music_on, "موسیقی", "Music"), Tab(Screen.Tv, R.drawable.ic_tv, R.drawable.ic_tv_on, "تلویزیون", "Live TV"), Tab(Screen.SettingsPage, R.drawable.ic_settings, R.drawable.ic_settings_on, "تنظیمات", "Settings"),
)

@Composable
fun NavaRoot(app: AppUi) {
    val s by app.graph.settings.state.collectAsState()
    NavaTheme(s.skin) {
        CompositionLocalProvider(LocalApp provides app) {
            Box(Modifier.fillMaxSize()) {
                if (!s.welcomed) { LightField(null); Welcome() }
                else {
                    if (!app.pip) Pages(app)
                    AnimatedVisibility(app.playerOpen, enter = fadeIn(tween(220)) + slideInVertically(Motion.soft()) { it / 7 }, exit = fadeOut(tween(200)) + slideOutVertically(tween(220)) { it / 6 }) { PlayerScreen() }
                }
                NoticeBar(app)
            }
        }
    }
}

@Composable
private fun Pages(app: AppUi) = BoxWithConstraints(Modifier.fillMaxSize()) {
    val rail = maxWidth >= 700.dp || maxWidth > maxHeight; val below = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
    val state by app.graph.player.state.collectAsState(); val mini = state.entry != null && !app.playerOpen
    val bottom = below + (if (rail) 24.dp else 96.dp) + (if (mini) 74.dp else 0.dp)
    // reading on makes the bar small, turning back brings it up again
    val depth = remember { androidx.compose.runtime.mutableStateMapOf<Screen, Float>() }; val step = with(LocalDensity.current) { 56.dp.toPx() }; val above = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()
    val reading = remember { object : NestedScrollConnection { override fun onPostScroll(consumed: Offset, available: Offset, source: NestedScrollSource): Offset { val far = (depth[app.here] ?: 0f) - consumed.y; depth[app.here] = if (available.y > 1f || far < 0f) 0f else far; if (consumed.y < -6f) app.small = true else if (consumed.y > 6f || available.y > 6f) app.small = false; return Offset.Zero } } }
    LaunchedEffect(app.here) { app.small = false }
    BackHandler(app.stack.size > 1 && !app.playerOpen) { app.back() }

    Box(Modifier.fillMaxSize().nestedScroll(reading).hazeSource(app.haze).sink(below, 46.dp, above) { ((depth[app.here] ?: 0f) / step).coerceIn(0f, 1f) }) {
        // a film lights its own pages; the others keep the light of the skin
        val stage = app.stages[app.here]; val lent = app.light.takeIf { when (app.here) { Screen.Home, Screen.LibraryPage, Screen.Music, Screen.Search, is Screen.Details, is Screen.Album, is Screen.Artist -> true; else -> false } }
        LightField(lent, offset = stage?.offset ?: { 0f }, around = stage?.around?.invoke() ?: emptyList(), between = stage?.between)
        SharedTransitionLayout(Modifier.fillMaxSize().then(if (rail) Modifier.windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Horizontal)).padding(start = 92.dp) else Modifier)) {
            CompositionLocalProvider(LocalShared provides this, LocalRail provides rail) {
                val side = if (rtl) -1 else 1; val moves = LocalMotion.current
                NavDisplay(
                    app.stack, Modifier.fillMaxSize().imePadding(), onBack = { app.back() }, entryDecorators = listOf(rememberSaveableStateHolderNavEntryDecorator()),
                    // a page deeper in comes from where the reading goes to; a change of tab is no step in any direction
                    transitionSpec = { if (app.stack.size > 1 && moves) (fadeIn(tween(240)) + slideInHorizontally(Motion.soft()) { it / 9 * side }) togetherWith (fadeOut(tween(140)) + slideOutHorizontally(tween(240)) { -it / 14 * side }) else (fadeIn(tween(240)) + scaleIn(Motion.soft(), 0.97f)) togetherWith fadeOut(tween(140)) },
                    popTransitionSpec = { if (moves) (fadeIn(tween(220)) + slideInHorizontally(tween(260)) { -it / 14 * side }) togetherWith (fadeOut(tween(160)) + slideOutHorizontally(tween(260)) { it / 9 * side }) else fadeIn(tween(220)) togetherWith fadeOut(tween(160)) },
                    // under the finger the page goes the way the finger goes
                    predictivePopTransitionSpec = { edge -> val way = when (edge) { androidx.navigationevent.NavigationEvent.EDGE_LEFT -> 1; androidx.navigationevent.NavigationEvent.EDGE_RIGHT -> -1; else -> side }; fadeIn(tween(220)) togetherWith (fadeOut(tween(220)) + scaleOut(tween(260), 0.92f) + slideOutHorizontally(tween(260)) { it / 9 * way }) },
                    entryProvider = entryProvider {
                        entry<Screen.Home> { HomePage(bottom) }
                        entry<Screen.LibraryPage> { LibraryPage(bottom) }
                        entry<Screen.Music> { MusicPage(bottom) }
                        entry<Screen.Tv> { TvPage(bottom) }
                        entry<Screen.SettingsPage> { SettingsPage(bottom) }
                        entry<Screen.Search> { SearchPage(bottom) }
                        entry<Screen.Details> { DetailsPage(it.key, bottom, it.from) }
                        entry<Screen.Album> { AlbumPage(it.id, null, bottom) }
                        entry<Screen.Artist> { AlbumPage(null, it.name, bottom) }
                        entry<Screen.Folder> { FolderPage(it.name, bottom) }
                        entry<Screen.Section> { SectionPage(it.id, bottom) }
                    },
                )
            }
        }
    }
    // the page sinks into the dark under the bar, so words never meet words
    if (!rail) Spacer(Modifier.align(Alignment.BottomCenter).fillMaxWidth().height(below + 110.dp).background(Brush.verticalGradient(listOf(Color.Transparent, Nava.c.night.copy(alpha = 0.88f)))))
    if (rail) {
        Rail(app, Modifier.align(Alignment.CenterStart))
        AnimatedVisibility(mini, Modifier.align(Alignment.BottomCenter).padding(start = 92.dp).padding(bottom = below + 14.dp), enter = slideInVertically(Motion.quick()) { it } + fadeIn(), exit = slideOutVertically(tween(180)) { it } + fadeOut()) { MiniPlayer(app, Modifier.padding(horizontal = 16.dp).widthIn(max = 560.dp).frost(app, RoundedCornerShape(26.dp))) }
    } else Dock(app, mini, Modifier.align(Alignment.BottomCenter).padding(bottom = below + 12.dp))
    app.linkSheet?.let { LinkSheet(app, it) }
}

/** Real glass: what lies under it shows through, blurred. */
@Composable
fun Modifier.frost(app: AppUi, shape: Shape): Modifier {
    val c = Nava.c; val tint = if (c.light) Color(0xCCFFFFFF) else c.skin.bg2.copy(alpha = 0.62f)
    val style = remember(c) { HazeBlurStyle { blurRadius(26.dp); noiseFactor(0.06f); backgroundColor(c.night); colorEffects(listOf(HazeColorEffect.tint(tint))); fallbackColorEffect(HazeColorEffect.tint(c.solid.copy(alpha = 0.95f))) } }
    return this.clip(shape).hazeBlur(input = HazeInput.Sources(app.haze), style = style).border(1.dp, c.edge, shape)
}

/** One body of glass: what is playing above, where to go below. */
@Composable
private fun Dock(app: AppUi, mini: Boolean, modifier: Modifier) {
    val c = Nava.c; val at = tabs.indexOfFirst { it.screen == app.tab }.coerceAtLeast(0); val slide = animateFloatAsState(at.toFloat(), Motion.quick(), label = "tab")
    // read only while laying out and drawing: the bar changes its size without being composed again
    val small = animateFloatAsState(if (app.small) 1f else 0f, tween(200), label = "small")
    Column(modifier.padding(horizontal = 14.dp).widthIn(max = 460.dp).fillMaxWidth().graphicsLayer { val k = 1f - 0.05f * small.value; scaleX = k; scaleY = k; transformOrigin = TransformOrigin(0.5f, 1f) }.frost(app, RoundedCornerShape(30.dp))) {
        AnimatedVisibility(mini, enter = expandVertically(Motion.quick()) + fadeIn(), exit = shrinkVertically(tween(180)) + fadeOut(tween(120))) { MiniPlayer(app) }
        // the labels give way first; the marks stay where the thumb knows them
        Row(Modifier.fillMaxWidth().drawBehind {
            val cell = size.width / tabs.size; val x = (if (layoutDirection == LayoutDirection.Rtl) size.width - (slide.value + 0.5f) * cell else (slide.value + 0.5f) * cell)
            // the light of the page that is open comes up from below
            val r = cell * 0.62f; drawCircle(Brush.radialGradient(listOf(c.accent.copy(alpha = 0.42f), c.accent.copy(alpha = 0.10f), Color.Transparent), Offset(x, size.height), r), r, Offset(x, size.height))
        }.layout { m, limits -> val full = 62.dp.roundToPx(); val p = m.measure(limits.copy(minHeight = full, maxHeight = full)); layout(p.width, full - (11.dp.toPx() * small.value).toInt()) { p.place(0, 0) } }) {
            tabs.forEachIndexed { i, x ->
                val on = i == at
                Column(Modifier.weight(1f).fillMaxHeight().press(scale = 0.88f, role = Role.Tab, label = t(x.fa, x.en)) { if (on && app.here == x.screen) app.toTop(x.screen) else app.go(x.screen) }.semantics { selected = on }, Arrangement.Center, Alignment.CenterHorizontally) {
                    Ic(if (on) x.on else x.icon, if (on) c.text else c.dim, 24.dp, Modifier.graphicsLayer { translationY = 2.dp.toPx() * small.value })
                    Txt(t(x.fa, x.en), Type.tiny, if (on) c.text else c.dim, Modifier.graphicsLayer { alpha = (1f - small.value * 1.6f).coerceAtLeast(0f) }, lines = 1)
                }
            }
        }
    }
}

@Composable
private fun Rail(app: AppUi, modifier: Modifier) {
    val c = Nava.c
    Column(modifier.windowInsetsPadding(WindowInsets.systemBars.union(WindowInsets.displayCutout)).fillMaxHeight().padding(vertical = 10.dp, horizontal = 8.dp).width(76.dp).frost(app, RoundedCornerShape(26.dp)).padding(vertical = 10.dp), Arrangement.spacedBy(2.dp), Alignment.CenterHorizontally) {
        EchoMark(Modifier.size(38.dp), sound = false); Spacer(Modifier.weight(1f))
        tabs.forEach { x -> val on = x.screen == app.tab
            Column(Modifier.fillMaxWidth().weight(4f, false).press(scale = 0.92f, role = Role.Tab) { app.go(x.screen) }.semantics { selected = on }.padding(horizontal = 6.dp).clip(RoundedCornerShape(18.dp)).then(if (on) Modifier.background(c.softGradient) else Modifier).heightIn(min = 48.dp).padding(vertical = 6.dp), Arrangement.Center, Alignment.CenterHorizontally) { Ic(if (on) x.on else x.icon, if (on) c.ink else c.dim, 22.dp); Txt(t(x.fa, x.en), Type.tiny, if (on) c.ink else c.dim, lines = 1) }
        }
        Spacer(Modifier.weight(1f))
    }
}

@Composable
private fun MiniPlayer(app: AppUi, modifier: Modifier = Modifier) {
    val player = app.graph.player; val state by player.state.collectAsState(); val position by player.shown.collectAsState(); val e = state.entry ?: return; val c = Nava.c
    Column(modifier.fillMaxWidth().press(scale = 0.98f) { app.playerOpen = true }) {
        Row(Modifier.fillMaxWidth().padding(start = 10.dp, end = 6.dp, top = 9.dp, bottom = 7.dp), Arrangement.spacedBy(11.dp), Alignment.CenterVertically) {
            when (e.kind) {
                Kind.Audio -> Cover(e, 46.dp)
                Kind.Channel -> ChannelLogo(e, Modifier.size(80.dp, 46.dp), inset = 7.dp)
                else -> Box(Modifier.size(80.dp, 46.dp).clip(RoundedCornerShape(12.dp)).background(c.raised)) { val past = app.graph.history.state.collectAsState().value.items.firstOrNull { it.entry.uri == e.uri }; Picture(artOf(e, frame = past?.frame ?: ""), "mini:" + e.uri, Modifier.fillMaxSize()) { NamePlate(e.title, R.drawable.ic_play) } }
            }
            Column(Modifier.weight(1f)) { Txt(e.title, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); if (e.subtitle.isNotEmpty()) Txt(e.subtitle, Type.small, c.dim, lines = 1, raw = e.kind == Kind.Audio, modifier = Modifier.fillMaxWidth()) }
            RoundButton(if (state.paused) R.drawable.ic_play else R.drawable.ic_pause, if (state.paused) t("پخش", "Play") else t("مکث", "Pause"), size = 44.dp, plain = true) { player.toggle() }
            RoundButton(R.drawable.ic_close, t("بستن", "Close"), size = 40.dp, glyph = 17.dp, plain = true) { player.stop() }
        }
        if (state.duration > 0) ProgressLine((position / state.duration).toFloat(), Modifier.padding(horizontal = 18.dp), over = !c.light, height = 2.dp)
    }
}

@Composable
private fun LinkSheet(app: AppUi, start: String) {
    var url by remember { mutableStateOf(start) }
    Sheet({ app.linkSheet = null }, t("پخش از لینک", "Play from a link"), t("لینک مستقیم فیلم، آهنگ، پخش زنده یا فهرست M3U", "The direct address of a film, a song, a live stream or an M3U list")) {
        Column(Modifier.padding(horizontal = 20.dp, vertical = 8.dp), Arrangement.spacedBy(12.dp)) {
            Field(url, { url = it }, "https://…", icon = R.drawable.ic_link, latin = true, action = ImeAction.Go, onAction = { app.openLink(url); app.linkSheet = null }) { if (url.isEmpty()) RoundButton(R.drawable.ic_paste, t("چسباندن", "Paste"), size = 40.dp, glyph = 18.dp, plain = true) { app.clipboard()?.let { url = it.trim() } } }
            MainButton(t("پخش", "Play"), R.drawable.ic_play, Modifier.fillMaxWidth(), url.isNotBlank()) { app.openLink(url); app.linkSheet = null }
        }
    }
}

/** A word about what just happened, and one way to act on it. */
@Composable
private fun NoticeBar(app: AppUi) {
    var shown by remember { mutableStateOf<Notice?>(null) }; val now = app.notice; val c = Nava.c
    val refusals = app.graph.player.refusals
    LaunchedEffect(refusals) { if (refusals > 0) app.say(t("گرافیک این گوشی از پس این بهبود برنمی‌آید؛ خاموشش کردم.", "This phone's graphics chip can't run that enhancement, so it is off.")) }
    LaunchedEffect(now) { if (now != null) { shown = now; delay(if (now.action != null) 5200 else 2800); if (app.notice === now) app.notice = null } }
    Box(Modifier.fillMaxSize().safeDrawingPadding().padding(top = 10.dp), Alignment.TopCenter) {
        AnimatedVisibility(now != null, enter = slideInVertically(Motion.lively()) { -it * 2 } + fadeIn(), exit = slideOutVertically(tween(200)) { -it } + fadeOut()) {
            shown?.let { n ->
                Row(Modifier.padding(horizontal = 20.dp).widthIn(max = 460.dp).clip(CircleShape).background(if (c.light) c.solid else c.raised).border(1.dp, c.edge, CircleShape).heightIn(min = 48.dp).padding(start = 16.dp, end = if (n.action != null) 6.dp else 20.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
                    Ic(n.icon, c.ink, 19.dp); Txt(n.text, Type.label, lines = 2, modifier = Modifier.weight(1f, false))
                    if (n.action != null) Txt(n.action, Type.label, c.ink, Modifier.press { n.run(); app.notice = null }.clip(CircleShape).background(c.soft).padding(horizontal = 14.dp, vertical = 8.dp))
                }
            }
        }
    }
}
