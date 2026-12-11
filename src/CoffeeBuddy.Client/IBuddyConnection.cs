using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client;

/// <summary>
/// Sicht der Features auf die Server-Verbindung (<see cref="BuddyConnection"/>); in Tests durch eine Fälschung ersetzt.
/// Events kommen auf einem Hintergrund-Thread.
/// </summary>
public interface IBuddyConnection
{
    Profile Me { get; }
    ConnectionStatus Status { get; }

    event Action<ConnectionStatus>? StatusChanged;
    event Action<IReadOnlyList<BuddyInfo>>? BuddiesChanged;
    event Action<BuddyRequest>? RequestReceived;
    event Action<Guid>? RequestWithdrawn;
    event Action<Guid, string, DeliveryState>? RecipientStatus;
    event Action<Guid, BuddyResponse>? ResponseReceived;
    event Action<Guid, DateTimeOffset, string>? LaterConfirmed;
    event Action<Guid, string, string>? Reminder;
    event Action<BuddyMessage>? MessageReceived;
    /// <summary>Jemand fordert mich zu Schere, Stein, Papier heraus.</summary>
    event Action<RpsChallenge>? RpsChallengeReceived;
    /// <summary>Ausgang einer eigenen Herausforderung (gespielt, abgelehnt, abgelaufen).</summary>
    event Action<RpsResult>? RpsResultReceived;
    /// <summary>Jemand fordert mich zum Mogg-Battle heraus.</summary>
    event Action<MogChallenge>? MogChallengeReceived;
    /// <summary>Ausgang einer eigenen Mogg-Herausforderung (gespielt, gekniffen, abgelaufen).</summary>
    event Action<MogResult>? MogResultReceived;
    /// <summary>Kaffeeklatsch: Einladung oder neuer Stand eines Tisches.</summary>
    event Action<CardTableView>? CardTableChanged;
    /// <summary>Kaffeeklatsch: der Tisch ist für mich zu (Id, Grund).</summary>
    event Action<Guid, string>? CardTableClosed;
    /// <summary>Kaffeebar: jemand hat bestellt (für sich, für jemanden oder eine Runde).</summary>
    event Action<IReadOnlyList<BarOrder>>? DrinksServed;

    Task<IReadOnlyList<RequestType>> GetRequestTypesAsync();
    /// <param name="targets">null = alle</param>
    Task<SendResult> SendRequestAsync(string typeId, string[]? targets);
    Task WithdrawRequestAsync(Guid requestId);
    Task RespondAsync(Guid requestId, ResponseKind kind, int? laterMinutes);
    Task AcceptLaterAsync(Guid requestId, string responderId);
    Task SetMutedAsync(string buddyId, bool muted);
    Task SaveAvatarAsync(AvatarRecipe recipe);
    /// <summary>Freigeschaltete Premium-Optionen (<see cref="AvatarShop"/>).</summary>
    Task<IReadOnlyList<string>> GetUnlocksAsync();
    Task<RedeemResult> RedeemUnlockCodeAsync(string code);
    /// <param name="gifId">Optional: GIF aus <see cref="SearchGifsAsync"/>.</param>
    /// <param name="image">Optional: Bild (<see cref="Images"/>), statt GIF. Wirft, wenn der Server keine Bilder kann.</param>
    Task<MessageResult> SendMessageAsync(string[] targets, Emotion emotion, string text, string? gifId = null, byte[]? image = null);
    /// <summary>GIF-Suche über den Server (Giphy); leer = gerade beliebte. Wirft, wenn der Server keine GIFs kann.</summary>
    Task<IReadOnlyList<GifInfo>> SearchGifsAsync(string query);
    /// <summary>Schere, Stein, Papier: Herausforderung mit schon gewählter Hand. Wirft, wenn der Buddy nicht erreichbar ist oder der Server das Spiel nicht kennt.</summary>
    Task<RpsChallenge> ChallengeRpsAsync(string target, RpsHand hand, string text);
    /// <summary>Herausforderung beantworten (Hand) oder ablehnen (null); liefert den Ausgang.</summary>
    Task<RpsResult> AnswerRpsAsync(Guid challengeId, RpsHand? hand);
    /// <summary>Mogg-Battle: Herausforderung. Wirft, wenn der Buddy nicht erreichbar ist oder der Server das Spiel nicht kennt.</summary>
    Task<MogChallenge> ChallengeMogAsync(string target, string text);
    /// <summary>Mogg-Battle annehmen oder kneifen; liefert den Ausgang.</summary>
    Task<MogResult> AnswerMogAsync(Guid challengeId, bool accept);
    /// <summary>Mogg-Battle mit Foto statt Avatar; wirft verständlich, wenn der Server das noch nicht kann.</summary>
    Task<MogChallenge> ChallengeMogWithImageAsync(string target, string text, byte[] image);
    /// <summary>Mogg-Battle mit Foto statt Avatar annehmen.</summary>
    Task<MogResult> AnswerMogWithImageAsync(Guid challengeId, byte[] image);
    /// <summary>Kaffeeklatsch: Tisch eröffnen und einladen; wirft verständlich, wenn der Server das Spiel nicht kennt.</summary>
    Task<CardTableView> OpenCardTableAsync(string[] invited, CardGame game = CardGame.Shedding);
    Task AnswerCardTableAsync(Guid tableId, bool join);
    Task StartCardTableAsync(Guid tableId);
    Task PlayCardAsync(Guid tableId, int cardId, BeanSort? wish, bool lastBean);
    Task DrawCardAsync(Guid tableId);
    Task PassTurnAsync(Guid tableId);
    Task CatchLastBeanAsync(Guid tableId, string userId);
    Task LeaveCardTableAsync(Guid tableId);
    /// <summary>Blackjack am Kaffeeklatsch-Tisch: ziehen, bleiben, verdoppeln, nächste Runde.</summary>
    Task BlackjackMoveAsync(Guid tableId, BlackjackAction action);
    /// <summary>Durak: angreifen/beilegen, schlagen, aufnehmen, fertig.</summary>
    Task DurakMoveAsync(Guid tableId, DurakMove move);
    /// <summary>Tic-Tac-Toe: Feld 0–8 oder <see cref="TicTacToeRules.Rematch"/>.</summary>
    Task TicTacToeMoveAsync(Guid tableId, int cell);
    /// <summary>Saboteur: laufen, Aufgabe, Sabotage, melden, Glocke, Lüftung, abstimmen, Chat.</summary>
    Task SaboteurMoveAsync(Guid tableId, SaboteurMove move);
    /// <summary>Bohnenrausch: drehen, Einsatz, einsammeln, Risiko.</summary>
    Task SlotMoveAsync(Guid tableId, SlotMove move);
    /// <summary>Poker: passen, schieben, mitgehen, erhöhen, all-in.</summary>
    Task PokerMoveAsync(Guid tableId, PokerMove move);
    /// <summary>Kaffeebar: volle Gläser; wirft verständlich, wenn der Server noch keine Kaffeebar hat.</summary>
    Task<IReadOnlyList<BarOrder>> GetBarAsync();
    /// <summary>Kaffeebar: bestellen für sich, für jemanden oder eine Runde (<see cref="BarRules.Round"/>).</summary>
    Task<IReadOnlyList<BarOrder>> OrderDrinkAsync(Guid orderId, string forUserId, string drinkId);
    /// <summary>Ändert den Anzeigenamen; ist die Verbindung offen, meldet sich der Client damit neu an.</summary>
    Task SetDisplayNameAsync(string displayName);
    Task SetPresenceAsync(PresenceState state);
}
