package com.onda.player

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import org.schabi.newpipe.extractor.InfoItem
import org.schabi.newpipe.extractor.ServiceList
import org.schabi.newpipe.extractor.StreamingService
import org.schabi.newpipe.extractor.MediaFormat
import org.schabi.newpipe.extractor.playlist.PlaylistInfo
import org.schabi.newpipe.extractor.playlist.PlaylistInfoItem
import org.schabi.newpipe.extractor.services.youtube.linkHandler.YoutubeSearchQueryHandlerFactory
import org.schabi.newpipe.extractor.stream.AudioStream
import org.schabi.newpipe.extractor.stream.AudioTrackType
import org.schabi.newpipe.extractor.stream.StreamInfo
import org.schabi.newpipe.extractor.stream.StreamInfoItem
import org.schabi.newpipe.extractor.stream.StreamType
import org.schabi.newpipe.extractor.stream.VideoStream
import java.util.concurrent.ConcurrentHashMap

class YtException(message: String) : Exception(message)

/** Tudo que o yt-dlp fazia no PC (busca, links, playlists, formatos), agora via NewPipeExtractor. */
object Yt {
    private val yt: StreamingService get() = ServiceList.YouTube

    private val ID_REGEX = Regex("""(?:[?&]v=|youtu\.be/|/shorts/|/embed/|/live/)([\w-]{11})""")
    private val LIST_REGEX = Regex("""[?&]list=([\w-]+)""")

    fun videoId(url: String): String? = ID_REGEX.find(url)?.groupValues?.get(1)

    private fun toTrack(item: InfoItem): Track? {
        val s = item as? StreamInfoItem ?: return null
        if (s.streamType == StreamType.LIVE_STREAM || s.streamType == StreamType.AUDIO_LIVE_STREAM) return null
        val id = videoId(s.url) ?: return null
        val title = s.name?.trim().orEmpty()
        if (title.isEmpty()) return null
        return Track(id, title, s.uploaderName?.trim().orEmpty(), s.duration.coerceAtLeast(0).toInt())
    }

    suspend fun search(query: String): List<Track> = withContext(Dispatchers.IO) {
        try {
            val ex = yt.getSearchExtractor(query, listOf(YoutubeSearchQueryHandlerFactory.VIDEOS), "")
            ex.fetchPage()
            ex.initialPage.items.mapNotNull { toTrack(it) }.distinctBy { it.id }
        } catch (e: Exception) { throw friendly(e) }
    }

    suspend fun searchPlaylists(query: String): List<YtPlaylist> = withContext(Dispatchers.IO) {
        try {
            val ex = yt.getSearchExtractor(query, listOf(YoutubeSearchQueryHandlerFactory.PLAYLISTS), "")
            ex.fetchPage()
            ex.initialPage.items.mapNotNull { it as? PlaylistInfoItem }.take(8).mapNotNull {
                val id = LIST_REGEX.find(it.url)?.groupValues?.get(1) ?: return@mapNotNull null
                YtPlaylist(id, it.name.orEmpty(), it.uploaderName.orEmpty(), it.url)
            }
        } catch (e: Exception) { emptyList() }   // playlists são um extra: nunca derrubam a busca
    }

    data class Resolved(val tracks: List<Track>, val isPlaylist: Boolean, val title: String?)

    fun looksLikeLink(text: String): Boolean {
        val t = text.trim().lowercase()
        return t.startsWith("http://") || t.startsWith("https://") ||
            t.startsWith("youtu.be/") || t.startsWith("www.youtube.com") || t.startsWith("youtube.com") ||
            t.startsWith("m.youtube.com") || t.startsWith("music.youtube.com")
    }

    suspend fun resolveLink(raw: String): Resolved = withContext(Dispatchers.IO) {
        val url = raw.trim().let { if (it.startsWith("http")) it else "https://$it" }
        try {
            val isPlaylistLink = url.contains("/playlist") && LIST_REGEX.containsMatchIn(url)
            if (isPlaylistLink) {
                val (tracks, title) = loadPlaylist(url)
                Resolved(tracks, true, title)
            } else if (videoId(url) != null) {
                val id = videoId(url)!!
                val info = StreamInfo.getInfo(yt, "https://www.youtube.com/watch?v=$id")
                Resolved(listOf(Track(id, info.name.orEmpty(), info.uploaderName.orEmpty(), info.duration.coerceAtLeast(0).toInt())), false, null)
            } else throw YtException("Link de vídeo não reconhecido.")
        } catch (e: Exception) { throw friendly(e) }
    }

    suspend fun openPlaylist(p: YtPlaylist): Pair<List<Track>, String> = withContext(Dispatchers.IO) {
        try {
            val (tracks, title) = loadPlaylist(p.url)
            tracks to (title ?: p.title)
        } catch (e: Exception) { throw friendly(e) }
    }

    private fun loadPlaylist(url: String): Pair<List<Track>, String?> {
        val info = PlaylistInfo.getInfo(yt, url)
        val out = ArrayList<Track>()
        info.relatedItems.mapNotNullTo(out) { toTrack(it) }
        var page = info.nextPage
        var guard = 0
        while (page != null && guard < 8) {
            val more = PlaylistInfo.getMoreItems(yt, url, page)
            more.items.mapNotNullTo(out) { toTrack(it) }
            page = more.nextPage
            guard++
        }
        return out.distinctBy { it.id } to info.name
    }

    // ---------- Streams ----------

    suspend fun streamInfo(id: String): StreamInfo = withContext(Dispatchers.IO) {
        try { StreamInfo.getInfo(yt, "https://www.youtube.com/watch?v=$id") }
        catch (e: Exception) { throw friendly(e) }
    }

    /** Melhor áudio: prefere M4A/AAC (como o Onda do PC) pela maior taxa de bits; cai para qualquer formato. */
    fun pickAudio(info: StreamInfo): AudioStream? {
        val all = info.audioStreams.filter {
            it.isUrl && (it.audioTrackType == null || it.audioTrackType == AudioTrackType.ORIGINAL)
        }.ifEmpty { info.audioStreams.filter { it.isUrl } }
        val m4a = all.filter { it.format == MediaFormat.M4A }
        return (m4a.ifEmpty { all }).maxByOrNull { it.averageBitrate }
    }

    /** Resoluções disponíveis para vídeo MP4 (H.264 + AAC), na ordem da maior para a menor. */
    fun videoHeights(info: StreamInfo): List<Int> =
        info.videoOnlyStreams.filter { it.isUrl && it.format == MediaFormat.MPEG_4 }
            .map { it.height }.filter { it > 0 }.distinct().sortedDescending()

    fun pickVideoOnly(info: StreamInfo, height: Int): VideoStream? =
        info.videoOnlyStreams.filter { it.isUrl && it.format == MediaFormat.MPEG_4 && it.height <= height }
            .maxWithOrNull(compareBy<VideoStream>({ it.height }, { it.bitrate }))

    /** Vídeo com áudio já embutido (até ~360p): usado quando não há H.264 separado. */
    fun pickProgressive(info: StreamInfo): VideoStream? =
        info.videoStreams.filter { it.isUrl && it.format == MediaFormat.MPEG_4 }.maxByOrNull { it.height }

    // ---------- URL de reprodução (usada pelo player) ----------

    private class CachedUrl(val url: String, val expiresAt: Long)
    private val urlCache = ConcurrentHashMap<String, CachedUrl>()

    fun audioUrlBlocking(id: String): String {
        val now = System.currentTimeMillis()
        urlCache[id]?.let { if (it.expiresAt > now) return it.url }
        failures.remove(id)
        val info = try { StreamInfo.getInfo(yt, "https://www.youtube.com/watch?v=$id") } catch (e: Exception) {
            knownReason(e)?.let { failures[id] = it }
            throw friendly(e)
        }
        val a = pickAudio(info)
        if (a == null) {
            val reason = "Nenhum áudio disponível para esta faixa."
            failures[id] = reason
            throw YtException(reason)
        }
        urlCache[id] = CachedUrl(a.content, now + 4 * 60 * 60 * 1000L)
        return a.content
    }

    fun forgetUrl(id: String) { urlCache.remove(id) }

    // O erro que chega à interface pela sessão de mídia perde a causa; o motivo fica guardado aqui.
    private val failures = ConcurrentHashMap<String, String>()

    /** Por que a última tentativa de obter o áudio desta faixa falhou, em palavras para o usuário. */
    fun failureReason(id: String): String? = failures[id]

    fun friendly(e: Throwable): YtException {
        if (e is YtException) return e
        return YtException(knownReason(e) ?: e.message?.take(180)?.ifBlank { null } ?: "Falha ao falar com a fonte de áudio.")
    }

    /** Motivo em português, ou null se o erro não for um dos conhecidos. */
    fun knownReason(e: Throwable): String? {
        val m = (e.message ?: "").lowercase()
        val offline = generateSequence(e) { it.cause }.take(5).any {
            it is java.net.UnknownHostException || it is java.net.SocketTimeoutException || it is java.net.ConnectException
        }
        return when {
            offline ->
                "Sem conexão com a internet."
            "429" in m || "recaptcha" in m -> "A fonte de áudio limitou as requisições. Aguarde alguns minutos."
            "sign in" in m || "confirm you" in m || "bot" in m -> "A fonte de áudio pediu verificação anti-robô. Tente de novo mais tarde."
            "age" in m && "restrict" in m -> "Vídeo restrito por idade."
            "private" in m -> "Este vídeo é privado."
            "unavailable" in m || "not available" in m || "removed" in m -> "Vídeo indisponível."
            "geo" in m || "country" in m -> "Vídeo bloqueado na sua região."
            else -> null
        }
    }
}
