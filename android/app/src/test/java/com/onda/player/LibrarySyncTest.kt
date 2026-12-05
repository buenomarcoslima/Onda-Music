package com.onda.player

import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.channels.Channel
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.json.JSONObject
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.File
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.ServerSocket
import java.util.Collections

/**
 * Sincronização pela rede: vetor compartilhado com o PC (tests/sincronizacao/vetor.json)
 * e trocas de verdade pela rede local da própria máquina (127.0.0.1), em portas livres.
 */
class LibrarySyncTest {
    private fun vetor(): JSONObject {
        var d: File? = File("").absoluteFile
        while (d != null && !File(d, "tests/sincronizacao").isDirectory) d = d.parentFile
        return JSONObject(File(d ?: error("tests/sincronizacao não encontrada"), "tests/sincronizacao/vetor.json").readText())
    }

    private fun JSONObject.hex(k: String) = SyncProtocol.fromHex(getString(k))!!

    @Test fun criptografiaIgualAoVetorCompartilhado() {
        val v = vetor()
        val pin = v.getString("pin")
        val key = SyncProtocol.deriveKey(pin, v.hex("salt"))
        assertEquals(v.getString("key"), SyncProtocol.hex(key))
        val sealed = SyncProtocol.seal(key, v.getString("aad"), v.getString("plaintext").toByteArray(Charsets.UTF_8), v.hex("nonce"))
        assertEquals(v.getString("sealed"), SyncProtocol.hex(sealed))
        assertEquals(v.getString("plaintext"), String(SyncProtocol.open(key, v.getString("aad"), v.hex("sealed"))!!, Charsets.UTF_8))
        assertEquals(v.getString("tagQuem"), SyncProtocol.hex(SyncProtocol.discoveryTag(pin, "quem", v.hex("discoveryNonce"))))
        assertEquals(v.getString("tagAqui"), SyncProtocol.hex(SyncProtocol.discoveryTag(pin, "aqui", v.hex("discoveryNonce"))))
    }

    @Test fun pinErradoOuDadoAlteradoNaoDecifra() {
        val v = vetor()
        val sealed = v.hex("sealed")
        assertNull(SyncProtocol.open(SyncProtocol.deriveKey("000000", v.hex("salt")), v.getString("aad"), sealed))
        val right = SyncProtocol.deriveKey(v.getString("pin"), v.hex("salt"))
        assertNull(SyncProtocol.open(right, SyncProtocol.AAD_REPLY, sealed))
        sealed[20] = (sealed[20].toInt() xor 1).toByte()
        assertNull(SyncProtocol.open(right, v.getString("aad"), sealed))
    }

    @Test fun pinEEndereco() {
        repeat(200) { assertTrue(SyncProtocol.isPin(SyncProtocol.newPin())) }
        assertFalse(SyncProtocol.isPin("12345a"))
        assertEquals(InetSocketAddress(InetAddress.getByName("192.168.0.12"), SyncProtocol.TCP_PORT), SyncProtocol.parseAddress(" 192.168.0.12 "))
        assertEquals(5000, SyncProtocol.parseAddress("10.0.0.5:5000")!!.port)
        assertNull(SyncProtocol.parseAddress("300.1.1.1"))
        assertNull(SyncProtocol.parseAddress("não é endereço"))
        assertArrayEquals(byteArrayOf(0x0f, -1), SyncProtocol.fromHex("0fFF"))
    }

    /** Receptor em portas livres, com PINs fixos em sequência. */
    private class Rig(lifetimeMs: Long = 120_000, vararg pins: String, val exchange: suspend (String) -> String) {
        val pinChannel = Channel<String>(Channel.UNLIMITED)
        val statuses: MutableList<String> = Collections.synchronizedList(mutableListOf())
        private val queue = ArrayDeque(pins.toList())
        val receiver = SyncReceiver(
            exchange = { exchange(it) }, deviceName = "Celular de teste", tcpPort = 0, udpPort = 0,
            pinLifetimeMs = lifetimeMs, newPin = { queue.removeFirstOrNull() ?: "999999" },
            bindAddress = InetAddress.getLoopbackAddress(),
            onPin = { p, _ -> pinChannel.trySend(p) }, onStatus = { statuses.add(it) },
        )
        suspend fun nextPin() = withTimeout(10_000) { pinChannel.receive() }
        val tcp get() = InetSocketAddress(InetAddress.getLoopbackAddress(), receiver.boundTcpPort)
        val udp get() = listOf(InetSocketAddress(InetAddress.getLoopbackAddress(), receiver.boundUdpPort))
    }

    @Test fun achaPelaBuscaETrocaNosDoisSentidos() = runBlocking {
        var recebido: String? = null
        val rig = Rig(120_000, "123456") { recebido = it; "biblioteca do receptor" }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        assertEquals("123456", rig.nextPin())
        val peer = SyncSender.discover("123456", 5000, rig.receiver.boundUdpPort, rig.udp)
        assertNotNull(peer)
        assertEquals(rig.receiver.boundTcpPort, peer!!.address.port)
        assertEquals("Celular de teste", peer.name)
        assertEquals("biblioteca do receptor", SyncSender.exchange(peer.address, "123456", "biblioteca do emissor ção"))
        assertEquals("biblioteca do emissor ção", recebido)
        assertTrue(withTimeout(10_000) { run.await() })
    }

    @Test fun buscaComPinErradoTresVezesTrocaOPin() = runBlocking {
        val rig = Rig(120_000, "111111", "222222") { "" }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        assertEquals("111111", rig.nextPin())
        repeat(3) { assertNull(SyncSender.discover("000000", 400, rig.receiver.boundUdpPort, rig.udp)) }
        assertEquals("222222", rig.nextPin())
        assertTrue(rig.statuses.any { "PIN foi trocado" in it })
        run.cancel()
    }

    @Test fun trocaComPinErradoTresVezesTrocaOPin() = runBlocking {
        var chamadas = 0
        val rig = Rig(120_000, "111111", "222222") { chamadas++; "" }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        assertEquals("111111", rig.nextPin())
        repeat(3) {
            try { SyncSender.exchange(rig.tcp, "000000", "x"); fail("aceitou PIN errado") }
            catch (e: SyncException) { assertEquals("PIN incorreto.", e.message) }
        }
        assertEquals("222222", rig.nextPin())
        assertEquals(0, chamadas)
        assertEquals("", SyncSender.exchange(rig.tcp, "222222", "x"))
        assertEquals(1, chamadas)
        assertTrue(withTimeout(10_000) { run.await() })
    }

    @Test fun pinExpiraEOutroEGerado() = runBlocking {
        val rig = Rig(600, "111111", "222222") { "" }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        assertEquals("111111", rig.nextPin())
        assertEquals("222222", rig.nextPin())
        assertTrue(rig.statuses.any { "expirou" in it })
        run.cancel()
    }

    @Test fun fecharATelaDesligaOServidor() = runBlocking {
        val rig = Rig(120_000, "111111") { "" }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        rig.nextPin()
        val tcp = rig.tcp
        run.cancel()
        try { run.await() } catch (_: Exception) { }
        try { SyncSender.exchange(tcp, "111111", "x"); fail("o servidor continuou ligado") } catch (_: SyncException) { }
    }

    @Test fun fecharNoMeioDaTrocaNaoTrava() = runBlocking {
        val started = CompletableDeferred<Unit>()
        val rig = Rig(120_000, "111111") { started.complete(Unit); kotlinx.coroutines.awaitCancellation() }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        rig.nextPin()
        val sender = async(Dispatchers.IO) { runCatching { SyncSender.exchange(rig.tcp, "111111", "x") } }
        withTimeout(10_000) { started.await() }
        run.cancel()
        withTimeout(5_000) { try { run.await() } catch (_: Exception) { } }
        assertTrue(withTimeout(5_000) { sender.await() }.exceptionOrNull() is SyncException)
    }

    @Test fun enderecoQueNaoEOndaERecusado() = runBlocking {
        val server = ServerSocket(0, 1, InetAddress.getLoopbackAddress())
        val t = Thread { server.accept().use { it.getOutputStream().write("HTTP/1.1 400 Bad Request\n".toByteArray()); Thread.sleep(300) } }
        t.start()
        try { SyncSender.exchange(InetSocketAddress(InetAddress.getLoopbackAddress(), server.localPort), "123456", "x"); fail() }
        catch (e: SyncException) { assertTrue(e.message!!.contains("não é um Onda")) }
        t.join(); server.close()
    }

    @Test fun bibliotecasFicamIguaisNosDoisAparelhos() = runBlocking {
        fun doc(dev: String, vararg favs: String) = LibraryDoc(dev).also { d ->
            var t = 1000L
            favs.forEach { d.favorites.add(LibItem(LibTrack(it, it), t, t++, dev)) }
        }
        var receptor = doc("android-r", "a", "b")
        var emissor = doc("pc-e", "b", "c")
        val rig = Rig(120_000, "123456") { json ->
            receptor = LibraryFormat.merge(receptor, LibraryFormat.parse(json, "x", 0).first)
            LibraryFormat.serialize(receptor)
        }
        val run = async(Dispatchers.IO) { rig.receiver.run() }
        rig.nextPin()
        val reply = SyncSender.exchange(rig.tcp, "123456", LibraryFormat.serialize(emissor))
        emissor = LibraryFormat.merge(emissor, LibraryFormat.parse(reply, "x", 0).first)
        assertEquals(listOf("a", "b", "c"), receptor.favorites.map { it.track.id }.sorted())
        assertEquals(listOf("a", "b", "c"), emissor.favorites.map { it.track.id }.sorted())
        run.await()
        Unit
    }
}
