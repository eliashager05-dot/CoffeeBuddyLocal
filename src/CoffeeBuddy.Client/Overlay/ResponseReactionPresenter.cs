using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Overlay;

/// <summary>
/// Absender-Sicht (PLAN.md 2): Antwortet jemand auf eine eigene Anfrage, erscheint kurz dessen Avatar und reagiert
/// (Annehmen → happy, Ablehnen → sad, Später → wave). Die Erinnerung zum Später-Termin zeigt den Avatar der anderen
/// Person mit dem Gegenstand des Typs und einem „OK“. Beides läuft über die gemeinsame Overlay-Warteschlange.
/// </summary>
public sealed class ResponseReactionPresenter : IReminderPresenter, Messages.IMessagePresenter, Games.IRpsPresenter
{
    private readonly BuddyDirectory _directory;
    private readonly OutgoingRequestStore _outgoing;
    private readonly OverlayRequestPresenter _overlay;
    private readonly TimeProvider _time;
    private readonly IBuddyConnection _connection;
    private readonly Tray.ITrayNotifier? _notifier;
    private readonly Games.RpsComposer? _rps;

    public ResponseReactionPresenter(
        IBuddyConnection connection,
        BuddyDirectory directory,
        OutgoingRequestStore outgoing,
        OverlayRequestPresenter overlay,
        TimeProvider time,
        Tray.ITrayNotifier? notifier = null,
        Games.RpsComposer? rps = null)
    {
        _connection = connection;
        _notifier = notifier;
        _rps = rps;
        _directory = directory;
        _outgoing = outgoing;
        _overlay = overlay;
        _time = time;
        connection.ResponseReceived += OnResponse;
    }

    private void OnResponse(Guid requestId, BuddyResponse response)
    {
        var typeId = _outgoing.Find(requestId)?.TypeId ?? "none";
        var request = RequestOf(requestId, response.ResponderId, typeId, response.ResponderAvatar);
        _overlay.Enqueue(OverlayItem.ForReaction(request, response.Kind,
            RequestTexts.Reaction(request.FromDisplayName, response.Kind, response.LaterMinutes)));
    }

    public void PresentReminder(Guid requestId, string withId, string typeId, string text) =>
        _overlay.Enqueue(OverlayItem.ForReminder(RequestOf(requestId, withId, typeId), text));

    /// <summary>Nachricht: Avatar des Absenders (wie er ihn mitgeschickt hat) kommt ohne Gegenstand und spielt die Emotion.</summary>
    public void PresentMessage(BuddyMessage message)
    {
        var request = new BuddyRequest(message.Id, "none", message.FromUserId, message.FromDisplayName,
            message.FromAvatar ?? AvatarOf(message.FromUserId) ?? new AvatarRecipe { Name = message.FromDisplayName },
            message.At, message.At);
        _overlay.Enqueue(OverlayItem.ForMessage(request, Messages.MessageTexts.EffectiveEmotion(message), Messages.MessageTexts.Bubble(message),
            Gifs.IsValidId(message.GifId) ? message.GifId : null, Images.IsValid(message.Image) ? message.Image : null));
    }

    public void PresentChallenge(RpsChallenge challenge) => _overlay.PresentChallenge(challenge);

    /// <summary>
    /// Ergebnis eines Spiels (eigene Herausforderung oder im Tray-Menü beantwortet): die andere Person erscheint, freut
    /// sich oder ist traurig, mit „Revanche“. Abgelaufene Herausforderungen nur als Benachrichtigung.
    /// </summary>
    public void PresentResult(RpsResult result)
    {
        var me = _connection.Me.UserId;
        var text = Games.RpsTexts.Result(result, me);
        if (result.End == RpsEnd.Expired)
        {
            _notifier?.Notify(Games.RpsTexts.Name, text);
            return;
        }
        var other = Games.RpsTexts.Other(result, me);
        var request = RequestOf(result.ChallengeId, other.UserId, "none", other.Avatar);
        _overlay.Enqueue(OverlayItem.ForMessage(request, Games.RpsTexts.OtherEmotion(result, me), text) with
        {
            // Eigener Schlüssel: die Herausforderung selbst kann noch in der Warteschlange stehen.
            Key = Guid.NewGuid(),
            ReplyLabel = "Revanche",
            OnReply = _rps is { } rps ? () => rps.Challenge(other.UserId) : null,
        });
    }

    /// <summary>Anfrage aus Sicht der anderen Person: sie ist es, die im Overlay erscheint.</summary>
    /// <param name="avatar">Vom Server mitgeschickter Avatar; sonst aus der Buddy-Liste.</param>
    internal BuddyRequest RequestOf(Guid requestId, string userId, string typeId, AvatarRecipe? avatar = null)
    {
        var name = _directory.NameOf(userId);
        avatar ??= AvatarOf(userId) ?? new AvatarRecipe { Name = name };
        var now = _time.GetUtcNow();
        return new BuddyRequest(requestId, typeId, userId, name, avatar, now, now);
    }

    private AvatarRecipe? AvatarOf(string userId) =>
        _directory.Buddies.FirstOrDefault(b => string.Equals(b.UserId, userId, StringComparison.OrdinalIgnoreCase))?.Avatar;
}
