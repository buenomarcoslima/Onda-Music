package com.onda.player

import androidx.compose.animation.core.*
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.clickable
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.toggleable
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.automirrored.rounded.ArrowBack
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.heading
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.Dp
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em

// Peças do visual de ondas, do celular e do tablet. A TV não passa por aqui.

/** Telas que já usam o visual de ondas. */
val Form.sea: Boolean get() = this != Form.Tv

/** Tela baixa (celular deitado): cabeçalhos e menu encolhem para sobrar lista. */
val shortScreen: Boolean
    @Composable get() = androidx.compose.ui.platform.LocalConfiguration.current.screenHeightDp < 480

/** Espaço livre no fim das listas (maior quando o mini player flutua sobre elas). */
val LocalListBottom = compositionLocalOf { 24.dp }

/** Verdadeiro quando o app ou o sistema pede menos movimento. */
val reducedMotion: Boolean
    @Composable get() = LocalWaveScene.current.still

val EaseStandard = CubicBezierEasing(0.2f, 0f, 0f, 1f)
val EaseEnter = CubicBezierEasing(0.16f, 1f, 0.3f, 1f)

val SeaGradient = Brush.horizontalGradient(listOf(Pal.Accent, Pal.Crest))

/** Fundo do app: liso no Calmo; degradê de mar com ondas no Oceano. */
@Composable
fun SeaBackground(modifier: Modifier = Modifier) {
    if (LocalWaveScene.current.intensity != WaveIntensity.Ocean) return
    Box(modifier.fillMaxSize().background(WaveVeil.OceanBackground)) {
        // 0.42 (o conceito usa 0.55): acima disso o texto cinza das listas fica abaixo de 4,5:1 na crista.
        // Sem a barra de baixo (telas largas), as listas chegam à parte mais clara do mar: suaviza mais.
        val strength = if (LocalForm.current == Form.Wide) 0.24f else 0.42f
        OndaFundo(Modifier.fillMaxWidth().fillMaxHeight(0.46f).align(Alignment.BottomCenter).alpha(strength), amplitude = 10f)
    }
}

/** Cabeçalho de tela com ondas na base. */
@Composable
fun SeaHeader(
    title: String, subtitle: String? = null, onBack: (() -> Unit)? = null,
    actions: @Composable RowScope.() -> Unit = {}
) {
    val ocean = LocalWaveScene.current.intensity == WaveIntensity.Ocean
    val short = shortScreen
    val height = when {
        short -> 96.dp
        LocalForm.current == Form.Wide -> 150.dp
        onBack != null -> 112.dp
        else -> if (ocean) 156.dp else 136.dp
    }
    val type = LocalOndaType.current
    SeaBand(Modifier.heightIn(min = height), waveTop = if (ocean) 0.dp else 34.dp) {
        Column(Modifier.padding(start = if (onBack != null) Space.Xs else Space.L, end = Space.S, top = if (short) 0.dp else Space.S, bottom = if (short) Space.M else Space.Xl)) {
            Row(Modifier.heightIn(min = 48.dp), verticalAlignment = Alignment.CenterVertically) {
                if (onBack != null) {
                    IconButton(onClick = onBack, modifier = Modifier.focusRing(CircleShape)) {
                        Icon(Icons.AutoMirrored.Rounded.ArrowBack, "Voltar", tint = Pal.TextC)
                    }
                    Spacer(Modifier.width(Space.S))
                }
                Text(title, Modifier.weight(1f).semantics { heading() }, style = type.screenTitle, color = Pal.TextC)
                actions()
            }
            if (subtitle != null) Text(subtitle, style = type.caption, color = Pal.Text2)
        }
    }
}

/** Faixa com ondas e véu atrás do conteúdo. Cresce junto com o texto. */
@Composable
fun SeaBand(modifier: Modifier = Modifier, waveTop: Dp = 34.dp, content: @Composable BoxScope.() -> Unit) {
    Box(modifier.fillMaxWidth().clipToBounds()) {
        OndaFundo(Modifier.matchParentSize().padding(top = waveTop))
        Box(Modifier.matchParentSize().background(WaveVeil.Header))
        content()
    }
}

/** Filtro ou aba em pílula. */
@Composable
fun SeaChip(label: String, selected: Boolean, onClick: () -> Unit) {
    Box(
        Modifier.focusRing(CircleShape).heightIn(min = 48.dp)
            .selectable(selected, role = Role.Tab, onClick = onClick, interactionSource = null, indication = null),
        contentAlignment = Alignment.Center
    ) {
        Box(
            Modifier.heightIn(min = 40.dp).clip(CircleShape).background(if (selected) ChipOn else Pal.Bg2)
                .border(1.dp, if (selected) Pal.Accent.copy(alpha = 0.7f) else Pal.Line, CircleShape)
                .padding(horizontal = 14.dp, vertical = Space.S),
            contentAlignment = Alignment.Center
        ) { Text(label, style = LocalOndaType.current.caption, color = if (selected) Pal.TextC else Pal.Text2, maxLines = 1) }
    }
}

private val ChipOn = androidx.compose.ui.graphics.Color(0xFF0F2038)

/** Três bolhas de "carregando". Com menos movimento, ficam paradas. */
@Composable
fun Bubbles(modifier: Modifier = Modifier) {
    val still = reducedMotion
    val phase = if (still) null else rememberInfiniteTransition(label = "bolhas")
        .animateFloat(0f, 3f, infiniteRepeatable(tween(1200, easing = LinearEasing)), label = "bolhas")
    Row(modifier.clearAndSetSemantics { }, horizontalArrangement = Arrangement.spacedBy(5.dp)) {
        repeat(3) { i ->
            Box(Modifier.size(7.dp).graphicsLayer {
                alpha = if (phase == null) 0.7f else if (phase.value.toInt() == i) 1f else 0.4f
            }.clip(CircleShape).background(Pal.Crest))
        }
    }
}

/** Linhas de faixa ainda sem conteúdo, enquanto a busca responde. */
@Composable
fun SkeletonRows(count: Int = 4) {
    val still = reducedMotion
    val pulse = if (still) null else rememberInfiniteTransition(label = "esqueleto")
        .animateFloat(0.55f, 1f, infiniteRepeatable(tween(1200), RepeatMode.Reverse), label = "esqueleto")
    Column(Modifier.clearAndSetSemantics { }.graphicsLayer { alpha = pulse?.value ?: 0.8f }) {
        repeat(count) { i ->
            Row(Modifier.padding(horizontal = Space.L, vertical = Space.S), verticalAlignment = Alignment.CenterVertically) {
                Box(Modifier.size(48.dp).clip(RoundedCornerShape(12.dp)).background(Pal.Bg2))
                Spacer(Modifier.width(Space.M))
                Column(verticalArrangement = Arrangement.spacedBy(Space.S)) {
                    Box(Modifier.width(if (i % 2 == 0) 180.dp else 140.dp).height(12.dp).clip(CircleShape).background(Pal.Bg2))
                    Box(Modifier.width(100.dp).height(10.dp).clip(CircleShape).background(Pal.Bg2))
                }
            }
        }
    }
}

/** Lista vazia: mar em repouso, uma frase e, se houver, uma ação. */
@Composable
fun EmptySea(text: String, title: String? = null, action: String? = null, onAction: () -> Unit = {}) {
    val shape = RoundedCornerShape(Radius.M)
    val type = LocalOndaType.current
    Box(
        Modifier.padding(horizontal = Space.L, vertical = Space.M).widthIn(max = 680.dp).fillMaxWidth().clip(shape)
            .background(Brush.verticalGradient(listOf(Pal.Bg2, Pal.Sea0)))
    ) {
        OndaFundo(Modifier.fillMaxWidth().height(72.dp).align(Alignment.BottomCenter), amplitude = 12f, layers = 2)
        Column(
            Modifier.fillMaxWidth().padding(start = Space.L, end = Space.L, top = Space.Xl, bottom = 60.dp),
            horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(Space.S)
        ) {
            if (title != null) Text(title, style = type.section, color = Pal.TextC, textAlign = TextAlign.Center)
            Text(text, style = type.body, color = Pal.Text2, textAlign = TextAlign.Center)
            if (action != null) Button(onClick = onAction, colors = actionButtonColors(), modifier = Modifier.focusRing(CircleShape)) { Text(action) }
        }
    }
}

// ---------------------------------------------------------------- Configurações

/** Título de seção em Configurações: maiúsculas pequenas no visual de ondas, negrito nos demais. */
@Composable
fun SettingsTitle(text: String) {
    val type = LocalOndaType.current
    if (LocalForm.current.sea) Text(text.uppercase(), Modifier.semantics { heading() },
        style = type.caption.copy(fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold, letterSpacing = 0.04.em), color = Pal.Muted)
    else Text(text, fontWeight = androidx.compose.ui.text.font.FontWeight.SemiBold, color = Pal.TextC)
}

@Composable
fun SettingsCard(content: @Composable ColumnScope.() -> Unit) {
    val shape = RoundedCornerShape(18.dp)
    Column(
        Modifier.padding(start = Space.L, end = Space.L, bottom = Space.L).widthIn(max = 680.dp).fillMaxWidth().clip(shape)
            .background(Pal.Bg1.copy(alpha = 0.86f)).border(1.dp, Pal.Line, shape).padding(Space.L)
    ) { CompositionLocalProvider(LocalMutedSize provides LocalOndaType.current.body.fontSize) { content() } }
}

@Composable
private fun SettingsLabel(icon: ImageVector, title: String, text: String, modifier: Modifier = Modifier) {
    val type = LocalOndaType.current
    Row(modifier, verticalAlignment = Alignment.CenterVertically) {
        Box(Modifier.size(36.dp).clip(RoundedCornerShape(Radius.S)).background(Pal.Accent.copy(alpha = 0.14f)), contentAlignment = Alignment.Center) {
            Icon(icon, null, tint = Pal.AccentHover, modifier = Modifier.size(20.dp))
        }
        Spacer(Modifier.width(Space.M))
        Column(Modifier.weight(1f)) {
            Text(title, style = type.item, color = Pal.TextC)
            Text(text, style = type.caption, color = Pal.Muted)
        }
    }
}

/** Ajuste de ligar e desligar; a linha inteira responde ao toque. */
@Composable
fun SettingsSwitch(icon: ImageVector, title: String, text: String, checked: Boolean, enabled: Boolean = true, onChange: (Boolean) -> Unit) {
    val shape = RoundedCornerShape(Radius.S)
    Row(
        Modifier.fillMaxWidth().focusRing(shape).clip(shape)
            .toggleable(checked, enabled = enabled, role = Role.Switch, onValueChange = onChange)
            .heightIn(min = 56.dp).padding(vertical = Space.S),
        verticalAlignment = Alignment.CenterVertically
    ) {
        SettingsLabel(icon, title, text, Modifier.weight(1f))
        Spacer(Modifier.width(Space.M))
        Switch(checked, onCheckedChange = null, enabled = enabled, colors = SwitchDefaults.colors(
            checkedTrackColor = Pal.Action, checkedThumbColor = Pal.AccentDark,
            uncheckedTrackColor = Pal.Bg3, uncheckedThumbColor = Pal.Text2, uncheckedBorderColor = Pal.Bg3
        ))
    }
}

/** Escolha entre poucas opções, lado a lado. */
@Composable
fun <T> SettingsChoice(icon: ImageVector, title: String, text: String, options: List<Pair<T, String>>, selected: T, onSelect: (T) -> Unit) {
    SettingsLabel(icon, title, text, Modifier.fillMaxWidth().padding(vertical = Space.S))
    Row(
        Modifier.fillMaxWidth().padding(bottom = Space.S).clip(CircleShape).background(Pal.Bg2)
            .border(1.dp, Pal.Line, CircleShape).padding(Space.Xs)
    ) {
        options.forEach { (value, label) ->
            val on = value == selected
            Box(
                Modifier.weight(1f).focusRing(CircleShape).clip(CircleShape).background(if (on) Pal.Action else androidx.compose.ui.graphics.Color.Transparent)
                    .selectable(on, role = Role.RadioButton, onClick = { onSelect(value) }).heightIn(min = 48.dp).padding(horizontal = Space.S),
                contentAlignment = Alignment.Center
            ) { Text(label, style = LocalOndaType.current.item, color = if (on) Pal.AccentDark else Pal.Text2, maxLines = 1, overflow = TextOverflow.Ellipsis) }
        }
    }
}
