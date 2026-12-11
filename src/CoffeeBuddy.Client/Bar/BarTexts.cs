using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Bar;

/// <summary>Texte der Kaffeebar.</summary>
public static class BarTexts
{
    public const string Name = "Kaffeebar";
    public const string MenuEntry = "🍸 Kaffeebar";
    public const string MenuTip = "Alle, die gerade online sind, an einem Tresen – bestell dir was oder gib eine Runde aus";
    public const string LoadFailed = "Die Kaffeebar konnte nicht geladen werden.";
    public const string OrderFailed = "Bestellung nicht angekommen";
    public const string Nobody = "Noch ist niemand sonst da. Bestell dir schon mal was!";
    public const string ForMe = "Für mich";
    public const string ForAll = "Runde für alle";
    public const string Barista = "Barista";

    /// <summary>Unbestimmter Artikel im Akkusativ: „einen Kaffee“, „ein Bier“, „eine Cola“.</summary>
    public static string WithArticle(string drinkId) => drinkId switch
    {
        "water" or "beer" or "monster" => "ein " + Short(drinkId),
        "cola" or "mate" => "eine " + Short(drinkId),
        _ => "einen " + Short(drinkId),
    };

    /// <summary>Kurzname für Sprechblasen („Monster“ statt „Monster Ultra White“).</summary>
    public static string Short(string drinkId) => drinkId switch
    {
        "monster" => "Monster",
        "wine" => "Wein",
        _ => BarRules.Label(drinkId),
    };

    /// <summary>Was der Besteller ruft.</summary>
    public static string Call(BarOrder order, bool round) => round
        ? $"Eine Runde {Short(order.DrinkId)} für alle!"
        : BarRules.IsGift(order) ? $"{Cap(WithArticle(order.DrinkId))} für dich!" : $"{Cap(WithArticle(order.DrinkId))}, bitte!";

    /// <summary>Was der Barista antwortet.</summary>
    public static string BaristaReply(BarOrder order, bool round) => round ? "Kommt sofort – Prost zusammen!" : order.DrinkId switch
    {
        "coffee" => "Frisch gebrüht!",
        "water" => "Schön mit Sprudel!",
        "beer" => "Frisch gezapft!",
        "monster" => "Eiskalt!",
        "cocktail" => "Geschüttelt, nicht gerührt!",
        "champagne" => "Es perlt!",
        "tea" => "Drei Minuten ziehen lassen!",
        _ => "Kommt sofort!",
    };

    /// <summary>Was der Beschenkte sagt.</summary>
    public static string Thanks(BarOrder order) => order.DrinkId is "beer" or "wine" or "champagne" or "cocktail"
        ? $"Prost, {order.FromDisplayName}!"
        : $"Danke, {order.FromDisplayName}!";

    /// <summary>Benachrichtigung, wenn mir jemand etwas ausgibt und die Bar zu ist.</summary>
    public static (string Title, string Text) Gift(BarOrder order, bool round) => round
        ? ("Prost! 🍻", $"{order.FromDisplayName} gibt eine Runde {Short(order.DrinkId)} aus. Schau in die Kaffeebar!")
        : ("Prost! 🍻", $"{order.FromDisplayName} gibt dir {WithArticle(order.DrinkId)} aus. Schau in die Kaffeebar!");

    /// <summary>Zeile unten im Fenster: wer zuletzt was bestellt hat.</summary>
    public static string Log(BarOrder order, bool round, Func<string, string> nameOf, string me)
    {
        var from = Same(order.FromUserId, me) ? "Du" : order.FromDisplayName;
        if (round) return $"{from} {(from == "Du" ? "gibst" : "gibt")} eine Runde {Short(order.DrinkId)} aus.";
        if (!BarRules.IsGift(order)) return $"{from} {(from == "Du" ? "bestellst dir" : "bestellt sich")} {WithArticle(order.DrinkId)}.";
        var to = Same(order.ForUserId, me) ? "dir" : nameOf(order.ForUserId);
        return $"{from} {(from == "Du" ? "gibst" : "gibt")} {to} {WithArticle(order.DrinkId)} aus.";
    }

    /// <summary>Kurzer Status unter dem Namen.</summary>
    public static string Status(PresenceState presence) => presence.Kind switch
    {
        PresenceKind.Busy => "beschäftigt",
        PresenceKind.DoNotDisturb => "nicht stören",
        PresenceKind.Away => "abwesend",
        _ => "frei",
    };

    /// <summary>Wer gekommen ist, als Überschrift: „3 an der Bar“.</summary>
    public static string Count(int people) => people == 1 ? "1 an der Bar" : $"{people} an der Bar";

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
