package nava.player.voice

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.TimeoutCancellationException
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withTimeout
import nava.player.core.Net
import nava.player.core.Say
import okhttp3.Request
import okhttp3.Response
import okhttp3.WebSocket
import okhttp3.WebSocketListener
import okio.ByteString
import java.io.ByteArrayOutputStream
import java.io.IOException
import java.security.MessageDigest
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import java.util.UUID
import kotlin.math.abs

/** Why there is no voice, in words for the viewer. */
class VoiceError(val say: Say) : IOException("voice service")

/**
 * Microsoft Edge's online "read aloud" voices, as in the Windows app: no key and no account. One connection carries one
 * line after another. The service is unofficial: a refusal is reported, never retried in a loop.
 */
object NeuralVoice {
    private const val TOKEN = "6A5AA1D4EAFF4E9FB37E23D68491D6F4"
    private const val VERSION = "143.0.3650.75"
    private const val ENDPOINT = "https://speech.platform.bing.com/consumer/speech/synthesize/readaloud/edge/v1"
    private val gate = Mutex()
    private var socket: WebSocket? = null
    private var skew = 0.0
    @Volatile private var turn: Turn? = null

    private class Turn { val audio = ByteArrayOutputStream(); val done = CompletableDeferred<ByteArray>() }

    /** MP3 (24 kHz, 48 kbit/s mono); its length in seconds is `size * 8 / 48000`. */
    suspend fun speak(text: String, voice: String): ByteArray = gate.withLock {
        for (attempt in 0..1) {
            val kept = socket != null
            try {
                val ws = socket ?: connect()
                val now = Turn().also { turn = it }
                val clean = text.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;").replace("\n", " ")
                ws.send("X-RequestId:${id()}\r\nContent-Type:application/ssml+xml\r\nX-Timestamp:${stamp()}Z\r\nPath:ssml\r\n\r\n<speak version='1.0' xmlns='http://www.w3.org/2001/10/synthesis' xml:lang='en-US'><voice name='$voice'><prosody pitch='+0Hz' rate='+8%' volume='+0%'>$clean</prosody></voice></speak>")
                return withTimeout(15_000) { now.done.await() }
            } catch (e: Exception) {
                drop()
                if (e is kotlinx.coroutines.CancellationException && e !is TimeoutCancellationException) throw e
                if (!kept || attempt > 0) throw e as? VoiceError ?: VoiceError(Say("سرویس صدا پاسخ نداد", "The voice service didn't answer"))
            }
        }
        throw IOException("voice")
    }

    fun drop() { socket?.cancel(); socket = null; turn = null }

    private suspend fun connect(): WebSocket {
        for (attempt in 0..1) {
            val open = CompletableDeferred<Unit>(); var status = 0; var date: String? = null
            val major = VERSION.substringBefore('.')
            val req = Request.Builder().url("$ENDPOINT?TrustedClientToken=$TOKEN&ConnectionId=${id()}&Sec-MS-GEC=${signature()}&Sec-MS-GEC-Version=1-$VERSION")
                .header("Origin", "chrome-extension://jdiccldimpdaibmpdkjnbmckianbfold")
                .header("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/$major.0.0.0 Safari/537.36 Edg/$major.0.0.0")
                .header("Pragma", "no-cache").header("Cache-Control", "no-cache").header("Cookie", "muid=${id().uppercase()};").build()
            val ws = Net.client.newWebSocket(req, object : WebSocketListener() {
                override fun onOpen(webSocket: WebSocket, response: Response) { open.complete(Unit) }
                override fun onMessage(webSocket: WebSocket, text: String) { if ("Path:turn.end" in text) turn?.let { it.done.complete(it.audio.toByteArray()) } }
                override fun onMessage(webSocket: WebSocket, bytes: ByteString) {
                    if (bytes.size < 2) return
                    val head = (bytes[0].toInt() and 0xFF shl 8) or (bytes[1].toInt() and 0xFF)
                    if (2 + head <= bytes.size) turn?.audio?.write(bytes.substring(2 + head).toByteArray())
                }
                override fun onFailure(webSocket: WebSocket, t: Throwable, response: Response?) { status = response?.code ?: 0; date = response?.header("Date"); open.completeExceptionally(IOException(t.message)); turn?.done?.completeExceptionally(IOException(t.message)) }
                override fun onClosed(webSocket: WebSocket, code: Int, reason: String) { if (socket === webSocket) socket = null; turn?.done?.completeExceptionally(IOException("closed")) }
            })
            try {
                withTimeout(12_000) { open.await() }
            } catch (e: Exception) {
                ws.cancel()
                // a wrong phone clock spoils the signature: the server's own time corrects it
                val server = date?.let { runCatching { SimpleDateFormat("EEE, dd MMM yyyy HH:mm:ss z", Locale.US).parse(it)!!.time }.getOrNull() }
                if (status == 403 && server != null && attempt == 0) { val s = (server - System.currentTimeMillis()) / 1000.0; if (abs(s - skew) > 60) { skew = s; continue } }
                throw VoiceError(if (status == 403) Say("سرویس صدای مایکروسافت درخواست را نپذیرفت", "Microsoft's voice service refused the request") else Say("به سرویس صدای مایکروسافت وصل نشد", "Couldn't connect to Microsoft's voice service"))
            }
            ws.send("X-Timestamp:${stamp()}\r\nContent-Type:application/json; charset=utf-8\r\nPath:speech.config\r\n\r\n{\"context\":{\"synthesis\":{\"audio\":{\"metadataoptions\":{\"sentenceBoundaryEnabled\":\"false\",\"wordBoundaryEnabled\":\"false\"},\"outputFormat\":\"audio-24khz-48kbitrate-mono-mp3\"}}}}")
            socket = ws
            return ws
        }
        throw IOException("voice")
    }

    private fun id() = UUID.randomUUID().toString().replace("-", "")
    private fun stamp() = SimpleDateFormat("EEE MMM dd yyyy HH:mm:ss 'GMT+0000 (Coordinated Universal Time)'", Locale.US).apply { timeZone = TimeZone.getTimeZone("UTC") }.format(Date())
    private fun signature(): String {
        var s = (System.currentTimeMillis() / 1000.0 + skew).toLong() + 11644473600L; s -= s % 300
        return MessageDigest.getInstance("SHA-256").digest("${s}0000000$TOKEN".encodeToByteArray()).joinToString("") { "%02X".format(it) }
    }
}
