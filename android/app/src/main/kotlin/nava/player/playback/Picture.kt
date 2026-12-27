package nava.player.playback

import nava.player.core.t
import java.io.File

/** The picture tools: the same shaders as on Windows, in chains a phone can carry. */
enum class Enhance(val id: String, val files: List<String>) {
    Off("off", emptyList()),
    Film("film", listOf("nava/Deblock.glsl", "nava/FilmRestore.glsl")),
    Detail("detail", listOf("nava/MobileDetail.glsl", "cfl/CfL_Prediction.glsl")),
    Anime("anime", listOf("anime4k/Anime4K_Clamp_Highlights.glsl", "anime4k/Anime4K_Restore_CNN_M.glsl", "anime4k/Anime4K_Upscale_CNN_x2_M.glsl")),
    AnimeSoft("anime-soft", listOf("anime4k/Anime4K_Clamp_Highlights.glsl", "anime4k/Anime4K_Restore_CNN_Soft_M.glsl", "anime4k/Anime4K_Upscale_CNN_x2_M.glsl")),
    Lines("lines", listOf("artcnn/ArtCNN_C4F16.glsl"));

    val label: String get() = when (this) {
        Off -> t("خاموش", "Off")
        Film -> t("احیای فیلم قدیمی", "Old film")
        Detail -> t("جزئیات بیشتر", "More detail")
        Anime -> t("انیمه", "Anime")
        AnimeSoft -> t("انیمهٔ لطیف", "Anime, soft")
        Lines -> t("خطوط تمیز", "Clean lines")
    }
    val hint: String get() = when (this) {
        Off -> t("همان که در فایل هست", "As it is in the file")
        Film -> t("دانه و بلوک کمتر، چهره‌ها واضح‌تر", "Less grain and blocking, clearer faces")
        Detail -> t("بزرگ‌نمایی با حفظ لبه‌ها و کنترل هاله", "Edge-aware scaling with halo control")
        Anime -> t("Anime4K؛ خطوط را از نو می‌سازد", "Anime4K, which rebuilds the lines")
        AnimeSoft -> t("Anime4K برای نسخه‌های \u2066720p\u2069", "Anime4K for 720p releases")
        Lines -> t("ArtCNN؛ دقیق و وفادار به تصویر اصلی", "ArtCNN, precise and true to the source")
    }

    fun chain(dir: File): String = files.joinToString(":") { File(dir, it).path }

    companion object { fun of(id: String?) = entries.firstOrNull { it.id == id } ?: Off }
}
