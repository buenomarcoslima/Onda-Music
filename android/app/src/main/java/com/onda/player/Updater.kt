package com.onda.player

import android.content.ActivityNotFoundException
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableFloatStateOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.content.FileProvider
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import okhttp3.Request
import org.json.JSONObject
import java.io.File
import java.security.MessageDigest
import java.util.concurrent.TimeUnit

data class UpdateInfo(
    val version: String,
    val minVersion: String,
    val notes: String,
    val apkUrl: String?,
    val sumsUrl: String?,
    val pageUrl: String
) {
    fun toJson(): String = JSONObject()
        .put("version", version).put("minVersion", minVersion).put("notes", notes)
        .put("apkUrl", apkUrl ?: "").put("sumsUrl", sumsUrl ?: "").put("pageUrl", pageUrl).toString()

    companion object {
        fun fromJson(s: String?): UpdateInfo? = try {
            val o = JSONObject(s ?: return null)
            UpdateInfo(
                o.getString("version"), o.optString("minVersion", "0.0.0"), o.optString("notes"),
                o.optString("apkUrl").ifBlank { null }, o.optString("sumsUrl").ifBlank { null }, o.optString("pageUrl")
            )
        } catch (_: Exception) { null }
    }
}

/**
 * Atualização do Onda pelas Releases públicas do GitHub.
 * Ao abrir: no máximo uma consulta a cada 24 h, em segundo plano, com timeout curto e falha silenciosa.
 * Atualizar: baixa o Onda.apk para o cache, confere o SHA-256 com o SHA256SUMS.txt e abre o instalador do
 * sistema. O Android sempre pede a confirmação da pessoa: não dá para instalar sozinho.
 */
object Updater {
    private const val REPO = "buenomarcoslima/Onda-Music"
    private const val LATEST_API = "https://api.github.com/repos/$REPO/releases/latest"
    private const val APK_MIME = "application/vnd.android.package-archive"

    var info by mutableStateOf<UpdateInfo?>(null); private set
    var status by mutableStateOf("Verifique se há uma nova versão do Onda."); private set
    var showDialog by mutableStateOf(false)
    var working by mutableStateOf(false); private set
    /** 0..1 durante o download; negativo = indeterminado. */
    var progress by mutableFloatStateOf(-1f); private set
    var dialogMessage by mutableStateOf<String?>(null); private set
    var dialogError by mutableStateOf(false); private set
    /** Falta a permissão "instalar apps desconhecidos" para o Onda. */
    var needsPermission by mutableStateOf(false); private set
    private var checking = false

    private val http by lazy {
        OndaApp.http.newBuilder().connectTimeout(8, TimeUnit.SECONDS).readTimeout(8, TimeUnit.SECONDS).build()
    }

    val available: Boolean get() = info != null

    fun installedVersion(ctx: Context): String = try {
        ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName ?: "0.0.0"
    } catch (_: Exception) { "0.0.0" }

    fun isMandatory(ctx: Context): Boolean = info?.let { UpdateLogic.isBelowMin(installedVersion(ctx), it.minVersion) } ?: false

    // ---------------------------------------------------------------- verificação

    /** Ao abrir o app. */
    suspend fun startupCheck(ctx: Context) {
        val now = System.currentTimeMillis()
        if (UpdateLogic.checkDue(Prefs.lastAppCheck, now)) check(ctx, silent = true)
        else applyKnown(ctx, UpdateInfo.fromJson(Prefs.knownUpdate))
        val i = info ?: return
        if (UpdateLogic.shouldPrompt(i.version, isMandatory(ctx), Prefs.snoozedVersion, Prefs.snoozedUntil, now)) showDialog = true
    }

    fun snooze(ctx: Context) {
        val i = info ?: return
        if (isMandatory(ctx)) return
        Prefs.snoozedVersion = i.version
        Prefs.snoozedUntil = System.currentTimeMillis() + UpdateLogic.DAY_MS
    }

    private fun applyKnown(ctx: Context, known: UpdateInfo?) {
        if (known != null && UpdateLogic.isNewer(known.version, installedVersion(ctx))) {
            info = known
            status = "Nova versão disponível: ${known.version}."
        } else {
            info = null
            if (known != null) Prefs.knownUpdate = null
        }
    }

    /** Consulta a Release mais recente. Manual (silent = false) mostra o resultado em [status]. */
    suspend fun check(ctx: Context, silent: Boolean) {
        if (checking) return
        checking = true
        if (!silent) status = "Verificando atualizações do Onda…"
        try {
            val latest = withContext(Dispatchers.IO) { fetchLatest() }
            Prefs.lastAppCheck = System.currentTimeMillis()
            Prefs.knownUpdate = latest?.takeIf { UpdateLogic.isNewer(it.version, installedVersion(ctx)) }?.toJson()
            applyKnown(ctx, UpdateInfo.fromJson(Prefs.knownUpdate))
            if (info == null) status = if (latest == null) "Nenhuma versão publicada ainda." else "Você está usando a versão mais recente do Onda."
        } catch (e: Exception) {
            if (!silent) status = "Não foi possível verificar agora. Confira a internet e tente de novo."
            else applyKnown(ctx, UpdateInfo.fromJson(Prefs.knownUpdate))
        } finally { checking = false }
    }

    private fun get(url: String): String? {
        val req = Request.Builder().url(url).header("Accept", "application/vnd.github+json").build()
        http.newCall(req).execute().use { r ->
            if (r.code == 404) return null
            if (!r.isSuccessful) throw java.io.IOException("HTTP ${r.code}")
            return r.body?.string()
        }
    }

    private fun fetchLatest(): UpdateInfo? {
        val r = JSONObject(get(LATEST_API) ?: return null)
        if (r.optBoolean("draft") || r.optBoolean("prerelease")) return null
        val v = UpdateLogic.parse(r.optString("tag_name")) ?: return null
        val assets = r.optJSONArray("assets")
        fun asset(name: String): String? {
            for (k in 0 until (assets?.length() ?: 0)) {
                val a = assets!!.getJSONObject(k)
                if (a.optString("name").equals(name, ignoreCase = true)) return a.optString("browser_download_url").ifBlank { null }
            }
            return null
        }
        var minVersion = "0.0.0"
        var notes = r.optString("body")
        asset("update.json")?.let { url ->
            try {
                val u = JSONObject(get(url) ?: "{}")
                UpdateLogic.parse(u.optString("minVersion"))?.let { minVersion = it.joinToString(".") }
                u.optString("notes").takeIf { it.isNotBlank() }?.let { notes = it }
            } catch (_: Exception) { }
        }
        return UpdateInfo(v.joinToString("."), minVersion, notes, asset("Onda.apk"), asset("SHA256SUMS.txt"), r.optString("html_url"))
    }

    // ---------------------------------------------------------------- download e instalação

    private fun say(text: String?, error: Boolean = false) { dialogMessage = text; dialogError = error }

    private fun sha256(f: File): String {
        val md = MessageDigest.getInstance("SHA-256")
        f.inputStream().use { s -> val b = ByteArray(64 * 1024); while (true) { val n = s.read(b); if (n < 0) break; md.update(b, 0, n) } }
        return md.digest().joinToString("") { "%02x".format(it) }
    }

    /** "Atualizar agora": baixa (ou reaproveita o já baixado), confere o SHA-256 e abre o instalador. */
    suspend fun downloadAndInstall(ctx: Context) {
        val i = info ?: return
        if (working) return
        if (i.apkUrl == null || i.sumsUrl == null) { openPage(ctx); return }
        working = true; progress = -1f; needsPermission = false
        say("Baixando a nova versão…")
        try {
            val file = withContext(Dispatchers.IO) {
                val expected = UpdateLogic.findSha256(get(i.sumsUrl) ?: "", "Onda.apk")
                    ?: throw java.io.IOException("O SHA256SUMS.txt da versão não traz o Onda.apk.")
                val dir = File(ctx.cacheDir, "updates").apply { mkdirs() }
                val target = File(dir, "Onda-${i.version}.apk")
                if (target.exists() && sha256(target) == expected) return@withContext target
                dir.listFiles()?.forEach { it.delete() }   // versões antigas baixadas
                val part = File(dir, target.name + ".part")
                val req = Request.Builder().url(i.apkUrl).build()
                OndaApp.http.newCall(req).execute().use { r ->
                    if (!r.isSuccessful) throw java.io.IOException("HTTP ${r.code}")
                    val body = r.body ?: throw java.io.IOException("Resposta vazia")
                    val total = body.contentLength()
                    body.byteStream().use { input ->
                        part.outputStream().use { out ->
                            val buf = ByteArray(64 * 1024); var done = 0L
                            while (true) {
                                val n = input.read(buf); if (n < 0) break
                                out.write(buf, 0, n); done += n
                                if (total > 0) progress = done.toFloat() / total
                            }
                        }
                    }
                }
                if (sha256(part) != expected) {
                    part.delete()
                    throw SecurityException("O arquivo baixado não confere com o SHA-256 publicado. Nada foi alterado; tente de novo.")
                }
                part.renameTo(target)
                target
            }
            install(ctx, file)
        } catch (e: SecurityException) {
            say(e.message, error = true)
        } catch (e: Exception) {
            say("Não foi possível baixar a atualização: ${e.message ?: "erro de rede"}", error = true)
        } finally { working = false; progress = -1f }
    }

    private fun install(ctx: Context, file: File) {
        if (!ctx.packageManager.canRequestPackageInstalls()) {
            needsPermission = true
            say("Na primeira vez, o Android pede que você permita ao Onda instalar apps. Abra as configurações, " +
                "ative \"Permitir desta fonte\", volte aqui e escolha Atualizar agora de novo.")
            return
        }
        val uri = FileProvider.getUriForFile(ctx, ctx.packageName + ".updates", file)
        val intent = Intent(Intent.ACTION_VIEW).setDataAndType(uri, APK_MIME)
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_ACTIVITY_NEW_TASK)
        try {
            ctx.startActivity(intent)
            say("Confirme a instalação na tela do Android. O Onda reabre na versão nova.")
        } catch (_: ActivityNotFoundException) {
            say("Este aparelho não abriu o instalador. Baixe o Onda.apk pela página da versão.", error = true)
        }
    }

    /** Tela do sistema "instalar apps desconhecidos" para o Onda. */
    fun openInstallPermission(ctx: Context) {
        val intent = Intent(Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES, Uri.parse("package:${ctx.packageName}"))
            .addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)
        try { ctx.startActivity(intent) } catch (_: ActivityNotFoundException) {
            say("Abra as Configurações do aparelho, procure \"Instalar apps desconhecidos\" (em Apps ou Segurança) " +
                "e permita para o Onda. Depois volte e escolha Atualizar agora.", error = true)
        }
    }

    fun openPage(ctx: Context) {
        val url = info?.pageUrl?.ifBlank { null } ?: "https://github.com/$REPO/releases/latest"
        try { ctx.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)).addFlags(Intent.FLAG_ACTIVITY_NEW_TASK)) }
        catch (_: ActivityNotFoundException) { say("Sem navegador para abrir: $url", error = true) }
    }

    fun resetDialog() { say(null); needsPermission = false }
}
