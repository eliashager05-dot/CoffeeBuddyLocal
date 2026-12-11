using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Nachrichten mit Emotion an bestimmte Buddies. Anders als Anfragen nichts Dringendes: zugestellt wird an Freie und
/// Beschäftigte (automatisch „im Meeting“ heißt oft nur Mikrofon an, z. B. im Discord-Sprachkanal, oder ein Spiel im
/// Vollbild); wer „Nicht stören“ oder abwesend ist, verpasst sie (kein Puffer, nichts gespeichert). Stummgeschaltete
/// bekommen nichts, der Absender sieht sie aber als erreicht.
/// </summary>
public class MessageService(
    PresenceRegistry registry,
    IMuteStore mutes,
    IRequestNotifier notifier,
    TimeProvider time,
    ILogger<MessageService> logger)
{
    public async Task<MessageResult> SendMessage(string from, string[]? targets, Emotion emotion, string? text, string? gifId = null,
        byte[]? image = null)
    {
        if (!Enum.IsDefined(emotion))
            throw new HubException("Unbekannte Emotion");
        if (gifId is not null && !Gifs.IsValidId(gifId))
            throw new HubException("Ungültiges GIF");
        if (image is not null)
        {
            if (image.Length > Images.MaxBytes)
                throw new HubException($"Das Bild ist zu groß (höchstens {Images.MaxBytes / 1024} KB)");
            if (!Images.IsValid(image))
                throw new HubException("Ungültiges Bild (nur PNG, JPEG oder GIF)");
            if (gifId is not null)
                throw new HubException("Entweder GIF oder Bild");
        }
        var body = (text ?? "").Trim();
        if (body.Length > BuddyMessage.MaxTextLength)
            throw new HubException($"Die Nachricht ist zu lang (höchstens {BuddyMessage.MaxTextLength} Zeichen)");
        var recipients = (targets ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t) && !string.Equals(t, from, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (recipients.Count == 0)
            throw new HubException("Wähle mindestens einen Buddy aus");

        var sender = registry.Find(from) ?? throw new HubException("Nicht angemeldet");
        var now = time.GetUtcNow();
        var message = new BuddyMessage(Guid.NewGuid(), sender.UserId, sender.DisplayName, sender.Avatar, emotion, body, now, gifId, image);
        var notReached = new List<string>();

        foreach (var id in recipients)
        {
            var buddy = registry.Find(id);
            if (buddy is not { Online: true } || !Accepts(RequestService.Effective(buddy.Presence, now)))
            {
                notReached.Add(buddy?.UserId ?? id);
                continue;
            }
            if (mutes.IsMuted(buddy.UserId, sender.UserId))
                continue;
            try
            {
                await notifier.User(buddy.UserId).ReceiveMessage(message);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Nachricht an {UserId} fehlgeschlagen", buddy.UserId);
                notReached.Add(buddy.UserId);
            }
        }

        logger.LogInformation("{From} schickt Nachricht ({Emotion}{Image}) an {Count} Buddies", sender.UserId, emotion,
            image is null ? "" : $", Bild {image.Length / 1024} KB", recipients.Count);
        return new MessageResult(notReached);
    }

    /// <summary>Nur „Nicht stören“ und abwesend halten Nachrichten fern.</summary>
    internal static bool Accepts(PresenceKind kind) => kind is PresenceKind.Free or PresenceKind.Busy;   // wie RequestService.Reachable
}
