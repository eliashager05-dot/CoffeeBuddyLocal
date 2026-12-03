using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Server.Kestrel.Core;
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
/// Coffee Buddy im lokalen Netzwerk, ganz ohne Server (<see cref="PeerNetwork"/>): Gastgeber und Suchende finden sich per
/// UDP-Broadcast, verbunden wird direkt zum Gastgeber. Dessen Firewall muss eingehende Verbindungen zulassen.
/// </summary>
/// <remarks>
/// „Dieser PC ist Gastgeber“ (<see cref="AppSettings.LanHost"/>): wird sofort Gastgeber und geht allen anderen vor –
/// für Netze, in denen die Firewall nur auf manchen PCs eingehende Verbindungen zulässt.
/// Die Daten des Gastgebers (Profile, Avatare) liegen in <c>&lt;data&gt;/lan-server.db</c>; den eigenen Avatar bringt jeder
/// Client beim Beitreten ohnehin mit (<see cref="RoomConnections"/>).
/// </remarks>
public sealed class LanNetwork : PeerNetwork
{
    public const int DiscoveryPort = 47811;
    public const int ServerPort = 47810;

    private readonly AppSettings? _settings;
    private UdpClient? _udp;
    private Task _receiveLoop = Task.CompletedTask;

    public LanNetwork(CommandLine cli, ILogger<LanNetwork> logger, AppSettings? settings = null)
        : base(cli.DataDir, logger, settings)
    {
        _settings = settings;
    }

    protected override string Name => "Lokales Netzwerk";
    protected override string Prefix => "COFFEEBUDDY-LAN/1";
    protected override int PreferredServerPort => ServerPort;
    protected override string DatabaseFile => "lan-server.db";
    protected override bool Preferred => _settings?.LanHost == true;

    protected override bool ChannelOpen
    {
        get { lock (SyncRoot) return _udp is not null; }
    }

    protected override Task OpenChannelAsync(CancellationToken ct)
    {
        lock (SyncRoot)
        {
            if (_udp is not null) return Task.CompletedTask;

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
            _receiveLoop = Task.Run(() => ReceiveLoopAsync(udp, Stopping));
            Logger.LogInformation("Lokales Netzwerk: suche Gastgeber über UDP-Port {Port}", DiscoveryPort);
        }
        return Task.CompletedTask;
    }

    protected override async Task CloseChannelAsync()
    {
        lock (SyncRoot)
        {
            _udp?.Dispose();
            _udp = null;
        }
        try { await _receiveLoop; } catch (Exception) { }
    }

    protected override string? PeerUrl(string hostId, int port, object? from)
    {
        if (port == 0 || from is not IPEndPoint endPoint) return null;
        var address = endPoint.Address.IsIPv4MappedToIPv6 ? endPoint.Address.MapToIPv4() : endPoint.Address;
        return $"http://{address}:{port}";
    }

    protected override void Listen(KestrelServerOptions kestrel, int port) => kestrel.ListenAnyIP(port);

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
                Logger.LogDebug(ex, "Lokales Netzwerk: Empfang fehlgeschlagen");
                continue;
            }
            try { await HandleAsync(Encoding.UTF8.GetString(received.Buffer), received.RemoteEndPoint); }
            catch (Exception ex) { Logger.LogDebug(ex, "Lokales Netzwerk: Nachricht nicht verarbeitet"); }
        }
    }

    protected override async Task SendAsync(string message)
    {
        UdpClient? udp;
        lock (SyncRoot) udp = _udp;
        if (udp is null) return;
        var bytes = Encoding.UTF8.GetBytes(message);
        foreach (var address in BroadcastAddresses())
        {
            try { await udp.SendAsync(bytes, new IPEndPoint(address, DiscoveryPort)); }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
                Logger.LogDebug("Lokales Netzwerk: Senden an {Address} fehlgeschlagen: {Message}", address, ex.Message);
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
}
