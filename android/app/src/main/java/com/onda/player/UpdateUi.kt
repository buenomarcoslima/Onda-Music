package com.onda.player

import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.window.DialogProperties
import kotlinx.coroutines.delay
import kotlinx.coroutines.launch

/** Diálogo "Nova versão do Onda". O botão Atualizar agora recebe o foco (controle remoto da TV). */
@Composable
fun UpdateDialog() {
    val ctx = LocalContext.current
    val info = Updater.info ?: run { Updater.showDialog = false; return }
    val mandatory = Updater.isMandatory(ctx)
    val scope = rememberCoroutineScope()
    val mainFocus = remember { FocusRequester() }
    LaunchedEffect(Unit) { delay(250); runCatching { mainFocus.requestFocus() } }

    fun close(snooze: Boolean) {
        if (snooze) Updater.snooze(ctx)
        Updater.resetDialog()
        Updater.showDialog = false
    }

    AlertDialog(
        // Voltar/tocar fora = "Depois". Na obrigatória só fecha o diálogo, que volta na próxima abertura.
        onDismissRequest = { if (!Updater.working) close(snooze = !mandatory) },
        properties = DialogProperties(dismissOnClickOutside = !mandatory),
        title = { Text("Nova versão do Onda: ${info.version}") },
        text = {
            Column(Modifier.heightIn(max = 360.dp).verticalScroll(rememberScrollState())) {
                MutedText("Você está usando a versão ${Updater.installedVersion(ctx)}.")
                if (mandatory)
                    Text("Esta atualização é necessária: a sua versão não é mais compatível.",
                        color = Pal.Coral, modifier = Modifier.padding(top = 8.dp))
                val notes = UpdateLogic.plainNotes(info.notes)
                if (notes.isNotBlank())
                    Text(notes, color = Pal.TextC, modifier = Modifier.padding(top = 12.dp))
                Updater.dialogMessage?.let {
                    Text(it, color = if (Updater.dialogError) Pal.Coral else Pal.Muted, modifier = Modifier.padding(top = 12.dp))
                }
                if (Updater.working) {
                    Spacer(Modifier.height(10.dp))
                    if (Updater.progress >= 0f) LinearProgressIndicator(progress = { Updater.progress }, modifier = Modifier.fillMaxWidth())
                    else LinearProgressIndicator(Modifier.fillMaxWidth())
                }
            }
        },
        confirmButton = {
            Button(
                colors = actionButtonColors(),
                onClick = {
                    when {
                        Updater.needsPermission -> Updater.openInstallPermission(ctx)
                        info.apkUrl == null || info.sumsUrl == null -> Updater.openPage(ctx)
                        else -> scope.launch { Updater.downloadAndInstall(ctx) }
                    }
                },
                enabled = !Updater.working,
                modifier = Modifier.focusRequester(mainFocus).focusRing(RoundedCornerShape(50))
            ) {
                Text(when {
                    Updater.needsPermission -> "Abrir configurações"
                    info.apkUrl == null || info.sumsUrl == null -> "Abrir página da versão"
                    Updater.dialogError -> "Tentar de novo"
                    else -> "Atualizar agora"
                })
            }
        },
        dismissButton = if (mandatory) null else {
            {
                TextButton(onClick = { close(snooze = true) }, enabled = !Updater.working,
                    modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Depois") }
            }
        }
    )
}

/** Seção "Atualizações" da tela de Ajustes. */
@Composable
@OptIn(ExperimentalLayoutApi::class)
fun UpdateSettingsSection() {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    SettingsTitle("Atualizações")
    MutedText("Onda ${Updater.installedVersion(ctx)}", Modifier.padding(top = 4.dp))
    MutedText(Updater.status, Modifier.padding(top = 4.dp, bottom = 8.dp))
    FlowRow(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        OutlinedButton(onClick = { scope.launch { Updater.check(ctx, silent = false) } },
            modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Verificar atualizações") }
        if (Updater.available) {
            Button(onClick = { Updater.resetDialog(); Updater.showDialog = true }, colors = actionButtonColors(),
                modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Atualizar") }
        }
    }
}
