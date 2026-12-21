package com.onda.player

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Build
import android.provider.Settings
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

// Telas "Receber" e "Enviar" da sincronização da biblioteca pela rede (docs/sincronizacao.md).

/** Nome que aparece para o outro aparelho (o nome dado nas configurações do Android, ou o modelo). */
private fun deviceName(ctx: Context): String =
    runCatching { Settings.Global.getString(ctx.contentResolver, "device_name") }.getOrNull()?.takeIf { it.isNotBlank() }
        ?: Build.MODEL ?: "Android"

/** Seção "Sincronizar pela rede" da tela de Ajustes. Na TV só há Receber (não é preciso digitar nada). */
@Composable
fun SyncSettingsSection() {
    val ctx = LocalContext.current
    val tv = remember { isTv(ctx) }
    var receiving by remember { mutableStateOf(false) }
    var sending by remember { mutableStateOf(false) }
    var info by remember { mutableStateOf("") }

    Text("Sincronizar pela rede", fontWeight = FontWeight.SemiBold, color = Pal.TextC)
    MutedText(
        if (tv) "Junta a biblioteca desta TV com a de um celular ou PC na mesma rede Wi-Fi. Escolha Receber: aparece um PIN, " +
            "que você digita no outro aparelho em Sincronizar pela rede → Enviar."
        else "Junta a biblioteca deste aparelho com a de um celular, TV ou PC na mesma rede Wi-Fi, usando um PIN. " +
            "Um aparelho escolhe Receber e mostra o PIN; o outro escolhe Enviar e digita o PIN.",
        Modifier.padding(top = 4.dp, bottom = 8.dp))
    Row {
        OutlinedButton(onClick = { receiving = true }, modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Receber") }
        if (!tv) {
            Spacer(Modifier.width(10.dp))
            OutlinedButton(onClick = { sending = true }, modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Enviar") }
        }
    }
    if (info.isNotEmpty()) MutedText(info, Modifier.padding(top = 8.dp))

    fun done(summary: String?) {
        receiving = false; sending = false
        if (summary != null) { info = "Sincronizado. $summary"; toast(ctx, "Biblioteca sincronizada") }
    }
    if (receiving) ReceiveDialog(::done)
    if (sending) SendDialog(::done)
}

@Composable
private fun ReceiveDialog(onDone: (String?) -> Unit) {
    val ctx = LocalContext.current
    val view = LocalView.current
    var pin by remember { mutableStateOf<String?>(null) }
    var expiresAt by remember { mutableLongStateOf(0L) }
    var left by remember { mutableLongStateOf(0L) }
    var status by remember { mutableStateOf("Preparando…") }
    var error by remember { mutableStateOf(false) }
    var summary by remember { mutableStateOf<String?>(null) }
    val addresses = remember { SyncProtocol.localNetworks().map { it.first.hostAddress ?: "" }.distinct() }
    val closeFocus = remember { FocusRequester() }

    // Enquanto a tela está aberta: tela acesa e o Wi-Fi entrega os avisos em broadcast (muitos aparelhos filtram sem isso).
    DisposableEffect(Unit) {
        view.keepScreenOn = true
        val lock = runCatching {
            (ctx.applicationContext.getSystemService(Context.WIFI_SERVICE) as WifiManager)
                .createMulticastLock("onda-sincronizacao").apply { setReferenceCounted(false); acquire() }
        }.getOrNull()
        onDispose { view.keepScreenOn = false; runCatching { lock?.release() } }
    }

    // Fechar a tela cancela esta corrotina, e isso desliga o servidor.
    LaunchedEffect(Unit) {
        val receiver = SyncReceiver(
            exchange = { json ->
                withContext(Dispatchers.Main) {
                    summary = importText(Library.importJson(json))
                    Library.exportJson()
                }
            },
            deviceName = deviceName(ctx),
            onPin = { p, until -> pin = p; expiresAt = until; if (status == "Preparando…") status = "Esperando o outro aparelho…" },
            onStatus = { status = it },
        )
        try {
            if (receiver.run()) { status = "Sincronizado. ${summary.orEmpty()}"; pin = null; expiresAt = 0 }
        } catch (e: CancellationException) { throw e
        } catch (e: SyncException) { status = e.message ?: ""; error = true; pin = null
        } catch (e: Exception) { status = "Erro: ${e.message}"; error = true; pin = null }
    }
    LaunchedEffect(expiresAt) {
        while (expiresAt > 0) { left = maxOf(0, expiresAt - System.currentTimeMillis()); delay(500) }
        left = 0
    }
    LaunchedEffect(Unit) { delay(250); runCatching { closeFocus.requestFocus() } }

    AlertDialog(
        onDismissRequest = { onDone(summary) },
        title = { Text(if (summary != null) "Biblioteca sincronizada" else "Digite este PIN no outro aparelho") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                if (summary == null) MutedText("No celular ou no PC: Sincronizar pela rede → Enviar.")
                pin?.let {
                    Text("${it.take(3)} ${it.drop(3)}", fontSize = 44.sp, fontWeight = FontWeight.Bold, color = Pal.Accent,
                        modifier = Modifier.fillMaxWidth().padding(top = 12.dp), textAlign = androidx.compose.ui.text.style.TextAlign.Center)
                    if (left > 0) MutedText("Vale por mais ${left / 60000}:${String.format(java.util.Locale.ROOT, "%02d", (left / 1000) % 60)}",
                        Modifier.fillMaxWidth().wrapContentWidth(Alignment.CenterHorizontally))
                    MutedText(if (addresses.isEmpty()) "Este aparelho não parece estar conectado a uma rede."
                              else "Endereço deste aparelho, se o outro pedir: ${addresses.joinToString("  ou  ")}",
                        Modifier.padding(top = 12.dp))
                }
                Text(status, color = if (error) Pal.Coral else Pal.Muted, modifier = Modifier.padding(top = 12.dp))
            }
        },
        confirmButton = {
            TextButton(onClick = { onDone(summary) }, modifier = Modifier.focusRequester(closeFocus).focusRing(RoundedCornerShape(50))) {
                Text(if (summary != null) "Fechar" else "Cancelar")
            }
        },
    )
}

@Composable
private fun SendDialog(onDone: (String?) -> Unit) {
    val scope = rememberCoroutineScope()
    var pin by remember { mutableStateOf("") }
    var address by remember { mutableStateOf("") }
    var manual by remember { mutableStateOf(false) }
    var working by remember { mutableStateOf(false) }
    var status by remember { mutableStateOf("") }
    var error by remember { mutableStateOf(false) }
    var summary by remember { mutableStateOf<String?>(null) }
    val pinFocus = remember { FocusRequester() }
    LaunchedEffect(Unit) { delay(250); runCatching { pinFocus.requestFocus() } }

    fun say(text: String, isError: Boolean = false) { status = text; error = isError }

    fun start() = scope.launch {
        if (!SyncProtocol.isPin(pin)) { say("O PIN tem 6 números.", true); return@launch }
        working = true
        try {
            val peer = if (manual && address.isNotBlank()) {
                val a = SyncProtocol.parseAddress(address) ?: throw SyncException("Endereço inválido. Use o formato 192.168.0.12.")
                SyncPeer(a, a.address.hostAddress ?: address)
            } else {
                say("Procurando o aparelho na rede…")
                SyncSender.discover(pin) ?: run {
                    manual = true
                    say("Nenhum aparelho com esse PIN respondeu. Confira o PIN, se a tela Receber está aberta e se os dois estão " +
                        "na mesma rede. Ou digite o endereço do outro aparelho e tente de novo.", true)
                    return@launch
                }
            }
            say("Trocando as bibliotecas com ${peer.name.ifBlank { peer.address.address.hostAddress ?: "" }}…")
            val reply = SyncSender.exchange(peer.address, pin, Library.exportJson())
            val s = importText(Library.importJson(reply))
            summary = s
            say("Sincronizado. $s")
        } catch (e: CancellationException) { throw e
        } catch (e: SyncException) { say(e.message ?: "", true)
        } catch (e: Exception) { say("Não foi possível sincronizar: ${e.message}", true)
        } finally { working = false }
    }

    AlertDialog(
        onDismissRequest = { onDone(summary) },   // fechar cancela a busca/troca (o escopo some junto)
        title = { Text("Enviar biblioteca") },
        text = {
            Column(Modifier.verticalScroll(rememberScrollState())) {
                MutedText("No outro aparelho (PC, celular ou TV), abra Sincronizar pela rede → Receber e digite aqui o PIN que aparecer. " +
                    "Os dois ficam com a biblioteca juntada.")
                if (summary == null) {
                    OutlinedTextField(pin, { v -> pin = v.filter { it.isDigit() }.take(6) }, label = { Text("PIN") }, singleLine = true,
                        enabled = !working, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.NumberPassword),
                        modifier = Modifier.fillMaxWidth().padding(top = 12.dp).focusRequester(pinFocus))
                    if (manual)
                        OutlinedTextField(address, { address = it.trim() }, label = { Text("Endereço do outro aparelho (ex.: 192.168.0.12)") },
                            singleLine = true, enabled = !working, keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Uri),
                            modifier = Modifier.fillMaxWidth().padding(top = 8.dp))
                }
                if (working) LinearProgressIndicator(Modifier.fillMaxWidth().padding(top = 12.dp))
                if (status.isNotEmpty()) Text(status, color = if (error) Pal.Coral else Pal.Muted, modifier = Modifier.padding(top = 12.dp))
            }
        },
        confirmButton = {
            Button(onClick = { if (summary != null) onDone(summary) else start() }, enabled = !working, colors = actionButtonColors(),
                modifier = Modifier.focusRing(RoundedCornerShape(50))) {
                Text(if (summary != null) "Fechar" else "Sincronizar")
            }
        },
        dismissButton = if (summary != null) null else {
            { TextButton(onClick = { onDone(null) }, modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Cancelar") } }
        },
    )
}
