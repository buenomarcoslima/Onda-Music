package com.onda.player

import android.content.Context
import android.content.SharedPreferences

object Prefs {
    private lateinit var sp: SharedPreferences

    fun init(ctx: Context) {
        sp = ctx.getSharedPreferences("onda", Context.MODE_PRIVATE)
    }

    var shuffle: Boolean
        get() = sp.getBoolean("shuffle", false)
        set(v) { sp.edit().putBoolean("shuffle", v).apply() }

    /** 0 = desligado, 1 = todas, 2 = uma */
    var repeat: Int
        get() = sp.getInt("repeat", 0)
        set(v) { sp.edit().putInt("repeat", v).apply() }

    var cacheMb: Int
        get() = sp.getInt("cacheMb", 500)
        set(v) { sp.edit().putInt("cacheMb", v).apply() }

    // --- Atualização do Onda
    var lastAppCheck: Long
        get() = sp.getLong("lastAppCheck", 0L)
        set(v) { sp.edit().putLong("lastAppCheck", v).apply() }

    /** Última versão nova encontrada (JSON), para valer também sem internet. */
    var knownUpdate: String?
        get() = sp.getString("knownUpdate", null)
        set(v) { sp.edit().putString("knownUpdate", v).apply() }

    var snoozedVersion: String?
        get() = sp.getString("snoozedVersion", null)
        set(v) { sp.edit().putString("snoozedVersion", v).apply() }

    var snoozedUntil: Long
        get() = sp.getLong("snoozedUntil", 0L)
        set(v) { sp.edit().putLong("snoozedUntil", v).apply() }
}
