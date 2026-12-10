using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server;

/// <summary>
/// „Saboteur in der Rösterei“ an einem Kaffeeklatsch-Tisch (<see cref="CardTable"/>); Map und Regeln in
/// <see cref="SaboteurMap"/> und <see cref="SaboteurRules"/>. Der Server ist maßgeblich: Clients schicken nur die
/// Laufrichtung, der Server bewegt alle in Takten von <see cref="SaboteurRules.Tick"/> (über <see cref="Deadline"/> und
/// <see cref="Timeout"/>) und entscheidet, wer wen sieht. Nicht threadsicher.
/// </summary>
public sealed class SaboteurGame : ITableGame
{
    private readonly Random _random;
    private readonly List<Player> _players = [];
    private readonly List<Body> _bodies = [];
    private readonly List<SaboteurChat> _chat = [];
    /// <summary>Wer bekanntermaßen schläft (seit der letzten Sitzung) – sehen alle.</summary>
    private readonly HashSet<string> _known = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _lastTick;
    private DateTimeOffset? _phaseEndsAt;
    private string? _calledBy, _found, _ejected;
    private bool? _ejectedWasSaboteur;
    private bool _revealVotes;

    private sealed class Player(string id, string name, int color)
    {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public int Color { get; } = color;
        public double X { get; set; }
        public double Y { get; set; }
        public int Dx { get; set; }
        public int Dy { get; set; }
        public bool Saboteur { get; set; }
        public bool Asleep { get; set; }
        public bool Gone { get; set; }
        public List<(int Station, bool Done)> Tasks { get; } = [];
        public int? ActiveStation { get; set; }
        public DateTimeOffset TaskUntil { get; set; }
        public DateTimeOffset SabotageReadyAt { get; set; }
        public int? Vent { get; set; }
        public bool BellUsed { get; set; }
        /// <summary>Abgegebene Stimme: UserId, "" = übersprungen, null = noch nicht.</summary>
        public string? Vote { get; set; }

        public bool Awake => !Asleep && !Gone;
        public bool Moving => (Dx != 0 || Dy != 0) && Vent is null && !Gone;
    }

    private sealed record Body(Player Player, double X, double Y);

    public SaboteurGame(IReadOnlyList<CardTable.Seat> seats, Random random)
    {
        _random = random;
        for (var i = 0; i < seats.Count; i++) _players.Add(new Player(seats[i].UserId, seats[i].DisplayName, i % SaboteurRules.Colors.Count));
    }

    public SaboteurPhase Phase { get; private set; } = SaboteurPhase.Roaming;
    public SaboteurTeam? Winner { get; private set; }
    public DateTimeOffset Deadline { get; private set; }
    public string Log { get; private set; } = "";
    public bool Over => Phase == SaboteurPhase.Over;
    public string? WinnerId => null;
    public string? CurrentId => null;

    public int CardCount(string userId) => 0;

    /// <summary>Tests: wer Saboteur ist.</summary>
    public IReadOnlyList<string> Saboteurs => _players.Where(p => p.Saboteur).Select(p => p.Id).ToList();

    /// <summary>Anteil erledigter (echter) Aufgaben, 0–1.</summary>
    public double Progress
    {
        get
        {
            var tasks = _players.Where(p => !p.Saboteur && !p.Gone).SelectMany(p => p.Tasks).ToList();
            return tasks.Count == 0 ? 1 : Math.Round((double)tasks.Count(t => t.Done) / tasks.Count, 3);
        }
    }

    public void Begin(DateTimeOffset now)
    {
        foreach (var p in _players.OrderBy(_ => _random.Next()).Take(SaboteurRules.SaboteursFor(_players.Count)))
            p.Saboteur = true;
        foreach (var p in _players)
        {
            foreach (var s in SaboteurMap.Stations.OrderBy(_ => _random.Next()).Take(SaboteurRules.TasksEach))
                p.Tasks.Add((s.Id, false));
        }
        ToSpawn(now);
        var count = _players.Count(p => p.Saboteur);
        Log = count == 1
            ? "Schichtbeginn in der Rösterei! Einer von euch ist ein Saboteur …"
            : $"Schichtbeginn in der Rösterei! {count} von euch sind Saboteure …";
        SetDeadline(now);
    }

    public void Act(string userId, SaboteurMove move, DateTimeOffset now)
    {
        if (Over) throw new HubException("Das Spiel ist vorbei");
        var me = Find(userId) ?? throw new HubException("Du spielst nicht mit");
        if (Phase == SaboteurPhase.Roaming) Advance(now);
        switch (move.Action)
        {
            case SaboteurAction.Move:
                // Tasten kommen auch während der Sitzung an: dann einfach nichts tun
                if (Phase != SaboteurPhase.Roaming || me.Gone || me.Vent is not null) break;
                me.Dx = Math.Clamp(move.Dx, -1, 1);
                me.Dy = Math.Clamp(move.Dy, -1, 1);
                if (me.Moving) me.ActiveStation = null;
                break;
            case SaboteurAction.Task:
                StartTask(me, now);
                break;
            case SaboteurAction.Sabotage:
                Sabotage(me, move.Target, now);
                break;
            case SaboteurAction.Report:
                Report(me, now);
                break;
            case SaboteurAction.Bell:
                RingBell(me, now);
                break;
            case SaboteurAction.VentIn:
                VentIn(me);
                break;
            case SaboteurAction.VentTo:
                VentTo(me, move.Vent);
                break;
            case SaboteurAction.VentOut:
                if (me.Vent is null) throw new HubException("Du bist in keinem Schacht");
                me.Vent = null;
                break;
            case SaboteurAction.Vote:
                Vote(me, move.Target, now);
                break;
            case SaboteurAction.Chat:
                Chat(me, move.Text);
                break;
            default:
                throw new HubException("Unbekannter Zug");
        }
        SetDeadline(now);
    }

    /// <summary>Takt: Figuren bewegen, Aufgaben abschließen, Sitzung bzw. Ergebnis beenden. Niemand „verschläft“ hier.</summary>
    public string? Timeout(DateTimeOffset now)
    {
        if (Over || now < Deadline) return null;
        switch (Phase)
        {
            case SaboteurPhase.Roaming:
                Advance(now);
                break;
            case SaboteurPhase.Meeting when now >= _phaseEndsAt:
                EndMeeting(now);
                break;
            case SaboteurPhase.Result when now >= _phaseEndsAt:
                Phase = SaboteurPhase.Roaming;
                _phaseEndsAt = null;
                _bodies.Clear();
                _calledBy = _found = null;
                foreach (var p in _players) p.Vote = null;
                _revealVotes = false;
                ToSpawn(now);
                Log = "Zurück an die Arbeit!";
                break;
        }
        SetDeadline(now);
        return null;
    }

    /// <summary>Wer geht, ist weg (ohne Schlafenden am Boden); seine Aufgaben zählen nicht mehr.</summary>
    public void Remove(string userId, DateTimeOffset now)
    {
        if (Find(userId) is not { } p || p.Gone || Over) return;
        if (Phase == SaboteurPhase.Roaming) Advance(now);
        p.Gone = true;
        p.Dx = p.Dy = 0;
        p.Vote = null;
        _bodies.RemoveAll(b => b.Player == p);
        Log = $"{p.Name} hat die Schicht verlassen.";
        if (!CheckWin(Log) && Phase == SaboteurPhase.Meeting && _players.Where(x => x.Awake).All(x => x.Vote is not null))
            EndMeeting(now);
        SetDeadline(now);
    }

    public SaboteurView View(string userId)
    {
        var me = Find(userId);
        var ghost = me is null || !me.Awake;
        var together = Phase != SaboteurPhase.Roaming;
        var vision = me is { Saboteur: true } ? SaboteurRules.SaboteurVision : SaboteurRules.CrewVision;

        bool Sees(Player p)
        {
            if (p.Gone) return false;
            if (p == me) return true;
            if (ghost) return true;
            if (p.Asleep || p.Vent is not null) return Phase == SaboteurPhase.Over;
            return together || SaboteurRules.Distance(me!.X, me.Y, p.X, p.Y) <= vision;
        }

        var players = _players.Where(Sees).Select(p => new SaboteurPlayer(p.Id, p.X, p.Y, p.Color, p.Asleep,
            p.Saboteur && (Over || me is { Saboteur: true }))).ToList();
        var bodies = Phase != SaboteurPhase.Roaming ? []
            : _bodies.Where(b => ghost || SaboteurRules.Distance(me!.X, me.Y, b.X, b.Y) <= vision)
                .Select(b => new SaboteurBody(b.Player.Id, b.X, b.Y, b.Player.Color)).ToList();
        var asleep = _players.Where(p => p.Asleep && !p.Gone && (together || ghost || _known.Contains(p.Id) || p == me))
            .Select(p => p.Id).ToList();
        var voted = _players.Where(p => p.Vote is not null && !p.Gone)
            .ToDictionary(p => p.Id, p => _revealVotes ? p.Vote! : "?", StringComparer.OrdinalIgnoreCase);

        return new SaboteurView(
            Phase,
            me is { Saboteur: true },
            players,
            bodies,
            me?.Tasks.Select(t => new SaboteurTask(t.Station, t.Done)).ToList() ?? [],
            me?.ActiveStation is not null ? me.TaskUntil : null,
            Progress,
            me is { Saboteur: true } ? me.SabotageReadyAt : null,
            me?.Vent,
            me is { BellUsed: false } && me.Awake,
            asleep,
            _calledBy,
            _found,
            voted,
            me?.Vote,
            _chat.ToList(),
            _ejected,
            _ejectedWasSaboteur,
            _phaseEndsAt,
            Winner);
    }

    // ---------- Laufen und Aufgaben ----------

    /// <summary>Alle bewegen sich um die Zeit seit dem letzten Takt; fertige Aufgaben werden abgehakt.</summary>
    private void Advance(DateTimeOffset now)
    {
        var seconds = Math.Clamp((now - _lastTick).TotalSeconds, 0, 0.5);
        _lastTick = now;
        foreach (var p in _players.Where(p => p.Moving))
            (p.X, p.Y) = SaboteurRules.Step(p.X, p.Y, p.Dx, p.Dy, seconds);
        foreach (var p in _players.Where(p => p.ActiveStation is not null && now >= p.TaskUntil))
        {
            var index = p.Tasks.FindIndex(t => t.Station == p.ActiveStation);
            if (index >= 0) p.Tasks[index] = (p.Tasks[index].Station, true);
            p.ActiveStation = null;
        }
        CheckWin();
    }

    private void StartTask(Player me, DateTimeOffset now)
    {
        Roaming();
        if (me.Gone) throw new HubException("Du spielst nicht mehr mit");
        if (me.Saboteur) throw new HubException("Saboteure tun nur so – deine Aufgaben sind Tarnung");
        if (me.Vent is not null) throw new HubException("Erst raus aus dem Schacht");
        var station = me.Tasks.Where(t => !t.Done)
            .Select(t => SaboteurMap.Stations[t.Station])
            .FirstOrDefault(s => Near(me, s.X + 0.5, s.Y + 0.5, SaboteurRules.UseRange))
            ?? throw new HubException("Hier hast du keine Aufgabe");
        me.Dx = me.Dy = 0;
        me.ActiveStation = station.Id;
        me.TaskUntil = now + SaboteurRules.TaskTime;
    }

    // ---------- Saboteure ----------

    private void Sabotage(Player me, string? target, DateTimeOffset now)
    {
        Roaming();
        if (!me.Saboteur || !me.Awake) throw new HubException("Das können nur Saboteure");
        if (me.Vent is not null) throw new HubException("Erst raus aus dem Schacht");
        if (now < me.SabotageReadyAt) throw new HubException($"Noch {Math.Ceiling((me.SabotageReadyAt - now).TotalSeconds)} Sekunden warten");
        var victim = (target is null
                ? _players.Where(p => p.Awake && !p.Saboteur && p.Vent is null).MinBy(p => SaboteurRules.Distance(me.X, me.Y, p.X, p.Y))
                : Find(target))
            ?? throw new HubException("Niemand in der Nähe");
        if (!victim.Awake || victim.Saboteur || victim.Vent is not null || !Near(me, victim.X, victim.Y, SaboteurRules.SabotageRange))
            throw new HubException("Niemand in der Nähe");
        victim.Asleep = true;
        victim.Dx = victim.Dy = 0;
        victim.ActiveStation = null;
        _bodies.Add(new Body(victim, victim.X, victim.Y));
        me.SabotageReadyAt = now + SaboteurRules.SabotageCooldown;
        CheckWin();
    }

    private void VentIn(Player me)
    {
        Roaming();
        if (!me.Saboteur || !me.Awake) throw new HubException("Durch die Lüftung passen nur Saboteure");
        if (me.Vent is not null) return;
        var vent = SaboteurMap.Vents.FirstOrDefault(v => Near(me, v.X + 0.5, v.Y + 0.5, SaboteurRules.UseRange))
                   ?? throw new HubException("Hier ist kein Lüftungsschacht");
        me.Vent = vent.Id;
        me.Dx = me.Dy = 0;
        (me.X, me.Y) = SaboteurMap.Center(vent.X, vent.Y);
    }

    private void VentTo(Player me, int target)
    {
        Roaming();
        if (me.Vent is not { } from) throw new HubException("Du bist in keinem Schacht");
        if (target < 0 || target >= SaboteurMap.Vents.Count || target == from) throw new HubException("Diesen Schacht gibt es nicht");
        var to = SaboteurMap.Vents[target];
        if (to.Group != SaboteurMap.Vents[from].Group) throw new HubException("Dieser Schacht ist nicht verbunden");
        me.Vent = to.Id;
        (me.X, me.Y) = SaboteurMap.Center(to.X, to.Y);
    }

    // ---------- Krisensitzung ----------

    private void Report(Player me, DateTimeOffset now)
    {
        Roaming();
        if (!me.Awake) throw new HubException("Als Geist kannst du nichts melden");
        if (me.Vent is not null) throw new HubException("Erst raus aus dem Schacht");
        var body = _bodies.Where(b => Near(me, b.X, b.Y, SaboteurRules.ReportRange))
                       .MinBy(b => SaboteurRules.Distance(me.X, me.Y, b.X, b.Y))
                   ?? throw new HubException("Hier schläft niemand");
        StartMeeting(me, body.Player, now);
    }

    private void RingBell(Player me, DateTimeOffset now)
    {
        Roaming();
        if (!me.Awake) throw new HubException("Als Geist kannst du nicht läuten");
        if (me.BellUsed) throw new HubException("Du hast schon einmal geläutet");
        if (me.Vent is not null) throw new HubException("Erst raus aus dem Schacht");
        var (bx, by) = SaboteurMap.Center(SaboteurMap.Bell.X, SaboteurMap.Bell.Y);
        if (!Near(me, bx, by, SaboteurRules.UseRange + 0.5)) throw new HubException("Die Glocke steht im Pausenraum");
        me.BellUsed = true;
        StartMeeting(me, null, now);
    }

    private void StartMeeting(Player caller, Player? found, DateTimeOffset now)
    {
        Phase = SaboteurPhase.Meeting;
        _phaseEndsAt = now + SaboteurRules.MeetingTime;
        _calledBy = caller.Id;
        _found = found?.Id;
        _ejected = null;
        _ejectedWasSaboteur = null;
        _revealVotes = false;
        _chat.Clear();
        foreach (var p in _players)
        {
            p.Dx = p.Dy = 0;
            p.ActiveStation = null;
            p.Vent = null;
            p.Vote = null;
            if (p.Asleep) _known.Add(p.Id);
        }
        Log = found is null
            ? $"🔔 {caller.Name} läutet die Glocke: Krisensitzung!"
            : $"😴 {caller.Name} hat {found.Name} schlafend gefunden: Krisensitzung!";
    }

    private void Vote(Player me, string? target, DateTimeOffset now)
    {
        if (Phase != SaboteurPhase.Meeting) throw new HubException("Abgestimmt wird nur in der Krisensitzung");
        if (!me.Awake) throw new HubException("Geister stimmen nicht ab");
        if (me.Vote is not null) throw new HubException("Du hast schon abgestimmt");
        if (string.IsNullOrEmpty(target)) me.Vote = "";
        else
        {
            var who = Find(target);
            if (who is not { Awake: true }) throw new HubException("Für die kannst du nicht stimmen");
            me.Vote = who.Id;
        }
        if (_players.Where(p => p.Awake).All(p => p.Vote is not null)) EndMeeting(now);
    }

    private void Chat(Player me, string? text)
    {
        if (Phase != SaboteurPhase.Meeting) throw new HubException("Geredet wird in der Krisensitzung");
        if (!me.Awake) throw new HubException("Geister schweigen");
        text = text?.Trim() ?? "";
        if (text.Length == 0) return;
        if (text.Length > SaboteurRules.MaxChatLength) text = text[..SaboteurRules.MaxChatLength];
        _chat.Add(new SaboteurChat(me.Id, text));
        if (_chat.Count > SaboteurRules.MaxChat) _chat.RemoveAt(0);
    }

    /// <summary>Auszählen: wer die meisten Stimmen hat (mehr als jeder andere und als „überspringen“), geht nach Hause.</summary>
    private void EndMeeting(DateTimeOffset now)
    {
        var votes = _players.Where(p => p.Awake && p.Vote is not null).Select(p => p.Vote!).ToList();
        var tally = votes.GroupBy(v => v).Select(g => (Target: g.Key, Count: g.Count())).OrderByDescending(x => x.Count).ToList();
        var top = tally.FirstOrDefault();
        var ejected = top.Target is { Length: > 0 } && (tally.Count == 1 || tally[1].Count < top.Count) ? Find(top.Target) : null;

        _revealVotes = true;
        Phase = SaboteurPhase.Result;
        _phaseEndsAt = now + SaboteurRules.ResultTime;
        if (ejected is null)
        {
            _ejected = null;
            _ejectedWasSaboteur = null;
            Log = top.Count == 0 || top.Target is "" ? "Niemand wird nach Hause geschickt." : "Gleichstand – niemand wird nach Hause geschickt.";
        }
        else
        {
            ejected.Asleep = true;
            _known.Add(ejected.Id);
            _ejected = ejected.Id;
            _ejectedWasSaboteur = ejected.Saboteur;
            var left = _players.Count(p => p.Awake && p.Saboteur);
            Log = ejected.Saboteur
                ? $"{ejected.Name} wird nach Hause geschickt – und war ein Saboteur! 🎉"
                : $"{ejected.Name} wird nach Hause geschickt – war aber kein Saboteur. 😬";
            if (!ejected.Saboteur || left > 0) Log += left == 1 ? " Ein Saboteur ist noch da." : left > 1 ? $" {left} Saboteure sind noch da." : "";
        }
        CheckWin(Log);
    }

    // ---------- intern ----------

    /// <summary>Prüft, ob ein Team gewonnen hat; dann ist das Spiel vorbei.</summary>
    private bool CheckWin(string prefix = "")
    {
        if (Over) return true;
        var saboteurs = _players.Count(p => p.Awake && p.Saboteur);
        var crew = _players.Count(p => p.Awake && !p.Saboteur);
        SaboteurTeam? winner = saboteurs == 0 ? SaboteurTeam.Crew
            : saboteurs >= crew ? SaboteurTeam.Saboteurs
            : Progress >= 1 ? SaboteurTeam.Crew
            : null;
        if (winner is null) return false;
        Winner = winner;
        Phase = SaboteurPhase.Over;
        _phaseEndsAt = null;
        foreach (var p in _players) p.Dx = p.Dy = 0;
        var names = string.Join(", ", _players.Where(p => p.Saboteur).Select(p => p.Name));
        var why = winner == SaboteurTeam.Saboteurs ? "Die Saboteure haben die Rösterei übernommen!"
            : saboteurs == 0 ? "Alle Saboteure sind weg – die Rösterei ist gerettet!"
            : "Alle Aufgaben erledigt – die Rösterei ist gerettet!";
        Log = (prefix.Length > 0 ? prefix + " " : "") + $"{why} (Saboteur: {names})";
        return true;
    }

    private void SetDeadline(DateTimeOffset now)
    {
        Deadline = Phase switch
        {
            SaboteurPhase.Meeting or SaboteurPhase.Result => _phaseEndsAt ?? now,
            SaboteurPhase.Roaming when _players.Any(p => p.Moving) => now + SaboteurRules.Tick,
            SaboteurPhase.Roaming when _players.Any(p => p.ActiveStation is not null) =>
                _players.Where(p => p.ActiveStation is not null).Min(p => p.TaskUntil),
            _ => now + TimeSpan.FromMinutes(10),
        };
    }

    /// <summary>Alle um die Glocke aufstellen; Saboteure müssen erst warten.</summary>
    private void ToSpawn(DateTimeOffset now)
    {
        var active = _players.Where(p => !p.Gone).ToList();
        for (var i = 0; i < active.Count; i++)
        {
            var angle = 2 * Math.PI * i / Math.Max(active.Count, 1);
            var (x, y) = (SaboteurMap.Spawn.X + 1.8 * Math.Cos(angle), SaboteurMap.Spawn.Y + 1.8 * Math.Sin(angle));
            if (!SaboteurRules.Fits(x, y)) (x, y) = SaboteurMap.Spawn;
            active[i].X = Math.Round(x, 3);
            active[i].Y = Math.Round(y, 3);
            active[i].Dx = active[i].Dy = 0;
            active[i].Vent = null;
            active[i].ActiveStation = null;
            active[i].SabotageReadyAt = now + SaboteurRules.FirstCooldown;
        }
        _lastTick = now;
    }

    private void Roaming()
    {
        if (Phase != SaboteurPhase.Roaming)
            throw new HubException(Over ? "Das Spiel ist vorbei" : "Gerade läuft die Krisensitzung");
    }

    private static bool Near(Player p, double x, double y, double range) => SaboteurRules.Distance(p.X, p.Y, x, y) <= range;

    private Player? Find(string id) => _players.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase));

    // ---------- Tests ----------

    /// <summary>Tests: Saboteure festlegen.</summary>
    public void RigSaboteurs(params string[] ids)
    {
        foreach (var p in _players) p.Saboteur = ids.Contains(p.Id, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Tests: jemanden an eine Stelle setzen.</summary>
    public void Place(string id, double x, double y)
    {
        var p = Find(id)!;
        (p.X, p.Y) = (x, y);
    }

    /// <summary>Tests: Aufgaben eines Spielers festlegen.</summary>
    public void RigTasks(string id, params int[] stations)
    {
        var p = Find(id)!;
        p.Tasks.Clear();
        p.Tasks.AddRange(stations.Select(s => (s, false)));
    }

    public (double X, double Y) Position(string id) => Find(id) is { } p ? (p.X, p.Y) : (0, 0);
}
