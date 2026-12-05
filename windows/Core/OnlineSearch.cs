using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

/// <summary>
/// Busca direta na API web da fonte de áudio, sem abrir o yt-dlp (que leva alguns segundos só para iniciar).
/// Se qualquer coisa falhar, o app volta sozinho para o yt-dlp (ver YtDlp.SearchAsync).
/// </summary>
public static class OnlineSearch
{
    const string VideosOnly = "EgIQAQ==";
    const string PlaylistsOnly = "EgIQAw==";
    const string ClientVersion = "2.20250101.00.00";

    static async Task<JsonDocument> PostAsync(string query, string filter, CancellationToken ct)
    {
        var body = JsonSerializer.Serialize(new
        {
            context = new { client = new { clientName = "WEB", clientVersion = ClientVersion, hl = "pt", gl = "BR" } },
            query,
            @params = filter
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://www.youtube.com/youtubei/v1/search?prettyPrint=false")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64; rv:128.0) Gecko/20100101 Firefox/128.0");
        req.Headers.TryAddWithoutValidation("Origin", "https://www.youtube.com");
        req.Headers.TryAddWithoutValidation("X-YouTube-Client-Name", "1");
        req.Headers.TryAddWithoutValidation("X-YouTube-Client-Version", ClientVersion);
        req.Headers.TryAddWithoutValidation("Accept-Language", "pt-BR,pt;q=0.9");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(8));
        using var resp = await Http.Client.SendAsync(req, cts.Token).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
        return JsonDocument.Parse(json);
    }

    // ---------- ajudantes de JSON (o formato da fonte de áudio muda; tudo é tolerante a campos ausentes) ----------

    static void Collect(JsonElement e, List<(string Kind, JsonElement Item)> acc)
    {
        switch (e.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in e.EnumerateObject())
                {
                    if (p.Name is "videoRenderer" or "playlistRenderer" or "lockupViewModel") acc.Add((p.Name, p.Value));
                    else Collect(p.Value, acc);
                }
                break;
            case JsonValueKind.Array:
                foreach (var i in e.EnumerateArray()) Collect(i, acc);
                break;
        }
    }

    static bool Try(JsonElement e, out JsonElement v, params object[] path)
    {
        v = e;
        foreach (var k in path)
        {
            if (k is string s)
            {
                if (v.ValueKind != JsonValueKind.Object || !v.TryGetProperty(s, out var n)) return false;
                v = n;
            }
            else if (k is int i)
            {
                if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() <= i) return false;
                v = v[i];
            }
        }
        return true;
    }

    static string Str(JsonElement t)
    {
        if (t.ValueKind == JsonValueKind.String) return t.GetString() ?? "";
        if (t.ValueKind != JsonValueKind.Object) return "";
        if (t.TryGetProperty("simpleText", out var s) && s.ValueKind == JsonValueKind.String) return s.GetString() ?? "";
        if (t.TryGetProperty("content", out var c) && c.ValueKind == JsonValueKind.String) return c.GetString() ?? "";
        if (t.TryGetProperty("runs", out var r) && r.ValueKind == JsonValueKind.Array)
            return string.Concat(r.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Object && x.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : ""));
        return "";
    }

    static string Prop(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    static int ParseDuration(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        int total = 0;
        foreach (var part in s.Trim().Split(':'))
        {
            if (!int.TryParse(part, out var n)) return 0;
            total = total * 60 + n;
        }
        return total;
    }

    // ---------- faixas ----------

    public static async Task<List<Track>> TracksAsync(string query, int count, CancellationToken ct)
    {
        using var doc = await PostAsync(query, VideosOnly, ct).ConfigureAwait(false);
        var items = new List<(string Kind, JsonElement Item)>();
        Collect(doc.RootElement, items);

        var list = new List<Track>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (kind, it) in items)
        {
            if (kind != "videoRenderer") continue;
            var id = Prop(it, "videoId");
            if (id.Length != 11 || !seen.Add(id)) continue;
            var title = Try(it, out var t, "title") ? Str(t).Trim() : "";
            if (title.Length == 0) continue;
            var channel = Try(it, out var o, "ownerText") ? Str(o).Trim()
                        : Try(it, out var lb, "longBylineText") ? Str(lb).Trim() : "";
            var dur = Try(it, out var l, "lengthText") ? ParseDuration(Str(l)) : 0;
            if (dur <= 0) continue;   // transmissão ao vivo ou sem duração
            list.Add(new Track { Id = id, Title = title, Channel = channel, Duration = dur });
            if (list.Count >= count) break;
        }
        return list;
    }

    // ---------- playlists ----------

    public static async Task<List<OnlinePlaylist>> PlaylistsAsync(string query, int count, CancellationToken ct)
    {
        using var doc = await PostAsync(query, PlaylistsOnly, ct).ConfigureAwait(false);
        var items = new List<(string Kind, JsonElement Item)>();
        Collect(doc.RootElement, items);

        var list = new List<OnlinePlaylist>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (kind, it) in items)
        {
            string id = "", title = "", channel = "", thumb = "";
            if (kind == "playlistRenderer")
            {
                id = Prop(it, "playlistId");
                if (Try(it, out var t, "title")) title = Str(t);
                if (Try(it, out var c, "shortBylineText")) channel = Str(c);
                if (Try(it, out var th, "thumbnails", 0, "thumbnails", 0, "url")) thumb = th.GetString() ?? "";
            }
            else if (kind == "lockupViewModel")
            {
                if (Prop(it, "contentType") != "LOCKUP_CONTENT_TYPE_PLAYLIST") continue;
                id = Prop(it, "contentId");
                if (Try(it, out var t, "metadata", "lockupMetadataViewModel", "title")) title = Str(t);
                if (Try(it, out var c, "metadata", "lockupMetadataViewModel", "metadata", "contentMetadataViewModel",
                        "metadataRows", 0, "metadataParts", 0, "text")) channel = Str(c);
                if (Try(it, out var th, "contentImage", "collectionThumbnailViewModel", "primaryThumbnail",
                        "thumbnailViewModel", "image", "sources", 0, "url")) thumb = th.GetString() ?? "";
            }
            else continue;

            title = title.Trim();
            if (id.Length == 0 || title.Length == 0 || !seen.Add(id)) continue;
            list.Add(new OnlinePlaylist(id, title, channel.Trim(), thumb.Length > 0 ? thumb : null));
            if (list.Count >= count) break;
        }
        return list;
    }
}
