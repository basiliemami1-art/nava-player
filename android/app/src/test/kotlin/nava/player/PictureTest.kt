package nava.player

import nava.player.playback.Enhance
import nava.player.playback.Load
import nava.player.playback.Look
import nava.player.playback.Plan
import nava.player.playback.Source
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/** What is done to which film, from the real shader files. */
class PictureTest {
    private val dir = java.nio.file.Files.createTempDirectory("shaders").toFile().also { File("src/main/assets/shaders").copyRecursively(it) }
    private fun film(h: Int, live: Boolean = false, hdr: Boolean = false, tall: Int = 1080) = Source(h * 16 / 9, h, 25.0, live, hdr, tall * 20 / 9, tall)
    private fun plan(e: Enhance, s: Source, most: Int = Load.NETWORK, own: Look = Enhance.OWN) = Plan.of(e, own, s, most, dir)
    private fun Plan.value(name: String) = shaders.map { File(it).readText() }.firstNotNullOf { Regex("#define $name (\\S+) //@").find(it) }.groupValues[1].toFloat()

    @Test fun offLeavesTheFilmAlone() { assertEquals(Plan.NONE.key, plan(Enhance.Off, film(360)).key); assertFalse(plan(Enhance.Off, film(360)).copies) }

    @Test fun everyModeNamesFilesThatExist() {
        for (e in Enhance.entries) for (h in listOf(240, 360, 540, 720, 1080, 2160)) for (most in 0..3) for (hdr in listOf(false, true)) {
            val p = plan(e, film(h, hdr = hdr), most); for (s in p.shaders) assertTrue("$e $h: $s", File(s).length() > 200)
            assertTrue("$e $h asks for more than allowed", p.load <= most)
        }
    }

    @Test fun networksOnlyForSmallFilmsAndCapableChips() {
        assertTrue(plan(Enhance.Max, film(360)).copies); assertFalse(plan(Enhance.Max, film(720)).copies); assertFalse(plan(Enhance.Max, film(360), Load.SCREEN).copies)
        assertTrue(plan(Enhance.Anime, film(720)).copies); assertEquals(0, plan(Enhance.Anime, film(720), Load.SCREEN).shaders.size)
        // the frames of every other mode stay on the graphics chip
        for (e in listOf(Enhance.Auto, Enhance.Natural, Enhance.Cinema, Enhance.Detail, Enhance.Tv, Enhance.Film, Enhance.Manual)) for (h in listOf(240, 480, 1080)) assertFalse(plan(e, film(h)).copies)
    }

    @Test fun autoDoesMoreForWorseFilms() {
        val detail = listOf(360, 720, 1080).map { plan(Enhance.Auto, film(it, tall = 1440)).value("DETAIL") }; assertEquals(detail.sortedDescending(), detail); assertTrue(detail.first() > detail.last())
        assertEquals("4K is not cleaned", 0, plan(Enhance.Auto, film(2160)).shaders.count { "clean" in it })
        assertTrue("a broadcast has more blocks than a file", plan(Enhance.Auto, film(1080, live = true)).value("BLOCKS") > plan(Enhance.Auto, film(1080)).value("BLOCKS"))
    }

    @Test fun lightAndColourOfHdrStayAsTheyAre() {
        val p = plan(Enhance.Cinema, film(1080, hdr = true)); for (k in listOf("CONTRAST", "SHADOWS", "COLOUR", "WARMTH")) assertEquals(k, 0f, p.value(k))
        assertTrue(plan(Enhance.Cinema, film(1080)).value("CONTRAST") > 0)
    }

    @Test fun manualFollowsTheSliders() {
        val p = plan(Enhance.Manual, film(480), own = Look(blocks = 0.35f, detail = 0.8f, sharp = 0.25f, warmth = -0.5f, bands = 2))
        assertEquals(0.35f, p.value("BLOCKS")); assertEquals(0.8f, p.value("DETAIL")); assertEquals(0.25f, p.value("SHARP")); assertEquals(-0.5f, p.value("WARMTH")); assertEquals("2", p.options["deband-iterations"])
        assertEquals("nothing set, nothing done but the scaling", 1, plan(Enhance.Manual, film(480), own = Look()).shaders.size)
    }

    @Test fun otherNumbersAreOtherFiles() = assertTrue((plan(Enhance.Natural, film(480)).shaders.toSet() intersect plan(Enhance.Detail, film(480)).shaders.toSet()).all { "Rise" in it })

    @Test fun lighterLoadsCostLess() { val s = film(480); assertTrue((0..2).all { Plan.cost(it, s) < Plan.cost(it + 1, s) }) }

    @Test fun nothingIsScaledThatFitsTheScreen() { assertTrue(plan(Enhance.Detail, film(1080)).shaders.none { "Rise" in it }); assertTrue(plan(Enhance.Detail, film(720)).shaders.any { "Rise" in it }) }
}
