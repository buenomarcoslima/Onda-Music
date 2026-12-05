using System.Text.Json.Nodes;
using Onda.Core;
using Xunit;

namespace Onda.Tests;

/// <summary>
/// Testa o serviço da biblioteca do PC numa pasta temporária (variável ONDA_DATA_DIR),
/// sem tocar nos dados reais em %LOCALAPPDATA%\Onda.
/// </summary>
[Collection("pasta de dados")]
public class LibraryServiceTests
{
    static readonly string DataDir = Path.Combine(Path.GetTempPath(), "onda-testes-" + Guid.NewGuid().ToString("N")[..8]);

    static LibraryServiceTests()
    {
        Environment.SetEnvironmentVariable("ONDA_DATA_DIR", DataDir);
        Directory.CreateDirectory(DataDir);
    }

    static LibraryService Fresh(string? libraryJson = null)
    {
        Assert.Equal(DataDir, AppPaths.Root);   // nunca a pasta real
        foreach (var f in Directory.GetFiles(DataDir)) File.Delete(f);
        if (libraryJson != null) File.WriteAllText(AppPaths.LibraryFile, libraryJson);
        AppSettings.Load();
        var svc = new LibraryService { AutoSave = false };
        svc.Load();
        return svc;
    }

    static Track T(string id) => new() { Id = id, Title = "Faixa " + id, Channel = "Canal", Duration = 100 };

    [Fact]
    public void MigraArquivoAntigoDoPcMantendoOrdemECopia()
    {
        var antigo = File.ReadAllText(Path.Combine(Root(), "tests", "biblioteca", "migracao", "pc-v1.json"));
        var svc = Fresh(JsonNode.Parse(antigo)!["antigo"]!.ToJsonString());

        Assert.Equal(new[] { "f1", "f2" }, svc.Favorites.Select(t => t.Id));
        Assert.Equal(new[] { "p1", "p2" }, svc.Playlists.Select(p => p.Id));
        Assert.Equal(new[] { "a", "b" }, svc.Playlists[0].Tracks.Select(t => t.Id));
        Assert.True(svc.Favorites.All(t => t.IsFavorite));
        // Grava no formato novo e guarda a cópia do antigo.
        Assert.Contains("\"onda-library\"", File.ReadAllText(AppPaths.LibraryFile));
        Assert.True(File.Exists(Path.Combine(DataDir, "library.v1.bak.json")));
        Assert.StartsWith("pc-", AppSettings.Current.DeviceId);
    }

    [Fact]
    public void RegistraDatasEApagados()
    {
        var svc = Fresh();
        var a = T("a");
        svc.ToggleFavorite(a);                 // adiciona
        svc.ToggleFavorite(a);                 // remove -> tombstone
        var p = svc.CreatePlaylist("Treino");
        svc.AddToPlaylist(p, T("x"));
        svc.AddToPlaylist(p, T("y"));
        svc.RemoveFromPlaylist(p, T("y"));     // tombstone dentro da playlist
        p.Name = "Treino 2";                   // renomear muda updatedAt
        var q = svc.CreatePlaylist("Apagar");
        svc.DeletePlaylist(q);                 // tombstone de playlist

        var doc = svc.BuildDoc();
        Assert.Empty(doc.Favorites);
        Assert.Contains(doc.FavoriteTombstones, t => t.Id == "a" && t.DeviceId == AppSettings.Current.DeviceId);
        var lp = Assert.Single(doc.Playlists);
        Assert.Equal("Treino 2", lp.Name);
        Assert.Equal(new[] { "x" }, lp.Items.Select(i => i.Track.Id));
        Assert.Contains(lp.Tombstones, t => t.Id == "y");
        Assert.Contains(doc.PlaylistTombstones, t => t.Id == q.Id);

        // Favoritar de novo tira o tombstone.
        svc.ToggleFavorite(a);
        doc = svc.BuildDoc();
        Assert.Single(doc.Favorites);
        Assert.Empty(doc.FavoriteTombstones);
    }

    [Fact]
    public void SalvaELeDeNovoSemPerderNada()
    {
        var svc = Fresh();
        svc.ToggleFavorite(T("a"));
        svc.ToggleFavorite(T("b"));
        var p = svc.CreatePlaylist("Rock");
        svc.AddToPlaylist(p, T("x"));
        svc.ToggleFavorite(svc.Favorites.First(t => t.Id == "a"));   // remove "a"
        svc.SaveNow();

        var again = new LibraryService { AutoSave = false };
        again.Load();
        Assert.Equal(new[] { "b" }, again.Favorites.Select(t => t.Id));
        Assert.Equal("Rock", again.Playlists.Single().Name);
        Assert.Equal(new[] { "x" }, again.Playlists.Single().Tracks.Select(t => t.Id));
        Assert.Contains(again.BuildDoc().FavoriteTombstones, t => t.Id == "a");
    }

    [Fact]
    public void ImportarJuntaENaoTrazDeVoltaOApagado()
    {
        var svc = Fresh();
        svc.ToggleFavorite(T("a"));
        svc.ToggleFavorite(T("b"));
        var p = svc.CreatePlaylist("Rock");
        svc.AddToPlaylist(p, T("x"));

        // "Outro aparelho": apagou "a" depois, adicionou "c" e uma faixa em Rock.
        long later = LibraryFormat.NowMs() + 60_000;
        var other = svc.BuildDoc();
        other.DeviceId = "android-outro";
        other.Favorites.RemoveAll(i => i.Track.Id == "a");
        other.FavoriteTombstones.Add(new LibTombstone { Id = "a", DeletedAt = later, DeviceId = "android-outro" });
        other.Favorites.Add(new LibItem { Track = new LibTrack { Id = "c", Title = "C" }, AddedAt = later, UpdatedAt = later, DeviceId = "android-outro" });
        other.Playlists[0].Items.Add(new LibItem { Track = new LibTrack { Id = "z", Title = "Z" }, AddedAt = later, UpdatedAt = later, DeviceId = "android-outro" });
        var file = Path.Combine(DataDir, "outro.json");
        File.WriteAllText(file, LibraryFormat.Serialize(other));

        var s = svc.Import(file);

        Assert.Equal(new[] { "c", "b" }, svc.Favorites.Select(t => t.Id));          // mais novo primeiro
        Assert.Equal(new[] { "x", "z" }, svc.Playlists.Single().Tracks.Select(t => t.Id));
        Assert.Same(p, svc.Playlists.Single());                                       // mesma instância na interface
        Assert.Equal((1, 1, 0, 0, 1, 0), (s.FavoritesAdded, s.FavoritesRemoved, s.PlaylistsAdded, s.PlaylistsRemoved, s.TracksAdded, s.TracksRemoved));
        Assert.DoesNotContain(svc.Favorites, t => t.Id == "a");

        // Importar o mesmo arquivo de novo não muda nada.
        Assert.False(svc.Import(file).Changed);
    }

    [Fact]
    public void ExportarGeraArquivoQueOutroAparelhoLe()
    {
        var svc = Fresh();
        svc.ToggleFavorite(T("a"));
        var file = Path.Combine(DataDir, "export.json");
        svc.Export(file);
        var doc = LibraryFormat.Parse(File.ReadAllText(file), "x", 0, out var migrated);
        Assert.False(migrated);
        Assert.Equal("a", doc.Favorites.Single().Track.Id);
        Assert.Equal(AppSettings.Current.DeviceId, doc.DeviceId);
    }

    [Fact]
    public void HistoricoVaiJuntoAoExportarEImportar()
    {
        var svc = Fresh();
        History.Canonicalize = svc.Canon;
        History.RecordPlay(T("h1"));
        Assert.Equal("h1", History.Recent.First().Id);

        var exported = LibraryFormat.Parse(svc.ExportJson(), "x", 0, out _);
        Assert.Contains(exported.History!.Plays, p => p.TrackId == "h1" && p.DeviceId == AppSettings.Current.DeviceId);
        svc.SaveNow();   // o library.json do disco não leva o histórico (ele fica em history.json)
        Assert.Null(LibraryFormat.Parse(File.ReadAllText(AppPaths.LibraryFile), "x", 0, out _).History);

        // Outro aparelho ouviu "h2" mais tarde: entra no histórico e conta no resumo.
        long later = LibraryFormat.NowMs() + 60_000;
        exported.DeviceId = "android-outro";
        exported.History.Tracks["h2"] = new LibTrack { Id = "h2", Title = "H2" };
        exported.History.Plays.Add(new LibPlay { TrackId = "h2", PlayedAt = later, DeviceId = "android-outro" });
        var file = Path.Combine(DataDir, "com-historico.json");
        File.WriteAllText(file, LibraryFormat.Serialize(exported));
        var s = svc.Import(file);
        Assert.Equal(1, s.PlaysAdded);
        Assert.Equal(new[] { "h2", "h1" }, History.Recent.Take(2).Select(t => t.Id));
        Assert.Contains("onda-history", File.ReadAllText(Path.Combine(DataDir, "history.json")));
        Assert.False(svc.Import(file).Changed);   // de novo: nada muda
    }

    static string Root()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "tests", "biblioteca"))) d = d.Parent;
        return d!.FullName;
    }
}
