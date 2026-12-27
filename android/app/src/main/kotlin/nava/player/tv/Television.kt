package nava.player.tv

import android.content.Context
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.update
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import nava.player.core.JsonStore
import nava.player.core.Lang
import nava.player.core.Net
import nava.player.core.Settings
import nava.player.core.TvSource
import nava.player.core.t
import java.io.File
import java.security.MessageDigest

/** Live television. A list is kept on the phone, so the page opens at once and survives its server being down. */
class Television(private val context: Context, private val scope: CoroutineScope, private val settings: JsonStore<Settings>) {
    data class State(val source: TvSource? = null, val loading: Boolean = false, val channels: List<Channel> = emptyList(), val problem: String = "")

    private val _state = MutableStateFlow(State())
    val state: StateFlow<State> = _state
    private var job: Job? = null

    /** iptv-org's public lists: only links the broadcasters themselves make freely available. */
    val builtIn: List<TvSource> get() {
        val fas = TvSource(t("شبکه‌های فارسی‌زبان", "Persian channels"), "https://iptv-org.github.io/iptv/languages/fas.m3u")
        val ir = TvSource(t("شبکه‌های ایران", "Iran"), "https://iptv-org.github.io/iptv/countries/ir.m3u")
        val eng = TvSource(t("شبکه‌های انگلیسی‌زبان", "English channels"), "https://iptv-org.github.io/iptv/languages/eng.m3u")
        return if (Lang.fa) listOf(fas, ir, eng) else listOf(eng, fas, ir)
    }
    val sources: List<TvSource> get() = settings.value.tvSources + builtIn

    fun open(source: TvSource? = null, refresh: Boolean = false) {
        val src = source ?: sources.firstOrNull { it.url == settings.value.tvSource } ?: sources.first()
        if (!refresh && _state.value.source?.url == src.url && (_state.value.channels.isNotEmpty() || _state.value.loading)) return
        settings.update { it.copy(tvSource = src.url) }
        job?.cancel()
        _state.value = State(src, loading = true, channels = if (refresh) _state.value.channels else emptyList())
        job = scope.launch {
            val cache = File(context.filesDir, "tv/" + sha(src.url) + ".m3u")
            val old = withContext(Dispatchers.IO) { if (cache.exists()) M3u.parse(cache.readText()) else emptyList() }
            if (old.isNotEmpty()) _state.update { it.copy(channels = old) }
            if (old.isNotEmpty() && !refresh && System.currentTimeMillis() - cache.lastModified() < 12 * 3600_000L) { _state.update { it.copy(loading = false) }; return@launch }
            try {
                val text = if (src.url.startsWith("content:")) withContext(Dispatchers.IO) { context.contentResolver.openInputStream(android.net.Uri.parse(src.url))!!.use { it.readBytes().decodeToString() } } else Net.text(src.url)
                val list = withContext(Dispatchers.Default) { M3u.parse(text) }
                if (list.isEmpty()) _state.update { it.copy(loading = false, problem = if (old.isEmpty()) t("در این فهرست شبکه‌ای پیدا نشد.", "No channels were found in this list.") else "") }
                else {
                    withContext(Dispatchers.IO) { cache.parentFile?.mkdirs(); cache.writeText(text) }
                    _state.update { it.copy(loading = false, channels = list, problem = "") }
                }
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                _state.update { it.copy(loading = false, problem = if (old.isEmpty()) t("فهرست شبکه‌ها دریافت نشد؛ اینترنت را بررسی کنید.", "The channel list couldn't be downloaded. Check the internet.") else t("نسخهٔ ذخیره‌شده را می‌بینید؛ فهرست تازه دریافت نشد.", "This is the saved copy; a fresh list couldn't be downloaded.")) }
            }
        }
    }

    /** The channels this phone already knows, without asking the internet. */
    suspend fun known(): List<Channel> = _state.value.channels.ifEmpty {
        val url = settings.value.tvSource.ifEmpty { sources.first().url }
        withContext(Dispatchers.IO) { File(context.filesDir, "tv/" + sha(url) + ".m3u").takeIf { it.exists() }?.let { runCatching { M3u.parse(it.readText()) }.getOrNull() } ?: emptyList() }
    }

    fun add(name: String, url: String) {
        val s = TvSource(name.trim().ifEmpty { url.substringAfter("://").substringBefore('/') }, url.trim())
        settings.update { it.copy(tvSources = it.tvSources.filter { x -> x.url != s.url } + s) }
        open(s)
    }

    fun remove(source: TvSource) {
        settings.update { it.copy(tvSources = it.tvSources.filter { x -> x.url != source.url }) }
        File(context.filesDir, "tv/" + sha(source.url) + ".m3u").delete()
        if (_state.value.source?.url == source.url) open(sources.first())
    }

    fun favorite(c: Channel) = settings.update { it.copy(tvFavorites = if (c.url in it.tvFavorites) it.tvFavorites - c.url else it.tvFavorites + c.url) }

    private fun sha(s: String) = MessageDigest.getInstance("SHA-1").digest(s.encodeToByteArray()).take(10).joinToString("") { "%02x".format(it) }
}
