namespace CoffeeBuddy.Shared;

/// <summary>Was am Kaffeeklatsch-Tisch gespielt wird.</summary>
public enum CardGame { Shedding, Blackjack, Durak, TicTacToe, Saboteur, Slots, Poker }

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
    string? WinnerId)
{
    /// <summary>Was gespielt wird; ältere Server kennen nur das Ablegespiel.</summary>
    public CardGame Game { get; init; }

    /// <summary>Beim Blackjack: Barista, Hände und Bohnen (sonst null).</summary>
    public BlackjackView? Blackjack { get; init; }

    /// <summary>Beim Durak: Trumpf, Tisch, Rollen und meine Hand (sonst null).</summary>
    public DurakView? Durak { get; init; }

    /// <summary>Bei Tic-Tac-Toe: Spielfeld und Spielstand (sonst null).</summary>
    public TicTacToeView? TicTacToe { get; init; }

    /// <summary>Beim Saboteur-Spiel: was ich auf der Map sehe, Aufgaben, Sitzung (sonst null).</summary>
    public SaboteurView? Saboteur { get; init; }

    /// <summary>Beim Spielautomaten: meine Maschine und die Guthaben der anderen (sonst null).</summary>
    public SlotView? Slots { get; init; }

    /// <summary>Beim Poker: der Tisch aus meiner Sicht (eigene Karten offen), sonst null.</summary>
    public PokerView? Poker { get; init; }
}

/// <summary>Regeln des Kaffeeklatschs (ein Ablegespiel für 2–8 Leute).</summary>
public static class CardRules
{
    /// <summary>„Ablegespiel“, „Blackjack“, „Durak“, „Tic-Tac-Toe“</summary>
    public static string GameName(CardGame game) => game switch
    {
        CardGame.Blackjack => "Blackjack",
        CardGame.Durak => "Durak",
        CardGame.TicTacToe => "Tic-Tac-Toe",
        CardGame.Saboteur => "Saboteur",
        CardGame.Slots => "Bohnenrausch",
        CardGame.Poker => "Poker",
        _ => "Ablegespiel",
    };

    /// <summary>Mindestens so viele Leute (mit Gastgeber) je Spiel.</summary>
    public static int MinPlayersFor(CardGame game) => game switch
    {
        CardGame.Saboteur => SaboteurRules.MinPlayers,
        CardGame.Slots => 1,   // auch allein
        _ => MinPlayers,
    };

    /// <summary>Höchstens so viele Leute (mit Gastgeber) je Spiel.</summary>
    public static int MaxPlayersFor(CardGame game) => game switch
    {
        CardGame.Durak => DurakRules.MaxPlayers,
        CardGame.TicTacToe => 2,
        CardGame.Saboteur => SaboteurRules.MaxPlayers,
        _ => MaxPlayers,
    };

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

// ---------- Blackjack ----------

/// <summary>Farbe einer französischen Karte.</summary>
public enum Suit { Hearts, Diamonds, Clubs, Spades }

/// <summary>Französische Karte für Blackjack.</summary>
/// <param name="Rank">1 = Ass, 2–10, 11 = Bube, 12 = Dame, 13 = König; 0 = verdeckt (die zweite Karte des Baristas).</param>
public record FrenchCard(int Id, Suit Suit, int Rank)
{
    public bool Hidden => Rank == 0;
}

/// <summary>Stand einer Hand in der laufenden Runde.</summary>
public enum HandState { Playing, Stood, Bust, Blackjack }

/// <summary>Was ein Spieler am Blackjack-Tisch tun kann.</summary>
public enum BlackjackAction { Hit, Stand, Double, NextRound }

/// <param name="Bet">Einsatz dieser Runde in Bohnen (verdoppelt nach „Verdoppeln“).</param>
/// <param name="Balance">Bohnen insgesamt.</param>
/// <param name="Result">Gewinn (+) oder Verlust (−) dieser Runde, sobald sie vorbei ist.</param>
public record BlackjackHand(string UserId, IReadOnlyList<FrenchCard> Cards, int Total, HandState State, int Bet, int Balance, int? Result);

/// <summary>Der Blackjack-Tisch für alle gleich: Karten liegen offen, nur die zweite des Baristas ist bis zum Schluss verdeckt.</summary>
/// <param name="DealerTotal">null, solange eine Karte verdeckt ist.</param>
/// <param name="RoundOver">Abgerechnet: „Nächste Runde“ (oder sie startet nach <see cref="BlackjackRules.RoundBreak"/> von selbst).</param>
public record BlackjackView(IReadOnlyList<FrenchCard> Dealer, int? DealerTotal, IReadOnlyList<BlackjackHand> Hands, int Round, bool RoundOver);

/// <summary>
/// Blackjack am Kaffeeklatsch-Tisch: jeder spielt gegen den Barista (der Server). Gespielt wird um Spaß-Bohnen:
/// <see cref="StartBalance"/> zum Start, <see cref="Bet"/> je Runde; Blackjack zahlt 3:2. Der Barista zieht bis 17.
/// </summary>
public static class BlackjackRules
{
    public const int Bet = 10, StartBalance = 100, Decks = 2;

    /// <summary>Zeit zum Anschauen des Ergebnisses, dann wird neu gegeben.</summary>
    public static readonly TimeSpan RoundBreak = TimeSpan.FromSeconds(20);

    /// <summary>Bester Wert: Asse zählen 11, solange es nicht über 21 geht, sonst 1.</summary>
    public static int Total(IEnumerable<FrenchCard> cards)
    {
        int total = 0, aces = 0;
        foreach (var card in cards)
        {
            if (card.Hidden) continue;
            if (card.Rank == 1) { aces++; total += 11; }
            else total += Math.Min(card.Rank, 10);
        }
        while (total > 21 && aces-- > 0) total -= 10;
        return total;
    }

    /// <summary>Genau zwei Karten mit 21.</summary>
    public static bool IsBlackjack(IReadOnlyList<FrenchCard> cards) => cards.Count == 2 && Total(cards) == 21;

    /// <summary><see cref="Decks"/> ungemischte Kartenspiele zu je 52 Karten.</summary>
    public static IReadOnlyList<FrenchCard> NewShoe()
    {
        var cards = new List<FrenchCard>();
        for (var deck = 0; deck < Decks; deck++)
            foreach (var suit in Enum.GetValues<Suit>())
                for (var rank = 1; rank <= 13; rank++)
                    cards.Add(new FrenchCard(cards.Count, suit, rank));
        return cards;
    }

    public static string SuitSymbol(Suit suit) => suit switch
    {
        Suit.Hearts => "♥",
        Suit.Diamonds => "♦",
        Suit.Clubs => "♣",
        _ => "♠",
    };

    public static string RankName(int rank) => rank switch
    {
        1 => "A",
        11 => "J",
        12 => "Q",
        13 => "K",
        _ => rank.ToString(),
    };

    /// <summary>„♥7“, „♠A“</summary>
    public static string Name(FrenchCard card) => card.Hidden ? "🂠" : SuitSymbol(card.Suit) + RankName(card.Rank);
}

// ---------- Durak ----------

/// <summary>Angreifen bzw. Beilegen, Schlagen, Aufnehmen, „Fertig“ (nichts mehr beilegen).</summary>
public enum DurakAction { Attack, Defend, Take, Done }

/// <param name="CardId">Die gespielte Karte (Angreifen, Schlagen).</param>
/// <param name="Target">Beim Schlagen: Index des Angriffs auf dem Tisch.</param>
public record DurakMove(DurakAction Action, int CardId = -1, int Target = -1);

/// <summary>Ein Angriff auf dem Tisch und die Karte, die ihn schlägt (null = noch offen).</summary>
public record DurakPair(FrenchCard Attack, FrenchCard? Defense);

/// <summary>Durak aus Sicht eines Spielers.</summary>
/// <param name="TrumpCard">Unterste Karte des Talons (offen, wird zuletzt gezogen); null, wenn schon gezogen.</param>
/// <param name="Talon">Karten im Talon.</param>
/// <param name="Done">Wer in diesem Angriff nichts mehr beilegen will.</param>
/// <param name="Out">Wer keine Karten mehr hat, in der Reihenfolge des Rausgehens.</param>
/// <param name="LoserId">Der Durak, wenn das Spiel vorbei ist (null bei Unentschieden oder Abbruch).</param>
/// <param name="Limit">Höchstens so viele Angriffe in diesem Durchgang.</param>
public record DurakView(Suit Trump, FrenchCard? TrumpCard, int Talon, IReadOnlyList<DurakPair> Table, string? AttackerId,
    string? DefenderId, IReadOnlyList<FrenchCard> Hand, IReadOnlyList<string> Done, IReadOnlyList<string> Out, string? LoserId, int Limit);

/// <summary>
/// Durak („der Dumme“) für 2–6 Leute mit 36 Karten (6 bis Ass). Wer angreift, legt eine Karte; alle anderen außer dem
/// Verteidiger dürfen Karten mit einem Wert beilegen, der schon auf dem Tisch liegt. Der Verteidiger schlägt jede Karte
/// mit einer höheren derselben Farbe oder mit Trumpf – oder nimmt alles auf. Wer am Ende noch Karten hat, ist der Durak.
/// </summary>
public static class DurakRules
{
    public const int MinPlayers = 2, MaxPlayers = 6, HandSize = 6;

    /// <summary>Zeit zum Beilegen, wenn alles geschlagen ist.</summary>
    public static readonly TimeSpan ThrowInTime = TimeSpan.FromSeconds(20);

    /// <summary>Ass ist die höchste Karte.</summary>
    public static int Strength(int rank) => rank == 1 ? 14 : rank;

    /// <summary>6, 7, 8, 9, 10, Bube, Dame, König, Ass in jeder Farbe.</summary>
    public static IReadOnlyList<FrenchCard> NewDeck()
    {
        var cards = new List<FrenchCard>();
        foreach (var suit in Enum.GetValues<Suit>())
            foreach (var rank in new[] { 6, 7, 8, 9, 10, 11, 12, 13, 1 })
                cards.Add(new FrenchCard(cards.Count, suit, rank));
        return cards;
    }

    public static bool CanBeat(FrenchCard attack, FrenchCard defense, Suit trump) =>
        defense.Suit == attack.Suit ? Strength(defense.Rank) > Strength(attack.Rank) : defense.Suit == trump;

    /// <summary>Beilegen geht nur mit einem Wert, der schon auf dem Tisch liegt.</summary>
    public static bool Matches(FrenchCard card, IEnumerable<DurakPair> table) =>
        table.Any(p => p.Attack.Rank == card.Rank || p.Defense?.Rank == card.Rank);

    /// <summary>Hand sortiert: erst nach Farbe und Wert, Trümpfe zuletzt.</summary>
    public static IReadOnlyList<FrenchCard> Sort(IEnumerable<FrenchCard> hand, Suit trump) =>
        hand.OrderBy(c => c.Suit == trump).ThenBy(c => c.Suit).ThenBy(c => Strength(c.Rank)).ToList();
}

// ---------- Tic-Tac-Toe ----------

/// <summary>Tic-Tac-Toe-Serie zu zweit; X fängt an, und in jeder Runde fängt der andere an.</summary>
/// <param name="Cells">9 Felder zeilenweise: UserId oder null.</param>
/// <param name="Line">Die drei Felder der Gewinnreihe, wenn die Runde gewonnen ist.</param>
/// <param name="RoundWinnerId">Wer die Runde gewonnen hat (null bei Unentschieden oder laufend).</param>
/// <param name="Wins">Gewonnene Runden je UserId.</param>
public record TicTacToeView(IReadOnlyList<string?> Cells, string XId, string OId, IReadOnlyList<int>? Line, int Round, bool RoundOver,
    string? RoundWinnerId, IReadOnlyDictionary<string, int> Wins, int Draws);

public static class TicTacToeRules
{
    /// <summary>Zug-Wert für „Revanche“ (statt eines Felds).</summary>
    public const int Rematch = -1;

    /// <summary>Pause nach einer Runde, dann geht die nächste von selbst los.</summary>
    public static readonly TimeSpan RoundBreak = TimeSpan.FromSeconds(15);

    public static readonly IReadOnlyList<int[]> Lines =
    [
        [0, 1, 2], [3, 4, 5], [6, 7, 8],
        [0, 3, 6], [1, 4, 7], [2, 5, 8],
        [0, 4, 8], [2, 4, 6],
    ];

    /// <summary>Die erste volle Reihe eines Spielers oder null.</summary>
    public static int[]? WinningLine(IReadOnlyList<string?> cells) =>
        Lines.FirstOrDefault(l => cells[l[0]] is { } a && a == cells[l[1]] && a == cells[l[2]]);
}
