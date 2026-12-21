package com.onda.player

import androidx.compose.animation.*
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.QueueMusic
import androidx.compose.material.icons.rounded.*
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import coil.compose.AsyncImage

// Barra de baixo do celular; mini player e "Tocando agora" com ondas, usados também no tablet.

private val PhoneTabs = listOf(Tab.Home, Tab.Search, Tab.Library)
private val BarHeight = 64.dp

/** Fundo e regras comuns ao celular e ao tablet. */
@Composable
fun SeaScaffold(content: @Composable () -> Unit) {
    val scene = LocalWaveScene.current
    val covered = Nav.showNow
    val bigText = androidx.compose.ui.platform.LocalDensity.current.fontScale > 1.3f
    // Com "Tocando agora" por cima, as ondas de baixo não gastam desenho nem são lidas pelo leitor de tela.
    CompositionLocalProvider(
        LocalWaveScene provides remember(scene, covered) { scene.copy(frozen = covered) },
        LocalListBottom provides if (Player.current == null) 24.dp else if (bigText) 136.dp else 104.dp
    ) {
        Box(Modifier.fillMaxSize().then(if (covered) Modifier.clearAndSetSemantics { } else Modifier)) {
            SeaBackground()
            content()
        }
    }
}

/** Conteúdo da aba, com o mini player flutuando embaixo. */
@Composable
fun SeaContent(insets: WindowInsets, miniMargin: androidx.compose.ui.unit.Dp, content: @Composable (Tab) -> Unit) {
    Box(Modifier.fillMaxSize().windowInsetsPadding(insets)) {
        TabContent(content)
        if (Player.current != null) SeaMiniPlayer(
            onOpen = { Nav.showNow = true },
            modifier = Modifier.align(Alignment.BottomCenter).padding(miniMargin)
        )
    }
}

@Composable
fun PhoneLayout(content: @Composable (Tab) -> Unit) = SeaScaffold {
    Column(Modifier.fillMaxSize()) {
        Box(Modifier.weight(1f)) {
            SeaContent(WindowInsets.safeDrawing.only(WindowInsetsSides.Top + WindowInsetsSides.Horizontal), Space.S, content)
        }
        PhoneBar()
    }
}

@Composable
private fun TabContent(content: @Composable (Tab) -> Unit) {
    val still = reducedMotion
    val rise = with(androidx.compose.ui.platform.LocalDensity.current) { 8.dp.roundToPx() }
    AnimatedContent(
        Nav.tab, Modifier.fillMaxSize(), label = "aba",
        transitionSpec = {
            if (still) fadeIn(tween(80)) togetherWith fadeOut(tween(80))
            else (fadeIn(tween(240, easing = EaseStandard)) + slideInVertically(tween(240, easing = EaseStandard)) { rise }) togetherWith
                fadeOut(tween(120))
        }
    ) { content(it) }
}

@Composable
private fun PhoneBar() {
    Row(
        Modifier.fillMaxWidth().background(Pal.Bg0.copy(alpha = 0.94f))
            .drawBehind { drawRect(Pal.Line, size = Size(size.width, 1.dp.toPx())) }
            .windowInsetsPadding(WindowInsets.navigationBars.union(WindowInsets.displayCutout).only(WindowInsetsSides.Bottom + WindowInsetsSides.Horizontal))
    ) {
        PhoneTabs.forEach { t ->
            // Configurações abre a partir do Início.
            val on = Nav.tab == t || (t == Tab.Home && Nav.tab == Tab.Settings)
            val show by animateFloatAsState(if (on) 1f else 0f, tween(if (reducedMotion) 0 else 240, easing = EaseStandard), label = "indicador")
            val color = if (on) Pal.AccentHover else Pal.Muted
            Column(
                Modifier.weight(1f).heightIn(min = BarHeight).focusRing(RoundedCornerShape(12.dp))
                    .selectable(on, role = Role.Tab) { Nav.tab = t }
                    .drawBehind {
                        val w = 28.dp.toPx() * (0.4f + 0.6f * show)
                        drawRoundRect(SeaGradient, Offset((size.width - w) / 2, 0f), Size(w, 3.dp.toPx()), CornerRadius(1.5.dp.toPx()), alpha = show)
                    }.padding(top = Space.S, bottom = Space.Xs),
                horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center
            ) {
                Icon(t.icon, null, tint = color, modifier = Modifier.size(24.dp))
                Spacer(Modifier.height(3.dp))
                Text(t.label, style = LocalOndaType.current.micro, color = color, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
        }
    }
}

/** Linha de situação da faixa: erro, carregando ou o artista. */
private fun statusLine(t: Track): String =
    Player.error ?: if (Player.buffering) "Carregando…" else if (Player.isPlaying) t.channel
    else listOf("Pausado", t.channel).filter { it.isNotBlank() }.joinToString(" · ")

@Composable
private fun SeaMiniPlayer(onOpen: () -> Unit, modifier: Modifier = Modifier) {
    val t = Player.current ?: return
    val pos by rememberPosition(1000)
    val dur = Player.duration()
    val shape = RoundedCornerShape(18.dp)
    val type = LocalOndaType.current
    val press = remember { MutableInteractionSource() }
    val pressed by press.collectIsPressedAsState()
    Box(
        modifier.fillMaxWidth().graphicsLayer { val s = if (pressed) 0.985f else 1f; scaleX = s; scaleY = s }
            .shadow(10.dp, shape).clip(shape).background(MiniColor).border(1.dp, Pal.Crest.copy(alpha = 0.16f), shape)
    ) {
        // A onda fica abaixo do texto: nome e artista nunca passam por cima dela.
        OndaFundo(Modifier.fillMaxWidth().height(20.dp).align(Alignment.BottomCenter).alpha(0.85f), amplitude = 8f, layers = 2)
        Row(Modifier.heightIn(min = 64.dp).padding(end = Space.Xs), verticalAlignment = Alignment.CenterVertically) {
            Row(
                Modifier.weight(1f).focusRing(shape).heightIn(min = 64.dp)
                    .clickable(press, indication = null, onClickLabel = "Abrir Tocando agora", onClick = onOpen)
                    .padding(start = 10.dp, top = Space.S, bottom = 10.dp).semantics(mergeDescendants = true) { },
                verticalAlignment = Alignment.CenterVertically
            ) {
                Cover(t.thumb, 44, 12)
                Spacer(Modifier.width(10.dp))
                Column(Modifier.weight(1f)) {
                    Text(t.title, maxLines = 1, overflow = TextOverflow.Ellipsis, style = type.item, color = Pal.TextC)
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        if (Player.buffering && Player.error == null) Bubbles(Modifier.padding(end = 6.dp))
                        Text(statusLine(t), maxLines = 1, overflow = TextOverflow.Ellipsis, style = type.caption,
                            color = if (Player.error != null) Pal.Coral else Pal.Text2)
                    }
                }
            }
            if (LocalForm.current == Form.Wide) IconButton(onClick = { Player.previous() }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.Rounded.SkipPrevious, "Anterior", tint = Pal.TextC, modifier = Modifier.size(28.dp))
            }
            IconButton(onClick = { Player.togglePlay() }, modifier = Modifier.focusRing(CircleShape)) {
                PlayPauseIcon(30)
            }
            IconButton(onClick = { Player.next() }, enabled = Player.hasNext, modifier = Modifier.focusRing(CircleShape)) {
                Icon(Icons.Rounded.SkipNext, "Próxima", tint = if (Player.hasNext) Pal.TextC else Pal.TextOff, modifier = Modifier.size(28.dp))
            }
        }
        Box(Modifier.padding(horizontal = 14.dp).fillMaxWidth().height(2.dp).drawBehind {
            drawRect(Pal.GlassLine)
            if (dur > 0) drawRect(SeaGradient, size = Size(size.width * (pos.toFloat() / dur).coerceIn(0f, 1f), size.height))
        })
    }
}

private val MiniColor = Color(0xFF0D1722)

@Composable
private fun PlayPauseIcon(size: Int) = Icon(
    if (Player.isPlaying) Icons.Rounded.Pause else Icons.Rounded.PlayArrow, if (Player.isPlaying) "Pausar" else "Tocar",
    tint = Pal.TextC, modifier = Modifier.size(size.dp)
)

// ---------------------------------------------------------------- Tocando agora

/** Sobe a partir do mini player; com menos movimento, só aparece. */
@Composable
fun SeaNowPlaying(onClose: () -> Unit) {
    val still = reducedMotion
    AnimatedVisibility(
        Nav.showNow && Player.current != null,
        enter = if (still) fadeIn(tween(80)) else slideInVertically(tween(360, easing = EaseEnter)) { it } + fadeIn(tween(240)),
        exit = if (still) fadeOut(tween(80)) else slideOutVertically(tween(240, easing = EaseStandard)) { it } + fadeOut(tween(240))
    ) { NowPlayingSheet(onClose) }
}

@Composable
private fun NowPlayingSheet(onClose: () -> Unit) {
    val t = Player.current ?: return
    var showPl by remember { mutableStateOf(false) }
    var showDl by remember { mutableStateOf(false) }

    Surface(Modifier.fillMaxSize(), color = Pal.Bg0) {
        if (LocalWaveScene.current.intensity == WaveIntensity.Ocean) Box(Modifier.fillMaxSize().background(WaveVeil.OceanBackground))
        Box(Modifier.fillMaxSize()) {
            OndaFundo(Modifier.fillMaxWidth().fillMaxHeight(0.62f).align(Alignment.BottomCenter), amplitude = 16f)
            Box(Modifier.fillMaxSize().background(WaveVeil.NowPlaying))
        }
        BoxWithConstraints(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)) {
            val screen = maxHeight
            val sideCover = minOf(340.dp, maxWidth * 0.36f, maxHeight - 48.dp)
            // As colunas rolam só quando não cabem (telas baixas ou letra grande do sistema).
            if (maxWidth > maxHeight) Row(Modifier.fillMaxSize().padding(horizontal = Space.L)) {
                CloseButton(onClose)
                Box(Modifier.weight(0.85f).fillMaxHeight(), contentAlignment = Alignment.Center) {
                    NowCover(t, sideCover)
                }
                Column(
                    Modifier.weight(1f).align(Alignment.CenterVertically).verticalScroll(rememberScrollState())
                        .padding(horizontal = Space.L, vertical = Space.S)
                ) {
                    NowLabel()
                    if (screen >= 480.dp) Spacer(Modifier.height(Space.L))
                    NowDetails(t)
                    NowButtons()
                    NowActions({ showPl = true }, { showDl = true })
                }
            } else {
                val cover = if (maxWidth >= 600.dp) minOf(440.dp, maxHeight * 0.42f) else minOf(268.dp, maxWidth - 48.dp, maxHeight * 0.4f)
                Column(
                    Modifier.align(Alignment.TopCenter).widthIn(max = 640.dp).fillMaxWidth().verticalScroll(rememberScrollState())
                        .heightIn(min = screen).padding(horizontal = Space.Xl, vertical = Space.S),
                    verticalArrangement = Arrangement.SpaceBetween, horizontalAlignment = Alignment.CenterHorizontally
                ) {
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        CloseButton(onClose)
                        NowLabel(Modifier.weight(1f))
                        Spacer(Modifier.size(48.dp))
                    }
                    NowCover(t, cover)
                    NowDetails(t)
                    NowButtons()
                    NowActions({ showPl = true }, { showDl = true })
                }
            }
        }
    }
    if (showPl) AddToPlaylistDialog(t) { showPl = false }
    if (showDl) DownloadDialog(t) { showDl = false }
}

@Composable
private fun CloseButton(onClose: () -> Unit) {
    IconButton(onClick = onClose, modifier = Modifier.focusRing(CircleShape)) {
        Icon(Icons.Rounded.KeyboardArrowDown, "Fechar", tint = Pal.TextC, modifier = Modifier.size(32.dp))
    }
}

@Composable
private fun NowLabel(modifier: Modifier = Modifier) = Text(
    "TOCANDO AGORA", modifier, textAlign = androidx.compose.ui.text.style.TextAlign.Center,
    style = LocalOndaType.current.caption.copy(fontWeight = FontWeight.SemiBold, letterSpacing = 0.06.em), color = Pal.Text2
)

/** Nome, artista, favorito, situação e progresso. */
@Composable
private fun NowDetails(t: Track) {
    val type = LocalOndaType.current
    Column(Modifier.fillMaxWidth()) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                Text(t.title, style = type.playerTitle, color = Pal.TextC, maxLines = 2, overflow = TextOverflow.Ellipsis)
                Text(t.channel, style = type.body, color = Pal.Text2, maxLines = 1, overflow = TextOverflow.Ellipsis)
            }
            val fav = Library.isFavorite(t.id)
            IconButton(onClick = { Library.toggleFavorite(t) }, modifier = Modifier.focusRing(CircleShape)) {
                Icon(if (fav) Icons.Rounded.Favorite else Icons.Rounded.FavoriteBorder,
                    if (fav) "Tirar dos favoritos" else "Favoritar", tint = if (fav) Pal.Coral else Pal.Text2)
            }
        }
        Row(Modifier.heightIn(min = 22.dp), verticalAlignment = Alignment.CenterVertically) {
            if (Player.error != null) Text(Player.error!!, style = type.caption, color = Pal.Coral)
            else if (Player.buffering) { Bubbles(Modifier.padding(end = 6.dp)); Text("Carregando…", style = type.caption, color = Pal.Text2) }
        }
        SeekBar()
    }
}

@Composable
private fun NowActions(onPlaylist: () -> Unit, onDownload: () -> Unit) {
    Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceEvenly) {
        IconButton(onClick = onPlaylist, modifier = Modifier.focusRing(CircleShape)) {
            Icon(Icons.AutoMirrored.Rounded.QueueMusic, "Adicionar à playlist", tint = Pal.Text2)
        }
        IconButton(onClick = onDownload, modifier = Modifier.focusRing(CircleShape)) {
            Icon(Icons.Rounded.Download, "Baixar", tint = Pal.Text2)
        }
    }
}

@Composable
private fun NowCover(t: Track, size: androidx.compose.ui.unit.Dp) {
    val still = reducedMotion
    val shape = RoundedCornerShape(26.dp)
    val scale by animateFloatAsState(if (Player.isPlaying) 1f else 0.96f, tween(if (still) 0 else 360, easing = EaseEnter), label = "capa")
    AnimatedContent(
        t.id, Modifier.padding(vertical = Space.M).graphicsLayer { scaleX = scale; scaleY = scale }, label = "faixa",
        transitionSpec = {
            if (still) EnterTransition.None togetherWith ExitTransition.None
            else (fadeIn(tween(480, easing = EaseEnter)) + scaleIn(tween(480, easing = EaseEnter), 0.96f)) togetherWith fadeOut(tween(240))
        }
    ) { id ->
        AsyncImage(
            model = "https://i.ytimg.com/vi/$id/hqdefault.jpg", contentDescription = null, contentScale = ContentScale.Crop,
            modifier = Modifier.size(size).shadow(24.dp, shape, ambientColor = Pal.Accent, spotColor = Pal.Accent).clip(shape).background(Pal.Bg3)
        )
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun SeekBar() {
    val pos by rememberPosition(500)
    val dur = Player.duration()
    var drag by remember { mutableStateOf<Float?>(null) }
    val frac = drag ?: if (dur > 0) (pos.toFloat() / dur).coerceIn(0f, 1f) else 0f
    val at = (frac * dur).toLong()
    val type = LocalOndaType.current
    Slider(
        value = frac, onValueChange = { drag = it },
        onValueChangeFinished = { drag?.let { Player.seekTo((it * dur).toLong()) }; drag = null },
        enabled = dur > 0, modifier = Modifier.semantics { contentDescription = "Posição na música" },
        thumb = { Box(Modifier.size(20.dp), contentAlignment = Alignment.Center) { Box(Modifier.size(14.dp).clip(CircleShape).background(Pal.Foam)) } },
        track = { s ->
            Box(Modifier.fillMaxWidth().height(5.dp).clip(CircleShape).background(TrackColor).drawBehind {
                drawRect(SeaGradient, size = Size(size.width * s.value, size.height))
            })
        }
    )
    Row(Modifier.fillMaxWidth()) {
        val digits = type.caption.copy(fontFeatureSettings = "tnum")
        Text(formatTime(at / 1000), style = digits, color = Pal.Text2)
        Spacer(Modifier.weight(1f))
        if (dur > 0) Text("-" + formatTime((dur - at) / 1000), style = digits, color = Pal.Text2)
    }
}

private val TrackColor = Color(0x33F1F4F8)

@Composable
private fun NowButtons() {
    val press = remember { MutableInteractionSource() }
    val pressed by press.collectIsPressedAsState()
    Row(Modifier.fillMaxWidth().padding(vertical = Space.S), horizontalArrangement = Arrangement.SpaceBetween, verticalAlignment = Alignment.CenterVertically) {
        IconButton(onClick = { Player.toggleShuffle() }, modifier = Modifier.focusRing(CircleShape)) {
            Icon(Icons.Rounded.Shuffle, if (Player.shuffle) "Aleatório ligado" else "Aleatório desligado", tint = if (Player.shuffle) Pal.Crest else Pal.Text2)
        }
        IconButton(onClick = { Player.previous() }, modifier = Modifier.size(56.dp).focusRing(CircleShape)) {
            Icon(Icons.Rounded.SkipPrevious, "Anterior", tint = Pal.TextC, modifier = Modifier.size(36.dp))
        }
        Box(
            Modifier.focusRing(CircleShape).size(72.dp).graphicsLayer { val s = if (pressed) 0.95f else 1f; scaleX = s; scaleY = s }
                .shadow(12.dp, CircleShape, ambientColor = Pal.Action, spotColor = Pal.Action).clip(CircleShape)
                .background(if (pressed) Pal.ActionPressed else Pal.Action)
                .clickable(press, indication = null, role = Role.Button) { Player.togglePlay() },
            contentAlignment = Alignment.Center
        ) { PlayPauseIcon(40) }
        IconButton(onClick = { Player.next() }, enabled = Player.hasNext, modifier = Modifier.size(56.dp).focusRing(CircleShape)) {
            Icon(Icons.Rounded.SkipNext, "Próxima", tint = if (Player.hasNext) Pal.TextC else Pal.TextOff, modifier = Modifier.size(36.dp))
        }
        IconButton(onClick = { Player.cycleRepeat() }, modifier = Modifier.focusRing(CircleShape)) {
            Icon(if (Player.repeat == 2) Icons.Rounded.RepeatOne else Icons.Rounded.Repeat,
                when (Player.repeat) { 1 -> "Repetir todas"; 2 -> "Repetir esta"; else -> "Repetir desligado" },
                tint = if (Player.repeat != 0) Pal.Crest else Pal.Text2)
        }
    }
}
