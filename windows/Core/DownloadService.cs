using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

public enum JobState { Queued, Running, Done, Failed, Canceled }

public sealed class DownloadJob : ObservableBase
{
    public DownloadJob(Track track, DownloadRequest request) { Track = track; Request = request; }

    public Track Track { get; }
    public DownloadRequest Request { get; }
    public CancellationTokenSource Cts { get; set; } = new();
    public string? OutputPath { get; set; }

    public string Title => Track.Title;
    public string Summary => Request.Video
        ? $"Vídeo · {(Request.Height > 0 ? Request.Height + "p" : "melhor")} · {Request.Container.ToUpperInvariant()}"
        : $"Áudio · {(Request.AudioFormat == "original" ? "original (melhor qualidade)" : Request.AudioFormat.ToUpperInvariant() + (Request.AudioKbps > 0 ? " " + Request.AudioKbps + " kbps" : ""))}";

    JobState _state = JobState.Queued;
    public JobState State
    {
        get => _state;
        set
        {
            if (!Set(ref _state, value)) return;
            Raise(nameof(IsActive)); Raise(nameof(IsDone)); Raise(nameof(IsFinished)); Raise(nameof(CanRetry));
        }
    }
    public bool IsActive => State is JobState.Queued or JobState.Running;
    public bool IsDone => State == JobState.Done;
    public bool IsFinished => !IsActive;
    public bool CanRetry => State is JobState.Failed or JobState.Canceled;

    double _progress;
    public double Progress { get => _progress; set => Set(ref _progress, value); }

    string _status = "Na fila…";
    public string Status { get => _status; set => Set(ref _status, value); }

    public void Finish(JobState s, string text) { Status = text; State = s; }
}

public sealed class ParseState
{
    public bool Video;
    public int Streams;
    public double Progress;
    public string Status = "Iniciando…";
    public string? OutputPath;
}

public static class DownloadParser
{
    static readonly Regex Pct = new(@"^\[download\]\s+(\d+(?:\.\d+)?)%(?:\s+of\s+~?\s*(\S+))?(?:\s+at\s+(\S+))?(?:\s+ETA\s+(\S+))?", RegexOptions.Compiled);
    static readonly Regex Dest = new(@"^\[(?:download|ExtractAudio)\] Destination: (.+)$", RegexOptions.Compiled);
    static readonly Regex Merge = new("^\\[Merger\\] Merging formats into \"(.+)\"$", RegexOptions.Compiled);
    static readonly Regex Already = new(@"^\[download\] (.+) has already been downloaded", RegexOptions.Compiled);
    static readonly string[] Post = { "[Merger]", "[ExtractAudio]", "[VideoRemuxer]", "[Fixup", "[EmbedThumbnail]", "[Metadata]", "[ThumbnailsConvertor]" };

    /// <summary>Interpreta uma linha do yt-dlp. Devolve true se progresso/status mudou.</summary>
    public static bool Feed(ParseState s, string line)
    {
        line = line.Trim();
        var d = Dest.Match(line);
        if (d.Success)
        {
            s.OutputPath = d.Groups[1].Value.Trim();
            if (line.StartsWith("[download]")) s.Streams++;
            return false;
        }
        var mg = Merge.Match(line);
        if (mg.Success) { s.OutputPath = mg.Groups[1].Value; }
        var al = Already.Match(line);
        if (al.Success) { s.OutputPath = al.Groups[1].Value; s.Progress = 100; s.Status = "Já existia na pasta."; return true; }

        var m = Pct.Match(line);
        if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var pct))
        {
            double overall;
            if (s.Video)
            {
                int idx = Math.Max(1, s.Streams);
                overall = idx == 1 ? pct * 0.82 : 82 + pct * 0.14;
            }
            else overall = pct * 0.95;
            s.Progress = Math.Min(99, overall);
            var speed = m.Groups[3].Success && !m.Groups[3].Value.StartsWith("Unknown") ? " · " + m.Groups[3].Value : "";
            var eta = m.Groups[4].Success && !m.Groups[4].Value.StartsWith("Unknown") ? " · faltam " + m.Groups[4].Value : "";
            s.Status = $"Baixando {pct:0}%{speed}{eta}";
            return true;
        }
        if (Post.Any(p => line.StartsWith(p)))
        {
            s.Progress = Math.Max(s.Progress, 96);
            s.Status = "Processando arquivo…";
            return true;
        }
        return false;
    }
}

public sealed class DownloadService
{
    readonly SemaphoreSlim _gate = new(2);

    public ObservableCollection<DownloadJob> Jobs { get; } = new();
    public int ActiveCount => Jobs.Count(j => j.IsActive);

    /// <summary>Chamar na thread da interface.</summary>
    public DownloadJob Enqueue(Track track, DownloadRequest request)
    {
        var job = new DownloadJob(track, request);
        Jobs.Insert(0, job);
        _ = RunAsync(job);
        return job;
    }

    public void Cancel(DownloadJob job) { try { job.Cts.Cancel(); } catch { } }

    public void Retry(DownloadJob job)
    {
        if (!job.CanRetry) return;
        job.Cts = new CancellationTokenSource();
        job.Progress = 0;
        job.Status = "Na fila…";
        job.State = JobState.Queued;
        _ = RunAsync(job);
    }

    public void Remove(DownloadJob job)
    {
        if (job.IsActive) Cancel(job);
        Jobs.Remove(job);
    }

    public void ClearFinished()
    {
        foreach (var j in Jobs.Where(j => j.IsFinished).ToList()) Jobs.Remove(j);
    }

    public void CancelAll()
    {
        foreach (var j in Jobs.ToList()) if (j.IsActive) Cancel(j);
    }

    async Task RunAsync(DownloadJob job)
    {
        try { await _gate.WaitAsync(job.Cts.Token); }
        catch (OperationCanceledException) { job.Finish(JobState.Canceled, "Cancelado"); return; }
        try
        {
            job.State = JobState.Running;
            job.Status = "Iniciando…";
            try { System.IO.Directory.CreateDirectory(job.Request.Folder); }
            catch (Exception ex) { job.Finish(JobState.Failed, "Pasta inválida: " + ex.Message); return; }

            for (int attempt = 0; attempt < 2; attempt++)
            {
                var st = new ParseState { Video = job.Request.Video };
                ProcResult r;
                try
                {
                    r = await YtDlp.RunAsync(YtDlp.BuildDownloadArgs(job.Track, job.Request), job.Cts.Token, line =>
                    {
                        if (DownloadParser.Feed(st, line)) { job.Progress = st.Progress; job.Status = st.Status; }
                    }, collectOut: false);
                }
                catch (OperationCanceledException) { job.Finish(JobState.Canceled, "Cancelado"); return; }
                catch (Exception ex) { job.Finish(JobState.Failed, ex.Message); return; }

                if (r.ExitCode == 0)
                {
                    job.OutputPath = st.OutputPath;
                    job.Progress = 100;
                    job.Finish(JobState.Done, "Concluído");
                    return;
                }
                if (attempt == 0 && YtDlp.LooksLikeStaleExtractor(r.Stderr) && await YtDlp.TryAutoUpdateAsync())
                {
                    job.Status = "Atualizando yt-dlp e tentando de novo…";
                    continue;
                }
                job.Finish(JobState.Failed, YtDlp.Friendly(r.Stderr));
                return;
            }
        }
        finally { _gate.Release(); }
    }
}
