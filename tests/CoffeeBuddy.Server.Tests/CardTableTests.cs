using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server.Tests;

public class CardRulesTests
{
    [Fact]
    public void Deck_Has104DistinctCards()
    {
        var deck = CardRules.NewDeck();
        Assert.Equal(104, deck.Count);
        Assert.Equal(deck.Count, deck.Select(c => c.Id).Distinct().Count());
        Assert.Equal(8, deck.Count(c => c.IsWish));
        Assert.All(deck.Where(c => c.Kind == CardKind.Number), c => Assert.InRange(c.Number, 1, 9));
        Assert.Equal(24, deck.Count(c => c.Sort == BeanSort.Matcha));
    }

    [Fact]
    public void CanPlay_SameSort_SameNumber_SameAction_OrWish()
    {
        var top = new PlayingCard(0, CardKind.Number, BeanSort.Matcha, 7);
        Assert.True(CardRules.CanPlay(new(1, CardKind.Number, BeanSort.Matcha, 2), top, null));
        Assert.True(CardRules.CanPlay(new(2, CardKind.Number, BeanSort.Chai, 7), top, null));
        Assert.True(CardRules.CanPlay(new(3, CardKind.Pause, BeanSort.Matcha), top, null));
        Assert.False(CardRules.CanPlay(new(4, CardKind.Number, BeanSort.Chai, 6), top, null));
        Assert.False(CardRules.CanPlay(new(5, CardKind.Pause, BeanSort.Chai), top, null));
        Assert.True(CardRules.CanPlay(new(6, CardKind.Wish), top, null));
        Assert.True(CardRules.CanPlay(new(7, CardKind.WishPlusFour), top, null));

        var pause = new PlayingCard(8, CardKind.Pause, BeanSort.Espresso);
        Assert.True(CardRules.CanPlay(new(9, CardKind.Pause, BeanSort.Chai), pause, null));
        Assert.False(CardRules.CanPlay(new(10, CardKind.Number, BeanSort.Chai, 0), pause, null));

        // Nach einer Wunschkarte zählt nur die gewünschte Sorte
        var wish = new PlayingCard(11, CardKind.Wish);
        Assert.True(CardRules.CanPlay(new(12, CardKind.Number, BeanSort.Chai, 3), wish, BeanSort.Chai));
        Assert.False(CardRules.CanPlay(new(13, CardKind.Number, BeanSort.Matcha, 3), wish, BeanSort.Chai));
        Assert.True(CardRules.CanPlay(new(14, CardKind.Wish), wish, BeanSort.Chai));
    }

    [Fact]
    public void Names_AreGerman()
    {
        Assert.Equal("Matcha 7", CardRules.Name(new(0, CardKind.Number, BeanSort.Matcha, 7)));
        Assert.Equal("Chai-Kaffeepause", CardRules.Name(new(0, CardKind.Pause, BeanSort.Chai)));
        Assert.Equal("Espresso-Doppelter-Shot", CardRules.Name(new(0, CardKind.PlusTwo, BeanSort.Espresso)));
        Assert.Equal("Vierfach-Shot", CardRules.Name(new(0, CardKind.WishPlusFour)));
    }
}

public class CardTableTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly IReadOnlyList<PlayingCard> Deck = CardRules.NewDeck();

    /// <summary>Die <paramref name="nth"/>-te passende Karte aus dem Stapel (jede gibt es zweimal).</summary>
    private static PlayingCard C(CardKind kind, BeanSort? sort = null, int number = 0, int nth = 0) =>
        Deck.Where(c => c.Kind == kind && c.Sort == sort && c.Number == number).ElementAt(nth);

    private static PlayingCard N(BeanSort sort, int number, int nth = 0) => C(CardKind.Number, sort, number, nth);

    private static CardTable Lobby(params string[] guests)
    {
        var table = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(7));
        foreach (var g in guests) table.Invite(g, char.ToUpperInvariant(g[0]) + g[1..], null);
        return table;
    }

    private static CardTable Playing(params string[] guests)
    {
        var table = Lobby(guests);
        foreach (var g in guests) table.Answer(g, join: true);
        table.Start("alice", Now);
        return table;
    }

    [Fact]
    public void Lobby_InviteAnswerStart()
    {
        var table = Lobby("bob", "carol", "dave");
        table.Answer("bob", join: true);
        table.Answer("carol", join: false);

        Assert.Equal(["alice", "bob", "dave"], table.Seats.Select(s => s.UserId));
        Assert.Throws<HubException>(() => table.Start("bob", Now));
        Assert.Throws<HubException>(() => table.Answer("zoe", true));

        var dropped = table.Start("alice", Now);

        Assert.Equal(["dave"], dropped.Select(s => s.UserId));
        Assert.Equal(TablePhase.Playing, table.Phase);
        Assert.All(table.Seats, s => Assert.Equal(CardRules.HandSize, s.Hand.Count));
        Assert.Equal(CardKind.Number, table.Top!.Kind);
        Assert.Equal(104, table.CardsInPlay);
        Assert.Equal(Now + CardRules.TurnTime, table.Deadline);
        Assert.Throws<HubException>(() => table.Answer("bob", true));
    }

    [Fact]
    public void Start_NeedsTwoJoined()
    {
        var table = Lobby("bob");
        Assert.Throws<HubException>(() => table.Start("alice", Now));
        table.Answer("bob", true);
        table.Start("alice", Now);
    }

    [Fact]
    public void Play_OnlyOnYourTurn_OnlyMatchingCards()
    {
        var table = Playing("bob", "carol");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [N(BeanSort.Matcha, 2), N(BeanSort.Chai, 5), N(BeanSort.Chai, 9)],
            ["bob"] = [N(BeanSort.Matcha, 3), N(BeanSort.Espresso, 4)],
            ["carol"] = [N(BeanSort.Espresso, 1), N(BeanSort.Espresso, 2)],
        }, N(BeanSort.Matcha, 7), current: "alice");

        Assert.Throws<HubException>(() => table.Play("bob", N(BeanSort.Matcha, 3).Id, null, false, Now));
        Assert.Throws<HubException>(() => table.Play("alice", N(BeanSort.Chai, 5).Id, null, false, Now));
        Assert.Throws<HubException>(() => table.Play("alice", N(BeanSort.Espresso, 1).Id, null, false, Now));

        table.Play("alice", N(BeanSort.Matcha, 2).Id, null, false, Now);

        Assert.Equal("bob", table.CurrentId);
        Assert.Equal(N(BeanSort.Matcha, 2), table.Top);
        Assert.Equal("Alice spielt Matcha 2.", table.Log);
        Assert.Equal(104, table.CardsInPlay);
    }

    [Fact]
    public void ActionCards_PauseTurnPlusTwoWish()
    {
        var table = Playing("bob", "carol");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [C(CardKind.Pause, BeanSort.Matcha), C(CardKind.WishPlusFour), N(BeanSort.Chai, 1)],
            ["bob"] = [N(BeanSort.Espresso, 4), N(BeanSort.Espresso, 5)],
            ["carol"] = [C(CardKind.Turn, BeanSort.Matcha), C(CardKind.PlusTwo, BeanSort.Matcha), N(BeanSort.Chai, 2)],
        }, N(BeanSort.Matcha, 7), current: "alice");

        table.Play("alice", C(CardKind.Pause, BeanSort.Matcha).Id, null, false, Now);   // Bob setzt aus
        Assert.Equal("carol", table.CurrentId);
        Assert.EndsWith("Bob setzt aus.", table.Log);

        table.Play("carol", C(CardKind.Turn, BeanSort.Matcha).Id, null, false, Now);    // Richtung dreht: zurück zu Bob
        Assert.Equal("bob", table.CurrentId);
        Assert.False(table.View("bob").Clockwise);

        table.Draw("bob", Now);
        table.Pass("bob", Now);
        Assert.Equal("alice", table.CurrentId);

        Assert.Throws<HubException>(() => table.Play("alice", C(CardKind.WishPlusFour).Id, null, false, Now));   // ohne Wunsch
        table.Play("alice", C(CardKind.WishPlusFour).Id, BeanSort.Chai, true, Now);        // Carol zieht 4, setzt aus
        Assert.Equal(6, table.Find("carol")!.Hand.Count);
        Assert.Equal("bob", table.CurrentId);
        Assert.Equal(BeanSort.Chai, table.View("bob").Wish);
        Assert.Contains("wünscht sich Chai", table.Log);
        Assert.Equal(104, table.CardsInPlay);
    }

    [Fact]
    public void TwoPlayers_TurnActsLikePause_PlusTwoDrawsAndSkips()
    {
        var table = Playing("bob");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [C(CardKind.Turn, BeanSort.Matcha), C(CardKind.PlusTwo, BeanSort.Matcha), N(BeanSort.Chai, 1)],
            ["bob"] = [N(BeanSort.Espresso, 4)],
        }, N(BeanSort.Matcha, 7), current: "alice");

        table.Play("alice", C(CardKind.Turn, BeanSort.Matcha).Id, null, false, Now);
        Assert.Equal("alice", table.CurrentId);
        table.Play("alice", C(CardKind.PlusTwo, BeanSort.Matcha).Id, null, true, Now);
        Assert.Equal("alice", table.CurrentId);
        Assert.Equal(3, table.Find("bob")!.Hand.Count);
        Assert.EndsWith("Bob zieht 2.", table.Log);
    }

    [Fact]
    public void DrawOnce_ThenPlayOrPass()
    {
        var table = Playing("bob");
        Assert.Throws<HubException>(() => table.Pass(table.CurrentId!, Now));
        var current = table.CurrentId!;
        var before = table.Find(current)!.Hand.Count;

        table.Draw(current, Now.AddSeconds(10));

        Assert.Equal(before + 1, table.Find(current)!.Hand.Count);
        Assert.True(table.View(current).HasDrawn);
        Assert.Equal(Now.AddSeconds(10) + CardRules.TurnTime, table.Deadline);
        Assert.Throws<HubException>(() => table.Draw(current, Now));
        table.Pass(current, Now);
        Assert.NotEqual(current, table.CurrentId);
        Assert.False(table.View(table.CurrentId!).HasDrawn);
    }

    [Fact]
    public void LastBean_ForgottenCanBeCaught_UntilTheNextMove()
    {
        var table = Playing("bob", "carol");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [N(BeanSort.Matcha, 1), N(BeanSort.Matcha, 2)],
            ["bob"] = [N(BeanSort.Matcha, 3), N(BeanSort.Matcha, 4), N(BeanSort.Chai, 4)],
            ["carol"] = [N(BeanSort.Matcha, 5), N(BeanSort.Espresso, 2)],
        }, N(BeanSort.Matcha, 7), current: "alice");

        table.Play("alice", N(BeanSort.Matcha, 1).Id, null, lastBean: false, Now);
        Assert.True(table.View("bob").Seats[0].Catchable);
        Assert.Throws<HubException>(() => table.Catch("alice", "alice"));

        table.Catch("carol", "alice");

        Assert.Equal(1 + CardRules.CatchPenalty, table.Find("alice")!.Hand.Count);
        Assert.StartsWith("Carol erwischt Alice", table.Log);
        Assert.Throws<HubException>(() => table.Catch("bob", "alice"));   // nur einmal

        // Bob ruft: nicht zu erwischen
        table.Play("bob", N(BeanSort.Matcha, 3).Id, null, lastBean: false, Now);
        table.Play("carol", N(BeanSort.Matcha, 5).Id, null, lastBean: true, Now);
        Assert.True(table.View("alice").Seats[2].Called);
        Assert.False(table.View("alice").Seats[2].Catchable);
        Assert.Throws<HubException>(() => table.Catch("alice", "carol"));
    }

    [Fact]
    public void LastBean_ChanceIsGone_WhenTheNextPlayerMoves()
    {
        var table = Playing("bob");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [N(BeanSort.Matcha, 1), N(BeanSort.Matcha, 2)],
            ["bob"] = [N(BeanSort.Chai, 3), N(BeanSort.Chai, 4)],
        }, N(BeanSort.Matcha, 7), current: "alice");

        table.Play("alice", N(BeanSort.Matcha, 1).Id, null, lastBean: false, Now);
        table.Draw("bob", Now);
        Assert.Throws<HubException>(() => table.Catch("bob", "alice"));
    }

    [Fact]
    public void LastCard_Wins()
    {
        var table = Playing("bob");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [N(BeanSort.Matcha, 1)],
            ["bob"] = [N(BeanSort.Chai, 3)],
        }, N(BeanSort.Matcha, 7), current: "alice");

        table.Play("alice", N(BeanSort.Matcha, 1).Id, null, false, Now);

        Assert.Equal(TablePhase.Finished, table.Phase);
        Assert.Equal("alice", table.WinnerId);
        Assert.EndsWith("Alice hat keine Karten mehr und gewinnt!", table.Log);
        Assert.Null(table.View("bob").TurnEndsAt);
        Assert.Throws<HubException>(() => table.Draw("bob", Now));
    }

    [Fact]
    public void Timeout_DrawsAndPasses_ThreeTimesAndYouAreOut()
    {
        var table = Playing("bob", "carol");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [N(BeanSort.Chai, 1), N(BeanSort.Chai, 2)],
            ["bob"] = [N(BeanSort.Chai, 3), N(BeanSort.Chai, 4)],
            ["carol"] = [N(BeanSort.Chai, 5), N(BeanSort.Chai, 6)],
        }, N(BeanSort.Matcha, 7), current: "alice");
        var t = Now;

        Assert.Null(table.Timeout(t));   // noch nicht so weit
        Assert.Equal("alice", table.CurrentId);
        for (var round = 1; round <= 2; round++)
        {
            foreach (var who in new[] { "alice", "bob", "carol" })
            {
                t = table.Deadline;
                Assert.Equal(who, table.CurrentId);
                Assert.Null(table.Timeout(t));
                Assert.Equal(2 + round, table.Find(who)!.Hand.Count);
            }
        }
        Assert.EndsWith("zu langsam: eine Karte gezogen und gepasst.", table.Log);

        var gone = table.Timeout(table.Deadline);
        Assert.Equal("alice", gone?.UserId);
        Assert.Equal(["bob", "carol"], table.Seats.Select(s => s.UserId));
        Assert.Equal("bob", table.CurrentId);
        Assert.Equal(104, table.CardsInPlay);
    }

    [Fact]
    public void Leave_OnTurn_NextMovesUp_LastOneWins()
    {
        var table = Playing("bob", "carol");
        table.Rig(new Dictionary<string, PlayingCard[]>(), N(BeanSort.Matcha, 7), current: "bob");

        table.Leave("bob", Now);
        Assert.Equal("carol", table.CurrentId);
        Assert.Equal(104, table.CardsInPlay);

        table.Leave("alice", Now);
        Assert.Equal(TablePhase.Finished, table.Phase);
        Assert.Equal("carol", table.WinnerId);
    }

    [Fact]
    public void Leave_CounterClockwise_NextIsTheOneBefore()
    {
        var table = Playing("bob", "carol", "dave");
        table.Rig(new Dictionary<string, PlayingCard[]>
        {
            ["alice"] = [C(CardKind.Turn, BeanSort.Matcha), N(BeanSort.Chai, 1)],
        }, N(BeanSort.Matcha, 7), current: "alice");
        table.Play("alice", C(CardKind.Turn, BeanSort.Matcha).Id, null, true, Now);
        Assert.Equal("dave", table.CurrentId);

        table.Leave("dave", Now);
        Assert.Equal("carol", table.CurrentId);
    }

    [Fact]
    public void EmptyDeck_WithoutDiscards_DrawingGivesNothing()
    {
        var table = Playing("bob");
        var logs = new List<string>();
        for (var i = 0; i < 100; i++)
        {
            table.Draw(table.CurrentId!, Now);
            logs.Add(table.Log);
            table.Pass(table.CurrentId!, Now);
        }
        Assert.Equal(104 - 1, table.Seats.Sum(s => s.Hand.Count));   // alles außer der obersten Karte
        Assert.Contains(logs, l => l.EndsWith("aber der Stapel ist leer."));
        Assert.Equal(104, table.CardsInPlay);
    }

    [Fact]
    public void LongGame_DiscardsAreReshuffled_NoCardGetsLost()
    {
        foreach (var seed in Enumerable.Range(1, 20))
        {
            var table = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(seed));
            foreach (var g in new[] { "bob", "carol", "dave" })
            {
                table.Invite(g, g, null);
                table.Answer(g, true);
            }
            table.Start("alice", Now);
            for (var move = 0; move < 2000 && table.Phase == TablePhase.Playing; move++)
            {
                var who = table.CurrentId!;
                var view = table.View(who);
                var card = view.Hand.FirstOrDefault(c => CardRules.CanPlay(c, view.Top, view.Wish));
                if (card is not null) table.Play(who, card.Id, card.IsWish ? BeanSort.Chai : null, lastBean: true, Now);
                else if (!view.HasDrawn) table.Draw(who, Now);
                else table.Pass(who, Now);
                Assert.Equal(104, table.CardsInPlay);
            }
            Assert.Equal(TablePhase.Finished, table.Phase);
            Assert.Empty(table.Find(table.WinnerId!)!.Hand);
        }
    }

    [Fact]
    public void View_ShowsOnlyMyHand_Sorted()
    {
        var table = Playing("bob");
        var view = table.View("bob");
        Assert.Equal(CardRules.HandSize, view.Hand.Count);
        Assert.Equal(table.Find("bob")!.Hand.Select(c => c.Id).Order(), view.Hand.Select(c => c.Id).Order());
        Assert.All(view.Seats, s => Assert.Equal(CardRules.HandSize, s.Cards));
        Assert.Equal(104 - 2 * CardRules.HandSize - 1, view.DrawPile);
        Assert.Empty(table.View("zoe").Hand);
    }
}
