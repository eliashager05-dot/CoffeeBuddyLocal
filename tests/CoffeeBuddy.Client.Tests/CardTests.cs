using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tests;

internal static class Tables
{
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    public static TableSeat Seat(string id, bool joined = true, int cards = 7, bool called = false, bool catchable = false) =>
        new(id, char.ToUpperInvariant(id[0]) + id[1..], null, joined, cards, called, catchable);

    public static CardTableView View(Guid id, string host, TablePhase phase, TableSeat[] seats, string? current = null,
        IReadOnlyList<PlayingCard>? hand = null, string? winner = null, bool hasDrawn = false) =>
        new(id, host, phase, seats, current, true, new PlayingCard(0, CardKind.Number, BeanSort.Matcha, 7), null, 50,
            hand ?? [], hasDrawn, phase == TablePhase.Finished ? null : Now.AddSeconds(30), "", winner);
}

public sealed class CardTextsTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void CardFaces()
    {
        Assert.Equal("7", CardTexts.Symbol(new(0, CardKind.Number, BeanSort.Chai, 7)));
        Assert.Equal("Chai", CardTexts.Caption(new(0, CardKind.Number, BeanSort.Chai, 7)));
        Assert.Equal("+2", CardTexts.Symbol(new(0, CardKind.PlusTwo, BeanSort.Chai)));
        Assert.Equal("+4", CardTexts.Symbol(new(0, CardKind.WishPlusFour)));
        Assert.Equal("Chai-Kaffeepause: der Nächste setzt aus.", CardTexts.Help(new(0, CardKind.Pause, BeanSort.Chai)));
    }

    [Fact]
    public void Invite_NamesHostAndOthers()
    {
        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false), Tables.Seat("carol", false), Tables.Seat("dave", false)]);
        Assert.True(CardTexts.IsInvite(lobby, "BOB"));
        Assert.False(CardTexts.IsInvite(lobby, "alice"));
        Assert.Equal("Alice lädt dich zum Kaffeeklatsch ein, mit Carol und Dave.", CardTexts.Invite(lobby, "bob"));
        var duo = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]);
        Assert.Equal("Alice lädt dich zum Kaffeeklatsch ein – eine Runde Karten?", CardTexts.Invite(duo, "bob"));
    }

    [Fact]
    public void Status_ForEveryPhase()
    {
        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false), Tables.Seat("carol")]);
        Assert.Equal("2 von 3 dabei – los geht's, wenn du willst.", CardTexts.Status(lobby, "alice"));
        Assert.Equal("Alice hat dich eingeladen. Machst du mit?", CardTexts.Status(lobby, "bob"));
        Assert.Equal("Du bist dabei. Warte, bis Alice startet …", CardTexts.Status(lobby, "carol"));
        var waiting = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]);
        Assert.Equal("Warte auf Zusagen …", CardTexts.Status(waiting, "alice"));

        var playing = Tables.View(Id, "alice", TablePhase.Playing, [Tables.Seat("alice"), Tables.Seat("bob")], current: "bob");
        Assert.Equal("Du bist dran!", CardTexts.Status(playing, "bob"));
        Assert.Equal("Bob ist dran …", CardTexts.Status(playing, "alice"));
        Assert.Equal("Du bist dran: ausspielen oder passen.", CardTexts.Status(playing with { HasDrawn = true }, "bob"));

        var over = Tables.View(Id, "alice", TablePhase.Finished, [Tables.Seat("alice", cards: 0), Tables.Seat("bob")], winner: "alice");
        Assert.Equal("🏆 Du gewinnst den Kaffeeklatsch!", CardTexts.Status(over, "alice"));
        Assert.Equal("🏆 Alice gewinnt den Kaffeeklatsch.", CardTexts.Status(over, "bob"));
    }

    [Fact]
    public void SeatInfo_AndRemaining()
    {
        var playing = Tables.View(Id, "alice", TablePhase.Playing, [Tables.Seat("alice", cards: 1, called: true), Tables.Seat("bob", cards: 5)]);
        Assert.Equal("1 Karte – ☕ Letzte Bohne!", CardTexts.SeatInfo(playing, playing.Seats[0]));
        Assert.Equal("5 Karten", CardTexts.SeatInfo(playing, playing.Seats[1]));
        var lobby = playing with { Phase = TablePhase.Lobby, Seats = [Tables.Seat("alice"), Tables.Seat("bob", false)] };
        Assert.Equal("wartet …", CardTexts.SeatInfo(lobby, lobby.Seats[1]));
        Assert.Equal("0:42", CardTexts.Remaining(TimeSpan.FromSeconds(42.4)));
        Assert.Equal("0:00", CardTexts.Remaining(TimeSpan.FromSeconds(-3)));
        Assert.Equal("Bob, Carol und Dave", CardTexts.Join(["Bob", "Carol", "Dave"]));
    }
}

public sealed class CardTablesTests : IDisposable
{
    private readonly RequestsFixture _f = new();
    private readonly CardTables _tables;
    private readonly Guid _id = Guid.NewGuid();

    public CardTablesTests() => _tables = new CardTables(_f.Connection, _f.Directory, _f.Notifier);

    public void Dispose() => _f.Dispose();

    private CardTableView Invite() =>
        Tables.View(_id, "bob", TablePhase.Lobby, [Tables.Seat("bob"), Tables.Seat(_f.Connection.Me.UserId, false)]);

    [Fact]
    public void Views_OpenedOnce_ThenChanged_ClosedByTheServer()
    {
        var opened = new List<CardTableView>();
        var changed = new List<CardTableView>();
        var closed = new List<(Guid, string)>();
        _tables.Opened += opened.Add;
        _tables.Changed += changed.Add;
        _tables.Closed += (id, reason) => closed.Add((id, reason));

        _f.Connection.RaiseCardTable(Invite());
        Assert.Single(opened);
        Assert.Single(_tables.Invites);

        _f.Connection.RaiseCardTable(Invite() with { Log = "Carol ist dabei." });
        Assert.Single(opened);
        Assert.Equal("Carol ist dabei.", Assert.Single(changed).Log);
        Assert.Equal("Carol ist dabei.", _tables.Find(_id)!.Log);

        _f.Connection.RaiseCardTableClosed(_id, "Der Kaffeeklatsch ist nicht zustande gekommen.");
        Assert.Equal([(_id, "Der Kaffeeklatsch ist nicht zustande gekommen.")], closed);
        Assert.Null(_tables.Find(_id));
        _f.Connection.RaiseCardTableClosed(_id, "nochmal");   // unbekannt: nichts
        Assert.Single(closed);
    }

    [Fact]
    public async Task Decline_ClosesTheTableForMe()
    {
        var closed = new List<string>();
        _tables.Closed += (_, reason) => closed.Add(reason);
        _f.Connection.RaiseCardTable(Invite());

        await _tables.AnswerAsync(_id, join: false);

        Assert.Contains($"AnswerCardTable {_id} False", _f.Connection.Calls);
        Assert.Equal([""], closed);
        Assert.Empty(_tables.Invites);
    }

    [Fact]
    public async Task Open_ReportsWhoCannotPlay()
    {
        var opened = new List<CardTableView>();
        _tables.Opened += opened.Add;
        _f.Connection.OpenCardTable = invited => Tables.View(_id, _f.Connection.Me.UserId, TablePhase.Lobby,
            [Tables.Seat(_f.Connection.Me.UserId), Tables.Seat("bob", false)]);

        await _tables.OpenAsync(["bob", "lisa", "otto", _f.Connection.Me.UserId, "BOB"]);

        Assert.Contains("OpenCardTable bob,lisa,otto", _f.Connection.Calls);
        Assert.Single(opened);
        Assert.Equal(("Kaffeeklatsch", "Lisa und Otto können gerade nicht mitspielen."), _f.Notifier.Shown[^1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync([]));
    }

    [Fact]
    public async Task Moves_GoToTheServer()
    {
        var wish = new PlayingCard(100, CardKind.Wish);
        var seven = new PlayingCard(5, CardKind.Number, BeanSort.Chai, 7);

        await _tables.PlayAsync(_id, seven, BeanSort.Matcha, lastBean: true);   // Wunsch bei Zahl fällt weg
        await _tables.PlayAsync(_id, wish, BeanSort.Matcha, lastBean: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.PlayAsync(_id, wish, null, false));
        await _tables.DrawAsync(_id);
        await _tables.PassAsync(_id);
        await _tables.CatchAsync(_id, "bob");
        await _tables.StartAsync(_id);

        Assert.Equal([
            $"PlayCard {_id} 5 - True", $"PlayCard {_id} 100 Matcha False", $"DrawCard {_id}", $"PassTurn {_id}",
            $"CatchLastBean {_id} bob", $"StartCardTable {_id}",
        ], _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
    }

    [Fact]
    public async Task Leave_TellsTheServer_UnlessItIsOver()
    {
        var closed = 0;
        _tables.Closed += (_, _) => closed++;
        _f.Connection.RaiseCardTable(Tables.View(_id, "bob", TablePhase.Playing, [Tables.Seat("bob"), Tables.Seat("alice")], current: "bob"));
        await _tables.LeaveAsync(_id);
        Assert.Contains($"LeaveCardTable {_id}", _f.Connection.Calls);
        Assert.Equal(1, closed);

        var over = Guid.NewGuid();
        _f.Connection.RaiseCardTable(Tables.View(over, "bob", TablePhase.Finished, [Tables.Seat("bob"), Tables.Seat("alice")], winner: "bob"));
        await _tables.LeaveAsync(over);
        Assert.DoesNotContain($"LeaveCardTable {over}", _f.Connection.Calls);
        Assert.Equal(2, closed);
    }

    [Fact]
    public async Task OldServer_ErrorIsThrown()
    {
        _f.Connection.CardFailure = new InvalidOperationException("Dieser Server kann noch kein Kaffeeklatsch");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync(["bob"]));
        Assert.Contains("Kaffeeklatsch", ex.Message);
    }

    [Fact]
    public void Notifications_InviteIsAnnounced_EveryTableGetsAWindow()
    {
        var ui = new FakeTableUi();
        _ = new CardNotifications(_tables, ui, _f.Notifier);

        _f.Connection.RaiseCardTable(Invite());
        _f.Connection.RaiseCardTable(Invite() with { Log = "neu" });
        var mine = Guid.NewGuid();
        _f.Connection.RaiseCardTable(Tables.View(mine, _f.Connection.Me.UserId, TablePhase.Lobby, [Tables.Seat(_f.Connection.Me.UserId), Tables.Seat("bob", false)]));

        Assert.Equal([_id, mine], ui.Opened.Select(v => v.TableId));
        var (title, message) = Assert.Single(_f.Notifier.Shown);
        Assert.Equal("Kaffeeklatsch", title);
        Assert.StartsWith("Bob lädt dich zum Kaffeeklatsch ein", message);
    }

    private sealed class FakeTableUi : ICardTableUi
    {
        public List<CardTableView> Opened { get; } = [];
        public void Open(CardTableView view) => Opened.Add(view);
    }
}

internal sealed class FakeInviteDialog : ICardInviteDialog
{
    public List<IReadOnlyCollection<string>> Shown { get; } = [];
    public void Show(IReadOnlyCollection<string> preselected) => Shown.Add(preselected);
}
