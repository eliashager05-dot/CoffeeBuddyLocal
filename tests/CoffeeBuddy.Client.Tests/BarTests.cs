using CoffeeBuddy.Avatar.Rig;
using CoffeeBuddy.Client.Bar;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Client.Tests;

public class BarTextsTests
{
    private static BarOrder Order(string forUser, string from, string drink, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), forUser, from, char.ToUpper(from[0]) + from[1..], drink, DateTimeOffset.UnixEpoch);

    [Theory]
    [InlineData("coffee", "einen Kaffee")]
    [InlineData("beer", "ein Bier")]
    [InlineData("water", "ein Wasser")]
    [InlineData("monster", "ein Monster")]
    [InlineData("cola", "eine Cola")]
    [InlineData("mate", "eine Mate")]
    [InlineData("tea", "einen Tee")]
    [InlineData("champagne", "einen Sekt")]
    [InlineData("bubbletea", "einen Bubble Tea")]
    public void WithArticle_Accusative(string drink, string expected) => Assert.Equal(expected, BarTexts.WithArticle(drink));

    [Fact]
    public void EveryDrinkOnTheMenu_HasAShortNameAndArticle()
    {
        foreach (var drink in BarRules.Menu)
        {
            Assert.False(string.IsNullOrWhiteSpace(BarTexts.Short(drink.Id)));
            Assert.Matches("^(ein|eine|einen) ", BarTexts.WithArticle(drink.Id));
        }
    }

    [Fact]
    public void Calls_ForMyself_Gift_AndRound()
    {
        Assert.Equal("Ein Bier, bitte!", BarTexts.Call(Order("alice", "alice", "beer"), round: false));
        Assert.Equal("Einen Cocktail für dich!", BarTexts.Call(Order("bob", "alice", "cocktail"), round: false));
        Assert.Equal("Eine Runde Sekt für alle!", BarTexts.Call(Order("bob", "alice", "champagne"), round: true));
        Assert.Equal("Prost, Alice!", BarTexts.Thanks(Order("bob", "alice", "beer")));
        Assert.Equal("Danke, Alice!", BarTexts.Thanks(Order("bob", "alice", "tea")));
    }

    [Fact]
    public void Log_SaysWhoGaveWhatToWhom()
    {
        static string Name(string id) => id == "carol" ? "Carol" : id;
        Assert.Equal("Du bestellst dir einen Kaffee.", BarTexts.Log(Order("alice", "alice", "coffee"), false, Name, "alice"));
        Assert.Equal("Bob bestellt sich eine Mate.", BarTexts.Log(Order("bob", "bob", "mate"), false, Name, "alice"));
        Assert.Equal("Bob gibt dir ein Bier aus.", BarTexts.Log(Order("alice", "bob", "beer"), false, Name, "alice"));
        Assert.Equal("Du gibst Carol einen Wein aus.", BarTexts.Log(Order("carol", "alice", "wine"), false, Name, "alice"));
        Assert.Equal("Bob gibt eine Runde Cola aus.", BarTexts.Log(Order("alice", "bob", "cola"), true, Name, "alice"));
    }

    [Fact]
    public void Status_AndCount()
    {
        Assert.Equal("frei", BarTexts.Status(new PresenceState(PresenceKind.Free, null)));
        Assert.Equal("beschäftigt", BarTexts.Status(new PresenceState(PresenceKind.Busy, null)));
        Assert.Equal("nicht stören", BarTexts.Status(new PresenceState(PresenceKind.DoNotDisturb, null)));
        Assert.Equal("abwesend", BarTexts.Status(new PresenceState(PresenceKind.Away, null)));
        Assert.Equal("1 an der Bar", BarTexts.Count(1));
        Assert.Equal("4 an der Bar", BarTexts.Count(4));
    }

    [Fact]
    public void EveryDrinkOnTheMenu_HasAnItemImage()
    {
        foreach (var drink in BarRules.Menu)
        {
            var rgba = RigRenderer.RenderItem(drink.Id, out var w, out var h);
            Assert.NotNull(rgba);
            Assert.InRange(w, 5, 16);
            Assert.InRange(h, 8, 16);
            Assert.Equal(w * h * 4, rgba!.Length);
            // Weißer Rand ringsum, also ist die Ecke oben links leer oder weiß, und es gibt farbige Pixel.
            Assert.Contains(Enumerable.Range(0, w * h), p => rgba[p * 4 + 3] == 255 && rgba[p * 4] != 255);
        }
        Assert.Null(RigRenderer.RenderItem("saber", out _, out _));
        Assert.Null(RigRenderer.RenderItem("nope", out _, out _));
    }
}

public class BarStateTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 17, 0, 0, TimeSpan.Zero);

    private readonly FakeBuddyConnection _connection = new();
    private readonly FakeTimeProvider _time = new(Start);
    private readonly BarState _bar;
    private readonly List<IReadOnlyList<BarOrder>> _served = [];

    public BarStateTests()
    {
        _bar = new BarState(_connection, _time, NullLogger<BarState>.Instance);
        _bar.Served += o => _served.Add(o);
    }

    private BarOrder Order(string forUser, string from, string drink, Guid? id = null, TimeSpan? ago = null) =>
        new(id ?? Guid.NewGuid(), forUser, from, from, drink, Start - (ago ?? TimeSpan.Zero));

    [Fact]
    public async Task Refresh_LoadsGlasses_WithoutAnnouncingThem()
    {
        _connection.Bar.Add(Order("bob", "bob", "beer"));
        _connection.Bar.Add(Order("carol", "bob", "tea"));

        await _bar.RefreshAsync();

        Assert.Equal("beer", _bar.GlassOf("BOB")?.DrinkId);
        Assert.Equal("tea", _bar.GlassOf("carol")?.DrinkId);
        Assert.Null(_bar.GlassOf("alice"));
        Assert.Empty(_served);
        Assert.Null(_bar.Problem);

        // Kommt dieselbe Bestellung später noch als Rundruf, ist sie nicht neu.
        _connection.RaiseDrinks(_connection.Bar[0]);
        Assert.Empty(_served);
    }

    [Fact]
    public async Task Order_ComesBackOnce_EvenIfAlsoBroadcast()
    {
        await _bar.OrderAsync("bob", "cocktail");

        Assert.Contains("OrderDrink bob cocktail", _connection.Calls);
        var order = Assert.Single(Assert.Single(_served));
        Assert.Equal(("bob", "alice", "cocktail"), (order.ForUserId, order.FromUserId, order.DrinkId));
        Assert.Equal("cocktail", _bar.GlassOf("bob")?.DrinkId);

        _connection.RaiseDrinks(order);
        Assert.Single(_served);
    }

    [Fact]
    public async Task Round_IsOneServedBatch()
    {
        _connection.RoundFor = ["alice", "bob", "carol"];
        await _bar.OrderAsync(BarRules.Round, "champagne");

        var batch = Assert.Single(_served);
        Assert.Equal(3, batch.Count);
        Assert.Single(batch.Select(o => o.OrderId).Distinct());
        Assert.All(["alice", "bob", "carol"], u => Assert.Equal("champagne", _bar.GlassOf(u)?.DrinkId));
    }

    [Fact]
    public void Glass_IsEmpty_AfterLasts()
    {
        _connection.RaiseDrinks(Order("bob", "bob", "mate"));
        Assert.NotNull(_bar.GlassOf("bob"));
        _time.Advance(BarRules.Lasts);
        Assert.Null(_bar.GlassOf("bob"));
    }

    [Fact]
    public void OlderOrder_DoesNotReplaceANewerGlass()
    {
        _connection.RaiseDrinks(Order("bob", "bob", "beer"));
        _connection.RaiseDrinks(Order("bob", "carol", "water", ago: TimeSpan.FromMinutes(1)));
        Assert.Equal("beer", _bar.GlassOf("bob")?.DrinkId);
        Assert.Equal(2, _served.Count);
    }

    [Fact]
    public async Task OldServer_IsAProblem_NotACrash()
    {
        _connection.BarFailure = new InvalidOperationException("Dieser Server hat noch keine Kaffeebar (er braucht eine neuere Coffee-Buddy-Version).");
        var changed = 0;
        _bar.Changed += () => changed++;

        await _bar.RefreshAsync();

        Assert.Equal(_connection.BarFailure.Message, _bar.Problem);
        Assert.Equal(1, changed);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _bar.OrderAsync("alice", "beer"));
    }

    [Fact]
    public void Connect_Reloads_Disconnect_Clears()
    {
        _connection.RaiseDrinks(Order("bob", "bob", "beer"));
        _connection.SetStatus(ConnectionStatus.Disconnected);
        Assert.Null(_bar.GlassOf("bob"));

        _connection.Bar.Add(Order("carol", "carol", "juice"));
        _connection.SetStatus(ConnectionStatus.Connected);
        Assert.Contains("GetBar", _connection.Calls);
        Assert.Equal("juice", _bar.GlassOf("carol")?.DrinkId);
    }

    [Fact]
    public void Notification_OnlyForGiftsToMe_WhenBarIsClosed()
    {
        var notifier = new FakeNotifier();
        var window = new FakeBarWindow();
        _ = new BarNotifications(_bar, window, notifier);

        _connection.RaiseDrinks(Order("bob", "bob", "beer"));            // bestellt sich selbst etwas
        _connection.RaiseDrinks(Order("carol", "bob", "beer"));          // gibt jemand anderem etwas aus
        _connection.RaiseDrinks(Order("alice", "alice", "beer"));        // ich mir selbst
        Assert.Empty(notifier.Shown);

        _connection.RaiseDrinks(Order("alice", "bob", "tea"));
        Assert.Equal(("Prost! 🍻", "bob gibt dir einen Tee aus. Schau in die Kaffeebar!"), Assert.Single(notifier.Shown));

        var round = Guid.NewGuid();
        _connection.RaiseDrinks(Order("alice", "carol", "mate", round), Order("bob", "carol", "mate", round));
        Assert.Equal("carol gibt eine Runde Mate aus. Schau in die Kaffeebar!", notifier.Shown[^1].Message);

        window.IsOpen = true;
        _connection.RaiseDrinks(Order("alice", "bob", "beer"));
        Assert.Equal(2, notifier.Shown.Count);
    }

    private sealed class FakeBarWindow : IBarWindow
    {
        public bool IsOpen { get; set; }
        public int Shown { get; private set; }
        public void Show() => Shown++;
    }
}

public class BarMenuTests
{
    [Fact]
    public void OnlineMenu_HasTheBarRightAfterTheHeader()
    {
        using var f = new RequestsFixture();
        var bar = new OpenCounter();
        var menu = new Tray.OnlineBuddiesMenu(f.Connection, f.Directory, f.Types, f.Outgoing, f.Mutes, f.Actions,
            new Messages.MessageComposer(f.Connection, f.Directory, new Messages.MessageSender(f.Connection, f.Directory, f.Notifier)),
            bar: bar);
        f.Directory.Update([new BuddyInfo("bob", "Bob", new PresenceState(PresenceKind.Free, null), true, null)]);

        var nodes = menu.CreateNodes();
        Assert.Equal(BarTexts.MenuEntry, nodes[1].Header);
        nodes[1].Click!();
        Assert.Equal(1, bar.Opened);
    }

    private sealed class OpenCounter : IBarWindow
    {
        public int Opened { get; private set; }
        public bool IsOpen => false;
        public void Show() => Opened++;
    }
}
