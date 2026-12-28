package nava.player.media

import kotlinx.serialization.Serializable
import nava.player.core.Fa
import nava.player.core.t

enum class Kind { Video, Audio, Channel, Stream }

/** One thing that can be played. */
@Serializable
data class MediaEntry(
    val uri: String,
    val name: String,
    val kind: Kind = Kind.Video,
    /** The file's folders and name, when the system gives them. */
    val path: String = "",
    val folder: String = "",
    val seconds: Double = 0.0,
    val size: Long = 0,
    val added: Long = 0,
    val width: Int = 0,
    val height: Int = 0,
    // music
    val artist: String = "",
    val album: String = "",
    val albumId: Long = 0,
    val track: Int = 0,
    // channels and links
    val logo: String = "",
    val agent: String = "",
    val referer: String = "",
) {
    val parsed: ParsedName? by lazy { if (kind == Kind.Video) MediaNameParser.parse(path.ifEmpty { name }) else null }

    /** «ویدیوی ۲۹ آذر» for VID_20261220_181500.mp4: nobody remembers a film by its number. */
    private val taken: java.time.LocalDate? by lazy { CAMERA.find(name)?.let { m -> runCatching { java.time.LocalDate.of(m.groupValues[1].toInt(), m.groupValues[2].toInt(), m.groupValues[3].toInt()) }.getOrNull() } }

    /** The film or show it belongs to, or the entry itself. */
    val groupKey: String get() = parsed?.takeIf { it.isSeries || it.year != null }?.key ?: "file:$uri"

    val title: String get() = when (kind) {
        Kind.Video -> taken?.let { t("ویدیوی ", "Video, ") + Fa.date(it) } ?: parsed?.title?.takeIf { it.length > 1 } ?: name.substringBeforeLast('.')
        else -> name
    }

    /** «فصل ۱، قسمت ۲» with the episode's own title when it has one. */
    val subtitle: String get() {
        val p = parsed
        return when {
            kind == Kind.Audio -> listOf(artist, album).filter { it.isNotBlank() }.joinToString(Fa.SEP)
            p?.isSeries == true -> episodeLabel(p) + (p.episodeTitle?.let { Fa.SEP + Fa.ltr(it) } ?: "")
            p?.year != null -> Fa.digits(p.year.toString())
            kind == Kind.Channel -> nava.player.tv.Groups.name(folder)
            else -> folder
        }
    }

    val quality: String? get() = when {
        maxOf(height, width * 9 / 16) >= 2000 -> "4K"
        maxOf(height, width * 9 / 16) >= 1400 -> "1440p"
        maxOf(height, width * 9 / 16) >= 1000 -> "1080p"
        maxOf(height, width * 9 / 16) >= 700 -> "720p"
        height > 0 -> "${height}p"
        else -> null
    }

    companion object {
        private val CAMERA = Regex("^(?:VID|MOV|PXL|IMG|MVIMG|Screen[ _]?[Rr]ecord(?:ing|er)?|VIDEO|WhatsApp Video)[-_ ]?(20\\d\\d)-?([01]\\d)-?([0-3]\\d)(?!\\d)")
        fun episodeLabel(p: ParsedName) = t("فصل ${Fa.num(p.season ?: 1)}، قسمت ${Fa.num(p.episode ?: 1)}", "Season ${p.season ?: 1}, episode ${p.episode ?: 1}")
    }
}

/** A film, a show with its episodes, or a plain video. */
data class Title(
    val key: String,
    val name: String,
    val year: Int?,
    val isSeries: Boolean,
    val recognised: Boolean,
    val items: List<MediaEntry>,
) {
    val added: Long = items.maxOf { it.added }
    val size: Long get() = items.sumOf { it.size }
    val cover: MediaEntry get() = items.first()
    val seasons: Map<Int, List<MediaEntry>> by lazy { items.groupBy { it.parsed?.season ?: 1 }.toSortedMap() }

    /** The episode numbers that are not here although a later one is. */
    fun missing(season: Int): List<Int> {
        val have = seasons[season]?.mapNotNull { it.parsed?.episode }?.toSet() ?: return emptyList()
        return (1..(have.maxOrNull() ?: 0)).filter { it !in have }.takeIf { it.size <= have.size + 6 } ?: emptyList()
    }
}

@Serializable
data class HistoryEntry(
    val entry: MediaEntry,
    val position: Double = 0.0,
    val seconds: Double = 0.0,
    val at: Long = 0,
    val finished: Boolean = false,
    /** A frame kept from the moment the viewer left. */
    val frame: String = "",
    val audio: Int = -1,
    val sub: Int = -1,
) {
    val progress: Float get() = if (seconds > 0) (position / seconds).toFloat().coerceIn(0f, 1f) else 0f
    val left: Double get() = (seconds - position).coerceAtLeast(0.0)
}

@Serializable
data class History(val items: List<HistoryEntry> = emptyList())

/** What an online catalogue knows about a title. */
@Serializable
data class TitleInfo(
    val key: String = "",
    /** The language the words are in, where the catalogue has more than one. */
    val lang: String = "",
    val name: String = "",
    val year: Int = 0,
    val rating: Double = 0.0,
    val genres: List<String> = emptyList(),
    val summary: String = "",
    val poster: String = "",
    val backdrop: String = "",
    val source: String = "",
    val at: Long = 0,
)

@Serializable
data class InfoCache(val items: Map<String, TitleInfo> = emptyMap())
