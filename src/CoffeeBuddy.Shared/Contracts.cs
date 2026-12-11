namespace CoffeeBuddy.Shared;

/// <summary>Eigenes Profil; UserId = Windows-Benutzername klein geschrieben.</summary>
public record Profile(string UserId, string DisplayName);

public enum PresenceKind { Free, Busy, DoNotDisturb, Away }

public record PresenceState(PresenceKind Kind, DateTimeOffset? Until);

public record BuddyInfo(string UserId, string DisplayName, PresenceState Presence, bool Online, AvatarRecipe? Avatar);

/// <summary>Anfragetyp; Ids gleich den ITEMS-Ids in rig.js.</summary>
public record RequestType(string Id, string Label, string Verb, int ValidityMinutes)
{
    /// <summary>Getränke-Typ: statt Wasser kommt das Lieblingsgetränk des Absenders (<see cref="AvatarRecipe.Drink"/>).</summary>
    public const string DrinkId = "water";

    public static IReadOnlyList<RequestType> Defaults { get; } =
    [
        new("coffee", "Kaffee", "will Kaffee!", 5),
        new("water", "Wasser", "will Wasser!", 5),
        new("cigarette", "Zigarette", "will eine rauchen!", 5),
        new("lunch", "Mittagessen", "will Mittagessen!", 15),
    ];

    /// <summary>
    /// So, wie ihn der Absender meint: beim Getränke-Typ mit dessen Lieblingsgetränk („Bier“, „will Bier!“).
    /// Ist das Wasser (oder unbekannt), bleibt der Typ, wie der Server ihn liefert.
    /// </summary>
    public RequestType For(AvatarRecipe? sender) =>
        Id == DrinkId && DrinkOf(sender) is { Id: not DrinkId } drink
            ? this with { Label = drink.Label, Verb = $"will {drink.Label}!" }
            : this;

    /// <summary>Gegenstand in der Hand: beim Getränke-Typ das Lieblingsgetränk, sonst die Typ-Id.</summary>
    public static string ItemOf(string typeId, AvatarRecipe? sender) =>
        typeId == DrinkId && DrinkOf(sender) is { } drink ? drink.Id : typeId;

    private static AvatarOption? DrinkOf(AvatarRecipe? sender) =>
        sender?.Drink is { } id ? AvatarCatalog.Drinks.FirstOrDefault(d => d.Id == id) : null;
}

public record BuddyRequest(
    Guid Id,
    string TypeId,
    string FromUserId,
    string FromDisplayName,
    AvatarRecipe? FromAvatar,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt);

public enum ResponseKind { Accept, Decline, Later }

/// <param name="ResponderAvatar">Avatar des Antwortgebers, damit der Absender ihn zeigen kann; ältere Server schicken keinen.</param>
public record BuddyResponse(string ResponderId, ResponseKind Kind, int? LaterMinutes, DateTimeOffset At,
    AvatarRecipe? ResponderAvatar = null);

/// <summary>Zustellstatus je Empfänger. Stummgeschaltet erscheint dem Absender als <see cref="Delivered"/>.</summary>
public enum DeliveryState { Delivered, Buffered, Away, Expired }

public enum SendStatus { Ok, Cooldown }

public record SendResult(SendStatus Status, Guid? RequestId, TimeSpan? Remaining)
{
    public static SendResult Ok(Guid requestId) => new(SendStatus.Ok, requestId, null);
    public static SendResult Cooldown(TimeSpan remaining) => new(SendStatus.Cooldown, null, remaining);
}

/// <summary>Gefühl einer Nachricht; der Avatar des Absenders spielt die passende Animation.</summary>
/// <remarks><see cref="Spin"/> ist ein Easter Egg: nicht im Dialog, der Empfänger spielt es bei einem bestimmten Nachrichtentext.</remarks>
public enum Emotion { Happy, Sad, Wave, Backflip, Karate, Dance, Spin }

/// <summary>Kurze Nachricht an bestimmte Buddies, vom Avatar des Absenders mit einer <see cref="Emotion"/> überbracht.</summary>
public record BuddyMessage(
    Guid Id,
    string FromUserId,
    string FromDisplayName,
    AvatarRecipe? FromAvatar,
    Emotion Emotion,
    string Text,
    DateTimeOffset At,
    string? GifId = null,
    byte[]? Image = null)
{
    public const int MaxTextLength = 140;
}

/// <summary>Hand bei Schere, Stein, Papier.</summary>
public enum RpsHand { Rock, Paper, Scissors }

/// <summary>Wie eine Herausforderung endete.</summary>
public enum RpsEnd { Played, Declined, Expired }

/// <summary>
/// Herausforderung zu Schere, Stein, Papier, wie sie der Herausgeforderte bekommt: ohne die Hand des Herausforderers,
/// die kennt nur der Server, bis beide gewählt haben.
/// </summary>
public record RpsChallenge(
    Guid Id,
    string FromUserId,
    string FromDisplayName,
    AvatarRecipe? FromAvatar,
    string ToUserId,
    string Text,
    DateTimeOffset At,
    DateTimeOffset ExpiresAt);

/// <summary>Ausgang einer Herausforderung; geht an den Herausforderer, der Herausgeforderte bekommt ihn als Antwort.</summary>
/// <param name="OpponentHand">null, wenn abgelehnt oder abgelaufen.</param>
public record RpsResult(
    Guid ChallengeId,
    RpsEnd End,
    string ChallengerId,
    string ChallengerDisplayName,
    AvatarRecipe? ChallengerAvatar,
    RpsHand ChallengerHand,
    string OpponentId,
    string OpponentDisplayName,
    AvatarRecipe? OpponentAvatar,
    RpsHand? OpponentHand)
{
    /// <summary>Wer gewonnen hat; null bei Unentschieden oder wenn nicht gespielt wurde.</summary>
    public string? WinnerId => OpponentHand is not { } other ? null
        : Rps.Beats(ChallengerHand, other) ? ChallengerId
        : Rps.Beats(other, ChallengerHand) ? OpponentId
        : null;
}

/// <summary>Regeln von Schere, Stein, Papier.</summary>
public static class Rps
{
    /// <summary>So lange kann der Herausgeforderte antworten.</summary>
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(3);

    /// <summary>Offene Herausforderungen je Herausforderer, damit niemand mit Herausforderungen flutet.</summary>
    public const int MaxOpenPerChallenger = 5;

    /// <summary>Stein schlägt Schere, Schere schlägt Papier, Papier schlägt Stein.</summary>
    public static bool Beats(RpsHand a, RpsHand b) =>
        (a, b) is (RpsHand.Rock, RpsHand.Scissors) or (RpsHand.Scissors, RpsHand.Paper) or (RpsHand.Paper, RpsHand.Rock);
}

/// <summary>Wie ein Mogg-Battle endete.</summary>
public enum MogEnd { Played, Declined, Expired }

/// <summary>Herausforderung zum Mogg-Battle: Jawline und Seitenprofil der Avatare werden (mit wissenschaftlicher Strenge) verglichen.</summary>
public record MogChallenge(
    Guid Id,
    string FromUserId,
    string FromDisplayName,
    AvatarRecipe? FromAvatar,
    string ToUserId,
    string Text,
    DateTimeOffset At,
    DateTimeOffset ExpiresAt)
{
    /// <summary>Foto statt Avatar (<see cref="Images"/>); null = es tritt der Avatar an.</summary>
    public byte[]? FromImage { get; init; }
}

/// <summary>Wertung eines Avatars im Mogg-Battle, je Kategorie in Zehnteln von 1,0 bis 10,0.</summary>
public record MogScore(int Jawline, int Profile, int HunterEyes, int Aura)
{
    public int Total => Jawline + Profile + HunterEyes + Aura;
}

/// <summary>Ausgang eines Mogg-Battles; geht an den Herausforderer, der Herausgeforderte bekommt ihn als Antwort.</summary>
/// <param name="ChallengerScore">null, wenn abgelehnt oder abgelaufen (wie <paramref name="OpponentScore"/>).</param>
public record MogResult(
    Guid ChallengeId,
    MogEnd End,
    string ChallengerId,
    string ChallengerDisplayName,
    AvatarRecipe? ChallengerAvatar,
    MogScore? ChallengerScore,
    string OpponentId,
    string OpponentDisplayName,
    AvatarRecipe? OpponentAvatar,
    MogScore? OpponentScore)
{
    /// <summary>Foto, mit dem der Herausforderer antritt (nur wenn gespielt); null = sein Avatar.</summary>
    public byte[]? ChallengerImage { get; init; }

    /// <summary>Foto, mit dem der Herausgeforderte antritt (nur wenn gespielt); null = sein Avatar.</summary>
    public byte[]? OpponentImage { get; init; }

    /// <summary>Wer moggt; null bei Gleichstand oder wenn nicht gespielt wurde.</summary>
    public string? WinnerId => (ChallengerScore, OpponentScore) is ({ } c, { } o) && c.Total != o.Total
        ? (c.Total > o.Total ? ChallengerId : OpponentId)
        : null;
}

/// <summary>Regeln des Mogg-Battles.</summary>
public static class Mog
{
    /// <summary>So lange kann der Herausgeforderte antworten.</summary>
    public static readonly TimeSpan Validity = TimeSpan.FromMinutes(3);

    /// <summary>Offene Herausforderungen je Herausforderer.</summary>
    public const int MaxOpenPerChallenger = 5;

    public const int Min = 10, Max = 100;

    /// <summary>
    /// Vermisst einen Avatar: vor allem Tagesform (Zufall), dazu ein paar Boni aus dem Aussehen –
    /// ein Bart betont die Jawline, eine Tolle das Seitenprofil, eine Sonnenbrille macht Hunter-Eyes, eine Krone Aura.
    /// Fotos (und fehlende Avatare) werden ohne Boni vermessen: <paramref name="avatar"/> = null.
    /// </summary>
    public static MogScore Measure(AvatarRecipe? avatar, Random random)
    {
        var a = avatar ?? new AvatarRecipe();
        int Roll(int bonus) => Math.Clamp(random.Next(35, 96) + bonus, Min, Max);
        return new MogScore(
            Jawline: Roll(JawlineBonus(a.Beard)),
            Profile: Roll(ProfileBonus(a.Hair)),
            HunterEyes: Roll(EyesBonus(a.Glasses)),
            Aura: Roll(AuraBonus(a.Hat)));
    }

    private static int JawlineBonus(string beard) => beard switch
    {
        "full" or "chinstrap" or "vandyke" or "viking" or "longbeard" => 8,
        "stubble" or "goatee" or "soulpatch" => 5,
        "none" => 0,
        _ => 2,
    };

    private static int ProfileBonus(string hair) => hair switch
    {
        "quiff" or "undercut" or "topknot" or "mohawk" => 8,
        "sidepart" or "buzz" or "curtains" or "spiky" => 5,
        "bowl" or "mullet" => -5,
        _ => 0,
    };

    private static int EyesBonus(string glasses) => glasses switch
    {
        "sun" or "aviator" or "visor" => 8,
        "monocle" or "patch" => 5,
        "heart" or "anaglyph" or "pixel" => -5,
        _ => 0,
    };

    private static int AuraBonus(string hat) => hat switch
    {
        "crown" or "halo" or "tophat" => 8,
        "cowboy" or "viking" or "wizard" or "pirate" => 5,
        "propeller" or "party" => -5,
        _ => 0,
    };
}

/// <summary>GIF aus der Giphy-Suche; Bilder kommen immer direkt von Giphy, verschickt wird nur die Id.</summary>
public record GifInfo(string Id, string Title);

/// <summary>Giphy-Ids und die festen Bild-Adressen dazu (keine beliebigen URLs, damit Empfänger nur bei Giphy laden).</summary>
public static class Gifs
{
    public const int MaxIdLength = 64;
    public const int MaxQueryLength = 50;

    public static bool IsValidId(string? id) =>
        id is { Length: > 0 and <= MaxIdLength } && id.All(char.IsAsciiLetterOrDigit);

    /// <summary>Animiert, 200 px breit: Sprechblase beim Empfänger.</summary>
    public static Uri Url(string id) => new($"https://media.giphy.com/media/{Checked(id)}/200w.gif");

    /// <summary>Animiert, 100 px breit: Kacheln im Nachrichten-Dialog.</summary>
    public static Uri PreviewUrl(string id) => new($"https://media.giphy.com/media/{Checked(id)}/100w.gif");

    private static string Checked(string id) => IsValidId(id) ? id : throw new ArgumentException("Ungültige GIF-Id", nameof(id));
}

/// <summary>
/// Bilder vom eigenen PC in Nachrichten (<see cref="BuddyMessage.Image"/>): nur PNG, JPEG und GIF, höchstens
/// <see cref="MaxBytes"/>. Der Client verkleinert größere Bilder vor dem Senden; der Server prüft nur Größe und Format.
/// </summary>
public static class Images
{
    public const int MaxBytes = 400 * 1024;

    /// <summary>„png“, „jpeg“ oder „gif“ an den ersten Bytes erkannt; sonst null.</summary>
    public static string? Format(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return "png";
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "jpeg";
        if (data.StartsWith("GIF87a"u8) || data.StartsWith("GIF89a"u8)) return "gif";
        return null;
    }

    public static bool IsValid(byte[]? data) => data is { Length: > 0 and <= MaxBytes } && Format(data) is not null;
}

/// <summary>Ergebnis einer Nachricht: wer sie nicht bekommen hat (offline, abwesend, „Nicht stören“). Stumm zählt als erreicht.</summary>
public record MessageResult(IReadOnlyList<string> NotReached);

public static class HubRoutes
{
    public const string Buddy = "/hub";
    /// <summary>Raum-Code (früher Team-Schlüssel); bestimmt, in welchem Raum die Verbindung landet.</summary>
    public const string RoomCodeHeader = "X-CoffeeBuddy-Key";
}

/// <summary>HTTP-Endpunkte für Räume (Gruppen).</summary>
public static class RoomRoutes
{
    /// <summary>POST <see cref="CreateRoomRequest"/> → <see cref="CreatedRoom"/>.</summary>
    public const string Rooms = "/rooms";
    /// <summary>GET mit Header <see cref="HubRoutes.RoomCodeHeader"/> → <see cref="RoomInfo"/> oder 401.
    /// Ohne Code: der offene Bereich (<see cref="LobbyName"/>), sofern der Server einen hat.</summary>
    public const string Current = "/rooms/current";
    /// <summary>Nur nötig, wenn der Server das Erstellen von Räumen mit einem Schlüssel schützt.</summary>
    public const string CreateKeyHeader = "X-CoffeeBuddy-Create-Key";
    public const int MaxNameLength = 40;
    /// <summary>Id des offenen Bereichs ohne Code.</summary>
    public const string LobbyId = "lobby";
    /// <summary>Name des offenen Bereichs ohne Code: alle auf dem Server, die keinen eigenen Raum gewählt haben.</summary>
    public const string LobbyName = "Alle";
}

public record CreateRoomRequest(string Name);

public record RoomInfo(string Id, string Name);

/// <summary>Antwort beim Erstellen; den <see cref="Code"/> gibt es nur hier im Klartext.</summary>
public record CreatedRoom(string Id, string Name, string Code);

public interface IBuddyHub
{
    Task<IReadOnlyList<BuddyInfo>> Join(Profile me);
    /// <summary>"pong &lt;serverzeit&gt;" für den Verbindungstest.</summary>
    Task<string> Ping();
    /// <summary>
    /// Version und (Team-Code/lokales Netzwerk) Name des Gastgebers. Ältere Server als <see cref="AppVersion.ServerInfoSince"/>
    /// kennen die Methode nicht – auch das sagt etwas.
    /// </summary>
    Task<ServerInfo> GetServerInfo();
    /// <summary>Raum dieser Verbindung.</summary>
    Task<RoomInfo> GetRoom();
    Task<IReadOnlyList<RequestType>> GetRequestTypes();
    Task SetPresence(PresenceState state);
    /// <param name="targets">null = alle</param>
    Task<SendResult> SendRequest(string typeId, string[]? targets);
    Task WithdrawRequest(Guid requestId);
    Task Respond(Guid requestId, ResponseKind kind, int? laterMinutes);
    Task AcceptLater(Guid requestId, string responderId);
    Task SetMuted(string buddyId, bool muted);
    /// <summary>Speichert das Rezept; nicht freigeschaltete Optionen (<see cref="AvatarShop"/>) ersetzt der Server durch den Standard.</summary>
    Task SaveAvatar(AvatarRecipe recipe);
    /// <summary>Ids der freigeschalteten Premium-Optionen des angemeldeten Nutzers.</summary>
    Task<IReadOnlyList<string>> GetUnlocks();
    /// <summary>Löst einen Freischalt-Code ein („XXXX-XXXX-XXXX-XXXX“, Groß-/Kleinschreibung und Bindestriche egal).</summary>
    Task<RedeemResult> RedeemUnlockCode(string code);
    /// <summary>Nachricht an bestimmte Buddies (mindestens einer); Text darf leer sein, höchstens <see cref="BuddyMessage.MaxTextLength"/> Zeichen.</summary>
    Task<MessageResult> SendMessage(string[] targets, Emotion emotion, string text);
    /// <summary>Wie <see cref="SendMessage"/>, mit GIF (<see cref="GifInfo.Id"/>); eigene Methode, damit ältere Clients und Server nicht brechen.</summary>
    Task<MessageResult> SendGifMessage(string[] targets, Emotion emotion, string text, string gifId);
    /// <summary>Wie <see cref="SendMessage"/>, mit Bild (<see cref="Images"/>); eigene Methode, damit ältere Clients und Server nicht brechen.</summary>
    Task<MessageResult> SendImageMessage(string[] targets, Emotion emotion, string text, byte[] image);
    /// <summary>Größte Bilddatei, die der Server annimmt (<see cref="Images.MaxBytes"/>). Ältere Server kennen die Methode nicht.</summary>
    Task<int> GetImageLimit();
    /// <summary>GIF-Suche über Giphy; leere Suche = gerade beliebte. Fehler, wenn der Server keinen Giphy-Key hat.</summary>
    Task<IReadOnlyList<GifInfo>> SearchGifs(string query);
    /// <summary>
    /// Fordert einen Buddy zu Schere, Stein, Papier heraus; die eigene Hand ist schon gewählt. Wirft, wenn er gerade nicht
    /// erreichbar ist. Das Ergebnis kommt später über <see cref="IBuddyClient.ReceiveRpsResult"/>.
    /// </summary>
    /// <param name="text">Optionale Nachricht dazu, höchstens <see cref="BuddyMessage.MaxTextLength"/> Zeichen.</param>
    Task<RpsChallenge> ChallengeRps(string target, RpsHand hand, string text);
    /// <summary>Herausforderung annehmen (mit Hand) oder ablehnen (null); liefert den Ausgang.</summary>
    Task<RpsResult> AnswerRps(Guid challengeId, RpsHand? hand);
    /// <summary>
    /// Fordert einen Buddy zum Mogg-Battle heraus. Wirft, wenn er gerade nicht erreichbar ist.
    /// Das Ergebnis kommt später über <see cref="IBuddyClient.ReceiveMogResult"/>.
    /// </summary>
    /// <param name="text">Optionale Kampfansage, höchstens <see cref="BuddyMessage.MaxTextLength"/> Zeichen.</param>
    Task<MogChallenge> ChallengeMog(string target, string text);
    /// <summary>Mogg-Battle annehmen oder kneifen; liefert den Ausgang (angenommen: mit Wertung beider).</summary>
    Task<MogResult> AnswerMog(Guid challengeId, bool accept);
    /// <summary>
    /// Wie <see cref="ChallengeMog"/>, aber mit Foto statt Avatar (<see cref="Images"/>); eigene Methode, damit ältere
    /// Clients und Server nicht brechen.
    /// </summary>
    Task<MogChallenge> ChallengeMogWithImage(string target, string text, byte[] image);
    /// <summary>Mogg-Battle mit Foto statt Avatar annehmen (<see cref="Images"/>).</summary>
    Task<MogResult> AnswerMogWithImage(Guid challengeId, byte[] image);

    /// <summary>
    /// Kaffeeklatsch: Tisch eröffnen und Buddies einladen (wer nicht erreichbar ist oder schon an einem Tisch sitzt,
    /// bleibt weg; wirft, wenn niemand erreichbar ist). Liefert die eigene Ansicht.
    /// </summary>
    Task<CardTableView> OpenCardTable(string[] invited);
    /// <summary>Einladung annehmen (mitspielen) oder ablehnen.</summary>
    Task AnswerCardTable(Guid tableId, bool join);
    /// <summary>Nur der Gastgeber, sobald mindestens <see cref="CardRules.MinPlayers"/> dabei sind.</summary>
    Task StartCardTable(Guid tableId);
    /// <param name="wish">Bei Wunschkarten die gewünschte Sorte.</param>
    /// <param name="lastBean">„Letzte Bohne!“ gerufen (Pflicht, wenn danach nur noch eine Karte übrig ist).</param>
    Task PlayCard(Guid tableId, int cardId, BeanSort? wish, bool lastBean);
    /// <summary>Eine Karte ziehen (einmal je Zug); danach ausspielen oder <see cref="PassTurn"/>.</summary>
    Task DrawCard(Guid tableId);
    Task PassTurn(Guid tableId);
    /// <summary>Jemanden erwischen, der „Letzte Bohne!“ vergessen hat: er zieht <see cref="CardRules.CatchPenalty"/> Karten.</summary>
    Task CatchLastBean(Guid tableId, string userId);
    Task LeaveCardTable(Guid tableId);
    /// <summary>Wie <see cref="OpenCardTable"/>, mit Wahl des Spiels (eigene Methode für ältere Server).</summary>
    Task<CardTableView> OpenCardTableFor(string[] invited, CardGame game);
    /// <summary>Blackjack: ziehen, bleiben, verdoppeln oder (nach der Abrechnung) die nächste Runde geben lassen.</summary>
    Task BlackjackMove(Guid tableId, BlackjackAction action);
    /// <summary>Wie <see cref="OpenCardTableFor"/>; eigene Methode, damit ältere Server Durak und Tic-Tac-Toe verständlich ablehnen.</summary>
    Task<CardTableView> OpenGameTable(string[] invited, CardGame game);
    /// <summary>Durak: angreifen/beilegen, schlagen, aufnehmen, fertig.</summary>
    Task DurakMove(Guid tableId, DurakMove move);
    /// <summary>Tic-Tac-Toe: Feld 0–8 setzen oder <see cref="TicTacToeRules.Rematch"/>.</summary>
    Task TicTacToeMove(Guid tableId, int cell);
    /// <summary>Saboteur-Tisch eröffnen (eigene Methode, damit ältere Server verständlich ablehnen).</summary>
    Task<CardTableView> OpenSaboteurTable(string[] invited);
    /// <summary>Saboteur: laufen, Aufgabe, koffeinfrei machen, melden, Glocke, Lüftung, abstimmen, Chat.</summary>
    Task SaboteurMove(Guid tableId, SaboteurMove move);
    /// <summary>Spielautomaten-Tisch eröffnen, auch ohne Einladungen (eigene Methode, damit ältere Server verständlich ablehnen).</summary>
    Task<CardTableView> OpenSlotTable(string[] invited);
    /// <summary>Spielautomat: drehen, Einsatz, einsammeln, Risiko.</summary>
    Task SlotMove(Guid tableId, SlotMove move);
    /// <summary>Pokertisch eröffnen (eigene Methode, damit ältere Server verständlich ablehnen).</summary>
    Task<CardTableView> OpenPokerTable(string[] invited);
    /// <summary>Poker: passen, schieben, mitgehen, erhöhen, all-in.</summary>
    Task PokerMove(Guid tableId, PokerMove move);

    /// <summary>Kaffeebar: wer gerade was in der Hand hat (volle Gläser im Raum).</summary>
    Task<IReadOnlyList<BarOrder>> GetBar();
    /// <summary>
    /// Kaffeebar: Getränk von der Karte (<see cref="BarRules.Menu"/>) bestellen – für sich, für jemanden, der online ist,
    /// oder eine Runde für alle (<see cref="BarRules.Round"/>). Alle im Raum bekommen <see cref="IBuddyClient.DrinksServed"/>.
    /// </summary>
    Task<IReadOnlyList<BarOrder>> OrderDrink(Guid orderId, string forUserId, string drinkId);
}

public interface IBuddyClient
{
    Task BuddiesChanged(IReadOnlyList<BuddyInfo> buddies);
    Task ReceiveRequest(BuddyRequest request);
    Task RequestWithdrawn(Guid requestId);
    Task RecipientStatus(Guid requestId, string recipientId, DeliveryState state);
    Task ReceiveResponse(Guid requestId, BuddyResponse response);
    Task LaterConfirmed(Guid requestId, DateTimeOffset at, string withId);
    Task Reminder(Guid requestId, string withId, string typeId);
    Task ReceiveMessage(BuddyMessage message);
    Task ReceiveRpsChallenge(RpsChallenge challenge);
    /// <summary>An den Herausforderer: gespielt, abgelehnt oder abgelaufen.</summary>
    Task ReceiveRpsResult(RpsResult result);
    Task ReceiveMogChallenge(MogChallenge challenge);
    /// <summary>An den Herausforderer: gespielt, gekniffen oder abgelaufen.</summary>
    Task ReceiveMogResult(MogResult result);
    /// <summary>Kaffeeklatsch: Einladung oder neuer Stand eines Tisches, an dem ich sitze.</summary>
    Task CardTableChanged(CardTableView view);
    /// <summary>Der Tisch ist für mich zu (abgesagt, ohne mich gestartet, verschlafen …).</summary>
    Task CardTableClosed(Guid tableId, string reason);
    /// <summary>Kaffeebar: jemand hat bestellt (für sich, für jemanden oder eine Runde).</summary>
    Task DrinksServed(IReadOnlyList<BarOrder> orders);
}
