package com.onda.player

import android.content.Context
import androidx.compose.runtime.mutableStateListOf
import org.json.JSONArray
import java.io.File

/** "Tocou recentemente": últimas faixas reproduzidas (guardadas só no aparelho). */
object History {
    const val MAX = 12
    val recent = mutableStateListOf<Track>()
    private lateinit var file: File

    fun init(ctx: Context) {
        file = File(ctx.filesDir, "history.json")
        try {
            if (!file.exists()) return
            val a = JSONArray(file.readText())
            for (i in 0 until a.length()) recent.add(Track.fromJson(a.getJSONObject(i)))
        } catch (_: Exception) { /* arquivo corrompido: começa vazio */ }
    }

    fun record(t: Track) {
        recent.removeAll { it.id == t.id }
        recent.add(0, t)
        while (recent.size > MAX) recent.removeAt(recent.lastIndex)
        save()
    }

    private fun save() {
        try {
            val a = JSONArray()
            recent.forEach { a.put(it.toJson()) }
            val tmp = File(file.parentFile, "history.json.tmp")
            tmp.writeText(a.toString())
            tmp.renameTo(file)
        } catch (_: Exception) { }
    }
}
