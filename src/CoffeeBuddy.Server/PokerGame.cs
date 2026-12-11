using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Texas Hold'em (No Limit) an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>), um Spaß-Bohnen
/// (<see cref="PokerRules"/>). Der Flop liegt gleich beim Geben offen. Reihum setzen, mitgehen, erhöhen oder passen;
/// Seitentöpfe bei All-in. Turnier: wer keine Bohnen mehr hat, scheidet aus und schaut zu; wer als Letzte(r) noch
/// Bohnen hat (oder als Letzte(r) am Tisch sitzt), gewinnt. Nicht threadsicher.
/// </summary>
public sealed class PokerGame : ITableGame
{
    private readonly Random _random;
    private readonly List<Player> _players = [];
    private readonly List<FrenchCard> _deck = [];
    private readonly List<FrenchCard> _board = [];
    private readonly List<int> _highlight = [];
    private int _dealer = -1, _small = -1, _big = -1, _current = -1;
    private int _lastRaise = PokerRules.BigBlind;

    private sealed class Player(string id, string name)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public int Stack { get; set; } = PokerRules.StartStack;
        public List<FrenchCard> Hole { get; } = [];
        public int Bet { get; set; }
        /// <summary>Alles, was er in dieser Hand gesetzt hat (auch <see cref="Bet"/>).</summary>
        public int InPot { get; set; }
        public bool Folded { get; set; }
        public bool AllIn { get; set; }
        public bool Acted { get; set; }
        public bool Gone { get; set; }
        /// <summary>Pleite und ausgeschieden: sitzt noch da und schaut zu, bekommt aber keine Karten mehr.</summary>
        public bool Out { get; set; }
        public bool Shown { get; set; }
        public string? LastAction { get; set; }
        public int Won { get; set; }
        public string? HandName { get; set; }
        public int Rebuys { get; set; }

        public bool InHand => Hole.Count > 0 && !Folded && !Gone;
        /// <summary>Spielt noch mit (nicht gegangen, nicht ausgeschieden).</summary>
        public bool Active => !Gone && !Out;
        public bool CanAct => InHand && !AllIn;
    }

    public PokerGame(IReadOnlyList<CardTable.Seat> seats, Random random)
    {
        _random = random;
        foreach (var s in seats) _players.Add(new Player(s.UserId, s.DisplayName));
    }

    public int Hand { get; private set; }
    public PokerStage Stage { get; private set; }
    public bool HandOver { get; private set; }
    public int CurrentBet { get; private set; }
    public string? CurrentId => HandOver || _current < 0 ? null : _players[_current].Id;
    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; } = "";
    public bool Over { get; private set; }
    public string? WinnerId { get; private set; }
    public int Pot => _players.Sum(p => p.InPot);

    /// <summary>Alle Bohnen am Tisch plus Nachkäufe stimmen (Tests).</summary>
    public int ChipsInPlay => _players.Where(p => !p.Gone).Sum(p => p.Stack + p.InPot);

    public void Begin(DateTimeOffset now)
    {
        _dealer = _random.Next(_players.Count) - 1;   // StartHand rückt eins weiter
        StartHand(now);
    }

    public int CardCount(string userId) => Find(userId)?.Hole.Count ?? 0;

    public int StackOf(string userId) => Find(userId)?.Stack ?? 0;

    // ---------- Ablauf ----------

    private void StartHand(DateTimeOffset now)
    {
        var log = new List<string>();
        _players.RemoveAll(p => p.Gone);
        // Turnier: wer keine Bohnen mehr hat, scheidet aus (kein Nachkaufen) und darf zuschauen
        var busted = _players.Where(p => !p.Out && p.Stack == 0).ToList();
        var place = _players.Count(p => p.Active);
        foreach (var p in busted)
        {
            p.Out = true;
            log.Add($"{p.Name} ist pleite und scheidet aus (Platz {place--}).");
        }
        if (_players.Count(p => p.Active) < PokerRules.MinPlayers)
        {
            // Die letzte Hand bleibt liegen, damit man sieht, wie es ausgegangen ist
            Log = string.Join(" ", log);
            End();
            return;
        }
        foreach (var p in _players)
        {
            p.Hole.Clear();
            p.Bet = p.InPot = p.Won = 0;
            p.Folded = p.AllIn = p.Acted = p.Shown = false;
            p.LastAction = p.HandName = null;
        }
        Hand++;
        HandOver = false;
        _board.Clear();
        _highlight.Clear();
        _deck.Clear();
        _deck.AddRange(PokerRules.NewDeck());
        for (var i = _deck.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (_deck[i], _deck[j]) = (_deck[j], _deck[i]);
        }

        _dealer = Next(Math.Min(_dealer, _players.Count - 1));
        var headsUp = _players.Count(p => p.Active) == 2;
        _small = headsUp ? _dealer : Next(_dealer);
        _big = Next(_small);
        for (var round = 0; round < 2; round++)
            for (var k = 1; k <= _players.Count; k++)
            {
                var p = _players[(_dealer + k) % _players.Count];
                if (p.Active) p.Hole.Add(Pop());
            }
        // Der Flop liegt gleich offen: die erste Setzrunde (mit den Blinds) läuft schon mit drei Karten in der Mitte.
        Pop();   // eine Karte weglegen, wie es sich gehört
        for (var i = 0; i < 3; i++) _board.Add(Pop());
        Stage = PokerStage.Flop;

        Pay(_players[_small], PokerRules.SmallBlind);
        _players[_small].LastAction = $"Small Blind {_players[_small].Bet}";
        Pay(_players[_big], PokerRules.BigBlind);
        _players[_big].LastAction = $"Big Blind {_players[_big].Bet}";
        CurrentBet = PokerRules.BigBlind;
        _lastRaise = PokerRules.BigBlind;
        log.Insert(0, $"Hand {Hand}: {_players[_dealer].Name} gibt.");
        Log = string.Join(" ", log);

        _current = _big;
        Advance(now);
    }

    public void Act(string userId, PokerMove move, DateTimeOffset now)
    {
        if (HandOver) throw new HubException("Die Hand ist vorbei – gleich wird neu gegeben");
        var p = Find(userId) ?? throw new HubException("Du sitzt nicht an diesem Tisch");
        if (CurrentId is null || !Same(CurrentId, userId)) throw new HubException($"{_players[_current].Name} ist dran");
        var toCall = CurrentBet - p.Bet;
        switch (move.Action)
        {
            case PokerAction.Fold:
                p.Folded = true;
                p.LastAction = "Passt";
                Log = $"{p.Name} passt.";
                break;
            case PokerAction.Check:
                if (toCall > 0) throw new HubException($"Schieben geht nicht – es sind {toCall} zum Mitgehen");
                p.LastAction = "Schiebt";
                Log = $"{p.Name} schiebt.";
                break;
            case PokerAction.Call:
                if (toCall <= 0) throw new HubException("Da ist nichts zum Mitgehen – schieb oder setz");
                Pay(p, Math.Min(toCall, p.Stack));
                p.LastAction = p.AllIn ? $"All-in {p.Bet}" : $"Geht mit {p.Bet}";
                Log = p.AllIn ? $"{p.Name} geht mit allem mit ({p.Bet})." : $"{p.Name} geht mit.";
                break;
            case PokerAction.Raise:
                RaiseTo(p, move.Amount);
                break;
            case PokerAction.AllIn:
                if (p.Bet + p.Stack <= CurrentBet)
                {
                    Pay(p, p.Stack);
                    p.LastAction = $"All-in {p.Bet}";
                    Log = $"{p.Name} geht mit allem mit ({p.Bet}).";
                }
                else RaiseTo(p, p.Bet + p.Stack);
                break;
            default:
                throw new HubException("Unbekannter Zug");
        }
        p.Acted = true;
        Advance(now);
    }

    private void RaiseTo(Player p, int to)
    {
        var max = p.Bet + p.Stack;
        if (to > max) throw new HubException($"So viele Bohnen hast du nicht (höchstens {max})");
        if (to <= CurrentBet) throw new HubException(CurrentBet == 0 ? "Setz mindestens etwas" : $"Erhöhen heißt: mehr als {CurrentBet}");
        var min = MinRaiseTo;
        if (to < min && to < max) throw new HubException($"Erhöhe auf mindestens {min}");
        var bet = CurrentBet;
        Pay(p, to - p.Bet);
        if (to - bet >= _lastRaise)
        {
            // Volle Erhöhung: alle anderen müssen sich neu entscheiden
            _lastRaise = to - bet;
            foreach (var other in _players.Where(o => o != p)) other.Acted = false;
        }
        CurrentBet = to;
        var allIn = p.AllIn ? " (All-in)" : "";
        p.LastAction = bet == 0 ? $"Setzt {to}{allIn}" : $"Erhöht auf {to}{allIn}";
        Log = bet == 0 ? $"{p.Name} setzt {to}.{(p.AllIn ? " All-in!" : "")}" : $"{p.Name} erhöht auf {to}.{(p.AllIn ? " All-in!" : "")}";
    }

    /// <summary>Auf so viel muss man in dieser Setzrunde mindestens erhöhen.</summary>
    public int MinRaiseTo => CurrentBet == 0 ? PokerRules.BigBlind : CurrentBet + _lastRaise;

    private void Pay(Player p, int amount)
    {
        amount = Math.Min(amount, p.Stack);
        p.Stack -= amount;
        p.Bet += amount;
        p.InPot += amount;
        if (p.Stack == 0) p.AllIn = true;
    }

    /// <summary>Nächster Spieler oder nächste Setzrunde; alleine übrig oder alles gesetzt: abrechnen.</summary>
    private void Advance(DateTimeOffset now)
    {
        while (true)
        {
            var inHand = _players.Where(p => p.InHand).ToList();
            if (inHand.Count == 1)
            {
                Settle(now, showdown: false);
                return;
            }
            var canAct = inHand.Where(p => p.CanAct).ToList();
            var open = canAct.Where(p => !p.Acted || p.Bet < CurrentBet).ToList();
            if (canAct.Count == 1 && canAct[0].Bet >= CurrentBet) open.Clear();   // gegen niemanden mehr zu setzen
            if (open.Count > 0)
            {
                // Der Nächste nach dem, der zuletzt dran war, der noch handeln muss
                for (var k = 1; k <= _players.Count; k++)
                {
                    var i = (_current + k) % _players.Count;
                    if (open.Contains(_players[i]))
                    {
                        _current = i;
                        Deadline = now + PokerRules.TurnTime;
                        return;
                    }
                }
            }
            // Setzrunde vorbei
            foreach (var p in _players)
            {
                p.Bet = 0;
                p.Acted = false;
            }
            CurrentBet = 0;
            _lastRaise = PokerRules.BigBlind;
            switch (Stage)
            {
                case PokerStage.Flop:
                    Pop();
                    _board.Add(Pop());
                    Stage = PokerStage.Turn;
                    break;
                case PokerStage.Turn:
                    Pop();
                    _board.Add(Pop());
                    Stage = PokerStage.River;
                    break;
                default:
                    Settle(now, showdown: true);
                    return;
            }
            foreach (var p in _players.Where(p => p.InHand)) p.LastAction = p.AllIn ? "All-in" : null;
            _current = _dealer;   // nach dem Flop beginnt der Erste links vom Geber
        }
    }

    /// <summary>Töpfe verteilen: Haupt- und Seitentöpfe gehen an die beste Hand unter denen, die sie bezahlt haben.</summary>
    private void Settle(DateTimeOffset now, bool showdown)
    {
        HandOver = true;
        _current = -1;
        Deadline = now + PokerRules.HandBreak;
        var contenders = _players.Where(p => p.InHand).ToList();
        var hands = new Dictionary<Player, PokerHand>();
        if (showdown)
        {
            Stage = PokerStage.Showdown;
            foreach (var p in contenders)
            {
                hands[p] = PokerRules.Evaluate([.. p.Hole, .. _board]);
                p.HandName = PokerRules.Describe(hands[p]);
                p.Shown = true;
            }
        }

        var log = new List<string>();
        var levels = contenders.Select(p => p.InPot).Distinct().Order().ToList();
        var previous = 0;
        var first = true;
        for (var l = 0; l < levels.Count; l++)
        {
            var level = levels[l];
            // Der letzte Topf nimmt auch, was darüber liegt (z. B. von jemandem, der mitten in der Hand gegangen ist)
            var cap = l == levels.Count - 1 ? int.MaxValue : level - previous;
            var pot = _players.Sum(p => Math.Clamp(p.InPot - previous, 0, cap));
            var payers = _players.Count(p => p.InPot > previous);
            previous = level;
            if (pot == 0) continue;
            if (payers == 1)
            {
                // Hat niemand mitgehalten: kein Gewinn, nur zurück
                contenders.Single(p => p.InPot >= level).Stack += pot;
                continue;
            }
            var eligible = contenders.Where(p => p.InPot >= level).ToList();
            List<Player> winners;
            if (!showdown) winners = eligible;
            else
            {
                var best = eligible.Max(p => hands[p])!;
                winners = eligible.Where(p => hands[p].CompareTo(best) == 0).ToList();
            }
            // Gleichstand: teilen, ein Rest geht an den Ersten links vom Geber
            var share = pot / winners.Count;
            var rest = pot - share * winners.Count;
            foreach (var w in OrderFromDealer(winners))
            {
                var amount = share + (rest-- > 0 ? 1 : 0);
                w.Stack += amount;
                w.Won += amount;
            }
            if (first && showdown)
                foreach (var w in winners) _highlight.AddRange(hands[w].Cards.Select(c => c.Id));
            first = false;
        }
        foreach (var p in _players)
        {
            p.InPot = 0;
            p.Bet = 0;
        }

        foreach (var w in _players.Where(p => p.Won > 0))
            log.Add(showdown ? $"{w.Name} gewinnt {w.Won} mit {w.HandName}." : $"{w.Name} gewinnt {w.Won} – alle anderen haben gepasst.");
        Log = string.Join(" ", log);
        CurrentBet = 0;
    }

    private IEnumerable<Player> OrderFromDealer(IEnumerable<Player> players)
    {
        var set = players.ToHashSet();
        for (var k = 1; k <= _players.Count; k++)
        {
            var p = _players[(_dealer + k) % _players.Count];
            if (set.Contains(p)) yield return p;
        }
    }

    public string? Timeout(DateTimeOffset now)
    {
        if (Over) return null;
        if (HandOver)
        {
            StartHand(now);
            return null;
        }
        var p = _players[_current];
        var id = p.Id;
        Act(id, new PokerMove(CurrentBet - p.Bet > 0 ? PokerAction.Fold : PokerAction.Check), now);
        Log = $"{p.Name} war zu langsam. " + Log;
        return id;
    }

    public void Remove(string userId, DateTimeOffset now)
    {
        var p = Find(userId);
        if (p is null) return;
        var wasCurrent = !HandOver && _current >= 0 && _players[_current] == p;
        p.Gone = true;
        p.Folded = true;
        if (_players.Count(x => x.Active) < PokerRules.MinPlayers)
        {
            // Allein am Tisch: der Rest der Hand geht an den, der bleibt
            if (!HandOver) Settle(now, showdown: false);
            End();
            return;
        }
        if (HandOver) return;
        if (wasCurrent || _players.Count(x => x.InHand) <= 1) Advance(now);
        else if (_current >= 0 && _players[_current].Gone) Advance(now);
    }

    private void End()
    {
        Over = true;
        HandOver = true;
        _current = -1;
        var left = _players.Where(p => p.Active).ToList();
        WinnerId = left.Count == 1 ? left[0].Id : null;
        if (WinnerId is null) return;
        Log = _players.Any(p => p.Out)
            ? $"{Log} 🏆 {left[0].Name} hat als Einzige(r) noch Bohnen und gewinnt das Turnier!".Trim()
            : $"{Log} {left[0].Name} sitzt als Letzte(r) am Tisch.".Trim();
    }

    /// <summary>
    /// Tests: Handkarten, Brett (Flop, der gleich offen liegt, dann Turn und River) und Stacks der laufenden Hand festlegen.
    /// Karten werden nach Farbe und Wert gesucht; die Blinds bleiben gesetzt.
    /// </summary>
    public void Rig(IReadOnlyDictionary<string, FrenchCard[]> hole, IReadOnlyList<FrenchCard> board, IReadOnlyDictionary<string, int>? stacks = null)
    {
        static bool Same(FrenchCard a, FrenchCard b) => a.Suit == b.Suit && a.Rank == b.Rank;
        var all = PokerRules.NewDeck().ToList();
        FrenchCard Take(FrenchCard c)
        {
            var card = all.First(x => Same(x, c));
            all.Remove(card);
            return card;
        }
        foreach (var (id, cards) in hole)
        {
            var p = Find(id)!;
            p.Hole.Clear();
            p.Hole.AddRange(cards.Select(Take));
        }
        var upcoming = board.Select(Take).ToList();
        foreach (var p in _players.Where(p => p.Hole.Count > 0 && !hole.ContainsKey(p.Id)))
        {
            p.Hole.Clear();
            p.Hole.Add(Take(all[^1]));
            p.Hole.Add(Take(all[^1]));
        }
        // Flop ersetzen (fehlende Karten aus dem Rest), danach Ende = oben: Brennkarte, Turn, Brennkarte, River
        var flop = upcoming.Take(3).ToList();
        while (flop.Count < 3) { flop.Add(all[0]); all.RemoveAt(0); }
        _board.Clear();
        _board.AddRange(flop);
        var order = new List<FrenchCard>();
        if (upcoming.Count > 4) { order.Add(upcoming[4]); order.Add(all[0]); all.RemoveAt(0); }
        if (upcoming.Count > 3) { order.Add(upcoming[3]); order.Add(all[0]); all.RemoveAt(0); }
        _deck.Clear();
        _deck.AddRange(all);
        _deck.AddRange(order);
        if (stacks is not null)
            foreach (var (id, stack) in stacks)
            {
                var p = Find(id)!;
                p.Stack = Math.Max(0, stack - p.InPot);
                p.AllIn = p.Stack == 0;
            }
    }

    // ---------- Ansicht ----------

    public PokerView View(string userId)
    {
        var seats = _players.Where(p => !p.Gone).Select(p =>
        {
            IReadOnlyList<FrenchCard> cards = Same(p.Id, userId) || p.Shown ? p.Hole.ToList()
                : p.InHand ? p.Hole.Select((_, i) => new FrenchCard(-1 - i, Suit.Spades, 0)).ToList()
                : [];
            return new PokerSeat(p.Id, p.Stack, p.Bet, p.Folded, p.AllIn, cards, p.LastAction, p.Won, p.HandName, p.Rebuys, p.Out);
        }).ToList();
        string? Id(int i) => i >= 0 && i < _players.Count ? _players[i].Id : null;
        return new PokerView(Hand, Stage, _board.ToList(), Pot, Id(_dealer) ?? "", Id(_small), Id(_big), seats, CurrentBet,
            MinRaiseTo, HandOver, _highlight.ToList());
    }

    private FrenchCard Pop()
    {
        var card = _deck[^1];
        _deck.RemoveAt(_deck.Count - 1);
        return card;
    }

    private int Next(int index)
    {
        for (var k = 1; k <= _players.Count; k++)
        {
            var i = (index + k) % _players.Count;
            if (_players[i].Active) return i;
        }
        return index;
    }

    private Player? Find(string userId) => _players.FirstOrDefault(p => Same(p.Id, userId));

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
