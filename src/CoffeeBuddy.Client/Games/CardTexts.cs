using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Sichtbare Texte rund um den Kaffeeklatsch (Kartenspiel in der Gruppe).</summary>
public static class CardTexts
{
    public const string Name = "Kaffeeklatsch";
    public const string MenuEntry = "🃏 Kaffeeklatsch …";
    public const string MenuTip = "Kartenspiel für 2–8 Leute: Sorte oder Wert ablegen – wer zuerst alle Karten los ist, gewinnt.";
    public const string LastBean = "☕ Letzte Bohne!";

    /// <summary>Großes Zeichen auf der Karte.</summary>
    public static string Symbol(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => card.Number.ToString(),
        CardKind.Pause => "⏸",
        CardKind.Turn => "⇄",
        CardKind.PlusTwo => "+2",
        CardKind.Wish => "★",
        _ => "+4",
    };

    /// <summary>Kleine Beschriftung unten auf der Karte.</summary>
    public static string Caption(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => card.Sort is { } s ? CardRules.SortName(s) : "",
        CardKind.Pause => "Pause",
        CardKind.Turn => "Kehrt",
        CardKind.PlusTwo => "Shot",
        CardKind.Wish => "Wahl",
        _ => "Vierfach",
    };

    /// <summary>Erklärung als Tooltip.</summary>
    public static string Help(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => CardRules.Name(card),
        CardKind.Pause => $"{CardRules.Name(card)}: der Nächste setzt aus.",
        CardKind.Turn => $"{CardRules.Name(card)}: die Richtung wechselt.",
        CardKind.PlusTwo => $"{CardRules.Name(card)}: der Nächste zieht 2 und setzt aus.",
        CardKind.Wish => "Barista-Wahl: passt immer, du wünschst dir eine Sorte.",
        _ => "Vierfach-Shot: passt immer, du wünschst dir eine Sorte, der Nächste zieht 4 und setzt aus.",
    };

    public static bool IsMe(string userId, string me) => string.Equals(userId, me, StringComparison.OrdinalIgnoreCase);

    public static TableSeat? Seat(CardTableView view, string userId) => view.Seats.FirstOrDefault(s => IsMe(s.UserId, userId));

    public static string NameOf(CardTableView view, string? userId) =>
        userId is null ? "?" : Seat(view, userId)?.DisplayName ?? userId;

    /// <summary>Ich bin eingeladen, habe aber noch nicht zugesagt.</summary>
    public static bool IsInvite(CardTableView view, string me) =>
        view.Phase == TablePhase.Lobby && Seat(view, me) is { Joined: false };

    public static bool MyTurn(CardTableView view, string me) =>
        view.Phase == TablePhase.Playing && view.CurrentId is { } c && IsMe(c, me);

    /// <summary>Benachrichtigung zur Einladung.</summary>
    public static string Invite(CardTableView view, string me)
    {
        var others = view.Seats.Where(s => !IsMe(s.UserId, me) && !IsMe(s.UserId, view.HostId)).Select(s => s.DisplayName).ToList();
        var host = NameOf(view, view.HostId);
        return others.Count == 0
            ? $"{host} lädt dich zum {Name} ein – eine Runde Karten?"
            : $"{host} lädt dich zum {Name} ein, mit {Join(others)}.";
    }

    /// <summary>Wer zugesagt hat (ohne Gastgeber gezählt).</summary>
    public static int Joined(CardTableView view) => view.Seats.Count(s => s.Joined);

    /// <summary>Statuszeile über der Hand.</summary>
    public static string Status(CardTableView view, string me) => view.Phase switch
    {
        TablePhase.Lobby when IsInvite(view, me) => $"{NameOf(view, view.HostId)} hat dich eingeladen. Machst du mit?",
        TablePhase.Lobby when IsMe(view.HostId, me) => Joined(view) < CardRules.MinPlayers
            ? "Warte auf Zusagen …"
            : $"{Joined(view)} von {view.Seats.Count} dabei – los geht's, wenn du willst.",
        TablePhase.Lobby => $"Du bist dabei. Warte, bis {NameOf(view, view.HostId)} startet …",
        TablePhase.Playing when MyTurn(view, me) => view.HasDrawn ? "Du bist dran: ausspielen oder passen." : "Du bist dran!",
        TablePhase.Playing => $"{NameOf(view, view.CurrentId)} ist dran …",
        _ => view.WinnerId is null ? "Das Spiel ist vorbei."
            : IsMe(view.WinnerId, me) ? "🏆 Du gewinnst den Kaffeeklatsch!"
            : $"🏆 {NameOf(view, view.WinnerId)} gewinnt den Kaffeeklatsch.",
    };

    /// <summary>„0:42“</summary>
    public static string Remaining(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return $"{(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    /// <summary>Info unter dem Namen eines Platzes.</summary>
    public static string SeatInfo(CardTableView view, TableSeat seat) => view.Phase switch
    {
        TablePhase.Lobby => seat.Joined ? "dabei ✓" : "wartet …",
        _ when seat.Called => $"{Cards(seat.Cards)} – {LastBean}",
        _ => Cards(seat.Cards),
    };

    public static string Cards(int count) => count == 1 ? "1 Karte" : $"{count} Karten";

    /// <summary>Wer am Tisch fehlt, obwohl ich ihn eingeladen habe (nicht erreichbar oder schon an einem Tisch).</summary>
    public static IReadOnlyList<string> Missing(CardTableView view, IEnumerable<string> invited) =>
        invited.Where(id => Seat(view, id) is null).ToList();

    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " und " + names[^1],
    };
}
