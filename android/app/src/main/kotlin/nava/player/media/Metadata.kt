package nava.player.media

import android.util.Log
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.doubleOrNull
import kotlinx.serialization.json.intOrNull
import nava.player.core.AppJson
import nava.player.core.JsonStore
import nava.player.core.Lang
import nava.player.core.Net
import nava.player.core.Secrets
import nava.player.core.Settings
import java.net.URLEncoder

/**
 * Posters, ratings and stories, only when the viewer turned them on: TVmaze for shows, TMDB with the viewer's own key, and
 * IMDb's search suggestions for a film's poster. The name of the title is all that is sent.
 */
class Metadata(private val scope: CoroutineScope, private val settings: JsonStore<Settings>, val cache: JsonStore<InfoCache>) {
    private val gate = Mutex()
    private val asked = HashSet<String>()

    init { scope.launch { settings.state.map { it.tmdbKey to it.metadata }.distinctUntilChanged().collect { asked.clear() } } }

    private val lang: String get() = if (Lang.fa) "fa" else "en"

    fun want(title: Title) {
        if (!settings.value.metadata || !title.recognised || "$lang:${title.key}" in asked) return
        val old = cache.value.items[title.key]
        if (old != null && (old.source != "TMDB" || old.lang == lang) && System.currentTimeMillis() - old.at < 60L * 86_400_000) return
        asked += "$lang:${title.key}"
        scope.launch(Dispatchers.IO) {
            gate.withLock {
                try {
                    val info = find(title) ?: TitleInfo(key = title.key)
                    cache.update { c -> InfoCache(c.items + (title.key to info.copy(key = title.key, at = System.currentTimeMillis()))) }
                } catch (e: CancellationException) { throw e } catch (e: Exception) { nava.player.core.Note.w("Nava", "metadata: ${e.message}") }
            }
        }
    }

    private suspend fun find(title: Title): TitleInfo? {
        val key = Secrets.open(settings.value.tmdbKey)
        if (key.isNotEmpty()) tmdb(title, key)?.let { return it }
        return if (title.isSeries) tvmaze(title) else imdb(title)
    }

    private fun enc(s: String) = URLEncoder.encode(s, "UTF-8")
    private fun JsonObject.s(k: String) = (get(k) as? JsonPrimitive)?.contentOrNull ?: ""
    private fun JsonObject.d(k: String) = (get(k) as? JsonPrimitive)?.doubleOrNull ?: 0.0
    private fun JsonObject.o(k: String) = get(k) as? JsonObject
    private fun JsonObject.a(k: String) = (get(k) as? JsonArray)?.toList() ?: emptyList()
    private fun same(a: String, b: String) = MediaNameParser.normalize(a) == MediaNameParser.normalize(b)

    private suspend fun tvmaze(title: Title): TitleInfo? {
        val found = (AppJson.parseToJsonElement(Net.text("https://api.tvmaze.com/search/shows?q=" + enc(title.name))) as JsonArray).mapNotNull { (it as JsonObject).o("show") }
        val show = found.firstOrNull { same(it.s("name"), title.name) && (title.year == null || it.s("premiered").startsWith("${title.year}")) } ?: found.firstOrNull { same(it.s("name"), title.name) } ?: return null
        val images = runCatching { (AppJson.parseToJsonElement(Net.text("https://api.tvmaze.com/shows/${show.s("id")}/images")) as JsonArray).map { it as JsonObject } }.getOrDefault(emptyList())
        val back = images.firstOrNull { it.s("type") == "background" }?.o("resolutions")?.o("original")?.s("url") ?: ""
        return TitleInfo(
            name = show.s("name"), year = show.s("premiered").take(4).toIntOrNull() ?: 0, rating = show.o("rating")?.d("average") ?: 0.0,
            genres = show.a("genres").mapNotNull { (it as? JsonPrimitive)?.contentOrNull }.take(3), summary = show.s("summary").replace(Regex("<[^>]+>"), "").replace("&amp;", "&").trim(),
            poster = show.o("image")?.s("original") ?: "", backdrop = back, source = "TVmaze",
        )
    }

    private suspend fun imdb(title: Title): TitleInfo? {
        val root = AppJson.parseToJsonElement(Net.text("https://v3.sg.media-imdb.com/suggestion/x/" + enc(title.name).replace("+", "%20") + ".json")) as JsonObject
        val hit = root.a("d").map { it as JsonObject }.firstOrNull { d ->
            same(d.s("l"), title.name) && (title.year == null || ((d["y"] as? JsonPrimitive)?.intOrNull ?: 0) in title.year - 1..title.year + 1)
        } ?: return null
        return TitleInfo(name = hit.s("l"), year = hit.s("y").toIntOrNull() ?: 0, poster = hit.o("i")?.s("imageUrl")?.replace("._V1_.", "._V1_UX600_.") ?: "", source = "IMDb")
    }

    private suspend fun tmdb(title: Title, key: String): TitleInfo? {
        val type = if (title.isSeries) "tv" else "movie"; val own = lang; val tongue = if (own == "fa") "fa-IR" else "en-US"
        val year = title.year?.let { (if (title.isSeries) "&first_air_date_year=" else "&year=") + it } ?: ""
        val root = AppJson.parseToJsonElement(Net.text("https://api.themoviedb.org/3/search/$type?api_key=$key&language=$tongue&query=${enc(title.name)}$year")) as JsonObject
        val hit = root.a("results").firstOrNull() as? JsonObject ?: return null
        val full = AppJson.parseToJsonElement(Net.text("https://api.themoviedb.org/3/$type/${hit.s("id")}?api_key=$key&language=$tongue")) as JsonObject
        fun img(path: String, size: String) = if (path.isEmpty()) "" else "https://image.tmdb.org/t/p/$size$path"
        return TitleInfo(
            name = full.s(if (title.isSeries) "name" else "title"), year = full.s(if (title.isSeries) "first_air_date" else "release_date").take(4).toIntOrNull() ?: 0,
            rating = full.d("vote_average"), genres = full.a("genres").mapNotNull { (it as? JsonObject)?.s("name") }.take(3), summary = full.s("overview"),
            poster = img(full.s("poster_path"), "w500"), backdrop = img(full.s("backdrop_path"), "w1280"), source = "TMDB", lang = own,
        )
    }
}
