package nava.player

import android.app.Application
import android.content.Context
import coil3.ImageLoader
import coil3.PlatformContext
import coil3.SingletonImageLoader
import coil3.disk.DiskCache
import coil3.disk.directory
import coil3.memory.MemoryCache
import coil3.network.okhttp.OkHttpNetworkFetcherFactory
import coil3.request.crossfade
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import nava.player.core.JsonStore
import nava.player.core.Lang
import nava.player.core.Net
import nava.player.core.Settings
import nava.player.media.FrameFetcher
import nava.player.media.History
import nava.player.media.InfoCache
import nava.player.media.Library
import nava.player.media.Metadata
import nava.player.playback.PlayerController
import nava.player.tv.Television
import java.io.File

/** The parts of the app that live as long as its process, made once and handed to whoever needs them. */
class AppGraph(context: Context) {
    val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    val settings = JsonStore(context, "settings.json", Settings.serializer(), Settings(), scope)
    val history = JsonStore(context, "history.json", History.serializer(), History(), scope)
    val info = JsonStore(context, "info.json", InfoCache.serializer(), InfoCache(), scope)
    val library = Library(context, scope)
    val metadata = Metadata(scope, settings, info)
    val television = Television(context, scope, settings)
    val player = PlayerController(context, scope, settings, history, library)
}

class NavaApp : Application(), SingletonImageLoader.Factory {
    lateinit var graph: AppGraph; private set

    override fun onCreate() {
        super.onCreate()
        graph = AppGraph(this)
        Lang.start(this, graph.settings.value.language)
    }

    override fun newImageLoader(context: PlatformContext): ImageLoader = ImageLoader.Builder(context)
        .components { add(OkHttpNetworkFetcherFactory(callFactory = { Net.client })); add(FrameFetcher.Factory()); add(FrameFetcher.Key()) }
        .memoryCache { MemoryCache.Builder().maxSizePercent(context, 0.22).build() }
        .diskCache { DiskCache.Builder().directory(File(context.cacheDir, "images")).maxSizeBytes(160L shl 20).build() }
        .crossfade(260)
        .build()
}
