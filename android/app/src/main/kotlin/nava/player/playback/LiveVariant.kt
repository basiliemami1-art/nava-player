package nava.player.playback

data class LiveVariant(val id: Int, val width: Int, val height: Int, val bitrate: Int)

val liveQualityOrder = compareByDescending<LiveVariant> { it.width.toLong() * it.height }
    .thenByDescending { it.bitrate }.thenBy { it.id }
