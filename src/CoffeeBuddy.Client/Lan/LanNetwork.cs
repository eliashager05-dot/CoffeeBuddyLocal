using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using CoffeeBuddy.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client.Lan;

/// <summary>„Server-Adresse“ für das lokale Netzwerk ohne eigenen Server (siehe <see cref="LanNetwork"/>).</summary>
public static class LocalNetwork
{
    /// <summary>Steht statt einer Adresse in den Einstellungen.</summary>
    public const string ServerUrl = "lan";

    public static bool Is(string? url) =>
        url is not null && string.Equals(url.Trim().TrimEnd('/'), ServerUrl, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Coffee Buddy im lokalen Netzwerk, ganz ohne Server: einer der Clients ist Gastgeber und startet den Server
/// (<see cref="ServerApp"/>) im eigenen Prozess, alle anderen finden ihn per UDP-Broadcast.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Gastgeber melden sich alle <see cref="AnnounceEvery"/> per Broadcast; wer sucht, fragt zusätzlich mit „WHO“.</item>
/// <item>Findet niemand einen Gastgeber, wird der Client selbst einer.</item>
/// <item>Gibt es (z. B. nach gleichzeitigem Start) zwei Gastgeber, bleibt der ältere; der jüngere hört auf und seine
/// Verbindungen suchen neu (<see cref="BuddyConnection"/> fragt bei jedem Verbindungsversuch <see cref="ResolveAsync"/>).</item>
/// <item>Beendet sich der Gastgeber, meldet er sich mit „BYE“ ab; ein anderer Client übernimmt.</item>
/// <item>„Dieser PC ist Gastgeber“ (<see cref="AppSettings.LanHost"/>): wird sofort Gastgeber und geht allen anderen vor –
/// für Netze, in denen die Firewall nur auf manchen PCs eingehende Verbindungen zulässt.</item>
/// </list>
/// Die Daten des Gastgebers (Profile, Avatare) liegen in <c>&lt;data&gt;/lan-server.db</c>; den eigenen Avatar bringt jeder
/// Client beim Beitreten ohnehin mit (<see cref="RoomConnections"/>).
/// </remarks>
public sealed class LanNetwork : IHostedService, IAsyncDisposable
{
    public const int DiscoveryPort = 47811;
    public const int PreferredServerPort = 47810;

    private const string Prefix = "COFFEEBUDDY-LAN/1";
    private static readonly TimeSpan AnnounceEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HostTimeout = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan AskWait = TimeSpan.FromMilliseconds(1500);

    private readonly string _dataDir;
    private readonly AppSettings? _settings;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _resolve = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly string _id = Guid.NewGuid().ToString("N");
    /// <summary>Andere Gastgeber nach Id.</summary>
    private readonly Dictionary<string, Peer> _hosts = new(StringComparer.Ordinal);
    private UdpClient? _udp;
    private Task _receiveLoop = Task.CompletedTask, _announceLoop = Task.CompletedTask;
    private WebApplication? _server;
    private int _serverPort;
    /// <summary>Seit wann (Unix-ms) dieser Client Gastgeber ist; 0 = ist er nicht.</summary>
    private long _hostingSince;
    private int _disposed;

    public LanNetwork(CommandLine cli, ILogger<LanNetwork> logger, AppSettings? settings = null)
    {
        _dataDir = cli.DataDir;
        _settings = settings;
        _logger = logger;
    }

    /// <summary>„Dieser PC ist Gastgeber“: immer selbst Gastgeber, vor allen anderen.</summary>
    private bool Preferred => _settings?.LanHost == true;

    /// <summary>Dieser Client ist gerade Gastgeber.</summary>
    public bool IsHosting
    {
        get { lock (_lock) return _server is not null; }
    }

    /// <summary>
    /// Adresse des Gastgebers, mit dem man sich verbinden soll (z. B. <c>http://192.168.1.20:47810</c>).
    /// Ist keiner zu finden, wird dieser Client Gastgeber.
    /// </summary>
    public async Task<string> ResolveAsync(CancellationToken ct)
    {
        EnsureListening();
        await _resolve.WaitAsync(ct);
        try
        {
            // Fester Gastgeber: nicht suchen, sondern gleich selbst anbieten (ein älterer fester Gastgeber gewinnt trotzdem).
            if (Preferred) await StartHostingAsync(ct);
            if (Best() is { } known) return known;

            await AskAsync();
            await Task.Delay(AskWait, ct);
            if (Best() is { } answered) return answered;

            // Starten mehrere gleichzeitig, sollen nicht alle Gastgeber werden: zufällig warten, noch mal fragen.
            await Task.Delay(Random.Shared.Next(200, 1500), ct);
            await AskAsync();
            await Task.Delay(TimeSpan.FromMilliseconds(800), ct);
            if (Best() is { } late) return late;

            return await StartHostingAsync(ct);
        }
        finally
        {
            _resolve.Release();
        }
    }

    /// <summary>
    /// Kein Raum dieses Clients ist mehr im lokalen Netzwerk (Wechsel zu einem Server): Gastgeber-Rolle abgeben,
    /// damit ein anderer übernimmt. Gesucht wird erst wieder beim nächsten <see cref="ResolveAsync"/>.
    /// </summary>
    public Task LeaveAsync() => StopHostingAsync("lokales Netzwerk verlassen");

    /// <summary>
    /// „Dieser PC ist Gastgeber“ wurde umgeschaltet. Eingeschaltet und im lokalen Netzwerk unterwegs: sofort Gastgeber werden;
    /// andere Gastgeber sehen die Ankündigung und treten zurück, ihre Verbindungen suchen neu und landen hier.
    /// Ausgeschaltet: man bleibt Gastgeber, bis ein anderer vorgeht oder die App endet (sonst bräche alles ab).
    /// </summary>
    public async Task PreferenceChangedAsync()
    {
        bool listening;
        lock (_lock) listening = _udp is not null;
        if (!listening) return; // nicht im lokalen Netzwerk; beim nächsten ResolveAsync zählt die Einstellung
        await _resolve.WaitAsync();
        try
        {
            if (Preferred) await StartHostingAsync(CancellationToken.None);
        }
        finally
        {
            _resolve.Release();
        }
        await AnnounceAsync();
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await StopHostingAsync("App wird beendet");
        await _stop.CancelAsync();
        lock (_lock)
        {
            _udp?.Dispose();
            _udp = null;
        }
        try { await Task.WhenAll(_receiveLoop, _announceLoop); } catch (Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await StopAsync(CancellationToken.None);
        _stop.Dispose();
        _resolve.Dispose();
    }

    // ---------------------------------------------------------------- Suchen

    /// <summary>Bester bekannter Gastgeber (der älteste, bei Gleichstand die kleinere Id), einschließlich sich selbst.</summary>
    private string? Best()
    {
        lock (_lock)
        {
            Prune();
            var candidates = _hosts.Values.ToList();
            if (_server is not null)
                candidates.Add(new Peer(_id, $"http://127.0.0.1:{_serverPort}", _hostingSince, DateTimeOffset.UtcNow, Preferred));
            return candidates.OrderBy(p => p, Rank.Instance).FirstOrDefault()?.Url;
        }
    }

    private void Prune()
    {
        var cutoff = DateTimeOffset.UtcNow - HostTimeout;
        foreach (var id in _hosts.Where(e => e.Value.LastSeen < cutoff).Select(e => e.Key).ToList())
            _hosts.Remove(id);
    }

    private void EnsureListening()
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_stop.IsCancellationRequested, this);
            if (_udp is not null) return;

            var udp = new UdpClient(AddressFamily.InterNetwork);
            try
            {
                // Mehrere Clients auf einem Rechner (Tests mit --user) teilen sich den Port; Broadcasts bekommen alle.
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.EnableBroadcast = true;
                if (OperatingSystem.IsWindows())
                {
                    // Sonst bricht ReceiveAsync nach einem Senden an einen nicht erreichbaren Port mit „Connection reset“ ab.
                    const int SioUdpConnReset = -1744830452;
                    udp.Client.IOControl(SioUdpConnReset, [0, 0, 0, 0], null);
                }
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            }
            catch (SocketException ex)
            {
                udp.Dispose();
                throw new InvalidOperationException($"Lokales Netzwerk: UDP-Port {DiscoveryPort} ist nicht verfügbar ({ex.Message}).", ex);
            }
            _udp = udp;
            _receiveLoop = Task.Run(() => ReceiveLoopAsync(udp, _stop.Token));
            _announceLoop = Task.Run(() => AnnounceLoopAsync(_stop.Token));
            _logger.LogInformation("Lokales Netzwerk: suche Gastgeber über UDP-Port {Port}", DiscoveryPort);
        }
    }

    private async Task ReceiveLoopAsync(UdpClient udp, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            UdpReceiveResult received;
            try { received = await udp.ReceiveAsync(ct); }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException ex)
            {
                _logger.LogDebug(ex, "Lokales Netzwerk: Empfang fehlgeschlagen");
                continue;
            }
            try { await HandleAsync(Encoding.UTF8.GetString(received.Buffer), received.RemoteEndPoint); }
            catch (Exception ex) { _logger.LogDebug(ex, "Lokales Netzwerk: Nachricht nicht verarbeitet"); }
        }
    }

    private async Task HandleAsync(string text, IPEndPoint from)
    {
        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2 || parts[0] != Prefix) return;

        switch (parts[1])
        {
            case "WHO":
                if (IsHosting) await AnnounceAsync();
                break;

            case "HOST" when parts.Length >= 5
                             && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var port)
                             && port is > 0 and <= 65535
                             && long.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var since):
            {
                var id = parts[3];
                if (id == _id) return;
                var address = from.Address.IsIPv4MappedToIPv6 ? from.Address.MapToIPv4() : from.Address;
                var preferred = parts.Length >= 6 && parts[5] == "1"; // ältere Versionen schicken das Feld nicht
                var peer = new Peer(id, $"http://{address}:{port}", since, DateTimeOffset.UtcNow, preferred);
                bool yield;
                lock (_lock)
                {
                    if (!_hosts.ContainsKey(id))
                        _logger.LogInformation("Lokales Netzwerk: Gastgeber gefunden unter {Url}", peer.Url);
                    _hosts[id] = peer;
                    // Zwei Gastgeber: ein fester geht vor, sonst bleibt der ältere.
                    yield = _server is not null
                            && Rank.Instance.Compare(peer, new Peer(_id, "", _hostingSince, DateTimeOffset.UtcNow, Preferred)) < 0;
                }
                if (yield) _ = StopHostingAsync(preferred ? $"fester Gastgeber unter {peer.Url}" : $"älterer Gastgeber unter {peer.Url}");
                break;
            }

            case "BYE" when parts.Length >= 3:
                lock (_lock)
                {
                    if (_hosts.Remove(parts[2]))
                        _logger.LogInformation("Lokales Netzwerk: Gastgeber hat sich abgemeldet");
                }
                break;
        }
    }

    // ---------------------------------------------------------------- Senden

    private Task AskAsync() => BroadcastAsync($"{Prefix} WHO");

    private Task AnnounceAsync()
    {
        int port;
        long since;
        lock (_lock)
        {
            if (_server is null) return Task.CompletedTask;
            port = _serverPort;
            since = _hostingSince;
        }
        return BroadcastAsync(string.Create(CultureInfo.InvariantCulture, $"{Prefix} HOST {port} {_id} {since} {(Preferred ? 1 : 0)}"));
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(AnnounceEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
                await AnnounceAsync();
        }
        catch (OperationCanceledException) { }
    }

    private async Task BroadcastAsync(string message)
    {
        UdpClient? udp;
        lock (_lock) udp = _udp;
        if (udp is null) return;
        var bytes = Encoding.UTF8.GetBytes(message);
        foreach (var address in BroadcastAddresses())
        {
            try { await udp.SendAsync(bytes, new IPEndPoint(address, DiscoveryPort)); }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                _logger.LogDebug("Lokales Netzwerk: Senden an {Address} fehlgeschlagen: {Message}", address, ex.Message);
            }
        }
    }

    /// <summary>255.255.255.255 und die Broadcast-Adresse jedes aktiven IPv4-Netzes (Windows schickt den allgemeinen
    /// Broadcast sonst nur über eine Netzwerkkarte).</summary>
    private static IEnumerable<IPAddress> BroadcastAddresses()
    {
        var result = new HashSet<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork || unicast.IPv4Mask is null) continue;
                    var ip = unicast.Address.GetAddressBytes();
                    var mask = unicast.IPv4Mask.GetAddressBytes();
                    if (mask.All(b => b == 0)) continue;
                    var broadcast = new byte[4];
                    for (var i = 0; i < 4; i++) broadcast[i] = (byte)(ip[i] | ~mask[i]);
                    result.Add(new IPAddress(broadcast));
                }
            }
        }
        catch (NetworkInformationException) { }
        return result;
    }

    // ---------------------------------------------------------------- Gastgeber

    private async Task<string> StartHostingAsync(CancellationToken ct)
    {
        lock (_lock)
        {
            if (_server is not null) return $"http://127.0.0.1:{_serverPort}";
        }

        // Fester Port, wenn frei; sonst irgendeiner (wird mit angekündigt).
        var server = await TryStartServerAsync(PreferredServerPort, ct) ?? await TryStartServerAsync(0, ct)
                     ?? throw new InvalidOperationException("Lokales Netzwerk: der eingebaute Server ließ sich nicht starten.");
        var address = server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
                      ?? throw new InvalidOperationException("Lokales Netzwerk: Adresse des eingebauten Servers unbekannt.");
        var port = new Uri(address.Replace("[::]", "localhost", StringComparison.Ordinal).Replace("0.0.0.0", "localhost", StringComparison.Ordinal)).Port;

        lock (_lock)
        {
            _server = server;
            _serverPort = port;
            _hostingSince = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        _logger.LogInformation("Lokales Netzwerk: kein Gastgeber gefunden, dieser Rechner ist jetzt Gastgeber (Port {Port})", port);
        await AnnounceAsync();
        return $"http://127.0.0.1:{port}";
    }

    private async Task<WebApplication?> TryStartServerAsync(int port, CancellationToken ct)
    {
        var server = ServerApp.Build(
            new WebApplicationOptions
            {
                Args = [],
                ContentRootPath = _dataDir,
                ApplicationName = typeof(ServerApp).Assembly.GetName().Name,
                EnvironmentName = Environments.Production,
            },
            builder =>
            {
                builder.WebHost.ConfigureKestrel(k => k.ListenAnyIP(port));
                builder.Logging.ClearProviders();
                builder.Logging.AddDebug();
                builder.Configuration["ConnectionStrings:Db"] = $"Data Source={Path.Combine(_dataDir, "lan-server.db")}";
                builder.Configuration["CoffeeBuddy:OpenLobby"] = "true";
            });
        try
        {
            await server.StartAsync(ct);
            return server;
        }
        catch (Exception ex) when (ex is IOException or SocketException)
        {
            _logger.LogInformation("Lokales Netzwerk: Port {Port} nicht frei ({Message})", port, ex.Message);
            await server.DisposeAsync();
            return null;
        }
    }

    private async Task StopHostingAsync(string reason)
    {
        WebApplication? server;
        lock (_lock)
        {
            server = _server;
            _server = null;
            _hostingSince = 0;
        }
        if (server is null) return;

        _logger.LogInformation("Lokales Netzwerk: nicht mehr Gastgeber ({Reason})", reason);
        await BroadcastAsync($"{Prefix} BYE {_id}");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await server.StopAsync(timeout.Token);
        }
        catch (Exception ex) { _logger.LogDebug(ex, "Lokales Netzwerk: Server nicht sauber gestoppt"); }
        await server.DisposeAsync();
    }

    private sealed record Peer(string Id, string Url, long Since, DateTimeOffset LastSeen, bool Preferred);

    /// <summary>Wer Gastgeber bleibt: fester Gastgeber vor allen anderen, dann der ältere, bei Gleichstand die kleinere Id.</summary>
    private sealed class Rank : IComparer<Peer>
    {
        public static readonly Rank Instance = new();

        public int Compare(Peer? a, Peer? b)
        {
            if (a is null || b is null) return a is null ? (b is null ? 0 : 1) : -1;
            if (a.Preferred != b.Preferred) return a.Preferred ? -1 : 1;
            var since = a.Since.CompareTo(b.Since);
            return since != 0 ? since : string.CompareOrdinal(a.Id, b.Id);
        }
    }
}
