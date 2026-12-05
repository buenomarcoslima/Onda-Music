package com.onda.player

import org.json.JSONArray
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.File

/**
 * Roda os casos compartilhados de tests/biblioteca (os mesmos usados pelos testes do PC).
 * Para mudar ou acrescentar casos, edite tests/biblioteca/gerar-casos.js e rode-o com o Node.
 */
class LibraryFormatTest {
    private fun dir(sub: String): File {
        var d: File? = File("").absoluteFile
        while (d != null && !File(d, "tests/biblioteca").isDirectory) d = d.parentFile
        return File(d ?: error("tests/biblioteca não encontrada"), "tests/biblioteca/$sub")
    }

    private fun files(sub: String) = dir(sub).listFiles { f -> f.name.endsWith(".json") }!!.sortedBy { it.name }

    private fun doc(o: JSONObject) = LibraryFormat.parse(o.toString(), "x", 0).first

    /** Forma canônica: listas ordenadas por ID e datas em milissegundos, para comparar sem depender da ordem. */
    private fun canon(d: LibraryDoc): String {
        fun item(i: LibItem) = JSONObject().put("id", i.track.id).put("title", i.track.title).put("channel", i.track.channel)
            .put("duration", i.track.duration).put("addedAt", i.addedAt).put("updatedAt", i.updatedAt).put("deviceId", i.deviceId)
        fun tomb(t: LibTombstone) = JSONObject().put("id", t.id).put("deletedAt", t.deletedAt).put("deviceId", t.deviceId)
        fun items(l: List<LibItem>) = JSONArray().also { a -> l.sortedBy { it.track.id }.forEach { a.put(item(it)) } }
        fun tombs(l: List<LibTombstone>) = JSONArray().also { a -> l.sortedBy { it.id }.forEach { a.put(tomb(it)) } }
        // Texto montado à mão para a ordem das chaves ser fixa.
        val sb = StringBuilder()
        sb.append("deviceId=").append(d.deviceId).append('\n')
        sb.append("favorites=").append(items(d.favorites)).append('\n')
        sb.append("favoriteTombstones=").append(tombs(d.favoriteTombstones)).append('\n')
        d.playlists.sortedBy { it.id }.forEach { p ->
            sb.append("playlist ").append(p.id).append(" name=").append(p.name).append(" createdAt=").append(p.createdAt)
                .append(" updatedAt=").append(p.updatedAt).append(" deviceId=").append(p.deviceId).append('\n')
                .append("  items=").append(items(p.items)).append('\n')
                .append("  tombstones=").append(tombs(p.tombstones)).append('\n')
        }
        sb.append("playlistTombstones=").append(tombs(d.playlistTombstones)).append('\n')
        sb.append("history=").append(d.history?.let(::histCanon) ?: "null").append('\n')
        return sb.toString()
    }

    @Test fun juncao() {
        val casos = files("casos")
        assertTrue("nenhum caso encontrado", casos.isNotEmpty())
        for (f in casos) {
            val c = JSONObject(f.readText())
            val merged = LibraryFormat.merge(doc(c.getJSONObject("local")), doc(c.getJSONObject("importado")))
            assertEquals(f.name, canon(doc(c.getJSONObject("esperado"))), canon(merged))
        }
    }

    @Test fun juncaoEIdempotente() {
        for (f in files("casos")) {
            val c = JSONObject(f.readText())
            val once = LibraryFormat.merge(doc(c.getJSONObject("local")), doc(c.getJSONObject("importado")))
            val twice = LibraryFormat.merge(once, doc(c.getJSONObject("importado")))
            assertEquals(f.name, canon(once), canon(twice))
            assertFalse(f.name, LibraryFormat.diff(once, twice).changed)
        }
    }

    @Test fun migracao() {
        val casos = files("migracao")
        assertTrue(casos.isNotEmpty())
        for (f in casos) {
            val c = JSONObject(f.readText())
            val now = LibraryFormat.parseIso(c.getString("agora"))
            val (d, migrated) = LibraryFormat.parse(c.getJSONObject("antigo").toString(), c.getString("deviceId"), now)
            assertTrue(f.name, migrated)
            assertEquals(f.name, canon(doc(c.getJSONObject("esperado"))), canon(d))
            // A ordem de exibição continua a do arquivo antigo.
            assertEquals(listOf("f1", "f2"), d.favoritesOrdered().map { it.track.id })
            assertEquals(listOf("p1", "p2"), d.playlistsOrdered().map { it.id })
            assertEquals(listOf("a", "b"), LibraryDoc.itemsOrdered(d.playlists.first { it.id == "p1" }).map { it.track.id })
        }
    }

    @Test fun gravarELerDeNovoDaOMesmoResultado() {
        val c = JSONObject(File(dir("casos"), "12-faixa-removida-da-playlist.json").readText())
        val d = doc(c.getJSONObject("esperado"))
        val (again, migrated) = LibraryFormat.parse(LibraryFormat.serialize(d), "x", 0)
        assertFalse(migrated)
        assertEquals(canon(d), canon(again))
    }

    @Test fun podaTombstonesAntigosEExcedentes() {
        val now = LibraryFormat.parseIso("2027-06-01T00:00:00Z")
        val day = 24L * 60 * 60 * 1000
        val d = LibraryDoc()
        d.favoriteTombstones.add(LibTombstone("velho", now - 366 * day, ""))
        d.favoriteTombstones.add(LibTombstone("recente", now - 1000, ""))   // o mais novo de todos
        for (i in 0 until LibraryFormat.TOMBSTONE_MAX_COUNT + 5) d.playlistTombstones.add(LibTombstone("p$i", now - day - i, ""))
        LibraryFormat.prune(d, now)
        assertFalse(d.favoriteTombstones.any { it.id == "velho" })
        assertTrue(d.favoriteTombstones.any { it.id == "recente" })
        assertEquals(LibraryFormat.TOMBSTONE_MAX_COUNT, d.favoriteTombstones.size + d.playlistTombstones.size)
        // Os descartados são os mais antigos.
        assertFalse(d.playlistTombstones.any { it.id == "p${LibraryFormat.TOMBSTONE_MAX_COUNT + 4}" })
    }

    @Test fun arquivoQueNaoEBibliotecaEhRecusado() {
        for (s in listOf("{\"qualquer\":1}", "não é json")) {
            try { LibraryFormat.parse(s, "x", 0); fail("aceitou: $s") } catch (_: NotALibraryException) { }
        }
    }

    @Test fun resumoContaOQueMudou() {
        val c = JSONObject(File(dir("casos"), "08-playlist-apagada.json").readText())
        val local = doc(c.getJSONObject("local"))
        val s = LibraryFormat.diff(local, LibraryFormat.merge(local, doc(c.getJSONObject("importado"))))
        assertEquals(1, s.playlistsRemoved)
        assertEquals(1, s.tracksRemoved)
        assertEquals(0, s.favoritesAdded)
    }

    @Test fun dataIsoIdaEVolta() {
        val ms = LibraryFormat.parseIso("2026-03-04T05:06:07.089Z")
        assertEquals("2026-03-04T05:06:07.089Z", LibraryFormat.iso(ms))
        assertEquals(LibraryFormat.parseIso("2026-01-01T00:00:01Z"), LibraryFormat.parseIso("2026-01-01T00:00:01.000Z"))
    }

    // ---------------------------------------------------------------- histórico (Fase 6)

    private fun histCanon(h: LibHistory): String {
        val sb = StringBuilder()
        h.tracks.values.sortedBy { it.id }.forEach { sb.append("track ").append(it.id).append('|').append(it.title).append('|')
            .append(it.channel).append('|').append(it.duration).append('\n') }
        h.plays.sortedBy { it.key }.forEach { sb.append("play ").append(it.trackId).append('|').append(it.playedAt).append('|')
            .append(it.deviceId).append('\n') }
        return sb.toString()
    }

    private fun hist(name: String) = JSONObject(File(dir("historico"), "$name.json").readText())
    private fun readHist(o: JSONObject) =
        LibraryFormat.parse(JSONObject().put("format", "onda-library").put("history", o).toString(), "x", 0).first.history!!
    private fun ids(l: List<LibTrack>) = l.map { it.id }
    private fun strings(a: JSONArray) = (0 until a.length()).map { a.getString(it) }

    @Test fun consultasDoInicio() {
        val c = hist("consultas")
        val now = LibraryFormat.parseIso(c.getString("agora"))
        val h = readHist(c.getJSONObject("historico"))
        val favs = LibraryFormat.parse(JSONObject().put("format", "onda-library")
            .put("favorites", JSONObject().put("items", c.getJSONArray("favoritos"))).toString(), "x", 0).first.favorites
        assertEquals(strings(c.getJSONArray("recentes")), ids(LibraryFormat.recent(h)))
        assertEquals(strings(c.getJSONArray("semana")), ids(LibraryFormat.weekTop(h, now)))
        assertEquals(strings(c.getJSONArray("redescubra")), ids(LibraryFormat.rediscover(favs, h, now)))
    }

    @Test fun migracaoDoHistorico() {
        for (caso in listOf("historico-pc-v1", "historico-android-v1")) {
            val c = hist(caso)
            val (h, migrated) = LibraryFormat.parseHistoryFile(c.get("antigo").toString(), c.getString("deviceId"),
                LibraryFormat.parseIso(c.getString("agora")))
            assertTrue(caso, migrated)
            assertEquals(caso, histCanon(readHist(c.getJSONObject("esperado"))), histCanon(h))
            val (again, m2) = LibraryFormat.parseHistoryFile(LibraryFormat.serializeHistoryFile(h, "pc-a"), "x", 0)
            assertFalse(m2)
            assertEquals(histCanon(h), histCanon(again))
        }
    }

    @Test fun podaDoHistorico() {
        val now = LibraryFormat.parseIso("2027-06-01T00:00:00Z")
        val day = 24L * 60 * 60 * 1000
        val h = LibHistory()
        h.tracks["velha"] = LibTrack("velha"); h.tracks["nova"] = LibTrack("nova")
        h.plays.add(LibPlay("velha", now - 181 * day, "pc-a"))
        for (i in 0 until LibraryFormat.HISTORY_MAX_COUNT + 10) h.plays.add(LibPlay("nova", now - i * 1000L, "pc-a"))
        LibraryFormat.pruneHistory(h, now)
        assertEquals(LibraryFormat.HISTORY_MAX_COUNT, h.plays.size)
        assertFalse(h.plays.any { it.trackId == "velha" })
        assertFalse("velha" in h.tracks)
        assertEquals(now, h.plays.maxOf { it.playedAt })
    }

    @Test fun resumoContaReproducoesNovas() {
        val c = JSONObject(File(dir("casos"), "16-historico-uniao.json").readText())
        val local = doc(c.getJSONObject("local"))
        val s = LibraryFormat.diff(local, LibraryFormat.merge(local, doc(c.getJSONObject("importado"))))
        assertEquals(2, s.playsAdded)
        assertTrue(s.changed)
    }
}
