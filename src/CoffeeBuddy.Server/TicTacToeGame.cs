using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// Tic-Tac-Toe zu zweit an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>): eine Serie von Runden, ✕ fängt an und
/// in jeder Runde wechselt, wer ✕ ist. Nach einer Runde „Revanche“ oder nach <see cref="TicTacToeRules.RoundBreak"/>
/// von selbst. Wer seinen Zug verschläft, bekommt ein zufälliges Feld. Nicht threadsicher.
/// </summary>
public sealed class TicTacToeGame : ITableGame
{
    private readonly Random _random;
    private readonly List<string> _players;
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, int> _wins = new(StringComparer.OrdinalIgnoreCase);
    private readonly string?[] _cells = new string?[9];
    private int[]? _line;

    public TicTacToeGame(IReadOnlyList<CardTable.Seat> seats, Random random)
    {
        if (seats.Count != 2) throw new HubException("Tic-Tac-Toe spielt man zu zweit");
        _random = random;
        _players = seats.Select(s => s.UserId).ToList();
        foreach (var seat in seats)
        {
            _names[seat.UserId] = seat.DisplayName;
            _wins[seat.UserId] = 0;
        }
    }

    public string? CurrentId { get; private set; }
    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; } = "";
    public bool Over { get; private set; }
    public string? WinnerId { get; private set; }
    public int Round { get; private set; }
    public bool RoundOver { get; private set; }
    public string? RoundWinnerId { get; private set; }
    public int Draws { get; private set; }
    public string XId { get; private set; } = "";
    public string OId { get; private set; } = "";

    public int CardCount(string userId) => 0;

    public void Begin(DateTimeOffset now) => NewRound(_players[_random.Next(2)], now);

    public void Act(string userId, int cell, DateTimeOffset now)
    {
        if (Over) throw new HubException("Das Spiel ist vorbei");
        if (cell == TicTacToeRules.Rematch)
        {
            if (!RoundOver) throw new HubException("Die Runde läuft noch");
            NewRound(OId, now);
            return;
        }
        if (RoundOver) throw new HubException("Die Runde ist vorbei – gleich geht's weiter");
        if (CurrentId is null || !Same(CurrentId, userId)) throw new HubException($"{Name(CurrentId)} ist dran");
        if (cell is < 0 or > 8) throw new HubException("Dieses Feld gibt es nicht");
        if (_cells[cell] is not null) throw new HubException("Das Feld ist schon belegt");
        Place(cell, now, "");
    }

    /// <summary>In der Pause: nächste Runde. Sonst setzt der Server ein zufälliges Feld und gibt den Schläfer zurück.</summary>
    public string? Timeout(DateTimeOffset now)
    {
        if (Over || now < Deadline) return null;
        if (RoundOver)
        {
            NewRound(OId, now);
            return null;
        }
        var sleeper = CurrentId!;
        var free = Enumerable.Range(0, 9).Where(i => _cells[i] is null).ToList();
        Place(free[_random.Next(free.Count)], now, $"{Name(sleeper)} war zu langsam – ein zufälliges Feld. ");
        return sleeper;
    }

    public void Remove(string userId, DateTimeOffset now)
    {
        if (Over) return;
        Over = true;
        CurrentId = null;
        WinnerId = _players.FirstOrDefault(p => !Same(p, userId));
        Log = "Das Spiel ist vorbei.";
    }

    public TicTacToeView View() => new(_cells.ToList(), XId, OId, _line, Round, RoundOver, RoundWinnerId,
        new Dictionary<string, int>(_wins, StringComparer.OrdinalIgnoreCase), Draws);

    // ---------- intern ----------

    private void NewRound(string starter, DateTimeOffset now)
    {
        Array.Clear(_cells);
        _line = null;
        Round++;
        RoundOver = false;
        RoundWinnerId = null;
        XId = _players.First(p => Same(p, starter));
        OId = _players.First(p => !Same(p, starter));
        CurrentId = XId;
        Deadline = now + CardRules.TurnTime;
        Log = $"Runde {Round}: {Name(XId)} (✕) fängt an.";
    }

    private void Place(int cell, DateTimeOffset now, string prefix)
    {
        var player = CurrentId!;
        _cells[cell] = player;
        var mark = Same(player, XId) ? "✕" : "◯";
        if (TicTacToeRules.WinningLine(_cells) is { } line)
        {
            _line = line;
            RoundOver = true;
            RoundWinnerId = player;
            _wins[player]++;
            CurrentId = null;
            Deadline = now + TicTacToeRules.RoundBreak;
            Log = prefix + $"{Name(player)} setzt {mark} – drei in einer Reihe, {Name(player)} gewinnt die Runde!";
            return;
        }
        if (_cells.All(c => c is not null))
        {
            RoundOver = true;
            Draws++;
            CurrentId = null;
            Deadline = now + TicTacToeRules.RoundBreak;
            Log = prefix + $"{Name(player)} setzt {mark} – alles voll, unentschieden.";
            return;
        }
        CurrentId = Same(player, XId) ? OId : XId;
        Deadline = now + CardRules.TurnTime;
        Log = prefix + $"{Name(player)} setzt {mark}. {Name(CurrentId)} ist dran.";
    }

    private string Name(string? id) => id is null ? "?" : _names.GetValueOrDefault(id, id);

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>Tests: Felder setzen (Index → Spieler) und wer dran ist.</summary>
    public void Rig(IReadOnlyDictionary<int, string> cells, string current)
    {
        Array.Clear(_cells);
        foreach (var (i, p) in cells) _cells[i] = _players.First(x => Same(x, p));
        CurrentId = _players.First(x => Same(x, current));
    }
}
