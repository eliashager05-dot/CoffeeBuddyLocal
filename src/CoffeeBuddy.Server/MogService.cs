using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Mogg-Battle zwischen zwei Buddies: der Herausgeforderte nimmt an oder kneift. Nimmt er an, vermisst der Server beide
/// Avatare (<see cref="Mog.Measure"/>), damit beide dasselbe Ergebnis sehen. Wer mit Foto antritt (<see cref="Images"/>),
/// wird ohne Avatar-Boni vermessen; Fotos gehen nur mit gespielten Battles zurück. Zugestellt wird wie bei Nachrichten nur an
/// Freie; Stummgeschaltete bekommen nichts (die Herausforderung läuft dann einfach ab). Alles nur im Speicher.
/// </summary>
public sealed class MogService(
    PresenceRegistry registry,
    IMuteStore mutes,
    IRequestNotifier notifier,
    TimeProvider time,
    ILogger<MogService> logger,
    Random? random = null) : IDisposable
{
    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, Open> _open = new();
    private readonly Random _random = random ?? Random.Shared;

    private sealed record Open(MogChallenge Challenge, ITimer Timer);

    /// <summary>Herausforderung ist noch offen (Tests).</summary>
    public bool IsOpen(Guid challengeId)
    {
        lock (_lock) return _open.ContainsKey(challengeId);
    }

    /// <param name="image">Foto statt Avatar; null = der Avatar tritt an.</param>
    public async Task<MogChallenge> Challenge(string from, string? target, string? text, byte[]? image = null)
    {
        CheckImage(image);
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

        var challenge = new MogChallenge(Guid.NewGuid(), sender.UserId, sender.DisplayName, sender.Avatar, buddy.UserId, body,
            now, now + Mog.Validity) { FromImage = image };
        lock (_lock)
        {
            if (_open.Values.Count(o => SameUser(o.Challenge.FromUserId, sender.UserId)) >= Mog.MaxOpenPerChallenger)
                throw new HubException("Du hast schon zu viele offene Herausforderungen");
            var timer = time.CreateTimer(_ => _ = ExpireAsync(challenge.Id), null, Mog.Validity, Timeout.InfiniteTimeSpan);
            _open[challenge.Id] = new Open(challenge, timer);
        }

        if (!mutes.IsMuted(buddy.UserId, sender.UserId))
        {
            try
            {
                await notifier.User(buddy.UserId).ReceiveMogChallenge(challenge);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Mogg-Herausforderung an {UserId} fehlgeschlagen", buddy.UserId);
                Take(challenge.Id);
                throw new HubException($"{buddy.DisplayName} ist gerade nicht erreichbar");
            }
        }
        logger.LogInformation("{From} fordert {To} zum Mogg-Battle heraus{Photo}", sender.UserId, buddy.UserId,
            image is null ? "" : " (mit Foto)");
        return challenge;
    }

    /// <param name="image">Nur beim Annehmen: Foto statt Avatar; null = der Avatar tritt an.</param>
    public async Task<MogResult> Answer(string from, Guid challengeId, bool accept, byte[]? image = null)
    {
        if (!accept && image is not null) throw new HubException("Ein Foto gibt es nur beim Annehmen");
        CheckImage(image);
        Open? open;
        lock (_lock)
        {
            open = _open.GetValueOrDefault(challengeId);
            if (open is null || !SameUser(open.Challenge.ToUserId, from))
                throw new HubException("Diese Herausforderung ist schon vorbei");
            _open.Remove(challengeId);
        }
        open.Timer.Dispose();

        var result = ResultOf(open, accept ? MogEnd.Played : MogEnd.Declined, image);
        await TellChallengerAsync(result);
        logger.LogInformation("Mogg-Battle {From} gegen {To}: {End}, es moggt {Winner}",
            result.ChallengerId, result.OpponentId, result.End, result.WinnerId ?? "-");
        return result;
    }

    private async Task ExpireAsync(Guid challengeId)
    {
        if (Take(challengeId) is not { } open) return;
        await TellChallengerAsync(ResultOf(open, MogEnd.Expired));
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

    private static void CheckImage(byte[]? image)
    {
        if (image is null) return;
        if (image.Length > Images.MaxBytes)
            throw new HubException($"Das Foto ist zu groß (höchstens {Images.MaxBytes / 1024} KB)");
        if (!Images.IsValid(image))
            throw new HubException("Ungültiges Foto (nur PNG, JPEG oder GIF)");
    }

    private MogResult ResultOf(Open open, MogEnd end, byte[]? opponentImage = null)
    {
        var c = open.Challenge;
        var opponent = registry.Find(c.ToUserId);
        var challenger = registry.Find(c.FromUserId);
        var challengerAvatar = challenger?.Avatar ?? c.FromAvatar;
        var opponentAvatar = opponent?.Avatar;
        MogScore? challengerScore = null, opponentScore = null;
        if (end == MogEnd.Played)
        {
            lock (_lock)   // Random ist nicht threadsicher
            {
                challengerScore = Mog.Measure(c.FromImage is null ? challengerAvatar : null, _random);
                opponentScore = Mog.Measure(opponentImage is null ? opponentAvatar : null, _random);
            }
        }
        var played = end == MogEnd.Played;
        return new MogResult(c.Id, end,
            c.FromUserId, challenger?.DisplayName ?? c.FromDisplayName, challengerAvatar, challengerScore,
            c.ToUserId, opponent?.DisplayName ?? c.ToUserId, opponentAvatar, opponentScore)
        {
            ChallengerImage = played ? c.FromImage : null,
            OpponentImage = played ? opponentImage : null,
        };
    }

    private async Task TellChallengerAsync(MogResult result)
    {
        try
        {
            await notifier.User(result.ChallengerId).ReceiveMogResult(result);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Mogg-Ergebnis an {UserId} fehlgeschlagen", result.ChallengerId);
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
