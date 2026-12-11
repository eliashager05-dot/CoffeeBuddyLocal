using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Client.Overlay;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Client.Tests;

public sealed class MogTextsTests
{
    private static MogResult Played(MogScore? alice, MogScore? bob, MogEnd end = MogEnd.Played) =>
        new(Guid.NewGuid(), end, "alice", "Alice", null, alice, "bob", "Bob", null, bob);

    [Fact]
    public void Value_IsOneDecimal_German() => Assert.Equal(["8,7", "10,0", "1,0", "28,3"], new[] { 87, 100, 10, 283 }.Select(MogTexts.Value));

    [Fact]
    public void Line_DependsOnTheValue()
    {
        var jaw = MogTexts.Categories[0];
        Assert.Equal("Jawline", jaw.Label);
        Assert.Equal("schneidet Glas", MogTexts.Line(jaw, 90));
        Assert.Equal("messerscharf", MogTexts.Line(jaw, 89));
        Assert.Equal("solide Kante", MogTexts.Line(jaw, 55));
        Assert.Equal("eher Kartoffel", MogTexts.Line(jaw, 54));
        Assert.Equal(["Jawline", "Seitenprofil", "Hunter-Eyes", "Aura"], MogTexts.Categories.Select(c => c.Label));
        Assert.Equal(new[] { 1, 2, 3, 4 }, MogTexts.Categories.Select(c => c.Of(new MogScore(1, 2, 3, 4))));
    }

    [Fact]
    public void Verdict_FromBothSides()
    {
        var close = Played(new(70, 70, 70, 70), new(70, 70, 70, 60));   // Alice knapp vorn
        Assert.Equal("Du moggst Bob!", MogTexts.Verdict(close, "alice"));
        Assert.Equal("Alice moggt dich.", MogTexts.Verdict(close, "BOB"));
        Assert.Equal(1, MogTexts.Outcome(close, "alice"));
        Assert.Equal(-1, MogTexts.Outcome(close, "bob"));
        Assert.Equal("Gemoggt!", MogTexts.ResultTitle(close, "alice"));
        Assert.Equal("Gemoggt worden", MogTexts.ResultTitle(close, "bob"));

        var crushed = Played(new(50, 50, 50, 50), new(90, 90, 90, 90));
        Assert.Equal("Bob hat dich komplett gemoggt.", MogTexts.Verdict(crushed, "alice"));
        Assert.Equal("Du hast Alice komplett gemoggt!", MogTexts.Verdict(crushed, "bob"));

        var tie = Played(new(60, 60, 60, 60), new(50, 70, 60, 60));
        Assert.Equal(0, MogTexts.Outcome(tie, "alice"));
        Assert.Equal("Gleichstand – ihr moggt euch gegenseitig.", MogTexts.Verdict(tie, "alice"));
    }

    [Fact]
    public void Result_DeclinedOrExpired()
    {
        Assert.Equal("Bob kneift vor dem Mogg-Battle.", MogTexts.Result(Played(null, null, MogEnd.Declined), "alice"));
        Assert.Equal("Bob hat sich nicht getraut (keine Antwort).", MogTexts.Result(Played(null, null, MogEnd.Expired), "alice"));
        Assert.Null(MogTexts.Outcome(Played(null, null, MogEnd.Declined), "alice"));
        Assert.Equal("Mogg-Battle", MogTexts.ResultTitle(Played(null, null, MogEnd.Expired), "alice"));
    }

    [Fact]
    public void Challenge_WithPhoto_SaysSo()
    {
        var now = new DateTimeOffset(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
        var plain = new MogChallenge(Guid.NewGuid(), "bob", "Bob", null, "alice", "", now, now + Mog.Validity);
        var photo = plain with { FromImage = [1, 2, 3] };

        Assert.DoesNotContain("📷", MogTexts.Challenge(plain));
        Assert.EndsWith("📷 Tritt mit Foto an.", MogTexts.Challenge(photo));
        Assert.Equal("💪 Bob – Mogg-Battle (noch 3:00)", MogTexts.MenuEntry(plain, now));
        Assert.Equal("📷 Bob – Mogg-Battle (noch 3:00)", MogTexts.MenuEntry(photo, now));
    }

    [Fact]
    public void ArenaAnimation_WinnerMogs_LoserIsSad_TieWaves()
    {
        var result = Played(new(90, 90, 90, 90), new(50, 50, 50, 50));
        Assert.Equal("mog", MogTexts.ArenaAnimation(result, "alice"));
        Assert.Equal("sad", MogTexts.ArenaAnimation(result, "bob"));
        Assert.Equal("wave", MogTexts.ArenaAnimation(Played(new(60, 60, 60, 60), new(60, 60, 60, 60)), "bob"));
    }

    [Fact]
    public void Challenge_WithAndWithoutText()
    {
        var at = DateTimeOffset.UtcNow;
        Assert.Equal("Bob fordert dich zum Mogg-Battle heraus! Jawline gegen Jawline.",
            MogTexts.Challenge(new MogChallenge(Guid.NewGuid(), "bob", "Bob", null, "alice", "", at, at)));
        Assert.Equal("Bob: Kinn hoch!\n(Mogg-Battle!)",
            MogTexts.Challenge(new MogChallenge(Guid.NewGuid(), "bob", "Bob", null, "alice", "Kinn hoch!", at, at)));
    }

    [Fact]
    public void RigKnowsTheMogAnimation() =>
        Assert.Contains(CoffeeBuddy.Avatar.Rig.RigCatalog.Anims, a => a.Id == "mog");
}

public sealed class MogBattlesTests : IDisposable
{
    private readonly RequestsFixture _f = new();
    private readonly MogBattles _battles;

    public MogBattlesTests() => _battles = new MogBattles(_f.Connection, _f.Directory, _f.Notifier, _f.Time);

    public void Dispose() => _f.Dispose();

    private MogChallenge Challenge(string from = "bob", string name = "Bob") =>
        new(Guid.NewGuid(), from, name, null, "alice", "", _f.Time.GetUtcNow(), _f.Time.GetUtcNow() + Mog.Validity);

    private sealed class FakeArena : IMogArena
    {
        public List<MogResult> Shown { get; } = [];
        public void Show(MogResult result) => Shown.Add(result);
    }

    private sealed class FakePresenter : IMogPresenter
    {
        public List<MogChallenge> Shown { get; } = [];
        public void PresentChallenge(MogChallenge challenge) => Shown.Add(challenge);
    }

    [Fact]
    public void Received_IsOpenUntilItExpires()
    {
        var shown = new List<MogChallenge>();
        _battles.ChallengeReceived += shown.Add;
        var challenge = Challenge();

        _f.Connection.RaiseMogChallenge(challenge);
        _f.Connection.RaiseMogChallenge(challenge); // doppelt: nur einmal

        Assert.Equal([challenge], shown);
        Assert.Equal([challenge], _battles.Open);
        _f.Time.Advance(Mog.Validity);
        Assert.Empty(_battles.Open);
        Assert.Null(_battles.Find(challenge.Id));
    }

    [Fact]
    public async Task Accept_RemovesIt_AndAnnouncesTheResult()
    {
        var decided = new List<MogResult>();
        _battles.Decided += decided.Add;
        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);

        var result = await _battles.AnswerAsync(challenge.Id, accept: true);

        Assert.Contains($"AnswerMog {challenge.Id} True", _f.Connection.Calls);
        Assert.Empty(_battles.Open);
        Assert.Equal("alice", result.WinnerId);
        Assert.Equal([result], decided);
    }

    [Fact]
    public async Task Decline_IsNotAnnounced()
    {
        var decided = new List<MogResult>();
        _battles.Decided += decided.Add;
        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);

        var result = await _battles.AnswerAsync(challenge.Id, accept: false);

        Assert.Equal(MogEnd.Declined, result.End);
        Assert.Empty(decided);
        Assert.Empty(_battles.Open);
    }

    [Fact]
    public async Task Challenge_SendsText_AndConfirms()
    {
        await _battles.ChallengeAsync("lisa", "  Kinn hoch!  ");
        await _battles.ChallengeAsync("bob");

        Assert.Contains("ChallengeMog lisa Kinn hoch!", _f.Connection.Calls);
        Assert.Contains("ChallengeMog bob ", _f.Connection.Calls);
        Assert.Equal(("Herausforderung verschickt", "Kinn hoch – jetzt ist Lisa dran …"), _f.Notifier.Shown[0]);
    }

    [Fact]
    public async Task Photo_ChallengeAndAnswer_GoThroughThePhotoMethods()
    {
        var decided = new List<MogResult>();
        _battles.Decided += decided.Add;
        var sent = await _battles.ChallengeAsync("lisa", "", photo: new byte[10]);
        Assert.Contains("ChallengeMogWithImage lisa  10", _f.Connection.Calls);
        Assert.Equal(10, sent.FromImage?.Length);

        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);
        var result = await _battles.AnswerAsync(challenge.Id, accept: true, photo: new byte[20]);

        Assert.Contains($"AnswerMogWithImage {challenge.Id} 20", _f.Connection.Calls);
        Assert.DoesNotContain(_f.Connection.Calls, c => c.StartsWith("AnswerMog "));
        Assert.Equal(20, result.OpponentImage?.Length);
        Assert.Equal([result], decided);
        Assert.Empty(_battles.Open);
        await Assert.ThrowsAsync<ArgumentException>(() => _battles.AnswerAsync(challenge.Id, accept: false, photo: new byte[1]));
    }

    [Fact]
    public async Task Photo_ServerCannotYet_ChallengeStaysOpen_ForTheAvatar()
    {
        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);
        _f.Connection.MogPhotoFailure = new InvalidOperationException("Dieser Server kann noch kein Mogg-Battle mit Foto");

        await Assert.ThrowsAsync<InvalidOperationException>(() => _battles.AnswerAsync(challenge.Id, true, new byte[5]));

        Assert.Equal([challenge], _battles.Open);
        await _battles.AnswerAsync(challenge.Id, true);
        Assert.Contains($"AnswerMog {challenge.Id} True", _f.Connection.Calls);
    }

    [Fact]
    public async Task Challenge_EmptyTarget_Throws()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _battles.ChallengeAsync(" "));
        Assert.DoesNotContain(_f.Connection.Calls, c => c.StartsWith("ChallengeMog"));
    }

    [Fact]
    public void Notifications_PlayedOpensTheArena_OtherwiseANotification()
    {
        var arena = new FakeArena();
        var presenter = new FakePresenter();
        _ = new MogNotifications(_battles, presenter, arena, _f.Notifier);

        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);
        Assert.Equal([challenge], presenter.Shown);

        var played = new MogResult(Guid.NewGuid(), MogEnd.Played, "alice", "Alice", null, new(80, 80, 80, 80), "bob", "Bob", null, new(50, 50, 50, 50));
        _f.Connection.RaiseMogResult(played);
        Assert.Equal([played], arena.Shown);

        _f.Connection.RaiseMogResult(played with { ChallengeId = Guid.NewGuid(), End = MogEnd.Declined, ChallengerScore = null, OpponentScore = null });
        Assert.Single(arena.Shown);
        Assert.Equal(("Mogg-Battle", "Bob kneift vor dem Mogg-Battle."), _f.Notifier.Shown.Last());
    }

    [Fact]
    public void Menu_ListsMogChallenges_WithAcceptAndDecline()
    {
        var games = new RpsGames(_f.Connection, _f.Directory, _f.Notifier, _f.Time);
        var menu = new RpsMenu(games, _f.Actions, _f.Time, _battles);
        Assert.Empty(menu.CreateNodes());

        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);
        var root = Assert.Single(menu.CreateNodes());

        Assert.Equal("Herausforderungen (1)", root.Header);
        var entry = Assert.Single(root.Children);
        Assert.Equal("💪 Bob – Mogg-Battle (noch 3:00)", entry.Header);
        Assert.Equal(["💪 Annehmen", "Kneifen"], entry.Children.Select(c => c.Header));

        entry.Child("💪 Annehmen").Click!();
        Assert.Contains($"AnswerMog {challenge.Id} True", _f.Connection.Calls);
        Assert.Empty(menu.CreateNodes());
    }

    [Fact]
    public void Menu_WithPhotos_AcceptsWithAPhoto_CancelSendsNothing()
    {
        var games = new RpsGames(_f.Connection, _f.Directory, _f.Notifier, _f.Time);
        var picker = new FakePhotoPicker();
        var menu = new RpsMenu(games, _f.Actions, _f.Time, _battles, picker);
        var challenge = Challenge();
        _f.Connection.RaiseMogChallenge(challenge);

        var entry = Assert.Single(Assert.Single(menu.CreateNodes()).Children);
        Assert.Equal(["💪 Annehmen", "📷 Mit Foto annehmen …", "Kneifen"], entry.Children.Select(c => c.Header));

        entry.Child("📷 Mit Foto annehmen …").Click!();   // abgebrochen
        Assert.Equal(1, picker.Asked);
        Assert.DoesNotContain(_f.Connection.Calls, c => c.StartsWith("AnswerMog"));
        Assert.Single(_battles.Open);

        picker.Photo = new byte[7];
        entry.Child("📷 Mit Foto annehmen …").Click!();
        Assert.Contains($"AnswerMogWithImage {challenge.Id} 7", _f.Connection.Calls);
        Assert.Empty(_battles.Open);
    }

    [Fact]
    public void Menu_CountsBothGames()
    {
        var games = new RpsGames(_f.Connection, _f.Directory, _f.Notifier, _f.Time);
        var menu = new RpsMenu(games, _f.Actions, _f.Time, _battles);
        var now = _f.Time.GetUtcNow();
        _f.Connection.RaiseRpsChallenge(new RpsChallenge(Guid.NewGuid(), "lisa", "Lisa", null, "alice", "", now, now + Rps.Validity));
        _f.Connection.RaiseMogChallenge(Challenge());

        var root = Assert.Single(menu.CreateNodes());
        Assert.Equal("Herausforderungen (2)", root.Header);
        Assert.Equal(["Lisa (noch 3:00)", "💪 Bob – Mogg-Battle (noch 3:00)"], root.Children.Select(c => c.Header));
    }
}

public sealed class MogChoreographyTests
{
    private const int Distance = 240;
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 14, 0, 0, TimeSpan.Zero));

    private OverlayChoreographer Landed()
    {
        var c = new OverlayChoreographer(_time, Distance, new Random(1), OverlayMode.Mog, item: "none");
        c.Start();
        _time.Advance(OverlayChoreographer.WalkDuration);
        return c;
    }

    [Fact]
    public void Idles_WithoutUsingAnything()
    {
        using var c = Landed();
        Assert.Equal(OverlayPhase.Idle, c.Phase);
        Assert.True(c.BubbleVisible);
        _time.Advance(OverlayChoreographer.UseMaxInterval);
        Assert.Equal("idle", c.Animation);
        Assert.False(c.Dismiss());
        Assert.False(c.Hold());
    }

    [Fact]
    public void Accept_TheChallengerMogs_ThenWalksOut()
    {
        using var c = Landed();
        Assert.True(c.Respond(ResponseKind.Accept));
        Assert.Equal("mog", c.Animation);
        Assert.False(c.BubbleVisible);
        _time.Advance(OverlayChoreographer.AnimationLength("mog") * OverlayChoreographer.ReactionCycles);
        Assert.Equal(OverlayPhase.WalkOut, c.Phase);
    }

    [Fact]
    public void Pause_WhileThePhotoIsChosen_NoTimeout_ThenResumeOrAccept()
    {
        using var c = Landed();
        Assert.True(c.Pause());
        _time.Advance(OverlayChoreographer.Timeout * 2);
        Assert.Equal(OverlayPhase.Idle, c.Phase);   // wartet auf das Foto

        c.Resume();   // abgebrochen: die Zeit läuft wieder
        _time.Advance(OverlayChoreographer.Timeout);
        Assert.True(c.TimedOut);

        using var accepted = Landed();
        Assert.True(accepted.Pause());
        Assert.True(accepted.Respond(ResponseKind.Accept));
        Assert.Equal("mog", accepted.Animation);
        Assert.False(accepted.Pause());
    }

    [Fact]
    public void Decline_TheChallengerDances()
    {
        using var c = Landed();
        Assert.True(c.Respond(ResponseKind.Decline));
        Assert.Equal("dance", c.Animation);
    }
}

public sealed class MogBuddyMenuTests : IDisposable
{
    private readonly RequestsFixture _f = new();

    public void Dispose() => _f.Dispose();

    [Fact]
    public void BuddyMenu_HasMogEntry_ThatChallengesRightAway()
    {
        var battles = new MogBattles(_f.Connection, _f.Directory, _f.Notifier, _f.Time);
        var menu = new Tray.OnlineBuddiesMenu(_f.Connection, _f.Directory, _f.Types, _f.Outgoing, _f.Mutes, _f.Actions,
            new Messages.MessageComposer(_f.Connection, _f.Directory, new Messages.MessageSender(_f.Connection, _f.Directory, _f.Notifier)),
            mogs: battles);

        var bob = menu.CreateNodes().First(n => n.Header == "Bob");
        bob.Child("💪 Mogg-Battle").Click!();

        Assert.Contains("ChallengeMog bob ", _f.Connection.Calls);
    }

    [Fact]
    public void BuddyMenu_WithPhotos_OffersAvatarOrPhoto()
    {
        var battles = new MogBattles(_f.Connection, _f.Directory, _f.Notifier, _f.Time);
        var picker = new FakePhotoPicker();
        var menu = new Tray.OnlineBuddiesMenu(_f.Connection, _f.Directory, _f.Types, _f.Outgoing, _f.Mutes, _f.Actions,
            new Messages.MessageComposer(_f.Connection, _f.Directory, new Messages.MessageSender(_f.Connection, _f.Directory, _f.Notifier)),
            mogs: battles, photos: picker);

        var mog = menu.CreateNodes().First(n => n.Header == "Bob").Child("💪 Mogg-Battle");
        Assert.Equal(["🧍 Mit Avatar", "📷 Mit Foto …"], mog.Children.Select(c => c.Header));

        mog.Child("📷 Mit Foto …").Click!();   // abgebrochen
        Assert.DoesNotContain(_f.Connection.Calls, c => c.StartsWith("ChallengeMog"));

        picker.Failure = new InvalidOperationException("Das Bild kann Coffee Buddy nicht lesen.");
        mog.Child("📷 Mit Foto …").Click!();
        Assert.Equal("Herausforderung nicht verschickt", _f.Notifier.Shown[^1].Title);

        picker.Failure = null;
        picker.Photo = new byte[9];
        mog.Child("📷 Mit Foto …").Click!();
        Assert.Contains("ChallengeMogWithImage bob  9", _f.Connection.Calls);

        mog.Child("🧍 Mit Avatar").Click!();
        Assert.Contains("ChallengeMog bob ", _f.Connection.Calls);
    }

    [Fact]
    public void BuddyMenu_Kaffeeklatsch_ForTheGroup_OrWithThisBuddy()
    {
        var dialog = new FakeInviteDialog();
        var menu = new Tray.OnlineBuddiesMenu(_f.Connection, _f.Directory, _f.Types, _f.Outgoing, _f.Mutes, _f.Actions,
            new Messages.MessageComposer(_f.Connection, _f.Directory, new Messages.MessageSender(_f.Connection, _f.Directory, _f.Notifier)),
            cards: dialog);

        var nodes = menu.CreateNodes();
        Assert.Equal("🃏 Kaffeeklatsch …", nodes[1].Header);
        nodes[1].Click!();
        Assert.Equal("🕵️ Saboteur in der Rösterei …", nodes[2].Header);
        nodes[2].Click!();
        Assert.Equal("🎰 Bohnenrausch …", nodes[3].Header);
        nodes[3].Click!();
        nodes.First(n => n.Header == "Bob").Child("🃏 Kaffeeklatsch …").Click!();
        nodes.First(n => n.Header == "Bob").Child("⭕ Tic-Tac-Toe …").Click!();

        Assert.Empty(dialog.Shown[0]);
        Assert.Empty(dialog.Shown[1]);
        Assert.Empty(dialog.Shown[2]);
        Assert.Equal(["bob"], dialog.Shown[3]);
        Assert.Equal(["bob"], dialog.Shown[4]);
        Assert.Equal([CardGame.Shedding, CardGame.Saboteur, CardGame.Slots, CardGame.Shedding, CardGame.TicTacToe], dialog.Games);
    }
}

/// <summary>Statt Datei-Dialog: liefert <see cref="Photo"/> (null = abgebrochen) oder wirft <see cref="Failure"/>.</summary>
internal sealed class FakePhotoPicker : IMogPhotoPicker
{
    public byte[]? Photo { get; set; }
    public Exception? Failure { get; set; }
    public int Asked { get; private set; }

    public Task<byte[]?> PickAsync()
    {
        Asked++;
        return Failure is { } failure ? Task.FromException<byte[]?>(failure) : Task.FromResult(Photo);
    }
}
