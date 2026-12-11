namespace CoffeeBuddy.Shared;

/// <summary>Symbole von „Bohnenrausch“ (aufsteigend nach Wert); die Goldene Bohne ist Joker und Scatter zugleich.</summary>
public enum SlotSymbol { Sugar, Cookie, Croissant, Donut, MilkJug, Grinder, Portafilter, MokaPot, RoastMaster, GoldenBean }

public enum SlotAction
{
    /// <summary>Drehen (in den Freispielen kostenlos); ein offener Gewinn wird vorher eingesammelt.</summary>
    Spin,
    /// <summary>Einsatz je Linie wählen (<see cref="SlotMove.Bet"/>).</summary>
    SetBet,
    /// <summary>Offenen Gewinn gutschreiben.</summary>
    Collect,
    /// <summary>Risiko: die nächste Karte ist rot.</summary>
    GambleRed,
    /// <summary>Risiko: die nächste Karte ist schwarz.</summary>
    GambleBlack,
}

public record SlotMove(SlotAction Action, int Bet = 0);

/// <param name="Line">Index in <see cref="SlotRules.Lines"/>.</param>
/// <param name="Count">Wie viele Walzen von links.</param>
/// <param name="Amount">Gewinn in Bohnen.</param>
public record SlotLineWin(int Line, SlotSymbol Symbol, int Count, int Amount);

/// <summary>Was die anderen am Tisch von mir sehen.</summary>
public record SlotSeatView(string UserId, int Balance, int LastWin, int FreeSpinsLeft);

/// <summary>Ergebnis einer Drehung (rein rechnerisch, ohne Guthaben).</summary>
public record SlotOutcome(IReadOnlyList<SlotLineWin> Lines, int ScatterWin, int Beans, IReadOnlyList<int> Expanded, int ExpandedWin)
{
    public int Total => Lines.Sum(l => l.Amount) + ScatterWin + ExpandedWin;
}

/// <summary>
/// Meine Maschine und die Plätze der anderen.
/// </summary>
/// <param name="Bet">Einsatz je Linie.</param>
/// <param name="Spins">Zähler: ändert sich mit jeder Drehung (der Client startet dann die Walzen).</param>
/// <param name="Grid">15 Symbole, Walze für Walze von oben nach unten (Index = Walze * 3 + Reihe).</param>
/// <param name="Win">Gewinn der letzten Drehung.</param>
/// <param name="Special">Das Spezialsymbol der Freispiele.</param>
/// <param name="Expanded">Walzen, auf denen sich das Spezialsymbol ausgebreitet hat.</param>
/// <param name="FreeWin">Summe der laufenden bzw. letzten Freispiele.</param>
/// <param name="Triggered">Die letzte Drehung hat Freispiele ausgelöst.</param>
/// <param name="Pending">Gewinn, der noch nicht gutgeschrieben ist (Risiko möglich).</param>
/// <param name="GambleCards">Bisherige Risiko-Karten dieses Gewinns (true = rot), die neueste zuletzt.</param>
/// <param name="GambleWon">Ausgang der letzten Risiko-Runde.</param>
/// <param name="NewBag">Gerade eine neue Tüte Bohnen bekommen.</param>
public record SlotView(
    int Balance,
    int Bet,
    int Spins,
    IReadOnlyList<SlotSymbol> Grid,
    IReadOnlyList<SlotLineWin> Lines,
    int ScatterWin,
    SlotSymbol? Special,
    IReadOnlyList<int> Expanded,
    int ExpandedWin,
    int Win,
    int FreeSpinsLeft,
    int FreeSpinsTotal,
    int FreeWin,
    bool Triggered,
    int Pending,
    int GambleSteps,
    IReadOnlyList<bool> GambleCards,
    bool? GambleWon,
    bool NewBag,
    IReadOnlyList<SlotSeatView> Players);

/// <summary>
/// „Bohnenrausch“: 5 Walzen, 3 Reihen, 10 feste Linien. Gewinne zählen von links; die Goldene Bohne ersetzt jedes
/// Symbol und zahlt überall (Scatter). Ab 3 Bohnen gibt es 10 Freispiele mit einem zufälligen Spezialsymbol, das sich
/// über ganze Walzen ausbreitet und dann auf allen Linien zahlt. Gewinne im Grundspiel lassen sich im Risiko verdoppeln.
/// Gespielt wird um Spaß-Bohnen.
/// </summary>
public static class SlotRules
{
    public const int Reels = 5, Rows = 3;
    public const int StartBalance = 500;
    public const int FreeSpins = 10;
    public const int GambleMaxSteps = 5;
    public const int GambleLimit = 20_000;

    /// <summary>Einsatz je Linie.</summary>
    public static readonly IReadOnlyList<int> Bets = [1, 2, 5, 10];

    /// <summary>Gewinnlinien: Reihe je Walze (0 oben, 1 Mitte, 2 unten).</summary>
    public static readonly IReadOnlyList<int[]> Lines =
    [
        [1, 1, 1, 1, 1],
        [0, 0, 0, 0, 0],
        [2, 2, 2, 2, 2],
        [0, 1, 2, 1, 0],
        [2, 1, 0, 1, 2],
        [1, 0, 0, 0, 1],
        [1, 2, 2, 2, 1],
        [0, 0, 1, 2, 2],
        [2, 2, 1, 0, 0],
        [1, 0, 1, 2, 1],
    ];

    public static int TotalBet(int bet) => bet * Lines.Count;

    public static string Name(SlotSymbol s) => s switch
    {
        SlotSymbol.Sugar => "Zuckerwürfel",
        SlotSymbol.Cookie => "Keks",
        SlotSymbol.Croissant => "Croissant",
        SlotSymbol.Donut => "Donut",
        SlotSymbol.MilkJug => "Milchkännchen",
        SlotSymbol.Grinder => "Kaffeemühle",
        SlotSymbol.Portafilter => "Siebträger",
        SlotSymbol.MokaPot => "Mokkakanne",
        SlotSymbol.RoastMaster => "Röstmeisterin",
        _ => "Goldene Bohne",
    };

    /// <summary>Gewinn je Linieneinsatz für 1–5 gleiche Symbole von links (0 = nichts).</summary>
    public static readonly IReadOnlyDictionary<SlotSymbol, int[]> Pays = new Dictionary<SlotSymbol, int[]>
    {
        [SlotSymbol.Sugar] = [0, 0, 5, 25, 100],
        [SlotSymbol.Cookie] = [0, 0, 5, 25, 100],
        [SlotSymbol.Croissant] = [0, 0, 5, 25, 100],
        [SlotSymbol.Donut] = [0, 0, 5, 40, 150],
        [SlotSymbol.MilkJug] = [0, 0, 5, 40, 150],
        [SlotSymbol.Grinder] = [0, 5, 30, 100, 750],
        [SlotSymbol.Portafilter] = [0, 5, 30, 100, 750],
        [SlotSymbol.MokaPot] = [0, 5, 40, 400, 2000],
        [SlotSymbol.RoastMaster] = [0, 10, 100, 1000, 5000],
    };

    /// <summary>Goldene Bohnen irgendwo: Vielfaches des Gesamteinsatzes für 3, 4, 5.</summary>
    public static readonly int[] ScatterPays = [0, 0, 2, 20, 200];

    /// <summary>Ab so vielen Symbolen zahlt ein Symbol (2 für die wertvollen).</summary>
    public static int MinCount(SlotSymbol s) => Pays[s][1] > 0 ? 2 : 3;

    /// <summary>Walzenbänder: wie oft jedes Symbol (in Enum-Reihenfolge) auf jeder Walze vorkommt.</summary>
    private static readonly int[][] StripCounts =
    [
        [11, 11, 10, 10, 9, 4, 4, 3, 2, 2],
        [11, 11, 10, 10, 9, 4, 4, 3, 2, 2],
        [11, 11, 10, 10, 9, 4, 4, 3, 2, 2],
        [11, 11, 10, 10, 9, 4, 3, 2, 1, 2],
        [12, 11, 11, 10, 9, 3, 3, 2, 1, 1],
    ];

    /// <summary>Die Walzenbänder (fest gemischt, damit gleiche Symbole nicht nebeneinander kleben).</summary>
    public static readonly IReadOnlyList<SlotSymbol[]> Strips = StripCounts.Select((counts, reel) => BuildStrip(counts, reel)).ToList();

    private static SlotSymbol[] BuildStrip(int[] counts, int reel)
    {
        // Jedes Symbol gleichmäßig über das Band verteilt (feste Phase je Symbol und Walze), damit gleiche Symbole
        // – vor allem Bohnen – nicht aneinanderkleben; überall gleich, auch im Client.
        var keyed = new List<(double Key, SlotSymbol Symbol)>();
        for (var s = 0; s < counts.Length; s++)
        {
            var phase = (s * 0.371 + reel * 0.113) % 1.0;
            for (var k = 0; k < counts[s]; k++) keyed.Add(((k + phase) / counts[s], (SlotSymbol)s));
        }
        return [.. keyed.OrderBy(x => x.Key).ThenBy(x => x.Symbol).Select(x => x.Symbol)];
    }

    /// <summary>Walzen anhalten: je Walze eine zufällige Position, drei Symbole untereinander.</summary>
    public static SlotSymbol[] Spin(Random random)
    {
        var grid = new SlotSymbol[Reels * Rows];
        for (var r = 0; r < Reels; r++)
        {
            var strip = Strips[r];
            var stop = random.Next(strip.Length);
            for (var row = 0; row < Rows; row++) grid[r * Rows + row] = strip[(stop + row) % strip.Length];
        }
        return grid;
    }

    public static SlotSymbol At(IReadOnlyList<SlotSymbol> grid, int reel, int row) => grid[reel * Rows + row];

    /// <summary>Gewinne einer Drehung: Linien, Bohnen-Scatter und (in Freispielen) das ausgebreitete Spezialsymbol.</summary>
    public static SlotOutcome Evaluate(IReadOnlyList<SlotSymbol> grid, int bet, SlotSymbol? special = null)
    {
        var lines = new List<SlotLineWin>();
        for (var l = 0; l < Lines.Count; l++)
            if (LineWin(grid, l, bet) is { } win) lines.Add(win);

        var beans = grid.Count(s => s == SlotSymbol.GoldenBean);
        var scatter = beans == 0 ? 0 : ScatterPays[Math.Min(beans, 5) - 1] * TotalBet(bet);

        var expanded = new List<int>();
        var expandedWin = 0;
        if (special is { } sp && sp != SlotSymbol.GoldenBean)
        {
            for (var r = 0; r < Reels; r++)
                if (Enumerable.Range(0, Rows).Any(row => At(grid, r, row) == sp)) expanded.Add(r);
            if (expanded.Count >= MinCount(sp))
                expandedWin = Pays[sp][expanded.Count - 1] * bet * Lines.Count;   // auf allen Linien, egal wo die Walzen stehen
            else expanded.Clear();
        }
        return new SlotOutcome(lines, scatter, beans, expanded, expandedWin);
    }

    /// <summary>Eine Linie von links: das erste Nicht-Bohnen-Symbol zählt, Bohnen ersetzen es.</summary>
    public static SlotLineWin? LineWin(IReadOnlyList<SlotSymbol> grid, int line, int bet)
    {
        var rows = Lines[line];
        var symbols = Enumerable.Range(0, Reels).Select(r => At(grid, r, rows[r])).ToList();
        var target = symbols.FirstOrDefault(s => s != SlotSymbol.GoldenBean, SlotSymbol.GoldenBean);
        if (target == SlotSymbol.GoldenBean) return null;   // nur Bohnen: zahlen als Scatter
        var count = 0;
        while (count < Reels && (symbols[count] == target || symbols[count] == SlotSymbol.GoldenBean)) count++;
        var pay = Pays[target][count - 1];
        return pay > 0 ? new SlotLineWin(line, target, count, pay * bet) : null;
    }
}
