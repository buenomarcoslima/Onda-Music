using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Onda.Core;

public sealed class AppSettings
{
    public static AppSettings Current { get; private set; } = new();

    public static void Load()
    {
        Current = JsonStore.Load<AppSettings>(AppPaths.SettingsFile) ?? new AppSettings();
        Current.Normalize();
        if (string.IsNullOrWhiteSpace(Current.DeviceId))
        {
            // Código aleatório deste aparelho (sem dado pessoal), usado na junção de bibliotecas.
            Current.DeviceId = "pc-" + Guid.NewGuid().ToString("N")[..12];
            Current.Save();
        }
    }

    // --- Aparelho
    public string DeviceId { get; set; } = "";

    public void Save() => JsonStore.Save(AppPaths.SettingsFile, this);

    // --- Geral
    public string DownloadDir { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Onda");
    public double Volume { get; set; } = 0.7;
    public bool Shuffle { get; set; }
    public int Repeat { get; set; }              // 0 = off, 1 = todas, 2 = uma
    public int CacheLimitMb { get; set; } = 1000;
    public bool StartWithWindows { get; set; }

    // --- Aparência
    public const string Calm = "calm", Ocean = "ocean";
    public string WaveIntensity { get; set; } = Calm;         // calm = ondas como detalhe | ocean = mar no app inteiro
    public bool ReduceMotion { get; set; }                    // soma-se ao ajuste do Windows

    // --- Busca
    public const int RecentSearchCount = 8;
    public List<string> RecentSearches { get; set; } = new(); // mais recente primeiro, só neste PC

    /// <summary>Guarda a busca no topo da lista, sem repetir.</summary>
    public void RememberSearch(string query)
    {
        RecentSearches.RemoveAll(q => string.Equals(q, query, StringComparison.CurrentCultureIgnoreCase));
        RecentSearches.Insert(0, query);
        if (RecentSearches.Count > RecentSearchCount) RecentSearches.RemoveRange(RecentSearchCount, RecentSearches.Count - RecentSearchCount);
    }

    // --- Ponto flutuante
    public bool OverlayEnabled { get; set; } = true;
    public string OverlayPosition { get; set; } = "center";   // left | center | right

    // --- yt-dlp
    public string CookiesBrowser { get; set; } = "none";      // none | firefox | chrome | edge | brave
    public DateTime LastUpdateCheckUtc { get; set; } = DateTime.MinValue;

    // --- Atualização do Onda
    public DateTime LastAppCheckUtc { get; set; } = DateTime.MinValue;
    public UpdateInfo? KnownUpdate { get; set; }             // última versão nova encontrada (vale sem internet)
    public string SnoozedVersion { get; set; } = "";         // "Depois": versão adiada...
    public DateTime SnoozedUntilUtc { get; set; } = DateTime.MinValue;   // ...e até quando

    // --- Últimas escolhas de download
    public bool DlVideo { get; set; }
    public string DlAudioFormat { get; set; } = "original";
    public int DlAudioKbps { get; set; }
    public int DlHeight { get; set; }
    public string DlContainer { get; set; } = "mp4";

    void Normalize()
    {
        if (Volume < 0 || Volume > 1 || double.IsNaN(Volume)) Volume = 0.7;
        if (Repeat < 0 || Repeat > 2) Repeat = 0;
        if (WaveIntensity is not (Calm or Ocean)) WaveIntensity = Calm;
        RecentSearches = (RecentSearches ?? new()).Where(q => !string.IsNullOrWhiteSpace(q)).Take(RecentSearchCount).ToList();
        if (CacheLimitMb < 100) CacheLimitMb = 100;
        if (OverlayPosition is not ("left" or "center" or "right")) OverlayPosition = "center";
        if (string.IsNullOrWhiteSpace(DownloadDir))
            DownloadDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Onda");
    }
}
