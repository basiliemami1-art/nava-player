package nava.player.core

import android.util.Log

/** The app's own log. An address can hold a name, a password or a token, so no address ever gets into it. */
object Note {
    private val link = Regex("(?i)\\b[a-z][a-z0-9+.-]{1,15}://[^\\s\"'<>\\])]+")
    private val host = Regex("(?i)\\b(host|connect to|address)([ :=]+)[\"']?[\\w.-]+(/[\\d.:a-f]+)?(:\\d+)?[\"']?")
    private val secret = Regex("(?i)\\b(user(name)?|pass(word)?|token|key|auth|sig(nature)?|mac)=[^\\s&\"']+")

    fun clean(text: String): String = text.replace(link, "<link>").replace(host, "$1$2<host>").replace(secret, "$1=<hidden>")

    fun w(tag: String, text: String) { Log.w(tag, clean(text)) }
    fun i(tag: String, text: String) { Log.i(tag, clean(text)) }
}
