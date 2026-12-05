package com.onda.player

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.ContentValues
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.MediaCodec
import android.media.MediaExtractor
import android.media.MediaFormat as AndroidMediaFormat
import android.media.MediaMuxer
import android.os.IBinder
import android.provider.MediaStore
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import okhttp3.Request
import java.io.File
import java.io.IOException
import java.nio.ByteBuffer

enum class DlStatus { Queued, Working, Done, Error, Canceled }

/** height = 0 → áudio; height > 0 → vídeo naquela resolução (-1 = melhor disponível). */
data class DlRequest(val video: Boolean, val height: Int = -1)

class DlItem(val id: Int, val track: Track, val req: DlRequest) {
    var status by mutableStateOf(DlStatus.Queued)
    var progress by mutableFloatStateOf(0f)
    var message by mutableStateOf("Na fila…")
    var job: Job? = null

    val summary: String
        get() = if (!req.video) "Áudio · original (melhor qualidade)"
        else "Vídeo · " + (if (req.height > 0) "${req.height}p" else "melhor") + " · MP4"
    val isActive get() = status == DlStatus.Queued || status == DlStatus.Working
}

object DownloadCenter {
    val items = mutableStateListOf<DlItem>()
    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val gate = Semaphore(2)
    private var nextId = 1
    private const val CHUNK = 9_500_000L

    fun enqueue(ctx: Context, track: Track, req: DlRequest) {
        val app = ctx.applicationContext
        val item = DlItem(nextId++, track, req)
        items.add(0, item)
        ContextCompat.startForegroundService(app, Intent(app, DownloadService::class.java))
        startJob(app, item)
    }

    fun enqueueAll(ctx: Context, tracks: List<Track>) = tracks.forEach { enqueue(ctx, it, DlRequest(false)) }

    private fun startJob(app: Context, item: DlItem) {
        item.status = DlStatus.Queued; item.progress = 0f; item.message = "Na fila…"
        item.job = scope.launch {
            gate.withPermit { run(app, item) }
        }
    }

    fun cancel(item: DlItem) { item.job?.cancel(); if (item.isActive) { item.status = DlStatus.Canceled; item.message = "Cancelado" } }

    fun retry(ctx: Context, item: DlItem) {
        val app = ctx.applicationContext
        ContextCompat.startForegroundService(app, Intent(app, DownloadService::class.java))
        startJob(app, item)
    }

    fun clearFinished() { items.removeAll { !it.isActive } }

    private suspend fun run(app: Context, item: DlItem) {
        item.status = DlStatus.Working; item.message = "Obtendo informações…"
        val tmpDir = File(app.cacheDir, "dl").apply { mkdirs() }
        val tmps = ArrayList<File>()
        try {
            val info = Yt.streamInfo(item.track.id)
            val safe = sanitize(item.track.title)
            if (!item.req.video) {
                val a = Yt.pickAudio(info) ?: throw YtException("Nenhum áudio disponível.")
                val ext = a.format?.suffix ?: "m4a"
                val mime = if (ext == "m4a" || ext == "mp4") "audio/mp4" else "audio/webm"
                val f = File(tmpDir, "a_${item.id}.$ext").also { tmps.add(it) }
                item.message = "Baixando áudio…"
                fetch(a.content, f) { item.progress = it }
                item.message = "Salvando…"
                saveToMediaStore(app, f, "$safe.$ext", mime, false)
            } else {
                val h = if (item.req.height > 0) item.req.height else Int.MAX_VALUE
                val v = Yt.pickVideoOnly(info, h)
                val a = info.audioStreams.filter { it.isUrl && it.format == org.schabi.newpipe.extractor.MediaFormat.M4A }
                    .maxByOrNull { it.averageBitrate }
                if (v != null && a != null) {
                    val vf = File(tmpDir, "v_${item.id}.mp4").also { tmps.add(it) }
                    val af = File(tmpDir, "a_${item.id}.m4a").also { tmps.add(it) }
                    val out = File(tmpDir, "o_${item.id}.mp4").also { tmps.add(it) }
                    item.message = "Baixando vídeo ${v.height}p…"
                    fetch(v.content, vf) { item.progress = it * 0.8f }
                    item.message = "Baixando áudio…"
                    fetch(a.content, af) { item.progress = 0.8f + it * 0.15f }
                    item.message = "Juntando áudio e vídeo…"
                    currentCoroutineContext().ensureActive()
                    mux(vf, af, out)
                    item.message = "Salvando…"
                    saveToMediaStore(app, out, "$safe ${v.height}p.mp4", "video/mp4", true)
                } else {
                    val p = Yt.pickProgressive(info) ?: throw YtException("Nenhum vídeo disponível.")
                    val f = File(tmpDir, "p_${item.id}.mp4").also { tmps.add(it) }
                    item.message = "Baixando vídeo ${p.height}p…"
                    fetch(p.content, f) { item.progress = it }
                    item.message = "Salvando…"
                    saveToMediaStore(app, f, "$safe ${p.height}p.mp4", "video/mp4", true)
                }
            }
            item.progress = 1f
            item.status = DlStatus.Done
            item.message = if (item.req.video) "Salvo em Filmes/Onda" else "Salvo em Música/Onda"
        } catch (e: CancellationException) {
            item.status = DlStatus.Canceled; item.message = "Cancelado"
            throw e
        } catch (e: Exception) {
            item.status = DlStatus.Error
            item.message = Yt.friendly(e).message ?: "Falha no download"
        } finally {
            tmps.forEach { it.delete() }
        }
    }

    private fun sanitize(name: String): String =
        name.replace(Regex("""[\\/:*?"<>|\u0000-\u001F]"""), "_").trim().trim('.').take(120).ifEmpty { "faixa" }

    /** Baixa em blocos de ~9,5 MB com Range (a fonte de áudio limita a velocidade de downloads de arquivo único). */
    private suspend fun fetch(url: String, dest: File, onProgress: (Float) -> Unit) {
        var start = 0L
        var total = -1L
        dest.outputStream().buffered().use { os ->
            while (total < 0 || start < total) {
                currentCoroutineContext().ensureActive()
                val req = Request.Builder().url(url).header("User-Agent", UA)
                    .header("Range", "bytes=$start-${start + CHUNK - 1}").build()
                OndaApp.http.newCall(req).execute().use { r ->
                    if (r.code == 416) { total = start; return@use }
                    if (r.code !in 200..299) throw IOException("HTTP ${r.code}")
                    val body = r.body ?: throw IOException("Resposta vazia")
                    val buf = ByteArray(64 * 1024)
                    if (r.code == 200) {
                        // servidor ignorou o Range: baixa tudo de uma vez
                        val len = body.contentLength()
                        var done = 0L
                        body.byteStream().use { ins ->
                            while (true) {
                                val n = ins.read(buf); if (n < 0) break
                                os.write(buf, 0, n); done += n
                                if (len > 0) onProgress((done.toFloat() / len).coerceIn(0f, 1f))
                            }
                        }
                        total = done; start = done
                    } else {
                        total = r.header("Content-Range")?.substringAfter('/')?.toLongOrNull()
                            ?: throw IOException("Content-Range ausente")
                        var got = 0L
                        body.byteStream().use { ins ->
                            while (true) {
                                val n = ins.read(buf); if (n < 0) break
                                os.write(buf, 0, n); got += n
                                onProgress(((start + got).toFloat() / total).coerceIn(0f, 1f))
                            }
                        }
                        if (got == 0L) throw IOException("Sem dados")
                        start += got
                    }
                }
            }
        }
    }

    /** Junta vídeo H.264 e áudio AAC num MP4 sem recodificar (MediaMuxer do Android). */
    private fun mux(video: File, audio: File, out: File) {
        val vEx = MediaExtractor().apply { setDataSource(video.absolutePath) }
        val aEx = MediaExtractor().apply { setDataSource(audio.absolutePath) }
        val muxer = MediaMuxer(out.absolutePath, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
        var started = false
        try {
            fun pick(ex: MediaExtractor, prefix: String): Int {
                for (i in 0 until ex.trackCount) {
                    val mime = ex.getTrackFormat(i).getString(AndroidMediaFormat.KEY_MIME) ?: continue
                    if (mime.startsWith(prefix)) return i
                }
                throw IOException("Faixa $prefix não encontrada")
            }
            val vi = pick(vEx, "video/"); val ai = pick(aEx, "audio/")
            vEx.selectTrack(vi); aEx.selectTrack(ai)
            val vt = muxer.addTrack(vEx.getTrackFormat(vi))
            val at = muxer.addTrack(aEx.getTrackFormat(ai))
            muxer.start(); started = true

            val buf = ByteBuffer.allocate(4 * 1024 * 1024)
            val info = MediaCodec.BufferInfo()
            var vTime = vEx.sampleTime
            var aTime = aEx.sampleTime
            while (vTime >= 0 || aTime >= 0) {
                val useV = vTime >= 0 && (aTime < 0 || vTime <= aTime)
                val ex = if (useV) vEx else aEx
                val track = if (useV) vt else at
                buf.clear()
                val size = ex.readSampleData(buf, 0)
                if (size < 0) { if (useV) vTime = -1 else aTime = -1; continue }
                info.set(0, size, ex.sampleTime,
                    if (ex.sampleFlags and MediaExtractor.SAMPLE_FLAG_SYNC != 0) MediaCodec.BUFFER_FLAG_KEY_FRAME else 0)
                muxer.writeSampleData(track, buf, info)
                ex.advance()
                if (useV) vTime = vEx.sampleTime else aTime = aEx.sampleTime
            }
        } finally {
            try { if (started) muxer.stop() } catch (_: Exception) { }
            try { muxer.release() } catch (_: Exception) { }
            vEx.release(); aEx.release()
        }
    }

    private fun saveToMediaStore(ctx: Context, file: File, displayName: String, mime: String, video: Boolean) {
        val resolver = ctx.contentResolver
        val values = ContentValues().apply {
            put(MediaStore.MediaColumns.DISPLAY_NAME, displayName)
            put(MediaStore.MediaColumns.MIME_TYPE, mime)
            put(MediaStore.MediaColumns.RELATIVE_PATH, if (video) "Movies/Onda" else "Music/Onda")
            put(MediaStore.MediaColumns.IS_PENDING, 1)
        }
        val collection = if (video) MediaStore.Video.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
        else MediaStore.Audio.Media.getContentUri(MediaStore.VOLUME_EXTERNAL_PRIMARY)
        val uri = resolver.insert(collection, values) ?: throw IOException("Não foi possível criar o arquivo")
        try {
            resolver.openOutputStream(uri)?.use { o -> file.inputStream().use { it.copyTo(o) } }
                ?: throw IOException("Não foi possível gravar o arquivo")
            values.clear(); values.put(MediaStore.MediaColumns.IS_PENDING, 0)
            resolver.update(uri, values, null, null)
        } catch (e: Exception) {
            try { resolver.delete(uri, null, null) } catch (_: Exception) { }
            throw e
        }
    }
}

/** Mantém o processo vivo (com notificação de progresso) enquanto houver downloads ativos. */
class DownloadService : Service() {
    private var job: Job? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val nm = getSystemService(NotificationManager::class.java)
        if (nm.getNotificationChannel(CHANNEL) == null)
            nm.createNotificationChannel(NotificationChannel(CHANNEL, "Downloads", NotificationManager.IMPORTANCE_LOW))
        ServiceCompat.startForeground(this, 2, build(0, 0f), ServiceInfo.FOREGROUND_SERVICE_TYPE_DATA_SYNC)

        if (job == null) {
            job = CoroutineScope(Dispatchers.Main).launch {
                while (true) {
                    val active = DownloadCenter.items.filter { it.isActive }
                    if (active.isEmpty()) break
                    val avg = active.map { it.progress }.average().toFloat()
                    nm.notify(2, build(active.size, avg))
                    delay(1000)
                }
                stopForeground(STOP_FOREGROUND_REMOVE)
                job = null
                stopSelf()
            }
        }
        return START_NOT_STICKY
    }

    private fun build(count: Int, progress: Float): Notification =
        NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_onda)
            .setContentTitle(if (count > 1) "Baixando $count itens" else "Baixando")
            .setProgress(100, (progress * 100).toInt(), count == 0)
            .setOngoing(true)
            .setOnlyAlertOnce(true)
            .build()

    override fun onDestroy() { job?.cancel(); super.onDestroy() }

    companion object { private const val CHANNEL = "downloads" }
}
