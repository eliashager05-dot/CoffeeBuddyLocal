using System.Windows;

namespace CoffeeBuddy.Client.Tray;

/// <summary>
/// Liefert Einträge für das Tray-Menü. Das Menü wird bei jedem Öffnen neu aus allen Contributors
/// (aufsteigend nach <see cref="Order"/>) zusammengesetzt. Contributors mit derselben Hunderterstelle bilden
/// einen Abschnitt; zwischen Abschnitten steht eine Trennlinie. Der Abschnitt <see cref="TrayMenuOrder.Settings"/>
/// landet gesammelt im Untermenü „Einstellungen“. Jedes Feature registriert seinen eigenen Contributor per DI.
/// </summary>
public interface ITrayMenuContributor
{
    int Order { get; }

    /// <summary>Wird auf dem UI-Thread aufgerufen; liefert MenuItems oder Separators.</summary>
    IEnumerable<FrameworkElement> CreateItems();
}

/// <summary>Übliche Positionen; die Hunderterstelle bestimmt den Abschnitt.</summary>
public static class TrayMenuOrder
{
    public const int Status = 50;
    public const int Buddies = 100;
    public const int SendToAll = 150;
    public const int OpenRequests = 200;
    public const int OpenChallenges = 210;
    public const int ResponsePanel = 250;

    /// <summary>Abschnitt 500–599: alles im Untermenü „Einstellungen“.</summary>
    public const int Settings = 500;
    public const int EditAvatar = 510;
    public const int Rooms = 520;
    public const int Sound = 530;
    public const int Updates = 590;

    public const int Debug = 900;
    public const int UpdateReady = 1000;
    public const int Exit = 1050;

    public static int Section(int order) => order / 100;
    public static bool IsSetting(int order) => Section(order) == Section(Settings);
}
