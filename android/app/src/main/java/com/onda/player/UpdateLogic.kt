package com.onda.player

/**
 * Regras da atualização sem nada de Android (testadas em src/test).
 * Versões no formato X.Y.Z, com ou sem "v" na frente.
 */
object UpdateLogic {
    const val DAY_MS = 24L * 60 * 60 * 1000

    fun parse(v: String?): IntArray? {
        val m = Regex("""^[vV]?(\d+)\.(\d+)(?:\.(\d+))?$""").matchEntire(v?.trim() ?: return null) ?: return null
        return intArrayOf(m.groupValues[1].toInt(), m.groupValues[2].toInt(), m.groupValues[3].ifEmpty { "0" }.toInt())
    }

    fun compare(a: IntArray, b: IntArray): Int {
        for (i in 0..2) if (a[i] != b[i]) return a[i].compareTo(b[i])
        return 0
    }

    /** A versão publicada é maior que a instalada? */
    fun isNewer(published: String?, installed: String?): Boolean {
        val p = parse(published) ?: return false
        val i = parse(installed) ?: return true
        return compare(p, i) > 0
    }

    /** A instalada está abaixo da versão mínima (atualização obrigatória)? */
    fun isBelowMin(installed: String?, min: String?): Boolean {
        val m = parse(min) ?: return false
        val i = parse(installed) ?: return true
        return compare(i, m) < 0
    }

    /** "Depois" vale 24 h ou até sair outra versão, e nunca vale para atualização obrigatória. */
    fun shouldPrompt(version: String, mandatory: Boolean, snoozedVersion: String?, snoozedUntil: Long, now: Long): Boolean =
        mandatory || !(snoozedVersion == version && now < snoozedUntil)

    /** Consulta automática ao abrir: no máximo uma vez a cada 24 h. */
    fun checkDue(lastCheck: Long, now: Long): Boolean = now - lastCheck >= DAY_MS || now < lastCheck

    /** Lê o SHA-256 de um arquivo no SHA256SUMS.txt ("hash  nome"). */
    fun findSha256(sums: String, fileName: String): String? = sums.lineSequence()
        .mapNotNull { Regex("""^([0-9a-fA-F]{64})\s+\*?(.+)$""").matchEntire(it.trim()) }
        .firstOrNull { it.groupValues[2].trim().equals(fileName, ignoreCase = true) }
        ?.groupValues?.get(1)?.lowercase()

    /** Notas em Markdown simples viram texto. */
    fun plainNotes(md: String): String = md.lines().joinToString("\n") { line ->
        line.replace(Regex("""^\s*#+\s*"""), "").replace(Regex("""^\s*[-*]\s+"""), "• ").replace("**", "").replace("`", "")
    }.trim()
}
