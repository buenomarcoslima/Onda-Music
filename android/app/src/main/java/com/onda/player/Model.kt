package com.onda.player

import org.json.JSONObject

data class Track(val id: String, val title: String, val channel: String, val duration: Int) {
    val thumb: String get() = "https://i.ytimg.com/vi/$id/mqdefault.jpg"
    val durationText: String get() = if (duration <= 0) "" else formatTime(duration.toLong())

    fun toJson(): JSONObject = JSONObject()
        .put("id", id).put("title", title).put("channel", channel).put("duration", duration)

    companion object {
        fun fromJson(o: JSONObject) = Track(
            o.optString("id"), o.optString("title"), o.optString("channel"), o.optInt("duration")
        )
    }
}

data class YtPlaylist(val id: String, val title: String, val channel: String, val url: String)

fun formatTime(sec: Long): String {
    val s = if (sec < 0) 0 else sec
    val h = s / 3600
    val m = (s % 3600) / 60
    val ss = s % 60
    return if (h > 0) "%d:%02d:%02d".format(h, m, ss) else "%d:%02d".format(m, ss)
}
