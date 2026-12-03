using System.Text.Json;
using System.Text.Json.Serialization;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client;

/// <summary>Ein Raum, in dem man schon war: Server, Code und Name. <see cref="Active"/>: man ist gerade drin (mehrere gleichzeitig möglich).</summary>
public sealed record SavedRoom(string ServerUrl, string Code, string Name)
{
    /// <summary>Verbunden und für Buddies sichtbar; sonst nur gemerkt.</summary>
    public bool Active { get; init; }

    /// <summary>Der offene Bereich des Servers (ohne Code): dort sind alle, die keinen eigenen Raum gewählt haben.</summary>
    [JsonIgnore]
    public bool IsLobby => string.IsNullOrWhiteSpace(Code);

    public static SavedRoom Lobby(string serverUrl) => new(serverUrl, "", RoomRoutes.LobbyName);

    public bool SameAs(SavedRoom other) => SameAs(other.ServerUrl, other.Code);

    public bool SameAs(string serverUrl, string code) =>
        string.Equals(AppSettings.NormalizeUrl(ServerUrl), AppSettings.NormalizeUrl(serverUrl), StringComparison.OrdinalIgnoreCase)
        && string.Equals(AppSettings.NormalizeCode(Code), AppSettings.NormalizeCode(code), StringComparison.Ordinal);
}

/// <summary>Einstellungen pro Nutzer in <c>&lt;data&gt;/settings.json</c>.</summary>
/// <remarks>
/// Der Server ist nicht im Build enthalten: wer die App installiert, gibt beim ersten Start nur die Server-Adresse an
/// und landet im offenen Bereich „Alle“. Eigene Räume (mit Code) kommen später über das Fenster „Räume“ dazu;
/// man kann in mehreren Räumen gleichzeitig sein (<see cref="ActiveRooms"/>).
/// </remarks>
public sealed class AppSettings
{
    public const string FileName = "settings.json";

    /// <summary>Server, zu dem der offene Bereich „Alle“ gehört.</summary>
    public string ServerUrl { get; set; } = DefaultServerUrl;
    /// <summary>Zuletzt benutzter echter Server (nicht das lokale Netzwerk), um beim Zurückwechseln die Adresse vorzuschlagen.</summary>
    public string LastServerUrl { get; set; } = "";
    /// <summary>Im offenen Bereich „Alle“ von <see cref="ServerUrl"/>. null nur beim Lesen alter Dateien.</summary>
    public bool? LobbyActive { get; set; }
    /// <summary>
    /// Eigener Giphy-Schlüssel für die GIF-Suche, wenn dieser PC Gastgeber ist (lokales Netzwerk, Team-Code).
    /// Leer = der im Build hinterlegte (<see cref="Lan.GiphyKey"/>).
    /// </summary>
    public string GiphyApiKey { get; set; } = "";
    /// <summary>Lokales Netzwerk: dieser PC ist immer Gastgeber (siehe <see cref="Lan.LanNetwork"/>).</summary>
    public bool LanHost { get; set; }
    public string DisplayName { get; set; } = "";
    public bool SoundOn { get; set; } = true;

    /// <summary>Alle Räume mit Code, in denen man schon war (der offene Bereich steht nicht drin).</summary>
    public List<SavedRoom> Rooms { get; set; } = [];

    /// <summary>Stummgeschaltete Buddies (User-Ids); der Server speichert das je Raum ebenfalls, hier nur für die Menüanzeige.</summary>
    public List<string> MutedBuddies { get; set; } = [];

    /// <summary>Eigenes Avatar-Rezept (Kopie des Server-Stands, für Offline-Anzeige); null = noch keins gebaut.</summary>
    public AvatarRecipe? Avatar { get; set; }

    /// <summary>Nur zum Lesen alter Dateien: der Team-Schlüssel war der Code des einzigen Raums.</summary>
    [JsonPropertyName("teamKey"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyTeamKey { get; set; }

    /// <summary>Nur zum Lesen alter Dateien: Code des damals einzigen aktuellen Raums (leer = „Alle“).</summary>
    [JsonPropertyName("roomCode"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyRoomCode { get; set; }

    /// <summary>Nur zum Lesen alter Dateien: Name des damals aktuellen Raums.</summary>
    [JsonPropertyName("roomName"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyRoomName { get; set; }

#if DEBUG
    public const string DefaultServerUrl = "http://localhost:5080";
    public const string DefaultRoomCode = "dev-team-key";
#else
    public const string DefaultServerUrl = "";
    public const string DefaultRoomCode = "";
#endif

    /// <summary>Der Server ist bekannt; sonst fragt der Client beim Start danach.</summary>
    [JsonIgnore]
    public bool IsConfigured => ServerUrl.Length > 0;

    /// <summary>„Alle“ liegt im lokalen Netzwerk (ohne Server, siehe <see cref="Lan.LanNetwork"/>).</summary>
    [JsonIgnore]
    public bool IsLan => Lan.LocalNetwork.Is(ServerUrl);

    /// <summary>„Alle“ läuft über einen Team-Code (öffentlicher Vermittlungsserver, siehe <see cref="Lan.TeamNetwork"/>).</summary>
    [JsonIgnore]
    public bool IsTeam => Lan.TeamCode.Is(ServerUrl);

    /// <summary>„Alle“ liegt auf einem echten Server (nicht lokales Netzwerk, nicht Team-Code).</summary>
    [JsonIgnore]
    public bool IsServer => IsConfigured && !IsLan && !IsTeam;

    /// <summary>Echter Server, kein lokales Netzwerk und kein Team-Code.</summary>
    public static bool IsServerUrl(string url) => url.Length > 0 && !Lan.LocalNetwork.Is(url) && !Lan.TeamCode.Is(url);

    /// <summary>Server, den das Fenster „Räume“ vorschlägt: der aktuelle, sonst der zuletzt benutzte, sonst der eines Raums.</summary>
    [JsonIgnore]
    public string SuggestedServerUrl =>
        IsServer ? ServerUrl
        : LastServerUrl.Length > 0 ? LastServerUrl
        : Rooms.Select(r => r.ServerUrl).FirstOrDefault(IsServerUrl) ?? "";

    /// <summary>Der offene Bereich von <see cref="ServerUrl"/>, mit <see cref="SavedRoom.Active"/> aus <see cref="LobbyActive"/>.</summary>
    [JsonIgnore]
    public SavedRoom LobbyRoom => SavedRoom.Lobby(ServerUrl) with { Active = LobbyActive == true };

    /// <summary>Räume, mit denen der Client verbunden ist: „Alle“ (falls aktiv) und alle aktiven Räume mit Code.</summary>
    [JsonIgnore]
    public IReadOnlyList<SavedRoom> ActiveRooms =>
        (IsConfigured && LobbyActive == true ? [LobbyRoom] : Array.Empty<SavedRoom>())
        .Concat(Rooms.Where(r => r.Active))
        .ToList();

    /// <summary>Namen der aktiven Räume für Tooltip und Log, z. B. „Alle, Büro 3“.</summary>
    [JsonIgnore]
    public string ActiveRoomNames => ActiveRooms.Count == 0 ? "kein Raum" : string.Join(", ", ActiveRooms.Select(r => r.Name));

    public bool IsActive(SavedRoom room) =>
        room.IsLobby
            ? LobbyActive == true && room.SameAs(ServerUrl, "")
            : Rooms.Any(r => r.Active && r.SameAs(room));

    /// <summary>Erster Start: <paramref name="room"/> wird der einzige aktive Raum, sein Server der für „Alle“.</summary>
    public void UseRoom(SavedRoom room)
    {
        SetServer(room.ServerUrl);
        LobbyActive = room.IsLobby;
        for (var i = 0; i < Rooms.Count; i++) Rooms[i] = Rooms[i] with { Active = false };
        if (!room.IsLobby) Remember(room with { Active = true });
    }

    /// <summary>
    /// Wechselt die Verbindung für „Alle“: lokales Netzwerk (<see cref="Lan.LocalNetwork.ServerUrl"/>) oder ein Server.
    /// Man ist danach in „Alle“ der neuen Verbindung; Räume mit Code bleiben, wie sie sind (sie haben ihren eigenen Server).
    /// </summary>
    public void SwitchConnection(string serverUrl)
    {
        SetServer(serverUrl);
        LobbyActive = true;
    }

    private void SetServer(string serverUrl)
    {
        if (IsServer) LastServerUrl = ServerUrl; // der bisherige, falls es jetzt ins lokale Netzwerk / zum Team-Code geht
        ServerUrl = Lan.LocalNetwork.Is(serverUrl) ? Lan.LocalNetwork.ServerUrl
            : Lan.TeamCode.Is(serverUrl) ? Lan.TeamCode.Url(serverUrl)
            : NormalizeUrl(serverUrl);
        if (IsServer) LastServerUrl = ServerUrl;
    }

    /// <summary>Betritt bzw. verlässt einen Raum (er bleibt gemerkt). Ein unbekannter Raum wird dabei aufgenommen.</summary>
    public void SetActive(SavedRoom room, bool active)
    {
        if (room.IsLobby)
        {
            if (room.SameAs(ServerUrl, "")) LobbyActive = active;
            return;
        }
        var index = Rooms.FindIndex(r => r.SameAs(room));
        if (index >= 0) Rooms[index] = Rooms[index] with { Active = active };
        else Rooms.Add(room with { Active = active });
    }

    /// <summary>Nimmt den Raum auf bzw. aktualisiert seinen Namen (ob er aktiv ist, bleibt). Der offene Bereich braucht keinen Eintrag.</summary>
    public void Remember(SavedRoom room)
    {
        if (room.IsLobby) return;
        var index = Rooms.FindIndex(r => r.SameAs(room));
        if (index >= 0) Rooms[index] = room with { Active = Rooms[index].Active || room.Active };
        else Rooms.Add(room);
    }

    /// <summary>Vergisst den Raum (und verlässt ihn damit). Ist danach kein Raum mehr aktiv, geht es zurück nach „Alle“.</summary>
    public void Forget(SavedRoom room)
    {
        if (room.IsLobby) return;
        Rooms.RemoveAll(r => r.SameAs(room));
        if (IsConfigured && ActiveRooms.Count == 0) LobbyActive = true;
    }

    public static string NormalizeUrl(string url) => url.Trim().TrimEnd('/');

    /// <summary>Wie der Server vergleicht: ohne Leerzeichen und Bindestriche, Großbuchstaben.</summary>
    public static string NormalizeCode(string code) =>
        new(code.Where(c => !char.IsWhiteSpace(c) && c != '-').Select(char.ToUpperInvariant).ToArray());

    public static string PathFor(string dataDir) => Path.Combine(dataDir, FileName);

    /// <summary>Liest die Datei; fehlt sie oder ist sie kaputt, gelten Standardwerte. DisplayName fällt auf <paramref name="defaultDisplayName"/> zurück.</summary>
    public static AppSettings Load(string dataDir, string defaultDisplayName)
    {
        AppSettings? settings = null;
        var path = PathFor(dataDir);
        if (File.Exists(path))
        {
            try { settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), CoffeeBuddyJson.Options); }
            catch (JsonException) { }
        }
        settings ??= new AppSettings { LegacyRoomCode = DefaultRoomCode };
        if (string.IsNullOrWhiteSpace(settings.DisplayName)) settings.DisplayName = defaultDisplayName;
        settings.ServerUrl = NormalizeUrl(settings.ServerUrl ?? "");
        settings.LastServerUrl = NormalizeUrl(settings.LastServerUrl ?? "");
        if (settings.LastServerUrl.Length == 0 && settings.IsServer) settings.LastServerUrl = settings.ServerUrl;
        settings.Rooms ??= [];
        settings.MutedBuddies ??= [];
        // Alte Dateien kennen nur einen Raum („teamKey“ bzw. „roomCode“) und kein „lobbyActive“: der wird der aktive.
        var legacyCode = settings.LegacyTeamKey is { Length: > 0 } key ? key : settings.LegacyRoomCode;
        if (settings.LobbyActive is null)
        {
            var inRoom = settings.IsConfigured && !string.IsNullOrWhiteSpace(legacyCode);
            settings.LobbyActive = !inRoom;
            if (inRoom)
            {
                var name = settings.LegacyRoomName is { Length: > 0 } n ? n
                    : settings.Rooms.FirstOrDefault(r => r.SameAs(settings.ServerUrl, legacyCode!))?.Name ?? "Raum";
                settings.SetActive(new SavedRoom(settings.ServerUrl, legacyCode!.Trim(), name), true);
            }
        }
        settings.LegacyTeamKey = null;
        settings.LegacyRoomCode = null;
        settings.LegacyRoomName = null;
        return settings;
    }

    public void Save(string dataDir)
    {
        Directory.CreateDirectory(dataDir);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions(CoffeeBuddyJson.Options) { WriteIndented = true });
        File.WriteAllText(PathFor(dataDir), json);
    }
}
