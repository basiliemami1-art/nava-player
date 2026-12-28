package nava.player.core

import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import androidx.datastore.core.CorruptionException
import androidx.datastore.core.DataStoreFactory
import androidx.datastore.core.Serializer
import androidx.datastore.core.handlers.ReplaceFileCorruptionHandler
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.flow.first
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.serialization.KSerializer
import kotlinx.serialization.Serializable
import kotlinx.serialization.SerializationException
import kotlinx.serialization.json.Json
import java.io.File
import java.io.InputStream
import java.io.OutputStream
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

@Serializable
data class Settings(
    val welcomed: Boolean = false,
    val language: String = "",
    val skin: String = "nava",
    // subtitles
    val translate: Boolean = false,
    val translateTo: String = "",
    val engine: String = "google",
    val geminiKey: String = "",
    val formalStyle: String = "natural",
    val subScale: Float = 1f,
    val subBackground: Float = 0.45f,
    val subColor: Long = 0xFFFFFFFF,
    val subBottom: Float = 0.06f,
    val showOriginal: Boolean = true,
    val openSubtitles: Boolean = true,
    // voice-over
    val voiceMale: Boolean = false,
    val voiceDuck: Float = 0.25f,
    // playback
    val hardware: Boolean = true,
    val background: Boolean = true,
    val autoPip: Boolean = true,
    val autoNext: Boolean = true,
    val resume: Boolean = true,
    val seekStep: Int = 10,
    val gestures: Boolean = true,
    val holdSpeed: Float = 2f,
    val haptics: Boolean = true,
    val ambient: Boolean = true,
    // picture and sound
    val enhance: String = "off",
    val enhanceShows: Map<String, String> = emptyMap(),
    /** The viewer's own mode. */
    val look: nava.player.playback.Look = nava.player.playback.Enhance.OWN,
    val dialogue: String = "off",
    val loudness: String = "off",
    val equalizer: List<Float> = emptyList(),
    // library
    val metadata: Boolean = false,
    val tmdbKey: String = "",
    val libraryView: String = "posters",
    val librarySort: String = "recent",
    /** Posters side by side on an upright phone. */
    val columns: Int = 3,
    val searches: List<String> = emptyList(),
    // television
    val tvSources: List<TvSource> = emptyList(),
    val tvSource: String = "",
    /** What 1.1.0 knew: automatic or highest. Read once, when [quality] is still empty. */
    val highestLiveQuality: Boolean = false,
    /** The wish for every station: "auto", "high" or a quality such as "720"; and what was chosen for single ones. */
    val quality: String = "",
    val qualityOf: Map<String, String> = emptyMap(),
    val tvFavorites: Set<String> = emptySet(),
    val tvRecent: List<String> = emptyList(),
    /** "grid" or "list"; "list", "name" or "recent". */
    val tvView: String = "grid",
    val tvSort: String = "list",
    /** Addresses of television guides the viewer gave, by the address of their list. */
    val tvGuides: Map<String, String> = emptyMap(),
)

@Serializable
data class TvSource(val name: String, val url: String)

val AppJson = Json { ignoreUnknownKeys = true; encodeDefaults = false; coerceInputValues = true; explicitNulls = false }

/** A JSON file that is written atomically and read once; the rest of the app sees a [StateFlow]. */
class JsonStore<T>(context: Context, name: String, serializer: KSerializer<T>, default: T, private val scope: CoroutineScope) {
    private val store = DataStoreFactory.create(
        serializer = object : Serializer<T> {
            override val defaultValue = default
            override suspend fun readFrom(input: InputStream): T =
                try { AppJson.decodeFromString(serializer, input.readBytes().decodeToString()) }
                catch (e: SerializationException) { throw CorruptionException("$name is not readable", e) }
            override suspend fun writeTo(t: T, output: OutputStream) = output.write(AppJson.encodeToString(serializer, t).encodeToByteArray())
        },
        corruptionHandler = ReplaceFileCorruptionHandler { default },
        scope = scope,
        produceFile = { File(context.filesDir, name) },
    )

    // A few kilobytes, read before the first frame: the page must not appear in the wrong skin or language.
    private val _state = MutableStateFlow(runBlocking { store.data.first() })
    val state: StateFlow<T> = _state
    val value: T get() = _state.value

    fun update(change: (T) -> T) {
        synchronized(this) { _state.value = change(_state.value) }
        scope.launch { store.updateData { _state.value } }
    }
}

/** API keys are encrypted with a key that never leaves the phone's key store. */
object Secrets {
    private const val ALIAS = "nava.secrets"

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM).setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE).build()
        )
        return gen.generateKey()
    }

    fun seal(plain: String): String {
        if (plain.isBlank()) return ""
        val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.ENCRYPT_MODE, key()) }
        return Base64.encodeToString(c.iv + c.doFinal(plain.trim().encodeToByteArray()), Base64.NO_WRAP)
    }

    fun open(sealed: String): String {
        if (sealed.isEmpty()) return ""
        return runCatching {
            val b = Base64.decode(sealed, Base64.NO_WRAP)
            val c = Cipher.getInstance("AES/GCM/NoPadding").apply { init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, b, 0, 12)) }
            c.doFinal(b, 12, b.size - 12).decodeToString()
        }.getOrDefault("")
    }
}
