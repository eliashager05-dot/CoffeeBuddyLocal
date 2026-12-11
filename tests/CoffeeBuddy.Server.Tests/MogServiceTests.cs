using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

public class MogServiceTests : IDisposable
{
    private static readonly DateTimeOffset Start = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly InMemoryMuteStore _mutes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly MogService _service;

    /// <summary>Würfelt immer denselben Wert: so zählen nur die Boni aus dem Aussehen.</summary>
    private sealed class FixedRandom(int value) : Random
    {
        public override int Next(int minValue, int maxValue) => Math.Clamp(value, minValue, maxValue - 1);
    }

    public MogServiceTests()
    {
        _service = new MogService(_registry, _mutes, _notifier, _time, NullLogger<MogService>.Instance, new FixedRandom(60));
        _registry.Add("c-alice", new Profile("alice", "Alice"), new AvatarRecipe { Beard = "full", Hat = "crown" });
        _registry.Add("c-bob", new Profile("bob", "Bob"), new AvatarRecipe { Hair = "bowl", Glasses = "heart" });
        _registry.Add("c-carol", new Profile("carol", "Carol"));
        _registry.Add("c-dave", new Profile("dave", "Dave"));
        _registry.Remove("c-dave", "dave");
    }

    public void Dispose() => _service.Dispose();

    private IReadOnlyList<MogChallenge> Challenges(string user) =>
        _notifier.To(user, nameof(IBuddyClient.ReceiveMogChallenge)).Select(m => (MogChallenge)m.Args[0]!).ToList();

    private IReadOnlyList<MogResult> Results(string user) =>
        _notifier.To(user, nameof(IBuddyClient.ReceiveMogResult)).Select(m => (MogResult)m.Args[0]!).ToList();

    [Fact]
    public void Measure_AppearanceGivesBonuses_WithinTheScale()
    {
        var plain = Mog.Measure(new AvatarRecipe { Beard = "none", Hair = "messy", Glasses = "none", Hat = "none" }, new FixedRandom(60));
        Assert.Equal(new MogScore(60, 60, 60, 60), plain);

        var chad = Mog.Measure(new AvatarRecipe { Beard = "full", Hair = "quiff", Glasses = "sun", Hat = "crown" }, new FixedRandom(60));
        Assert.Equal(new MogScore(68, 68, 68, 68), chad);

        var goofy = Mog.Measure(new AvatarRecipe { Hair = "bowl", Glasses = "heart", Hat = "propeller" }, new FixedRandom(60));
        Assert.True(goofy.Profile < 60 && goofy.HunterEyes < 60 && goofy.Aura < 60);

        foreach (var roll in new[] { int.MinValue, 0, 200 })
        {
            var s = Mog.Measure(new AvatarRecipe { Beard = "full", Hair = "bowl" }, new FixedRandom(roll));
            Assert.All(new[] { s.Jawline, s.Profile, s.HunterEyes, s.Aura }, v => Assert.InRange(v, Mog.Min, Mog.Max));
        }
        Assert.Equal(new MogScore(60, 60, 60, 60), Mog.Measure(null, new FixedRandom(60)));
    }

    [Fact]
    public void WinnerId_HigherTotalMogs_TieHasNoWinner()
    {
        MogResult R(MogScore? a, MogScore? b) => new(Guid.NewGuid(), MogEnd.Played, "a", "A", null, a, "b", "B", null, b);
        Assert.Equal("a", R(new(90, 50, 50, 50), new(50, 50, 50, 50)).WinnerId);
        Assert.Equal("b", R(new(50, 50, 50, 50), new(50, 50, 50, 51)).WinnerId);
        Assert.Null(R(new(60, 40, 50, 50), new(50, 50, 50, 50)).WinnerId);
        Assert.Null(R(null, null).WinnerId);
    }

    [Fact]
    public async Task Challenge_ReachesOpponent()
    {
        var challenge = await _service.Challenge("alice", "bob", "  Kinn hoch!  ");

        var received = Assert.Single(Challenges("bob"));
        Assert.Equal(challenge, received);
        Assert.Equal("Alice", received.FromDisplayName);
        Assert.Equal("full", received.FromAvatar?.Beard);
        Assert.Equal("Kinn hoch!", received.Text);
        Assert.Equal(Start + Mog.Validity, received.ExpiresAt);
        Assert.Empty(Challenges("carol"));
        Assert.True(_service.IsOpen(challenge.Id));
    }

    [Fact]
    public async Task Accept_MeasuresBoth_AndTellsTheChallenger()
    {
        var challenge = await _service.Challenge("alice", "bob", "");

        var result = await _service.Answer("bob", challenge.Id, accept: true);

        Assert.Equal(MogEnd.Played, result.End);
        Assert.Equal(new MogScore(68, 60, 60, 68), result.ChallengerScore);
        Assert.Equal(new MogScore(60, 55, 55, 60), result.OpponentScore);
        Assert.Equal("alice", result.WinnerId);
        Assert.Equal("Bob", result.OpponentDisplayName);
        Assert.Equal("bowl", result.OpponentAvatar?.Hair);
        Assert.Equal(result, Assert.Single(Results("alice")));
        Assert.Empty(Results("bob"));
        Assert.False(_service.IsOpen(challenge.Id));
    }

    [Fact]
    public async Task Decline_HasNoScores()
    {
        var challenge = await _service.Challenge("alice", "bob", "");
        var result = await _service.Answer("bob", challenge.Id, accept: false);
        Assert.Equal(MogEnd.Declined, result.End);
        Assert.Null(result.ChallengerScore);
        Assert.Null(result.OpponentScore);
        Assert.Null(result.WinnerId);
        Assert.Equal(MogEnd.Declined, Assert.Single(Results("alice")).End);
    }

    [Fact]
    public async Task Answer_OnlyOnce_AndOnlyByTheOpponent()
    {
        var challenge = await _service.Challenge("alice", "bob", "");

        await Assert.ThrowsAsync<HubException>(() => _service.Answer("carol", challenge.Id, true));
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("alice", challenge.Id, true));
        await _service.Answer("BOB", challenge.Id, true);
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", challenge.Id, true));
        Assert.Single(Results("alice"));
    }

    [Fact]
    public async Task NoAnswer_Expires_AndTellsTheChallenger()
    {
        var challenge = await _service.Challenge("alice", "bob", "");

        _time.Advance(Mog.Validity - TimeSpan.FromSeconds(1));
        Assert.True(_service.IsOpen(challenge.Id));
        _time.Advance(TimeSpan.FromSeconds(1));

        Assert.False(_service.IsOpen(challenge.Id));
        Assert.Equal(MogEnd.Expired, Assert.Single(Results("alice")).End);
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", challenge.Id, true));
    }

    [Fact]
    public async Task Challenge_OfflineUnknownDoNotDisturbSelfOrTooLong_Throws()
    {
        _registry.SetPresence("carol", new PresenceState(PresenceKind.DoNotDisturb, null));

        Assert.Contains("Dave ist gerade nicht erreichbar", (await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "dave", ""))).Message);
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "zoe", ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "carol", ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "ALICE", ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", " ", ""));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", new string('x', BuddyMessage.MaxTextLength + 1)));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("zoe", "bob", ""));
        Assert.Empty(Challenges("bob"));
    }

    [Fact]
    public async Task Challenge_Busy_IsDelivered()
    {
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Busy, null));   // z. B. automatisch im Discord-Sprachkanal
        await _service.Challenge("alice", "bob", "");
        Assert.Single(Challenges("bob"));
    }

    [Fact]
    public async Task Challenge_Muted_IsNotDelivered_AndExpires()
    {
        _mutes.SetMuted("bob", "alice", true);

        var challenge = await _service.Challenge("alice", "bob", "");

        Assert.Empty(Challenges("bob"));
        _time.Advance(Mog.Validity);
        Assert.Equal(MogEnd.Expired, Assert.Single(Results("alice")).End);
        Assert.False(_service.IsOpen(challenge.Id));
    }

    [Fact]
    public async Task Challenge_TooManyOpen_Throws()
    {
        for (var i = 0; i < Mog.MaxOpenPerChallenger; i++) await _service.Challenge("alice", "bob", "");
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "carol", ""));
        await _service.Challenge("carol", "bob", "");
    }

    [Fact]
    public async Task DeliveryFails_ChallengeIsDropped()
    {
        var failing = new MogService(_registry, _mutes, new ThrowingNotifier(), _time, NullLogger<MogService>.Instance);
        await Assert.ThrowsAsync<HubException>(() => failing.Challenge("alice", "bob", ""));
        _time.Advance(Mog.Validity);
        failing.Dispose();
    }

    [Fact]
    public async Task Photos_TravelWithTheBattle_AndAreMeasuredWithoutAvatarBonuses()
    {
        var alicePhoto = MessageServiceTests.Png(2000);
        var bobPhoto = MessageServiceTests.Png(3000);
        var challenge = await _service.Challenge("alice", "bob", "Foto-Duell", alicePhoto);
        Assert.Equal(alicePhoto, Assert.Single(Challenges("bob")).FromImage);

        var answer = await _service.Answer("bob", challenge.Id, accept: true, bobPhoto);

        Assert.Equal(alicePhoto, answer.ChallengerImage);
        Assert.Equal(bobPhoto, answer.OpponentImage);
        Assert.Equal(new MogScore(60, 60, 60, 60), answer.ChallengerScore);   // kein Bart-, kein Kronen-Bonus
        Assert.Equal(new MogScore(60, 60, 60, 60), answer.OpponentScore);
        Assert.Null(answer.WinnerId);
        var told = Assert.Single(Results("alice"));
        Assert.Equal(bobPhoto, told.OpponentImage);
        Assert.Equal("full", told.ChallengerAvatar?.Beard);   // Avatar bleibt dabei (für Menüs und Benachrichtigungen)
    }

    [Fact]
    public async Task Photo_OnOneSide_TheOtherKeepsItsAvatarBonuses()
    {
        var challenge = await _service.Challenge("alice", "bob", "");
        var answer = await _service.Answer("bob", challenge.Id, accept: true, MessageServiceTests.Png(500));

        Assert.Null(answer.ChallengerImage);
        Assert.NotNull(answer.OpponentImage);
        Assert.True(answer.ChallengerScore!.Jawline > 60);
        Assert.Equal(new MogScore(60, 60, 60, 60), answer.OpponentScore);
        Assert.Equal("alice", answer.WinnerId);
    }

    [Fact]
    public async Task Photo_NotPlayed_IsNotSentBack()
    {
        var declined = await _service.Challenge("alice", "bob", "", MessageServiceTests.Png(500));
        var result = await _service.Answer("bob", declined.Id, accept: false);
        Assert.Null(result.ChallengerImage);

        await _service.Challenge("alice", "carol", "", MessageServiceTests.Png(500));
        _time.Advance(Mog.Validity);
        Assert.All(Results("alice"), r => Assert.Null(r.ChallengerImage));
    }

    [Fact]
    public async Task InvalidPhotos_AreRejected_AndTheChallengeStaysOpen()
    {
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", "", MessageServiceTests.Png(Images.MaxBytes + 1)));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", "", [1, 2, 3]));
        await Assert.ThrowsAsync<HubException>(() => _service.Challenge("alice", "bob", "", []));
        Assert.Empty(Challenges("bob"));

        var challenge = await _service.Challenge("alice", "bob", "");
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", challenge.Id, accept: true, [1, 2, 3]));
        await Assert.ThrowsAsync<HubException>(() => _service.Answer("bob", challenge.Id, accept: false, MessageServiceTests.Png(500)));
        Assert.True(_service.IsOpen(challenge.Id));
        Assert.Equal(MogEnd.Played, (await _service.Answer("bob", challenge.Id, accept: true, MessageServiceTests.Png(500))).End);
    }

    private sealed class ThrowingNotifier : IRequestNotifier
    {
        public IBuddyClient User(string userId) => throw new InvalidOperationException("weg");
    }
}
