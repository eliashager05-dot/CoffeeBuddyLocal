using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Mogg-Battle auf Client-Seite: offene Herausforderungen an mich (bis sie beantwortet oder abgelaufen sind),
/// eigene Herausforderungen verschicken und Ergebnisse weiterreichen. Threadsicher; Ereignisse kommen auf beliebigen Threads.
/// </summary>
public sealed class MogBattles
{
    private readonly IBuddyConnection _connection;
    private readonly BuddyDirectory _directory;
    private readonly ITrayNotifier _notifier;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, MogChallenge> _open = new();

    public MogBattles(IBuddyConnection connection, BuddyDirectory directory, ITrayNotifier notifier, TimeProvider time)
    {
        _connection = connection;
        _directory = directory;
        _notifier = notifier;
        _time = time;
        connection.MogChallengeReceived += OnChallenge;
        connection.MogResultReceived += r => Decided?.Invoke(r);
    }

    /// <summary>Neue Herausforderung an mich.</summary>
    public event Action<MogChallenge>? ChallengeReceived;

    /// <summary>Ein Battle ist entschieden: Ergebnis einer eigenen Herausforderung oder einer, die ich beantwortet habe.</summary>
    public event Action<MogResult>? Decided;

    /// <summary>Offene Herausforderungen haben sich geändert.</summary>
    public event Action? Changed;

    public string Me => _connection.Me.UserId;

    /// <summary>Offene, noch gültige Herausforderungen an mich, älteste zuerst.</summary>
    public IReadOnlyList<MogChallenge> Open
    {
        get
        {
            var now = _time.GetUtcNow();
            lock (_lock) return _open.Values.Where(c => c.ExpiresAt > now).OrderBy(c => c.At).ToList();
        }
    }

    /// <summary>Offene, noch gültige Herausforderung oder null.</summary>
    public MogChallenge? Find(Guid challengeId)
    {
        lock (_lock)
            return _open.TryGetValue(challengeId, out var c) && c.ExpiresAt > _time.GetUtcNow() ? c : null;
    }

    private void OnChallenge(MogChallenge challenge)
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
    /// <param name="photo">Foto statt Avatar (versandfertig, <see cref="IMogPhotoPicker"/>); null = der Avatar tritt an.</param>
    public async Task<MogChallenge> ChallengeAsync(string target, string text = "", byte[]? photo = null)
    {
        var body = text.Trim();
        if (string.IsNullOrWhiteSpace(target)) throw new InvalidOperationException("Wähle einen Buddy aus");
        if (body.Length > BuddyMessage.MaxTextLength) throw new InvalidOperationException($"Höchstens {BuddyMessage.MaxTextLength} Zeichen");
        var challenge = photo is null
            ? await _connection.ChallengeMogAsync(target, body)
            : await _connection.ChallengeMogWithImageAsync(target, body, photo);
        var (title, message) = MogTexts.Sent(_directory.NameOf(target));
        _notifier.Notify(title, message);
        return challenge;
    }

    /// <summary>Annehmen oder kneifen; angenommen kommt das Ergebnis zusätzlich über <see cref="Decided"/> (die Arena öffnet sich).</summary>
    /// <param name="photo">Nur beim Annehmen: Foto statt Avatar; null = der Avatar tritt an.</param>
    public async Task<MogResult> AnswerAsync(Guid challengeId, bool accept, byte[]? photo = null)
    {
        if (!accept && photo is not null) throw new ArgumentException("Ein Foto gibt es nur beim Annehmen", nameof(photo));
        // Gleich aus der Liste: auch wenn der Server sie nicht mehr kennt, ist sie vorbei.
        MogChallenge? taken;
        lock (_lock) _open.Remove(challengeId, out taken);
        if (taken is not null) Changed?.Invoke();
        MogResult result;
        try
        {
            result = photo is null
                ? await _connection.AnswerMogAsync(challengeId, accept)
                : await _connection.AnswerMogWithImageAsync(challengeId, photo);
        }
        catch (InvalidOperationException) when (photo is not null && taken is not null)
        {
            // Foto ging nicht (zu groß, Server zu alt): die Herausforderung ist noch offen, mit Avatar geht's weiter.
            bool back;
            lock (_lock) back = _open.TryAdd(challengeId, taken);
            if (back) Changed?.Invoke();
            throw;
        }
        if (result.End == MogEnd.Played) Decided?.Invoke(result);
        return result;
    }
}

/// <summary>Zeigt eingehende Herausforderungen; mit Overlay läuft der Avatar der anderen Person herein.</summary>
public interface IMogPresenter
{
    void PresentChallenge(MogChallenge challenge);
}

/// <summary>Ohne Overlay: Tray-Benachrichtigung, geantwortet wird im Tray-Menü.</summary>
public sealed class TrayMogPresenter(ITrayNotifier notifier) : IMogPresenter
{
    public void PresentChallenge(MogChallenge challenge) =>
        notifier.Notify(MogTexts.Name, MogTexts.Challenge(challenge) + " Antworte im Tray-Menü unter „Herausforderungen“.");
}

/// <summary>Zeigt ein gespieltes Battle (die Arena mit beiden Avataren).</summary>
public interface IMogArena
{
    void Show(MogResult result);
}

/// <summary>
/// Reicht Herausforderungen an den <see cref="IMogPresenter"/> weiter; gespielte Battles öffnen die Arena,
/// gekniffene oder abgelaufene werden als Benachrichtigung gemeldet.
/// </summary>
public sealed class MogNotifications
{
    public MogNotifications(MogBattles battles, IMogPresenter presenter, IMogArena arena, ITrayNotifier notifier)
    {
        battles.ChallengeReceived += presenter.PresentChallenge;
        battles.Decided += result =>
        {
            if (result.End == MogEnd.Played) arena.Show(result);
            else notifier.Notify(MogTexts.ResultTitle(result, battles.Me), MogTexts.Result(result, battles.Me));
        };
    }
}
