using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Client.Overlay;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Client.Tests;

public sealed class RpsTextsTests
{
    private static RpsResult Played(RpsHand challenger, RpsHand? opponent, RpsEnd end = RpsEnd.Played) =>
        new(Guid.NewGuid(), end, "alice", "Alice", null, challenger, "bob", "Bob", null, opponent);

    [Fact]
    public void Result_FromBothSides()
    {
        var result = Played(RpsHand.Rock, RpsHand.Paper);

        Assert.Equal("Bob: ✋ Papier\nDu: ✊ Stein\nBob gewinnt!", RpsTexts.Result(result, "alice"));
        Assert.Equal("Alice: ✊ Stein\nDu: ✋ Papier\nDu gewinnst!", RpsTexts.Result(result, "BOB"));
        Assert.Equal(-1, RpsTexts.Outcome(result, "alice"));
        Assert.Equal(1, RpsTexts.Outcome(result, "bob"));
    }

    [Fact]
    public void Result_DrawDeclinedExpired()
    {
        Assert.EndsWith("Unentschieden!", RpsTexts.Result(Played(RpsHand.Scissors, RpsHand.Scissors), "alice"));
        Assert.Equal(0, RpsTexts.Outcome(Played(RpsHand.Scissors, RpsHand.Scissors), "alice"));
        Assert.Equal("Bob hat gerade keine Lust auf Schere, Stein, Papier.", RpsTexts.Result(Played(RpsHand.Rock, null, RpsEnd.Declined), "alice"));
        Assert.Equal("Bob hat nicht geantwortet.", RpsTexts.Result(Played(RpsHand.Rock, null, RpsEnd.Expired), "alice"));
        Assert.Null(RpsTexts.Outcome(Played(RpsHand.Rock, null, RpsEnd.Declined), "alice"));
    }

    [Fact]
    public void OtherEmotion_LoserIsSad_WinnerDances()
    {
        var result = Played(RpsHand.Rock, RpsHand.Scissors); // Alice gewinnt
        Assert.Equal(Emotion.Sad, RpsTexts.OtherEmotion(result, "alice")); // Bob erscheint bei Alice: traurig
        Assert.Equal(Emotion.Dance, RpsTexts.OtherEmotion(result, "bob")); // Alice erscheint bei Bob: tanzt
        Assert.Equal(Emotion.Wave, RpsTexts.OtherEmotion(Played(RpsHand.Rock, RpsHand.Rock), "alice"));
        Assert.Equal(Emotion.Wave, RpsTexts.OtherEmotion(Played(RpsHand.Rock, null, RpsEnd.Declined), "alice"));
    }

    [Fact]
    public void Challenge_WithAndWithoutText()
    {
        var at = DateTimeOffset.UtcNow;
        Assert.Equal("Bob fordert dich zu Schere, Stein, Papier heraus!",
            RpsTexts.Challenge(new RpsChallenge(Guid.NewGuid(), "bob", "Bob", null, "alice", "", at, at)));
        Assert.Equal("Bob: Revanche!\n(Schere, Stein, Papier!)",
            RpsTexts.Challenge(new RpsChallenge(Guid.NewGuid(), "bob", "Bob", null, "alice", "Revanche!", at, at)));
    }
}

public sealed class RpsGamesTests : IDisposable
{
    private readonly RequestsFixture _f = new();
    private readonly RpsGames _games;

    public RpsGamesTests() => _games = new RpsGames(_f.Connection, _f.Directory, _f.Notifier, _f.Time);

    public void Dispose() => _f.Dispose();

    private RpsChallenge Challenge(string from = "bob", string name = "Bob") =>
        new(Guid.NewGuid(), from, name, null, "alice", "", _f.Time.GetUtcNow(), _f.Time.GetUtcNow() + Rps.Validity);

    [Fact]
    public void Received_IsOpenUntilItExpires()
    {
        var shown = new List<RpsChallenge>();
        _games.ChallengeReceived += shown.Add;
        var challenge = Challenge();

        _f.Connection.RaiseRpsChallenge(challenge);
        _f.Connection.RaiseRpsChallenge(challenge); // doppelt: nur einmal

        Assert.Equal([challenge], shown);
        Assert.Equal([challenge], _games.Open);
        _f.Time.Advance(Rps.Validity);
        Assert.Empty(_games.Open);
        Assert.Null(_games.Find(challenge.Id));
    }

    [Fact]
    public async Task Answer_RemovesIt_AndAnnouncesTheResult()
    {
        var decided = new List<RpsResult>();
        _games.Decided += decided.Add;
        var challenge = Challenge();
        _f.Connection.RaiseRpsChallenge(challenge);
        _f.Connection.ChallengerHand = RpsHand.Scissors;

        var result = await _games.AnswerAsync(challenge.Id, RpsHand.Rock);

        Assert.Contains($"AnswerRps {challenge.Id} Rock", _f.Connection.Calls);
        Assert.Empty(_games.Open);
        Assert.Equal("alice", result.WinnerId);
        Assert.Equal([result], decided);
    }

    [Fact]
    public async Task Answer_WithoutAnnounce_ForTheOverlay()
    {
        var decided = new List<RpsResult>();
        _games.Decided += decided.Add;
        var challenge = Challenge();
        _f.Connection.RaiseRpsChallenge(challenge);

        await _games.AnswerAsync(challenge.Id, null, announce: false);

        Assert.Contains($"AnswerRps {challenge.Id} -", _f.Connection.Calls);
        Assert.Empty(decided);
    }

    [Fact]
    public async Task Challenge_SendsHandAndText_AndConfirms()
    {
        await _games.ChallengeAsync("lisa", RpsHand.Paper, "  Na?  ");

        Assert.Contains("ChallengeRps lisa Paper Na?", _f.Connection.Calls);
        Assert.Equal(("Herausforderung verschickt", "Jetzt ist Lisa dran …"), _f.Notifier.Shown.Single());
    }

    [Fact]
    public void ResultOfOwnChallenge_IsAnnounced()
    {
        var decided = new List<RpsResult>();
        _games.Decided += decided.Add;
        var result = new RpsResult(Guid.NewGuid(), RpsEnd.Played, "alice", "Alice", null, RpsHand.Rock, "bob", "Bob", null, RpsHand.Paper);

        _f.Connection.RaiseRpsResult(result);

        Assert.Equal([result], decided);
    }

    [Fact]
    public void Menu_ListsOpenChallenges_WithHandsAndDecline()
    {
        var menu = new RpsMenu(_games, _f.Actions, _f.Time);
        Assert.Empty(menu.CreateNodes());

        var challenge = Challenge();
        _f.Connection.RaiseRpsChallenge(challenge);
        var root = Assert.Single(menu.CreateNodes());

        Assert.Equal("Herausforderungen (1)", root.Header);
        var entry = Assert.Single(root.Children);
        Assert.Equal("Bob (noch 3:00)", entry.Header);
        Assert.Equal(["✌ Schere", "✊ Stein", "✋ Papier", "—", "Ablehnen"], entry.Children.Select(c => c.Header));

        entry.Child("✊ Stein").Click!();
        Assert.Contains($"AnswerRps {challenge.Id} Rock", _f.Connection.Calls);
        Assert.Empty(menu.CreateNodes());
    }

    [Fact]
    public void BuddyMenu_HasChallengeEntry()
    {
        var composer = new RpsComposer(_f.Connection, _f.Directory, _games);
        var menu = new Tray.OnlineBuddiesMenu(_f.Connection, _f.Directory, _f.Types, _f.Outgoing, _f.Mutes, _f.Actions,
            new Messages.MessageComposer(_f.Connection, _f.Directory, new Messages.MessageSender(_f.Connection, _f.Directory, _f.Notifier)),
            composer);

        var bob = menu.CreateNodes().First(n => n.Header == "Bob");

        Assert.Contains(bob.Children, c => c.Header == "Schere, Stein, Papier …");
        Assert.Equal(["bob", "lisa"], composer.Opponents(null).Select(b => b.UserId));
    }
}

public sealed class RpsChoreographyTests
{
    private const int Distance = 240;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero));

    private OverlayChoreographer Landed()
    {
        var c = new OverlayChoreographer(_time, Distance, new Random(1), OverlayMode.Challenge);
        c.Start();
        _time.Advance(OverlayChoreographer.WalkDuration);
        return c;
    }

    [Fact]
    public void Challenge_Idles_WithoutUsingAnything()
    {
        using var c = Landed();
        Assert.Equal(OverlayPhase.Idle, c.Phase);
        Assert.True(c.BubbleVisible);
        _time.Advance(OverlayChoreographer.UseMaxInterval);
        Assert.Equal("idle", c.Animation);
        Assert.False(c.Dismiss());
    }

    [Fact]
    public void Hold_StopsTheTimeout_ThenResolveShowsTheResult()
    {
        using var c = Landed();
        Assert.True(c.Hold());
        _time.Advance(OverlayChoreographer.Timeout * 2);
        Assert.Equal(OverlayPhase.Idle, c.Phase);

        Assert.True(c.Resolve(Emotion.Dance));
        Assert.True(c.Resolved);
        Assert.Equal(OverlayPhase.Reaction, c.Phase);
        Assert.Equal("dance", c.Animation);
        Assert.True(c.BubbleVisible);
        Assert.False(c.Resolve(Emotion.Sad));
        Assert.False(c.Respond(ResponseKind.Decline));

        _time.Advance(OverlayChoreographer.AnimationLength("dance") * OverlayChoreographer.ReactionCycles);
        Assert.Equal(OverlayPhase.Idle, c.Phase);
        Assert.True(c.BubbleVisible);
        Assert.True(c.Dismiss());
        Assert.Equal(OverlayPhase.WalkOut, c.Phase);
    }

    [Fact]
    public void Decline_IsSad_ThenWalksOut()
    {
        using var c = Landed();
        Assert.True(c.Respond(ResponseKind.Decline));
        Assert.Equal("sad", c.Animation);
        Assert.False(c.BubbleVisible);
    }

    [Fact]
    public void NoAnswer_TimesOut()
    {
        using var c = Landed();
        _time.Advance(OverlayChoreographer.Timeout);
        Assert.True(c.TimedOut);
        Assert.Equal(OverlayPhase.WalkOut, c.Phase);
    }

    [Fact]
    public void HoldAndResolve_OnlyForChallenges()
    {
        using var c = new OverlayChoreographer(_time, Distance, new Random(1));
        c.Start();
        _time.Advance(OverlayChoreographer.WalkDuration);
        Assert.False(c.Hold());
        Assert.False(c.Resolve(Emotion.Happy));
    }
}
