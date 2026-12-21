package com.onda.player

import android.widget.Toast
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.rounded.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.composed
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Shape
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import coil.compose.AsyncImage

fun toast(ctx: android.content.Context, msg: String) = Toast.makeText(ctx, msg, Toast.LENGTH_SHORT).show()

/** Contorno quando o item está selecionado pelo controle remoto (TV) ou teclado. Vai ANTES do clickable. */
fun Modifier.focusRing(shape: Shape = RoundedCornerShape(10.dp)): Modifier = composed {
    var focused by remember { mutableStateOf(false) }
    val color = focusColor(LocalForm.current)
    this.onFocusChanged { focused = it.hasFocus }
        .then(if (focused) Modifier.border(3.dp, color, shape) else Modifier)
}

/** Área clicável com recorte, ondulação e contorno de foco. */
fun Modifier.tapRow(shape: Shape = RoundedCornerShape(10.dp), onClick: () -> Unit): Modifier =
    this.focusRing(shape).clip(shape).clickable(onClick = onClick)

@Composable
fun Pill(label: String, selected: Boolean, onClick: () -> Unit) {
    Box(
        Modifier.focusRing(CircleShape).clip(CircleShape)
            .background(if (selected) actionColor(LocalForm.current) else Pal.Bg3)
            .clickable(onClick = onClick)
            .padding(horizontal = 16.dp, vertical = 8.dp)
    ) {
        Text(label, fontSize = 13.sp, fontWeight = FontWeight.Medium, color = if (selected) Pal.AccentDark else Pal.TextC)
    }
}

@Composable
fun PlayFab(onClick: () -> Unit, size: Dp = 56.dp, modifier: Modifier = Modifier, enabled: Boolean = true) {
    Box(
        modifier.focusRing(CircleShape).size(size).clip(CircleShape)
            .background(if (enabled) actionColor(LocalForm.current) else Pal.Bg3)
            .clickable(enabled = enabled, onClick = onClick),
        contentAlignment = Alignment.Center
    ) {
        Icon(Icons.Rounded.PlayArrow, "Tocar", tint = Pal.AccentDark, modifier = Modifier.size(size * 0.6f))
    }
}

/** Quadrado azul com coração (Favoritos). */
@Composable
fun FavCover(size: Dp, radius: Dp = 8.dp) {
    Box(
        Modifier.size(size).clip(RoundedCornerShape(radius))
            .background(Brush.linearGradient(listOf(Pal.Accent, Color(0xFF2F5BD8)))),
        contentAlignment = Alignment.Center
    ) { Icon(Icons.Rounded.Favorite, null, tint = Pal.AccentDark, modifier = Modifier.size(size * 0.5f)) }
}

/** Capa de um item da biblioteca: imagem da primeira faixa ou um ícone. */
@Composable
fun IconCover(size: Dp, icon: ImageVector, radius: Dp = 8.dp, thumb: String? = null) {
    Box(Modifier.size(size).clip(RoundedCornerShape(radius)).background(Pal.Bg3), contentAlignment = Alignment.Center) {
        if (thumb != null) AsyncImage(model = thumb, contentDescription = null, contentScale = ContentScale.Crop, modifier = Modifier.fillMaxSize())
        else Icon(icon, null, tint = Pal.Accent, modifier = Modifier.size(size * 0.45f))
    }
}

/** Cor do título da faixa que está tocando. */
@Composable
private fun currentColor() = if (LocalForm.current.sea) Pal.Crest else Pal.Accent

/** Cartão de capa quadrada com título e subtítulo (carrosséis do Início e da busca). */
@Composable
fun CoverCard(
    title: String, subtitle: String, size: Dp, onClick: () -> Unit,
    thumb: String? = null, icon: ImageVector = Icons.Rounded.LibraryMusic, highlight: Boolean = false
) {
    Column(Modifier.width(size).tapRow(RoundedCornerShape(10.dp), onClick).padding(6.dp)) {
        IconCover(size - 12.dp, icon, if (LocalForm.current.sea) Radius.M else 8.dp, thumb)
        Spacer(Modifier.height(8.dp))
        Text(title, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 14.sp, fontWeight = FontWeight.SemiBold,
            color = if (highlight) currentColor() else Pal.TextC)
        Text(subtitle, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 12.sp, color = Pal.Muted)
    }
}

@Composable
fun ScreenTitle(text: String, modifier: Modifier = Modifier) {
    Text(text, fontSize = 28.sp, fontWeight = FontWeight.Bold, color = Pal.TextC,
        modifier = modifier.padding(horizontal = 16.dp, vertical = 12.dp))
}

/** Tamanho do texto secundário; os cartões de Configurações do celular usam o de leitura. */
val LocalMutedSize = compositionLocalOf { 13.sp }

@Composable
fun MutedText(text: String, modifier: Modifier = Modifier) {
    Text(text, color = Pal.Muted, fontSize = LocalMutedSize.current, modifier = modifier)
}

@Composable
fun Cover(url: String, size: Int, radius: Int = 8) {
    AsyncImage(
        model = url, contentDescription = null, contentScale = ContentScale.Crop,
        modifier = Modifier.size(size.dp).clip(RoundedCornerShape(radius.dp)).background(Pal.Bg3)
    )
}

@Composable
fun TrackRow(
    t: Track,
    onPlay: () -> Unit,
    extra: List<Pair<String, () -> Unit>> = emptyList()
) {
    val ctx = LocalContext.current
    var menu by remember { mutableStateOf(false) }
    var showPl by remember { mutableStateOf(false) }
    var showDl by remember { mutableStateOf(false) }
    val isCur = Player.current?.id == t.id
    val fav = Library.isFavorite(t.id)
    val sea = LocalForm.current.sea
    val coverSize = if (LocalForm.current == Form.Tv) 64 else if (sea) 48 else 52

    Row(
        Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 2.dp)
            .tapRow(RoundedCornerShape(8.dp), onPlay)
            .padding(start = 8.dp, end = 4.dp, top = 6.dp, bottom = 6.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Cover(t.thumb, coverSize, if (sea) 12 else 6)
        Spacer(Modifier.width(12.dp))
        Column(Modifier.weight(1f)) {
            Text(t.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontSize = 15.sp,
                fontWeight = if (sea) FontWeight.SemiBold else FontWeight.Medium, color = if (isCur) currentColor() else Pal.TextC)
            val sub = listOf(t.channel, t.durationText).filter { it.isNotEmpty() }.joinToString(" · ")
            if (sub.isNotEmpty()) Text(sub, maxLines = 1, overflow = TextOverflow.Ellipsis, fontSize = 12.5.sp, color = Pal.Muted)
        }
        IconButton(onClick = { Library.toggleFavorite(t) }, modifier = Modifier.focusRing(CircleShape)) {
            Icon(if (fav) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder, "Favoritar",
                tint = if (fav) Pal.Coral else Pal.Muted)
        }
        Box {
            IconButton(onClick = { menu = true }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.Rounded.MoreVert, "Mais", tint = Pal.Muted)
            }
            DropdownMenu(expanded = menu, onDismissRequest = { menu = false }) {
                DropdownMenuItem(text = { Text("Tocar a seguir") }, onClick = { menu = false; Player.playNext(t); toast(ctx, "Entra logo depois da atual") })
                DropdownMenuItem(text = { Text("Adicionar à playlist") }, onClick = { menu = false; showPl = true })
                DropdownMenuItem(text = { Text("Baixar") }, onClick = { menu = false; showDl = true })
                extra.forEach { (label, action) ->
                    DropdownMenuItem(text = { Text(label) }, onClick = { menu = false; action() })
                }
            }
        }
    }
    if (showPl) AddToPlaylistDialog(t) { showPl = false }
    if (showDl) DownloadDialog(t) { showDl = false }
}

@Composable
fun AddToPlaylistDialog(t: Track, onDismiss: () -> Unit) {
    val ctx = LocalContext.current
    var newName by remember { mutableStateOf("") }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Adicionar à playlist") },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Fechar") } },
        text = {
            Column {
                if (Library.playlists.isNotEmpty()) {
                    LazyColumn(Modifier.heightIn(max = 220.dp)) {
                        items(Library.playlists.toList(), key = { it.id }) { p ->
                            Text(p.name, Modifier.fillMaxWidth().clickable {
                                val added = Library.addToPlaylist(p, t)
                                toast(ctx, if (added) "Adicionada a “${p.name}”" else "Já está em “${p.name}”")
                                onDismiss()
                            }.padding(vertical = 12.dp), color = Pal.TextC)
                        }
                    }
                    Spacer(Modifier.height(8.dp))
                }
                OutlinedTextField(newName, { newName = it }, singleLine = true, label = { Text("Nova playlist") },
                    modifier = Modifier.fillMaxWidth())
                Spacer(Modifier.height(8.dp))
                Button(onClick = {
                    val p = Library.createPlaylist(newName.ifBlank { "Nova playlist" })
                    Library.addToPlaylist(p, t)
                    toast(ctx, "Adicionada a “${p.name}”")
                    onDismiss()
                }, colors = actionButtonColors()) { Text("Criar e adicionar") }
            }
        }
    )
}

@Composable
fun NameDialog(title: String, initial: String, onDismiss: () -> Unit, onOk: (String) -> Unit) {
    var text by remember { mutableStateOf(initial) }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text(title) },
        text = { OutlinedTextField(text, { text = it }, singleLine = true, modifier = Modifier.fillMaxWidth()) },
        confirmButton = { TextButton(onClick = { onOk(text); onDismiss() }) { Text("OK") } },
        dismissButton = { TextButton(onClick = onDismiss) { Text("Cancelar") } }
    )
}

@Composable
private fun OptionRow(label: String, onClick: () -> Unit) {
    Row(
        Modifier.fillMaxWidth().padding(vertical = 4.dp).clip(RoundedCornerShape(10.dp)).background(Pal.Bg3)
            .clickable(onClick = onClick).padding(horizontal = 14.dp, vertical = 14.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Text(label, color = Pal.TextC, fontSize = 15.sp)
    }
}

@Composable
fun DownloadDialog(t: Track, onDismiss: () -> Unit) {
    val ctx = LocalContext.current
    var heights by remember { mutableStateOf<List<Int>?>(null) }
    LaunchedEffect(t.id) {
        heights = try { Yt.videoHeights(Yt.streamInfo(t.id)) } catch (e: Exception) { emptyList() }
    }
    fun start(req: DlRequest) {
        DownloadCenter.enqueue(ctx, t, req)
        toast(ctx, "Download iniciado")
        onDismiss()
    }
    AlertDialog(
        onDismissRequest = onDismiss,
        title = { Text("Baixar") },
        confirmButton = { TextButton(onClick = onDismiss) { Text("Fechar") } },
        text = {
            Column {
                Text(t.title, maxLines = 2, overflow = TextOverflow.Ellipsis, color = Pal.Muted, fontSize = 13.sp)
                Spacer(Modifier.height(10.dp))
                OptionRow("Áudio · original (melhor qualidade)") { start(DlRequest(false)) }
                val hs = heights
                if (hs == null) {
                    Row(Modifier.padding(top = 10.dp), verticalAlignment = Alignment.CenterVertically) {
                        CircularProgressIndicator(Modifier.size(18.dp), strokeWidth = 2.dp)
                        Spacer(Modifier.width(10.dp))
                        MutedText("Procurando resoluções de vídeo…")
                    }
                } else if (hs.isEmpty()) {
                    OptionRow("Vídeo MP4 · melhor disponível") { start(DlRequest(true, -1)) }
                } else {
                    hs.forEach { h -> OptionRow("Vídeo MP4 · ${h}p") { start(DlRequest(true, h)) } }
                }
            }
        }
    )
}
