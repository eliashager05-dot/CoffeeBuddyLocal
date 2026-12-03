using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Messages;

/// <summary>Zeigt eine eingehende Nachricht; mit Overlay erscheint der Avatar des Absenders und spielt die Emotion.</summary>
public interface IMessagePresenter
{
    void PresentMessage(BuddyMessage message);
}

/// <summary>Ohne Overlay: Tray-Benachrichtigung.</summary>
public sealed class TrayMessagePresenter(ITrayNotifier notifier) : IMessagePresenter
{
    public void PresentMessage(BuddyMessage message) => notifier.Notify("Coffee Buddy", MessageTexts.Bubble(message) + (message.Image is not null ? " [Bild]" : message.GifId is null ? "" : " [GIF]"));
}

/// <summary>Reicht eingehende Nachrichten an den <see cref="IMessagePresenter"/> weiter; stummgeschaltete filtert schon der Server.</summary>
public sealed class MessageNotifications
{
    public MessageNotifications(IBuddyConnection connection, IMessagePresenter presenter) =>
        connection.MessageReceived += presenter.PresentMessage;
}
