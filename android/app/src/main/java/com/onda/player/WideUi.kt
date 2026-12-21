package com.onda.player

import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.tween
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.drawBehind
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.res.painterResource
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

// Tablet e celular deitado: menu lateral estreito e o mesmo conteúdo do celular, com mais largura.

@Composable
fun SeaWideLayout(content: @Composable (Tab) -> Unit) = SeaScaffold {
    Row(Modifier.fillMaxSize()) {
        SideRail()
        SeaContent(
            WindowInsets.safeDrawing.only(WindowInsetsSides.Vertical + WindowInsetsSides.End),
            miniMargin = if (shortScreen) Space.S else Space.L, content
        )
    }
}

/** Alarga com letra grande, para os nomes caberem. */
private val railWidth
    @Composable get() = if (androidx.compose.ui.platform.LocalDensity.current.fontScale > 1.3f) 124.dp else 92.dp

@Composable
private fun SideRail() {
    val short = shortScreen
    Column(
        Modifier.fillMaxHeight().background(Pal.Bg0.copy(alpha = 0.6f))
            .drawBehind { val w = 1.dp.toPx(); drawRect(Pal.Line, Offset(size.width - w, 0f), Size(w, size.height)) }
            .windowInsetsPadding(WindowInsets.safeDrawing.only(WindowInsetsSides.Vertical + WindowInsetsSides.Start))
            .width(railWidth).verticalScroll(rememberScrollState()).padding(vertical = if (short) Space.S else Space.L),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.spacedBy(6.dp)
    ) {
        if (!short) Image(painterResource(R.drawable.logo_onda), null, Modifier.padding(bottom = Space.S).size(40.dp))
        Tab.entries.forEach { RailItem(it) }
    }
}

@Composable
private fun RailItem(tab: Tab) {
    val on = Nav.tab == tab
    val shape = RoundedCornerShape(Radius.M)
    val show by animateFloatAsState(if (on) 1f else 0f, tween(if (reducedMotion) 0 else 240, easing = EaseStandard), label = "indicador")
    val color = if (on) Pal.TextC else Pal.Muted
    Column(
        Modifier.width(railWidth - 12.dp).focusRing(shape).clip(shape).background(if (on) Pal.Accent.copy(alpha = 0.14f) else Color.Transparent)
            .selectable(on, role = Role.Tab) { Nav.tab = tab }
            .drawBehind {
                val h = 32.dp.toPx() * show
                drawRoundRect(Pal.Crest, Offset(0f, (size.height - h) / 2), Size(3.dp.toPx(), h), CornerRadius(1.5.dp.toPx()), alpha = show)
            }.heightIn(min = if (shortScreen) 56.dp else 64.dp).padding(horizontal = Space.Xs, vertical = Space.S),
        horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center
    ) {
        Icon(tab.icon, null, tint = color, modifier = Modifier.size(26.dp))
        Spacer(Modifier.height(3.dp))
        Text(tab.label, style = LocalOndaType.current.micro, color = color, maxLines = 1, overflow = TextOverflow.Ellipsis)
    }
}
