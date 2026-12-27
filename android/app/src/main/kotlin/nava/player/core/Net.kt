package nava.player.core

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import okhttp3.Call
import okhttp3.Callback
import okhttp3.OkHttpClient
import okhttp3.Request
import okhttp3.Response
import java.io.File
import java.io.IOException
import java.util.concurrent.TimeUnit
import kotlin.coroutines.resume
import kotlin.coroutines.resumeWithException

object Net {
    /** Names the app and nothing about the viewer. */
    const val AGENT = "NavaPlayer-Android/1.0"

    val client: OkHttpClient by lazy {
        OkHttpClient.Builder().connectTimeout(12, TimeUnit.SECONDS).readTimeout(30, TimeUnit.SECONDS).followRedirects(true).build()
    }

    suspend fun call(request: Request): Response = suspendCancellableCoroutine { cont ->
        val call = client.newCall(request)
        cont.invokeOnCancellation { call.cancel() }
        call.enqueue(object : Callback {
            override fun onFailure(call: Call, e: IOException) { if (cont.isActive) cont.resumeWithException(e) }
            override fun onResponse(call: Call, response: Response) { if (cont.isActive) cont.resume(response) else response.close() }
        })
    }

    suspend fun text(url: String, agent: String = AGENT, headers: Map<String, String> = emptyMap()): String {
        val req = Request.Builder().url(url).header("User-Agent", agent).apply { headers.forEach { (k, v) -> header(k, v) } }.build()
        return withContext(Dispatchers.IO) {
            call(req).use { r -> if (!r.isSuccessful) throw HttpError(r.code) else r.body.string() }
        }
    }

    suspend fun bytes(url: String, agent: String = AGENT): ByteArray = withContext(Dispatchers.IO) {
        call(Request.Builder().url(url).header("User-Agent", agent).build()).use { r -> if (!r.isSuccessful) throw HttpError(r.code) else r.body.bytes() }
    }

    /**
     * The certificate authorities this phone trusts, as one PEM file: libmpv brings its own TLS and cannot read
     * Android's store.
     */
    fun trustFile(dir: File): File {
        val file = File(dir, "trust.pem")
        if (file.exists() && System.currentTimeMillis() - file.lastModified() < TimeUnit.DAYS.toMillis(14)) return file
        val store = java.security.KeyStore.getInstance("AndroidCAStore").apply { load(null) }
        val temp = File(dir, "trust.tmp")
        temp.bufferedWriter().use { w ->
            for (alias in store.aliases()) {
                val cert = store.getCertificate(alias) ?: continue
                w.write("-----BEGIN CERTIFICATE-----\n")
                w.write(android.util.Base64.encodeToString(cert.encoded, android.util.Base64.DEFAULT))
                w.write("-----END CERTIFICATE-----\n")
            }
        }
        temp.renameTo(file)
        return file
    }
}

class HttpError(val code: Int) : IOException("HTTP $code")
