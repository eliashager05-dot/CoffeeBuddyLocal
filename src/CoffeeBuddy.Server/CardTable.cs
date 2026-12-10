using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Ein Kaffeeklatsch-Tisch: Lobby, Spielzustand und Regeln (<see cref="CardRules"/>). Nicht threadsicher und ohne
/// Netzwerk – der <see cref="CardTableService"/> sperrt und verschickt. Regelverstöße werfen <see cref="HubException"/>
/// mit lesbarer Meldung.
/// </summary>
public sealed class CardTable
{
    private readonly Random _random;
    private readonly List<Seat> _seats = [];
    private readonly List<PlayingCard> _deck = [];      // Ende = oben
    private readonly List<PlayingCard> _discard = [];   // Ende = oben
    private int _current;
    private bool _clockwise = true;
    private BeanSort? _wish;
    private bool _hasDrawn;
    /// <summary>Hat zuletzt auf eine Karte gespielt, ohne zu rufen; bis der Nächste etwas tut.</summary>
    private string? _catchable;
    /// <summary>Gesetzt, sobald ein Blackjack-Tisch startet.</summary>
    private BlackjackGame? _blackjack;

    public sealed class Seat(string userId, string displayName, AvatarRecipe? avatar, bool joined)
    {
        public string UserId { get; } = userId;
        public string DisplayName { get; set; } = displayName;
        public AvatarRecipe? Avatar { get; set; } = avatar;
        public bool Joined { get; set; } = joined;
        public List<PlayingCard> Hand { get; } = [];
        public bool Called { get; set; }
        public int Missed { get; set; }
    }

    public CardTable(Guid id, string hostId, string hostName, AvatarRecipe? hostAvatar, DateTimeOffset now, Random random,
        CardGame game = CardGame.Shedding)
    {
        Id = id;
        HostId = hostId;
        Game = Enum.IsDefined(game) ? game : throw new HubException("Unbekanntes Spiel");
        _random = random;
        _seats.Add(new Seat(hostId, hostName, hostAvatar, joined: true));
        Deadline = now + CardRules.LobbyTime;
        Log = game == CardGame.Blackjack ? $"{hostName} eröffnet einen Blackjack-Tisch." : $"{hostName} eröffnet den Kaffeeklatsch.";
    }

    public CardGame Game { get; }

    /// <summary>Blackjack-Runde (Tests); null beim Ablegespiel oder vor dem Start.</summary>
    public BlackjackGame? BlackjackRound => _blackjack;

    public Guid Id { get; }
    public string HostId { get; }
    public TablePhase Phase { get; private set; } = TablePhase.Lobby;
    /// <summary>Lobby: Start bis spätestens; im Spiel: Ende des laufenden Zugs.</summary>
    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; }
    public string? WinnerId { get; private set; }
    public IReadOnlyList<Seat> Seats => _seats;
    public string? CurrentId => Phase != TablePhase.Playing ? null : _blackjack is { } bj ? bj.CurrentId : _seats[_current].UserId;

    public bool Has(string userId) => Find(userId) is not null;

    public Seat? Find(string userId) => _seats.FirstOrDefault(s => Same(s.UserId, userId));

    // ---------- Lobby ----------

    public void Invite(string userId, string displayName, AvatarRecipe? avatar)
    {
        if (Phase != TablePhase.Lobby || Has(userId)) return;
        if (_seats.Count >= CardRules.MaxPlayers) throw new HubException($"Höchstens {CardRules.MaxPlayers} Leute an einem Tisch");
        _seats.Add(new Seat(userId, displayName, avatar, joined: false));
    }

    /// <summary>Zusagen oder absagen (dann ist der Platz weg).</summary>
    public void Answer(string userId, bool join)
    {
        var seat = Find(userId) ?? throw new HubException("Du bist an diesem Tisch nicht eingeladen");
        if (Phase != TablePhase.Lobby) throw new HubException(Phase == TablePhase.Playing ? "Das Spiel läuft schon" : "Das Spiel ist schon vorbei");
        if (seat.Joined) return;
        if (join)
        {
            seat.Joined = true;
            Log = $"{seat.DisplayName} ist dabei.";
        }
        else
        {
            _seats.Remove(seat);
            Log = $"{seat.DisplayName} hat keine Zeit.";
        }
    }

    /// <summary>Teilen und loslegen; wer noch nicht zugesagt hat, fliegt raus (zurückgegeben).</summary>
    public IReadOnlyList<Seat> Start(string userId, DateTimeOffset now)
    {
        if (!Same(userId, HostId)) throw new HubException("Nur wer den Tisch eröffnet hat, kann starten");
        if (Phase != TablePhase.Lobby) throw new HubException("Das Spiel läuft schon");
        if (_seats.Count(s => s.Joined) < CardRules.MinPlayers)
            throw new HubException($"Es braucht mindestens {CardRules.MinPlayers} Leute");

        var dropped = _seats.Where(s => !s.Joined).ToList();
        _seats.RemoveAll(s => !s.Joined);
        if (Game == CardGame.Blackjack)
        {
            _blackjack = new BlackjackGame(_seats, _random);
            Phase = TablePhase.Playing;
            _blackjack.Deal(now);
            SyncBlackjack();
            return dropped;
        }
        _deck.AddRange(CardRules.NewDeck());
        Shuffle(_deck);
        for (var round = 0; round < CardRules.HandSize; round++)
            foreach (var seat in _seats) seat.Hand.Add(Pop());
        // Erste Karte: eine Zahl, damit niemand gleich bestraft wird
        var first = _deck.FindLastIndex(c => c.Kind == CardKind.Number);
        _discard.Add(_deck[first]);
        _deck.RemoveAt(first);

        Phase = TablePhase.Playing;
        _current = _random.Next(_seats.Count);
        Deadline = now + CardRules.TurnTime;
        Log = $"Los geht's! {_seats[_current].DisplayName} fängt an.";
        return dropped;
    }

    // ---------- Spiel ----------

    public void Play(string userId, int cardId, BeanSort? wish, bool lastBean, DateTimeOffset now)
    {
        var seat = OnTurn(userId);
        var card = seat.Hand.FirstOrDefault(c => c.Id == cardId) ?? throw new HubException("Die Karte hast du nicht");
        if (!CardRules.CanPlay(card, Top, _wish)) throw new HubException($"{CardRules.Name(card)} passt hier nicht");
        if (card.IsWish && wish is null) throw new HubException("Wünsch dir eine Sorte");
        if (wish is { } w && !Enum.IsDefined(w)) throw new HubException("Unbekannte Sorte");

        seat.Hand.Remove(card);
        seat.Missed = 0;
        _discard.Add(card);
        _wish = card.IsWish ? wish : null;
        _hasDrawn = false;
        var log = $"{seat.DisplayName} spielt {CardRules.Name(card)}"
                  + (card.IsWish ? $" und wünscht sich {CardRules.SortName(wish!.Value)}" : "") + ".";

        if (seat.Hand.Count == 0)
        {
            Phase = TablePhase.Finished;
            WinnerId = seat.UserId;
            _catchable = null;
            Log = log + $" {seat.DisplayName} hat keine Karten mehr und gewinnt!";
            return;
        }
        seat.Called = seat.Hand.Count == 1 && lastBean;
        if (seat.Hand.Count == 1) log += lastBean ? " ☕ Letzte Bohne!" : "";
        _catchable = seat.Hand.Count == 1 && !lastBean ? seat.UserId : null;

        var skip = false;
        switch (card.Kind)
        {
            case CardKind.Pause:
                skip = true;
                break;
            case CardKind.Turn:
                _clockwise = !_clockwise;
                skip = _seats.Count == 2;   // zu zweit wie eine Pause
                break;
            case CardKind.PlusTwo:
            case CardKind.WishPlusFour:
            {
                var victim = _seats[Next(_current)];
                var count = card.Kind == CardKind.PlusTwo ? 2 : 4;
                Give(victim, count);
                log += $" {victim.DisplayName} zieht {count}.";
                skip = true;
                break;
            }
        }
        if (skip && card.Kind is CardKind.Pause or CardKind.Turn) log += $" {_seats[Next(_current)].DisplayName} setzt aus.";
        Advance(skip ? 2 : 1, now);
        Log = log;
    }

    public void Draw(string userId, DateTimeOffset now)
    {
        var seat = OnTurn(userId);
        if (_hasDrawn) throw new HubException("Du hast schon gezogen – spiel aus oder passe");
        seat.Missed = 0;
        var drawn = Give(seat, 1);
        _hasDrawn = true;
        Log = drawn == 0 ? $"{seat.DisplayName} will ziehen, aber der Stapel ist leer." : $"{seat.DisplayName} zieht eine Karte.";
        Deadline = now + CardRules.TurnTime;
    }

    public void Pass(string userId, DateTimeOffset now)
    {
        var seat = OnTurn(userId);
        if (!_hasDrawn) throw new HubException("Erst ziehen, dann passen");
        Advance(1, now);
        Log = $"{seat.DisplayName} passt.";
    }

    /// <summary>Blackjack: ziehen, bleiben, verdoppeln, nächste Runde.</summary>
    public void Blackjack(string userId, BlackjackAction action, DateTimeOffset now)
    {
        if (Phase != TablePhase.Playing) throw new HubException(Phase == TablePhase.Lobby ? "Das Spiel hat noch nicht angefangen" : "Das Spiel ist vorbei");
        var seat = Find(userId) ?? throw new HubException("Du sitzt nicht an diesem Tisch");
        if (_blackjack is null) throw new HubException("Hier wird nicht Blackjack gespielt");
        if (!Enum.IsDefined(action)) throw new HubException("Unbekannter Zug");
        _blackjack.Act(userId, action, now);
        if (action != BlackjackAction.NextRound) seat.Missed = 0;
        SyncBlackjack();
    }

    private void SyncBlackjack()
    {
        Deadline = _blackjack!.Deadline;
        Log = _blackjack.Log;
    }

    /// <summary>„Erwischt!“: wer auf eine Karte gespielt hat, ohne zu rufen, zieht Strafkarten.</summary>
    public void Catch(string userId, string target)
    {
        if (_blackjack is not null) throw new HubException("Hier wird Blackjack gespielt");
        var catcher = Find(userId) ?? throw new HubException("Du sitzt nicht an diesem Tisch");
        if (Phase != TablePhase.Playing) throw new HubException("Das Spiel läuft gerade nicht");
        if (Same(userId, target)) throw new HubException("Dich selbst kannst du nicht erwischen");
        var seat = Find(target);
        if (seat is null || _catchable is null || !Same(_catchable, target))
            throw new HubException("Zu spät – da gibt es nichts mehr zu erwischen");
        _catchable = null;
        Give(seat, CardRules.CatchPenalty);
        Log = $"{catcher.DisplayName} erwischt {seat.DisplayName}: „Letzte Bohne!“ vergessen – {CardRules.CatchPenalty} Strafkarten.";
    }

    /// <summary>Zug abgelaufen: der Server zieht für ihn und passt. Gibt den Platz zurück, wenn er zu oft geschlafen hat.</summary>
    public Seat? Timeout(DateTimeOffset now)
    {
        if (Phase != TablePhase.Playing || now < Deadline) return null;
        if (_blackjack is not null)
        {
            var sleeper = _blackjack.Timeout(now) is { } id ? Find(id) : null;
            if (sleeper is not null && ++sleeper.Missed >= CardRules.MaxMissedTurns)
            {
                Leave(sleeper.UserId, now);
                Log = $"{sleeper.DisplayName} schläft am Tisch ein und muss gehen. " + Log;
                return sleeper;
            }
            SyncBlackjack();
            return null;
        }
        var seat = _seats[_current];
        _catchable = null;
        if (!_hasDrawn) Give(seat, 1);
        seat.Missed++;
        if (seat.Missed >= CardRules.MaxMissedTurns)
        {
            Leave(seat.UserId, now);
            Log = $"{seat.DisplayName} schläft am Tisch ein und muss gehen.";
            return seat;
        }
        Advance(1, now);
        Log = $"{seat.DisplayName} war zu langsam: eine Karte gezogen und gepasst.";
        return null;
    }

    /// <summary>Verlassen: seine Karten kommen unter den Stapel. Bleibt nur einer übrig, gewinnt er.</summary>
    public void Leave(string userId, DateTimeOffset now)
    {
        var seat = Find(userId);
        if (seat is null) return;
        var index = _seats.IndexOf(seat);
        _deck.InsertRange(0, seat.Hand);
        seat.Hand.Clear();
        if (_catchable is not null && Same(_catchable, userId)) _catchable = null;
        _seats.RemoveAt(index);
        Log = $"{seat.DisplayName} verlässt den Tisch.";
        if (Phase != TablePhase.Playing) return;

        if (_blackjack is not null)
        {
            // Blackjack geht auch allein gegen den Barista weiter
            if (_seats.Count == 0)
            {
                Phase = TablePhase.Finished;
                return;
            }
            var log = Log;
            _blackjack.Remove(userId, now);
            SyncBlackjack();
            Log = log + " " + Log;
            return;
        }

        if (_seats.Count < CardRules.MinPlayers)
        {
            Phase = TablePhase.Finished;
            WinnerId = _seats.FirstOrDefault()?.UserId;
            Log += WinnerId is null ? "" : $" {_seats[0].DisplayName} bleibt übrig und gewinnt.";
            return;
        }
        var wasOnTurn = index == _current;
        if (index < _current) _current--;
        if (wasOnTurn)
        {
            // Der Nächste in Spielrichtung rückt nach: im Uhrzeigersinn sitzt er jetzt auf demselben Index
            _current = _clockwise ? _current % _seats.Count : (_current - 1 + _seats.Count) % _seats.Count;
            _hasDrawn = false;
            Deadline = now + CardRules.TurnTime;
        }
    }

    // ---------- Ansicht ----------

    public PlayingCard? Top => _discard.Count == 0 ? null : _discard[^1];

    /// <summary>Alle Karten im Spiel: Stapel, Ablage und Hände (Tests: es geht keine verloren).</summary>
    public int CardsInPlay => _deck.Count + _discard.Count + _seats.Sum(s => s.Hand.Count);

    public CardTableView View(string userId)
    {
        var me = Find(userId);
        var onTurn = CurrentId is { } current && Same(current, userId);
        if (Game == CardGame.Blackjack)
        {
            var bj = _blackjack?.View();
            return new CardTableView(Id, HostId, Phase,
                _seats.Select(s => new TableSeat(s.UserId, s.DisplayName, s.Avatar, s.Joined,
                    bj?.Hands.FirstOrDefault(h => Same(h.UserId, s.UserId))?.Cards.Count ?? 0, false, false)).ToList(),
                CurrentId, true, null, null, 0, [], false, Phase == TablePhase.Finished ? null : Deadline, Log, WinnerId)
            {
                Game = Game,
                Blackjack = bj,
            };
        }
        return new CardTableView(Id, HostId, Phase,
            _seats.Select(s => new TableSeat(s.UserId, s.DisplayName, s.Avatar, s.Joined, s.Hand.Count,
                s.Called && s.Hand.Count == 1, _catchable is not null && Same(_catchable, s.UserId))).ToList(),
            CurrentId, _clockwise, Top, _wish, _deck.Count,
            me?.Hand.OrderBy(c => c.Sort is null ? 9 : (int)c.Sort).ThenBy(c => c.Kind).ThenBy(c => c.Number).ToList() ?? [],
            onTurn && _hasDrawn, Phase == TablePhase.Finished ? null : Deadline, Log, WinnerId);
    }

    // ---------- intern ----------

    private Seat OnTurn(string userId)
    {
        if (_blackjack is not null) throw new HubException("Hier wird Blackjack gespielt");
        if (Phase != TablePhase.Playing) throw new HubException(Phase == TablePhase.Lobby ? "Das Spiel hat noch nicht angefangen" : "Das Spiel ist vorbei");
        var seat = Find(userId) ?? throw new HubException("Du sitzt nicht an diesem Tisch");
        if (!ReferenceEquals(seat, _seats[_current])) throw new HubException($"{_seats[_current].DisplayName} ist dran");
        // Wer ruft, hat seine Chance verpasst, sobald der Nächste spielt
        if (_catchable is not null && !Same(_catchable, userId)) _catchable = null;
        return seat;
    }

    private int Next(int from, int steps = 1)
    {
        var n = _seats.Count;
        return ((from + (_clockwise ? steps : -steps)) % n + n) % n;
    }

    private void Advance(int steps, DateTimeOffset now)
    {
        _current = Next(_current, steps);
        _hasDrawn = false;
        Deadline = now + CardRules.TurnTime;
    }

    /// <summary>Gibt bis zu <paramref name="count"/> Karten; liefert, wie viele es wirklich waren (Stapel leer).</summary>
    private int Give(Seat seat, int count)
    {
        var given = 0;
        for (; given < count; given++)
        {
            if (_deck.Count == 0) Reshuffle();
            if (_deck.Count == 0) break;
            seat.Hand.Add(Pop());
        }
        if (seat.Hand.Count > 1) seat.Called = false;
        return given;
    }

    /// <summary>Ablagestapel (bis auf die oberste Karte) mischen und als neuen Stapel nehmen.</summary>
    private void Reshuffle()
    {
        if (_discard.Count <= 1) return;
        var top = _discard[^1];
        _deck.AddRange(_discard.Take(_discard.Count - 1));
        _discard.Clear();
        _discard.Add(top);
        Shuffle(_deck);
    }

    private PlayingCard Pop()
    {
        var card = _deck[^1];
        _deck.RemoveAt(_deck.Count - 1);
        return card;
    }

    private void Shuffle(List<PlayingCard> cards)
    {
        for (var i = cards.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (cards[i], cards[j]) = (cards[j], cards[i]);
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tests: Hände (der genannten Plätze), oberste Karte und wer dran ist gezielt setzen.</summary>
    public void Rig(IReadOnlyDictionary<string, PlayingCard[]> hands, PlayingCard top, string current)
    {
        var wanted = hands.Values.SelectMany(h => h).Append(top).Select(c => c.Id).ToHashSet();
        _deck.InsertRange(0, _discard);
        _discard.Clear();
        foreach (var seat in _seats.Where(s => hands.ContainsKey(s.UserId)))
        {
            _deck.InsertRange(0, seat.Hand);
            seat.Hand.Clear();
        }
        // Andere Hände geben gewünschte Karten ab und bekommen dafür andere
        foreach (var seat in _seats.Where(s => !hands.ContainsKey(s.UserId)))
        {
            for (var i = 0; i < seat.Hand.Count; i++)
            {
                if (!wanted.Contains(seat.Hand[i].Id)) continue;
                var swap = _deck.FindLastIndex(c => !wanted.Contains(c.Id));
                (seat.Hand[i], _deck[swap]) = (_deck[swap], seat.Hand[i]);
            }
        }
        _deck.RemoveAll(c => wanted.Contains(c.Id));
        foreach (var seat in _seats.Where(s => hands.ContainsKey(s.UserId))) seat.Hand.AddRange(hands[seat.UserId]);
        _discard.Add(top);
        _current = _seats.FindIndex(s => Same(s.UserId, current));
        _wish = null;
        _hasDrawn = false;
        _catchable = null;
    }
}
