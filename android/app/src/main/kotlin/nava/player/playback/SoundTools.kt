package nava.player.playback

import android.media.audiofx.DynamicsProcessing
import android.media.audiofx.Equalizer
import android.os.Build
import androidx.annotation.RequiresApi
import kotlin.math.abs
import kotlin.math.ln

/**
 * Dialogue, night mode and the equalizer, on Android's own audio engine: one [DynamicsProcessing] on the player's session
 * (the filters mpv has on Windows are not in its Android build). It ends in a limiter, so nothing here can clip.
 */
class SoundTools(private val session: Int) {
    companion object {
        val BANDS = floatArrayOf(31f, 62f, 125f, 250f, 500f, 1000f, 2000f, 4000f, 8000f, 16000f)
        val PRESETS: List<Pair<Pair<String, String>, List<Float>>> = listOf(
            ("تخت" to "Flat") to List(10) { 0f },
            ("باس" to "Bass") to listOf(6f, 5f, 4f, 2f, 0f, 0f, 0f, 0f, 0f, 0f),
            ("سینما" to "Cinema") to listOf(4f, 3f, 1f, 0f, -1f, 0f, 2f, 3f, 2f, 1f),
            ("گفتار" to "Voice") to listOf(-6f, -4f, -2f, 0f, 2f, 3f, 4f, 3f, 1f, 0f),
            ("پاپ" to "Pop") to listOf(-1f, 1f, 3f, 4f, 3f, 0f, -1f, -1f, 1f, 2f),
            ("راک" to "Rock") to listOf(5f, 4f, 2f, 0f, -1f, 0f, 2f, 3f, 4f, 4f),
            ("آرام" to "Soft") to listOf(2f, 1f, 0f, 0f, 1f, 0f, -1f, -2f, -3f, -4f),
        )
    }

    private var shaper: Shaper? = null
    private var simple: Equalizer? = null

    fun apply(equalizer: List<Float>, dialogue: String, loudness: String) {
        val on = equalizer.any { it != 0f } || dialogue != "off" || loudness != "off"
        if (!on) { release(); return }
        runCatching { if (Build.VERSION.SDK_INT >= 28) (shaper ?: Shaper(session).also { shaper = it }).shape(List(BANDS.size) { (equalizer.getOrNull(it) ?: 0f) + speech(BANDS[it], dialogue) }, loudness) else plain(equalizer) }
            .onFailure { nava.player.core.Note.w("Nava", "sound tools: ${it.message}"); release() }
    }

    /** What the dialogue filter adds at a frequency: less rumble, more of the band consonants live in. */
    private fun speech(freq: Float, mode: String): Float {
        if (mode == "off") return 0f
        val k = if (mode == "strong") 1.5f else 1f
        fun bell(centre: Float, octaves: Float, gain: Float): Float { val d = abs(ln(freq / centre) / ln(2f)) / octaves; return if (d >= 1) 0f else gain * (1 - d * d) }
        return k * (bell(50f, 2f, -6f) + bell(250f, 1.6f, -2f) + bell(2700f, 1.9f, 4f))
    }

    private fun plain(eq: List<Float>) {
        val e = simple ?: Equalizer(0, session).also { simple = it }
        val range = e.bandLevelRange
        for (b in 0 until e.numberOfBands) {
            val f = e.getCenterFreq(b.toShort()) / 1000f
            val near = BANDS.indices.minBy { abs(ln(BANDS[it] / f)) }
            e.setBandLevel(b.toShort(), ((eq.getOrNull(near) ?: 0f) * 100).toInt().coerceIn(range[0].toInt(), range[1].toInt()).toShort())
        }
        e.enabled = true
    }

    fun release() {
        if (Build.VERSION.SDK_INT >= 28) runCatching { shaper?.release() }; shaper = null
        runCatching { simple?.release() }; simple = null
    }
}

/** Apart from the rest, so that Android 8, which has no such thing, never loads it. */
@RequiresApi(28)
private class Shaper(session: Int) {
    private val count = SoundTools.BANDS.size
    private val d = DynamicsProcessing(0, session, DynamicsProcessing.Config.Builder(DynamicsProcessing.VARIANT_FAVOR_FREQUENCY_RESOLUTION, 2, true, count, true, 1, false, 0, true).build())

    fun shape(gains: List<Float>, loudness: String) {
        for (i in 0 until count) {
            val upper = if (i < count - 1) kotlin.math.sqrt(SoundTools.BANDS[i] * SoundTools.BANDS[i + 1]) else 20000f
            d.setPreEqBandAllChannelsTo(i, DynamicsProcessing.EqBand(true, upper, gains[i]))
        }
        d.setMbcBandAllChannelsTo(0, when (loudness) {
            "night" -> DynamicsProcessing.MbcBand(true, 20000f, 8f, 220f, 5f, -34f, 8f, -90f, 1f, 0f, 11f)
            "standard" -> DynamicsProcessing.MbcBand(true, 20000f, 15f, 300f, 2.6f, -28f, 8f, -90f, 1f, 0f, 6f)
            else -> DynamicsProcessing.MbcBand(false, 20000f, 10f, 200f, 1f, 0f, 0f, -90f, 1f, 0f, 0f)
        })
        d.setLimiterAllChannelsTo(DynamicsProcessing.Limiter(true, true, 0, 2f, 80f, 12f, -1.2f, 0f))
        d.enabled = true
    }

    fun release() = d.release()
}
