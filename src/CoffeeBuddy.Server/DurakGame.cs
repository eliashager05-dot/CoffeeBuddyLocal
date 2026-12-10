using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Durak an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>), Regeln in <see cref="DurakRules"/>: 36 Karten,
/// Trumpf ist die unterste Karte des Talons. Der Angreifer legt aus, alle außer dem Verteidiger dürfen passende Werte
/// beilegen; der Verteidiger schlägt oder nimmt auf. Ist alles geschlagen und niemand legt mehr bei, kommen die Karten
/// weg und der Verteidiger greift als Nächster an. Wer bei leerem Talon keine Karten mehr hat, ist raus; der Letzte
/// mit Karten ist der Durak. Nicht threadsicher.
/// </summary>
public sealed class DurakGame : ITableGame
{
    private readonly Random _random;
    private readonly List<string> _order;                  // Sitzordnung beim Start; wer geht, bleibt drin (nur nicht mehr aktiv)
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<FrenchCard>> _hands = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<FrenchCard> _talon = [];         // Ende = oben, [0] = offene Trumpfkarte
    private readonly List<FrenchCard> _discard = [];
    private readonly List<Pair> _table = [];
    private readonly HashSet<string> _done = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _out = [];
    private Suit _trump;
    private string _attacker = "", _defender = "";
    private int _limit;

    private sealed class Pair(FrenchCard attack)
    {
        public FrenchCard Attack { get; } = attack;
        public FrenchCard? Defense { get; set; }
    }

    public DurakGame(IReadOnlyList<CardTable.Seat> seats, Random random)
    {
        _random = random;
        _order = seats.Select(s => s.UserId).ToList();
        foreach (var seat in seats) _names[seat.UserId] = seat.DisplayName;
    }

    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; } = "";
    public bool Over { get; private set; }
    public string? WinnerId { get; private set; }
    public string? LoserId { get; private set; }
    public Suit Trump => _trump;
    public string Attacker => _attacker;
    public string Defender => _defender;

    /// <summary>Auf wen gewartet wird: leerer Tisch – Angreifer; offene Karten – Verteidiger; alles geschlagen – Angreifer (beilegen).</summary>
    public string? CurrentId => Over ? null
        : _table.Count == 0 ? _attacker
        : _table.Any(p => p.Defense is null) ? _defender
        : _attacker;

    /// <summary>Alle Karten: Talon, Ablage, Tisch, Hände (Tests: es geht keine verloren).</summary>
    public int CardsInPlay => _talon.Count + _discard.Count + _table.Sum(p => p.Defense is null ? 1 : 2) + _hands.Values.Sum(h => h.Count);

    public int CardCount(string userId) => _hands.TryGetValue(userId, out var h) ? h.Count : 0;

    public IReadOnlyList<FrenchCard> Hand(string userId) => _hands.TryGetValue(userId, out var h) ? h : [];

    public void Begin(DateTimeOffset now)
    {
        _talon.AddRange(DurakRules.NewDeck());
        Shuffle(_talon);
        FrenchCard? last = null;
        foreach (var id in _order) _hands[id] = [];
        for (var round = 0; round < DurakRules.HandSize; round++)
            foreach (var id in _order)
                if (_talon.Count > 0) _hands[id].Add(last = Pop());
        // Trumpf: unterste Karte des Talons; ist er leer (6 Leute), die zuletzt gegebene
        _trump = _talon.Count > 0 ? _talon[0].Suit : last!.Suit;

        var log = new List<string> { $"Trumpf ist {BlackjackRules.SuitSymbol(_trump)}." };
        var lowest = _order
            .Select(id => (id, card: _hands[id].Where(c => c.Suit == _trump).MinBy(c => DurakRules.Strength(c.Rank))))
            .Where(x => x.card is not null)
            .OrderBy(x => DurakRules.Strength(x.card!.Rank))
            .FirstOrDefault();
        string first;
        if (lowest.card is { } trump)
        {
            first = lowest.id;
            log.Add($"{Name(first)} hat den kleinsten Trumpf ({BlackjackRules.Name(trump)}).");
        }
        else first = _order[_random.Next(_order.Count)];
        BeginBout(first, now, log);
    }

    public void Act(string userId, DurakMove move, DateTimeOffset now)
    {
        if (Over) throw new HubException("Das Spiel ist vorbei");
        if (!Active(userId)) throw new HubException("Du hast keine Karten mehr und schaust nur noch zu");
        switch (move.Action)
        {
            case DurakAction.Attack:
                Attack(userId, move.CardId, now);
                break;
            case DurakAction.Defend:
                Defend(userId, move.CardId, move.Target, now);
                break;
            case DurakAction.Take:
                Take(userId, now);
                break;
            case DurakAction.Done:
                Done(userId, now);
                break;
            default:
                throw new HubException("Unbekannter Zug");
        }
    }

    private void Attack(string userId, int cardId, DateTimeOffset now)
    {
        if (Same(userId, _defender)) throw new HubException("Du verteidigst – schlagen oder aufnehmen");
        var hand = _hands[userId];
        var card = hand.FirstOrDefault(c => c.Id == cardId) ?? throw new HubException("Die Karte hast du nicht");
        if (_table.Count == 0)
        {
            if (!Same(userId, _attacker)) throw new HubException($"{Name(_attacker)} greift zuerst an");
        }
        else
        {
            if (!_table.Any(p => p.Attack.Rank == card.Rank || p.Defense?.Rank == card.Rank))
                throw new HubException("Beilegen geht nur mit einem Wert, der schon auf dem Tisch liegt");
            if (_table.Count >= _limit) throw new HubException("Mehr Karten gehen in diesem Angriff nicht");
            if (_table.Count(p => p.Defense is null) >= _hands[_defender].Count)
                throw new HubException($"{Name(_defender)} hat nicht genug Karten, um noch mehr zu schlagen");
        }
        hand.Remove(card);
        _table.Add(new Pair(card));
        _done.Clear();
        var log = new List<string>
        {
            _table.Count == 1 ? $"{Name(userId)} greift mit {BlackjackRules.Name(card)} an." : $"{Name(userId)} legt {BlackjackRules.Name(card)} bei.",
        };
        AfterChange(now, log);
    }

    private void Defend(string userId, int cardId, int target, DateTimeOffset now)
    {
        if (!Same(userId, _defender)) throw new HubException($"Nur {Name(_defender)} verteidigt");
        if (target < 0 || target >= _table.Count) throw new HubException("Diesen Angriff gibt es nicht");
        var pair = _table[target];
        if (pair.Defense is not null) throw new HubException("Diese Karte ist schon geschlagen");
        var hand = _hands[userId];
        var card = hand.FirstOrDefault(c => c.Id == cardId) ?? throw new HubException("Die Karte hast du nicht");
        if (!DurakRules.CanBeat(pair.Attack, card, _trump))
            throw new HubException($"{BlackjackRules.Name(card)} schlägt {BlackjackRules.Name(pair.Attack)} nicht");
        hand.Remove(card);
        pair.Defense = card;
        AfterChange(now, [$"{Name(userId)} schlägt {BlackjackRules.Name(pair.Attack)} mit {BlackjackRules.Name(card)}."]);
    }

    private void Take(string userId, DateTimeOffset now)
    {
        if (!Same(userId, _defender)) throw new HubException($"Nur {Name(_defender)} kann aufnehmen");
        if (!_table.Any(p => p.Defense is null)) throw new HubException("Es ist alles geschlagen – nichts aufzunehmen");
        EndBout(took: true, now, []);
    }

    private void Done(string userId, DateTimeOffset now)
    {
        if (Same(userId, _defender)) throw new HubException("Du verteidigst – schlagen oder aufnehmen");
        if (_table.Count == 0) throw new HubException("Erst muss angegriffen werden");
        if (!_done.Add(userId)) return;
        AfterChange(now, []);
    }

    /// <summary>Zeit abgelaufen: Angreifer legt seine kleinste Karte, Verteidiger nimmt auf, beim Beilegen ist der Durchgang vorbei.</summary>
    public string? Timeout(DateTimeOffset now)
    {
        if (Over || now < Deadline) return null;
        if (_table.Count == 0)
        {
            var sleeper = _attacker;
            var card = _hands[sleeper].OrderBy(c => c.Suit == _trump).ThenBy(c => DurakRules.Strength(c.Rank)).First();
            _hands[sleeper].Remove(card);
            _table.Add(new Pair(card));
            AfterChange(now, [$"{Name(sleeper)} war zu langsam – {BlackjackRules.Name(card)} wird ausgespielt."]);
            return sleeper;
        }
        if (_table.Any(p => p.Defense is null))
        {
            var sleeper = _defender;
            EndBout(took: true, now, [$"{Name(sleeper)} war zu langsam."]);
            return sleeper;
        }
        EndBout(took: false, now, []);
        return null;
    }

    /// <summary>Wer geht, dessen Karten kommen weg. War er Angreifer oder Verteidiger, beginnt ein neuer Durchgang.</summary>
    public void Remove(string userId, DateTimeOffset now)
    {
        if (Over || !Active(userId)) return;
        _discard.AddRange(_hands[userId]);
        _hands.Remove(userId);
        _done.Remove(userId);
        if (ActiveIds().Count() <= 1)
        {
            _discard.AddRange(_table.SelectMany(Cards));
            _table.Clear();
            Over = true;
            WinnerId = _out.FirstOrDefault() ?? ActiveIds().FirstOrDefault();
            Log = "Das Spiel ist vorbei.";
            return;
        }
        if (Same(userId, _attacker) || Same(userId, _defender))
        {
            _discard.AddRange(_table.SelectMany(Cards));
            _table.Clear();
            var next = Same(userId, _attacker) ? NextActive(userId)! : _attacker;
            BeginBout(next, now, ["Neuer Angriff."]);
            return;
        }
        AfterChange(now, []);
    }

    public DurakView View(string userId) => new(
        _trump,
        _talon.Count > 0 ? _talon[0] : null,
        _talon.Count,
        _table.Select(p => new DurakPair(p.Attack, p.Defense)).ToList(),
        Over ? null : _attacker,
        Over ? null : _defender,
        _hands.TryGetValue(userId, out var hand) ? DurakRules.Sort(hand, _trump) : [],
        _done.ToList(),
        _out.ToList(),
        LoserId,
        _limit);

    // ---------- intern ----------

    private void BeginBout(string attacker, DateTimeOffset now, List<string> log)
    {
        _table.Clear();
        _done.Clear();
        _attacker = attacker;
        _defender = NextActive(attacker)!;
        _limit = Math.Min(DurakRules.HandSize, _hands[_defender].Count);
        log.Add($"{Name(_attacker)} greift {Name(_defender)} an.");
        SetTurn(now, log);
    }

    /// <summary>Nach jedem Zug: ist alles geschlagen und kann oder will niemand mehr beilegen, ist der Durchgang vorbei.</summary>
    private void AfterChange(DateTimeOffset now, List<string> log)
    {
        if (_table.Count > 0 && _table.All(p => p.Defense is not null))
        {
            var ranks = _table.SelectMany(Cards).Select(c => c.Rank).ToHashSet();
            // Wer keine Karten mehr hat, kann nichts beilegen und muss auch nicht „Fertig“ sagen
            var throwers = ActiveIds().Where(id => !Same(id, _defender) && _hands[id].Count > 0).ToList();
            var full = _table.Count >= _limit || _hands[_defender].Count == 0;
            var nobodyCan = throwers.All(id => !_hands[id].Any(c => ranks.Contains(c.Rank)));
            var allDone = throwers.All(_done.Contains);
            if (full || nobodyCan || allDone)
            {
                EndBout(took: false, now, log);
                return;
            }
        }
        SetTurn(now, log);
    }

    private void EndBout(bool took, DateTimeOffset now, List<string> log)
    {
        var cards = _table.SelectMany(Cards).ToList();
        _table.Clear();
        if (took)
        {
            _hands[_defender].AddRange(cards);
            log.Add($"{Name(_defender)} nimmt {cards.Count} {(cards.Count == 1 ? "Karte" : "Karten")} auf.");
        }
        else
        {
            _discard.AddRange(cards);
            log.Add("Alles geschlagen – die Karten kommen weg.");
        }

        // Nachziehen: Angreifer zuerst, dann die anderen reihum, der Verteidiger zuletzt
        var order = Around(_attacker).Where(id => !Same(id, _defender)).Append(_defender).Where(Active).ToList();
        foreach (var id in order)
            while (_hands[id].Count < DurakRules.HandSize && _talon.Count > 0) _hands[id].Add(Pop());

        if (_talon.Count == 0)
            foreach (var id in order.Where(id => _hands[id].Count == 0))
            {
                _out.Add(id);
                log.Add(_out.Count == 1 ? $"🏁 {Name(id)} ist als Erste(r) raus!" : $"🏁 {Name(id)} ist raus.");
            }

        var active = ActiveIds().ToList();
        if (active.Count <= 1)
        {
            Over = true;
            LoserId = active.FirstOrDefault();
            WinnerId = _out.FirstOrDefault();
            log.Add(LoserId is null ? "Unentschieden – alle sind gleichzeitig raus." : $"{Name(LoserId)} ist der Durak! 🃏");
            Log = string.Join(" ", log);
            return;
        }
        var next = !took && Active(_defender) ? _defender : NextActive(_defender)!;
        BeginBout(next, now, log);
    }

    private void SetTurn(DateTimeOffset now, List<string> log)
    {
        var throwing = _table.Count > 0 && _table.All(p => p.Defense is not null);
        Deadline = now + (throwing ? DurakRules.ThrowInTime : CardRules.TurnTime);
        if (log.Count > 0) Log = string.Join(" ", log);
    }

    private static IEnumerable<FrenchCard> Cards(Pair pair) => pair.Defense is { } d ? [pair.Attack, d] : [pair.Attack];

    private bool Active(string id) => _hands.ContainsKey(id) && !_out.Contains(id, StringComparer.OrdinalIgnoreCase);

    private IEnumerable<string> ActiveIds() => _order.Where(Active);

    /// <summary>Alle Plätze reihum, beginnend bei <paramref name="from"/>.</summary>
    private IEnumerable<string> Around(string from)
    {
        var start = _order.FindIndex(id => Same(id, from));
        for (var i = 0; i < _order.Count; i++) yield return _order[(start + i) % _order.Count];
    }

    /// <summary>Der nächste Aktive nach <paramref name="from"/> (der selbst nicht mehr aktiv sein muss).</summary>
    private string? NextActive(string from) => Around(from).Skip(1).FirstOrDefault(Active);

    private string Name(string id) => _names.GetValueOrDefault(id, id);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private FrenchCard Pop()
    {
        var card = _talon[^1];
        _talon.RemoveAt(_talon.Count - 1);
        return card;
    }

    private void Shuffle(List<FrenchCard> cards)
    {
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    /// <summary>
    /// Tests: Hände, Trumpf und Angreifer festlegen. Vom Rest bleiben <paramref name="talon"/> Karten im Talon
    /// (eine Trumpfkarte unten, wenn möglich), die übrigen sind schon weg.
    /// </summary>
    public void Rig(IReadOnlyDictionary<string, FrenchCard[]> hands, Suit trump, string attacker, int talon, DateTimeOffset now)
    {
        var wanted = hands.Values.SelectMany(h => h).Select(c => c.Id).ToHashSet();
        var rest = DurakRules.NewDeck().Where(c => !wanted.Contains(c.Id)).ToList();
        _talon.Clear();
        _discard.Clear();
        _table.Clear();
        _out.Clear();
        _hands.Clear();
        foreach (var id in _order) _hands[id] = hands.TryGetValue(id, out var h) ? [.. h] : [];
        var bottom = rest.FirstOrDefault(c => c.Suit == trump);
        if (talon > 0 && bottom is not null)
        {
            rest.Remove(bottom);
            _talon.Add(bottom);
            _talon.AddRange(rest.Take(talon - 1));
            _discard.AddRange(rest.Skip(talon - 1));
        }
        else
        {
            _talon.AddRange(rest.Take(talon));
            _discard.AddRange(rest.Skip(talon));
        }
        _trump = trump;
        Over = false;
        LoserId = WinnerId = null;
        BeginBout(attacker, now, []);
    }
}
