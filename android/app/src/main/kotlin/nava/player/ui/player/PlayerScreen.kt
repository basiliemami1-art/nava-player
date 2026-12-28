package nava.player.ui.player

import nava.player.ui.components.coverKey
import nava.player.ui.components.sink
import nava.player.media.Wave
import kotlin.math.absoluteValue
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.flow.distinctUntilChanged
import androidx.compose.runtime.snapshotFlow
import androidx.compose.runtime.key
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.pager.rememberPagerState
import androidx.compose.foundation.pager.HorizontalPager
import androidx.compose.foundation.interaction.collectIsDraggedAsState
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.runtime.derivedStateOf
import androidx.compose.foundation.layout.ime
import androidx.compose.foundation.layout.imePadding
import android.app.Activity
import androidx.activity.compose.LocalActivity
import android.content.Context
import android.content.pm.ActivityInfo
import android.graphics.Bitmap
import android.graphics.Rect
import android.media.AudioManager
import android.os.Handler
import android.os.Looper
import android.view.PixelCopy
import android.view.SurfaceHolder
import android.view.SurfaceView
import android.view.WindowManager
import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.LinearEasing
import androidx.compose.animation.core.tween
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInHorizontally
import androidx.compose.animation.slideOutHorizontally
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.focusable
import androidx.compose.foundation.gestures.detectTapGestures
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.BoxWithConstraints
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.WindowInsets
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.asPaddingValues
import androidx.compose.foundation.layout.displayCutoutPadding
import androidx.compose.foundation.layout.fillMaxHeight
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBars
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBars
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.layout.widthIn
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.State
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableLongStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.saveable.rememberSaveable
import androidx.compose.runtime.setValue
import androidx.compose.ui.AbsoluteAlignment
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.input.key.Key
import androidx.compose.ui.input.key.KeyEventType
import androidx.compose.ui.input.key.key
import androidx.compose.ui.input.key.onKeyEvent
import androidx.compose.ui.input.key.type
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.IntOffset
import nava.player.ui.components.rtl
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.graphics.createBitmap
import androidx.core.content.FileProvider
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.suspendCancellableCoroutine
import nava.player.R
import nava.player.core.Fa
import nava.player.core.Languages
import nava.player.core.t
import nava.player.media.Kind
import nava.player.media.Palette
import nava.player.playback.PlayerState
import nava.player.ui.AppUi
import nava.player.ui.LocalApp
import nava.player.ui.components.Chip
import nava.player.ui.components.Cover
import nava.player.ui.components.GlassButton
import nava.player.ui.components.Ic
import nava.player.ui.components.MainButton
import nava.player.ui.components.NamePlate
import nava.player.ui.components.NavaWave
import nava.player.ui.components.Picture
import nava.player.ui.components.RoundButton
import nava.player.ui.components.Txt
import nava.player.ui.components.artOf
import nava.player.ui.components.overGlass
import nava.player.ui.components.press
import nava.player.ui.theme.LightField
import nava.player.ui.theme.LocalTokens
import nava.player.ui.theme.Motion
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Over
import nava.player.ui.theme.Skins
import nava.player.ui.theme.Tokens
import nava.player.ui.theme.Type
import kotlin.coroutines.resume
import kotlin.math.ln
import kotlin.math.roundToInt

/** Above a picture the interface is always the dark one, in the accent of the chosen skin. */
@Composable
fun PlayerScreen() {
    val now = Nava.c; val dark = remember(now) { if (now.light) Tokens(Skins.all[0]) else now }
    // and so are the phone's own signs at the top and the bottom
    val activity = checkNotNull(LocalActivity.current)
    DisposableEffect(now.light) {
        val bars = WindowCompat.getInsetsController(activity.window, activity.window.decorView)
        bars.isAppearanceLightStatusBars = false; bars.isAppearanceLightNavigationBars = false
        onDispose { bars.isAppearanceLightStatusBars = now.light; bars.isAppearanceLightNavigationBars = now.light }
    }
    // what can be pressed has the colour of what is playing; once found it stays, a film does not repaint its buttons
    val app = LocalApp.current; val playing by remember { app.graph.player.state.map { it.entry }.distinctUntilChanged { a, b -> a?.uri == b?.uri } }.collectAsState(remember { app.graph.player.state.value.entry }); val uri = playing?.uri
    var own by remember(uri) { mutableStateOf(playing?.takeIf { it.kind == Kind.Audio }?.let { Palette.cached(coverKey(it)) } ?: uri?.let { Palette.cached("back:$it") ?: Palette.cached("w:$it") ?: Palette.cached(it) }) }
    CompositionLocalProvider(LocalTokens provides dark.lit(own)) { Player(app) { if (own == null) own = it } }
}

fun leave(app: AppUi) {
    val s = app.graph.player.state.value
    if (s.isVideo) app.graph.player.pause()
    if (s.error != null || s.entry == null) app.graph.player.stop()
    app.playerOpen = false
}

@Composable
private fun Player(app: AppUi, onLight: (Palette.Light) -> Unit) {
    val player = app.graph.player; val state by player.state.collectAsState(); val exact = player.position.collectAsState(); val position = player.shown.collectAsState(); val s by app.graph.settings.state.collectAsState()
    val activity = checkNotNull(LocalActivity.current); val scope = rememberCoroutineScope(); val haptic = LocalHapticFeedback.current; val c = Nava.c
    var surface by remember { mutableStateOf<SurfaceView?>(null) }
    var controls by remember { mutableStateOf(true) }; var touched by remember { mutableLongStateOf(System.currentTimeMillis()) }; var locked by remember { mutableStateOf(false) }
    var panel by rememberSaveable { mutableStateOf<Panel?>(null) }; var word by remember { mutableStateOf<String?>(null) }; var resumeAfter by remember { mutableStateOf(false) }
    val turned = rtl; var glow by remember { mutableStateOf<Palette.Light?>(null) }; var scrubbing by remember { mutableStateOf(false) }
    val preview = remember(state.entry?.uri) { Preview(activity, state.entry) }
    LaunchedEffect(preview) { preview.run() }
    LaunchedEffect(state.entry == null) { if (state.entry == null) app.playerOpen = false }

    // the screen stays awake while a film runs, and the page has the phone's bars to itself when nothing is asked of it
    DisposableEffect(state.paused, state.isVideo) { if (!state.paused && state.isVideo) activity.window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON); onDispose { activity.window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON) } }
    DisposableEffect(Unit) { onDispose { activity.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED; activity.window.attributes = activity.window.attributes.apply { screenBrightness = -1f }; bars(activity, true) } }
    BackHandler { when { locked -> controls = true; word != null -> { word = null; if (resumeAfter) player.resume() }; panel != null && activity.landscape() -> panel = null; activity.requestedOrientation == ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE && state.isVideo && state.aspect > 1f -> activity.upright(); else -> leave(app) } }

    val focus = remember { FocusRequester() }; LaunchedEffect(Unit) { runCatching { focus.requestFocus() } }
    BoxWithConstraints(
        Modifier.fillMaxSize().background(Color.Black).focusRequester(focus).focusable().onKeyEvent { e ->
            if (e.type != KeyEventType.KeyDown) return@onKeyEvent false
            touched = System.currentTimeMillis()
            when (e.key) {
                Key.Spacebar, Key.DirectionCenter, Key.Enter, Key.MediaPlayPause -> { player.toggle(); controls = true; true }
                Key.DirectionLeft, Key.DirectionRight -> { player.skip((if ((e.key == Key.DirectionRight) != turned) 1.0 else -1.0) * s.seekStep); controls = true; true }
                Key.MediaRewind -> { player.skip(-s.seekStep.toDouble()); controls = true; true }; Key.MediaFastForward -> { player.skip(s.seekStep.toDouble()); controls = true; true }
                Key.MediaNext, Key.ChannelUp -> { player.next(); true }; Key.MediaPrevious, Key.ChannelDown -> { player.previous(); true }
                Key.DirectionUp, Key.DirectionDown -> { controls = true; false }
                else -> false
            }
        },
    ) {
        val wide = maxWidth > maxHeight; val full = wide || (state.isVideo && state.aspect < 0.85f) || app.pip
        val top = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()
        val barsHidden = full && state.isVideo && (!controls || locked) && panel == null
        // the tabs of the upright page do not follow the film to the full screen
        LaunchedEffect(full) { if (full) panel = null }
        LaunchedEffect(barsHidden, wide) { bars(activity, !(barsHidden || (wide && state.isVideo))) }
        LaunchedEffect(controls, touched, state.paused, panel, word, scrubbing) { if (controls && !scrubbing && !state.paused && panel == null && word == null && state.error == null) { delay(3800); controls = false } }

        if (!state.isVideo) { NowPlaying(app, state, exact, wide, onLight); return@BoxWithConstraints }

        if (!full) LightField(glow)
        // the light of the film around its picture, only while there is a room around it; a scene that keeps its light changes nothing
        LaunchedEffect(surface, full, s.ambient, state.paused) {
            while (s.ambient && !full && surface != null) { surface?.let { copy(it, 48) }?.let { b -> Palette.sample(b)?.let { l -> if (glow?.apart(l)?.let { it > 0.035f } != false) { glow = l; onLight(l) } } }; if (state.paused) break; delay(1600); while (player.care.tired) delay(4000) }
        }

        val videoHeight = if (full) maxHeight else minOf(maxWidth / state.aspect, maxHeight * 0.46f)
        val pull = remember { Animatable(0f) }
        // with a panel open the film moves over and stays whole
        val side = if (wide) minOf(390.dp, maxWidth * 0.52f) else maxWidth; val aside = if (wide && panel != null && !locked && !app.pip) side - 12.dp else 0.dp
        Box(Modifier.offset { IntOffset(0, pull.value.roundToInt()) }.then(if (full) Modifier.fillMaxSize().padding(end = aside) else Modifier.padding(top = top).fillMaxWidth().height(videoHeight))) {
            Surface(player, Modifier.fillMaxSize()) { surface = it }
            LaunchedEffect(surface, state.fps, state.speed) { surface?.let { v -> if (android.os.Build.VERSION.SDK_INT >= 30 && state.fps in 10.0..125.0 && v.holder.surface.isValid) runCatching { v.holder.surface.setFrameRate((state.fps * state.speed).toFloat(), android.view.Surface.FRAME_RATE_COMPATIBILITY_FIXED_SOURCE) } } }
            if (state.loading) Loading(state, app, onLight)
            Hands(app, state, preview, enabled = !locked && !app.pip, pull = !full, key = full, { controls = !controls; touched = System.currentTimeMillis() }, { touched = System.currentTimeMillis() }, { scrubbing = it }, pullTo = { y, done ->
                scope.launch { if (!done) pull.snapTo(y) else if (y > 160 * activity.resources.displayMetrics.density) { leave(app) } else pull.animateTo(0f, Motion.quick()) }
            })
            val lift = if (full && controls && !locked && !app.pip && panel == null) 118.dp else 0.dp
            // while the finger looks for a scene, the small picture of it takes the place of the words
            if (!scrubbing) SubtitleLayer(player.subs, exact, s, player.subDelay, Modifier.align(Alignment.BottomCenter).padding(bottom = maxOf(videoHeight * s.subBottom, lift) + 4.dp).heightIn(max = videoHeight)) { w -> resumeAfter = !state.paused; player.pause(); word = w; controls = false }
            if (!app.pip && !full) UprightOverlay(app, state, controls)
            if (!app.pip) LiveNotice(player, state, Modifier.align(Alignment.BottomCenter).padding(bottom = if (full && controls && !locked) 128.dp else 14.dp))
        }
        if (app.pip) return@BoxWithConstraints

        if (full) {
            AnimatedVisibility(controls && !locked && panel == null, enter = fadeIn(tween(140)), exit = fadeOut(tween(200))) { FullControls(app, state, position, preview, s.seekStep, panel, scrubbing, onHold = { scrubbing = it }, onTouch = { touched = System.currentTimeMillis() }, onLock = { locked = true; controls = false }) { panel = if (panel == it) null else it } }
            if (locked) AnimatedVisibility(controls, Modifier.align(Alignment.TopCenter).statusBarsPadding().padding(top = 18.dp), enter = fadeIn(), exit = fadeOut()) { GlassButton(t("باز کردن قفل", "Unlock"), R.drawable.ic_unlock, over = true) { locked = false; touched = System.currentTimeMillis() } }
            AnimatedVisibility(panel != null && !locked, Modifier.align(Alignment.CenterEnd), enter = slideInHorizontally(Motion.quick()) { if (turned) -it else it } + fadeIn(), exit = slideOutHorizontally(Motion.quick()) { if (turned) -it else it } + fadeOut()) {
                SidePanel(app, state, position, panel ?: Panel.Subtitles, { panel = it }, if (wide) Modifier.fillMaxHeight().width(side) else Modifier.fillMaxSize()) { panel = null }
            }
        } else Upright(app, state, position, preview, s.seekStep, panel ?: panelsFor(state, player.subs).first(), { scrubbing = it }, { panel = it }, Modifier.padding(top = top + videoHeight).graphicsLayer { translationY = pull.value; alpha = 1f - (pull.value / 900f).coerceIn(0f, 0.7f) })

        word?.let { w -> WordCard(w, s, Modifier.align(if (wide) Alignment.CenterStart else Alignment.BottomCenter).padding(18.dp).navigationBarsPadding()) { word = null; if (resumeAfter) player.resume() } }
        val nextOne = state.queue.getOrNull(state.index + 1)
        if (state.ended && nextOne != null && !player.sleepAtEnd) NextUp(app, state, s.autoNext, Modifier.align(if (wide) Alignment.BottomEnd else Alignment.BottomCenter).padding(20.dp).navigationBarsPadding())
        state.error?.let { Problem(it.text, state, app, Modifier.align(if (full) Alignment.Center else Alignment.TopCenter).padding(top = if (full) 0.dp else top + 12.dp)) }
    }
}

private fun Activity.landscape() = resources.configuration.screenWidthDp > resources.configuration.screenHeightDp
private fun bars(activity: Activity, show: Boolean) = WindowCompat.getInsetsController(activity.window, activity.window.decorView).run { systemBarsBehavior = WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE; if (show) show(WindowInsetsCompat.Type.systemBars()) else hide(WindowInsetsCompat.Type.systemBars()) }

@Composable
private fun Surface(player: nava.player.playback.PlayerController, modifier: Modifier, onView: (SurfaceView?) -> Unit) {
    AndroidView({ context ->
        SurfaceView(context).apply {
            holder.addCallback(object : SurfaceHolder.Callback {
                override fun surfaceCreated(h: SurfaceHolder) { player.attach(h.surface, width.coerceAtLeast(1), height.coerceAtLeast(1)); player.grab = { w -> copy(this@apply, w, if (player.zoom == "fit") player.state.value.aspect else 0f) }; onView(this@apply) }
                override fun surfaceChanged(h: SurfaceHolder, format: Int, w: Int, hh: Int) = player.resize(w, hh)
                override fun surfaceDestroyed(h: SurfaceHolder) { player.grab = null; player.place.value = null; onView(null); player.detach() }
            })
            addOnLayoutChangeListener { v, l, t, r, b, _, _, _, _ ->
                val at = IntArray(2); v.getLocationInWindow(at); player.place.value = filled(r - l, b - t, if (player.zoom == "fit") player.state.value.aspect else 0f).apply { offset(at[0], at[1]) }
            }
        }
    }, modifier)
}

/** Only when the viewer asks for it by a button or by going back; leaving the page lets the phone turn freely again. */
@Suppress("SourceLockedOrientationActivity")
private fun android.app.Activity.upright() { requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_USER_PORTRAIT }

/** The part of a surface that a film of this [aspect] fills. */
private fun filled(width: Int, height: Int, aspect: Float): Rect {
    val r = Rect(0, 0, width, height); if (width <= 0 || height <= 0) return r
    if (aspect > width.toFloat() / height) r.inset(0, ((height - width / aspect) / 2).toInt()) else if (aspect > 0f) r.inset(((width - height * aspect) / 2).toInt(), 0)
    return r
}

/** What is on the video surface now, [width] pixels wide. With the [aspect] of the film the black bars around it stay out. */
private suspend fun copy(v: SurfaceView, width: Int, aspect: Float = 0f): Bitmap? {
    if (v.width <= 0 || v.height <= 0 || !v.holder.surface.isValid) return null
    val r = filled(v.width, v.height, aspect)
    if (r.width() < 2 || r.height() < 2) return null
    val b = createBitmap(width, (width * r.height() / r.width()).coerceAtLeast(1))
    return suspendCancellableCoroutine { cont -> runCatching { PixelCopy.request(v, r, b, { r -> if (cont.isActive) cont.resume(if (r == PixelCopy.SUCCESS) b else null) }, Handler(Looper.getMainLooper())) }.onFailure { if (cont.isActive) cont.resume(null) } }
}

/** All the gestures of the picture, and their answers on the screen. */
@Composable
private fun BoxScope.Hands(app: AppUi, state: PlayerState, preview: Preview, enabled: Boolean, pull: Boolean, key: Any, onTap: () -> Unit, onTouch: () -> Unit, onScrub: (Boolean) -> Unit, pullTo: (Float, Boolean) -> Unit) {
    val player = app.graph.player; val activity = checkNotNull(LocalActivity.current); val audio = remember { activity.getSystemService(AudioManager::class.java) }; val haptic = LocalHapticFeedback.current
    val s by app.graph.settings.state.collectAsState()
    var target by remember { mutableStateOf<Double?>(null) }; var origin by remember { mutableFloatStateOf(0f) }
    var light by remember { mutableStateOf<Float?>(null) }; var loud by remember { mutableStateOf<Float?>(null) }; var fast by remember { mutableStateOf(false) }
    var skipSide by remember { mutableIntStateOf(0) }; var skipped by remember { mutableIntStateOf(0) }; var skipAt by remember { mutableLongStateOf(0L) }; var zoom by remember { mutableFloatStateOf(1f) }; var pan by remember { mutableStateOf(Offset.Zero) }; var zooming by remember { mutableStateOf(false) }
    // forward is where the film runs to: the left in Persian, the right in English
    val on = if (rtl) -1 else 1
    val hands = remember(player, on) {
        object : PlayerHands {
            override fun tap() = onTap()
            override fun doubleTap(side: Int, count: Int) {
                val st = player.state.value; val step = app.graph.settings.value.seekStep
                if (side == 0 || st.isLive && !st.canRewind) { player.toggle(); return }
                if (skipSide != side || count == 1) skipped = 0
                skipSide = side; skipped += step; skipAt = System.nanoTime(); player.skip(side * on * step.toDouble()); if (app.graph.settings.value.haptics) haptic.performHapticFeedback(HapticFeedbackType.SegmentTick)
            }
            override fun hold(down: Boolean) { if (player.state.value.isLive || player.state.value.paused && down) return; fast = down; player.holdFast(down); if (down && app.graph.settings.value.haptics) haptic.performHapticFeedback(HapticFeedbackType.LongPress) }
            override fun seek(fraction: Float) {
                if (target == null) origin = player.position.value.toFloat()
                // a full sweep is a minute and a half, or the whole of a short clip
                val d = player.state.value.duration; val span = minOf(90.0, d); target = (origin + fraction * on * span).coerceIn(0.0, d); preview.ask(target!!); onTouch()
            }
            override fun seekDone(cancelled: Boolean) { target?.let { if (!cancelled) player.seek(it) }; target = null; preview.done() }
            override fun slide(left: Boolean, by: Float) {
                if (!app.graph.settings.value.gestures) return
                if (left) {
                    val now = light ?: activity.window.attributes.screenBrightness.takeIf { it >= 0 } ?: runCatching { android.provider.Settings.System.getInt(activity.contentResolver, android.provider.Settings.System.SCREEN_BRIGHTNESS) / 255f }.getOrDefault(0.5f)
                    light = (now + by * 1.2f).coerceIn(0.01f, 1f); activity.window.attributes = activity.window.attributes.apply { screenBrightness = light!! }
                } else {
                    val max = audio.getStreamMaxVolume(AudioManager.STREAM_MUSIC)
                    val now = loud ?: (audio.getStreamVolume(AudioManager.STREAM_MUSIC) / max.toFloat()).let { if (it >= 1f) (player.boosted / 100).toFloat() else it }
                    loud = (now + by * 1.2f).coerceIn(0f, 1.5f); audio.setStreamVolume(AudioManager.STREAM_MUSIC, (loud!!.coerceAtMost(1f) * max).roundToInt(), 0); player.boost(if (loud!! > 1f) loud!! * 100.0 else 100.0)
                }
            }
            override fun slideDone() { light = null; loud = null }
            override fun pinch(z: Float, p: Offset) { zooming = true; zoom = (zoom * z).coerceIn(0.5f, 5f); pan = if (zoom <= 1f) Offset.Zero else Offset((pan.x + p.x / zoom).coerceIn(-0.5f, 0.5f), (pan.y + p.y / zoom).coerceIn(-0.5f, 0.5f)); player.pinch(ln(zoom.toDouble()) / ln(2.0), pan.x.toDouble(), pan.y.toDouble()) }
            override fun pinchDone() { zooming = false; if (zoom in 0.93f..1.07f) { zoom = 1f; pan = Offset.Zero; player.zoom("fit") } }
            override fun down(by: Float) = pullTo(by, false)
            override fun downDone(by: Float) = pullTo(by, true)
        }
    }
    LaunchedEffect(target != null) { onScrub(target != null) }
    LaunchedEffect(player.zoom) { if (player.zoom != "free") { zoom = 1f; pan = Offset.Zero } }
    run {
        Box(Modifier.fillMaxSize().playerHands(key to on, enabled, pull, { player.state.value.let { !it.isLive && it.duration > 0 } }, hands))
        SkipFlash(skipSide, skipSide * on > 0, s.seekStep, skipped, skipAt, Modifier.align(if (skipSide < 0) AbsoluteAlignment.CenterLeft else AbsoluteAlignment.CenterRight))
        // on the side away from the finger, whatever the language's direction
        light?.let { Level(R.drawable.ic_brightness, it, Modifier.align(AbsoluteAlignment.CenterRight).padding(horizontal = 40.dp)) }
        loud?.let { Level(if (it <= 0f) R.drawable.ic_mute else R.drawable.ic_audio, it, Modifier.align(AbsoluteAlignment.CenterLeft).padding(horizontal = 40.dp), 1.5f) }
        if (fast) Row(Modifier.align(Alignment.TopCenter).padding(top = 22.dp).overGlass(CircleShape).padding(horizontal = 16.dp, vertical = 8.dp), Arrangement.spacedBy(8.dp), Alignment.CenterVertically) { Txt(Fa.num(s.holdSpeed.toDouble(), 1) + "×", Type.title, Over.text); Ic(R.drawable.ic_speed, Nava.c.accent, 18.dp) }
        if (zooming) Txt(Fa.percent(zoom.toDouble()), Type.title, Over.text, Modifier.align(Alignment.TopCenter).padding(top = 22.dp).overGlass(CircleShape).padding(horizontal = 16.dp, vertical = 8.dp))
        target?.let { at ->
            Column(Modifier.align(Alignment.Center), horizontalAlignment = Alignment.CenterHorizontally) {
                PreviewCard(preview, at, state); val by = at - origin
                Txt(Fa.ltr((if (by < 0) "−" else "+") + Fa.time(kotlin.math.abs(by))), Type.label, Nava.c.accent, Modifier.padding(top = 8.dp).overGlass(CircleShape).padding(horizontal = 12.dp, vertical = 4.dp))
            }
        }
    }
}

@Composable
private fun BoxScope.Loading(state: PlayerState, app: AppUi, onLight: (Palette.Light) -> Unit) {
    val e = state.entry ?: return; val past = remember(e.uri) { app.graph.history.value.items.firstOrNull { it.entry.uri == e.uri } }
    Box(Modifier.fillMaxSize().background(Color.Black)) {
        Picture(artOf(e, frame = past?.frame ?: "").takeIf { e.kind == Kind.Video }, "load:" + e.uri, Modifier.fillMaxSize().graphicsLayer { alpha = 0.42f }, scale = androidx.compose.ui.layout.ContentScale.Fit, onLight = onLight)
        NavaWave(Modifier.align(Alignment.Center).size(70.dp, 38.dp))
    }
}

/** Film on its side: the picture is the page, and the tools lie on it in dark glass. */
@Composable
private fun FullControls(app: AppUi, state: PlayerState, position: State<Double>, preview: Preview, step: Int, panel: Panel?, scrubbing: Boolean, onHold: (Boolean) -> Unit, onTouch: () -> Unit, onLock: () -> Unit, onPanel: (Panel) -> Unit) {
    val player = app.graph.player; val e = state.entry ?: return; val scope = rememberCoroutineScope(); val activity = checkNotNull(LocalActivity.current)
    BoxWithConstraints(Modifier.fillMaxSize().background(Brush.verticalGradient(0f to Color(0xA6000000), 0.30f to Color.Transparent, 0.46f to Color.Transparent, 0.80f to Color(0x99000000), 1f to Color(0xD9000000)))) {
        val narrow = maxWidth < 560.dp
        Row(Modifier.align(Alignment.TopCenter).fillMaxWidth().then(if (narrow) Modifier.statusBarsPadding() else Modifier).displayCutoutPadding().padding(horizontal = 18.dp, vertical = 12.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
            RoundButton(R.drawable.ic_back, t("بازگشت", "Back"), size = 44.dp, over = true) { leave(app) }
            Column(Modifier.weight(1f)) { Txt(e.title, Type.headline, Over.text, lines = 1, raw = true, shadow = true, modifier = Modifier.fillMaxWidth()); underName(app, e).let { if (it.isNotEmpty()) Txt(it, Type.small, Over.dim, lines = 1, shadow = true, modifier = Modifier.fillMaxWidth()) } }
            if (state.isLive) LiveBadge(player, state)
            TranslateBadge(app)
            if (!narrow) RoundButton(R.drawable.ic_pip, t("پنجرهٔ شناور", "Floating window"), size = 44.dp, over = true) { app.enterPip() }
            RoundButton(R.drawable.ic_lock, t("قفل صفحه", "Lock the screen"), size = 44.dp, over = true, onClick = onLock)
        }
        val rest by animateFloatAsState(if (scrubbing) 0f else 1f, tween(140), label = "rest")
        if (!state.loading && state.error == null) Transport(player, state, step, if (narrow) 68.dp else 78.dp, Modifier.align(Alignment.Center).offset(y = if (narrow) 0.dp else (-26).dp).graphicsLayer { alpha = rest })
        Column(Modifier.align(Alignment.BottomCenter).fillMaxWidth().displayCutoutPadding().padding(horizontal = 14.dp).padding(bottom = 8.dp).then(if (narrow) Modifier.navigationBarsPadding() else Modifier)) {
            if (!state.isLive) { Times(state, position, Modifier.padding(horizontal = 12.dp).offset(y = 6.dp)); SeekBar(player, state, position, preview) { onTouch(); onHold(it) } } else if (state.canRewind) LiveBar(player, state) { onTouch(); onHold(it) }
            Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()), Arrangement.spacedBy(4.dp), Alignment.CenterVertically) {
                panelsFor(state, player.subs).forEach { p -> Tool(p.icon, p.title(state.isLive), on = p == panel || p == Panel.Subtitles && state.sub != 0) { onTouch(); onPanel(p) } }
                Tool(R.drawable.ic_camera, t("عکس", "Snapshot")) { onTouch(); scope.launch { shot(app, activity) } }
                Tool(R.drawable.ic_fit, if (player.zoom == "fill") t("کامل", "Whole") else t("پر کردن", "Fill"), on = player.zoom == "fill") { onTouch(); player.zoom(if (player.zoom == "fill") "fit" else "fill") }
                if (activity.landscape()) Tool(R.drawable.ic_fullscreen_exit, t("ایستاده", "Upright")) { activity.upright() }
            }
        }
    }
}

@Composable
private fun Tool(icon: Int, label: String, on: Boolean = false, onClick: () -> Unit) = Row(Modifier.press(scale = 0.92f, onClick = onClick).clip(CircleShape).background(if (on) Nava.c.soft else Color.Transparent).heightIn(min = 42.dp).padding(horizontal = 12.dp), Arrangement.spacedBy(7.dp), Alignment.CenterVertically) {
    Ic(icon, if (on) Nava.c.accent else Over.text, 19.dp); Txt(label, Type.small, if (on) Nava.c.accent else Over.text, lines = 1)
}

private suspend fun shot(app: AppUi, context: Context) {
    val f = app.graph.player.screenshot() ?: return app.say(t("عکس گرفته نشد.", "The picture couldn't be taken."), R.drawable.ic_warning)
    app.say(if (f.kept) t("عکس در گالری ذخیره شد", "Picture saved to the gallery") else t("عکس گرفته شد", "Picture taken"), R.drawable.ic_camera, t("فرستادن", "Share")) { app.share(FileProvider.getUriForFile(context, context.packageName + ".files", f.file), "image/jpeg") }
}

/** «فا»: one touch puts the film into the viewer's language. The dot says the translation is on. */
@Composable
private fun TranslateBadge(app: AppUi, size: Dp = 44.dp) {
    val s by app.graph.settings.state.collectAsState(); val state by app.graph.player.state.collectAsState(); val subs = app.graph.player.subs; val c = Nava.c; val lang = Languages.target(s)
    if (state.subTracks.isEmpty()) return
    Box(Modifier.press(scale = 0.88f, label = t("ترجمه به ${lang.label}", "Translate into ${lang.label}"), focus = CircleShape) {
        app.graph.settings.update { it.copy(translate = !it.translate) }
        val on = app.graph.settings.value.translate; state.subTracks.firstOrNull { it.id == state.sub }?.let { app.graph.player.subtitle(it.id) } ?: state.subTracks.firstOrNull { it.isText }?.let { if (on) app.graph.player.subtitle(it.id) }
        app.say(if (on) t("ترجمه به ${lang.label} روشن شد", "Translating into ${lang.label}") else t("ترجمه خاموش شد", "Translation is off"), R.drawable.ic_translate)
    }.size(size).overGlass(CircleShape).then(if (s.translate) Modifier.background(c.soft) else Modifier), Alignment.Center) {
        Txt(lang.badge, Type.title, if (s.translate) c.accent else Over.text)
        if (s.translate) Spacer(Modifier.align(Alignment.TopEnd).padding(9.dp).size(7.dp).clip(CircleShape).background(if (subs.failed) c.danger else c.accent2))
    }
}

@Composable
private fun SidePanel(app: AppUi, state: PlayerState, position: State<Double>, panel: Panel, onPanel: (Panel) -> Unit, modifier: Modifier, onClose: () -> Unit) {
    val shape = RoundedCornerShape(28.dp)
    Column(modifier.imePadding().padding(12.dp).displayCutoutPadding().clip(shape).background(Color(0xF50B0F1A)).border(1.dp, Over.edge, shape).pointerSink()) {
        Row(Modifier.fillMaxWidth().padding(start = 20.dp, end = 8.dp, top = 8.dp), verticalAlignment = Alignment.CenterVertically) { Txt(panel.title(state.isLive), Type.headline, Over.text, Modifier.weight(1f)); RoundButton(R.drawable.ic_close, t("بستن", "Close"), size = 44.dp, glyph = 18.dp, over = true, plain = true, onClick = onClose) }
        PanelBody(panel, app, state, position, Modifier.weight(1f))
    }
}

/** Touches on a panel are the panel's, not the film's. */
private fun Modifier.pointerSink() = pointerInput(Unit) { detectTapGestures { } }

@Composable
private fun BoxScope.UprightOverlay(app: AppUi, state: PlayerState, controls: Boolean) {
    AnimatedVisibility(controls && state.error == null, Modifier.matchParentSize(), enter = fadeIn(tween(140)), exit = fadeOut(tween(200))) {
        Box(Modifier.fillMaxSize().background(Brush.verticalGradient(0f to Color(0x8C000000), 0.4f to Color.Transparent, 0.75f to Color.Transparent, 1f to Color(0x73000000)))) {
            val activity = checkNotNull(LocalActivity.current)
            Row(Modifier.fillMaxWidth().padding(8.dp), Arrangement.spacedBy(8.dp)) {
                RoundButton(R.drawable.ic_down, t("کوچک کردن", "Minimise"), size = 42.dp, over = true) { leave(app) }; Spacer(Modifier.weight(1f)); if (state.isLive) Box(Modifier.padding(top = 5.dp)) { LiveBadge(app.graph.player, state) }; TranslateBadge(app, 42.dp)
                RoundButton(R.drawable.ic_pip, t("پنجرهٔ شناور", "Floating window"), size = 42.dp, over = true) { app.enterPip() }
            }
            RoundButton(R.drawable.ic_fullscreen, t("تمام‌صفحه", "Full screen"), Modifier.align(Alignment.BottomEnd).padding(8.dp), size = 42.dp, over = true) { activity.requestedOrientation = ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE }
        }
    }
}

/** Phone held upright: the picture above, and under it, in its light, the script and the tools. */
@Composable
private fun Upright(app: AppUi, state: PlayerState, position: State<Double>, preview: Preview, step: Int, panel: Panel, onHold: (Boolean) -> Unit, onPanel: (Panel) -> Unit, modifier: Modifier) {
    val player = app.graph.player; val e = state.entry ?: return; val scope = rememberCoroutineScope(); val activity = checkNotNull(LocalActivity.current)
    // while something is being typed the controls make room, so the field stays in sight above the keyboard
    val keyboard = WindowInsets.ime; val density = LocalDensity.current; val typing by remember(keyboard, density) { derivedStateOf { keyboard.getBottom(density) > 0 } }
    Column(modifier.fillMaxSize().imePadding()) {
        if (typing) Spacer(Modifier.height(10.dp))
        AnimatedVisibility(!typing) { Column {
        if (!state.isLive) { SeekBar(player, state, position, preview, Modifier.padding(horizontal = 10.dp).offset(y = (-4).dp), onHold); Times(state, position, Modifier.padding(horizontal = 20.dp).offset(y = (-10).dp)) } else if (state.canRewind) LiveBar(player, state, Modifier.padding(horizontal = 10.dp).padding(bottom = 10.dp), onHold) else Spacer(Modifier.height(14.dp))
        Row(Modifier.padding(horizontal = 20.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) { Txt(e.title, Type.display, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); underName(app, e).let { if (it.isNotEmpty()) Txt(it, Type.small, Nava.c.dim, lines = 1, modifier = Modifier.fillMaxWidth()) } }
            RoundButton(R.drawable.ic_camera, t("عکس از فیلم", "Take a picture"), size = 42.dp, plain = true) { scope.launch { shot(app, activity) } }
        }
        Transport(player, state, step, 66.dp, Modifier.fillMaxWidth().padding(top = 14.dp, bottom = 16.dp), over = false)
        } }
        val shape = RoundedCornerShape(topStart = 28.dp, topEnd = 28.dp)
        val under = WindowInsets.navigationBars.asPaddingValues().calculateBottomPadding()
        Column(Modifier.fillMaxSize().clip(shape).background(Nava.c.page).sink(under)) {
            Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 14.dp, vertical = 12.dp), Arrangement.spacedBy(8.dp)) { panelsFor(state, player.subs).forEach { p -> Chip(p.title(state.isLive), p == panel, icon = p.icon) { onPanel(p) } } }
            PanelBody(panel, app, state, position, Modifier.weight(1f), under)
        }
    }
}

/** After an episode: the next one, with a moment to say no. */
@Composable
private fun NextUp(app: AppUi, state: PlayerState, auto: Boolean, modifier: Modifier) {
    val next = state.queue.getOrNull(state.index + 1) ?: return; val c = Nava.c; val k = remember { Animatable(0f) }; var waits by remember { mutableStateOf(auto) }
    LaunchedEffect(waits) { if (waits) { k.animateTo(1f, tween(9000, easing = LinearEasing)); app.graph.player.next() } }
    Column(modifier.widthIn(max = 360.dp).fillMaxWidth().overGlass(RoundedCornerShape(26.dp)).background(Color(0x990B0D13)).padding(16.dp)) {
        Row(horizontalArrangement = Arrangement.spacedBy(14.dp), verticalAlignment = Alignment.CenterVertically) {
            Box(Modifier.width(116.dp).aspectRatio(16f / 9f).clip(RoundedCornerShape(12.dp)).background(c.raised)) { Picture(artOf(next), next.uri, Modifier.fillMaxSize()) { NamePlate(next.title, R.drawable.ic_series) } }
            Column(Modifier.weight(1f)) { Txt(t("قسمت بعدی", "Up next"), Type.small, c.accent); Txt(next.title, Type.title, Over.text, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); Txt(next.subtitle, Type.small, Over.dim, lines = 2, modifier = Modifier.fillMaxWidth()) }
        }
        Row(Modifier.padding(top = 14.dp), Arrangement.spacedBy(10.dp)) {
            Box(Modifier.weight(1f)) { MainButton(t("پخش", "Play"), R.drawable.ic_play, Modifier.fillMaxWidth()) { app.graph.player.next() }; if (waits) Spacer(Modifier.matchParentSize().clip(CircleShape).drawBehind { drawRect(Color(0x40FFFFFF), size = androidx.compose.ui.geometry.Size(size.width * k.value, size.height)) }) }
            GlassButton(if (waits) t("نه، ممنون", "Not now") else t("بستن", "Close"), null, Modifier.weight(1f), over = true) { if (waits) waits = false else leave(app) }
        }
    }
}

@Composable
private fun Problem(text: String, state: PlayerState, app: AppUi, modifier: Modifier) = Column(modifier.padding(horizontal = 24.dp).widthIn(max = 420.dp).overGlass(RoundedCornerShape(24.dp)).background(Color(0x990B0D13)).padding(20.dp), Arrangement.spacedBy(14.dp), Alignment.CenterHorizontally) {
    Ic(R.drawable.ic_warning, Nava.c.saffron, 28.dp); Txt(text, Type.body, Over.text, align = androidx.compose.ui.text.style.TextAlign.Center)
    Row(horizontalArrangement = Arrangement.spacedBy(10.dp)) { MainButton(t("دوباره", "Try again"), R.drawable.ic_refresh) { app.graph.player.retry() }; if (state.queue.size > 1) GlassButton(t("بعدی", "Next"), R.drawable.ic_next, over = true) { app.graph.player.next() } else GlassButton(t("بستن", "Close"), null, over = true) { leave(app) } }
}

/** Music: its cover is the light of the page, and its sound moves what stands around it. */
@Composable
private fun NowPlaying(app: AppUi, state: PlayerState, position: State<Double>, wide: Boolean, onLight: (Palette.Light) -> Unit) {
    val player = app.graph.player; val e = state.entry ?: return; var glow by remember { mutableStateOf(Palette.cached(coverKey(e))) }; var panel by remember { mutableStateOf<Panel?>(null) }; val c = Nava.c
    val wave by remember(e.uri) { Wave.follow(app.appContext, app.graph.scope, e, state.queue.getOrNull(state.index + 1)) }.collectAsState()
    val clock = rememberClock(position, state); val live by animateFloatAsState(if (state.paused) 0f else 1f, tween(420), label = "live")
    LightField(glow)

    val head = @Composable {
        Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp), Arrangement.spacedBy(10.dp), Alignment.CenterVertically) {
            RoundButton(R.drawable.ic_down, t("کوچک کردن", "Minimise"), size = 48.dp) { app.playerOpen = false }; Spacer(Modifier.weight(1f))
            if (state.queue.size > 1) RoundButton(R.drawable.ic_queue, t("صف پخش", "Queue"), size = 48.dp, on = panel == Panel.Queue) { panel = if (panel == Panel.Queue) null else Panel.Queue }
        }
    }
    val deck = @Composable { m: Modifier ->
        Column(m) {
            Row(Modifier.padding(horizontal = 26.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) {
                Column(Modifier.weight(1f)) {
                    Txt(e.title, if (e.title.length < 18) Type.fit("a title of twenty..") else Type.display, lines = 2, raw = true, modifier = Modifier.fillMaxWidth())
                    val from = listOf(e.artist, e.album).filter { it.isNotBlank() }.joinToString(t("، ", ", ")); if (from.isNotEmpty()) Txt(from, Type.item, c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth().padding(top = 2.dp))
                }
            }
            WaveSeek(player, state, position, wave, Modifier.padding(horizontal = 26.dp).padding(top = 14.dp)); Times(state, position, Modifier.padding(horizontal = 26.dp).padding(top = 2.dp))
            Transport(player, state, 10, 76.dp, Modifier.fillMaxWidth().padding(top = 10.dp), over = false)
            Row(Modifier.fillMaxWidth().padding(horizontal = 26.dp).padding(top = 14.dp), Arrangement.SpaceBetween) {
                RoundButton(R.drawable.ic_shuffle, t("درهم", "Shuffle"), size = 50.dp, on = state.shuffle, plain = true) { player.shuffle(!state.shuffle) }
                RoundButton(if (state.repeat == 2) R.drawable.ic_repeat_one else R.drawable.ic_repeat, t("تکرار", "Repeat"), size = 50.dp, on = state.repeat != 0, plain = true) { player.repeat((state.repeat + 1) % 3) }
                RoundButton(R.drawable.ic_equalizer, t("صدا", "Sound"), size = 50.dp, on = panel == Panel.Sound, plain = true) { panel = if (panel == Panel.Sound) null else Panel.Sound }
                RoundButton(R.drawable.ic_moon, t("خواب", "Sleep timer"), size = 50.dp, on = player.sleepAt != null || player.sleepAtEnd, plain = true) { panel = if (panel == Panel.Pace) null else Panel.Pace }
            }
        }
    }
    if (wide) Row(Modifier.fillMaxSize().displayCutoutPadding().padding(20.dp), Arrangement.spacedBy(20.dp), Alignment.CenterVertically) {
        BoxWithConstraints(Modifier.weight(0.8f).fillMaxHeight(), Alignment.Center) { Covers(app, state, minOf(maxWidth * 0.72f, maxHeight * 0.72f, 340.dp), wave, clock, { live }) { glow = it; onLight(it) } }
        Column(Modifier.weight(1f)) { head(); val p = panel; if (p != null) PanelBody(p, app, state, position, Modifier.weight(1f)) else deck(Modifier.fillMaxWidth()) }
    } else Column(Modifier.fillMaxSize().padding(top = WindowInsets.statusBars.asPaddingValues().calculateTopPadding()).navigationBarsPadding()) {
        head()
        val p = panel
        if (p != null) { PanelBody(p, app, state, position, Modifier.weight(1f)); Spacer(Modifier.height(8.dp)); MiniDeck(app, state, position, wave) }
        else {
            BoxWithConstraints(Modifier.weight(1f).fillMaxWidth(), Alignment.Center) { Covers(app, state, minOf(maxWidth * 0.70f, maxHeight * 0.80f), wave, clock, { live }) { glow = it; onLight(it) } }
            deck(Modifier.fillMaxWidth().padding(bottom = 14.dp))
        }
    }
}

/** The queue as covers: turning to the next one plays it. */
@Composable
private fun Covers(app: AppUi, state: PlayerState, side: Dp, wave: Wave?, clock: State<Float>, live: () -> Float, onLight: (Palette.Light) -> Unit) = key(state.queue) {
    val c = Nava.c; val player = app.graph.player; val pager = rememberPagerState(state.index) { state.queue.size }; var byHand by remember { mutableStateOf(false) }; val held by pager.interactionSource.collectIsDraggedAsState()
    LaunchedEffect(held) { if (held) byHand = true }
    LaunchedEffect(state.index) { if (pager.currentPage != state.index && !pager.isScrollInProgress) pager.animateScrollToPage(state.index, animationSpec = Motion.soft()) }
    LaunchedEffect(pager) { snapshotFlow { pager.isScrollInProgress }.collect { on -> if (!on && byHand) { byHand = false; if (pager.currentPage != player.state.value.index) player.jump(pager.currentPage) } } }
    BoxWithConstraints(Modifier.fillMaxWidth().height(side), Alignment.Center) {
        Spacer(Modifier.size(side).echoes(wave, clock, c.accent, c.accent2, 32.dp) { live() * (1f - (pager.currentPageOffsetFraction.absoluteValue * 4f).coerceAtMost(1f)) })
        HorizontalPager(pager, Modifier.fillMaxWidth(), contentPadding = PaddingValues(horizontal = (maxWidth - side) / 2), beyondViewportPageCount = 1) { i ->
            val x = state.queue[i]
            Cover(x, null, Modifier.size(side).graphicsLayer {
                val off = ((pager.currentPage - i) + pager.currentPageOffsetFraction).absoluteValue.coerceAtMost(1f); val beat = if (i == state.index) (wave?.band(0, clock.value) ?: 0f) * 0.018f * live() else 0f
                val k = (0.93f + 0.07f * live()) * (1f - 0.16f * off) + beat; scaleX = k; scaleY = k; alpha = 1f - 0.45f * off
            }, 32.dp, if (i == state.index) onLight else null)
        }
    }
}

@Composable
private fun MiniDeck(app: AppUi, state: PlayerState, position: State<Double>, wave: Wave?) = Column(Modifier.fillMaxWidth().padding(horizontal = 20.dp).padding(bottom = 10.dp)) {
    WaveSeek(app.graph.player, state, position, wave, height = 44.dp)
    Row(Modifier.fillMaxWidth().padding(top = 6.dp), Arrangement.spacedBy(12.dp), Alignment.CenterVertically) { Cover(state.entry!!, 48.dp); Column(Modifier.weight(1f)) { Txt(state.entry.title, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()); Txt(state.entry.artist, Type.small, Nava.c.dim, lines = 1, raw = true, modifier = Modifier.fillMaxWidth()) }; PlayButton(state.paused, state.ended, 50.dp) { app.graph.player.toggle() } }
}
