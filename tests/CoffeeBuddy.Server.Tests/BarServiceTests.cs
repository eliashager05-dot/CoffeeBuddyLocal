using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

public class BarServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 17, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly InMemoryMuteStore _mutes = new();
    private readonly BarService _bar;

    public BarServiceTests()
    {
        _bar = new BarService(_registry, _mutes, _time, NullLogger<BarService>.Instance);
        foreach (var user in new[] { "alice", "bob", "carol" })
            _registry.Add($"c-{user}", new Profile(user, char.ToUpper(user[0]) + user[1..]));
        _registry.Add("c-dave", new Profile("dave", "Dave"));
        _registry.Remove("c-dave", "dave");
    }

    [Fact]
    public void Menu_HasCoffeeFirst_AndAllDrinks()
    {
        Assert.Equal("coffee", BarRules.Menu[0].Id);
        Assert.All(AvatarCatalog.Drinks, d => Assert.True(BarRules.OnMenu(d.Id)));
        Assert.False(BarRules.OnMenu("pizza"));
        Assert.False(BarRules.OnMenu(null));
        Assert.Equal("Bier", BarRules.Label("beer"));
    }

    [Fact]
    public void Order_ForMyself_IsShownAndKept()
    {
        var id = Guid.NewGuid();
        var served = _bar.Order("alice", id, "alice", "beer");

        var order = Assert.Single(served.Shown);
        Assert.Empty(served.Hidden);
        Assert.Equal(new BarOrder(id, "alice", "alice", "Alice", "beer", Start), order);
        Assert.False(BarRules.IsGift(order));
        Assert.Equal([order], _bar.Snapshot());
    }

    [Fact]
    public void Order_ForBuddy_IsAGift_AndReplacesTheirGlass()
    {
        _bar.Order("bob", Guid.NewGuid(), "bob", "tea");
        _time.Advance(TimeSpan.FromSeconds(5));
        var gift = Assert.Single(_bar.Order("alice", Guid.NewGuid(), "BOB", "cocktail").Shown);

        Assert.True(BarRules.IsGift(gift));
        Assert.Equal("bob", gift.ForUserId);
        Assert.Equal("cocktail", Assert.Single(_bar.Snapshot()).DrinkId);
    }

    [Fact]
    public void Round_GoesToEveryoneOnline_WithOneOrderId()
    {
        var id = Guid.NewGuid();
        var served = _bar.Order("carol", id, BarRules.Round, "champagne");

        Assert.Equal(["alice", "bob", "carol"], served.Shown.Select(o => o.ForUserId).Order());
        Assert.All(served.Shown, o => Assert.Equal(id, o.OrderId));
        Assert.Equal(3, served.Shown.Select(BarRules.Key).Distinct().Count());
        Assert.Equal(3, _bar.Snapshot().Count);
    }

    [Fact]
    public void Order_ForOfflineOrUnknown_Throws()
    {
        var offline = Assert.Throws<HubException>(() => _bar.Order("alice", Guid.NewGuid(), "dave", "beer"));
        Assert.Contains("Dave", offline.Message);
        Assert.Throws<HubException>(() => _bar.Order("alice", Guid.NewGuid(), "zoe", "beer"));
        Assert.Empty(_bar.Snapshot());
    }

    [Fact]
    public void Order_NotOnMenuOrNobody_Throws()
    {
        Assert.Throws<HubException>(() => _bar.Order("alice", Guid.NewGuid(), "alice", "syringe"));
        Assert.Throws<HubException>(() => _bar.Order("alice", Guid.NewGuid(), "", "beer"));
        Assert.Throws<HubException>(() => _bar.Order("zoe", Guid.NewGuid(), "alice", "beer"));
    }

    [Fact]
    public void Order_TooFast_Throws_ThenWorksAgain()
    {
        _bar.Order("alice", Guid.NewGuid(), "alice", "beer");
        Assert.Throws<HubException>(() => _bar.Order("alice", Guid.NewGuid(), "bob", "beer"));
        // Andere dürfen gleichzeitig bestellen.
        _bar.Order("bob", Guid.NewGuid(), "bob", "cola");

        _time.Advance(BarRules.Cooldown);
        Assert.Single(_bar.Order("alice", Guid.NewGuid(), "bob", "beer").Shown);
    }

    [Fact]
    public void Glass_IsEmpty_AfterLasts()
    {
        _bar.Order("alice", Guid.NewGuid(), "alice", "coffee");
        _time.Advance(BarRules.Lasts - TimeSpan.FromSeconds(1));
        Assert.Single(_bar.Snapshot());
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(_bar.Snapshot());
    }

    [Fact]
    public void Gift_ToSomeoneWhoMutedMe_IsOnlyShownToMe()
    {
        _mutes.SetMuted("bob", "alice", true);

        var served = _bar.Order("alice", Guid.NewGuid(), "bob", "beer");
        Assert.Empty(served.Shown);
        Assert.Equal("bob", Assert.Single(served.Hidden).ForUserId);
        Assert.Empty(_bar.Snapshot());

        // In einer Runde bekommen die anderen trotzdem etwas.
        _time.Advance(BarRules.Cooldown);
        served = _bar.Order("alice", Guid.NewGuid(), BarRules.Round, "mate");
        Assert.Equal(["alice", "carol"], served.Shown.Select(o => o.ForUserId).Order());
        Assert.Equal("bob", Assert.Single(served.Hidden).ForUserId);
    }
}
