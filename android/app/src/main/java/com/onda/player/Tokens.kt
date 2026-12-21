package com.onda.player

import androidx.compose.runtime.Immutable
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.ui.text.TextStyle
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.em
import androidx.compose.ui.unit.sp

/** Espaçamentos do visual de ondas (base 4). */
object Space {
    val Xs = 4.dp
    val S = 8.dp
    val M = 12.dp
    val L = 16.dp
    val Xl = 24.dp
    val Xxl = 32.dp
    val Xxxl = 48.dp
}

/** Raios de canto do visual de ondas. */
object Radius {
    val S = 10.dp
    val M = 16.dp
    val L = 24.dp
}

/** Tamanhos de texto do visual de ondas, sempre com a fonte do sistema. */
@Immutable
data class OndaType(
    val screenTitle: TextStyle,
    val playerTitle: TextStyle,
    val section: TextStyle,
    val item: TextStyle,
    val body: TextStyle,
    val caption: TextStyle,
    val micro: TextStyle
)

private fun style(size: Int, line: Int, weight: FontWeight, title: Boolean = false) = TextStyle(
    fontSize = size.sp, lineHeight = line.sp, fontWeight = weight,
    letterSpacing = if (title) (-0.01).em else 0.em
)

private val PhoneType = OndaType(
    screenTitle = style(28, 32, FontWeight.SemiBold, title = true),
    playerTitle = style(22, 28, FontWeight.Bold, title = true),
    section = style(18, 24, FontWeight.SemiBold, title = true),
    item = style(15, 20, FontWeight.SemiBold),
    body = style(15, 22, FontWeight.Normal),
    caption = style(13, 18, FontWeight.Normal),
    micro = style(11, 14, FontWeight.Medium)
)

/** No tablet os textos sobem um degrau; legenda e rótulo de aba ficam iguais. */
private val WideType = PhoneType.copy(
    screenTitle = style(32, 36, FontWeight.SemiBold, title = true),
    playerTitle = style(26, 32, FontWeight.Bold, title = true),
    section = style(20, 26, FontWeight.SemiBold, title = true),
    item = style(16, 22, FontWeight.SemiBold),
    body = style(16, 24, FontWeight.Normal)
)

fun ondaType(form: Form): OndaType = if (form == Form.Phone) PhoneType else WideType

val LocalOndaType = compositionLocalOf { PhoneType }
