using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Client.Tests;

/// <summary>Verbindung ohne Server: zeichnet Aufrufe auf und löst Server-Ereignisse auf Wunsch aus.</summary>
public sealed class FakeBuddyConnection : IBuddyConnection
{
    public Profile Me { get; private set; } = new("alice", "Alice");
    public ConnectionStatus Status { get; set; } = ConnectionStatus.Connected;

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

    /// <summary>Hand des Herausforderers bei eingehenden Herausforderungen (<see cref="AnswerRpsAsync"/> entscheidet damit).</summary>
    public RpsHand ChallengerHand { get; set; } = RpsHand.Rock;

    public Task<RpsChallenge> ChallengeRpsAsync(string target, RpsHand hand, string text)
    {
        Record($"ChallengeRps {target} {hand} {text}");
        return Task.FromResult(new RpsChallenge(Guid.NewGuid(), Me.UserId, Me.DisplayName, null, target, text,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow + Rps.Validity));
    }

    public Task<RpsResult> AnswerRpsAsync(Guid challengeId, RpsHand? hand)
    {
        Record($"AnswerRps {challengeId} {(hand?.ToString() ?? "-")}");
        return Task.FromResult(new RpsResult(challengeId, hand is null ? RpsEnd.Declined : RpsEnd.Played,
            "bob", "Bob", null, ChallengerHand, Me.UserId, Me.DisplayName, null, hand));
    }

    public void RaiseRpsChallenge(RpsChallenge challenge) => RpsChallengeReceived?.Invoke(challenge);
    public void RaiseRpsResult(RpsResult result) => RpsResultReceived?.Invoke(result);

    public event Action<MogChallenge>? MogChallengeReceived;
    public event Action<MogResult>? MogResultReceived;

    /// <summary>Wertungen bei <see cref="AnswerMogAsync"/>: Herausforderer, ich.</summary>
    public (MogScore Challenger, MogScore Me) MogScores { get; set; } = (new(50, 50, 50, 50), new(80, 80, 80, 80));

    public Task<MogChallenge> ChallengeMogAsync(string target, string text)
    {
        Record($"ChallengeMog {target} {text}");
        return Task.FromResult(new MogChallenge(Guid.NewGuid(), Me.UserId, Me.DisplayName, null, target, text,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow + Mog.Validity));
    }

    public Task<MogResult> AnswerMogAsync(Guid challengeId, bool accept)
    {
        Record($"AnswerMog {challengeId} {accept}");
        return Task.FromResult(new MogResult(challengeId, accept ? MogEnd.Played : MogEnd.Declined,
            "bob", "Bob", null, accept ? MogScores.Challenger : null, Me.UserId, Me.DisplayName, null, accept ? MogScores.Me : null));
    }

    /// <summary>Wirft bei den Foto-Methoden (z. B. „Server kann das noch nicht“); null = klappt.</summary>
    public Exception? MogPhotoFailure { get; set; }

    public Task<MogChallenge> ChallengeMogWithImageAsync(string target, string text, byte[] image)
    {
        Record($"ChallengeMogWithImage {target} {text} {image.Length}");
        if (MogPhotoFailure is { } failure) return Task.FromException<MogChallenge>(failure);
        return Task.FromResult(new MogChallenge(Guid.NewGuid(), Me.UserId, Me.DisplayName, null, target, text,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow + Mog.Validity) { FromImage = image });
    }

    public Task<MogResult> AnswerMogWithImageAsync(Guid challengeId, byte[] image)
    {
        Record($"AnswerMogWithImage {challengeId} {image.Length}");
        if (MogPhotoFailure is { } failure) return Task.FromException<MogResult>(failure);
        return Task.FromResult(new MogResult(challengeId, MogEnd.Played,
            "bob", "Bob", null, MogScores.Challenger, Me.UserId, Me.DisplayName, null, MogScores.Me) { OpponentImage = image });
    }

    public event Action<CardTableView>? CardTableChanged;
    public event Action<Guid, string>? CardTableClosed;

    /// <summary>Was <see cref="OpenCardTableAsync"/> liefert (Standard: Lobby mit mir und den Eingeladenen).</summary>
    public Func<string[], CardTableView>? OpenCardTable { get; set; }
    /// <summary>Wirft bei allen Kaffeeklatsch-Methoden (z. B. „Server kann das noch nicht“); null = klappt.</summary>
    public Exception? CardFailure { get; set; }

    public Task<CardTableView> OpenCardTableAsync(string[] invited, CardGame game = CardGame.Shedding)
    {
        Record($"OpenCardTable {string.Join(",", invited)}" + (game == CardGame.Shedding ? "" : $" {game}"));
        if (CardFailure is { } failure) return Task.FromException<CardTableView>(failure);
        return Task.FromResult(OpenCardTable?.Invoke(invited) ?? new CardTableView(Guid.NewGuid(), Me.UserId, TablePhase.Lobby,
            [new(Me.UserId, Me.DisplayName, null, true, 0, false, false), .. invited.Select(i => new TableSeat(i, i, null, false, 0, false, false))],
            null, true, null, null, 0, [], false, DateTimeOffset.UtcNow + CardRules.LobbyTime, "", null) { Game = game });
    }

    private Task Card(string call)
    {
        Record(call);
        return CardFailure is { } failure ? Task.FromException(failure) : Task.CompletedTask;
    }

    public Task AnswerCardTableAsync(Guid tableId, bool join) => Card($"AnswerCardTable {tableId} {join}");
    public Task StartCardTableAsync(Guid tableId) => Card($"StartCardTable {tableId}");
    public Task PlayCardAsync(Guid tableId, int cardId, BeanSort? wish, bool lastBean) =>
        Card($"PlayCard {tableId} {cardId} {wish?.ToString() ?? "-"} {lastBean}");
    public Task DrawCardAsync(Guid tableId) => Card($"DrawCard {tableId}");
    public Task PassTurnAsync(Guid tableId) => Card($"PassTurn {tableId}");
    public Task CatchLastBeanAsync(Guid tableId, string userId) => Card($"CatchLastBean {tableId} {userId}");
    public Task LeaveCardTableAsync(Guid tableId) => Card($"LeaveCardTable {tableId}");
    public Task BlackjackMoveAsync(Guid tableId, BlackjackAction action) => Card($"BlackjackMove {tableId} {action}");
    public Task DurakMoveAsync(Guid tableId, DurakMove move) => Card($"DurakMove {tableId} {move.Action} {move.CardId} {move.Target}");
    public Task TicTacToeMoveAsync(Guid tableId, int cell) => Card($"TicTacToeMove {tableId} {cell}");
    public Task SaboteurMoveAsync(Guid tableId, SaboteurMove move) =>
        Card($"SaboteurMove {tableId} {move.Action} {move.Dx},{move.Dy} {move.Target ?? "-"} {move.Vent} {move.Text ?? "-"}");
    public Task SlotMoveAsync(Guid tableId, SlotMove move) => Card($"SlotMove {tableId} {move.Action} {move.Bet}");
    public Task PokerMoveAsync(Guid tableId, PokerMove move) => Card($"PokerMove {tableId} {move.Action} {move.Amount}");

    public event Action<IReadOnlyList<BarOrder>>? DrinksServed;

    /// <summary>Volle Gläser für <see cref="GetBarAsync"/>.</summary>
    public List<BarOrder> Bar { get; } = [];
    /// <summary>Wirft bei den Kaffeebar-Methoden (z. B. „Server hat noch keine Kaffeebar“); null = klappt.</summary>
    public Exception? BarFailure { get; set; }

    public Task<IReadOnlyList<BarOrder>> GetBarAsync()
    {
        Record("GetBar");
        return BarFailure is { } failure ? Task.FromException<IReadOnlyList<BarOrder>>(failure) : Task.FromResult<IReadOnlyList<BarOrder>>([.. Bar]);
    }

    /// <summary>Wie der Server: für sich, für jemanden oder eine Runde für alle in <see cref="RoundFor"/>.</summary>
    public Task<IReadOnlyList<BarOrder>> OrderDrinkAsync(Guid orderId, string forUserId, string drinkId)
    {
        Record($"OrderDrink {forUserId} {drinkId}");
        if (BarFailure is { } failure) return Task.FromException<IReadOnlyList<BarOrder>>(failure);
        var targets = forUserId == BarRules.Round ? RoundFor : [forUserId];
        IReadOnlyList<BarOrder> orders = targets.Select(t => new BarOrder(orderId, t, Me.UserId, Me.DisplayName, drinkId, DateTimeOffset.UtcNow)).ToList();
        return Task.FromResult(orders);
    }

    /// <summary>Wer bei einer Runde etwas bekommt.</summary>
    public string[] RoundFor { get; set; } = [];

    public void RaiseDrinks(params BarOrder[] orders) => DrinksServed?.Invoke(orders);

    public void RaiseCardTable(CardTableView view) => CardTableChanged?.Invoke(view);
    public void RaiseCardTableClosed(Guid tableId, string reason) => CardTableClosed?.Invoke(tableId, reason);

    public void RaiseMogChallenge(MogChallenge challenge) => MogChallengeReceived?.Invoke(challenge);
    public void RaiseMogResult(MogResult result) => MogResultReceived?.Invoke(result);

    /// <summary>Antwort auf die nächste Nachricht; Standard: alle erreicht.</summary>
    public MessageResult? NextMessageResult { get; set; }

    public Task<MessageResult> SendMessageAsync(string[] targets, Emotion emotion, string text, string? gifId = null, byte[]? image = null)
    {
        Record($"SendMessage {string.Join(",", targets)} {emotion} {text}{(gifId is null ? "" : $" gif:{gifId}")}{(image is null ? "" : $" image:{image.Length}")}");
        var result = NextMessageResult ?? new MessageResult([]);
        NextMessageResult = null;
        return Task.FromResult(result);
    }

    /// <summary>Ergebnis der GIF-Suche; null = Server kann keine GIFs.</summary>
    public IReadOnlyList<GifInfo>? Gifs { get; set; } = [new("abc123", "Kaffee")];

    public Task<IReadOnlyList<GifInfo>> SearchGifsAsync(string query)
    {
        Record($"SearchGifs {query}");
        return Gifs is { } gifs ? Task.FromResult(gifs) : Task.FromException<IReadOnlyList<GifInfo>>(new InvalidOperationException("GIFs sind auf diesem Server nicht eingerichtet"));
    }

    public void RaiseMessage(BuddyMessage message) => MessageReceived?.Invoke(message);

    public List<string> Calls { get; } = [];
    public IReadOnlyList<RequestType> Types { get; set; } = RequestType.Defaults;

    /// <summary>Antwort auf den nächsten SendRequest; Standard: Ok mit neuer Id.</summary>
    public SendResult? NextSendResult { get; set; }

    /// <summary>Wird während SendRequest aufgerufen, bevor das Ergebnis zurückkommt (so wie der Server die Zustellstatus vorher schickt).</summary>
    public Action<Guid>? DuringSend { get; set; }

    public Exception? FailNext { get; set; }

    public Task<IReadOnlyList<RequestType>> GetRequestTypesAsync() => Task.FromResult(Types);

    public Task<SendResult> SendRequestAsync(string typeId, string[]? targets)
    {
        Record($"SendRequest {typeId} {(targets is null ? "alle" : string.Join(",", targets))}");
        var result = NextSendResult ?? SendResult.Ok(Guid.NewGuid());
        NextSendResult = null;
        if (result.RequestId is { } id) DuringSend?.Invoke(id);
        return Task.FromResult(result);
    }

    public Task WithdrawRequestAsync(Guid requestId) { Record($"Withdraw {requestId}"); return Task.CompletedTask; }

    public Task RespondAsync(Guid requestId, ResponseKind kind, int? laterMinutes)
    {
        Record($"Respond {requestId} {kind} {laterMinutes}");
        return Task.CompletedTask;
    }

    public Task AcceptLaterAsync(Guid requestId, string responderId) { Record($"AcceptLater {requestId} {responderId}"); return Task.CompletedTask; }

    public Task SetMutedAsync(string buddyId, bool muted) { Record($"SetMuted {buddyId} {muted}"); return Task.CompletedTask; }

    public List<AvatarRecipe> SavedAvatars { get; } = [];

    public Task SaveAvatarAsync(AvatarRecipe recipe)
    {
        Record($"SaveAvatar {recipe.Name}");
        SavedAvatars.Add(recipe);
        return Task.CompletedTask;
    }

    /// <summary>Freigeschaltete Premium-Optionen; RedeemUnlockCodeAsync fügt bei Ok hinzu.</summary>
    public List<string> Unlocks { get; } = [];

    /// <summary>Code → Ergebnis; unbekannte Codes sind ungültig.</summary>
    public Dictionary<string, RedeemResult> Codes { get; } = [];

    public Task<IReadOnlyList<string>> GetUnlocksAsync()
    {
        Record("GetUnlocks");
        return Task.FromResult<IReadOnlyList<string>>([.. Unlocks]);
    }

    public Task<RedeemResult> RedeemUnlockCodeAsync(string code)
    {
        Record($"Redeem {code}");
        var result = Codes.GetValueOrDefault(code) ?? new RedeemResult(RedeemStatus.Invalid, null);
        if (result is { Status: RedeemStatus.Ok, Item: { } item } && !Unlocks.Contains(item)) Unlocks.Add(item);
        return Task.FromResult(result);
    }

    public Task SetDisplayNameAsync(string displayName)
    {
        Record($"SetDisplayName {displayName}");
        Me = Me with { DisplayName = displayName };
        return Task.CompletedTask;
    }

    public Task SetPresenceAsync(PresenceState state) { Record($"SetPresence {state.Kind} {state.Until:O}"); return Task.CompletedTask; }

    private void Record(string call)
    {
        if (FailNext is { } ex)
        {
            FailNext = null;
            throw ex;
        }
        Calls.Add(call);
    }

    public void SetStatus(ConnectionStatus status) { Status = status; StatusChanged?.Invoke(status); }
    public void RaiseBuddies(params BuddyInfo[] buddies) => BuddiesChanged?.Invoke(buddies);
    public void RaiseRequest(BuddyRequest request) => RequestReceived?.Invoke(request);
    public void RaiseWithdrawn(Guid id) => RequestWithdrawn?.Invoke(id);
    public void RaiseStatus(Guid id, string who, DeliveryState state) => RecipientStatus?.Invoke(id, who, state);
    public void RaiseResponse(Guid id, BuddyResponse response) => ResponseReceived?.Invoke(id, response);
    public void RaiseLaterConfirmed(Guid id, DateTimeOffset at, string with) => LaterConfirmed?.Invoke(id, at, with);
    public void RaiseReminder(Guid id, string with, string typeId) => Reminder?.Invoke(id, with, typeId);
}

public sealed class FakeNotifier : ITrayNotifier
{
    public List<(string Title, string Message)> Shown { get; } = [];
    public void Notify(string title, string message) => Shown.Add((title, message));
}

/// <summary>Alle Anfrage-Bausteine verdrahtet wie in der App, mit gefälschter Zeit (UTC = lokale Zeit) und Verbindung.</summary>
public sealed class RequestsFixture : IDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 11, 30, 14, 0, 0, TimeSpan.Zero);

    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "cb-test-" + Guid.NewGuid().ToString("N"));

    public RequestsFixture()
    {
        Time = new FakeTimeProvider(Start);
        Time.SetLocalTimeZone(TimeZoneInfo.Utc);
        Directory = new BuddyDirectory(Connection);
        Types = new RequestTypeCatalog(Connection, NullLogger<RequestTypeCatalog>.Instance);
        Outgoing = new OutgoingRequestStore(Connection, Types, Time);
        Incoming = new IncomingRequestStore(Connection, Time);
        Settings = new AppSettings();
        Mutes = new MuteList(Connection, Settings, new CommandLine("alice", _dataDir, null, false));
        Actions = new UserActions(Notifier, NullLogger<UserActions>.Instance);
        Notifications = new RequestNotifications(Connection, Incoming, Outgoing, Types, Directory,
            new TrayNotificationPresenter(Notifier, Types), Notifier, Time);
        Panel = new ResponsePanelViewModel(Outgoing, Types, Directory, Actions, Time);

        Connection.RaiseBuddies(Buddy("alice", "Alice"), Buddy("bob", "Bob"), Buddy("lisa", "Lisa"), Buddy("otto", "Otto", online: false));
    }

    public FakeBuddyConnection Connection { get; } = new();
    public FakeNotifier Notifier { get; } = new();
    public FakeTimeProvider Time { get; }
    public BuddyDirectory Directory { get; }
    public RequestTypeCatalog Types { get; }
    public OutgoingRequestStore Outgoing { get; }
    public IncomingRequestStore Incoming { get; }
    public AppSettings Settings { get; }
    public MuteList Mutes { get; }
    public UserActions Actions { get; }
    public RequestNotifications Notifications { get; }
    public ResponsePanelViewModel Panel { get; }

    public static BuddyInfo Buddy(string id, string name, bool online = true) =>
        new(id, name, new PresenceState(PresenceKind.Free, null), online, null);

    public BuddyRequest IncomingRequest(string from = "bob", string name = "Bob", string type = "coffee", int minutes = 5) =>
        new(Guid.NewGuid(), type, from, name, null, Time.GetUtcNow(), Time.GetUtcNow().AddMinutes(minutes));

    /// <summary>Verschickt eine Anfrage; die Zustellstatus kommen wie beim Server vor dem Ergebnis.</summary>
    public async Task<Guid> SendAsync(string type = "coffee", string[]? targets = null, params (string Who, DeliveryState State)[] statuses)
    {
        Connection.DuringSend = id => { foreach (var (who, state) in statuses) Connection.RaiseStatus(id, who, state); };
        var result = await Outgoing.SendAsync(type, targets);
        Connection.DuringSend = null;
        return result.RequestId!.Value;
    }

    public void Dispose()
    {
        Outgoing.Dispose();
        Incoming.Dispose();
        if (System.IO.Directory.Exists(_dataDir)) System.IO.Directory.Delete(_dataDir, recursive: true);
    }
}
