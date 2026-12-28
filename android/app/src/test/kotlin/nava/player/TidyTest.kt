package nava.player

import nava.player.media.Tidy
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.nio.file.Files

class TidyTest {
    private fun folder(n: Int): File = Files.createTempDirectory("tidy").toFile().also { d -> repeat(n) { i -> File(d, "f$i").apply { writeBytes(ByteArray(1000)); setLastModified(1_700_000_000_000 + i * 60_000L) } } }

    @Test fun aFolderWithinItsLimitIsLeftAlone() { val d = folder(10); assertEquals(0, Tidy.shrink(d, 10_000)); assertEquals(10, d.listFiles()!!.size); d.deleteRecursively() }

    @Test fun theOldestGoFirst() {
        val d = folder(20); assertEquals(12, Tidy.shrink(d, 10_000)); assertFalse(File(d, "f0").exists()); assertFalse(File(d, "f11").exists()); assertTrue(File(d, "f12").exists()); assertTrue(File(d, "f19").exists()); d.deleteRecursively()
    }

    @Test fun aFolderThatIsNotThereIsNoProblem() = assertEquals(0, Tidy.shrink(File("no such folder"), 1))
}
