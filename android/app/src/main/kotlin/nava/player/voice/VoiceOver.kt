package nava.player.voice

import android.content.Context
import android.media.AudioAttributes
import android.media.MediaPlayer
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import nava.player.core.Settings
import nava.player.core.Say
import nava.player.subs.SubtitleParser
import nava.player.subs.SubtitleSession
import java.io.File

/** Reads the translated lines aloud over the film, which goes quiet while the voice speaks. */
class VoiceOver(
    private val context: Context, private val scope: CoroutineScope, private val subs: SubtitleSession, private val settings: () -> Settings,
    private val position: () -> Double, private val playing: () -> Boolean, private val duck: (Float) -> Unit,
) {
    var on by mutableStateOf(false); private set
    private var said by mutableStateOf<Say?>(null)
    val problem: String get() = said?.text ?: ""
    private var job: Job? = null
    private var player: MediaPlayer? = null
    private val phone = PhoneVoice(context)
    private val dir = File(context.cacheDir, "voice").apply { mkdirs() }

    fun toggle() = if (on) stop() else start()

    fun stop() { on = false; job?.cancel(); quiet(); NeuralVoice.drop(); phone.drop(); dir.listFiles()?.forEach { it.delete() } }

    private fun quiet() { runCatching { player?.release() }; player = null; duck(1f) }

    private fun start() {
        on = true; said = null
        job = scope.launch {
            val ready = HashMap<Int, File>(); var spoken = -1; var last = position(); var failures = 0; var own = false
            val maker = launch {
                while (isActive) {
                    val at = SubtitleParser.lastStarted(subs.cues, position()) + 1
                    val next = (maxOf(0, at - 1)..at + 4).firstOrNull { it in subs.cues.indices && it !in ready && line(it) != null }
                    if (next == null) { delay(250); continue }
                    try {
                        val f = File(dir, if (own) "$next.wav" else "$next.mp3")
                        if (own) phone.speak(line(next)!!, f)
                        else { val mp3 = NeuralVoice.speak(line(next)!!, subs.target.voices[if (settings().voiceMale) 1 else 0]); withContext(Dispatchers.IO) { f.writeBytes(mp3) }; said = null }
                        ready[next] = f; failures = 0
                    } catch (e: CancellationException) { throw e } catch (e: Exception) {
                        val why = (e as? VoiceError)?.say ?: Say("گویندهٔ آنلاین جواب نداد", "The online voice didn't answer")
                        // the online voice is a favour of its maker: when it says no, the phone's own voice takes over
                        if (!own && phone.ready(subs.target.code)) { own = true; said = Say("گویندهٔ خود گوشی می‌خواند.", "The phone's own voice is reading."); continue }
                        said = if (own) Say("گویندهٔ گوشی این خط را نخواند.", "The phone's voice couldn't read this line.") else why + Say("؛ گوشی هم گویندهٔ ${subs.target.fa} ندارد.", ", and the phone has no ${subs.target.name} voice.")
                        if (!own || ++failures > 3) { on = false; quiet(); return@launch }
                        delay(1500)
                    }
                }
            }
            while (isActive && on) {
                val now = position()
                if (kotlin.math.abs(now - last) > 2) { spoken = -1; quiet() }
                last = now
                val i = SubtitleParser.indexAt(subs.cues, now + 0.05)
                if (!playing()) { if (player?.isPlaying == true) player?.pause() } else {
                    player?.let { if (!it.isPlaying && it.currentPosition > 0 && it.currentPosition < it.duration - 60) it.start() }
                    if (i >= 0 && i != spoken && player == null) ready[i]?.let { spoken = i; say(it, i) }
                }
                delay(60)
            }
            maker.cancel()
        }
    }

    private fun line(i: Int): String? = (if (subs.needsNone) subs.cues[i].text else subs.translated[i])?.takeIf { s -> s.any { it.isLetter() } }

    private fun say(file: File, index: Int) {
        val slot = (subs.cues.getOrNull(index + 1)?.start ?: (subs.cues[index].end + 2)) - subs.cues[index].start
        runCatching {
            player = MediaPlayer().apply {
                setAudioAttributes(AudioAttributes.Builder().setUsage(AudioAttributes.USAGE_MEDIA).setContentType(AudioAttributes.CONTENT_TYPE_SPEECH).build())
                setDataSource(file.path); prepare(); val length = duration / 1000.0
                if (length > slot + 0.2) playbackParams = playbackParams.setSpeed((length / slot).toFloat().coerceIn(1f, 1.7f))
                setOnCompletionListener { quiet() }
                start()
            }
            duck(settings().voiceDuck)
        }.onFailure { quiet() }
    }
}
