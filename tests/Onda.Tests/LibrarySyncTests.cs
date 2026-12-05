using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Onda.Core;
using Xunit;

namespace Onda.Tests;

/// <summary>
/// Sincronização pela rede: vetor compartilhado com o Android (tests/sincronizacao/vetor.json)
/// e trocas de verdade pela rede local da própria máquina (127.0.0.1), em portas livres.
/// </summary>
public class LibrarySyncTests
{
    static JsonNode Vetor()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !Directory.Exists(Path.Combine(d.FullName, "tests", "sincronizacao"))) d = d.Parent;
        return JsonNode.Parse(File.ReadAllText(Path.Combine(d!.FullName, "tests", "sincronizacao", "vetor.json")))!;
    }

    static byte[] H(JsonNode v, string k) => Convert.FromHexString((string)v[k]!);

    [Fact]
    public void CriptografiaIgualAoVetorCompartilhado()
    {
        var v = Vetor();
        string pin = (string)v["pin"]!;
        var key = SyncProtocol.DeriveKey(pin, H(v, "salt"));
        Assert.Equal((string)v["key"]!, SyncProtocol.Hex(key));
        var sealedData = SyncProtocol.Seal(key, (string)v["aad"]!, Encoding.UTF8.GetBytes((string)v["plaintext"]!), H(v, "nonce"));
        Assert.Equal((string)v["sealed"]!, SyncProtocol.Hex(sealedData));
        Assert.Equal((string)v["plaintext"]!, Encoding.UTF8.GetString(SyncProtocol.Open(key, (string)v["aad"]!, H(v, "sealed"))!));
        Assert.Equal((string)v["tagQuem"]!, SyncProtocol.Hex(SyncProtocol.DiscoveryTag(pin, "quem", H(v, "discoveryNonce"))));
        Assert.Equal((string)v["tagAqui"]!, SyncProtocol.Hex(SyncProtocol.DiscoveryTag(pin, "aqui", H(v, "discoveryNonce"))));
    }

    [Fact]
    public void PinErradoOuDadoAlteradoNaoDecifra()
    {
        var v = Vetor();
        var sealedData = H(v, "sealed");
        var wrong = SyncProtocol.DeriveKey("000000", H(v, "salt"));
        Assert.Null(SyncProtocol.Open(wrong, (string)v["aad"]!, sealedData));
        var right = SyncProtocol.DeriveKey((string)v["pin"]!, H(v, "salt"));
        Assert.Null(SyncProtocol.Open(right, SyncProtocol.AadReply, sealedData));   // outro sentido
        sealedData[20] ^= 1;
        Assert.Null(SyncProtocol.Open(right, (string)v["aad"]!, sealedData));
    }

    [Fact]
    public void PinNovoTemSeisDigitosEEnderecoManual()
    {
        for (int i = 0; i < 200; i++) Assert.True(SyncProtocol.IsPin(SyncProtocol.NewPin()));
        Assert.False(SyncProtocol.IsPin("12345a"));
        Assert.Equal(new IPEndPoint(IPAddress.Parse("192.168.0.12"), SyncProtocol.TcpPort), SyncProtocol.ParseAddress(" 192.168.0.12 "));
        Assert.Equal(new IPEndPoint(IPAddress.Parse("10.0.0.5"), 5000), SyncProtocol.ParseAddress("10.0.0.5:5000"));
        Assert.Null(SyncProtocol.ParseAddress("não é endereço"));
    }

    /// <summary>Receptor em portas livres, com PINs fixos em sequência.</summary>
    sealed class Rig : IAsyncDisposable
    {
        public readonly SyncReceiver Receiver;
        public readonly BlockingCollection<string> Pins = new();
        public readonly List<string> Statuses = new();
        public readonly CancellationTokenSource Cts = new();
        public readonly Task<bool> Run;

        public Rig(Func<string, Task<string>> exchange, TimeSpan? lifetime = null, params string[] pins)
        {
            var queue = new Queue<string>(pins);
            Receiver = new SyncReceiver
            {
                Exchange = exchange, TcpPort = 0, UdpPort = 0, BindAddress = IPAddress.Loopback, DeviceName = "PC de teste",
                PinLifetime = lifetime ?? TimeSpan.FromMinutes(2),
                NewPin = () => queue.Count > 0 ? queue.Dequeue() : "999999"
            };
            Receiver.PinChanged += (pin, _) => Pins.Add(pin);
            Receiver.Status += s => { lock (Statuses) Statuses.Add(s); };
            Run = Receiver.RunAsync(Cts.Token);
        }

        public string NextPin()
        {
            Assert.True(Pins.TryTake(out var p, TimeSpan.FromSeconds(10)), "o receptor não publicou um PIN");
            return p!;
        }

        public IPEndPoint Tcp => new(IPAddress.Loopback, Receiver.BoundTcpPort);
        public IPEndPoint[] Udp => new[] { new IPEndPoint(IPAddress.Loopback, Receiver.BoundUdpPort) };

        public async ValueTask DisposeAsync()
        {
            Cts.Cancel();
            try { await Run.WaitAsync(TimeSpan.FromSeconds(10)); } catch { }
        }
    }

    [Fact]
    public async Task AchaPelaBuscaETrocaNosDoisSentidos()
    {
        string? recebido = null;
        await using var rig = new Rig(json => { recebido = json; return Task.FromResult("biblioteca do receptor"); }, null, "123456");
        Assert.Equal("123456", rig.NextPin());

        var peer = await SyncSender.DiscoverAsync("123456", TimeSpan.FromSeconds(5), CancellationToken.None, rig.Receiver.BoundUdpPort, rig.Udp);
        Assert.NotNull(peer);
        Assert.Equal(rig.Receiver.BoundTcpPort, peer!.Endpoint.Port);
        Assert.Equal("PC de teste", peer.Name);

        var resposta = await SyncSender.ExchangeAsync(peer.Endpoint, "123456", "biblioteca do emissor ção", CancellationToken.None);
        Assert.Equal("biblioteca do receptor", resposta);
        Assert.Equal("biblioteca do emissor ção", recebido);
        Assert.True(await rig.Run.WaitAsync(TimeSpan.FromSeconds(10)));   // termina depois de uma troca certa
    }

    [Fact]
    public async Task BuscaComPinErradoNaoAchaETresVezesTrocaOPin()
    {
        await using var rig = new Rig(_ => Task.FromResult(""), null, "111111", "222222");
        Assert.Equal("111111", rig.NextPin());
        for (int i = 0; i < 3; i++)
            Assert.Null(await SyncSender.DiscoverAsync("000000", TimeSpan.FromMilliseconds(400), CancellationToken.None, rig.Receiver.BoundUdpPort, rig.Udp));
        Assert.Equal("222222", rig.NextPin());
        lock (rig.Statuses) Assert.Contains(rig.Statuses, s => s.Contains("PIN foi trocado"));
    }

    [Fact]
    public async Task TrocaComPinErradoTresVezesTrocaOPin()
    {
        int chamadas = 0;
        await using var rig = new Rig(_ => { chamadas++; return Task.FromResult(""); }, null, "111111", "222222");
        Assert.Equal("111111", rig.NextPin());
        for (int i = 0; i < 3; i++)
        {
            var ex = await Assert.ThrowsAsync<SyncException>(() => SyncSender.ExchangeAsync(rig.Tcp, "000000", "x", CancellationToken.None));
            Assert.Equal("PIN incorreto.", ex.Message);
        }
        Assert.Equal("222222", rig.NextPin());
        Assert.Equal(0, chamadas);   // nenhum dado chegou à biblioteca
        // O PIN antigo não vale mais; o novo funciona.
        var ok = await SyncSender.ExchangeAsync(rig.Tcp, "222222", "x", CancellationToken.None);
        Assert.Equal("", ok);
        Assert.Equal(1, chamadas);
    }

    [Fact]
    public async Task PinExpiraEOutroEGerado()
    {
        await using var rig = new Rig(_ => Task.FromResult(""), TimeSpan.FromMilliseconds(600), "111111", "222222");
        Assert.Equal("111111", rig.NextPin());
        Assert.Equal("222222", rig.NextPin());
        lock (rig.Statuses) Assert.Contains(rig.Statuses, s => s.Contains("expirou"));
    }

    [Fact]
    public async Task FecharATelaDesligaOServidor()
    {
        var rig = new Rig(_ => Task.FromResult(""), null, "111111");
        rig.NextPin();
        var tcp = rig.Tcp;
        await rig.DisposeAsync();
        Assert.False(await rig.Run);
        await Assert.ThrowsAsync<SyncException>(() => SyncSender.ExchangeAsync(tcp, "111111", "x", CancellationToken.None));
    }

    [Fact]
    public async Task EnderecoQueNaoEOndaERecusado()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var ep = (IPEndPoint)listener.LocalEndpoint;
        var server = Task.Run(async () =>
        {
            using var c = await listener.AcceptTcpClientAsync();
            await c.GetStream().WriteAsync(Encoding.UTF8.GetBytes("HTTP/1.1 400 Bad Request\n"));
            await Task.Delay(500);
        });
        var ex = await Assert.ThrowsAsync<SyncException>(() => SyncSender.ExchangeAsync(ep, "123456", "x", CancellationToken.None));
        Assert.Contains("não é um Onda", ex.Message);
        listener.Stop();
        await server;
    }

    [Fact]
    public async Task BibliotecasFicamIguaisNosDoisAparelhos()
    {
        LibraryDoc Doc(string dev, params string[] favs)
        {
            var d = new LibraryDoc { DeviceId = dev };
            long t = 1_000;
            foreach (var f in favs) d.Favorites.Add(new LibItem { Track = new LibTrack { Id = f, Title = f }, AddedAt = t, UpdatedAt = t++, DeviceId = dev });
            return d;
        }
        var receptor = Doc("android-r", "a", "b");
        var emissor = Doc("pc-e", "b", "c");

        await using var rig = new Rig(json =>
        {
            receptor = LibraryFormat.Merge(receptor, LibraryFormat.Parse(json, "x", 0, out _));
            return Task.FromResult(LibraryFormat.Serialize(receptor));
        }, null, "123456");
        rig.NextPin();
        var reply = await SyncSender.ExchangeAsync(rig.Tcp, "123456", LibraryFormat.Serialize(emissor), CancellationToken.None);
        emissor = LibraryFormat.Merge(emissor, LibraryFormat.Parse(reply, "x", 0, out _));

        Assert.Equal(new[] { "a", "b", "c" }, receptor.Favorites.Select(i => i.Track.Id).OrderBy(x => x));
        Assert.Equal(new[] { "a", "b", "c" }, emissor.Favorites.Select(i => i.Track.Id).OrderBy(x => x));
    }
}
