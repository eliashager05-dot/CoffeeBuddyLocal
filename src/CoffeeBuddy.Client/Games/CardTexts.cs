using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Sichtbare Texte rund um den Kaffeeklatsch (Kartenspiel in der Gruppe).</summary>
public static class CardTexts
{
    public const string Name = "Kaffeeklatsch";
    public const string MenuEntry = "🃏 Kaffeeklatsch …";
    public const string MenuTip = "Spiele mit Leuten aus dem Raum: Ablegespiel, Blackjack gegen den Barista, Durak, Poker, Tic-Tac-Toe oder der Bohnenrausch-Automat.";
    public const string SlotsEntry = "🎰 Bohnenrausch …";
    public const string SlotsTip = "Spielautomat mit Goldenen Bohnen und Freispielen – allein oder mit anderen, um Spaß-Bohnen.";
    public const string TicTacToeEntry = "⭕ Tic-Tac-Toe …";
    public const string SaboteurEntry = "🕵️ Saboteur in der Rösterei …";
    public const string SaboteurTip = "4–10 Leute: Aufgaben erledigen, Saboteure entlarven – oder als Saboteur unentdeckt bleiben.";
    public const string TicTacToeTip = "Drei in einer Reihe – zu zweit, Runde um Runde.";
    public const string LastBean = "☕ Letzte Bohne!";

    /// <summary>Großes Zeichen auf der Karte.</summary>
    public static string Symbol(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => card.Number.ToString(),
        CardKind.Pause => "⏸",
        CardKind.Turn => "⇄",
        CardKind.PlusTwo => "+2",
        CardKind.Wish => "★",
        _ => "+4",
    };

    /// <summary>Kleine Beschriftung unten auf der Karte.</summary>
    public static string Caption(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => card.Sort is { } s ? CardRules.SortName(s) : "",
        CardKind.Pause => "Pause",
        CardKind.Turn => "Kehrt",
        CardKind.PlusTwo => "Shot",
        CardKind.Wish => "Wahl",
        _ => "Vierfach",
    };

    /// <summary>Erklärung als Tooltip.</summary>
    public static string Help(PlayingCard card) => card.Kind switch
    {
        CardKind.Number => CardRules.Name(card),
        CardKind.Pause => $"{CardRules.Name(card)}: der Nächste setzt aus.",
        CardKind.Turn => $"{CardRules.Name(card)}: die Richtung wechselt.",
        CardKind.PlusTwo => $"{CardRules.Name(card)}: der Nächste zieht 2 und setzt aus.",
        CardKind.Wish => "Barista-Wahl: passt immer, du wünschst dir eine Sorte.",
        _ => "Vierfach-Shot: passt immer, du wünschst dir eine Sorte, der Nächste zieht 4 und setzt aus.",
    };

    public static bool IsMe(string userId, string me) => string.Equals(userId, me, StringComparison.OrdinalIgnoreCase);

    public static TableSeat? Seat(CardTableView view, string userId) => view.Seats.FirstOrDefault(s => IsMe(s.UserId, userId));

    public static string NameOf(CardTableView view, string? userId) =>
        userId is null ? "?" : Seat(view, userId)?.DisplayName ?? userId;

    /// <summary>Ich bin eingeladen, habe aber noch nicht zugesagt.</summary>
    public static bool IsInvite(CardTableView view, string me) =>
        view.Phase == TablePhase.Lobby && Seat(view, me) is { Joined: false };

    public static bool MyTurn(CardTableView view, string me) =>
        view.Phase == TablePhase.Playing && view.CurrentId is { } c && IsMe(c, me);

    /// <summary>Benachrichtigung zur Einladung.</summary>
    public static string Invite(CardTableView view, string me)
    {
        var others = view.Seats.Where(s => !IsMe(s.UserId, me) && !IsMe(s.UserId, view.HostId)).Select(s => s.DisplayName).ToList();
        var host = NameOf(view, view.HostId);
        var what = view.Game switch
        {
            CardGame.Blackjack => "zum Blackjack",
            CardGame.Durak => "zu einer Runde Durak",
            CardGame.TicTacToe => "zu Tic-Tac-Toe",
            CardGame.Saboteur => "zur Schicht in der Rösterei",
            CardGame.Slots => "an die Bohnenrausch-Automaten",
            CardGame.Poker => "zu einer Runde Poker",
            _ => $"zum {Name}",
        };
        var tail = view.Game switch
        {
            CardGame.Blackjack => "eine Runde gegen den Barista?",
            CardGame.TicTacToe => "drei in einer Reihe?",
            CardGame.Saboteur => "aber Vorsicht, einer von euch ist ein Saboteur!",
            CardGame.Slots => "wer räumt die meisten Bohnen ab?",
            CardGame.Poker => "Texas Hold'em um Bohnen?",
            _ => "eine Runde Karten?",
        };
        return others.Count == 0
            ? $"{host} lädt dich {what} ein – {tail}"
            : $"{host} lädt dich {what} ein, mit {Join(others)}.";
    }

    /// <summary>Name des Spiels für Auswahl und Fenstertitel.</summary>
    public static string GameName(CardGame game) => CardRules.GameName(game);

    public static string GameHint(CardGame game) => game switch
    {
        CardGame.Blackjack => $"Jeder gegen den Barista: möglichst nah an 21, ohne drüber. Spaß-Bohnen: {BlackjackRules.StartBalance} zum Start, {BlackjackRules.Bet} Einsatz je Runde, Blackjack zahlt 3:2.",
        CardGame.Durak => $"2–{DurakRules.MaxPlayers} Leute, 36 Karten, ein Trumpf. Angreifen, schlagen oder aufnehmen – wer am Ende noch Karten hat, ist der Durak.",
        CardGame.TicTacToe => "Zu zweit: drei in einer Reihe gewinnt. Danach gibt's Revanche, der Spielstand läuft mit.",
        CardGame.Saboteur => $"{SaboteurRules.MinPlayers}–{SaboteurRules.MaxPlayers} Leute laufen durch die Rösterei (WASD/Pfeiltasten) und erledigen Aufgaben. Ein Saboteur macht heimlich Kollegen koffeinfrei und verschwindet durch die Lüftung. Findet ihn in der Krisensitzung!",
        CardGame.Poker => $"Texas Hold'em für {PokerRules.MinPlayers}–{PokerRules.MaxPlayers} Leute: zwei eigene Karten, fünf in der Mitte, die beste Hand aus fünf gewinnt. {PokerRules.StartStack} Spaß-Bohnen zum Start, Blinds {PokerRules.SmallBlind}/{PokerRules.BigBlind}, wer pleite ist, scheidet aus – wer am Ende alle Bohnen hat, gewinnt.",
        CardGame.Slots => $"Spielautomat mit 5 Walzen und 10 Linien – allein oder nebeneinander. Die Goldene Bohne ersetzt alles; ab 3 Bohnen gibt es {SlotRules.FreeSpins} Freispiele mit einem Spezialsymbol, das sich ausbreitet. Gewinne im Risiko verdoppeln. {SlotRules.StartBalance} Spaß-Bohnen zum Start.",
        _ => "Sorte oder Wert ablegen – wer zuerst alle Karten los ist, gewinnt.",
    };

    /// <summary>Wer zugesagt hat (ohne Gastgeber gezählt).</summary>
    public static int Joined(CardTableView view) => view.Seats.Count(s => s.Joined);

    /// <summary>Statuszeile über der Hand.</summary>
    public static string Status(CardTableView view, string me) => view.Phase != TablePhase.Lobby && view.Game != CardGame.Shedding
        ? view.Game switch
        {
            CardGame.Blackjack => BlackjackStatus(view, me),
            CardGame.Durak => DurakStatus(view, me),
            CardGame.Saboteur => SaboteurStatus(view, me),
            CardGame.Slots => SlotStatus(view, me),
            CardGame.Poker => PokerStatus(view, me),
            _ => TicTacToeStatus(view, me),
        }
        : view.Phase switch
    {
        TablePhase.Lobby when IsInvite(view, me) => $"{NameOf(view, view.HostId)} hat dich eingeladen. Machst du mit?",
        TablePhase.Lobby when IsMe(view.HostId, me) => Joined(view) < CardRules.MinPlayersFor(view.Game)
            ? "Warte auf Zusagen …"
            : $"{Joined(view)} von {view.Seats.Count} dabei – los geht's, wenn du willst.",
        TablePhase.Lobby => $"Du bist dabei. Warte, bis {NameOf(view, view.HostId)} startet …",
        TablePhase.Playing when MyTurn(view, me) => view.HasDrawn ? "Du bist dran: ausspielen oder passen." : "Du bist dran!",
        TablePhase.Playing => $"{NameOf(view, view.CurrentId)} ist dran …",
        _ => view.WinnerId is null ? "Das Spiel ist vorbei."
            : IsMe(view.WinnerId, me) ? "🏆 Du gewinnst den Kaffeeklatsch!"
            : $"🏆 {NameOf(view, view.WinnerId)} gewinnt den Kaffeeklatsch.",
    };

    /// <summary>Statuszeile am Blackjack-Tisch.</summary>
    public static string BlackjackStatus(CardTableView view, string me)
    {
        if (view.Phase == TablePhase.Finished || view.Blackjack is not { } bj) return "Der Tisch ist abgeräumt.";
        if (bj.RoundOver)
        {
            var mine = Hand(view, me);
            var result = mine?.Result is { } r ? r switch
            {
                > 0 => $"Du gewinnst {r} Bohnen! ",
                < 0 => $"Du verlierst {-r} Bohnen. ",
                _ => "Unentschieden. ",
            } : "";
            return result + "Gleich wird neu gegeben …";
        }
        if (MyTurn(view, me))
            return Hand(view, me) is { Cards.Count: 2 } ? "Du bist dran: ziehen, bleiben oder verdoppeln?" : "Du bist dran: ziehen oder bleiben?";
        return $"{NameOf(view, view.CurrentId)} ist dran …";
    }

    public static BlackjackHand? Hand(CardTableView view, string userId) =>
        view.Blackjack?.Hands.FirstOrDefault(h => IsMe(h.UserId, userId));

    /// <summary>„17“, „Blackjack!“, „überkauft (24)“, „bleibt bei 18“.</summary>
    public static string HandInfo(BlackjackHand hand) => hand.State switch
    {
        HandState.Blackjack => "Blackjack!",
        HandState.Bust => $"überkauft ({hand.Total})",
        HandState.Stood => $"bleibt bei {hand.Total}",
        _ => hand.Total.ToString(),
    };

    /// <summary>„+10“, „−20“, „±0“</summary>
    public static string Result(int result) => result switch
    {
        > 0 => $"+{result}",
        < 0 => $"−{-result}",
        _ => "±0",
    };

    public static string Beans(int count) => $"{count} Bohnen";

    /// <summary>Barista-Zeile: Summe erst, wenn die verdeckte Karte aufgedeckt ist.</summary>
    public static string DealerInfo(BlackjackView bj) => bj.DealerTotal switch
    {
        null => "Barista",
        > 21 and var t => $"Barista: {t}, überkauft!",
        { } t when bj.Dealer.Count == 2 && t == 21 => "Barista: Blackjack!",
        { } t => $"Barista: {t}",
    };

    // ---------- Durak ----------

    public static string DurakStatus(CardTableView view, string me)
    {
        if (view.Durak is not { } d)
            return view.Phase == TablePhase.Finished ? "Das Spiel ist vorbei." : "";
        if (view.Phase == TablePhase.Finished)
            return d.LoserId is { } loser
                ? IsMe(loser, me) ? "🃏 Du bist der Durak!" : $"🃏 {NameOf(view, loser)} ist der Durak."
                : d.Out.Count >= 2 || view.WinnerId is null ? "Unentschieden – keiner ist der Durak." : "Das Spiel ist vorbei.";
        if (d.Out.Any(o => IsMe(o, me))) return "🏁 Du bist raus – schau zu, wer der Durak wird.";
        var attacker = NameOf(view, d.AttackerId);
        var defender = NameOf(view, d.DefenderId);
        var defending = d.DefenderId is { } def && IsMe(def, me);
        if (d.Table.Count == 0)
            return d.AttackerId is { } a && IsMe(a, me) ? $"Du greifst {defender} an: leg eine Karte." : $"{attacker} greift {(defending ? "dich" : defender)} an …";
        if (d.Table.Any(p => p.Defense is null))
            return defending ? "Schlag die offenen Karten – oder nimm auf." : $"{defender} verteidigt … du kannst passende Werte beilegen.";
        if (defending) return "Alles geschlagen – mal sehen, ob noch etwas beigelegt wird …";
        return d.Done.Any(x => IsMe(x, me)) ? "Du bist fertig – warte auf die anderen …" : "Alles geschlagen – leg passende Werte bei oder sag „Fertig“.";
    }

    /// <summary>Rolle unter dem Namen: „greift an“, „verteidigt“, „fertig ✓“, „🏁 raus“, „🃏 Durak!“.</summary>
    public static string DurakRole(CardTableView view, string userId)
    {
        if (view.Durak is not { } d) return "";
        if (d.LoserId is { } l && IsMe(l, userId)) return "🃏 Durak!";
        if (d.Out.Any(o => IsMe(o, userId))) return d.Out.Count > 0 && IsMe(d.Out[0], userId) ? "🏁 als Erste(r) raus" : "🏁 raus";
        if (d.AttackerId is { } a && IsMe(a, userId)) return "greift an";
        if (d.DefenderId is { } x && IsMe(x, userId)) return "verteidigt";
        if (d.Done.Any(o => IsMe(o, userId))) return "fertig ✓";
        return "";
    }

    // ---------- Einladen ----------

    /// <summary>
    /// Kann man jemanden an den Tisch einladen? Frei und beschäftigt ja (beschäftigt kommt oft automatisch, z. B. im
    /// Discord-Sprachkanal); „Nicht stören“ und abwesend nicht – wie auf dem Server. Abgelaufenes „bis …“ zählt als frei.
    /// </summary>
    public static bool CanInvite(BuddyInfo buddy, DateTimeOffset now) =>
        buddy.Online && (buddy.Presence.Kind is PresenceKind.Free or PresenceKind.Busy || buddy.Presence.Until <= now && buddy.Presence.Kind != PresenceKind.Away);

    /// <summary>Name im Einladungsdialog, mit Grund, wenn man ihn gerade nicht einladen kann: „Mo (nicht stören)“.</summary>
    public static string InviteLabel(BuddyInfo buddy, DateTimeOffset now) =>
        CanInvite(buddy, now) ? buddy.DisplayName
        : buddy.DisplayName + (buddy.Presence.Kind == PresenceKind.Away ? " (abwesend)" : " (nicht stören)");

    // ---------- Poker ----------

    public static PokerSeat? PokerSeat(CardTableView view, string userId) =>
        view.Poker?.Players.FirstOrDefault(p => IsMe(p.UserId, userId));

    public static string PokerStatus(CardTableView view, string me)
    {
        if (view.Poker is not { } p) return view.Phase == TablePhase.Finished ? "Der Pokertisch ist abgeräumt." : "";
        var seat = PokerSeat(view, me);
        if (view.Phase == TablePhase.Finished)
            return view.WinnerId is { } w
                ? IsMe(w, me) ? $"🏆 Gewonnen! Du gehst mit {seat?.Stack ?? 0} Bohnen nach Hause." : $"{NameOf(view, w)} gewinnt das Pokerspiel."
                : "Der Pokertisch ist abgeräumt.";
        if (seat is { Out: true }) return "Du bist pleite und ausgeschieden – schau zu, wer gewinnt.";
        if (p.HandOver)
            return seat is { Won: > 0 } ? $"🏆 Du gewinnst {seat.Won} Bohnen! Gleich kommt die nächste Hand …" : "Gleich kommt die nächste Hand …";
        if (seat is null || seat.Cards.Count == 0) return "Du bist bei der nächsten Hand dabei.";
        if (seat.Folded) return "Du hast gepasst – schau zu, wer gewinnt.";
        if (MyTurn(view, me))
        {
            var toCall = Math.Min(p.CurrentBet - seat.Bet, seat.Stack);
            return toCall > 0 ? $"Du bist dran: {toCall} zum Mitgehen." : "Du bist dran: schieben oder setzen.";
        }
        if (seat.AllIn) return "Du bist all-in – Daumen drücken!";
        return $"{NameOf(view, view.CurrentId)} ist dran …";
    }

    /// <summary>„Preflop“, „Flop“ …</summary>
    public static string StageName(PokerStage stage) => stage switch
    {
        PokerStage.PreFlop => "Vor dem Flop",
        PokerStage.Flop => "Flop",
        PokerStage.Turn => "Turn",
        PokerStage.River => "River",
        _ => "Showdown",
    };

    /// <summary>Was ich gerade in der Hand habe, mit dem Brett: „Paar Damen“.</summary>
    public static string MyPokerHand(PokerView p, string me)
    {
        var seat = p.Players.FirstOrDefault(s => IsMe(s.UserId, me));
        if (seat is null || seat.Cards.Count == 0 || seat.Cards.Any(c => c.Hidden)) return "";
        return PokerRules.Describe(PokerRules.Evaluate([.. seat.Cards, .. p.Board]));
    }

    // ---------- Bohnenrausch ----------

    public static string SlotStatus(CardTableView view, string me)
    {
        if (view.Slots is not { } s) return view.Phase == TablePhase.Finished ? "Die Automaten sind aus." : "";
        if (view.Phase == TablePhase.Finished) return $"Die Automaten sind aus. Du gehst mit {s.Balance} Bohnen nach Hause.";
        if (s.NewBag) return $"Neue Tüte: {SlotRules.StartBalance} Bohnen. Weiter geht's!";
        if (s.Triggered && s.Special is { } special)
            return s.FreeSpinsTotal > SlotRules.FreeSpins && s.FreeSpinsLeft > 0
                ? $"✨ {SlotRules.FreeSpins} Freispiele dazu!"
                : $"✨ {SlotRules.FreeSpins} Freispiele! Spezialsymbol: {SlotRules.Name(special)}";
        if (s.FreeSpinsLeft > 0) return $"Freispiel {s.FreeSpinsTotal - s.FreeSpinsLeft + 1} von {s.FreeSpinsTotal} – bisher {s.FreeWin} Bohnen";
        if (s.FreeSpinsTotal > 0) return $"Freispiele vorbei: {s.FreeWin} Bohnen gewonnen!";
        if (s.GambleWon == false) return "Daneben – der Gewinn ist weg.";
        if (s.Pending > 0)
            return s.GambleWon == true ? $"Richtig! {s.Pending} Bohnen – noch mal oder einsammeln?" : $"Gewinn: {s.Pending} Bohnen – einsammeln oder riskieren?";
        if (s.Spins == 0) return $"Einsatz wählen und drehen (Leertaste). {SlotRules.Lines.Count} Linien, Goldene Bohne ist Joker.";
        return s.Win > 0 ? $"Gewinn: {s.Win} Bohnen" : "Leider nichts – noch mal?";
    }

    /// <summary>Gewinnzeilen zum Nachlesen: „Linie 3: 4× Mokkakanne – 40“.</summary>
    public static IReadOnlyList<string> SlotWins(SlotView s)
    {
        var lines = s.Lines.Select(l => $"Linie {l.Line + 1}: {l.Count}× {SlotRules.Name(l.Symbol)} – {l.Amount}").ToList();
        if (s.ScatterWin > 0) lines.Add($"{s.Grid.Count(g => g == SlotSymbol.GoldenBean)}× Goldene Bohne – {s.ScatterWin}");
        if (s.ExpandedWin > 0 && s.Special is { } sp) lines.Add($"{s.Expanded.Count}× {SlotRules.Name(sp)} ausgebreitet – {s.ExpandedWin}");
        return lines;
    }

    // ---------- Saboteur ----------

    public static string SaboteurStatus(CardTableView view, string me)
    {
        if (view.Saboteur is not { } s) return view.Phase == TablePhase.Finished ? "Die Schicht ist vorbei." : "";
        var asleep = s.Asleep.Any(a => IsMe(a, me));
        switch (s.Phase)
        {
            case SaboteurPhase.Over:
                var mine = s.IAmSaboteur ? SaboteurTeam.Saboteurs : SaboteurTeam.Crew;
                return s.Winner == mine ? "🏆 Ihr habt gewonnen!"
                    : s.Winner == SaboteurTeam.Saboteurs ? "Die Saboteure haben gewonnen." : "Das Team hat gewonnen – die Saboteure sind aufgeflogen.";
            case SaboteurPhase.Meeting:
                return asleep ? "Krisensitzung – als Geist schaust du nur zu."
                    : s.MyVote is null ? "Krisensitzung: redet und stimmt ab!" : "Du hast abgestimmt – warte auf die anderen …";
            case SaboteurPhase.Result:
                return s.Ejected is null ? "Niemand muss nach Hause."
                    : $"{NameOf(view, s.Ejected)} geht nach Hause – {(s.EjectedWasSaboteur == true ? "war ein Saboteur!" : "war kein Saboteur.")}";
            default:
                if (asleep) return s.IAmSaboteur ? "😴 Du bist raus – schau zu, ob dein Team es schafft." : "😴 Du schläfst – als Geist kannst du noch Aufgaben erledigen.";
                if (s.Vent is not null) return "🕳️ Du steckst im Lüftungsschacht.";
                return s.IAmSaboteur ? "🕵️ Du bist Saboteur: mach die anderen koffeinfrei, ohne aufzufliegen."
                    : "☕ Erledige deine Aufgaben – und halte die Augen offen.";
        }
    }

    /// <summary>„Milch aufschäumen (Theke)“</summary>
    public static string TaskName(int station)
    {
        var s = SaboteurMap.Stations[station];
        return SaboteurMap.RoomAt(s.X + 0.5, s.Y + 0.5) is { } room ? $"{s.Name} ({room.Name})" : s.Name;
    }

    public static string ColorName(int color) => SaboteurRules.ColorNames[color % SaboteurRules.ColorNames.Count];

    /// <summary>Wer wie oft gewählt wurde: „Bob: Alice, Carol“; „Überspringen: Erin“.</summary>
    public static IReadOnlyList<string> VoteLines(CardTableView view)
    {
        if (view.Saboteur is not { } s) return [];
        return s.Voted.Where(v => v.Value != "?").GroupBy(v => v.Value)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{(g.Key.Length == 0 ? "Überspringen" : NameOf(view, g.Key))}: {Join(g.Select(v => NameOf(view, v.Key)).ToList())}")
            .ToList();
    }

    // ---------- Tic-Tac-Toe ----------

    public static string Mark(TicTacToeView t, string? userId) =>
        userId is null ? "" : IsMe(t.XId, userId) ? "✕" : IsMe(t.OId, userId) ? "◯" : "";

    public static string TicTacToeStatus(CardTableView view, string me)
    {
        if (view.TicTacToe is not { } t)
            return view.Phase == TablePhase.Finished ? "Das Spiel ist vorbei." : "";
        if (view.Phase == TablePhase.Finished)
            return view.WinnerId is { } w && IsMe(w, me) ? "🏆 Du gewinnst – dein Gegenüber ist gegangen." : "Das Spiel ist vorbei.";
        if (t.RoundOver)
            return (t.RoundWinnerId is { } rw ? IsMe(rw, me) ? "🏆 Du gewinnst die Runde!" : $"{NameOf(view, rw)} gewinnt die Runde."
                : "Unentschieden!") + " Revanche?";
        return MyTurn(view, me) ? $"Du bist dran ({Mark(t, me)})." : $"{NameOf(view, view.CurrentId)} ist dran ({Mark(t, view.CurrentId)}) …";
    }

    /// <summary>„Alice 2 : 1 Bob“ (Spielstand, ich zuerst).</summary>
    public static string Score(CardTableView view, string me)
    {
        if (view.TicTacToe is not { } t) return "";
        var mine = view.Seats.FirstOrDefault(s => IsMe(s.UserId, me)) ?? view.Seats.FirstOrDefault();
        var other = view.Seats.FirstOrDefault(s => !ReferenceEquals(s, mine));
        int Wins(TableSeat? s) => s is null ? 0 : t.Wins.FirstOrDefault(w => IsMe(w.Key, s.UserId)).Value;
        var score = $"{mine?.DisplayName} {Wins(mine)} : {Wins(other)} {other?.DisplayName}";
        return t.Draws > 0 ? $"{score} · {t.Draws}× unentschieden" : score;
    }

    /// <summary>„0:42“</summary>
    public static string Remaining(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        return $"{(int)left.TotalMinutes}:{left.Seconds:00}";
    }

    /// <summary>Info unter dem Namen eines Platzes.</summary>
    public static string SeatInfo(CardTableView view, TableSeat seat) => view.Phase switch
    {
        TablePhase.Lobby => seat.Joined ? "dabei ✓" : "wartet …",
        _ when view.Game == CardGame.Blackjack => Hand(view, seat.UserId) is { } h ? Beans(h.Balance) : "",
        _ when view.Game == CardGame.Poker => PokerSeat(view, seat.UserId) is { } ps
            ? ps.Out ? "ausgeschieden" : Beans(ps.Stack) + (ps.Folded ? " · passt" : ps.AllIn ? " · all-in" : "")
            : "",
        _ when view.Game == CardGame.Slots => view.Slots?.Players.FirstOrDefault(p => IsMe(p.UserId, seat.UserId)) is { } sp
            ? Beans(sp.Balance) + (sp.FreeSpinsLeft > 0 ? " · Freispiele" : "")
            : "",
        _ when view.Game == CardGame.Durak => DurakRole(view, seat.UserId) is { Length: > 0 } role ? $"{Cards(seat.Cards)} · {role}" : Cards(seat.Cards),
        _ when view.Game == CardGame.TicTacToe => view.TicTacToe is { } t
            ? $"{Mark(t, seat.UserId)} · {Wins(t.Wins.FirstOrDefault(w => IsMe(w.Key, seat.UserId)).Value)}".TrimStart(' ', '·')
            : "",
        _ when seat.Called => $"{Cards(seat.Cards)} – {LastBean}",
        _ => Cards(seat.Cards),
    };

    public static string Wins(int count) => count == 1 ? "1 Sieg" : $"{count} Siege";

    public static string Cards(int count) => count == 1 ? "1 Karte" : $"{count} Karten";

    /// <summary>Wer am Tisch fehlt, obwohl ich ihn eingeladen habe (nicht erreichbar oder schon an einem Tisch).</summary>
    public static IReadOnlyList<string> Missing(CardTableView view, IEnumerable<string> invited) =>
        invited.Where(id => Seat(view, id) is null).ToList();

    public static string Join(IReadOnlyList<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " und " + names[^1],
    };
}
