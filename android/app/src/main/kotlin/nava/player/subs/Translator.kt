package nava.player.subs

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.serialization.json.JsonArray
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.JsonPrimitive
import kotlinx.serialization.json.buildJsonArray
import kotlinx.serialization.json.buildJsonObject
import kotlinx.serialization.json.contentOrNull
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlinx.serialization.json.put
import kotlinx.serialization.json.putJsonArray
import kotlinx.serialization.json.putJsonObject
import nava.player.core.AppJson
import nava.player.core.Fa
import nava.player.core.HttpError
import nava.player.core.Net
import nava.player.core.TargetLang
import nava.player.core.Say
import okhttp3.FormBody
import okhttp3.MediaType.Companion.toMediaType
import okhttp3.Request
import okhttp3.RequestBody.Companion.toRequestBody
import java.io.IOException
import java.net.URLEncoder

/** [say] is for the viewer; what the service itself answered is the same in every language. */
class TranslationError(val say: Say, val retryLater: Boolean = false) : IOException("translation service") {
    constructor(message: String, retryLater: Boolean = false) : this(Say(message, message), retryLater)
}

/** Google's own keyless endpoint, the one its browser extension uses: a machine's wording, in a fifth of a second. */
object GoogleTranslate {
    const val MAX_CHARS = 4000

    suspend fun translate(texts: List<String>, target: TargetLang, source: String = "auto"): List<String> = withContext(Dispatchers.IO) {
        if (texts.isEmpty()) return@withContext emptyList()
        val form = FormBody.Builder().apply { texts.forEach { add("q", it) } }.build()
        val req = Request.Builder().url("https://translate.googleapis.com/translate_a/t?client=dict-chrome-ex&sl=$source&tl=${target.code}").post(form).build()
        val body = try { Net.call(req).use { if (!it.isSuccessful) throw HttpError(it.code) else it.body.string() } } catch (e: HttpError) {
            throw if (e.code == 429) TranslationError(Say("گوگل فعلاً درخواست بیشتری نمی‌پذیرد", "Google isn't accepting more requests right now"), true) else TranslationError("Google Translate: HTTP ${e.code}", true)
        }
        fun text(e: JsonElement): String = when (e) { is JsonPrimitive -> e.content; is JsonArray -> text(e[0]); else -> throw TranslationError("Google Translate: unexpected reply") }
        val root = AppJson.parseToJsonElement(body)
        val out = if (texts.size == 1) listOf(text(root)) else (root as? JsonArray)?.map(::text) ?: throw TranslationError("Google Translate: unexpected reply")
        if (out.size != texts.size) throw TranslationError("Google Translate: incomplete reply")
        out.map { polish(it, target) }
    }

    fun polish(s: String, target: TargetLang) = if (target.code == "fa") Fa.orthography(s) else s.trim()

    data class Word(val word: String, val sound: String, val main: String, val groups: List<Pair<String, List<String>>>)

    /** A word's meanings, by part of speech. */
    suspend fun look(word: String, target: TargetLang): Word {
        val q = URLEncoder.encode(word, "UTF-8")
        val root = AppJson.parseToJsonElement(Net.text("https://translate.googleapis.com/translate_a/single?client=gtx&sl=auto&tl=${target.code}&dt=t&dt=bd&dt=rm&q=$q")).jsonArray
        val lines = root.getOrNull(0) as? JsonArray
        val main = lines?.mapNotNull { (it as? JsonArray)?.getOrNull(0)?.jsonPrimitive?.contentOrNull }?.joinToString("") ?: ""
        val sound = (lines?.lastOrNull() as? JsonArray)?.getOrNull(3)?.let { (it as? JsonPrimitive)?.contentOrNull } ?: ""
        val groups = (root.getOrNull(1) as? JsonArray)?.mapNotNull { g ->
            val a = g as? JsonArray ?: return@mapNotNull null
            a[0].jsonPrimitive.content to (a.getOrNull(1) as? JsonArray)?.map { polish(it.jsonPrimitive.content, target) }.orEmpty().take(6)
        } ?: emptyList()
        return Word(word, sound, polish(main, target), groups)
    }
}

/** Gemini with the viewer's own key: reads the lines as a scene and writes them as a subtitler would. */
object Gemini {
    /** The two that take turns: [lead] writes every line, [flash] carries on when its free quota is used up. Each has a quota of its own. */
    internal data class Models(val lead: String, val flash: String)
    private val BUILT_IN = Models("gemini-helium", "gemini-3.8-flash")
    internal var base = "https://generativelanguage.googleapis.com/v1beta/models"
    private val flash = Regex("""^gemini-(\d+)(?:\.(\d+))?-flash$""")
    private val lead = Regex("""^gemini-(?:(\d+)(?:\.(\d+))?-)?(helium|hydrogen)(?:-([1-9]\d?)(?:\.(\d+))?)?$""")
    private var found: Pair<String, Models>? = null
    private var leadRests = 0L

    private fun version(name: String) = flash.find(name)?.let { it.groupValues[1].toInt() * 1000 + (it.groupValues[2].toIntOrNull() ?: 0) } ?: 0
    private fun rank(name: String) = lead.find(name)?.groupValues?.let { g ->
        fun n(i: Int) = g[i].toLongOrNull() ?: 0L
        (if (g[3] == "helium") 1_000_000_000L else 0L) + n(1) * 1_000_000 + n(2) * 10_000 + n(4) * 100 + n(5)
    } ?: -1L

    /** From Google's list: the newest Helium (Hydrogen where Helium is not offered) and the newest stable Flash; no previews. */
    internal fun choose(names: List<String>) = Models(
        names.filter { lead.matches(it) }.maxByOrNull(::rank) ?: BUILT_IN.lead,
        names.filter { flash.matches(it) }.maxByOrNull(::version)?.takeIf { version(it) > version(BUILT_IN.flash) } ?: BUILT_IN.flash,
    )

    private suspend fun pick(key: String): Models = found?.takeIf { it.first == key }?.second ?: run {
        val models = try {
            choose(AppJson.parseToJsonElement(Net.text("$base?pageSize=1000", headers = mapOf("x-goog-api-key" to key))).jsonObject["models"]!!.jsonArray
                .map { it.jsonObject["name"]!!.jsonPrimitive.content.removePrefix("models/") })
        } catch (e: CancellationException) { throw e } catch (_: Exception) { BUILT_IN }
        if (found?.first != key) leadRests = 0L
        models.also { found = key to it }
    }

    /** How long the lead rests after an answer like this: a used-up day until Google's midnight, a full minute for a minute. */
    internal fun rest(code: Int, body: String, now: Long = System.currentTimeMillis()): Long = when {
        code == 429 && body.contains("PerDay", true) -> java.time.Instant.ofEpochMilli(now).atZone(java.time.ZoneId.of("America/Los_Angeles")).toLocalDate().plusDays(1)
            .atStartOfDay(java.time.ZoneId.of("America/Los_Angeles")).toInstant().toEpochMilli() - now
        code == 429 -> 60_000L
        code == 404 -> 12 * 3_600_000L
        code == 400 -> 30 * 60_000L
        else -> 2 * 60_000L
    }

    suspend fun translate(lines: List<String>, before: List<String>, title: String, style: String, target: TargetLang, key: String): List<String> {
        val tone = when (style) {
            "literary" -> "Style: literary, polished and expressive, still short enough to read as subtitles."
            "casual" -> "Style: everyday spoken language, the way people really talk."
            else -> "Style: natural and fluent, matching each speaker's register."
        }
        val fa = if (target.code == "fa") " Write standard Persian orthography with the zero-width non-joiner (می‌رود، کتاب‌ها) and Persian punctuation." else ""
        val system = "You are a professional subtitler for ${target.name} viewers. Translate each subtitle line into ${target.name}. $tone$fa " +
            "Keep every line separate and in order, keep line breaks inside a line only when needed, never merge, explain or censor. " +
            "Names stay recognisable. Reply with a JSON array of exactly ${lines.size} strings."
        val user = buildJsonObject {
            if (title.isNotEmpty()) put("film", title)
            putJsonArray("already_shown") { before.forEach { add(JsonPrimitive(it)) } }
            putJsonArray("translate") { lines.forEach { add(JsonPrimitive(it)) } }
        }.toString()
        val answer = ask(system, user, key) { putJsonObject("responseSchema") { put("type", "ARRAY"); putJsonObject("items") { put("type", "STRING") } }; put("responseMimeType", "application/json") }
        val out = runCatching { AppJson.parseToJsonElement(answer).jsonArray.map { it.jsonPrimitive.content } }.getOrElse { throw TranslationError("Gemini: unexpected reply") }
        if (out.size != lines.size) throw TranslationError("Gemini: incomplete reply")
        return out.map { GoogleTranslate.polish(it, target) }
    }

    suspend fun ask(system: String, user: String, key: String, config: kotlinx.serialization.json.JsonObjectBuilder.() -> Unit = {}): String {
        val models = pick(key)
        if (System.currentTimeMillis() >= leadRests) try { return send(models.lead, system, user, key, config) }
        catch (e: CancellationException) { throw e }
        catch (e: Exception) {
            val refused = e as? Refused
            leadRests = System.currentTimeMillis() + rest(refused?.code ?: 0, refused?.body ?: "")
            nava.player.core.Note.w("Nava", "translation: ${models.lead}: ${refused?.code ?: e.javaClass.simpleName}; ${models.flash} carries on")
        }
        return try { send(models.flash, system, user, key, config) } catch (r: Refused) {
            throw when (r.code) {
                429 -> TranslationError(Say("سهمیهٔ جمینای پر شده است", "Gemini's quota is used up for now"), true)
                400, 401, 403 -> TranslationError(Say("جمینای کلید را نپذیرفت", "Gemini didn't accept the key"))
                else -> TranslationError("Gemini: HTTP ${r.code}", true)
            }
        }
    }

    private class Refused(val code: Int, val body: String) : IOException("Gemini: HTTP $code")

    private suspend fun send(model: String, system: String, user: String, key: String, config: kotlinx.serialization.json.JsonObjectBuilder.() -> Unit): String = withContext(Dispatchers.IO) {
        val body = buildJsonObject {
            putJsonObject("systemInstruction") { putJsonArray("parts") { add(buildJsonObject { put("text", system) }) } }
            put("contents", buildJsonArray { add(buildJsonObject { put("role", "user"); putJsonArray("parts") { add(buildJsonObject { put("text", user) }) } }) })
            putJsonObject("generationConfig") {
                // Helium takes no temperature, and thinks at length unless told otherwise
                if (flash.matches(model)) put("temperature", 0.3) else putJsonObject("thinkingConfig") { put("thinkingLevel", "low") }
                config()
            }
        }.toString()
        val req = Request.Builder().url("$base/$model:generateContent").header("x-goog-api-key", key).post(body.toRequestBody("application/json".toMediaType())).build()
        Net.call(req).use { r ->
            val text = r.body.string()
            if (!r.isSuccessful) throw Refused(r.code, text)
            val parts = (AppJson.parseToJsonElement(text).jsonObject["candidates"] as? JsonArray)?.getOrNull(0)?.jsonObject?.get("content")?.jsonObject?.get("parts") as? JsonArray
            parts?.mapNotNull { p -> (p as JsonObject).takeIf { it["thought"]?.jsonPrimitive?.contentOrNull != "true" }?.get("text")?.jsonPrimitive?.contentOrNull }?.joinToString("")
                ?.ifBlank { null } ?: throw TranslationError(Say("پاسخ جمینای خالی بود", "Gemini's reply was empty"))
        }
    }
}
