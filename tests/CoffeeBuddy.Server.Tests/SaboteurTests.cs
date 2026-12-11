using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;

namespace CoffeeBuddy.Server.Tests;

public class SaboteurMapTests
{
    [Fact]
    public void Everything_IsOnTheFloor_AndReachableFromTheBreakRoom()
    {
        // Breitensuche über alle Bodenkacheln ab der Glocke
        var seen = new HashSet<(int, int)>();
        var queue = new Queue<(int X, int Y)>();
        queue.Enqueue(SaboteurMap.Bell);
        seen.Add(SaboteurMap.Bell);
        while (queue.TryDequeue(out var t))
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var n = (t.X + dx, t.Y + dy);
                if (SaboteurMap.Walkable(n.Item1, n.Item2) && seen.Add(n)) queue.Enqueue(n);
            }

        var floor = 0;
        for (var x = 0; x < SaboteurMap.Width; x++)
            for (var y = 0; y < SaboteurMap.Height; y++)
                if (SaboteurMap.Walkable(x, y)) floor++;
        Assert.Equal(floor, seen.Count);   // keine abgeschnittenen Ecken

        // Stationen und Möbel sind fest; an jede Station kommt man heran
        Assert.All(SaboteurMap.Stations, s =>
        {
            Assert.True(SaboteurMap.IsFloor(s.X, s.Y));
            Assert.False(SaboteurMap.Walkable(s.X, s.Y));
            var (fx, fy) = Front(s);
            Assert.Contains(((int)fx, (int)fy), seen);
            Assert.True(SaboteurRules.Distance(fx, fy, s.X + 0.5, s.Y + 0.5) <= SaboteurRules.UseRange);
        });
        Assert.All(SaboteurMap.Props, p =>
        {
            Assert.True(SaboteurMap.IsFloor(p.X, p.Y));
            Assert.DoesNotContain(SaboteurMap.Stations, s => (s.X, s.Y) == (p.X, p.Y));
            Assert.DoesNotContain(SaboteurMap.Vents, v => (v.X, v.Y) == (p.X, p.Y));
            Assert.Equal(!p.Solid, SaboteurMap.Walkable(p.X, p.Y));
        });
        Assert.Equal(SaboteurMap.Props.Count, SaboteurMap.Props.Select(p => (p.X, p.Y)).Distinct().Count());
        Assert.All(SaboteurMap.Vents, v =>
        {
            Assert.Contains((v.X, v.Y), seen);
            Assert.Equal(v.Room, SaboteurMap.RoomAt(v.X + 0.5, v.Y + 0.5)?.Name);
        });
        Assert.Equal("Pausenraum", SaboteurMap.RoomAt(SaboteurMap.Bell.X, SaboteurMap.Bell.Y)?.Name);
        Assert.True(SaboteurRules.Fits(SaboteurMap.Spawn.X, SaboteurMap.Spawn.Y));
        Assert.Equal(SaboteurMap.Stations.Count, SaboteurMap.Stations.Select(s => s.Id).Distinct().Count());
        Assert.All(SaboteurMap.Vents.GroupBy(v => v.Group), g => Assert.True(g.Count() >= 2));
    }

    /// <summary>Ein freier Platz direkt neben der Station (Mitte der Nachbarkachel), von dem aus man sie benutzen kann.</summary>
    public static (double X, double Y) Front(SaboteurStation s) =>
        new[] { (0, 1), (0, -1), (1, 0), (-1, 0) }
            .Select(d => (X: s.X + d.Item1 + 0.5, Y: s.Y + d.Item2 + 0.5))
            .First(p => SaboteurRules.Fits(p.X, p.Y));

    [Fact]
    public void Furniture_BlocksTheWay()
    {
        var s = SaboteurMap.Stations[7];
        var (x, y) = (s.X + 0.5, s.Y + 1.5);
        for (var i = 0; i < 20; i++) (x, y) = SaboteurRules.Step(x, y, 0, -1, 0.1);   // gegen das Regal
        Assert.True(y >= s.Y + 1 + SaboteurRules.Radius - 0.01);
        Assert.True(SaboteurMap.Walkable(SaboteurMap.Bell.X, SaboteurMap.Bell.Y));   // durch den Glockenständer kommt man
    }

    [Fact]
    public void Step_StopsAtWalls_AndSlidesAlong()
    {
        var (x, y) = (SaboteurMap.Spawn.X, SaboteurMap.Spawn.Y);
        for (var i = 0; i < 100; i++) (x, y) = SaboteurRules.Step(x, y, 0, -1, 0.1);   // nach oben in die Wand / den Gang
        Assert.True(SaboteurRules.Fits(x, y));
        Assert.True(y >= 2 + SaboteurRules.Radius - 0.01);

        var (sx, sy) = SaboteurRules.Step(20, 15, 1, 0, 1);
        Assert.Equal(20 + SaboteurRules.Speed, sx, 2);
        Assert.Equal(15, sy, 3);
        var (dx, dy) = SaboteurRules.Step(20, 15, 1, 1, 0.1);
        Assert.Equal(SaboteurRules.Speed * 0.1, SaboteurRules.Distance(20, 15, dx, dy), 2);   // schräg nicht schneller
    }
}

public class SaboteurGameTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);
    private static readonly string[] Five = ["Alice", "Bob", "Carol", "Dave", "Erin"];

    private static SaboteurGame New(params string[] names)
    {
        var seats = (names.Length == 0 ? Five : names).Select(n => new CardTable.Seat(n.ToLowerInvariant(), n, null, true)).ToList();
        var game = new SaboteurGame(seats, new Random(4));
        game.Begin(Now);
        return game;
    }

    /// <summary>Fünf Leute, Alice ist Saboteurin, alle stehen im Pausenraum.</summary>
    private static SaboteurGame Rigged()
    {
        var game = New();
        game.RigSaboteurs("alice");
        return game;
    }

    private static SaboteurMove M(SaboteurAction a, string? target = null, int dx = 0, int dy = 0, int vent = -1, string? text = null) =>
        new(a, dx, dy, target, vent, text);

    [Fact]
    public void Begin_RolesTasksAndSpawn()
    {
        var game = New();
        Assert.Single(game.Saboteurs);
        Assert.Equal(2, New("A", "B", "C", "D", "E", "F", "G").Saboteurs.Count);
        var view = game.View("bob");
        Assert.Equal(SaboteurPhase.Roaming, view.Phase);
        Assert.Equal(SaboteurRules.TasksEach, view.Tasks.Count);
        Assert.Equal(5, view.Players.Count);   // alle stehen nah beieinander
        Assert.All(view.Players, p => Assert.True(SaboteurRules.Fits(p.X, p.Y)));
        Assert.Equal(5, view.Players.Select(p => p.Color).Distinct().Count());
        Assert.Contains("Saboteur", game.Log);
        Assert.Equal(0, view.Progress);
    }

    [Fact]
    public void OnlySaboteursKnowEachOther()
    {
        var game = New("A", "B", "C", "D", "E", "F", "G");
        var (s1, s2) = (game.Saboteurs[0], game.Saboteurs[1]);
        var crew = new[] { "a", "b", "c", "d", "e", "f", "g" }.First(id => id != s1 && id != s2);
        Assert.True(game.View(s1).IAmSaboteur);
        Assert.Equal([s1, s2], game.View(s1).Players.Where(p => p.Saboteur).Select(p => p.UserId).Order());
        Assert.False(game.View(crew).IAmSaboteur);
        Assert.DoesNotContain(game.View(crew).Players, p => p.Saboteur);
        Assert.Null(game.View(crew).SabotageReadyAt);
    }

    [Fact]
    public void Moving_HappensInTicks()
    {
        var game = Rigged();
        var (x, y) = game.Position("bob");
        game.Act("bob", M(SaboteurAction.Move, dx: -1), Now);
        Assert.Equal(Now + SaboteurRules.Tick, game.Deadline);

        game.Timeout(Now + SaboteurRules.Tick);
        var after = game.Position("bob");
        Assert.Equal(x - SaboteurRules.Speed * 0.1, after.X, 2);
        Assert.Equal(y, after.Y, 3);

        game.Act("bob", M(SaboteurAction.Move), Now + 2 * SaboteurRules.Tick);
        Assert.True(game.Deadline > Now + TimeSpan.FromMinutes(1));   // niemand läuft: kein Takt nötig
    }

    [Fact]
    public void Task_TakesThreeSeconds_MovingCancels()
    {
        var game = Rigged();
        game.RigTasks("bob", 7, 0);
        var station = SaboteurMap.Stations[7];
        game.Place("bob", SaboteurMapTests.Front(station).X, SaboteurMapTests.Front(station).Y);
        Assert.Throws<HubException>(() => game.Act("alice", M(SaboteurAction.Task), Now));   // Saboteure tun nur so

        game.Act("bob", M(SaboteurAction.Task), Now);
        Assert.Equal(Now + SaboteurRules.TaskTime, game.View("bob").TaskUntil);
        game.Act("bob", M(SaboteurAction.Move, dx: 1), Now + TimeSpan.FromSeconds(1));
        Assert.Null(game.View("bob").TaskUntil);

        game.Act("bob", M(SaboteurAction.Move), Now + TimeSpan.FromSeconds(1));
        game.Place("bob", SaboteurMapTests.Front(station).X, SaboteurMapTests.Front(station).Y);
        game.Act("bob", M(SaboteurAction.Task), Now + TimeSpan.FromSeconds(2));
        game.Timeout(Now + TimeSpan.FromSeconds(5));
        Assert.True(game.View("bob").Tasks.Single(t => t.Station == 7).Done);
        Assert.True(game.Progress > 0);

        game.Place("bob", SaboteurMap.Spawn.X, SaboteurMap.Spawn.Y);
        Assert.Throws<HubException>(() => game.Act("bob", M(SaboteurAction.Task), Now + TimeSpan.FromSeconds(6)));
    }

    [Fact]
    public void Sabotage_Cooldown_Range_AndWhoSeesWhat()
    {
        var game = Rigged();
        game.Place("alice", 20, 13);
        game.Place("bob", 21, 13);
        game.Place("carol", 3, 3);   // weit weg im Röstraum
        Assert.Throws<HubException>(() => game.Act("bob", M(SaboteurAction.Sabotage, "carol"), Now + TimeSpan.FromSeconds(30)));
        Assert.Throws<HubException>(() => game.Act("alice", M(SaboteurAction.Sabotage, "bob"), Now));   // Abklingzeit
        var later = Now + SaboteurRules.FirstCooldown;
        Assert.Throws<HubException>(() => game.Act("alice", M(SaboteurAction.Sabotage, "carol"), later));   // zu weit

        game.Act("alice", M(SaboteurAction.Sabotage, "bob"), later);
        Assert.Equal(later + SaboteurRules.SabotageCooldown, game.View("alice").SabotageReadyAt);

        // Bob ist Geist: sieht alle; die Lebenden sehen ihn nicht, aber den Schlafenden am Boden
        Assert.Contains("bob", game.View("bob").Asleep);
        Assert.DoesNotContain(game.View("dave").Players, p => p.UserId == "bob");
        Assert.Contains(game.View("dave").Bodies, b => b.UserId == "bob");
        Assert.Empty(game.View("carol").Bodies);                                    // zu weit weg
        Assert.DoesNotContain(game.View("carol").Players, p => p.UserId == "alice");
        Assert.Contains(game.View("bob").Players, p => p.UserId == "carol");
        Assert.DoesNotContain("bob", game.View("dave").Asleep);                    // noch nicht bekannt
        Assert.Throws<HubException>(() => game.Act("bob", M(SaboteurAction.Report), later));
    }

    [Fact]
    public void Report_Meeting_Vote_EjectSaboteur_CrewWins()
    {
        var game = Rigged();
        var t = Now + SaboteurRules.FirstCooldown;
        game.Place("alice", 20, 13);
        game.Place("bob", 21, 13);
        game.Act("alice", M(SaboteurAction.Sabotage, "bob"), t);
        game.Act("dave", M(SaboteurAction.Report), t);

        var view = game.View("carol");
        Assert.Equal(SaboteurPhase.Meeting, view.Phase);
        Assert.Equal("dave", view.CalledBy);
        Assert.Equal("bob", view.Found);
        Assert.Contains("bob", view.Asleep);
        Assert.Equal(t + SaboteurRules.MeetingTime, view.PhaseEndsAt);
        Assert.Throws<HubException>(() => game.Act("bob", M(SaboteurAction.Vote, "alice"), t));   // Geister stimmen nicht

        game.Act("carol", M(SaboteurAction.Chat, text: "  Alice war's! "), t);
        Assert.Equal([new SaboteurChat("carol", "Alice war's!")], game.View("erin").Chat);
        game.Act("carol", M(SaboteurAction.Vote, "alice"), t);
        Assert.Equal("?", game.View("erin").Voted["carol"]);                          // geheim bis zum Schluss
        Assert.Throws<HubException>(() => game.Act("carol", M(SaboteurAction.Vote, "dave"), t));
        game.Act("dave", M(SaboteurAction.Vote, "alice"), t);
        game.Act("erin", M(SaboteurAction.Vote), t);                                   // überspringen
        game.Act("alice", M(SaboteurAction.Vote, "erin"), t);                         // alle haben gestimmt → Ergebnis

        view = game.View("carol");
        Assert.Equal(SaboteurPhase.Over, view.Phase);
        Assert.Equal(SaboteurTeam.Crew, view.Winner);
        Assert.Equal("alice", view.Ejected);
        Assert.True(view.EjectedWasSaboteur);
        Assert.Equal("alice", view.Voted["carol"]);
        Assert.Equal("", view.Voted["erin"]);
        Assert.True(game.Over);
        Assert.Contains("war ein Saboteur", game.Log);
        Assert.Contains("gerettet", game.Log);
        Assert.Contains(view.Players, p => p.UserId == "alice" && p.Saboteur);   // jetzt sehen es alle
    }

    [Fact]
    public void Tie_NobodyGoes_ThenBackToWork()
    {
        var game = Rigged();
        game.Place("carol", SaboteurMap.Bell.X + 0.5, SaboteurMap.Bell.Y + 0.5);
        game.Act("carol", M(SaboteurAction.Bell), Now);
        Assert.False(game.View("carol").BellLeft);
        Assert.Equal("carol", game.View("bob").CalledBy);
        Assert.Null(game.View("bob").Found);

        game.Act("alice", M(SaboteurAction.Vote, "bob"), Now);
        game.Act("bob", M(SaboteurAction.Vote, "alice"), Now);
        Assert.Null(game.Timeout(Now + TimeSpan.FromSeconds(10)));                     // noch Zeit
        Assert.Equal(SaboteurPhase.Meeting, game.Phase);
        game.Timeout(Now + SaboteurRules.MeetingTime);                                // Zeit um: Gleichstand
        Assert.Equal(SaboteurPhase.Result, game.Phase);
        Assert.Null(game.View("bob").Ejected);
        Assert.Contains("Gleichstand", game.Log);

        var back = Now + SaboteurRules.MeetingTime + SaboteurRules.ResultTime;
        game.Timeout(back);
        Assert.Equal(SaboteurPhase.Roaming, game.Phase);
        Assert.Equal(back + SaboteurRules.FirstCooldown, game.View("alice").SabotageReadyAt);
        Assert.Empty(game.View("bob").Voted);
        Assert.Throws<HubException>(() => game.Act("carol", M(SaboteurAction.Bell), back));   // nur einmal
    }

    [Fact]
    public void WrongEject_AndSabotage_UntilSaboteursWin()
    {
        var game = Rigged();
        var t = Now;
        // Krisensitzung: Bob wird zu Unrecht rausgewählt
        game.Place("carol", SaboteurMap.Bell.X + 0.5, SaboteurMap.Bell.Y + 0.5);
        game.Act("carol", M(SaboteurAction.Bell), t);
        foreach (var id in new[] { "alice", "carol", "dave", "erin" }) game.Act(id, M(SaboteurAction.Vote, "bob"), t);
        game.Act("bob", M(SaboteurAction.Vote), t);
        Assert.Equal("bob", game.View("carol").Ejected);
        Assert.False(game.View("carol").EjectedWasSaboteur);
        Assert.Contains("kein Saboteur", game.Log);
        t += SaboteurRules.ResultTime;
        game.Timeout(t);

        // 1 Saboteur gegen 3: einmal koffeinfrei machen → 1 gegen 2; noch einmal → 1 gegen 1 → Saboteure gewinnen
        t += SaboteurRules.FirstCooldown;
        game.Place("alice", 20, 13);
        game.Place("carol", 21, 13);
        game.Act("alice", M(SaboteurAction.Sabotage, "carol"), t);
        Assert.False(game.Over);
        t += SaboteurRules.SabotageCooldown;
        game.Place("dave", 20, 14);
        game.Act("alice", M(SaboteurAction.Sabotage), t);   // ohne Ziel: der Nächste
        Assert.True(game.Over);
        Assert.Equal(SaboteurTeam.Saboteurs, game.Winner);
        Assert.Contains("übernommen", game.Log);
    }

    [Fact]
    public void AllTasksDone_CrewWins()
    {
        var game = Rigged();
        var crew = new[] { "bob", "carol", "dave", "erin" };
        var t = Now;
        foreach (var id in crew)
        {
            game.RigTasks(id, 7);
            var s = SaboteurMap.Stations[7];
            game.Place(id, SaboteurMapTests.Front(s).X, SaboteurMapTests.Front(s).Y);
            game.Act(id, M(SaboteurAction.Task), t);
        }
        game.Timeout(t + SaboteurRules.TaskTime);
        Assert.True(game.Over);
        Assert.Equal(SaboteurTeam.Crew, game.Winner);
        Assert.Equal(1, game.Progress);
        Assert.Contains("Aufgaben erledigt", game.Log);
    }

    [Fact]
    public void Vents_OnlyForSaboteurs_WithinTheirGroup_Hidden()
    {
        var game = Rigged();
        var roast = SaboteurMap.Vents[0];   // Röstraum, Gruppe 0 → Lager
        game.Place("bob", roast.X + 0.5, roast.Y + 0.5);
        Assert.Throws<HubException>(() => game.Act("bob", M(SaboteurAction.VentIn), Now));
        game.Place("alice", roast.X + 0.5, roast.Y + 0.5);
        game.Act("alice", M(SaboteurAction.VentIn), Now);
        Assert.Equal(0, game.View("alice").Vent);
        Assert.DoesNotContain(game.View("bob").Players, p => p.UserId == "alice");   // im Schacht unsichtbar

        Assert.Throws<HubException>(() => game.Act("alice", M(SaboteurAction.VentTo, vent: 2), Now));   // andere Gruppe
        game.Act("alice", M(SaboteurAction.VentTo, vent: 1), Now);
        var lager = SaboteurMap.Vents[1];
        Assert.Equal((lager.X + 0.5, lager.Y + 0.5), game.Position("alice"));
        game.Act("alice", M(SaboteurAction.Move, dx: 1), Now);                        // im Schacht wird nicht gelaufen
        Assert.Equal((lager.X + 0.5, lager.Y + 0.5), game.Position("alice"));
        Assert.Throws<HubException>(() => game.Act("alice", M(SaboteurAction.Sabotage, "bob"), Now + SaboteurRules.FirstCooldown));
        game.Act("alice", M(SaboteurAction.VentOut), Now);
        Assert.Null(game.View("alice").Vent);
    }

    [Fact]
    public void SaboteurLeaves_CrewWins()
    {
        var game = Rigged();
        game.Remove("alice", Now);
        Assert.True(game.Over);
        Assert.Equal(SaboteurTeam.Crew, game.Winner);
        Assert.Contains("verlassen", game.Log);
    }

    [Fact]
    public void MovesDuringAMeeting_AreIgnored()
    {
        var game = Rigged();
        game.Place("carol", SaboteurMap.Bell.X + 0.5, SaboteurMap.Bell.Y + 0.5);
        game.Act("carol", M(SaboteurAction.Bell), Now);
        game.Act("bob", M(SaboteurAction.Move, dx: 1), Now);
        Assert.Equal(Now + SaboteurRules.MeetingTime, game.Deadline);
        Assert.Throws<HubException>(() => game.Act("bob", M(SaboteurAction.Task), Now));
    }
}

public class SaboteurTableTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void NeedsFourPlayers_ViewHasTheMap_NoTurnClock()
    {
        var table = new CardTable(Guid.NewGuid(), "alice", "Alice", null, Now, new Random(2), CardGame.Saboteur);
        foreach (var g in new[] { "bob", "carol" })
        {
            table.Invite(g, g, null);
            table.Answer(g, true);
        }
        var ex = Assert.Throws<HubException>(() => table.Start("alice", Now));
        Assert.Contains("mindestens 4", ex.Message);
        table.Invite("dave", "Dave", null);
        table.Answer("dave", true);
        table.Start("alice", Now);

        var view = table.View("bob");
        Assert.Equal(CardGame.Saboteur, view.Game);
        Assert.NotNull(view.Saboteur);
        Assert.Null(view.TurnEndsAt);
        Assert.Null(view.CurrentId);
        Assert.Throws<HubException>(() => table.Durak("bob", new DurakMove(DurakAction.Take), Now));

        table.Saboteur("bob", new SaboteurMove(SaboteurAction.Move, 1, 0), Now);
        Assert.Equal(Now + SaboteurRules.Tick, table.Deadline);
        Assert.Null(table.Timeout(Now + SaboteurRules.Tick));
        Assert.Equal(TablePhase.Playing, table.Phase);
    }
}
