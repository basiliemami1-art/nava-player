package nava.player

import kotlinx.coroutines.runBlocking
import nava.player.core.Languages
import nava.player.subs.Gemini
import nava.player.subs.TranslationError
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.net.InetAddress
import java.net.ServerSocket
import java.time.Instant
import java.util.concurrent.CopyOnWriteArrayList
import kotlin.concurrent.thread

/** Google's model service in memory: [answer] gets the path and the body, and gives a status and a reply. */
private class Google(val answer: (String, String) -> Pair<Int, String>) : AutoCloseable {
    private val server = ServerSocket(0, 20, InetAddress.getByName("127.0.0.1"))
    val url = "http://127.0.0.1:${server.localPort}/models"; val asked = CopyOnWriteArrayList<Pair<String, String>>()
    init {
        thread(isDaemon = true) {
            while (!server.isClosed) {
                val s = runCatching { server.accept() }.getOrNull() ?: break
                runCatching {
                    s.use {
                        val input = it.getInputStream(); val head = StringBuilder()
                        while (!head.endsWith("\r\n\r\n")) { val c = input.read(); if (c < 0) break; head.append(c.toChar()) }
                        val length = Regex("(?i)content-length: (\\d+)").find(head)?.groupValues?.get(1)?.toInt() ?: 0
                        val body = String(input.readNBytes(length)); val path = head.split(' ')[1]
                        asked += path to body
                        val (code, text) = answer(path, body); val bytes = text.toByteArray()
                        it.getOutputStream().apply { write("HTTP/1.1 $code X\r\nContent-Type: application/json\r\nContent-Length: ${bytes.size}\r\nConnection: close\r\n\r\n".toByteArray()); write(bytes); flush() }
                    }
                }
            }
        }
    }
    override fun close() = server.close()
}

class GeminiTest {
    private val day = """{"error":{"code":429,"details":[{"violations":[{"quotaId":"GenerateRequestsPerDayPerProjectPerModel-FreeTier"}]}]}}"""
    private val list = """{"models":[{"name":"models/gemini-3.8-flash"},{"name":"models/gemini-helium"},{"name":"models/gemini-4-neon"}]}"""
    private fun reply(text: String) = """{"candidates":[{"content":{"parts":[{"text":"[\"$text\"]"}]}}]}"""
    private val original = Gemini.base
    @After fun back() { Gemini.base = original }
    private fun say(key: String) = runBlocking { Gemini.translate(listOf("Hello"), emptyList(), "", "natural", Languages.fromTag("fa")!!, key) }

    @Test fun `the newest free strong model leads and a stable Flash follows`() {
        assertEquals(Gemini.Models("gemini-helium", "gemini-3.8-flash"), Gemini.choose(emptyList()))
        assertEquals(Gemini.Models("gemini-helium", "gemini-3.9-flash"), Gemini.choose(listOf("gemini-4-hydrogen", "gemini-helium", "gemini-4-neon", "gemini-3.9-flash", "gemini-4-flash-preview")))
        assertEquals("gemini-5-helium", Gemini.choose(listOf("gemini-helium", "gemini-5-helium", "gemini-6-helium-preview-01-2028")).lead)
        assertEquals("gemini-4-hydrogen", Gemini.choose(listOf("gemini-4-hydrogen", "gemini-4-carbon")).lead)
    }

    @Test fun `a used-up day rests until midnight at Google`() {
        val noon = Instant.parse("2027-01-01T20:00:00Z").toEpochMilli() // 12:00 in California
        assertEquals(12 * 3_600_000L, Gemini.rest(429, day, noon)); assertEquals(60_000L, Gemini.rest(429, "{}", noon))
    }

    @Test fun `Helium writes the lines, and Flash carries on when its quota is used up`() {
        var out = false
        Google { path, _ -> when { path.contains("pageSize") -> 200 to list; path.contains("gemini-helium:") -> if (out) 429 to day else 200 to reply("helium"); path.contains("gemini-3.8-flash:") -> 200 to reply("flash"); else -> 404 to "{}" } }.use { g ->
            Gemini.base = g.url
            assertEquals(listOf("helium"), say("key-1"))
            val sent = g.asked.last().second
            assertTrue(sent.contains("\"thinkingLevel\":\"low\"")); assertFalse(sent.contains("temperature"))
            out = true
            assertEquals(listOf("flash"), say("key-1")); assertTrue(g.asked.last().second.contains("temperature"))
            val before = g.asked.size
            assertEquals(listOf("flash"), say("key-1"))
            assertEquals("Helium is not asked again today", before + 1, g.asked.size)
            out = false
            assertEquals("another key has a quota of its own", listOf("helium"), say("key-2"))
        }
    }

    @Test fun `with both used up the viewer hears about the quota`() {
        Google { path, _ -> if (path.contains("pageSize")) 200 to list else 429 to day }.use { g ->
            Gemini.base = g.url
            try { say("key-3"); fail("no error") } catch (e: TranslationError) { assertTrue(e.retryLater); assertTrue(e.say.text.contains(Regex("quota|سهمیه"))) }
        }
    }
}
