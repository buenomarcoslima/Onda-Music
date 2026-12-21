package com.onda.player

import android.content.Context
import android.content.Intent
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.time.LocalDate

/** O aparelho tem seletor de arquivos para salvar e abrir documentos? (TVs costumam não ter.) */
private fun hasFilePicker(ctx: Context): Boolean {
    if (isTv(ctx)) return false
    val pm = ctx.packageManager
    val create = Intent(Intent.ACTION_CREATE_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("application/json")
    val open = Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
    return create.resolveActivity(pm) != null && open.resolveActivity(pm) != null
}

/** Texto depois de importar (o mesmo do PC). */
fun importText(s: MergeSummary): String {
    if (!s.changed) return "Importação concluída: nada mudou, a biblioteca já estava em dia."
    val parts = mutableListOf<String>()
    fun add(n: Int, um: String, varios: String) { if (n > 0) parts.add("$n " + if (n == 1) um else varios) }
    add(s.favoritesAdded, "favorito adicionado", "favoritos adicionados")
    add(s.favoritesRemoved, "favorito removido", "favoritos removidos")
    add(s.playlistsAdded, "playlist adicionada", "playlists adicionadas")
    add(s.playlistsRemoved, "playlist removida", "playlists removidas")
    add(s.tracksAdded, "faixa adicionada às playlists", "faixas adicionadas às playlists")
    add(s.tracksRemoved, "faixa removida das playlists", "faixas removidas das playlists")
    add(s.playsAdded, "reprodução nova no histórico", "reproduções novas no histórico")
    return "Importação concluída: " + parts.joinToString(", ") + "."
}

@Composable
@OptIn(ExperimentalLayoutApi::class)
fun LibrarySettingsSection() {
    val ctx = LocalContext.current
    val scope = rememberCoroutineScope()
    val canPick = remember { hasFilePicker(ctx) }
    var info by remember { mutableStateOf("") }

    val exporter = rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        val json = Library.exportJson()
        scope.launch {
            info = try {
                withContext(Dispatchers.IO) {
                    (ctx.contentResolver.openOutputStream(uri, "wt") ?: error("sem acesso ao arquivo"))
                        .use { it.write(json.toByteArray(Charsets.UTF_8)) }
                }
                toast(ctx, "Biblioteca exportada")
                "Biblioteca exportada: ${Library.favorites.size} favoritos e ${Library.playlists.size} playlists."
            } catch (e: Exception) {
                "Não foi possível exportar: ${e.message}"
            }
        }
    }

    val importer = rememberLauncherForActivityResult(ActivityResultContracts.OpenDocument()) { uri ->
        if (uri == null) return@rememberLauncherForActivityResult
        scope.launch {
            info = try {
                val text = withContext(Dispatchers.IO) {
                    (ctx.contentResolver.openInputStream(uri) ?: error("sem acesso ao arquivo"))
                        .use { it.readBytes().toString(Charsets.UTF_8) }
                }
                val s = Library.importJson(text)
                toast(ctx, if (s.changed) "Biblioteca importada" else "Nada novo para importar")
                importText(s)
            } catch (_: NotALibraryException) {
                "Não foi possível importar: o arquivo não é uma biblioteca do Onda."
            } catch (e: Exception) {
                "Não foi possível importar: ${e.message}"
            }
        }
    }

    SettingsTitle("Biblioteca")
    if (!canPick) {
        MutedText("Exportar e importar a biblioteca usam o seletor de arquivos, que este aparelho não tem. " +
            "Para levar a biblioteca a outro aparelho, use Sincronizar pela rede, logo abaixo.",
            Modifier.padding(top = 4.dp))
        return
    }
    MutedText("Leve favoritos e playlists para outro aparelho. Importar junta com o que já existe aqui, " +
        "sem apagar nada que não tenha sido apagado no outro aparelho.", Modifier.padding(top = 4.dp, bottom = 8.dp))
    FlowRow(horizontalArrangement = Arrangement.spacedBy(10.dp)) {
        OutlinedButton(onClick = {
            try { exporter.launch("Onda-biblioteca-${LocalDate.now()}.json") }
            catch (_: Exception) { info = "Não foi possível abrir o seletor de arquivos." }
        }, modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Exportar biblioteca") }
        OutlinedButton(onClick = {
            try { importer.launch(arrayOf("application/json", "text/plain", "application/octet-stream")) }
            catch (_: Exception) { info = "Não foi possível abrir o seletor de arquivos." }
        }, modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Importar biblioteca") }
    }
    if (info.isNotEmpty()) MutedText(info, Modifier.padding(top = 8.dp))
}
