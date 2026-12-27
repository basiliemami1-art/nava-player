package nava.player

import nava.player.playback.LiveVariant
import nava.player.playback.liveQualityOrder
import org.junit.Assert.assertEquals
import org.junit.Test

class LiveVariantTest {
    @Test fun highestResolutionWins() {
        val low = LiveVariant(1, 640, 360, 800000)
        val full = LiveVariant(2, 1920, 1080, 600000)
        assertEquals(full, listOf(low, full).sortedWith(liveQualityOrder).first())
    }
    @Test fun useBandwidthForEqualOrUnknownDimensions() {
        val a = LiveVariant(3, 0, 0, 900000)
        val b = LiveVariant(1, 0, 0, 2600000)
        assertEquals(b, listOf(a,b).sortedWith(liveQualityOrder).first())
    }
}
