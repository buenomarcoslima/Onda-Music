package com.onda.player

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableIntStateOf
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.setValue
import java.io.File

/**
 * Histórico de reproduções (aba Início), guardado só no aparelho em history.json.
 * Cada faixa conta como ouvida depois de 30 s tocando. Vai junto ao exportar e ao sincronizar.
 * Formato em docs/formato-biblioteca.md. Só deve ser usado na thread principal.
 */
object History {
    /** "Tocou recentemente": mais recente primeiro. */
    val recent = mutableStateListOf<Track>()

    /** Muda a cada alteração, para a tela Início recalcular "Sua semana" e "Redescubra". */
    var version by mutableIntStateOf(0); private set

    private var h = LibHistory()
    private lateinit var file: File

    fun init(ctx: Context) {
        file = File(ctx.filesDir, "history.json")
        if (file.exists()) {
            try {
                val (loaded, migrated) = LibraryFormat.parseHistoryFile(file.readText(), Prefs.deviceId, LibraryFormat.nowMs())
                h = loaded
                LibraryFormat.pruneHistory(h, LibraryFormat.nowMs())
                if (migrated) {
                    // Guarda o arquivo antigo antes de gravar no formato novo.
                    file.copyTo(File(file.parentFile, "history.v1.bak.json"), overwrite = true)
                    save()
                }
            } catch (_: Exception) {
                try { file.copyTo(File(file.parentFile, "history.json.corrompido"), overwrite = true) } catch (_: Exception) { }
            }
        }
        refresh()
    }

    private fun LibTrack.toTrack() = Track(id, title, channel, duration)

    private fun refresh() {
        val list = LibraryFormat.recent(h).map { it.toTrack() }
        if (list != recent.toList()) { recent.clear(); recent.addAll(list) }
        version++
    }

    private fun save() {
        try {
            val tmp = File(file.parentFile, "history.json.tmp")
            tmp.writeText(LibraryFormat.serializeHistoryFile(h, Prefs.deviceId))
            tmp.renameTo(file)
        } catch (_: Exception) { }
    }

    /** Registra uma reprodução (o player chama depois de 30 s tocando). */
    fun recordPlay(t: Track) {
        if (t.id.isBlank()) return
        h.tracks[t.id] = LibTrack(t.id, t.title, t.channel, t.duration)
        h.plays.add(LibPlay(t.id, LibraryFormat.nowMs(), Prefs.deviceId))
        LibraryFormat.pruneHistory(h, LibraryFormat.nowMs())
        save()
        refresh()
    }

    /** Cópia do histórico, para exportar ou sincronizar. */
    fun snapshot(): LibHistory = h.copy()

    /** Troca pelo histórico juntado (depois de importar ou sincronizar). */
    fun replace(merged: LibHistory) {
        LibraryFormat.pruneHistory(merged, LibraryFormat.nowMs())
        h = merged
        save()
        refresh()
    }

    /** "Sua semana": mais tocadas nos últimos 7 dias. */
    fun weekTop(): List<Track> = LibraryFormat.weekTop(h, LibraryFormat.nowMs()).map { it.toTrack() }

    /** "Redescubra": favoritas sem tocar há 30 dias. */
    fun rediscover(favorites: List<LibItem>): List<Track> =
        LibraryFormat.rediscover(favorites, h, LibraryFormat.nowMs()).map { it.toTrack() }
}
