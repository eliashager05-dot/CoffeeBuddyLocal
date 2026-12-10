using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Sichtbare Texte und Reaktionen rund um Schere, Stein, Papier.</summary>
public static class RpsTexts
{
    public const string Name = "Schere, Stein, Papier";

    /// <summary>Reihenfolge der Buttons.</summary>
    public static IReadOnlyList<RpsHand> All { get; } = [RpsHand.Scissors, RpsHand.Rock, RpsHand.Paper];

    public static string Label(RpsHand hand) => hand switch
    {
        RpsHand.Rock => "Stein",
        RpsHand.Paper => "Papier",
        _ => "Schere",
    };

    public static string Symbol(RpsHand hand) => hand switch
    {
        RpsHand.Rock => "✊",
        RpsHand.Paper => "✋",
        _ => "✌",
    };

    /// <summary>„✊ Stein“</summary>
    public static string Button(RpsHand hand) => $"{Symbol(hand)} {Label(hand)}";

    /// <summary>Sprechblase beim Herausgeforderten.</summary>
    public static string Challenge(RpsChallenge challenge) =>
        string.IsNullOrWhiteSpace(challenge.Text)
            ? $"{challenge.FromDisplayName} fordert dich zu {Name} heraus!"
            : $"{challenge.FromDisplayName}: {challenge.Text}\n({Name}!)";

    /// <summary>Eintrag im Tray-Menü „Herausforderungen“.</summary>
    public static string MenuEntry(RpsChallenge challenge, DateTimeOffset now) =>
        $"{challenge.FromDisplayName} (noch {Requests.RequestTexts.Remaining(challenge.ExpiresAt - now)})";

    /// <summary>Bin ich der Herausforderer?</summary>
    public static bool IsChallenger(RpsResult result, string me) =>
        string.Equals(result.ChallengerId, me, StringComparison.OrdinalIgnoreCase);

    /// <summary>Die andere Person aus meiner Sicht.</summary>
    public static (string UserId, string Name, AvatarRecipe? Avatar) Other(RpsResult result, string me) =>
        IsChallenger(result, me)
            ? (result.OpponentId, result.OpponentDisplayName, result.OpponentAvatar)
            : (result.ChallengerId, result.ChallengerDisplayName, result.ChallengerAvatar);

    /// <summary>Gewonnen (1), verloren (-1), unentschieden (0) aus meiner Sicht; null, wenn nicht gespielt wurde.</summary>
    public static int? Outcome(RpsResult result, string me)
    {
        if (result.End != RpsEnd.Played) return null;
        if (result.WinnerId is not { } winner) return 0;
        return string.Equals(winner, me, StringComparison.OrdinalIgnoreCase) ? 1 : -1;
    }

    /// <summary>
    /// Was der Avatar der anderen Person tut: verliert sie, ist sie traurig; gewinnt sie, freut sie sich;
    /// unentschieden oder abgelehnt winkt sie.
    /// </summary>
    public static Emotion OtherEmotion(RpsResult result, string me) => Outcome(result, me) switch
    {
        1 => Emotion.Sad,
        -1 => Emotion.Dance,
        0 => Emotion.Wave,
        _ => result.End == RpsEnd.Declined ? Emotion.Wave : Emotion.Sad,
    };

    /// <summary>„Lisa: ✊ Stein, du: ✋ Papier – Du gewinnst!“</summary>
    public static string Result(RpsResult result, string me)
    {
        var other = Other(result, me);
        if (result.End == RpsEnd.Declined) return $"{other.Name} hat gerade keine Lust auf {Name}.";
        if (result.End == RpsEnd.Expired || result.OpponentHand is not { } opponentHand) return $"{other.Name} hat nicht geantwortet.";

        var (mine, theirs) = IsChallenger(result, me) ? (result.ChallengerHand, opponentHand) : (opponentHand, result.ChallengerHand);
        var verdict = Outcome(result, me) switch
        {
            1 => "Du gewinnst!",
            -1 => $"{other.Name} gewinnt!",
            _ => "Unentschieden!",
        };
        return $"{other.Name}: {Button(theirs)}\nDu: {Button(mine)}\n{verdict}";
    }

    /// <summary>Titel der Tray-Benachrichtigung zum Ergebnis.</summary>
    public static string ResultTitle(RpsResult result, string me) => Outcome(result, me) switch
    {
        1 => "Gewonnen!",
        -1 => "Verloren",
        0 => "Unentschieden",
        _ => Name,
    };

    /// <summary>Rückmeldung nach dem Herausfordern.</summary>
    public static (string Title, string Text) Sent(string name) => ("Herausforderung verschickt", $"Jetzt ist {name} dran …");
}
