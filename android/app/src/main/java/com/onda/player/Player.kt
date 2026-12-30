package com.onda.player

import android.content.ComponentName
import android.content.Context
import android.net.Uri
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.ContextCompat
import androidx.media3.common.MediaItem
import androidx.media3.common.MediaMetadata
import androidx.media3.common.PlaybackException
import androidx.media3.common.Player as M3Player
import androidx.media3.session.MediaController
import androidx.media3.session.SessionToken

/** Lado da interface: conversa com o PlaybackService e expõe o estado ao Compose. */
object Player {
    private var controller: MediaController? = null
    private val known = HashMap<String, Track>()
    private var failStreak = 0
    private var lastRecorded: String? = null

    // ---- histórico: a faixa conta como ouvida depois de 30 s tocando (ou quase inteira, se for mais curta).
    // Mede o tempo pelos eventos de tocar/pausar; um único aviso agendado confere quando chega a hora.
    private val handler = android.os.Handler(android.os.Looper.getMainLooper())
    private var listenedMs = 0L
    private var playingSince = 0L     // 0 = parado
    private var counted = false
    private var listening: Track? = null
    private val checkListened = Runnable { checkListened() }

    private fun now() = android.os.SystemClock.elapsedRealtime()
    private fun listenedTotal() = listenedMs + if (playingSince > 0) now() - playingSince else 0
    private fun needMs(t: Track) = if (t.duration > 0) minOf(30_000L, maxOf(1_000L, t.duration * 1000L - 1000L)) else 30_000L

    private fun startListening(t: Track) {
        listening = t; listenedMs = 0; counted = false
        playingSince = if (isPlaying) now() else 0
        scheduleCheck()
    }

    private fun onPlayingChanged(playing: Boolean) {
        if (playing) { if (playingSince == 0L) playingSince = now() }
        else if (playingSince > 0) { listenedMs += now() - playingSince; playingSince = 0 }
        scheduleCheck()
    }

    private fun scheduleCheck() {
        handler.removeCallbacks(checkListened)
        val t = listening ?: return
        if (!counted && playingSince > 0) handler.postDelayed(checkListened, maxOf(0L, needMs(t) - listenedTotal()))
    }

    private fun checkListened() {
        val t = listening ?: return
        if (counted) return
        if (listenedTotal() >= needMs(t)) { counted = true; History.recordPlay(t) } else scheduleCheck()
    }

    var current by mutableStateOf<Track?>(null); private set
    var isPlaying by mutableStateOf(false); private set
    var buffering by mutableStateOf(false); private set
    var shuffle by mutableStateOf(Prefs.shuffle); private set
    var repeat by mutableStateOf(Prefs.repeat); private set
    var error by mutableStateOf<String?>(null); private set
    var hasNext by mutableStateOf(false); private set

    private val listener = object : M3Player.Listener {
        override fun onIsPlayingChanged(playing: Boolean) {
            isPlaying = playing
            onPlayingChanged(playing)
            if (playing) { failStreak = 0; error = null }
        }
        override fun onPlaybackStateChanged(state: Int) {
            buffering = state == M3Player.STATE_BUFFERING
            syncCurrent()
        }
        override fun onMediaItemTransition(item: MediaItem?, reason: Int) {
            error = null
            // Repetir a mesma faixa conta como outra reprodução.
            if (reason == M3Player.MEDIA_ITEM_TRANSITION_REASON_REPEAT) lastRecorded = null
            syncCurrent()
        }
        override fun onTimelineChanged(timeline: androidx.media3.common.Timeline, reason: Int) { syncCurrent() }
        override fun onShuffleModeEnabledChanged(on: Boolean) { shuffle = on; Prefs.shuffle = on; syncCurrent() }
        override fun onRepeatModeChanged(mode: Int) {
            repeat = when (mode) { M3Player.REPEAT_MODE_ALL -> 1; M3Player.REPEAT_MODE_ONE -> 2; else -> 0 }
            Prefs.repeat = repeat
            syncCurrent()
        }
        override fun onPlayerError(e: PlaybackException) {
            val c = controller ?: return
            val id = c.currentMediaItem?.mediaId
            if (id != null) Yt.forgetUrl(id)   // o link pode ter expirado
            error = id?.let { Yt.failureReason(it) } ?: when (e.errorCode) {
                PlaybackException.ERROR_CODE_IO_NETWORK_CONNECTION_FAILED,
                PlaybackException.ERROR_CODE_IO_NETWORK_CONNECTION_TIMEOUT -> "Sem conexão com a internet."
                else -> "Não foi possível tocar esta faixa."
            }
            failStreak++
            if (failStreak < 3 && c.hasNextMediaItem()) {
                c.seekToNextMediaItem(); c.prepare(); c.play()
            }
        }
    }

    fun connect(ctx: Context) {
        val app = ctx.applicationContext
        val token = SessionToken(app, ComponentName(app, PlaybackService::class.java))
        val f = MediaController.Builder(app, token).buildAsync()
        f.addListener({
            try {
                val c = f.get()
                controller = c
                c.addListener(listener)
                if (c.mediaItemCount == 0) {
                    c.shuffleModeEnabled = Prefs.shuffle
                    c.repeatMode = when (Prefs.repeat) { 1 -> M3Player.REPEAT_MODE_ALL; 2 -> M3Player.REPEAT_MODE_ONE; else -> M3Player.REPEAT_MODE_OFF }
                }
                isPlaying = c.isPlaying
                syncCurrent()
            } catch (_: Exception) { }
        }, ContextCompat.getMainExecutor(app))
    }

    private fun syncCurrent() {
        val c = controller ?: return
        val id = c.currentMediaItem?.mediaId
        current = id?.let { known[it] }
        current?.let { t ->
            if (t.id != lastRecorded) { lastRecorded = t.id; startListening(t) }
        }
        hasNext = c.hasNextMediaItem() || c.repeatMode != M3Player.REPEAT_MODE_OFF
    }

    private fun item(t: Track): MediaItem {
        known[t.id] = t
        return MediaItem.Builder()
            .setMediaId(t.id)
            .setUri("onda://${t.id}")
            .setMediaMetadata(
                MediaMetadata.Builder()
                    .setTitle(t.title)
                    .setArtist(t.channel)
                    .setArtworkUri(Uri.parse(t.thumb))
                    .build()
            ).build()
    }

    /** Substitui a fila e começa a tocar em [start]. */
    fun playList(tracks: List<Track>, start: Int = 0, shuffleOn: Boolean? = null) {
        val c = controller ?: return
        if (tracks.isEmpty()) return
        failStreak = 0; error = null
        if (shuffleOn != null) c.shuffleModeEnabled = shuffleOn
        c.setMediaItems(tracks.map { item(it) }, start.coerceIn(0, tracks.lastIndex), 0L)
        c.prepare()
        c.play()
    }

    fun playOne(t: Track) = playList(listOf(t), 0)

    fun playShuffled(tracks: List<Track>) {
        if (tracks.isEmpty()) return
        playList(tracks, tracks.indices.random(), true)
    }

    fun togglePlay() {
        val c = controller ?: return
        if (c.mediaItemCount == 0) return
        if (c.isPlaying) c.pause() else { if (c.playbackState == M3Player.STATE_IDLE) c.prepare(); c.play() }
    }

    fun next() { controller?.let { if (it.hasNextMediaItem()) it.seekToNextMediaItem() } }
    fun previous() {
        val c = controller ?: return
        if (c.currentPosition > 3000 || !c.hasPreviousMediaItem()) c.seekTo(0) else c.seekToPreviousMediaItem()
    }
    fun seekTo(ms: Long) { controller?.seekTo(ms) }
    fun seekBy(deltaMs: Long) {
        val c = controller ?: return
        val d = c.duration
        val target = c.currentPosition + deltaMs
        c.seekTo(if (d > 0) target.coerceIn(0L, d) else target.coerceAtLeast(0L))
    }
    fun position(): Long = controller?.currentPosition ?: 0L
    fun duration(): Long = controller?.duration?.takeIf { it > 0 } ?: ((current?.duration ?: 0) * 1000L)

    fun toggleShuffle() { controller?.let { it.shuffleModeEnabled = !it.shuffleModeEnabled } }
    fun cycleRepeat() {
        val c = controller ?: return
        c.repeatMode = when (c.repeatMode) {
            M3Player.REPEAT_MODE_OFF -> M3Player.REPEAT_MODE_ALL
            M3Player.REPEAT_MODE_ALL -> M3Player.REPEAT_MODE_ONE
            else -> M3Player.REPEAT_MODE_OFF
        }
    }

    /** Insere logo depois da faixa atual. */
    fun playNext(t: Track) {
        val c = controller ?: return
        if (c.mediaItemCount == 0) { playOne(t); return }
        c.addMediaItem(c.currentMediaItemIndex + 1, item(t))
    }
}
