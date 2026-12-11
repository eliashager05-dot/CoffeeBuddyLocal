using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace CoffeeBuddy.Server;

/// <summary>
/// Hub für alle Räume. Der Raum ergibt sich beim Verbinden aus dem Raum-Code (<see cref="RoomCodeMiddleware"/>);
/// alles danach – Buddies, Anfragen, Nachrichten – bleibt innerhalb dieses Raums.
/// </summary>
public class BuddyHub(
    RoomStore rooms,
    RoomManager roomManager,
    UnlockStore unlocks,
    IGifSearch gifs,
    IOptions<CoffeeBuddyOptions> options,
    TimeProvider time,
    ILogger<BuddyHub> logger) : Hub<IBuddyClient>, IBuddyHub
{
    private const string UserIdKey = "userId";
    private const string RoomKey = "room";
    private const string FailedCodesKey = "failedCodes";
    private const int MaxFailedCodes = 10;

    private Room CurrentRoom =>
        Context.Items.TryGetValue(RoomKey, out var room) && room is Room r
            ? r
            : throw new HubException("Kein Raum");

    private string CurrentUserId =>
        Context.Items.TryGetValue(UserIdKey, out var id) && id is string s
            ? s
            : throw new HubException("Nicht angemeldet");

    private IBuddyClient RoomClients => Clients.Group(Room.Group(CurrentRoom.Id));

    public async Task<IReadOnlyList<BuddyInfo>> Join(Profile me)
    {
        if (string.IsNullOrWhiteSpace(me.UserId))
            throw new HubException("Benutzer-Id fehlt");

        var room = CurrentRoom;
        Context.Items[UserIdKey] = me.UserId;
        room.Presence.Add(Context.ConnectionId, me, room.Profiles.Upsert(me));
        await Groups.AddToGroupAsync(Context.ConnectionId, Room.UserGroup(room.Id, me.UserId));
        logger.LogInformation("{UserId} angemeldet in Raum {RoomId} ({ConnectionId})", me.UserId, room.Id, Context.ConnectionId);

        var buddies = room.Presence.Snapshot();
        await RoomClients.BuddiesChanged(buddies);
        await room.Requests.DeliverBuffered(me.UserId);
        return buddies;
    }

    public Task<string> Ping() => Task.FromResult($"pong {time.GetUtcNow().UtcDateTime:O}");

    private static readonly string? ServerVersion = AppVersion.Of(typeof(BuddyHub).Assembly);

    public Task<ServerInfo> GetServerInfo() =>
        Task.FromResult(new ServerInfo(ServerVersion, string.IsNullOrWhiteSpace(options.Value.HostName) ? null : options.Value.HostName.Trim()));

    public Task<RoomInfo> GetRoom() =>
        Task.FromResult(new RoomInfo(CurrentRoom.Id, CurrentRoom.Record.Name));

    public Task<IReadOnlyList<RequestType>> GetRequestTypes() =>
        Task.FromResult(options.Value.EffectiveRequestTypes);

    public async Task SetPresence(PresenceState state)
    {
        var room = CurrentRoom;
        room.Presence.SetPresence(CurrentUserId, state);
        await RoomClients.BuddiesChanged(room.Presence.Snapshot());
        await room.Requests.DeliverBuffered(CurrentUserId);
    }

    public Task<SendResult> SendRequest(string typeId, string[]? targets) =>
        CurrentRoom.Requests.SendRequest(CurrentUserId, typeId, targets);

    public Task WithdrawRequest(Guid requestId) => CurrentRoom.Requests.WithdrawRequest(CurrentUserId, requestId);

    public Task Respond(Guid requestId, ResponseKind kind, int? laterMinutes) =>
        CurrentRoom.Requests.Respond(CurrentUserId, requestId, kind, laterMinutes);

    public Task AcceptLater(Guid requestId, string responderId) =>
        CurrentRoom.Requests.AcceptLater(CurrentUserId, requestId, responderId);

    public Task SetMuted(string buddyId, bool muted)
    {
        CurrentRoom.Requests.SetMuted(CurrentUserId, buddyId, muted);
        return Task.CompletedTask;
    }

    public Task<MessageResult> SendMessage(string[] targets, Emotion emotion, string text) =>
        CurrentRoom.Messages.SendMessage(CurrentUserId, targets, emotion, text);

    public Task<MessageResult> SendGifMessage(string[] targets, Emotion emotion, string text, string gifId) =>
        CurrentRoom.Messages.SendMessage(CurrentUserId, targets, emotion, text, gifId);

    public Task<MessageResult> SendImageMessage(string[] targets, Emotion emotion, string text, byte[] image) =>
        CurrentRoom.Messages.SendMessage(CurrentUserId, targets, emotion, text, image: image ?? throw new HubException("Kein Bild"));

    public Task<RpsChallenge> ChallengeRps(string target, RpsHand hand, string text) =>
        CurrentRoom.Games.Challenge(CurrentUserId, target, hand, text);

    public Task<RpsResult> AnswerRps(Guid challengeId, RpsHand? hand) =>
        CurrentRoom.Games.Answer(CurrentUserId, challengeId, hand);

    public Task<MogChallenge> ChallengeMog(string target, string text) =>
        CurrentRoom.Mogs.Challenge(CurrentUserId, target, text);

    public Task<MogResult> AnswerMog(Guid challengeId, bool accept) =>
        CurrentRoom.Mogs.Answer(CurrentUserId, challengeId, accept);

    public Task<MogChallenge> ChallengeMogWithImage(string target, string text, byte[] image) =>
        CurrentRoom.Mogs.Challenge(CurrentUserId, target, text, image ?? []);

    public Task<MogResult> AnswerMogWithImage(Guid challengeId, byte[] image) =>
        CurrentRoom.Mogs.Answer(CurrentUserId, challengeId, accept: true, image ?? []);

    public Task<IReadOnlyList<BarOrder>> GetBar() => Task.FromResult(CurrentRoom.Bar.Snapshot());

    public async Task<IReadOnlyList<BarOrder>> OrderDrink(Guid orderId, string forUserId, string drinkId)
    {
        var served = CurrentRoom.Bar.Order(CurrentUserId, orderId, forUserId, drinkId);
        if (served.Shown.Count > 0) await RoomClients.DrinksServed(served.Shown);
        if (served.Hidden.Count > 0) await Clients.Caller.DrinksServed(served.Hidden);
        return [.. served.Shown, .. served.Hidden];
    }

    public Task<CardTableView> OpenCardTable(string[] invited) => CurrentRoom.Cards.Open(CurrentUserId, invited);

    public Task AnswerCardTable(Guid tableId, bool join) => CurrentRoom.Cards.Answer(CurrentUserId, tableId, join);

    public Task StartCardTable(Guid tableId) => CurrentRoom.Cards.Start(CurrentUserId, tableId);

    public Task PlayCard(Guid tableId, int cardId, BeanSort? wish, bool lastBean) =>
        CurrentRoom.Cards.Play(CurrentUserId, tableId, cardId, wish, lastBean);

    public Task DrawCard(Guid tableId) => CurrentRoom.Cards.Draw(CurrentUserId, tableId);

    public Task PassTurn(Guid tableId) => CurrentRoom.Cards.Pass(CurrentUserId, tableId);

    public Task CatchLastBean(Guid tableId, string userId) => CurrentRoom.Cards.Catch(CurrentUserId, tableId, userId);

    public Task LeaveCardTable(Guid tableId) => CurrentRoom.Cards.Leave(CurrentUserId, tableId);

    public Task<CardTableView> OpenCardTableFor(string[] invited, CardGame game) => CurrentRoom.Cards.Open(CurrentUserId, invited, game);

    public Task BlackjackMove(Guid tableId, BlackjackAction action) => CurrentRoom.Cards.Blackjack(CurrentUserId, tableId, action);

    public Task<CardTableView> OpenGameTable(string[] invited, CardGame game) => CurrentRoom.Cards.Open(CurrentUserId, invited, game);

    public Task DurakMove(Guid tableId, DurakMove move) => CurrentRoom.Cards.Durak(CurrentUserId, tableId, move);

    public Task TicTacToeMove(Guid tableId, int cell) => CurrentRoom.Cards.TicTacToe(CurrentUserId, tableId, cell);

    public Task<CardTableView> OpenSaboteurTable(string[] invited) => CurrentRoom.Cards.Open(CurrentUserId, invited, CardGame.Saboteur);

    public Task SaboteurMove(Guid tableId, SaboteurMove move) => CurrentRoom.Cards.Saboteur(CurrentUserId, tableId, move);

    public Task<CardTableView> OpenSlotTable(string[] invited) => CurrentRoom.Cards.Open(CurrentUserId, invited, CardGame.Slots);

    public Task SlotMove(Guid tableId, SlotMove move) => CurrentRoom.Cards.Slots(CurrentUserId, tableId, move);

    public Task<CardTableView> OpenPokerTable(string[] invited) => CurrentRoom.Cards.Open(CurrentUserId, invited, CardGame.Poker);

    public Task PokerMove(Guid tableId, PokerMove move) => CurrentRoom.Cards.Poker(CurrentUserId, tableId, move);

    public Task<int> GetImageLimit() => Task.FromResult(Images.MaxBytes);

    public Task<IReadOnlyList<GifInfo>> SearchGifs(string query)
    {
        _ = CurrentUserId; // nur Angemeldete
        return gifs.Search(query, Context.ConnectionAborted);
    }

    public async Task SaveAvatar(AvatarRecipe recipe)
    {
        var (room, userId) = (CurrentRoom, CurrentUserId);
        var allowed = AvatarShop.WithoutLocked(recipe ?? new AvatarRecipe(), unlocks.Get(userId));
        room.Presence.SetAvatar(userId, room.Profiles.SaveAvatar(userId, allowed));
        await RoomClients.BuddiesChanged(room.Presence.Snapshot());
    }

    public Task<IReadOnlyList<string>> GetUnlocks() => Task.FromResult(unlocks.Get(CurrentUserId));

    public Task<RedeemResult> RedeemUnlockCode(string code)
    {
        var userId = CurrentUserId;
        // Raten bremsen: nach zu vielen ungültigen Codes auf dieser Verbindung wird gar nicht mehr geprüft.
        var failures = Context.Items.TryGetValue(FailedCodesKey, out var f) && f is int n ? n : 0;
        if (failures >= MaxFailedCodes) return Task.FromResult(new RedeemResult(RedeemStatus.Invalid, null));
        var result = unlocks.Redeem(userId, code);
        if (result.Status != RedeemStatus.Ok) Context.Items[FailedCodesKey] = failures + 1;
        return Task.FromResult(result);
    }

    public override async Task OnConnectedAsync()
    {
        var record = Context.GetHttpContext() is { } http ? rooms.Find(http.Request) : null;
        if (record is null)
        {
            logger.LogWarning("Verbindung {ConnectionId} ohne gültigen Raum-Code", Context.ConnectionId);
            Context.Abort();
            return;
        }
        Context.Items[RoomKey] = roomManager.Get(record);
        // Schon vor Join im Raum: Buddy-Änderungen kommen an jede Verbindung mit gültigem Code.
        await Groups.AddToGroupAsync(Context.ConnectionId, Room.Group(record.Id));
        logger.LogInformation("Verbindung {ConnectionId} geöffnet (Raum {RoomId})", Context.ConnectionId, record.Id);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        logger.LogInformation("Verbindung {ConnectionId} getrennt", Context.ConnectionId);
        if (Context.Items.TryGetValue(RoomKey, out var r) && r is Room room
            && Context.Items.TryGetValue(UserIdKey, out var id) && id is string userId
            && room.Presence.Remove(Context.ConnectionId, userId))
            await Clients.Group(Room.Group(room.Id)).BuddiesChanged(room.Presence.Snapshot());
        await base.OnDisconnectedAsync(exception);
    }
}
