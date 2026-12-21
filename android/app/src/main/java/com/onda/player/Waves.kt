package com.onda.player

import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.IntentFilter
import android.database.ContentObserver
import android.os.Handler
import android.os.Looper
import android.os.PowerManager
import android.provider.Settings
import androidx.compose.animation.Crossfade
import androidx.compose.animation.core.tween
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.draw.drawWithCache
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.graphics.drawscope.withTransform
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalInspectionMode
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.unit.dp
import androidx.core.content.ContextCompat
import androidx.lifecycle.Lifecycle
import androidx.lifecycle.compose.LocalLifecycleOwner
import androidx.lifecycle.repeatOnLifecycle
import kotlinx.coroutines.delay
import kotlin.math.PI
import kotlin.math.exp
import kotlin.math.floor
import kotlin.math.sin

/** Calmo: ondas como detalhe. Oceano: mar no app inteiro. */
enum class WaveIntensity(val label: String) { Calm("Calmo"), Ocean("Oceano") }

/** Ajustes de aparência escolhidos pelo usuário. */
object Look {
    private var intensityState by mutableStateOf(Prefs.waveIntensity)
    private var reduceState by mutableStateOf(Prefs.reduceMotion)

    var intensity: WaveIntensity
        get() = intensityState
        set(v) { intensityState = v; Prefs.waveIntensity = v }

    /** Soma-se ao ajuste do sistema: basta um dos dois pedir para as ondas pararem. */
    var reduceMotion: Boolean
        get() = reduceState
        set(v) { reduceState = v; Prefs.reduceMotion = v }

    private var glowState by mutableStateOf(Prefs.crestGlow)
    /** Realça a linha no topo das ondas. */
    var crestGlow: Boolean
        get() = glowState
        set(v) { glowState = v; Prefs.crestGlow = v }
}

// ---------------------------------------------------------------- Desenho das camadas

/** Uma camada de água. As alturas são em 1/200 da altura do bloco, como no conceito. */
internal class WaveLayer(
    val top: Color, val bottom: Color, val topAlpha: Float,
    /** Voltas por [WAVE_PERIOD_S] segundos; o sinal é o sentido. */
    val speed: Float,
    val amp: Float, val phase: Float, val crest: Float
)

internal class WaveProfile(val amplitude: Float, val layers: List<WaveLayer>) {
    /** Só as [n] camadas da frente (0 = todas). */
    fun front(n: Int) = if (n <= 0 || n >= layers.size) this else WaveProfile(amplitude, layers.takeLast(n))
}

private const val WAVE_PERIOD_S = 52.0
private const val UNITS = 200f
private const val CURVE_STEPS = 80

private val CalmWaves = WaveProfile(0.62f, listOf(
    WaveLayer(Pal.Sea1, Pal.Sea0, 0.92f, -0.75f, 1f, 0f, 0f),
    WaveLayer(Pal.Sea2, Pal.Sea1, 0.90f, 1f, 1.15f, 1.9f, 0.35f)
))

private val OceanWaves = WaveProfile(1f, listOf(
    WaveLayer(Pal.Sea1, Pal.Sea0, 0.92f, -0.7f, 1f, 0f, 0f),
    WaveLayer(Pal.Sea2, Pal.Sea1, 0.90f, 0.95f, 1.15f, 1.7f, 0.25f),
    WaveLayer(Pal.Sea3, Pal.Sea2, 0.90f, -1.3f, 1.3f, 3.1f, 0.5f),
    WaveLayer(Pal.Sea4, Pal.Sea3, 0.82f, 1.7f, 1.1f, 4.6f, 0.8f)
))

/** Economia de bateria: no máximo duas camadas. */
private val OceanSaverWaves = OceanWaves.front(2)

internal fun waveProfile(intensity: WaveIntensity, saver: Boolean) = when {
    intensity == WaveIntensity.Calm -> CalmWaves
    saver -> OceanSaverWaves
    else -> OceanWaves
}

/** Curva que se repete a cada volta ([x] de 0 a 1), para o laço não mostrar emenda. */
internal fun waveCurve(x: Float, phase: Float): Float {
    val t = 2 * PI * x
    return (sin(t + phase) + 0.42 * sin(2 * t + phase * 1.7) + 0.16 * sin(3 * t + phase * 0.6)).toFloat()
}

/** Deslocamento da camada em larguras do bloco, sempre em [-1, 0). */
internal fun waveOffset(index: Int, speed: Float, time: Double): Float {
    val turns = -index * 0.27 + speed * time / WAVE_PERIOD_S
    val f = (turns - floor(turns)).toFloat()
    return if (f >= 1f) -1f else f - 1f
}

// ---------------------------------------------------------------- Relógio (um só para todas as ondas)

/** Tempo e altura das ondas. Os valores mudam a cada quadro e só são lidos na fase de desenho. */
@Stable
internal class WaveClock {
    /** Avisa o desenho de que há um quadro novo. */
    var frame by mutableLongStateOf(0L); private set
    /** Quantas ondas estão na tela; sem nenhuma, o relógio não roda. */
    var users by mutableIntStateOf(0)

    var time = 0.0; private set
    /** 0 = pausada, 1 = tocando. */
    var energy = 0f; private set
    private var speed = IDLE_SPEED
    private var idle = 0f

    /** Avança [dt] segundos. Devolve false quando as ondas já pararam e não há mais o que animar. */
    fun step(dt: Float, playing: Boolean): Boolean {
        val target = if (playing) 1f else 0f
        energy += (target - energy) * ease(dt, if (playing) ATTACK_S else DECAY_S)
        idle = if (playing) 0f else idle + dt
        val speedTarget = if (playing) 1f else if (idle < IDLE_LIMIT_S) IDLE_SPEED else 0f
        speed += (speedTarget - speed) * ease(dt, 1f)
        time += (dt * speed).toDouble()
        frame++
        return playing || idle < IDLE_LIMIT_S || speed > 0.01f
    }

    suspend fun run(playing: Boolean, saver: Boolean) {
        val minStep = if (saver) SAVER_FRAME_NS else FULL_FRAME_NS
        var last = withFrameNanos { it }
        while (true) {
            if (saver) delay(SAVER_WAIT_MS)
            val now = withFrameNanos { it }
            if (now - last < minStep) continue
            val dt = ((now - last) / 1e9f).coerceAtMost(0.1f)
            last = now
            if (!step(dt, playing)) return
        }
    }

    private fun ease(dt: Float, tau: Float) = 1f - exp(-dt / tau)

    companion object {
        const val ATTACK_S = 0.22f
        const val DECAY_S = 0.6f
        const val IDLE_SPEED = 0.4f
        /** Pausado por mais que isto, o mar para de vez (poupa bateria). */
        const val IDLE_LIMIT_S = 120f
        // Um pouco abaixo de 1/60 e 1/30 s, para a variação entre quadros não pular um a mais.
        private const val FULL_FRAME_NS = 14_600_000L
        private const val SAVER_FRAME_NS = 31_000_000L
        private const val SAVER_WAIT_MS = 20L
    }
}

@Immutable
internal data class WaveScene(
    val clock: WaveClock, val intensity: WaveIntensity, val still: Boolean, val saver: Boolean,
    val glow: Boolean = false, val systemStill: Boolean = false,
    /** Cobertas por outra tela: param de redesenhar, sem mudar de altura. */
    val frozen: Boolean = false
)

/** Sem [WaveDriver] acima (prévia, TV), as ondas ficam paradas. */
internal val LocalWaveScene = staticCompositionLocalOf { WaveScene(WaveClock(), WaveIntensity.Calm, still = true, saver = false) }

@Immutable
private data class SystemMotion(val animationsOff: Boolean, val powerSave: Boolean)

/** Ajustes do sistema que mexem nas ondas, atualizados enquanto a tela existe. */
@Composable
private fun rememberSystemMotion(): SystemMotion {
    val ctx = LocalContext.current.applicationContext
    fun read() = SystemMotion(
        animationsOff = Settings.Global.getFloat(ctx.contentResolver, Settings.Global.ANIMATOR_DURATION_SCALE, 1f) == 0f,
        powerSave = (ctx.getSystemService(Context.POWER_SERVICE) as? PowerManager)?.isPowerSaveMode == true
    )
    var motion by remember { mutableStateOf(read()) }
    DisposableEffect(ctx) {
        val observer = object : ContentObserver(Handler(Looper.getMainLooper())) {
            override fun onChange(selfChange: Boolean) { motion = read() }
        }
        val receiver = object : BroadcastReceiver() {
            override fun onReceive(c: Context, i: Intent) { motion = read() }
        }
        ctx.contentResolver.registerContentObserver(Settings.Global.getUriFor(Settings.Global.ANIMATOR_DURATION_SCALE), false, observer)
        ContextCompat.registerReceiver(ctx, receiver, IntentFilter(PowerManager.ACTION_POWER_SAVE_MODE_CHANGED), ContextCompat.RECEIVER_NOT_EXPORTED)
        motion = read()
        onDispose {
            ctx.contentResolver.unregisterContentObserver(observer)
            ctx.unregisterReceiver(receiver)
        }
    }
    return motion
}

/** Move todas as ondas de [content] com um relógio só, que para quando o app sai da frente. */
@Composable
fun WaveDriver(
    playing: Boolean,
    intensity: WaveIntensity = Look.intensity,
    reduceMotion: Boolean = Look.reduceMotion,
    forceSaver: Boolean = false,
    crestGlow: Boolean = Look.crestGlow,
    content: @Composable () -> Unit
) {
    val system = rememberSystemMotion()
    val clock = remember { WaveClock() }
    val still = reduceMotion || system.animationsOff || LocalInspectionMode.current
    val saver = forceSaver || system.powerSave
    val scene = remember(clock, intensity, still, saver, crestGlow, system) {
        WaveScene(clock, intensity, still, saver, crestGlow, system.animationsOff)
    }
    val visible = clock.users > 0
    val lifecycle = LocalLifecycleOwner.current.lifecycle
    LaunchedEffect(lifecycle, playing, still, saver, visible) {
        if (!still && visible) lifecycle.repeatOnLifecycle(Lifecycle.State.RESUMED) { clock.run(playing, saver) }
    }
    CompositionLocalProvider(LocalWaveScene provides scene, content = content)
}

/**
 * Ondas de fundo, só decorativas. Ocupam o [modifier] inteiro, com a água na parte de baixo.
 * [amplitude] é em 1/200 da altura do bloco; [layers] limita às camadas da frente (0 = todas).
 * Texto por cima precisa de um véu: ver [WaveVeil].
 */
@Composable
fun OndaFundo(modifier: Modifier = Modifier, amplitude: Float = 9f, layers: Int = 0) {
    val scene = LocalWaveScene.current
    val clock = scene.clock
    DisposableEffect(clock) { clock.users++; onDispose { clock.users-- } }
    Crossfade(
        waveProfile(scene.intensity, scene.saver), modifier.clearAndSetSemantics { },
        animationSpec = tween(if (scene.still) 0 else 600), label = "ondas"
    ) { profile ->
        val shown = remember(profile, layers) { profile.front(layers) }
        Box(Modifier.fillMaxSize().clipToBounds().waves(shown, amplitude, scene))
    }
}

/** Os caminhos são criados uma vez por tamanho; por quadro só mudam posição e escala. */
private fun Modifier.waves(profile: WaveProfile, amplitude: Float, scene: WaveScene) = drawWithCache {
    val clock = scene.clock
    val still = scene.still
    val crestColor = if (scene.glow) Pal.Crest else Pal.Foam
    val crestBoost = if (scene.glow) 2.4f else 1f
    val w = size.width
    val h = size.height
    val unit = h / UNITS
    val floorY = h * 1.2f
    val layers = profile.layers
    val stroke = Stroke(1.4.dp.toPx())
    val areas = ArrayList<Path>(layers.size)
    val crests = ArrayList<Path>(layers.size)
    val brushes = ArrayList<Brush>(layers.size)
    layers.forEachIndexed { i, l ->
        val amp = amplitude * profile.amplitude * l.amp
        val base = 78f + i * 22f
        // Duas voltas lado a lado: ao deslizar uma largura, a borda nunca aparece.
        val crest = Path()
        for (s in 0..CURVE_STEPS * 2) {
            val x = s.toFloat() / CURVE_STEPS
            val y = (base + amp * waveCurve(x, l.phase)) * unit
            if (s == 0) crest.moveTo(0f, y) else crest.lineTo(x * w, y)
        }
        crests.add(crest)
        areas.add(Path().apply { addPath(crest); lineTo(2 * w, floorY); lineTo(0f, floorY); close() })
        brushes.add(Brush.verticalGradient(listOf(l.top.copy(alpha = l.topAlpha), l.bottom), (base - amp) * unit, floorY))
    }
    val ground = Offset(0f, h)
    onDrawBehind {
        if (!scene.frozen) clock.frame
        val energy = if (still) 0.4f else clock.energy
        val height = if (still) 0.74f else 0.55f + 0.45f * energy
        for (i in layers.indices) {
            val l = layers[i]
            withTransform({
                translate(left = waveOffset(i, l.speed, clock.time) * w)
                scale(1f, height, ground)
            }) {
                drawPath(areas[i], brushes[i])
                if (l.crest > 0f) drawPath(crests[i], crestColor, alpha = (0.14f + 0.1f * energy) * l.crest * crestBoost, style = stroke)
            }
        }
    }
}

/** Véus escuros entre a onda e o texto. */
object WaveVeil {
    private fun veil(a: Float) = Pal.Bg0.copy(alpha = a)
    val Header = Brush.verticalGradient(0f to veil(0f), 0.45f to veil(0.15f), 1f to veil(0.9f))
    val NowPlaying = Brush.verticalGradient(0f to veil(0.55f), 0.3f to veil(0f), 0.7f to veil(0.35f), 1f to veil(0.86f))
    /** Fundo do app no modo Oceano. */
    val OceanBackground = Brush.verticalGradient(listOf(Pal.Abyss, Pal.Sea0, Color(0xFF082434)))
}
