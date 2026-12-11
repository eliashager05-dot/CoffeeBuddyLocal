using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tests;

internal static class Tables
{
    public static readonly DateTimeOffset Now = new(2026, 12, 10, 9, 0, 0, TimeSpan.Zero);

    public static TableSeat Seat(string id, bool joined = true, int cards = 7, bool called = false, bool catchable = false) =>
        new(id, char.ToUpperInvariant(id[0]) + id[1..], null, joined, cards, called, catchable);

    public static CardTableView View(Guid id, string host, TablePhase phase, TableSeat[] seats, string? current = null,
        IReadOnlyList<PlayingCard>? hand = null, string? winner = null, bool hasDrawn = false) =>
        new(id, host, phase, seats, current, true, new PlayingCard(0, CardKind.Number, BeanSort.Matcha, 7), null, 50,
            hand ?? [], hasDrawn, phase == TablePhase.Finished ? null : Now.AddSeconds(30), "", winner);
}

public sealed class CardTextsTests
{
    private static readonly Guid Id = Guid.NewGuid();

    [Fact]
    public void CardFaces()
    {
        Assert.Equal("7", CardTexts.Symbol(new(0, CardKind.Number, BeanSort.Chai, 7)));
        Assert.Equal("Chai", CardTexts.Caption(new(0, CardKind.Number, BeanSort.Chai, 7)));
        Assert.Equal("+2", CardTexts.Symbol(new(0, CardKind.PlusTwo, BeanSort.Chai)));
        Assert.Equal("+4", CardTexts.Symbol(new(0, CardKind.WishPlusFour)));
        Assert.Equal("Chai-Kaffeepause: der Nächste setzt aus.", CardTexts.Help(new(0, CardKind.Pause, BeanSort.Chai)));
    }

    [Fact]
    public void Invite_BusyCanBeInvited_DoNotDisturbAndAwayNot()
    {
        var now = new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
        BuddyInfo B(PresenceKind kind, DateTimeOffset? until = null, bool online = true) => new("mo", "Mo", new PresenceState(kind, until), online, null);

        Assert.True(CardTexts.CanInvite(B(PresenceKind.Free), now));
        Assert.True(CardTexts.CanInvite(B(PresenceKind.Busy), now));   // z. B. automatisch im Discord-Sprachkanal
        Assert.False(CardTexts.CanInvite(B(PresenceKind.DoNotDisturb), now));
        Assert.True(CardTexts.CanInvite(B(PresenceKind.DoNotDisturb, now.AddMinutes(-1)), now));   // abgelaufen
        Assert.False(CardTexts.CanInvite(B(PresenceKind.Away), now));
        Assert.False(CardTexts.CanInvite(B(PresenceKind.Free, online: false), now));

        Assert.Equal("Mo", CardTexts.InviteLabel(B(PresenceKind.Busy), now));
        Assert.Equal("Mo (nicht stören)", CardTexts.InviteLabel(B(PresenceKind.DoNotDisturb, now.AddHours(1)), now));
        Assert.Equal("Mo (abwesend)", CardTexts.InviteLabel(B(PresenceKind.Away), now));
    }

    [Fact]
    public void Invite_NamesHostAndOthers()
    {
        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false), Tables.Seat("carol", false), Tables.Seat("dave", false)]);
        Assert.True(CardTexts.IsInvite(lobby, "BOB"));
        Assert.False(CardTexts.IsInvite(lobby, "alice"));
        Assert.Equal("Alice lädt dich zum Kaffeeklatsch ein, mit Carol und Dave.", CardTexts.Invite(lobby, "bob"));
        var duo = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]);
        Assert.Equal("Alice lädt dich zum Kaffeeklatsch ein – eine Runde Karten?", CardTexts.Invite(duo, "bob"));
    }

    [Fact]
    public void Status_ForEveryPhase()
    {
        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false), Tables.Seat("carol")]);
        Assert.Equal("2 von 3 dabei – los geht's, wenn du willst.", CardTexts.Status(lobby, "alice"));
        Assert.Equal("Alice hat dich eingeladen. Machst du mit?", CardTexts.Status(lobby, "bob"));
        Assert.Equal("Du bist dabei. Warte, bis Alice startet …", CardTexts.Status(lobby, "carol"));
        var waiting = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]);
        Assert.Equal("Warte auf Zusagen …", CardTexts.Status(waiting, "alice"));

        var playing = Tables.View(Id, "alice", TablePhase.Playing, [Tables.Seat("alice"), Tables.Seat("bob")], current: "bob");
        Assert.Equal("Du bist dran!", CardTexts.Status(playing, "bob"));
        Assert.Equal("Bob ist dran …", CardTexts.Status(playing, "alice"));
        Assert.Equal("Du bist dran: ausspielen oder passen.", CardTexts.Status(playing with { HasDrawn = true }, "bob"));

        var over = Tables.View(Id, "alice", TablePhase.Finished, [Tables.Seat("alice", cards: 0), Tables.Seat("bob")], winner: "alice");
        Assert.Equal("🏆 Du gewinnst den Kaffeeklatsch!", CardTexts.Status(over, "alice"));
        Assert.Equal("🏆 Alice gewinnt den Kaffeeklatsch.", CardTexts.Status(over, "bob"));
    }

    [Fact]
    public void SeatInfo_AndRemaining()
    {
        var playing = Tables.View(Id, "alice", TablePhase.Playing, [Tables.Seat("alice", cards: 1, called: true), Tables.Seat("bob", cards: 5)]);
        Assert.Equal("1 Karte – ☕ Letzte Bohne!", CardTexts.SeatInfo(playing, playing.Seats[0]));
        Assert.Equal("5 Karten", CardTexts.SeatInfo(playing, playing.Seats[1]));
        var lobby = playing with { Phase = TablePhase.Lobby, Seats = [Tables.Seat("alice"), Tables.Seat("bob", false)] };
        Assert.Equal("wartet …", CardTexts.SeatInfo(lobby, lobby.Seats[1]));
        Assert.Equal("0:42", CardTexts.Remaining(TimeSpan.FromSeconds(42.4)));
        Assert.Equal("0:00", CardTexts.Remaining(TimeSpan.FromSeconds(-3)));
        Assert.Equal("Bob, Carol und Dave", CardTexts.Join(["Bob", "Carol", "Dave"]));
    }

    private static FrenchCard F(Suit suit, int rank) => new(0, suit, rank);

    private static CardTableView Blackjack(string? current, bool roundOver, params BlackjackHand[] hands) =>
        Tables.View(Id, "alice", TablePhase.Playing, [Tables.Seat("alice", cards: 2), Tables.Seat("bob", cards: 2)], current: current) with
        {
            Game = CardGame.Blackjack,
            Blackjack = new BlackjackView(
                roundOver ? [F(Suit.Spades, 10), F(Suit.Hearts, 9)] : [F(Suit.Spades, 10), new FrenchCard(-1, Suit.Spades, 0)],
                roundOver ? 19 : null, hands, 3, roundOver),
        };

    [Fact]
    public void Blackjack_Texts()
    {
        var alice = new BlackjackHand("alice", [F(Suit.Hearts, 10), F(Suit.Clubs, 6)], 16, HandState.Playing, 10, 90, null);
        var bob = new BlackjackHand("bob", [F(Suit.Hearts, 1), F(Suit.Clubs, 13)], 21, HandState.Blackjack, 10, 100, null);
        var view = Blackjack("alice", false, alice, bob);

        Assert.Equal("Du bist dran: ziehen, bleiben oder verdoppeln?", CardTexts.Status(view, "alice"));
        Assert.Equal("Alice ist dran …", CardTexts.Status(view, "bob"));
        Assert.Equal("90 Bohnen", CardTexts.SeatInfo(view, view.Seats[0]));
        Assert.Equal("Barista", CardTexts.DealerInfo(view.Blackjack!));
        Assert.Equal("Blackjack!", CardTexts.HandInfo(bob));
        Assert.Equal("16", CardTexts.HandInfo(alice));
        Assert.Equal("überkauft (24)", CardTexts.HandInfo(alice with { Total = 24, State = HandState.Bust }));
        Assert.Equal("bleibt bei 16", CardTexts.HandInfo(alice with { State = HandState.Stood }));
        var three = alice with { Cards = [.. alice.Cards, F(Suit.Spades, 2)], Total = 18 };
        Assert.Equal("Du bist dran: ziehen oder bleiben?", CardTexts.Status(Blackjack("alice", false, three, bob), "alice"));

        var over = Blackjack(null, true, alice with { State = HandState.Stood, Result = -10, Balance = 80 }, bob with { Result = 15, Balance = 115 });
        Assert.Equal("Barista: 19", CardTexts.DealerInfo(over.Blackjack!));
        Assert.Equal("Du verlierst 10 Bohnen. Gleich wird neu gegeben …", CardTexts.Status(over, "alice"));
        Assert.Equal("Du gewinnst 15 Bohnen! Gleich wird neu gegeben …", CardTexts.Status(over, "bob"));
        Assert.Equal("+15", CardTexts.Result(15));
        Assert.Equal("−10", CardTexts.Result(-10));
        Assert.Equal("±0", CardTexts.Result(0));
        Assert.Equal("Der Tisch ist abgeräumt.", CardTexts.Status(over with { Phase = TablePhase.Finished }, "alice"));

        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]) with { Game = CardGame.Blackjack };
        Assert.Equal("Alice lädt dich zum Blackjack ein – eine Runde gegen den Barista?", CardTexts.Invite(lobby, "bob"));
        Assert.Equal("Alice hat dich eingeladen. Machst du mit?", CardTexts.Status(lobby, "bob"));
        Assert.Equal("Blackjack", CardTexts.GameName(CardGame.Blackjack));
        Assert.Contains("3:2", CardTexts.GameHint(CardGame.Blackjack));
    }

    private static CardTableView Durak(DurakView d, TablePhase phase = TablePhase.Playing) =>
        Tables.View(Id, "alice", phase, [Tables.Seat("alice", cards: 3), Tables.Seat("bob", cards: 4), Tables.Seat("carol", cards: 0)],
            current: d.AttackerId) with { Game = CardGame.Durak, Durak = d };

    private static DurakView DurakState(IReadOnlyList<DurakPair> table, string attacker = "alice", string defender = "bob",
        IReadOnlyList<string>? done = null, IReadOnlyList<string>? outs = null, string? loser = null) =>
        new(Suit.Spades, new FrenchCard(1, Suit.Spades, 6), 10, table, attacker, defender, [], done ?? [], outs ?? [], loser, 6);

    [Fact]
    public void Durak_Texts()
    {
        var seven = new FrenchCard(2, Suit.Hearts, 7);
        var nine = new FrenchCard(3, Suit.Hearts, 9);

        var start = Durak(DurakState([]));
        Assert.Equal("Du greifst Bob an: leg eine Karte.", CardTexts.Status(start, "alice"));
        Assert.Equal("Alice greift dich an …", CardTexts.Status(start, "bob"));
        Assert.Equal("Alice greift Bob an …", CardTexts.Status(start, "carol"));
        Assert.Equal("3 Karten · greift an", CardTexts.SeatInfo(start, start.Seats[0]));
        Assert.Equal("4 Karten · verteidigt", CardTexts.SeatInfo(start, start.Seats[1]));

        var open = Durak(DurakState([new DurakPair(seven, null)]));
        Assert.Equal("Schlag die offenen Karten – oder nimm auf.", CardTexts.Status(open, "bob"));
        Assert.Equal("Bob verteidigt … du kannst passende Werte beilegen.", CardTexts.Status(open, "alice"));

        var beaten = Durak(DurakState([new DurakPair(seven, nine)], done: ["carol"]));
        Assert.Equal("Alles geschlagen – leg passende Werte bei oder sag „Fertig“.", CardTexts.Status(beaten, "alice"));
        Assert.Equal("Du bist fertig – warte auf die anderen …", CardTexts.Status(beaten, "carol"));

        var outView = Durak(DurakState([], outs: ["carol"]));
        Assert.Equal("🏁 Du bist raus – schau zu, wer der Durak wird.", CardTexts.Status(outView, "carol"));
        Assert.Equal("0 Karten · 🏁 als Erste(r) raus", CardTexts.SeatInfo(outView, outView.Seats[2]));

        var over = Durak(DurakState([], outs: ["carol", "alice"], loser: "bob"), TablePhase.Finished);
        Assert.Equal("🃏 Du bist der Durak!", CardTexts.Status(over, "bob"));
        Assert.Equal("🃏 Bob ist der Durak.", CardTexts.Status(over, "alice"));
        Assert.Equal("4 Karten · 🃏 Durak!", CardTexts.SeatInfo(over, over.Seats[1]));

        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]) with { Game = CardGame.Durak };
        Assert.Equal("Alice lädt dich zu einer Runde Durak ein – eine Runde Karten?", CardTexts.Invite(lobby, "bob"));
    }

    [Fact]
    public void TicTacToe_Texts()
    {
        var cells = new string?[9];
        cells[4] = "alice";
        var t = new TicTacToeView(cells, "alice", "bob", null, 2, false, null, new Dictionary<string, int> { ["alice"] = 1, ["bob"] = 0 }, 1);
        var view = Tables.View(Id, "alice", TablePhase.Playing, [Tables.Seat("alice", cards: 0), Tables.Seat("bob", cards: 0)], current: "bob")
            with { Game = CardGame.TicTacToe, TicTacToe = t };

        Assert.Equal("Du bist dran (◯).", CardTexts.Status(view, "bob"));
        Assert.Equal("Bob ist dran (◯) …", CardTexts.Status(view, "alice"));
        Assert.Equal("Alice 1 : 0 Bob · 1× unentschieden", CardTexts.Score(view, "alice"));
        Assert.Equal("Bob 0 : 1 Alice · 1× unentschieden", CardTexts.Score(view, "bob"));
        Assert.Equal("✕ · 1 Sieg", CardTexts.SeatInfo(view, view.Seats[0]));
        Assert.Equal("◯ · 0 Siege", CardTexts.SeatInfo(view, view.Seats[1]));

        var won = view with { CurrentId = null, TicTacToe = t with { RoundOver = true, RoundWinnerId = "alice", Line = [0, 4, 8] } };
        Assert.Equal("🏆 Du gewinnst die Runde! Revanche?", CardTexts.Status(won, "alice"));
        Assert.Equal("Alice gewinnt die Runde. Revanche?", CardTexts.Status(won, "bob"));
        Assert.Equal("Unentschieden! Revanche?", CardTexts.Status(view with { TicTacToe = t with { RoundOver = true } }, "bob"));

        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]) with { Game = CardGame.TicTacToe };
        Assert.Equal("Alice lädt dich zu Tic-Tac-Toe ein – drei in einer Reihe?", CardTexts.Invite(lobby, "bob"));
        Assert.Equal("Tic-Tac-Toe", CardTexts.GameName(CardGame.TicTacToe));
    }

    private static SaboteurView Sab(SaboteurPhase phase, bool saboteur = false) => new(
        phase, saboteur,
        [new SaboteurPlayer("alice", 23, 15, 0, false, saboteur), new SaboteurPlayer("bob", 24, 15, 1, false, false)],
        [], [new SaboteurTask(2, true), new SaboteurTask(7, false)], null, 0.25, null, null, true, [], null, null,
        new Dictionary<string, string>(), null, [], null, null, null, null);

    [Fact]
    public void Saboteur_Texts()
    {
        var seats = new[] { Tables.Seat("alice", cards: 0), Tables.Seat("bob", cards: 0), Tables.Seat("carol", cards: 0), Tables.Seat("dave", cards: 0) };
        var view = Tables.View(Id, "alice", TablePhase.Playing, seats) with { Game = CardGame.Saboteur, Saboteur = Sab(SaboteurPhase.Roaming) };

        Assert.Equal("☕ Erledige deine Aufgaben – und halte die Augen offen.", CardTexts.Status(view, "alice"));
        Assert.StartsWith("🕵️ Du bist Saboteur", CardTexts.Status(view with { Saboteur = Sab(SaboteurPhase.Roaming, saboteur: true) }, "alice"));
        Assert.Equal("🕳️ Du steckst im Lüftungsschacht.", CardTexts.Status(view with { Saboteur = Sab(SaboteurPhase.Roaming, true) with { Vent = 3 } }, "alice"));
        Assert.StartsWith("😴 Du schläfst", CardTexts.Status(view with { Saboteur = view.Saboteur! with { Asleep = ["alice"] } }, "alice"));
        Assert.Equal("Milch aufschäumen (Theke)", CardTexts.TaskName(2));
        Assert.Equal("Vorräte zählen (Lager)", CardTexts.TaskName(7));
        Assert.Equal(SaboteurRules.ColorNames[1], CardTexts.ColorName(1));

        var meeting = view with { Saboteur = Sab(SaboteurPhase.Meeting) with { CalledBy = "bob", Found = "carol", Asleep = ["carol"] } };
        Assert.Equal("Krisensitzung: redet und stimmt ab!", CardTexts.Status(meeting, "alice"));
        Assert.Equal("Du hast abgestimmt – warte auf die anderen …", CardTexts.Status(meeting with { Saboteur = meeting.Saboteur! with { MyVote = "" } }, "alice"));
        Assert.Equal("Krisensitzung – als Geist schaust du nur zu.", CardTexts.Status(meeting, "carol"));

        var votes = new Dictionary<string, string> { ["alice"] = "bob", ["dave"] = "bob", ["bob"] = "" };
        var result = view with { Saboteur = Sab(SaboteurPhase.Result) with { Voted = votes, Ejected = "bob", EjectedWasSaboteur = true } };
        Assert.Equal("Bob geht nach Hause – war ein Saboteur!", CardTexts.Status(result, "alice"));
        Assert.Equal(["Bob: Alice und Dave", "Überspringen: Bob"], CardTexts.VoteLines(result));
        Assert.Empty(CardTexts.VoteLines(view with { Saboteur = Sab(SaboteurPhase.Meeting) with { Voted = new Dictionary<string, string> { ["alice"] = "?" } } }));
        Assert.Equal("Niemand muss nach Hause.", CardTexts.Status(view with { Saboteur = Sab(SaboteurPhase.Result) }, "alice"));

        var over = view with { Phase = TablePhase.Finished, Saboteur = Sab(SaboteurPhase.Over) with { Winner = SaboteurTeam.Crew } };
        Assert.Equal("🏆 Ihr habt gewonnen!", CardTexts.Status(over, "alice"));
        Assert.Equal("Die Saboteure haben gewonnen.", CardTexts.Status(over with { Saboteur = over.Saboteur! with { Winner = SaboteurTeam.Saboteurs } }, "alice"));

        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]) with { Game = CardGame.Saboteur };
        Assert.Contains("Saboteur", CardTexts.Invite(lobby, "bob"));
        Assert.Equal("Saboteur", CardTexts.GameName(CardGame.Saboteur));
    }

    private static FrenchCard F(Suit suit, int rank, int id = 0) => new(id, suit, rank);

    private static PokerView Poker(bool handOver = false, int currentBet = 20, params PokerSeat[] players) => new(
        3, PokerStage.Flop, [F(Suit.Hearts, 12, 10), F(Suit.Clubs, 7, 11), F(Suit.Spades, 2, 12)], 60, "bob", "alice", "bob",
        players, currentBet, 40, handOver, []);

    private static PokerSeat PSeat(string id, int bet = 0, bool folded = false, int won = 0, int stack = 980, IReadOnlyList<FrenchCard>? cards = null) =>
        new(id, stack, bet, folded, false, cards ?? [F(Suit.Spades, 0, -1), F(Suit.Spades, 0, -2)], null, won, null, 0);

    [Fact]
    public void Poker_Texts()
    {
        var seats = new[] { Tables.Seat("alice", cards: 2), Tables.Seat("bob", cards: 2) };
        var mine = PSeat("alice", bet: 5, cards: [F(Suit.Diamonds, 12, 1), F(Suit.Hearts, 1, 2)]);
        var view = Tables.View(Id, "alice", TablePhase.Playing, seats, current: "alice") with { Game = CardGame.Poker, Poker = Poker(false, 20, mine, PSeat("bob", 20)) };
        Assert.Equal("Poker", CardTexts.GameName(CardGame.Poker));
        Assert.Equal("Du bist dran: 15 zum Mitgehen.", CardTexts.Status(view, "alice"));
        Assert.Equal("Du bist dran: schieben oder setzen.", CardTexts.Status(view with { Poker = Poker(false, 5, mine, PSeat("bob", 5)) }, "alice"));
        Assert.Equal("Alice ist dran …", CardTexts.Status(view, "bob"));
        Assert.Equal("Du hast gepasst – schau zu, wer gewinnt.", CardTexts.Status(view with { CurrentId = "bob", Poker = Poker(false, 20, mine with { Folded = true }, PSeat("bob", 20)) }, "alice"));
        Assert.Equal("🏆 Du gewinnst 60 Bohnen! Gleich kommt die nächste Hand …",
            CardTexts.Status(view with { CurrentId = null, Poker = Poker(true, 0, mine with { Won = 60 }, PSeat("bob")) }, "alice"));
        Assert.Equal("Paar Damen", CardTexts.MyPokerHand(view.Poker!, "alice"));
        Assert.Equal("", CardTexts.MyPokerHand(view.Poker!, "bob"));   // verdeckt
        Assert.Equal("980 Bohnen · passt", CardTexts.SeatInfo(view with { Poker = Poker(false, 20, mine, PSeat("bob", folded: true)) }, seats[1]));
        Assert.Equal("Flop", CardTexts.StageName(PokerStage.Flop));

        // Turnier: wer pleite ist, scheidet aus und schaut zu
        var busted = PSeat("bob", stack: 0) with { Out = true };
        Assert.Equal("ausgeschieden", CardTexts.SeatInfo(view with { Poker = Poker(false, 20, mine, busted) }, seats[1]));
        Assert.Equal("Du bist pleite und ausgeschieden – schau zu, wer gewinnt.",
            CardTexts.Status(view with { CurrentId = "alice", Poker = Poker(false, 20, mine, busted) }, "bob"));
        var over = view with { Phase = TablePhase.Finished, CurrentId = null, WinnerId = "alice", Poker = Poker(true, 0, mine with { Stack = 2000 }, busted) };
        Assert.Equal("🏆 Gewonnen! Du gehst mit 2000 Bohnen nach Hause.", CardTexts.Status(over, "alice"));
        Assert.Equal("Alice gewinnt das Pokerspiel.", CardTexts.Status(over, "bob"));

        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]) with { Game = CardGame.Poker };
        Assert.Contains("Poker", CardTexts.Invite(lobby, "bob"));
        Assert.Contains("Texas Hold'em", CardTexts.GameHint(CardGame.Poker));
    }

    private static SlotView Slot(int balance = 500, int win = 0, int pending = 0, int spins = 1) => new(
        balance, 1, spins, Enumerable.Repeat(SlotSymbol.Sugar, 15).ToList(), [], 0, null, [], 0, win, 0, 0, 0, false, pending,
        SlotRules.GambleMaxSteps, [], null, false, [new SlotSeatView("alice", balance, win, 0), new SlotSeatView("bob", 620, 40, 3)]);

    [Fact]
    public void Slot_Texts()
    {
        var seats = new[] { Tables.Seat("alice", cards: 0), Tables.Seat("bob", cards: 0) };
        var view = Tables.View(Id, "alice", TablePhase.Playing, seats) with { Game = CardGame.Slots, Slots = Slot(spins: 0) };
        Assert.Equal("Bohnenrausch", CardTexts.GameName(CardGame.Slots));
        Assert.StartsWith("Einsatz wählen und drehen", CardTexts.Status(view, "alice"));
        Assert.Equal("Leider nichts – noch mal?", CardTexts.Status(view with { Slots = Slot() }, "alice"));
        Assert.Equal("Gewinn: 40 Bohnen – einsammeln oder riskieren?", CardTexts.Status(view with { Slots = Slot(win: 40, pending: 40) }, "alice"));
        Assert.Equal("Richtig! 80 Bohnen – noch mal oder einsammeln?",
            CardTexts.Status(view with { Slots = Slot(win: 40, pending: 80) with { GambleCards = [true], GambleWon = true } }, "alice"));
        Assert.Equal("Daneben – der Gewinn ist weg.", CardTexts.Status(view with { Slots = Slot(win: 40) with { GambleCards = [false], GambleWon = false } }, "alice"));
        Assert.Equal("Gewinn: 40 Bohnen", CardTexts.Status(view with { Slots = Slot(win: 40) }, "alice"));

        var triggered = Slot(win: 20) with { Triggered = true, Special = SlotSymbol.MokaPot, FreeSpinsLeft = 10, FreeSpinsTotal = 10 };
        Assert.Equal("✨ 10 Freispiele! Spezialsymbol: Mokkakanne", CardTexts.Status(view with { Slots = triggered }, "alice"));
        var running = triggered with { Triggered = false, FreeSpinsLeft = 7, FreeWin = 120 };
        Assert.Equal("Freispiel 4 von 10 – bisher 120 Bohnen", CardTexts.Status(view with { Slots = running }, "alice"));
        Assert.Equal("Freispiele vorbei: 120 Bohnen gewonnen!", CardTexts.Status(view with { Slots = running with { FreeSpinsLeft = 0 } }, "alice"));
        Assert.StartsWith("Neue Tüte", CardTexts.Status(view with { Slots = Slot() with { NewBag = true } }, "alice"));
        Assert.Equal("Die Automaten sind aus. Du gehst mit 500 Bohnen nach Hause.", CardTexts.Status(view with { Phase = TablePhase.Finished, Slots = Slot() }, "alice"));

        Assert.Equal("620 Bohnen · Freispiele", CardTexts.SeatInfo(view with { Slots = Slot() }, seats[1]));
        var wins = Slot(win: 52) with
        {
            Lines = [new SlotLineWin(2, SlotSymbol.MokaPot, 3, 40)], ScatterWin = 2, Grid = [.. Enumerable.Repeat(SlotSymbol.GoldenBean, 3), .. Enumerable.Repeat(SlotSymbol.Sugar, 12)],
            Special = SlotSymbol.Donut, Expanded = [0, 1, 3], ExpandedWin = 10,
        };
        Assert.Equal(["Linie 3: 3× Mokkakanne – 40", "3× Goldene Bohne – 2", "3× Donut ausgebreitet – 10"], CardTexts.SlotWins(wins));

        var lobby = Tables.View(Id, "alice", TablePhase.Lobby, [Tables.Seat("alice"), Tables.Seat("bob", false)]) with { Game = CardGame.Slots };
        Assert.Contains("Bohnenrausch", CardTexts.Invite(lobby, "bob"));
        Assert.Contains("Freispiele", CardTexts.GameHint(CardGame.Slots));
    }
}

public sealed class CardTablesTests : IDisposable
{
    private readonly RequestsFixture _f = new();
    private readonly CardTables _tables;
    private readonly Guid _id = Guid.NewGuid();

    public CardTablesTests() => _tables = new CardTables(_f.Connection, _f.Directory, _f.Notifier);

    public void Dispose() => _f.Dispose();

    private CardTableView Invite() =>
        Tables.View(_id, "bob", TablePhase.Lobby, [Tables.Seat("bob"), Tables.Seat(_f.Connection.Me.UserId, false)]);

    [Fact]
    public void Views_OpenedOnce_ThenChanged_ClosedByTheServer()
    {
        var opened = new List<CardTableView>();
        var changed = new List<CardTableView>();
        var closed = new List<(Guid, string)>();
        _tables.Opened += opened.Add;
        _tables.Changed += changed.Add;
        _tables.Closed += (id, reason) => closed.Add((id, reason));

        _f.Connection.RaiseCardTable(Invite());
        Assert.Single(opened);
        Assert.Single(_tables.Invites);

        _f.Connection.RaiseCardTable(Invite() with { Log = "Carol ist dabei." });
        Assert.Single(opened);
        Assert.Equal("Carol ist dabei.", Assert.Single(changed).Log);
        Assert.Equal("Carol ist dabei.", _tables.Find(_id)!.Log);

        _f.Connection.RaiseCardTableClosed(_id, "Der Kaffeeklatsch ist nicht zustande gekommen.");
        Assert.Equal([(_id, "Der Kaffeeklatsch ist nicht zustande gekommen.")], closed);
        Assert.Null(_tables.Find(_id));
        _f.Connection.RaiseCardTableClosed(_id, "nochmal");   // unbekannt: nichts
        Assert.Single(closed);
    }

    [Fact]
    public async Task Decline_ClosesTheTableForMe()
    {
        var closed = new List<string>();
        _tables.Closed += (_, reason) => closed.Add(reason);
        _f.Connection.RaiseCardTable(Invite());

        await _tables.AnswerAsync(_id, join: false);

        Assert.Contains($"AnswerCardTable {_id} False", _f.Connection.Calls);
        Assert.Equal([""], closed);
        Assert.Empty(_tables.Invites);
    }

    [Fact]
    public async Task Open_ReportsWhoCannotPlay()
    {
        var opened = new List<CardTableView>();
        _tables.Opened += opened.Add;
        _f.Connection.OpenCardTable = invited => Tables.View(_id, _f.Connection.Me.UserId, TablePhase.Lobby,
            [Tables.Seat(_f.Connection.Me.UserId), Tables.Seat("bob", false)]);

        await _tables.OpenAsync(["bob", "lisa", "otto", _f.Connection.Me.UserId, "BOB"]);

        Assert.Contains("OpenCardTable bob,lisa,otto", _f.Connection.Calls);
        Assert.Single(opened);
        Assert.Equal(("Kaffeeklatsch", "Lisa und Otto können gerade nicht mitspielen."), _f.Notifier.Shown[^1]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync([]));
    }

    [Fact]
    public async Task Moves_GoToTheServer()
    {
        var wish = new PlayingCard(100, CardKind.Wish);
        var seven = new PlayingCard(5, CardKind.Number, BeanSort.Chai, 7);

        await _tables.PlayAsync(_id, seven, BeanSort.Matcha, lastBean: true);   // Wunsch bei Zahl fällt weg
        await _tables.PlayAsync(_id, wish, BeanSort.Matcha, lastBean: false);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.PlayAsync(_id, wish, null, false));
        await _tables.DrawAsync(_id);
        await _tables.PassAsync(_id);
        await _tables.CatchAsync(_id, "bob");
        await _tables.StartAsync(_id);

        Assert.Equal([
            $"PlayCard {_id} 5 - True", $"PlayCard {_id} 100 Matcha False", $"DrawCard {_id}", $"PassTurn {_id}",
            $"CatchLastBean {_id} bob", $"StartCardTable {_id}",
        ], _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
    }

    [Fact]
    public async Task Leave_TellsTheServer_UnlessItIsOver()
    {
        var closed = 0;
        _tables.Closed += (_, _) => closed++;
        _f.Connection.RaiseCardTable(Tables.View(_id, "bob", TablePhase.Playing, [Tables.Seat("bob"), Tables.Seat("alice")], current: "bob"));
        await _tables.LeaveAsync(_id);
        Assert.Contains($"LeaveCardTable {_id}", _f.Connection.Calls);
        Assert.Equal(1, closed);

        var over = Guid.NewGuid();
        _f.Connection.RaiseCardTable(Tables.View(over, "bob", TablePhase.Finished, [Tables.Seat("bob"), Tables.Seat("alice")], winner: "bob"));
        await _tables.LeaveAsync(over);
        Assert.DoesNotContain($"LeaveCardTable {over}", _f.Connection.Calls);
        Assert.Equal(2, closed);
    }

    [Fact]
    public async Task Blackjack_OpenAndMoves_GoToTheServer()
    {
        var view = await _tables.OpenAsync(["bob"], CardGame.Blackjack);
        Assert.Equal(CardGame.Blackjack, view.Game);
        await _tables.BlackjackAsync(_id, BlackjackAction.Hit);
        await _tables.BlackjackAsync(_id, BlackjackAction.NextRound);
        Assert.Equal(["OpenCardTable bob Blackjack", $"BlackjackMove {_id} Hit", $"BlackjackMove {_id} NextRound"],
            _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
    }

    [Fact]
    public async Task DurakAndTicTacToe_MovesGoToTheServer()
    {
        var card = new FrenchCard(7, Suit.Hearts, 9);
        await _tables.DurakAttackAsync(_id, card);
        await _tables.DurakDefendAsync(_id, card, 2);
        await _tables.DurakTakeAsync(_id);
        await _tables.DurakDoneAsync(_id);
        await _tables.TicTacToeAsync(_id, 4);
        await _tables.RematchAsync(_id);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.TicTacToeAsync(_id, 9));
        Assert.Equal([
            $"DurakMove {_id} Attack 7 -1", $"DurakMove {_id} Defend 7 2", $"DurakMove {_id} Take -1 -1", $"DurakMove {_id} Done -1 -1",
            $"TicTacToeMove {_id} 4", $"TicTacToeMove {_id} -1",
        ], _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
    }

    [Fact]
    public async Task Open_PlayerLimitsPerGame()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync(["bob", "lisa"], CardGame.TicTacToe));
        Assert.Contains("zu zweit", ex.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync(["a", "b", "c", "d", "e", "f"], CardGame.Durak));
        await _tables.OpenAsync(["bob"], CardGame.TicTacToe);
        Assert.Contains("OpenCardTable bob TicTacToe", _f.Connection.Calls);
    }

    [Fact]
    public async Task Saboteur_OpenNeedsFourPeople_MovesGoToTheServer()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync(["bob", "lisa"], CardGame.Saboteur));
        Assert.Contains("mindestens 4", ex.Message);
        await _tables.OpenAsync(["bob", "lisa", "max"], CardGame.Saboteur);
        await _tables.SaboteurAsync(_id, new SaboteurMove(SaboteurAction.Move, 1, -1));
        await _tables.SaboteurAsync(_id, new SaboteurMove(SaboteurAction.Vote, Target: "bob"));
        await _tables.SaboteurAsync(_id, new SaboteurMove(SaboteurAction.VentTo, Vent: 3));
        await _tables.SaboteurAsync(_id, new SaboteurMove(SaboteurAction.Chat, Text: "  "));
        await _tables.SaboteurAsync(_id, new SaboteurMove(SaboteurAction.Chat, Text: "Bob war's!"));
        Assert.Equal([
            "OpenCardTable bob,lisa,max Saboteur",
            $"SaboteurMove {_id} Move 1,-1 - -1 -", $"SaboteurMove {_id} Vote 0,0 bob -1 -", $"SaboteurMove {_id} VentTo 0,0 - 3 -",
            $"SaboteurMove {_id} Chat 0,0 - -1 Bob war's!",
        ], _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
    }

    [Fact]
    public async Task Slots_OpenAlone_MovesGoToTheServer()
    {
        await _tables.OpenAsync([], CardGame.Slots);
        await _tables.SpinAsync(_id);
        await _tables.SetSlotBetAsync(_id, 5);
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.SetSlotBetAsync(_id, 3));
        await _tables.GambleAsync(_id, red: true);
        await _tables.GambleAsync(_id, red: false);
        await _tables.CollectAsync(_id);
        Assert.Equal([
            "OpenCardTable  Slots",
            $"SlotMove {_id} Spin 0", $"SlotMove {_id} SetBet 5", $"SlotMove {_id} GambleRed 0", $"SlotMove {_id} GambleBlack 0", $"SlotMove {_id} Collect 0",
        ], _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync([], CardGame.Blackjack));
    }

    [Fact]
    public async Task Poker_OpenAndMoves_GoToTheServer()
    {
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync([], CardGame.Poker));
        await _tables.OpenAsync(["bob", "lisa"], CardGame.Poker);
        await _tables.PokerAsync(_id, new PokerMove(PokerAction.Call));
        await _tables.PokerAsync(_id, new PokerMove(PokerAction.Raise, 60));
        await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.PokerAsync(_id, new PokerMove(PokerAction.Raise)));
        await _tables.PokerAsync(_id, new PokerMove(PokerAction.Fold));
        Assert.Equal([
            "OpenCardTable bob,lisa Poker", $"PokerMove {_id} Call 0", $"PokerMove {_id} Raise 60", $"PokerMove {_id} Fold 0",
        ], _f.Connection.Calls.Where(c => !c.StartsWith("Get")));
    }

    [Fact]
    public async Task OldServer_ErrorIsThrown()
    {
        _f.Connection.CardFailure = new InvalidOperationException("Dieser Server kann noch kein Kaffeeklatsch");
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _tables.OpenAsync(["bob"]));
        Assert.Contains("Kaffeeklatsch", ex.Message);
    }

    [Fact]
    public void Notifications_InviteIsAnnounced_EveryTableGetsAWindow()
    {
        var ui = new FakeTableUi();
        _ = new CardNotifications(_tables, ui, _f.Notifier);

        _f.Connection.RaiseCardTable(Invite());
        _f.Connection.RaiseCardTable(Invite() with { Log = "neu" });
        var mine = Guid.NewGuid();
        _f.Connection.RaiseCardTable(Tables.View(mine, _f.Connection.Me.UserId, TablePhase.Lobby, [Tables.Seat(_f.Connection.Me.UserId), Tables.Seat("bob", false)]));

        Assert.Equal([_id, mine], ui.Opened.Select(v => v.TableId));
        var (title, message) = Assert.Single(_f.Notifier.Shown);
        Assert.Equal("Kaffeeklatsch", title);
        Assert.StartsWith("Bob lädt dich zum Kaffeeklatsch ein", message);
    }

    private sealed class FakeTableUi : ICardTableUi
    {
        public List<CardTableView> Opened { get; } = [];
        public void Open(CardTableView view) => Opened.Add(view);
    }
}

internal sealed class FakeInviteDialog : ICardInviteDialog
{
    public List<IReadOnlyCollection<string>> Shown { get; } = [];
    public void Show(IReadOnlyCollection<string> preselected, CardGame game = CardGame.Shedding)
    {
        Shown.Add(preselected);
        Games.Add(game);
    }

    public List<CardGame> Games { get; } = [];
}
