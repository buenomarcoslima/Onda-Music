using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Onda.Core;

/// <summary>
/// Favoritos e playlists locais (JSON). Sem conta, sem nuvem.
/// Grava no formato único (LibraryFormat, versão 2): além das listas, guarda a data de cada alteração
/// e o registro do que foi apagado, para que Exportar/Importar e a sincronização juntem sem fazer voltar o apagado.
/// </summary>
public sealed class LibraryService
{
    sealed class PlaylistMeta
    {
        public long CreatedAt, UpdatedAt;
        public string DeviceId = "";
        public Dictionary<string, LibItem> Items = new();
        public Dictionary<string, LibTombstone> Tombs = new();
    }

    readonly Dictionary<string, Track> _known = new();
    readonly SynchronizationContext? _ctx = SynchronizationContext.Current;
    Timer? _timer;
    bool _applying;          // carregando ou aplicando uma junção: mudanças nas listas não são alterações do usuário
    bool _hooked;

    // Datas e apagados (metadados da sincronização), por ID.
    readonly Dictionary<string, LibItem> _favMeta = new();
    Dictionary<string, LibTombstone> _favTombs = new();
    readonly Dictionary<string, PlaylistMeta> _plMeta = new();
    Dictionary<string, LibTombstone> _plTombs = new();
    readonly HashSet<Playlist> _attached = new();

    public ObservableCollection<Track> Favorites { get; } = new();
    public ObservableCollection<Playlist> Playlists { get; } = new();

    static string Dev => AppSettings.Current.DeviceId;
    static long Now => LibraryFormat.NowMs();
    static string BackupFile => Path.Combine(AppPaths.Root, "library.v1.bak.json");

    // ---------------------------------------------------------------- carregar

    public void Load()
    {
        LibraryDoc doc;
        bool migrated = false;
        try
        {
            doc = File.Exists(AppPaths.LibraryFile)
                ? LibraryFormat.Parse(File.ReadAllText(AppPaths.LibraryFile), Dev, Now, out migrated)
                : new LibraryDoc { DeviceId = Dev };
        }
        catch (Exception ex)
        {
            AppPaths.Log("Biblioteca: não foi possível ler " + AppPaths.LibraryFile + " -> " + ex.Message);
            try { File.Copy(AppPaths.LibraryFile, AppPaths.LibraryFile + ".corrompido", true); } catch { }
            doc = new LibraryDoc { DeviceId = Dev };
        }

        if (migrated)
        {
            // Cópia do arquivo antigo antes de gravar no formato novo.
            try { if (!File.Exists(BackupFile)) File.Copy(AppPaths.LibraryFile, BackupFile); }
            catch (Exception ex) { AppPaths.Log("Biblioteca: cópia do formato antigo falhou: " + ex.Message); }
        }

        Apply(doc);
        if (!_hooked)
        {
            _hooked = true;
            Favorites.CollectionChanged += OnFavoritesChanged;
            Playlists.CollectionChanged += OnPlaylistsChanged;
        }
        if (migrated) SaveNow();
    }

    /// <summary>Troca o conteúdo das listas pelo do documento, reaproveitando as instâncias existentes.</summary>
    void Apply(LibraryDoc doc)
    {
        _applying = true;
        try
        {
            _favMeta.Clear();
            foreach (var i in doc.Favorites) _favMeta[i.Track.Id] = i;
            _favTombs = doc.FavoriteTombstones.ToDictionary(t => t.Id);
            _plMeta.Clear();
            foreach (var p in doc.Playlists)
                _plMeta[p.Id] = new PlaylistMeta
                {
                    CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt, DeviceId = p.DeviceId,
                    Items = p.Items.ToDictionary(i => i.Track.Id), Tombs = p.Tombstones.ToDictionary(t => t.Id)
                };
            _plTombs = doc.PlaylistTombstones.ToDictionary(t => t.Id);

            foreach (var t in _known.Values) t.IsFavorite = false;
            Favorites.Clear();
            foreach (var i in doc.FavoritesOrdered)
            {
                var c = Register(FromLib(i.Track));
                c.IsFavorite = true;
                Favorites.Add(c);
            }

            var existing = Playlists.ToDictionary(p => p.Id);
            var ordered = new List<Playlist>();
            foreach (var lp in doc.PlaylistsOrdered)
            {
                if (!existing.TryGetValue(lp.Id, out var p)) p = new Playlist { Id = lp.Id };
                p.Name = lp.Name;
                p.Tracks.Clear();
                foreach (var i in LibraryDoc.ItemsOrdered(lp)) p.Tracks.Add(Register(FromLib(i.Track)));
                Attach(p);
                p.RefreshCount();
                ordered.Add(p);
            }
            Playlists.Clear();
            foreach (var p in ordered) Playlists.Add(p);
        }
        finally { _applying = false; }
    }

    static Track FromLib(LibTrack t) => new() { Id = t.Id, Title = t.Title, Channel = t.Channel, Duration = t.Duration };
    static LibTrack ToLib(Track t) => new() { Id = t.Id, Title = t.Title, Channel = t.Channel, Duration = t.Duration };

    Track Register(Track t)
    {
        if (_known.TryGetValue(t.Id, out var k))
        {
            // Mantém a instância (coração sincronizado), mas com os dados mais recentes.
            if (!string.IsNullOrEmpty(t.Title)) k.Title = t.Title;
            if (!string.IsNullOrEmpty(t.Channel)) k.Channel = t.Channel;
            if (t.Duration > 0) k.Duration = t.Duration;
            return k;
        }
        _known[t.Id] = t;
        return t;
    }

    Track? RegisterOrNull(Track t) => t == null || string.IsNullOrWhiteSpace(t.Id) ? null : Register(t);

    /// <summary>Devolve a instância única da faixa (mantém o coração sincronizado em todas as listas).</summary>
    public Track Canon(Track t) => _known.TryGetValue(t.Id, out var k) ? k : t;

    // ---------------------------------------------------------------- registro das alterações do usuário

    static LibItem NewItem(Track t, long now) => new() { Track = ToLib(t), AddedAt = now, UpdatedAt = now, DeviceId = Dev };
    static LibTombstone NewTomb(string id, long now) => new() { Id = id, DeletedAt = now, DeviceId = Dev };

    static IEnumerable<T> Items<T>(IList? list) => list?.OfType<T>() ?? Enumerable.Empty<T>();

    void OnFavoritesChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_applying || e.Action is NotifyCollectionChangedAction.Move or NotifyCollectionChangedAction.Reset) return;
        long now = Now;
        foreach (var t in Items<Track>(e.OldItems))
            if (!Favorites.Any(f => f.Id == t.Id)) { _favMeta.Remove(t.Id); _favTombs[t.Id] = NewTomb(t.Id, now); }
        foreach (var t in Items<Track>(e.NewItems)) { _favMeta[t.Id] = NewItem(t, now); _favTombs.Remove(t.Id); }
        RequestSave();
    }

    void OnPlaylistsChanged(object? s, NotifyCollectionChangedEventArgs e)
    {
        if (_applying || e.Action is NotifyCollectionChangedAction.Move or NotifyCollectionChangedAction.Reset) return;
        long now = Now;
        foreach (var p in Items<Playlist>(e.OldItems))
            if (!Playlists.Contains(p)) { _plMeta.Remove(p.Id); _plTombs[p.Id] = NewTomb(p.Id, now); }
        foreach (var p in Items<Playlist>(e.NewItems))
        {
            _plTombs.Remove(p.Id);
            if (!_plMeta.ContainsKey(p.Id))
            {
                var meta = new PlaylistMeta { CreatedAt = now, UpdatedAt = now, DeviceId = Dev };
                foreach (var t in p.Tracks) meta.Items[t.Id] = NewItem(t, now);
                _plMeta[p.Id] = meta;
            }
            Attach(p);
        }
        RequestSave();
    }

    PlaylistMeta MetaOf(Playlist p)
    {
        if (!_plMeta.TryGetValue(p.Id, out var m))
        {
            long now = Now;
            _plMeta[p.Id] = m = new PlaylistMeta { CreatedAt = now, UpdatedAt = now, DeviceId = Dev };
        }
        return m;
    }

    void Attach(Playlist p)
    {
        if (!_attached.Add(p)) return;
        p.Tracks.CollectionChanged += (_, e) =>
        {
            p.RefreshCount();
            if (_applying || e.Action is NotifyCollectionChangedAction.Move or NotifyCollectionChangedAction.Reset) return;
            var m = MetaOf(p);
            long now = Now;
            foreach (var t in Items<Track>(e.OldItems))
                if (!p.Tracks.Any(x => x.Id == t.Id)) { m.Items.Remove(t.Id); m.Tombs[t.Id] = NewTomb(t.Id, now); }
            foreach (var t in Items<Track>(e.NewItems)) { m.Items[t.Id] = NewItem(t, now); m.Tombs.Remove(t.Id); }
            RequestSave();
        };
        p.PropertyChanged += (_, e) =>
        {
            if (_applying || e.PropertyName != nameof(Playlist.Name)) return;
            var m = MetaOf(p);
            m.UpdatedAt = Now;
            m.DeviceId = Dev;
            RequestSave();
        };
    }

    // ---------------------------------------------------------------- ações da interface (inalteradas)

    public bool ToggleFavorite(Track t)
    {
        var c = RegisterOrNull(t) ?? t;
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
        var c = RegisterOrNull(t) ?? t;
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

    // ---------------------------------------------------------------- gravar, exportar e importar

    /// <summary>Monta o documento (formato 2) a partir das listas e dos metadados.</summary>
    public LibraryDoc BuildDoc()
    {
        long now = Now;
        LibItem ItemFor(Dictionary<string, LibItem> meta, Track t)
        {
            if (!meta.TryGetValue(t.Id, out var m)) meta[t.Id] = m = NewItem(t, now);
            return new LibItem { Track = ToLib(t), AddedAt = m.AddedAt, UpdatedAt = m.UpdatedAt, DeviceId = m.DeviceId };
        }
        var doc = new LibraryDoc { DeviceId = Dev, UpdatedAt = now };
        doc.Favorites = Favorites.Select(t => ItemFor(_favMeta, t)).ToList();
        doc.FavoriteTombstones = _favTombs.Values.ToList();
        foreach (var p in Playlists)
        {
            var m = MetaOf(p);
            doc.Playlists.Add(new LibPlaylist
            {
                Id = p.Id, Name = p.Name, CreatedAt = m.CreatedAt, UpdatedAt = m.UpdatedAt, DeviceId = m.DeviceId,
                Items = p.Tracks.Select(t => ItemFor(m.Items, t)).ToList(),
                Tombstones = m.Tombs.Values.ToList()
            });
        }
        doc.PlaylistTombstones = _plTombs.Values.ToList();
        return doc;
    }

    LibraryDoc BuildPrunedDoc()
    {
        var doc = BuildDoc();
        LibraryFormat.Prune(doc, Now);
        // Os tombstones descartados saem também da memória.
        _favTombs = doc.FavoriteTombstones.ToDictionary(t => t.Id);
        _plTombs = doc.PlaylistTombstones.ToDictionary(t => t.Id);
        foreach (var p in doc.Playlists)
            if (_plMeta.TryGetValue(p.Id, out var m)) m.Tombs = p.Tombstones.ToDictionary(t => t.Id);
        return doc;
    }

    internal static void WriteAtomic(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }

    /// <summary>Só para testes: desliga a gravação automática (os testes chamam SaveNow).</summary>
    internal bool AutoSave = true;

    public void RequestSave()
    {
        if (_applying || !AutoSave) return;
        _timer ??= new Timer(_ =>
        {
            if (_ctx != null) _ctx.Post(__ => SaveNow(), null);
            else SaveNow();
        });
        _timer.Change(600, Timeout.Infinite);
    }

    public void SaveNow()
    {
        try { WriteAtomic(AppPaths.LibraryFile, LibraryFormat.Serialize(BuildPrunedDoc())); }
        catch (Exception ex) { AppPaths.Log("Biblioteca: falha ao salvar -> " + ex.Message); }
    }

    /// <summary>Grava uma cópia da biblioteca (formato 2) no caminho escolhido.</summary>
    public void Export(string path) => WriteAtomic(path, ExportJson());

    /// <summary>A biblioteca no formato 2, com o histórico, como texto (arquivo exportado ou sincronização pela rede).</summary>
    public string ExportJson()
    {
        var doc = BuildPrunedDoc();
        doc.History = History.Snapshot();
        return LibraryFormat.Serialize(doc);
    }

    /// <summary>Junta o arquivo escolhido à biblioteca local. Nunca substitui. Devolve o resumo do que mudou.</summary>
    public MergeSummary Import(string path) => ImportJson(File.ReadAllText(path));

    /// <summary>Junta uma biblioteca em texto (de arquivo ou da rede) à local. Nunca substitui.</summary>
    public MergeSummary ImportJson(string json)
    {
        var imported = LibraryFormat.Parse(json, "importado", Now, out _);
        var before = BuildDoc();
        before.History = History.Snapshot();
        var merged = LibraryFormat.Merge(before, imported);
        var summary = LibraryFormat.Diff(before, merged);
        Apply(merged);
        SaveNow();
        if (summary.PlaysAdded > 0) History.Replace(merged.History!);
        return summary;
    }
}
