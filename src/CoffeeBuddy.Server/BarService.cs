using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Kaffeebar eines Raums: wer gerade was in der Hand hat. Bestellen kann man für sich, für jemanden, der online ist, oder
/// eine Runde für alle (<see cref="BarRules.Round"/>). Nur im Speicher; ein Glas ist nach <see cref="BarRules.Lasts"/> leer.
/// </summary>
/// <remarks>
/// Hat der Empfänger den Besteller stummgeschaltet, kommt das Getränk nicht an: es wird nicht gespeichert und nur dem
/// Besteller gezeigt (<see cref="BarServed.Hidden"/>) – wie bei Nachrichten merkt er nichts von der Stummschaltung.
/// </remarks>
public class BarService(PresenceRegistry registry, IMuteStore mutes, TimeProvider time, ILogger<BarService> logger)
{
    private readonly Lock _lock = new();
    /// <summary>Getränk in der Hand je Person.</summary>
    private readonly Dictionary<string, BarOrder> _glasses = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DateTimeOffset> _lastOrder = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Alle vollen Gläser, älteste zuerst.</summary>
    public IReadOnlyList<BarOrder> Snapshot()
    {
        var now = time.GetUtcNow();
        lock (_lock)
        {
            Prune(now);
            return _glasses.Values.OrderBy(o => o.At).ToList();
        }
    }

    public BarServed Order(string from, Guid orderId, string? forUserId, string? drinkId)
    {
        if (!BarRules.OnMenu(drinkId))
            throw new HubException("Das gibt es an der Bar nicht");
        if (string.IsNullOrWhiteSpace(forUserId))
            throw new HubException("Für wen soll es sein?");
        var sender = registry.Find(from) ?? throw new HubException("Nicht angemeldet");
        var now = time.GetUtcNow();

        List<string> targets;
        if (forUserId == BarRules.Round)
            targets = registry.Snapshot().Where(b => b.Online).Select(b => b.UserId).ToList();
        else
        {
            var buddy = registry.Find(forUserId);
            if (buddy is not { Online: true })
                throw new HubException($"{buddy?.DisplayName ?? forUserId} ist gerade nicht an der Bar");
            targets = [buddy.UserId];
        }

        var shown = new List<BarOrder>();
        var hidden = new List<BarOrder>();
        lock (_lock)
        {
            if (_lastOrder.TryGetValue(sender.UserId, out var last) && now - last < BarRules.Cooldown)
                throw new HubException("Nicht so hastig – der Barista kommt kaum hinterher");
            _lastOrder[sender.UserId] = now;
            Prune(now);
            foreach (var target in targets)
            {
                var order = new BarOrder(orderId, target, sender.UserId, sender.DisplayName, drinkId!, now);
                if (BarRules.IsGift(order) && mutes.IsMuted(target, sender.UserId))
                {
                    hidden.Add(order);
                    continue;
                }
                _glasses[target] = order;
                shown.Add(order);
            }
        }

        logger.LogInformation("{From} bestellt {Drink} für {For}", sender.UserId, drinkId,
            forUserId == BarRules.Round ? $"alle ({targets.Count})" : forUserId);
        return new BarServed(shown, hidden);
    }

    /// <summary>Leere Gläser und alte Wartezeiten vergessen; nur unter <see cref="_lock"/>.</summary>
    private void Prune(DateTimeOffset now)
    {
        foreach (var user in _glasses.Where(e => !BarRules.IsFresh(e.Value, now)).Select(e => e.Key).ToList())
            _glasses.Remove(user);
        foreach (var user in _lastOrder.Where(e => now - e.Value >= BarRules.Cooldown).Select(e => e.Key).ToList())
            _lastOrder.Remove(user);
    }
}

/// <param name="Shown">Für alle im Raum sichtbar.</param>
/// <param name="Hidden">Nur für den Besteller (der Empfänger hat ihn stummgeschaltet).</param>
public sealed record BarServed(IReadOnlyList<BarOrder> Shown, IReadOnlyList<BarOrder> Hidden);
