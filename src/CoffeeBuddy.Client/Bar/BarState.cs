using CoffeeBuddy.Shared;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client.Bar;

/// <summary>
/// Kaffeebar auf Client-Seite: wer gerade was in der Hand hat (letzter Stand vom Server) und das Bestellen.
/// Threadsicher; Ereignisse kommen auf beliebigen Threads.
/// </summary>
public sealed class BarState
{
    private static readonly TimeSpan KeepSeen = TimeSpan.FromMinutes(30);

    private readonly IBuddyConnection _connection;
    private readonly TimeProvider _time;
    private readonly ILogger<BarState> _logger;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, BarOrder> _glasses = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Schon gemeldete Bestellungen (<see cref="BarRules.Key"/>): sie kommen als Antwort und als Rundruf.</summary>
    private readonly Dictionary<string, DateTimeOffset> _seen = new(StringComparer.Ordinal);

    public BarState(IBuddyConnection connection, TimeProvider time, ILogger<BarState> logger)
    {
        _connection = connection;
        _time = time;
        _logger = logger;
        connection.DrinksServed += orders => Apply(orders);
        connection.StatusChanged += status =>
        {
            if (status == ConnectionStatus.Connected) _ = RefreshAsync();
            else if (status == ConnectionStatus.Disconnected) Reset();
        };
    }

    public string Me => _connection.Me.UserId;

    /// <summary>Neue Bestellungen (für Animation und Benachrichtigung), jede genau einmal.</summary>
    public event Action<IReadOnlyList<BarOrder>>? Served;

    /// <summary>Irgendetwas hat sich geändert (neu geladen, bestellt, Verbindung weg).</summary>
    public event Action? Changed;

    /// <summary>Warum es gerade keine Bar gibt (z. B. älterer Server); null = alles gut.</summary>
    public string? Problem { get; private set; }

    /// <summary>Volles Glas einer Person oder null.</summary>
    public BarOrder? GlassOf(string userId)
    {
        lock (_lock)
            return _glasses.TryGetValue(userId, out var order) && BarRules.IsFresh(order, _time.GetUtcNow()) ? order : null;
    }

    /// <summary>Lädt die vollen Gläser neu (beim Verbinden und beim Öffnen der Bar).</summary>
    public async Task RefreshAsync()
    {
        if (_connection.Status != ConnectionStatus.Connected) return;
        try
        {
            var orders = await _connection.GetBarAsync();
            var now = _time.GetUtcNow();
            lock (_lock)
            {
                _glasses.Clear();
                foreach (var order in orders) _glasses[order.ForUserId] = order;
                foreach (var order in orders) _seen.TryAdd(BarRules.Key(order), now);
            }
            Problem = null;
        }
        catch (Exception ex)
        {
            _logger.LogInformation("Kaffeebar nicht geladen: {Message}", ex.Message);
            Problem = ex is InvalidOperationException ? ex.Message : BarTexts.LoadFailed;
        }
        Changed?.Invoke();
    }

    /// <summary>Bestellt für sich, für jemanden oder eine Runde (<see cref="BarRules.Round"/>); wirft bei Fehlern.</summary>
    public async Task OrderAsync(string forUserId, string drinkId)
    {
        var orders = await _connection.OrderDrinkAsync(Guid.NewGuid(), forUserId, drinkId);
        Problem = null;
        Apply(orders);
    }

    /// <summary>Übernimmt Bestellungen; meldet nur die neuen.</summary>
    internal void Apply(IReadOnlyList<BarOrder> orders)
    {
        List<BarOrder> fresh;
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            foreach (var key in _seen.Where(e => e.Value < now - KeepSeen).Select(e => e.Key).ToList())
                _seen.Remove(key);
            fresh = orders.Where(o => _seen.TryAdd(BarRules.Key(o), now)).ToList();
            foreach (var order in fresh)
                if (!_glasses.TryGetValue(order.ForUserId, out var had) || had.At <= order.At)
                    _glasses[order.ForUserId] = order;
        }
        if (fresh.Count == 0) return;
        Served?.Invoke(fresh);
        Changed?.Invoke();
    }

    private void Reset()
    {
        lock (_lock) _glasses.Clear();
        Changed?.Invoke();
    }
}
