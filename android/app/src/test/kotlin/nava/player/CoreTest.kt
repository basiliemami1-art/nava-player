package nava.player

import nava.player.core.Fa
import nava.player.core.Languages
import nava.player.media.Kind
import nava.player.media.Library
import nava.player.media.MediaEntry
import nava.player.media.MediaNameParser
import nava.player.media.NaturalOrder
import nava.player.subs.MkvSubtitles
import nava.player.subs.SubtitleParser
import nava.player.tv.Channel
import nava.player.tv.Guide
import nava.player.tv.M3u
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.io.RandomAccessFile

class NamesTest {
    private fun p(s: String) = MediaNameParser.parse(s)

    @Test fun films() {
        p("Orbit.Nine.2024.1080p.WEB-DL.x265-GRP.mkv")!!.let { assertEquals("Orbit Nine", it.title); assertEquals(2024, it.year); assertFalse(it.isSeries); assertEquals("1080p", it.resolution) }
        p("2001.A.Space.Odyssey.1968.2160p.BluRay.mkv")!!.let { assertEquals("2001 A Space Odyssey", it.title); assertEquals(1968, it.year) }
        p("The Quiet Valley (2023) [1080p].mp4")!!.let { assertEquals("The Quiet Valley", it.title); assertEquals(2023, it.year) }
        p("جدایی نادر از سیمین ۱۳۸۹.mkv")!!.let { assertEquals("جدایی نادر از سیمین", it.title); assertEquals(2010, it.year) }
    }

    @Test fun series() {
        p("Northern.Light.S01E02.The.Harbour.720p.WEB.mkv")!!.let { assertEquals("Northern Light", it.title); assertEquals(1, it.season); assertEquals(2, it.episode); assertEquals("The Harbour", it.episodeTitle) }
        p("Cedar Fog 2x05.mkv")!!.let { assertEquals(2, it.season); assertEquals(5, it.episode) }
        p("[Group] Salt Road - 05 [1080p].mkv")!!.let { assertEquals("Salt Road", it.title); assertEquals(5, it.episode) }
        p("سریال ها/شهرزاد فصل ۱ قسمت ۲.mkv")!!.let { assertEquals("شهرزاد", it.title); assertEquals(1, it.season); assertEquals(2, it.episode) }
        p("/storage/Cedar Fog/Season 2/03.mkv").let { assertNotNull(it); assertEquals("Cedar Fog", it!!.title) }
    }

    @Test fun ownFootageIsNotAFilm() {
        for (n in listOf("/storage/emulated/0/DCIM/Camera/VID_20240101_120000.mp4", "/storage/emulated/0/Movies/Telegram/video_2024-01-01.mp4")) assertFalse(n, MediaEntry("x", n.substringAfterLast('/'), path = n).groupKey.startsWith("movie:"))
        assertNull(p("/storage/emulated/0/Download/video 1.mp4"))
    }

    @Test fun grouping() {
        val v = listOf("Northern.Light.S01E03.mkv", "Northern.Light.S01E01.mkv", "northern light s01e05.mkv", "Orbit.Nine.2024.mkv").mapIndexed { i, n -> MediaEntry("u$i", n, added = i.toLong()) }
        val g = Library.group(v); assertEquals(2, g.size)
        val show = g.first { it.isSeries }; assertEquals(listOf(1, 3, 5), show.items.map { it.parsed!!.episode }); assertEquals(listOf(2, 4), show.missing(1))
        assertEquals(Kind.Audio, Library.kindOf("a.FLAC")); assertEquals(Kind.Video, Library.kindOf("https://x/y/film.mkv?token=1")); assertNull(Library.kindOf("a.txt"))
        assertEquals(listOf("e2", "e10"), listOf("e10", "e2").sortedWith(NaturalOrder))
    }
}

class SubtitlesTest {
    @Test fun srt() {
        val c = SubtitleParser.parse("1\r\n00:00:01,000 --> 00:00:02,500\r\n<i>Hello</i>\r\nthere\r\n\r\n2\r\n00:01:00.5 --> 00:01:02,000\r\n{\\an8}Up\r\n", "a.srt")
        assertEquals(2, c.size); assertEquals("Hello\nthere", c[0].text); assertEquals(60.5, c[1].start, 1e-6); assertEquals("Up", c[1].text)
        assertEquals(0, SubtitleParser.indexAt(c, 1.2)); assertEquals(-1, SubtitleParser.indexAt(c, 3.0)); assertEquals(0, SubtitleParser.lastStarted(c, 3.0)); assertEquals(-1, SubtitleParser.lastStarted(c, 0.1))
        assertEquals(c, SubtitleParser.parse(SubtitleParser.toSrt(c) { c[it].text }, "b.srt"))
    }

    @Test fun ass() {
        val c = SubtitleParser.parse("[Script Info]\n[Events]\nFormat: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text\nDialogue: 0,0:00:01.00,0:00:03.00,Main,,0,0,0,,{\\b1}One, two\\Nthree\nDialogue: 1,0:00:01.00,0:00:03.00,Main,,0,0,0,,{\\p1}m 0 0 l 1 1\n", "a.ass")
        assertEquals(1, c.size); assertEquals("One, two\nthree", c[0].text)
    }

    @Test fun oldPersianCodePage() {
        val s = "1\n00:00:01,000 --> 00:00:02,000\nسلام دنيا\n"
        assertEquals("سلام دنيا", SubtitleParser.parse(s.toByteArray(charset("windows-1256")), "a.srt")[0].text)
        assertEquals("سلام دنيا", SubtitleParser.parse(byteArrayOf(-1, -2) + s.toByteArray(Charsets.UTF_16LE), "a.srt")[0].text)
    }

    @Test fun matroska() {
        val f = File(javaClass.classLoader!!.getResource("sample.mkv")!!.toURI())
        RandomAccessFile(f, "r").use { r ->
            val c = MkvSubtitles(r.channel).read(2)!!
            assertEquals(3, c.size); assertEquals("Where are we going?", c[0].text); assertEquals(0.5, c[0].start, 0.02); assertEquals(1.4, c[0].end, 0.02); assertEquals("Two lines\nin one cue.", c[2].text)
        }
    }
}

class TvTest {
    @Test fun m3u() {
        val l = M3u.parse("\uFEFF#EXTM3U x-tvg-url=\"http://x/g.xml\"\n#EXTINF:-1 tvg-id=\"a\" tvg-logo=\"http://x/l.png\" group-title=\"News;General\",Kanal, One (720p) [Not 24/7]\n#EXTVLCOPT:http-user-agent=UA 1\nhttp://x/1.m3u8\n#EXTINF:-1,Two [Geo-blocked]\nhttp://x/2.m3u8\nhttp://x/stray\n#EXTINF:-1,Again\nhttp://x/1.m3u8\n")
        assertEquals(2, l.size)
        l[0].let { assertEquals("Kanal, One", it.name); assertEquals("720p", it.quality); assertTrue(it.notAlways); assertEquals("News", it.group); assertEquals("UA 1", it.agent); assertEquals("http://x/l.png", it.logo) }
        assertTrue(l[1].geoBlocked); assertEquals("Two", l[1].name); assertEquals("a", l[0].id); assertEquals("", l[1].id)
        assertEquals("http://x/g.xml", M3u.guide("\uFEFF#EXTM3U x-tvg-url=\"http://x/g.xml, http://x/h.xml\"\n")); assertEquals("", M3u.guide("#EXTM3U\n#EXTINF:-1 url-tvg=\"http://no\",x\nhttp://x"))
    }
    @Test fun headersOnTheAddress() {
        val c = M3u.parse("#EXTM3U\n#EXTINF:-1,One\nhttp://x/1.m3u8|User-Agent=My%20Player/1.0&Referer=http://y/\n#EXTINF:-1,Two\nhttp://x/a|b\n")
        assertEquals("http://x/1.m3u8", c[0].url); assertEquals("My Player/1.0", c[0].agent); assertEquals("http://y/", c[0].referer); assertEquals("http://x/a|b", c[1].url)
    }

    private val hour = 3600_000L; private val at = Guide.moment("20261228120000 +0000")
    private fun guide(): ByteArray = """<?xml version="1.0" encoding="UTF-8"?><!DOCTYPE tv SYSTEM "xmltv.dtd"><tv>
        <channel id="A.ir"><display-name>شبكه يك HD</display-name></channel><channel id="b"><display-name>Station B</display-name></channel><channel id="c"><display-name>Nobody</display-name></channel>
        <programme start="20261228150000 +0330" stop="20261228160000 +0330" channel="a.ir"><title lang="en">News</title><title lang="fa">اخبار &amp; هوا</title><desc>Long
          text</desc></programme>
        <programme start="20261228160000 +0330" channel="A.ir"><title>Film</title></programme>
        <programme start="20261228190000 +0330" stop="20261228200000 +0330" channel="A.ir"><title>Late</title></programme>
        <programme start="202612281130" stop="202612281230" channel="b"><title>By name</title></programme><programme start="20261228113000" stop="20261228123000" channel="c"><title>x</title></programme>
        <programme start="20261201113000" stop="20261201123000" channel="b"><title>Long ago</title></programme></tv>""".encodeToByteArray()
    private val a = Channel("u1", "Other name", id = "a.IR"); private val b = Channel("u2", "Station B (720p)")

    @Test fun guideIsRead() {
        assertEquals(at, Guide.moment("20261228153000 +0330")); assertEquals(0, Guide.moment("soon"))
        for (zipped in listOf(false, true)) {
            val bytes = if (!zipped) guide() else java.io.ByteArrayOutputStream().also { o -> java.util.zip.GZIPOutputStream(o).use { it.write(guide()) } }.toByteArray()
            val g = Guide.read(bytes.inputStream(), listOf(a, b), "fa", at - 3 * hour, at + 24 * hour); assertEquals(2, g.stations)
            g.now(a, at)!!.let { assertEquals("اخبار & هوا", it.title); assertEquals("Long text", it.about); assertEquals(0.5f, it.progress(at), 0.01f) }
            assertEquals("Film", g.next(a, at)!!.title); assertEquals(hour, g.next(a, at)!!.let { it.to - it.from }); assertNull(g.now(a, at + 2 * hour)); assertEquals("By name", g.now(b, at)!!.title)
            assertEquals(listOf("By name"), g.of(b).map { it.title }); assertTrue(g.of(Channel("u3", "Nobody else")).isEmpty())
            val f = java.io.File.createTempFile("guide", ".gz"); try { g.save(f); val k = Guide.load(f); assertEquals(g.of(a), k.of(a)); assertEquals(g.of(b), k.of(b)); assertEquals(g.end, k.end) } finally { f.delete() }
        }
        assertEquals("News", Guide.read(guide().inputStream(), listOf(a), "en", at - hour, at + hour).now(a, at)!!.title)
    }
    @Test fun aBrokenGuideGivesWhatItHas() {
        val half = guide().let { it.copyOf(600) }; assertEquals("اخبار & هوا", Guide.read(half.inputStream(), listOf(a, b), "fa", at - hour, at + hour).now(a, at)!!.title)
        assertTrue(runCatching { Guide.read("<html>".byteInputStream(), listOf(a), "fa", 0, at) }.isFailure)
    }
}

class PersianTest {
    @Test fun dates() { assertEquals(Triple(1405, 10, 5), Fa.jalali(2026, 12, 26)); assertEquals(Triple(1403, 12, 30), Fa.jalali(2025, 3, 20)); assertEquals(Triple(1404, 1, 1), Fa.jalali(2025, 3, 21)) }
    @Test fun numbers() { assertEquals("۱:۰۲:۰۳", Fa.time(3723.0)); assertEquals("۷٫۵", Fa.num(7.5, 1)); assertEquals("1080", Fa.ascii("۱۰۸۰")); assertEquals("۱ ساعت و ۲ دقیقه", Fa.duration(3723.0)) }
    @Test fun writing() { assertEquals("می‌روم، کتاب‌ها؟", Fa.orthography("می روم, كتاب ها?")) }
    @Test fun languages() { assertEquals("fa", Languages.fromTag("per")!!.code); assertEquals("zh-CN", Languages.fromTag("chi")!!.code); assertNull(Languages.fromTag("zh-TW")) }
}
