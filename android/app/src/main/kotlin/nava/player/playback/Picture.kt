package nava.player.playback

import kotlinx.serialization.Serializable
import nava.player.core.Say
import nava.player.core.t
import java.io.File
import java.util.Locale

/** What is done to a picture, each from 0 (nothing) to 1 (much). Warmth also goes below nought. */
@Serializable
data class Look(
    /** The edges of compression blocks are smoothed, noise and grain taken away. */
    val blocks: Float = 0f, val noise: Float = 0f,
    /** Fine and coarse detail given back at the size of the film, and sharpness at the size of the screen. */
    val detail: Float = 0f, val depth: Float = 0f, val sharp: Float = 0f,
    /** These look at the scene first: a flat one gets more contrast, only a dark one opens its shadows. The colour of skin is spared. */
    val contrast: Float = 0f, val shadows: Float = 0f, val colour: Float = 0f, val warmth: Float = 0f,
    /** Steps in skies and shadows: 0 leaves them, 2 smooths most. */
    val bands: Int = 0,
) {
    val cleans: Boolean get() = blocks + noise + detail + depth > 0
    val tones: Boolean get() = contrast + shadows + colour > 0 || warmth != 0f
    fun withoutTone() = copy(contrast = 0f, shadows = 0f, colour = 0f, warmth = 0f)
}

/** The film as it comes, and the place it is shown in. */
data class Source(val width: Int, val height: Int, val fps: Double, val live: Boolean, val hdr: Boolean, val screenWidth: Int, val screenHeight: Int) {
    val known: Boolean get() = height > 0 && screenHeight > 0
    /** The size of the picture on the screen. */
    val shown: Pair<Int, Int> get() { val k = minOf(screenWidth / width.toFloat().coerceAtLeast(1f), screenHeight / height.toFloat().coerceAtLeast(1f)); return (width * k).toInt() to (height * k).toInt() }
    val growth: Float get() = if (known) shown.second / height.toFloat() else 1f
}

/** The picture modes. Those with a [Look] run on any graphics chip and leave the frames on it; the networks need more (see [network]). */
enum class Enhance(val id: String, val network: List<String> = emptyList()) {
    Off("off"), Auto("auto"), Natural("natural"), Cinema("cinema"), Detail("detail"), Tv("tv"), Max("max", listOf("nava/Deblock.glsl", "artcnn/ArtCNN_C4F16.glsl", "cfl/CfL_Prediction.glsl")), Manual("manual"),
    Film("film"),
    Anime("anime", listOf("anime4k/Anime4K_Clamp_Highlights.glsl", "anime4k/Anime4K_Restore_CNN_M.glsl", "anime4k/Anime4K_Upscale_CNN_x2_M.glsl")),
    AnimeSoft("anime-soft", listOf("anime4k/Anime4K_Clamp_Highlights.glsl", "anime4k/Anime4K_Restore_CNN_Soft_M.glsl", "anime4k/Anime4K_Upscale_CNN_x2_M.glsl")),
    Lines("lines", listOf("artcnn/ArtCNN_C4F16.glsl"));

    val label: String get() = when (this) {
        Off -> t("خاموش", "Off")
        Auto -> t("خودکار", "Auto")
        Natural -> t("طبیعی", "Natural")
        Cinema -> t("سینمایی", "Cinematic")
        Detail -> t("جزئیات بیشتر", "More detail")
        Tv -> t("شبکه‌های تلویزیونی", "Live TV (IPTV)")
        Max -> t("بیشترین کیفیت", "Maximum quality")
        Manual -> t("تنظیم دستی", "Manual")
        Film -> t("احیای فیلم قدیمی", "Old film")
        Anime -> t("انیمه", "Anime")
        AnimeSoft -> t("انیمهٔ لطیف", "Anime, soft")
        Lines -> t("خطوط تمیز", "Clean lines")
    }
    val hint: String get() = when (this) {
        Off -> t("همان که در فایل هست", "As it is in the file")
        Auto -> t("با کیفیت فیلم، توان گوشی، دما و باتری هماهنگ می‌شود", "Follows the film's quality, the phone's power, its heat and battery")
        Natural -> t("کمی تمیزتر و واضح‌تر، بدون تغییر رنگ", "A little cleaner and clearer, colours untouched")
        Cinema -> t("کنتراست ملایم، سایه‌های بازتر و رنگ گرم؛ رنگ پوست طبیعی می‌ماند", "Gentle contrast, open shadows and warm colour. Skin stays natural")
        Detail -> t("بافت و لبه‌ها واضح‌تر، بدون هاله", "Clearer texture and edges, without halos")
        Tv -> t("بلوک‌ها و نویز پخش تلویزیونی را کم می‌کند", "Takes away the blocks and noise of broadcasts")
        Max -> t("برای فیلم‌های تا \u2066576p\u2069 شبکهٔ عصبی ArtCNN هم اجرا می‌شود؛ باتری بیشتری می‌برد", "For films up to 576p the ArtCNN neural network runs too. Uses more battery")
        Manual -> t("هر بخش را خودتان تنظیم کنید", "Set every part yourself")
        Film -> t("دانه و بلوک کمتر، چهره‌ها واضح‌تر", "Less grain and blocking, clearer faces")
        Anime -> t("Anime4K؛ خطوط را از نو می‌سازد", "Anime4K, which rebuilds the lines")
        AnimeSoft -> t("Anime4K برای نسخه‌های \u2066720p\u2069", "Anime4K for 720p releases")
        Lines -> t("ArtCNN؛ دقیق و وفادار به تصویر اصلی", "ArtCNN, precise and true to the source")
    }

    /** Only a drawn picture gains from these; they stand apart in the list. */
    val special: Boolean get() = ordinal >= Film.ordinal

    fun look(s: Source, own: Look): Look? = when (this) {
        Off, Anime, AnimeSoft, Lines -> null
        // the worse the film, the more there is to do. What fits the screen already is hardly touched
        Auto -> when {
            s.height > 1100 -> Look(sharp = if (s.growth > 1.02f) 0.5f else 0.3f)
            s.height > 800 -> Look(blocks = if (s.live) 0.7f else 0.4f, noise = if (s.live) 0.5f else 0.3f, detail = 0.35f, depth = 0.08f, sharp = 0.5f)
            s.height > 576 -> Look(blocks = if (s.live) 1f else 0.7f, noise = 0.5f, detail = 0.55f, depth = 0.12f, sharp = 0.7f, contrast = 0.04f, colour = 0.05f, bands = 1)
            else -> Look(blocks = 1f, noise = 0.7f, detail = 0.75f, depth = 0.18f, sharp = 0.8f, contrast = 0.05f, shadows = 0.05f, colour = 0.06f, bands = 1)
        }
        Natural -> Look(blocks = 0.6f, noise = 0.4f, detail = 0.4f, depth = 0.08f, sharp = 0.5f)
        Cinema -> Look(blocks = 0.5f, noise = 0.35f, detail = 0.45f, depth = 0.15f, sharp = 0.5f, contrast = 0.12f, shadows = 0.12f, colour = 0.12f, warmth = 0.35f, bands = 1)
        Detail -> Look(blocks = 0.8f, noise = 0.45f, detail = 1f, depth = 0.25f, sharp = 1f)
        Tv -> Look(blocks = 1f, noise = 0.8f, detail = 0.7f, depth = 0.2f, sharp = 0.8f, contrast = 0.06f, shadows = 0.08f, colour = 0.1f, bands = 1)
        Max -> Look(blocks = 1f, noise = 0.5f, detail = 1f, depth = 0.3f, sharp = 0.8f, bands = 2)
        Film -> Look(blocks = 1f, noise = 1f, detail = 1.1f, depth = 0.3f, sharp = 0.7f, contrast = 0.14f, shadows = 0.06f, bands = 1)
        Manual -> own
    }

    companion object {
        fun of(id: String?) = entries.firstOrNull { it.id == id } ?: Off
        /** Where [Manual] begins. */
        val OWN = Look(blocks = 0.6f, noise = 0.4f, detail = 0.6f, depth = 0.12f, sharp = 0.6f, bands = 1)
    }
}

/** How much of a mode the phone is asked for. */
object Load { const val NOTHING = 0; const val CLEAN = 1; const val SCREEN = 2; const val NETWORK = 3 }

/** What the engine is told: the shaders in their order and its own settings. */
class Plan(val shaders: List<String>, val options: Map<String, String>, /** The frames have to be copied out of the decoder. */ val copies: Boolean, val load: Int, val does: List<Say>, /** The lines of the film and of its picture on the screen. */ val size: Pair<Int, Int> = 0 to 0) {
    val key: String get() = shaders.joinToString("|") + options

    companion object {
        private val PLAIN = mapOf("deband" to "no")
        val NONE = Plan(emptyList(), PLAIN, false, Load.NOTHING, emptyList())

        /** Texture samples of one frame, the measure of what a load costs. */
        fun cost(load: Int, s: Source): Double {
            val film = s.width.toDouble() * s.height; val screen = s.shown.let { it.first.toDouble() * it.second }
            return when (load) { Load.NOTHING -> 0.0; Load.CLEAN -> 15 * film + 3 * screen; Load.SCREEN -> 15 * film + 20 * screen; else -> 330 * film + 20 * screen }
        }
        fun cleans(s: Source) = s.height <= 1100

        fun of(e: Enhance, own: Look, s: Source, most: Int, dir: File): Plan {
            if (e == Enhance.Off || most <= Load.NOTHING) return NONE
            if (e.special && e.network.isNotEmpty()) return if (most < Load.NETWORK) NONE else Plan(e.network.map { File(dir, it).path }, PLAIN, true, Load.NETWORK, listOf(Say("شبکهٔ عصبی", "neural network")))
            if (!s.known) return NONE
            var look = e.look(s, own) ?: return NONE
            // the values of an HDR film mean something else until the engine has brought them to the screen
            if (s.hdr) look = look.withoutTone()
            val net = e.network.isNotEmpty() && most >= Load.NETWORK && s.height <= 576
            val load = if (net) Load.NETWORK else minOf(most, Load.SCREEN)
            val shaders = ArrayList<String>(); val does = ArrayList<Say>()
            if (net) { e.network.forEach { shaders += File(dir, it).path }; does += Say("شبکهٔ عصبی ArtCNN", "ArtCNN neural network") }
            if (look.cleans && cleans(s)) {
                shaders += made(dir, "Clean", "BLOCKS" to if (net) 0f else look.blocks, "NOISE" to look.noise * 0.85f, "ALIKE" to 900f - 600f * look.noise, "DETAIL" to look.detail, "DEPTH" to look.depth)
                if (look.blocks + look.noise > 0) does += Say("حذف بلوک و نویز", "blocks and noise removed")
                if (look.detail + look.depth > 0) does += Say("بازگرداندن جزئیات", "detail restored")
            }
            if (load >= Load.SCREEN) {
                if (s.growth > 1.05f) { shaders += File(dir, "nava/Rise.glsl").path; does += Say("بزرگ‌نمایی لبه‌شناس", "edge-aware scaling") }
            }
            val sharp = if (load >= Load.SCREEN) look.sharp else 0f
            if (sharp > 0 || look.tones) {
                // a picture that grew a lot is soft over more than one pixel; the steps keep a turn of the phone from making a new shader each time
                val reach = if (s.growth > 3.2f) 1.75f else if (s.growth > 2.2f) 1.5f else if (s.growth > 1.4f) 1.2f else 1f
                shaders += made(dir, "Finish", "SHARP" to sharp, "REACH" to reach, "CONTRAST" to look.contrast, "SHADOWS" to look.shadows, "COLOUR" to look.colour, "WARMTH" to look.warmth)
                if (look.tones) does += Say("نور و رنگ متناسب با صحنه", "light and colour fitted to the scene")
            }
            val bands = if (load >= Load.SCREEN) look.bands else 0
            if (bands > 0) does += Say("صاف کردن پله‌های رنگ", "banding smoothed")
            val options = if (bands == 0) PLAIN else mapOf("deband" to "yes", "deband-iterations" to "$bands", "deband-threshold" to if (bands == 1) "40" else "56", "deband-range" to if (bands == 1) "16" else "20", "deband-grain" to if (bands == 1) "8" else "16")
            return Plan(shaders, options, net, load, does, s.height to s.shown.second)
        }

        /** The engine keeps what it read by the name of the file: every set of numbers is a file of its own. */
        private fun made(dir: File, name: String, vararg values: Pair<String, Float>): String {
            val text = values.map { (k, v) -> k to String.format(Locale.ROOT, "%.3f", v) }
            val f = File(dir, "made/" + name.lowercase() + "-" + Integer.toHexString(text.joinToString().hashCode()) + ".glsl")
            if (!f.exists()) {
                var s = File(dir, "nava/$name.glsl").readText()
                for ((k, v) in text) { val line = Regex("#define $k \\S+ //@"); check(line.containsMatchIn(s)) { k }; s = line.replace(s, "#define $k $v //@") }
                f.parentFile?.mkdirs(); val part = File(f.path + ".part"); part.writeText(s); part.renameTo(f)
            }
            return f.path
        }
    }
}
