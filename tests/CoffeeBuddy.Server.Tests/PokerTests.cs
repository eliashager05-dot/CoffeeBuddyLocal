using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

internal static class PokerCards
{
    /// <summary>„As“ = Pik-Ass, „Th“ = Herz-Zehn, „7d“, „Kc“.</summary>
    public static FrenchCard C(string s)
    {
        var rank = s[0] switch { 'A' => 1, 'K' => 13, 'Q' => 12, 'J' => 11, 'T' => 10, var d => d - '0' };
        var suit = s[1] switch { 'h' => Suit.Hearts, 'd' => Suit.Diamonds, 'c' => Suit.Clubs, _ => Suit.Spades };
        return new FrenchCard(0, suit, rank);
    }

    public static FrenchCard[] Cs(string cards) => cards.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(C).ToArray();
}

public class PokerRulesTests
{
    private static PokerHand E(string cards) => PokerRules.Evaluate(PokerCards.Cs(cards));

    [Fact]
    public void Categories_RankInOrder()
    {
        var hands = new[]
        {
            E("2s 7h 9d Jc Kh"),        // höchste Karte
            E("2s 2h 9d Jc Kh"),        // Paar
            E("2s 2h 9d 9c Kh"),        // zwei Paare
            E("9s 2h 9d 9c Kh"),        // Drilling
            E("As 2h 3d 4c 5h"),        // Straße (Rad)
            E("2h 7h 9h Jh Kh"),        // Flush
            E("9s 2h 9d 9c 2d"),        // Full House
            E("9s 9h 9d 9c 2d"),        // Vierling
            E("5h 6h 7h 8h 9h"),        // Straight Flush
        };
        Assert.Equal(Enum.GetValues<PokerHandRank>(), hands.Select(h => h.Rank));
        for (var i = 1; i < hands.Length; i++) Assert.True(hands[i].CompareTo(hands[i - 1]) > 0, $"{hands[i].Rank} > {hands[i - 1].Rank}");
    }

    [Fact]
    public void Straights_WheelIsLowest_AceHighIsBest()
    {
        var wheel = E("As 2h 3d 4c 5h");
        var six = E("2h 3d 4c 5h 6s");
        var broadway = E("Ts Jh Qd Kc Ah");
        Assert.Equal(5, wheel.Values[0]);
        Assert.True(six.CompareTo(wheel) > 0);
        Assert.True(broadway.CompareTo(six) > 0);
        Assert.Equal(PokerHandRank.HighCard, E("Qs Kh Ad 2c 3h").Rank);   // kein „Rundherum“
    }

    [Fact]
    public void Kickers_Decide_EqualHandsTie()
    {
        Assert.True(E("As Ah Kd 7c 3h").CompareTo(E("Ac Ad Qd 7s 3c")) > 0);
        Assert.True(E("Ks Kh 4d 4c 9h").CompareTo(E("Kc Kd 4h 4s 8c")) > 0);
        Assert.Equal(0, E("As Ah Kd 7c 3h").CompareTo(E("Ac Ad Kh 7s 3c")));
        Assert.True(E("9s 9h 9d 2c 2h").CompareTo(E("8s 8h 8d Ac Ah")) > 0);   // Full House: der Drilling zählt zuerst
    }

    [Fact]
    public void SevenCards_BestFive()
    {
        var hand = PokerRules.Evaluate(PokerCards.Cs("Ah 2d 7h 9h Jh 3h Kc"));
        Assert.Equal(PokerHandRank.Flush, hand.Rank);
        Assert.Equal([14, 11, 9, 7, 3], hand.Values);
        Assert.All(hand.Cards, c => Assert.Equal(Suit.Hearts, c.Suit));

        var fullHouse = PokerRules.Evaluate(PokerCards.Cs("Qs Qh Qd 5c 5h 5d 2s"));
        Assert.Equal(PokerHandRank.FullHouse, fullHouse.Rank);
        Assert.Equal([12, 5], fullHouse.Values);
    }

    [Fact]
    public void FewCards_OnlyGroupsCount()
    {
        Assert.Equal(PokerHandRank.Pair, PokerRules.Evaluate(PokerCards.Cs("7s 7h")).Rank);
        Assert.Equal(PokerHandRank.HighCard, PokerRules.Evaluate(PokerCards.Cs("2h 3h 4h 5h")).Rank);
    }

    [Fact]
    public void Describe_InGerman()
    {
        Assert.Equal("Paar Damen", PokerRules.Describe(E("Qs Qh 2d 7c 9h")));
        Assert.Equal("Zwei Paare, Asse und Achten", PokerRules.Describe(E("As Ah 8d 8c 9h")));
        Assert.Equal("Drilling Siebenen", PokerRules.Describe(E("7s 7h 7d Kc 9h")));
        Assert.Equal("Straße bis Fünf", PokerRules.Describe(E("As 2h 3d 4c 5h")));
        Assert.Equal("Flush, König hoch", PokerRules.Describe(E("2h 7h 9h Jh Kh")));
        Assert.Equal("Full House, Neunen über Zweien", PokerRules.Describe(E("9s 2h 9d 9c 2d")));
        Assert.Equal("Vierling Buben", PokerRules.Describe(E("Js Jh Jd Jc 2d")));
        Assert.Equal("Royal Flush", PokerRules.Describe(E("Ts Js Qs Ks As")));
        Assert.Equal("Höchste Karte Ass", PokerRules.Describe(E("As 2h 7d 9c Jh")));
        Assert.Equal(52, PokerRules.NewDeck().Select(c => (c.Suit, c.Rank)).Distinct().Count());
    }
}

public class PokerGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static PokerGame New(int seed, params string[] names)
    {
        var seats = names.Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        var game = new PokerGame(seats, new Random(seed));
        game.Begin(Now);
        return game;
    }

    private static PokerMove Fold => new(PokerAction.Fold);
    private static PokerMove Check => new(PokerAction.Check);
    private static PokerMove Call => new(PokerAction.Call);
    private static PokerMove Raise(int to) => new(PokerAction.Raise, to);
    private static PokerMove AllIn => new(PokerAction.AllIn);

    private static PokerSeat Seat(PokerGame g, string id, string viewer = "nobody") => g.View(viewer).Players.Single(p => p.UserId == id);

    /// <summary>Jeder, der dran ist, schiebt oder geht mit – bis die Hand vorbei ist.</summary>
    private static void CheckDown(PokerGame g)
    {
        for (var i = 0; i < 50 && !g.HandOver; i++)
        {
            var me = Seat(g, g.CurrentId!);
            g.Act(g.CurrentId!, me.Bet < g.CurrentBet ? Call : Check, Now);
        }
        Assert.True(g.HandOver);
    }

    [Fact]
    public void HeadsUp_DealerPostsSmallBlind_ActsFirstBeforeTheFlop_LastAfter()
    {
        var g = New(1, "Alice", "Bob");
        var v = g.View("alice");
        Assert.Equal(1, v.Hand);
        Assert.Equal(v.DealerId, v.SmallBlindId);
        Assert.Equal(v.DealerId, g.CurrentId);
        var dealer = v.DealerId;
        var other = dealer == "alice" ? "bob" : "alice";
        Assert.Equal(PokerRules.SmallBlind, Seat(g, dealer).Bet);
        Assert.Equal(PokerRules.BigBlind, Seat(g, other).Bet);
        Assert.Equal(15, g.Pot);
        Assert.Equal(Now + PokerRules.TurnTime, g.Deadline);
        Assert.Equal(PokerStage.Flop, g.Stage);   // der Flop liegt schon offen

        g.Act(dealer, Call, Now);
        Assert.Equal(other, g.CurrentId);   // Big Blind darf noch
        g.Act(other, Check, Now);
        Assert.Equal(PokerStage.Turn, g.Stage);
        Assert.Equal(4, g.View("alice").Board.Count);
        Assert.Equal(other, g.CurrentId);   // danach beginnt der Big Blind
    }

    [Fact]
    public void Deal_FlopIsOpenFromTheStart_TurnAndRiverFollow()
    {
        var g = New(12, "Alice", "Bob", "Carol");
        var v = g.View("alice");
        Assert.Equal(PokerStage.Flop, v.Stage);
        Assert.Equal(3, v.Board.Count);
        Assert.All(v.Board, c => Assert.False(c.Hidden));
        var hole = g.View("alice").Players.Single(p => p.UserId == "alice").Cards
            .Concat(g.View("bob").Players.Single(p => p.UserId == "bob").Cards)
            .Concat(g.View("carol").Players.Single(p => p.UserId == "carol").Cards);
        var all = v.Board.Concat(hole).Select(c => (c.Suit, c.Rank)).ToList();
        Assert.Equal(9, all.Distinct().Count());

        for (var i = 0; i < 3; i++) g.Act(g.CurrentId!, g.CurrentBet > Seat(g, g.CurrentId!).Bet ? Call : Check, Now);
        Assert.Equal(PokerStage.Turn, g.Stage);
        Assert.Equal(4, g.View("x").Board.Count);
        Assert.Equal(v.Board.Select(c => c.Id), g.View("x").Board.Take(3).Select(c => c.Id));   // der Flop bleibt liegen
        for (var i = 0; i < 3; i++) g.Act(g.CurrentId!, Check, Now);
        Assert.Equal(PokerStage.River, g.Stage);
        Assert.Equal(5, g.View("x").Board.Count);
    }

    [Fact]
    public void Cards_OwnAreOpen_OthersHidden()
    {
        var g = New(2, "Alice", "Bob", "Carol");
        var v = g.View("alice");
        Assert.All(Seat(g, "alice", "alice").Cards, c => Assert.False(c.Hidden));
        Assert.All(v.Players.Where(p => p.UserId != "alice"), p => Assert.All(p.Cards, c => Assert.True(c.Hidden)));
        Assert.All(v.Players, p => Assert.Equal(2, p.Cards.Count));
        Assert.Equal(2, g.CardCount("bob"));
    }

    [Fact]
    public void EveryoneFolds_LastOneTakesThePot()
    {
        var g = New(3, "Alice", "Bob", "Carol");
        var v = g.View("x");
        var first = g.CurrentId!;
        g.Act(first, Fold, Now);
        g.Act(g.CurrentId!, Fold, Now);   // Small Blind
        Assert.True(g.HandOver);
        var bb = Seat(g, v.BigBlindId!);
        Assert.Equal(PokerRules.SmallBlind + PokerRules.BigBlind, bb.Won);
        Assert.Equal(PokerRules.StartStack + PokerRules.SmallBlind, bb.Stack);
        Assert.Contains("alle anderen haben gepasst", g.Log);
        Assert.Null(g.CurrentId);
        Assert.Equal(Now + PokerRules.HandBreak, g.Deadline);
        Assert.Throws<HubException>(() => g.Act("alice", Check, Now));
        Assert.Equal(3 * PokerRules.StartStack, g.ChipsInPlay);

        // Nach der Pause: nächste Hand, der Geber rückt weiter
        Assert.Null(g.Timeout(g.Deadline));
        Assert.Equal(2, g.Hand);
        Assert.NotEqual(v.DealerId, g.View("x").DealerId);
    }

    [Fact]
    public void Raises_HaveRules_AndReopenTheAction()
    {
        var g = New(4, "Alice", "Bob", "Carol");
        var first = g.CurrentId!;
        var ex = Assert.Throws<HubException>(() => g.Act(first, Check, Now));
        Assert.Contains("10 zum Mitgehen", ex.Message);
        Assert.Throws<HubException>(() => g.Act(first, Raise(15), Now));   // mindestens 20
        Assert.Throws<HubException>(() => g.Act(first, Raise(5000), Now));
        Assert.Equal(20, g.MinRaiseTo);
        g.Act(first, Raise(30), Now);
        Assert.Equal(30, g.CurrentBet);
        Assert.Equal(50, g.MinRaiseTo);   // die nächste Erhöhung um mindestens 20
        Assert.Equal("Erhöht auf 30", Seat(g, first).LastAction);

        var second = g.CurrentId!;
        g.Act(second, Call, Now);
        var third = g.CurrentId!;
        g.Act(third, Raise(80), Now);
        // Wer schon mitgegangen ist, muss jetzt noch mal ran
        Assert.Equal(first, g.CurrentId);
        g.Act(first, Call, Now);
        g.Act(second, Fold, Now);
        Assert.Equal(PokerStage.Turn, g.Stage);
        Assert.Equal(0, g.CurrentBet);
        Assert.Equal(PokerRules.BigBlind, g.MinRaiseTo);
        Assert.Equal(80 + 80 + 30, g.Pot);
        Assert.Throws<HubException>(() => g.Act(g.CurrentId!, Call, Now));   // nichts zum Mitgehen
        Assert.Throws<HubException>(() => g.Act(g.CurrentId == "alice" ? "bob" : "alice", Check, Now));   // nicht dran
    }

    [Fact]
    public void Showdown_BestHandWins_CardsAreShown()
    {
        var g = New(5, "Alice", "Bob");
        g.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = PokerCards.Cs("Ah Ad"),
            ["bob"] = PokerCards.Cs("Kh Kd"),
        }, PokerCards.Cs("2c 7s 9h Jd 3c"));
        CheckDown(g);
        var v = g.View("bob");
        Assert.Equal(PokerStage.Showdown, v.Stage);
        Assert.Equal(5, v.Board.Count);
        var alice = v.Players.Single(p => p.UserId == "alice");
        Assert.Equal(20, alice.Won);
        Assert.Equal("Paar Asse", alice.HandName);
        Assert.All(alice.Cards, c => Assert.False(c.Hidden));   // im Showdown offen
        Assert.Equal(2, v.Highlight.Count);
        Assert.Contains("Alice gewinnt 20 mit Paar Asse.", g.Log);
        Assert.Equal(2 * PokerRules.StartStack, g.ChipsInPlay);
    }

    [Fact]
    public void Showdown_SameHand_SplitsThePot()
    {
        var g = New(6, "Alice", "Bob");
        g.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = PokerCards.Cs("2h 3d"),
            ["bob"] = PokerCards.Cs("2s 3c"),
        }, PokerCards.Cs("Ts Js Qs Ks As"));
        CheckDown(g);
        var v = g.View("x");
        Assert.All(v.Players, p => Assert.Equal(10, p.Won));
        Assert.All(v.Players, p => Assert.Equal("Royal Flush", p.HandName));
        Assert.All(v.Players, p => Assert.Equal(PokerRules.StartStack, p.Stack));
    }

    [Fact]
    public void AllIn_SidePots_GoToWhoPaidForThem()
    {
        var g = New(7, "Alice", "Bob", "Carol");
        // Alice hat am wenigsten und die beste Hand, Bob die zweitbeste, Carol die schlechteste
        g.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = PokerCards.Cs("Ah Ad"),
            ["bob"] = PokerCards.Cs("Kh Kd"),
            ["carol"] = PokerCards.Cs("Qh Qd"),
        }, PokerCards.Cs("2c 7s 9h Jd 3c"), new Dictionary<string, int> { ["alice"] = 100, ["bob"] = 300, ["carol"] = 1000 });
        for (var i = 0; i < 10 && !g.HandOver; i++) g.Act(g.CurrentId!, AllIn, Now);
        Assert.True(g.HandOver);
        Assert.Equal(PokerStage.Showdown, g.Stage);
        Assert.Equal(5, g.View("x").Board.Count);   // ohne weitere Setzrunden aufgedeckt
        Assert.Equal(300, Seat(g, "alice").Won);         // 3 × 100
        Assert.Equal(400, Seat(g, "bob").Won);           // 2 × 200 darüber
        Assert.Equal(700, Seat(g, "carol").Stack);       // der Rest, den niemand bezahlt hat
        Assert.Equal(0, Seat(g, "carol").Won);

        Assert.Equal(1400, g.ChipsInPlay);
        g.Timeout(g.Deadline);
        Assert.Equal(1400, g.ChipsInPlay);
        Assert.All(g.View("x").Players, p => Assert.Equal(0, p.Rebuys));
    }

    [Fact]
    public void Busted_HeadsUp_TheOtherWinsTheTournament()
    {
        var g = New(8, "Alice", "Bob");
        g.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = PokerCards.Cs("Ah Ad"),
            ["bob"] = PokerCards.Cs("Kh Kd"),
        }, PokerCards.Cs("2c 7s 9h Jd 3c"));
        g.Act(g.CurrentId!, AllIn, Now);
        g.Act(g.CurrentId!, Call, Now);
        Assert.True(g.HandOver);
        Assert.Equal(2 * PokerRules.StartStack, Seat(g, "alice").Stack);
        Assert.Equal(0, Seat(g, "bob").Stack);

        g.Timeout(g.Deadline);
        Assert.True(g.Over);
        Assert.Equal("alice", g.WinnerId);
        Assert.Contains("Bob ist pleite und scheidet aus (Platz 2).", g.Log);
        Assert.Contains("Alice hat als Einzige(r) noch Bohnen und gewinnt das Turnier!", g.Log);
        Assert.True(Seat(g, "bob").Out);
        Assert.Equal(0, Seat(g, "bob").Rebuys);
        Assert.Equal(5, g.View("x").Board.Count);   // die letzte Hand bleibt zu sehen
    }

    [Fact]
    public void Busted_IsOut_WatchesWhileTheOthersPlayOn()
    {
        var g = New(13, "Alice", "Bob", "Carol");
        g.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = PokerCards.Cs("Ah Ad"),
            ["bob"] = PokerCards.Cs("Qh Qd"),
            ["carol"] = PokerCards.Cs("Kh Kd"),
        }, PokerCards.Cs("2c 7s 9h Jd 3c"), new Dictionary<string, int> { ["bob"] = 100 });
        for (var i = 0; i < 20 && !g.HandOver; i++)
        {
            var id = g.CurrentId!;
            g.Act(id, id == "bob" ? AllIn : g.CurrentBet > Seat(g, id).Bet ? Call : Check, Now);
        }
        Assert.True(g.HandOver);
        Assert.Equal(0, Seat(g, "bob").Stack);

        g.Timeout(g.Deadline);
        Assert.False(g.Over);
        Assert.Equal(2, g.Hand);
        Assert.Contains("Bob ist pleite und scheidet aus (Platz 3).", g.Log);
        var v = g.View("bob");
        var bob = v.Players.Single(p => p.UserId == "bob");
        Assert.True(bob.Out);                 // sitzt noch da und schaut zu …
        Assert.Empty(bob.Cards);              // … bekommt aber keine Karten mehr
        Assert.Equal(3, v.Board.Count);
        Assert.NotEqual("bob", v.DealerId);
        Assert.NotEqual("bob", v.SmallBlindId);
        Assert.NotEqual("bob", v.BigBlindId);
        Assert.Equal(v.DealerId, v.SmallBlindId);   // zu zweit: Geber ist Small Blind
        Assert.Throws<HubException>(() => g.Act("bob", Check, Now));
        Assert.Equal(2 * PokerRules.StartStack + 100, g.ChipsInPlay);

        // Mehrere Hände: Bob bleibt draußen
        for (var step = 0; step < 200 && !g.Over && g.Hand < 5; step++)
        {
            if (g.HandOver) { g.Timeout(g.Deadline); continue; }
            Assert.NotEqual("bob", g.CurrentId);
            var id = g.CurrentId!;
            g.Act(id, g.CurrentBet > Seat(g, id).Bet ? Call : Check, Now);
        }
        Assert.True(Seat(g, "bob").Out);

        g.Remove("bob", Now);   // Zuschauer geht: das Spiel läuft weiter
        Assert.False(g.Over);
    }

    [Fact]
    public void Timeout_ChecksIfFree_OtherwiseFolds()
    {
        var g = New(9, "Alice", "Bob", "Carol");
        var first = g.CurrentId!;
        Assert.Equal(first, g.Timeout(g.Deadline));
        Assert.True(Seat(g, first).Folded);
        Assert.Contains("war zu langsam", g.Log);
        var sb = g.CurrentId!;
        g.Act(sb, Call, Now);
        var bb = g.CurrentId!;
        Assert.Equal(bb, g.Timeout(g.Deadline));
        Assert.False(Seat(g, bb).Folded);   // durfte schieben
        Assert.Equal(PokerStage.Turn, g.Stage);
    }

    [Fact]
    public void Leaving_FoldsTheHand_LastOneStandingEndsTheGame()
    {
        var g = New(10, "Alice", "Bob", "Carol");
        var current = g.CurrentId!;
        g.Remove(current, Now);
        Assert.NotEqual(current, g.CurrentId);
        Assert.DoesNotContain(g.View("x").Players, p => p.UserId == current);
        Assert.False(g.Over);

        var next = g.CurrentId!;
        g.Remove(next, Now);
        Assert.True(g.Over);
        var left = new[] { "alice", "bob", "carol" }.Single(id => id != current && id != next);
        Assert.Equal(left, g.WinnerId);
    }

    [Fact]
    public void RandomPlay_NoBeanGetsLost()
    {
        var random = new Random(42);
        var g = New(11, "Alice", "Bob", "Carol", "Dave", "Erin");
        var now = Now;
        var hands = 0;
        var tournaments = 0;
        for (var step = 0; step < 4000; step++)
        {
            if (g.Over)
            {
                // Turnier entschieden: der Sieger hat alle Bohnen, die anderen sind ausgeschieden; dann ein neues
                Assert.Equal(5 * PokerRules.StartStack, Seat(g, g.WinnerId!).Stack);
                Assert.Equal(4, g.View("x").Players.Count(p => p.Out));
                hands += g.Hand;
                tournaments++;
                g = New(100 + tournaments, "Alice", "Bob", "Carol", "Dave", "Erin");
                continue;
            }
            if (g.HandOver)
            {
                g.Timeout(g.Deadline);
                continue;
            }
            var id = g.CurrentId!;
            var me = Seat(g, id);
            var toCall = g.CurrentBet - me.Bet;
            var roll = random.Next(10);
            PokerMove move = roll switch
            {
                0 => Fold,
                1 => AllIn,
                < 5 when me.Stack + me.Bet >= g.MinRaiseTo => Raise(g.MinRaiseTo + random.Next(3) * PokerRules.BigBlind),
                _ => toCall > 0 ? Call : Check,
            };
            try { g.Act(id, move, now); }
            catch (HubException) { g.Act(id, toCall > 0 ? Call : Check, now); }
            Assert.Equal(5 * PokerRules.StartStack, g.ChipsInPlay);
            Assert.All(g.View("x").Players, p => Assert.True(p.Stack >= 0));
        }
        Assert.True(hands + g.Hand > 20, $"{hands + g.Hand} Hände");
        Assert.True(tournaments > 0);
    }
}

public class PokerTableTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly FakeNotifier _notifier = new();
    private readonly CardTableService _service;

    public PokerTableTests()
    {
        _service = new CardTableService(_registry, new InMemoryMuteStore(), _notifier, _time, NullLogger<CardTableService>.Instance, new Random(3));
        foreach (var name in new[] { "Alice", "Bob", "Carol" })
            _registry.Add("c-" + name.ToLowerInvariant(), new Profile(name.ToLowerInvariant(), name));
    }

    public void Dispose() => _service.Dispose();

    private IReadOnlyList<CardTableView> Views(string user) =>
        _notifier.To(user, nameof(IBuddyClient.CardTableChanged)).Select(m => (CardTableView)m.Args[0]!).ToList();

    [Fact]
    public async Task Poker_NeedsSomeone_ThenEveryoneSeesTheirOwnCards()
    {
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", [], CardGame.Poker));
        var view = await _service.Open("alice", ["bob", "carol"], CardGame.Poker);
        await _service.Answer("bob", view.TableId, join: true);
        await _service.Answer("carol", view.TableId, join: true);
        await _service.Start("alice", view.TableId);

        var bob = Views("bob")[^1];
        Assert.Equal(CardGame.Poker, bob.Game);
        Assert.NotNull(bob.Poker);
        Assert.NotNull(bob.TurnEndsAt);
        Assert.All(bob.Poker!.Players.Single(p => p.UserId == "bob").Cards, c => Assert.False(c.Hidden));
        Assert.All(bob.Poker.Players.Single(p => p.UserId == "alice").Cards, c => Assert.True(c.Hidden));

        var current = bob.CurrentId!;
        await _service.Poker(current, view.TableId, new PokerMove(PokerAction.Fold));
        Assert.True(Views("alice")[^1].Poker!.Players.Single(p => p.UserId == current).Folded);
        await Assert.ThrowsAsync<HubException>(() => _service.Poker(current, view.TableId, new PokerMove(PokerAction.Check)));
    }

    [Fact]
    public async Task Sleeper_IsFolded_AndAfterThreeMissedTurnsHasToGo()
    {
        var view = await _service.Open("alice", ["bob"], CardGame.Poker);
        await _service.Answer("bob", view.TableId, join: true);
        await _service.Start("alice", view.TableId);
        for (var i = 0; i < 40 && Views("alice")[^1].Phase == TablePhase.Playing; i++)
        {
            var v = Views("alice")[^1];
            if (v.CurrentId == "alice")
            {
                var me = v.Poker!.Players.Single(p => p.UserId == "alice");
                await _service.Poker("alice", view.TableId, new PokerMove(me.Bet < v.Poker.CurrentBet ? PokerAction.Call : PokerAction.Check));
            }
            else
            {
                _time.Advance(PokerRules.TurnTime);
                await Task.Delay(20);
            }
        }
        var last = Views("alice")[^1];
        Assert.Equal(TablePhase.Finished, last.Phase);
        Assert.Equal("alice", last.WinnerId);
    }
}
