using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace Onda.Core;

/// <summary>Últimas faixas tocadas (aba Início). Fica em history.json dentro de %LOCALAPPDATA%\Onda; sem nuvem.</summary>
public static class History
{
    const int Max = 12;

    sealed class Dto
    {
        public int Version { get; set; } = 1;
        public List<Track> Recent { get; set; } = new();
    }

    static string FilePath => System.IO.Path.Combine(AppPaths.Root, "history.json");

    /// <summary>Mais recente primeiro. Só deve ser alterada na thread da interface.</summary>
    public static ObservableCollection<Track> Recent { get; } = Load();

    static ObservableCollection<Track> Load()
    {
        var list = new ObservableCollection<Track>();
        try
        {
            var dto = JsonStore.Load<Dto>(FilePath);
            if (dto != null)
                foreach (var t in dto.Recent)
                {
                    if (t == null || string.IsNullOrWhiteSpace(t.Id) || list.Any(x => x.Id == t.Id)) continue;
                    list.Add(Canon(t));
                    if (list.Count >= Max) break;
                }
        }
        catch (Exception ex) { AppPaths.Log("Histórico: " + ex.Message); }
        return list;
    }

    // Reaproveita a mesma instância da faixa usada em favoritos/playlists (mantém o coração sincronizado).
    static Track Canon(Track t)
    {
        try { return App.Library?.Canon(t) ?? t; }
        catch { return t; }
    }

    public static void Record(Track t)
    {
        if (t == null || string.IsNullOrWhiteSpace(t.Id)) return;
        var existing = Recent.FirstOrDefault(x => x.Id == t.Id);
        if (existing != null)
        {
            int i = Recent.IndexOf(existing);
            if (i == 0 && ReferenceEquals(existing, t)) return;
            Recent.RemoveAt(i);
        }
        Recent.Insert(0, t);
        while (Recent.Count > Max) Recent.RemoveAt(Recent.Count - 1);
        Save();
    }

    public static void Clear()
    {
        Recent.Clear();
        Save();
    }

    static void Save() => JsonStore.Save(FilePath, new Dto { Recent = Recent.ToList() });
}
