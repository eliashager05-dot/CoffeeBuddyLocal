using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Bar;

/// <summary>Öffnet die Kaffeebar (in Tests ersetzbar).</summary>
public interface IBarWindow
{
    /// <summary>Öffnen bzw. nach vorn holen; von jedem Thread aus.</summary>
    void Show();

    /// <summary>Ob die Bar gerade offen ist (dann zeigt sie Bestellungen selbst, ohne Benachrichtigung).</summary>
    bool IsOpen { get; }
}

/// <summary>Gibt mir jemand etwas aus, während die Bar zu ist: kurze Benachrichtigung am Tray-Icon.</summary>
public sealed class BarNotifications
{
    public BarNotifications(BarState bar, IBarWindow window, ITrayNotifier notifier)
    {
        bar.Served += orders =>
        {
            if (window.IsOpen) return;
            foreach (var group in orders.GroupBy(o => o.OrderId))
            {
                var list = group.ToList();
                var mine = list.FirstOrDefault(o => string.Equals(o.ForUserId, bar.Me, StringComparison.OrdinalIgnoreCase));
                if (mine is null || !BarRules.IsGift(mine)) continue;
                var (title, text) = BarTexts.Gift(mine, round: list.Count > 1);
                notifier.Notify(title, text);
            }
        };
    }
}
