using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

public sealed class YtDlpException : Exception
{
    public YtDlpException(string message) : base(message) { }
}

public sealed record ProcResult(int ExitCode, string Stdout, string Stderr);
public sealed record FormatInfo(IReadOnlyList<int> Heights, double BestAudioKbps, string BestAudioCodec);

public sealed class DownloadRequest
{
    public bool Video { get; set; }
    public string AudioFormat { get; set; } = "original";   // original | mp3 | m4a | flac | wav | opus
    public int AudioKbps { get; set; }                       // 0 = melhor (VBR)
    public int Height { get; set; }                          // 0 = melhor
    public string Container { get; set; } = "mp4";           // mp4 | mkv | webm
    public string Folder { get; set; } = "";
}

public static class YtDlp
{
    static bool _updatedThisSession;
    static readonly SemaphoreSlim UpdateLock = new(1, 1);

    static List<string> BaseArgs()
    {
        var a = new List<string> { "--ignore-config", "--no-warnings", "--socket-timeout", "20", "--retries", "5", "--fragment-retries", "5" };
        var ff = Tools.FindFfmpeg();
        if (ff != null) { a.Add("--ffmpeg-location"); a.Add(ff); }
        var cb = AppSettings.Current.CookiesBrowser;
        if (!string.IsNullOrEmpty(cb) && cb != "none") { a.Add("--cookies-from-browser"); a.Add(cb); }
        return a;
    }

    public static async Task<ProcResult> RunAsync(IEnumerable<string> args, CancellationToken ct,
        Action<string>? onOut = null, bool collectOut = true)
    {
        var exe = Tools.FindYtDlp() ?? throw new YtDlpException("Componentes ainda não instalados (yt-dlp).");
        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = AppPaths.Root
        };
        foreach (var a in BaseArgs()) psi.ArgumentList.Add(a);
        foreach (var a in args) psi.ArgumentList.Add(a);
        // Garante que o yt-dlp ache Deno e FFmpeg instalados na pasta do app
        psi.Environment["PATH"] = AppPaths.Bin + Path.PathSeparator + (Environment.GetEnvironmentVariable("PATH") ?? "");
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";

        var so = new StringBuilder();
        var se = new StringBuilder();
        using var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        proc.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            if (collectOut) lock (so) { if (so.Length < 8_000_000) so.AppendLine(e.Data); }
            try { onOut?.Invoke(e.Data); } catch { }
        };
        proc.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (se) { if (se.Length < 64_000) se.AppendLine(e.Data); }
            try { onOut?.Invoke(e.Data); } catch { }
        };

        ct.ThrowIfCancellationRequested();
        proc.Start();
        JobObject.Add(proc);
        try { proc.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        using var reg = ct.Register(() => { try { proc.Kill(true); } catch { } });
        await proc.WaitForExitAsync();
        ct.ThrowIfCancellationRequested();
        return new ProcResult(proc.ExitCode, so.ToString(), se.ToString());
    }

    // ---------- Busca e links ----------

    public static async Task<List<Track>> SearchAsync(string query, int count, CancellationToken ct)
    {
        try
        {
            var fast = await OnlineSearch.TracksAsync(query, count, ct);
            if (fast.Count > 0) return fast;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            AppPaths.Log("Busca direta falhou, usando yt-dlp: " + ex.Message);
        }
        var r = await RunAsync(new[] { "--flat-playlist", "-j", $"ytsearch{count}:{query}" }, ct);
        if (r.ExitCode != 0 && string.IsNullOrWhiteSpace(r.Stdout)) throw new YtDlpException(Friendly(r.Stderr));
        return ParseTracks(r.Stdout, out _);
    }

    public static async Task<List<OnlinePlaylist>> SearchPlaylistsAsync(string query, int count, CancellationToken ct)
    {
        try
        {
            var fast = await OnlineSearch.PlaylistsAsync(query, count, ct);
            if (fast.Count > 0) return fast;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            AppPaths.Log("Busca direta de playlists falhou, usando yt-dlp: " + ex.Message);
        }
        // O filtro "Playlist" é aplicado pela própria fonte de áudio.
        var url = "https://www.youtube.com/results?search_query=" + Uri.EscapeDataString(query)
                  + "&sp=EgIQAw%253D%253D";
        var r = await RunAsync(new[] { "--flat-playlist", "-j", "--playlist-end",
            count.ToString(System.Globalization.CultureInfo.InvariantCulture), "--", url }, ct);
        if (r.ExitCode != 0 && string.IsNullOrWhiteSpace(r.Stdout)) throw new YtDlpException(Friendly(r.Stderr));
        return ParsePlaylistResults(r.Stdout);
    }

    public static List<OnlinePlaylist> ParsePlaylistResults(string jsonLines)
    {
        var results = new List<OnlinePlaylist>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in jsonLines.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] != '{') continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                var url = Str(e, "url");
                if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                    !uri.AbsolutePath.Equals("/playlist", StringComparison.OrdinalIgnoreCase)) continue;
                var id = Str(e, "id");
                var title = Str(e, "title").Trim();
                if (string.IsNullOrWhiteSpace(id) || title.Length == 0 || !seen.Add(id)) continue;
                var channel = Str(e, "channel");
                if (channel.Length == 0) channel = Str(e, "uploader");
                var thumbnail = Str(e, "thumbnail");
                if (e.TryGetProperty("thumbnails", out var thumbs) && thumbs.ValueKind == JsonValueKind.Array)
                    foreach (var thumb in thumbs.EnumerateArray())
                    {
                        if (thumb.ValueKind != JsonValueKind.Object) continue;
                        var candidate = Str(thumb, "url");
                        if (!string.IsNullOrWhiteSpace(candidate)) thumbnail = candidate;
                    }
                results.Add(new OnlinePlaylist(id, title, channel.Trim(), thumbnail));
            }
            catch (JsonException) { }
        }
        return results;
    }

    public static async Task<(List<Track> Tracks, bool IsPlaylist, string? PlaylistTitle)> ResolveLinkAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            throw new YtDlpException("Link inválido.");
        bool playlist = uri.AbsolutePath.StartsWith("/playlist", StringComparison.OrdinalIgnoreCase);
        var args = new List<string> { "--flat-playlist", "-j" };
        if (!playlist) args.Add("--no-playlist");
        args.Add("--"); args.Add(url);
        var r = await RunAsync(args, ct);
        if (r.ExitCode != 0 && string.IsNullOrWhiteSpace(r.Stdout)) throw new YtDlpException(Friendly(r.Stderr));
        var tracks = ParseTracks(r.Stdout, out var title);
        return (tracks, playlist, title);
    }

    public static List<Track> ParseTracks(string jsonLines, out string? playlistTitle)
    {
        playlistTitle = null;
        var list = new List<Track>();
        var seen = new HashSet<string>();
        foreach (var raw in jsonLines.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 2 || line[0] != '{') continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var e = doc.RootElement;
                if (string.IsNullOrEmpty(playlistTitle)) playlistTitle = Str(e, "playlist_title");
                var t = ParseTrack(e);
                if (t != null && seen.Add(t.Id)) list.Add(t);
            }
            catch { /* linha inválida: ignora */ }
        }
        if (string.IsNullOrEmpty(playlistTitle)) playlistTitle = null;
        return list;
    }

    static Track? ParseTrack(JsonElement e)
    {
        var id = Str(e, "id");
        if (id.Length != 11) return null;
        var live = Str(e, "live_status");
        if (live is "is_live" or "is_upcoming") return null;
        var title = Str(e, "title");
        if (string.IsNullOrWhiteSpace(title) || title.StartsWith("[Private") || title.StartsWith("[Deleted")) return null;
        var channel = Str(e, "channel");
        if (channel.Length == 0) channel = Str(e, "uploader");
        int dur = 0;
        if (e.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number && d.TryGetDouble(out var dv)) dur = (int)Math.Round(dv);
        return new Track { Id = id, Title = title.Trim(), Channel = channel.Trim(), Duration = dur };
    }

    static string Str(JsonElement e, string name)
        => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static async Task<FormatInfo> GetFormatsAsync(string url, CancellationToken ct)
    {
        var r = await RunAsync(new[] { "-J", "--no-playlist", "--", url }, ct);
        if (r.ExitCode != 0) throw new YtDlpException(Friendly(r.Stderr));
        return ParseFormats(r.Stdout);
    }

    public static FormatInfo ParseFormats(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var heights = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));
        double bestAbr = 0; string codec = "";
        if (doc.RootElement.TryGetProperty("formats", out var fmts) && fmts.ValueKind == JsonValueKind.Array)
        {
            foreach (var f in fmts.EnumerateArray())
            {
                var vc = Str(f, "vcodec"); var ac = Str(f, "acodec");
                if (vc.Length > 0 && vc != "none" && f.TryGetProperty("height", out var h) && h.ValueKind == JsonValueKind.Number && h.TryGetInt32(out var hv) && hv > 0)
                    heights.Add(hv);
                if (vc == "none" && ac.Length > 0 && ac != "none" && f.TryGetProperty("abr", out var ab) && ab.ValueKind == JsonValueKind.Number && ab.TryGetDouble(out var av) && av > bestAbr)
                {
                    bestAbr = av;
                    codec = ac.StartsWith("mp4a") ? "AAC" : ac.StartsWith("opus") ? "Opus" : ac;
                }
            }
        }
        return new FormatInfo(heights.ToList(), bestAbr, codec);
    }

    // ---------- Argumentos de download ----------

    public static List<string> BuildDownloadArgs(Track t, DownloadRequest r)
    {
        var a = new List<string>
        {
            "--no-playlist", "--windows-filenames", "--newline", "--no-overwrites", "--no-mtime",
            "--embed-metadata", "-P", r.Folder, "-o", "%(title).150B.%(ext)s"
        };
        if (!r.Video)
        {
            var fmt = (r.AudioFormat ?? "original").ToLowerInvariant();
            a.AddRange(new[] { "-f", "bestaudio/best" });
            if (fmt != "original")
            {
                a.AddRange(new[] { "-x", "--audio-format", fmt });
                if (fmt is "mp3" or "m4a")
                    a.AddRange(new[] { "--audio-quality", r.AudioKbps > 0 ? r.AudioKbps + "K" : "0" });
            }
            if (fmt is "mp3" or "m4a")
                a.AddRange(new[] { "--embed-thumbnail", "--convert-thumbnails", "jpg" });
        }
        else
        {
            var c = (r.Container ?? "mp4").ToLowerInvariant();
            var h = r.Height > 0 ? $"[height<={r.Height}]" : "";
            string sel = c switch
            {
                "mp4" => $"bv*{h}[vcodec^=avc1]+ba[ext=m4a]/bv*{h}+ba/b{h}",
                "webm" => $"bv*{h}[ext=webm]+ba[ext=webm]/bv*{h}+ba/b{h}",
                _ => $"bv*{h}+ba/b{h}"
            };
            a.AddRange(new[] { "-f", sel, "--merge-output-format", c });
        }
        a.Add("--"); a.Add(t.Url);
        return a;
    }

    // ---------- Erros e atualização ----------

    public static string Friendly(string stderr)
    {
        var line = (stderr ?? "").Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Contains("ERROR", StringComparison.OrdinalIgnoreCase)) ?? "";
        var s = line.ToLowerInvariant();
        if (s.Contains("sign in to confirm") || s.Contains("not a bot")) return "A fonte de áudio pediu verificação anti-robô. Tente de novo mais tarde ou ative cookies do navegador em Configurações.";
        if (s.Contains("private video")) return "Este vídeo é privado.";
        if (s.Contains("requested format")) return "A fonte de áudio não liberou o áudio desta faixa. Em Configurações, clique em “Atualizar yt-dlp” e tente de novo.";
        if (s.Contains("video unavailable") || s.Contains("has been removed")) return "Vídeo indisponível.";
        if (s.Contains("confirm your age") || s.Contains("age-restricted") || s.Contains("age restricted")) return "Vídeo restrito por idade (ative cookies do navegador em Configurações).";
        if (s.Contains("429")) return "Muitas requisições à fonte de áudio. Aguarde alguns minutos.";
        if (s.Contains("getaddrinfo") || s.Contains("timed out") || s.Contains("unable to download") || s.Contains("network")) return "Sem conexão com a internet (ou a fonte de áudio não respondeu).";
        if (s.Contains("max-filesize") || s.Contains("larger than")) return "Arquivo grande demais para reprodução em cache.";
        if (s.Contains("filter")) return "Transmissões ao vivo não são suportadas.";
        if (line.Length > 0) return line.Length > 220 ? line[..220] + "…" : line;
        return "Falha desconhecida ao executar o yt-dlp.";
    }

    public static bool LooksLikeStaleExtractor(string stderr)
    {
        var s = (stderr ?? "").ToLowerInvariant();
        return s.Contains("unable to extract") || s.Contains("nsig") || s.Contains("http error 403")
            || s.Contains("requested format is not available") || s.Contains("sign in to confirm")
            || s.Contains("signature") || s.Contains("player response");
    }

    public static async Task<string> GetVersionAsync()
    {
        try
        {
            var r = await RunAsync(new[] { "--version" }, CancellationToken.None);
            return r.Stdout.Trim();
        }
        catch { return "?"; }
    }

    public static async Task<string> UpdateAsync(CancellationToken ct)
    {
        var exe = Tools.FindYtDlp();
        if (exe == null) return "yt-dlp não instalado.";
        if (!exe.StartsWith(AppPaths.Bin, StringComparison.OrdinalIgnoreCase))
            return "yt-dlp do sistema: atualize com 'winget upgrade yt-dlp.yt-dlp'.";
        var r = await RunAsync(new[] { "-U" }, ct);
        AppSettings.Current.LastUpdateCheckUtc = DateTime.UtcNow;
        var last = r.Stdout.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return last ?? (r.ExitCode == 0 ? "yt-dlp atualizado." : Friendly(r.Stderr));
    }

    /// <summary>Atualiza o yt-dlp no máximo uma vez por sessão (usado quando a fonte de áudio muda algo).</summary>
    public static async Task<bool> TryAutoUpdateAsync()
    {
        await UpdateLock.WaitAsync();
        try
        {
            if (_updatedThisSession) return false;
            _updatedThisSession = true;
            var msg = await UpdateAsync(CancellationToken.None);
            AppPaths.Log("Auto-update yt-dlp: " + msg);
            return Tools.FindYtDlp()?.StartsWith(AppPaths.Bin, StringComparison.OrdinalIgnoreCase) == true;
        }
        catch { return false; }
        finally { UpdateLock.Release(); }
    }
}
