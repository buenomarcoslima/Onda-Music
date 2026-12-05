package com.onda.player

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateListOf
import java.io.File
import java.util.UUID

class LocalPlaylist(val id: String, name: String) {
    var name by mutableStateOf(name)
    val tracks = mutableStateListOf<Track>()

    // Datas e apagados (formato da biblioteca, para juntar com outros aparelhos)
    internal var createdAt = 0L
    internal var updatedAt = 0L
    internal var deviceId = ""
    internal val itemMeta = HashMap<String, LibItem>()
    internal val tombs = HashMap<String, LibTombstone>()
}

/** Favoritos e playlists locais (JSON em arquivo, formato em docs/formato-biblioteca.md). Sem conta, sem nuvem. */
object Library {
    val favorites = mutableStateListOf<Track>()
    val playlists = mutableStateListOf<LocalPlaylist>()
    private lateinit var file: File
    private val favMeta = HashMap<String, LibItem>()
    private val favTombs = HashMap<String, LibTombstone>()
    private val plTombs = HashMap<String, LibTombstone>()

    private val dev get() = Prefs.deviceId
    private fun now() = LibraryFormat.nowMs()

    fun init(ctx: Context) {
        file = File(ctx.filesDir, "library.json")
        if (!file.exists()) return
        try {
            val (doc, migrated) = LibraryFormat.parse(file.readText(), dev, now())
            apply(doc)
            if (migrated) {
                // Guarda o arquivo antigo antes de gravar no formato novo.
                file.copyTo(File(file.parentFile, "library.v1.bak.json"), overwrite = true)
                save()
            }
        } catch (_: Exception) {
            // Arquivo ilegível: guarda uma cópia e começa vazio.
            try { file.copyTo(File(file.parentFile, "library.json.corrompido"), overwrite = true) } catch (_: Exception) { }
        }
    }

    // ---------------------------------------------------------------- formato <-> telas

    private fun Track.toLib() = LibTrack(id, title, channel, duration)
    private fun LibTrack.toTrack() = Track(id, title, channel, duration)

    /** Biblioteca atual no formato do arquivo. */
    fun buildDoc(): LibraryDoc {
        val doc = LibraryDoc(dev, now())
        for (t in favorites) {
            val m = favMeta.getOrPut(t.id) { LibItem(t.toLib(), now(), now(), dev) }
            doc.favorites.add(LibItem(t.toLib(), m.addedAt, m.updatedAt, m.deviceId))
        }
        doc.favoriteTombstones.addAll(favTombs.values)
        for (p in playlists) {
            val lp = LibPlaylist(p.id, p.name, p.createdAt, p.updatedAt, p.deviceId)
            for (t in p.tracks) {
                val m = p.itemMeta.getOrPut(t.id) { LibItem(t.toLib(), now(), now(), dev) }
                lp.items.add(LibItem(t.toLib(), m.addedAt, m.updatedAt, m.deviceId))
            }
            lp.tombstones.addAll(p.tombs.values)
            doc.playlists.add(lp)
        }
        doc.playlistTombstones.addAll(plTombs.values)
        return doc
    }

    /** Mostra um documento nas telas (reaproveita as playlists já abertas pelo ID). */
    private fun apply(doc: LibraryDoc) {
        favMeta.clear(); favTombs.clear(); plTombs.clear()
        val favs = doc.favoritesOrdered()
        favs.forEach { favMeta[it.track.id] = it }
        doc.favoriteTombstones.forEach { favTombs[it.id] = it }
        favorites.clear(); favorites.addAll(favs.map { it.track.toTrack() })

        val old = playlists.associateBy { it.id }
        val list = doc.playlistsOrdered().map { lp ->
            (old[lp.id] ?: LocalPlaylist(lp.id, lp.name)).also { p ->
                p.name = lp.name
                p.createdAt = lp.createdAt; p.updatedAt = lp.updatedAt; p.deviceId = lp.deviceId
                p.itemMeta.clear(); p.tombs.clear()
                val items = LibraryDoc.itemsOrdered(lp)
                items.forEach { p.itemMeta[it.track.id] = it }
                lp.tombstones.forEach { p.tombs[it.id] = it }
                p.tracks.clear(); p.tracks.addAll(items.map { it.track.toTrack() })
            }
        }
        playlists.clear(); playlists.addAll(list)
        doc.playlistTombstones.forEach { plTombs[it.id] = it }
    }

    private fun prunedDoc() = buildDoc().also { LibraryFormat.prune(it, now()) }

    private fun save() {
        try {
            val tmp = File(file.parentFile, "library.json.tmp")
            tmp.writeText(LibraryFormat.serialize(prunedDoc()))
            tmp.renameTo(file)
        } catch (_: Exception) { }
    }

    // ---------------------------------------------------------------- exportar / importar

    /** Texto do arquivo de exportação. */
    fun exportJson(): String = LibraryFormat.serialize(prunedDoc().also { it.history = History.snapshot() })

    /** Junta a biblioteca do arquivo com a deste aparelho (nunca substitui). Lança [NotALibraryException] se não for uma. */
    fun importJson(text: String): MergeSummary {
        val (imported, _) = LibraryFormat.parse(text, "importado", now())
        val before = buildDoc().also { it.history = History.snapshot() }
        val merged = LibraryFormat.merge(before, imported)
        LibraryFormat.prune(merged, now())
        val summary = LibraryFormat.diff(before, merged)
        apply(merged)
        save()
        if (summary.playsAdded > 0) merged.history?.let { History.replace(it) }
        return summary
    }

    // ---------------------------------------------------------------- alterações feitas nas telas

    fun isFavorite(id: String) = favorites.any { it.id == id }

    fun toggleFavorite(t: Track): Boolean {
        val existing = favorites.indexOfFirst { it.id == t.id }
        val n = now()
        return if (existing >= 0) {
            favorites.removeAt(existing)
            favMeta.remove(t.id)
            favTombs[t.id] = LibTombstone(t.id, n, dev)
            save(); false
        } else {
            favorites.add(0, t)
            favTombs.remove(t.id)
            favMeta[t.id] = LibItem(t.toLib(), n, n, dev)
            save(); true
        }
    }

    fun createPlaylist(name: String): LocalPlaylist {
        val p = LocalPlaylist(UUID.randomUUID().toString(), name.trim().ifEmpty { "Nova playlist" })
        p.createdAt = now(); p.updatedAt = p.createdAt; p.deviceId = dev
        playlists.add(p); save(); return p
    }

    fun deletePlaylist(p: LocalPlaylist) {
        if (playlists.remove(p)) plTombs[p.id] = LibTombstone(p.id, now(), dev)
        save()
    }

    fun renamePlaylist(p: LocalPlaylist, name: String) {
        val newName = name.trim().ifEmpty { p.name }
        if (newName != p.name) { p.name = newName; p.updatedAt = now(); p.deviceId = dev }
        save()
    }

    private fun addTrack(p: LocalPlaylist, t: Track, at: Long) {
        p.tracks.add(t)
        p.tombs.remove(t.id)
        p.itemMeta[t.id] = LibItem(t.toLib(), at, at, dev)
    }

    fun addToPlaylist(p: LocalPlaylist, t: Track): Boolean {
        if (p.tracks.any { it.id == t.id }) return false
        addTrack(p, t, now()); save(); return true
    }

    fun addAllToPlaylist(p: LocalPlaylist, list: List<Track>): Int {
        var n = 0
        // Um milissegundo a mais por faixa, para a ordem se manter em qualquer aparelho.
        val base = now()
        list.forEach { if (p.tracks.none { x -> x.id == it.id }) { addTrack(p, it, base + n); n++ } }
        save(); return n
    }

    fun removeFromPlaylist(p: LocalPlaylist, t: Track) {
        if (p.tracks.removeAll { it.id == t.id }) {
            p.itemMeta.remove(t.id)
            p.tombs[t.id] = LibTombstone(t.id, now(), dev)
        }
        save()
    }
}
