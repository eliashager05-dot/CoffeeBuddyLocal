using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Schere, Stein, Papier auf Client-Seite: offene Herausforderungen an mich (bis sie beantwortet oder abgelaufen sind),
/// eigene Herausforderungen verschicken und Ergebnisse weiterreichen. Threadsicher; Ereignisse kommen auf beliebigen Threads.
/// </summary>
public sealed class RpsGames
{
    private readonly IBuddyConnection _connection;
    private readonly BuddyDirectory _directory;
    private readonly ITrayNotifier _notifier;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, RpsChallenge> _open = new();

    public RpsGames(IBuddyConnection connection, BuddyDirectory directory, ITrayNotifier notifier, TimeProvider time)
    {
        _connection = connection;
        _directory = directory;
        _notifier = notifier;
        _time = time;
        connection.RpsChallengeReceived += OnChallenge;
        connection.RpsResultReceived += r => Decided?.Invoke(r);
    }

    /// <summary>Neue Herausforderung an mich.</summary>
    public event Action<RpsChallenge>? ChallengeReceived;

    /// <summary>
    /// Ein Spiel ist entschieden: Ergebnis einer eigenen Herausforderung oder einer, die ich über
    /// <see cref="AnswerAsync"/> mit <c>announce</c> beantwortet habe.
    /// </summary>
    public event Action<RpsResult>? Decided;

    /// <summary>Offene Herausforderungen haben sich geändert.</summary>
    public event Action? Changed;

    public string Me => _connection.Me.UserId;

    /// <summary>Offene, noch gültige Herausforderungen an mich, älteste zuerst.</summary>
    public IReadOnlyList<RpsChallenge> Open
    {
        get
        {
            var now = _time.GetUtcNow();
            lock (_lock) return _open.Values.Where(c => c.ExpiresAt > now).OrderBy(c => c.At).ToList();
        }
    }

    /// <summary>Offene, noch gültige Herausforderung oder null.</summary>
    public RpsChallenge? Find(Guid challengeId)
    {
        lock (_lock)
            return _open.TryGetValue(challengeId, out var c) && c.ExpiresAt > _time.GetUtcNow() ? c : null;
    }

    private void OnChallenge(RpsChallenge challenge)
    {
        lock (_lock)
        {
            foreach (var old in _open.Values.Where(c => c.ExpiresAt <= _time.GetUtcNow()).Select(c => c.Id).ToList())
                _open.Remove(old);
            if (!_open.TryAdd(challenge.Id, challenge)) return;
        }
        Changed?.Invoke();
        ChallengeReceived?.Invoke(challenge);
    }

    /// <summary>Fordert heraus und meldet es dem Absender; Fehler (nicht erreichbar, alter Server) werden geworfen.</summary>
    public async Task<RpsChallenge> ChallengeAsync(string target, RpsHand hand, string text)
    {
        var body = text.Trim();
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("Wähle einen Buddy aus");
        if (body.Length > BuddyMessage.MaxTextLength) throw new InvalidOperationException($"Höchstens {BuddyMessage.MaxTextLength} Zeichen");
        var challenge = await _connection.ChallengeRpsAsync(target, hand, body);
        var (title, message) = RpsTexts.Sent(_directory.NameOf(target));
        _notifier.Notify(title, message);
        return challenge;
    }

    /// <summary>Herausforderung beantworten (Hand) oder ablehnen (null).</summary>
    /// <param name="announce">Ergebnis über <see cref="Decided"/> zeigen (Tray-Menü); das Overlay zeigt es selbst.</param>
    public async Task<RpsResult> AnswerAsync(Guid challengeId, RpsHand? hand, bool announce = true)
    {
        // Gleich aus der Liste: auch wenn der Server sie nicht mehr kennt, ist sie vorbei.
        bool removed;
        lock (_lock) removed = _open.Remove(challengeId);
        if (removed) Changed?.Invoke();
        var result = await _connection.AnswerRpsAsync(challengeId, hand);
        if (announce) Decided?.Invoke(result);
        return result;
    }
}

/// <summary>Zeigt Herausforderungen und Ergebnisse; mit Overlay erscheint der Avatar der anderen Person.</summary>
public interface IRpsPresenter
{
    void PresentChallenge(RpsChallenge challenge);
    void PresentResult(RpsResult result);
}

/// <summary>Ohne Overlay: Tray-Benachrichtigungen, geantwortet wird im Tray-Menü.</summary>
public sealed class TrayRpsPresenter(ITrayNotifier notifier, IBuddyConnection connection) : IRpsPresenter
{
    public void PresentChallenge(RpsChallenge challenge) =>
        notifier.Notify(RpsTexts.Name, RpsTexts.Challenge(challenge) + " Antworte im Tray-Menü unter „Herausforderungen“.");

    public void PresentResult(RpsResult result) =>
        notifier.Notify(RpsTexts.ResultTitle(result, connection.Me.UserId), RpsTexts.Result(result, connection.Me.UserId).Replace('\n', ' '));
}

/// <summary>Reicht Herausforderungen und Ergebnisse an den <see cref="IRpsPresenter"/> weiter.</summary>
public sealed class RpsNotifications
{
    public RpsNotifications(RpsGames games, IRpsPresenter presenter)
    {
        games.ChallengeReceived += presenter.PresentChallenge;
        games.Decided += presenter.PresentResult;
    }
}
