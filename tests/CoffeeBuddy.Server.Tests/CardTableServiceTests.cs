using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

public class CardTableServiceTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly InMemoryMuteStore _mutes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly CardTableService _service;

    public CardTableServiceTests()
    {
        _service = new CardTableService(_registry, _mutes, _notifier, _time, NullLogger<CardTableService>.Instance, new Random(3));
        foreach (var name in new[] { "Alice", "Bob", "Carol", "Dave", "Erin" })
            _registry.Add("c-" + name.ToLowerInvariant(), new Profile(name.ToLowerInvariant(), name));
        _registry.SetPresence("dave", new PresenceState(PresenceKind.DoNotDisturb, null));
        _registry.Add("c-otto", new Profile("otto", "Otto"));
        _registry.Remove("c-otto", "otto");
    }

    public void Dispose() => _service.Dispose();

    private IReadOnlyList<CardTableView> Views(string user) =>
        _notifier.To(user, nameof(IBuddyClient.CardTableChanged)).Select(m => (CardTableView)m.Args[0]!).ToList();

    private IReadOnlyList<string> Closed(string user) =>
        _notifier.To(user, nameof(IBuddyClient.CardTableClosed)).Select(m => (string)m.Args[1]!).ToList();

    private async Task<Guid> PlayingTable(params string[] guests)
    {
        var view = await _service.Open("alice", guests);
        foreach (var g in guests) await _service.Answer(g, view.TableId, join: true);
        await _service.Start("alice", view.TableId);
        return view.TableId;
    }

    [Fact]
    public async Task Open_InvitesWhoIsReachable()
    {
        var view = await _service.Open("alice", ["bob", "carol", "dave", "otto", "alice", "BOB", "nobody"]);

        Assert.Equal(TablePhase.Lobby, view.Phase);
        Assert.Equal(["alice", "bob", "carol"], view.Seats.Select(s => s.UserId));
        Assert.Equal([true, false, false], view.Seats.Select(s => s.Joined));
        var invite = Assert.Single(Views("bob"));
        Assert.Equal(view.TableId, invite.TableId);
        Assert.False(invite.Seats[1].Joined);
        Assert.Empty(Views("dave"));
        Assert.Equal(Start + CardRules.LobbyTime, view.TurnEndsAt);
        // Der Gastgeber erfährt, wer fehlt
        Assert.Contains("Dave, Otto und nobody sind gerade nicht erreichbar", view.Log);
    }

    [Fact]
    public async Task Open_BusyIsInvited_OnlyDoNotDisturbAndAwayAreNot()
    {
        // „Beschäftigt“ kommt oft automatisch (Mikrofon im Discord-Sprachkanal) – gerade dann spielt man zusammen
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Busy, null));
        _registry.SetPresence("erin", new PresenceState(PresenceKind.Away, null));

        var view = await _service.Open("alice", ["bob", "carol", "dave", "erin"], CardGame.Saboteur);

        Assert.Equal(["alice", "bob", "carol"], view.Seats.Select(s => s.UserId));
        Assert.Single(Views("bob"));
        Assert.Contains("Dave und Erin sind gerade nicht erreichbar", view.Log);
        Assert.Equal("Bob ist gerade nicht erreichbar (nicht stören, abwesend oder schon an einem Tisch) und wurde nicht eingeladen.",
            CardTableService.MissingText(["Bob"]));
    }

    [Fact]
    public async Task Open_NobodyReachable_Throws()
    {
        var ex = await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", ["dave"]));
        Assert.Equal("Dave ist gerade nicht erreichbar", ex.Message);
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", ["dave", "otto"]));
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", []));
    }

    [Fact]
    public async Task Muted_InviteeSeesNothing()
    {
        _mutes.SetMuted("carol", "alice", true);
        var view = await _service.Open("alice", ["bob", "carol"]);
        Assert.Equal(3, view.Seats.Count);
        Assert.Empty(Views("carol"));
        await _service.Answer("bob", view.TableId, true);
        await _service.Start("alice", view.TableId);
        Assert.Empty(Closed("carol"));
        Assert.Empty(Views("carol"));
    }

    [Fact]
    public async Task Answer_EveryoneSeesIt_DeclineFreesTheSeat()
    {
        var view = await _service.Open("alice", ["bob", "carol"]);
        await _service.Answer("bob", view.TableId, true);
        await _service.Answer("carol", view.TableId, false);

        var last = Views("alice")[^1];
        Assert.Equal(["alice", "bob"], last.Seats.Select(s => s.UserId));
        Assert.True(last.Seats[1].Joined);
        Assert.Equal("Carol hat keine Zeit.", last.Log);
        Assert.Equal(3, Views("bob").Count);   // Einladung, Zusage, Absage
    }

    [Fact]
    public async Task Start_DealsEveryoneTheirOwnHand_AndDropsTheUndecided()
    {
        var view = await _service.Open("alice", ["bob", "carol"]);
        await _service.Answer("bob", view.TableId, true);
        await Assert.ThrowsAsync<HubException>(() => _service.Start("bob", view.TableId));

        await _service.Start("alice", view.TableId);

        Assert.Equal(["Der Kaffeeklatsch hat ohne dich angefangen."], Closed("carol"));
        var alice = Views("alice")[^1];
        var bob = Views("bob")[^1];
        Assert.Equal(TablePhase.Playing, alice.Phase);
        Assert.Equal(CardRules.HandSize, alice.Hand.Count);
        Assert.Empty(alice.Hand.Intersect(bob.Hand));
        Assert.Equal(alice.CurrentId, bob.CurrentId);
    }

    [Fact]
    public async Task OnlyOneTableAtATime()
    {
        var first = await _service.Open("alice", ["bob"]);
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", ["carol"]));

        var second = await _service.Open("carol", ["bob", "erin"]);
        await _service.Answer("bob", first.TableId, true);
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", second.TableId, true));
        // Bob und Carol sitzen schon, Dave ist beschäftigt: niemand für Erin
        await Assert.ThrowsAsync<HubException>(() => _service.Open("erin", ["bob", "dave", "carol"]));
    }

    [Fact]
    public async Task Lobby_NotStartedInTime_IsClosed()
    {
        var view = await _service.Open("alice", ["bob"]);
        _time.Advance(CardRules.LobbyTime);

        Assert.Equal(["Der Kaffeeklatsch ist nicht zustande gekommen."], Closed("bob"));
        Assert.Single(Closed("alice"));
        Assert.Null(_service.Find(view.TableId));
    }

    [Fact]
    public async Task HostLeavesTheLobby_TableIsCleared()
    {
        var view = await _service.Open("alice", ["bob", "carol"]);
        await _service.Leave("alice", view.TableId);

        Assert.Equal(["Alice hat den Tisch wieder abgeräumt."], Closed("bob"));
        Assert.Empty(Closed("alice"));
        Assert.Null(_service.Find(view.TableId));
        await _service.Leave("alice", view.TableId);   // schon weg: kein Fehler
    }

    [Fact]
    public async Task SleepyPlayer_TheServerPlaysForThem_ThenTheyMustGo()
    {
        var id = await PlayingTable("bob");
        var table = _service.Find(id)!;
        var sleeper = table.CurrentId!;
        var awake = sleeper == "alice" ? "bob" : "alice";

        for (var miss = 1; miss <= CardRules.MaxMissedTurns; miss++)
        {
            _time.Advance(CardRules.TurnTime);   // Schläfer verpasst
            if (table.Phase != TablePhase.Playing) break;
            await _service.Draw(awake, id);
            await _service.Pass(awake, id);
        }

        Assert.Equal(["Du hast zu oft nicht gespielt und musstest den Tisch verlassen."], Closed(sleeper));
        var last = Views(awake)[^1];
        Assert.Equal(TablePhase.Finished, last.Phase);
        Assert.Equal(awake, last.WinnerId);
        Assert.Null(_service.Find(id));
    }

    [Fact]
    public async Task Moves_AreSentToEveryone_FinishedTablesAreForgotten()
    {
        var id = await PlayingTable("bob", "carol");
        var table = _service.Find(id)!;
        var current = table.CurrentId!;
        var before = Views("carol").Count;

        await _service.Draw(current, id);
        await Assert.ThrowsAsync<HubException>(() => _service.Draw(current, id));
        await _service.Pass(current, id);

        Assert.Equal(before + 2, Views("carol").Count);
        await _service.Leave("bob", id);
        await _service.Leave("carol", id);
        Assert.Equal(TablePhase.Finished, Views("alice")[^1].Phase);
        Assert.Equal("alice", Views("alice")[^1].WinnerId);
        Assert.Null(_service.Find(id));
        await Assert.ThrowsAsync<HubException>(() => _service.Draw("alice", id));
    }

    [Fact]
    public async Task Blackjack_DealsAndMoves_TimerDealsTheNextRound()
    {
        var view = await _service.Open("alice", ["bob"], CardGame.Blackjack);
        Assert.Equal(CardGame.Blackjack, view.Game);
        Assert.Equal(CardGame.Blackjack, Assert.Single(Views("bob")).Game);
        await _service.Answer("bob", view.TableId, true);
        await _service.Start("alice", view.TableId);

        var table = _service.Find(view.TableId)!;
        Assert.Equal(1, Views("bob")[^1].Blackjack!.Round);
        await Assert.ThrowsAsync<HubException>(() => _service.Draw("alice", view.TableId));
        for (var guard = 0; table.CurrentId is { } current && guard < 20; guard++)
            await _service.Blackjack(current, view.TableId, BlackjackAction.Stand);
        Assert.True(Views("alice")[^1].Blackjack!.RoundOver);
        Assert.True(Views("bob")[^1].Blackjack!.RoundOver);

        _time.Advance(BlackjackRules.RoundBreak);   // der Barista gibt von selbst neu
        await Until(() => Views("bob")[^1].Blackjack!.Round == 2);
        Assert.Equal(TablePhase.Playing, Views("bob")[^1].Phase);
    }

    [Fact]
    public async Task Open_PlayerLimitsPerGame()
    {
        var ex = await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", ["bob", "carol"], CardGame.TicTacToe));
        Assert.Contains("zu zweit", ex.Message);
        var view = await _service.Open("alice", ["bob"], CardGame.TicTacToe);
        Assert.Equal(CardGame.TicTacToe, view.Game);
        await Assert.ThrowsAsync<HubException>(() => _service.Open("carol", ["a", "b", "c", "d", "e", "f"], CardGame.Durak));
        await Assert.ThrowsAsync<HubException>(() => _service.Open("carol", ["erin"], (CardGame)99));
    }

    [Fact]
    public async Task TicTacToe_MovesReachBoth()
    {
        var view = await _service.Open("alice", ["bob"], CardGame.TicTacToe);
        await _service.Answer("bob", view.TableId, true);
        await _service.Start("alice", view.TableId);
        var table = _service.Find(view.TableId)!;
        var current = table.CurrentId!;
        await _service.TicTacToe(current, view.TableId, 4);
        Assert.Equal(current, Views("bob")[^1].TicTacToe!.Cells[4]);
        Assert.Equal(current, Views("alice")[^1].TicTacToe!.Cells[4]);
        await Assert.ThrowsAsync<HubException>(() => _service.TicTacToe(current, view.TableId, 0));
        await Assert.ThrowsAsync<HubException>(() => _service.Durak(current, view.TableId, new DurakMove(DurakAction.Take)));
    }

    [Fact]
    public async Task Saboteur_TheTimerMovesEveryone_AndSendsViews()
    {
        _registry.SetPresence("dave", new PresenceState(PresenceKind.Free, null));
        var view = await _service.Open("alice", ["bob", "carol", "dave"], CardGame.Saboteur);
        foreach (var g in new[] { "bob", "carol", "dave" }) await _service.Answer(g, view.TableId, true);
        await _service.Start("alice", view.TableId);
        var start = Views("bob")[^1].Saboteur!.Players.Single(p => p.UserId == "bob");

        await _service.Saboteur("bob", view.TableId, new SaboteurMove(SaboteurAction.Move, -1, 0));
        var before = Views("bob").Count;
        _time.Advance(SaboteurRules.Tick);
        await Until(() => Views("bob").Count > before);
        _time.Advance(SaboteurRules.Tick);
        await Until(() => Views("bob").Count > before + 1);

        var now = Views("bob")[^1].Saboteur!.Players.Single(p => p.UserId == "bob");
        Assert.True(now.X < start.X - 0.5);
        Assert.Equal(start.Y, now.Y, 3);
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }
}
