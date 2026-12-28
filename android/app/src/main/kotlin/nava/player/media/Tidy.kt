package nava.player.media

import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import java.io.File

/** What the app keeps for its own convenience has a limit: pictures of films, shapes of songs, frames of films that left the history. */
object Tidy {
    private const val MB = 1L shl 20

    /** Runs once, a while after the start, when nobody waits for the storage. */
    fun later(scope: CoroutineScope, cache: File, files: File, frames: () -> Set<String>) = scope.launch {
        delay(20_000); val kept = frames()
        kotlinx.coroutines.withContext(Dispatchers.IO) { runCatching {
            shrink(File(cache, "thumbs"), 256 * MB); shrink(File(cache, "waves"), 32 * MB); shrink(File(cache, "subs"), 8 * MB)
            val now = System.currentTimeMillis()
            // the first frame of a new film is written before the history names it
            File(files, "frames").listFiles()?.forEach { if ("frames/" + it.name !in kept && now - it.lastModified() > HOUR) it.delete() }
            // exported subtitles have long been handed over; channel lists nobody opened for two months are read again if they are needed
            cache.listFiles { f -> f.isFile && f.extension == "srt" }?.forEach { if (now - it.lastModified() > HOUR) it.delete() }
            File(files, "tv").listFiles()?.forEach { if (now - it.lastModified() > 60 * 24 * HOUR) it.delete() }
        } }
    }

    /** Takes the oldest files away until the folder is a fifth under its limit; a folder within it is left alone. */
    fun shrink(dir: File, limit: Long): Int {
        val all = dir.listFiles { f -> f.isFile } ?: return 0; var sum = all.sumOf { it.length() }; if (sum <= limit) return 0
        var gone = 0
        for (f in all.map { it to it.lastModified() }.sortedBy { it.second }.map { it.first }) { if (sum <= limit * 4 / 5) break; val size = f.length(); if (f.delete()) { sum -= size; gone++ } }
        return gone
    }

    private const val HOUR = 3600_000L
}
