package com.onda.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class WavesTest {
    private fun WaveClock.advance(seconds: Float, playing: Boolean, dt: Float = 1f / 60): Boolean {
        var more = true
        repeat((seconds / dt).toInt()) { more = step(dt, playing) }
        return more
    }

    @Test
    fun `a curva emenda no fim da volta`() {
        for (phase in listOf(0f, 1.7f, 3.1f, 4.6f)) assertEquals(waveCurve(0f, phase), waveCurve(1f, phase), 1e-4f)
    }

    @Test
    fun `o deslocamento nunca mostra a borda, nem depois de horas`() {
        for (speed in listOf(-1.3f, -0.7f, 0.95f, 1.7f)) for (i in 0..3) {
            var t = 0.0
            while (t < 36_000) {
                val x = waveOffset(i, speed, t)
                assertTrue("$x", x >= -1f && x < 0f)
                t += 7.3
            }
        }
    }

    @Test
    fun `tocar sobe a onda depressa e pausar baixa devagar`() {
        val c = WaveClock()
        c.advance(0.22f, true)
        assertEquals(0.63f, c.energy, 0.04f)
        c.advance(3f, true)
        assertEquals(1f, c.energy, 0.01f)
        c.advance(0.6f, false)
        assertEquals(0.37f, c.energy, 0.04f)
    }

    @Test
    fun `pausada continua devagar e depois de um tempo para`() {
        val c = WaveClock()
        c.advance(5f, true)
        assertTrue(c.advance(10f, false))
        val before = c.time
        c.advance(10f, false)
        assertEquals(10 * WaveClock.IDLE_SPEED.toDouble(), c.time - before, 0.1)
        assertFalse(c.advance(WaveClock.IDLE_LIMIT_S, false))
        assertTrue(c.step(1f / 60, true))
    }

    @Test
    fun `calmo tem duas camadas, oceano quatro e o modo economico duas`() {
        assertEquals(2, waveProfile(WaveIntensity.Calm, false).layers.size)
        assertEquals(4, waveProfile(WaveIntensity.Ocean, false).layers.size)
        assertEquals(2, waveProfile(WaveIntensity.Calm, true).layers.size)
        assertEquals(2, waveProfile(WaveIntensity.Ocean, true).layers.size)
    }
}
