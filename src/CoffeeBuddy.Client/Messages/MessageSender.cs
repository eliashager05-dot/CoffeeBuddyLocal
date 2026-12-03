using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Messages;

/// <summary>Verschickt eine Nachricht und meldet dem Absender, wen sie erreicht hat.</summary>
public sealed class MessageSender(IBuddyConnection connection, BuddyDirectory directory, ITrayNotifier notifier)
{
    public async Task<MessageResult> SendAsync(IReadOnlyCollection<string> targets, Emotion emotion, string text, string? gifId = null,
        byte[]? image = null)
    {
        var body = text.Trim();
        if (targets.Count == 0) throw new InvalidOperationException("Wähle mindestens einen Buddy aus");
        if (gifId is not null && !Gifs.IsValidId(gifId)) throw new InvalidOperationException("Ungültiges GIF");
        if (image is not null && gifId is not null) throw new InvalidOperationException("Entweder GIF oder Bild");
        if (image is not null && !Images.IsValid(image))
            throw new InvalidOperationException(image.Length > Images.MaxBytes
                ? $"Das Bild ist zu groß (höchstens {Images.MaxBytes / 1024} KB)"
                : "Ungültiges Bild (nur PNG, JPEG oder GIF)");
        if (body.Length > BuddyMessage.MaxTextLength)
            throw new InvalidOperationException($"Höchstens {BuddyMessage.MaxTextLength} Zeichen");

        var result = await connection.SendMessageAsync(targets.ToArray(), emotion, body, gifId, image);
        var missed = new HashSet<string>(result.NotReached, StringComparer.OrdinalIgnoreCase);
        var reached = targets.Where(t => !missed.Contains(t)).Select(directory.NameOf).ToList();
        var (title, message) = MessageTexts.Sent(reached, result.NotReached.Select(directory.NameOf).ToList());
        notifier.Notify(title, message);
        return result;
    }
}
