package nava.player.voice

import android.content.Context
import android.os.Bundle
import android.speech.tts.TextToSpeech
import android.speech.tts.UtteranceProgressListener
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.withTimeout
import java.io.File
import java.io.IOException
import java.util.Locale
import java.util.UUID
import java.util.concurrent.ConcurrentHashMap

/** The voice that lives in the phone itself: works without the internet, for the languages the phone has a voice for. */
class PhoneVoice(private val context: Context) {
    private var engine: TextToSpeech? = null
    private val waiting = ConcurrentHashMap<String, CompletableDeferred<Unit>>()

    /** False when the phone has no voice for this language. */
    suspend fun ready(language: String): Boolean {
        val tts = engine ?: run {
            val up = CompletableDeferred<Boolean>()
            val made = TextToSpeech(context) { up.complete(it == TextToSpeech.SUCCESS) }
            if (!runCatching { withTimeout(6_000) { up.await() } }.getOrDefault(false)) { made.shutdown(); return false }
            made.setOnUtteranceProgressListener(object : UtteranceProgressListener() {
                override fun onStart(id: String) {}
                override fun onDone(id: String) { waiting.remove(id)?.complete(Unit) }
                @Deprecated("Deprecated in Java") override fun onError(id: String) { waiting.remove(id)?.completeExceptionally(IOException("tts")) }
                override fun onError(id: String, code: Int) { waiting.remove(id)?.completeExceptionally(IOException("tts $code")) }
            })
            made.also { engine = it }
        }
        return tts.setLanguage(Locale.forLanguageTag(language)) >= TextToSpeech.LANG_AVAILABLE
    }

    suspend fun speak(text: String, to: File) {
        val tts = engine ?: throw IOException("tts"); val id = UUID.randomUUID().toString(); val done = CompletableDeferred<Unit>()
        waiting[id] = done
        try {
            if (tts.synthesizeToFile(text, Bundle(), to, id) != TextToSpeech.SUCCESS) throw IOException("tts")
            withTimeout(15_000) { done.await() }
        } finally { waiting.remove(id) }
    }

    fun drop() { engine?.shutdown(); engine = null }
}
