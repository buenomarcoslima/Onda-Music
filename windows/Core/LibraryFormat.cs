using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Onda.Core;

// Formato único da biblioteca (PC e Android), versão 2. Especificação em docs/formato-biblioteca.md.
// Este arquivo não depende do resto do app, para ser testado sozinho (tests/Onda.Tests).
// Datas: milissegundos desde 1970 (UTC) na memória; texto ISO 8601 em UTC no arquivo.

public sealed class LibTrack
{
    public string Id = "", Title = "", Channel = "";
    public int Duration;
}

public sealed class LibItem
{
    public LibTrack Track = new();
    public long AddedAt, UpdatedAt;
    public string DeviceId = "";
}

public sealed class LibTombstone
{
    public string Id = "";
    public long DeletedAt;
    public string DeviceId = "";
}

public sealed class LibPlaylist
{
    public string Id = "", Name = "", DeviceId = "";
    public long CreatedAt, UpdatedAt;
    public List<LibItem> Items = new();
    public List<LibTombstone> Tombstones = new();

    /// <summary>Última alteração da playlist: nome, faixas adicionadas ou removidas.</summary>
    public long LastChange => Math.Max(UpdatedAt, Math.Max(
        Items.Count == 0 ? 0 : Items.Max(i => i.UpdatedAt),
        Tombstones.Count == 0 ? 0 : Tombstones.Max(t => t.DeletedAt)));
}

/// <summary>Uma reprodução (contada depois de 30 s tocando). Identidade: faixa + data + aparelho.</summary>
public sealed class LibPlay
{
    public string TrackId = "", DeviceId = "";
    public long PlayedAt;
    public string Key => TrackId + "\n" + PlayedAt + "\n" + DeviceId;
}

/// <summary>Histórico de reproduções: as faixas citadas (uma vez cada) e as reproduções.</summary>
public sealed class LibHistory
{
    public Dictionary<string, LibTrack> Tracks = new();
    public List<LibPlay> Plays = new();
}

public sealed class LibraryDoc
{
    public const string FormatName = "onda-library";
    public const int SchemaVersion = 2;
    public string DeviceId = "";
    public long UpdatedAt;
    public List<LibItem> Favorites = new();
    public List<LibTombstone> FavoriteTombstones = new();
    public List<LibPlaylist> Playlists = new();
    public List<LibTombstone> PlaylistTombstones = new();
    /// <summary>null = sem histórico (o library.json do disco; o histórico fica em history.json).</summary>
    public LibHistory? History;

    /// <summary>Favoritos na ordem de exibição: mais novo primeiro.</summary>
    public IEnumerable<LibItem> FavoritesOrdered => Favorites.OrderByDescending(i => i.AddedAt).ThenBy(i => i.Track.Id, StringComparer.Ordinal);
    public IEnumerable<LibPlaylist> PlaylistsOrdered => Playlists.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id, StringComparer.Ordinal);
    public static IEnumerable<LibItem> ItemsOrdered(LibPlaylist p) => p.Items.OrderBy(i => i.AddedAt).ThenBy(i => i.Track.Id, StringComparer.Ordinal);
}

/// <summary>Quanto a junção mudou a biblioteca local (para a mensagem depois de importar).</summary>
public sealed record MergeSummary(int FavoritesAdded, int FavoritesRemoved, int PlaylistsAdded, int PlaylistsRemoved, int TracksAdded, int TracksRemoved, int PlaysAdded = 0)
{
    public bool Changed => FavoritesAdded + FavoritesRemoved + PlaylistsAdded + PlaylistsRemoved + TracksAdded + TracksRemoved + PlaysAdded > 0;
}

public static class LibraryFormat
{
    public static readonly TimeSpan TombstoneMaxAge = TimeSpan.FromDays(365);
    public const int TombstoneMaxCount = 5000;
    public static readonly TimeSpan HistoryMaxAge = TimeSpan.FromDays(180);
    public const int HistoryMaxCount = 5000;
    public const string HistoryFormatName = "onda-history";

    public static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static string Iso(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static long ParseIso(string? s) =>
        DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d)
            ? d.ToUnixTimeMilliseconds() : 0;

    // ---------------------------------------------------------------- leitura (com migração)

    /// <summary>
    /// Lê o JSON da biblioteca. Aceita o formato 2 e o formato antigo do PC ou do Android (migrado na hora).
    /// <paramref name="deviceId"/> e <paramref name="nowMs"/> só são usados na migração.
    /// </summary>
    public static LibraryDoc Parse(string json, string deviceId, long nowMs, out bool migrated)
    {
        var root = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true }) as JsonObject
                   ?? throw new FormatException("O arquivo não é uma biblioteca do Onda.");
        migrated = false;
        if (Str(root, "format") == LibraryDoc.FormatName) return ParseV2(root);
        if (Get(root, "favorites") is JsonArray || Get(root, "playlists") is JsonArray)
        {
            migrated = true;
            return MigrateV1(root, deviceId, nowMs);
        }
        throw new FormatException("O arquivo não é uma biblioteca do Onda.");
    }

    // Busca de chave sem diferenciar maiúsculas (o PC antigo usava "Favorites", o Android "favorites").
    static JsonNode? Get(JsonObject o, string key)
    {
        foreach (var kv in o) if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
        return null;
    }
    static string Str(JsonObject o, string key) => Get(o, key) is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    static int Int(JsonObject o, string key) => Get(o, key) is JsonValue v && v.TryGetValue<int>(out var i) ? i
        : (Get(o, key) is JsonValue d && d.TryGetValue<double>(out var x) ? (int)x : 0);
    static IEnumerable<JsonObject> Objs(JsonObject? o, string key) =>
        o != null && Get(o, key) is JsonArray a ? a.OfType<JsonObject>() : Enumerable.Empty<JsonObject>();

    static LibTrack ReadTrack(JsonObject o) => new()
    { Id = Str(o, "id"), Title = Str(o, "title"), Channel = Str(o, "channel"), Duration = Int(o, "duration") };

    static LibItem? ReadItem(JsonObject o)
    {
        if (Get(o, "track") is not JsonObject t) return null;
        var item = new LibItem
        {
            Track = ReadTrack(t), AddedAt = ParseIso(Str(o, "addedAt")), UpdatedAt = ParseIso(Str(o, "updatedAt")),
            DeviceId = Str(o, "deviceId")
        };
        if (item.UpdatedAt == 0) item.UpdatedAt = item.AddedAt;
        return string.IsNullOrWhiteSpace(item.Track.Id) ? null : item;
    }

    static LibTombstone? ReadTomb(JsonObject o)
    {
        var t = new LibTombstone { Id = Str(o, "id"), DeletedAt = ParseIso(Str(o, "deletedAt")), DeviceId = Str(o, "deviceId") };
        return string.IsNullOrWhiteSpace(t.Id) ? null : t;
    }

    static LibraryDoc ParseV2(JsonObject root)
    {
        var doc = new LibraryDoc { DeviceId = Str(root, "deviceId"), UpdatedAt = ParseIso(Str(root, "updatedAt")) };
        var fav = Get(root, "favorites") as JsonObject;
        doc.Favorites = Dedup(Objs(fav, "items").Select(ReadItem));
        doc.FavoriteTombstones = DedupTombs(Objs(fav, "tombstones").Select(ReadTomb));
        foreach (var p in Objs(root, "playlists"))
        {
            var id = Str(p, "id");
            if (string.IsNullOrWhiteSpace(id) || doc.Playlists.Any(x => x.Id == id)) continue;
            var pl = new LibPlaylist
            {
                Id = id, Name = Str(p, "name"), DeviceId = Str(p, "deviceId"),
                CreatedAt = ParseIso(Str(p, "createdAt")), UpdatedAt = ParseIso(Str(p, "updatedAt")),
                Items = Dedup(Objs(p, "items").Select(ReadItem)),
                Tombstones = DedupTombs(Objs(p, "tombstones").Select(ReadTomb))
            };
            if (pl.CreatedAt == 0) pl.CreatedAt = pl.UpdatedAt;
            doc.Playlists.Add(pl);
        }
        doc.PlaylistTombstones = DedupTombs(Objs(root, "playlistTombstones").Select(ReadTomb));
        if (Get(root, "history") is JsonObject h) doc.History = ReadHistory(h);
        return doc;
    }

    static LibHistory ReadHistory(JsonObject h)
    {
        var hist = new LibHistory();
        foreach (var t in Objs(h, "tracks").Select(ReadTrack))
            if (!string.IsNullOrWhiteSpace(t.Id)) hist.Tracks.TryAdd(t.Id, t);
        var seen = new HashSet<string>();
        foreach (var o in Objs(h, "plays"))
        {
            var p = new LibPlay { TrackId = Str(o, "trackId"), PlayedAt = ParseIso(Str(o, "playedAt")), DeviceId = Str(o, "deviceId") };
            if (p.TrackId.Length == 0 || p.PlayedAt == 0 || !hist.Tracks.ContainsKey(p.TrackId) || !seen.Add(p.Key)) continue;
            hist.Plays.Add(p);
        }
        return hist;
    }

    /// <summary>
    /// Lê o history.json. Aceita o formato 2 e os formatos antigos (PC: {"Recent": [...]}; Android: lista de faixas),
    /// que viram reproduções "agora", separadas por 1 ms para manter a ordem.
    /// </summary>
    public static LibHistory ParseHistoryFile(string json, string deviceId, long nowMs, out bool migrated)
    {
        var node = JsonNode.Parse(json, new JsonNodeOptions { PropertyNameCaseInsensitive = true });
        migrated = false;
        if (node is JsonObject o && Str(o, "format") == HistoryFormatName) return ReadHistory(o);
        var old = node switch
        {
            JsonArray a => a.OfType<JsonObject>(),
            JsonObject p when Get(p, "recent") is JsonArray a => a.OfType<JsonObject>(),
            _ => throw new FormatException("O arquivo não é um histórico do Onda.")
        };
        migrated = true;
        var hist = new LibHistory();
        int i = 0;
        foreach (var t in old.Select(ReadTrack))
        {
            if (string.IsNullOrWhiteSpace(t.Id) || hist.Tracks.ContainsKey(t.Id)) continue;
            hist.Tracks[t.Id] = t;
            hist.Plays.Add(new LibPlay { TrackId = t.Id, PlayedAt = nowMs - i, DeviceId = deviceId });
            i++;
        }
        return hist;
    }

    public static string SerializeHistoryFile(LibHistory h, string deviceId)
    {
        var root = new JsonObject { ["format"] = HistoryFormatName, ["schemaVersion"] = LibraryDoc.SchemaVersion, ["deviceId"] = deviceId };
        foreach (var kv in HistoryJson(h)) root[kv.Key] = kv.Value?.DeepClone();
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    static JsonObject HistoryJson(LibHistory h)
    {
        var used = h.Plays.Select(p => p.TrackId).ToHashSet();
        return new JsonObject
        {
            ["tracks"] = new JsonArray(h.Tracks.Values.Where(t => used.Contains(t.Id)).OrderBy(t => t.Id, StringComparer.Ordinal)
                .Select(t => (JsonNode)new JsonObject { ["id"] = t.Id, ["title"] = t.Title, ["channel"] = t.Channel, ["duration"] = t.Duration }).ToArray()),
            ["plays"] = new JsonArray(SortPlays(h.Plays)
                .Select(p => (JsonNode)new JsonObject { ["trackId"] = p.TrackId, ["playedAt"] = Iso(p.PlayedAt), ["deviceId"] = p.DeviceId }).ToArray())
        };
    }

    static IEnumerable<LibPlay> SortPlays(IEnumerable<LibPlay> plays) =>
        plays.OrderBy(p => p.PlayedAt).ThenBy(p => p.TrackId, StringComparer.Ordinal).ThenBy(p => p.DeviceId, StringComparer.Ordinal);

    static List<LibItem> Dedup(IEnumerable<LibItem?> items)
    {
        var map = new Dictionary<string, LibItem>();
        foreach (var i in items)
            if (i != null && (!map.TryGetValue(i.Track.Id, out var cur) || Newer(i.UpdatedAt, i.DeviceId, cur.UpdatedAt, cur.DeviceId)))
                map[i.Track.Id] = i;
        return map.Values.ToList();
    }

    static List<LibTombstone> DedupTombs(IEnumerable<LibTombstone?> tombs)
    {
        var map = new Dictionary<string, LibTombstone>();
        foreach (var t in tombs)
            if (t != null && (!map.TryGetValue(t.Id, out var cur) || Newer(t.DeletedAt, t.DeviceId, cur.DeletedAt, cur.DeviceId)))
                map[t.Id] = t;
        return map.Values.ToList();
    }

    /// <summary>Formato antigo: datas criadas agora, escalonadas por milissegundo para manter a ordem atual.</summary>
    static LibraryDoc MigrateV1(JsonObject root, string deviceId, long now)
    {
        var doc = new LibraryDoc { DeviceId = deviceId, UpdatedAt = now };
        int i = 0;
        foreach (var o in Objs(root, "favorites"))
        {
            var t = ReadTrack(o);
            if (string.IsNullOrWhiteSpace(t.Id) || doc.Favorites.Any(f => f.Track.Id == t.Id)) continue;
            doc.Favorites.Add(new LibItem { Track = t, AddedAt = now - i, UpdatedAt = now - i, DeviceId = deviceId });
            i++;
        }
        var pls = Objs(root, "playlists").ToList();
        for (int j = 0; j < pls.Count; j++)
        {
            var id = Str(pls[j], "id");
            if (string.IsNullOrWhiteSpace(id)) id = Guid.NewGuid().ToString("N");
            if (doc.Playlists.Any(p => p.Id == id)) continue;
            var name = Str(pls[j], "name");
            long at = now - (pls.Count - j);
            var pl = new LibPlaylist { Id = id, Name = name.Length > 0 ? name : "Playlist", CreatedAt = at, UpdatedAt = at, DeviceId = deviceId };
            var tracks = Objs(pls[j], "tracks").Select(ReadTrack).Where(t => !string.IsNullOrWhiteSpace(t.Id)).ToList();
            var seen = new HashSet<string>();
            var unique = tracks.Where(t => seen.Add(t.Id)).ToList();
            for (int k = 0; k < unique.Count; k++)
            {
                long ta = now - (unique.Count - k);
                pl.Items.Add(new LibItem { Track = unique[k], AddedAt = ta, UpdatedAt = ta, DeviceId = deviceId });
            }
            doc.Playlists.Add(pl);
        }
        return doc;
    }

    // ---------------------------------------------------------------- gravação

    public static string Serialize(LibraryDoc doc)
    {
        static JsonObject Track(LibTrack t) => new()
        { ["id"] = t.Id, ["title"] = t.Title, ["channel"] = t.Channel, ["duration"] = t.Duration };
        static JsonObject Item(LibItem i) => new()
        { ["track"] = Track(i.Track), ["addedAt"] = Iso(i.AddedAt), ["updatedAt"] = Iso(i.UpdatedAt), ["deviceId"] = i.DeviceId };
        static JsonObject Tomb(LibTombstone t) => new()
        { ["id"] = t.Id, ["deletedAt"] = Iso(t.DeletedAt), ["deviceId"] = t.DeviceId };
        static JsonArray Arr(IEnumerable<JsonNode> nodes) => new(nodes.ToArray());

        var root = new JsonObject
        {
            ["format"] = LibraryDoc.FormatName,
            ["schemaVersion"] = LibraryDoc.SchemaVersion,
            ["deviceId"] = doc.DeviceId,
            ["updatedAt"] = Iso(doc.UpdatedAt),
            ["favorites"] = new JsonObject
            {
                ["items"] = Arr(doc.FavoritesOrdered.Select(Item)),
                ["tombstones"] = Arr(doc.FavoriteTombstones.OrderBy(t => t.Id, StringComparer.Ordinal).Select(Tomb))
            },
            ["playlists"] = Arr(doc.PlaylistsOrdered.Select(p => (JsonNode)new JsonObject
            {
                ["id"] = p.Id, ["name"] = p.Name, ["createdAt"] = Iso(p.CreatedAt), ["updatedAt"] = Iso(p.UpdatedAt),
                ["deviceId"] = p.DeviceId,
                ["items"] = Arr(LibraryDoc.ItemsOrdered(p).Select(Item)),
                ["tombstones"] = Arr(p.Tombstones.OrderBy(t => t.Id, StringComparer.Ordinal).Select(Tomb))
            })),
            ["playlistTombstones"] = Arr(doc.PlaylistTombstones.OrderBy(t => t.Id, StringComparer.Ordinal).Select(Tomb))
        };
        if (doc.History != null) root["history"] = HistoryJson(doc.History);
        return root.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    // ---------------------------------------------------------------- junção

    /// <summary>a é mais recente que b? Empate na data: vence o deviceId maior (resultado igual nos dois aparelhos).</summary>
    static bool Newer(long a, string aDev, long b, string bDev) => a != b ? a > b : string.CompareOrdinal(aDev, bDev) > 0;

    /// <summary>Junta a biblioteca importada na local. Nunca substitui: une por ID e aplica as regras de data e tombstones.</summary>
    public static LibraryDoc Merge(LibraryDoc local, LibraryDoc imported)
    {
        var result = new LibraryDoc { DeviceId = local.DeviceId, UpdatedAt = Math.Max(local.UpdatedAt, imported.UpdatedAt) };
        (result.Favorites, result.FavoriteTombstones) = MergeItems(local.Favorites, local.FavoriteTombstones, imported.Favorites, imported.FavoriteTombstones);

        var byId = new Dictionary<string, LibPlaylist>();
        foreach (var p in local.Playlists.Concat(imported.Playlists))
        {
            if (!byId.TryGetValue(p.Id, out var cur)) { byId[p.Id] = Clone(p); continue; }
            var winner = Newer(p.UpdatedAt, p.DeviceId, cur.UpdatedAt, cur.DeviceId) ? p : cur;
            var merged = new LibPlaylist
            {
                Id = p.Id, Name = winner.Name, DeviceId = winner.DeviceId, UpdatedAt = winner.UpdatedAt,
                CreatedAt = Math.Min(p.CreatedAt, cur.CreatedAt)
            };
            (merged.Items, merged.Tombstones) = MergeItems(cur.Items, cur.Tombstones, p.Items, p.Tombstones);
            byId[p.Id] = merged;
        }

        var tombs = DedupTombs(local.PlaylistTombstones.Concat(imported.PlaylistTombstones));
        var keptTombs = new List<LibTombstone>();
        foreach (var t in tombs)
        {
            if (byId.TryGetValue(t.Id, out var p))
            {
                // A exclusão vence se for mais nova que a última alteração da playlist; empate: a playlist fica.
                if (t.DeletedAt > p.LastChange) { byId.Remove(t.Id); keptTombs.Add(t); }
            }
            else keptTombs.Add(t);
        }
        result.Playlists = byId.Values.ToList();
        result.PlaylistTombstones = keptTombs;
        if (local.History != null || imported.History != null)
            result.History = MergeHistory(local.History ?? new LibHistory(), imported.History ?? new LibHistory());
        return result;
    }

    /// <summary>União das reproduções (a mesma reprodução não duplica). Dados da faixa: os locais têm preferência.</summary>
    public static LibHistory MergeHistory(LibHistory local, LibHistory imported)
    {
        var h = new LibHistory();
        foreach (var t in local.Tracks.Values.Concat(imported.Tracks.Values)) h.Tracks.TryAdd(t.Id, t);
        var seen = new HashSet<string>();
        foreach (var p in local.Plays.Concat(imported.Plays))
            if (seen.Add(p.Key)) h.Plays.Add(p);
        return h;
    }

    static LibPlaylist Clone(LibPlaylist p) => new()
    {
        Id = p.Id, Name = p.Name, DeviceId = p.DeviceId, CreatedAt = p.CreatedAt, UpdatedAt = p.UpdatedAt,
        Items = p.Items.ToList(), Tombstones = p.Tombstones.ToList()
    };

    static (List<LibItem>, List<LibTombstone>) MergeItems(List<LibItem> aItems, List<LibTombstone> aTombs, List<LibItem> bItems, List<LibTombstone> bTombs)
    {
        var items = Dedup(aItems.Concat(bItems)).ToDictionary(i => i.Track.Id);
        var tombs = DedupTombs(aTombs.Concat(bTombs));
        var keptTombs = new List<LibTombstone>();
        foreach (var t in tombs)
        {
            if (items.TryGetValue(t.Id, out var item))
            {
                // O tombstone vence se for mais novo que o item; empate: o item fica.
                if (t.DeletedAt > item.UpdatedAt) { items.Remove(t.Id); keptTombs.Add(t); }
            }
            else keptTombs.Add(t);
        }
        return (items.Values.ToList(), keptTombs);
    }

    // ---------------------------------------------------------------- limpeza de tombstones

    /// <summary>Descarta tombstones com mais de 1 ano e, passando de 5.000, os mais antigos.</summary>
    public static void Prune(LibraryDoc doc, long nowMs)
    {
        long limit = nowMs - (long)TombstoneMaxAge.TotalMilliseconds;
        doc.FavoriteTombstones.RemoveAll(t => t.DeletedAt < limit);
        doc.PlaylistTombstones.RemoveAll(t => t.DeletedAt < limit);
        foreach (var p in doc.Playlists) p.Tombstones.RemoveAll(t => t.DeletedAt < limit);

        var all = doc.FavoriteTombstones.Select(t => (t, list: doc.FavoriteTombstones))
            .Concat(doc.PlaylistTombstones.Select(t => (t, list: doc.PlaylistTombstones)))
            .Concat(doc.Playlists.SelectMany(p => p.Tombstones.Select(t => (t, list: p.Tombstones))))
            .OrderByDescending(x => x.t.DeletedAt).ToList();
        foreach (var (t, list) in all.Skip(TombstoneMaxCount)) list.Remove(t);
        if (doc.History != null) PruneHistory(doc.History, nowMs);
    }

    /// <summary>Guarda as reproduções dos últimos 180 dias, no máximo 5.000 (as mais novas), e só as faixas citadas.</summary>
    public static void PruneHistory(LibHistory h, long nowMs)
    {
        long limit = nowMs - (long)HistoryMaxAge.TotalMilliseconds;
        h.Plays = SortPlays(h.Plays.Where(p => p.PlayedAt >= limit)).Reverse().Take(HistoryMaxCount).Reverse().ToList();
        var used = h.Plays.Select(p => p.TrackId).ToHashSet();
        foreach (var id in h.Tracks.Keys.Where(id => !used.Contains(id)).ToList()) h.Tracks.Remove(id);
    }

    // ---------------------------------------------------------------- consultas do Início

    public const int RecentCount = 12, WeekCount = 10, RediscoverCount = 10;
    const long Day = 24L * 60 * 60 * 1000;

    /// <summary>"Tocou recentemente": faixas distintas, da última reprodução para trás.</summary>
    public static List<LibTrack> Recent(LibHistory h, int count = RecentCount) =>
        SortPlays(h.Plays).Reverse().Select(p => p.TrackId).Distinct().Take(count)
            .Where(h.Tracks.ContainsKey).Select(id => h.Tracks[id]).ToList();

    /// <summary>"Sua semana": mais tocadas nos últimos 7 dias; empate: a tocada mais recentemente.</summary>
    public static List<LibTrack> WeekTop(LibHistory h, long nowMs, int count = WeekCount) =>
        h.Plays.Where(p => p.PlayedAt >= nowMs - 7 * Day && h.Tracks.ContainsKey(p.TrackId))
            .GroupBy(p => p.TrackId)
            .OrderByDescending(g => g.Count()).ThenByDescending(g => g.Max(p => p.PlayedAt)).ThenBy(g => g.Key, StringComparer.Ordinal)
            .Take(count).Select(g => h.Tracks[g.Key]).ToList();

    /// <summary>"Redescubra": favoritas sem tocar há 30 dias (nunca tocada conta desde que virou favorita), da mais esquecida.</summary>
    public static List<LibTrack> Rediscover(IEnumerable<LibItem> favorites, LibHistory h, long nowMs, int count = RediscoverCount)
    {
        var last = new Dictionary<string, long>();
        foreach (var p in h.Plays) if (!last.TryGetValue(p.TrackId, out var v) || p.PlayedAt > v) last[p.TrackId] = p.PlayedAt;
        return favorites
            .Select(f => (f.Track, Last: last.TryGetValue(f.Track.Id, out var v) ? v : f.AddedAt))
            .Where(x => x.Last < nowMs - 30 * Day)
            .OrderBy(x => x.Last).ThenBy(x => x.Track.Id, StringComparer.Ordinal)
            .Take(count).Select(x => x.Track).ToList();
    }

    // ---------------------------------------------------------------- resumo

    public static MergeSummary Diff(LibraryDoc before, LibraryDoc after)
    {
        var bf = before.Favorites.Select(i => i.Track.Id).ToHashSet();
        var af = after.Favorites.Select(i => i.Track.Id).ToHashSet();
        var bp = before.Playlists.ToDictionary(p => p.Id);
        var ap = after.Playlists.ToDictionary(p => p.Id);
        int tAdded = 0, tRemoved = 0;
        foreach (var (id, p) in ap)
        {
            var bt = bp.TryGetValue(id, out var b) ? b.Items.Select(i => i.Track.Id).ToHashSet() : new HashSet<string>();
            var at = p.Items.Select(i => i.Track.Id).ToHashSet();
            tAdded += at.Count(x => !bt.Contains(x));
            tRemoved += bt.Count(x => !at.Contains(x));
        }
        foreach (var (id, b) in bp) if (!ap.ContainsKey(id)) tRemoved += b.Items.Count;
        var bh = (before.History?.Plays ?? new()).Select(p => p.Key).ToHashSet();
        int playsAdded = (after.History?.Plays ?? new()).Count(p => !bh.Contains(p.Key));
        return new MergeSummary(
            af.Count(x => !bf.Contains(x)), bf.Count(x => !af.Contains(x)),
            ap.Keys.Count(x => !bp.ContainsKey(x)), bp.Keys.Count(x => !ap.ContainsKey(x)),
            tAdded, tRemoved, playsAdded);
    }
}
