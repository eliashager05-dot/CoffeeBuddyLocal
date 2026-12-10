using System.Windows;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Ein <see cref="CardTableWindow"/> je Tisch (UI-Thread).</summary>
public sealed class CardTableWindows(CardTables tables, SoundService? sound = null) : ICardTableUi
{
    private readonly Dictionary<Guid, CardTableWindow> _open = new();

    public void Open(CardTableView view) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_open.TryGetValue(view.TableId, out var existing))
        {
            existing.Activate();
            return;
        }
        // Inzwischen schon wieder zu (z. B. sofort abgesagt)?
        if (tables.Find(view.TableId) is not { } current) return;
        if (CardTexts.IsInvite(current, tables.Me)) sound?.Play(Jingle.Hello);
        var window = new CardTableWindow(current, tables, sound);
        _open[view.TableId] = window;
        window.Closed += (_, _) => _open.Remove(view.TableId);
        window.Show();
    });
}

/// <summary>Öffnet den Einladungs-Dialog mit allen, die gerade online sind.</summary>
public sealed class CardInviteDialog(CardTables tables, BuddyDirectory directory, IBuddyConnection connection) : ICardInviteDialog
{
    public void Show(IReadOnlyCollection<string> preselected, CardGame game = CardGame.Shedding)
    {
        var online = directory.Buddies
            .Where(b => b.Online && !CardTexts.IsMe(b.UserId, connection.Me.UserId))
            .OrderBy(b => b.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var window = new CardInviteWindow(tables, online, preselected, game);
        window.Show();
        window.Activate();
    }
}
