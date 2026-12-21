package com.onda.player

import android.content.Context
import android.content.SharedPreferences

object Prefs {
    private lateinit var sp: SharedPreferences

    fun init(ctx: Context) {
        sp = ctx.getSharedPreferences("onda", Context.MODE_PRIVATE)
    }

    /** Identifica este aparelho na biblioteca (quem fez cada alteração). Criado na primeira vez. */
    val deviceId: String
        get() = sp.getString("deviceId", null) ?: ("android-" + java.util.UUID.randomUUID().toString().replace("-", "").take(12))
            .also { sp.edit().putString("deviceId", it).apply() }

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

    // --- Aparência
    var waveIntensity: WaveIntensity
        get() = WaveIntensity.entries.firstOrNull { it.name == sp.getString("waveIntensity", null) } ?: WaveIntensity.Calm
        set(v) { sp.edit().putString("waveIntensity", v.name).apply() }

    var reduceMotion: Boolean
        get() = sp.getBoolean("reduceMotion", false)
        set(v) { sp.edit().putBoolean("reduceMotion", v).apply() }

    var crestGlow: Boolean
        get() = sp.getBoolean("crestGlow", false)
        set(v) { sp.edit().putBoolean("crestGlow", v).apply() }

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
