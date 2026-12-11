using System.Buffers;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;
using CoffeeBuddy.Client.Lan;
using CoffeeBuddy.Client.Rooms;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Logging.Abstractions;
using MQTTnet.Server;

namespace CoffeeBuddy.Client.Tests;

/// <summary>Team-Code: zwei Clients ohne Server über einen MQTT-Broker (hier ein eigener im Testprozess).</summary>
public sealed class TeamNetworkTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cb-team-" + Guid.NewGuid().ToString("N"));
    private readonly ConcurrentBag<byte[]> _seenByBroker = [];
    private MqttServer _broker = null!;
    private DnsEndPoint _endpoint = null!;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        var port = FreePort();
        var factory = new MqttServerFactory();
        _broker = factory.CreateMqttServer(factory.CreateServerOptionsBuilder().WithDefaultEndpoint().WithDefaultEndpointPort(port)
            .WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointBoundIPV6Address(IPAddress.None).Build());
        _broker.InterceptingPublishAsync += e =>
        {
            _seenByBroker.Add(e.ApplicationMessage.Payload.ToArray());
            return Task.CompletedTask;
        };
        await _broker.StartAsync();
        _endpoint = new DnsEndPoint("127.0.0.1", port);
    }

    public async Task DisposeAsync()
    {
        await _broker.StopAsync();
        _broker.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    [Fact]
    public async Task Two_clients_find_each_other_through_the_broker_and_exchange_a_message()
    {
        var code = TeamCode.Generate();
        await using var alice = await TeamUser.Start(_dir, "alice", "Alice", code, [_endpoint]);
        await using var bob = await TeamUser.Start(_dir, "bob", "Bob", code, [_endpoint]);

        await Until(() => Online(alice) == 2 && Online(bob) == 2, "beide sehen sich");
        Assert.True(alice.Network.IsHosting ^ bob.Network.IsHosting, "genau einer ist Gastgeber");

        var received = new TaskCompletionSource<BuddyMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.Connection.MessageReceived += m => received.TrySetResult(m);
        var result = await alice.Connection.SendMessageAsync(["bob"], Emotion.Wave, "Kaffee im Tunnel?");
        Assert.Empty(result.NotReached);
        Assert.Equal("Kaffee im Tunnel?", (await received.Task.WaitAsync(Timeout)).Text);

        // Der Broker sieht nur verschlüsselte Bytes: weder Namen noch Nachricht im Klartext.
        Assert.NotEmpty(_seenByBroker);
        foreach (var payload in _seenByBroker)
        {
            var text = Encoding.UTF8.GetString(payload);
            Assert.DoesNotContain("Kaffee im Tunnel", text);
            Assert.DoesNotContain("Alice", text);
        }
    }

    [Fact]
    public async Task Images_of_maximum_size_go_through_the_tunnel_both_ways()
    {
        var code = TeamCode.Generate();
        await using var alice = await TeamUser.Start(_dir, "alice", "Alice", code, [_endpoint]);
        await using var bob = await TeamUser.Start(_dir, "bob", "Bob", code, [_endpoint]);
        await Until(() => Online(alice) == 2 && Online(bob) == 2, "beide sehen sich");

        // Gastgeber → Gast und Gast → Gastgeber: einer der beiden schickt durch den Tunnel, der andere empfängt durch ihn.
        foreach (var (from, to, toId) in new[] { (alice, bob, "alice"), (bob, alice, "bob") })
        {
            var image = new byte[Images.MaxBytes];
            new Random(toId.Length).NextBytes(image);
            byte[] signature = [0xFF, 0xD8, 0xFF];
            signature.CopyTo(image, 0);
            var received = new TaskCompletionSource<BuddyMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            to.Connection.MessageReceived += m => received.TrySetResult(m);

            var result = await from.Connection.SendMessageAsync([to == bob ? "bob" : "alice"], Emotion.Happy, "Bild", image: image);

            Assert.Empty(result.NotReached);
            Assert.Equal(image, (await received.Task.WaitAsync(TimeSpan.FromSeconds(30))).Image);
        }
    }

    [Fact]
    public async Task When_the_host_quits_the_other_client_takes_over()
    {
        var code = TeamCode.Generate();
        var alice = await TeamUser.Start(_dir, "alice", "Alice", code, [_endpoint]);
        await Until(() => alice.Network.IsHosting, "Alice ist Gastgeberin");
        await using var bob = await TeamUser.Start(_dir, "bob", "Bob", code, [_endpoint]);
        await Until(() => Online(bob) == 2, "Bob sieht Alice");
        Assert.False(bob.Network.IsHosting);

        await alice.DisposeAsync();

        await Until(() => bob.Network.IsHosting, "Bob übernimmt");
        await Until(() => bob.Connection.Status == ConnectionStatus.Connected && Online(bob) == 1, "Bob ist wieder verbunden");
    }

    [Fact]
    public async Task Everyone_sees_who_hosts_and_the_host_sees_itself()
    {
        var code = TeamCode.Generate();
        await using var alice = await TeamUser.Start(_dir, "alice", "Alice", code, [_endpoint]);
        await Until(() => alice.Network.IsHosting, "Alice ist Gastgeberin");
        await using var bob = await TeamUser.Start(_dir, "bob", "Bob", code, [_endpoint]);
        await Until(() => Online(bob) == 2, "Bob sieht Alice");

        var room = SavedRoom.Lobby(TeamCode.Url(code));
        var seenByBob = bob.Connection.ServerOf(room);
        Assert.NotNull(seenByBob);
        Assert.True(seenByBob.Hosted);
        Assert.False(seenByBob.SelfHosting);
        Assert.Equal("Alice", seenByBob.HostName);
        Assert.StartsWith("Gastgeber: Alice", HostTexts.Describe(seenByBob, "1.0.22"));

        var seenByAlice = alice.Connection.ServerOf(room);
        Assert.NotNull(seenByAlice);
        Assert.True(seenByAlice.SelfHosting);
        Assert.StartsWith("Gastgeber: dieser PC", HostTexts.Describe(seenByAlice, "1.0.22"));
    }

    [Fact]
    public async Task Different_codes_on_the_same_broker_do_not_see_each_other()
    {
        await using var alice = await TeamUser.Start(_dir, "alice", "Alice", TeamCode.Generate(), [_endpoint]);
        await using var bob = await TeamUser.Start(_dir, "bob", "Bob", TeamCode.Generate(), [_endpoint]);

        await Task.Delay(3000);
        Assert.True(alice.Network.IsHosting);
        Assert.True(bob.Network.IsHosting);
        Assert.Equal(1, Online(alice));
        Assert.Equal(1, Online(bob));
    }

    [Fact]
    public async Task Unreachable_broker_is_skipped()
    {
        var dead = new DnsEndPoint("127.0.0.1", FreePort());
        await using var alice = await TeamUser.Start(_dir, "alice", "Alice", TeamCode.Generate(), [dead, _endpoint]);
        Assert.Equal("127.0.0.1", alice.Network.Broker);
    }

    [Fact]
    public async Task Host_uses_the_giphy_key_for_gif_search()
    {
        // Ohne Schlüssel: GIFs aus. Mit (hier ungültigem) Schlüssel fragt der Gastgeber Giphy – das schlägt fehl,
        // aber mit einer anderen Meldung: der Schlüssel ist also beim eingebauten Server angekommen.
        await using (var without = await TeamUser.Start(_dir, "alice", "Alice", TeamCode.Generate(), [_endpoint]))
        {
            var error = await Assert.ThrowsAnyAsync<Exception>(() => without.Connection.SearchGifsAsync("kaffee"));
            Assert.Contains("nicht eingerichtet", error.Message);
        }
        await using var with = await TeamUser.Start(_dir, "bob", "Bob", TeamCode.Generate(), [_endpoint], giphyApiKey: "ungueltig");
        var failed = await Assert.ThrowsAnyAsync<Exception>(() => with.Connection.SearchGifsAsync("kaffee"));
        Assert.DoesNotContain("nicht eingerichtet", failed.Message);
    }

    [Fact]
    public void Team_codes_are_normalized_and_validated()
    {
        var code = TeamCode.Generate();
        Assert.Matches("^[A-Z2-9]{4}-[A-Z2-9]{4}-[A-Z2-9]{4}$", code);
        Assert.Equal("K7QM-2XRT-9HWD", TeamCode.Normalize(" k7qm 2xrt-9hwd "));
        Assert.Equal("K7QM-2XRT-9HWD", TeamCode.Normalize("team:K7QM2XRT9HWD"));
        Assert.Null(TeamCode.Normalize("K7QM-2XRT"));     // zu kurz
        Assert.Null(TeamCode.Normalize("K7QM-2XRT-9HW0")); // 0 gibt es nicht
        Assert.Equal("team:K7QM-2XRT-9HWD", RoomApi.CheckUrl("TEAM:k7qm2xrt9hwd"));
        Assert.Throws<RoomApiException>(() => RoomApi.CheckUrl("team:kaputt"));

        // Gleicher Code → gleicher Kanal und Schlüssel; anderer Code → anderer Kanal.
        Assert.Equal(TeamNetwork.Derive("K7QM-2XRT-9HWD").Topic, TeamNetwork.Derive("K7QM-2XRT-9HWD").Topic);
        Assert.NotEqual(TeamNetwork.Derive("K7QM-2XRT-9HWD").Topic, TeamNetwork.Derive("K7QM-2XRT-9HWE").Topic);
    }

    [Fact]
    public async Task RoomApi_accepts_team_codes_but_no_rooms_there()
    {
        var api = new RoomApi();
        var room = await api.ConnectAsync("team:k7qm-2xrt-9hwd");
        Assert.Equal("team:K7QM-2XRT-9HWD", room.ServerUrl);
        Assert.True(room.IsLobby);
        await Assert.ThrowsAsync<RoomApiException>(() => api.JoinAsync(room.ServerUrl, "ABCD"));
        await Assert.ThrowsAsync<RoomApiException>(() => api.CreateAsync(room.ServerUrl, "Büro"));
    }

    [Fact]
    public void RoomsWindow_creates_and_joins_team_codes()
    {
        var cli = new CommandLine("alice", _dir, null, false);
        var s = new AppSettings { ServerUrl = "https://a.example", LobbyActive = true };
        var applied = 0;
        string? clipboard = null;
        var vm = new RoomsViewModel(s, cli, new RoomApi(), isSetup: false)
        {
            ApplyRooms = () => { applied++; return Task.CompletedTask; },
            SetClipboard = t => clipboard = t,
        };

        // „Team-Code“ wählen wechselt noch nicht
        vm.IsTeamSelected = true;
        Assert.False(vm.IsTeam);
        Assert.Equal(0, applied);

        vm.TeamCodeInput = "quatsch";
        vm.JoinTeamCommand.Execute(null);
        Assert.Contains("ungültig", vm.ConnectionError);
        Assert.Equal(0, applied);

        vm.CreateTeamCommand.Execute(null);
        Assert.True(vm.IsTeam);
        Assert.Equal(1, applied);
        Assert.Equal(vm.TeamCodeText, clipboard);
        Assert.Equal(TeamCode.Url(vm.TeamCodeText), AppSettings.Load(_dir, "x").ServerUrl);
        Assert.Equal("Team-Code (ohne Server)", vm.Rooms[0].ServerText);
        Assert.Equal("https://a.example", vm.ServerUrl); // „Raum hinzufügen“ schlägt weiter den echten Server vor

        // Kollege: Code eintippen
        var s2 = new AppSettings { ServerUrl = "lan", LobbyActive = true };
        var vm2 = new RoomsViewModel(s2, new CommandLine("bob", Path.Combine(_dir, "bob"), null, false), new RoomApi(), isSetup: false);
        vm2.TeamCodeInput = vm.TeamCodeText.ToLowerInvariant().Replace("-", " ");
        vm2.JoinTeamCommand.Execute(null);
        Assert.Equal("", vm2.ConnectionError);
        Assert.Equal(s.ServerUrl, s2.ServerUrl);
    }

    [Fact]
    public void Setup_with_team_code_finishes_in_the_lobby()
    {
        var s = new AppSettings { ServerUrl = "" };
        var vm = new RoomsViewModel(s, new CommandLine("alice", _dir, null, false), new RoomApi(), isSetup: true);
        SavedRoom? finished = null;
        vm.Finished += r => finished = r;

        vm.ShowTeamCommand.Execute(null);
        Assert.True(vm.IsTeamSelected);
        vm.TeamCodeInput = "K7QM-2XRT-9HWD";
        vm.JoinTeamCommand.Execute(null);

        Assert.Equal("team:K7QM-2XRT-9HWD", finished?.ServerUrl);
        Assert.True(s.IsTeam);
        Assert.True(s.LobbyActive);
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static int Online(TeamUser user) => user.Buddies.Count(b => b.Online);

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Nicht erreicht: {what}");
            await Task.Delay(50);
        }
    }

    private sealed class TeamUser : IAsyncDisposable
    {
        private readonly Lock _lock = new();
        private readonly TeamNetworks _teams;
        private IReadOnlyList<BuddyInfo> _buddies = [];
        private int _disposed;

        private TeamUser(TeamNetworks teams, TeamNetwork network, RoomConnections connection)
        {
            _teams = teams;
            Network = network;
            Connection = connection;
            connection.BuddiesChanged += b => { lock (_lock) _buddies = b; };
        }

        public TeamNetwork Network { get; }
        public RoomConnections Connection { get; }

        public IReadOnlyList<BuddyInfo> Buddies
        {
            get { lock (_lock) return _buddies; }
        }

        public static async Task<TeamUser> Start(string dir, string id, string name, string code, IReadOnlyList<DnsEndPoint> brokers,
            string giphyApiKey = "")
        {
            var cli = new CommandLine(id, Path.Combine(dir, id), null, false);
            Directory.CreateDirectory(cli.DataDir);
            var settings = new AppSettings { ServerUrl = TeamCode.Url(code), LobbyActive = true, DisplayName = name, GiphyApiKey = giphyApiKey };
            var teams = new TeamNetworks(cli, NullLoggerFactory.Instance, brokers, settings);
            var connection = new RoomConnections(cli, settings, NullLoggerFactory.Instance, lan: null, teams: teams);
            var user = new TeamUser(teams, teams.Get(code), connection);
            await connection.StartAsync(CancellationToken.None);
            await Until(() => connection.Status == ConnectionStatus.Connected, $"{name} verbunden");
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            await Connection.StopAsync(CancellationToken.None);
            await Connection.DisposeAsync();
            await _teams.DisposeAsync();
        }
    }
}
