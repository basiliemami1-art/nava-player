package nava.player.playback

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.os.BatteryManager
import android.os.Build
import android.os.PowerManager
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import nava.player.core.Note
import nava.player.core.Say

/**
 * Sees to it that the work on the picture never costs the film: what the graphics chip can carry, how hot the phone is, how much
 * battery is left, and whether frames are lost. It lowers the load at once and raises it only when the reason is gone.
 */
class Care(private val context: Context, private val scope: CoroutineScope, private val engine: () -> Mpv?, private val state: () -> PlayerState, private val changed: () -> Unit) {
    var gpu = Gpu.UNKNOWN; private set
    /** Why less is done than the mode would do; null when nothing holds it back. */
    var reason by mutableStateOf<Say?>(null); private set
    /** Frames that came too late since the film began, and all that were due. */
    @Volatile var lost = 0; private set
    @Volatile var due = 0.0; private set

    private val power = context.getSystemService(PowerManager::class.java); private var heat = 0; private var saving = false; private var low = false
    /** Loads that proved too heavy, by kind of film. Tried once more after a while: another app may have been the cause. */
    private class Limit(val load: Int, val until: Long, val times: Int)
    private val limits = HashMap<String, Limit>()
    private var watch: Job? = null; private var now: Source? = null; private var running = Load.NOTHING; private var restFrom = 0L; private var innocent = false
    private var listening = false

    /** The network did not even start on this chip: not tried again until the phone's software changes. */
    fun refused() { gpu = gpu.copy(signed = false); Gpu.refused(context) }

    /** The phone should not be asked for anything that is only pretty. */
    val tired: Boolean get() = saving || low || heat >= 2

    private fun kind(s: Source) = "${s.height / 180}:${if (s.fps > 40) 60 else 30}:${s.shown.second / 360}"

    /** The most that may be asked for with this film; [network] when the mode would like one. */
    fun most(s: Source, network: Boolean): Int {
        now = s; var most = if (network) Load.NETWORK else Load.SCREEN; var why: Say? = null
        fun cap(load: Int, say: Say) { if (load < most) { most = load; why = say } }
        if (network && !gpu.signed) cap(Load.SCREEN, Say("پردازندهٔ تصویر این گوشی شبکهٔ عصبی را درست اجرا نمی‌کند.", "This phone's graphics chip cannot run neural networks properly."))
        if (s.known) {
            val fps = s.fps.takeIf { it in 5.0..240.0 } ?: 30.0
            // no more than half of the time between two frames: the rest belongs to the decoder, the page and the clock of the chip
            var carries = most; while (carries > Load.CLEAN && Plan.cost(carries, s) * fps > gpu.speed * 0.5) carries--
            if (carries == Load.CLEAN && Plan.cost(Load.CLEAN, s) * fps > gpu.speed * 0.8) carries = Load.NOTHING
            cap(carries, Say("برای توان این گوشی سبک‌تر شد.", "Made lighter to suit the power of this phone."))
            limits[kind(s)]?.takeIf { it.until > System.nanoTime() }?.let { cap(it.load, Say("فریم‌ها عقب می‌ماندند؛ سبک‌تر شد.", "Frames were being lost, so it was made lighter.")) }
        }
        if (saving || low) cap(Load.CLEAN, Say("برای حفظ باتری سبک‌تر شد.", "Made lighter to save the battery."))
        if (heat >= 3) cap(Load.NOTHING, Say("گوشی داغ است؛ تا خنک شود متوقف شد.", "The phone is hot. Paused until it cools down."))
        else if (heat == 2) cap(Load.CLEAN, Say("گوشی گرم شده؛ سبک‌تر شد.", "The phone is warm, so it was made lighter."))
        else if (heat == 1) cap(Load.SCREEN, Say("گوشی کمی گرم شده؛ شبکهٔ عصبی متوقف شد.", "The phone is getting warm. The neural network is paused."))
        reason = why; return most
    }

    /** The engine was given a [load]; new shaders need a moment before their speed can be judged. */
    fun runs(load: Int) { running = load; restFrom = System.nanoTime() }

    fun begin() {
        lost = 0; due = 0.0; innocent = false; listen()
        scope.launch { if (gpu === Gpu.UNKNOWN) { gpu = Gpu.look(context); changed() } }
        watch?.cancel(); watch = scope.launch {
            var before = -1; var bad = 0; var lowered: Triple<Int, Double, Long>? = null; var turns = 0; var lastPlace = state().entry?.uri
            restFrom = System.nanoTime()
            while (isActive) {
                delay(2000); if (turns++ % 15 == 0) battery()
                val s = state(); val fps = s.fps.takeIf { it in 5.0..240.0 } ?: 25.0; val count = engine()?.int("frame-drop-count") ?: 0
                val calm = System.nanoTime() - restFrom > 4_000_000_000L
                if (s.paused || s.loading || s.buffering || !s.isVideo || !calm || before < 0 || count < before || s.entry?.uri != lastPlace) { before = count; bad = 0; lastPlace = s.entry?.uri; continue }
                val wanted = fps * s.speed.coerceAtMost(2.0) * 2; val missing = count - before; before = count; lost += missing; due += wanted; val share = missing / wanted
                // lowering it did not help: then something else is slow, and the picture gets its due again
                lowered?.let { (from, was, at) -> if (System.nanoTime() - at > 5_000_000_000L) { lowered = null; if (share > was * 0.6 && share > 0.04) { innocent = true; now?.let { limits.remove(kind(it)) }; Note.i("Nava.care", "not the picture: back to $from"); changed() } } }
                bad = if (share > 0.04) bad + 1 else 0
                if (running > Load.NOTHING && !innocent && s.speed <= 1.01 && (bad >= 2 || share > 0.2)) now?.let { k ->
                    val old = limits[kind(k)]; val times = (old?.times ?: 0) + 1; val to = running - 1; bad = 0
                    limits[kind(k)] = Limit(to, System.nanoTime() + if (times > 1) Long.MAX_VALUE / 4 else 240_000_000_000L, times)
                    Note.i("Nava.care", "%.0f%% of the frames lost: load %d to %d".format(java.util.Locale.ROOT, share * 100, running, to)); lowered = Triple(running, share, System.nanoTime()); changed()
                }
            }
        }
    }
    fun end() { watch?.cancel(); watch = null }

    private fun battery() {
        val b = context.getSystemService(BatteryManager::class.java) ?: return; val left = b.getIntProperty(BatteryManager.BATTERY_PROPERTY_CAPACITY); val is0 = left in 1..15 && !b.isCharging
        val save = power?.isPowerSaveMode == true
        if (is0 != low || save != saving) { low = is0; saving = save; changed() }
    }
    private fun listen() {
        if (listening) return; listening = true
        ContextCompat.registerReceiver(context, object : BroadcastReceiver() { override fun onReceive(c: Context, i: Intent) = battery() }, IntentFilter(PowerManager.ACTION_POWER_SAVE_MODE_CHANGED), ContextCompat.RECEIVER_NOT_EXPORTED)
        if (Build.VERSION.SDK_INT >= 29) runCatching { power?.addThermalStatusListener(ContextCompat.getMainExecutor(context)) { h -> if (h != heat) { heat = h; Note.i("Nava.care", "heat $h"); changed() } } }
    }
}
