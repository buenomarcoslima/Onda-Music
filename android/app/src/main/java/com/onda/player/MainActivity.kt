package com.onda.player

import android.Manifest
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.core.content.ContextCompat
import coil.compose.AsyncImage
import kotlinx.coroutines.delay

enum class Tab(val label: String, val icon: ImageVector) {
    Home("Início", Icons.Rounded.Home),
    Search("Buscar", Icons.Rounded.Search),
    Library("Biblioteca", Icons.Rounded.LibraryMusic),
    Settings("Ajustes", Icons.Rounded.Settings)
}

/** Navegação global (as telas podem mandar o usuário para outra aba). */
object Nav {
    var tab by mutableStateOf(Tab.Home)
    var showNow by mutableStateOf(false)
}

class MainActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        handleIntent(intent)
        setContent { OndaTheme { Root() } }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleIntent(intent)
    }

    /** Link de vídeo compartilhado (ou aberto pelo navegador) cai direto na busca. */
    private fun handleIntent(i: Intent?) {
        val text = when (i?.action) {
            Intent.ACTION_SEND -> i.getStringExtra(Intent.EXTRA_TEXT)
            Intent.ACTION_VIEW -> i.dataString
            else -> null
        } ?: return
        val url = Regex("""https?://\S+""").find(text)?.value ?: text
        SearchState.query = url
        SearchState.submit()
        Nav.tab = Tab.Search
    }
}

@Composable
private fun Root() {
    val ctx = androidx.compose.ui.platform.LocalContext.current
    val form = LocalForm.current
    val tab = Nav.tab

    val notifPermission = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { }
    LaunchedEffect(Unit) {
        if (Build.VERSION.SDK_INT >= 33 &&
            ContextCompat.checkSelfPermission(ctx, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) notifPermission.launch(Manifest.permission.POST_NOTIFICATIONS)
    }
    // Atualização: em segundo plano, no máximo uma consulta a cada 24 h, sem travar a abertura.
    LaunchedEffect(Unit) { delay(1500); Updater.startupCheck(ctx) }

    // Botão voltar: fecha "Tocando agora", sai de listas abertas e por fim volta ao Início.
    BackHandler(enabled = Nav.showNow) { Nav.showNow = false }
    BackHandler(enabled = !Nav.showNow && tab == Tab.Search && SearchState.opened != null) { SearchState.opened = null }
    BackHandler(enabled = !Nav.showNow && tab == Tab.Library && LibState.openKey != null) { LibState.openKey = null }
    BackHandler(
        enabled = !Nav.showNow && tab != Tab.Home &&
            !(tab == Tab.Search && SearchState.opened != null) && !(tab == Tab.Library && LibState.openKey != null)
    ) { Nav.tab = Tab.Home }

    Box(Modifier.fillMaxSize().background(Pal.Bg0)) {
        if (form == Form.Phone) PhoneLayout() else WideLayout(form)
        if (Nav.showNow && Player.current != null) NowPlaying(onClose = { Nav.showNow = false })
        else if (Nav.showNow) Nav.showNow = false
        if (Updater.showDialog) UpdateDialog()
    }
}

@Composable
private fun Content(tab: Tab) {
    when (tab) {
        Tab.Home -> HomeScreen()
        Tab.Search -> SearchScreen()
        Tab.Library -> LibraryScreen()
        Tab.Settings -> SettingsScreen()
    }
}

// ---------------------------------------------------------------- Celular: barra embaixo

@Composable
private fun PhoneLayout() {
    Scaffold(
        containerColor = Pal.Bg0,
        bottomBar = {
            Column {
                if (Player.current != null) MiniPlayer(onOpen = { Nav.showNow = true })
                NavigationBar(containerColor = Pal.Bg1) {
                    Tab.entries.forEach { t ->
                        NavigationBarItem(
                            selected = Nav.tab == t, onClick = { Nav.tab = t },
                            icon = { Icon(t.icon, t.label) },
                            label = { Text(t.label, fontSize = 11.sp, maxLines = 1) },
                            colors = NavigationBarItemDefaults.colors(
                                selectedIconColor = Pal.AccentDark, selectedTextColor = Pal.Accent,
                                indicatorColor = Pal.Action, unselectedIconColor = Pal.Muted, unselectedTextColor = Pal.Muted
                            )
                        )
                    }
                }
            }
        }
    ) { pad ->
        Box(Modifier.padding(pad).fillMaxSize()) { Content(Nav.tab) }
    }
}

// ---------------------------------------------------------------- Tablet e TV: barra lateral

@Composable
private fun SideItem(tab: Tab, selected: Boolean, expanded: Boolean, modifier: Modifier = Modifier) {
    val shape = RoundedCornerShape(10.dp)
    Row(
        modifier.fillMaxWidth().padding(horizontal = 8.dp, vertical = 2.dp)
            .focusRing(shape).clip(shape)
            .background(if (selected) SideSelected else androidx.compose.ui.graphics.Color.Transparent)
            .clickable { Nav.tab = tab }
            .padding(horizontal = 12.dp, vertical = if (expanded) 14.dp else 10.dp),
        verticalAlignment = Alignment.CenterVertically,
        horizontalArrangement = if (expanded) Arrangement.Start else Arrangement.Center
    ) {
        Icon(tab.icon, tab.label, tint = if (selected) Pal.Accent else Pal.Muted, modifier = Modifier.size(if (expanded) 28.dp else 26.dp))
        if (expanded) {
            Spacer(Modifier.width(16.dp))
            Text(tab.label, fontSize = 18.sp, fontWeight = if (selected) FontWeight.Bold else FontWeight.Medium,
                color = if (selected) Pal.TextC else Pal.Muted)
        }
    }
}

private val SideSelected = androidx.compose.ui.graphics.Color(0x1FFFFFFF)

@Composable
private fun WideLayout(form: Form) {
    val tv = form == Form.Tv
    val firstFocus = remember { FocusRequester() }
    LaunchedEffect(Unit) { if (tv) { delay(300); runCatching { firstFocus.requestFocus() } } }

    Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing).padding(if (tv) 12.dp else 0.dp)) {
        Row(Modifier.weight(1f).fillMaxWidth()) {
            Column(
                Modifier.width(if (tv) 240.dp else 96.dp).fillMaxHeight()
                    .clip(RoundedCornerShape(12.dp)).background(Pal.Bg1).padding(vertical = 12.dp)
            ) {
                Row(Modifier.padding(horizontal = 16.dp, vertical = 8.dp), verticalAlignment = Alignment.CenterVertically,
                    horizontalArrangement = if (tv) Arrangement.Start else Arrangement.Center) {
                    Image(painterResource(R.drawable.logo_onda), "Onda", Modifier.size(if (tv) 36.dp else 40.dp))
                    if (tv) { Spacer(Modifier.width(12.dp)); Text("Onda", fontSize = 22.sp, fontWeight = FontWeight.Bold, color = Pal.TextC) }
                }
                Spacer(Modifier.height(8.dp))
                Tab.entries.forEach { t ->
                    SideItem(t, Nav.tab == t, tv, if (Nav.tab == t) Modifier.focusRequester(firstFocus) else Modifier)
                }
            }
            Spacer(Modifier.width(8.dp))
            Box(
                Modifier.weight(1f).fillMaxHeight().clip(RoundedCornerShape(12.dp))
                    .background(Pal.Bg1).padding(horizontal = if (tv) 24.dp else 8.dp)
            ) { Content(Nav.tab) }
        }
        if (Player.current != null) {
            Spacer(Modifier.height(8.dp))
            Box(Modifier.clip(RoundedCornerShape(12.dp))) { MiniPlayer(onOpen = { Nav.showNow = true }) }
        }
    }
}

// ---------------------------------------------------------------- Player

@Composable
private fun rememberPosition(intervalMs: Long): State<Long> {
    val pos = remember { mutableLongStateOf(Player.position()) }
    LaunchedEffect(Player.current?.id, Player.isPlaying) {
        while (true) {
            pos.longValue = Player.position()
            delay(intervalMs)
        }
    }
    return pos
}

@Composable
private fun MiniPlayer(onOpen: () -> Unit) {
    val t = Player.current ?: return
    val form = LocalForm.current
    val pos by rememberPosition(1000)
    val dur = Player.duration()
    val coverSize = if (form == Form.Tv) 56 else 44
    Column(Modifier.fillMaxWidth().background(Pal.Bg2)) {
        if (dur > 0) LinearProgressIndicator(
            progress = { (pos.toFloat() / dur).coerceIn(0f, 1f) },
            modifier = Modifier.fillMaxWidth().height(2.dp), color = Pal.Accent, trackColor = Pal.Line
        ) else Spacer(Modifier.height(2.dp))
        Row(Modifier.padding(start = 12.dp, end = 4.dp, top = 6.dp, bottom = 6.dp), verticalAlignment = Alignment.CenterVertically) {
            Row(
                Modifier.weight(1f).focusRing(RoundedCornerShape(8.dp)).clip(RoundedCornerShape(8.dp)).clickable(onClick = onOpen),
                verticalAlignment = Alignment.CenterVertically
            ) {
                Cover(t.thumb, coverSize, 6)
                Spacer(Modifier.width(12.dp))
                Column(Modifier.weight(1f)) {
                    Text(t.title, maxLines = 1, overflow = TextOverflow.Ellipsis, color = Pal.TextC, fontSize = 14.sp, fontWeight = FontWeight.SemiBold)
                    Text(Player.error ?: if (Player.buffering) "Carregando…" else t.channel, maxLines = 1, overflow = TextOverflow.Ellipsis,
                        color = if (Player.error != null) Pal.Coral else Pal.Muted, fontSize = 12.sp)
                }
            }
            if (form != Form.Phone) {
                IconButton(onClick = { Player.previous() }, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.SkipPrevious, "Anterior", tint = Pal.TextC)
                }
            }
            IconButton(onClick = { Player.togglePlay() }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(if (Player.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, "Tocar/Pausar", tint = Pal.TextC, modifier = Modifier.size(30.dp))
            }
            IconButton(onClick = { Player.next() }, enabled = Player.hasNext, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.Rounded.SkipNext, "Próxima", tint = if (Player.hasNext) Pal.TextC else Pal.Line)
            }
        }
    }
}

/** Barra de progresso, botões de controle e ações (favoritar, playlist, baixar). */
@Composable
private fun NowControls(t: Track, onPlaylist: () -> Unit, onDownload: () -> Unit) {
    val form = LocalForm.current
    val pos by rememberPosition(500)
    val dur = Player.duration()
    var drag by remember { mutableStateOf<Float?>(null) }
    val fav = Library.isFavorite(t.id)
    val playFocus = remember { FocusRequester() }
    LaunchedEffect(Unit) { if (form == Form.Tv) { delay(300); runCatching { playFocus.requestFocus() } } }

    Column(Modifier.fillMaxWidth()) {
        val frac = drag ?: if (dur > 0) (pos.toFloat() / dur).coerceIn(0f, 1f) else 0f
        Slider(
            value = frac, onValueChange = { drag = it },
            onValueChangeFinished = { drag?.let { Player.seekTo((it * dur).toLong()) }; drag = null },
            enabled = dur > 0,
            colors = SliderDefaults.colors(thumbColor = Pal.Accent, activeTrackColor = Pal.Accent, inactiveTrackColor = Pal.Line)
        )
        Row(Modifier.fillMaxWidth()) {
            MutedText(formatTime(((drag ?: frac) * dur).toLong() / 1000))
            Spacer(Modifier.weight(1f))
            MutedText(if (dur > 0) formatTime(dur / 1000) else "")
        }

        Spacer(Modifier.height(8.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
            IconButton(onClick = { Player.toggleShuffle() }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.Rounded.Shuffle, "Aleatório", tint = if (Player.shuffle) Pal.Accent else Pal.Muted)
            }
            IconButton(onClick = { Player.previous() }, modifier = Modifier.size(56.dp).focusRing(CircleShape)) {
                Icon(Icons.Rounded.SkipPrevious, "Anterior", tint = Pal.TextC, modifier = Modifier.size(36.dp))
            }
            Box(
                Modifier.focusRequester(playFocus).focusRing(CircleShape).size(68.dp).clip(CircleShape)
                    .background(actionColor(form)).clickable { Player.togglePlay() },
                contentAlignment = Alignment.Center
            ) {
                Icon(if (Player.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, "Tocar/Pausar",
                    tint = Pal.AccentDark, modifier = Modifier.size(40.dp))
            }
            IconButton(onClick = { Player.next() }, enabled = Player.hasNext, modifier = Modifier.size(56.dp).focusRing(CircleShape)) {
                Icon(Icons.Rounded.SkipNext, "Próxima", tint = if (Player.hasNext) Pal.TextC else Pal.Line, modifier = Modifier.size(36.dp))
            }
            IconButton(onClick = { Player.cycleRepeat() }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(if (Player.repeat == 2) Icons.Rounded.RepeatOne else Icons.Rounded.Repeat, "Repetir",
                    tint = if (Player.repeat != 0) Pal.Accent else Pal.Muted)
            }
        }
        Spacer(Modifier.height(8.dp))
        Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly, verticalAlignment = Alignment.CenterVertically) {
            if (form == Form.Tv) {
                // O controle remoto não arrasta a barra: botões de pular 10 s.
                IconButton(onClick = { Player.seekBy(-10_000L) }, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.Replay10, "Voltar 10 segundos", tint = Pal.Muted)
                }
                IconButton(onClick = { Player.seekBy(10_000L) }, modifier = Modifier.focusRing(CircleShape)) {
                    Icon(Icons.Rounded.Forward10, "Avançar 10 segundos", tint = Pal.Muted)
                }
            }
            IconButton(onClick = { Library.toggleFavorite(t) }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(if (fav) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder, "Favoritar", tint = if (fav) Pal.Coral else Pal.Muted)
            }
            IconButton(onClick = onPlaylist, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.AutoMirrored.Rounded.QueueMusic, "Adicionar à playlist", tint = Pal.Muted)
            }
            IconButton(onClick = onDownload, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.Rounded.Download, "Baixar", tint = Pal.Muted)
            }
        }
    }
}

@Composable
private fun NowInfo(t: Track) {
    Column(Modifier.fillMaxWidth()) {
        Text(t.title, fontSize = 20.sp, fontWeight = FontWeight.SemiBold, color = Pal.TextC, maxLines = 2, overflow = TextOverflow.Ellipsis,
            modifier = Modifier.fillMaxWidth())
        Text(t.channel, fontSize = 14.sp, color = Pal.Muted, maxLines = 1, overflow = TextOverflow.Ellipsis, modifier = Modifier.fillMaxWidth())
        if (Player.error != null) Text(Player.error!!, color = Pal.Coral, fontSize = 12.sp, modifier = Modifier.fillMaxWidth().padding(top = 4.dp))
        else if (Player.buffering) Text("Carregando…", color = Pal.Muted, fontSize = 12.sp, modifier = Modifier.fillMaxWidth().padding(top = 4.dp))
    }
}

@Composable
private fun NowPlaying(onClose: () -> Unit) {
    val t = Player.current ?: return
    var showPl by remember { mutableStateOf(false) }
    var showDl by remember { mutableStateOf(false) }

    Surface(Modifier.fillMaxSize(), color = Pal.Bg0) {
        BoxWithConstraints(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.systemBars)) {
            val landscape = maxWidth > maxHeight
            Column(Modifier.fillMaxSize().padding(horizontal = 24.dp), horizontalAlignment = Alignment.CenterHorizontally) {
                Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                    IconButton(onClick = onClose, modifier = Modifier.focusRing(CircleShape)) {
                        Icon(Icons.Rounded.KeyboardArrowDown, "Fechar", tint = Pal.TextC, modifier = Modifier.size(32.dp))
                    }
                    Spacer(Modifier.weight(1f))
                    Text("Tocando agora", color = Pal.Muted, fontSize = 13.sp)
                    Spacer(Modifier.weight(1f))
                    Spacer(Modifier.size(48.dp))
                }
                if (landscape) {
                    // TV e celular deitado: capa à esquerda, controles à direita.
                    Row(Modifier.weight(1f).fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        AsyncImage(
                            model = "https://i.ytimg.com/vi/${t.id}/hqdefault.jpg", contentDescription = null, contentScale = ContentScale.Crop,
                            modifier = Modifier.fillMaxHeight().padding(vertical = 8.dp).aspectRatio(1f).clip(RoundedCornerShape(20.dp)).background(Pal.Bg3)
                        )
                        Spacer(Modifier.width(32.dp))
                        Column(Modifier.weight(1f), verticalArrangement = Arrangement.Center) {
                            NowInfo(t)
                            Spacer(Modifier.height(12.dp))
                            NowControls(t, onPlaylist = { showPl = true }, onDownload = { showDl = true })
                        }
                    }
                } else {
                    Spacer(Modifier.weight(0.4f))
                    AsyncImage(
                        model = "https://i.ytimg.com/vi/${t.id}/hqdefault.jpg", contentDescription = null, contentScale = ContentScale.Crop,
                        modifier = Modifier.fillMaxWidth().aspectRatio(1f).clip(RoundedCornerShape(20.dp)).background(Pal.Bg3)
                    )
                    Spacer(Modifier.weight(0.5f))
                    NowInfo(t)
                    Spacer(Modifier.height(12.dp))
                    NowControls(t, onPlaylist = { showPl = true }, onDownload = { showDl = true })
                    Spacer(Modifier.weight(0.3f))
                }
            }
        }
    }
    if (showPl) AddToPlaylistDialog(t) { showPl = false }
    if (showDl) DownloadDialog(t) { showDl = false }
}
