using System.Globalization;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Sichtbare Texte rund ums Mogg-Battle: Kategorien, Sprüche zu den Werten, Urteil.</summary>
public static class MogTexts
{
    public const string Name = "Mogg-Battle";

    /// <summary>Eine Messgröße: Name, Symbol, Wert aus der Wertung und ein Spruch je Stufe (ab 9,0 / 7,5 / 5,5 / darunter).</summary>
    public sealed record Category(string Label, string Symbol, Func<MogScore, int> Of, string[] Lines);

    public static IReadOnlyList<Category> Categories { get; } =
    [
        new("Jawline", "📐", s => s.Jawline, ["schneidet Glas", "messerscharf", "solide Kante", "eher Kartoffel"]),
        new("Seitenprofil", "👤", s => s.Profile, ["gehört auf eine Münze", "Statuen-Niveau", "passt schon", "lieber frontal bleiben"]),
        new("Hunter-Eyes", "👁", s => s.HunterEyes, ["Raubtierblick", "positiver Canthal Tilt", "neutral", "Prey-Eyes"]),
        new("Aura", "✨", s => s.Aura, ["+1000 Aura", "spürbar", "vorhanden", "−500 Aura"]),
    ];

    /// <summary>Antworten im Overlay und im Tray-Menü.</summary>
    public const string Accept = "💪 Annehmen", Decline = "Kneifen";

    /// <summary>Mit eigenem Foto statt Avatar antreten.</summary>
    public const string AcceptWithPhoto = "📷 Mit Foto annehmen …", WithAvatar = "🧍 Mit Avatar", WithPhoto = "📷 Mit Foto …";

    public const string ChallengeTip = "Jawline gegen Jawline – wer moggt wen?";
    public const string PhotoTip = "Ein Bild vom PC wählen (am besten ein Foto von dir) – es tritt statt deines Avatars an.";

    /// <summary>„8,7“</summary>
    public static string Value(int tenths) => (tenths / 10.0).ToString("0.0", CultureInfo.GetCultureInfo("de-DE"));

    /// <summary>Spruch zu einem Wert.</summary>
    public static string Line(Category category, int tenths) => category.Lines[tenths switch
    {
        >= 90 => 0,
        >= 75 => 1,
        >= 55 => 2,
        _ => 3,
    }];

    /// <summary>Sprechblase beim Herausgeforderten.</summary>
    public static string Challenge(MogChallenge challenge) =>
        (string.IsNullOrWhiteSpace(challenge.Text)
            ? $"{challenge.FromDisplayName} fordert dich zum {Name} heraus! Jawline gegen Jawline."
            : $"{challenge.FromDisplayName}: {challenge.Text}\n({Name}!)")
        + (challenge.FromImage is null ? "" : "\n📷 Tritt mit Foto an.");

    /// <summary>Eintrag im Tray-Menü „Herausforderungen“.</summary>
    public static string MenuEntry(MogChallenge challenge, DateTimeOffset now) =>
        $"{(challenge.FromImage is null ? "💪" : "📷")} {challenge.FromDisplayName} – {Name} (noch {Requests.RequestTexts.Remaining(challenge.ExpiresAt - now)})";

    public static bool IsChallenger(MogResult result, string me) =>
        string.Equals(result.ChallengerId, me, StringComparison.OrdinalIgnoreCase);

    /// <summary>Die andere Person aus meiner Sicht.</summary>
    public static (string UserId, string Name, AvatarRecipe? Avatar) Other(MogResult result, string me) =>
        IsChallenger(result, me)
            ? (result.OpponentId, result.OpponentDisplayName, result.OpponentAvatar)
            : (result.ChallengerId, result.ChallengerDisplayName, result.ChallengerAvatar);

    /// <summary>Gewonnen (1), verloren (-1), Gleichstand (0) aus meiner Sicht; null, wenn nicht gespielt wurde.</summary>
    public static int? Outcome(MogResult result, string me)
    {
        if (result.End != MogEnd.Played) return null;
        if (result.WinnerId is not { } winner) return 0;
        return string.Equals(winner, me, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
    }

    /// <summary>Ab so vielen Zehnteln Vorsprung (in der Summe) ist es ein Totalschaden.</summary>
    public const int CrushMargin = 40;

    /// <summary>Urteil aus meiner Sicht, z. B. „Du moggst Bob!“.</summary>
    public static string Verdict(MogResult result, string me)
    {
        var other = Other(result, me).Name;
        if (result is not { ChallengerScore: { } c, OpponentScore: { } o }) return Result(result, me);
        var crushed = Math.Abs(c.Total - o.Total) >= CrushMargin;
        return Outcome(result, me) switch
        {
            1 => crushed ? $"Du hast {other} komplett gemoggt!" : $"Du moggst {other}!",
            -1 => crushed ? $"{other} hat dich komplett gemoggt." : $"{other} moggt dich.",
            _ => "Gleichstand – ihr moggt euch gegenseitig.",
        };
    }

    /// <summary>Kurzfassung (Benachrichtigung): Urteil bzw. warum nicht gespielt wurde.</summary>
    public static string Result(MogResult result, string me)
    {
        var other = Other(result, me).Name;
        return result.End switch
        {
            MogEnd.Declined => $"{other} kneift vor dem {Name}.",
            MogEnd.Expired => $"{other} hat sich nicht getraut (keine Antwort).",
            _ => Verdict(result, me),
        };
    }

    /// <summary>Titel der Tray-Benachrichtigung zum Ergebnis.</summary>
    public static string ResultTitle(MogResult result, string me) => Outcome(result, me) switch
    {
        1 => "Gemoggt!",
        -1 => "Gemoggt worden",
        0 => "Gleichstand",
        _ => Name,
    };

    /// <summary>Rückmeldung nach dem Herausfordern.</summary>
    public static (string Title, string Text) Sent(string name) => ("Herausforderung verschickt", $"Kinn hoch – jetzt ist {name} dran …");

    /// <summary>Was die Avatare in der Arena tun: Sieger mogged weiter, Verlierer ist traurig, Gleichstand winken beide.</summary>
    public static string ArenaAnimation(MogResult result, string userId) => Outcome(result, userId) switch
    {
        1 => "mog",
        -1 => "sad",
        _ => "wave",
    };
}
