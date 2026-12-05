package com.onda.player

import android.app.Application
import androidx.media3.common.util.UnstableApi
import androidx.media3.database.StandaloneDatabaseProvider
import androidx.media3.datasource.cache.LeastRecentlyUsedCacheEvictor
import androidx.media3.datasource.cache.SimpleCache
import okhttp3.OkHttpClient
import org.schabi.newpipe.extractor.NewPipe
import org.schabi.newpipe.extractor.localization.ContentCountry
import org.schabi.newpipe.extractor.localization.Localization
import java.io.File
import java.util.concurrent.TimeUnit

@UnstableApi
class OndaApp : Application() {
    override fun onCreate() {
        super.onCreate()
        app = this
        Prefs.init(this)
        Library.init(this)
        History.init(this)
        NewPipe.init(OkDownloader(http), Localization("pt", "BR"), ContentCountry("BR"))
        Player.connect(this)
    }

    companion object {
        lateinit var app: OndaApp
            private set

        val http: OkHttpClient by lazy {
            OkHttpClient.Builder()
                .connectTimeout(20, TimeUnit.SECONDS)
                .readTimeout(30, TimeUnit.SECONDS)
                .followRedirects(true)
                .build()
        }

        private var cache: SimpleCache? = null

        @Synchronized
        fun mediaCache(): SimpleCache {
            cache?.let { return it }
            val dir = File(app.cacheDir, "media")
            val c = SimpleCache(
                dir,
                LeastRecentlyUsedCacheEvictor(Prefs.cacheMb.toLong() * 1024 * 1024),
                StandaloneDatabaseProvider(app)
            )
            cache = c
            return c
        }

        /** Limpa o cache de reprodução (a próxima faixa será baixada de novo). */
        @Synchronized
        fun clearMediaCache() {
            cache?.let { c -> c.keys.toList().forEach { k -> try { c.removeResource(k) } catch (_: Exception) { } } }
        }

        fun cacheSizeBytes(): Long = cache?.cacheSpace ?: 0L
    }
}
