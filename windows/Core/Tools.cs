using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

/// <summary>Localiza e instala yt-dlp, Deno (exigido pela fonte de áudio) e FFmpeg dentro de %LOCALAPPDATA%\Onda\bin.</summary>
public static class Tools
{
    const string YtDlpUrl = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/yt-dlp.exe";
    const string DenoUrl = "https://github.com/denoland/deno/releases/latest/download/deno-x86_64-pc-windows-msvc.zip";
    const string FfmpegUrl = "https://github.com/yt-dlp/FFmpeg-Builds/releases/latest/download/ffmpeg-master-latest-win64-gpl.zip";

    public static string YtDlpInBin => Path.Combine(AppPaths.Bin, "yt-dlp.exe");

    public static string? FindYtDlp() => Find("yt-dlp.exe");
    public static string? FindFfmpeg() => Find("ffmpeg.exe");
    public static string? FindDeno() => Find("deno.exe");

    public static bool AllReady => FindYtDlp() != null && FindFfmpeg() != null && FindDeno() != null;

    public static string MissingText()
    {
        var m = new List<string>();
        if (FindYtDlp() == null) m.Add("yt-dlp");
        if (FindDeno() == null) m.Add("Deno");
        if (FindFfmpeg() == null) m.Add("FFmpeg");
        return string.Join(", ", m);
    }

    static string? Find(string exe)
    {
        var inBin = Path.Combine(AppPaths.Bin, exe);
        if (File.Exists(inBin)) return inBin;
        var dirs = new List<string>();
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        dirs.AddRange(path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries));
        var local = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (!string.IsNullOrEmpty(local)) dirs.Add(Path.Combine(local, "Microsoft", "WinGet", "Links"));
        var pf = Environment.GetEnvironmentVariable("ProgramFiles");
        if (!string.IsNullOrEmpty(pf)) dirs.Add(Path.Combine(pf, "WinGet", "Links"));
        foreach (var d in dirs)
        {
            try
            {
                var f = Path.Combine(d.Trim('"'), exe);
                if (File.Exists(f)) return f;
            }
            catch { }
        }
        return null;
    }

    public static async Task EnsureAsync(Action<string, double>? report, CancellationToken ct)
    {
        AppPaths.EnsureDirs();
        var steps = new List<(string Msg, double Weight, Func<Action<double>, Task> Run)>();
        if (FindYtDlp() == null)
            steps.Add(("Baixando yt-dlp…", 5, p => DownloadToAsync(YtDlpUrl, YtDlpInBin, p, ct)));
        if (FindDeno() == null)
            steps.Add(("Baixando Deno (necessário para a fonte de áudio)…", 30, p => DownloadZipAsync(DenoUrl, new[] { "deno.exe" }, p, ct)));
        if (FindFfmpeg() == null)
            steps.Add(("Baixando FFmpeg (conversão e qualidade)…", 65, p => DownloadZipAsync(FfmpegUrl, new[] { "ffmpeg.exe", "ffprobe.exe" }, p, ct)));
        if (steps.Count == 0) { report?.Invoke("Pronto", 100); return; }

        double total = steps.Sum(s => s.Weight), done = 0;
        foreach (var s in steps)
        {
            ct.ThrowIfCancellationRequested();
            var weight = s.Weight; var baseDone = done; var msg = s.Msg;
            report?.Invoke(msg, baseDone / total * 100);
            await s.Run(frac => report?.Invoke(msg, (baseDone + frac * weight) / total * 100));
            done += weight;
        }
        report?.Invoke("Pronto", 100);
    }

    static async Task DownloadToAsync(string url, string dest, Action<double>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        var tmp = dest + ".part";
        try
        {
            using var resp = await Http.Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            long? total = resp.Content.Headers.ContentLength;
            await using (var src = await resp.Content.ReadAsStreamAsync(ct))
            await using (var dst = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
            {
                var buf = new byte[81920];
                long read = 0, last = 0;
                int n;
                while ((n = await src.ReadAsync(buf.AsMemory(), ct)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n), ct);
                    read += n;
                    if (total > 0 && read - last > 256 * 1024) { progress?.Invoke((double)read / total.Value); last = read; }
                }
            }
            File.Move(tmp, dest, true);
            progress?.Invoke(1);
        }
        finally { try { if (File.Exists(tmp)) File.Delete(tmp); } catch { } }
    }

    static async Task DownloadZipAsync(string url, string[] wanted, Action<double> progress, CancellationToken ct)
    {
        var zip = Path.Combine(Path.GetTempPath(), "onda_" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await DownloadToAsync(url, zip, p => progress(p * 0.95), ct);
            using var za = ZipFile.OpenRead(zip);
            foreach (var name in wanted)
            {
                var entry = za.Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.OrdinalIgnoreCase));
                if (entry == null) throw new InvalidOperationException(name + " não encontrado no pacote baixado.");
                var dest = Path.Combine(AppPaths.Bin, name);
                var tmp = dest + ".part";
                entry.ExtractToFile(tmp, true);
                File.Move(tmp, dest, true);
            }
            progress(1);
        }
        finally { try { if (File.Exists(zip)) File.Delete(zip); } catch { } }
    }
}
