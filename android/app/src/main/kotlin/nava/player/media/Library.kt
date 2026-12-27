package nava.player.media

import android.Manifest
import android.content.ContentResolver
import android.content.ContentUris
import android.content.Context
import android.content.pm.PackageManager
import android.database.ContentObserver
import android.net.Uri
import android.os.Build
import android.os.Environment
import android.os.Handler
import android.os.Looper
import android.provider.DocumentsContract
import android.provider.MediaStore
import android.provider.OpenableColumns
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.delay
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File

/** The phone's own films and music, read from Android's media index and grouped by what their names say. */
class Library(private val context: Context, private val scope: CoroutineScope) {
    data class Content(
        val loaded: Boolean = false,
        val videos: List<MediaEntry> = emptyList(),
        val songs: List<MediaEntry> = emptyList(),
        val titles: List<Title> = emptyList(),
    )

    private val _content = MutableStateFlow(Content())
    val content: StateFlow<Content> = _content
    private var job: Job? = null
    private var watching = false

    val permissions: Array<String>
        get() = when {
            Build.VERSION.SDK_INT >= 34 -> arrayOf(Manifest.permission.READ_MEDIA_VIDEO, Manifest.permission.READ_MEDIA_AUDIO, Manifest.permission.READ_MEDIA_VISUAL_USER_SELECTED)
            Build.VERSION.SDK_INT >= 33 -> arrayOf(Manifest.permission.READ_MEDIA_VIDEO, Manifest.permission.READ_MEDIA_AUDIO)
            else -> arrayOf(Manifest.permission.READ_EXTERNAL_STORAGE)
        }

    private fun has(p: String) = ContextCompat.checkSelfPermission(context, p) == PackageManager.PERMISSION_GRANTED
    val canReadVideo: Boolean get() = if (Build.VERSION.SDK_INT >= 33) has(Manifest.permission.READ_MEDIA_VIDEO) || (Build.VERSION.SDK_INT >= 34 && has(Manifest.permission.READ_MEDIA_VISUAL_USER_SELECTED)) else has(Manifest.permission.READ_EXTERNAL_STORAGE)
    val canReadAudio: Boolean get() = if (Build.VERSION.SDK_INT >= 33) has(Manifest.permission.READ_MEDIA_AUDIO) else has(Manifest.permission.READ_EXTERNAL_STORAGE)

    /** Subtitle files beside a film are visible only with access to all files. */
    val canReadAll: Boolean get() = if (Build.VERSION.SDK_INT >= 30) Environment.isExternalStorageManager() else canReadVideo

    fun refresh() {
        watch()
        job?.cancel()
        job = scope.launch(Dispatchers.IO) {
            val videos = if (canReadVideo) query(true) else emptyList()
            val songs = if (canReadAudio) query(false) else emptyList()
            _content.value = Content(true, videos, songs, group(videos))
        }
    }

    private fun watch() {
        if (watching || !canReadVideo) return
        watching = true
        val observer = object : ContentObserver(Handler(Looper.getMainLooper())) {
            private var soon: Job? = null
            override fun onChange(selfChange: Boolean) { soon?.cancel(); soon = scope.launch { delay(1500); refresh() } }
        }
        context.contentResolver.registerContentObserver(MediaStore.Video.Media.EXTERNAL_CONTENT_URI, true, observer)
        context.contentResolver.registerContentObserver(MediaStore.Audio.Media.EXTERNAL_CONTENT_URI, true, observer)
    }

    private fun query(video: Boolean): List<MediaEntry> {
        val base = if (video) MediaStore.Video.Media.EXTERNAL_CONTENT_URI else MediaStore.Audio.Media.EXTERNAL_CONTENT_URI
        val columns = mutableListOf(
            MediaStore.MediaColumns._ID, MediaStore.MediaColumns.DISPLAY_NAME, MediaStore.MediaColumns.SIZE, MediaStore.MediaColumns.DATE_ADDED,
            MediaStore.MediaColumns.DATA, "duration",
        )
        if (video) columns += listOf(MediaStore.MediaColumns.WIDTH, MediaStore.MediaColumns.HEIGHT)
        else columns += listOf(MediaStore.Audio.Media.TITLE, MediaStore.Audio.Media.ARTIST, MediaStore.Audio.Media.ALBUM, MediaStore.Audio.Media.ALBUM_ID, MediaStore.Audio.Media.TRACK)
        val where = if (video) null else "${MediaStore.Audio.Media.IS_MUSIC} != 0"
        val out = ArrayList<MediaEntry>()
        runCatching {
            context.contentResolver.query(base, columns.toTypedArray(), where, null, "${MediaStore.MediaColumns.DATE_ADDED} DESC")?.use { c ->
                fun s(n: String) = c.getColumnIndex(n).let { if (it < 0) "" else c.getString(it) ?: "" }
                fun l(n: String) = c.getColumnIndex(n).let { if (it < 0) 0L else c.getLong(it) }
                while (c.moveToNext()) {
                    val path = s(MediaStore.MediaColumns.DATA)
                    val name = s(MediaStore.MediaColumns.DISPLAY_NAME).ifEmpty { path.substringAfterLast('/') }
                    val uri = ContentUris.withAppendedId(base, l(MediaStore.MediaColumns._ID)).toString()
                    val seconds = l("duration") / 1000.0
                    val folder = path.substringBeforeLast('/', "").substringAfterLast('/')
                    out += if (video) MediaEntry(uri, name, Kind.Video, path, folder, seconds, l(MediaStore.MediaColumns.SIZE), l(MediaStore.MediaColumns.DATE_ADDED), l(MediaStore.MediaColumns.WIDTH).toInt(), l(MediaStore.MediaColumns.HEIGHT).toInt())
                    else MediaEntry(
                        uri, s(MediaStore.Audio.Media.TITLE).ifEmpty { name }, Kind.Audio, path, folder, seconds, l(MediaStore.MediaColumns.SIZE), l(MediaStore.MediaColumns.DATE_ADDED),
                        artist = s(MediaStore.Audio.Media.ARTIST).takeIf { it != "<unknown>" } ?: "", album = s(MediaStore.Audio.Media.ALBUM), albumId = l(MediaStore.Audio.Media.ALBUM_ID), track = l(MediaStore.Audio.Media.TRACK).toInt(),
                    )
                }
            }
        }
        return out
    }

    companion object {
        fun group(videos: List<MediaEntry>): List<Title> = videos.groupBy { it.groupKey }.map { (key, list) ->
            val p = list.first().parsed
            val known = p != null && (p.isSeries || p.year != null)
            Title(
                key, list.first().title, p?.year, p?.isSeries == true, known,
                if (p?.isSeries == true) list.sortedWith(compareBy({ it.parsed?.season ?: 1 }, { it.parsed?.episode ?: 0 }, { it.name })) else list,
            )
        }.sortedByDescending { it.added }

        private val VIDEO = setOf("mkv", "mp4", "avi", "mov", "webm", "m4v", "ts", "m2ts", "mts", "flv", "wmv", "mpg", "mpeg", "3gp", "vob", "ogv", "rmvb", "asf")
        private val AUDIO = setOf("mp3", "flac", "m4a", "aac", "ogg", "opus", "wav", "wma", "aiff", "alac", "ape", "mka")
        val SUBTITLE = setOf("srt", "ass", "ssa", "vtt")
        fun kindOf(name: String): Kind? = when (name.substringBefore('?').substringAfterLast('.', "").lowercase()) { in VIDEO -> Kind.Video; in AUDIO -> Kind.Audio; else -> null }
    }

    /** A document the viewer picked, or another app handed over. */
    suspend fun describe(uri: Uri): MediaEntry = withContext(Dispatchers.IO) {
        var name = uri.lastPathSegment?.substringAfterLast('/') ?: uri.toString(); var size = 0L
        if (uri.scheme == ContentResolver.SCHEME_CONTENT) runCatching {
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use { c ->
                if (c.moveToFirst()) { c.getString(0)?.let { name = it }; size = c.getLong(1) }
            }
            if (Build.VERSION.SDK_INT >= 19) context.contentResolver.takePersistableUriPermission(uri, android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION)
        }
        val type = context.contentResolver.getType(uri) ?: ""
        val kind = kindOf(name) ?: if (type.startsWith("audio")) Kind.Audio else Kind.Video
        MediaEntry(uri.toString(), if (kind == Kind.Audio) name.substringBeforeLast('.') else name, kind, name, size = size)
    }

    /** The playable files of a folder the viewer picked, in order. */
    suspend fun folder(tree: Uri): List<MediaEntry> = withContext(Dispatchers.IO) {
        runCatching { context.contentResolver.takePersistableUriPermission(tree, android.content.Intent.FLAG_GRANT_READ_URI_PERMISSION) }
        val out = ArrayList<MediaEntry>()
        fun walk(id: String, trail: String, depth: Int) {
            val children = DocumentsContract.buildChildDocumentsUriUsingTree(tree, id)
            context.contentResolver.query(children, arrayOf(DocumentsContract.Document.COLUMN_DOCUMENT_ID, DocumentsContract.Document.COLUMN_DISPLAY_NAME, DocumentsContract.Document.COLUMN_MIME_TYPE, DocumentsContract.Document.COLUMN_SIZE), null, null, null)?.use { c ->
                while (c.moveToNext()) {
                    val name = c.getString(1) ?: continue
                    if (c.getString(2) == DocumentsContract.Document.MIME_TYPE_DIR) { if (depth < 3) walk(c.getString(0), "$trail/$name", depth + 1); continue }
                    val kind = kindOf(name) ?: continue
                    out += MediaEntry(DocumentsContract.buildDocumentUriUsingTree(tree, c.getString(0)).toString(), name, kind, "$trail/$name", trail.substringAfterLast('/'), size = c.getLong(3))
                }
            }
        }
        runCatching { val root = DocumentsContract.getTreeDocumentId(tree); walk(root, root.substringAfterLast(':'), 0) }
        out.sortedWith(compareBy(NaturalOrder) { it.path })
    }

    /** Subtitle files that belong to a film: beside it, or in a "Subs" folder. */
    fun sidecars(entry: MediaEntry): List<File> {
        if (entry.path.isEmpty() || !entry.path.startsWith("/")) return emptyList()
        val film = File(entry.path); val stem = film.nameWithoutExtension.lowercase()
        val dirs = listOfNotNull(film.parentFile) + listOf("Subs", "subs", "Subtitles", "زیرنویس").map { File(film.parentFile, it) }
        val files = dirs.flatMap { d -> d.listFiles { f -> f.extension.lowercase() in SUBTITLE }?.toList() ?: emptyList() }
        val mine = entry.parsed
        return files.filter { f ->
            val n = f.nameWithoutExtension.lowercase()
            n.startsWith(stem) || stem.startsWith(n) || (mine?.isSeries == true && MediaNameParser.parse(f.name)?.let { it.season == mine.season && it.episode == mine.episode } == true)
        }.sortedByDescending { it.nameWithoutExtension.lowercase().startsWith(stem) }.distinct()
    }
}

/** "Episode 2" before "Episode 10". */
object NaturalOrder : Comparator<String> {
    override fun compare(a: String, b: String): Int {
        var i = 0; var j = 0
        while (i < a.length && j < b.length) {
            if (a[i].isDigit() && b[j].isDigit()) {
                val si = i; val sj = j
                while (i < a.length && a[i].isDigit()) i++
                while (j < b.length && b[j].isDigit()) j++
                val x = a.substring(si, i).trimStart('0'); val y = b.substring(sj, j).trimStart('0')
                if (x.length != y.length) return x.length - y.length
                val c = x.compareTo(y); if (c != 0) return c
            } else {
                val c = a[i].lowercaseChar().compareTo(b[j].lowercaseChar()); if (c != 0) return c
                i++; j++
            }
        }
        return (a.length - i) - (b.length - j)
    }
}
