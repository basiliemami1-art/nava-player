package nava.player.core

import android.app.LocaleManager
import android.content.Context
import android.os.Build
import android.os.LocaleList
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import java.util.Locale

/** The interface language. The two texts of a phrase stand side by side in the code, as in the Windows app. */
object Lang {
    /** Compose state: a page that shows text follows a change at once. */
    var fa by mutableStateOf(true)
        private set

    val locale: Locale get() = if (fa) Locale.forLanguageTag("fa-IR") else Locale.ENGLISH

    fun start(context: Context, saved: String) {
        val system = if (Build.VERSION.SDK_INT >= 33) {
            context.getSystemService(LocaleManager::class.java).applicationLocales.takeIf { !it.isEmpty }?.get(0)?.language
        } else null
        val code = system ?: saved.ifEmpty { Locale.getDefault().language }
        fa = code == "fa"
    }

    fun set(context: Context, code: String) {
        fa = code == "fa"
        if (Build.VERSION.SDK_INT >= 33) {
            context.getSystemService(LocaleManager::class.java).applicationLocales = LocaleList.forLanguageTags(code)
        }
    }
}

fun t(fa: String, en: String): String = if (Lang.fa) fa else en
