package com.onda.player

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import org.schabi.newpipe.extractor.exceptions.ExtractionException
import org.schabi.newpipe.extractor.exceptions.SignInConfirmNotBotException
import java.net.UnknownHostException

/** O motivo mostrado quando uma faixa não toca. */
class FailureReasonTest {
    @Test fun bloqueioAntiRobo() {
        // Texto real devolvido em 30/12/2026.
        val e = SignInConfirmNotBotException("YouTube probably temporarily blocked anonymous watch access with this IP , " +
            "got error LOGIN_REQUIRED: \"Sign in to confirm that you're not a bot\"")
        assertEquals("A fonte de áudio pediu verificação anti-robô. Tente de novo mais tarde.", Yt.knownReason(e))
    }

    @Test fun semInternetMesmoDentroDeOutroErro() =
        assertEquals("Sem conexão com a internet.", Yt.knownReason(ExtractionException("falhou", UnknownHostException("x"))))

    /** Erro desconhecido fica com a mensagem genérica do player, sem texto técnico na tela. */
    @Test fun desconhecidoNaoTemMotivo() = assertNull(Yt.knownReason(IllegalStateException("Could not parse JSON")))
}
