package com.onda.player

import android.app.UiModeManager
import android.content.Context
import android.content.pm.PackageManager
import android.content.res.Configuration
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
}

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
    CompositionLocalProvider(LocalForm provides form) {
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
