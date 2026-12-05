using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

/// <summary>Versão nova publicada (dados da Release e do update.json).</summary>
public sealed class UpdateInfo
{
    public string Version { get; set; } = "";
    public string MinVersion { get; set; } = "0.0.0";
    public string Notes { get; set; } = "";
    public string? ExeUrl { get; set; }
    public string? SumsUrl { get; set; }
    public string PageUrl { get; set; } = "";
}

/// <summary>
/// Atualização do Onda pelas Releases públicas do GitHub.
/// Ao abrir: no máximo uma consulta a cada 24 h, em segundo plano, com timeout curto e falha silenciosa.
/// Atualizar: baixa o novo Onda.exe para a pasta temporária, confere o SHA-256 com o SHA256SUMS.txt,
/// fecha o Onda e um script troca o executável e o reabre. Os dados em %LOCALAPPDATA%\Onda não são tocados.
/// </summary>
public sealed class AppUpdates : ObservableBase
{
    public static AppUpdates Current { get; } = new();
    public static string Repository => typeof(AppUpdates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "GitHubRepository")?.Value?.Trim() ?? "";
    public static bool IsConfigured => Regex.IsMatch(Repository, @"^[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+$");
    public static Version InstalledVersion => typeof(AppUpdates).Assembly.GetName().Version ?? new Version(1, 0);
    public string VersionText => "Onda " + InstalledVersion.ToString(3);

    static readonly TimeSpan CheckInterval = TimeSpan.FromHours(24);
    static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(8);
    /// <summary>Só para testes: endereço alternativo do "releases/latest" (variável ONDA_UPDATE_TEST_API).</summary>
    static string LatestApi => Environment.GetEnvironmentVariable("ONDA_UPDATE_TEST_API") is { Length: > 0 } test
        ? test : "https://api.github.com/repos/" + Repository + "/releases/latest";
    public static string UpdateDir => Path.Combine(Path.GetTempPath(), "Onda-update");

    string _status = IsConfigured ? "Verifique se há uma nova versão do Onda." : "Atualizações serão habilitadas quando o repositório for configurado.";
    public string Status { get => _status; private set => Set(ref _status, value); }
    bool _busy, _available;
    public bool Available { get => _available; private set => Set(ref _available, value); }
    UpdateInfo? _info;
    public UpdateInfo? Info { get => _info; private set { if (Set(ref _info, value)) { Raise(nameof(IsMandatory)); Raise(nameof(CanInstall)); } } }
    /// <summary>Versão instalada menor que a minVersion publicada: não há "Depois".</summary>
    public bool IsMandatory => Info != null && IsOlder(InstalledVersion, Info.MinVersion);
    /// <summary>A Release traz o executável e o SHA256SUMS.txt (versões antigas só têm a página).</summary>
    public bool CanInstall => Info is { ExeUrl: not null, SumsUrl: not null };
    /// <summary>Pedido para mostrar o diálogo (tratado pela interface).</summary>
    public event Action? PromptRequested;

    // ---------------------------------------------------------------- versões

    public static Version? ParseVersion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (!Version.TryParse(text.Trim().TrimStart('v', 'V'), out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
    }

    static Version Norm(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    public static bool IsNewerStable(string? tag, Version installed)
        => ParseVersion(tag) is Version v && v > Norm(installed);

    public static bool IsOlder(Version installed, string? min)
        => ParseVersion(min) is Version m && Norm(installed) < m;

    /// <summary>Lê a linha "hash  nome" do SHA256SUMS.txt.</summary>
    public static string? FindSha256(string sums, string fileName)
    {
        foreach (var raw in sums.Split('\n'))
        {
            var m = Regex.Match(raw.Trim(), @"^([0-9a-fA-F]{64})\s+\*?(.+)$");
            if (m.Success && string.Equals(m.Groups[2].Value.Trim(), fileName, StringComparison.OrdinalIgnoreCase))
                return m.Groups[1].Value.ToLowerInvariant();
        }
        return null;
    }

    // ---------------------------------------------------------------- verificação

    /// <summary>Ao abrir o Onda: consulta no máximo uma vez a cada 24 h e, se houver versão nova, pede o diálogo.</summary>
    public async Task StartupCheckAsync()
    {
        if (!IsConfigured) return;
        var s = AppSettings.Current;
        if (DateTime.UtcNow - s.LastAppCheckUtc >= CheckInterval) await CheckAsync(silent: true);
        else ApplyKnown(s.KnownUpdate);
        if (ShouldPrompt()) PromptRequested?.Invoke();
    }

    /// <summary>"Depois" vale 24 h ou até sair outra versão; nunca vale para atualização obrigatória.</summary>
    public bool ShouldPrompt()
    {
        if (!Available || Info == null) return false;
        if (IsMandatory) return true;
        var s = AppSettings.Current;
        return !(s.SnoozedVersion == Info.Version && DateTime.UtcNow < s.SnoozedUntilUtc);
    }

    public void Snooze()
    {
        if (Info == null || IsMandatory) return;
        var s = AppSettings.Current;
        s.SnoozedVersion = Info.Version;
        s.SnoozedUntilUtc = DateTime.UtcNow + CheckInterval;
        s.Save();
    }

    void ApplyKnown(UpdateInfo? known)
    {
        if (known != null && IsNewerStable(known.Version, InstalledVersion))
        {
            Info = known;
            Available = true;
            Status = "Nova versão disponível: " + known.Version + ".";
        }
        else
        {
            Info = null;
            Available = false;
            if (known != null) { AppSettings.Current.KnownUpdate = null; AppSettings.Current.Save(); }
        }
    }

    /// <summary>Consulta a Release mais recente. Manual (silent=false) mostra o resultado em Status.</summary>
    public async Task CheckAsync(bool silent = false)
    {
        if (_busy || !IsConfigured) return;
        _busy = true;
        if (!silent) Status = "Verificando atualizações do Onda…";
        try
        {
            using var timeout = new CancellationTokenSource(CheckTimeout);
            var info = await FetchLatestAsync(timeout.Token);
            var s = AppSettings.Current;
            s.LastAppCheckUtc = DateTime.UtcNow;
            s.KnownUpdate = info != null && IsNewerStable(info.Version, InstalledVersion) ? info : null;
            s.Save();
            ApplyKnown(s.KnownUpdate);
            if (!Available) Status = info == null ? "Nenhuma versão pública disponível nesse repositório." : "Você está usando a versão mais recente do Onda.";
        }
        catch (Exception ex)
        {
            AppPaths.Log("Verificação de versão: " + ex.Message);
            if (!silent) Status = "Não foi possível verificar agora. Confira a internet e tente de novo.";
            else ApplyKnown(AppSettings.Current.KnownUpdate);
        }
        finally { _busy = false; }
    }

    static async Task<UpdateInfo?> FetchLatestAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await Http.Client.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var r = json.RootElement;
        if (r.GetProperty("draft").GetBoolean() || r.GetProperty("prerelease").GetBoolean()) return null;
        var version = ParseVersion(r.GetProperty("tag_name").GetString());
        if (version == null) return null;

        string? Asset(string name)
        {
            if (!r.TryGetProperty("assets", out var assets)) return null;
            foreach (var a in assets.EnumerateArray())
                if (string.Equals(a.GetProperty("name").GetString(), name, StringComparison.OrdinalIgnoreCase))
                    return a.GetProperty("browser_download_url").GetString();
            return null;
        }

        var info = new UpdateInfo
        {
            Version = version.ToString(3),
            Notes = r.TryGetProperty("body", out var body) ? body.GetString() ?? "" : "",
            ExeUrl = Asset("Onda.exe"),
            SumsUrl = Asset("SHA256SUMS.txt"),
            PageUrl = r.TryGetProperty("html_url", out var page) ? page.GetString() ?? "" : ""
        };
        if (Asset("update.json") is string updateJson)
        {
            try
            {
                using var uj = JsonDocument.Parse(await Http.Client.GetStringAsync(updateJson, ct));
                if (uj.RootElement.TryGetProperty("minVersion", out var min) && ParseVersion(min.GetString()) is Version mv)
                    info.MinVersion = mv.ToString(3);
                if (uj.RootElement.TryGetProperty("notes", out var notes) && notes.GetString() is { Length: > 0 } n)
                    info.Notes = n;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { AppPaths.Log("update.json: " + ex.Message); }
        }
        return info;
    }

    // ---------------------------------------------------------------- instalação

    /// <summary>Executável em uso, ou null se o Onda não estiver rodando como .exe próprio (ex.: dotnet run).</summary>
    public static string? CurrentExe
    {
        get
        {
            var p = Environment.ProcessPath;
            if (string.IsNullOrEmpty(p) || !p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            return Path.GetFileNameWithoutExtension(p).Equals("dotnet", StringComparison.OrdinalIgnoreCase) ? null : p;
        }
    }

    /// <summary>Mensagem clara se não der para trocar o executável na pasta atual; null se estiver tudo certo.</summary>
    public static string? InstallProblem()
    {
        var exe = CurrentExe;
        if (exe == null) return "Esta cópia do Onda não está rodando como executável; baixe a nova versão pela página.";
        var dir = Path.GetDirectoryName(exe)!;
        try
        {
            var probe = Path.Combine(dir, ".onda-teste-" + Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(probe, Array.Empty<byte>());
            File.Delete(probe);
            return null;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            return "O Windows não deixa gravar na pasta do Onda (" + dir + "). Mova o Onda.exe para uma pasta sua, " +
                   "por exemplo Documentos ou Área de Trabalho, e tente de novo, ou baixe a nova versão pela página.";
        }
    }

    /// <summary>Baixa o novo executável para a pasta temporária e confere o SHA-256. Devolve o caminho do arquivo.</summary>
    public async Task<string> DownloadAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var info = Info ?? throw new InvalidOperationException("Nenhuma atualização disponível.");
        if (info.ExeUrl == null || info.SumsUrl == null) throw new InvalidOperationException("Esta versão não traz o executável para atualização automática.");

        var sums = await Http.Client.GetStringAsync(info.SumsUrl, ct);
        var expected = FindSha256(sums, "Onda.exe") ?? throw new InvalidDataException("O SHA256SUMS.txt da versão não traz o Onda.exe.");

        Directory.CreateDirectory(UpdateDir);
        var target = Path.Combine(UpdateDir, "Onda-" + info.Version + ".exe");
        var part = target + ".part";
        using (var response = await Http.Client.GetAsync(info.ExeUrl, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? -1;
            await using var src = await response.Content.ReadAsStreamAsync(ct);
            await using var dst = File.Create(part);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await src.ReadAsync(buffer, ct)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, read), ct);
                done += read;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        string actual;
        await using (var fs = File.OpenRead(part))
            actual = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct)).ToLowerInvariant();
        if (actual != expected)
        {
            File.Delete(part);
            throw new InvalidDataException("O arquivo baixado não confere com o SHA-256 publicado. Nada foi alterado; tente de novo.");
        }
        File.Move(part, target, true);
        return target;
    }

    /// <summary>
    /// Inicia o script que espera este processo fechar, troca o executável (com cópia de segurança) e reabre o Onda.
    /// Depois de chamar, o Onda deve sair.
    /// </summary>
    public static void StartSwap(string newExe)
    {
        var dest = CurrentExe ?? throw new InvalidOperationException("Executável atual desconhecido.");
        static string Q(string s) => "'" + s.Replace("'", "''") + "'";
        var script = Path.Combine(UpdateDir, "atualizar-onda.ps1");
        var text = $$"""
            $ErrorActionPreference = 'Stop'
            $new = {{Q(newExe)}}
            $dest = {{Q(dest)}}
            $backup = $dest + '.old'
            $log = {{Q(Path.Combine(UpdateDir, "atualizar-onda.log"))}}
            function Write-Log($m) { Add-Content -LiteralPath $log -Value ("[{0:yyyy-MM-dd HH:mm:ss}] {1}" -f (Get-Date), $m) -Encoding UTF8 }
            Write-Log "Esperando o Onda fechar (processo {{Environment.ProcessId}})"
            try { Wait-Process -Id {{Environment.ProcessId}} -Timeout 60 -ErrorAction SilentlyContinue } catch { }
            $ok = $false
            for ($i = 1; $i -le 20 -and -not $ok; $i++) {
                try {
                    Copy-Item -LiteralPath $dest -Destination $backup -Force
                    Copy-Item -LiteralPath $new -Destination $dest -Force
                    $ok = $true
                } catch { Write-Log ("Tentativa {0}: {1}" -f $i, $_.Exception.Message); Start-Sleep -Milliseconds 500 }
            }
            if ($ok) {
                Remove-Item -LiteralPath $backup -Force -ErrorAction SilentlyContinue
                Remove-Item -LiteralPath $new -Force -ErrorAction SilentlyContinue
                Write-Log 'Onda atualizado'
            } else {
                Write-Log 'Não foi possível trocar o executável; mantendo a versão atual'
                if (Test-Path -LiteralPath $backup) { Copy-Item -LiteralPath $backup -Destination $dest -Force -ErrorAction SilentlyContinue }
            }
            Start-Process -FilePath $dest
            """;
        File.WriteAllText(script, text, new UTF8Encoding(true));
        Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\"")
        { UseShellExecute = false, CreateNoWindow = true });
    }
}
