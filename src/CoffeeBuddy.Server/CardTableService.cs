using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Kaffeeklatsch-Tische eines Raums: eröffnen und einladen, zusagen, spielen. Der Server hält den ganzen Zustand
/// (<see cref="CardTable"/>) und schickt nach jeder Änderung allen am Tisch ihre eigene Ansicht. Ein Zeitgeber je Tisch
/// räumt Lobbys ab, die nicht starten, und spielt für Leute, die ihren Zug verschlafen. Alles nur im Speicher.
/// </summary>
/// <remarks>
/// Eingeladen wird nur, wer online und frei ist und nicht schon an einem Tisch sitzt. Wer den Gastgeber stummgeschaltet
/// hat, bekommt die Einladung nicht zu sehen (sein Platz bleibt offen, bis gestartet wird).
/// </remarks>
public sealed class CardTableService(
    PresenceRegistry registry,
    IMuteStore mutes,
    IRequestNotifier notifier,
    TimeProvider time,
    ILogger<CardTableService> logger,
    Random? random = null) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Entry> _tables = new();
    private readonly Random _random = random ?? Random.Shared;

    private sealed class Entry(CardTable table)
    {
        public CardTable Table { get; } = table;
        /// <summary>Eingeladene, die den Gastgeber stummgeschaltet haben: bekommen nichts.</summary>
        public HashSet<string> Silent { get; } = new(StringComparer.OrdinalIgnoreCase);
        public ITimer? Timer { get; set; }
    }

    /// <summary>Was nach einer Änderung verschickt wird (außerhalb der Sperre).</summary>
    private sealed class Outbox
    {
        public List<(string UserId, CardTableView View)> Views { get; } = [];
        public List<(string UserId, Guid TableId, string Reason)> Closed { get; } = [];
    }

    /// <summary>Tisch (Tests).</summary>
    public CardTable? Find(Guid tableId)
    {
        lock (_lock) return _tables.GetValueOrDefault(tableId)?.Table;
    }

    public async Task<CardTableView> Open(string from, string[]? invited, CardGame game = CardGame.Shedding)
    {
        var host = registry.Find(from) ?? throw new HubException("Nicht angemeldet");
        var wanted = (invited ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t) && !Same(t, host.UserId))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (!Enum.IsDefined(game)) throw new HubException("Unbekanntes Spiel");
        var min = CardRules.MinPlayersFor(game);
        if (wanted.Count == 0 && min > 1) throw new HubException("Lade mindestens einen Buddy ein");
        var max = CardRules.MaxPlayersFor(game);
        if (wanted.Count > max - 1)
            throw new HubException(game == CardGame.TicTacToe ? "Tic-Tac-Toe spielt man zu zweit – lade genau einen Buddy ein" : $"Höchstens {max} Leute an einem Tisch");

        var now = time.GetUtcNow();
        var box = new Outbox();
        CardTableView mine;
        lock (_lock)
        {
            if (SeatedAt(host.UserId) is not null) throw new HubException("Du sitzt schon an einem Tisch");
            var table = new CardTable(Guid.NewGuid(), host.UserId, host.DisplayName, host.Avatar, now, _random, game);
            var entry = new Entry(table);
            var missing = new List<string>();
            foreach (var id in wanted)
            {
                var buddy = registry.Find(id);
                if (buddy is not { Online: true } || !RequestService.Reachable(buddy.Presence, now)
                    || SeatedAt(buddy.UserId) is not null)
                {
                    missing.Add(buddy?.DisplayName ?? id);
                    continue;
                }
                table.Invite(buddy.UserId, buddy.DisplayName, buddy.Avatar);
                if (mutes.IsMuted(buddy.UserId, host.UserId)) entry.Silent.Add(buddy.UserId);
            }
            if (wanted.Count > 0 && table.Seats.Count < CardRules.MinPlayers)
                throw new HubException(missing.Count == 1 ? $"{missing[0]} ist gerade nicht erreichbar" : "Gerade ist niemand davon erreichbar");
            // Wer nicht eingeladen werden konnte, soll der Gastgeber erfahren (sonst fehlt einfach jemand)
            if (missing.Count > 0) table.Note(MissingText(missing));
            if (wanted.Count == 0) table.Start(host.UserId, now);   // allein am Automaten: gleich los
            _tables[table.Id] = entry;
            AfterChange(entry, box);
            mine = table.View(host.UserId);
        }
        await SendAsync(box);
        logger.LogInformation("{Host} eröffnet einen Kaffeeklatsch ({Game}) mit {Count} Einladungen", host.UserId, game, wanted.Count);
        return mine;
    }

    /// <summary>„Schmiedel ist gerade nicht erreichbar (nicht stören, abwesend oder schon an einem Tisch) und wurde nicht eingeladen.“</summary>
    public static string MissingText(IReadOnlyList<string> names)
    {
        var who = names.Count == 1 ? names[0] : string.Join(", ", names.Take(names.Count - 1)) + " und " + names[^1];
        var verb = names.Count == 1 ? "ist" : "sind";
        var invited = names.Count == 1 ? "wurde" : "wurden";
        return $"{who} {verb} gerade nicht erreichbar (nicht stören, abwesend oder schon an einem Tisch) und {invited} nicht eingeladen.";
    }

    public Task Answer(string from, Guid tableId, bool join) => Change(tableId, (entry, _, _) =>
    {
        if (join && SeatedAt(from) is { } other && other != entry) throw new HubException("Du sitzt schon an einem anderen Tisch");
        entry.Table.Answer(from, join);
    });

    public Task Start(string from, Guid tableId) => Change(tableId, (entry, now, box) =>
    {
        foreach (var dropped in entry.Table.Start(from, now))
            if (!entry.Silent.Contains(dropped.UserId))
                box.Closed.Add((dropped.UserId, tableId, "Der Kaffeeklatsch hat ohne dich angefangen."));
        logger.LogInformation("Kaffeeklatsch {Table} startet mit {Count} Leuten", tableId, entry.Table.Seats.Count);
    });

    public Task Play(string from, Guid tableId, int cardId, BeanSort? wish, bool lastBean) =>
        Change(tableId, (entry, now, _) => entry.Table.Play(from, cardId, wish, lastBean, now));

    public Task Draw(string from, Guid tableId) => Change(tableId, (entry, now, _) => entry.Table.Draw(from, now));

    public Task Pass(string from, Guid tableId) => Change(tableId, (entry, now, _) => entry.Table.Pass(from, now));

    public Task Blackjack(string from, Guid tableId, BlackjackAction action) =>
        Change(tableId, (entry, now, _) => entry.Table.Blackjack(from, action, now));

    public Task Durak(string from, Guid tableId, DurakMove move) =>
        Change(tableId, (entry, now, _) => entry.Table.Durak(from, move, now));

    public Task TicTacToe(string from, Guid tableId, int cell) =>
        Change(tableId, (entry, now, _) => entry.Table.TicTacToe(from, cell, now));

    public Task Saboteur(string from, Guid tableId, SaboteurMove move) =>
        Change(tableId, (entry, now, _) => entry.Table.Saboteur(from, move, now));

    public Task Slots(string from, Guid tableId, SlotMove move) =>
        Change(tableId, (entry, now, _) => entry.Table.Slots(from, move, now));

    public Task Poker(string from, Guid tableId, PokerMove move) =>
        Change(tableId, (entry, now, _) => entry.Table.Poker(from, move, now));

    public Task Catch(string from, Guid tableId, string? target) =>
        Change(tableId, (entry, _, _) => entry.Table.Catch(from, target ?? ""));

    public async Task Leave(string from, Guid tableId)
    {
        var box = new Outbox();
        lock (_lock)
        {
            if (_tables.GetValueOrDefault(tableId) is not { } entry || !entry.Table.Has(from)) return;   // schon weg: nichts zu tun
            var table = entry.Table;
            var name = table.Find(from)!.DisplayName;
            if (table.Phase == TablePhase.Lobby && Same(from, table.HostId))
            {
                Close(entry, box, $"{name} hat den Tisch wieder abgeräumt.", except: from);
            }
            else
            {
                table.Leave(from, time.GetUtcNow());
                AfterChange(entry, box);
            }
        }
        await SendAsync(box);
    }

    /// <summary>Änderung unter der Sperre, danach allen ihre Ansicht schicken.</summary>
    private async Task Change(Guid tableId, Action<Entry, DateTimeOffset, Outbox> change)
    {
        var box = new Outbox();
        lock (_lock)
        {
            var entry = _tables.GetValueOrDefault(tableId) ?? throw new HubException("Diesen Tisch gibt es nicht mehr");
            change(entry, time.GetUtcNow(), box);
            AfterChange(entry, box);
        }
        await SendAsync(box);
    }

    /// <summary>Ansichten einsammeln, Zeitgeber stellen, fertige Tische vergessen (unter der Sperre).</summary>
    private void AfterChange(Entry entry, Outbox box)
    {
        var table = entry.Table;
        foreach (var seat in table.Seats.Where(s => !entry.Silent.Contains(s.UserId)))
            box.Views.Add((seat.UserId, table.View(seat.UserId)));
        if (table.Phase == TablePhase.Finished || table.Seats.Count == 0)
        {
            Forget(entry);
            return;
        }
        var due = table.Deadline - time.GetUtcNow();
        if (due < TimeSpan.Zero) due = TimeSpan.Zero;
        var id = table.Id;
        if (entry.Timer is null) entry.Timer = time.CreateTimer(_ => _ = OnDeadlineAsync(id), null, due, Timeout.InfiniteTimeSpan);
        else entry.Timer.Change(due, Timeout.InfiniteTimeSpan);
    }

    private async Task OnDeadlineAsync(Guid tableId)
    {
        var box = new Outbox();
        try
        {
            lock (_lock)
            {
                if (_tables.GetValueOrDefault(tableId) is not { } entry) return;
                var table = entry.Table;
                var now = time.GetUtcNow();
                if (now < table.Deadline)
                {
                    entry.Timer?.Change(table.Deadline - now, Timeout.InfiniteTimeSpan);
                    return;
                }
                if (table.Phase == TablePhase.Lobby)
                {
                    Close(entry, box, "Der Kaffeeklatsch ist nicht zustande gekommen.");
                }
                else
                {
                    if (table.Timeout(now) is { } sleeper)
                        box.Closed.Add((sleeper.UserId, tableId, "Du hast zu oft nicht gespielt und musstest den Tisch verlassen."));
                    AfterChange(entry, box);
                }
            }
            await SendAsync(box);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Kaffeeklatsch {Table}: Zeitablauf fehlgeschlagen", tableId);
        }
    }

    /// <summary>Tisch auflösen: alle (außer <paramref name="except"/>) bekommen <paramref name="reason"/>.</summary>
    private void Close(Entry entry, Outbox box, string reason, string? except = null)
    {
        foreach (var seat in entry.Table.Seats)
            if ((except is null || !Same(seat.UserId, except)) && !entry.Silent.Contains(seat.UserId))
                box.Closed.Add((seat.UserId, entry.Table.Id, reason));
        Forget(entry);
    }

    private void Forget(Entry entry)
    {
        entry.Timer?.Dispose();
        entry.Timer = null;
        _tables.Remove(entry.Table.Id);
    }

    /// <summary>Tisch, an dem jemand fest sitzt (zugesagt, nicht vorbei); unter der Sperre.</summary>
    private Entry? SeatedAt(string userId) =>
        _tables.Values.FirstOrDefault(e => e.Table.Phase != TablePhase.Finished && e.Table.Find(userId) is { Joined: true });

    private async Task SendAsync(Outbox box)
    {
        foreach (var (user, view) in box.Views)
        {
            try { await notifier.User(user).CardTableChanged(view); }
            catch (Exception ex) { logger.LogWarning(ex, "Kaffeeklatsch an {UserId} fehlgeschlagen", user); }
        }
        foreach (var (user, id, reason) in box.Closed)
        {
            try { await notifier.User(user).CardTableClosed(id, reason); }
            catch (Exception ex) { logger.LogWarning(ex, "Kaffeeklatsch-Ende an {UserId} fehlgeschlagen", user); }
        }
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var entry in _tables.Values) entry.Timer?.Dispose();
            _tables.Clear();
        }
    }
}
