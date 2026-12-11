using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client;

public enum ConnectionStatus { Disconnected, Connecting, Connected }

/// <summary>
/// SignalR-Verbindung in einen Raum: Raum-Code im Header, automatisches Wiederverbinden
/// (<see cref="ReconnectPolicy"/>) plus Neustart-Schleife, nach jedem (Re)Connect automatisch <c>Join</c>.
/// Ereignisse des Servers (<see cref="IBuddyClient"/>) werden als C#-Events weitergereicht – Aufruf auf einem Hintergrund-Thread.
/// Mehrere Räume gleichzeitig fasst <see cref="RoomConnections"/> zusammen.
/// </summary>
public sealed class BuddyConnection : IBuddyConnection, IAsyncDisposable
{
    /// <summary>null nur, solange im lokalen Netzwerk noch kein Gastgeber gefunden ist.</summary>
    private volatile HubConnection? _hub;
    /// <summary>Adresse, zu der <see cref="_hub"/> verbindet.</summary>
    private string _url;
    private volatile Profile _me;
    private readonly ILogger<BuddyConnection> _logger;
    private readonly Action<Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions>? _configureHttp;
    private readonly Func<CancellationToken, Task<string>>? _resolveServer;
    private readonly CancellationTokenSource _stop = new();
    private Task _runLoop = Task.CompletedTask;

    /// <param name="configureHttp">Zusätzliche Verbindungsoptionen (Tests: Handler des TestServers).</param>
    /// <param name="resolveServer">
    /// Lokales Netzwerk (<see cref="Lan.LanNetwork"/>): liefert vor jedem Verbindungsversuch die Adresse des aktuellen
    /// Gastgebers. Dann gibt es kein automatisches Wiederverbinden zur alten Adresse, sondern es wird jedes Mal neu gesucht.
    /// </param>
    public BuddyConnection(SavedRoom room, Profile me, ILogger<BuddyConnection> logger,
        Action<Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions>? configureHttp = null,
        Func<CancellationToken, Task<string>>? resolveServer = null)
    {
        _logger = logger;
        Room = room;
        _me = me;
        _configureHttp = configureHttp;
        _resolveServer = resolveServer;
        _url = room.ServerUrl;
        if (resolveServer is null) _hub = CreateHub(_url);
    }

    /// <summary>
    /// Lokales Netzwerk: direkt zum Gastgeber, nie über den Proxy aus den Windows-Einstellungen. Ein Firmen-Proxy kommt
    /// nicht an Adressen im eigenen Netz (z. B. 192.168.x.x) und antwortet nach einer Minute mit 503.
    /// </summary>
    internal static void BypassProxy(Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions o)
    {
        o.HttpMessageHandlerFactory = handler =>
        {
            switch (handler)
            {
                case System.Net.Http.HttpClientHandler h: h.UseProxy = false; break;
                case System.Net.Http.SocketsHttpHandler s: s.UseProxy = false; break;
            }
            return handler;
        };
        o.WebSocketConfiguration = ws => ws.Proxy = null;
    }

    private HubConnection CreateHub(string serverUrl)
    {
        var room = Room;
        var builder = new HubConnectionBuilder()
            .WithUrl(serverUrl.TrimEnd('/') + HubRoutes.Buddy, o =>
            {
                // Ohne Code landet man im offenen Bereich „Alle“.
                if (!room.IsLobby) o.Headers[HubRoutes.RoomCodeHeader] = room.Code;
                if (_resolveServer is not null) BypassProxy(o);
                _configureHttp?.Invoke(o);
            })
            .AddJsonProtocol(o => CoffeeBuddyJson.Configure(o.PayloadSerializerOptions));
        if (_resolveServer is null) builder.WithAutomaticReconnect(new ReconnectPolicy());
        var hub = builder.Build();

        hub.On<IReadOnlyList<BuddyInfo>>(nameof(IBuddyClient.BuddiesChanged), b => BuddiesChanged?.Invoke(b));
        hub.On<BuddyRequest>(nameof(IBuddyClient.ReceiveRequest), r => RequestReceived?.Invoke(r));
        hub.On<Guid>(nameof(IBuddyClient.RequestWithdrawn), id => RequestWithdrawn?.Invoke(id));
        hub.On<Guid, string, DeliveryState>(nameof(IBuddyClient.RecipientStatus), (id, who, s) => RecipientStatus?.Invoke(id, who, s));
        hub.On<Guid, BuddyResponse>(nameof(IBuddyClient.ReceiveResponse), (id, r) => ResponseReceived?.Invoke(id, r));
        hub.On<Guid, DateTimeOffset, string>(nameof(IBuddyClient.LaterConfirmed), (id, at, with) => LaterConfirmed?.Invoke(id, at, with));
        hub.On<Guid, string, string>(nameof(IBuddyClient.Reminder), (id, with, type) => Reminder?.Invoke(id, with, type));
        hub.On<BuddyMessage>(nameof(IBuddyClient.ReceiveMessage), m => MessageReceived?.Invoke(m));
        hub.On<RpsChallenge>(nameof(IBuddyClient.ReceiveRpsChallenge), c => RpsChallengeReceived?.Invoke(c));
        hub.On<RpsResult>(nameof(IBuddyClient.ReceiveRpsResult), r => RpsResultReceived?.Invoke(r));
        hub.On<MogChallenge>(nameof(IBuddyClient.ReceiveMogChallenge), c => MogChallengeReceived?.Invoke(c));
        hub.On<MogResult>(nameof(IBuddyClient.ReceiveMogResult), r => MogResultReceived?.Invoke(r));
        hub.On<CardTableView>(nameof(IBuddyClient.CardTableChanged), v => CardTableChanged?.Invoke(v));
        hub.On<Guid, string>(nameof(IBuddyClient.CardTableClosed), (id, reason) => CardTableClosed?.Invoke(id, reason));
        hub.On<IReadOnlyList<BarOrder>>(nameof(IBuddyClient.DrinksServed), o => DrinksServed?.Invoke(o));

        hub.Reconnecting += _ => { SetStatus(ConnectionStatus.Connecting); return Task.CompletedTask; };
        hub.Reconnected += async _ => await JoinAsync();
        hub.Closed += ex =>
        {
            // Eine ersetzte Verbindung (anderer Gastgeber) meldet sich hier nicht mehr.
            if (!ReferenceEquals(hub, _hub)) return Task.CompletedTask;
            SetStatus(ConnectionStatus.Disconnected);
            if (!_stop.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "Verbindung geschlossen, starte neu");
                _runLoop = RunAsync(_stop.Token);
            }
            return Task.CompletedTask;
        };
        return hub;
    }

    /// <summary>Lokales Netzwerk: auf den gefundenen Gastgeber umstellen (neue Verbindung, wenn sich die Adresse geändert hat).</summary>
    private async Task UseServerAsync(string url)
    {
        if (_hub is not null && string.Equals(url, _url, StringComparison.OrdinalIgnoreCase)) return;
        var old = _hub;
        _url = url;
        _hub = CreateHub(url);
        _logger.LogInformation("{Room}: verbinde mit {Url}", Room.Name, url);
        if (old is not null)
        {
            try { await old.DisposeAsync(); } catch (Exception ex) { _logger.LogDebug(ex, "Alte Verbindung nicht sauber beendet"); }
        }
    }

    /// <summary>Raum dieser Verbindung (wie beim Start übergeben).</summary>
    public SavedRoom Room { get; }

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Disconnected;
    public Profile Me => _me;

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

    /// <summary>Direkter Zugriff auf Hub-Methoden für Features (z. B. <c>InvokeAsync&lt;string&gt;("Ping")</c>).</summary>
    public HubConnection Hub => _hub ?? throw new InvalidOperationException("Nicht verbunden");

    /// <summary>Raum laut Server (Name kann sich geändert haben).</summary>
    public Task<RoomInfo> GetRoomAsync() => Hub.InvokeAsync<RoomInfo>(nameof(IBuddyHub.GetRoom));

    public Task<string> PingAsync() => Hub.InvokeAsync<string>(nameof(IBuddyHub.Ping));

    public Task<IReadOnlyList<RequestType>> GetRequestTypesAsync() =>
        Hub.InvokeAsync<IReadOnlyList<RequestType>>(nameof(IBuddyHub.GetRequestTypes));

    public Task<SendResult> SendRequestAsync(string typeId, string[]? targets) =>
        Hub.InvokeAsync<SendResult>(nameof(IBuddyHub.SendRequest), typeId, targets);

    public Task WithdrawRequestAsync(Guid requestId) =>
        Hub.InvokeAsync(nameof(IBuddyHub.WithdrawRequest), requestId);

    public Task RespondAsync(Guid requestId, ResponseKind kind, int? laterMinutes) =>
        Hub.InvokeAsync(nameof(IBuddyHub.Respond), requestId, kind, laterMinutes);

    public Task AcceptLaterAsync(Guid requestId, string responderId) =>
        Hub.InvokeAsync(nameof(IBuddyHub.AcceptLater), requestId, responderId);

    public Task SetMutedAsync(string buddyId, bool muted) =>
        Hub.InvokeAsync(nameof(IBuddyHub.SetMuted), buddyId, muted);

    public Task SaveAvatarAsync(AvatarRecipe recipe) =>
        Hub.InvokeAsync(nameof(IBuddyHub.SaveAvatar), recipe);

    public Task<IReadOnlyList<string>> GetUnlocksAsync() =>
        Hub.InvokeAsync<IReadOnlyList<string>>(nameof(IBuddyHub.GetUnlocks));

    public Task<RedeemResult> RedeemUnlockCodeAsync(string code) =>
        Hub.InvokeAsync<RedeemResult>(nameof(IBuddyHub.RedeemUnlockCode), code);

    public async Task<MessageResult> SendMessageAsync(string[] targets, Emotion emotion, string text, string? gifId = null, byte[]? image = null)
    {
        var hub = Hub;
        if (image is null)
            return gifId is null
                ? await hub.InvokeAsync<MessageResult>(nameof(IBuddyHub.SendMessage), targets, emotion, text)
                : await hub.InvokeAsync<MessageResult>(nameof(IBuddyHub.SendGifMessage), targets, emotion, text, gifId);

        // Erst fragen: ein älterer Server kennt Bilder nicht und würde die große Nachricht mit Verbindungsabbruch quittieren.
        int limit;
        try { limit = await hub.InvokeAsync<int>(nameof(IBuddyHub.GetImageLimit)); }
        catch (Microsoft.AspNetCore.SignalR.HubException) { throw new InvalidOperationException(NoImagesText); }
        if (image.Length > limit)
            throw new InvalidOperationException($"Das Bild ist zu groß für diesen Server (höchstens {limit / 1024} KB).");
        return await hub.InvokeAsync<MessageResult>(nameof(IBuddyHub.SendImageMessage), targets, emotion, text, image);
    }

    internal const string NoImagesText = "Dieser Server kann noch keine Bilder empfangen (er braucht Coffee Buddy 1.0.6 oder neuer).";

    public Task<IReadOnlyList<GifInfo>> SearchGifsAsync(string query) =>
        Hub.InvokeAsync<IReadOnlyList<GifInfo>>(nameof(IBuddyHub.SearchGifs), query);

    public Task<RpsChallenge> ChallengeRpsAsync(string target, RpsHand hand, string text) =>
        WithGames(RpsGameName, () => Hub.InvokeAsync<RpsChallenge>(nameof(IBuddyHub.ChallengeRps), target, hand, text));

    public Task<RpsResult> AnswerRpsAsync(Guid challengeId, RpsHand? hand) =>
        WithGames(RpsGameName, () => Hub.InvokeAsync<RpsResult>(nameof(IBuddyHub.AnswerRps), challengeId, hand));

    public Task<MogChallenge> ChallengeMogAsync(string target, string text) =>
        WithGames(MogGameName, () => Hub.InvokeAsync<MogChallenge>(nameof(IBuddyHub.ChallengeMog), target, text));

    public Task<MogResult> AnswerMogAsync(Guid challengeId, bool accept) =>
        WithGames(MogGameName, () => Hub.InvokeAsync<MogResult>(nameof(IBuddyHub.AnswerMog), challengeId, accept));

    public Task<MogChallenge> ChallengeMogWithImageAsync(string target, string text, byte[] image) =>
        WithGames(MogPhotoGameName, async () =>
        {
            await CheckImageLimitAsync(image);
            return await Hub.InvokeAsync<MogChallenge>(nameof(IBuddyHub.ChallengeMogWithImage), target, text, image);
        });

    public Task<MogResult> AnswerMogWithImageAsync(Guid challengeId, byte[] image) =>
        WithGames(MogPhotoGameName, async () =>
        {
            await CheckImageLimitAsync(image);
            return await Hub.InvokeAsync<MogResult>(nameof(IBuddyHub.AnswerMogWithImage), challengeId, image);
        });

    /// <summary>
    /// Erst fragen: ein Server vor 1.0.6 kennt Bilder nicht und würde die große Nachricht mit Verbindungsabbruch quittieren
    /// (seine unbekannte Methode landet in <see cref="WithGames{T}"/>).
    /// </summary>
    private async Task CheckImageLimitAsync(byte[] image)
    {
        var limit = await Hub.InvokeAsync<int>(nameof(IBuddyHub.GetImageLimit));
        if (image.Length > limit)
            throw new InvalidOperationException($"Das Foto ist zu groß für diesen Server (höchstens {limit / 1024} KB).");
    }

    /// <summary>Das Ablegespiel geht über die alte Methode, damit es auch mit Servern von 1.0.12 klappt.</summary>
    /// <remarks>Blackjack geht über <c>OpenCardTableFor</c> (ab 1.0.13), Durak und Tic-Tac-Toe über <c>OpenGameTable</c>,
    /// damit ältere Server mit „kann noch kein …“ antworten.</remarks>
    public Task<CardTableView> OpenCardTableAsync(string[] invited, CardGame game = CardGame.Shedding) => game switch
    {
        CardGame.Shedding => WithGames(CardGameName, () => Hub.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenCardTable), invited)),
        CardGame.Blackjack => WithGames(BlackjackGameName, () => Hub.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenCardTableFor), invited, game)),
        CardGame.Saboteur => WithGames("Saboteur", () => Hub.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenSaboteurTable), invited)),
        CardGame.Slots => WithGames("Bohnenrausch", () => Hub.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenSlotTable), invited)),
        CardGame.Poker => WithGames("Poker", () => Hub.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenPokerTable), invited)),
        _ => WithGames(CardRules.GameName(game), () => Hub.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenGameTable), invited, game)),
    };

    public Task AnswerCardTableAsync(Guid tableId, bool join) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.AnswerCardTable), tableId, join));

    public Task StartCardTableAsync(Guid tableId) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.StartCardTable), tableId));

    public Task PlayCardAsync(Guid tableId, int cardId, BeanSort? wish, bool lastBean) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.PlayCard), tableId, cardId, wish, lastBean));

    public Task DrawCardAsync(Guid tableId) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.DrawCard), tableId));

    public Task PassTurnAsync(Guid tableId) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.PassTurn), tableId));

    public Task CatchLastBeanAsync(Guid tableId, string userId) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.CatchLastBean), tableId, userId));

    public Task LeaveCardTableAsync(Guid tableId) =>
        WithGames(CardGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.LeaveCardTable), tableId));

    public Task BlackjackMoveAsync(Guid tableId, BlackjackAction action) =>
        WithGames(BlackjackGameName, () => Hub.InvokeAsync(nameof(IBuddyHub.BlackjackMove), tableId, action));

    public Task DurakMoveAsync(Guid tableId, DurakMove move) =>
        WithGames("Durak", () => Hub.InvokeAsync(nameof(IBuddyHub.DurakMove), tableId, move));

    public Task TicTacToeMoveAsync(Guid tableId, int cell) =>
        WithGames("Tic-Tac-Toe", () => Hub.InvokeAsync(nameof(IBuddyHub.TicTacToeMove), tableId, cell));

    public Task SaboteurMoveAsync(Guid tableId, SaboteurMove move) =>
        WithGames("Saboteur", () => Hub.InvokeAsync(nameof(IBuddyHub.SaboteurMove), tableId, move));

    public Task SlotMoveAsync(Guid tableId, SlotMove move) =>
        WithGames("Bohnenrausch", () => Hub.InvokeAsync(nameof(IBuddyHub.SlotMove), tableId, move));

    public Task PokerMoveAsync(Guid tableId, PokerMove move) =>
        WithGames("Poker", () => Hub.InvokeAsync(nameof(IBuddyHub.PokerMove), tableId, move));

    private const string RpsGameName = "Schere, Stein, Papier", MogGameName = "Mogg-Battle", MogPhotoGameName = "Mogg-Battle mit Foto",
        CardGameName = "Kaffeeklatsch", BlackjackGameName = "Blackjack";

    public Task<IReadOnlyList<BarOrder>> GetBarAsync() =>
        WithFeature(BarName, () => Hub.InvokeAsync<IReadOnlyList<BarOrder>>(nameof(IBuddyHub.GetBar)));

    public Task<IReadOnlyList<BarOrder>> OrderDrinkAsync(Guid orderId, string forUserId, string drinkId) =>
        WithFeature(BarName, () => Hub.InvokeAsync<IReadOnlyList<BarOrder>>(nameof(IBuddyHub.OrderDrink), orderId, forUserId, drinkId));

    private const string BarName = "Kaffeebar";

    private Task WithGames(string game, Func<Task> call) => WithGames(game, async () => { await call(); return true; });

    /// <summary>Ein älterer Server kennt die Spiel-Methoden nicht: dann eine verständliche Meldung statt der von SignalR.</summary>
    /// <remarks>
    /// Im lokalen Netzwerk und mit Team-Code ist der Server ein anderer PC (der Gastgeber); ein älterer Gastgeber bleibt
    /// Gastgeber, auch wenn alle anderen schon aktualisiert haben. Dann soll die Meldung sagen, wer aktualisieren muss.
    /// </remarks>
    private Task<T> WithGames<T>(string game, Func<Task<T>> call) => Older(call, $"kann noch kein {game}", game);

    /// <summary>Wie <see cref="WithGames{T}"/> für Funktionen, die kein Spiel sind („… hat noch keine Kaffeebar“).</summary>
    private Task<T> WithFeature<T>(string feature, Func<Task<T>> call) => Older(call, $"hat noch keine {feature}", feature);

    private async Task<T> Older<T>(Func<Task<T>> call, string lacks, string without)
    {
        try { return await call(); }
        catch (Microsoft.AspNetCore.SignalR.HubException ex) when (IsUnknownMethod(ex))
        {
            var server = Server ?? new ServerDetails(null, false, _resolveServer is not null);
            throw new InvalidOperationException(
                HostTexts.Missing(server, AppVersion.Current, lacks, without, lan: Lan.LocalNetwork.Is(Room.ServerUrl)), ex);
        }
    }

    internal static bool IsUnknownMethod(Exception ex) =>
        ex.Message.Contains("Unknown hub method", StringComparison.OrdinalIgnoreCase)
        || ex.Message.Contains("Method does not exist", StringComparison.OrdinalIgnoreCase);

    public async Task SetDisplayNameAsync(string displayName)
    {
        if (_me.DisplayName == displayName) return;
        _me = _me with { DisplayName = displayName };
        if (_hub?.State == HubConnectionState.Connected) await JoinAsync();
    }

    public Task SetPresenceAsync(PresenceState state) =>
        Hub.InvokeAsync(nameof(IBuddyHub.SetPresence), state);

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _runLoop = RunAsync(_stop.Token);
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        await _stop.CancelAsync();
        try { if (_hub is { } hub) await hub.StopAsync(cancellationToken); } catch (Exception ex) { _logger.LogDebug(ex, "Stop fehlgeschlagen"); }
        try { await _runLoop; } catch (OperationCanceledException) { }
    }

    /// <summary>Startet, bis es klappt (Wartezeiten wie beim Wiederverbinden), und meldet sich dann an.</summary>
    private async Task RunAsync(CancellationToken ct)
    {
        for (long attempt = 0; !ct.IsCancellationRequested; attempt++)
        {
            await Task.Delay(ReconnectPolicy.DelayFor(attempt), ct);
            if (_hub is { State: not HubConnectionState.Disconnected }) return;
            SetStatus(ConnectionStatus.Connecting);
            try
            {
                if (_resolveServer is not null) await UseServerAsync(await _resolveServer(ct));
                await Hub.StartAsync(ct);
                await JoinAsync();
                return;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                _logger.LogWarning("Verbindung zu {Room} ({Url}) fehlgeschlagen: {Message}", Room.Name, _url, ex.Message);
                SetStatus(ConnectionStatus.Disconnected);
            }
        }
    }

    private async Task JoinAsync()
    {
        try
        {
            var buddies = await Hub.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), _me);
            _logger.LogInformation("Angemeldet als {UserId} in {Room}, {Count} online", _me.UserId, Room.Name, buddies.Count);
            await LearnServerAsync();
            SetStatus(ConnectionStatus.Connected);
            BuddiesChanged?.Invoke(buddies);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Join in {Room} fehlgeschlagen", Room.Name);
            throw;
        }
    }

    /// <summary>
    /// Was der Server über sich sagt (Version, beim Team-Code/lokalen Netzwerk auch wessen PC Gastgeber ist); null, solange
    /// man nicht verbunden war. Wird bei jedem (Wieder-)Beitreten neu gefragt, der Gastgeber kann gewechselt haben.
    /// </summary>
    public ServerDetails? Server { get; private set; }

    private async Task LearnServerAsync()
    {
        var hosted = _resolveServer is not null;
        try
        {
            var info = await Hub.InvokeAsync<ServerInfo>(nameof(IBuddyHub.GetServerInfo));
            Server = new ServerDetails(info, TooOld: false, hosted);
            _logger.LogInformation("{Room}: Server {Version}, Gastgeber {Host}", Room.Name, info.Version ?? "?", info.HostName ?? "-");
        }
        catch (Microsoft.AspNetCore.SignalR.HubException ex) when (IsUnknownMethod(ex))
        {
            Server = new ServerDetails(null, TooOld: true, hosted);
            _logger.LogInformation("{Room}: Server älter als {Version}", Room.Name, AppVersion.ServerInfoSince);
        }
        catch (Exception ex)
        {
            Server = new ServerDetails(null, TooOld: false, hosted);
            _logger.LogDebug(ex, "{Room}: Server-Info nicht abgefragt", Room.Name);
        }
    }

    private void SetStatus(ConnectionStatus status)
    {
        if (Status == status) return;
        Status = status;
        StatusChanged?.Invoke(status);
    }

    private int _disposed;

    /// <summary>Mehrfach aufrufbar.</summary>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        if (_hub is { } hub) await hub.DisposeAsync();
        _stop.Dispose();
    }
}

