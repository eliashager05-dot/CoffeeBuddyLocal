namespace CoffeeBuddy.Server;

/// <summary>
/// Ein Spiel, das an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>) nach der Lobby läuft: Blackjack, Durak,
/// Tic-Tac-Toe. Der Tisch kümmert sich um Plätze, verpasste Züge und die Ansicht; das Spiel um seine Regeln.
/// Nicht threadsicher.
/// </summary>
public interface ITableGame
{
    /// <summary>Auf wen gewartet wird (null: auf niemanden Bestimmten).</summary>
    string? CurrentId { get; }

    /// <summary>Bis dann muss etwas passieren, sonst <see cref="Timeout"/>.</summary>
    DateTimeOffset Deadline { get; }

    /// <summary>Was zuletzt passiert ist.</summary>
    string Log { get; }

    /// <summary>Das Spiel ist nach seinen Regeln vorbei.</summary>
    bool Over { get; }

    string? WinnerId { get; }

    /// <summary>Austeilen und loslegen (die Plätze stehen fest).</summary>
    void Begin(DateTimeOffset now);

    /// <summary>Zeit abgelaufen: das Spiel zieht für den Schläfer und gibt ihn zurück (null, wenn niemand geschlafen hat).</summary>
    string? Timeout(DateTimeOffset now);

    /// <summary>Jemand ist gegangen (schon aus der Liste der Plätze).</summary>
    void Remove(string userId, DateTimeOffset now);

    /// <summary>Karten auf der Hand (für alle sichtbar).</summary>
    int CardCount(string userId);
}
