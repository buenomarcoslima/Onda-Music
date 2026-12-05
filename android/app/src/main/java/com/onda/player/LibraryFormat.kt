package com.onda.player

import org.json.JSONArray
import org.json.JSONObject
import java.time.Instant
import java.time.LocalDateTime
import java.time.OffsetDateTime
import java.time.ZoneOffset
import java.time.format.DateTimeFormatter
import java.util.Collections
import java.util.IdentityHashMap
import java.util.UUID

// Formato único da biblioteca (PC e Android), versão 2. Especificação em docs/formato-biblioteca.md.
// Este arquivo não depende de nada do Android além do org.json, para ser testado no computador.
// É a mesma lógica de windows/Core/LibraryFormat.cs; os dois passam pelos casos de tests/biblioteca.
// Datas: milissegundos desde 1970 (UTC) na memória; texto ISO 8601 em UTC no arquivo.

class LibTrack(var id: String = "", var title: String = "", var channel: String = "", var duration: Int = 0)

class LibItem(var track: LibTrack, var addedAt: Long, var updatedAt: Long, var deviceId: String)

class LibTombstone(var id: String, var deletedAt: Long, var deviceId: String)

class LibPlaylist(
    var id: String, var name: String, var createdAt: Long, var updatedAt: Long, var deviceId: String,
    var items: MutableList<LibItem> = mutableListOf(),
    var tombstones: MutableList<LibTombstone> = mutableListOf(),
) {
    /** Última alteração da playlist: nome, faixas adicionadas ou removidas. */
    val lastChange: Long
        get() = maxOf(updatedAt, items.maxOfOrNull { it.updatedAt } ?: 0L, tombstones.maxOfOrNull { it.deletedAt } ?: 0L)
}

/** Uma reprodução (contada depois de 30 s tocando). Identidade: faixa + data + aparelho. */
class LibPlay(val trackId: String, val playedAt: Long, val deviceId: String) {
    val key: String get() = "$trackId\n$playedAt\n$deviceId"
}

/** Histórico de reproduções: as faixas citadas (uma vez cada) e as reproduções. */
class LibHistory(
    val tracks: LinkedHashMap<String, LibTrack> = LinkedHashMap(),
    var plays: MutableList<LibPlay> = mutableListOf(),
) {
    fun copy() = LibHistory(LinkedHashMap(tracks), plays.toMutableList())
}

class LibraryDoc(var deviceId: String = "", var updatedAt: Long = 0L) {
    var favorites: MutableList<LibItem> = mutableListOf()
    var favoriteTombstones: MutableList<LibTombstone> = mutableListOf()
    var playlists: MutableList<LibPlaylist> = mutableListOf()
    var playlistTombstones: MutableList<LibTombstone> = mutableListOf()
    /** null = sem histórico (o library.json do disco; o histórico fica em history.json). */
    var history: LibHistory? = null

    /** Favoritos na ordem de exibição: mais novo primeiro. */
    fun favoritesOrdered(): List<LibItem> =
        favorites.sortedWith(compareByDescending<LibItem> { it.addedAt }.thenBy { it.track.id })
    fun playlistsOrdered(): List<LibPlaylist> =
        playlists.sortedWith(compareBy<LibPlaylist> { it.createdAt }.thenBy { it.id })

    companion object {
        const val FORMAT_NAME = "onda-library"
        const val SCHEMA_VERSION = 2
        fun itemsOrdered(p: LibPlaylist): List<LibItem> =
            p.items.sortedWith(compareBy<LibItem> { it.addedAt }.thenBy { it.track.id })
    }
}

/** Quanto a junção mudou a biblioteca local (para a mensagem depois de importar). */
data class MergeSummary(
    val favoritesAdded: Int, val favoritesRemoved: Int,
    val playlistsAdded: Int, val playlistsRemoved: Int,
    val tracksAdded: Int, val tracksRemoved: Int,
    val playsAdded: Int = 0,
) {
    val changed: Boolean get() = favoritesAdded + favoritesRemoved + playlistsAdded + playlistsRemoved + tracksAdded + tracksRemoved + playsAdded > 0
}

class NotALibraryException : Exception("O arquivo não é uma biblioteca do Onda.")

object LibraryFormat {
    const val TOMBSTONE_MAX_AGE_MS = 365L * 24 * 60 * 60 * 1000
    const val TOMBSTONE_MAX_COUNT = 5000
    const val HISTORY_MAX_AGE_MS = 180L * 24 * 60 * 60 * 1000
    const val HISTORY_MAX_COUNT = 5000
    const val HISTORY_FORMAT_NAME = "onda-history"
    const val RECENT_COUNT = 12
    const val WEEK_COUNT = 10
    const val REDISCOVER_COUNT = 10
    private const val DAY = 24L * 60 * 60 * 1000

    private val isoOut = DateTimeFormatter.ofPattern("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'").withZone(ZoneOffset.UTC)

    fun nowMs(): Long = System.currentTimeMillis()

    fun iso(ms: Long): String = isoOut.format(Instant.ofEpochMilli(ms))

    fun parseIso(s: String?): Long {
        if (s.isNullOrBlank()) return 0L
        return try { Instant.parse(s).toEpochMilli() } catch (_: Exception) {
            try { OffsetDateTime.parse(s).toInstant().toEpochMilli() } catch (_: Exception) {
                try { LocalDateTime.parse(s).toInstant(ZoneOffset.UTC).toEpochMilli() } catch (_: Exception) { 0L }
            }
        }
    }

    // ---------------------------------------------------------------- leitura (com migração)

    /**
     * Lê o JSON da biblioteca. Aceita o formato 2 e o formato antigo do PC ou do Android (migrado na hora).
     * [deviceId] e [nowMs] só são usados na migração. Devolve o documento e se houve migração.
     */
    fun parse(json: String, deviceId: String, nowMs: Long): Pair<LibraryDoc, Boolean> {
        val root = try { JSONObject(json) } catch (_: Exception) { throw NotALibraryException() }
        if (str(root, "format") == LibraryDoc.FORMAT_NAME) return parseV2(root) to false
        if (get(root, "favorites") is JSONArray || get(root, "playlists") is JSONArray)
            return migrateV1(root, deviceId, nowMs) to true
        throw NotALibraryException()
    }

    // Busca de chave sem diferenciar maiúsculas (o PC antigo usava "Favorites", o Android "favorites").
    private fun get(o: JSONObject, key: String): Any? {
        if (o.has(key)) return o.get(key)
        val it = o.keys()
        while (it.hasNext()) { val k = it.next(); if (k.equals(key, ignoreCase = true)) return o.get(k) }
        return null
    }
    private fun str(o: JSONObject, key: String): String = get(o, key) as? String ?: ""
    private fun int(o: JSONObject, key: String): Int = (get(o, key) as? Number)?.toInt() ?: 0
    private fun objs(o: JSONObject?, key: String): List<JSONObject> {
        val a = o?.let { get(it, key) } as? JSONArray ?: return emptyList()
        return (0 until a.length()).mapNotNull { a.opt(it) as? JSONObject }
    }

    private fun readTrack(o: JSONObject) = LibTrack(str(o, "id"), str(o, "title"), str(o, "channel"), int(o, "duration"))

    private fun readItem(o: JSONObject): LibItem? {
        val t = get(o, "track") as? JSONObject ?: return null
        val item = LibItem(readTrack(t), parseIso(str(o, "addedAt")), parseIso(str(o, "updatedAt")), str(o, "deviceId"))
        if (item.updatedAt == 0L) item.updatedAt = item.addedAt
        return if (item.track.id.isBlank()) null else item
    }

    private fun readTomb(o: JSONObject): LibTombstone? {
        val t = LibTombstone(str(o, "id"), parseIso(str(o, "deletedAt")), str(o, "deviceId"))
        return if (t.id.isBlank()) null else t
    }

    private fun parseV2(root: JSONObject): LibraryDoc {
        val doc = LibraryDoc(str(root, "deviceId"), parseIso(str(root, "updatedAt")))
        val fav = get(root, "favorites") as? JSONObject
        doc.favorites = dedup(objs(fav, "items").map(::readItem))
        doc.favoriteTombstones = dedupTombs(objs(fav, "tombstones").map(::readTomb))
        for (p in objs(root, "playlists")) {
            val id = str(p, "id")
            if (id.isBlank() || doc.playlists.any { it.id == id }) continue
            val pl = LibPlaylist(
                id, str(p, "name"), parseIso(str(p, "createdAt")), parseIso(str(p, "updatedAt")), str(p, "deviceId"),
                dedup(objs(p, "items").map(::readItem)), dedupTombs(objs(p, "tombstones").map(::readTomb)),
            )
            if (pl.createdAt == 0L) pl.createdAt = pl.updatedAt
            doc.playlists.add(pl)
        }
        doc.playlistTombstones = dedupTombs(objs(root, "playlistTombstones").map(::readTomb))
        (get(root, "history") as? JSONObject)?.let { doc.history = readHistory(it) }
        return doc
    }

    private fun readHistory(h: JSONObject): LibHistory {
        val hist = LibHistory()
        for (t in objs(h, "tracks").map(::readTrack)) if (t.id.isNotBlank() && t.id !in hist.tracks) hist.tracks[t.id] = t
        val seen = HashSet<String>()
        for (o in objs(h, "plays")) {
            val p = LibPlay(str(o, "trackId"), parseIso(str(o, "playedAt")), str(o, "deviceId"))
            if (p.trackId.isEmpty() || p.playedAt == 0L || p.trackId !in hist.tracks || !seen.add(p.key)) continue
            hist.plays.add(p)
        }
        return hist
    }

    /**
     * Lê o history.json. Aceita o formato 2 e os formatos antigos (PC: {"Recent": [...]}; Android: lista de faixas),
     * que viram reproduções "agora", separadas por 1 ms para manter a ordem. Devolve o histórico e se houve migração.
     */
    fun parseHistoryFile(json: String, deviceId: String, nowMs: Long): Pair<LibHistory, Boolean> {
        val text = json.trim()
        val old: List<JSONObject> = if (text.startsWith("[")) {
            val a = try { JSONArray(text) } catch (_: Exception) { throw NotALibraryException() }
            (0 until a.length()).mapNotNull { a.opt(it) as? JSONObject }
        } else {
            val o = try { JSONObject(text) } catch (_: Exception) { throw NotALibraryException() }
            if (str(o, "format") == HISTORY_FORMAT_NAME) return readHistory(o) to false
            if (get(o, "recent") !is JSONArray) throw NotALibraryException()
            objs(o, "recent")
        }
        val hist = LibHistory()
        var i = 0
        for (t in old.map(::readTrack)) {
            if (t.id.isBlank() || t.id in hist.tracks) continue
            hist.tracks[t.id] = t
            hist.plays.add(LibPlay(t.id, nowMs - i, deviceId))
            i++
        }
        return hist to true
    }

    fun serializeHistoryFile(h: LibHistory, deviceId: String): String {
        val root = JSONObject().put("format", HISTORY_FORMAT_NAME).put("schemaVersion", LibraryDoc.SCHEMA_VERSION).put("deviceId", deviceId)
        val hj = historyJson(h)
        root.put("tracks", hj.get("tracks")).put("plays", hj.get("plays"))
        return root.toString(2)
    }

    private fun historyJson(h: LibHistory): JSONObject {
        val used = h.plays.map { it.trackId }.toSet()
        return JSONObject()
            .put("tracks", JSONArray().also { a ->
                h.tracks.values.filter { it.id in used }.sortedBy { it.id }.forEach {
                    a.put(JSONObject().put("id", it.id).put("title", it.title).put("channel", it.channel).put("duration", it.duration))
                }
            })
            .put("plays", JSONArray().also { a ->
                sortPlays(h.plays).forEach { a.put(JSONObject().put("trackId", it.trackId).put("playedAt", iso(it.playedAt)).put("deviceId", it.deviceId)) }
            })
    }

    private fun sortPlays(plays: List<LibPlay>): List<LibPlay> =
        plays.sortedWith(compareBy<LibPlay> { it.playedAt }.thenBy { it.trackId }.thenBy { it.deviceId })

    private fun dedup(items: List<LibItem?>): MutableList<LibItem> {
        val map = LinkedHashMap<String, LibItem>()
        for (i in items) {
            if (i == null) continue
            val cur = map[i.track.id]
            if (cur == null || newer(i.updatedAt, i.deviceId, cur.updatedAt, cur.deviceId)) map[i.track.id] = i
        }
        return map.values.toMutableList()
    }

    private fun dedupTombs(tombs: List<LibTombstone?>): MutableList<LibTombstone> {
        val map = LinkedHashMap<String, LibTombstone>()
        for (t in tombs) {
            if (t == null) continue
            val cur = map[t.id]
            if (cur == null || newer(t.deletedAt, t.deviceId, cur.deletedAt, cur.deviceId)) map[t.id] = t
        }
        return map.values.toMutableList()
    }

    /** Formato antigo: datas criadas agora, escalonadas por milissegundo para manter a ordem atual. */
    private fun migrateV1(root: JSONObject, deviceId: String, now: Long): LibraryDoc {
        val doc = LibraryDoc(deviceId, now)
        var i = 0
        for (o in objs(root, "favorites")) {
            val t = readTrack(o)
            if (t.id.isBlank() || doc.favorites.any { it.track.id == t.id }) continue
            doc.favorites.add(LibItem(t, now - i, now - i, deviceId))
            i++
        }
        val pls = objs(root, "playlists")
        for ((j, o) in pls.withIndex()) {
            val id = str(o, "id").ifBlank { UUID.randomUUID().toString().replace("-", "") }
            if (doc.playlists.any { it.id == id }) continue
            val at = now - (pls.size - j)
            val pl = LibPlaylist(id, str(o, "name").ifEmpty { "Playlist" }, at, at, deviceId)
            val unique = objs(o, "tracks").map(::readTrack).filter { it.id.isNotBlank() }.distinctBy { it.id }
            for ((k, t) in unique.withIndex()) {
                val ta = now - (unique.size - k)
                pl.items.add(LibItem(t, ta, ta, deviceId))
            }
            doc.playlists.add(pl)
        }
        return doc
    }

    // ---------------------------------------------------------------- gravação

    fun serialize(doc: LibraryDoc): String {
        fun track(t: LibTrack) = JSONObject().put("id", t.id).put("title", t.title).put("channel", t.channel).put("duration", t.duration)
        fun item(i: LibItem) = JSONObject().put("track", track(i.track)).put("addedAt", iso(i.addedAt))
            .put("updatedAt", iso(i.updatedAt)).put("deviceId", i.deviceId)
        fun tomb(t: LibTombstone) = JSONObject().put("id", t.id).put("deletedAt", iso(t.deletedAt)).put("deviceId", t.deviceId)
        fun tombs(l: List<LibTombstone>) = JSONArray().also { a -> l.sortedBy { it.id }.forEach { a.put(tomb(it)) } }

        val root = JSONObject()
            .put("format", LibraryDoc.FORMAT_NAME)
            .put("schemaVersion", LibraryDoc.SCHEMA_VERSION)
            .put("deviceId", doc.deviceId)
            .put("updatedAt", iso(doc.updatedAt))
            .put("favorites", JSONObject()
                .put("items", JSONArray().also { a -> doc.favoritesOrdered().forEach { a.put(item(it)) } })
                .put("tombstones", tombs(doc.favoriteTombstones)))
            .put("playlists", JSONArray().also { arr ->
                doc.playlistsOrdered().forEach { p ->
                    arr.put(JSONObject().put("id", p.id).put("name", p.name)
                        .put("createdAt", iso(p.createdAt)).put("updatedAt", iso(p.updatedAt)).put("deviceId", p.deviceId)
                        .put("items", JSONArray().also { a -> LibraryDoc.itemsOrdered(p).forEach { a.put(item(it)) } })
                        .put("tombstones", tombs(p.tombstones)))
                }
            })
            .put("playlistTombstones", tombs(doc.playlistTombstones))
        doc.history?.let { root.put("history", historyJson(it)) }
        return root.toString(2)
    }

    // ---------------------------------------------------------------- junção

    /** a é mais recente que b? Empate na data: vence o deviceId maior (resultado igual nos dois aparelhos). */
    private fun newer(a: Long, aDev: String, b: Long, bDev: String): Boolean = if (a != b) a > b else aDev > bDev

    /** Junta a biblioteca importada na local. Nunca substitui: une por ID e aplica as regras de data e tombstones. */
    fun merge(local: LibraryDoc, imported: LibraryDoc): LibraryDoc {
        val result = LibraryDoc(local.deviceId, maxOf(local.updatedAt, imported.updatedAt))
        mergeItems(local.favorites, local.favoriteTombstones, imported.favorites, imported.favoriteTombstones).let {
            result.favorites = it.first; result.favoriteTombstones = it.second
        }

        val byId = LinkedHashMap<String, LibPlaylist>()
        for (p in local.playlists + imported.playlists) {
            val cur = byId[p.id]
            if (cur == null) { byId[p.id] = clone(p); continue }
            val winner = if (newer(p.updatedAt, p.deviceId, cur.updatedAt, cur.deviceId)) p else cur
            val merged = LibPlaylist(p.id, winner.name, minOf(p.createdAt, cur.createdAt), winner.updatedAt, winner.deviceId)
            mergeItems(cur.items, cur.tombstones, p.items, p.tombstones).let { merged.items = it.first; merged.tombstones = it.second }
            byId[p.id] = merged
        }

        val keptTombs = mutableListOf<LibTombstone>()
        for (t in dedupTombs(local.playlistTombstones + imported.playlistTombstones)) {
            val p = byId[t.id]
            if (p != null) {
                // A exclusão vence se for mais nova que a última alteração da playlist; empate: a playlist fica.
                if (t.deletedAt > p.lastChange) { byId.remove(t.id); keptTombs.add(t) }
            } else keptTombs.add(t)
        }
        result.playlists = byId.values.toMutableList()
        result.playlistTombstones = keptTombs
        if (local.history != null || imported.history != null)
            result.history = mergeHistory(local.history ?: LibHistory(), imported.history ?: LibHistory())
        return result
    }

    /** União das reproduções (a mesma reprodução não duplica). Dados da faixa: os locais têm preferência. */
    fun mergeHistory(local: LibHistory, imported: LibHistory): LibHistory {
        val h = LibHistory()
        for (t in local.tracks.values + imported.tracks.values) if (t.id !in h.tracks) h.tracks[t.id] = t
        val seen = HashSet<String>()
        for (p in local.plays + imported.plays) if (seen.add(p.key)) h.plays.add(p)
        return h
    }

    private fun clone(p: LibPlaylist) =
        LibPlaylist(p.id, p.name, p.createdAt, p.updatedAt, p.deviceId, p.items.toMutableList(), p.tombstones.toMutableList())

    private fun mergeItems(
        aItems: List<LibItem>, aTombs: List<LibTombstone>, bItems: List<LibItem>, bTombs: List<LibTombstone>,
    ): Pair<MutableList<LibItem>, MutableList<LibTombstone>> {
        val items = LinkedHashMap<String, LibItem>()
        dedup(aItems + bItems).forEach { items[it.track.id] = it }
        val keptTombs = mutableListOf<LibTombstone>()
        for (t in dedupTombs(aTombs + bTombs)) {
            val item = items[t.id]
            if (item != null) {
                // O tombstone vence se for mais novo que o item; empate: o item fica.
                if (t.deletedAt > item.updatedAt) { items.remove(t.id); keptTombs.add(t) }
            } else keptTombs.add(t)
        }
        return items.values.toMutableList() to keptTombs
    }

    // ---------------------------------------------------------------- limpeza de tombstones

    /** Descarta tombstones com mais de 1 ano e, passando de 5.000, os mais antigos. */
    fun prune(doc: LibraryDoc, nowMs: Long) {
        val limit = nowMs - TOMBSTONE_MAX_AGE_MS
        doc.favoriteTombstones.removeAll { it.deletedAt < limit }
        doc.playlistTombstones.removeAll { it.deletedAt < limit }
        doc.playlists.forEach { p -> p.tombstones.removeAll { it.deletedAt < limit } }

        val lists = listOf(doc.favoriteTombstones, doc.playlistTombstones) + doc.playlists.map { it.tombstones }
        val excess = lists.flatten().sortedByDescending { it.deletedAt }.drop(TOMBSTONE_MAX_COUNT)
        if (excess.isEmpty()) { doc.history?.let { pruneHistory(it, nowMs) }; return }
        val drop = Collections.newSetFromMap(IdentityHashMap<LibTombstone, Boolean>()).apply { addAll(excess) }
        lists.forEach { l -> l.removeAll { it in drop } }
        doc.history?.let { pruneHistory(it, nowMs) }
    }

    /** Guarda as reproduções dos últimos 180 dias, no máximo 5.000 (as mais novas), e só as faixas citadas. */
    fun pruneHistory(h: LibHistory, nowMs: Long) {
        val limit = nowMs - HISTORY_MAX_AGE_MS
        h.plays = sortPlays(h.plays.filter { it.playedAt >= limit }).takeLast(HISTORY_MAX_COUNT).toMutableList()
        val used = h.plays.map { it.trackId }.toSet()
        h.tracks.keys.retainAll(used)
    }

    // ---------------------------------------------------------------- consultas do Início

    /** "Tocou recentemente": faixas distintas, da última reprodução para trás. */
    fun recent(h: LibHistory, count: Int = RECENT_COUNT): List<LibTrack> =
        sortPlays(h.plays).asReversed().map { it.trackId }.distinct().mapNotNull { h.tracks[it] }.take(count)

    /** "Sua semana": mais tocadas nos últimos 7 dias; empate: a tocada mais recentemente. */
    fun weekTop(h: LibHistory, nowMs: Long, count: Int = WEEK_COUNT): List<LibTrack> =
        h.plays.filter { it.playedAt >= nowMs - 7 * DAY && it.trackId in h.tracks }
            .groupBy { it.trackId }.entries
            .sortedWith(compareByDescending<Map.Entry<String, List<LibPlay>>> { it.value.size }
                .thenByDescending { e -> e.value.maxOf { it.playedAt } }.thenBy { it.key })
            .take(count).map { h.tracks.getValue(it.key) }

    /** "Redescubra": favoritas sem tocar há 30 dias (nunca tocada conta desde que virou favorita), da mais esquecida. */
    fun rediscover(favorites: List<LibItem>, h: LibHistory, nowMs: Long, count: Int = REDISCOVER_COUNT): List<LibTrack> {
        val last = HashMap<String, Long>()
        for (p in h.plays) if (p.playedAt > (last[p.trackId] ?: Long.MIN_VALUE)) last[p.trackId] = p.playedAt
        return favorites.map { it.track to (last[it.track.id] ?: it.addedAt) }
            .filter { it.second < nowMs - 30 * DAY }
            .sortedWith(compareBy<Pair<LibTrack, Long>> { it.second }.thenBy { it.first.id })
            .take(count).map { it.first }
    }

    // ---------------------------------------------------------------- resumo

    fun diff(before: LibraryDoc, after: LibraryDoc): MergeSummary {
        val bf = before.favorites.map { it.track.id }.toSet()
        val af = after.favorites.map { it.track.id }.toSet()
        val bp = before.playlists.associateBy { it.id }
        val ap = after.playlists.associateBy { it.id }
        var tAdded = 0
        var tRemoved = 0
        for ((id, p) in ap) {
            val bt = bp[id]?.items?.map { it.track.id }?.toSet() ?: emptySet()
            val at = p.items.map { it.track.id }.toSet()
            tAdded += at.count { it !in bt }
            tRemoved += bt.count { it !in at }
        }
        for ((id, b) in bp) if (id !in ap) tRemoved += b.items.size
        val bh = before.history?.plays?.map { it.key }?.toSet() ?: emptySet()
        val playsAdded = after.history?.plays?.count { it.key !in bh } ?: 0
        return MergeSummary(
            af.count { it !in bf }, bf.count { it !in af },
            ap.keys.count { it !in bp }, bp.keys.count { it !in ap },
            tAdded, tRemoved, playsAdded,
        )
    }
}
