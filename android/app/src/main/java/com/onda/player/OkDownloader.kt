package com.onda.player

import okhttp3.OkHttpClient
import okhttp3.RequestBody.Companion.toRequestBody
import org.schabi.newpipe.extractor.downloader.Downloader
import org.schabi.newpipe.extractor.downloader.Request
import org.schabi.newpipe.extractor.downloader.Response
import org.schabi.newpipe.extractor.exceptions.ReCaptchaException

const val UA = "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:128.0) Gecko/20100101 Firefox/128.0"

/** Ponte entre o NewPipeExtractor e o OkHttp. */
class OkDownloader(private val client: OkHttpClient) : Downloader() {
    override fun execute(request: Request): Response {
        val method = request.httpMethod()
        val data = request.dataToSend()
        val body = when {
            data != null -> data.toRequestBody()
            method.equals("POST", true) || method.equals("PUT", true) -> ByteArray(0).toRequestBody()
            else -> null
        }
        val rb = okhttp3.Request.Builder().url(request.url()).method(method, body)
            .header("User-Agent", UA)
        for ((name, values) in request.headers()) {
            rb.removeHeader(name)
            values.forEach { rb.addHeader(name, it) }
        }
        client.newCall(rb.build()).execute().use { resp ->
            if (resp.code == 429) throw ReCaptchaException("A fonte de áudio limitou as requisições (429)", request.url())
            val text = resp.body?.string()
            return Response(resp.code, resp.message, resp.headers.toMultimap(), text, resp.request.url.toString())
        }
    }
}
