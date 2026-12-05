using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

/// <summary>Checks published stable releases; never installs or interrupts playback.</summary>
public sealed class AppUpdates : ObservableBase
{
    public static AppUpdates Current { get; } = new();
    public static string Repository => typeof(AppUpdates).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == "GitHubRepository")?.Value?.Trim() ?? "";
    public static bool IsConfigured => Regex.IsMatch(Repository, @"^[A-Za-z0-9_-]+/[A-Za-z0-9_.-]+$");
    public static Version InstalledVersion => typeof(AppUpdates).Assembly.GetName().Version ?? new Version(1, 0);
    public string VersionText => "Onda " + InstalledVersion.ToString(3);
    string _status = IsConfigured ? "Verifique se há uma nova versão do Onda." : "Atualizações serão habilitadas quando o repositório for configurado.";
    public string Status { get => _status; private set => Set(ref _status, value); }
    bool _busy, _available;
    public bool Available { get => _available; private set => Set(ref _available, value); }
    public string? ReleaseUrl { get; private set; }

    public static bool IsNewerStable(string? tag, Version installed)
    {
        if (string.IsNullOrWhiteSpace(tag)) return false;
        if (!Version.TryParse(tag.Trim().TrimStart('v', 'V'), out var version)) return false;
        return new Version(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision)) >
               new Version(installed.Major, installed.Minor, Math.Max(0, installed.Build), Math.Max(0, installed.Revision));
    }

    public async Task CheckAsync()
    {
        if (_busy || !IsConfigured) return;
        _busy = true;
        Status = "Verificando atualizações do Onda…";
        try
        {
            Available = false;
            ReleaseUrl = null;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
            using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/repos/" + Repository + "/releases/latest");
            request.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var response = await Http.Client.SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotFound)
            { Status = "Nenhuma versão pública disponível nesse repositório."; return; }
            response.EnsureSuccessStatusCode();
            using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
            var release = json.RootElement;
            var tag = release.GetProperty("tag_name").GetString();
            Available = !release.GetProperty("draft").GetBoolean() && !release.GetProperty("prerelease").GetBoolean()
                        && IsNewerStable(tag, InstalledVersion);
            ReleaseUrl = Available ? "https://github.com/" + Repository + "/releases/latest" : null;
            Status = Available ? "Nova versão disponível: " + tag + ". Abra a página para baixar." : "Você está usando uma versão atual do Onda.";
        }
        catch (Exception ex)
        {
            Status = "Não foi possível verificar agora. Tente novamente mais tarde.";
            AppPaths.Log("Verificação de versão: " + ex.Message);
        }
        finally { _busy = false; }
    }
}
