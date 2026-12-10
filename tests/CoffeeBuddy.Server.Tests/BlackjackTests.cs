using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server.Tests;

public class BlackjackRulesTests
{
    [Fact]
    public void Shoe_HasTwoDecks()
    {
        var shoe = BlackjackRules.NewShoe();
        Assert.Equal(104, shoe.Count);
        Assert.Equal(shoe.Count, shoe.Select(c => c.Id).Distinct().Count());
        Assert.Equal(8, shoe.Count(c => c.Rank == 1));
        Assert.All(shoe, c => Assert.False(c.Hidden));
    }

    [Fact]
    public void Total_CountsAcesAsElevenOrOne_AndSkipsHidden()
    {
        static FrenchCard F(int rank) => new(0, Suit.Hearts, rank);
        Assert.Equal(21, BlackjackRules.Total([F(1), F(13)]));
        Assert.Equal(12, BlackjackRules.Total([F(1), F(1)]));
        Assert.Equal(21, BlackjackRules.Total([F(1), F(1), F(9)]));
        Assert.Equal(13, BlackjackRules.Total([F(1), F(5), F(7)]));
        Assert.Equal(30, BlackjackRules.Total([F(10), F(11), F(12)]));
        Assert.Equal(10, BlackjackRules.Total([F(12), new FrenchCard(-1, Suit.Spades, 0)]));
        Assert.True(BlackjackRules.IsBlackjack([F(1), F(12)]));
        Assert.False(BlackjackRules.IsBlackjack([F(7), F(7), F(7)]));
    }

    [Fact]
    public void Names()
    {
        Assert.Equal("♥7", BlackjackRules.Name(new(0, Suit.Hearts, 7)));
        Assert.Equal("♠A", BlackjackRules.Name(new(0, Suit.Spades, 1)));
        Assert.Equal("♦Q", BlackjackRules.Name(new(0, Suit.Diamonds, 12)));
        Assert.Equal("🂠", BlackjackRules.Name(new(-1, Suit.Spades, 0)));
    }
}

public class BlackjackGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<FrenchCard> Shoe = BlackjackRules.NewShoe();

    /// <summary>Die <paramref name="nth"/>-te Karte dieses Rangs (8 je Rang im Schuh).</summary>
    private static FrenchCard R(int rank, int nth = 0) => Shoe.Where(c => c.Rank == rank).ElementAt(nth);

    private static (BlackjackGame Game, List<CardTable.Seat> Seats) New(params string[] names)
    {
        var seats = names.Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        return (new BlackjackGame(seats, new Random(7)), seats);
    }

    private static BlackjackHand Hand(BlackjackGame game, string id) => game.View().Hands.Single(h => h.UserId == id);

    [Fact]
    public void Deal_TwoCardsEach_DealerHidesSecond()
    {
        var (game, _) = New("Bob", "Carol");
        // Reihenfolge: Bob, Carol, Barista, Bob, Carol, Barista
        game.Stack(R(10), R(9), R(10, 1), R(5), R(7), R(6));
        game.Deal(Now);

        var view = game.View();
        Assert.Equal(1, view.Round);
        Assert.False(view.RoundOver);
        Assert.Equal(2, view.Dealer.Count);
        Assert.True(view.Dealer[1].Hidden);
        Assert.Null(view.DealerTotal);
        Assert.Equal(15, Hand(game, "bob").Total);
        Assert.Equal(16, Hand(game, "carol").Total);
        Assert.All(view.Hands, h => Assert.Equal(BlackjackRules.Bet, h.Bet));
        Assert.Equal("bob", game.CurrentId);
        Assert.Equal(Now + CardRules.TurnTime, game.Deadline);
        Assert.Equal(104, game.CardsInPlay);
    }

    [Fact]
    public void Hit_Stand_DealerDrawsTo17_AndPays()
    {
        var (game, _) = New("Bob", "Carol");
        game.Stack(R(10), R(9), R(10, 1), R(5), R(7), R(6),
            R(4),            // Bob zieht: 19
            R(8),            // Carol zieht: 24, überkauft
            R(3));           // Barista: 16 + 3 = 19
        game.Deal(Now);

        Assert.Throws<HubException>(() => game.Act("carol", BlackjackAction.Hit, Now));
        game.Act("bob", BlackjackAction.Hit, Now);
        Assert.Equal(19, Hand(game, "bob").Total);
        Assert.Equal("bob", game.CurrentId);
        game.Act("bob", BlackjackAction.Stand, Now);
        Assert.Equal("carol", game.CurrentId);
        game.Act("carol", BlackjackAction.Hit, Now);

        var view = game.View();
        Assert.True(view.RoundOver);
        Assert.Null(game.CurrentId);
        Assert.Equal(19, view.DealerTotal);
        Assert.Equal(3, view.Dealer.Count);
        Assert.Equal(HandState.Bust, Hand(game, "carol").State);
        Assert.Equal(-10, Hand(game, "carol").Result);
        Assert.Equal(90, Hand(game, "carol").Balance);
        Assert.Equal(0, Hand(game, "bob").Result);   // 19 gegen 19
        Assert.Equal(100, Hand(game, "bob").Balance);
        Assert.Contains("Bohnen", game.Log);
        Assert.Equal(Now + BlackjackRules.RoundBreak, game.Deadline);
        Assert.Equal(104, game.CardsInPlay);
    }

    [Fact]
    public void Double_DoublesBet_TakesOneCard_AndStands()
    {
        var (game, _) = New("Bob");
        game.Stack(R(6), R(10), R(5), R(7), R(10, 1), R(2));   // Bob 11, Barista 17
        game.Deal(Now);
        game.Act("bob", BlackjackAction.Double, Now);

        var bob = Hand(game, "bob");
        Assert.Equal(21, bob.Total);
        Assert.Equal(20, bob.Bet);
        Assert.Equal(20, bob.Result);
        Assert.Equal(120, bob.Balance);
        Assert.True(game.View().RoundOver);
    }

    [Fact]
    public void Double_OnlyWithTwoCards()
    {
        var (game, _) = New("Bob");
        game.Stack(R(2), R(10), R(3), R(7), R(4));
        game.Deal(Now);
        game.Act("bob", BlackjackAction.Hit, Now);
        Assert.Throws<HubException>(() => game.Act("bob", BlackjackAction.Double, Now));
    }

    [Fact]
    public void Natural_PaysThreeToTwo()
    {
        var (game, _) = New("Bob", "Carol");
        game.Stack(R(1), R(10), R(10, 1), R(13), R(8), R(7));   // Bob A+K, Carol 10+8, Barista 10+7
        game.Deal(Now);

        Assert.Equal(HandState.Blackjack, Hand(game, "bob").State);
        Assert.Equal("carol", game.CurrentId);
        game.Act("carol", BlackjackAction.Stand, Now);

        Assert.Equal(15, Hand(game, "bob").Result);
        Assert.Equal(115, Hand(game, "bob").Balance);
        Assert.Equal(10, Hand(game, "carol").Result);
        Assert.Equal(17, game.View().DealerTotal);
    }

    [Fact]
    public void DealerBlackjack_SettlesAtOnce()
    {
        var (game, _) = New("Bob", "Carol");
        game.Stack(R(1), R(10), R(1, 1), R(12), R(9), R(13));   // Bob A+Q, Carol 10+9, Barista A+K
        game.Deal(Now);

        var view = game.View();
        Assert.True(view.RoundOver);
        Assert.Equal(21, view.DealerTotal);
        Assert.Equal(0, Hand(game, "bob").Result);     // Blackjack gegen Blackjack
        Assert.Equal(-10, Hand(game, "carol").Result);
        Assert.Contains("Barista hat Blackjack", game.Log);
    }

    [Fact]
    public void DealerBust_EveryoneStillStandingWins()
    {
        var (game, _) = New("Bob");
        game.Stack(R(10), R(10, 1), R(2), R(6), R(10, 2));   // Bob 12, Barista 16 → zieht 10 → 26
        game.Deal(Now);
        game.Act("bob", BlackjackAction.Stand, Now);
        Assert.Equal(26, game.View().DealerTotal);
        Assert.Equal(10, Hand(game, "bob").Result);
        Assert.Contains("überkauft", game.Log);
    }

    [Fact]
    public void DealerDoesNotDraw_WhenEveryoneIsBust()
    {
        var (game, _) = New("Bob");
        game.Stack(R(10), R(10, 1), R(6), R(2), R(10, 2));   // Bob 16, Barista 12
        game.Deal(Now);
        game.Act("bob", BlackjackAction.Hit, Now);           // 26
        Assert.Equal(2, game.View().Dealer.Count);
        Assert.Equal(-10, Hand(game, "bob").Result);
    }

    [Fact]
    public void TwentyOne_StandsAutomatically()
    {
        var (game, _) = New("Bob", "Carol");
        game.Stack(R(10), R(9), R(10, 1), R(5), R(9, 1), R(8), R(6));
        game.Deal(Now);
        game.Act("bob", BlackjackAction.Hit, Now);   // 15 + 6 = 21
        Assert.Equal(HandState.Stood, Hand(game, "bob").State);
        Assert.Equal("carol", game.CurrentId);
    }

    [Fact]
    public void NextRound_OnlyAfterSettling_AndAfterBreakAutomatically()
    {
        var (game, _) = New("Bob");
        game.Stack(R(10), R(10, 1), R(9), R(8));
        game.Deal(Now);
        Assert.Throws<HubException>(() => game.Act("bob", BlackjackAction.NextRound, Now));
        game.Act("bob", BlackjackAction.Stand, Now);
        Assert.True(game.View().RoundOver);
        Assert.Throws<HubException>(() => game.Act("bob", BlackjackAction.Hit, Now));

        game.Act("bob", BlackjackAction.NextRound, Now);
        Assert.Equal(2, game.View().Round);
        Assert.Equal(104, game.CardsInPlay);

        // Ohne Knopfdruck: nach der Pause wird neu gegeben
        while (!game.View().RoundOver) game.Act("bob", BlackjackAction.Stand, Now);
        Assert.Null(game.Timeout(Now + BlackjackRules.RoundBreak - TimeSpan.FromSeconds(1)));
        Assert.Null(game.Timeout(Now + BlackjackRules.RoundBreak));
        Assert.Equal(3, game.View().Round);
    }

    [Fact]
    public void Timeout_LetsTheSleeperStand()
    {
        var (game, _) = New("Bob", "Carol");
        game.Stack(R(10), R(9), R(10, 1), R(5), R(7), R(6), R(3));
        game.Deal(Now);
        Assert.Null(game.Timeout(Now));
        Assert.Equal("bob", game.Timeout(Now + CardRules.TurnTime));
        Assert.Equal(HandState.Stood, Hand(game, "bob").State);
        Assert.Equal("carol", game.CurrentId);
        Assert.Contains("zu langsam", game.Log);
    }

    [Fact]
    public void BrokePlayer_GetsNewBeans()
    {
        var (game, _) = New("Bob");
        for (var i = 0; i < 200 && game.Balance("bob") >= BlackjackRules.Bet; i++)
        {
            game.Deal(Now);
            while (!game.View().RoundOver) game.Act("bob", BlackjackAction.Hit, Now);
        }
        Assert.True(game.Balance("bob") < BlackjackRules.Bet);
        game.Deal(Now);
        Assert.Contains("neue Tüte Bohnen", game.Log);
        Assert.Equal(BlackjackRules.StartBalance, Hand(game, "bob").Balance);
    }

    [Fact]
    public void Remove_CurrentPlayer_MovesOn()
    {
        var (game, seats) = New("Bob", "Carol");
        game.Stack(R(10), R(9), R(10, 1), R(5), R(7), R(6));
        game.Deal(Now);
        seats.RemoveAt(0);
        game.Remove("bob", Now);
        Assert.Equal("carol", game.CurrentId);
        Assert.Single(game.View().Hands);
        Assert.Equal(104, game.CardsInPlay);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void ManyRounds_KeepAllCards_AndBalancesAddUp(int seed)
    {
        var names = new[] { "Bob", "Carol", "Dave", "Erin", "Finn", "Gina", "Hugo", "Ida" };
        var seats = names.Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        var random = new Random(seed);
        var game = new BlackjackGame(seats, random);
        for (var round = 0; round < 60; round++)
        {
            var before = seats.ToDictionary(s => s.UserId, s => game.Balance(s.UserId));
            game.Deal(Now);
            for (var moves = 0; !game.View().RoundOver; moves++)
            {
                Assert.True(moves < 200);
                var action = (BlackjackAction)random.Next(3);
                try { game.Act(game.CurrentId!, action, Now); }
                catch (HubException) { game.Act(game.CurrentId!, BlackjackAction.Stand, Now); }
            }
            Assert.Equal(104, game.CardsInPlay);
            foreach (var hand in game.View().Hands)
            {
                var start = before[hand.UserId] < BlackjackRules.Bet ? BlackjackRules.StartBalance : before[hand.UserId];
                Assert.Equal(start + hand.Result, hand.Balance);
                Assert.Equal(hand.Total, BlackjackRules.Total(hand.Cards));
            }
            var ids = game.View().Dealer.Concat(game.View().Hands.SelectMany(h => h.Cards)).Select(c => c.Id).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
        }
    }
}

public class BlackjackTableTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static CardTable Started(params string[] guests)
    {
        var table = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(3), CardGame.Blackjack);
        foreach (var guest in guests)
        {
            table.Invite(guest, guest.ToUpperInvariant(), null);
            table.Answer(guest, true);
        }
        table.Start("alice", Now);
        return table;
    }

    [Fact]
    public void Start_DealsBlackjack_AndShowsItInTheView()
    {
        var lobby = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(3), CardGame.Blackjack);
        Assert.Contains("Blackjack", lobby.Log);
        Assert.Equal(CardGame.Blackjack, lobby.View("alice").Game);
        Assert.Null(lobby.View("alice").Blackjack);

        var table = Started("bob");
        Assert.Equal(TablePhase.Playing, table.Phase);
        var view = table.View("alice");
        Assert.Equal(CardGame.Blackjack, view.Game);
        Assert.NotNull(view.Blackjack);
        Assert.Equal(1, view.Blackjack!.Round);
        Assert.All(view.Seats, s => Assert.Equal(2, s.Cards));
        Assert.Empty(view.Hand);
        Assert.Null(view.Top);
    }

    [Fact]
    public void SheddingMoves_AreRefused()
    {
        var table = Started("bob");
        Assert.Throws<HubException>(() => table.Draw("alice", Now));
        Assert.Throws<HubException>(() => table.Catch("alice", "bob"));
        Assert.Throws<HubException>(() => new CardTable(Guid.NewGuid(), "a", "A", null, Now, new Random(1)).Blackjack("a", BlackjackAction.Hit, Now));
    }

    [Fact]
    public void Moves_GoThroughTheTable()
    {
        var table = Started("bob");
        var round = table.BlackjackRound!;
        for (var guard = 0; !round.RoundOver && guard < 20; guard++)
            table.Blackjack(table.CurrentId!, BlackjackAction.Stand, Now);
        Assert.True(table.View("bob").Blackjack!.RoundOver);
        Assert.Null(table.CurrentId);
        Assert.Throws<HubException>(() => table.Blackjack("carol", BlackjackAction.NextRound, Now));
        table.Blackjack("bob", BlackjackAction.NextRound, Now);
        Assert.Equal(2, table.View("alice").Blackjack!.Round);
    }

    [Fact]
    public void Sleeper_LeavesAfterThreeMissedTurns_TableGoesOnAlone()
    {
        var table = Started("bob");
        var round = table.BlackjackRound!;
        CardTable.Seat? left = null;
        var now = Now;
        for (var guard = 0; left is null && guard < 50; guard++)
        {
            // Alice spielt immer, Bob schläft
            if (table.CurrentId == "alice") table.Blackjack("alice", BlackjackAction.Stand, now);
            else
            {
                now = table.Deadline;
                left = table.Timeout(now);
            }
        }
        Assert.Equal("bob", left?.UserId);
        Assert.Equal(TablePhase.Playing, table.Phase);
        Assert.Single(table.View("alice").Seats);
        Assert.Single(table.View("alice").Blackjack!.Hands);

        table.Leave("alice", now);
        Assert.Equal(TablePhase.Finished, table.Phase);
        Assert.NotNull(round);
    }
}
