package nava.player.live

/**
 * Chooses the quality for "Auto": from how fast the last segments came, how much is waiting, and how long ago the last change was.
 * It goes down at once and up only after a while, so a line that swings does not make the picture swing.
 */
class Pace(private val clock: () -> Long = System::currentTimeMillis, start: Long = 0) {
    private var quick = start.toDouble(); private var slow = start.toDouble(); private var weight = if (start > 0) 1.0 else 0.0
    private var changed = Long.MIN_VALUE / 2; private var fell = Long.MIN_VALUE / 2; private var tooMuch = Long.MAX_VALUE

    /** Bits per second the line can carry, seen from the careful side: the lower of a quick and a slow average. */
    val estimate: Long get() = if (weight <= 0) 0 else minOf(quick, slow).toLong()

    /** Another network: what the last one carried says nothing. [hint] is what the phone believes of the new one. */
    fun forget(hint: Long = 0) { quick = hint.toDouble(); slow = quick; weight = if (hint > 0) 1.0 else 0.0; tooMuch = Long.MAX_VALUE }

    fun came(bytes: Long, millis: Long) {
        if (bytes < 24_000) return
        val rate = bytes * 8000.0 / millis.coerceAtLeast(5)
        if (weight <= 0) { quick = rate; slow = rate } else { quick += (rate - quick) * 0.55; slow += (rate - slow) * 0.22 }
        weight++
    }

    /** Where to begin: a little under what the line carried the last time, or a modest quality when nothing is known. */
    fun first(all: List<Quality>, most: Int): Quality { val list = within(all, most); return if (estimate > 0) list.firstOrNull { it.bitrate <= estimate * 0.7 } ?: list.last() else list.firstOrNull { it.bitrate <= 2_200_000 } ?: list.last() }

    /** A phone's screen shows no more than it has: what is finer than [most] lines costs data and warmth and is not seen. */
    private fun within(all: List<Quality>, most: Int): List<Quality> { val fits = all.filter { it.height >= most }; return if (fits.size < 2) all else all.drop(all.indexOf(fits.last())) }

    /** [all] from the best to the poorest; [buffer] and [length] of a segment in seconds. */
    fun next(now: Quality, all: List<Quality>, most: Int, buffer: Double, length: Double, stalled: Boolean = false): Quality {
        val list = within(all, most); val time = clock(); val e = estimate.toDouble(); if (e <= 0) return now
        if (now !in list) return change(now, list.firstOrNull { it.bitrate <= e * 0.7 } ?: list.last(), time)
        if (stalled || now.bitrate > e * 0.92 && buffer < length * 2.2) return change(now, list.dropWhile { it != now }.drop(1).let { below -> below.firstOrNull { it.bitrate <= e * 0.75 } ?: below.lastOrNull() } ?: now, time)
        val rested = time - changed > 9000 && time - fell > 16_000
        if (rested && buffer >= minOf(length * 1.4, 7.0)) {
            // a quality that was too much a moment ago has to prove itself with more room
            val better = list.takeWhile { it != now }.firstOrNull { it.bitrate <= e * if (it.bitrate >= tooMuch && time - fell < 90_000) 0.55 else 0.74 }
            if (better != null) return change(now, better, time)
        }
        return now
    }

    /** The stream itself had to leave this quality. */
    fun fell(from: Quality) { val time = clock(); changed = time; fell = time; tooMuch = from.bitrate }

    private fun change(from: Quality, to: Quality, time: Long): Quality {
        if (to == from) return from
        if (to.bitrate < from.bitrate) { fell = time; tooMuch = from.bitrate }
        changed = time; return to
    }
}
