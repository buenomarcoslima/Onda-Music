package com.onda.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

class UpdateLogicTest {
    private val day = UpdateLogic.DAY_MS

    @Test fun versaoMaiorDetectada() {
        assertTrue(UpdateLogic.isNewer("v2.1.0", "2.0.0"))
        assertTrue(UpdateLogic.isNewer("2.0.10", "2.0.9"))      // numérico, não texto
        assertTrue(UpdateLogic.isNewer("v3.0.0", "2.99.99"))
        assertFalse(UpdateLogic.isNewer("v2.0.0", "2.0.0"))
        assertFalse(UpdateLogic.isNewer("v1.9.9", "2.0.0"))
        assertFalse(UpdateLogic.isNewer("lixo", "2.0.0"))
        assertFalse(UpdateLogic.isNewer("v2.1.0-beta", "2.0.0"))
    }

    @Test fun versaoMinima() {
        assertTrue(UpdateLogic.isBelowMin("2.0.0", "2.1.0"))
        assertFalse(UpdateLogic.isBelowMin("2.1.0", "2.1.0"))
        assertFalse(UpdateLogic.isBelowMin("2.2.0", "2.1.0"))
        assertFalse(UpdateLogic.isBelowMin("2.0.0", "0.0.0"))
        assertFalse(UpdateLogic.isBelowMin("2.0.0", "invalida"))
    }

    @Test fun depoisValePor24hOuAteOutraVersao() {
        val now = 10 * day
        assertTrue(UpdateLogic.shouldPrompt("2.1.0", false, null, 0, now))                  // nunca adiou
        assertFalse(UpdateLogic.shouldPrompt("2.1.0", false, "2.1.0", now + day, now))      // adiou agora
        assertTrue(UpdateLogic.shouldPrompt("2.1.0", false, "2.1.0", now - 1, now))         // passaram 24 h
        assertTrue(UpdateLogic.shouldPrompt("2.2.0", false, "2.1.0", now + day, now))       // saiu outra versão
        assertTrue(UpdateLogic.shouldPrompt("2.1.0", true, "2.1.0", now + day, now))        // obrigatória ignora "Depois"
    }

    @Test fun consultaNoMaximoACada24h() {
        val now = 10 * day
        assertTrue(UpdateLogic.checkDue(0, now))
        assertFalse(UpdateLogic.checkDue(now - day + 1, now))
        assertTrue(UpdateLogic.checkDue(now - day, now))
        assertTrue(UpdateLogic.checkDue(now + day, now))      // relógio voltou: consulta de novo
    }

    @Test fun leSha256SumsTxt() {
        val a = "a".repeat(64); val b = "B".repeat(64)
        val sums = "$a  Onda.exe\r\n$b *Onda.apk\n"
        assertEquals(a, UpdateLogic.findSha256(sums, "Onda.exe"))
        assertEquals("b".repeat(64), UpdateLogic.findSha256(sums, "onda.apk"))
        assertNull(UpdateLogic.findSha256(sums, "update.json"))
        assertNull(UpdateLogic.findSha256("abc  Onda.apk", "Onda.apk"))
    }

    @Test fun notasViramTexto() {
        assertEquals("Onda Music 2.1.0\n\n• Novidade **um**".replace("**", ""),
            UpdateLogic.plainNotes("# Onda Music 2.1.0\n\n- Novidade **um**"))
    }
}
