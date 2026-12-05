using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

/// <summary>Baixa o melhor áudio (M4A/AAC) para cache local e reproduz de lá. Limita o tamanho do cache.</summary>
public static class AudioCache
{
    static readonly object Lock = new();
    static readonly Dictionary<string, Task<string>> Inflight = new();
    static readonly SemaphoreSlim Gate = new(3);
    static readonly Regex Pct = new(@"^\[download\]\s+(\d+(?:\.\d+)?)%", RegexOptions.Compiled);

    public static string PathFor(string id) => Path.Combine(AppPaths.Cache, id + ".m4a");

    static bool Valid(string path) => File.Exists(path) && new FileInfo(path).Length > 10_000;

    public static bool Has(string id) => Valid(PathFor(id));

    public static Task<string> GetAsync(Track t, IProgress<double>? progress, CancellationToken ct, bool prefetch = false)
    {
        var path = PathFor(t.Id);
        if (Valid(path))
        {
            try { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); } catch { }
            return Task.FromResult(path);
        }
        lock (Lock)
        {
            if (!Inflight.TryGetValue(t.Id, out var task))
            {
                task = RunAsync(t, progress, prefetch ? CancellationToken.None : ct);
                Inflight[t.Id] = task;
            }
            return task.WaitAsync(ct);
        }
    }

    static async Task<string> RunAsync(Track t, IProgress<double>? progress, CancellationToken ct)
    {
        await Task.Yield();
        try
        {
            await Gate.WaitAsync(ct);
            try
            {
                Directory.CreateDirectory(AppPaths.Cache);
                var final = PathFor(t.Id);
                string lastErr = "";
                for (int round = 0; round < 2; round++)
                {
                    foreach (var strategy in new[] { 0, 1 })
                    {
                        var args = new List<string>
                        {
                            "--no-playlist", "--no-mtime", "--newline", "--match-filter", "!is_live",
                            "--max-filesize", "400M", "-o", Path.Combine(AppPaths.Cache, t.Id + ".%(ext)s")
                        };
                        if (strategy == 0) args.AddRange(new[] { "-f", "bestaudio[ext=m4a]" });
                        else args.AddRange(new[] { "-f", "bestaudio", "-x", "--audio-format", "m4a", "--audio-quality", "0" });
                        args.Add("--"); args.Add(t.Url);

                        var r = await YtDlp.RunAsync(args, ct, line =>
                        {
                            var m = Pct.Match(line);
                            if (m.Success && double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float,
                                System.Globalization.CultureInfo.InvariantCulture, out var p))
                                progress?.Report(p / 100.0);
                        }, collectOut: false);

                        if (Valid(final)) return final;
                        lastErr = r.Stderr;
                        if (!string.IsNullOrWhiteSpace(r.Stderr) == false && r.ExitCode == 0)
                            lastErr = "ERROR: filter (transmissão ao vivo?)";
                    }
                    if (round == 0 && YtDlp.LooksLikeStaleExtractor(lastErr) && await YtDlp.TryAutoUpdateAsync()) continue;
                    break;
                }
                AppPaths.Log("Falha no cache de " + t.Id + ": " + lastErr.Replace("\r", " ").Replace("\n", " | "));
                throw new YtDlpException(YtDlp.Friendly(lastErr));
            }
            finally { Gate.Release(); }
        }
        finally { lock (Lock) Inflight.Remove(t.Id); }
    }

    public static void Delete(string id)
    {
        try { File.Delete(PathFor(id)); } catch { }
    }

    public static long SizeBytes()
    {
        try { return new DirectoryInfo(AppPaths.Cache).GetFiles().Sum(f => f.Length); } catch { return 0; }
    }

    public static void Clear(string? keepId = null)
    {
        try
        {
            foreach (var f in new DirectoryInfo(AppPaths.Cache).GetFiles())
            {
                if (keepId != null && f.Name.StartsWith(keepId)) continue;
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }

    public static void Trim(long limitBytes, string? keepId)
    {
        try
        {
            var files = new DirectoryInfo(AppPaths.Cache).GetFiles();
            foreach (var f in files.Where(f => (f.Extension is ".part" or ".ytdl") && f.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-1)))
                try { f.Delete(); } catch { }
            var ordered = files.Where(f => f.Extension == ".m4a").OrderBy(f => f.LastWriteTimeUtc).ToList();
            long total = ordered.Sum(f => f.Length);
            foreach (var f in ordered)
            {
                if (total <= limitBytes) break;
                if (keepId != null && f.Name.StartsWith(keepId)) continue;
                total -= f.Length;
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }
}
