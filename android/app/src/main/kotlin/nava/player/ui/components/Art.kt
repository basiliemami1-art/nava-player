package nava.player.ui.components

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.BoxScope
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.aspectRatio
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.collectAsState
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.rememberCoroutineScope
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawWithContent
import androidx.compose.ui.graphics.BlendMode
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.CompositingStrategy
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.lerp
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.core.net.toUri
import coil3.compose.AsyncImage
import coil3.request.ImageRequest
import coil3.request.allowHardware
import coil3.toBitmap
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import nava.player.R
import nava.player.core.Fa
import nava.player.media.Frame
import nava.player.media.HistoryEntry
import nava.player.media.Kind
import nava.player.media.MediaEntry
import nava.player.media.Palette
import nava.player.media.Title
import nava.player.media.TitleInfo
import nava.player.ui.LocalApp
import nava.player.ui.theme.Nava
import nava.player.ui.theme.Type
import java.io.File

/** What there is to show for an entry: its catalogue picture, the frame kept when the viewer left, or a frame out of the file. */
@Composable
fun artOf(e: MediaEntry, info: TitleInfo? = null, frame: String = "", wide: Boolean = true): Any? {
    val dir = LocalContext.current.filesDir; val kept = remember(frame) { if (frame.isEmpty()) null else File(dir, frame).takeIf { it.exists() } }
    return when {
        e.kind == Kind.Audio -> if (e.albumId > 0) "content://media/external/audio/albumart/${e.albumId}".toUri() else null
        e.logo.isNotEmpty() -> e.logo
        !wide && !info?.poster.isNullOrEmpty() -> info.poster
        kept != null -> kept
        wide && !info?.backdrop.isNullOrEmpty() -> info.backdrop
        e.uri.startsWith("http") -> null
        else -> Frame(e.uri, e.added)
    }
}

@Composable
fun rememberInfo(key: String): TitleInfo? { val all by LocalApp.current.graph.info.state.collectAsState(); return all.items[key]?.takeIf { it.name.isNotEmpty() } }

/** A picture that also tells the room its colours. */
@Composable
fun Picture(model: Any?, key: String, modifier: Modifier = Modifier, scale: ContentScale = ContentScale.Crop, alignment: Alignment = Alignment.Center, onLight: ((Palette.Light) -> Unit)? = null, label: String? = null, veiled: Boolean = false, onTone: ((Float) -> Unit)? = null, fallback: @Composable BoxScope.() -> Unit = {}) {
    val scope = rememberCoroutineScope(); var failed by remember(model) { mutableStateOf(model == null) }
    LaunchedEffect(key, model, onLight != null) { Palette.cached(key)?.let { onLight?.invoke(it) } }
    Box(modifier) {
        if (failed) fallback()
        if (model != null) {
            val context = LocalContext.current
            // a few pixels, stretched, hide a scene as well as any blur and cost nothing
            val request = remember(model, veiled) { ImageRequest.Builder(context).data(model).allowHardware(settled()).apply { if (veiled) size(14, 8) }.build() }
            AsyncImage(
                request, label, Modifier.fillMaxSize(), contentScale = scale, alignment = alignment, onError = { failed = true },
                onSuccess = { r -> if (onTone != null) scope.launch { withContext(Dispatchers.Default) { runCatching { Palette.tone(key, r.result.image.toBitmap()) }.getOrNull() }?.let(onTone) } else if (!veiled && (Palette.cached(key) == null || onLight != null)) scope.launch { withContext(Dispatchers.Default) { runCatching { Palette.of(key, r.result.image.toBitmap()) }.getOrNull() }?.let { onLight?.invoke(it) } } },
            )
        }
    }
}

/** Something without a picture still gets a face: its name, in its own light. */
@Composable
fun BoxScope.NamePlate(name: String, icon: Int) {
    val hue = ((name.hashCode() % 360) + 360) % 360; val c = Nava.c
    val a = lerp(Color.hsv(hue.toFloat(), 0.55f, 0.55f), c.accent2, 0.35f); val b = lerp(Color.hsv((hue + 46f) % 360, 0.6f, 0.28f), c.night, 0.35f)
    Box(Modifier.fillMaxSize().background(Brush.linearGradient(listOf(a, b))), Alignment.Center) { Ic(icon, Color(0xB3FFFFFF), 30.dp) }
}

/** Letters for something without a logo: cut into a pane of its own colour. */
@Composable
fun BoxScope.Monogram(name: String) {
    val c = Nava.c; val hue = 172f + (((name.trim().lowercase().hashCode() % 97) + 97) % 97)
    val a = Color.hsv(hue, 0.62f, if (c.light) 0.86f else 0.50f); val b = Color.hsv(hue + 24f, 0.70f, if (c.light) 0.66f else 0.24f)
    // «TV» and «HD» are in every second name and say nothing
    val letters = remember(name) { val w = name.trim().split(' ', '-').filter { it.isNotEmpty() && it.uppercase() !in setOf("TV", "HD", "CHANNEL", "شبکه", "شبکهٔ") }.ifEmpty { listOf(name.trim().ifEmpty { "?" }) }; if (Fa.isRtl(name)) w[0].take(1) else if (w.size > 1) "${w[0].first()}${w[1].first()}".uppercase() else w[0].take(2).uppercase() }
    Box(Modifier.matchParentSize().background(Brush.linearGradient(listOf(a, b))), Alignment.Center) { Txt(letters, Type.display, Color(0xE6FFFFFF), raw = true, lines = 1) }
}

/** What there is to know at a glance, kept apart by space. */
@Composable
fun Facts(modifier: Modifier, rating: Double, words: List<String>, quality: String? = null) = Row(modifier, Arrangement.spacedBy(14.dp), Alignment.CenterVertically) {
    val c = Nava.c
    if (rating > 0) Row(Modifier, Arrangement.spacedBy(4.dp), Alignment.CenterVertically) { Ic(R.drawable.ic_star, c.saffron, 16.dp); Txt(Fa.num(rating, 1), Type.item, c.saffron, lines = 1) }
    words.filter { it.isNotEmpty() }.forEach { Txt(it, Type.item, c.text.copy(alpha = 0.86f), lines = 1) }
    if (quality != null) Txt(Fa.ltr(quality), Type.tiny, c.text.copy(alpha = 0.86f), Modifier.border(1.dp, c.text.copy(alpha = 0.42f), RoundedCornerShape(5.dp)).padding(horizontal = 6.dp, vertical = 1.dp), 1)
}

/**
 * A poster. A film without catalogue art gets one made from its own frame: the picture above, its name set large in the light
 * of that picture below.
 */
@Composable
fun Poster(title: Title, modifier: Modifier = Modifier, watched: HistoryEntry? = null, small: Boolean = false) {
    val c = Nava.c; val app = LocalApp.current; val info = rememberInfo(title.key); val shape = RoundedCornerShape(c.radius)
    LaunchedEffect(title.key, nava.player.core.Lang.fa) { app.graph.metadata.want(title) }
    val real = !info?.poster.isNullOrEmpty()
    var light by remember(title.key) { mutableStateOf(Palette.cached(title.key)) }
    val ground = lerp(light?.a ?: c.accent2, Color(0xFF05070E), 0.76f)
    Box(modifier.aspectRatio(2f / 3f).clip(shape).background(if (real) c.raised else ground)) {
        if (real) Picture(info!!.poster, title.key, Modifier.fillMaxSize(), onLight = { light = it }) { NamePlate(title.name, R.drawable.ic_film) }
        else {
            Picture(artOf(title.cover), title.key, Modifier.fillMaxWidth().aspectRatio(0.80f), onLight = { light = it }) { NamePlate(title.name, if (title.isSeries) R.drawable.ic_series else R.drawable.ic_film) }
            Spacer(Modifier.fillMaxWidth().aspectRatio(0.80f).background(Brush.verticalGradient(0.50f to Color.Transparent, 1f to ground)))
            Column(Modifier.align(Alignment.BottomStart).fillMaxWidth().padding(horizontal = if (small) 9.dp else 11.dp, vertical = if (small) 9.dp else 12.dp)) {
                Txt(title.name, if (small) Type.label.copy(fontWeight = androidx.compose.ui.text.font.FontWeight.Black) else Type.title.copy(fontWeight = androidx.compose.ui.text.font.FontWeight.Black), Color.White, lines = 2, raw = true, modifier = Modifier.fillMaxWidth())
                val under = when { title.isSeries -> Fa.count(title.items.size, "قسمت", "episode"); title.year != null -> Fa.num(title.year); else -> Fa.duration(title.cover.seconds) }
                if (under.isNotEmpty()) Txt(under, Type.tiny, Color(0xC7FFFFFF), lines = 1, modifier = Modifier.fillMaxWidth())
            }
        }
        if (real && title.isSeries) Badge(Fa.count(title.items.size, "قسمت", "ep", "eps"), Modifier.align(Alignment.TopEnd).padding(7.dp))
        else title.cover.quality?.takeIf { it == "4K" }?.let { Badge(it, Modifier.align(Alignment.TopEnd).padding(7.dp)) }
        if (watched != null && watched.progress > 0.01f && !watched.finished) ProgressLine(watched.progress, Modifier.align(Alignment.BottomCenter).padding(horizontal = 8.dp, vertical = 5.dp), height = 3.dp)
    }
}

@Composable
fun Badge(text: String, modifier: Modifier = Modifier, icon: Int? = null) = Row(modifier.clip(RoundedCornerShape(7.dp)).background(Color(0xB3080B14)).padding(horizontal = 7.dp, vertical = 2.dp), verticalAlignment = Alignment.CenterVertically) {
    if (icon != null) { Ic(icon, Color.White, 11.dp); Spacer(Modifier.width(4.dp)) }; Txt(text, Type.tiny, Color.White, lines = 1)
}

/** A wide card: a frame, how far it was watched, and what it is. */
@Composable
fun FrameCard(e: MediaEntry, modifier: Modifier = Modifier, watched: HistoryEntry? = null, title: String = e.title, line: String = e.subtitle, badge: String? = null, onLong: (() -> Unit)? = null, onClick: () -> Unit) {
    val c = Nava.c; val shape = RoundedCornerShape(c.radius); val info = rememberInfo(e.groupKey)
    Column(modifier.press(onLong = onLong, onClick = onClick)) {
        Box(Modifier.fillMaxWidth().aspectRatio(16f / 9f).clip(shape).background(c.raised)) {
            Picture(artOf(e, info, watched?.frame ?: ""), if (watched?.frame.isNullOrEmpty()) e.uri else "w:" + e.uri, Modifier.fillMaxSize()) { NamePlate(title, if (e.kind == Kind.Stream) R.drawable.ic_link else R.drawable.ic_film) }
            Spacer(Modifier.fillMaxSize().background(Brush.verticalGradient(0.55f to Color.Transparent, 1f to Color(0xA6000000))))
            val time = badge ?: if (watched != null && !watched.finished && watched.seconds > 0) Fa.duration(watched.left) + nava.player.core.t(" مانده", " left") else if (e.seconds > 0) Fa.time(e.seconds) else ""
            if (time.isNotEmpty()) Badge(time, Modifier.align(Alignment.TopEnd).padding(8.dp))
            if (watched != null && watched.progress > 0) ProgressLine(if (watched.finished) 1f else watched.progress, Modifier.align(Alignment.BottomCenter).padding(10.dp))
        }
        Spacer(Modifier.height(8.dp))
        Txt(title, Type.item, lines = 1, raw = true, modifier = Modifier.fillMaxWidth())
        if (line.isNotEmpty()) Txt(line, Type.small, c.dim, lines = 1, modifier = Modifier.fillMaxWidth())
    }
}

fun coverKey(e: MediaEntry) = "album:${e.albumId}:${if (e.albumId == 0L) e.uri else ""}"

/** Square art for music. */
@Composable
fun Cover(e: MediaEntry, size: Dp?, modifier: Modifier = Modifier, radius: Dp = 12.dp, onLight: ((Palette.Light) -> Unit)? = null) {
    val shape = RoundedCornerShape(radius)
    Box((if (size != null) modifier.size(size) else modifier.aspectRatio(1f)).clip(shape).background(Nava.c.raised)) {
        Picture(artOf(e), coverKey(e), Modifier.fillMaxSize(), onLight = onLight) { NamePlate(e.album.ifEmpty { e.title }, R.drawable.ic_music) }
    }
}

/** Fades the lower end of a picture into whatever lies behind the page. */
fun Modifier.melt(from: Float = 0.5f): Modifier = graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }
    .drawWithContent { drawContent(); drawRect(Brush.verticalGradient(from to Color.Black, 1f to Color.Transparent), blendMode = BlendMode.DstIn) }

/**
 * Pictures normally go to the graphics chip from the background. While the app starts, that would hold up its very first frame, so
 * the first few wait and go with the page itself.
 */
private fun settled() = android.os.SystemClock.uptimeMillis() - android.os.Process.getStartUptimeMillis() > 2500

/** Beside the rail a picture has no edge: it comes out of the dark. */
@Composable
fun Modifier.meltStart(): Modifier {
    val fa = rtl; val brush = remember(fa) { val stops = arrayOf(0f to Color.Transparent, 0.05f to Color.Black.copy(alpha = 0.25f), 0.16f to Color.Black, 1f to Color.Black); if (fa) Brush.horizontalGradient(*stops.map { (1f - it.first) to it.second }.reversed().toTypedArray()) else Brush.horizontalGradient(*stops) }
    return graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }.drawWithContent { drawContent(); drawRect(brush, blendMode = BlendMode.DstIn) }
}

/** On a wide page the picture comes out of the dark beside the words and goes back into it at the other edge. */
@Composable
fun Modifier.meltSides(): Modifier {
    val stops = arrayOf(0f to Color.Transparent, 0.16f to Color.Black.copy(alpha = 0.16f), 0.58f to Color.Black, 0.92f to Color.Black, 1f to Color.Transparent)
    val brush = if (rtl) Brush.horizontalGradient(*stops.map { (1f - it.first) to it.second }.reversed().toTypedArray()) else Brush.horizontalGradient(*stops)
    return graphicsLayer { compositingStrategy = CompositingStrategy.Offscreen }.drawWithContent { drawContent(); drawRect(brush, blendMode = BlendMode.DstIn) }
}
