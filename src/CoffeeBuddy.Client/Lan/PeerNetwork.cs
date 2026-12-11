using System.Globalization;
using System.Net;
using CoffeeBuddy.Server;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client.Lan;

/// <summary>
/// Coffee Buddy ohne eigenen Server: einer der Clients ist Gastgeber und startet den Server (<see cref="ServerApp"/>) im
/// eigenen Prozess, die anderen finden ihn über einen gemeinsamen Kanal. Den Kanal liefert die Unterklasse:
/// UDP-Broadcast im lokalen Netzwerk (<see cref="LanNetwork"/>) oder ein öffentlicher MQTT-Broker (<see cref="TeamNetwork"/>).
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Gastgeber melden sich alle <see cref="AnnounceEvery"/> im Kanal; wer sucht, fragt zusätzlich mit „WHO“.</item>
/// <item>Findet niemand einen Gastgeber, wird der Client selbst einer.</item>
/// <item>Gibt es (z. B. nach gleichzeitigem Start) zwei Gastgeber, bleibt der mit dem besseren Rang (<see cref="Rank"/>):
/// ein fester Gastgeber vor den anderen, sonst der ältere. Der andere hört auf und seine Verbindungen suchen neu
/// (<see cref="BuddyConnection"/> fragt bei jedem Verbindungsversuch <see cref="ResolveAsync"/>).</item>
/// <item>Beendet sich der Gastgeber, meldet er sich mit „BYE“ ab; ein anderer Client übernimmt.</item>
/// </list>
/// </remarks>
public abstract class PeerNetwork : IHostedService, IAsyncDisposable
{
    private static readonly TimeSpan AnnounceEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan HostTimeout = TimeSpan.FromSeconds(7);
    private static readonly TimeSpan AskWait = TimeSpan.FromMilliseconds(1500);

    private readonly string _dataDir;
    private readonly AppSettings? _settings;
    private readonly SemaphoreSlim _resolve = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    /// <summary>Andere Gastgeber nach Id.</summary>
    private readonly Dictionary<string, Peer> _hosts = new(StringComparer.Ordinal);
    private Task _announceLoop = Task.CompletedTask;
    private bool _announcing;
    private WebApplication? _server;
    private int _serverPort;
    /// <summary>Seit wann (Unix-ms) dieser Client Gastgeber ist; 0 = ist er nicht.</summary>
    private long _hostingSince;
    private int _disposed;

    protected PeerNetwork(string dataDir, ILogger logger, AppSettings? settings)
    {
        _dataDir = dataDir;
        _settings = settings;
        Logger = logger;
    }

    protected ILogger Logger { get; }
    protected Lock SyncRoot { get; } = new();
    /// <summary>Kennung dieses Clients im Kanal.</summary>
    protected string NodeId { get; } = Guid.NewGuid().ToString("N");
    protected CancellationToken Stopping => _stop.Token;

    /// <summary>Name für Log-Meldungen, z. B. „Lokales Netzwerk“.</summary>
    protected abstract string Name { get; }
    /// <summary>Kennung der Nachrichten im Kanal (fremde Nachrichten werden ignoriert).</summary>
    protected abstract string Prefix { get; }
    /// <summary>Port für den eingebauten Server, wenn frei; 0 = irgendeiner.</summary>
    protected virtual int PreferredServerPort => 0;
    /// <summary>Datenbank des eingebauten Servers in <c>&lt;data&gt;</c>.</summary>
    protected abstract string DatabaseFile { get; }
    /// <summary>Immer selbst Gastgeber, vor allen anderen.</summary>
    protected virtual bool Preferred => false;

    /// <summary>Öffnet den Kanal (falls noch nicht offen). Wirft, wenn das nicht geht.</summary>
    protected abstract Task OpenChannelAsync(CancellationToken ct);
    protected abstract bool ChannelOpen { get; }
    protected abstract Task CloseChannelAsync();
    /// <summary>Schickt eine Nachricht an alle im Kanal (auch an sich selbst, das schadet nicht).</summary>
    protected abstract Task SendAsync(string message);
    /// <summary>Adresse, unter der man einen anderen Gastgeber erreicht; null = unbrauchbare Ankündigung.</summary>
    protected abstract string? PeerUrl(string hostId, int port, object? from);
    /// <summary>Lauschadresse des eingebauten Servers.</summary>
    protected abstract void Listen(KestrelServerOptions kestrel, int port);

    /// <summary>Ein anderer Gastgeber ist weg (abgemeldet oder nicht mehr gehört).</summary>
    protected virtual void OnHostGone(string hostId) { }
    /// <summary>Dieser Client ist Gastgeber geworden (Port des eingebauten Servers) bzw. nicht mehr (null).</summary>
    protected virtual void OnHostingChanged(int? serverPort) { }

    /// <summary>Dieser Client ist gerade Gastgeber.</summary>
    public bool IsHosting
    {
        get { lock (SyncRoot) return _server is not null; }
    }

    /// <summary>
    /// Adresse des Gastgebers, mit dem man sich verbinden soll (z. B. <c>http://192.168.1.20:47810</c>).
    /// Ist keiner zu finden, wird dieser Client Gastgeber.
    /// </summary>
    public async Task<string> ResolveAsync(CancellationToken ct)
    {
        ObjectDisposedException.ThrowIf(_stop.IsCancellationRequested, this);
        await _resolve.WaitAsync(ct);
        try
        {
            await EnsureOpenAsync(ct);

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
    /// Kein Raum dieses Clients nutzt den Kanal mehr (z. B. Wechsel zu einem Server): Gastgeber-Rolle abgeben,
    /// damit ein anderer übernimmt. Gesucht wird erst wieder beim nächsten <see cref="ResolveAsync"/>.
    /// </summary>
    public Task LeaveAsync() => StopHostingAsync($"{Name} verlassen");

    /// <summary>
    /// „Fester Gastgeber“ wurde umgeschaltet. Eingeschaltet und der Kanal ist offen: sofort Gastgeber werden;
    /// andere Gastgeber sehen die Ankündigung und treten zurück, ihre Verbindungen suchen neu und landen hier.
    /// Ausgeschaltet: man bleibt Gastgeber, bis ein anderer vorgeht oder die App endet (sonst bräche alles ab).
    /// </summary>
    public async Task PreferenceChangedAsync()
    {
        if (!ChannelOpen) return; // Kanal nicht in Benutzung; beim nächsten ResolveAsync zählt die Einstellung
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
        try { await CloseChannelAsync(); } catch (Exception ex) { Logger.LogDebug(ex, "{Name}: Kanal nicht sauber geschlossen", Name); }
        try { await _announceLoop; } catch (Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        await StopAsync(CancellationToken.None);
        _stop.Dispose();
        _resolve.Dispose();
        GC.SuppressFinalize(this);
    }

    // ---------------------------------------------------------------- Suchen

    private async Task EnsureOpenAsync(CancellationToken ct)
    {
        await OpenChannelAsync(ct);
        lock (SyncRoot)
        {
            if (_announcing) return;
            _announcing = true;
            _announceLoop = Task.Run(() => AnnounceLoopAsync(_stop.Token));
        }
    }

    /// <summary>Bester bekannter Gastgeber (<see cref="Rank"/>), einschließlich sich selbst.</summary>
    private string? Best()
    {
        List<string> gone;
        string? best;
        lock (SyncRoot)
        {
            gone = Prune();
            var candidates = _hosts.Values.ToList();
            if (_server is not null)
                candidates.Add(new Peer(NodeId, $"http://127.0.0.1:{_serverPort}", _hostingSince, DateTimeOffset.UtcNow, Preferred));
            best = candidates.OrderBy(p => p, Rank.Instance).FirstOrDefault()?.Url;
        }
        foreach (var id in gone) OnHostGone(id);
        return best;
    }

    /// <summary>Vergisst Gastgeber, die sich zu lange nicht gemeldet haben (unter <see cref="SyncRoot"/>).</summary>
    private List<string> Prune()
    {
        var cutoff = DateTimeOffset.UtcNow - HostTimeout;
        var gone = _hosts.Where(e => e.Value.LastSeen < cutoff).Select(e => e.Key).ToList();
        foreach (var id in gone) _hosts.Remove(id);
        return gone;
    }

    /// <summary>Verarbeitet eine Nachricht aus dem Kanal; <paramref name="from"/> ist kanalabhängig (z. B. Absender-Adresse).</summary>
    protected async Task HandleAsync(string text, object? from)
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
                             && port is >= 0 and <= 65535
                             && long.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out var since):
            {
                var id = parts[3];
                if (id == NodeId) return;
                if (PeerUrl(id, port, from) is not { } url) return;
                var preferred = parts.Length >= 6 && parts[5] == "1"; // ältere Versionen schicken das Feld nicht
                var peer = new Peer(id, url, since, DateTimeOffset.UtcNow, preferred);
                bool yield;
                lock (SyncRoot)
                {
                    if (!_hosts.ContainsKey(id))
                        Logger.LogInformation("{Name}: Gastgeber gefunden unter {Url}", Name, peer.Url);
                    _hosts[id] = peer;
                    // Zwei Gastgeber: ein fester geht vor, sonst bleibt der ältere.
                    yield = _server is not null
                            && Rank.Instance.Compare(peer, new Peer(NodeId, "", _hostingSince, DateTimeOffset.UtcNow, Preferred)) < 0;
                }
                if (yield) _ = StopHostingAsync(preferred ? $"fester Gastgeber unter {peer.Url}" : $"älterer Gastgeber unter {peer.Url}");
                break;
            }

            case "BYE" when parts.Length >= 3:
                bool removed;
                lock (SyncRoot) removed = _hosts.Remove(parts[2]);
                if (removed)
                {
                    Logger.LogInformation("{Name}: Gastgeber hat sich abgemeldet", Name);
                    OnHostGone(parts[2]);
                }
                break;
        }
    }

    // ---------------------------------------------------------------- Senden

    private Task AskAsync() => SafeSendAsync($"{Prefix} WHO");

    private Task AnnounceAsync()
    {
        int port;
        long since;
        lock (SyncRoot)
        {
            if (_server is null) return Task.CompletedTask;
            port = _serverPort;
            since = _hostingSince;
        }
        return SafeSendAsync(string.Create(CultureInfo.InvariantCulture, $"{Prefix} HOST {port} {NodeId} {since} {(Preferred ? 1 : 0)}"));
    }

    private async Task AnnounceLoopAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(AnnounceEvery);
        try
        {
            while (await timer.WaitForNextTickAsync(ct))
            {
                await AnnounceAsync();
                List<string> gone;
                lock (SyncRoot) gone = Prune();
                foreach (var id in gone) OnHostGone(id);
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task SafeSendAsync(string message)
    {
        if (!ChannelOpen) return;
        try { await SendAsync(message); }
        catch (Exception ex) { Logger.LogDebug("{Name}: Senden fehlgeschlagen: {Message}", Name, ex.Message); }
    }

    // ---------------------------------------------------------------- Gastgeber

    private async Task<string> StartHostingAsync(CancellationToken ct)
    {
        lock (SyncRoot)
        {
            if (_server is not null) return $"http://127.0.0.1:{_serverPort}";
        }

        // Fester Port, wenn frei; sonst irgendeiner (wird mit angekündigt).
        var server = (PreferredServerPort != 0 ? await TryStartServerAsync(PreferredServerPort, ct) : null)
                     ?? await TryStartServerAsync(0, ct)
                     ?? throw new InvalidOperationException($"{Name}: der eingebaute Server ließ sich nicht starten.");
        var address = server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.FirstOrDefault()
                      ?? throw new InvalidOperationException($"{Name}: Adresse des eingebauten Servers unbekannt.");
        var port = new Uri(address.Replace("[::]", "localhost", StringComparison.Ordinal).Replace("0.0.0.0", "localhost", StringComparison.Ordinal)).Port;

        lock (SyncRoot)
        {
            _server = server;
            _serverPort = port;
            _hostingSince = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }
        OnHostingChanged(port);
        Logger.LogInformation("{Name}: kein Gastgeber gefunden, dieser Rechner ist jetzt Gastgeber (Port {Port})", Name, port);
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
                builder.WebHost.ConfigureKestrel(k => Listen(k, port));
                builder.Logging.ClearProviders();
                builder.Logging.AddDebug();
                builder.Configuration["ConnectionStrings:Db"] = $"Data Source={Path.Combine(_dataDir, DatabaseFile)}";
                builder.Configuration["CoffeeBuddy:OpenLobby"] = "true";
                // „Wer hostet?“: die anderen sehen, wessen PC gerade Gastgeber ist
                if (!string.IsNullOrWhiteSpace(_settings?.DisplayName)) builder.Configuration["CoffeeBuddy:HostName"] = _settings.DisplayName;
                // GIF-Suche: der Gastgeber sucht für alle bei Giphy (wie ein normaler Server mit CB_GIPHY_API_KEY).
                if (GiphyKey.Resolve(_settings) is { } giphy) builder.Configuration["CoffeeBuddy:GiphyApiKey"] = giphy;
            });
        try
        {
            await server.StartAsync(ct);
            return server;
        }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException)
        {
            Logger.LogInformation("{Name}: Port {Port} nicht frei ({Message})", Name, port, ex.Message);
            await server.DisposeAsync();
            return null;
        }
    }

    private async Task StopHostingAsync(string reason)
    {
        WebApplication? server;
        lock (SyncRoot)
        {
            server = _server;
            _server = null;
            _hostingSince = 0;
        }
        if (server is null) return;

        Logger.LogInformation("{Name}: nicht mehr Gastgeber ({Reason})", Name, reason);
        OnHostingChanged(null);
        await SafeSendAsync($"{Prefix} BYE {NodeId}");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await server.StopAsync(timeout.Token);
        }
        catch (Exception ex) { Logger.LogDebug(ex, "{Name}: Server nicht sauber gestoppt", Name); }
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
