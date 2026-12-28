package nava.player

import androidx.core.net.toUri
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.combine
import androidx.compose.runtime.snapshotFlow
import android.app.PictureInPictureParams
import android.content.ClipboardManager
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.Configuration
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.provider.Settings
import android.util.Rational
import androidx.activity.ComponentActivity
import androidx.activity.SystemBarStyle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.core.content.IntentCompat
import androidx.core.splashscreen.SplashScreen.Companion.installSplashScreen
import androidx.lifecycle.lifecycleScope
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import nava.player.core.Lang
import nava.player.core.t
import nava.player.ui.AppUi
import nava.player.ui.NavaRoot
import nava.player.ui.Screen
import nava.player.ui.theme.Skins

class MainActivity : ComponentActivity() {
    private val graph by lazy { (application as NavaApp).graph }
    private lateinit var app: AppUi

    private val permission = registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()) { granted ->
        app.canRead = graph.library.canReadVideo || graph.library.canReadAudio
        if (app.canRead) graph.library.refresh()
        else if (granted.isNotEmpty() && graph.library.permissions.none { shouldShowRequestPermissionRationale(it) }) app.say(t("اجازه در تنظیمات گوشی بسته است.", "Access is turned off in the phone's settings."), R.drawable.ic_lock, t("باز کردن", "Open")) { openAppSettings() }
    }
    private val notify = registerForActivityResult(ActivityResultContracts.RequestPermission()) { }
    private val files = registerForActivityResult(ActivityResultContracts.OpenMultipleDocuments()) { if (it.isNotEmpty()) app.openUris(it) }
    private val folder = registerForActivityResult(ActivityResultContracts.OpenDocumentTree()) { it?.let(app::openFolder) }
    private val subtitle = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri -> if (uri != null) lifecycleScope.launch { graph.player.addSubtitle(uri) } }
    private val list = registerForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri != null) { runCatching { contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }; lifecycleScope.launch { graph.television.add(graph.library.describe(uri).name.substringBeforeLast('.'), uri.toString()) } }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        installSplashScreen()
        super.onCreate(savedInstanceState)
        app = AppUi(graph, applicationContext).apply {
            askPermission = { permission.launch(graph.library.permissions) }
            askAllFiles = { if (Build.VERSION.SDK_INT >= 30) runCatching { startActivity(Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION, "package:$packageName".toUri())) }.onFailure { startActivity(Intent(Settings.ACTION_MANAGE_ALL_FILES_ACCESS_PERMISSION)) } }
            pickFiles = { files.launch(arrayOf("video/*", "audio/*", "application/x-matroska", "application/octet-stream")) }
            pickFolder = { folder.launch(null) }
            pickSubtitle = { subtitle.launch(arrayOf("*/*")) }
            pickList = { list.launch(arrayOf("*/*")) }
            enterPip = ::enterPip
            share = { uri, type -> startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType(type).putExtra(Intent.EXTRA_STREAM, uri).addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION), null)) }
            browse = { url -> runCatching { startActivity(Intent(Intent.ACTION_VIEW, url.toUri())) } }
            clipboard = { getSystemService(ClipboardManager::class.java).primaryClip?.takeIf { it.itemCount > 0 }?.getItemAt(0)?.coerceToText(this@MainActivity)?.toString() }
        }
        if (graph.library.canReadVideo || graph.library.canReadAudio) graph.library.refresh()
        lifecycleScope.launch { graph.settings.state.map { it.skin }.distinctUntilChanged().collect { edges(it) } }
        lifecycleScope.launch {
            graph.player.state.map { it.entry != null && !it.paused }.distinctUntilChanged().collect { on ->
                if (on && Build.VERSION.SDK_INT >= 33 && checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED && graph.settings.value.background && !asked) { asked = true; notify.launch(android.Manifest.permission.POST_NOTIFICATIONS) }
            }
        }
        if (Build.VERSION.SDK_INT >= 31) lifecycleScope.launch {
            combine(graph.player.state.map { Triple(it.entry != null && !it.paused, it.isVideo, it.aspect) }.distinctUntilChanged(), graph.player.place, snapshotFlow { app.playerOpen }, graph.settings.state.map { it.autoPip }.distinctUntilChanged()) { now, _, _, _ -> now.first }
                .collect { on -> runCatching { setPictureInPictureParams(pipParams(on)) } }
        }
        lifecycleScope.launch {
            combine(graph.player.state.map { if (it.isVideo && !it.isLive && it.fps > 0) it.fps * it.speed else null }.distinctUntilChanged(), snapshotFlow { app.playerOpen }) { film, open -> if (open) film else null }.distinctUntilChanged().collect(::rhythm)
        }
        // some names are written in the interface's language
        lifecycleScope.launch { snapshotFlow { nava.player.core.Lang.fa }.drop(1).collect { if (app.canRead) graph.library.refresh() } }
        setContent { NavaRoot(app) }
        if (savedInstanceState == null) handle(intent)
        // the player outlives the page: a page made anew goes back to it
        if (graph.player.state.value.let { it.entry != null && !it.paused && it.isVideo }) app.playerOpen = true
    }

    private var asked = false

    /** Pages move as smoothly as this screen can. A film whose rhythm does not divide into that chooses the screen's own. */
    private fun rhythm(film: Double?) {
        @Suppress("DEPRECATION") val screen = (if (Build.VERSION.SDK_INT >= 30) display else windowManager.defaultDisplay) ?: return
        val now = screen.mode; val modes = screen.supportedModes.filter { it.physicalWidth == now.physicalWidth && it.physicalHeight == now.physicalHeight }; if (modes.size < 2) return
        val best = modes.maxBy { it.refreshRate }; val odd = film != null && (best.refreshRate / film).let { kotlin.math.abs(it - kotlin.math.round(it)) > 0.05 }
        val want = if (odd) 0 else best.modeId; if (window.attributes.preferredDisplayModeId != want) window.attributes = window.attributes.apply { preferredDisplayModeId = want }
    }

    private fun edges(skin: String) {
        val night = resources.configuration.uiMode and Configuration.UI_MODE_NIGHT_MASK == Configuration.UI_MODE_NIGHT_YES
        val none = android.graphics.Color.TRANSPARENT; val style = if (Skins.find(this, skin, night).light) SystemBarStyle.light(none, none) else SystemBarStyle.dark(none)
        enableEdgeToEdge(style, style); if (Build.VERSION.SDK_INT >= 29) window.isNavigationBarContrastEnforced = false
    }

    override fun onNewIntent(intent: Intent) { super.onNewIntent(intent); setIntent(intent); handle(intent) }

    private fun handle(intent: Intent) {
        fun welcome() = graph.settings.update { it.copy(welcomed = true) }
        when (intent.action) {
            Intent.ACTION_VIEW -> intent.data?.let { uri -> welcome(); if (uri.scheme == "http" || uri.scheme == "https") app.openLink(uri.toString()) else app.openUris(listOf(uri)) }
            Intent.ACTION_SEND -> {
                welcome(); val stream = IntentCompat.getParcelableExtra(intent, Intent.EXTRA_STREAM, Uri::class.java)
                if (stream != null) app.openUris(listOf(stream)) else intent.getStringExtra(Intent.EXTRA_TEXT)?.let { text -> Regex("https?://\\S+").find(text)?.let { app.openLink(it.value) } }
            }
            ACTION_PLAYER -> if (graph.player.state.value.entry != null) app.playerOpen = true
            "nava.player.CONTINUE" -> graph.history.value.items.firstOrNull { !it.finished }?.let(app::resume)
            "nava.player.LIBRARY" -> app.go(Screen.LibraryPage)
            "nava.player.TV" -> app.go(Screen.Tv)
        }
    }

    private fun openAppSettings() = startActivity(Intent(Settings.ACTION_APPLICATION_DETAILS_SETTINGS, "package:$packageName".toUri()))

    // ------------------------------------------------------------------ the floating window

    private fun pipParams(playing: Boolean): PictureInPictureParams {
        val s = graph.player.state.value; val ratio = s.aspect.coerceIn(0.42f, 2.38f)
        return PictureInPictureParams.Builder().setAspectRatio(Rational((ratio * 1000).toInt(), 1000)).setSourceRectHint(graph.player.place.value?.takeIf { app.playerOpen }).apply { if (Build.VERSION.SDK_INT >= 31) { setAutoEnterEnabled(playing && s.isVideo && app.playerOpen && graph.settings.value.autoPip); setSeamlessResizeEnabled(true) } }.build()
    }

    private fun enterPip() { if (packageManager.hasSystemFeature(PackageManager.FEATURE_PICTURE_IN_PICTURE)) runCatching { enterPictureInPictureMode(pipParams(true)) } }

    override fun onUserLeaveHint() {
        super.onUserLeaveHint(); val s = graph.player.state.value
        if (Build.VERSION.SDK_INT < 31 && app.playerOpen && s.isVideo && !s.paused && graph.settings.value.autoPip) enterPip()
    }

    override fun onPictureInPictureModeChanged(isInPictureInPictureMode: Boolean, newConfig: Configuration) { super.onPictureInPictureModeChanged(isInPictureInPictureMode, newConfig); app.pip = isInPictureInPictureMode }

    override fun onResume() {
        super.onResume(); app.canReadAll = graph.library.canReadAll
        val can = graph.library.canReadVideo || graph.library.canReadAudio; if (can && !app.canRead) { app.canRead = true; graph.library.refresh() }
    }

    override fun onStop() { super.onStop(); val s = graph.player.state.value; graph.player.remember(); if (!s.paused && (app.pip || !graph.settings.value.background)) graph.player.pause() }

    override fun onConfigurationChanged(newConfig: Configuration) { super.onConfigurationChanged(newConfig); if (Build.VERSION.SDK_INT >= 33) Lang.start(this, graph.settings.value.language); edges(graph.settings.value.skin) }

    companion object { const val ACTION_PLAYER = "nava.player.OPEN_PLAYER" }
}
