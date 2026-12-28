package nava.player

import nava.player.live.Hls
import nava.player.live.Mp4
import nava.player.live.Ts
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/** Pieces of MP4 become a transport stream: three seconds made with ffmpeg, 128x72, H.264 with B pictures, AAC. */
class Mp4Test {
    private fun file(name: String) = javaClass.getResourceAsStream("/cmaf/$name")!!.readBytes()
    private val head = Mp4(file("init.mp4"))

    @Test fun theHeadTellsWhatIsInside() { assertEquals(Mp4.AVC, head.picture!!.kind); assertEquals(Mp4.AAC, head.sound!!.kind); assertTrue(head.whole) }

    @Test fun everySampleIsFound() {
        val b = file("1.m4s"); val s = head.samples(b, b.size); val pictures = s.filter { it.track === head.picture }
        assertEquals(25, pictures.size); assertTrue(pictures[0].key); assertEquals(1, pictures.count { it.key }); assertTrue("B pictures come in another order", pictures.any { it.pts != it.dts })
        assertEquals(47.0, s.count { it.track === head.sound }.toDouble(), 1.0)
    }

    @Test fun halfAFileIsNoMistake() { val b = file("0.m4s"); val whole = head.samples(b, b.size).size; for (n in 0..b.size step 97) assertTrue(head.samples(b, n).size <= whole) }

    @Test fun theStreamHasTheSameTimes() {
        var end = -1L
        for (i in 0..2) {
            val b = file("$i.m4s"); val s = head.samples(b, b.size); val t = Mp4.write(b to s, b to s); assertEquals(0, t.size % 188); assertTrue((0 until t.size step 188).all { t[it].toInt() == 0x47 })
            val layout = Ts.layout(t, 0, t.size)!!; assertEquals(Mp4.AVC, layout.picture!!.first); assertEquals(Mp4.AAC, layout.sound!!.first)
            val first = Ts.first(t, 0, t.size, false); assertEquals(s.first { it.track === head.picture }.pts, first); assertEquals(90_000.0, Ts.length(t, 0, t.size, false).toDouble(), 100.0)
            if (end >= 0) assertTrue(Ts.same(end, first)); end = first + 90_000
        }
    }

    @Test fun piecesOfSoundAreJoined() {
        val parts = (0..1).map { i -> val b = file("$i.m4s"); b to head.samples(b, b.size).filter { it.track === head.sound } }; val (b, s) = Mp4.join(parts)
        assertEquals(parts.sumOf { it.second.size }, s.size); assertEquals(b.size, s.sumOf { it.size }); val x = parts[1].second[3]; val y = s[parts[0].second.size + 3]
        assertTrue(parts[1].first.copyOfRange(x.at, x.at + x.size).contentEquals(b.copyOfRange(y.at, y.at + y.size)))
    }

    @Test fun playlistsWithAHead() {
        val m = Hls.media("http://a/b/x.m3u8", "#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXT-X-MAP:URI=\"i.mp4\",BYTERANGE=\"800@16\"\n#EXTINF:4,\n1.m4s\n#EXTINF:4,\n2.m4s\n")!!
        assertTrue(m.plain); assertEquals(Hls.Init("http://a/b/i.mp4", 16, 800), m.segments[1].init)
        assertFalse(Hls.media("http://a/b/x.m3u8", "#EXTM3U\n#EXT-X-TARGETDURATION:4\n#EXTINF:4,\n1.mp4\n")!!.plain)
        val one = "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"a\",NAME=\"x\",URI=\"s.m3u8\"\n"; val v = "#EXT-X-STREAM-INF:BANDWIDTH=900000,RESOLUTION=640x360,AUDIO=\"a\"\nv.m3u8\n"
        assertEquals("http://a/s.m3u8", Hls.master("http://a/m.m3u8", "#EXTM3U\n$one$v")!!.qualities[0].sound)
        assertEquals(Hls.SEVERAL, Hls.master("http://a/m.m3u8", "#EXTM3U\n$one${one.replace("s.m3u8", "t.m3u8")}$v")!!.qualities[0].sound)
        assertEquals("", Hls.master("http://a/m.m3u8", "#EXTM3U\n$v")!!.qualities[0].sound)
    }
}
