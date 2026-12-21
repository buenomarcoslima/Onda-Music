package com.onda.player

import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.itemsIndexed
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.async
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.launch

/** Estado da aba Buscar (vive fora da tela para sobreviver à troca de abas). */
object SearchState {
    var query by mutableStateOf("")
    var tracks by mutableStateOf<List<Track>>(emptyList())
    var playlists by mutableStateOf<List<YtPlaylist>>(emptyList())
    var status by mutableStateOf("Busque músicas, artistas ou cole um link de vídeo.")
    var loading by mutableStateOf(false)
    /** Playlist online aberta (título, faixas). */
    var opened by mutableStateOf<Pair<String, List<Track>>?>(null)

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main)
    private var job: Job? = null

    fun submit() {
        val q = query.trim()
        if (q.isEmpty()) return
        job?.cancel()
        opened = null
        job = scope.launch {
            loading = true; status = "Buscando…"
            try {
                if (Yt.looksLikeLink(q)) {
                    val r = Yt.resolveLink(q)
                    if (r.isPlaylist) {
                        opened = (r.title ?: "Playlist") to r.tracks
                        status = ""
                    } else {
                        tracks = r.tracks; playlists = emptyList(); status = ""
                        r.tracks.firstOrNull()?.let { Player.playOne(it) }
                    }
                } else {
                    val (t, p) = coroutineScope {
                        val a = async { Yt.search(q) }
                        val b = async { Yt.searchPlaylists(q) }
                        a.await() to b.await()
                    }
                    tracks = t; playlists = p
                    status = if (t.isEmpty() && p.isEmpty()) "Nada encontrado." else ""
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                status = e.message ?: "Falha na busca."
            } finally {
                loading = false
            }
        }
    }

    fun openPlaylist(p: YtPlaylist) {
        job?.cancel()
        job = scope.launch {
            loading = true; status = "Abrindo playlist…"
            try {
                val (list, title) = Yt.openPlaylist(p)
                opened = title to list
                status = ""
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                status = e.message ?: "Falha ao abrir a playlist."
            } finally { loading = false }
        }
    }
}

/** Estado da biblioteca: raiz, Favoritos ("fav"), Downloads ("dl") ou uma playlist (id). */
object LibState {
    var openKey by mutableStateOf<String?>(null)
    /** 0 = Tudo, 1 = Playlists */
    var filter by mutableIntStateOf(0)
    /** Aba da Biblioteca no celular e no tablet. */
    var tab by mutableStateOf(LibTab.Favorites)
}

enum class LibTab(val label: String) { Favorites("Favoritos"), Playlists("Playlists"), History("Histórico"), Downloads("Downloads") }

/** Abre a Biblioteca do celular ou do tablet em uma aba. */
private fun openLibraryTab(tab: LibTab) {
    LibState.openKey = null
    LibState.tab = tab
    Nav.tab = Tab.Library
}

// ---------------------------------------------------------------- Blocos comuns

@Composable
private fun SectionTitle(text: String, action: String? = null, onAction: () -> Unit = {}) {
    if (LocalForm.current.sea) {
        Row(Modifier.fillMaxWidth().padding(start = Space.L, end = Space.Xs, top = Space.M).heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
            Text(text, Modifier.weight(1f).semantics { heading() }, style = LocalOndaType.current.section, color = Pal.TextC)
            if (action != null) TextButton(onClick = onAction, modifier = Modifier.focusRing(CircleShape)) { Text(action, color = Pal.AccentHover) }
        }
        return
    }
    Text(text, fontSize = 22.sp, fontWeight = FontWeight.Bold, color = Pal.TextC,
        modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 20.dp, bottom = 8.dp))
}

@Composable
private fun DownloadAllButton(tracks: List<Track>) {
    val ctx = LocalContext.current
    IconButton(
        onClick = { DownloadCenter.enqueueAll(ctx, tracks); toast(ctx, "Baixando ${tracks.size} faixas") },
        enabled = tracks.isNotEmpty(), modifier = Modifier.focusRing(CircleShape)
    ) { Icon(Icons.Rounded.Download, "Baixar tudo", tint = Pal.Muted) }
}

/** Tela de lista no estilo de player: cabeçalho grande, botão de tocar, aleatório e as faixas. */
@Composable
fun DetailScreen(
    title: String, subtitle: String, tracks: List<Track>,
    cover: @Composable (Dp) -> Unit,
    onBack: () -> Unit,
    emptyText: String,
    keyPrefix: String,
    topActions: @Composable RowScope.() -> Unit = {},
    barActions: @Composable RowScope.() -> Unit = {},
    extraFor: (Track) -> List<Pair<String, () -> Unit>> = { emptyList() }
) {
    val form = LocalForm.current
    val coverSize = when (form) { Form.Phone -> 128.dp; Form.Wide -> if (shortScreen) 104.dp else 168.dp; Form.Tv -> 190.dp }
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = LocalListBottom.current)) {
        if (form.sea) item {
            SeaBand(waveTop = 60.dp) {
                Column {
                    Row(Modifier.fillMaxWidth().padding(top = 4.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                        IconButton(onClick = onBack, modifier = Modifier.focusRing(CircleShape)) {
                            Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Voltar", tint = Pal.TextC)
                        }
                        Spacer(Modifier.weight(1f))
                        topActions()
                    }
                    Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, top = 8.dp, bottom = 20.dp), verticalAlignment = Alignment.CenterVertically) {
                        cover(coverSize)
                        Spacer(Modifier.width(16.dp))
                        Column(Modifier.weight(1f)) {
                            Text(title, Modifier.semantics { heading() }, style = LocalOndaType.current.playerTitle,
                                maxLines = 3, overflow = TextOverflow.Ellipsis, color = Pal.TextC)
                            Spacer(Modifier.height(4.dp))
                            Text(subtitle, style = LocalOndaType.current.caption, color = Pal.Text2)
                        }
                    }
                }
            }
        } else item {
            Row(Modifier.fillMaxWidth().padding(top = 4.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
                IconButton(onClick = onBack, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Voltar", tint = Pal.TextC)
                }
                Spacer(Modifier.weight(1f))
                topActions()
            }
        }
        if (!form.sea) item {
            Row(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp), verticalAlignment = Alignment.Bottom) {
                cover(coverSize)
                Spacer(Modifier.width(16.dp))
                Column(Modifier.weight(1f)) {
                    Text(title, fontSize = if (form == Form.Phone) 24.sp else 36.sp, fontWeight = FontWeight.Bold,
                        maxLines = 3, overflow = TextOverflow.Ellipsis, color = Pal.TextC)
                    Spacer(Modifier.height(4.dp))
                    MutedText(subtitle)
                }
            }
        }
        item {
            Row(
                Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp),
                verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)
            ) {
                PlayFab(onClick = { Player.playList(tracks, 0, false) }, enabled = tracks.isNotEmpty())
                IconButton(onClick = { Player.playShuffled(tracks) }, enabled = tracks.isNotEmpty(), modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.Shuffle, "Aleatório", tint = Pal.Muted)
                }
                barActions()
            }
        }
        if (tracks.isEmpty()) {
            item { if (form.sea) EmptySea(emptyText, "Nada por aqui ainda") else MutedText(emptyText, Modifier.padding(16.dp)) }
        } else {
            itemsIndexed(tracks, key = { _, t -> keyPrefix + t.id }) { i, t ->
                TrackRow(t, onPlay = { Player.playList(tracks, i) }, extra = extraFor(t))
            }
        }
    }
}

// ---------------------------------------------------------------- Início

private class Tile(val title: String, val thumb: String?, val isFav: Boolean, val onClick: () -> Unit)

@Composable
private fun ShortcutTile(t: Tile, modifier: Modifier) {
    val h = if (LocalForm.current == Form.Tv) 72.dp else 56.dp
    val sea = LocalForm.current.sea
    val shape = RoundedCornerShape(if (sea) 12.dp else 8.dp)
    Row(
        modifier.then(if (sea) Modifier.heightIn(min = h) else Modifier.height(h)).focusRing(shape).clip(shape).background(if (sea) Pal.Bg2 else Color(0x1FFFFFFF)).clickable(onClick = t.onClick),
        verticalAlignment = Alignment.CenterVertically
    ) {
        if (t.isFav) FavCover(h, 0.dp) else IconCover(h, Icons.AutoMirrored.Rounded.QueueMusic, 0.dp, t.thumb)
        Text(t.title, Modifier.padding(horizontal = 12.dp).weight(1f), maxLines = 2, overflow = TextOverflow.Ellipsis,
            fontSize = 14.sp, fontWeight = FontWeight.SemiBold, color = Pal.TextC)
    }
}

private fun openPlaylistInLibrary(p: LocalPlaylist) {
    LibState.openKey = p.id
    Nav.tab = Tab.Library
}

@Composable
fun HomeScreen() {
    val form = LocalForm.current
    val cols = when (form) { Form.Phone -> if (androidx.compose.ui.platform.LocalDensity.current.fontScale > 1.15f) 1 else 2; Form.Wide -> 3; Form.Tv -> 4 }
    val cardSize = when (form) { Form.Phone -> 148.dp; Form.Wide -> 168.dp; Form.Tv -> 200.dp }
    val short = shortScreen
    val greeting = remember {
        val h = java.util.Calendar.getInstance().get(java.util.Calendar.HOUR_OF_DAY)
        if (h < 12) "Bom dia" else if (h < 18) "Boa tarde" else "Boa noite"
    }
    val recent = History.recent.toList()
    val historyVersion = History.version
    val favCount = Library.favorites.size
    val week = remember(historyVersion) { History.weekTop() }
    val again = remember(historyVersion, favCount) { History.rediscover(Library.buildDoc().favorites) }
    val playlists = Library.playlists.toList()
    val tiles = ArrayList<Tile>()
    tiles.add(Tile("Favoritos", null, true) { if (form.sea) openLibraryTab(LibTab.Favorites) else { LibState.openKey = "fav"; Nav.tab = Tab.Library } })
    playlists.take(7).forEach { p -> tiles.add(Tile(p.name, p.tracks.firstOrNull()?.thumb, false) { openPlaylistInLibrary(p) }) }

    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = LocalListBottom.current)) {
        if (form.sea) item {
            SeaHeader("Início", greeting) {
                // No tablet, Ajustes fica no menu lateral.
                if (form == Form.Phone) IconButton(onClick = { Nav.tab = Tab.Settings }, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.Settings, "Configurações", tint = Pal.TextC)
                }
            }
        } else item { Text(greeting, fontSize = 28.sp, fontWeight = FontWeight.Bold, color = Pal.TextC, modifier = Modifier.padding(16.dp, 12.dp)) }
        tiles.chunked(cols).forEach { row ->
            item {
                Row(Modifier.fillMaxWidth().padding(start = 16.dp, end = 16.dp, bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    row.forEach { t -> ShortcutTile(t, Modifier.weight(1f)) }
                    repeat(cols - row.size) { Spacer(Modifier.weight(1f)) }
                }
            }
        }
        if (form.sea) {
            trackRow("Sua semana", "As que você mais ouviu nos últimos 7 dias", week, "w_", cardSize, grid = form == Form.Wide && !short)
            if (recent.isNotEmpty()) {
                item { SectionTitle("Tocadas recentemente", "Ver tudo") { openLibraryTab(LibTab.History) } }
                itemsIndexed(recent.take(5), key = { _, t -> "r_" + t.id }) { i, t -> TrackRow(t, onPlay = { Player.playList(recent, i) }) }
            }
        } else if (recent.isNotEmpty()) {
            item { SectionTitle("Tocou recentemente") }
            item {
                LazyRow(contentPadding = PaddingValues(horizontal = 10.dp)) {
                    itemsIndexed(recent, key = { _, t -> "r_" + t.id }) { i, t ->
                        CoverCard(t.title, t.channel, cardSize, onClick = { Player.playList(recent, i) },
                            thumb = t.thumb, highlight = Player.current?.id == t.id)
                    }
                }
            }
        }
        // Tudo calculado aqui mesmo, a partir do histórico local.
        if (!form.sea) trackRow("Sua semana", "As que você mais ouviu nos últimos 7 dias", week, "w_", cardSize)
        trackRow("Redescubra", "Favoritas que você não ouve há mais de um mês", again, "d_", cardSize)
        if (playlists.isNotEmpty()) {
            item { SectionTitle("Suas playlists") }
            item {
                LazyRow(contentPadding = PaddingValues(horizontal = 10.dp)) {
                    items(playlists, key = { "p_" + it.id }) { p ->
                        CoverCard(p.name, if (p.tracks.size == 1) "1 faixa" else "${p.tracks.size} faixas", cardSize,
                            onClick = { openPlaylistInLibrary(p) }, thumb = p.tracks.firstOrNull()?.thumb,
                            icon = Icons.AutoMirrored.Rounded.QueueMusic)
                    }
                }
            }
        }
        if (recent.isEmpty() && playlists.isEmpty()) {
            if (form.sea) item {
                EmptySea("Aqui aparece o que você ouviu e suas playlists. Comece buscando uma música.", "Nada por aqui ainda", "Buscar") { Nav.tab = Tab.Search }
            } else item {
                MutedText("Aqui aparece o que você ouviu e suas playlists. Comece buscando uma música.", Modifier.padding(horizontal = 16.dp, vertical = 12.dp))
                Button(onClick = { Nav.tab = Tab.Search }, colors = actionButtonColors(), modifier = Modifier.padding(horizontal = 16.dp).focusRing(RoundedCornerShape(50))) {
                    Icon(Icons.Rounded.Search, null); Spacer(Modifier.width(8.dp)); Text("Buscar")
                }
            }
        }
    }
}

/** Capas em grade que ocupa a largura toda (pelo menos quatro por linha). */
@Composable
private fun TrackGrid(list: List<Track>) {
    BoxWithConstraints(Modifier.fillMaxWidth().padding(horizontal = 10.dp)) {
        val cols = (maxWidth / 190.dp).toInt().coerceAtLeast(4)
        val size = maxWidth / cols
        Column {
            list.indices.chunked(cols).forEach { row ->
                Row {
                    row.forEach { i ->
                        val t = list[i]
                        CoverCard(t.title, t.channel, size, onClick = { Player.playList(list, i) }, thumb = t.thumb, highlight = Player.current?.id == t.id)
                    }
                }
            }
        }
    }
}

/** Seção do Início com uma fileira de faixas; tocar uma faixa toca a fileira a partir dela. Não aparece se estiver vazia. */
private fun androidx.compose.foundation.lazy.LazyListScope.trackRow(
    title: String, subtitle: String, list: List<Track>, keyPrefix: String, cardSize: Dp, grid: Boolean = false,
) {
    if (list.isEmpty()) return
    item {
        val sea = LocalForm.current.sea
        Text(title, fontSize = if (sea) 18.sp else 22.sp, fontWeight = if (sea) FontWeight.SemiBold else FontWeight.Bold, color = Pal.TextC,
            modifier = Modifier.padding(start = 16.dp, end = 16.dp, top = 20.dp).semantics { heading() })
        MutedText(subtitle, Modifier.padding(start = 16.dp, end = 16.dp, top = 2.dp, bottom = 8.dp))
    }
    if (grid) {
        item { TrackGrid(list) }
        return
    }
    item {
        LazyRow(contentPadding = PaddingValues(horizontal = 10.dp)) {
            itemsIndexed(list, key = { _, t -> keyPrefix + t.id }) { i, t ->
                CoverCard(t.title, t.channel, cardSize, onClick = { Player.playList(list, i) },
                    thumb = t.thumb, highlight = Player.current?.id == t.id)
            }
        }
    }
}

// ---------------------------------------------------------------- Buscar

@Composable
private fun TopResult(list: List<Track>) {
    val t = list.first()
    val shape = RoundedCornerShape(12.dp)
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 16.dp).focusRing(shape).clip(shape)
            .background(Color(0x14FFFFFF)).clickable { Player.playList(list, 0) }.padding(16.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        Cover(t.thumb, 92, 8)
        Spacer(Modifier.width(16.dp))
        Column(Modifier.weight(1f)) {
            Text(t.title, maxLines = 2, overflow = TextOverflow.Ellipsis, fontSize = 20.sp, fontWeight = FontWeight.Bold, color = Pal.TextC)
            Spacer(Modifier.height(4.dp))
            MutedText(listOf(t.channel, t.durationText).filter { it.isNotEmpty() }.joinToString(" · "))
        }
        PlayFab(onClick = { Player.playList(list, 0) }, size = 48.dp)
    }
}

@Composable
fun SearchScreen() {
    val ctx = LocalContext.current
    val focus = LocalFocusManager.current
    val s = SearchState
    val cardSize = when (LocalForm.current) { Form.Phone -> 148.dp; Form.Wide -> 168.dp; Form.Tv -> 200.dp }
    val opened = s.opened

    if (opened != null) {
        val (title, list) = opened
        DetailScreen(
            title = title, subtitle = "Playlist online · ${list.size} faixas", tracks = list,
            cover = { IconCover(it, Icons.Rounded.LibraryMusic, 10.dp, list.firstOrNull()?.thumb) },
            onBack = { s.opened = null }, emptyText = "Playlist vazia.", keyPrefix = "o_",
            barActions = {
                OutlinedButton(onClick = {
                    val p = Library.createPlaylist(title)
                    val n = Library.addAllToPlaylist(p, list)
                    toast(ctx, "Playlist salva com $n faixas")
                }, enabled = list.isNotEmpty(), modifier = Modifier.focusRing(RoundedCornerShape(50))) { Text("Salvar como playlist") }
                DownloadAllButton(list)
            }
        )
        return
    }

    val sea = LocalForm.current.sea
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = LocalListBottom.current)) {
        item { if (sea) SeaHeader("Buscar", "Músicas, artistas ou um link de vídeo") else ScreenTitle("Buscar") }
        item {
            OutlinedTextField(
                value = s.query, onValueChange = { s.query = it },
                singleLine = true,
                placeholder = { Text("O que você quer ouvir?") },
                leadingIcon = { Icon(Icons.Rounded.Search, null) },
                trailingIcon = {
                    if (s.query.isNotEmpty()) IconButton(onClick = { s.query = "" }) { Icon(Icons.Rounded.Close, "Limpar") }
                },
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search),
                keyboardActions = KeyboardActions(onSearch = { focus.clearFocus(); s.submit() }),
                shape = if (sea) RoundedCornerShape(Radius.M) else RoundedCornerShape(50),
                colors = OutlinedTextFieldDefaults.colors(
                    focusedContainerColor = Pal.Bg2, unfocusedContainerColor = Pal.Bg2,
                    focusedBorderColor = if (sea) Pal.Focus else Pal.Accent, unfocusedBorderColor = if (sea) Pal.Line else Color.Transparent,
                    cursorColor = if (sea) Pal.Focus else Pal.Accent
                ),
                modifier = Modifier.fillMaxWidth().padding(horizontal = 16.dp)
            )
        }
        val noResults = s.tracks.isEmpty() && s.playlists.isEmpty()
        if (sea) {
            if (s.loading) item {
                Row(Modifier.padding(horizontal = 16.dp, vertical = 12.dp), verticalAlignment = Alignment.CenterVertically) {
                    Bubbles(Modifier.padding(end = 8.dp)); MutedText(s.status)
                }
                if (noResults) SkeletonRows()
            } else if (s.status.isNotEmpty()) item { EmptySea(s.status) }
        } else if (s.loading) item { LinearProgressIndicator(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 8.dp)) }
        if (!sea && s.status.isNotEmpty()) item { MutedText(s.status, Modifier.padding(16.dp)) }
        if (s.tracks.isNotEmpty()) {
            item { SectionTitle("Melhor resultado") }
            item { TopResult(s.tracks) }
        }
        if (s.playlists.isNotEmpty()) {
            item { SectionTitle("Playlists") }
            item {
                LazyRow(contentPadding = PaddingValues(horizontal = 10.dp)) {
                    items(s.playlists, key = { "pl_" + it.id }) { p ->
                        CoverCard(p.title, if (p.channel.isBlank()) "Playlist" else p.channel, cardSize,
                            onClick = { s.openPlaylist(p) })
                    }
                }
            }
        }
        if (s.tracks.isNotEmpty()) {
            item { SectionTitle("Músicas") }
            itemsIndexed(s.tracks, key = { _, t -> "t_" + t.id }) { i, t ->
                TrackRow(t, onPlay = { Player.playList(s.tracks, i) })
            }
        }
    }
}

// ---------------------------------------------------------------- Biblioteca

@Composable
private fun LibRow(title: String, subtitle: String, cover: @Composable (Dp) -> Unit, onClick: () -> Unit) {
    val size = if (LocalForm.current == Form.Tv) 64.dp else 56.dp
    Row(
        Modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 2.dp).tapRow(RoundedCornerShape(8.dp), onClick).padding(8.dp),
        verticalAlignment = Alignment.CenterVertically
    ) {
        cover(size)
        Spacer(Modifier.width(14.dp))
        Column(Modifier.weight(1f)) {
            Text(title, maxLines = 1, overflow = TextOverflow.Ellipsis, color = Pal.TextC, fontWeight = FontWeight.Medium, fontSize = 16.sp)
            MutedText(subtitle)
        }
    }
}

@Composable
private fun LibraryRoot() {
    var showNew by remember { mutableStateOf(false) }
    val playlists = Library.playlists.toList()
    val filter = LibState.filter
    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = 24.dp)) {
        item {
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                ScreenTitle("Sua biblioteca", Modifier.weight(1f))
                IconButton(onClick = { showNew = true }, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.Add, "Nova playlist", tint = Pal.TextC)
                }
                Spacer(Modifier.width(8.dp))
            }
        }
        item {
            Row(Modifier.padding(horizontal = 16.dp, vertical = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Pill("Tudo", filter == 0) { LibState.filter = 0 }
                Pill("Playlists", filter == 1) { LibState.filter = 1 }
            }
        }
        if (filter == 0) {
            item {
                val n = Library.favorites.size
                LibRow("Favoritos", if (n == 1) "1 faixa" else "$n faixas", { FavCover(it, 8.dp) }) { LibState.openKey = "fav" }
            }
            item {
                val n = DownloadCenter.items.size
                LibRow("Downloads", if (n == 1) "1 item" else "$n itens", { IconCover(it, Icons.Rounded.Download) }) { LibState.openKey = "dl" }
            }
        }
        items(playlists, key = { it.id }) { p ->
            LibRow(p.name, if (p.tracks.size == 1) "1 faixa" else "${p.tracks.size} faixas",
                { IconCover(it, Icons.AutoMirrored.Rounded.QueueMusic, 8.dp, p.tracks.firstOrNull()?.thumb) }) { LibState.openKey = p.id }
        }
        if (playlists.isEmpty() && filter == 1) {
            item { MutedText("Nenhuma playlist ainda. Toque em + para criar uma, ou use ⋯ em uma música → “Adicionar à playlist”.", Modifier.padding(16.dp)) }
        }
    }
    if (showNew) NameDialog("Nova playlist", "", { showNew = false }) { Library.createPlaylist(it) }
}

/** Biblioteca do celular e do tablet: quatro abas, com favoritos, histórico e downloads à mão. */
@Composable
private fun SeaLibrary() {
    var showNew by remember { mutableStateOf(false) }
    val tab = LibState.tab
    val favs = Library.favorites.toList()
    val playlists = Library.playlists.toList()
    val recent = History.recent.toList()
    val downloads = DownloadCenter.items.toList()
    fun count(n: Int, one: String, many: String) = "$n " + if (n == 1) one else many

    LazyColumn(Modifier.fillMaxSize(), contentPadding = PaddingValues(bottom = LocalListBottom.current)) {
        item {
            SeaHeader("Biblioteca", listOf(count(favs.size, "favorita", "favoritas"), count(playlists.size, "playlist", "playlists"),
                count(downloads.size, "download", "downloads")).joinToString(" · ")) {
                IconButton(onClick = { showNew = true }, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.Add, "Nova playlist", tint = Pal.TextC)
                }
            }
        }
        item {
            LazyRow(contentPadding = PaddingValues(horizontal = Space.L), horizontalArrangement = Arrangement.spacedBy(Space.S)) {
                items(LibTab.entries) { t -> SeaChip(t.label, tab == t) { LibState.tab = t } }
            }
        }
        when (tab) {
            LibTab.Favorites -> {
                if (playlists.isNotEmpty()) {
                    item { SectionTitle("Suas playlists", "Ver tudo") { LibState.tab = LibTab.Playlists } }
                    item {
                        LazyRow(contentPadding = PaddingValues(horizontal = Space.L), horizontalArrangement = Arrangement.spacedBy(Space.M)) {
                            items(playlists, key = { "pc_" + it.id }) { p -> PlaylistCard(p) { LibState.openKey = p.id } }
                        }
                    }
                }
                if (favs.isEmpty()) item { EmptySea("Toque no coração de uma música para guardá-la aqui.", "Nada por aqui ainda") }
                else {
                    item { SectionTitle("Favoritos") }
                    item { PlayActions(favs) }
                    itemsIndexed(favs, key = { _, t -> "f_" + t.id }) { i, t -> TrackRow(t, onPlay = { Player.playList(favs, i) }) }
                }
            }
            LibTab.Playlists -> {
                item { Spacer(Modifier.height(Space.S)) }
                items(playlists, key = { it.id }) { p ->
                    LibRow(p.name, count(p.tracks.size, "faixa", "faixas"),
                        { IconCover(it, Icons.AutoMirrored.Rounded.QueueMusic, 12.dp, p.tracks.firstOrNull()?.thumb) }) { LibState.openKey = p.id }
                }
                if (playlists.isEmpty()) item {
                    EmptySea("Crie uma playlist, ou use ⋯ em uma música → “Adicionar à playlist”.", "Nenhuma playlist ainda", "Nova playlist") { showNew = true }
                }
            }
            LibTab.History -> {
                if (recent.isEmpty()) item { EmptySea("As músicas que você ouvir aparecem aqui.", "Nada por aqui ainda") }
                else {
                    item { SectionTitle("Tocadas recentemente") }
                    itemsIndexed(recent, key = { _, t -> "h_" + t.id }) { i, t -> TrackRow(t, onPlay = { Player.playList(recent, i) }) }
                }
            }
            LibTab.Downloads -> {
                if (downloads.isEmpty()) item { EmptySea("Use ⋯ → Baixar em qualquer música.", "Nenhum download ainda") }
                else {
                    item { SectionTitle("Downloads", "Limpar concluídos") { DownloadCenter.clearFinished() } }
                    items(downloads, key = { "d_" + it.id }) { d -> DownloadRow(d) }
                }
            }
        }
    }
    if (showNew) NameDialog("Nova playlist", "", { showNew = false }) { Library.createPlaylist(it) }
}

/** Tocar tudo, aleatório e baixar tudo. */
@Composable
private fun PlayActions(tracks: List<Track>) {
    Row(Modifier.padding(horizontal = Space.L), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(Space.S)) {
        Button(onClick = { Player.playList(tracks, 0, false) }, colors = actionButtonColors(), modifier = Modifier.focusRing(CircleShape)) {
            Icon(Icons.Rounded.PlayArrow, null); Spacer(Modifier.width(Space.Xs)); Text("Tocar tudo")
        }
        IconButton(onClick = { Player.playShuffled(tracks) }, modifier = Modifier.focusRing(CircleShape)) {
            Icon(Icons.Rounded.Shuffle, "Aleatório", tint = Pal.Text2)
        }
        DownloadAllButton(tracks)
    }
}

@Composable
private fun PlaylistCard(p: LocalPlaylist, onClick: () -> Unit) {
    val shape = RoundedCornerShape(Radius.M)
    val type = LocalOndaType.current
    Box(Modifier.width(152.dp).height(IntrinsicSize.Min).heightIn(min = 100.dp).tapRow(shape, onClick).background(Pal.Sea2)) {
        p.tracks.firstOrNull()?.let {
            coil.compose.AsyncImage(it.thumb, null, Modifier.matchParentSize(), contentScale = androidx.compose.ui.layout.ContentScale.Crop)
        }
        Box(Modifier.matchParentSize().background(CardVeil))
        Column(Modifier.align(Alignment.BottomStart).padding(horizontal = 10.dp, vertical = Space.S)) {
            Text(p.name, style = type.item, color = Pal.TextC, maxLines = 1, overflow = TextOverflow.Ellipsis)
            Text(if (p.tracks.size == 1) "1 faixa" else "${p.tracks.size} faixas", style = type.caption, color = Pal.Text2)
        }
    }
}

/** Escurece a metade de baixo da capa, onde fica o texto: com capa branca o contraste ainda passa em AA. */
private val CardVeil = androidx.compose.ui.graphics.Brush.verticalGradient(
    0f to Pal.Abyss.copy(alpha = 0.1f), 0.5f to Pal.Abyss.copy(alpha = 0.78f), 1f to Pal.Abyss.copy(alpha = 0.92f))

@Composable
private fun PlaylistDetail(open: LocalPlaylist) {
    var rename by remember { mutableStateOf(false) }
    var confirmDelete by remember { mutableStateOf(false) }
    val tracks = open.tracks.toList()
    DetailScreen(
        title = open.name, subtitle = if (tracks.size == 1) "1 faixa" else "${tracks.size} faixas", tracks = tracks,
        cover = { IconCover(it, Icons.AutoMirrored.Rounded.QueueMusic, 10.dp, tracks.firstOrNull()?.thumb) },
        onBack = { LibState.openKey = null },
        emptyText = "Playlist vazia. Use ⋯ em uma música e escolha “Adicionar à playlist”.",
        keyPrefix = "p_",
        topActions = {
            IconButton(onClick = { rename = true }, modifier = Modifier.focusRing(CircleShape)) { Icon(Icons.Rounded.Edit, "Renomear", tint = Pal.Muted) }
            IconButton(onClick = { confirmDelete = true }, modifier = Modifier.focusRing(CircleShape)) { Icon(Icons.Rounded.Delete, "Excluir", tint = Pal.Muted) }
        },
        barActions = { DownloadAllButton(tracks) },
        extraFor = { t -> listOf("Remover da playlist" to { Library.removeFromPlaylist(open, t) }) }
    )
    if (rename) NameDialog("Renomear playlist", open.name, { rename = false }) { Library.renamePlaylist(open, it) }
    if (confirmDelete) AlertDialog(
        onDismissRequest = { confirmDelete = false },
        title = { Text("Excluir playlist?") },
        text = { Text("“${open.name}” será removida (as músicas não são apagadas de lugar nenhum).") },
        confirmButton = { TextButton(onClick = { confirmDelete = false; LibState.openKey = null; Library.deletePlaylist(open) }) { Text("Excluir") } },
        dismissButton = { TextButton(onClick = { confirmDelete = false }) { Text("Cancelar") } }
    )
}

@Composable
fun LibraryScreen() {
    when (val k = LibState.openKey) {
        null -> if (LocalForm.current.sea) SeaLibrary() else LibraryRoot()
        "fav" -> {
            val favs = Library.favorites.toList()
            DetailScreen(
                title = "Favoritos", subtitle = if (favs.size == 1) "1 faixa" else "${favs.size} faixas", tracks = favs,
                cover = { FavCover(it, 10.dp) }, onBack = { LibState.openKey = null },
                emptyText = "Toque no coração de uma música para guardá-la aqui.", keyPrefix = "f_",
                barActions = { DownloadAllButton(favs) }
            )
        }
        "dl" -> DownloadsScreen(onBack = { LibState.openKey = null })
        else -> {
            val p = Library.playlists.firstOrNull { it.id == k }
            if (p == null) LaunchedEffect(k) { LibState.openKey = null } else PlaylistDetail(p)
        }
    }
}

// ---------------------------------------------------------------- Downloads e Ajustes

@Composable
private fun DownloadRow(d: DlItem) {
    val ctx = LocalContext.current
    Column(Modifier.fillMaxWidth().padding(horizontal = 16.dp, vertical = 10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Cover(d.track.thumb, 48)
            Spacer(Modifier.width(12.dp))
            Column(Modifier.weight(1f)) {
                Text(d.track.title, maxLines = 1, overflow = TextOverflow.Ellipsis, color = Pal.TextC, fontWeight = FontWeight.Medium)
                MutedText(d.summary)
            }
            when {
                d.isActive -> IconButton(onClick = { DownloadCenter.cancel(d) }) { Icon(Icons.Rounded.Close, "Cancelar", tint = Pal.Muted) }
                d.status == DlStatus.Error || d.status == DlStatus.Canceled ->
                    IconButton(onClick = { DownloadCenter.retry(ctx, d) }) { Icon(Icons.Rounded.Refresh, "Tentar de novo", tint = Pal.Accent) }
                else -> Icon(Icons.Rounded.CheckCircle, null, tint = Pal.Accent)
            }
        }
        if (d.isActive) {
            Spacer(Modifier.height(8.dp))
            if (d.status == DlStatus.Working && d.progress > 0.01f)
                LinearProgressIndicator(progress = { d.progress }, modifier = Modifier.fillMaxWidth())
            else LinearProgressIndicator(Modifier.fillMaxWidth())
        }
        Spacer(Modifier.height(4.dp))
        Text(d.message, fontSize = 12.sp, color = if (d.status == DlStatus.Error) Pal.Coral else Pal.Muted)
    }
}

@Composable
fun DownloadsScreen(onBack: (() -> Unit)? = null) {
    val ctx = LocalContext.current
    val items = DownloadCenter.items
    Column(Modifier.fillMaxSize()) {
        Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
            if (onBack != null) IconButton(onClick = onBack, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Voltar", tint = Pal.TextC)
            }
            ScreenTitle("Downloads", Modifier.weight(1f))
            TextButton(onClick = { DownloadCenter.clearFinished() }, modifier = Modifier.padding(end = 8.dp)) { Text("Limpar concluídos") }
        }
        if (items.isEmpty())
            MutedText("Nenhum download ainda. Use ⋯ → Baixar em qualquer música.", Modifier.padding(horizontal = 16.dp))
        LazyColumn(Modifier.fillMaxSize()) {
            items(items.toList(), key = { it.id }) { d ->
                DownloadRow(d)
            }
        }
    }
}

private const val DownloadsText =
    "Áudios ficam em Música/Onda e vídeos em Filmes/Onda, e aparecem na sua galeria e no seu player de música."
private const val AboutText = "Player de música online sem conta, com favoritos e playlists guardados só no seu celular. " +
    "A música continua tocando com a tela desligada, e há controles na notificação e na tela de bloqueio."
private const val AboutBrokenText = "Se a busca ou a reprodução pararem de funcionar de repente, a fonte de áudio mudou algo: atualize o app " +
    "(a versão do extrator é definida no build)."

@Composable
fun SettingsScreen() {
    var mb by remember { mutableFloatStateOf(Prefs.cacheMb.toFloat()) }
    var used by remember { mutableLongStateOf(OndaApp.cacheSizeBytes()) }
    val ctx = LocalContext.current
    if (LocalForm.current.sea) {
        SeaSettings(mb, { mb = it }, used, { used = it })
        return
    }
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        ScreenTitle("Configurações")
        Column(Modifier.padding(horizontal = 16.dp)) {
            Text("Cache de reprodução", fontWeight = FontWeight.SemiBold, color = Pal.TextC)
            MutedText("Limite: ${mb.toInt()} MB (vale a partir da próxima vez que abrir o app)", Modifier.padding(top = 4.dp))
            Slider(value = mb, onValueChange = { mb = it }, valueRange = 100f..2000f,
                onValueChangeFinished = { Prefs.cacheMb = mb.toInt() })
            Row(verticalAlignment = Alignment.CenterVertically) {
                MutedText("Em uso: ${used / (1024 * 1024)} MB", Modifier.weight(1f))
                OutlinedButton(onClick = { OndaApp.clearMediaCache(); used = OndaApp.cacheSizeBytes(); toast(ctx, "Cache limpo") }) { Text("Limpar cache") }
            }

            Spacer(Modifier.height(28.dp))
            Text("Downloads", fontWeight = FontWeight.SemiBold, color = Pal.TextC)
            MutedText(DownloadsText, Modifier.padding(top = 4.dp))

            Spacer(Modifier.height(28.dp))
            LibrarySettingsSection()

            Spacer(Modifier.height(28.dp))
            SyncSettingsSection()

            Spacer(Modifier.height(28.dp))
            UpdateSettingsSection()

            Spacer(Modifier.height(28.dp))
            Text("Sobre o Onda", fontWeight = FontWeight.SemiBold, color = Pal.TextC)
            MutedText(AboutText, Modifier.padding(top = 4.dp))
            MutedText(AboutBrokenText, Modifier.padding(top = 8.dp, bottom = 24.dp))
        }
    }
}

/** Configurações do celular e do tablet, em cartões. As seções são as mesmas das outras telas, mais Aparência. */
@Composable
private fun SeaSettings(mb: Float, onMb: (Float) -> Unit, used: Long, onUsed: (Long) -> Unit) {
    val ctx = LocalContext.current
    val systemStill = LocalWaveScene.current.systemStill
    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState())) {
        SeaHeader("Configurações", onBack = if (LocalForm.current == Form.Phone) ({ Nav.tab = Tab.Home }) else null)
        SettingsCard {
            SettingsTitle("Aparência")
            SettingsChoice(Icons.Rounded.Waves, "Intensidade das ondas", "Calmo: detalhe · Oceano: mar no app inteiro",
                WaveIntensity.entries.map { it to it.label }, Look.intensity) { Look.intensity = it }
            SettingsSwitch(Icons.Rounded.Animation, "Reduzir movimento",
                if (systemStill) "O Android já está com as animações desligadas" else "Ondas paradas e telas sem animação",
                Look.reduceMotion || systemStill, enabled = !systemStill) { Look.reduceMotion = it }
            SettingsSwitch(Icons.Rounded.AutoAwesome, "Brilho de crista", "Realce suave no topo das ondas", Look.crestGlow) { Look.crestGlow = it }
        }
        SettingsCard {
            SettingsTitle("Cache de reprodução")
            MutedText("Limite: ${mb.toInt()} MB (vale a partir da próxima vez que abrir o app)", Modifier.padding(top = 4.dp))
            Slider(value = mb, onValueChange = onMb, valueRange = 100f..2000f, onValueChangeFinished = { Prefs.cacheMb = mb.toInt() },
                colors = SliderDefaults.colors(inactiveTrackColor = Pal.Bg3))
            Row(verticalAlignment = Alignment.CenterVertically) {
                MutedText("Em uso: ${used / (1024 * 1024)} MB", Modifier.weight(1f))
                OutlinedButton(onClick = { OndaApp.clearMediaCache(); onUsed(OndaApp.cacheSizeBytes()); toast(ctx, "Cache limpo") },
                    modifier = Modifier.focusRing(CircleShape)) { Text("Limpar cache") }
            }
        }
        SettingsCard {
            SettingsTitle("Downloads")
            MutedText(DownloadsText, Modifier.padding(top = 4.dp))
        }
        SettingsCard { LibrarySettingsSection() }
        SettingsCard { SyncSettingsSection() }
        SettingsCard { UpdateSettingsSection() }
        SettingsCard {
            SettingsTitle("Sobre o Onda")
            MutedText(AboutText, Modifier.padding(top = 4.dp))
            MutedText(AboutBrokenText, Modifier.padding(top = 8.dp))
        }
        Spacer(Modifier.height(LocalListBottom.current - 24.dp))
    }
}
