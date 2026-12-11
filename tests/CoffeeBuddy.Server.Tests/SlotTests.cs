using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

public class SlotRulesTests
{
    private static SlotSymbol[] Grid(params string[] rows)
    {
        // rows: drei Zeilen mit je fünf Buchstaben (S C R D M G P K Q B), oben nach unten
        static SlotSymbol Of(char c) => c switch
        {
            'S' => SlotSymbol.Sugar, 'C' => SlotSymbol.Cookie, 'R' => SlotSymbol.Croissant, 'D' => SlotSymbol.Donut,
            'M' => SlotSymbol.MilkJug, 'G' => SlotSymbol.Grinder, 'P' => SlotSymbol.Portafilter, 'K' => SlotSymbol.MokaPot,
            'Q' => SlotSymbol.RoastMaster, _ => SlotSymbol.GoldenBean,
        };
        var grid = new SlotSymbol[15];
        for (var reel = 0; reel < 5; reel++)
            for (var row = 0; row < 3; row++)
                grid[reel * 3 + row] = Of(rows[row][reel]);
        return grid;
    }

    [Fact]
    public void Lines_AreTenAndStayOnTheReels()
    {
        Assert.Equal(10, SlotRules.Lines.Count);
        Assert.All(SlotRules.Lines, l => Assert.Equal(5, l.Length));
        Assert.All(SlotRules.Lines, l => Assert.All(l, row => Assert.InRange(row, 0, 2)));
        Assert.Equal(10, SlotRules.Lines.Select(l => string.Join("", l)).Distinct().Count());
        Assert.Equal(10, SlotRules.TotalBet(1));
        Assert.All(Enum.GetValues<SlotSymbol>(), s => Assert.False(string.IsNullOrEmpty(SlotRules.Name(s))));
    }

    [Fact]
    public void Strips_HaveEverySymbol_AndBeansNeverTouch()
    {
        Assert.Equal(5, SlotRules.Strips.Count);
        foreach (var strip in SlotRules.Strips)
        {
            Assert.All(Enum.GetValues<SlotSymbol>(), s => Assert.Contains(s, strip));
            for (var i = 0; i < strip.Length; i++)
                Assert.False(strip[i] == SlotSymbol.GoldenBean && strip[(i + 1) % strip.Length] == SlotSymbol.GoldenBean);
        }
    }

    [Fact]
    public void LineWin_CountsFromTheLeft_BeansSubstitute()
    {
        var grid = Grid(
            "SCRDM",
            "KKBKS",
            "CRDMG");
        var outcome = SlotRules.Evaluate(grid, 2);
        var middle = Assert.Single(outcome.Lines);
        Assert.Equal(0, middle.Line);
        Assert.Equal(SlotSymbol.MokaPot, middle.Symbol);
        Assert.Equal(4, middle.Count);
        Assert.Equal(SlotRules.Pays[SlotSymbol.MokaPot][3] * 2, middle.Amount);
        Assert.Equal(0, outcome.ScatterWin);   // eine Bohne zahlt nicht
        Assert.Equal(middle.Amount, outcome.Total);
    }

    [Fact]
    public void LineWin_LeadingBean_TakesTheFirstRealSymbol_AndGapsBreak()
    {
        var grid = Grid(
            "SCRDM",
            "BQQSQ",
            "CRDMG");
        var win = Assert.Single(SlotRules.Evaluate(grid, 1).Lines);
        Assert.Equal(SlotSymbol.RoastMaster, win.Symbol);
        Assert.Equal(3, win.Count);
        Assert.Equal(SlotRules.Pays[SlotSymbol.RoastMaster][2], win.Amount);
    }

    [Fact]
    public void LowSymbols_NeedThree_HighOnesTwo()
    {
        Assert.Empty(SlotRules.Evaluate(Grid("CRDMG", "SSCRD", "RDMGC"), 1).Lines);
        var win = Assert.Single(SlotRules.Evaluate(Grid("CRDMG", "QQCRD", "RDMGC"), 1).Lines);
        Assert.Equal(2, win.Count);
        Assert.Equal(2, SlotRules.MinCount(SlotSymbol.Grinder));
        Assert.Equal(3, SlotRules.MinCount(SlotSymbol.Donut));
    }

    [Fact]
    public void Beans_PayAnywhere_TimesTheTotalBet()
    {
        var grid = Grid(
            "BCRDM",
            "SDCSB",
            "CRBMG");
        var outcome = SlotRules.Evaluate(grid, 5);
        Assert.Equal(3, outcome.Beans);
        Assert.Equal(SlotRules.ScatterPays[2] * SlotRules.TotalBet(5), outcome.ScatterWin);
    }

    [Fact]
    public void Special_ExpandsOverWholeReels_AndPaysOnAllLines()
    {
        var grid = Grid(
            "KCRDK",
            "SDCSM",
            "CRKMG");
        var plain = SlotRules.Evaluate(grid, 1);
        Assert.Empty(plain.Expanded);
        var free = SlotRules.Evaluate(grid, 2, SlotSymbol.MokaPot);
        Assert.Equal([0, 2, 4], free.Expanded);
        Assert.Equal(SlotRules.Pays[SlotSymbol.MokaPot][2] * 2 * 10, free.ExpandedWin);

        // Zu wenige Walzen: nichts breitet sich aus
        var few = SlotRules.Evaluate(Grid("SCRDM", "DSRSM", "GRKMG"), 1, SlotSymbol.Cookie);
        Assert.Empty(few.Expanded);
        Assert.Equal(0, few.ExpandedWin);
    }

    [Fact]
    public void LongRun_PaysBackMostButNotAll()
    {
        // Rückzahlung mit Freispielen, wie der Server rechnet; feste Saat, damit der Test stabil ist
        var random = new Random(7);
        long bet = 0, won = 0;
        for (var i = 0; i < 300_000; i++)
        {
            bet += 10;
            var grid = SlotRules.Spin(random);
            var outcome = SlotRules.Evaluate(grid, 1);
            won += outcome.Total;
            if (outcome.Beans < 3) continue;
            var special = (SlotSymbol)random.Next((int)SlotSymbol.GoldenBean);
            for (var left = SlotRules.FreeSpins; left > 0 && left < 200; left--)
            {
                var free = SlotRules.Evaluate(SlotRules.Spin(random), 1, special);
                won += free.Total;
                if (free.Beans >= 3) left += SlotRules.FreeSpins;
            }
        }
        var rtp = (double)won / bet;
        Assert.InRange(rtp, 0.85, 1.05);
    }
}

public class SlotGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private static SlotGame New(int seed = 4, params string[] names)
    {
        var seats = (names.Length == 0 ? ["Alice"] : names).Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        var game = new SlotGame(seats, new Random(seed));
        game.Begin(Now);
        return game;
    }

    private static SlotMove M(SlotAction action, int bet = 0) => new(action, bet);

    [Fact]
    public void Begin_ShowsAGrid_AndNobodyIsOnTurn()
    {
        var game = New(names: ["Alice", "Bob"]);
        var view = game.View("alice");
        Assert.Equal(SlotRules.StartBalance, view.Balance);
        Assert.Equal(15, view.Grid.Count);
        Assert.Equal(0, view.Spins);
        Assert.Equal(2, view.Players.Count);
        Assert.Null(game.CurrentId);
        Assert.False(game.Over);
        Assert.Equal(Now + SlotGame.IdleTime, game.Deadline);
    }

    [Fact]
    public void Spin_TakesTheBet_AndHoldsTheWinForGambling()
    {
        var game = New();
        for (var i = 0; i < 200; i++)
        {
            var before = game.View("alice");
            game.Act("alice", M(SlotAction.Spin), Now);
            var after = game.View("alice");
            Assert.Equal(before.Spins + 1, after.Spins);
            if (before.FreeSpinsLeft > 0 || after.Triggered) continue;
            // Offener Gewinn wird vor dem Drehen eingesammelt, dann geht der Einsatz ab
            Assert.Equal(before.Balance + before.Pending - SlotRules.TotalBet(before.Bet) + (after.NewBag ? SlotRules.StartBalance : 0), after.Balance);
            Assert.Equal(after.Win, after.Pending);
            Assert.Equal(SlotRules.Evaluate(after.Grid, after.Bet).Total, after.Win);
        }
    }

    [Fact]
    public void SetBet_OnlyAllowedValues()
    {
        var game = New();
        game.Act("alice", M(SlotAction.SetBet, 5), Now);
        Assert.Equal(5, game.View("alice").Bet);
        Assert.Throws<HubException>(() => game.Act("alice", M(SlotAction.SetBet, 3), Now));
        game.Act("alice", M(SlotAction.Spin), Now);
        Assert.True(game.View("alice").Balance <= SlotRules.StartBalance - 50 || game.View("alice").Triggered);
    }

    [Fact]
    public void Gamble_DoublesOrLoses_AndCollectCredits()
    {
        // So lange drehen, bis es einen offenen Gewinn gibt
        var game = New(seed: 11);
        SlotView view;
        do
        {
            game.Act("alice", M(SlotAction.Spin), Now);
            view = game.View("alice");
        } while (view.Pending == 0 || view.FreeSpinsLeft > 0);
        Assert.Throws<HubException>(() => New().Act("alice", M(SlotAction.GambleRed), Now));

        var pending = view.Pending;
        var balance = view.Balance;
        game.Act("alice", M(SlotAction.GambleRed), Now);
        view = game.View("alice");
        Assert.Single(view.GambleCards);
        if (view.GambleWon == true)
        {
            Assert.True(view.GambleCards[0]);
            Assert.Equal(pending * 2, view.Pending);
            game.Act("alice", M(SlotAction.Collect), Now);
            Assert.Equal(balance + pending * 2, game.View("alice").Balance);
        }
        else
        {
            Assert.False(view.GambleCards[0]);
            Assert.Equal(0, view.Pending);
            Assert.Equal(balance, view.Balance);
        }
        Assert.Equal(0, game.View("alice").Pending);
        Assert.Throws<HubException>(() => game.Act("alice", M(SlotAction.Collect), Now));
    }

    [Fact]
    public void Gamble_StopsAfterFiveSteps()
    {
        var game = New(seed: 11);
        SlotView view;
        do
        {
            game.Act("alice", M(SlotAction.Spin), Now);
            view = game.View("alice");
        } while (view.Pending == 0 || view.FreeSpinsLeft > 0);
        for (var i = 0; i < SlotRules.GambleMaxSteps && game.View("alice").Pending > 0; i++)
            game.Act("alice", M(i % 2 == 0 ? SlotAction.GambleRed : SlotAction.GambleBlack), Now);
        view = game.View("alice");
        Assert.Equal(0, view.Pending);   // verloren oder nach fünf Runden automatisch eingesammelt
        Assert.True(view.GambleCards.Count <= SlotRules.GambleMaxSteps);
    }

    [Fact]
    public void FreeSpins_AreFree_KeepTheBet_AndCreditDirectly()
    {
        var game = New(seed: 1);
        SlotView view;
        var spins = 0;
        do
        {
            game.Act("alice", M(SlotAction.Spin), Now);
            view = game.View("alice");
        } while (!view.Triggered && ++spins < 20_000);
        Assert.True(view.Triggered, "In 20000 Drehungen sollten Freispiele kommen");
        Assert.Equal(SlotRules.FreeSpins, view.FreeSpinsLeft);
        Assert.NotNull(view.Special);
        Assert.NotEqual(SlotSymbol.GoldenBean, view.Special);
        Assert.Equal(0, view.Pending);
        Assert.Throws<HubException>(() => game.Act("alice", M(SlotAction.SetBet, 10), Now));

        var total = 0;
        while (game.View("alice").FreeSpinsLeft > 0)
        {
            var before = game.View("alice");
            game.Act("alice", M(SlotAction.Spin), Now);
            var after = game.View("alice");
            Assert.Equal(before.Balance + after.Win, after.Balance);
            Assert.Equal(0, after.Pending);
            total += after.Win;
        }
        view = game.View("alice");
        Assert.Equal(total, view.FreeWin);
        Assert.True(view.FreeSpinsTotal >= SlotRules.FreeSpins);
    }

    [Fact]
    public void BrokePlayer_GetsANewBag()
    {
        var game = New();
        game.Act("alice", M(SlotAction.SetBet, 10), Now);
        var spins = 0;
        while (!game.View("alice").NewBag && spins++ < 10_000)
        {
            var v = game.View("alice");
            if (v.Pending > 0 && v.FreeSpinsLeft == 0)
            {
                // Gewinne verspielen, damit es schneller geht
                try { game.Act("alice", M(SlotAction.GambleRed), Now); } catch (HubException) { }
            }
            if (game.View("alice") is { Balance: < 100, Bet: 10, FreeSpinsLeft: 0, Pending: 0 } low && low.Balance >= SlotRules.TotalBet(1))
            {
                Assert.Throws<HubException>(() => game.Act("alice", M(SlotAction.Spin), Now));
                game.Act("alice", M(SlotAction.SetBet, 1), Now);
            }
            game.Act("alice", M(SlotAction.Spin), Now);
        }
        Assert.True(game.View("alice").NewBag);
    }

    [Fact]
    public void Players_SeeEachOthersBalance_AndRemoveEnds()
    {
        var game = New(names: ["Alice", "Bob"]);
        game.Act("bob", M(SlotAction.Spin), Now.AddMinutes(1));
        Assert.Equal(Now.AddMinutes(1) + SlotGame.IdleTime, game.Deadline);
        var bob = game.View("alice").Players.Single(p => p.UserId == "bob");
        Assert.Equal(game.View("bob").Balance + game.View("bob").Pending, bob.Balance);

        game.Remove("bob", Now);
        Assert.Single(game.View("alice").Players);
        Assert.False(game.Over);
        game.Remove("alice", Now);
        Assert.True(game.Over);
    }

    [Fact]
    public void Idle_TheMachinesSwitchOff()
    {
        var game = New();
        Assert.Null(game.Timeout(Now + SlotGame.IdleTime));
        Assert.True(game.Over);
        Assert.Null(game.WinnerId);
    }
}

public class SlotTableTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly FakeNotifier _notifier = new();
    private readonly CardTableService _service;

    public SlotTableTests()
    {
        _service = new CardTableService(_registry, new InMemoryMuteStore(), _notifier, _time, NullLogger<CardTableService>.Instance, new Random(3));
        foreach (var name in new[] { "Alice", "Bob", "Dave" })
            _registry.Add("c-" + name.ToLowerInvariant(), new Profile(name.ToLowerInvariant(), name));
        _registry.SetPresence("dave", new PresenceState(PresenceKind.DoNotDisturb, null));
    }

    public void Dispose() => _service.Dispose();

    private IReadOnlyList<CardTableView> Views(string user) =>
        _notifier.To(user, nameof(IBuddyClient.CardTableChanged)).Select(m => (CardTableView)m.Args[0]!).ToList();

    [Fact]
    public async Task Solo_StartsRightAway_WithoutATurnClock()
    {
        var view = await _service.Open("alice", [], CardGame.Slots);
        Assert.Equal(TablePhase.Playing, view.Phase);
        Assert.Equal(CardGame.Slots, view.Game);
        Assert.NotNull(view.Slots);
        Assert.Null(view.TurnEndsAt);
        Assert.Null(view.CurrentId);
        Assert.Equal(SlotRules.StartBalance, view.Slots!.Balance);

        await _service.Slots("alice", view.TableId, new SlotMove(SlotAction.Spin));
        var after = Views("alice")[^1].Slots!;
        Assert.Equal(1, after.Spins);
        await Assert.ThrowsAsync<HubException>(() => _service.Slots("bob", view.TableId, new SlotMove(SlotAction.Spin)));
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", [], CardGame.Slots));   // sitzt schon
    }

    [Fact]
    public async Task OtherGames_StillNeedSomeone()
    {
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", [], CardGame.Blackjack));
        await Assert.ThrowsAsync<HubException>(() => _service.Open("alice", ["dave"], CardGame.Slots));
    }

    [Fact]
    public async Task WithBuddies_LobbyFirst_ThenEveryoneHasAMachine()
    {
        var view = await _service.Open("alice", ["bob"], CardGame.Slots);
        Assert.Equal(TablePhase.Lobby, view.Phase);
        await _service.Answer("bob", view.TableId, join: true);
        await _service.Start("alice", view.TableId);
        await _service.Slots("bob", view.TableId, new SlotMove(SlotAction.SetBet, 2));

        var alice = Views("alice")[^1].Slots!;
        Assert.Equal(2, alice.Players.Count);
        Assert.Equal(1, alice.Bet);
        Assert.Equal(2, Views("bob")[^1].Slots!.Bet);
    }

    [Fact]
    public async Task Idle_ClosesTheTable_LeavingEndsIt()
    {
        var view = await _service.Open("alice", [], CardGame.Slots);
        _time.Advance(SlotGame.IdleTime + TimeSpan.FromSeconds(1));
        await Task.Delay(50);
        Assert.Equal(TablePhase.Finished, Views("alice")[^1].Phase);

        var other = await _service.Open("bob", [], CardGame.Slots);
        await _service.Leave("bob", other.TableId);
        await Assert.ThrowsAsync<HubException>(() => _service.Slots("bob", other.TableId, new SlotMove(SlotAction.Spin)));
        Assert.NotEqual(view.TableId, other.TableId);
    }
}
