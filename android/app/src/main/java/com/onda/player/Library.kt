package com.onda.player

import android.content.Context
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.compose.runtime.mutableStateListOf
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.UUID

class LocalPlaylist(val id: String, name: String) {
    var name by mutableStateOf(name)
    val tracks = mutableStateListOf<Track>()
}

/** Favoritos e playlists locais (JSON em arquivo). Sem conta, sem nuvem. */
object Library {
    val favorites = mutableStateListOf<Track>()
    val playlists = mutableStateListOf<LocalPlaylist>()
    private lateinit var file: File

    fun init(ctx: Context) {
        file = File(ctx.filesDir, "library.json")
        try {
            if (!file.exists()) return
            val root = JSONObject(file.readText())
            val fav = root.optJSONArray("favorites") ?: JSONArray()
            for (i in 0 until fav.length()) favorites.add(Track.fromJson(fav.getJSONObject(i)))
            val pls = root.optJSONArray("playlists") ?: JSONArray()
            for (i in 0 until pls.length()) {
                val o = pls.getJSONObject(i)
                val p = LocalPlaylist(o.optString("id", UUID.randomUUID().toString()), o.optString("name", "Playlist"))
                val ts = o.optJSONArray("tracks") ?: JSONArray()
                for (j in 0 until ts.length()) p.tracks.add(Track.fromJson(ts.getJSONObject(j)))
                playlists.add(p)
            }
        } catch (_: Exception) { /* arquivo corrompido: começa vazio */ }
    }

    private fun save() {
        try {
            val root = JSONObject()
            root.put("favorites", JSONArray().also { a -> favorites.forEach { a.put(it.toJson()) } })
            root.put("playlists", JSONArray().also { arr ->
                playlists.forEach { p ->
                    arr.put(JSONObject().put("id", p.id).put("name", p.name)
                        .put("tracks", JSONArray().also { a -> p.tracks.forEach { a.put(it.toJson()) } }))
                }
            })
            val tmp = File(file.parentFile, "library.json.tmp")
            tmp.writeText(root.toString())
            tmp.renameTo(file)
        } catch (_: Exception) { }
    }

    fun isFavorite(id: String) = favorites.any { it.id == id }

    fun toggleFavorite(t: Track): Boolean {
        val existing = favorites.indexOfFirst { it.id == t.id }
        return if (existing >= 0) { favorites.removeAt(existing); save(); false }
        else { favorites.add(0, t); save(); true }
    }

    fun createPlaylist(name: String): LocalPlaylist {
        val p = LocalPlaylist(UUID.randomUUID().toString(), name.trim().ifEmpty { "Nova playlist" })
        playlists.add(p); save(); return p
    }

    fun deletePlaylist(p: LocalPlaylist) { playlists.remove(p); save() }
    fun renamePlaylist(p: LocalPlaylist, name: String) { p.name = name.trim().ifEmpty { p.name }; save() }

    fun addToPlaylist(p: LocalPlaylist, t: Track): Boolean {
        if (p.tracks.any { it.id == t.id }) return false
        p.tracks.add(t); save(); return true
    }

    fun addAllToPlaylist(p: LocalPlaylist, list: List<Track>): Int {
        var n = 0
        list.forEach { if (p.tracks.none { x -> x.id == it.id }) { p.tracks.add(it); n++ } }
        save(); return n
    }

    fun removeFromPlaylist(p: LocalPlaylist, t: Track) {
        p.tracks.removeAll { it.id == t.id }; save()
    }
}
