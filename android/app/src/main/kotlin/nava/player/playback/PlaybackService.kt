package nava.player.playback

import androidx.core.net.toUri
import kotlinx.coroutines.flow.drop
import kotlinx.coroutines.flow.collectLatest
import kotlinx.coroutines.delay
import android.app.PendingIntent
import android.content.Intent
import android.net.Uri
import android.os.Looper
import androidx.media3.common.C
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackParameters
import androidx.media3.common.Player
import androidx.media3.common.SimpleBasePlayer
import androidx.media3.common.util.UnstableApi
import androidx.media3.session.DefaultMediaNotificationProvider
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import com.google.common.util.concurrent.Futures
import com.google.common.util.concurrent.ListenableFuture
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.cancel
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import androidx.compose.runtime.snapshotFlow
import nava.player.MainActivity
import nava.player.NavaApp
import nava.player.R
import nava.player.core.Lang
import nava.player.media.Kind
import nava.player.media.MediaEntry
import java.io.File

/** The media session: notification, lock screen, headphones, watches and cars all speak to this. */
@UnstableApi
class PlaybackService : MediaSessionService() {
    private var session: MediaSession? = null
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)

    /** The notification's own words come from this context: they are in the app's language, on every version of Android. */
    override fun attachBaseContext(base: android.content.Context) {
        val app = base.applicationContext
        super.attachBaseContext(if (app is NavaApp) base.createConfigurationContext(android.content.res.Configuration(base.resources.configuration).apply { setLocale(Lang.locale); setLayoutDirection(Lang.locale) }) else base)
    }

    override fun onCreate() {
        super.onCreate()
        val controller = (application as NavaApp).graph.player
        val player = SessionPlayer(controller, File(filesDir, "frames"), (application as NavaApp).graph)
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java).setAction(MainActivity.ACTION_PLAYER).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP), PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT)
        session = MediaSession.Builder(this, player).setSessionActivity(open).build()
        setMediaNotificationProvider(DefaultMediaNotificationProvider.Builder(this).build().apply { setSmallIcon(R.drawable.ic_notification) })
        scope.launch {
            // everything the session shows, except the running position
            controller.state.map { it.copy(tracks = emptyList(), chapters = emptyList(), width = 0, height = 0, codec = "", fps = 0.0, hardware = "") }.distinctUntilChanged().collect { player.refresh() }
        }
        // titles have words of the interface in them: another language, another title
        scope.launch { snapshotFlow { Lang.fa }.drop(1).collect { player.refresh() } }
        // a finger on the seek bar jumps many times a second; hearing of the last one is enough
        scope.launch { controller.jumps.drop(1).collectLatest { delay(120); player.refresh() } }
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo) = session

    override fun onTaskRemoved(rootIntent: Intent?) {
        val app = application as NavaApp
        if (app.graph.player.state.value.paused || !app.graph.settings.value.background) { app.graph.player.stop(); stopSelf() }
    }

    override fun onDestroy() { scope.cancel(); session?.run { player.release(); release() }; session = null; super.onDestroy() }
}

/** [PlayerController] as Android's media controls want to see it. */
@UnstableApi
private class SessionPlayer(private val c: PlayerController, private val frames: File, private val graph: nava.player.AppGraph) : SimpleBasePlayer(Looper.getMainLooper()) {
    private val commands = Player.Commands.Builder().addAll(
        COMMAND_PLAY_PAUSE, COMMAND_PREPARE, COMMAND_STOP, COMMAND_SEEK_IN_CURRENT_MEDIA_ITEM, COMMAND_SEEK_TO_NEXT, COMMAND_SEEK_TO_PREVIOUS, COMMAND_SEEK_TO_NEXT_MEDIA_ITEM,
        COMMAND_SEEK_TO_PREVIOUS_MEDIA_ITEM, COMMAND_SEEK_BACK, COMMAND_SEEK_FORWARD, COMMAND_SET_SPEED_AND_PITCH, COMMAND_GET_CURRENT_MEDIA_ITEM, COMMAND_GET_METADATA, COMMAND_GET_TIMELINE, COMMAND_RELEASE,
    ).build()

    private var heard = c.jumps.value
    fun refresh() = invalidateState()

    override fun getState(): State {
        val s = c.state.value; val e = s.entry
        val b = State.Builder().setAvailableCommands(commands).setSeekBackIncrementMs(graph.settings.value.seekStep * 1000L).setSeekForwardIncrementMs(graph.settings.value.seekStep * 1000L)
        if (e == null) return b.setPlaybackState(STATE_IDLE).build()
        // the item with its neighbours is all a remote control needs
        val from = maxOf(0, s.index - 1); val to = minOf(s.queue.lastIndex, s.index + 1)
        return b.setPlaylist((from..to).map { item(it, s.queue[it], if (it == s.index) s.duration else s.queue[it].seconds, s.isLive) })
            .setCurrentMediaItemIndex(s.index - from)
            .setContentPositionMs { (c.position.value * 1000).toLong() }
            .setPlayWhenReady(!s.paused, PLAY_WHEN_READY_CHANGE_REASON_USER_REQUEST)
            .setPlaybackState(if (s.error != null) STATE_IDLE else if (s.loading || s.buffering) STATE_BUFFERING else if (s.ended) STATE_ENDED else STATE_READY)
            .setPlaybackParameters(PlaybackParameters(s.speed.toFloat().coerceAtLeast(0.1f)))
            // the position above is read live, before and after a jump alike: the jump itself has to be told
            .apply { val n = c.jumps.value; if (n != heard) { heard = n; setPositionDiscontinuity(DISCONTINUITY_REASON_SEEK, (c.position.value * 1000).toLong()) } }
            .build()
    }

    private fun item(at: Int, e: MediaEntry, seconds: Double, live: Boolean): MediaItemData {
        val frame = graph.history.value.items.firstOrNull { it.entry.uri == e.uri }?.frame?.takeIf { it.isNotEmpty() }?.let { File(frames.parentFile, it) }
        val art = when { e.kind == Kind.Audio && e.albumId > 0 -> "content://media/external/audio/albumart/${e.albumId}".toUri(); e.logo.isNotEmpty() -> e.logo.toUri(); frame?.exists() == true -> Uri.fromFile(frame); else -> null }
        val meta = MediaMetadata.Builder().setTitle(e.title).setArtist(if (e.kind == Kind.Audio) e.artist else e.subtitle).setAlbumTitle(e.album.ifEmpty { null }).setArtworkUri(art).build()
        return MediaItemData.Builder("$at:${e.uri}").setMediaItem(MediaItem.Builder().setMediaId(e.uri).setMediaMetadata(meta).build()).setMediaMetadata(meta)
            .setDurationUs(if (seconds > 0) (seconds * 1e6).toLong() else C.TIME_UNSET).setIsSeekable(!live).build()
    }

    private fun done(): ListenableFuture<*> = Futures.immediateVoidFuture()
    override fun handleSetPlayWhenReady(playWhenReady: Boolean): ListenableFuture<*> { if (playWhenReady) c.resume() else c.pause(); return done() }
    override fun handlePrepare(): ListenableFuture<*> = done()
    override fun handleStop(): ListenableFuture<*> { c.pause(); return done() }
    override fun handleRelease(): ListenableFuture<*> = done()
    override fun handleSetPlaybackParameters(p: PlaybackParameters): ListenableFuture<*> { c.speed(p.speed.toDouble()); return done() }
    override fun handleSeek(mediaItemIndex: Int, positionMs: Long, seekCommand: Int): ListenableFuture<*> {
        val s = c.state.value; val current = if (s.index > 0) 1 else 0
        when {
            mediaItemIndex != C.INDEX_UNSET && mediaItemIndex > current -> c.next()
            mediaItemIndex != C.INDEX_UNSET && mediaItemIndex < current -> c.jump(s.index - 1)
            else -> c.seek(if (positionMs == C.TIME_UNSET) 0.0 else positionMs / 1000.0)
        }
        return done()
    }
}
