package com.onda.player

import android.net.Uri
import androidx.media3.common.AudioAttributes
import androidx.media3.common.C
import androidx.media3.common.Player as M3Player
import androidx.media3.common.util.UnstableApi
import androidx.media3.datasource.DataSpec
import androidx.media3.datasource.DefaultDataSource
import androidx.media3.datasource.DefaultHttpDataSource
import androidx.media3.datasource.ResolvingDataSource
import androidx.media3.datasource.cache.CacheDataSource
import androidx.media3.exoplayer.ExoPlayer
import androidx.media3.exoplayer.source.DefaultMediaSourceFactory
import androidx.media3.session.MediaSession
import androidx.media3.session.MediaSessionService
import java.io.IOException

/**
 * Reprodução em segundo plano com notificação e controles na tela de bloqueio.
 * Cada faixa entra na fila como "onda://ID"; o endereço real do YouTube só é obtido
 * na hora de tocar (os links expiram), pelo resolvedor abaixo.
 */
@UnstableApi
class PlaybackService : MediaSessionService() {
    private var session: MediaSession? = null

    override fun onCreate() {
        super.onCreate()
        val http = DefaultHttpDataSource.Factory()
            .setUserAgent(UA)
            .setAllowCrossProtocolRedirects(true)
            .setConnectTimeoutMs(20_000)
            .setReadTimeoutMs(30_000)

        val resolving = ResolvingDataSource.Factory(DefaultDataSource.Factory(this, http)) { spec -> resolve(spec) }

        val cached = CacheDataSource.Factory()
            .setCache(OndaApp.mediaCache())
            .setUpstreamDataSourceFactory(resolving)
            .setFlags(CacheDataSource.FLAG_IGNORE_CACHE_ON_ERROR)

        val player = ExoPlayer.Builder(this)
            .setMediaSourceFactory(DefaultMediaSourceFactory(cached))
            .setAudioAttributes(
                AudioAttributes.Builder()
                    .setContentType(C.AUDIO_CONTENT_TYPE_MUSIC)
                    .setUsage(C.USAGE_MEDIA)
                    .build(),
                true
            )
            .setHandleAudioBecomingNoisy(true)
            .setWakeMode(C.WAKE_MODE_NETWORK)
            .build()

        player.shuffleModeEnabled = Prefs.shuffle
        player.repeatMode = when (Prefs.repeat) {
            1 -> M3Player.REPEAT_MODE_ALL
            2 -> M3Player.REPEAT_MODE_ONE
            else -> M3Player.REPEAT_MODE_OFF
        }
        session = MediaSession.Builder(this, player).build()
    }

    private fun resolve(spec: DataSpec): DataSpec {
        if (spec.uri.scheme != "onda") return spec
        val id = spec.uri.toString().removePrefix("onda://")
        val url = try {
            Yt.audioUrlBlocking(id)
        } catch (e: Exception) {
            throw IOException(e.message ?: "Falha ao obter o áudio", e)
        }
        return spec.withUri(Uri.parse(url))
    }

    override fun onGetSession(controllerInfo: MediaSession.ControllerInfo): MediaSession? = session

    override fun onTaskRemoved(rootIntent: android.content.Intent?) {
        val p = session?.player
        if (p == null || !p.playWhenReady || p.mediaItemCount == 0) stopSelf()
    }

    override fun onDestroy() {
        session?.run {
            player.release()
            release()
        }
        session = null
        super.onDestroy()
    }
}
