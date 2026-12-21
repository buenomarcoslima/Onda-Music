package com.onda.player

import android.os.Bundle
import androidx.activity.ComponentActivity
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.Text
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.alpha
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.dp

/** Tela interna para ver as ondas em cada lugar onde vão entrar. Só existe na versão de teste. */
class WavesTestActivity : ComponentActivity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        setContent { OndaTheme { WavesTest() } }
    }
}

@Composable
internal fun WavesTest(
    startIntensity: WaveIntensity = WaveIntensity.Calm, startPlaying: Boolean = true,
    startReduce: Boolean = false, startSaver: Boolean = false
) {
    var intensity by remember { mutableStateOf(startIntensity) }
    var playing by remember { mutableStateOf(startPlaying) }
    var reduce by remember { mutableStateOf(startReduce) }
    var saver by remember { mutableStateOf(startSaver) }
    val type = LocalOndaType.current

    WaveDriver(playing, intensity, reduce, saver) {
        Box(Modifier.fillMaxSize().background(Pal.Bg0)) {
            if (intensity == WaveIntensity.Ocean) {
                Box(Modifier.fillMaxSize().background(WaveVeil.OceanBackground))
                OndaFundo(Modifier.fillMaxWidth().fillMaxHeight(0.55f).align(Alignment.BottomCenter).alpha(0.55f), amplitude = 10f)
            }
            Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).windowInsetsPadding(WindowInsets.safeDrawing)) {
                Box(Modifier.fillMaxWidth().height(if (intensity == WaveIntensity.Ocean) 156.dp else 136.dp)) {
                    OndaFundo(Modifier.fillMaxSize().padding(top = if (intensity == WaveIntensity.Ocean) 0.dp else 34.dp))
                    Box(Modifier.fillMaxSize().background(WaveVeil.Header))
                    Column(Modifier.padding(horizontal = Space.L, vertical = Space.M)) {
                        Text("Cabeçalho", style = type.screenTitle, color = Pal.TextC)
                        Text(if (playing) "Tocando" else "Pausado", style = type.caption, color = Pal.Text2)
                    }
                }
                Row(Modifier.padding(horizontal = Space.L, vertical = Space.S), horizontalArrangement = Arrangement.spacedBy(Space.S)) {
                    WaveIntensity.entries.forEach { w -> Pill(w.label, intensity == w) { intensity = w } }
                    Pill(if (playing) "Pausar" else "Tocar", false) { playing = !playing }
                }
                Row(Modifier.padding(horizontal = Space.L, vertical = Space.S), horizontalArrangement = Arrangement.spacedBy(Space.S)) {
                    Pill("Reduzir movimento", reduce) { reduce = !reduce }
                    Pill("Econômico", saver) { saver = !saver }
                }

                Label("Mini player")
                val mini = RoundedCornerShape(18.dp)
                Box(Modifier.padding(horizontal = Space.S).fillMaxWidth().height(64.dp).clip(mini)
                    .background(Pal.GlassStrong).border(1.dp, Pal.Crest.copy(alpha = 0.16f), mini)) {
                    OndaFundo(Modifier.fillMaxWidth().height(26.dp).align(Alignment.BottomCenter).alpha(0.85f), amplitude = 6f, layers = 2)
                    Column(Modifier.padding(start = Space.L, top = Space.S)) {
                        Text("Título da faixa", style = type.item, color = Pal.TextC)
                        Text("Artista", style = type.caption, color = Pal.Text2)
                    }
                }

                Label("Tocando agora")
                Box(Modifier.fillMaxWidth().height(420.dp).background(Pal.Bg0)) {
                    OndaFundo(Modifier.fillMaxWidth().fillMaxHeight(0.62f).align(Alignment.BottomCenter), amplitude = 16f)
                    Box(Modifier.fillMaxSize().background(WaveVeil.NowPlaying))
                    Column(Modifier.align(Alignment.Center).padding(Space.Xl).fillMaxWidth()) {
                        Text("Título da faixa", style = type.playerTitle, color = Pal.TextC)
                        Text("Artista", style = type.body, color = Pal.Text2)
                    }
                }
                Spacer(Modifier.height(Space.Xxl))
            }
        }
    }
}

@Composable
private fun Label(text: String) {
    Text(text, style = LocalOndaType.current.section, color = Pal.TextC,
        modifier = Modifier.padding(start = Space.L, top = Space.Xl, bottom = Space.S))
}
