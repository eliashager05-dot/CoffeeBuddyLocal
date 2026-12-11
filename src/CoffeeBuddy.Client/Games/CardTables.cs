using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Kaffeeklatsch auf Client-Seite: die Tische, an denen ich sitze oder zu denen ich eingeladen bin (jeweils der letzte
/// Stand vom Server), und alle Züge. Threadsicher; Ereignisse kommen auf beliebigen Threads.
/// </summary>
public sealed class CardTables
{
    private readonly IBuddyConnection _connection;
    private readonly BuddyDirectory _directory;
    private readonly ITrayNotifier _notifier;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, CardTableView> _tables = new();

    public CardTables(IBuddyConnection connection, BuddyDirectory directory, ITrayNotifier notifier)
    {
        _connection = connection;
        _directory = directory;
        _notifier = notifier;
        connection.CardTableChanged += Apply;
        connection.CardTableClosed += (id, reason) =>
        {
            if (Forget(id)) Closed?.Invoke(id, reason);
        };
    }

    /// <summary>Ein Tisch taucht zum ersten Mal auf: eigene Eröffnung oder Einladung.</summary>
    public event Action<CardTableView>? Opened;

    /// <summary>Neuer Stand eines bekannten Tisches.</summary>
    public event Action<CardTableView>? Changed;

    /// <summary>Der Tisch ist für mich zu (Grund; leer, wenn ich selbst gegangen bin oder abgesagt habe).</summary>
    public event Action<Guid, string>? Closed;

    public string Me => _connection.Me.UserId;

    public CardTableView? Find(Guid tableId)
    {
        lock (_lock) return _tables.GetValueOrDefault(tableId);
    }

    /// <summary>Offene Einladungen an mich.</summary>
    public IReadOnlyList<CardTableView> Invites
    {
        get
        {
            lock (_lock) return _tables.Values.Where(v => CardTexts.IsInvite(v, Me)).ToList();
        }
    }

    private void Apply(CardTableView view)
    {
        bool known;
        lock (_lock)
        {
            known = _tables.ContainsKey(view.TableId);
            _tables[view.TableId] = view;
        }
        if (known) Changed?.Invoke(view);
        else Opened?.Invoke(view);
    }

    private bool Forget(Guid tableId)
    {
        lock (_lock) return _tables.Remove(tableId);
    }

    /// <summary>Tisch eröffnen; wer nicht dabei sein kann, wird gemeldet. Fehler werden geworfen.</summary>
    public async Task<CardTableView> OpenAsync(IReadOnlyCollection<string> invited, CardGame game = CardGame.Shedding)
    {
        var wanted = invited.Where(i => !string.IsNullOrWhiteSpace(i) && !CardTexts.IsMe(i, Me))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var min = CardRules.MinPlayersFor(game) - 1;
        if (wanted.Length == 0 && min > 0) throw new InvalidOperationException("Lade mindestens einen Buddy ein");
        if (wanted.Length < min) throw new InvalidOperationException($"Für {CardRules.GameName(game)} braucht es mindestens {min + 1} Leute – lade mindestens {min} ein");
        var max = CardRules.MaxPlayersFor(game) - 1;
        if (wanted.Length > max)
            throw new InvalidOperationException(max == 1 ? $"{CardRules.GameName(game)} spielt man zu zweit – lade genau einen Buddy ein" : $"Höchstens {max} Mitspieler");
        var view = await _connection.OpenCardTableAsync(wanted, game);
        Apply(view);
        var missing = CardTexts.Missing(view, wanted).Select(_directory.NameOf).ToList();
        if (missing.Count > 0)
            _notifier.Notify(CardTexts.Name, $"{CardTexts.Join(missing)} {(missing.Count == 1 ? "kann" : "können")} gerade nicht mitspielen.");
        return view;
    }

    /// <summary>Einladung annehmen oder ablehnen; abgelehnt ist der Tisch für mich zu.</summary>
    public async Task AnswerAsync(Guid tableId, bool join)
    {
        await _connection.AnswerCardTableAsync(tableId, join);
        if (!join && Forget(tableId)) Closed?.Invoke(tableId, "");
    }

    public Task StartAsync(Guid tableId) => _connection.StartCardTableAsync(tableId);

    /// <param name="wish">Pflicht bei Wunschkarten.</param>
    public Task PlayAsync(Guid tableId, PlayingCard card, BeanSort? wish, bool lastBean)
    {
        if (card.IsWish && wish is null) throw new InvalidOperationException("Wünsch dir eine Sorte");
        return _connection.PlayCardAsync(tableId, card.Id, card.IsWish ? wish : null, lastBean);
    }

    public Task DrawAsync(Guid tableId) => _connection.DrawCardAsync(tableId);

    public Task PassAsync(Guid tableId) => _connection.PassTurnAsync(tableId);

    public Task CatchAsync(Guid tableId, string userId) => _connection.CatchLastBeanAsync(tableId, userId);

    /// <summary>Blackjack: ziehen, bleiben, verdoppeln oder die nächste Runde geben lassen.</summary>
    public Task BlackjackAsync(Guid tableId, BlackjackAction action) => _connection.BlackjackMoveAsync(tableId, action);

    /// <summary>Durak: angreifen bzw. beilegen.</summary>
    public Task DurakAttackAsync(Guid tableId, FrenchCard card) => _connection.DurakMoveAsync(tableId, new DurakMove(DurakAction.Attack, card.Id));

    /// <summary>Durak: den Angriff Nummer <paramref name="target"/> mit <paramref name="card"/> schlagen.</summary>
    public Task DurakDefendAsync(Guid tableId, FrenchCard card, int target) =>
        _connection.DurakMoveAsync(tableId, new DurakMove(DurakAction.Defend, card.Id, target));

    public Task DurakTakeAsync(Guid tableId) => _connection.DurakMoveAsync(tableId, new DurakMove(DurakAction.Take));

    public Task DurakDoneAsync(Guid tableId) => _connection.DurakMoveAsync(tableId, new DurakMove(DurakAction.Done));

    /// <summary>Tic-Tac-Toe: Feld 0–8 setzen.</summary>
    public Task TicTacToeAsync(Guid tableId, int cell)
    {
        if (cell is < 0 or > 8) throw new InvalidOperationException("Dieses Feld gibt es nicht");
        return _connection.TicTacToeMoveAsync(tableId, cell);
    }

    public Task RematchAsync(Guid tableId) => _connection.TicTacToeMoveAsync(tableId, TicTacToeRules.Rematch);

    /// <summary>Saboteur: ein Zug (Laufrichtung, Aufgabe, Sabotage, melden, Glocke, Lüftung, abstimmen, Chat).</summary>
    public Task SaboteurAsync(Guid tableId, SaboteurMove move)
    {
        if (move.Action == SaboteurAction.Chat && string.IsNullOrWhiteSpace(move.Text)) return Task.CompletedTask;
        return _connection.SaboteurMoveAsync(tableId, move);
    }

    /// <summary>Bohnenrausch: drehen (auch in den Freispielen).</summary>
    public Task SpinAsync(Guid tableId) => _connection.SlotMoveAsync(tableId, new SlotMove(SlotAction.Spin));

    /// <summary>Bohnenrausch: Einsatz je Linie (einer aus <see cref="SlotRules.Bets"/>).</summary>
    public Task SetSlotBetAsync(Guid tableId, int bet)
    {
        if (!SlotRules.Bets.Contains(bet)) throw new InvalidOperationException("Diesen Einsatz gibt es nicht");
        return _connection.SlotMoveAsync(tableId, new SlotMove(SlotAction.SetBet, bet));
    }

    public Task CollectAsync(Guid tableId) => _connection.SlotMoveAsync(tableId, new SlotMove(SlotAction.Collect));

    /// <summary>Bohnenrausch-Risiko: rot oder schwarz.</summary>
    public Task GambleAsync(Guid tableId, bool red) =>
        _connection.SlotMoveAsync(tableId, new SlotMove(red ? SlotAction.GambleRed : SlotAction.GambleBlack));

    /// <summary>Poker: passen, schieben, mitgehen, erhöhen (auf <see cref="PokerMove.Amount"/>), all-in.</summary>
    public Task PokerAsync(Guid tableId, PokerMove move)
    {
        if (move.Action == PokerAction.Raise && move.Amount <= 0) throw new InvalidOperationException("Wie viel willst du setzen?");
        return _connection.PokerMoveAsync(tableId, move);
    }

    /// <summary>Tisch verlassen (oder als Gastgeber die Lobby abräumen); ein vorbei-Tisch wird nur vergessen.</summary>
    public async Task LeaveAsync(Guid tableId)
    {
        var view = Find(tableId);
        try
        {
            if (view is not { Phase: TablePhase.Finished }) await _connection.LeaveCardTableAsync(tableId);
        }
        finally
        {
            if (Forget(tableId)) Closed?.Invoke(tableId, "");
        }
    }
}

/// <summary>Öffnet für jeden neuen Tisch (eigener oder Einladung) ein Fenster.</summary>
public interface ICardTableUi
{
    void Open(CardTableView view);
}

/// <summary>Dialog zum Eröffnen eines Tisches.</summary>
public interface ICardInviteDialog
{
    /// <param name="preselected">Schon angekreuzt (z. B. der Buddy, bei dem man im Menü war).</param>
    /// <param name="game">Vorausgewähltes Spiel.</param>
    void Show(IReadOnlyCollection<string> preselected, CardGame game = CardGame.Shedding);
}

/// <summary>Einladungen melden (Benachrichtigung) und für jeden Tisch die Oberfläche öffnen.</summary>
public sealed class CardNotifications
{
    public CardNotifications(CardTables tables, ICardTableUi ui, ITrayNotifier notifier)
    {
        tables.Opened += view =>
        {
            if (CardTexts.IsInvite(view, tables.Me)) notifier.Notify(CardTexts.Name, CardTexts.Invite(view, tables.Me));
            ui.Open(view);
        };
    }
}
