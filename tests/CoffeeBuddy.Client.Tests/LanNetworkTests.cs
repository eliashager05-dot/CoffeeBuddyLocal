using CoffeeBuddy.Client.Lan;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Logging.Abstractions;

namespace CoffeeBuddy.Client.Tests;

/// <summary>
/// Lokales Netzwerk ohne Server, mit echtem UDP und echtem Kestrel auf diesem Rechner: zwei Clients finden sich,
/// einer wird Gastgeber; beendet er sich, übernimmt der andere.
/// </summary>
public sealed class LanNetworkTests : IAsyncLifetime
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cb-lan-" + Guid.NewGuid().ToString("N"));

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_dir);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
        return Task.CompletedTask;
    }

    [Fact]
    public async Task Two_clients_find_each_other_without_a_server_and_exchange_a_message()
    {
        await using var alice = await LanUser.Start(_dir, "alice", "Alice");
        await using var bob = await LanUser.Start(_dir, "bob", "Bob");

        await Until(() => Online(alice) == 2 && Online(bob) == 2, "beide sehen sich");
        Assert.True(alice.Lan.IsHosting ^ bob.Lan.IsHosting, "genau einer ist Gastgeber");

        var received = new TaskCompletionSource<BuddyMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.Connection.MessageReceived += m => received.TrySetResult(m);
        var result = await alice.Connection.SendMessageAsync(["bob"], Emotion.Wave, "Kaffee?");
        Assert.Empty(result.NotReached);
        var message = await received.Task.WaitAsync(Timeout);
        Assert.Equal("Kaffee?", message.Text);

        // Bilder: große Nachrichten in beide Richtungen.
        var image = new byte[Images.MaxBytes];
        new Random(1).NextBytes(image);
        "GIF89a"u8.CopyTo(image);
        var gotImage = new TaskCompletionSource<BuddyMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        alice.Connection.MessageReceived += m => gotImage.TrySetResult(m);
        Assert.Empty((await bob.Connection.SendMessageAsync(["alice"], Emotion.Happy, "", image: image)).NotReached);
        Assert.Equal(image, (await gotImage.Task.WaitAsync(Timeout)).Image);
    }

    [Fact]
    public async Task When_the_host_quits_the_other_client_takes_over()
    {
        var alice = await LanUser.Start(_dir, "alice", "Alice");
        await Until(() => alice.Lan.IsHosting, "Alice ist Gastgeberin");
        await using var bob = await LanUser.Start(_dir, "bob", "Bob");
        await Until(() => Online(bob) == 2, "Bob sieht Alice");
        Assert.False(bob.Lan.IsHosting);

        await alice.DisposeAsync();

        await Until(() => bob.Lan.IsHosting, "Bob übernimmt");
        await Until(() => bob.Connection.Status == ConnectionStatus.Connected && Online(bob) == 1, "Bob ist wieder verbunden");
    }

    [Fact]
    public async Task Switching_to_a_server_hands_hosting_over_to_another_client()
    {
        await using var alice = await LanUser.Start(_dir, "alice", "Alice");
        await Until(() => alice.Lan.IsHosting, "Alice ist Gastgeberin");
        await using var bob = await LanUser.Start(_dir, "bob", "Bob");
        await Until(() => Online(bob) == 2, "Bob sieht Alice");

        alice.Settings.SwitchConnection("http://localhost:1");
        await alice.Connection.ApplyRoomsAsync();

        Assert.False(alice.Lan.IsHosting);
        await Until(() => bob.Lan.IsHosting, "Bob übernimmt");
        await Until(() => bob.Connection.Status == ConnectionStatus.Connected && Online(bob) == 1, "Bob ist wieder verbunden");
    }

    [Fact]
    public async Task Fixed_host_takes_over_and_everyone_reconnects_to_it()
    {
        await using var alice = await LanUser.Start(_dir, "alice", "Alice");
        await Until(() => alice.Lan.IsHosting, "Alice ist Gastgeberin");
        await using var bob = await LanUser.Start(_dir, "bob", "Bob");
        await Until(() => Online(alice) == 2 && Online(bob) == 2, "beide sehen sich");
        Assert.False(bob.Lan.IsHosting);

        bob.Settings.LanHost = true;
        await bob.Lan.PreferenceChangedAsync();

        await Until(() => bob.Lan.IsHosting && !alice.Lan.IsHosting, "Bob ist fester Gastgeber, Alice tritt zurück");
        await Until(() => Online(alice) == 2 && Online(bob) == 2, "beide sehen sich wieder");

        // Startet Alice neu, wird sie nicht wieder Gastgeberin, obwohl Bob jünger ist.
        await alice.DisposeAsync();
        await using var alice2 = await LanUser.Start(_dir, "alice", "Alice");
        await Until(() => Online(alice2) == 2, "Alice sieht Bob");
        Assert.False(alice2.Lan.IsHosting);
        Assert.True(bob.Lan.IsHosting);
    }

    [Fact]
    public void Lan_connections_never_go_through_the_system_proxy()
    {
        var options = new Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions();
        BuddyConnection.BypassProxy(options);

        using var handler = new System.Net.Http.HttpClientHandler();
        Assert.Same(handler, options.HttpMessageHandlerFactory!(handler));
        Assert.False(handler.UseProxy);

        using var ws = new System.Net.WebSockets.ClientWebSocket();
        options.WebSocketConfiguration!(ws.Options);
        Assert.Null(ws.Options.Proxy);
    }

    [Fact]
    public async Task RoomApi_accepts_lan_and_rejects_rooms_with_code_there()
    {
        var api = new RoomApi();
        var room = await api.ConnectAsync(" LAN/ ");
        Assert.Equal(LocalNetwork.ServerUrl, room.ServerUrl);
        Assert.True(room.IsLobby);
        await Assert.ThrowsAsync<RoomApiException>(() => api.JoinAsync("lan", "ABCD"));
        await Assert.ThrowsAsync<RoomApiException>(() => api.CreateAsync("lan", "Büro"));
    }

    private static int Online(LanUser user) => user.Buddies.Count(b => b.Online);

    private static async Task Until(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow + Timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Nicht erreicht: {what}");
            await Task.Delay(50);
        }
    }

    private sealed class LanUser : IAsyncDisposable
    {
        private readonly Lock _lock = new();
        private IReadOnlyList<BuddyInfo> _buddies = [];
        private int _disposed;

        private LanUser(AppSettings settings, LanNetwork lan, RoomConnections connection)
        {
            Settings = settings;
            Lan = lan;
            Connection = connection;
            connection.BuddiesChanged += b => { lock (_lock) _buddies = b; };
        }

        public AppSettings Settings { get; }
        public LanNetwork Lan { get; }
        public RoomConnections Connection { get; }

        public IReadOnlyList<BuddyInfo> Buddies
        {
            get { lock (_lock) return _buddies; }
        }

        public static async Task<LanUser> Start(string dir, string id, string name)
        {
            var cli = new CommandLine(id, Path.Combine(dir, id), null, false);
            Directory.CreateDirectory(cli.DataDir);
            var settings = new AppSettings { ServerUrl = LocalNetwork.ServerUrl, LobbyActive = true, DisplayName = name };
            var lan = new LanNetwork(cli, NullLogger<LanNetwork>.Instance, settings);
            var connection = new RoomConnections(cli, settings, NullLoggerFactory.Instance, lan);
            var user = new LanUser(settings, lan, connection);
            await connection.StartAsync(CancellationToken.None);
            await Until(() => connection.Status == ConnectionStatus.Connected, $"{name} verbunden");
            return user;
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            await Connection.StopAsync(CancellationToken.None);
            await Connection.DisposeAsync();
            await Lan.DisposeAsync();
        }
    }
}
