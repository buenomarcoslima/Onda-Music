using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Onda.Core;

// Sincronização da biblioteca pela rede local, protegida por PIN. Especificação em docs/sincronizacao.md.
// Mesmo protocolo de android/.../LibrarySync.kt; os dois conferem os bytes com tests/sincronizacao/vetor.json.
// Este arquivo não depende da interface nem da biblioteca: quem usa passa a função que junta as bibliotecas.

public static class SyncProtocol
{
    public const string Magic = "ONDA-SYNC/1";
    public const int UdpPort = 47321, TcpPort = 47322;
    public const int Iterations = 100_000;
    public const int MaxWrong = 3;
    public const int MaxFrame = 32 * 1024 * 1024;
    public static readonly TimeSpan PinLifetime = TimeSpan.FromMinutes(2);
    public const string AadSend = "onda-sync/1 envio", AadReply = "onda-sync/1 resposta";

    public static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");
    public static bool IsPin(string s) => s.Length == 6 && s.All(char.IsAsciiDigit);

    public static byte[] DeriveKey(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin), salt, Iterations, HashAlgorithmName.SHA256, 32);

    /// <summary>Assinatura da busca na rede: prova que se conhece o PIN sem mandá-lo.</summary>
    public static byte[] DiscoveryTag(string pin, string label, byte[] nonce)
    {
        using var h = new HMACSHA256(Encoding.UTF8.GetBytes("onda-sync-descoberta:" + pin));
        return h.ComputeHash(Encoding.UTF8.GetBytes(label).Concat(nonce).ToArray())[..16];
    }

    /// <summary>AES-256-GCM. Resultado: nonce (12) + texto cifrado + etiqueta (16).</summary>
    public static byte[] Seal(byte[] key, string aad, byte[] plain, byte[]? nonce = null)
    {
        nonce ??= RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using (var g = new AesGcm(key, 16)) g.Encrypt(nonce, plain, cipher, tag, Encoding.UTF8.GetBytes(aad));
        return nonce.Concat(cipher).Concat(tag).ToArray();
    }

    /// <summary>Decifra; devolve null se a chave (o PIN) estiver errada ou os dados tiverem sido alterados.</summary>
    public static byte[]? Open(byte[] key, string aad, byte[] sealedData)
    {
        if (sealedData.Length < 28) return null;
        var plain = new byte[sealedData.Length - 28];
        try
        {
            using var g = new AesGcm(key, 16);
            g.Decrypt(sealedData.AsSpan(0, 12), sealedData.AsSpan(12, plain.Length), sealedData.AsSpan(sealedData.Length - 16), plain, Encoding.UTF8.GetBytes(aad));
            return plain;
        }
        catch (CryptographicException) { return null; }
    }

    public static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();
    public static byte[]? FromHex(string s) { try { return Convert.FromHexString(s); } catch { return null; } }

    /// <summary>"192.168.0.12" ou "192.168.0.12:47322".</summary>
    public static IPEndPoint? ParseAddress(string text)
    {
        if (!IPEndPoint.TryParse(text.Trim(), out var ep) || ep.AddressFamily != AddressFamily.InterNetwork) return null;
        if (ep.Port == 0) ep.Port = TcpPort;
        return ep;
    }

    /// <summary>Endereços IPv4 deste aparelho na rede, com o endereço de broadcast de cada um.</summary>
    public static List<(IPAddress Address, IPAddress Broadcast)> LocalNetworks()
    {
        var list = new List<(IPAddress, IPAddress)>();
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var u in ni.GetIPProperties().UnicastAddresses)
                {
                    if (u.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var ip = u.Address.GetAddressBytes();
                    var mask = u.IPv4Mask?.GetAddressBytes() ?? new byte[] { 255, 255, 255, 0 };
                    var b = new byte[4];
                    for (int i = 0; i < 4; i++) b[i] = (byte)(ip[i] | ~mask[i]);
                    list.Add((u.Address, new IPAddress(b)));
                }
            }
        }
        catch { /* sem rede */ }
        return list;
    }

    // ---- quadros na conexão TCP: 4 bytes de tamanho (big-endian) + dados

    internal static async Task WriteFrameAsync(Stream s, byte[] data, CancellationToken ct)
    {
        var len = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(len, data.Length);
        await s.WriteAsync(len, ct);
        await s.WriteAsync(data, ct);
        await s.FlushAsync(ct);
    }

    /// <summary>null se a conexão fechar antes do quadro.</summary>
    internal static async Task<byte[]?> ReadFrameAsync(Stream s, CancellationToken ct)
    {
        var len = new byte[4];
        if (!await ReadExactAsync(s, len, ct)) return null;
        int n = BinaryPrimitives.ReadInt32BigEndian(len);
        if (n < 0 || n > MaxFrame) throw new IOException("quadro inválido");
        var data = new byte[n];
        return n == 0 || await ReadExactAsync(s, data, ct) ? data : null;
    }

    static async Task<bool> ReadExactAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        int off = 0;
        while (off < buf.Length)
        {
            int r = await s.ReadAsync(buf.AsMemory(off), ct);
            if (r == 0) return false;
            off += r;
        }
        return true;
    }

    internal static async Task WriteLineAsync(Stream s, string line, CancellationToken ct)
    {
        await s.WriteAsync(Encoding.UTF8.GetBytes(line + "\n"), ct);
        await s.FlushAsync(ct);
    }

    internal static async Task<string?> ReadLineAsync(Stream s, CancellationToken ct)
    {
        var bytes = new List<byte>();
        var one = new byte[1];
        while (bytes.Count < 256)
        {
            if (await s.ReadAsync(one, ct) == 0) return null;
            if (one[0] == (byte)'\n') return Encoding.UTF8.GetString(bytes.ToArray());
            bytes.Add(one[0]);
        }
        return null;
    }
}

public sealed class SyncException(string message) : Exception(message);

public sealed record SyncPeer(IPEndPoint Endpoint, string Name);

/// <summary>Lado "Receber": mostra um PIN e espera o outro aparelho. Ligado só enquanto RunAsync roda.</summary>
public sealed class SyncReceiver
{
    /// <summary>Recebe a biblioteca do outro aparelho (texto), junta com a local e devolve a biblioteca para responder.</summary>
    public required Func<string, Task<string>> Exchange { get; init; }
    public string DeviceName { get; init; } = Environment.MachineName;
    public int TcpPort { get; init; } = SyncProtocol.TcpPort;
    public int UdpPort { get; init; } = SyncProtocol.UdpPort;
    public TimeSpan PinLifetime { get; init; } = SyncProtocol.PinLifetime;
    public Func<string> NewPin { get; init; } = SyncProtocol.NewPin;
    /// <summary>Todas as placas de rede. Os testes usam só 127.0.0.1 (sem aviso do firewall).</summary>
    public IPAddress BindAddress { get; init; } = IPAddress.Any;

    /// <summary>PIN novo e quando ele expira (UTC).</summary>
    public event Action<string, DateTime>? PinChanged;
    public event Action<string>? Status;

    public int BoundTcpPort { get; private set; }
    public int BoundUdpPort { get; private set; }

    sealed class Session(string pin, byte[] salt, byte[] key, CancellationTokenSource cts)
    {
        public readonly string Pin = pin;
        public readonly byte[] Salt = salt, Key = key;
        public readonly CancellationTokenSource Cts = cts;
        public readonly HashSet<string> BadNonces = new();
        int _wrong;
        public int Wrong => _wrong;
        public void AddWrong() { if (Interlocked.Increment(ref _wrong) >= SyncProtocol.MaxWrong) Cts.Cancel(); }
    }

    enum Result { Ok, Wrong, Error }

    /// <summary>Roda até uma troca dar certo (true) ou até <paramref name="ct"/> ser cancelado (false).</summary>
    public async Task<bool> RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var pin = NewPin();
            var salt = RandomNumberGenerator.GetBytes(16);
            var key = await Task.Run(() => SyncProtocol.DeriveKey(pin, salt), ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var session = new Session(pin, salt, key, cts);

            var tcp = new TcpListener(BindAddress, TcpPort);
            UdpClient udp;
            try
            {
                tcp.Start();
                udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(BindAddress, UdpPort));
            }
            catch (SocketException ex)
            {
                tcp.Stop();
                throw new SyncException("Não foi possível abrir a sincronização (porta " + TcpPort + " ou " + UdpPort +
                                        " em uso por outro programa?): " + ex.Message);
            }
            BoundTcpPort = ((IPEndPoint)tcp.LocalEndpoint).Port;
            BoundUdpPort = ((IPEndPoint)udp.Client.LocalEndPoint!).Port;
            cts.CancelAfter(PinLifetime);
            PinChanged?.Invoke(pin, DateTime.UtcNow + PinLifetime);

            var udpTask = UdpLoop(udp, session);
            bool ok;
            try { ok = await TcpLoop(tcp, session, ct); }
            finally
            {
                cts.Cancel();
                tcp.Stop();
                udp.Dispose();
                try { await udpTask; } catch { }
            }
            if (ok) return true;
            if (ct.IsCancellationRequested) break;
            Status?.Invoke(session.Wrong >= SyncProtocol.MaxWrong
                ? "Três tentativas com PIN errado: por segurança, o PIN foi trocado."
                : "O PIN expirou: use o novo.");
        }
        return false;
    }

    async Task UdpLoop(UdpClient udp, Session s)
    {
        while (!s.Cts.IsCancellationRequested)
        {
            UdpReceiveResult r;
            try { r = await udp.ReceiveAsync(s.Cts.Token); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException) { continue; }   // ex.: resposta "porta inacessível" de outra máquina
            if (r.Buffer.Length > 512) continue;
            var parts = Encoding.UTF8.GetString(r.Buffer).Split(' ');
            if (parts.Length != 4 || parts[0] != SyncProtocol.Magic || parts[1] != "QUEM") continue;
            var nonce = SyncProtocol.FromHex(parts[2]);
            var tag = SyncProtocol.FromHex(parts[3]);
            if (nonce is not { Length: 16 } || tag is not { Length: 16 }) continue;
            if (CryptographicOperations.FixedTimeEquals(tag, SyncProtocol.DiscoveryTag(s.Pin, "quem", nonce)))
            {
                var reply = $"{SyncProtocol.Magic} AQUI {BoundTcpPort} {parts[2]} {SyncProtocol.Hex(SyncProtocol.DiscoveryTag(s.Pin, "aqui", nonce))} {DeviceName}";
                try { await udp.SendAsync(Encoding.UTF8.GetBytes(reply), r.RemoteEndPoint, s.Cts.Token); } catch { }
            }
            else if (s.BadNonces.Add(parts[2]))
            {
                // Cada busca com PIN errado conta uma vez (o outro lado repete a mesma busca a cada segundo).
                Status?.Invoke("Alguém tentou com um PIN errado.");
                s.AddWrong();
            }
        }
    }

    async Task<bool> TcpLoop(TcpListener tcp, Session s, CancellationToken ct)
    {
        while (true)
        {
            TcpClient client;
            try { client = await tcp.AcceptTcpClientAsync(s.Cts.Token); }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { return false; }
            using (client)
            {
                var result = await Handle(client, s, ct);
                if (result == Result.Ok) return true;
                if (result == Result.Wrong)
                {
                    Status?.Invoke("Alguém tentou com um PIN errado.");
                    s.AddWrong();
                }
            }
        }
    }

    async Task<Result> Handle(TcpClient client, Session s, CancellationToken ct)
    {
        try
        {
            using var io = CancellationTokenSource.CreateLinkedTokenSource(ct);
            io.CancelAfter(TimeSpan.FromSeconds(60));
            client.NoDelay = true;
            var stream = client.GetStream();
            await SyncProtocol.WriteLineAsync(stream, SyncProtocol.Magic + " " + SyncProtocol.Hex(s.Salt), io.Token);
            var frame = await SyncProtocol.ReadFrameAsync(stream, io.Token);
            if (frame == null) return Result.Error;
            var plain = SyncProtocol.Open(s.Key, SyncProtocol.AadSend, frame);
            if (plain == null)
            {
                await SyncProtocol.WriteFrameAsync(stream, Array.Empty<byte>(), io.Token);   // quadro vazio = PIN errado
                return Result.Wrong;
            }
            Status?.Invoke("Recebendo a biblioteca…");
            var reply = await Exchange(Encoding.UTF8.GetString(plain));
            await SyncProtocol.WriteFrameAsync(stream, SyncProtocol.Seal(s.Key, SyncProtocol.AadReply, Encoding.UTF8.GetBytes(reply)), io.Token);
            return Result.Ok;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Status?.Invoke("A troca falhou: " + ex.Message);
            return Result.Error;
        }
    }
}

/// <summary>Lado "Enviar": acha o aparelho que espera o PIN e faz a troca nos dois sentidos.</summary>
public static class SyncSender
{
    /// <summary>Procura na rede (broadcast por todas as placas) o aparelho que espera este PIN. null se ninguém responder.</summary>
    public static async Task<SyncPeer?> DiscoverAsync(string pin, TimeSpan timeout, CancellationToken ct,
        int udpPort = SyncProtocol.UdpPort, IReadOnlyList<IPEndPoint>? targets = null)
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        var query = Encoding.UTF8.GetBytes($"{SyncProtocol.Magic} QUEM {SyncProtocol.Hex(nonce)} {SyncProtocol.Hex(SyncProtocol.DiscoveryTag(pin, "quem", nonce))}");
        var expected = SyncProtocol.DiscoveryTag(pin, "aqui", nonce);

        var sockets = new List<(UdpClient Udp, List<IPEndPoint> To)>();
        if (targets != null)
            sockets.Add((new UdpClient(new IPEndPoint(targets.All(t => IPAddress.IsLoopback(t.Address)) ? IPAddress.Loopback : IPAddress.Any, 0)), targets.ToList()));
        else
            foreach (var (ip, bcast) in SyncProtocol.LocalNetworks())
            {
                try
                {
                    var u = new UdpClient(new IPEndPoint(ip, 0)) { EnableBroadcast = true };
                    sockets.Add((u, new List<IPEndPoint> { new(bcast, udpPort), new(IPAddress.Broadcast, udpPort) }));
                }
                catch (SocketException) { }
            }
        if (sockets.Count == 0) return null;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        var found = new TaskCompletionSource<SyncPeer>(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task Listen(UdpClient u)
        {
            while (!cts.IsCancellationRequested)
            {
                UdpReceiveResult r;
                try { r = await u.ReceiveAsync(cts.Token); }
                catch (OperationCanceledException) { return; }
                catch (ObjectDisposedException) { return; }
                catch (SocketException) { continue; }
                var parts = Encoding.UTF8.GetString(r.Buffer).Split(' ', 6);
                if (parts.Length < 5 || parts[0] != SyncProtocol.Magic || parts[1] != "AQUI") continue;
                if (!int.TryParse(parts[2], out var port) || parts[3] != SyncProtocol.Hex(nonce)) continue;
                if (SyncProtocol.FromHex(parts[4]) is not { } tag || !CryptographicOperations.FixedTimeEquals(tag, expected)) continue;
                found.TrySetResult(new SyncPeer(new IPEndPoint(r.RemoteEndPoint.Address, port), parts.Length > 5 ? parts[5] : ""));
            }
        }

        var listeners = sockets.Select(s => Listen(s.Udp)).ToList();
        try
        {
            while (!found.Task.IsCompleted && !cts.IsCancellationRequested)
            {
                foreach (var (u, to) in sockets)
                    foreach (var ep in to)
                        try { await u.SendAsync(query, ep, cts.Token); } catch { }
                await Task.WhenAny(found.Task, Task.Delay(1000, cts.Token));
            }
        }
        finally
        {
            cts.Cancel();
            foreach (var (u, _) in sockets) u.Dispose();
            try { await Task.WhenAll(listeners); } catch { }
        }
        ct.ThrowIfCancellationRequested();
        return found.Task.IsCompletedSuccessfully ? found.Task.Result : null;
    }

    /// <summary>Manda a biblioteca local e recebe de volta a biblioteca juntada pelo outro aparelho.</summary>
    public static async Task<string> ExchangeAsync(IPEndPoint ep, string pin, string localJson, CancellationToken ct)
    {
        using var client = new TcpClient(AddressFamily.InterNetwork);
        using (var connect = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connect.CancelAfter(TimeSpan.FromSeconds(8));
            try { await client.ConnectAsync(ep, connect.Token); }
            catch (Exception e) when (e is SocketException || (e is OperationCanceledException && !ct.IsCancellationRequested))
            {
                throw new SyncException($"Não foi possível conectar a {ep}. Confira o endereço e se a tela Receber está aberta no outro aparelho.");
            }
        }
        try
        {
            using var io = CancellationTokenSource.CreateLinkedTokenSource(ct);
            io.CancelAfter(TimeSpan.FromSeconds(90));
            client.NoDelay = true;
            var stream = client.GetStream();
            var header = (await SyncProtocol.ReadLineAsync(stream, io.Token))?.Split(' ');
            if (header is not { Length: 2 } || header[0] != SyncProtocol.Magic || SyncProtocol.FromHex(header[1]) is not { Length: 16 } salt)
                throw new SyncException("Esse endereço não é um Onda esperando a sincronização.");
            var key = await Task.Run(() => SyncProtocol.DeriveKey(pin, salt), io.Token);
            await SyncProtocol.WriteFrameAsync(stream, SyncProtocol.Seal(key, SyncProtocol.AadSend, Encoding.UTF8.GetBytes(localJson)), io.Token);
            var reply = await SyncProtocol.ReadFrameAsync(stream, io.Token)
                        ?? throw new SyncException("O outro aparelho encerrou a conexão antes do fim. Tente de novo.");
            if (reply.Length == 0) throw new SyncException("PIN incorreto.");
            var plain = SyncProtocol.Open(key, SyncProtocol.AadReply, reply)
                        ?? throw new SyncException("A resposta veio corrompida. Tente de novo.");
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception e) when (e is IOException or SocketException || (e is OperationCanceledException && !ct.IsCancellationRequested))
        {
            throw new SyncException("A conexão caiu ou demorou demais. Tente de novo.");
        }
    }
}
