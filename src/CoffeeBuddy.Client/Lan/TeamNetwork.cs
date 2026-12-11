using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MQTTnet;
using MQTTnet.Protocol;

namespace CoffeeBuddy.Client.Lan;

/// <summary>
/// Team-Code: statt einer Server-Adresse steht <c>team:XXXX-XXXX-XXXX</c> in den Einstellungen (siehe <see cref="TeamNetwork"/>).
/// </summary>
public static class TeamCode
{
    public const string Scheme = "team:";
    /// <summary>Ohne leicht verwechselbare Zeichen (0/O, 1/I).</summary>
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    private const int Length = 12;

    public static bool Is(string? url) => url is not null && url.Trim().StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    /// <summary>Neuer zufälliger Code, z. B. <c>K7QM-2XRT-9HWD</c> (60 Bit).</summary>
    public static string Generate()
    {
        var chars = new char[Length];
        for (var i = 0; i < Length; i++) chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return Format(new string(chars));
    }

    /// <summary>Code in Normalform (<c>XXXX-XXXX-XXXX</c>); null, wenn er nicht gültig ist. Groß/klein, Leerzeichen und Bindestriche egal.</summary>
    public static string? Normalize(string? code)
    {
        if (code is null) return null;
        if (Is(code)) code = code.Trim()[Scheme.Length..];
        var raw = new string(code.Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant).ToArray());
        return raw.Length == Length && raw.All(c => Alphabet.Contains(c)) ? Format(raw) : null;
    }

    /// <summary>„Server-Adresse“ zum Code.</summary>
    public static string Url(string code) =>
        Scheme + (Normalize(code) ?? throw new ArgumentException("Ungültiger Team-Code.", nameof(code)));

    /// <summary>Code aus der „Server-Adresse“; null, wenn es keine Team-Adresse ist.</summary>
    public static string? CodeOf(string? url) => Is(url) ? Normalize(url) : null;

    private static string Format(string raw) => $"{raw[..4]}-{raw[4..8]}-{raw[8..]}";
}

/// <summary>
/// Coffee Buddy ohne eigenen Server und ohne Firewall-Freigabe, wie das Online-Spiel von Sensensturm: alle verbinden sich
/// <b>ausgehend</b> mit einem öffentlichen MQTT-Broker (TCP-Port 1883). Darüber finden sie sich (<see cref="PeerNetwork"/>),
/// und darüber laufen auch die Verbindungen zum Gastgeber (Tunnel), sodass kein PC eingehende Verbindungen annehmen muss.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Kanal und Schlüssel werden aus dem Team-Code abgeleitet (PBKDF2). Alles im Broker ist mit AES-GCM verschlüsselt:
/// Wer den Code nicht kennt, sieht nur zufällige Bytes und kann nichts einschleusen.</item>
/// <item>Der Gastgeber startet den Server nur auf 127.0.0.1. Jeder andere Client öffnet je Gastgeber einen lokalen Port
/// (127.0.0.1) und reicht jede Verbindung dorthin als Datenpakete über den Broker an den Gastgeber weiter. Für
/// <see cref="BuddyConnection"/> sieht das aus wie ein normaler Server.</item>
/// <item>Die öffentlichen Broker sind kostenlos und ohne Garantie; es wird der erste erreichbare aus <see cref="PublicBrokers"/>
/// genommen (gleiche Reihenfolge bei allen, damit alle beim selben landen).</item>
/// </list>
/// </remarks>
public sealed class TeamNetwork : PeerNetwork
{
    public static readonly IReadOnlyList<DnsEndPoint> PublicBrokers =
        [new("broker.hivemq.com", 1883), new("broker.emqx.io", 1883), new("test.mosquitto.org", 1883)];

    /// <summary>Größte Nutzlast eines Datenpakets (öffentliche Broker begrenzen die Nachrichtengröße).</summary>
    private const int ChunkSize = 16 * 1024;
    private const int NonceSize = 12, TagSize = 16;
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(8);

    private readonly IReadOnlyList<DnsEndPoint> _brokers;
    private readonly string _base;
    private readonly byte[] _key;
    private readonly string _dbFile;
    private readonly SemaphoreSlim _open = new(1, 1);
    private IMqttClient? _mqtt;

    /// <summary>Client: lokaler Port je entferntem Gastgeber.</summary>
    private readonly Dictionary<string, TcpListener> _listeners = new(StringComparer.Ordinal);
    /// <summary>Client: offene Verbindungen zu entfernten Gastgebern, nach eigener Stream-Nummer.</summary>
    private readonly ConcurrentDictionary<int, Tunnel> _outgoing = new();
    /// <summary>Gastgeber: offene Verbindungen von Clients, nach (Client, Stream-Nummer).</summary>
    private readonly ConcurrentDictionary<(string Node, int Stream), Tunnel> _incoming = new();
    private int _nextStream;
    /// <summary>Port des eigenen eingebauten Servers, solange man Gastgeber ist.</summary>
    private volatile int _serverPort;

    public TeamNetwork(string dataDir, string code, ILogger logger, IReadOnlyList<DnsEndPoint>? brokers = null, AppSettings? settings = null)
        : base(dataDir, logger, settings)
    {
        Code = TeamCode.Normalize(code) ?? throw new ArgumentException("Ungültiger Team-Code.", nameof(code));
        _brokers = brokers ?? PublicBrokers;
        var (topic, key) = Derive(Code);
        _base = $"coffeebuddy/v1/{topic}";
        _key = key;
        _dbFile = $"team-{topic[..12]}.db";
    }

    public string Code { get; }

    /// <summary>Broker, mit dem man gerade verbunden ist (für Log und Anzeige).</summary>
    public string? Broker { get; private set; }

    protected override string Name => "Team-Code";
    protected override string Prefix => "COFFEEBUDDY-TEAM/1";
    protected override string DatabaseFile => _dbFile;

    protected override bool ChannelOpen => _mqtt?.IsConnected == true;

    private string DiscoveryTopic => _base + "/d";
    private string InboxOf(string node) => $"{_base}/n/{node}";

    /// <summary>Kanal-Kennung (öffentlich sichtbar) und Schlüssel aus dem Code; absichtlich langsam gegen Durchprobieren.</summary>
    internal static (string Topic, byte[] Key) Derive(string code)
    {
        var bytes = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(code), Encoding.UTF8.GetBytes("CoffeeBuddy/Team/v1"),
            200_000, HashAlgorithmName.SHA256, 48);
        return (Convert.ToHexStringLower(bytes.AsSpan(0, 16)), bytes[16..]);
    }

    // ---------------------------------------------------------------- Kanal (MQTT)

    protected override async Task OpenChannelAsync(CancellationToken ct)
    {
        if (ChannelOpen) return;
        await _open.WaitAsync(ct);
        try
        {
            if (ChannelOpen) return;
            Exception? last = null;
            foreach (var broker in _brokers)
            {
                var client = new MqttClientFactory().CreateMqttClient();
                var options = new MqttClientOptionsBuilder()
                    .WithTcpServer(broker.Host, broker.Port)
                    .WithClientId("cb-" + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(10)))
                    .WithCleanSession()
                    .WithKeepAlivePeriod(TimeSpan.FromSeconds(30))
                    .WithTimeout(ConnectTimeout)
                    .WithProtocolVersion(MQTTnet.Formatter.MqttProtocolVersion.V311)
                    .Build();
                client.ApplicationMessageReceivedAsync += OnMessageAsync;
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    timeout.CancelAfter(ConnectTimeout);
                    await client.ConnectAsync(options, timeout.Token);
                    await client.SubscribeAsync(new MqttClientSubscribeOptionsBuilder()
                        .WithTopicFilter(DiscoveryTopic, MqttQualityOfServiceLevel.AtMostOnce)
                        .WithTopicFilter(InboxOf(NodeId), MqttQualityOfServiceLevel.AtLeastOnce)
                        .Build(), timeout.Token);
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    last = ex;
                    Logger.LogInformation("Team-Code: Vermittlungsserver {Broker} nicht erreichbar ({Message})", broker.Host, ex.Message);
                    client.Dispose();
                    continue;
                }
                client.DisconnectedAsync += _ => OnDisconnectedAsync(client);
                _mqtt = client;
                Broker = broker.Host;
                Logger.LogInformation("Team-Code: verbunden mit Vermittlungsserver {Broker}", broker.Host);
                return;
            }
            throw new InvalidOperationException(
                "Team-Code: kein Vermittlungsserver erreichbar (ausgehender TCP-Port 1883 muss erlaubt sein).", last);
        }
        finally
        {
            _open.Release();
        }
    }

    protected override async Task CloseChannelAsync()
    {
        var client = Interlocked.Exchange(ref _mqtt, null);
        CloseAllTunnels();
        if (client is null) return;
        try { if (client.IsConnected) await client.DisconnectAsync(); } catch (Exception) { }
        client.Dispose();
    }

    private async Task OnDisconnectedAsync(IMqttClient client)
    {
        if (Interlocked.CompareExchange(ref _mqtt, null, client) != client) return; // schon ersetzt bzw. geschlossen
        if (Stopping.IsCancellationRequested) return;
        Logger.LogWarning("Team-Code: Verbindung zum Vermittlungsserver verloren");
        CloseAllTunnels();
        client.Dispose();
        // Ohne Kanal erreicht den Gastgeber niemand mehr: abgeben, damit auch die eigene Verbindung neu sucht
        // (und dabei den Kanal wieder öffnet). Ein anderer übernimmt inzwischen.
        await LeaveAsync();
    }

    protected override Task SendAsync(string message) =>
        PublishAsync(DiscoveryTopic, Encoding.UTF8.GetBytes(message), MqttQualityOfServiceLevel.AtMostOnce);

    private async Task PublishAsync(string topic, byte[] plain, MqttQualityOfServiceLevel qos)
    {
        var client = _mqtt ?? throw new InvalidOperationException("Team-Code: nicht mit dem Vermittlungsserver verbunden.");
        var message = new MqttApplicationMessageBuilder()
            .WithTopic(topic)
            .WithPayload(Seal(topic, plain))
            .WithQualityOfServiceLevel(qos)
            .Build();
        await client.PublishAsync(message, Stopping);
    }

    private async Task OnMessageAsync(MqttApplicationMessageReceivedEventArgs e)
    {
        var topic = e.ApplicationMessage.Topic;
        if (Open(topic, e.ApplicationMessage.Payload.ToArray()) is not { } plain) return; // fremd oder manipuliert
        try
        {
            if (topic == DiscoveryTopic) await HandleAsync(Encoding.UTF8.GetString(plain), from: null);
            else if (topic == InboxOf(NodeId)) await HandleFrameAsync(plain);
        }
        catch (Exception ex) { Logger.LogDebug(ex, "Team-Code: Nachricht nicht verarbeitet"); }
    }

    /// <summary>Verschlüsselt: Nonce | Tag | Chiffretext; der Kanal ist als Zusatzdaten mit drin (keine Umleitung in andere Kanäle).</summary>
    private byte[] Seal(string topic, byte[] plain)
    {
        var result = new byte[NonceSize + TagSize + plain.Length];
        var nonce = result.AsSpan(0, NonceSize);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plain, result.AsSpan(NonceSize + TagSize), result.AsSpan(NonceSize, TagSize), Encoding.UTF8.GetBytes(topic));
        return result;
    }

    private byte[]? Open(string topic, byte[] sealedBytes)
    {
        if (sealedBytes.Length < NonceSize + TagSize) return null;
        var plain = new byte[sealedBytes.Length - NonceSize - TagSize];
        try
        {
            using var aes = new AesGcm(_key, TagSize);
            aes.Decrypt(sealedBytes.AsSpan(0, NonceSize), sealedBytes.AsSpan(NonceSize + TagSize), sealedBytes.AsSpan(NonceSize, TagSize),
                plain, Encoding.UTF8.GetBytes(topic));
            return plain;
        }
        catch (AuthenticationTagMismatchException) { return null; }
    }

    // ---------------------------------------------------------------- Gastgeber finden

    /// <summary>Andere Gastgeber erreicht man über einen lokalen Port, der durch den Broker tunnelt.</summary>
    protected override string? PeerUrl(string hostId, int port, object? from) =>
        $"http://127.0.0.1:{ListenerFor(hostId)}";

    /// <summary>Nur lokal erreichbar: von außen kommt man ausschließlich über den Tunnel herein (keine Firewall-Abfrage).</summary>
    protected override void Listen(KestrelServerOptions kestrel, int port) => kestrel.Listen(IPAddress.Loopback, port);

    protected override void OnHostingChanged(int? serverPort)
    {
        _serverPort = serverPort ?? 0;
        if (serverPort is null)
            foreach (var key in _incoming.Keys) CloseTunnel(_incoming, key, notify: true);
    }

    protected override void OnHostGone(string hostId)
    {
        TcpListener? listener;
        lock (SyncRoot)
        {
            if (_listeners.Remove(hostId, out listener)) { }
        }
        listener?.Stop();
        foreach (var (id, tunnel) in _outgoing)
            if (tunnel.Peer == hostId) CloseTunnel(_outgoing, id, notify: false);
    }

    // ---------------------------------------------------------------- Tunnel

    private enum FrameType : byte { Open = 1, ToHost = 2, CloseToHost = 3, ToClient = 4, CloseToClient = 5 }

    /// <summary>Paket: Typ | Länge der Absender-Id | Absender-Id | Stream | laufende Nummer | Daten.</summary>
    private static byte[] Frame(FrameType type, string sender, int stream, int seq, ReadOnlySpan<byte> data)
    {
        var id = Encoding.ASCII.GetBytes(sender);
        var frame = new byte[2 + id.Length + 8 + data.Length];
        frame[0] = (byte)type;
        frame[1] = (byte)id.Length;
        id.CopyTo(frame, 2);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(2 + id.Length), stream);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(6 + id.Length), seq);
        data.CopyTo(frame.AsSpan(10 + id.Length));
        return frame;
    }

    private async Task HandleFrameAsync(byte[] frame)
    {
        if (frame.Length < 10) return;
        var type = (FrameType)frame[0];
        int idLength = frame[1];
        if (frame.Length < 10 + idLength) return;
        var sender = Encoding.ASCII.GetString(frame, 2, idLength);
        var stream = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(2 + idLength));
        var seq = BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(6 + idLength));
        var data = frame.AsMemory(10 + idLength);

        switch (type)
        {
            case FrameType.Open:
                await AcceptTunnelAsync(sender, stream);
                break;
            case FrameType.ToHost:
                if (_incoming.TryGetValue((sender, stream), out var hostSide)) await DeliverAsync(_incoming, (sender, stream), hostSide, seq, data);
                break;
            case FrameType.CloseToHost:
                CloseTunnel(_incoming, (sender, stream), notify: false);
                break;
            case FrameType.ToClient:
                if (_outgoing.TryGetValue(stream, out var clientSide) && clientSide.Peer == sender)
                    await DeliverAsync(_outgoing, stream, clientSide, seq, data);
                break;
            case FrameType.CloseToClient:
                if (_outgoing.TryGetValue(stream, out var closed) && closed.Peer == sender) CloseTunnel(_outgoing, stream, notify: false);
                break;
        }
    }

    /// <summary>Daten in der richtigen Reihenfolge weiterreichen; Doppelte (QoS 1) verwerfen, bei einer Lücke abbrechen.</summary>
    private async Task DeliverAsync<TKey>(ConcurrentDictionary<TKey, Tunnel> tunnels, TKey key, Tunnel tunnel, int seq, ReadOnlyMemory<byte> data)
        where TKey : notnull
    {
        if (seq < tunnel.Received) return;
        if (seq > tunnel.Received)
        {
            Logger.LogDebug("Team-Code: Paket fehlt in Verbindung {Stream}, wird neu aufgebaut", key);
            CloseTunnel(tunnels, key, notify: true);
            return;
        }
        tunnel.Received++;
        try { await tunnel.Socket.GetStream().WriteAsync(data, Stopping); }
        catch (Exception) { CloseTunnel(tunnels, key, notify: true); }
    }

    /// <summary>Client: lokaler Port, der Verbindungen zu <paramref name="hostId"/> durch den Broker tunnelt.</summary>
    private int ListenerFor(string hostId)
    {
        lock (SyncRoot)
        {
            if (_listeners.TryGetValue(hostId, out var existing)) return ((IPEndPoint)existing.LocalEndpoint).Port;
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            _listeners[hostId] = listener;
            _ = Task.Run(() => AcceptLoopAsync(hostId, listener));
            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    private async Task AcceptLoopAsync(string hostId, TcpListener listener)
    {
        while (!Stopping.IsCancellationRequested)
        {
            TcpClient socket;
            try { socket = await listener.AcceptTcpClientAsync(Stopping); }
            catch (Exception) { return; } // gestoppt
            var stream = Interlocked.Increment(ref _nextStream);
            var tunnel = new Tunnel(hostId, socket);
            _outgoing[stream] = tunnel;
            try
            {
                await PublishAsync(InboxOf(hostId), Frame(FrameType.Open, NodeId, stream, 0, default), MqttQualityOfServiceLevel.AtLeastOnce);
            }
            catch (Exception ex)
            {
                Logger.LogDebug("Team-Code: Verbindung zum Gastgeber nicht geöffnet: {Message}", ex.Message);
                CloseTunnel(_outgoing, stream, notify: false);
                continue;
            }
            tunnel.Pump = Task.Run(() => PumpAsync(_outgoing, stream, tunnel, hostId, FrameType.ToHost, FrameType.CloseToHost));
        }
    }

    /// <summary>Gastgeber: ein Client öffnet eine Verbindung – lokal mit dem eigenen Server verbinden.</summary>
    /// <remarks>Läuft im Empfangs-Handler: nichts mit QoS 1 abwarten (die Bestätigung käme erst nach dem Handler).</remarks>
    private async Task AcceptTunnelAsync(string client, int stream)
    {
        if (_incoming.ContainsKey((client, stream))) return; // doppelt zugestellt
        var port = _serverPort;
        if (port == 0)
        {
            _ = TryPublishAsync(InboxOf(client), Frame(FrameType.CloseToClient, NodeId, stream, 0, default));
            return;
        }
        var socket = new TcpClient(AddressFamily.InterNetwork);
        try { await socket.ConnectAsync(IPAddress.Loopback, port, Stopping); }
        catch (Exception)
        {
            socket.Dispose();
            _ = TryPublishAsync(InboxOf(client), Frame(FrameType.CloseToClient, NodeId, stream, 0, default));
            return;
        }
        var tunnel = new Tunnel(client, socket);
        _incoming[(client, stream)] = tunnel;
        tunnel.Pump = Task.Run(() => PumpAsync(_incoming, (client, stream), tunnel, client, FrameType.ToClient, FrameType.CloseToClient));
    }

    /// <summary>Liest vom lokalen Socket und schickt es als nummerierte Pakete an die Gegenseite.</summary>
    private async Task PumpAsync<TKey>(ConcurrentDictionary<TKey, Tunnel> tunnels, TKey key, Tunnel tunnel, string peer,
        FrameType data, FrameType close) where TKey : notnull
    {
        var stream = key switch { int s => s, ValueTuple<string, int> t => t.Item2, _ => 0 };
        var buffer = ArrayPool<byte>.Shared.Rent(ChunkSize);
        try
        {
            var net = tunnel.Socket.GetStream();
            while (!tunnel.Closed.IsCancellationRequested)
            {
                int read;
                try { read = await net.ReadAsync(buffer.AsMemory(0, ChunkSize), tunnel.Closed.Token); }
                catch (Exception) { break; }
                if (read == 0) break;
                await PublishAsync(InboxOf(peer), Frame(data, NodeId, stream, tunnel.Sent++, buffer.AsSpan(0, read)),
                    MqttQualityOfServiceLevel.AtLeastOnce);
            }
        }
        catch (Exception ex) { Logger.LogDebug("Team-Code: Weiterleiten abgebrochen: {Message}", ex.Message); }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
        if (tunnels.TryRemove(key, out _))
        {
            tunnel.Dispose();
            await TryPublishAsync(InboxOf(peer), Frame(close, NodeId, stream, 0, default));
        }
    }

    private void CloseTunnel<TKey>(ConcurrentDictionary<TKey, Tunnel> tunnels, TKey key, bool notify) where TKey : notnull
    {
        if (!tunnels.TryRemove(key, out var tunnel)) return;
        tunnel.Dispose();
        if (!notify) return;
        var (peer, stream, type) = key switch
        {
            int s => (tunnel.Peer, s, FrameType.CloseToHost),
            ValueTuple<string, int> t => (t.Item1, t.Item2, FrameType.CloseToClient),
            _ => (tunnel.Peer, 0, FrameType.CloseToHost),
        };
        _ = TryPublishAsync(InboxOf(peer), Frame(type, NodeId, stream, 0, default));
    }

    private void CloseAllTunnels()
    {
        foreach (var key in _outgoing.Keys) CloseTunnel(_outgoing, key, notify: false);
        foreach (var key in _incoming.Keys) CloseTunnel(_incoming, key, notify: false);
        List<TcpListener> listeners;
        lock (SyncRoot)
        {
            listeners = [.. _listeners.Values];
            _listeners.Clear();
        }
        foreach (var listener in listeners) listener.Stop();
    }

    private async Task TryPublishAsync(string topic, byte[] plain)
    {
        try { await PublishAsync(topic, plain, MqttQualityOfServiceLevel.AtLeastOnce); }
        catch (Exception) { }
    }

    /// <summary>Eine getunnelte Verbindung: der lokale Socket und die Zähler je Richtung.</summary>
    private sealed class Tunnel(string peer, TcpClient socket) : IDisposable
    {
        public string Peer { get; } = peer;
        public TcpClient Socket { get; } = socket;
        public CancellationTokenSource Closed { get; } = new();
        public Task Pump { get; set; } = Task.CompletedTask;
        public int Sent { get; set; }
        public int Received { get; set; }

        public void Dispose()
        {
            try { Closed.Cancel(); } catch (ObjectDisposedException) { }
            Socket.Dispose();
        }
    }
}

/// <summary>Die <see cref="TeamNetwork"/>s der aktiven Team-Räume (meist einer), angelegt bei Bedarf.</summary>
public sealed class TeamNetworks(CommandLine cli, ILoggerFactory loggers, IReadOnlyList<DnsEndPoint>? brokers = null,
    AppSettings? settings = null)
    : IHostedService, IAsyncDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, TeamNetwork> _networks = new(StringComparer.Ordinal);

    public TeamNetwork Get(string code)
    {
        var normalized = TeamCode.Normalize(code) ?? throw new ArgumentException("Ungültiger Team-Code.", nameof(code));
        lock (_lock)
        {
            if (!_networks.TryGetValue(normalized, out var network))
                _networks[normalized] = network = new TeamNetwork(cli.DataDir, normalized, loggers.CreateLogger<TeamNetwork>(), brokers, settings);
            return network;
        }
    }

    /// <summary>Dieser PC ist für den Team-Code gerade Gastgeber (legt nichts an).</summary>
    public bool IsHosting(string code)
    {
        lock (_lock) return TeamCode.Normalize(code) is { } normalized && _networks.TryGetValue(normalized, out var network) && network.IsHosting;
    }

    /// <summary>Den Team-Raum verlassen: Gastgeber-Rolle abgeben, Verbindung zum Broker schließen.</summary>
    public async Task ReleaseAsync(string code)
    {
        TeamNetwork? network;
        lock (_lock)
        {
            if (TeamCode.Normalize(code) is not { } normalized || !_networks.Remove(normalized, out network)) return;
        }
        await network.DisposeAsync();
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        List<TeamNetwork> all;
        lock (_lock)
        {
            all = [.. _networks.Values];
            _networks.Clear();
        }
        await Task.WhenAll(all.Select(n => n.DisposeAsync().AsTask()));
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);
}
