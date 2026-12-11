using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// „Bohnenrausch“ an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>): jeder hat seinen eigenen Automaten und
/// spielt in seinem Tempo um Spaß-Bohnen (Regeln in <see cref="SlotRules"/>). Niemand ist am Zug; wer lange nichts
/// tut, lässt den Automaten in Ruhe – erst wenn am ganzen Tisch <see cref="IdleTime"/> lang nichts passiert, ist Schluss.
/// Nicht threadsicher.
/// </summary>
public sealed class SlotGame(IReadOnlyList<CardTable.Seat> seats, Random random) : ITableGame
{
    public static readonly TimeSpan IdleTime = TimeSpan.FromMinutes(30);

    /// <summary>Ab diesem Vielfachen des Gesamteinsatzes erfahren es alle am Tisch.</summary>
    public const int BigWinFactor = 20;

    private readonly List<Machine> _machines = seats.Select(s => new Machine(s.UserId, s.DisplayName)).ToList();

    private sealed class Machine(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public int Balance { get; set; } = SlotRules.StartBalance;
        public int Bet { get; set; } = SlotRules.Bets[0];
        public int Spins { get; set; }
        public SlotSymbol[] Grid { get; set; } = [];
        public SlotOutcome? Outcome { get; set; }
        public int Win { get; set; }
        public int LastWin { get; set; }
        public int FreeLeft { get; set; }
        public int FreeTotal { get; set; }
        public int FreeWin { get; set; }
        /// <summary>Einsatz je Linie, mit dem die Freispiele ausgelöst wurden (bleibt für alle Freispiele).</summary>
        public int FreeBet { get; set; }
        public SlotSymbol? Special { get; set; }
        public bool Triggered { get; set; }
        public int Pending { get; set; }
        public List<bool> GambleCards { get; } = [];
        public bool? GambleWon { get; set; }
        public bool NewBag { get; set; }
    }

    public string? CurrentId => null;
    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; } = "";
    public bool Over { get; private set; }
    public string? WinnerId => null;

    public void Begin(DateTimeOffset now)
    {
        foreach (var m in _machines) m.Grid = SlotRules.Spin(random);
        Deadline = now + IdleTime;
        Log = _machines.Count == 1 ? "Der Automat blinkt – viel Glück!" : "Alle Automaten blinken – viel Glück!";
    }

    /// <summary>Lange nichts los: der Tisch macht zu (niemand wird hinausgeworfen).</summary>
    public string? Timeout(DateTimeOffset now)
    {
        Over = true;
        Log = "Die Automaten gehen in den Ruhemodus.";
        return null;
    }

    public void Remove(string userId, DateTimeOffset now)
    {
        _machines.RemoveAll(m => Same(m.Id, userId));
        if (_machines.Count == 0) Over = true;
    }

    public int CardCount(string userId) => 0;

    public int BalanceOf(string userId) => Find(userId)?.Balance ?? 0;

    public void Act(string userId, SlotMove move, DateTimeOffset now)
    {
        var m = Find(userId) ?? throw new HubException("Du hast hier keinen Automaten");
        switch (move.Action)
        {
            case SlotAction.Spin: Spin(m); break;
            case SlotAction.SetBet: SetBet(m, move.Bet); break;
            case SlotAction.Collect:
                if (m.Pending == 0) throw new HubException("Da ist nichts einzusammeln");
                Collect(m);
                break;
            case SlotAction.GambleRed: Gamble(m, red: true); break;
            case SlotAction.GambleBlack: Gamble(m, red: false); break;
            default: throw new HubException("Unbekannter Zug");
        }
        Deadline = now + IdleTime;
    }

    private void Spin(Machine m)
    {
        if (m.Pending > 0) Collect(m);
        m.NewBag = false;
        m.GambleWon = null;
        m.GambleCards.Clear();
        m.Triggered = false;
        var free = m.FreeLeft > 0;
        int bet;
        if (free)
        {
            bet = m.FreeBet;
            m.FreeLeft--;
        }
        else
        {
            if (m.FreeTotal > 0)   // Freispiele vorbei: Anzeige zurücksetzen
            {
                m.FreeTotal = 0;
                m.FreeWin = 0;
                m.Special = null;
            }
            if (m.Balance < SlotRules.TotalBet(SlotRules.Bets[0]))
            {
                m.Balance += SlotRules.StartBalance;
                m.Bet = SlotRules.Bets[0];
                m.NewBag = true;
                Log = $"{m.Name} holt sich eine neue Tüte Bohnen.";
            }
            if (m.Balance < SlotRules.TotalBet(m.Bet))
                throw new HubException($"Dafür reichen deine Bohnen nicht – nimm einen kleineren Einsatz");
            bet = m.Bet;
            m.Balance -= SlotRules.TotalBet(bet);
        }

        m.Spins++;
        m.Grid = SlotRules.Spin(random);
        var outcome = SlotRules.Evaluate(m.Grid, bet, free ? m.Special : null);
        m.Outcome = outcome;
        m.Win = outcome.Total;
        if (m.Win > 0) m.LastWin = m.Win;

        if (outcome.Beans >= 3)
        {
            m.Triggered = true;
            if (free)
            {
                m.FreeLeft += SlotRules.FreeSpins;
                m.FreeTotal += SlotRules.FreeSpins;
                Log = $"{m.Name} bekommt {SlotRules.FreeSpins} Freispiele dazu!";
            }
            else
            {
                m.FreeLeft = m.FreeTotal = SlotRules.FreeSpins;
                m.FreeWin = 0;
                m.FreeBet = bet;
                m.Special = (SlotSymbol)random.Next((int)SlotSymbol.GoldenBean);
                Log = $"{m.Name} hat {outcome.Beans} Goldene Bohnen: {SlotRules.FreeSpins} Freispiele mit {SlotRules.Name(m.Special.Value)}!";
            }
        }

        if (free || m.Triggered)
        {
            // In Freispielen (und beim Auslösen) gibt es kein Risiko: der Gewinn geht direkt aufs Guthaben
            m.Balance += m.Win;
            if (free) m.FreeWin += m.Win;
            if (free && m.FreeLeft == 0)
                Log = $"{m.Name} beendet die Freispiele mit {m.FreeWin} Bohnen Gewinn.";
        }
        else
        {
            m.Pending = m.Win;
            if (m.Win >= BigWinFactor * SlotRules.TotalBet(bet))
                Log = $"{m.Name} räumt ab: {m.Win} Bohnen!";
        }
    }

    private static void SetBet(Machine m, int bet)
    {
        if (!SlotRules.Bets.Contains(bet)) throw new HubException("Diesen Einsatz gibt es nicht");
        if (m.FreeLeft > 0) throw new HubException("Während der Freispiele bleibt der Einsatz gleich");
        if (m.Pending > 0) Collect(m);
        m.Bet = bet;
    }

    private static void Collect(Machine m)
    {
        m.Balance += m.Pending;
        m.LastWin = m.Pending;
        m.Pending = 0;
    }

    private void Gamble(Machine m, bool red)
    {
        if (m.Pending == 0) throw new HubException("Zum Riskieren brauchst du einen offenen Gewinn");
        if (m.GambleCards.Count >= SlotRules.GambleMaxSteps) throw new HubException("Genug riskiert – sammle ein");
        var card = random.Next(2) == 0;   // true = rot
        m.GambleCards.Add(card);
        m.GambleWon = card == red;
        if (card == red)
        {
            m.Pending *= 2;
            m.LastWin = m.Pending;
            if (m.GambleCards.Count >= SlotRules.GambleMaxSteps || m.Pending >= SlotRules.GambleLimit)
            {
                Collect(m);
                Log = $"{m.Name} riskiert alles und gewinnt {m.LastWin} Bohnen.";
            }
        }
        else
        {
            m.Pending = 0;
            m.LastWin = 0;
        }
    }

    public SlotView View(string userId)
    {
        var m = Find(userId);
        var players = _machines.Select(x => new SlotSeatView(x.Id, x.Balance + x.Pending, x.LastWin, x.FreeLeft)).ToList();
        if (m is null)
            return new SlotView(0, SlotRules.Bets[0], 0, [], [], 0, null, [], 0, 0, 0, 0, 0, false, 0, 0, [], null, false, players);
        var o = m.Outcome;
        return new SlotView(m.Balance, m.Bet, m.Spins, m.Grid, o?.Lines ?? [], o?.ScatterWin ?? 0, m.Special,
            o?.Expanded ?? [], o?.ExpandedWin ?? 0, m.Win, m.FreeLeft, m.FreeTotal, m.FreeWin, m.Triggered, m.Pending,
            SlotRules.GambleMaxSteps - m.GambleCards.Count, [.. m.GambleCards], m.GambleWon, m.NewBag, players);
    }

    private Machine? Find(string userId) => _machines.FirstOrDefault(m => Same(m.Id, userId));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
