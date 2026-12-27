package nava.player

import nava.player.core.Lang
import nava.player.media.Kind
import nava.player.media.Library
import nava.player.media.MediaEntry
import nava.player.media.Title
import nava.player.media.Wave
import nava.player.tv.Channel
import nava.player.ui.search.find
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class CameraNamesTest {
    private fun title(s: String) = MediaEntry("content://1", s).title

    @Test fun camerasNameTheirFilmsByDate() {
        val want = if (Lang.fa) "ویدیوی ۲۹ آذر ۱۴۰۵" else "Video, Dec 20, 2026"
        for (s in listOf("VID_20261220_181500.mp4", "PXL_20261220_181500123.mp4", "VID-20261220-WA0003.mp4", "Screen_Recording_20261220-101112.mp4", "WhatsApp Video 2026-12-20 at 10.11.12.mp4")) assertEquals(s, want, title(s))
    }
    @Test fun otherNamesStay() {
        assertEquals("Orbit Nine", title("Orbit.Nine.2024.1080p.WEB-DL.mkv"))
        assertEquals("VID_20269920_181500", title("VID_20269920_181500.mp4").replace(' ', '_'))
    }
}

class SearchTest {
    private fun film(name: String, vararg files: String) = files.mapIndexed { i, f -> MediaEntry("content://$name/$i", f) }.let { Title(it[0].groupKey, name, it[0].parsed?.year, it[0].parsed?.isSeries == true, true, it) }
    private val films = listOf(film("Night Harbor", "Night.Harbor.2021.mkv"), film("The Quiet Night", "The.Quiet.Night.2023.mkv"), film("Cedar Fog", "Cedar.Fog.S01E01.mkv", "Cedar.Fog.S01E02.mkv"))
    private val songs = listOf(MediaEntry("content://s/1", "شب کویر", Kind.Audio, artist = "Mina Rad", album = "Quiet Rooms", albumId = 4), MediaEntry("content://s/2", "Perigee", Kind.Audio, artist = "Sol Array", album = "Orbital", albumId = 5))
    private val all = Library.Content(true, films.flatMap { it.items }, songs, films)
    private val channels = listOf(Channel("https://a/1", "Night TV"), Channel("https://a/2", "Aftab TV"))

    @Test fun oneWordFindsEveryKind() {
        val f = find("night", all, channels)
        assertEquals(listOf("Night Harbor", "The Quiet Night"), f.titles.map { it.name }); assertEquals(listOf("Night TV"), f.channels.map { it.name })
    }
    @Test fun wordsInAnyOrderAndYears() {
        assertEquals("The Quiet Night", find("night quiet", all, emptyList()).titles.single().name)
        assertEquals("Night Harbor", find("۲۰۲۱", all, emptyList()).titles.single().name)
    }
    @Test fun arabicLettersFindPersianNames() = assertEquals("شب کویر", find("كوير", all, emptyList()).songs.single().title)
    @Test fun theNarrowSpaceDoesNotMatter() {
        val x = Library.Content(true, emptyList(), listOf(MediaEntry("content://s/3", "می\u200Cخواهم برگردم", Kind.Audio)), emptyList())
        assertEquals(1, find("میخواهم", x, emptyList()).songs.size); assertEquals(1, find("می\u200Cخواهم", x, emptyList()).songs.size)
    }
    @Test fun artistsBringTheirAlbum() { val f = find("mina", all, emptyList()); assertEquals(1, f.songs.size); assertEquals(4L, f.albums.single()[0].albumId) }
    @Test fun nothingIsNothing() { assertTrue(find("zzz", all, channels).nothing); assertTrue(find("  ", all, channels).nothing) }
}

class WaveTest {
    /** Ten seconds: quiet, loud, quiet. */
    private fun song() = ByteArray(10 * Wave.RATE * 3) { val s = it / 3 / Wave.RATE; (if (s in 4..6) 240 else 40).toByte() }

    @Test fun loudPlacesAreTall() {
        val v = Wave(song(), 10.0, true).strokes(20)
        assertEquals(20, v.size); assertTrue(v[10] > 0.95f); assertTrue(v[1] < 0.4f && v[18] < 0.4f); assertTrue(v.all { it in 0f..1.0001f })
    }
    @Test fun whatIsNotReadYetIsEmpty() {
        val half = Wave(song().copyOf(5 * Wave.RATE * 3), 10.0, false).strokes(20)
        assertTrue(half.take(10).all { it > 0f }); assertTrue(half.drop(10).all { it == 0f })
    }
    @Test fun bandsGlideAndEnd() {
        val w = Wave(song(), 10.0, true); assertEquals(240 / 255f, w.band(0, 5f), 0.01f); assertTrue(w.band(1, 3.98f) in 0.2f..0.94f); assertEquals(0f, w.band(0, 99f), 0f); assertEquals(0f, w.band(0, -1f), 0f)
    }
    @Test fun emptySongDoesNotBreak() { assertTrue(Wave(ByteArray(0), 0.0, true).strokes(9).all { it == 0f }) }
}
