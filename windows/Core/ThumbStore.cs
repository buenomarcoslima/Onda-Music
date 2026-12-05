using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

public static class ThumbStore
{
    static readonly SemaphoreSlim Gate = new(4);

    public static async Task<string?> GetUrlAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            !(uri.Host == "i.ytimg.com" || uri.Host.EndsWith(".ytimg.com", StringComparison.OrdinalIgnoreCase)
              || uri.Host.EndsWith(".googleusercontent.com", StringComparison.OrdinalIgnoreCase))) return null;
        var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(url)));
        var path = Path.Combine(AppPaths.Thumbs, "playlist-" + key + ".jpg");
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
            Directory.CreateDirectory(AppPaths.Thumbs);
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            var bytes = await Http.Client.GetByteArrayAsync(uri, cts.Token).ConfigureAwait(false);
            if (bytes.Length == 0) return null;
            var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try { await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false); File.Move(tmp, path, true); }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
            return path;
        }
        catch { return null; }
        finally { Gate.Release(); }
    }

    public static async Task<string?> GetAsync(string id)
    {
        try
        {
            var path = Path.Combine(AppPaths.Thumbs, id + ".jpg");
            if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
            await Gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > 0) return path;
                Directory.CreateDirectory(AppPaths.Thumbs);
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(12));
                var bytes = await Http.Client.GetByteArrayAsync($"https://i.ytimg.com/vi/{id}/mqdefault.jpg", cts.Token).ConfigureAwait(false);
                if (bytes.Length == 0) return null;
                var tmp = path + ".tmp";
                await File.WriteAllBytesAsync(tmp, bytes).ConfigureAwait(false);
                File.Move(tmp, path, true);
                return path;
            }
            finally { Gate.Release(); }
        }
        catch { return null; }
    }

    public static void Trim(long limitBytes = 60L * 1024 * 1024)
    {
        try
        {
            var files = new DirectoryInfo(AppPaths.Thumbs).GetFiles("*.jpg").OrderBy(f => f.LastWriteTimeUtc).ToList();
            long total = files.Sum(f => f.Length);
            foreach (var f in files)
            {
                if (total <= limitBytes) break;
                total -= f.Length;
                try { f.Delete(); } catch { }
            }
        }
        catch { }
    }
}
