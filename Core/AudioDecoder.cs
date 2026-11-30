using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;

namespace Onda.Core;

internal static class AudioDecoder
{
    public static async Task<WaveStream> OpenAsync(string path, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            // Decode on demand, preserving seek support without a full temporary WAV.
            var reader = await Task.Run(() => new MediaFoundationReader(path), ct).ConfigureAwait(false);
            if (ct.IsCancellationRequested) { reader.Dispose(); ct.ThrowIfCancellationRequested(); }
            return reader;
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            AppPaths.Log("Decoder nativo indisponível; usando FFmpeg: " + ex.Message);
            return await OpenFallbackAsync(path, ct).ConfigureAwait(false);
        }
    }

    static async Task<WaveFileReader> OpenFallbackAsync(string path, CancellationToken ct)
    {
        var ffmpeg = Tools.FindFfmpeg() ?? throw new InvalidOperationException("FFmpeg não encontrado.");
        var temp = Path.Combine(Path.GetTempPath(), $"onda_{Guid.NewGuid():N}.wav");
        var start = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };
        foreach (var arg in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-i", path,
                                    "-map", "0:a:0", "-c:a", "pcm_s16le", "-ac", "2", temp })
            start.ArgumentList.Add(arg);

        try
        {
            ct.ThrowIfCancellationRequested();
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Não foi possível abrir o FFmpeg.");
            JobObject.Add(process);
            try { process.PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
            using var cancel = ct.Register(() => { try { process.Kill(true); } catch { } });
            var stderr = process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync().ConfigureAwait(false);
            var details = await stderr.ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
            if (process.ExitCode != 0)
            {
                AppPaths.Log("FFmpeg (reprodução): " + details.Trim());
                throw new InvalidOperationException("O FFmpeg não conseguiu decodificar o áudio desta faixa.");
            }

            var stream = new FileStream(temp, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                                        4096, FileOptions.DeleteOnClose);
            try { return new TemporaryWaveReader(stream); }
            catch { stream.Dispose(); throw; }
        }
        finally { try { File.Delete(temp); } catch { } }
    }

    // WaveFileReader deixa o Stream aberto quando ele é fornecido pelo chamador.
    sealed class TemporaryWaveReader : WaveFileReader
    {
        readonly Stream _stream;

        public TemporaryWaveReader(Stream stream) : base(stream) => _stream = stream;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) _stream.Dispose();
        }
    }
}
