using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

public class RpsServiceTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly InMemoryMuteStore _mutes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly RpsService _service;

    public RpsServiceTests()
    {
        _service = new RpsService(_registry, _mutes, _notifier, _time, NullLogger<RpsService>.Instance);
        foreach (var user in new[] { "alice", "bob", "carol" })
            _registry.Add($"c-{user}", new Profile(user, char.ToUpper(user[0]) + user[1..]));
        _registry.Add("c-dave", new Profile("dave", "Dave"));
        _registry.Remove("c-dave", "dave");
    }

    public void Dispose() => _service.Dispose();

    private IReadOnlyList<RpsChallenge> Challenges(string user) =>
        _notifier.To(user, nameof(IBuddyClient.ReceiveRpsChallenge)).Select(m => (RpsChallenge)m.Args[0]!).ToList();

    private IReadOnlyList<RpsResult> Results(string user) =>
        _notifier.To(user, nameof(IBuddyClient.ReceiveRpsResult)).Select(m => (RpsResult)m.Args[0]!).ToList();

    [Theory]
    [InlineData(RpsHand.Rock, RpsHand.Scissors, true)]
    [InlineData(RpsHand.Scissors, RpsHand.Paper, true)]
    [InlineData(RpsHand.Paper, RpsHand.Rock, true)]
    [InlineData(RpsHand.Scissors, RpsHand.Rock, false)]
    [InlineData(RpsHand.Paper, RpsHand.Scissors, false)]
    [InlineData(RpsHand.Rock, RpsHand.Paper, false)]
    [InlineData(RpsHand.Rock, RpsHand.Rock, false)]
    public void Beats_FollowsTheRules(RpsHand a, RpsHand b, bool expected) => Assert.Equal(expected, Rps.Beats(a, b));

    [Fact]
    public async Task Challenge_ReachesOpponent_WithoutTheChallengersHand()
    {
        var challenge = await _service.Challenge("alice", "bob", RpsHand.Rock, "  Traust du dich?  ");

        var received = Assert.Single(Challenges("bob"));
        Assert.Equal(challenge, received);
        Assert.Equal("alice", received.FromUserId);
        Assert.Equal("Alice", received.FromDisplayName);
        Assert.Equal("bob", received.ToUserId);
        Assert.Equal("Traust du dich?", received.Text);
        Assert.Equal(Start + Rps.Validity, received.ExpiresAt);
        Assert.Empty(Challenges("carol"));
        Assert.True(_service.IsOpen(challenge.Id));
    }

    [Fact]
    public async Task Answer_DecidesTheGame_AndTellsTheChallenger()
    {
        var challenge = await _service.Challenge("alice", "bob", RpsHand.Rock, "");

        var result = await _service.Answer("bob", challenge.Id, RpsHand.Paper);

        Assert.Equal(RpsEnd.Played, result.End);
        Assert.Equal(RpsHand.Rock, result.ChallengerHand);
        Assert.Equal(RpsHand.Paper, result.OpponentHand);
        Assert.Equal("bob", result.WinnerId);
        Assert.Equal("Bob", result.OpponentDisplayName);
        Assert.Equal(result, Assert.Single(Results("alice")));
        Assert.Empty(Results("bob"));
        Assert.False(_service.IsOpen(challenge.Id));
    }

    [Fact]
    public async Task Answer_SameHand_IsADraw()
    {
        var challenge = await _service.Challenge("alice", "bob", RpsHand.Scissors, "");
        var result = await _service.Answer("bob", challenge.Id, RpsHand.Scissors);
        Assert.Equal(RpsEnd.Played, result.End);
        Assert.Null(result.WinnerId);
    }

    [Fact]
    public async Task Answer_Null_Declines()
    {
        var challenge = await _service.Challenge("alice", "bob", RpsHand.Paper, "");
        var result = await _service.Answer("bob", challenge.Id, null);
        Assert.Equal(RpsEnd.Declined, result.End);
        Assert.Null(result.OpponentHand);
        Assert.Null(result.WinnerId);
        Assert.Equal(RpsEnd.Declined, Assert.Single(Results("alice")).End);
    }

    [Fact]
    public async Task Answer_OnlyOnce_AndOnlyByTheOpponent()
    {
        var challenge = await _service.Challenge("alice", "bob", RpsHand.Paper, "");

        await Assert.ThrowsAsync<HubException>(() => _service.Answer("carol", challenge.Id, RpsHand.Rock));
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("alice", challenge.Id, RpsHand.Rock));
        await _service.Answer("BOB", challenge.Id, RpsHand.Rock);
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", challenge.Id, RpsHand.Rock));
        Assert.Single(Results("alice"));
    }

    [Fact]
    public async Task NoAnswer_Expires_AndTellsTheChallenger()
    {
        var challenge = await _service.Challenge("alice", "bob", RpsHand.Rock, "");

        _time.Advance(Rps.Validity - TimeSpan.FromSeconds(1));
        Assert.True(_service.IsOpen(challenge.Id));
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(_service.IsOpen(challenge.Id));
        var result = Assert.Single(Results("alice"));
        Assert.Equal(RpsEnd.Expired, result.End);
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", challenge.Id, RpsHand.Paper));
    }

    [Fact]
    public async Task Challenge_OfflineUnknownDoNotDisturbOrSelf_Throws()
    {
        _registry.SetPresence("carol", new PresenceState(PresenceKind.DoNotDisturb, null));

        Assert.Contains("Dave ist gerade nicht erreichbar", (await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "dave", RpsHand.Rock, ""))).Message);
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "zoe", RpsHand.Rock, ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "carol", RpsHand.Rock, ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "ALICE", RpsHand.Rock, ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", (RpsHand)42, ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", RpsHand.Rock, new string('x', BuddyMessage.MaxTextLength + 1)));
        Assert.Empty(Challenges("bob"));
    }

    [Fact]
    public async Task Challenge_Busy_IsDelivered()
    {
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Busy, null));   // z. B. automatisch im Discord-Sprachkanal
        await _service.Challenge("alice", "bob", RpsHand.Rock, "");
        Assert.Single(Challenges("bob"));
    }

    [Fact]
    public async Task Challenge_Muted_IsNotDelivered_ButLooksSent()
    {
        _mutes.SetMuted("bob", "alice", true);

        var challenge = await _service.Challenge("alice", "bob", RpsHand.Rock, "");

        Assert.Empty(Challenges("bob"));
        Assert.True(_service.IsOpen(challenge.Id));
    }

    [Fact]
    public async Task Challenge_TooManyOpen_Throws()
    {
        for (var i = 0; i < Rps.MaxOpenPerChallenger; i++)
            await _service.Challenge("alice", i % 2 == 0 ? "bob" : "carol", RpsHand.Rock, "");

        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", RpsHand.Rock, ""));
        // Andere dürfen weiter.
        await _service.Challenge("bob", "alice", RpsHand.Rock, "");
    }
}
