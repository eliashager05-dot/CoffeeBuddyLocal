using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Server;

/// <summary>Einstellungen aus der Section <c>CoffeeBuddy</c>.</summary>
public class CoffeeBuddyOptions
{
    public const string Section = "CoffeeBuddy";

    /// <summary>
    /// Optional, aus der Zeit vor den Räumen: ist er gesetzt, gibt es einen festen Raum (<see cref="TeamName"/>),
    /// dessen Code dieser Schlüssel ist. Bestehende Clients mit diesem Schlüssel funktionieren so weiter.
    /// </summary>
    public string TeamKey { get; set; } = "";

    /// <summary>Name des Raums zum <see cref="TeamKey"/>.</summary>
    public string TeamName { get; set; } = "Team";

    /// <summary>
    /// Offener Bereich ohne Code (<see cref="RoomRoutes.LobbyName"/>): wer nur die Server-Adresse kennt, sieht dort alle anderen.
    /// Ist ein <see cref="TeamKey"/> gesetzt, ist dessen Raum der offene Bereich (alte und neue Clients landen zusammen).
    /// false = hinein kommt man nur mit einem Raum-Code.
    /// </summary>
    public bool OpenLobby { get; set; } = true;

    /// <summary>
    /// Optional: nur wer diesen Schlüssel kennt, darf neue Räume anlegen (Header <see cref="RoomRoutes.CreateKeyHeader"/>).
    /// Leer = jeder, der den Server erreicht, darf Räume erstellen.
    /// </summary>
    public string CreateRoomKey { get; set; } = "";

    /// <summary>Höchstens so viele neue Räume pro Minute (über alle Clients).</summary>
    public int RoomsPerMinute { get; set; } = 10;

    /// <summary>Konfigurierte Anfragetypen; leer = <see cref="RequestType.Defaults"/>
    /// (kein Vorbelegen, weil der Binder Listen ergänzt statt ersetzt).</summary>
    public List<RequestType> RequestTypes { get; set; } = [];

    public IReadOnlyList<RequestType> EffectiveRequestTypes =>
        RequestTypes.Count > 0 ? RequestTypes : RequestType.Defaults;

    public int CooldownMinutes { get; set; } = 5;

    /// <summary>
    /// Geheimnis, mit dem Freischalt-Codes für Premium-Optionen (<see cref="AvatarShop"/>) signiert werden
    /// (<c>dotnet CoffeeBuddy.Server.dll unlock-codes &lt;option&gt; &lt;anzahl&gt;</c>). Leer = Freischalten ist aus.
    /// Wer es ändert, macht alle noch nicht eingelösten Codes ungültig.
    /// </summary>
    public string UnlockSecret { get; set; } = "";

    /// <summary>
    /// API-Key von developers.giphy.com für die GIF-Suche im Nachrichten-Dialog. Bleibt auf dem Server, die Clients
    /// suchen über den Hub. Leer = GIFs sind aus.
    /// </summary>
    public string GiphyApiKey { get; set; } = "";

    /// <summary>
    /// Nur beim eingebauten Server eines Clients (lokales Netzwerk, Team-Code): Name dessen, dessen PC Gastgeber ist
    /// (<see cref="IBuddyHub.GetServerInfo"/>). Leer bei einem eigenen Server.
    /// </summary>
    public string HostName { get; set; } = "";
}
