using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Messages;

/// <summary>Öffnet den Nachrichten-Dialog; höchstens einer, ist er offen, werden Person und Emotion nur übernommen. UI-Thread.</summary>
public sealed class MessageComposer(IBuddyConnection connection, BuddyDirectory directory, MessageSender sender)
{
    private MessageComposeWindow? _window;

    public void Compose(string[] preselected, Emotion emotion) => Open(preselected, emotion, replyTo: null);

    /// <summary>Auf eine Nachricht antworten: Absender vorausgewählt, dessen Emotion vorbelegt, Nachricht als Zitat oben.</summary>
    /// <param name="quote">Sprechblase der Nachricht, auf die geantwortet wird; null = ohne Zitat.</param>
    public void Reply(string fromUserId, Emotion emotion, string? quote) =>
        Open([fromUserId], MessageTexts.ReplyEmotion(emotion), quote);

    private void Open(string[] preselected, Emotion emotion, string? replyTo)
    {
        if (_window is { } open)
        {
            open.Preset(preselected, emotion);
            if (replyTo != null) open.SetReplyTo(replyTo);
            open.Activate();
            return;
        }
        _window = new MessageComposeWindow(sender, Recipients(preselected), preselected, emotion, connection.SearchGifsAsync);
        if (replyTo != null) _window.SetReplyTo(replyTo);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }

    /// <summary>Alle anderen, die online sind, plus Vorausgewählte, damit eine Antwort auch an gerade Beschäftigte oder Abwesende geht (der Server meldet bei „Nicht stören“ und abwesend „nicht erreichbar“).</summary>
    internal IReadOnlyList<BuddyInfo> Recipients(IReadOnlyCollection<string> preselected) =>
        directory.Buddies
            .Where(b => !string.Equals(b.UserId, connection.Me.UserId, StringComparison.OrdinalIgnoreCase))
            .Where(b => b.Online || preselected.Contains(b.UserId, StringComparer.OrdinalIgnoreCase))
            .OrderBy(b => b.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
