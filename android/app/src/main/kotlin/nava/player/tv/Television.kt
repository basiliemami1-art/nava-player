package nava.player.tv

import android.content.Context
import androidx.core.net.toUri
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
import nava.player.core.Note
import nava.player.core.Settings
import nava.player.core.TvSource
import nava.player.core.Say
import nava.player.core.t
import android.net.ConnectivityManager
import java.io.File
import java.io.FilterInputStream
import java.io.InputStream
import java.security.MessageDigest

/** Live television. A list is kept on the phone, so the page opens at once and survives its server being down. */
class Television(private val context: Context, private val scope: CoroutineScope, private val settings: JsonStore<Settings>) {
    data class State(val source: TvSource? = null, val loading: Boolean = false, val channels: List<Channel> = emptyList(), val problem: Say? = null,
        val guide: Guide = Guide(), val guideUrl: String = "", val guideLoading: Boolean = false, val guideProblem: Say? = null)

    private val _state = MutableStateFlow(State())
    val state: StateFlow<State> = _state
    private var job: Job? = null; private var guideJob: Job? = null

    /** iptv-org's public lists: only links the broadcasters themselves make freely available. */
    val builtIn: List<TvSource> get() {
        val fas = TvSource(t("شبکه‌های فارسی‌زبان", "Persian channels"), "https://iptv-org.github.io/iptv/languages/fas.m3u")
        val ir = TvSource(t("شبکه‌های ایران", "Iran"), "https://iptv-org.github.io/iptv/countries/ir.m3u")
        val eng = TvSource(t("شبکه‌های انگلیسی‌زبان", "English channels"), "https://iptv-org.github.io/iptv/languages/eng.m3u")
        return if (Lang.fa) listOf(fas, ir, eng) else listOf(eng, fas, ir)
    }
    val sources: List<TvSource> get() = settings.value.tvSources + builtIn

    /** The lists that came with the app are named in the language of the moment, the viewer's own as they were named. */
    fun nameOf(source: TvSource): String = builtIn.firstOrNull { it.url == source.url }?.name ?: source.name

    fun open(source: TvSource? = null, refresh: Boolean = false) {
        val src = source ?: sources.firstOrNull { it.url == settings.value.tvSource } ?: sources.first()
        if (!refresh && _state.value.source?.url == src.url && (_state.value.channels.isNotEmpty() || _state.value.loading)) { guide(false); return }
        settings.update { it.copy(tvSource = src.url) }
        job?.cancel(); guideJob?.cancel()
        _state.value = if (refresh) _state.value.copy(loading = true, problem = null) else State(src, loading = true)
        job = scope.launch {
            val cache = File(context.filesDir, "tv/" + sha(src.url) + ".m3u")
            val kept = withContext(Dispatchers.IO) { if (cache.exists()) runCatching { cache.readText() }.getOrDefault("") else "" }
            val old = withContext(Dispatchers.Default) { M3u.parse(kept) }
            if (old.isNotEmpty()) { _state.update { it.copy(channels = old, guideUrl = guideOf(src, kept)) }; if (!refresh) guide(false) }
            if (old.isNotEmpty() && !refresh && System.currentTimeMillis() - cache.lastModified() < 12 * 3600_000L) { _state.update { it.copy(loading = false) }; return@launch }
            try {
                val text = if (src.url.startsWith("content:")) withContext(Dispatchers.IO) { context.contentResolver.openInputStream(src.url.toUri())!!.use { it.readBytes().decodeToString() } } else Net.text(src.url)
                val list = withContext(Dispatchers.Default) { M3u.parse(text) }
                if (list.isEmpty()) _state.update { it.copy(loading = false, problem = if (old.isEmpty()) Say("در این فهرست شبکه‌ای پیدا نشد.", "No channels were found in this list.") else null) }
                else {
                    withContext(Dispatchers.IO) { cache.parentFile?.mkdirs(); cache.writeText(text) }
                    _state.update { it.copy(loading = false, channels = list, problem = null, guideUrl = guideOf(src, text)) }
                    guide(refresh)
                }
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                _state.update { it.copy(loading = false, problem = if (old.isEmpty()) Say("فهرست شبکه‌ها دریافت نشد؛ اینترنت را بررسی کنید.", "The channel list couldn't be downloaded. Check the internet.") else Say("نسخهٔ ذخیره‌شده را می‌بینید؛ فهرست تازه دریافت نشد.", "This is the saved copy; a fresh list couldn't be downloaded.")) }
            }
        }
    }

    private fun guideOf(src: TvSource, text: String): String = settings.value.tvGuides[src.url] ?: M3u.guide(text)
    /** The guide of the open list, as the viewer gave it. Nothing means: the one the list names itself. */
    fun setGuide(url: String) {
        val src = _state.value.source ?: return; val u = url.trim()
        settings.update { it.copy(tvGuides = if (u.isEmpty()) it.tvGuides - src.url else it.tvGuides + (src.url to u)) }
        File(context.filesDir, "tv/" + sha(src.url) + ".guide").delete(); _state.update { it.copy(guide = Guide(), guideProblem = null) }
        scope.launch { val text = withContext(Dispatchers.IO) { runCatching { File(context.filesDir, "tv/" + sha(src.url) + ".m3u").readText() }.getOrDefault("") }; if (_state.value.source == src) { _state.update { it.copy(guideUrl = guideOf(src, text)) }; guide(true) } }
    }

    /** Shows the guide this phone has kept, and fetches a new one when that is old or runs out soon. */
    private fun guide(refresh: Boolean) {
        val s = _state.value; val src = s.source ?: return; val url = s.guideUrl; val file = File(context.filesDir, "tv/" + sha(src.url) + ".guide")
        if (guideJob?.isActive == true || url.isEmpty() || s.channels.isEmpty()) return
        val time = System.currentTimeMillis(); fun fresh(g: Guide) = !g.isEmpty && time - file.lastModified() < 12 * HOUR && g.end > time + 2 * HOUR
        if (!refresh && fresh(s.guide) || !refresh && s.guideProblem != null && time - guideTried < HOUR / 6) return
        guideJob = scope.launch {
            if (!refresh && s.guide.isEmpty) { val g = withContext(Dispatchers.IO) { if (file.exists()) Guide.load(file) else Guide() }; if (!g.isEmpty) _state.update { if (it.source == src) it.copy(guide = g) else it }; if (fresh(g)) return@launch }
            guideTried = time; _state.update { it.copy(guideLoading = true, guideProblem = null) }
            try {
                val metered = (context.getSystemService(Context.CONNECTIVITY_SERVICE) as ConnectivityManager).isActiveNetworkMetered
                val g = withContext(Dispatchers.IO) {
                    Net.call(okhttp3.Request.Builder().url(url).header("User-Agent", Net.AGENT).build()).use { r ->
                        if (!r.isSuccessful) throw java.io.IOException("HTTP ${r.code}")
                        // whoever pays for the data gets a smaller part of a very large guide, not a large bill
                        val most = (if (metered) 12L else 120L) shl 20
                        Guide.read(Limited(r.body.byteStream(), most), _state.value.channels, if (Lang.fa) "fa" else "en", time - 3 * HOUR, time + 30 * HOUR).also { if (!it.isEmpty) it.save(file) }
                    }
                }
                _state.update { if (it.source != src) it else it.copy(guideLoading = false, guide = if (g.isEmpty) it.guide else g, guideProblem = if (g.isEmpty) Say("این راهنما برنامه‌ای برای شبکه‌های این فهرست ندارد.", "This guide has no programmes for the channels of this list.") else null) }
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                Note.i("Nava.tv", "guide: ${e.javaClass.simpleName} ${e.message}")
                _state.update { if (it.source != src) it else it.copy(guideLoading = false, guideProblem = Say("راهنمای برنامه‌ها دریافت نشد.", "The programme guide couldn't be downloaded.")) }
            }
        }
    }
    private var guideTried = 0L
    private class Limited(input: InputStream, private var left: Long) : FilterInputStream(input) {
        override fun read(): Int { if (left <= 0) throw java.io.IOException("too large"); return super.read().also { if (it >= 0) left-- } }
        override fun read(b: ByteArray, off: Int, len: Int): Int { if (left <= 0) throw java.io.IOException("too large"); return super.read(b, off, minOf(len.toLong(), left).toInt()).also { if (it > 0) left -= it } }
    }

    /** What a station shows at the moment, wherever it is asked for: in the player, on the first page. */
    fun now(url: String, time: Long = System.currentTimeMillis()): Programme? { val s = _state.value; if (s.guide.isEmpty) return null; return byUrl(s)[url]?.let { s.guide.now(it, time) } }
    private var index: Pair<List<Channel>, Map<String, Channel>> = emptyList<Channel>() to emptyMap()
    private fun byUrl(s: State): Map<String, Channel> { val i = index; if (i.first === s.channels) return i.second; return s.channels.associateBy { it.url }.also { index = s.channels to it } }

    /** The channels this phone already knows, without asking the internet. */
    suspend fun known(): List<Channel> = _state.value.channels.ifEmpty {
        val url = settings.value.tvSource.ifEmpty { sources.first().url }
        withContext(Dispatchers.IO) { File(context.filesDir, "tv/" + sha(url) + ".m3u").takeIf { it.exists() }?.let { runCatching { M3u.parse(it.readText()) }.getOrNull() } ?: emptyList() }
    }

    fun add(name: String, url: String, guide: String = "") {
        val s = TvSource(name.trim().ifEmpty { url.substringAfter("://").substringBefore('/') }, url.trim())
        settings.update { it.copy(tvSources = it.tvSources.filter { x -> x.url != s.url } + s, tvGuides = if (guide.isBlank()) it.tvGuides else it.tvGuides + (s.url to guide.trim())) }
        open(s)
    }

    fun remove(source: TvSource) {
        settings.update { it.copy(tvSources = it.tvSources.filter { x -> x.url != source.url }, tvGuides = it.tvGuides - source.url) }
        File(context.filesDir, "tv/" + sha(source.url) + ".m3u").delete(); File(context.filesDir, "tv/" + sha(source.url) + ".guide").delete()
        if (_state.value.source?.url == source.url) open(sources.first())
    }

    fun favorite(c: Channel) = settings.update { it.copy(tvFavorites = if (c.url in it.tvFavorites) it.tvFavorites - c.url else it.tvFavorites + c.url) }

    private companion object { const val HOUR = 3600_000L }
    private fun sha(s: String) = MessageDigest.getInstance("SHA-1").digest(s.encodeToByteArray()).take(10).joinToString("") { "%02x".format(it) }
}
