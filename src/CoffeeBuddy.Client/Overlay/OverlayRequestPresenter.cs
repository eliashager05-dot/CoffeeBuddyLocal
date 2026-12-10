using System.Windows;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client.Overlay;

/// <summary>
/// Zeigt eingehende Anfragen als Avatar-Overlay, eine nach der anderen. Zurückgezogene oder anderweitig beantwortete
/// Anfragen laufen ohne Reaktion hinaus bzw. werden übersprungen. Klappt das Overlay nicht, übernimmt die Tray-Benachrichtigung.
/// </summary>
public sealed class OverlayRequestPresenter : IIncomingRequestPresenter
{
    private readonly IncomingRequestStore _incoming;
    private readonly RequestTypeCatalog _types;
    private readonly UserActions _actions;
    private readonly TrayNotificationPresenter _fallback;
    private readonly TimeProvider _time;
    private readonly ILogger<OverlayRequestPresenter> _logger;
    private readonly OverlayQueue _queue;
    private readonly SoundService? _sound;
    private readonly Tray.ITrayNotifier _notifier;
    private readonly Messages.MessageComposer? _composer;
    private readonly Games.RpsGames? _games;
    private readonly Games.RpsComposer? _rps;
    /// <summary>Im Overlay beantwortete Herausforderungen, solange ihr Fenster offen ist (sie sind dann nicht mehr in <see cref="Games.RpsGames"/>).</summary>
    private readonly HashSet<Guid> _answering = [];
    private OverlayWindow? _window;

    public OverlayRequestPresenter(
        IBuddyConnection connection,
        IncomingRequestStore incoming,
        RequestTypeCatalog types,
        UserActions actions,
        TrayNotificationPresenter fallback,
        TimeProvider time,
        ILogger<OverlayRequestPresenter> logger,
        Tray.ITrayNotifier notifier,
        SoundService? sound = null,
        Messages.MessageComposer? composer = null,
        Games.RpsGames? games = null,
        Games.RpsComposer? rps = null)
    {
        _games = games;
        _rps = rps;
        _notifier = notifier;
        _composer = composer;
        _sound = sound;
        _incoming = incoming;
        _types = types;
        _actions = actions;
        _fallback = fallback;
        _time = time;
        _logger = logger;
        _queue = new OverlayQueue(item => OnUi(() => Show(item)), StillOpen);
        connection.RequestWithdrawn += id => OnUi(() => EndIfGone(id));
        incoming.Changed += () => OnUi(() => { if (_window?.Item is { IsLocal: false, Mode: OverlayMode.Request } item) EndIfGone(item.Request.Id); });
        if (games is not null) games.Changed += () => OnUi(EndAnsweredChallenges);
    }

    /// <summary>Herausforderung als Avatar-Overlay mit Hand-Buttons.</summary>
    public void PresentChallenge(RpsChallenge challenge) =>
        _queue.Enqueue(OverlayItem.ForChallenge(RequestOf(challenge), Games.RpsTexts.Challenge(challenge)));

    /// <summary>Debug: Herausforderung, die nur lokal existiert; die Hand des Herausforderers wird ausgelost.</summary>
    public void PresentChallengeLocal(RpsChallenge challenge) =>
        _queue.Enqueue(OverlayItem.ForChallenge(RequestOf(challenge), Games.RpsTexts.Challenge(challenge), isLocal: true));

    private static BuddyRequest RequestOf(RpsChallenge c) =>
        new(c.Id, "none", c.FromUserId, c.FromDisplayName, c.FromAvatar, c.At, c.ExpiresAt);

    /// <summary>Anderweitig (Tray-Menü) beantwortete oder abgelaufene Herausforderungen: wartend → streichen, gezeigt → hinaus.</summary>
    private void EndAnsweredChallenges()
    {
        if (_games is null) return;
        foreach (var item in _queue.Waiting.Where(i => i is { Mode: OverlayMode.Challenge, IsLocal: false }))
            if (_games.Find(item.Request.Id) is null) _queue.Remove(item.Key);
        if (_window?.Item is { Mode: OverlayMode.Challenge, IsLocal: false } shown
            && !_answering.Contains(shown.Request.Id) && _games.Find(shown.Request.Id) is null)
            _window.Withdraw();
    }

    public void Present(BuddyRequest request) => _queue.Enqueue(new OverlayItem(request));

    /// <summary>Reaktion oder Erinnerung in die gemeinsame Warteschlange; eingehende Anfragen ziehen vor.</summary>
    public void Enqueue(OverlayItem item) => _queue.Enqueue(item);

    /// <summary>Debug: Anfrage, die nur lokal existiert; Antworten gehen nicht an den Server.</summary>
    public void PresentLocal(BuddyRequest request, ResponseKind? demoResponse = null) =>
        _queue.Enqueue(new OverlayItem(request, IsLocal: true, demoResponse));

    private bool StillOpen(OverlayItem item) => item.IsLocal || item.Mode switch
    {
        OverlayMode.Request => _incoming.Find(item.Request.Id) is { } r && _time.GetUtcNow() < r.ExpiresAt,
        OverlayMode.Challenge => _games?.Find(item.Request.Id) is not null,
        _ => true,
    };

    /// <summary>Nicht mehr offen: wartend → streichen, gerade gezeigt → hinauslaufen.</summary>
    private void EndIfGone(Guid requestId)
    {
        if (_incoming.Find(requestId) is not null) return;
        if (_queue.Remove(requestId) && _window?.Item.Request.Id == requestId) _window.Withdraw();
    }

    private void Show(OverlayItem item)
    {
        // zwischen Warteschlange und UI-Thread erledigt
        if (!StillOpen(item))
        {
            _queue.CurrentDone();
            return;
        }
        try
        {
            var request = item.Request;
            var window = new OverlayWindow(item, request.FromAvatar?.Sanitize() ?? new AvatarRecipe(),
                item.Text ?? TrayNotificationPresenter.Text(request, _types), _time, _sound);
            window.Responded += (kind, minutes) => OnResponded(item, kind, minutes);
            window.HandChosen += hand => _ = OnHandChosenAsync(window, item, hand);
            window.ReplyRequested += () =>
            {
                if (item.OnReply is { } reply) reply();
                else if (item.Mode == OverlayMode.Challenge) _rps?.Challenge(item.Request.FromUserId);
                else _composer?.Reply(item.Request.FromUserId, item.Emotion ?? Emotion.Happy, item.Text);
            };
            window.Closed += (_, _) =>
            {
                _answering.Remove(item.Request.Id);
                _window = null;
                _queue.CurrentDone();
            };
            _window = window;
            window.Show();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Overlay konnte nicht angezeigt werden, zeige Benachrichtigung");
            _window = null;
            if (item.Mode != OverlayMode.Request) _notifier.Notify("Coffee Buddy", item.Text ?? "");
            else if (!item.IsLocal) _fallback.Present(item.Request);
            _queue.CurrentDone();
        }
    }

    /// <summary>Herausforderung im Overlay beantwortet: Ergebnis vom Server holen und in derselben Blase zeigen.</summary>
    private async Task OnHandChosenAsync(OverlayWindow window, OverlayItem item, RpsHand? hand)
    {
        var id = item.Request.Id;
        if (item.IsLocal)
        {
            if (hand is { } mine)
            {
                var (text, emotion) = LocalResult(item, mine);
                window.ShowResult(text, emotion);
            }
            return;
        }
        if (_games is null) return;
        _answering.Add(id);
        try
        {
            var result = await _games.AnswerAsync(id, hand, announce: false);
            if (hand is not null) window.ShowResult(Games.RpsTexts.Result(result, _games.Me), Games.RpsTexts.OtherEmotion(result, _games.Me));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Antwort auf Herausforderung fehlgeschlagen");
            window.Withdraw();
            _notifier.Notify("Antwort nicht verschickt", RequestTexts.Error(ex));
        }
    }

    /// <summary>Debug: der Herausforderer wählt zufällig.</summary>
    private static (string Text, Emotion Emotion) LocalResult(OverlayItem item, RpsHand mine)
    {
        var theirs = Games.RpsTexts.All[Random.Shared.Next(Games.RpsTexts.All.Count)];
        var r = item.Request;
        var result = new RpsResult(r.Id, RpsEnd.Played, r.FromUserId, r.FromDisplayName, r.FromAvatar, theirs,
            "me", "Ich", null, mine);
        return (Games.RpsTexts.Result(result, "me"), Games.RpsTexts.OtherEmotion(result, "me"));
    }

    private void OnResponded(OverlayItem item, ResponseKind kind, int? laterMinutes)
    {
        if (item.Mode == OverlayMode.Challenge) return; // läuft über HandChosen
        if (item.IsLocal)
        {
            _logger.LogInformation("Test-Anfrage beantwortet: {Kind} {Minutes}", kind, laterMinutes);
            return;
        }
        _ = _actions.RunAsync("Antwort fehlgeschlagen", () => _incoming.RespondAsync(item.Request.Id, kind, laterMinutes));
    }

    private static void OnUi(Action action) => Application.Current?.Dispatcher.BeginInvoke(action);
}
