namespace CoffeeBuddy.Shared;

// ---------- Saboteur in der Rösterei ----------
//
// Ein Spiel für 4–10 Leute am Kaffeeklatsch-Tisch: Alle laufen durch die Rösterei und erledigen Aufgaben. Unter ihnen
// sind ein oder zwei Saboteure, die Kollegen „koffeinfrei machen“ (sie schlafen ein) und durch Lüftungsschächte
// verschwinden. Wer einen Schlafenden findet oder die Glocke im Pausenraum läutet, ruft eine Krisensitzung ein:
// reden, abstimmen, jemanden nach Hause schicken. Das Team gewinnt, wenn alle Aufgaben erledigt oder alle Saboteure
// weg sind; die Saboteure, sobald sie nicht mehr in der Unterzahl sind.

/// <summary>Was gerade läuft: Herumlaufen, Krisensitzung, Ergebnis der Abstimmung, vorbei.</summary>
public enum SaboteurPhase { Roaming, Meeting, Result, Over }

public enum SaboteurTeam { Crew, Saboteurs }

/// <summary>Züge: laufen (Richtung), Aufgabe, koffeinfrei machen, melden, Glocke, Lüftung, abstimmen, Sitzungs-Chat.</summary>
public enum SaboteurAction { Move, Task, Sabotage, Report, Bell, VentIn, VentTo, VentOut, Vote, Chat }

/// <param name="Dx">Laufrichtung −1, 0, 1 (mit <see cref="Dy"/>; 0/0 = stehen bleiben).</param>
/// <param name="Target">Wen (koffeinfrei machen, abstimmen; bei der Abstimmung null = überspringen).</param>
/// <param name="Vent">Ziel-Schacht bei <see cref="SaboteurAction.VentTo"/>.</param>
/// <param name="Text">Chat-Nachricht in der Krisensitzung.</param>
public record SaboteurMove(SaboteurAction Action, int Dx = 0, int Dy = 0, string? Target = null, int Vent = -1, string? Text = null);

/// <summary>Jemand, den ich gerade sehe.</summary>
/// <param name="Color">Farbe (Index in <see cref="SaboteurRules.Colors"/>).</param>
/// <param name="Asleep">Eingeschlafen bzw. nach Hause geschickt: nur noch Geist (sehen nur andere Geister).</param>
/// <param name="Saboteur">Nur gesetzt, wenn ich es wissen darf (ich bin selbst Saboteur oder das Spiel ist vorbei).</param>
public record SaboteurPlayer(string UserId, double X, double Y, int Color, bool Asleep, bool Saboteur);

/// <summary>Ein schlafender Kollege auf dem Boden.</summary>
public record SaboteurBody(string UserId, double X, double Y, int Color);

public record SaboteurTask(int Station, bool Done);

public record SaboteurChat(string UserId, string Text);

/// <summary>Das Spiel aus Sicht eines Spielers.</summary>
/// <param name="Players">Wen ich sehe (mich selbst immer).</param>
/// <param name="Bodies">Schlafende, die ich sehe.</param>
/// <param name="Tasks">Meine Aufgaben (Saboteure: nur zur Tarnung, sie zählen nicht).</param>
/// <param name="TaskUntil">Eine Aufgabe läuft und ist dann fertig (stehen bleiben!).</param>
/// <param name="Progress">Erledigte Aufgaben des Teams, 0–1.</param>
/// <param name="SabotageReadyAt">Nur Saboteure: ab dann geht „koffeinfrei machen“ wieder.</param>
/// <param name="Vent">Ich stecke in diesem Lüftungsschacht.</param>
/// <param name="Asleep">Wer schläft (in Sitzungen alle; sonst nur, wen ich weiß).</param>
/// <param name="CalledBy">Wer die Sitzung einberufen hat.</param>
/// <param name="Found">Wen er gefunden hat (null: Glocke).</param>
/// <param name="Voted">Wer schon abgestimmt hat (in der Sitzung); im Ergebnis die Stimmen (Wähler → Ziel, "" = übersprungen).</param>
/// <param name="Ejected">Wen die letzte Abstimmung nach Hause geschickt hat (null: niemanden).</param>
/// <param name="EjectedWasSaboteur">Ob er Saboteur war.</param>
/// <param name="PhaseEndsAt">Ende der Sitzung bzw. der Ergebnis-Anzeige.</param>
/// <param name="Winner">Wer gewonnen hat, wenn vorbei.</param>
public record SaboteurView(
    SaboteurPhase Phase,
    bool IAmSaboteur,
    IReadOnlyList<SaboteurPlayer> Players,
    IReadOnlyList<SaboteurBody> Bodies,
    IReadOnlyList<SaboteurTask> Tasks,
    DateTimeOffset? TaskUntil,
    double Progress,
    DateTimeOffset? SabotageReadyAt,
    int? Vent,
    bool BellLeft,
    IReadOnlyList<string> Asleep,
    string? CalledBy,
    string? Found,
    IReadOnlyDictionary<string, string> Voted,
    string? MyVote,
    IReadOnlyList<SaboteurChat> Chat,
    string? Ejected,
    bool? EjectedWasSaboteur,
    DateTimeOffset? PhaseEndsAt,
    SaboteurTeam? Winner);

public record SaboteurRoom(string Name, int X, int Y, int W, int H, uint Color);

public record SaboteurStation(int Id, string Name, int X, int Y);

/// <param name="Group">Schächte derselben Gruppe sind verbunden.</param>
public record SaboteurVent(int Id, string Room, int X, int Y, int Group);

/// <summary>Einrichtung der Rösterei (nur fürs Auge, aber man läuft nicht hindurch – außer durch den Glockenständer).</summary>
public enum SaboteurPropKind { Plant, Sacks, Barrel, Crates, Table, Armchair, Shelf, Bell }

/// <param name="Solid">Blockiert die Kachel wie eine Wand.</param>
public record SaboteurProp(SaboteurPropKind Kind, int X, int Y, bool Solid = true);

/// <summary>Die Rösterei: Räume, Gänge, Aufgaben-Stationen, Lüftungsschächte und die Glocke im Pausenraum.</summary>
public static class SaboteurMap
{
    public const int Width = 46, Height = 30;

    public static readonly IReadOnlyList<SaboteurRoom> Rooms =
    [
        new("Röstraum", 2, 2, 12, 8, 0xC9A27A),
        new("Theke", 17, 2, 12, 6, 0xE3C9A0),
        new("Mühle", 32, 2, 12, 8, 0xB8B0A0),
        new("Lager", 2, 13, 12, 8, 0xA89070),
        new("Pausenraum", 17, 11, 12, 8, 0xD8B890),
        new("Labor", 34, 13, 10, 7, 0xA9C4B8),
        new("Lieferrampe", 16, 22, 14, 6, 0x9E9E8E),
        new("Büro", 33, 22, 11, 6, 0xC4B4C8),
    ];

    /// <summary>Gänge (x, y, w, h).</summary>
    public static readonly IReadOnlyList<(int X, int Y, int W, int H)> Halls =
    [
        (14, 4, 3, 2),   // Röstraum – Theke
        (29, 4, 3, 2),   // Theke – Mühle
        (22, 8, 2, 3),   // Theke – Pausenraum
        (7, 10, 2, 3),   // Röstraum – Lager
        (38, 10, 2, 3),  // Mühle – Labor
        (14, 15, 3, 2),  // Lager – Pausenraum
        (29, 15, 5, 2),  // Pausenraum – Labor
        (22, 19, 2, 3),  // Pausenraum – Lieferrampe
        (7, 21, 2, 4),   // Lager – runter
        (9, 23, 7, 2),   //   – Lieferrampe
        (30, 24, 3, 2),  // Lieferrampe – Büro
        (38, 20, 2, 2),  // Labor – Büro
    ];

    public static readonly IReadOnlyList<SaboteurStation> Stations =
    [
        new(0, "Bohnen rösten", 4, 3),
        new(1, "Röstgrad prüfen", 12, 8),
        new(2, "Milch aufschäumen", 19, 3),
        new(3, "Kasse zählen", 27, 6),
        new(4, "Mahlgrad einstellen", 34, 3),
        new(5, "Mühle entkalken", 42, 8),
        new(6, "Säcke stapeln", 3, 19),
        new(7, "Vorräte zählen", 12, 14),
        new(8, "Verkostung", 36, 18),
        new(9, "Wasserhärte messen", 42, 14),
        new(10, "Lieferung annehmen", 17, 26),
        new(11, "Altglas wegbringen", 28, 23),
        new(12, "Bestellung aufgeben", 34, 26),
        new(13, "Dienstplan schreiben", 42, 23),
    ];

    public static readonly IReadOnlyList<SaboteurVent> Vents =
    [
        new(0, "Röstraum", 3, 8, 0),
        new(1, "Lager", 12, 19, 0),
        new(2, "Mühle", 42, 3, 1),
        new(3, "Labor", 43, 19, 1),
        new(4, "Büro", 34, 23, 1),
        new(5, "Theke", 28, 7, 2),
        new(6, "Lieferrampe", 29, 27, 2),
    ];

    /// <summary>Die Glocke für die Krisensitzung (Mitte des Pausenraums).</summary>
    public static readonly (int X, int Y) Bell = (22, 14);

    /// <summary>Hier stehen alle zu Beginn und nach jeder Sitzung (um die Glocke herum).</summary>
    public static readonly (double X, double Y) Spawn = (23, 15);

    /// <summary>Möbel; Stationen sind ebenfalls fest (man arbeitet daneben stehend).</summary>
    public static readonly IReadOnlyList<SaboteurProp> Props =
    [
        new(SaboteurPropKind.Plant, 2, 2), new(SaboteurPropKind.Sacks, 9, 2), new(SaboteurPropKind.Barrel, 13, 2),
        new(SaboteurPropKind.Plant, 17, 2), new(SaboteurPropKind.Table, 24, 4), new(SaboteurPropKind.Plant, 17, 7),
        new(SaboteurPropKind.Plant, 37, 2), new(SaboteurPropKind.Sacks, 32, 9), new(SaboteurPropKind.Barrel, 43, 5),
        new(SaboteurPropKind.Shelf, 3, 13), new(SaboteurPropKind.Shelf, 4, 13), new(SaboteurPropKind.Sacks, 2, 17), new(SaboteurPropKind.Crates, 10, 20),
        new(SaboteurPropKind.Plant, 17, 11), new(SaboteurPropKind.Plant, 28, 11), new(SaboteurPropKind.Armchair, 18, 18),
        new(SaboteurPropKind.Armchair, 19, 18), new(SaboteurPropKind.Table, 26, 17), new(SaboteurPropKind.Bell, 22, 14, Solid: false),
        new(SaboteurPropKind.Plant, 34, 13), new(SaboteurPropKind.Shelf, 41, 13),
        new(SaboteurPropKind.Crates, 20, 27), new(SaboteurPropKind.Crates, 21, 27), new(SaboteurPropKind.Barrel, 26, 27),
        new(SaboteurPropKind.Shelf, 36, 22), new(SaboteurPropKind.Armchair, 40, 27), new(SaboteurPropKind.Plant, 43, 27),
    ];

    private static readonly (bool[,] Floor, bool[,] Solid) Grid = Build();

    private static (bool[,], bool[,]) Build()
    {
        var floor = new bool[Width, Height];
        foreach (var r in Rooms) Carve(floor, r.X, r.Y, r.W, r.H);
        foreach (var h in Halls) Carve(floor, h.X, h.Y, h.W, h.H);
        var solid = new bool[Width, Height];
        foreach (var s in Stations) solid[s.X, s.Y] = true;
        foreach (var p in Props.Where(p => p.Solid)) solid[p.X, p.Y] = true;
        return (floor, solid);
    }

    private static void Carve(bool[,] floor, int x, int y, int w, int h)
    {
        for (var i = x; i < x + w; i++)
            for (var j = y; j < y + h; j++)
                floor[i, j] = true;
    }

    /// <summary>Kann man hier stehen? (Boden, kein Möbelstück, keine Station)</summary>
    public static bool Walkable(int x, int y) => IsFloor(x, y) && !Grid.Solid[x, y];

    /// <summary>Gehört zu Raum oder Gang (auch unter Möbeln) – fürs Zeichnen.</summary>
    public static bool IsFloor(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && Grid.Floor[x, y];

    /// <summary>Der Raum an dieser Stelle oder null (Gang).</summary>
    public static SaboteurRoom? RoomAt(double x, double y) =>
        Rooms.FirstOrDefault(r => x >= r.X && x < r.X + r.W && y >= r.Y && y < r.Y + r.H);

    /// <summary>Mittelpunkt einer Kachel.</summary>
    public static (double X, double Y) Center(int x, int y) => (x + 0.5, y + 0.5);
}

public static class SaboteurRules
{
    public const int MinPlayers = 4, MaxPlayers = 10, TasksEach = 4;

    /// <summary>Kacheln je Sekunde.</summary>
    public const double Speed = 4.5;

    /// <summary>Halber Durchmesser einer Figur (für Wände).</summary>
    public const double Radius = 0.3;

    public const double UseRange = 1.3, SabotageRange = 1.6, ReportRange = 2.2, CrewVision = 7, SaboteurVision = 9;

    public static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan TaskTime = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan SabotageCooldown = TimeSpan.FromSeconds(25);
    public static readonly TimeSpan FirstCooldown = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MeetingTime = TimeSpan.FromSeconds(75);
    public static readonly TimeSpan ResultTime = TimeSpan.FromSeconds(6);

    public const int MaxChat = 40, MaxChatLength = 200;

    /// <summary>Ab 7 Leuten zwei Saboteure.</summary>
    public static int SaboteursFor(int players) => players >= 7 ? 2 : 1;

    /// <summary>Figurenfarben (RGB) – rot, blau, grün, pink, orange, gelb, schwarz, weiß, lila, braun.</summary>
    public static readonly IReadOnlyList<uint> Colors =
        [0xD9423B, 0x2F5FD0, 0x2E9E4A, 0xE46FB5, 0xEE8A2A, 0xF2D33C, 0x3B3B3B, 0xEDEDED, 0x7D4CC4, 0x7A4E2D];

    public static readonly IReadOnlyList<string> ColorNames =
        ["Rot", "Blau", "Grün", "Pink", "Orange", "Gelb", "Schwarz", "Weiß", "Lila", "Braun"];

    public static double Distance(double x1, double y1, double x2, double y2) => Math.Sqrt((x1 - x2) * (x1 - x2) + (y1 - y2) * (y1 - y2));

    /// <summary>Passt eine Figur an diese Stelle (alle vier Ecken auf dem Boden)?</summary>
    public static bool Fits(double x, double y) =>
        SaboteurMap.Walkable((int)Math.Floor(x - Radius), (int)Math.Floor(y - Radius))
        && SaboteurMap.Walkable((int)Math.Floor(x + Radius), (int)Math.Floor(y - Radius))
        && SaboteurMap.Walkable((int)Math.Floor(x - Radius), (int)Math.Floor(y + Radius))
        && SaboteurMap.Walkable((int)Math.Floor(x + Radius), (int)Math.Floor(y + Radius));

    /// <summary>Ein Schritt in Richtung (dx, dy) über <paramref name="seconds"/>; an Wänden wird entlanggerutscht.</summary>
    public static (double X, double Y) Step(double x, double y, int dx, int dy, double seconds)
    {
        if (dx == 0 && dy == 0) return (x, y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        var d = Speed * seconds / length;
        // In kleinen Stücken, damit man nicht durch Ecken springt
        var steps = (int)Math.Ceiling(d * Math.Max(Math.Abs(dx), Math.Abs(dy)) / 0.2);
        for (var i = 0; i < steps; i++)
        {
            var part = d / steps;
            if (Fits(x + dx * part, y)) x += dx * part;
            if (Fits(x, y + dy * part)) y += dy * part;
        }
        return (Math.Round(x, 3), Math.Round(y, 3));
    }
}
