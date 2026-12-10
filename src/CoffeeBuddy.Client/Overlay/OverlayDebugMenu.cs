#if DEBUG
using System.Windows;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Overlay;

/// <summary>Nur im Debug-Build: Overlay ohne Server ausprobieren.</summary>
public sealed class OverlayDebugMenu(
    OverlayRequestPresenter presenter,
    IBuddyConnection connection,
    BuddyDirectory directory,
    RequestTypeCatalog types,
    Messages.IMessagePresenter messages,
    TimeProvider time) : ITrayMenuContributor
{
    public int Order => TrayMenuOrder.Debug;

    public IEnumerable<FrameworkElement> CreateItems() => CreateNodes().Select(n => n.ToWpf());

    public IReadOnlyList<MenuNode> CreateNodes() =>
    [
        new("Overlay-Test")
        {
            Children =
            [
                new("Test-Anfrage an mich")
                {
                    Children = types.Types.Select(t => new MenuNode(t.Label) { Click = () => presenter.PresentLocal(TestRequest(t.Id)) }).ToList(),
                },
                new("Test-Nachricht an mich")
                {
                    Children =
                    [
                        .. Messages.MessageTexts.All.Select(e => new MenuNode(Messages.MessageTexts.Label(e)) { Click = () => messages.PresentMessage(TestMessage(e, "")) }),
                        new("Easter Egg (Wirbelsturm)") { Click = () => messages.PresentMessage(TestMessage(Emotion.Happy, "Jump up, whip back, kick around and spin!")) },
                    ],
                },
                new($"Test: {Games.RpsTexts.Name}") { Click = () => presenter.PresentChallengeLocal(TestChallenge()) },
                new($"Test: {Games.MogTexts.Name}") { Click = () => presenter.PresentMogLocal(TestMog()) },
                new("Alle Animationen abspielen") { Click = PlayAll },
            ],
        },
    ];

    /// <summary>Drei Auftritte nacheinander: laufen, stehen, benutzen, freuen / enttäuscht / winken, hinauslaufen.</summary>
    private void PlayAll()
    {
        presenter.PresentLocal(TestRequest("coffee"), ResponseKind.Accept);
        presenter.PresentLocal(TestRequest("cigarette"), ResponseKind.Decline);
        presenter.PresentLocal(TestRequest("lunch"), ResponseKind.Later);
    }

    /// <summary>Nachricht von mir selbst, läuft wie eine empfangene (inklusive Easter-Egg-Erkennung am Text).</summary>
    private BuddyMessage TestMessage(Emotion emotion, string text)
    {
        var me = connection.Me;
        var avatar = directory.Buddies.FirstOrDefault(b => string.Equals(b.UserId, me.UserId, StringComparison.OrdinalIgnoreCase))?.Avatar;
        return new BuddyMessage(Guid.NewGuid(), me.UserId, me.DisplayName, avatar, emotion, text, time.GetUtcNow());
    }

    /// <summary>Herausforderung von mir selbst; die Gegenhand wird beim Antworten ausgelost.</summary>
    private RpsChallenge TestChallenge()
    {
        var me = connection.Me;
        var now = time.GetUtcNow();
        return new RpsChallenge(Guid.NewGuid(), me.UserId, me.DisplayName, directory.AvatarOf(me.UserId), me.UserId,
            "Traust du dich?", now, now + Rps.Validity);
    }

    /// <summary>Mogg-Battle von mir selbst; die Werte werden beim Annehmen ausgewürfelt.</summary>
    private MogChallenge TestMog()
    {
        var me = connection.Me;
        var now = time.GetUtcNow();
        return new MogChallenge(Guid.NewGuid(), me.UserId, me.DisplayName, directory.AvatarOf(me.UserId), me.UserId,
            "", now, now + Mog.Validity);
    }

    /// <summary>Lokale Anfrage von mir selbst, mit meinem Avatar-Rezept (sofern der Server es kennt).</summary>
    private BuddyRequest TestRequest(string typeId)
    {
        var me = connection.Me;
        var avatar = directory.Buddies.FirstOrDefault(b => string.Equals(b.UserId, me.UserId, StringComparison.OrdinalIgnoreCase))?.Avatar;
        var now = time.GetUtcNow();
        var minutes = types.Find(typeId)?.ValidityMinutes ?? 5;
        return new BuddyRequest(Guid.NewGuid(), typeId, me.UserId, me.DisplayName, avatar, now, now.AddMinutes(minutes));
    }
}
#endif
