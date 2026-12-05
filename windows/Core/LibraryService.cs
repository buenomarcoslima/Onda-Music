using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;

namespace Onda.Core;

/// <summary>Favoritos e playlists locais (JSON). Sem conta, sem nuvem.</summary>
public sealed class LibraryService
{
    sealed class Dto
    {
        public int Version { get; set; } = 1;
        public List<Track> Favorites { get; set; } = new();
        public List<Playlist> Playlists { get; set; } = new();
    }

    readonly Dictionary<string, Track> _known = new();
    readonly SynchronizationContext? _ctx = SynchronizationContext.Current;
    Timer? _timer;
    bool _loading;

    public ObservableCollection<Track> Favorites { get; } = new();
    public ObservableCollection<Playlist> Playlists { get; } = new();

    public void Load()
    {
        _loading = true;
        try
        {
            var dto = JsonStore.Load<Dto>(AppPaths.LibraryFile);
            if (dto != null)
            {
                foreach (var t in dto.Favorites)
                {
                    var c = Register(t);
                    if (c == null || Favorites.Any(f => f.Id == c.Id)) continue;
                    c.IsFavorite = true;
                    Favorites.Add(c);
                }
                foreach (var p in dto.Playlists)
                {
                    var np = new Playlist { Id = string.IsNullOrWhiteSpace(p.Id) ? Guid.NewGuid().ToString("N") : p.Id, Name = p.Name ?? "Playlist" };
                    foreach (var t in p.Tracks)
                    {
                        var c = Register(t);
                        if (c != null) np.Tracks.Add(c);
                    }
                    Attach(np);
                    Playlists.Add(np);
                }
            }
        }
        finally { _loading = false; }
        Favorites.CollectionChanged += (_, _) => RequestSave();
        Playlists.CollectionChanged += (_, _) => RequestSave();
    }

    Track? Register(Track t)
    {
        if (t == null || string.IsNullOrWhiteSpace(t.Id)) return null;
        if (_known.TryGetValue(t.Id, out var k)) return k;
        _known[t.Id] = t;
        return t;
    }

    /// <summary>Devolve a instância única da faixa (mantém o coração sincronizado em todas as listas).</summary>
    public Track Canon(Track t) => _known.TryGetValue(t.Id, out var k) ? k : t;

    void Attach(Playlist p)
    {
        p.Tracks.CollectionChanged += (_, _) => { p.RefreshCount(); RequestSave(); };
        p.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Playlist.Name)) RequestSave(); };
    }

    public bool ToggleFavorite(Track t)
    {
        var c = Register(t) ?? t;
        if (c.IsFavorite)
        {
            c.IsFavorite = false;
            var f = Favorites.FirstOrDefault(x => x.Id == c.Id);
            if (f != null) Favorites.Remove(f);
            return false;
        }
        c.IsFavorite = true;
        Favorites.Insert(0, c);
        return true;
    }

    public Playlist CreatePlaylist(string name)
    {
        name = string.IsNullOrWhiteSpace(name) ? "Nova playlist" : name.Trim();
        var p = new Playlist { Name = name };
        Attach(p);
        Playlists.Add(p);
        return p;
    }

    public void DeletePlaylist(Playlist p) => Playlists.Remove(p);

    public bool AddToPlaylist(Playlist p, Track t)
    {
        var c = Register(t) ?? t;
        if (p.Tracks.Any(x => x.Id == c.Id)) return false;
        p.Tracks.Add(c);
        return true;
    }

    public int AddRangeToPlaylist(Playlist p, IEnumerable<Track> tracks)
    {
        int n = 0;
        foreach (var t in tracks) if (AddToPlaylist(p, t)) n++;
        return n;
    }

    public void RemoveFromPlaylist(Playlist p, Track t)
    {
        var x = p.Tracks.FirstOrDefault(y => y.Id == t.Id);
        if (x != null) p.Tracks.Remove(x);
    }

    public void RequestSave()
    {
        if (_loading) return;
        _timer ??= new Timer(_ =>
        {
            if (_ctx != null) _ctx.Post(__ => SaveNow(), null);
            else SaveNow();
        });
        _timer.Change(600, Timeout.Infinite);
    }

    public void SaveNow()
    {
        var dto = new Dto { Favorites = Favorites.ToList(), Playlists = Playlists.ToList() };
        JsonStore.Save(AppPaths.LibraryFile, dto);
    }
}
