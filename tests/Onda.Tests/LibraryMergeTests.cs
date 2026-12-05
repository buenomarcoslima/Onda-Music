using System.Text.Json;
using System.Text.Json.Nodes;
using Onda.Core;
using Xunit;

namespace Onda.Tests;

/// <summary>
/// Roda os casos compartilhados de tests/biblioteca (os mesmos usados pelos testes do Android).
/// Para mudar ou acrescentar casos, edite tests/biblioteca/gerar-casos.js e rode-o com o Node.
/// </summary>
public class LibraryMergeTests
{
    static string Dir(string sub)
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "tests", "biblioteca"))) d = d.Parent;
        return Path.Combine(d?.FullName ?? throw new DirectoryNotFoundException("tests/biblioteca"), "tests", "biblioteca", sub);
    }

    public static IEnumerable<object[]> Casos() =>
        Directory.GetFiles(Dir("casos"), "*.json").OrderBy(f => f).Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

    public static IEnumerable<object[]> Migracoes() =>
        Directory.GetFiles(Dir("migracao"), "*.json").OrderBy(f => f).Select(f => new object[] { Path.GetFileNameWithoutExtension(f) });

    static LibraryDoc Doc(JsonNode? n) => LibraryFormat.Parse(n!.ToJsonString(), "x", 0, out _);

    /// <summary>Forma canônica: listas ordenadas por ID e datas em milissegundos, para comparar sem depender da ordem.</summary>
    static string Canon(LibraryDoc d)
    {
        static JsonObject Item(LibItem i) => new()
        {
            ["id"] = i.Track.Id, ["title"] = i.Track.Title, ["channel"] = i.Track.Channel, ["duration"] = i.Track.Duration,
            ["addedAt"] = i.AddedAt, ["updatedAt"] = i.UpdatedAt, ["deviceId"] = i.DeviceId
        };
        static JsonObject Tomb(LibTombstone t) => new() { ["id"] = t.Id, ["deletedAt"] = t.DeletedAt, ["deviceId"] = t.DeviceId };
        static JsonArray Items(IEnumerable<LibItem> l) => new(l.OrderBy(i => i.Track.Id, StringComparer.Ordinal).Select(i => (JsonNode)Item(i)).ToArray());
        static JsonArray Tombs(IEnumerable<LibTombstone> l) => new(l.OrderBy(t => t.Id, StringComparer.Ordinal).Select(t => (JsonNode)Tomb(t)).ToArray());
        return new JsonObject
        {
            ["deviceId"] = d.DeviceId,
            ["favorites"] = Items(d.Favorites),
            ["favoriteTombstones"] = Tombs(d.FavoriteTombstones),
            ["playlists"] = new JsonArray(d.Playlists.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => (JsonNode)new JsonObject
            {
                ["id"] = p.Id, ["name"] = p.Name, ["createdAt"] = p.CreatedAt, ["updatedAt"] = p.UpdatedAt, ["deviceId"] = p.DeviceId,
                ["items"] = Items(p.Items), ["tombstones"] = Tombs(p.Tombstones)
            }).ToArray()),
            ["playlistTombstones"] = Tombs(d.PlaylistTombstones),
            ["history"] = d.History == null ? null : HistCanon(d.History)
        }.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    static JsonObject HistCanon(LibHistory h) => new()
    {
        ["tracks"] = new JsonArray(h.Tracks.Values.OrderBy(t => t.Id, StringComparer.Ordinal)
            .Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["title"] = t.Title, ["channel"] = t.Channel, ["duration"] = t.Duration }).ToArray()),
        ["plays"] = new JsonArray(h.Plays.OrderBy(p => p.Key, StringComparer.Ordinal)
            .Select(p => (JsonNode)new JsonObject { ["trackId"] = p.TrackId, ["playedAt"] = p.PlayedAt, ["deviceId"] = p.DeviceId }).ToArray())
    };

    [Theory]
    [MemberData(nameof(Casos))]
    public void Juncao(string caso)
    {
        var c = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("casos"), caso + ".json")))!;
        var merged = LibraryFormat.Merge(Doc(c["local"]), Doc(c["importado"]));
        Assert.Equal(Canon(Doc(c["esperado"])), Canon(merged));
    }

    [Theory]
    [MemberData(nameof(Casos))]
    public void JuncaoEIdempotente(string caso)
    {
        // Importar o mesmo arquivo duas vezes não muda mais nada.
        var c = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("casos"), caso + ".json")))!;
        var once = LibraryFormat.Merge(Doc(c["local"]), Doc(c["importado"]));
        var twice = LibraryFormat.Merge(once, Doc(c["importado"]));
        Assert.Equal(Canon(once), Canon(twice));
        Assert.False(LibraryFormat.Diff(once, twice).Changed);
    }

    [Theory]
    [MemberData(nameof(Migracoes))]
    public void Migracao(string caso)
    {
        var c = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("migracao"), caso + ".json")))!;
        var now = LibraryFormat.ParseIso((string)c["agora"]!);
        var doc = LibraryFormat.Parse(c["antigo"]!.ToJsonString(), (string)c["deviceId"]!, now, out var migrated);
        Assert.True(migrated);
        Assert.Equal(Canon(Doc(c["esperado"])), Canon(doc));
        // A ordem de exibição continua a do arquivo antigo.
        Assert.Equal(new[] { "f1", "f2" }, doc.FavoritesOrdered.Select(i => i.Track.Id));
        Assert.Equal(new[] { "p1", "p2" }, doc.PlaylistsOrdered.Select(p => p.Id));
        Assert.Equal(new[] { "a", "b" }, LibraryDoc.ItemsOrdered(doc.Playlists.First(p => p.Id == "p1")).Select(i => i.Track.Id));
    }

    [Fact]
    public void GravarELerDeNovoDaOMesmoResultado()
    {
        var c = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("casos"), "12-faixa-removida-da-playlist.json")))!;
        var doc = Doc(c["esperado"]);
        var again = LibraryFormat.Parse(LibraryFormat.Serialize(doc), "x", 0, out var migrated);
        Assert.False(migrated);
        Assert.Equal(Canon(doc), Canon(again));
    }

    [Fact]
    public void PodaTombstonesAntigosEExcedentes()
    {
        long now = LibraryFormat.ParseIso("2027-06-01T00:00:00Z");
        long day = 24L * 60 * 60 * 1000;
        var doc = new LibraryDoc();
        doc.FavoriteTombstones.Add(new LibTombstone { Id = "velho", DeletedAt = now - 366 * day });
        doc.FavoriteTombstones.Add(new LibTombstone { Id = "recente", DeletedAt = now - 1000 });   // o mais novo de todos
        for (int i = 0; i < LibraryFormat.TombstoneMaxCount + 5; i++)
            doc.PlaylistTombstones.Add(new LibTombstone { Id = "p" + i, DeletedAt = now - day - i });
        LibraryFormat.Prune(doc, now);
        Assert.DoesNotContain(doc.FavoriteTombstones, t => t.Id == "velho");
        Assert.Contains(doc.FavoriteTombstones, t => t.Id == "recente");
        Assert.Equal(LibraryFormat.TombstoneMaxCount, doc.FavoriteTombstones.Count + doc.PlaylistTombstones.Count);
        // Os descartados são os mais antigos.
        Assert.DoesNotContain(doc.PlaylistTombstones, t => t.Id == "p" + (LibraryFormat.TombstoneMaxCount + 4));
    }

    [Fact]
    public void ArquivoQueNaoEBibliotecaEhRecusado()
    {
        Assert.ThrowsAny<Exception>(() => LibraryFormat.Parse("{\"qualquer\":1}", "x", 0, out _));
        Assert.ThrowsAny<Exception>(() => LibraryFormat.Parse("não é json", "x", 0, out _));
    }

    [Fact]
    public void ResumoContaOQueMudou()
    {
        var c = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("casos"), "08-playlist-apagada.json")))!;
        var local = Doc(c["local"]);
        var s = LibraryFormat.Diff(local, LibraryFormat.Merge(local, Doc(c["importado"])));
        Assert.Equal(1, s.PlaylistsRemoved);
        Assert.Equal(1, s.TracksRemoved);
        Assert.Equal(0, s.FavoritesAdded);
    }

    // ---------------------------------------------------------------- histórico (Fase 6)

    static JsonNode Hist(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("historico"), name + ".json")))!;
    static LibHistory ReadHist(JsonNode n) => LibraryFormat.Parse(new JsonObject
        { ["format"] = "onda-library", ["schemaVersion"] = 2, ["history"] = n.DeepClone() }.ToJsonString(), "x", 0, out _).History!;
    static string[] Ids(IEnumerable<LibTrack> l) => l.Select(t => t.Id).ToArray();

    [Fact]
    public void ConsultasDoInicio()
    {
        var c = Hist("consultas");
        long now = LibraryFormat.ParseIso((string)c["agora"]!);
        var h = ReadHist(c["historico"]!);
        var favs = LibraryFormat.Parse(new JsonObject { ["format"] = "onda-library", ["favorites"] = new JsonObject { ["items"] = c["favoritos"]!.DeepClone() } }.ToJsonString(), "x", 0, out _).Favorites;
        Assert.Equal(c["recentes"]!.AsArray().Select(x => (string)x!), Ids(LibraryFormat.Recent(h)));
        Assert.Equal(c["semana"]!.AsArray().Select(x => (string)x!), Ids(LibraryFormat.WeekTop(h, now)));
        Assert.Equal(c["redescubra"]!.AsArray().Select(x => (string)x!), Ids(LibraryFormat.Rediscover(favs, h, now)));
    }

    [Theory]
    [InlineData("historico-pc-v1")]
    [InlineData("historico-android-v1")]
    public void MigracaoDoHistorico(string caso)
    {
        var c = Hist(caso);
        var h = LibraryFormat.ParseHistoryFile(c["antigo"]!.ToJsonString(), (string)c["deviceId"]!, LibraryFormat.ParseIso((string)c["agora"]!), out var migrated);
        Assert.True(migrated);
        Assert.Equal(HistCanon(ReadHist(c["esperado"]!)).ToJsonString(), HistCanon(h).ToJsonString());
        // Gravar e ler de novo não muda nada.
        var again = LibraryFormat.ParseHistoryFile(LibraryFormat.SerializeHistoryFile(h, "pc-a"), "x", 0, out var m2);
        Assert.False(m2);
        Assert.Equal(HistCanon(h).ToJsonString(), HistCanon(again).ToJsonString());
    }

    [Fact]
    public void PodaDoHistorico()
    {
        long now = LibraryFormat.ParseIso("2027-06-01T00:00:00Z");
        long day = 24L * 60 * 60 * 1000;
        var h = new LibHistory();
        h.Tracks["velha"] = new LibTrack { Id = "velha" };
        h.Tracks["nova"] = new LibTrack { Id = "nova" };
        h.Plays.Add(new LibPlay { TrackId = "velha", PlayedAt = now - 181 * day, DeviceId = "pc-a" });
        for (int i = 0; i < LibraryFormat.HistoryMaxCount + 10; i++)
            h.Plays.Add(new LibPlay { TrackId = "nova", PlayedAt = now - i * 1000, DeviceId = "pc-a" });
        LibraryFormat.PruneHistory(h, now);
        Assert.Equal(LibraryFormat.HistoryMaxCount, h.Plays.Count);
        Assert.DoesNotContain(h.Plays, p => p.TrackId == "velha");
        Assert.False(h.Tracks.ContainsKey("velha"));                    // faixa sem reprodução sai
        Assert.Equal(now, h.Plays.Max(p => p.PlayedAt));                 // ficam as mais novas
    }

    [Fact]
    public void ResumoContaReproducoesNovas()
    {
        var c = JsonNode.Parse(File.ReadAllText(Path.Combine(Dir("casos"), "16-historico-uniao.json")))!;
        var local = Doc(c["local"]);
        var s = LibraryFormat.Diff(local, LibraryFormat.Merge(local, Doc(c["importado"])));
        Assert.Equal(2, s.PlaysAdded);
        Assert.True(s.Changed);
    }
}
