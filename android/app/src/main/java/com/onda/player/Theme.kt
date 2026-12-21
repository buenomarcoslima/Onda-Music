package com.onda.player

import android.app.UiModeManager
import android.content.Context
import android.content.pm.PackageManager
import android.content.res.Configuration
import androidx.compose.material3.ButtonColors
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.MaterialTheme
import androidx.compose.material3.darkColorScheme
import androidx.compose.runtime.Composable
import androidx.compose.runtime.CompositionLocalProvider
import androidx.compose.runtime.compositionLocalOf
import androidx.compose.runtime.remember
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalConfiguration
import androidx.compose.ui.platform.LocalContext

/** Mesma paleta do Onda do PC: preto azulado + azul do logotipo. */
object Pal {
    val Bg0 = Color(0xFF07090D)
    val Bg1 = Color(0xFF10151D)
    val Bg2 = Color(0xFF1A212C)
    val Bg3 = Color(0xFF252E3C)
    val Line = Color(0xFF262F3D)
    val TextC = Color(0xFFF1F4F8)
    val Muted = Color(0xFF9AA6B8)
    val Accent = Color(0xFF3F8CF4)
    val AccentHover = Color(0xFF6AA8F8)
    /** Cor do texto/ícone sobre o azul (branco). */
    val AccentDark = Color(0xFFFFFFFF)
    val Coral = Color(0xFFFF6B81)

    /** Texto secundário (artista, descrição) e desabilitado. */
    val Text2 = Color(0xFFC9D3E0)
    val TextOff = Color(0xFF6B7789)

    /** Fundo de botão preenchido: com texto branco passa no contraste AA (4,87:1), o que o Accent não faz. */
    val Action = Color(0xFF2C6FD2)
    val ActionPressed = Color(0xFF2563C4)

    /** Água, da camada mais funda para a mais clara. Sea4 é o limite para ter texto branco por cima. */
    val Abyss = Color(0xFF050B10)
    val Sea0 = Color(0xFF061A26)
    val Sea1 = Color(0xFF0A2A3C)
    val Sea2 = Color(0xFF0E3B52)
    val Sea3 = Color(0xFF13536E)
    val Sea4 = Color(0xFF1A6E8F)
    val Crest = Color(0xFF7FD3F2)
    val Foam = Color(0xFFDDF2FB)

    /** Anel de foco (11,86:1 no fundo, 8,87:1 sobre a onda). */
    val Focus = Crest

    /** Superfícies translúcidas sobre as ondas. */
    val Glass = Color(0x9E07090D)
    val GlassStrong = Color(0xEB07090D)
    val GlassLine = Color(0x1AF1F4F8)
}

// A TV ainda não tem o visual de ondas: nela o botão e o foco continuam com o azul da marca.
fun actionColor(form: Form): Color = if (form == Form.Tv) Pal.Accent else Pal.Action
fun focusColor(form: Form): Color = if (form == Form.Tv) Pal.Accent else Pal.Focus

/** Cores dos botões preenchidos. */
@Composable
fun actionButtonColors(): ButtonColors =
    if (LocalForm.current == Form.Tv) ButtonDefaults.buttonColors()
    else ButtonDefaults.buttonColors(
        containerColor = Pal.Action, contentColor = Pal.AccentDark,
        disabledContainerColor = Pal.Bg2, disabledContentColor = Pal.TextOff
    )

/** Formato de tela: celular, tablet/janela larga ou TV (controle remoto). */
enum class Form { Phone, Wide, Tv }

val LocalForm = compositionLocalOf { Form.Phone }

fun isTv(ctx: Context): Boolean {
    val ui = ctx.getSystemService(Context.UI_MODE_SERVICE) as? UiModeManager
    return ui?.currentModeType == Configuration.UI_MODE_TYPE_TELEVISION ||
        !ctx.packageManager.hasSystemFeature(PackageManager.FEATURE_TOUCHSCREEN)
}

@Composable
fun OndaTheme(content: @Composable () -> Unit) {
    val ctx = LocalContext.current
    val cfg = LocalConfiguration.current
    val tv = remember { isTv(ctx) }
    val form = when {
        tv -> Form.Tv
        cfg.screenWidthDp >= 600 -> Form.Wide
        else -> Form.Phone
    }
    CompositionLocalProvider(LocalForm provides form, LocalOndaType provides ondaType(form)) {
        MaterialTheme(
            colorScheme = darkColorScheme(
                primary = Pal.Accent, onPrimary = Pal.AccentDark,
                secondary = Pal.Accent, onSecondary = Pal.AccentDark,
                background = Pal.Bg0, onBackground = Pal.TextC,
                surface = Pal.Bg1, onSurface = Pal.TextC,
                surfaceVariant = Pal.Bg2, onSurfaceVariant = Pal.Muted,
                surfaceContainer = Pal.Bg1, surfaceContainerHigh = Pal.Bg2,
                outline = Pal.Line, error = Pal.Coral
            ),
            content = content
        )
    }
}
