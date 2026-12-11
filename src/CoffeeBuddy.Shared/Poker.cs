namespace CoffeeBuddy.Shared;

/// <summary>Was man in Texas Hold'em tun kann.</summary>
public enum PokerAction
{
    /// <summary>Aussteigen (Passen).</summary>
    Fold,
    /// <summary>Schieben, wenn niemand gesetzt hat.</summary>
    Check,
    /// <summary>Mitgehen.</summary>
    Call,
    /// <summary>Setzen bzw. erhöhen auf <see cref="PokerMove.Amount"/> (Gesamteinsatz in dieser Setzrunde).</summary>
    Raise,
    /// <summary>Alles setzen.</summary>
    AllIn,
}

/// <param name="Amount">Bei <see cref="PokerAction.Raise"/>: auf so viel erhöhen (mein Einsatz in dieser Setzrunde danach).</param>
public record PokerMove(PokerAction Action, int Amount = 0);

/// <summary>Setzrunden einer Hand; Showdown = Karten werden aufgedeckt.</summary>
public enum PokerStage { PreFlop, Flop, Turn, River, Showdown }

/// <summary>Kategorien von Pokerhänden, aufsteigend.</summary>
public enum PokerHandRank { HighCard, Pair, TwoPair, Trips, Straight, Flush, FullHouse, Quads, StraightFlush }

/// <summary>Bewertete Hand: Kategorie, Ranks zum Vergleichen (Ass = 14) und die Karten, die zählen.</summary>
public record PokerHand(PokerHandRank Rank, IReadOnlyList<int> Values, IReadOnlyList<FrenchCard> Cards) : IComparable<PokerHand>
{
    public int CompareTo(PokerHand? other)
    {
        if (other is null) return 1;
        if (Rank != other.Rank) return Rank.CompareTo(other.Rank);
        for (var i = 0; i < Math.Min(Values.Count, other.Values.Count); i++)
            if (Values[i] != other.Values[i]) return Values[i].CompareTo(other.Values[i]);
        return 0;
    }
}

/// <summary>Ein Platz am Pokertisch.</summary>
/// <param name="Stack">Bohnen vor dem Spieler (ohne das, was schon im Pot liegt).</param>
/// <param name="Bet">Einsatz in der laufenden Setzrunde.</param>
/// <param name="Cards">Meine eigenen Karten immer; die der anderen nur im Showdown, sonst verdeckt (Rank 0) oder leer.</param>
/// <param name="LastAction">„Mitgehen“, „Erhöht auf 40“ … (in dieser Hand).</param>
/// <param name="Won">Gewinn aus dieser Hand (wenn sie vorbei ist).</param>
/// <param name="HandName">Was er im Showdown zeigt.</param>
/// <param name="Rebuys">Wie oft er schon nachgekauft hat (ältere Server; heute scheidet aus, wer pleite ist).</param>
/// <param name="Out">Pleite und ausgeschieden: schaut nur noch zu (fehlt bei älteren Servern).</param>
public record PokerSeat(string UserId, int Stack, int Bet, bool Folded, bool AllIn, IReadOnlyList<FrenchCard> Cards,
    string? LastAction, int Won, string? HandName, int Rebuys, bool Out = false);

/// <param name="Hand">Nummer der Hand.</param>
/// <param name="Pot">Alles, was in dieser Hand gesetzt wurde (auch in der laufenden Setzrunde).</param>
/// <param name="CurrentBet">Höchster Einsatz in der laufenden Setzrunde.</param>
/// <param name="MinRaiseTo">Auf so viel muss man mindestens erhöhen.</param>
/// <param name="HandOver">Abgerechnet; die nächste Hand kommt nach <see cref="PokerRules.HandBreak"/>.</param>
/// <param name="Highlight">Karten-Ids der Gewinnerhand (Brett und Handkarten).</param>
public record PokerView(
    int Hand,
    PokerStage Stage,
    IReadOnlyList<FrenchCard> Board,
    int Pot,
    string DealerId,
    string? SmallBlindId,
    string? BigBlindId,
    IReadOnlyList<PokerSeat> Players,
    int CurrentBet,
    int MinRaiseTo,
    bool HandOver,
    IReadOnlyList<int> Highlight);

/// <summary>
/// Texas Hold'em um Spaß-Bohnen, No Limit: zwei eigene Karten, fünf Gemeinschaftskarten, die beste Hand aus fünf
/// gewinnt. Der Flop liegt gleich offen. Wer keine Bohnen mehr hat, scheidet aus; wer zuletzt noch Bohnen hat, gewinnt.
/// </summary>
public static class PokerRules
{
    public const int StartStack = 1000, SmallBlind = 5, BigBlind = 10, MinPlayers = 2, MaxPlayers = 8;

    public static readonly TimeSpan TurnTime = TimeSpan.FromSeconds(40);

    /// <summary>Zeit zum Anschauen des Ergebnisses, dann wird neu gegeben.</summary>
    public static readonly TimeSpan HandBreak = TimeSpan.FromSeconds(8);

    /// <summary>52 Karten, ungemischt.</summary>
    public static IReadOnlyList<FrenchCard> NewDeck()
    {
        var cards = new List<FrenchCard>();
        foreach (var suit in Enum.GetValues<Suit>())
            for (var rank = 1; rank <= 13; rank++)
                cards.Add(new FrenchCard(cards.Count, suit, rank));
        return cards;
    }

    /// <summary>Ass zählt hoch.</summary>
    public static int Value(FrenchCard card) => card.Rank == 1 ? 14 : card.Rank;

    /// <summary>Beste Hand aus 1–7 Karten (bei weniger als fünf zählen nur Paare, Drillinge, Vierlinge).</summary>
    public static PokerHand Evaluate(IReadOnlyList<FrenchCard> cards)
    {
        var known = cards.Where(c => !c.Hidden).ToList();
        if (known.Count == 0) throw new ArgumentException("Keine Karten", nameof(cards));
        if (known.Count <= 5) return Evaluate5(known);
        PokerHand? best = null;
        foreach (var five in Combinations(known, 5))
        {
            var hand = Evaluate5(five);
            if (best is null || hand.CompareTo(best) > 0) best = hand;
        }
        return best!;
    }

    private static IEnumerable<List<FrenchCard>> Combinations(List<FrenchCard> cards, int k)
    {
        var idx = Enumerable.Range(0, k).ToArray();
        while (true)
        {
            yield return idx.Select(i => cards[i]).ToList();
            var j = k - 1;
            while (j >= 0 && idx[j] == cards.Count - k + j) j--;
            if (j < 0) yield break;
            idx[j]++;
            for (var m = j + 1; m < k; m++) idx[m] = idx[m - 1] + 1;
        }
    }

    private static PokerHand Evaluate5(List<FrenchCard> cards)
    {
        var groups = cards.GroupBy(Value).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).ToList();
        var ordered = groups.SelectMany(g => g).ToList();   // nach Gruppen, dann Wert
        var flush = cards.Count == 5 && cards.All(c => c.Suit == cards[0].Suit);
        var straightHigh = 0;
        if (cards.Count == 5 && groups.Count == 5)
        {
            var values = cards.Select(Value).OrderByDescending(v => v).ToList();
            if (values[0] - values[4] == 4) straightHigh = values[0];
            else if (values.SequenceEqual([14, 5, 4, 3, 2])) straightHigh = 5;   // A-2-3-4-5
        }
        if (straightHigh > 0)
        {
            var straight = cards.OrderByDescending(c => straightHigh == 5 && Value(c) == 14 ? 1 : Value(c)).ToList();
            return new PokerHand(flush ? PokerHandRank.StraightFlush : PokerHandRank.Straight, [straightHigh], straight);
        }
        var keys = groups.Select(g => g.Key).ToList();
        var counts = groups.Select(g => g.Count()).ToList();
        if (flush) return new PokerHand(PokerHandRank.Flush, keys, ordered);
        var rank = counts[0] switch
        {
            4 => PokerHandRank.Quads,
            3 when counts.Count > 1 && counts[1] >= 2 => PokerHandRank.FullHouse,
            3 => PokerHandRank.Trips,
            2 when counts.Count > 1 && counts[1] == 2 => PokerHandRank.TwoPair,
            2 => PokerHandRank.Pair,
            _ => PokerHandRank.HighCard,
        };
        // Karten, die die Hand ausmachen (ohne Beikarten, außer bei der höchsten Karte)
        var count = rank switch
        {
            PokerHandRank.Quads => 4,
            PokerHandRank.FullHouse => 5,
            PokerHandRank.Trips => 3,
            PokerHandRank.TwoPair => 4,
            PokerHandRank.Pair => 2,
            _ => 1,
        };
        return new PokerHand(rank, keys, ordered.Take(count).ToList());
    }

    public static string RankName(PokerHandRank rank) => rank switch
    {
        PokerHandRank.HighCard => "Höchste Karte",
        PokerHandRank.Pair => "Paar",
        PokerHandRank.TwoPair => "Zwei Paare",
        PokerHandRank.Trips => "Drilling",
        PokerHandRank.Straight => "Straße",
        PokerHandRank.Flush => "Flush",
        PokerHandRank.FullHouse => "Full House",
        PokerHandRank.Quads => "Vierling",
        _ => "Straight Flush",
    };

    /// <summary>Kartenwert im Plural: „Asse“, „Damen“, „Siebenen“.</summary>
    public static string Plural(int value) => value switch
    {
        14 => "Asse",
        13 => "Könige",
        12 => "Damen",
        11 => "Buben",
        10 => "Zehnen",
        9 => "Neunen",
        8 => "Achten",
        7 => "Siebenen",
        6 => "Sechsen",
        5 => "Fünfen",
        4 => "Vieren",
        3 => "Dreien",
        _ => "Zweien",
    };

    /// <summary>Kartenwert im Singular: „Ass“, „Dame“, „Sieben“.</summary>
    public static string Single(int value) => value switch
    {
        14 => "Ass",
        13 => "König",
        12 => "Dame",
        11 => "Bube",
        10 => "Zehn",
        9 => "Neun",
        8 => "Acht",
        7 => "Sieben",
        6 => "Sechs",
        5 => "Fünf",
        4 => "Vier",
        3 => "Drei",
        _ => "Zwei",
    };

    /// <summary>„Paar Damen“, „Zwei Paare, Asse und Achten“, „Straße bis König“, „Royal Flush“.</summary>
    public static string Describe(PokerHand hand) => hand.Rank switch
    {
        PokerHandRank.HighCard => $"Höchste Karte {Single(hand.Values[0])}",
        PokerHandRank.Pair => $"Paar {Plural(hand.Values[0])}",
        PokerHandRank.TwoPair => $"Zwei Paare, {Plural(hand.Values[0])} und {Plural(hand.Values[1])}",
        PokerHandRank.Trips => $"Drilling {Plural(hand.Values[0])}",
        PokerHandRank.Straight => $"Straße bis {Single(hand.Values[0])}",
        PokerHandRank.Flush => $"Flush, {Single(hand.Values[0])} hoch",
        PokerHandRank.FullHouse => $"Full House, {Plural(hand.Values[0])} über {Plural(hand.Values[1])}",
        PokerHandRank.Quads => $"Vierling {Plural(hand.Values[0])}",
        _ => hand.Values[0] == 14 ? "Royal Flush" : $"Straight Flush bis {Single(hand.Values[0])}",
    };
}
