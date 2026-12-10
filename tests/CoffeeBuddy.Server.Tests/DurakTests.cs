using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server.Tests;

public class DurakRulesTests
{
    [Fact]
    public void Deck_Has36Cards_SixToAce()
    {
        var deck = DurakRules.NewDeck();
        Assert.Equal(36, deck.Count);
        Assert.Equal(36, deck.Select(c => c.Id).Distinct().Count());
        Assert.DoesNotContain(deck, c => c.Rank is > 1 and < 6);
        Assert.Equal(4, deck.Count(c => c.Rank == 1));
    }

    [Fact]
    public void CanBeat_HigherSameSuit_OrTrump()
    {
        var trump = Suit.Spades;
        FrenchCard F(Suit s, int r) => new(0, s, r);
        Assert.True(DurakRules.CanBeat(F(Suit.Hearts, 7), F(Suit.Hearts, 9), trump));
        Assert.True(DurakRules.CanBeat(F(Suit.Hearts, 13), F(Suit.Hearts, 1), trump));   // Ass sticht König
        Assert.False(DurakRules.CanBeat(F(Suit.Hearts, 9), F(Suit.Hearts, 7), trump));
        Assert.False(DurakRules.CanBeat(F(Suit.Hearts, 7), F(Suit.Clubs, 1), trump));
        Assert.True(DurakRules.CanBeat(F(Suit.Hearts, 1), F(Suit.Spades, 6), trump));
        Assert.False(DurakRules.CanBeat(F(Suit.Spades, 8), F(Suit.Spades, 7), trump));
        Assert.True(DurakRules.CanBeat(F(Suit.Spades, 8), F(Suit.Spades, 1), trump));
    }

    [Fact]
    public void Sort_TrumpsLast()
    {
        var hand = new FrenchCard[] { new(0, Suit.Spades, 6), new(1, Suit.Hearts, 1), new(2, Suit.Hearts, 7) };
        Assert.Equal([2, 1, 0], DurakRules.Sort(hand, Suit.Spades).Select(c => c.Id));
    }
}

public class DurakGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<FrenchCard> Deck = DurakRules.NewDeck();

    private static FrenchCard C(Suit suit, int rank) => Deck.Single(c => c.Suit == suit && c.Rank == rank);

    private static DurakGame New(params string[] names)
    {
        var seats = names.Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        return new DurakGame(seats, new Random(5));
    }

    private static DurakMove Attack(FrenchCard c) => new(DurakAction.Attack, c.Id);
    private static DurakMove Defend(FrenchCard c, int target) => new(DurakAction.Defend, c.Id, target);
    private static readonly DurakMove Take = new(DurakAction.Take);
    private static readonly DurakMove Done = new(DurakAction.Done);

    [Fact]
    public void Begin_DealsSix_TrumpUnderTheTalon_LowestTrumpAttacks()
    {
        var game = New("Alice", "Bob", "Carol");
        game.Begin(Now);

        Assert.All(new[] { "alice", "bob", "carol" }, id => Assert.Equal(6, game.CardCount(id)));
        var view = game.View("alice");
        Assert.Equal(18, view.Talon);
        Assert.Equal(view.Trump, view.TrumpCard!.Suit);
        Assert.Equal(6, view.Hand.Count);
        Assert.Equal(36, game.CardsInPlay);

        var lowest = new[] { "alice", "bob", "carol" }
            .SelectMany(id => game.Hand(id).Where(c => c.Suit == game.Trump).Select(c => (id, c)))
            .OrderBy(x => DurakRules.Strength(x.c.Rank)).FirstOrDefault();
        if (lowest.c is not null) Assert.Equal(lowest.id, game.Attacker);
        Assert.Equal(game.Attacker, game.CurrentId);
        Assert.Contains("Trumpf", game.Log);
    }

    [Fact]
    public void SixPlayers_NoTalon_TrumpFromLastCard()
    {
        var game = New("A", "B", "C", "D", "E", "F");
        game.Begin(Now);
        var view = game.View("a");
        Assert.Equal(0, view.Talon);
        Assert.Null(view.TrumpCard);
        Assert.Equal(36, game.CardsInPlay);
    }

    [Fact]
    public void Bout_AttackDefendThrowIn_Beaten_DefenderAttacksNext()
    {
        var game = New("Alice", "Bob", "Carol");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Hearts, 7), C(Suit.Clubs, 8), C(Suit.Diamonds, 13)],
            ["bob"] = [C(Suit.Hearts, 9), C(Suit.Clubs, 10), C(Suit.Spades, 6), C(Suit.Diamonds, 6)],
            ["carol"] = [C(Suit.Clubs, 7), C(Suit.Hearts, 12)],
        }, Suit.Spades, "alice", talon: 10, Now);

        Assert.Equal("bob", game.Defender);
        Assert.Throws<HubException>(() => game.Act("carol", Attack(C(Suit.Clubs, 7)), Now));   // erst greift Alice an
        game.Act("alice", Attack(C(Suit.Hearts, 7)), Now);
        Assert.Equal("bob", game.CurrentId);
        Assert.Throws<HubException>(() => game.Act("alice", Defend(C(Suit.Clubs, 8), 0), Now));
        Assert.Throws<HubException>(() => game.Act("bob", Defend(C(Suit.Clubs, 10), 0), Now)); // falsche Farbe

        game.Act("carol", Attack(C(Suit.Clubs, 7)), Now);                                       // Sieben beilegen
        Assert.Throws<HubException>(() => game.Act("alice", Attack(C(Suit.Diamonds, 13)), Now)); // König liegt nicht
        game.Act("bob", Defend(C(Suit.Hearts, 9), 0), Now);
        game.Act("bob", Defend(C(Suit.Clubs, 10), 1), Now);

        // Alles geschlagen, auf dem Tisch liegen 7, 9, 10: niemand kann beilegen, also ist der Durchgang vorbei
        Assert.Contains("Alles geschlagen", game.Log);
        Assert.Equal("bob", game.Attacker);
        Assert.Equal("carol", game.Defender);
        Assert.Empty(game.View("bob").Table);
        // Nachziehen auf 6: Alice (2→6), Carol (1→6), dann Bob (2): 10 im Talon reichen für 4 + 5, Bob bekommt 1
        Assert.Equal(6, game.CardCount("alice"));
        Assert.Equal(6, game.CardCount("carol"));
        Assert.Equal(3, game.CardCount("bob"));
        Assert.Equal(0, game.View("bob").Talon);
        Assert.Equal(36, game.CardsInPlay);
    }

    [Fact]
    public void ThrowIn_ThenDone_EndsTheBout()
    {
        var game = New("Alice", "Bob");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Hearts, 7), C(Suit.Clubs, 9), C(Suit.Diamonds, 13)],
            ["bob"] = [C(Suit.Hearts, 9), C(Suit.Clubs, 10), C(Suit.Spades, 6)],
        }, Suit.Spades, "alice", talon: 0, Now);

        game.Act("alice", Attack(C(Suit.Hearts, 7)), Now);
        game.Act("bob", Defend(C(Suit.Hearts, 9), 0), Now);
        // Alice hat noch eine Neun: sie könnte beilegen, also wartet das Spiel auf sie
        Assert.Equal("alice", game.CurrentId);
        Assert.Equal(Now + DurakRules.ThrowInTime, game.Deadline);
        Assert.Throws<HubException>(() => game.Act("bob", Done, Now));
        game.Act("alice", Done, Now);
        Assert.Equal("bob", game.Attacker);
        Assert.Equal(2, game.CardCount("alice"));
    }

    [Fact]
    public void Take_DefenderPicksUp_AndIsSkipped()
    {
        var game = New("Alice", "Bob", "Carol");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Hearts, 7), C(Suit.Clubs, 8)],
            ["bob"] = [C(Suit.Diamonds, 6), C(Suit.Diamonds, 7)],
            ["carol"] = [C(Suit.Clubs, 7), C(Suit.Hearts, 12)],
        }, Suit.Spades, "alice", talon: 6, Now);

        game.Act("alice", Attack(C(Suit.Hearts, 7)), Now);
        Assert.Throws<HubException>(() => game.Act("alice", Take, Now));
        game.Act("bob", Take, Now);

        Assert.Contains("nimmt 1 Karte auf", game.Log);
        Assert.Equal(3, game.CardCount("bob"));
        Assert.Equal("carol", game.Attacker);   // Bob wird übersprungen
        Assert.Equal("alice", game.Defender);
        Assert.Equal(36, game.CardsInPlay);
    }

    [Fact]
    public void Limit_AndDefenderCards_CapTheThrowIns()
    {
        var game = New("Alice", "Bob");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Hearts, 7), C(Suit.Clubs, 7), C(Suit.Diamonds, 7)],
            ["bob"] = [C(Suit.Hearts, 9), C(Suit.Clubs, 10)],
        }, Suit.Spades, "alice", talon: 0, Now);

        Assert.Equal(2, game.View("alice").Limit);
        game.Act("alice", Attack(C(Suit.Hearts, 7)), Now);
        game.Act("alice", Attack(C(Suit.Clubs, 7)), Now);
        Assert.Throws<HubException>(() => game.Act("alice", Attack(C(Suit.Diamonds, 7)), Now));
    }

    [Fact]
    public void Endgame_LastWithCardsIsTheDurak()
    {
        var game = New("Alice", "Bob");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Hearts, 7)],
            ["bob"] = [C(Suit.Hearts, 9), C(Suit.Clubs, 10)],
        }, Suit.Spades, "alice", talon: 0, Now);

        game.Act("alice", Attack(C(Suit.Hearts, 7)), Now);
        game.Act("bob", Defend(C(Suit.Hearts, 9), 0), Now);

        Assert.True(game.Over);
        Assert.Equal("bob", game.LoserId);
        Assert.Equal("alice", game.WinnerId);
        Assert.Contains("Bob ist der Durak", game.Log);
        Assert.Null(game.CurrentId);
        Assert.Equal(["alice"], game.View("bob").Out);
    }

    [Fact]
    public void Endgame_BothOutAtOnce_IsADraw()
    {
        var game = New("Alice", "Bob");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Hearts, 7)],
            ["bob"] = [C(Suit.Hearts, 9)],
        }, Suit.Spades, "alice", talon: 0, Now);
        game.Act("alice", Attack(C(Suit.Hearts, 7)), Now);
        game.Act("bob", Defend(C(Suit.Hearts, 9), 0), Now);
        Assert.True(game.Over);
        Assert.Null(game.LoserId);
        Assert.Contains("Unentschieden", game.Log);
    }

    [Fact]
    public void Timeout_AttackerLeadsLowest_DefenderTakes()
    {
        var game = New("Alice", "Bob");
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [C(Suit.Spades, 6), C(Suit.Hearts, 12), C(Suit.Clubs, 8)],
            ["bob"] = [C(Suit.Diamonds, 6), C(Suit.Diamonds, 7)],
        }, Suit.Spades, "alice", talon: 4, Now);

        Assert.Null(game.Timeout(Now));
        Assert.Equal("alice", game.Timeout(Now + CardRules.TurnTime));
        Assert.Equal(C(Suit.Clubs, 8), game.View("bob").Table.Single().Attack);   // kleinste Nicht-Trumpf-Karte
        Assert.Equal("bob", game.Timeout(game.Deadline));
        Assert.Equal(3, game.CardCount("bob"));
        Assert.Equal("alice", game.Attacker);
    }

    [Fact]
    public void Remove_Defender_StartsANewBout_LastOneStandingWins()
    {
        var game = New("Alice", "Bob", "Carol");
        game.Begin(Now);
        var attacker = game.Attacker;
        var defender = game.Defender;
        game.Act(attacker, Attack(game.Hand(attacker)[0]), Now);

        game.Remove(defender, Now);
        Assert.Equal(attacker, game.Attacker);
        Assert.NotEqual(defender, game.Defender);
        Assert.Empty(game.View(attacker).Table);
        Assert.Equal(36, game.CardsInPlay);

        game.Remove(game.Defender, Now);
        Assert.True(game.Over);
        Assert.Equal(attacker, game.WinnerId);
        Assert.Null(game.LoserId);
    }

    [Theory]
    [InlineData(2, 1)]
    [InlineData(3, 2)]
    [InlineData(4, 3)]
    [InlineData(5, 4)]
    [InlineData(6, 5)]
    [InlineData(2, 6)]
    [InlineData(4, 7)]
    [InlineData(3, 8)]
    public void RandomGames_KeepAllCards_AndEnd(int players, int seed)
    {
        var names = new[] { "Alice", "Bob", "Carol", "Dave", "Erin", "Finn" }.Take(players).ToArray();
        var ids = names.Select(n => n.ToLowerInvariant()).ToList();
        var seats = names.Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        var random = new Random(seed);
        var game = new DurakGame(seats, random);
        game.Begin(Now);

        for (var step = 0; !game.Over; step++)
        {
            Assert.True(step < 3000, "Das Spiel endet nicht");
            var view = game.View(ids[0]);
            var active = ids.Where(id => !view.Out.Contains(id) && game.CardCount(id) > 0).ToList();
            if (view.Table.Count == 0)
            {
                var hand = game.Hand(game.Attacker);
                game.Act(game.Attacker, Attack(hand[random.Next(hand.Count)]), Now);
            }
            else if (view.Table.Select((p, i) => (p, i)).FirstOrDefault(x => x.p.Defense is null) is { p: not null } open)
            {
                var beat = game.Hand(game.Defender).Where(c => DurakRules.CanBeat(open.p.Attack, c, game.Trump))
                    .OrderBy(c => DurakRules.Strength(c.Rank)).FirstOrDefault();
                if (beat is not null && random.Next(5) > 0) game.Act(game.Defender, Defend(beat, open.i), Now);
                else if (random.Next(3) == 0 && TryThrowIn(game, view, active, random)) { }
                else game.Act(game.Defender, Take, Now);
            }
            else if (random.Next(2) == 0 || !TryThrowIn(game, view, active, random))
            {
                foreach (var id in active.Where(id => id != game.Defender))
                {
                    if (game.Over || game.View(id).Table.Count == 0) break;
                    game.Act(id, Done, Now);
                }
            }
            Assert.Equal(36, game.CardsInPlay);
        }
        Assert.True(game.Over);
        Assert.True(game.View(ids[0]).Out.Count >= players - 1);
    }

    private static bool TryThrowIn(DurakGame game, DurakView view, List<string> active, Random random)
    {
        foreach (var id in active.Where(id => id != game.Defender).OrderBy(_ => random.Next()))
            foreach (var card in game.Hand(id).Where(c => DurakRules.Matches(c, view.Table)).ToList())
            {
                try
                {
                    game.Act(id, Attack(card), Now);
                    return true;
                }
                catch (HubException) { return false; }   // Limit erreicht
            }
        return false;
    }
}

public class TicTacToeGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static TicTacToeGame New()
    {
        var seats = new List<CardTable.Seat> { new("alice", "Alice", null, true), new("bob", "Bob", null, true) };
        var game = new TicTacToeGame(seats, new Random(1));
        game.Begin(Now);
        return game;
    }

    private static string Other(string id) => id == "alice" ? "bob" : "alice";

    [Fact]
    public void ThreeInARow_WinsTheRound()
    {
        var game = New();
        var x = game.XId;
        var o = game.OId;
        Assert.Equal(x, game.CurrentId);
        Assert.Throws<HubException>(() => game.Act(o, 0, Now));
        game.Act(x, 0, Now);
        Assert.Throws<HubException>(() => game.Act(o, 0, Now));   // belegt
        Assert.Throws<HubException>(() => game.Act(o, 9, Now));
        game.Act(o, 3, Now);
        game.Act(x, 1, Now);
        game.Act(o, 4, Now);
        game.Act(x, 2, Now);

        var view = game.View();
        Assert.True(view.RoundOver);
        Assert.Equal(x, view.RoundWinnerId);
        Assert.Equal([0, 1, 2], view.Line);
        Assert.Equal(1, view.Wins[x]);
        Assert.Equal(0, view.Wins[o]);
        Assert.Null(game.CurrentId);
        Assert.Contains("gewinnt die Runde", game.Log);
        Assert.Throws<HubException>(() => game.Act(o, 5, Now));
    }

    [Fact]
    public void FullBoard_IsADraw_RematchSwapsTheStarter()
    {
        var game = New();
        var x = game.XId;
        var o = game.OId;
        // ✕ ◯ ✕ / ✕ ◯ ◯ / ◯ ✕ ✕
        foreach (var (who, cell) in new[] { (x, 0), (o, 1), (x, 2), (o, 4), (x, 3), (o, 5), (x, 7), (o, 6), (x, 8) })
            game.Act(who, cell, Now);
        Assert.True(game.View().RoundOver);
        Assert.Null(game.View().RoundWinnerId);
        Assert.Equal(1, game.Draws);

        game.Act(o, TicTacToeRules.Rematch, Now);
        Assert.Equal(2, game.Round);
        Assert.Equal(o, game.XId);
        Assert.Equal(o, game.CurrentId);
        Assert.All(game.View().Cells, Assert.Null);
        Assert.Throws<HubException>(() => game.Act(o, TicTacToeRules.Rematch, Now));
    }

    [Fact]
    public void Timeout_RandomCell_ThenBreak_ThenNextRound()
    {
        var game = New();
        var x = game.XId;
        Assert.Null(game.Timeout(Now));
        Assert.Equal(x, game.Timeout(Now + CardRules.TurnTime));
        Assert.Single(game.View().Cells, c => c == x);
        Assert.Equal(Other(x), game.CurrentId);
        Assert.Contains("zu langsam", game.Log);

        game.Rig(new Dictionary<int, string> { [0] = x, [1] = x }, x);
        game.Act(x, 2, Now);
        Assert.True(game.RoundOver);
        Assert.Null(game.Timeout(Now + TicTacToeRules.RoundBreak));
        Assert.Equal(2, game.Round);
    }

    [Fact]
    public void Remove_TheOtherWins()
    {
        var game = New();
        game.Remove("alice", Now);
        Assert.True(game.Over);
        Assert.Equal("bob", game.WinnerId);
    }
}

public class GameTableTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static CardTable Started(CardGame game, params string[] guests)
    {
        var table = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(3), game);
        foreach (var guest in guests)
        {
            table.Invite(guest, char.ToUpperInvariant(guest[0]) + guest[1..], null);
            table.Answer(guest, true);
        }
        table.Start("alice", Now);
        return table;
    }

    [Fact]
    public void Durak_EveryoneSeesOnlyTheirOwnHand()
    {
        var table = Started(CardGame.Durak, "bob", "carol");
        var view = table.View("bob");
        Assert.Equal(CardGame.Durak, view.Game);
        Assert.NotNull(view.Durak);
        Assert.Equal(table.DurakRound!.Hand("bob").Select(c => c.Id).Order(), view.Durak!.Hand.Select(c => c.Id).Order());
        Assert.All(view.Seats, s => Assert.Equal(6, s.Cards));
        Assert.Null(view.Blackjack);
        Assert.Equal(table.DurakRound.Attacker, table.CurrentId);
        Assert.Throws<HubException>(() => table.Blackjack("bob", BlackjackAction.Hit, Now));
        Assert.Throws<HubException>(() => table.Draw("bob", Now));
    }

    [Fact]
    public void Durak_AtMostSixPlayers()
    {
        var table = new CardTable(Guid.NewGuid(), "a", "A", null, Now, new Random(1), CardGame.Durak);
        foreach (var g in new[] { "b", "c", "d", "e", "f" }) table.Invite(g, g, null);
        Assert.Throws<HubException>(() => table.Invite("g", "g", null));
    }

    [Fact]
    public void Durak_GameOver_FinishesTheTable()
    {
        var table = Started(CardGame.Durak, "bob");
        var game = table.DurakRound!;
        game.Rig(new Dictionary<string, FrenchCard[]>
        {
            ["alice"] = [DurakRules.NewDeck().Single(c => c.Suit == Suit.Hearts && c.Rank == 7)],
            ["bob"] = [DurakRules.NewDeck().Single(c => c.Suit == Suit.Hearts && c.Rank == 9), DurakRules.NewDeck().Single(c => c.Suit == Suit.Clubs && c.Rank == 9)],
        }, Suit.Spades, "alice", 0, Now);
        table.Durak("alice", new DurakMove(DurakAction.Attack, game.Hand("alice")[0].Id), Now);
        table.Durak("bob", new DurakMove(DurakAction.Defend, game.Hand("bob").First(c => c.Suit == Suit.Hearts).Id, 0), Now);

        Assert.Equal(TablePhase.Finished, table.Phase);
        Assert.Equal("alice", table.WinnerId);
        Assert.Equal("bob", table.View("alice").Durak!.LoserId);
    }

    [Fact]
    public void TicTacToe_OnlyTwo_AndTheSleeperMustGo()
    {
        var lobby = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(1), CardGame.TicTacToe);
        lobby.Invite("bob", "Bob", null);
        Assert.Throws<HubException>(() => lobby.Invite("carol", "Carol", null));

        var table = Started(CardGame.TicTacToe, "bob");
        var view = table.View("bob");
        Assert.Equal(CardGame.TicTacToe, view.Game);
        Assert.Equal(9, view.TicTacToe!.Cells.Count);

        // Einer spielt, der andere schläft
        var sleeper = table.CurrentId!;
        var awake = sleeper == "alice" ? "bob" : "alice";
        CardTable.Seat? gone = null;
        var now = Now;
        for (var guard = 0; gone is null && guard < 40 && table.Phase == TablePhase.Playing; guard++)
        {
            var game = table.TicTacToeRound!;
            if (game.RoundOver) table.TicTacToe(awake, TicTacToeRules.Rematch, now);
            else if (game.CurrentId == awake)
                table.TicTacToe(awake, Enumerable.Range(0, 9).First(i => game.View().Cells[i] is null), now);
            else
            {
                now = table.Deadline;
                gone = table.Timeout(now);
            }
        }
        Assert.Equal(sleeper, gone?.UserId);
        Assert.Equal(TablePhase.Finished, table.Phase);
        Assert.Equal(awake, table.WinnerId);
    }
}
