using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;

namespace CoffeeBuddy.Client.Tests;

/// <summary>
/// In mehreren Räumen gleichzeitig (<see cref="RoomConnections"/>) gegen den echten Server:
/// Alice ist in X und Y, Bob nur in X, Carol nur in Y, Dave in beiden.
/// </summary>
public sealed class MultiRoomTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);
    private const string LegacyKey = "alter-team-schluessel";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cb-multi-" + Guid.NewGuid().ToString("N"));
    private WebApplicationFactory<Program> _server = null!;
    private SavedRoom _x = null!, _y = null!;
    private User _alice = null!, _bob = null!, _carol = null!, _dave = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        _server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Db", $"Data Source={Path.Combine(_dir, "server.db")}");
            b.UseSetting("CoffeeBuddy:TeamKey", LegacyKey); // macht den Team-Raum zum offenen Bereich „Alle“
        });
        var api = new RoomApi(_server.Server.CreateHandler());
        var url = _server.Server.BaseAddress.ToString();
        _x = await api.CreateAsync(url, "X");
        _y = await api.CreateAsync(url, "Y");

        _alice = await User.Start(this, "alice", _x, _y);
        _bob = await User.Start(this, "bob", _x);
        _carol = await User.Start(this, "carol", _y);
        _dave = await User.Start(this, "dave", _x, _y);
        await Until(() => Online(_alice) == "alice,bob,carol,dave", "Alice sieht alle");
    }

    public async Task DisposeAsync()
    {
        foreach (var user in new[] { _alice, _bob, _carol, _dave })
            if (user is not null) await user.DisposeAsync();
        await _server.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string Online(User user) =>
        string.Join(",", user.Directory.Buddies.Where(b => b.Online).Select(b => b.UserId).Order());

    [Fact]
    public void Buddies_FromAllRooms_EachOnce()
    {
        Assert.Equal(4, _alice.Directory.Buddies.Count);
        Assert.Equal("alice,bob,dave", Online(_bob));
        Assert.Equal("alice,carol,dave", Online(_carol));
        Assert.Equal("alice,bob,carol,dave", Online(_dave));
    }

    [Fact]
    public void ServerInfo_KnownPerRoom_OwnServerHasNoHost()
    {
        foreach (var room in new[] { _x, _y })
        {
            var server = _alice.Connection.ServerOf(room);
            Assert.NotNull(server);
            Assert.NotNull(server.Info);
            Assert.False(server.TooOld);
            Assert.False(server.Hosted);
            Assert.False(server.SelfHosting);
            Assert.Null(server.HostName);
        }
        Assert.Null(_bob.Connection.ServerOf(_y));   // Bob ist nicht in Y
    }

    [Fact]
    public async Task RequestToAll_ReachesEveryoneOnce_AndAnswersComeBack()
    {
        var sent = await _alice.Outgoing.SendAsync("coffee", null);
        Assert.Equal(SendStatus.Ok, sent.Status);

        await Until(() => _bob.Incoming.Open.Count == 1 && _carol.Incoming.Open.Count == 1 && _dave.Incoming.Open.Count == 1,
            "alle haben die Anfrage");
        await Task.Delay(300);
        Assert.Single(_dave.Incoming.Open); // in beiden Räumen, trotzdem nur einmal

        // Eine Anfrage nach außen, Zustellstatus aus beiden Räumen
        await Until(() => _alice.Outgoing.Active is [{ Recipients.Count: 3 }], "Alice sieht drei Empfänger");
        var request = _alice.Outgoing.Active.Single();
        Assert.Equal(sent.RequestId, request.Id);

        // Carol (nur in Y) antwortet; die Antwort landet bei derselben Anfrage
        await _carol.Incoming.RespondAsync(_carol.Incoming.Open[0].Id, ResponseKind.Later, 10);
        await Until(() => _alice.Outgoing.Find(request.Id)?.Recipients.Any(r => r.UserId == "carol" && r.Phase == RecipientPhase.Later) == true,
            "Alice sieht Carols Später");
        await _alice.Outgoing.AcceptLaterAsync(request.Id, "carol");
        await Until(() => _alice.Outgoing.Find(request.Id)?.Recipients.Any(r => r.UserId == "carol" && r.Phase == RecipientPhase.Confirmed) == true,
            "Verabredung mit Carol bestätigt");

        await _bob.Incoming.RespondAsync(_bob.Incoming.Open[0].Id, ResponseKind.Accept, null);
        await Until(() => _alice.Outgoing.Find(request.Id)?.Recipients.Any(r => r.UserId == "bob" && r.Phase == RecipientPhase.Accepted) == true,
            "Alice sieht Bobs Zusage");

        // Zurückziehen wirkt in beiden Räumen
        await _alice.Outgoing.WithdrawAsync(request.Id);
        await Until(() => _dave.Incoming.Open.Count == 0, "bei Dave zurückgezogen");
    }

    [Fact]
    public async Task Message_ToBuddiesInDifferentRooms()
    {
        var received = new List<string>();
        _bob.Connection.MessageReceived += m => { lock (received) received.Add("bob:" + m.Text); };
        _carol.Connection.MessageReceived += m => { lock (received) received.Add("carol:" + m.Text); };

        var result = await _alice.Connection.SendMessageAsync(["bob", "carol"], Emotion.Wave, "Hallo");

        Assert.Empty(result.NotReached);
        await Until(() => { lock (received) return received.Count == 2; }, "beide haben die Nachricht");
    }

    [Fact]
    public async Task Message_SameServerRoomTwice_ArrivesOnce()
    {
        // „Alle“ und der Raum mit dem alten Team-Schlüssel sind auf dem Server derselbe Raum.
        var url = _server.Server.BaseAddress.ToString();
        await using var erin = await User.Start(this, "erin", lobby: true, new SavedRoom(url, LegacyKey, "Team"));
        await using var frank = await User.Start(this, "frank", lobby: true);
        await Until(() => Online(frank).Contains("erin"), "Frank sieht Erin");

        var received = new List<Guid>();
        erin.Connection.MessageReceived += m => { lock (received) received.Add(m.Id); };

        await frank.Connection.SendMessageAsync(["erin"], Emotion.Wave, "Hallo");

        await Until(() => { lock (received) return received.Count >= 1; }, "Erin hat die Nachricht");
        await Task.Delay(300);
        lock (received) Assert.Single(received);
    }

    [Fact]
    public async Task Bar_RoundAcrossRooms_ReachesEveryoneOnce()
    {
        var seen = new List<string>();
        foreach (var user in new[] { _alice, _bob, _carol, _dave })
            user.Connection.DrinksServed += orders =>
            {
                lock (seen) seen.AddRange(orders.Select(o => $"{user.Connection.Me.UserId}:{o.ForUserId}"));
            };

        var served = await _alice.Connection.OrderDrinkAsync(Guid.NewGuid(), BarRules.Round, "mate");

        // Eine Runde in X (Alice, Bob, Dave) und in Y (Alice, Carol, Dave), nach außen je Person einmal.
        Assert.Equal(["alice", "bob", "carol", "dave"], served.Select(o => o.ForUserId).Order());
        await Until(() => { lock (seen) return seen.Count(e => e.StartsWith("dave:")) >= 4; }, "Dave sieht die ganze Runde");
        await Task.Delay(300);
        lock (seen)
        {
            Assert.Equal(["dave:alice", "dave:bob", "dave:carol", "dave:dave"], seen.Where(e => e.StartsWith("dave:")).Order());
            Assert.Equal(["bob:alice", "bob:bob", "bob:dave"], seen.Where(e => e.StartsWith("bob:")).Order());
        }

        // Für Carol (nur in Y) geht es über Y; Dave lädt die Bar aus beiden Räumen.
        await Task.Delay(BarRules.Cooldown);
        var gift = Assert.Single(await _alice.Connection.OrderDrinkAsync(Guid.NewGuid(), "carol", "beer"));
        Assert.Equal("beer", gift.DrinkId);
        var bar = await _dave.Connection.GetBarAsync();
        Assert.Equal(["alice:mate", "bob:mate", "carol:beer", "dave:mate"], bar.Select(o => $"{o.ForUserId}:{o.DrinkId}").Order());
    }

    [Fact]
    public async Task Rps_AcrossRooms_AnswerGoesBackThroughTheRightRoom()
    {
        var challenges = new List<RpsChallenge>();
        var results = new List<RpsResult>();
        _carol.Connection.RpsChallengeReceived += c => { lock (challenges) challenges.Add(c); };
        _alice.Connection.RpsResultReceived += r => { lock (results) results.Add(r); };

        // Carol ist nur in Y: die Herausforderung geht über Alices Verbindung zu Y.
        var sent = await _alice.Connection.ChallengeRpsAsync("carol", RpsHand.Paper, "Na?");
        await Until(() => { lock (challenges) return challenges.Count == 1; }, "Carol ist herausgefordert");
        Assert.Equal(sent.Id, challenges[0].Id);
        Assert.Equal("Na?", challenges[0].Text);

        var answer = await _carol.Connection.AnswerRpsAsync(sent.Id, RpsHand.Scissors);
        Assert.Equal("carol", answer.WinnerId);

        await Until(() => { lock (results) return results.Count == 1; }, "Alice kennt das Ergebnis");
        Assert.Equal(RpsHand.Scissors, results[0].OpponentHand);
    }

    [Fact]
    public async Task Mog_AcrossRooms_AnswerGoesBackThroughTheRightRoom()
    {
        var challenges = new List<MogChallenge>();
        var results = new List<MogResult>();
        _carol.Connection.MogChallengeReceived += c => { lock (challenges) challenges.Add(c); };
        _alice.Connection.MogResultReceived += r => { lock (results) results.Add(r); };

        // Carol ist nur in Y: die Herausforderung geht über Alices Verbindung zu Y.
        var sent = await _alice.Connection.ChallengeMogAsync("carol", "Kinn hoch!");
        await Until(() => { lock (challenges) return challenges.Count == 1; }, "Carol ist herausgefordert");
        Assert.Equal(sent.Id, challenges[0].Id);

        var answer = await _carol.Connection.AnswerMogAsync(sent.Id, accept: true);
        Assert.Equal(MogEnd.Played, answer.End);

        await Until(() => { lock (results) return results.Count == 1; }, "Alice kennt das Ergebnis");
        Assert.Equal(answer.OpponentScore, results[0].OpponentScore);
        Assert.Equal(answer.WinnerId, results[0].WinnerId);
    }

    [Fact]
    public async Task MogWithPhotos_AcrossRooms_BothPhotosReachAlice()
    {
        var challenges = new List<MogChallenge>();
        var results = new List<MogResult>();
        _carol.Connection.MogChallengeReceived += c => { lock (challenges) challenges.Add(c); };
        _alice.Connection.MogResultReceived += r => { lock (results) results.Add(r); };
        byte[] alicePhoto = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
        byte[] carolPhoto = [0xFF, 0xD8, 0xFF, 4, 5, 6];

        var sent = await _alice.Connection.ChallengeMogWithImageAsync("carol", "", alicePhoto);
        await Until(() => { lock (challenges) return challenges.Count == 1; }, "Carol ist herausgefordert");
        Assert.Equal(alicePhoto, challenges[0].FromImage);

        var answer = await _carol.Connection.AnswerMogWithImageAsync(sent.Id, carolPhoto);
        Assert.Equal(MogEnd.Played, answer.End);

        await Until(() => { lock (results) return results.Count == 1; }, "Alice kennt das Ergebnis");
        Assert.Equal(alicePhoto, results[0].ChallengerImage);
        Assert.Equal(carolPhoto, results[0].OpponentImage);
    }

    [Fact]
    public async Task CardTable_RunsInTheRoomOfTheInvited_OnlyOnce()
    {
        var alice = new List<CardTableView>();
        var dave = new List<CardTableView>();
        var carol = new List<CardTableView>();
        _alice.Connection.CardTableChanged += v => { lock (alice) alice.Add(v); };
        _dave.Connection.CardTableChanged += v => { lock (dave) dave.Add(v); };
        _carol.Connection.CardTableChanged += v => { lock (carol) carol.Add(v); };

        // Bob (nur X) und Carol (nur Y) sitzen in verschiedenen Räumen: geht nicht
        await Assert.ThrowsAsync<InvalidOperationException>(() => _alice.Connection.OpenCardTableAsync(["bob", "carol"]));

        // Carol und Dave sind beide in Y (Dave auch in X): der Tisch steht in Y, Dave bekommt jede Ansicht nur einmal
        var opened = await _alice.Connection.OpenCardTableAsync(["carol", "dave"]);
        await Until(() => { lock (dave) return dave.Count == 1; }, "Dave ist eingeladen");
        await _dave.Connection.AnswerCardTableAsync(opened.TableId, true);
        await _carol.Connection.AnswerCardTableAsync(opened.TableId, true);
        await _alice.Connection.StartCardTableAsync(opened.TableId);
        await Until(() => { lock (dave) return dave.Any(v => v.Phase == TablePhase.Playing); }, "Das Spiel läuft");

        await Task.Delay(300);
        lock (dave) Assert.Equal(4, dave.Count);   // Einladung, eigene Zusage, Carols Zusage, Start
        lock (carol) Assert.Equal(CardRules.HandSize, carol[^1].Hand.Count);
        await _alice.Connection.LeaveCardTableAsync(opened.TableId);
        await Until(() => { lock (carol) return carol[^1].Seats.Count == 2; }, "Alice ist weg");
    }

    [Fact]
    public async Task Rps_SameServerRoomTwice_ArrivesOnce()
    {
        var url = _server.Server.BaseAddress.ToString();
        await using var erin = await User.Start(this, "erin", lobby: true, new SavedRoom(url, LegacyKey, "Team"));
        await using var frank = await User.Start(this, "frank", lobby: true, new SavedRoom(url, LegacyKey, "Team"));
        await Until(() => Online(frank).Contains("erin"), "Frank sieht Erin");

        var challenges = new List<Guid>();
        var results = new List<Guid>();
        erin.Connection.RpsChallengeReceived += c => { lock (challenges) challenges.Add(c.Id); };
        frank.Connection.RpsResultReceived += r => { lock (results) results.Add(r.ChallengeId); };

        var sent = await frank.Connection.ChallengeRpsAsync("erin", RpsHand.Rock, "");
        await Until(() => { lock (challenges) return challenges.Count >= 1; }, "Erin ist herausgefordert");
        await erin.Connection.AnswerRpsAsync(sent.Id, null);
        await Until(() => { lock (results) return results.Count >= 1; }, "Frank weiß, dass Erin ablehnt");

        await Task.Delay(300);
        lock (challenges) Assert.Single(challenges);
        lock (results) Assert.Single(results);
    }

    [Fact]
    public async Task LeavingARoom_Live_HidesItsBuddies()
    {
        _alice.Settings.SetActive(_y, false);
        await _alice.Connection.ApplyRoomsAsync();

        await Until(() => Online(_alice) == "alice,bob,dave", "Carol ist weg");
        await Until(() => Online(_carol) == "carol,dave", "Carol sieht Alice nicht mehr");
        Assert.Equal(ConnectionStatus.Connected, _alice.Connection.Status);

        _alice.Settings.SetActive(_y, true);
        await _alice.Connection.ApplyRoomsAsync();
        await Until(() => Online(_alice) == "alice,bob,carol,dave", "Carol ist wieder da");
    }

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) Assert.Fail($"Zeitüberschreitung: {what}");
            await Task.Delay(20);
        }
    }

    private sealed class User : IAsyncDisposable
    {
        public RoomConnections Connection { get; private set; } = null!;
        public AppSettings Settings { get; private set; } = null!;
        public BuddyDirectory Directory { get; private set; } = null!;
        public OutgoingRequestStore Outgoing { get; private set; } = null!;
        public IncomingRequestStore Incoming { get; private set; } = null!;

        public static Task<User> Start(MultiRoomTests test, string id, params SavedRoom[] rooms) =>
            Start(test, id, lobby: false, rooms);

        public static async Task<User> Start(MultiRoomTests test, string id, bool lobby, params SavedRoom[] rooms)
        {
            var url = test._server.Server.BaseAddress.ToString();
            var cli = new CommandLine(id, Path.Combine(test._dir, id), null, false);
            var settings = new AppSettings { ServerUrl = url, LobbyActive = lobby, DisplayName = id };
            foreach (var room in rooms) settings.SetActive(room, true);

            var user = new User { Settings = settings };
            var connection = user.Connection = new RoomConnections(cli, settings, NullLoggerFactory.Instance, o =>
            {
                o.HttpMessageHandlerFactory = _ => test._server.Server.CreateHandler();
                o.Transports = HttpTransportType.LongPolling;
            });
            var types = new RequestTypeCatalog(connection, NullLogger<RequestTypeCatalog>.Instance);
            user.Directory = new BuddyDirectory(connection);
            user.Outgoing = new OutgoingRequestStore(connection, types, TimeProvider.System);
            user.Incoming = new IncomingRequestStore(connection, TimeProvider.System);

            await connection.StartAsync(CancellationToken.None);
            await Until(() => connection.Rooms.Count == rooms.Length + (lobby ? 1 : 0) &&connection.Rooms.All(r => r.Status == ConnectionStatus.Connected),
                $"{id} in allen Räumen");
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            await Connection.StopAsync(CancellationToken.None);
            await Connection.DisposeAsync();
            Outgoing.Dispose();
            Incoming.Dispose();
        }
    }
}
