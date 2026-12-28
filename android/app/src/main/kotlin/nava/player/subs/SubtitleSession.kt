package nava.player.subs

import android.content.Context
import android.util.Log
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateMapOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.distinctUntilChanged
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import kotlinx.serialization.builtins.MapSerializer
import kotlinx.serialization.builtins.serializer
import nava.player.core.AppJson
import nava.player.core.Fa
import nava.player.core.Languages
import nava.player.core.Secrets
import nava.player.core.Settings
import nava.player.core.TargetLang
import nava.player.core.Say
import java.io.File
import java.security.MessageDigest

/**
 * The subtitles of what is playing, drawn by Nava itself: the film's own lines, and under them their translation, made
 * ahead of the playhead and kept, so a film watched again needs no network.
 */
class SubtitleSession(private val context: Context, private val scope: CoroutineScope, private val settings: StateFlow<Settings>) {
    /** [Native]: mpv draws (pictures, styled ASS). [Cues]: the whole text is known. [Live]: line by line, as a stream gives it. */
    enum class Mode { None, Native, Cues, Live }

    var mode by mutableStateOf(Mode.None); private set
    var cues by mutableStateOf<List<Cue>>(emptyList()); private set
    val translated = mutableStateMapOf<Int, String>()
    var liveText by mutableStateOf(""); private set
    var liveTranslation by mutableStateOf(""); private set
    /** What the translation is doing, in the viewer's words; empty when there is nothing to say. */
    private var said by mutableStateOf<Say?>(null)
    val status: String get() = said?.text ?: ""
    var failed by mutableStateOf(false); private set
    /** The text is already in the language the viewer reads. */
    var needsNone by mutableStateOf(false); private set

    private var title = ""; private var language: String? = null; private var file: File? = null
    @Volatile private var playhead = 0
    private var work: Job? = null; private var live: Job? = null

    val target: TargetLang get() = Languages.target(settings.value)
    val translating: Boolean get() = settings.value.translate && !needsNone

    init {
        scope.launch {
            settings.map { listOf(it.translate, it.translateTo, it.engine, it.formalStyle, it.geminiKey) }.distinctUntilChanged().collect { if (mode == Mode.Cues) begin() else if (mode == Mode.Live) relive() }
        }
    }

    fun clear() { work?.cancel(); live?.cancel(); mode = Mode.None; cues = emptyList(); translated.clear(); liveText = ""; liveTranslation = ""; said = null; failed = false; needsNone = false }

    fun native() { clear(); mode = Mode.Native }

    fun live(language: String?) { clear(); this.language = language; needsNone = target.matches(language); mode = Mode.Live }

    fun load(list: List<Cue>, language: String?, title: String) {
        clear()
        this.language = language; this.title = title
        cues = list; mode = Mode.Cues
        begin()
    }

    private fun inTarget(): Boolean {
        if (target.matches(language)) return true
        val sample = cues.asSequence().drop(cues.size / 3).take(40).joinToString(" ") { it.text }
        val letters = sample.count { it.isLetter() }.coerceAtLeast(1)
        val persian = sample.count { it in "پچژگیک" }
        return when (target.code) {
            "fa" -> sample.count(Fa::isRtl) > letters * 0.6 && persian > letters * 0.04
            "ar" -> sample.count(Fa::isRtl) > letters * 0.6 && persian < letters * 0.01
            else -> false
        }
    }

    private fun begin() {
        work?.cancel(); translated.clear(); said = null; failed = false
        needsNone = inTarget()
        if (!settings.value.translate || needsNone || cues.isEmpty()) return
        val s = settings.value; val lang = target
        val name = sha(cues.joinToString("\n") { it.text } + "|" + lang.code + "|" + (if (s.engine == "gemini") "gemini-" + s.formalStyle else "google"))
        file = File(context.filesDir, "translations/$name.json")
        work = scope.launch { run(lang) }
    }

    private suspend fun run(lang: TargetLang) {
        val list = cues; val file = file ?: return
        withContext(Dispatchers.IO) { runCatching { AppJson.decodeFromString(MapSerializer(Int.serializer(), String.serializer()), file.readText()) }.getOrNull() }?.let { translated.putAll(it.filterKeys { k -> k in list.indices }) }
        var useGoogle = settings.value.engine != "gemini" || settings.value.geminiKey.isEmpty()
        val key = if (useGoogle) "" else Secrets.open(settings.value.geminiKey)
        var failures = 0; var first = true
        while (scope.isActive) {
            val batch = pick(list, if (first) 14 else 40)
            if (batch.isEmpty()) {
                said = if (translated.size >= list.size) Say("ترجمه آماده است", "Translation is ready") else Say("ترجمه جلوتر از فیلم است", "Translated ahead of the film")
                delay(700); continue
            }
            said = if (useGoogle) Say("ترجمه با گوگل…", "Translating with Google…") else Say("ترجمه با جمینای…", "Translating with Gemini…")
            try {
                val texts = batch.map { list[it].text }
                val out = if (useGoogle) GoogleTranslate.translate(texts, lang)
                else Gemini.translate(texts, (maxOf(0, batch.first() - 6) until batch.first()).map { list[it].text }, title, settings.value.formalStyle, lang, key)
                batch.forEachIndexed { i, at -> translated[at] = out[i] }
                failures = 0; first = false; failed = false
                save(file)
                if (useGoogle) delay(120)
            } catch (e: CancellationException) { throw e } catch (e: Exception) {
                nava.player.core.Note.w("Nava", "translation: ${e.message}")
                failures++
                if (!useGoogle) { useGoogle = true; said = ((e as? TranslationError)?.say ?: Say("جمینای جواب نداد", "Gemini didn't answer")) + Say("؛ گوگل ادامه می‌دهد", ", so Google carries on"); delay(1500); continue }
                failed = true
                said = if (e is TranslationError) e.say else Say("به سرویس ترجمه وصل نشد؛ دوباره امتحان می‌کنم", "Couldn't reach the translation service; trying again")
                delay((2000L * failures).coerceAtMost(20_000))
            }
        }
    }

    /** The untranslated lines nearest to the playhead, up to a quarter of an hour ahead. */
    private fun pick(list: List<Cue>, size: Int): List<Int> {
        val from = (playhead - 2).coerceIn(0, list.size); val out = ArrayList<Int>(size); var chars = 0
        for (i in from until minOf(list.size, from + 320)) {
            if (translated.containsKey(i)) { if (out.isNotEmpty()) break; continue }
            chars += list[i].text.length
            if (out.size >= size || chars > GoogleTranslate.MAX_CHARS) break
            out += i
        }
        return out
    }

    private suspend fun save(file: File) = withContext(Dispatchers.IO) {
        runCatching { file.parentFile?.mkdirs(); file.writeText(AppJson.encodeToString(MapSerializer(Int.serializer(), String.serializer()), translated.toMap())) }
    }

    fun follow(position: Double) { if (mode == Mode.Cues) playhead = SubtitleParser.lastStarted(cues, position).coerceAtLeast(0) }

    /** The reader has scrolled the transcript here: these lines come next. */
    fun lookAt(index: Int) { playhead = index }

    fun liveLine(raw: String) {
        if (mode != Mode.Live) return
        val text = SubtitleParser.clean(raw, false)
        if (text == liveText) return
        liveText = text; liveTranslation = ""
        relive()
    }

    private fun relive() {
        val text = liveText; live?.cancel()
        if (text.isEmpty() || !translating) { liveTranslation = ""; return }
        live = scope.launch { runCatching { GoogleTranslate.translate(listOf(text), target)[0] }.onSuccess { liveTranslation = it; failed = false }.onFailure { if (it !is CancellationException) failed = true } }
    }

    /** Both languages, as a file other players can read. */
    fun export(): String = SubtitleParser.toSrt(cues) { i -> listOfNotNull(cues[i].text, translated[i]).joinToString("\n") }

    private fun sha(s: String) = MessageDigest.getInstance("SHA-1").digest(s.encodeToByteArray()).take(12).joinToString("") { "%02x".format(it) }
}
