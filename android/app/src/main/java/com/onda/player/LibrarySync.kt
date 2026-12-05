package com.onda.player

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.isActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.ByteArrayOutputStream
import java.io.Closeable
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.EOFException
import java.io.IOException
import java.io.InputStream
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.InetSocketAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.net.SocketTimeoutException
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Locale
import java.util.concurrent.atomic.AtomicInteger
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.PBEKeySpec
import javax.crypto.spec.SecretKeySpec

// Sincronização da biblioteca pela rede local, protegida por PIN. Especificação em docs/sincronizacao.md.
// Mesmo protocolo de windows/Core/LibrarySync.cs; os dois conferem os bytes com tests/sincronizacao/vetor.json.
// Só usa Java e corrotinas (nada do Android), para ser testado no computador.

object SyncProtocol {
    const val MAGIC = "ONDA-SYNC/1"
    const val UDP_PORT = 47321
    const val TCP_PORT = 47322
    const val ITERATIONS = 100_000
    const val MAX_WRONG = 3
    const val MAX_FRAME = 32 * 1024 * 1024
    const val PIN_LIFETIME_MS = 2 * 60 * 1000L
    const val AAD_SEND = "onda-sync/1 envio"
    const val AAD_REPLY = "onda-sync/1 resposta"

    private val random = SecureRandom()

    fun newPin(): String = String.format(Locale.ROOT, "%06d", random.nextInt(1_000_000))
    fun isPin(s: String) = s.length == 6 && s.all { it in '0'..'9' }
    fun randomBytes(n: Int) = ByteArray(n).also { random.nextBytes(it) }

    fun deriveKey(pin: String, salt: ByteArray): ByteArray =
        SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256")
            .generateSecret(PBEKeySpec(pin.toCharArray(), salt, ITERATIONS, 256)).encoded

    /** Assinatura da busca na rede: prova que se conhece o PIN sem mandá-lo. */
    fun discoveryTag(pin: String, label: String, nonce: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(("onda-sync-descoberta:$pin").toByteArray(Charsets.UTF_8), "HmacSHA256"))
        return mac.doFinal(label.toByteArray(Charsets.UTF_8) + nonce).copyOf(16)
    }

    /** AES-256-GCM. Resultado: nonce (12) + texto cifrado + etiqueta (16). */
    fun seal(key: ByteArray, aad: String, plain: ByteArray, nonce: ByteArray = randomBytes(12)): ByteArray {
        val c = Cipher.getInstance("AES/GCM/NoPadding")
        c.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, nonce))
        c.updateAAD(aad.toByteArray(Charsets.UTF_8))
        return nonce + c.doFinal(plain)
    }

    /** Decifra; devolve null se a chave (o PIN) estiver errada ou os dados tiverem sido alterados. */
    fun open(key: ByteArray, aad: String, data: ByteArray): ByteArray? {
        if (data.size < 28) return null
        return try {
            val c = Cipher.getInstance("AES/GCM/NoPadding")
            c.init(Cipher.DECRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, data, 0, 12))
            c.updateAAD(aad.toByteArray(Charsets.UTF_8))
            c.doFinal(data, 12, data.size - 12)
        } catch (_: Exception) { null }
    }

    fun hex(b: ByteArray) = b.joinToString("") { String.format(Locale.ROOT, "%02x", it) }
    fun fromHex(s: String): ByteArray? {
        if (s.length % 2 != 0 || !s.all { it in '0'..'9' || it in 'a'..'f' || it in 'A'..'F' }) return null
        return ByteArray(s.length / 2) { s.substring(it * 2, it * 2 + 2).toInt(16).toByte() }
    }

    private val ipv4 = Regex("""^(\d{1,3})\.(\d{1,3})\.(\d{1,3})\.(\d{1,3})(?::(\d{1,5}))?$""")

    /** "192.168.0.12" ou "192.168.0.12:47322" (só números: nada de consulta de nome na rede). */
    fun parseAddress(text: String): InetSocketAddress? {
        val m = ipv4.matchEntire(text.trim()) ?: return null
        val parts = (1..4).map { m.groupValues[it].toInt() }
        if (parts.any { it > 255 }) return null
        val port = m.groupValues[5].toIntOrNull() ?: TCP_PORT
        if (port !in 1..65535) return null
        return InetSocketAddress(InetAddress.getByAddress(parts.map { it.toByte() }.toByteArray()), port)
    }

    /** Endereços IPv4 deste aparelho na rede, com o endereço de broadcast de cada um. */
    fun localNetworks(): List<Pair<Inet4Address, InetAddress?>> {
        val list = mutableListOf<Pair<Inet4Address, InetAddress?>>()
        try {
            for (ni in NetworkInterface.getNetworkInterfaces() ?: return list) {
                if (!ni.isUp || ni.isLoopback) continue
                for (ia in ni.interfaceAddresses) {
                    val a = ia.address as? Inet4Address ?: continue
                    list.add(a to ia.broadcast)
                }
            }
        } catch (_: Exception) { }
        return list
    }

    // ---- quadros na conexão TCP: 4 bytes de tamanho (big-endian) + dados

    internal fun writeFrame(out: DataOutputStream, data: ByteArray) {
        out.writeInt(data.size); out.write(data); out.flush()
    }

    /** null se a conexão fechar antes do quadro. */
    internal fun readFrame(inp: DataInputStream): ByteArray? {
        val n = try { inp.readInt() } catch (_: EOFException) { return null }
        if (n < 0 || n > MAX_FRAME) throw IOException("quadro inválido")
        val data = ByteArray(n)
        return try { inp.readFully(data); data } catch (_: EOFException) { null }
    }

    internal fun writeLine(out: DataOutputStream, line: String) {
        out.write((line + "\n").toByteArray(Charsets.UTF_8)); out.flush()
    }

    internal fun readLine(inp: InputStream): String? {
        val buf = ByteArrayOutputStream()
        while (buf.size() < 256) {
            val b = inp.read()
            if (b < 0) return null
            if (b == '\n'.code) return buf.toString("UTF-8")
            buf.write(b)
        }
        return null
    }

    internal fun closeQuietly(c: Closeable?) { try { c?.close() } catch (_: Exception) { } }
}

class SyncException(message: String) : Exception(message)

data class SyncPeer(val address: InetSocketAddress, val name: String)

/** Lado "Receber": mostra um PIN e espera o outro aparelho. Ligado só enquanto [run] roda. */
class SyncReceiver(
    /** Recebe a biblioteca do outro aparelho (texto), junta com a local e devolve a biblioteca para responder. */
    private val exchange: suspend (String) -> String,
    private val deviceName: String,
    private val tcpPort: Int = SyncProtocol.TCP_PORT,
    private val udpPort: Int = SyncProtocol.UDP_PORT,
    private val pinLifetimeMs: Long = SyncProtocol.PIN_LIFETIME_MS,
    private val newPin: () -> String = SyncProtocol::newPin,
    /** null = todas as placas de rede. Os testes usam só 127.0.0.1. */
    private val bindAddress: InetAddress? = null,
    /** PIN novo e quando ele expira (milissegundos desde 1970). */
    private val onPin: (String, Long) -> Unit = { _, _ -> },
    private val onStatus: (String) -> Unit = {},
) {
    @Volatile var boundTcpPort = 0; private set
    @Volatile var boundUdpPort = 0; private set

    private class Session(val pin: String, val salt: ByteArray, val key: ByteArray, val server: ServerSocket, val udp: DatagramSocket) {
        val wrong = AtomicInteger()
        val badNonces = HashSet<String>()
        @Volatile var active: Socket? = null
        fun stop() { SyncProtocol.closeQuietly(server); SyncProtocol.closeQuietly(udp) }
        fun addWrong() { if (wrong.incrementAndGet() >= SyncProtocol.MAX_WRONG) stop() }
    }

    /** Roda até uma troca dar certo (true). Cancelar a corrotina desliga o servidor. */
    suspend fun run(): Boolean = withContext(Dispatchers.IO) {
        while (isActive) {
            val pin = newPin()
            val salt = SyncProtocol.randomBytes(16)
            val key = SyncProtocol.deriveKey(pin, salt)
            val server = ServerSocket()
            val udp: DatagramSocket
            try {
                server.reuseAddress = true
                server.bind(InetSocketAddress(bindAddress, tcpPort))
                udp = DatagramSocket(null)
                udp.reuseAddress = true
                udp.broadcast = true
                udp.bind(InetSocketAddress(bindAddress, udpPort))
            } catch (e: IOException) {
                SyncProtocol.closeQuietly(server)
                throw SyncException("Não foi possível abrir a sincronização (porta $tcpPort ou $udpPort em uso?): ${e.message}")
            }
            val s = Session(pin, salt, key, server, udp)
            boundTcpPort = server.localPort
            boundUdpPort = udp.localPort
            onPin(pin, System.currentTimeMillis() + pinLifetimeMs)

            val ok = try {
                coroutineScope {
                    val udpJob = launch(Dispatchers.IO) { udpLoop(s) }
                    val timer = launch { delay(pinLifetimeMs); s.stop() }
                    try { async(Dispatchers.IO) { tcpLoop(s) }.await() }
                    finally {
                        s.stop(); timer.cancel(); udpJob.cancel()
                        if (!isActive) SyncProtocol.closeQuietly(s.active)   // tela fechada no meio de uma troca
                    }
                }
            } finally { s.stop() }
            if (ok) return@withContext true
            ensureActive()
            onStatus(if (s.wrong.get() >= SyncProtocol.MAX_WRONG) "Três tentativas com PIN errado: por segurança, o PIN foi trocado."
                     else "O PIN expirou: use o novo.")
        }
        false
    }

    private fun udpLoop(s: Session) {
        val buf = ByteArray(512)
        while (!s.udp.isClosed) {
            val p = DatagramPacket(buf, buf.size)
            try { s.udp.receive(p) } catch (_: IOException) { if (s.udp.isClosed) return else continue }
            val parts = String(p.data, p.offset, p.length, Charsets.UTF_8).split(' ')
            if (parts.size != 4 || parts[0] != SyncProtocol.MAGIC || parts[1] != "QUEM") continue
            val nonce = SyncProtocol.fromHex(parts[2])
            val tag = SyncProtocol.fromHex(parts[3])
            if (nonce?.size != 16 || tag?.size != 16) continue
            if (MessageDigest.isEqual(tag, SyncProtocol.discoveryTag(s.pin, "quem", nonce))) {
                val reply = "${SyncProtocol.MAGIC} AQUI $boundTcpPort ${parts[2]} " +
                    "${SyncProtocol.hex(SyncProtocol.discoveryTag(s.pin, "aqui", nonce))} $deviceName"
                val bytes = reply.toByteArray(Charsets.UTF_8)
                try { s.udp.send(DatagramPacket(bytes, bytes.size, p.socketAddress)) } catch (_: IOException) { }
            } else if (s.badNonces.add(parts[2])) {
                // Cada busca com PIN errado conta uma vez (o outro lado repete a mesma busca a cada segundo).
                onStatus("Alguém tentou com um PIN errado.")
                s.addWrong()
            }
        }
    }

    private suspend fun tcpLoop(s: Session): Boolean {
        while (true) {
            val client = try { s.server.accept() } catch (_: IOException) { return false }
            s.active = client
            val result = client.use { handle(it, s) }
            s.active = null
            if (result == true) return true
            if (result == false) { onStatus("Alguém tentou com um PIN errado."); s.addWrong() }
        }
    }

    /** true = troca feita; false = PIN errado; null = outro erro. */
    private suspend fun handle(client: Socket, s: Session): Boolean? = try {
        client.soTimeout = 60_000
        client.tcpNoDelay = true
        val out = DataOutputStream(client.getOutputStream().buffered())
        val inp = DataInputStream(client.getInputStream().buffered())
        SyncProtocol.writeLine(out, "${SyncProtocol.MAGIC} ${SyncProtocol.hex(s.salt)}")
        val frame = SyncProtocol.readFrame(inp)
        val plain = frame?.let { SyncProtocol.open(s.key, SyncProtocol.AAD_SEND, it) }
        when {
            frame == null -> null
            plain == null -> { SyncProtocol.writeFrame(out, ByteArray(0)); false }   // quadro vazio = PIN errado
            else -> {
                onStatus("Recebendo a biblioteca…")
                val reply = exchange(String(plain, Charsets.UTF_8))
                SyncProtocol.writeFrame(out, SyncProtocol.seal(s.key, SyncProtocol.AAD_REPLY, reply.toByteArray(Charsets.UTF_8)))
                true
            }
        }
    } catch (e: Exception) {
        if (e is kotlinx.coroutines.CancellationException) throw e
        onStatus("A troca falhou: ${e.message}")
        null
    }
}

/** Lado "Enviar": acha o aparelho que espera o PIN e faz a troca nos dois sentidos. */
object SyncSender {
    /** Procura na rede (broadcast por todas as placas) o aparelho que espera este PIN. null se ninguém responder. */
    suspend fun discover(
        pin: String, timeoutMs: Long = 5000, udpPort: Int = SyncProtocol.UDP_PORT, targets: List<InetSocketAddress>? = null,
    ): SyncPeer? = withContext(Dispatchers.IO) {
        val nonce = SyncProtocol.randomBytes(16)
        val nonceHex = SyncProtocol.hex(nonce)
        val query = "${SyncProtocol.MAGIC} QUEM $nonceHex ${SyncProtocol.hex(SyncProtocol.discoveryTag(pin, "quem", nonce))}"
            .toByteArray(Charsets.UTF_8)
        val expected = SyncProtocol.discoveryTag(pin, "aqui", nonce)

        val sockets = mutableListOf<Pair<DatagramSocket, List<InetSocketAddress>>>()
        if (targets != null) {
            val local = if (targets.all { it.address.isLoopbackAddress }) InetAddress.getLoopbackAddress() else null
            sockets.add(DatagramSocket(InetSocketAddress(local, 0)) to targets)
        } else for ((ip, bcast) in SyncProtocol.localNetworks()) {
            try {
                val sock = DatagramSocket(InetSocketAddress(ip, 0)).apply { broadcast = true }
                val to = listOfNotNull(bcast, InetAddress.getByName("255.255.255.255")).distinct().map { InetSocketAddress(it, udpPort) }
                sockets.add(sock to to)
            } catch (_: IOException) { }
        }
        if (sockets.isEmpty()) return@withContext null

        try {
            val deadline = System.currentTimeMillis() + timeoutMs
            val buf = ByteArray(512)
            while (System.currentTimeMillis() < deadline) {
                ensureActive()
                for ((sock, to) in sockets) for (t in to)
                    try { sock.send(DatagramPacket(query, query.size, t)) } catch (_: IOException) { }
                val round = minOf(deadline, System.currentTimeMillis() + 1000)
                while (System.currentTimeMillis() < round) {
                    ensureActive()
                    for ((sock, _) in sockets) {
                        sock.soTimeout = 100
                        val p = DatagramPacket(buf, buf.size)
                        try { sock.receive(p) } catch (_: SocketTimeoutException) { continue } catch (_: IOException) { continue }
                        val parts = String(p.data, p.offset, p.length, Charsets.UTF_8).split(' ', limit = 6)
                        if (parts.size < 5 || parts[0] != SyncProtocol.MAGIC || parts[1] != "AQUI" || parts[3] != nonceHex) continue
                        val port = parts[2].toIntOrNull() ?: continue
                        val tag = SyncProtocol.fromHex(parts[4]) ?: continue
                        if (!MessageDigest.isEqual(tag, expected)) continue
                        return@withContext SyncPeer(InetSocketAddress(p.address, port), parts.getOrElse(5) { "" })
                    }
                }
            }
            null
        } finally { sockets.forEach { SyncProtocol.closeQuietly(it.first) } }
    }

    /** Manda a biblioteca local e recebe de volta a biblioteca juntada pelo outro aparelho. */
    suspend fun exchange(address: InetSocketAddress, pin: String, localJson: String): String = withContext(Dispatchers.IO) {
        val socket = Socket()
        coroutineScope {
            // Cancelar (fechar a tela) fecha a conexão e destrava a leitura.
            val closer = launch { try { awaitCancellation() } finally { SyncProtocol.closeQuietly(socket) } }
            try {
                try { socket.connect(address, 8000) } catch (_: IOException) {
                    ensureActive()
                    throw SyncException("Não foi possível conectar a ${address.address.hostAddress}. " +
                        "Confira o endereço e se a tela Receber está aberta no outro aparelho.")
                }
                try {
                    socket.soTimeout = 90_000
                    socket.tcpNoDelay = true
                    val out = DataOutputStream(socket.getOutputStream().buffered())
                    val inp = DataInputStream(socket.getInputStream().buffered())
                    val header = SyncProtocol.readLine(inp)?.split(' ')
                    val salt = header?.takeIf { it.size == 2 && it[0] == SyncProtocol.MAGIC }?.let { SyncProtocol.fromHex(it[1]) }
                    if (salt?.size != 16) throw SyncException("Esse endereço não é um Onda esperando a sincronização.")
                    val key = SyncProtocol.deriveKey(pin, salt)
                    SyncProtocol.writeFrame(out, SyncProtocol.seal(key, SyncProtocol.AAD_SEND, localJson.toByteArray(Charsets.UTF_8)))
                    val reply = SyncProtocol.readFrame(inp)
                        ?: throw SyncException("O outro aparelho encerrou a conexão antes do fim. Tente de novo.")
                    if (reply.isEmpty()) throw SyncException("PIN incorreto.")
                    val plain = SyncProtocol.open(key, SyncProtocol.AAD_REPLY, reply)
                        ?: throw SyncException("A resposta veio corrompida. Tente de novo.")
                    String(plain, Charsets.UTF_8)
                } catch (e: IOException) {
                    ensureActive()
                    throw SyncException("A conexão caiu ou demorou demais. Tente de novo.")
                }
            } finally {
                closer.cancel()
                SyncProtocol.closeQuietly(socket)
            }
        }
    }
}
