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
}
