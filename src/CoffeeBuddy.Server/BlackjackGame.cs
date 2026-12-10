using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Blackjack an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>): jeder gegen den Barista, um Spaß-Bohnen
/// (<see cref="BlackjackRules"/>). Reihum ziehen, bleiben oder verdoppeln; danach zieht der Barista bis 17 und rechnet ab.
/// Die nächste Runde gibt es auf Knopfdruck oder nach <see cref="BlackjackRules.RoundBreak"/>. Nicht threadsicher.
/// </summary>
public sealed class BlackjackGame : ITableGame
{
    private readonly IReadOnlyList<CardTable.Seat> _seats;   // die Liste des Tisches: wer geht, fehlt hier auch
    private readonly Random _random;
    private readonly List<FrenchCard> _shoe = [];            // Ende = oben
    private readonly List<FrenchCard> _discards = [];        // gespielte Karten bis zum nächsten Mischen
    private readonly List<FrenchCard> _dealer = [];
    private readonly Dictionary<string, Hand> _hands = new(StringComparer.OrdinalIgnoreCase);

    private sealed class Hand
    {
        public List<FrenchCard> Cards { get; } = [];
        public HandState State { get; set; }
        public int Bet { get; set; }
        public int Balance { get; set; } = BlackjackRules.StartBalance;
        public int? Result { get; set; }
    }

    public BlackjackGame(IReadOnlyList<CardTable.Seat> seats, Random random)
    {
        _seats = seats;
        _random = random;
    }

    /// <summary>Blackjack läuft, solange jemand am Tisch sitzt.</summary>
    public bool Over => false;
    public string? WinnerId => null;

    public void Begin(DateTimeOffset now) => Deal(now);

    public int CardCount(string userId) => _hands.TryGetValue(userId, out var h) ? h.Cards.Count : 0;

    public int Round { get; private set; }
    public bool RoundOver { get; private set; }
    public string? CurrentId { get; private set; }
    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; } = "";

    /// <summary>Alle Karten: Schuh, Ablage, Barista, Hände (Tests: es geht keine verloren).</summary>
    public int CardsInPlay => _shoe.Count + _discards.Count + _dealer.Count + _hands.Values.Sum(h => h.Cards.Count);

    /// <summary>Neue Runde: Einsätze, je zwei Karten, die zweite des Baristas verdeckt.</summary>
    public void Deal(DateTimeOffset now)
    {
        Round++;
        RoundOver = false;
        var log = new List<string>();
        // Alte Karten auf die Ablage; ist der Schuh zu leer, alles neu mischen
        Discard(_dealer);
        foreach (var hand in _hands.Values) Discard(hand.Cards);
        if (_shoe.Count + _discards.Count == 0) FillShoe();
        else if (_shoe.Count < (_seats.Count + 1) * 6)
        {
            Reshuffle();
            log.Add("Der Barista mischt neu.");
        }
        foreach (var seat in _seats)
        {
            if (!_hands.TryGetValue(seat.UserId, out var hand)) _hands[seat.UserId] = hand = new Hand();
            if (hand.Balance < BlackjackRules.Bet)
            {
                hand.Balance = BlackjackRules.StartBalance;
                log.Add($"{seat.DisplayName} bekommt eine neue Tüte Bohnen.");
            }
            hand.State = HandState.Playing;
            hand.Bet = BlackjackRules.Bet;
            hand.Result = null;
        }
        for (var i = 0; i < 2; i++)
        {
            foreach (var seat in _seats) _hands[seat.UserId].Cards.Add(Pop());
            _dealer.Add(Pop());
        }
        foreach (var seat in _seats)
        {
            var hand = _hands[seat.UserId];
            if (BlackjackRules.IsBlackjack(hand.Cards))
            {
                hand.State = HandState.Blackjack;
                log.Add($"{seat.DisplayName} hat Blackjack!");
            }
        }

        if (BlackjackRules.IsBlackjack(_dealer))
        {
            log.Add("Der Barista hat Blackjack!");
            Settle(now, log);
            return;
        }
        log.Insert(0, $"Runde {Round}: die Karten sind gegeben.");
        Next(now, log);
    }

    public void Act(string userId, BlackjackAction action, DateTimeOffset now)
    {
        if (action == BlackjackAction.NextRound)
        {
            if (!RoundOver) throw new HubException("Die Runde läuft noch");
            Deal(now);
            return;
        }
        if (RoundOver) throw new HubException("Die Runde ist vorbei – gleich wird neu gegeben");
        if (CurrentId is null || !string.Equals(CurrentId, userId, StringComparison.OrdinalIgnoreCase))
            throw new HubException($"{NameOf(CurrentId)} ist dran");
        var hand = _hands[userId];
        var name = NameOf(userId);
        var log = new List<string>();
        switch (action)
        {
            case BlackjackAction.Hit:
            {
                var card = Pop();
                hand.Cards.Add(card);
                log.Add($"{name} zieht {BlackjackRules.Name(card)} – {Describe(hand)}.");
                break;
            }
            case BlackjackAction.Stand:
                hand.State = HandState.Stood;
                log.Add($"{name} bleibt bei {BlackjackRules.Total(hand.Cards)}.");
                break;
            case BlackjackAction.Double:
            {
                if (hand.Cards.Count != 2) throw new HubException("Verdoppeln geht nur mit den ersten zwei Karten");
                hand.Bet *= 2;
                var card = Pop();
                hand.Cards.Add(card);
                if (hand.State == HandState.Playing) hand.State = HandState.Stood;
                log.Add($"{name} verdoppelt und zieht {BlackjackRules.Name(card)} – {Describe(hand)}.");
                break;
            }
            default:
                throw new HubException("Unbekannter Zug");
        }
        var total = BlackjackRules.Total(hand.Cards);
        if (total > 21) hand.State = HandState.Bust;
        else if (total == 21 && hand.State == HandState.Playing) hand.State = HandState.Stood;

        if (hand.State == HandState.Playing)
        {
            Deadline = now + CardRules.TurnTime;
            Log = string.Join(" ", log);
        }
        else Next(now, log);
    }

    /// <summary>Zeit abgelaufen: in der Pause wird neu gegeben, sonst bleibt der Spieler stehen (zurückgegeben).</summary>
    public string? Timeout(DateTimeOffset now)
    {
        if (now < Deadline) return null;
        if (RoundOver)
        {
            Deal(now);
            return null;
        }
        if (CurrentId is not { } sleeper) return null;
        _hands[sleeper].State = HandState.Stood;
        Next(now, [$"{NameOf(sleeper)} war zu langsam und bleibt bei {BlackjackRules.Total(_hands[sleeper].Cards)}."]);
        return sleeper;
    }

    /// <summary>Jemand ist gegangen (schon aus der Liste der Plätze): seine Hand fällt weg.</summary>
    public void Remove(string userId, DateTimeOffset now)
    {
        if (!_hands.Remove(userId, out var hand)) return;
        Discard(hand.Cards);
        if (!RoundOver && string.Equals(CurrentId, userId, StringComparison.OrdinalIgnoreCase)) Next(now, []);
    }

    public BlackjackView View()
    {
        var reveal = RoundOver;
        var dealer = _dealer.Select((c, i) => i == 1 && !reveal ? new FrenchCard(-1, Suit.Spades, 0) : c).ToList();
        return new BlackjackView(dealer, reveal ? BlackjackRules.Total(_dealer) : null,
            _seats.Where(s => _hands.ContainsKey(s.UserId)).Select(s =>
            {
                var h = _hands[s.UserId];
                return new BlackjackHand(s.UserId, h.Cards.ToList(), BlackjackRules.Total(h.Cards), h.State, h.Bet, h.Balance, h.Result);
            }).ToList(),
            Round, RoundOver);
    }

    public int Balance(string userId) => _hands.TryGetValue(userId, out var h) ? h.Balance : BlackjackRules.StartBalance;

    // ---------- intern ----------

    /// <summary>Nächster, der noch spielt; gibt es keinen, ist der Barista dran.</summary>
    private void Next(DateTimeOffset now, List<string> log)
    {
        CurrentId = _seats.FirstOrDefault(s => _hands.TryGetValue(s.UserId, out var h) && h.State == HandState.Playing)?.UserId;
        if (CurrentId is null)
        {
            Settle(now, log);
            return;
        }
        Deadline = now + CardRules.TurnTime;
        log.Add($"{NameOf(CurrentId)} ist dran.");
        Log = string.Join(" ", log.Where(l => l.Length > 0));
    }

    /// <summary>Barista zieht bis 17 (nur wenn noch jemand im Rennen ist) und rechnet ab.</summary>
    private void Settle(DateTimeOffset now, List<string> log)
    {
        CurrentId = null;
        var dealerBlackjack = BlackjackRules.IsBlackjack(_dealer);
        var alive = _hands.Values.Any(h => h.State is HandState.Stood);
        if (!dealerBlackjack && alive)
            while (BlackjackRules.Total(_dealer) < 17) _dealer.Add(Pop());
        var dealer = BlackjackRules.Total(_dealer);
        if (!dealerBlackjack) log.Add(dealer > 21 ? $"Der Barista hat {dealer} – überkauft!" : $"Der Barista hat {dealer}.");

        var outcomes = new List<string>();
        foreach (var seat in _seats)
        {
            if (!_hands.TryGetValue(seat.UserId, out var h)) continue;
            var total = BlackjackRules.Total(h.Cards);
            h.Result = h.State switch
            {
                HandState.Bust => -h.Bet,
                HandState.Blackjack => dealerBlackjack ? 0 : h.Bet * 3 / 2,
                _ when dealerBlackjack => -h.Bet,
                _ when dealer > 21 || total > dealer => h.Bet,
                _ when total == dealer => 0,
                _ => -h.Bet,
            };
            h.Balance += h.Result.Value;
            outcomes.Add(h.Result switch
            {
                > 0 => $"{seat.DisplayName} +{h.Result}",
                < 0 => $"{seat.DisplayName} {h.Result}",
                _ => $"{seat.DisplayName} ±0",
            });
        }
        if (outcomes.Count > 0) log.Add("Bohnen: " + string.Join(", ", outcomes) + ".");
        RoundOver = true;
        Deadline = now + BlackjackRules.RoundBreak;
        Log = string.Join(" ", log.Where(l => l.Length > 0));
    }

    private static string Describe(Hand hand)
    {
        var total = BlackjackRules.Total(hand.Cards);
        return total > 21 ? $"{total}, überkauft!" : total.ToString();
    }

    private string NameOf(string? userId) =>
        _seats.FirstOrDefault(s => string.Equals(s.UserId, userId, StringComparison.OrdinalIgnoreCase))?.DisplayName ?? "Der Barista";

    private FrenchCard Pop()
    {
        if (_shoe.Count == 0) Reshuffle();   // sehr viele Spieler und Karten: die Ablage kommt mitten in der Runde zurück
        if (_shoe.Count == 0) throw new HubException("Dem Barista sind die Karten ausgegangen");
        var card = _shoe[^1];
        _shoe.RemoveAt(_shoe.Count - 1);
        return card;
    }

    private void Discard(List<FrenchCard> cards)
    {
        _discards.AddRange(cards);
        cards.Clear();
    }

    private void FillShoe()
    {
        _shoe.AddRange(BlackjackRules.NewShoe());
        Shuffle();
    }

    private void Reshuffle()
    {
        _shoe.AddRange(_discards);
        _discards.Clear();
        Shuffle();
    }

    private void Shuffle()
    {
        for (var i = _shoe.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (_shoe[i], _shoe[j]) = (_shoe[j], _shoe[i]);
        }
    }

    /// <summary>Tests: die nächsten Karten aus dem Schuh festlegen (die erste wird zuerst gegeben).
    /// Die Karten dürfen gerade nicht auf dem Tisch liegen.</summary>
    public void Stack(params FrenchCard[] next)
    {
        if (_shoe.Count + _discards.Count == 0) FillShoe();
        else if (_shoe.Count < 40) Reshuffle();
        foreach (var card in next.Reverse())
        {
            if (_shoe.RemoveAll(c => c.Id == card.Id) + _discards.RemoveAll(c => c.Id == card.Id) != 1)
                throw new InvalidOperationException($"{BlackjackRules.Name(card)} liegt auf dem Tisch");
            _shoe.Add(card);
        }
    }
}
