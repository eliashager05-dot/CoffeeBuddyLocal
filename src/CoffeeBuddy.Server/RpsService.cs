using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Schere, Stein, Papier zwischen zwei Buddies. Der Herausforderer wählt seine Hand gleich beim Herausfordern; der Server
/// hebt sie auf, bis der andere gewählt hat, so dass keiner schummeln kann. Zugestellt wird wie bei Nachrichten nur an
/// Freie; Stummgeschaltete bekommen nichts (die Herausforderung läuft dann einfach ab). Alles nur im Speicher.
/// </summary>
public sealed class RpsService(
    PresenceRegistry registry,
    IMuteStore mutes,
    IRequestNotifier notifier,
    TimeProvider time,
    ILogger<RpsService> logger) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Open> _open = new();

    private sealed record Open(RpsChallenge Challenge, RpsHand Hand, ITimer Timer);

    /// <summary>Herausforderung ist noch offen (Tests).</summary>
    public bool IsOpen(Guid challengeId)
    {
        lock (_lock) return _open.ContainsKey(challengeId);
    }

    public async Task<RpsChallenge> Challenge(string from, string? target, RpsHand hand, string? text)
    {
        if (!Enum.IsDefined(hand))
            throw new HubException("Unbekannte Hand");
        var body = (text ?? "").Trim();
        if (body.Length > BuddyMessage.MaxTextLength)
            throw new HubException($"Die Nachricht ist zu lang (höchstens {BuddyMessage.MaxTextLength} Zeichen)");
        if (string.IsNullOrWhiteSpace(target) || string.Equals(target, from, StringComparison.OrdinalIgnoreCase))
            throw new HubException("Wähle einen Buddy aus");

        var sender = registry.Find(from) ?? throw new HubException("Nicht angemeldet");
        var now = time.GetUtcNow();
        var buddy = registry.Find(target);
        if (buddy is not { Online: true } || RequestService.Effective(buddy.Presence, now) != PresenceKind.Free)
            throw new HubException($"{buddy?.DisplayName ?? target} ist gerade nicht erreichbar");

        var challenge = new RpsChallenge(Guid.NewGuid(), sender.UserId, sender.DisplayName, sender.Avatar, buddy.UserId, body,
            now, now + Rps.Validity);
        lock (_lock)
        {
            if (_open.Values.Count(o => SameUser(o.Challenge.FromUserId, sender.UserId)) >= Rps.MaxOpenPerChallenger)
                throw new HubException("Du hast schon zu viele offene Herausforderungen");
            var timer = time.CreateTimer(_ => _ = ExpireAsync(challenge.Id), null, Rps.Validity, Timeout.InfiniteTimeSpan);
            _open[challenge.Id] = new Open(challenge, hand, timer);
        }

        if (!mutes.IsMuted(buddy.UserId, sender.UserId))
        {
            try
            {
                await notifier.User(buddy.UserId).ReceiveRpsChallenge(challenge);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Herausforderung an {UserId} fehlgeschlagen", buddy.UserId);
                Take(challenge.Id);
                throw new HubException($"{buddy.DisplayName} ist gerade nicht erreichbar");
            }
        }
        logger.LogInformation("{From} fordert {To} zu Schere, Stein, Papier heraus", sender.UserId, buddy.UserId);
        return challenge;
    }

    /// <param name="hand">null = ablehnen.</param>
    public async Task<RpsResult> Answer(string from, Guid challengeId, RpsHand? hand)
    {
        if (hand is { } h && !Enum.IsDefined(h))
            throw new HubException("Unbekannte Hand");
        Open? open;
        lock (_lock)
        {
            open = _open.GetValueOrDefault(challengeId);
            if (open is null || !SameUser(open.Challenge.ToUserId, from))
                throw new HubException("Diese Herausforderung ist schon vorbei");
            _open.Remove(challengeId);
        }
        open.Timer.Dispose();

        var result = ResultOf(open, hand is null ? RpsEnd.Declined : RpsEnd.Played, hand);
        await TellChallengerAsync(result);
        logger.LogInformation("Schere, Stein, Papier {From} gegen {To}: {End}, Gewinner {Winner}",
            result.ChallengerId, result.OpponentId, result.End, result.WinnerId ?? "-");
        return result;
    }

    private async Task ExpireAsync(Guid challengeId)
    {
        if (Take(challengeId) is not { } open) return;
        await TellChallengerAsync(ResultOf(open, RpsEnd.Expired, null));
    }

    private Open? Take(Guid challengeId)
    {
        Open? open;
        lock (_lock)
        {
            if (!_open.Remove(challengeId, out open)) return null;
        }
        open.Timer.Dispose();
        return open;
    }

    private RpsResult ResultOf(Open open, RpsEnd end, RpsHand? opponentHand)
    {
        var c = open.Challenge;
        var opponent = registry.Find(c.ToUserId);
        var challenger = registry.Find(c.FromUserId);
        return new RpsResult(c.Id, end,
            c.FromUserId, challenger?.DisplayName ?? c.FromDisplayName, challenger?.Avatar ?? c.FromAvatar, open.Hand,
            c.ToUserId, opponent?.DisplayName ?? c.ToUserId, opponent?.Avatar, opponentHand);
    }

    private async Task TellChallengerAsync(RpsResult result)
    {
        try
        {
            await notifier.User(result.ChallengerId).ReceiveRpsResult(result);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Ergebnis an {UserId} fehlgeschlagen", result.ChallengerId);
        }
    }

    private static bool SameUser(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public void Dispose()
    {
        lock (_lock)
        {
            foreach (var open in _open.Values) open.Timer.Dispose();
            _open.Clear();
        }
    }
}
