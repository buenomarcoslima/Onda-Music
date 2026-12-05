using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;

namespace Onda.Core;

/// <summary>
/// Histórico de reproduções (aba Início). Fica em history.json dentro de %LOCALAPPDATA%\Onda; sem nuvem.
/// Cada faixa conta como ouvida depois de 30 s tocando. Vai junto ao exportar e ao sincronizar.
/// Formato em docs/formato-biblioteca.md. Só deve ser usado na thread da interface.
/// </summary>
public static class History
{
    static LibHistory _h = Load();

    /// <summary>Troca a faixa pela mesma instância usada em favoritos/playlists (o coração fica sincronizado).</summary>
    public static Func<Track, Track>? Canonicalize
    {
        get => _canon;
        set { _canon = value; Refresh(force: true); }
    }
    static Func<Track, Track>? _canon;

    /// <summary>"Tocou recentemente": mais recente primeiro.</summary>
    public static ObservableCollection<Track> Recent { get; } = new(ToTracks(LibraryFormat.Recent(_h)));

    /// <summary>O histórico mudou (reprodução nova ou importação).</summary>
    public static event Action? Changed;

    static string FilePath => Path.Combine(AppPaths.Root, "history.json");
    static long Now => LibraryFormat.NowMs();

    static LibHistory Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new LibHistory();
            var h = LibraryFormat.ParseHistoryFile(File.ReadAllText(FilePath), AppSettings.Current.DeviceId, Now, out var migrated);
            LibraryFormat.PruneHistory(h, Now);
            if (migrated)
            {
                // Guarda o arquivo antigo antes de gravar no formato novo.
                File.Copy(FilePath, Path.Combine(AppPaths.Root, "history.v1.bak.json"), true);
                Write(h);
            }
            return h;
        }
        catch (Exception ex)
        {
            AppPaths.Log("Histórico: " + ex.Message);
            try { File.Copy(FilePath, FilePath + ".corrompido", true); } catch { }
            return new LibHistory();
        }
    }

    static void Write(LibHistory h)
    {
        try { LibraryService.WriteAtomic(FilePath, LibraryFormat.SerializeHistoryFile(h, AppSettings.Current.DeviceId)); }
        catch (Exception ex) { AppPaths.Log("Histórico: falha ao salvar -> " + ex.Message); }
    }

    static Track ToTrack(LibTrack t)
    {
        var track = new Track { Id = t.Id, Title = t.Title, Channel = t.Channel, Duration = t.Duration };
        try { return _canon?.Invoke(track) ?? track; }
        catch { return track; }
    }

    static List<Track> ToTracks(IEnumerable<LibTrack> list) => list.Select(ToTrack).ToList();

    static void Refresh(bool force = false)
    {
        var list = ToTracks(LibraryFormat.Recent(_h));
        if (force || !list.Select(t => t.Id).SequenceEqual(Recent.Select(t => t.Id)))
        {
            Recent.Clear();
            foreach (var t in list) Recent.Add(t);
        }
        Changed?.Invoke();
    }

    /// <summary>Registra uma reprodução (o player chama depois de 30 s tocando).</summary>
    public static void RecordPlay(Track t)
    {
        if (t == null || string.IsNullOrWhiteSpace(t.Id)) return;
        _h.Tracks[t.Id] = new LibTrack { Id = t.Id, Title = t.Title, Channel = t.Channel, Duration = t.Duration };
        _h.Plays.Add(new LibPlay { TrackId = t.Id, PlayedAt = Now, DeviceId = AppSettings.Current.DeviceId });
        LibraryFormat.PruneHistory(_h, Now);
        Write(_h);
        Refresh();
    }

    /// <summary>Cópia do histórico, para exportar ou sincronizar.</summary>
    public static LibHistory Snapshot() => new()
    {
        Tracks = new Dictionary<string, LibTrack>(_h.Tracks),
        Plays = _h.Plays.ToList()
    };

    /// <summary>Troca pelo histórico juntado (depois de importar ou sincronizar).</summary>
    public static void Replace(LibHistory h)
    {
        LibraryFormat.PruneHistory(h, Now);
        _h = h;
        Write(_h);
        Refresh();
    }

    /// <summary>"Sua semana": mais tocadas nos últimos 7 dias.</summary>
    public static List<Track> WeekTop() => ToTracks(LibraryFormat.WeekTop(_h, Now));

    /// <summary>"Redescubra": favoritas sem tocar há 30 dias.</summary>
    public static List<Track> Rediscover(IEnumerable<LibItem> favorites) => ToTracks(LibraryFormat.Rediscover(favorites, _h, Now));
}
