package nava.player.playback

import android.content.ContentValues
import android.content.Context
import android.graphics.Bitmap
import android.media.MediaMetadataRetriever
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.provider.MediaStore
import java.io.File
import kotlin.math.abs

/** A picture taken from a film. [kept] is true when the gallery holds a copy of its own. */
class Snapshot(val file: File, val kept: Boolean) {
    companion object {
        /** The frame itself, in the film's own size. Null when the phone cannot read the file, or reads it in another shape than the engine. */
        fun fromFile(context: Context, uri: Uri, seconds: Double, aspect: Float): Bitmap? {
            val r = MediaMetadataRetriever()
            return try {
                r.setDataSource(context, uri)
                r.getFrameAtTime((seconds * 1e6).toLong(), MediaMetadataRetriever.OPTION_CLOSEST)?.takeIf { aspect <= 0f || abs(it.width.toFloat() / it.height / aspect - 1f) < 0.02f }
            } catch (_: Exception) { null } finally { runCatching { r.release() } }
        }

        fun save(context: Context, picture: Bitmap, title: String, seconds: Double): Snapshot {
            val s = seconds.toInt(); val time = "%02d-%02d-%02d".format(java.util.Locale.US, s / 3600, s / 60 % 60, s % 60)
            val name = title.replace(Regex("[\\\\/:*?\"<>|\\p{Cntrl}]"), " ").trim().take(80).ifEmpty { "Nava" } + " $time.jpg"
            val dir = File(context.cacheDir, "shots").apply { deleteRecursively(); mkdirs() }; val file = File(dir, name)
            file.outputStream().use { picture.compress(Bitmap.CompressFormat.JPEG, 95, it) }
            return Snapshot(file, keep(context, file))
        }

        // Older phones ask for a permission first: there the picture is only offered for sharing.
        private fun keep(context: Context, file: File): Boolean {
            if (Build.VERSION.SDK_INT < 29) return false
            val store = context.contentResolver; var row: Uri? = null
            return runCatching {
                row = store.insert(MediaStore.Images.Media.EXTERNAL_CONTENT_URI, ContentValues().apply {
                    put(MediaStore.Images.Media.DISPLAY_NAME, file.name); put(MediaStore.Images.Media.MIME_TYPE, "image/jpeg")
                    put(MediaStore.Images.Media.RELATIVE_PATH, Environment.DIRECTORY_PICTURES + "/Nava"); put(MediaStore.Images.Media.IS_PENDING, 1)
                })
                store.openOutputStream(row!!)!!.use { o -> file.inputStream().use { it.copyTo(o) } }
                store.update(row!!, ContentValues().apply { put(MediaStore.Images.Media.IS_PENDING, 0) }, null, null); true
            }.getOrElse { row?.let { r -> runCatching { store.delete(r, null, null) } }; false }
        }
    }
}
