using System.Runtime.ExceptionServices;
using CoffeeBuddy.Client.Lan;
using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client;

/// <summary>
/// In mehreren Räumen gleichzeitig: je aktivem Raum (<see cref="AppSettings.ActiveRooms"/>) eine <see cref="BuddyConnection"/>,
/// nach außen eine einzige <see cref="IBuddyConnection"/>. Der Server bleibt dabei unverändert (eine Verbindung = ein Raum),
/// Räume dürfen auf verschiedenen Servern liegen.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Buddies: Vereinigung aller Räume; wer in mehreren Räumen ist, erscheint einmal (online gewinnt).</item>
/// <item>Anfragen und Nachrichten: jeder Empfänger bekommt sie genau einmal, über den ersten Raum, in dem er online ist.
/// Verteilt sich eine Anfrage auf mehrere Räume, gibt es je Raum eine Server-Id; nach außen zählt nur die erste
/// (die übrigen werden auf sie umgeschrieben).</item>
/// <item>Antworten auf eingehende Anfragen gehen in den Raum zurück, aus dem die Anfrage kam.</item>
/// <item>Status, Avatar, Anzeigename und Stummschalten gelten in allen Räumen.</item>
/// </list>
/// </remarks>
public sealed class RoomConnections : IBuddyConnection, IHostedService, IAsyncDisposable
{
    private static readonly TimeSpan KeepRouting = TimeSpan.FromHours(2);
    private static readonly TimeSpan KeepSeenMessages = TimeSpan.FromMinutes(10);

    private readonly AppSettings _settings;
    private readonly CommandLine _cli;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _logger;
    private readonly Action<HttpConnectionOptions>? _configureHttp;
    /// <summary>Für Räume im lokalen Netzwerk (<see cref="LocalNetwork"/>); null = gibt es nicht (Tests).</summary>
    private readonly LanNetwork? _lan;
    /// <summary>Für Räume mit Team-Code (<see cref="TeamCode"/>); null = gibt es nicht (Tests).</summary>
    private readonly TeamNetworks? _teams;
    private readonly Lock _lock = new();
    private readonly Lock _publishLock = new();
    private readonly SemaphoreSlim _apply = new(1, 1);
    private readonly List<Member> _members = [];
    /// <summary>Eingehende Anfrage → Raum, aus dem sie kam.</summary>
    private readonly Dictionary<Guid, (Member Member, DateTimeOffset At)> _incoming = new();
    /// <summary>Eigene Anfrage (Id nach außen) → Teile je Raum.</summary>
    private readonly Dictionary<Guid, Outgoing> _outgoing = new();
    /// <summary>Server-Id eines weiteren Teils → Id nach außen.</summary>
    private readonly Dictionary<Guid, Guid> _alias = new();
    /// <summary>
    /// Schon weitergereichte Nachrichten. Zwei aktive Räume können auf dem Server derselbe sein (z. B. „Alle“ und der Raum
    /// aus dem alten Team-Schlüssel) – dann kommt jede Nachricht über beide Verbindungen.
    /// </summary>
    private readonly Dictionary<Guid, DateTimeOffset> _seenMessages = new();
    /// <summary>Herausforderung (Schere, Stein, Papier oder Mogg-Battle) → Raum, aus dem sie kam (dorthin geht die Antwort).</summary>
    private readonly Dictionary<Guid, (Member Member, DateTimeOffset At)> _games = new();
    /// <summary>Kaffeeklatsch-Tisch → Raum, über den er läuft (der erste, der von ihm erzählt hat).</summary>
    private readonly Dictionary<Guid, Member> _tables = new();
    /// <summary>Schon weitergereichte Getränke (<see cref="BarRules.Key"/>): dieselbe Bestellung kann über mehrere Räume kommen.</summary>
    private readonly Dictionary<string, DateTimeOffset> _seenDrinks = new(StringComparer.Ordinal);
    private volatile Profile _me;
    private PresenceState? _presence;
    private ConnectionStatus _status = ConnectionStatus.Disconnected;
    private bool _started;
    private int _disposed;

    public RoomConnections(CommandLine cli, AppSettings settings, ILoggerFactory loggers, LanNetwork? lan = null, TeamNetworks? teams = null)
        : this(cli, settings, loggers, configureHttp: null, lan, teams)
    {
    }

    /// <param name="configureHttp">Zusätzliche Verbindungsoptionen (Tests: Handler des TestServers).</param>
    internal RoomConnections(CommandLine cli, AppSettings settings, ILoggerFactory loggers, Action<HttpConnectionOptions>? configureHttp,
        LanNetwork? lan = null, TeamNetworks? teams = null)
    {
        _cli = cli;
        _settings = settings;
        _loggers = loggers;
        _logger = loggers.CreateLogger<RoomConnections>();
        _configureHttp = configureHttp;
        _lan = lan;
        _teams = teams;
        _me = new Profile(cli.UserId, settings.DisplayName);
    }

    public Profile Me => _me;

    public ConnectionStatus Status
    {
        get { lock (_lock) return _status; }
    }

    /// <summary>Verbundene bzw. verbindende Räume mit ihrem Zustand (für Tooltip und Raum-Fenster).</summary>
    public IReadOnlyList<(SavedRoom Room, ConnectionStatus Status)> Rooms
    {
        get { lock (_lock) return _members.Select(m => (m.Connection.Room, m.Connection.Status)).ToList(); }
    }

    /// <summary>„Wer hostet?“: was der Server des Raums über sich gesagt hat (null = nicht verbunden bzw. noch nichts).</summary>
    public ServerDetails? ServerOf(SavedRoom room)
    {
        BuddyConnection? connection;
        lock (_lock) connection = _members.FirstOrDefault(m => m.Connection.Room.SameAs(room))?.Connection;
        if (connection?.Server is not { } server) return null;
        var self = LocalNetwork.Is(room.ServerUrl) ? _lan?.IsHosting == true
            : TeamCode.CodeOf(room.ServerUrl) is { } code && _teams?.IsHosting(code) == true;
        return server with { SelfHosting = self };
    }

    public event Action<ConnectionStatus>? StatusChanged;
    public event Action<IReadOnlyList<BuddyInfo>>? BuddiesChanged;
    public event Action<BuddyRequest>? RequestReceived;
    public event Action<Guid>? RequestWithdrawn;
    public event Action<Guid, string, DeliveryState>? RecipientStatus;
    public event Action<Guid, BuddyResponse>? ResponseReceived;
    public event Action<Guid, DateTimeOffset, string>? LaterConfirmed;
    public event Action<Guid, string, string>? Reminder;
    public event Action<BuddyMessage>? MessageReceived;
    public event Action<RpsChallenge>? RpsChallengeReceived;
    public event Action<RpsResult>? RpsResultReceived;
    public event Action<MogChallenge>? MogChallengeReceived;
    public event Action<MogResult>? MogResultReceived;
    public event Action<CardTableView>? CardTableChanged;
    public event Action<Guid, string>? CardTableClosed;
    public event Action<IReadOnlyList<BarOrder>>? DrinksServed;

    /// <summary>Ein Raum wurde betreten, verlassen oder hat seinen Zustand geändert.</summary>
    public event Action? RoomsChanged;

    // ---------------------------------------------------------------- Räume

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_lock) _started = true;
        await ApplyRoomsAsync();
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        List<Member> members;
        lock (_lock)
        {
            _started = false;
            members = [.. _members];
        }
        await Task.WhenAll(members.Select(m => m.Connection.StopAsync(cancellationToken)));
    }

    /// <summary>
    /// Gleicht die Verbindungen mit <see cref="AppSettings.ActiveRooms"/> ab: neue Räume betreten, abgewählte verlassen –
    /// ohne Neustart; Verbindungen zu Räumen, die aktiv bleiben, laufen weiter.
    /// </summary>
    public async Task ApplyRoomsAsync()
    {
        await _apply.WaitAsync();
        try
        {
            var wanted = _settings.ActiveRooms;
            List<Member> removed, added;
            bool started;
            lock (_lock)
            {
                removed = _members.Where(m => !wanted.Any(w => w.SameAs(m.Connection.Room))).ToList();
                foreach (var m in removed) _members.Remove(m);
                added = wanted.Where(w => !_members.Any(m => m.Connection.Room.SameAs(w))).Select(Create).ToList();
                _members.AddRange(added);
                // Reihenfolge wie in den Einstellungen: der erste Raum gewinnt, wenn jemand in mehreren ist.
                _members.Sort((a, b) => IndexIn(wanted, a).CompareTo(IndexIn(wanted, b)));
                foreach (var id in _incoming.Where(e => removed.Contains(e.Value.Member)).Select(e => e.Key).ToList())
                    _incoming.Remove(id);
                foreach (var id in _games.Where(e => removed.Contains(e.Value.Member)).Select(e => e.Key).ToList())
                    _games.Remove(id);
                foreach (var id in _tables.Where(e => removed.Contains(e.Value)).Select(e => e.Key).ToList())
                    _tables.Remove(id);
                started = _started;
            }

            foreach (var m in removed)
            {
                _logger.LogInformation("Raum {Room} verlassen", m.Connection.Room.Name);
                try { await m.Connection.StopAsync(CancellationToken.None); } catch (Exception ex) { _logger.LogDebug(ex, "Stop fehlgeschlagen"); }
                await m.Connection.DisposeAsync();
            }
            if (started)
                foreach (var m in added)
                {
                    _logger.LogInformation("Raum {Room} betreten ({Url})", m.Connection.Room.Name, m.Connection.Room.ServerUrl);
                    await m.Connection.StartAsync(CancellationToken.None);
                }
            // Nicht mehr im lokalen Netzwerk (z. B. Wechsel zu einem Server): ist dieser Client Gastgeber, übernimmt ein anderer.
            if (_lan is { } lan && removed.Any(m => LocalNetwork.Is(m.Connection.Room.ServerUrl))
                && !wanted.Any(w => LocalNetwork.Is(w.ServerUrl)))
            {
                try { await lan.LeaveAsync(); } catch (Exception ex) { _logger.LogDebug(ex, "Lokales Netzwerk nicht sauber verlassen"); }
            }
            // Team-Code nicht mehr in Benutzung: Gastgeber-Rolle abgeben, Verbindung zum Vermittlungsserver schließen.
            if (_teams is { } teams)
                foreach (var code in removed.Select(m => TeamCode.CodeOf(m.Connection.Room.ServerUrl)).OfType<string>().Distinct()
                             .Where(c => !wanted.Any(w => TeamCode.CodeOf(w.ServerUrl) == c)).ToList())
                {
                    try { await teams.ReleaseAsync(code); } catch (Exception ex) { _logger.LogDebug(ex, "Team-Code nicht sauber verlassen"); }
                }

            if (removed.Count > 0 || added.Count > 0)
            {
                PublishBuddies();
                PublishStatus();
                RoomsChanged?.Invoke();
            }
        }
        finally
        {
            _apply.Release();
        }
    }

    private static int IndexIn(IReadOnlyList<SavedRoom> rooms, Member m)
    {
        for (var i = 0; i < rooms.Count; i++)
            if (rooms[i].SameAs(m.Connection.Room)) return i;
        return int.MaxValue;
    }

    private Member Create(SavedRoom room)
    {
        // Lokales Netzwerk: die Adresse des Gastgebers wird vor jedem Verbindungsversuch neu gesucht.
        // Team-Code: ebenso, nur über den Vermittlungsserver (Tunnel auf einen lokalen Port).
        Func<CancellationToken, Task<string>>? resolve =
            _lan is { } lan && LocalNetwork.Is(room.ServerUrl) ? lan.ResolveAsync
            : _teams is { } teams && TeamCode.CodeOf(room.ServerUrl) is { } code ? ct => teams.Get(code).ResolveAsync(ct)
            : null;
        var connection = new BuddyConnection(room, _me, _loggers.CreateLogger<BuddyConnection>(), _configureHttp, resolve);
        var m = new Member(connection);

        connection.StatusChanged += s => OnStatus(m, s);
        connection.BuddiesChanged += b => OnBuddies(m, b);
        connection.RequestReceived += r =>
        {
            if (!IsMember(m)) return;
            lock (_lock) _incoming[r.Id] = (m, DateTimeOffset.UtcNow);
            RequestReceived?.Invoke(r);
        };
        connection.RequestWithdrawn += id =>
        {
            if (!IsMember(m)) return;
            lock (_lock) _incoming.Remove(id);
            RequestWithdrawn?.Invoke(id);
        };
        connection.RecipientStatus += (id, who, s) => Route(m, id, x => RecipientStatus?.Invoke(x, who, s));
        connection.ResponseReceived += (id, r) => Route(m, id, x => ResponseReceived?.Invoke(x, r));
        connection.LaterConfirmed += (id, at, with) => Route(m, id, x => LaterConfirmed?.Invoke(x, at, with));
        connection.Reminder += (id, with, type) => Route(m, id, x => Reminder?.Invoke(x, with, type));
        connection.MessageReceived += msg => { if (IsMember(m) && FirstTime(msg.Id)) MessageReceived?.Invoke(msg); };
        connection.RpsChallengeReceived += c => { if (FirstChallenge(m, c.Id)) RpsChallengeReceived?.Invoke(c); };
        connection.RpsResultReceived += r => { if (IsMember(m) && FirstTime(r.ChallengeId)) RpsResultReceived?.Invoke(r); };
        connection.MogChallengeReceived += c => { if (FirstChallenge(m, c.Id)) MogChallengeReceived?.Invoke(c); };
        connection.MogResultReceived += r => { if (IsMember(m) && FirstTime(r.ChallengeId)) MogResultReceived?.Invoke(r); };
        connection.CardTableChanged += v => { if (ClaimTable(m, v.TableId)) CardTableChanged?.Invoke(v); };
        connection.CardTableClosed += (id, reason) =>
        {
            if (!ClaimTable(m, id)) return;
            lock (_lock) _tables.Remove(id);
            CardTableClosed?.Invoke(id, reason);
        };
        connection.DrinksServed += orders =>
        {
            if (!IsMember(m)) return;
            var fresh = FirstDrinks(orders);
            if (fresh.Count > 0) DrinksServed?.Invoke(fresh);
        };
        return m;
    }

    /// <summary>Nur Getränke, die noch nicht weitergereicht wurden (siehe <see cref="_seenDrinks"/>).</summary>
    private List<BarOrder> FirstDrinks(IEnumerable<BarOrder> orders)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_lock)
        {
            foreach (var key in _seenDrinks.Where(e => e.Value < now - KeepSeenMessages).Select(e => e.Key).ToList())
                _seenDrinks.Remove(key);
            return orders.Where(o => _seenDrinks.TryAdd(BarRules.Key(o), now)).ToList();
        }
    }

    /// <summary>
    /// Herausforderung (Schere, Stein, Papier oder Mogg-Battle) merken, damit die Antwort in ihren Raum geht.
    /// Derselbe Raum über zwei Verbindungen: nur einmal zeigen, geantwortet wird über die erste.
    /// </summary>
    private bool FirstChallenge(Member m, Guid challengeId)
    {
        if (!IsMember(m)) return false;
        lock (_lock) return _games.TryAdd(challengeId, (m, DateTimeOffset.UtcNow));
    }

    /// <summary>
    /// Tisch gehört zum Raum, der zuerst von ihm erzählt; derselbe Server-Raum über eine zweite Verbindung wird überhört.
    /// </summary>
    private bool ClaimTable(Member m, Guid tableId)
    {
        if (!IsMember(m)) return false;
        lock (_lock)
        {
            if (_tables.TryGetValue(tableId, out var owner)) return owner == m;
            _tables[tableId] = m;
            return true;
        }
    }

    /// <summary>Verbindung, über die ein Tisch läuft; unbekannt = der erste Raum.</summary>
    private BuddyConnection TableRoom(Guid tableId)
    {
        lock (_lock)
            if (_tables.TryGetValue(tableId, out var m) && _members.Contains(m)) return m.Connection;
        return First();
    }

    /// <summary>Jede Nachricht (bzw. jedes Spielergebnis) nur einmal weiterreichen (siehe <see cref="_seenMessages"/>).</summary>
    private bool FirstTime(Guid messageId)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_lock)
        {
            foreach (var id in _seenMessages.Where(e => e.Value < now - KeepSeenMessages).Select(e => e.Key).ToList())
                _seenMessages.Remove(id);
            return _seenMessages.TryAdd(messageId, now);
        }
    }

    private bool IsMember(Member m)
    {
        lock (_lock) return _members.Contains(m);
    }

    private void OnStatus(Member m, ConnectionStatus status)
    {
        if (!IsMember(m)) return;
        if (status == ConnectionStatus.Disconnected)
        {
            lock (_lock) m.Buddies = [];
            PublishBuddies();
        }
        if (status == ConnectionStatus.Connected)
        {
            lock (_lock) m.AvatarChecked = false;
            _ = OnJoinedAsync(m);
        }
        PublishStatus();
        RoomsChanged?.Invoke();
    }

    /// <summary>Nach jedem (Wieder-)Beitreten: Status nachreichen und den Raum-Namen vom Server übernehmen.</summary>
    private async Task OnJoinedAsync(Member m)
    {
        try
        {
            PresenceState? presence;
            lock (_lock) presence = _presence;
            if (presence is not null) await m.Connection.SetPresenceAsync(presence);

            var info = await m.Connection.GetRoomAsync();
            var room = m.Connection.Room;
            if (room.IsLobby) return;
            lock (_settings)
            {
                var saved = _settings.Rooms.FirstOrDefault(r => r.SameAs(room));
                if (saved is null || saved.Name == info.Name) return;
                _settings.Remember(saved with { Name = info.Name });
                _settings.Save(_cli.DataDir);
            }
            RoomsChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Nachbereitung für {Room} fehlgeschlagen", m.Connection.Room.Name);
        }
    }

    private void OnBuddies(Member m, IReadOnlyList<BuddyInfo> buddies)
    {
        if (!IsMember(m)) return;
        AvatarRecipe? upload = null;
        lock (_lock)
        {
            m.Buddies = buddies;
            // In einem neuen Raum kennt der Server den eigenen Avatar noch nicht: die lokale Kopie mitbringen.
            var mine = buddies.FirstOrDefault(b => SameUser(b.UserId, _me.UserId));
            if (!m.AvatarChecked && mine is not null)
            {
                m.AvatarChecked = true;
                if (mine.Avatar is null) upload = _settings.Avatar;
            }
        }
        if (upload is not null) _ = UploadAvatarAsync(m, upload);
        PublishBuddies();
    }

    private async Task UploadAvatarAsync(Member m, AvatarRecipe recipe)
    {
        try { await m.Connection.SaveAvatarAsync(recipe); }
        catch (Exception ex) { _logger.LogDebug(ex, "Avatar für {Room} nicht übertragen", m.Connection.Room.Name); }
    }

    private void PublishBuddies()
    {
        lock (_publishLock)
        {
            IReadOnlyList<BuddyInfo> merged;
            lock (_lock) merged = Merge(_members.Select(m => m.Buddies));
            BuddiesChanged?.Invoke(merged);
        }
    }

    private void PublishStatus()
    {
        lock (_publishLock)
        {
            ConnectionStatus status;
            lock (_lock)
            {
                var states = _members.Select(m => m.Connection.Status).ToList();
                status = states.Contains(ConnectionStatus.Connected) ? ConnectionStatus.Connected
                    : states.Contains(ConnectionStatus.Connecting) ? ConnectionStatus.Connecting
                    : ConnectionStatus.Disconnected;
                if (status == _status) return;
                _status = status;
            }
            StatusChanged?.Invoke(status);
        }
    }

    /// <summary>Alle Buddy-Listen zu einer; wer in mehreren Räumen ist, steht einmal drin (online vor offline, Avatar wenn irgendwo bekannt).</summary>
    internal static IReadOnlyList<BuddyInfo> Merge(IEnumerable<IReadOnlyList<BuddyInfo>> lists)
    {
        var order = new List<string>();
        var byId = new Dictionary<string, BuddyInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var list in lists)
            foreach (var b in list)
            {
                if (!byId.TryGetValue(b.UserId, out var have))
                {
                    byId[b.UserId] = b;
                    order.Add(b.UserId);
                    continue;
                }
                var (better, other) = !have.Online && b.Online ? (b, have) : (have, b);
                byId[b.UserId] = better.Avatar is null && other.Avatar is not null ? better with { Avatar = other.Avatar } : better;
            }
        return order.Select(id => byId[id]).ToList();
    }

    /// <summary>
    /// Ereignis zu einer eigenen Anfrage weiterreichen, mit der Id nach außen. Während ein weiterer Teil gerade verschickt wird,
    /// ist seine Server-Id noch unbekannt: Meldungen aus diesem Raum werden dann gesammelt und danach nachgereicht.
    /// </summary>
    private void Route(Member m, Guid id, Action<Guid> emit)
    {
        Guid target;
        lock (_lock)
        {
            if (!_members.Contains(m)) return;
            if (m.Captured is { } captured && !_alias.ContainsKey(id))
            {
                captured.Add((id, emit));
                return;
            }
            target = _alias.GetValueOrDefault(id, id);
        }
        emit(target);
    }

    // ---------------------------------------------------------------- Aufrufe

    public Task<IReadOnlyList<RequestType>> GetRequestTypesAsync() => First().GetRequestTypesAsync();

    public Task<string> PingAsync() => First().PingAsync();

    public async Task<SendResult> SendRequestAsync(string typeId, string[]? targets)
    {
        var plan = Plan(targets);
        Outgoing? outgoing = null;
        SendResult? first = null;
        foreach (var (m, part) in plan)
        {
            if (outgoing is null)
            {
                var result = await m.Connection.SendRequestAsync(typeId, part);
                if (result.RequestId is not { } id) return result;
                first = result;
                outgoing = new Outgoing(id, DateTimeOffset.UtcNow);
                lock (_lock)
                {
                    Prune();
                    outgoing.Parts.Add(new Part(m, id, part));
                    _outgoing[id] = outgoing;
                }
                continue;
            }

            var captured = new List<(Guid, Action<Guid>)>();
            lock (_lock) m.Captured = captured;
            Guid? serverId = null;
            try
            {
                var result = await m.Connection.SendRequestAsync(typeId, part);
                serverId = result.RequestId;
                if (result.Status == SendStatus.Cooldown)
                    _logger.LogInformation("Anfrage in {Room} wegen Cooldown nicht verschickt", m.Connection.Room.Name);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Anfrage in {Room} nicht verschickt", m.Connection.Room.Name);
            }
            finally
            {
                List<(Guid Id, Guid Target, Action<Guid> Emit)> replay;
                lock (_lock)
                {
                    m.Captured = null;
                    if (serverId is { } sid)
                    {
                        _alias[sid] = outgoing.Id;
                        outgoing.Parts.Add(new Part(m, sid, part));
                    }
                    replay = captured.Select(c => (c.Item1, _alias.GetValueOrDefault(c.Item1, c.Item1), c.Item2)).ToList();
                }
                foreach (var (_, target, emit) in replay) emit(target);
            }
        }
        return first ?? throw new InvalidOperationException("Nicht verbunden");
    }

    public async Task WithdrawRequestAsync(Guid requestId)
    {
        List<Part>? parts = null;
        lock (_lock)
        {
            if (_outgoing.Remove(requestId, out var outgoing))
            {
                parts = [.. outgoing.Parts];
                foreach (var p in parts) _alias.Remove(p.ServerId);
            }
        }
        if (parts is null)
        {
            await First().WithdrawRequestAsync(requestId);
            return;
        }
        await parts[0].Member.Connection.WithdrawRequestAsync(parts[0].ServerId);
        foreach (var p in parts.Skip(1))
        {
            try { await p.Member.Connection.WithdrawRequestAsync(p.ServerId); }
            catch (Exception ex) { _logger.LogWarning(ex, "Zurückziehen in {Room} fehlgeschlagen", p.Member.Connection.Room.Name); }
        }
    }

    public Task RespondAsync(Guid requestId, ResponseKind kind, int? laterMinutes)
    {
        BuddyConnection? from;
        lock (_lock) from = _incoming.TryGetValue(requestId, out var e) && _members.Contains(e.Member) ? e.Member.Connection : null;
        return (from ?? First()).RespondAsync(requestId, kind, laterMinutes);
    }

    public Task AcceptLaterAsync(Guid requestId, string responderId)
    {
        Part? part = null;
        lock (_lock)
        {
            if (_outgoing.TryGetValue(requestId, out var outgoing))
                part = outgoing.Parts.FirstOrDefault(p => p.Targets?.Contains(responderId, StringComparer.OrdinalIgnoreCase) == true)
                       ?? outgoing.Parts[0];
        }
        return part is null
            ? First().AcceptLaterAsync(requestId, responderId)
            : part.Member.Connection.AcceptLaterAsync(part.ServerId, responderId);
    }

    public Task SetMutedAsync(string buddyId, bool muted) =>
        ForAllConnected(c => c.SetMutedAsync(buddyId, muted), "Stummschalten");

    public Task SaveAvatarAsync(AvatarRecipe recipe) =>
        ForAllConnected(c => c.SaveAvatarAsync(recipe), "Avatar speichern");

    /// <summary>Freischaltungen gelten je Server: zusammen, was irgendein verbundener Raum kennt.</summary>
    public async Task<IReadOnlyList<string>> GetUnlocksAsync()
    {
        var all = new SortedSet<string>(StringComparer.Ordinal);
        await ForAllConnected(async c => all.UnionWith(await c.GetUnlocksAsync()), "Freischaltungen laden");
        return [.. all];
    }

    /// <summary>In allen verbundenen Räumen einlösen (liegen sie auf verschiedenen Servern, gilt der Code dort, wo er passt).</summary>
    public async Task<RedeemResult> RedeemUnlockCodeAsync(string code)
    {
        var results = new List<RedeemResult>();
        await ForAllConnected(async c => results.Add(await c.RedeemUnlockCodeAsync(code)), "Code einlösen");
        return results.FirstOrDefault(r => r.Status == RedeemStatus.Ok)
               ?? results.FirstOrDefault(r => r.Status == RedeemStatus.Used)
               ?? new RedeemResult(RedeemStatus.Invalid, null);
    }

    public Task SetPresenceAsync(PresenceState state)
    {
        lock (_lock) _presence = state;
        return ForAllConnected(c => c.SetPresenceAsync(state), "Status setzen");
    }

    public async Task SetDisplayNameAsync(string displayName)
    {
        _me = _me with { DisplayName = displayName };
        List<Member> members;
        lock (_lock) members = [.. _members];
        foreach (var m in members)
        {
            try { await m.Connection.SetDisplayNameAsync(displayName); }
            catch (Exception ex) { _logger.LogWarning(ex, "Anzeigename in {Room} nicht geändert", m.Connection.Room.Name); }
        }
    }

    public async Task<MessageResult> SendMessageAsync(string[] targets, Emotion emotion, string text, string? gifId = null, byte[]? image = null)
    {
        var plan = Plan(targets);
        if (plan.Count == 1) return await plan[0].Member.Connection.SendMessageAsync(plan[0].Targets ?? targets, emotion, text, gifId, image);

        var notReached = new List<string>();
        foreach (var (m, part) in plan)
        {
            try
            {
                var result = await m.Connection.SendMessageAsync(part ?? [], emotion, text, gifId, image);
                notReached.AddRange(result.NotReached);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Nachricht in {Room} nicht verschickt", m.Connection.Room.Name);
                notReached.AddRange(part ?? []);
            }
        }
        return new MessageResult(notReached);
    }

    /// <summary>Über den ersten Raum, in dem der Buddy online ist.</summary>
    public Task<RpsChallenge> ChallengeRpsAsync(string target, RpsHand hand, string text) =>
        Plan([target])[0].Member.Connection.ChallengeRpsAsync(target, hand, text);

    /// <summary>In den Raum, aus dem die Herausforderung kam.</summary>
    public Task<RpsResult> AnswerRpsAsync(Guid challengeId, RpsHand? hand) => RoomOf(challengeId).AnswerRpsAsync(challengeId, hand);

    /// <summary>Über den ersten Raum, in dem der Buddy online ist.</summary>
    public Task<MogChallenge> ChallengeMogAsync(string target, string text) =>
        Plan([target])[0].Member.Connection.ChallengeMogAsync(target, text);

    /// <summary>In den Raum, aus dem die Herausforderung kam.</summary>
    public Task<MogResult> AnswerMogAsync(Guid challengeId, bool accept) => RoomOf(challengeId).AnswerMogAsync(challengeId, accept);

    /// <summary>Über den ersten Raum, in dem der Buddy online ist.</summary>
    public Task<MogChallenge> ChallengeMogWithImageAsync(string target, string text, byte[] image) =>
        Plan([target])[0].Member.Connection.ChallengeMogWithImageAsync(target, text, image);

    /// <summary>In den Raum, aus dem die Herausforderung kam.</summary>
    public Task<MogResult> AnswerMogWithImageAsync(Guid challengeId, byte[] image) =>
        RoomOf(challengeId).AnswerMogWithImageAsync(challengeId, image);

    /// <summary>
    /// Kaffeeklatsch: ein Tisch steht in einem Raum – im ersten, in dem alle Eingeladenen online sind. Gibt es keinen,
    /// wirft es verständlich. Mit nur einem Raum entscheidet der Server, wer dabei sein kann.
    /// </summary>
    public async Task<CardTableView> OpenCardTableAsync(string[] invited, CardGame game = CardGame.Shedding)
    {
        Member member;
        lock (_lock)
        {
            var connected = _members.Where(m => m.Connection.Status == ConnectionStatus.Connected).ToList();
            member = connected.Count <= 1
                ? connected.FirstOrDefault() ?? _members.FirstOrDefault() ?? throw new InvalidOperationException("In keinem Raum")
                : connected.FirstOrDefault(m => invited.All(id => m.Buddies.Any(b => b.Online && SameUser(b.UserId, id))))
                  ?? throw new InvalidOperationException("Ein Kaffeeklatsch geht nur mit Leuten, die im selben Raum online sind.");
        }
        var view = await member.Connection.OpenCardTableAsync(invited, game);
        lock (_lock) _tables.TryAdd(view.TableId, member);
        return view;
    }

    public Task AnswerCardTableAsync(Guid tableId, bool join) => TableRoom(tableId).AnswerCardTableAsync(tableId, join);
    public Task StartCardTableAsync(Guid tableId) => TableRoom(tableId).StartCardTableAsync(tableId);
    public Task PlayCardAsync(Guid tableId, int cardId, BeanSort? wish, bool lastBean) =>
        TableRoom(tableId).PlayCardAsync(tableId, cardId, wish, lastBean);
    public Task DrawCardAsync(Guid tableId) => TableRoom(tableId).DrawCardAsync(tableId);
    public Task PassTurnAsync(Guid tableId) => TableRoom(tableId).PassTurnAsync(tableId);
    public Task CatchLastBeanAsync(Guid tableId, string userId) => TableRoom(tableId).CatchLastBeanAsync(tableId, userId);
    public Task LeaveCardTableAsync(Guid tableId) => TableRoom(tableId).LeaveCardTableAsync(tableId);
    public Task BlackjackMoveAsync(Guid tableId, BlackjackAction action) => TableRoom(tableId).BlackjackMoveAsync(tableId, action);
    public Task DurakMoveAsync(Guid tableId, DurakMove move) => TableRoom(tableId).DurakMoveAsync(tableId, move);
    public Task TicTacToeMoveAsync(Guid tableId, int cell) => TableRoom(tableId).TicTacToeMoveAsync(tableId, cell);
    public Task SaboteurMoveAsync(Guid tableId, SaboteurMove move) => TableRoom(tableId).SaboteurMoveAsync(tableId, move);
    public Task SlotMoveAsync(Guid tableId, SlotMove move) => TableRoom(tableId).SlotMoveAsync(tableId, move);
    public Task PokerMoveAsync(Guid tableId, PokerMove move) => TableRoom(tableId).PokerMoveAsync(tableId, move);

    /// <summary>Volle Gläser aus allen verbundenen Räumen; je Person das neueste.</summary>
    public async Task<IReadOnlyList<BarOrder>> GetBarAsync()
    {
        var all = new List<BarOrder>();
        await ForAllConnected(async c =>
        {
            var orders = await c.GetBarAsync();
            lock (all) all.AddRange(orders);
        }, "Kaffeebar laden");
        return all
            .GroupBy(o => o.ForUserId, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.MaxBy(o => o.At)!)
            .OrderBy(o => o.At)
            .ToList();
    }

    /// <summary>
    /// Für sich selbst und Runden in allen verbundenen Räumen (alle sollen es sehen), für jemanden über den Raum, in dem
    /// er online ist. Dieselbe Bestellnummer überall: wer in mehreren Räumen ist, sieht sie nur einmal.
    /// </summary>
    public async Task<IReadOnlyList<BarOrder>> OrderDrinkAsync(Guid orderId, string forUserId, string drinkId)
    {
        if (forUserId == BarRules.Round || SameUser(forUserId, _me.UserId))
        {
            var all = new List<BarOrder>();
            await ForAllConnected(async c =>
            {
                var orders = await c.OrderDrinkAsync(orderId, forUserId, drinkId);
                lock (all) all.AddRange(orders);
            }, "Bestellen");
            return all.DistinctBy(BarRules.Key).ToList();
        }
        var plan = Plan([forUserId]);
        return await plan[0].Member.Connection.OrderDrinkAsync(orderId, forUserId, drinkId);
    }

    /// <summary>Verbindung des Raums, aus dem eine Herausforderung kam (und vergessen); unbekannt = der erste Raum.</summary>
    private BuddyConnection RoomOf(Guid challengeId)
    {
        BuddyConnection? from;
        lock (_lock)
        {
            from = _games.Remove(challengeId, out var e) && _members.Contains(e.Member) ? e.Member.Connection : null;
        }
        return from ?? First();
    }

    /// <summary>Sucht im ersten verbundenen Raum, dessen Server GIFs kann.</summary>
    public async Task<IReadOnlyList<GifInfo>> SearchGifsAsync(string query)
    {
        List<BuddyConnection> connections;
        lock (_lock)
            connections = _members.Where(m => m.Connection.Status == ConnectionStatus.Connected).Select(m => m.Connection).ToList();
        Exception? last = null;
        foreach (var c in connections)
        {
            try { return await c.SearchGifsAsync(query); }
            catch (Exception ex) { last = ex; }
        }
        throw last ?? new InvalidOperationException("Nicht verbunden");
    }

    /// <summary>
    /// Verteilt die Empfänger auf die verbundenen Räume: jeder über den ersten Raum, in dem er online ist (sonst bekannt,
    /// sonst der erste Raum). Mit nur einem Raum bleibt alles, wie es ist (auch null = alle).
    /// </summary>
    private List<(Member Member, string[]? Targets)> Plan(string[]? targets)
    {
        lock (_lock)
        {
            var connected = _members.Where(m => m.Connection.Status == ConnectionStatus.Connected).ToList();
            if (connected.Count == 0)
            {
                if (_members.Count == 0) throw new InvalidOperationException("In keinem Raum");
                connected = [_members[0]]; // wirft beim Aufruf wie bisher „nicht verbunden“
            }
            if (connected.Count == 1) return [(connected[0], targets)];

            var me = _me.UserId;
            var wanted = targets ?? connected
                .SelectMany(m => m.Buddies)
                .Where(b => b.Online && !SameUser(b.UserId, me))
                .Select(b => b.UserId)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var byMember = new Dictionary<Member, List<string>>();
            foreach (var id in wanted.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var m = connected.FirstOrDefault(c => c.Buddies.Any(b => b.Online && SameUser(b.UserId, id)))
                        ?? connected.FirstOrDefault(c => c.Buddies.Any(b => SameUser(b.UserId, id)))
                        ?? connected[0];
                if (!byMember.TryGetValue(m, out var list)) byMember[m] = list = [];
                list.Add(id);
            }
            var plan = connected.Where(byMember.ContainsKey).Select(m => (m, (string[]?)byMember[m].ToArray())).ToList();
            if (plan.Count == 0) plan.Add((connected[0], targets));
            return plan;
        }
    }

    private BuddyConnection First()
    {
        lock (_lock)
            return (_members.FirstOrDefault(m => m.Connection.Status == ConnectionStatus.Connected) ?? _members.FirstOrDefault())?.Connection
                   ?? throw new InvalidOperationException("In keinem Raum");
    }

    /// <summary>In allen verbundenen Räumen; Fehler nur, wenn es nirgends geklappt hat.</summary>
    private async Task ForAllConnected(Func<BuddyConnection, Task> call, string what)
    {
        List<BuddyConnection> connections;
        lock (_lock)
            connections = _members.Where(m => m.Connection.Status == ConnectionStatus.Connected).Select(m => m.Connection).ToList();
        if (connections.Count == 0)
        {
            await call(First());
            return;
        }

        Exception? error = null;
        var ok = 0;
        foreach (var c in connections)
        {
            try { await call(c); ok++; }
            catch (Exception ex)
            {
                error ??= ex;
                _logger.LogWarning(ex, "{What} in {Room} fehlgeschlagen", what, c.Room.Name);
            }
        }
        if (ok == 0 && error is not null) ExceptionDispatchInfo.Throw(error);
    }

    /// <summary>Vergisst Zuordnungen alter Anfragen; nur unter <see cref="_lock"/>.</summary>
    private void Prune()
    {
        var cutoff = DateTimeOffset.UtcNow - KeepRouting;
        foreach (var (id, o) in _outgoing.Where(e => e.Value.At < cutoff).ToList())
        {
            _outgoing.Remove(id);
            foreach (var p in o.Parts) _alias.Remove(p.ServerId);
        }
        foreach (var id in _incoming.Where(e => e.Value.At < cutoff).Select(e => e.Key).ToList())
            _incoming.Remove(id);
        foreach (var id in _games.Where(e => e.Value.At < cutoff).Select(e => e.Key).ToList())
            _games.Remove(id);
    }

    private static bool SameUser(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        List<Member> members;
        lock (_lock)
        {
            members = [.. _members];
            _members.Clear();
        }
        foreach (var m in members) await m.Connection.DisposeAsync();
        _apply.Dispose();
    }

    /// <summary>Ein Raum; veränderliche Felder nur unter <see cref="_lock"/>.</summary>
    private sealed class Member(BuddyConnection connection)
    {
        public BuddyConnection Connection { get; } = connection;
        public IReadOnlyList<BuddyInfo> Buddies { get; set; } = [];
        public bool AvatarChecked { get; set; }
        /// <summary>Während ein weiterer Teil einer Anfrage hier verschickt wird: zurückgehaltene Meldungen.</summary>
        public List<(Guid, Action<Guid>)>? Captured { get; set; }
    }

    /// <param name="Targets">Empfänger dieses Teils; null = alle im Raum.</param>
    private sealed record Part(Member Member, Guid ServerId, string[]? Targets);

    private sealed class Outgoing(Guid id, DateTimeOffset at)
    {
        public Guid Id { get; } = id;
        public DateTimeOffset At { get; } = at;
        public List<Part> Parts { get; } = [];
    }
}

public static class BuddyConnectionServiceCollectionExtensions
{
    public static IServiceCollection AddBuddyConnection(this IServiceCollection services) => services
        // Vor RoomConnections, damit es beim Beenden danach stoppt (Gastgeber erst, wenn die eigenen Verbindungen zu sind).
        .AddSingleton<LanNetwork>()
        .AddHostedService(sp => sp.GetRequiredService<LanNetwork>())
        .AddSingleton(sp => new TeamNetworks(sp.GetRequiredService<CommandLine>(), sp.GetRequiredService<ILoggerFactory>(),
            settings: sp.GetRequiredService<AppSettings>()))
        .AddHostedService(sp => sp.GetRequiredService<TeamNetworks>())
        .AddSingleton<RoomConnections>()
        .AddSingleton<IBuddyConnection>(sp => sp.GetRequiredService<RoomConnections>())
        .AddHostedService(sp => sp.GetRequiredService<RoomConnections>());
}
