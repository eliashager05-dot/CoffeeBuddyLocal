namespace CoffeeBuddy.Shared;

/// <summary>Kaffeeklatsch: die vier Sorten (Farben) der Karten.</summary>
public enum BeanSort { Espresso, Cappuccino, Matcha, Chai }

/// <summary>
/// Art einer Karte: Zahl, „Kaffeepause“ (der Nächste setzt aus), „Kehrtwende“ (Richtung wechselt), „Doppelter Shot“
/// (der Nächste zieht 2 und setzt aus), „Barista-Wahl“ (Sorte wünschen) und „Vierfach-Shot“ (wünschen, der Nächste zieht 4).
/// </summary>
public enum CardKind { Number, Pause, Turn, PlusTwo, Wish, WishPlusFour }

/// <param name="Id">Eindeutig je Spiel (Index im Stapel).</param>
/// <param name="Sort">null bei Wunschkarten.</param>
/// <param name="Number">1–9 bei Zahlkarten, sonst 0.</param>
public record PlayingCard(int Id, CardKind Kind, BeanSort? Sort = null, int Number = 0)
{
    public bool IsWish => Kind is CardKind.Wish or CardKind.WishPlusFour;
}

/// <summary>Lobby (Einladungen laufen), Spiel läuft, vorbei.</summary>
public enum TablePhase { Lobby, Playing, Finished }

/// <summary>Ein Platz am Tisch aus Sicht aller.</summary>
/// <param name="Joined">Hat die Einladung angenommen (der Gastgeber immer).</param>
/// <param name="Cards">So viele Karten hat er auf der Hand.</param>
/// <param name="Called">Hat „Letzte Bohne!“ gerufen und noch genau eine Karte.</param>
/// <param name="Catchable">Hat nur noch eine Karte, aber nicht gerufen: wer zuerst „Erwischt!“ ruft, lässt ihn ziehen.</param>
public record TableSeat(string UserId, string DisplayName, AvatarRecipe? Avatar, bool Joined, int Cards, bool Called, bool Catchable);

/// <summary>
/// Der Tisch aus Sicht eines Spielers (nur die eigene Hand ist sichtbar). Kommt nach jeder Änderung über
/// <see cref="IBuddyClient.CardTableChanged"/>; eine Lobby-Ansicht, in der ich noch nicht <see cref="TableSeat.Joined"/> bin,
/// ist eine Einladung.
/// </summary>
/// <param name="CurrentId">Wer dran ist (nur im Spiel).</param>
/// <param name="Wish">Gewünschte Sorte nach einer Wunschkarte.</param>
/// <param name="HasDrawn">Ich bin dran und habe schon gezogen: jetzt ausspielen oder passen.</param>
/// <param name="TurnEndsAt">Lobby: bis wann das Spiel starten muss; im Spiel: bis wann der Zug laufen darf.</param>
/// <param name="Log">Was zuletzt passiert ist, z. B. „Bob spielt Matcha 7.“</param>
/// <param name="WinnerId">Gesetzt, wenn vorbei und jemand alle Karten los ist.</param>
public record CardTableView(
    Guid TableId,
    string HostId,
    TablePhase Phase,
    IReadOnlyList<TableSeat> Seats,
    string? CurrentId,
    bool Clockwise,
    PlayingCard? Top,
    BeanSort? Wish,
    int DrawPile,
    IReadOnlyList<PlayingCard> Hand,
    bool HasDrawn,
    DateTimeOffset? TurnEndsAt,
    string Log,
    string? WinnerId);

/// <summary>Regeln des Kaffeeklatschs (ein Ablegespiel für 2–8 Leute).</summary>
public static class CardRules
{
    public const int MinPlayers = 2, MaxPlayers = 8, HandSize = 7;
    /// <summary>Strafkarten, wenn man beim Rufen „Letzte Bohne!“ vergessen hat und erwischt wird.</summary>
    public const int CatchPenalty = 2;
    /// <summary>So viele Züge hintereinander verschlafen, dann fliegt man vom Tisch.</summary>
    public const int MaxMissedTurns = 3;

    /// <summary>So lange darf ein Zug dauern; danach zieht der Server für einen und passt.</summary>
    public static readonly TimeSpan TurnTime = TimeSpan.FromSeconds(45);

    /// <summary>So lange können Eingeladene zusagen, bis der Gastgeber startet.</summary>
    public static readonly TimeSpan LobbyTime = TimeSpan.FromMinutes(5);

    /// <summary>Passt <paramref name="card"/> auf <paramref name="top"/> (bzw. die gewünschte Sorte)?</summary>
    public static bool CanPlay(PlayingCard card, PlayingCard? top, BeanSort? wish)
    {
        if (card.IsWish || top is null) return true;
        var sort = wish ?? top.Sort;
        if (card.Sort == sort) return true;
        if (wish is not null) return false;
        return card.Kind == CardKind.Number
            ? top.Kind == CardKind.Number && top.Number == card.Number
            : top.Kind == card.Kind;
    }

    /// <summary>
    /// Neuer, ungemischter Stapel: je Sorte die Zahlen 1–9 zweimal und je zwei Kaffeepausen, Kehrtwenden und Doppelte
    /// Shots; dazu je vier Barista-Wahlen und Vierfach-Shots – 104 Karten.
    /// </summary>
    public static IReadOnlyList<PlayingCard> NewDeck()
    {
        var cards = new List<PlayingCard>();
        foreach (var sort in Enum.GetValues<BeanSort>())
        {
            for (var copy = 0; copy < 2; copy++)
            {
                for (var n = 1; n <= 9; n++) cards.Add(new PlayingCard(cards.Count, CardKind.Number, sort, n));
                cards.Add(new PlayingCard(cards.Count, CardKind.Pause, sort));
                cards.Add(new PlayingCard(cards.Count, CardKind.Turn, sort));
                cards.Add(new PlayingCard(cards.Count, CardKind.PlusTwo, sort));
            }
        }
        for (var i = 0; i < 4; i++)
        {
            cards.Add(new PlayingCard(cards.Count, CardKind.Wish));
            cards.Add(new PlayingCard(cards.Count, CardKind.WishPlusFour));
        }
        return cards;
    }

    /// <summary>„Matcha 7“, „Espresso-Kaffeepause“, „Barista-Wahl“ …</summary>
    public static string Name(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => $"{SortName(card.Sort!.Value)} {card.Number}",
        CardKind.Pause => $"{SortName(card.Sort!.Value)}-Kaffeepause",
        CardKind.Turn => $"{SortName(card.Sort!.Value)}-Kehrtwende",
        CardKind.PlusTwo => $"{SortName(card.Sort!.Value)}-Doppelter-Shot",
        CardKind.Wish => "Barista-Wahl",
        _ => "Vierfach-Shot",
    };

    public static string SortName(BeanSort sort) => sort switch
    {
        BeanSort.Espresso => "Espresso",
        BeanSort.Cappuccino => "Cappuccino",
        BeanSort.Matcha => "Matcha",
        _ => "Chai",
    };
}
