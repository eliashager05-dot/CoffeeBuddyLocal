namespace CoffeeBuddy.Shared;

/// <summary>
/// Ein Getränk an der Kaffeebar: wer es in der Hand hat (<see cref="ForUserId"/>), wer es bestellt hat und was.
/// Eine Runde für alle hat eine <see cref="OrderId"/> und je Person einen Eintrag.
/// </summary>
/// <param name="OrderId">Vom Client vergeben: so erkennt er dieselbe Bestellung, auch wenn sie über mehrere Räume kommt.</param>
public record BarOrder(Guid OrderId, string ForUserId, string FromUserId, string FromDisplayName, string DrinkId, DateTimeOffset At);

/// <summary>Regeln der Kaffeebar: Getränkekarte, wie lange ein Glas hält, wie oft man bestellen darf.</summary>
public static class BarRules
{
    /// <summary>Statt einer Person: eine Runde für alle, die gerade da sind.</summary>
    public const string Round = "*";

    /// <summary>So lange hat man ein Getränk in der Hand; danach ist das Glas leer.</summary>
    public static readonly TimeSpan Lasts = TimeSpan.FromMinutes(20);

    /// <summary>Mindestabstand zwischen zwei Bestellungen derselben Person (der Barista kommt sonst nicht hinterher).</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(2);

    /// <summary>Getränkekarte: Kaffee und alle Getränke des Avatar-Editors (dieselben Bilder wie in der Hand).</summary>
    public static IReadOnlyList<AvatarOption> Menu { get; } =
        [AvatarCatalog.Items.First(i => i.Id == "coffee"), .. AvatarCatalog.Drinks];

    public static bool OnMenu(string? drinkId) => drinkId is not null && Menu.Any(d => d.Id == drinkId);

    /// <summary>„Bier“, „Kaffee“ …; unbekannt = die Id.</summary>
    public static string Label(string drinkId) => Menu.FirstOrDefault(d => d.Id == drinkId)?.Label ?? drinkId;

    /// <summary>Ob das Glas noch voll genug ist, um es zu zeigen.</summary>
    public static bool IsFresh(BarOrder order, DateTimeOffset now) => now - order.At < Lasts;

    /// <summary>Für jemand anderen bestellt (ausgegeben), nicht für sich selbst.</summary>
    public static bool IsGift(BarOrder order) => !string.Equals(order.ForUserId, order.FromUserId, StringComparison.OrdinalIgnoreCase);

    /// <summary>Eindeutig je Bestellung und Person (eine Runde hat eine Bestellnummer für alle).</summary>
    public static string Key(BarOrder order) => $"{order.OrderId:N}:{order.ForUserId.ToLowerInvariant()}";
}
