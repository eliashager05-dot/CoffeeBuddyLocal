using CoffeeBuddy.Client.Rooms;
using Microsoft.AspNetCore.Mvc.Testing;

namespace CoffeeBuddy.Client.Tests;

/// <summary>Raum-Einstellungen, Raum-Fenster und die HTTP-Aufrufe zum Beitreten/Erstellen.</summary>
public sealed class RoomClientTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "cb-room-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void OldTeamKey_BecomesActiveRoom()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(AppSettings.PathFor(_dir), """{ "serverUrl": "https://cb.example/", "teamKey": "alt-schluessel" }""");

        var s = AppSettings.Load(_dir, "Alice");

        Assert.Equal("https://cb.example", s.ServerUrl);
        Assert.True(s.IsConfigured);
        Assert.False(s.LobbyActive);
        Assert.Equal("alt-schluessel", s.ActiveRooms.Single().Code);
        s.Save(_dir);
        Assert.DoesNotContain("teamKey", File.ReadAllText(AppSettings.PathFor(_dir)));
    }

    [Fact]
    public void OldCurrentRoom_BecomesTheOnlyActiveRoom()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(AppSettings.PathFor(_dir), """
            { "serverUrl": "https://a.example", "roomCode": "B-CODE", "roomName": "B",
              "rooms": [ { "serverUrl": "https://a.example", "code": "A-CODE", "name": "A" },
                         { "serverUrl": "https://a.example", "code": "B-CODE", "name": "B" } ] }
            """);

        var s = AppSettings.Load(_dir, "Alice");

        Assert.Equal(["B"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal(["A", "B"], s.Rooms.Select(r => r.Name));
        s.Save(_dir);
        var json = File.ReadAllText(AppSettings.PathFor(_dir));
        Assert.DoesNotContain("roomCode", json);
        Assert.Equal(["B"], AppSettings.Load(_dir, "x").ActiveRooms.Select(r => r.Name));
    }

    [Fact]
    public void ServerOnly_IsConfigured_InLobby()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(AppSettings.PathFor(_dir), """{ "serverUrl": "https://coffeebuddy.example/", "roomCode": "" }""");

        var s = AppSettings.Load(_dir, "Alice");

        Assert.True(s.IsConfigured);
        Assert.True(s.LobbyActive);
        Assert.Equal(["Alle"], s.ActiveRooms.Select(r => r.Name));
        Assert.Empty(s.Rooms);
    }

    [Fact]
    public void SeveralRooms_CanBeActive_AtTheSameTime()
    {
        var s = new AppSettings { ServerUrl = "https://a.example", LobbyActive = true };
        s.SetActive(new SavedRoom("https://a.example/", "AAAA-BBBB-CCCC", "A"), true);
        s.SetActive(new SavedRoom("https://b.example", "DDDD-EEEE-FFFF", "B"), true);
        s.MutedBuddies.Add("bob");

        Assert.Equal(["Alle", "A", "B"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal("Alle, A, B", s.ActiveRoomNames);
        Assert.Equal(["bob"], s.MutedBuddies);

        // derselbe Raum anders geschrieben: kein Duplikat, Name aktualisiert, bleibt aktiv
        s.Remember(new SavedRoom("https://a.example", "aaaabbbbcccc", "A neu"));
        Assert.Equal(["A neu", "B"], s.Rooms.Select(r => r.Name));
        Assert.True(s.IsActive(s.Rooms[0]));

        // verlassen: bleibt gemerkt
        s.SetActive(s.Rooms[0], false);
        s.SetActive(s.LobbyRoom, false);
        Assert.Equal(["B"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal(2, s.Rooms.Count);

        // den letzten aktiven Raum vergessen: zurück nach „Alle“
        s.Forget(s.Rooms[1]);
        Assert.Equal(["Alle"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal(["A neu"], s.Rooms.Select(r => r.Name));
    }

    [Fact]
    public void UseRoom_OnSetup_MakesItTheOnlyActiveRoom()
    {
        var s = new AppSettings { ServerUrl = "" };
        s.UseRoom(new SavedRoom("https://a.example/", "A-CODE", "A"));
        Assert.Equal("https://a.example", s.ServerUrl);
        Assert.Equal(["A"], s.ActiveRooms.Select(r => r.Name));

        s.UseRoom(SavedRoom.Lobby("https://b.example"));
        Assert.Equal(["Alle"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal("https://b.example", s.ActiveRooms[0].ServerUrl);
        Assert.Equal(["A"], s.Rooms.Select(r => r.Name)); // der offene Bereich landet nicht in der Liste
    }

    private CommandLine Cli => new("alice", _dir, null, false);

    private static AppSettings TwoRooms()
    {
        var s = new AppSettings { ServerUrl = "https://a.example", LobbyActive = true };
        s.Remember(new SavedRoom("https://a.example", "A-CODE", "A"));
        s.SetActive(new SavedRoom("https://b.example", "B-CODE", "B"), true);
        return s;
    }

    [Fact]
    public void RoomsWindow_EntersAndExitsRooms_WithoutRestart()
    {
        var s = TwoRooms();
        var applied = 0;
        string? clipboard = null;
        var vm = new RoomsViewModel(s, Cli, new RoomApi(), isSetup: false)
        {
            ApplyRooms = () => { applied++; return Task.CompletedTask; },
            SetClipboard = t => clipboard = t,
            StatusOf = r => r.Name == "B" ? ConnectionStatus.Connected : null,
        };

        Assert.Equal(["Alle", "A", "B"], vm.Rooms.Select(r => r.Name));
        Assert.Equal(["Alle", "B"], vm.Rooms.Where(r => r.IsActive).Select(r => r.Name));
        Assert.Equal("verbunden", vm.Rooms[2].StatusText);
        Assert.Equal("", vm.Rooms[1].StatusText);
        Assert.False(vm.Rooms[0].CanRemove);
        Assert.False(vm.Rooms[0].CanCopy);
        Assert.True(vm.Rooms[0].CanExit);

        vm.CopyCodeCommand.Execute(vm.Rooms[1]);
        Assert.Equal("A-CODE", clipboard);

        // A zusätzlich betreten
        vm.EnterCommand.Execute(vm.Rooms[1]);
        Assert.Equal(1, applied);
        Assert.Equal(["Alle", "A", "B"], AppSettings.Load(_dir, "x").ActiveRooms.Select(r => r.Name));

        // „Alle“ und B verlassen
        vm.ExitCommand.Execute(vm.Rooms[0]);
        vm.ExitCommand.Execute(vm.Rooms[2]);
        Assert.Equal(3, applied);
        Assert.Equal(["A"], AppSettings.Load(_dir, "x").ActiveRooms.Select(r => r.Name));

        // den letzten nicht
        vm.ExitCommand.Execute(vm.Rooms[1]);
        Assert.Equal(3, applied);
        Assert.Contains("mindestens einem Raum", vm.Status);
        Assert.Equal(["A"], s.ActiveRooms.Select(r => r.Name));
    }

    [Fact]
    public void Removing_ActiveRoom_LeavesIt_RemovingLastActive_FallsBackToLobby()
    {
        var s = new AppSettings { ServerUrl = "https://a.example", LobbyActive = false };
        s.Remember(new SavedRoom("https://a.example", "A-CODE", "A"));
        s.SetActive(new SavedRoom("https://b.example", "B-CODE", "B"), true);
        var applied = 0;
        var answer = false;
        var vm = new RoomsViewModel(s, Cli, new RoomApi(), isSetup: false)
        {
            ApplyRooms = () => { applied++; return Task.CompletedTask; },
            Confirm = _ => answer,
        };

        vm.RemoveCommand.Execute(vm.Rooms[1]);
        Assert.Equal(3, vm.Rooms.Count); // abgelehnt

        answer = true;
        vm.RemoveCommand.Execute(vm.Rooms[0]); // „Alle“ lässt sich nicht entfernen
        Assert.Equal(3, vm.Rooms.Count);

        vm.RemoveCommand.Execute(vm.Rooms[1]); // A war nicht aktiv
        Assert.Equal(["Alle", "B"], vm.Rooms.Select(r => r.Name));
        Assert.Equal(0, applied);

        vm.RemoveCommand.Execute(vm.Rooms[1]); // B war der einzige aktive Raum
        Assert.Equal(1, applied);
        var saved = AppSettings.Load(_dir, "x");
        Assert.Equal(["Alle"], saved.ActiveRooms.Select(r => r.Name));
        Assert.Equal("https://a.example", saved.ServerUrl);
    }

    [Fact]
    public async Task Setup_AsksOnlyForServer_AndLandsInLobby()
    {
        await using var server = StartServer();
        var s = new AppSettings { ServerUrl = "" };
        var vm = new RoomsViewModel(s, Cli, new RoomApi(server.Server.CreateHandler()), isSetup: true)
        {
            ServerUrl = server.Server.BaseAddress.ToString(),
        };
        SavedRoom? finished = null;
        vm.Finished += r => finished = r;

        Assert.Empty(vm.Rooms);
        await vm.ConnectAsync();

        Assert.Equal("", vm.Error);
        Assert.True(finished?.IsLobby);
        var saved = AppSettings.Load(_dir, "x");
        Assert.True(saved.IsConfigured);
        Assert.True(saved.LobbyActive);
        Assert.Empty(saved.Rooms);
    }

    [Fact]
    public async Task Setup_ServerWithoutLobby_AsksForCode()
    {
        await using var server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
        {
            b.UseSetting("ConnectionStrings:Db", $"Data Source={Path.Combine(Path.GetTempPath(), "cb-room-" + Guid.NewGuid().ToString("N") + ".db")}");
            b.UseSetting("CoffeeBuddy:OpenLobby", "false");
        });
        var api = new RoomApi(server.Server.CreateHandler());
        var url = server.Server.BaseAddress.ToString();
        var created = await api.CreateAsync(url, "Büro 3");
        var s = new AppSettings { ServerUrl = "" };
        var vm = new RoomsViewModel(s, Cli, api, isSetup: true) { ServerUrl = url };
        SavedRoom? finished = null;
        vm.Finished += r => finished = r;

        await vm.ConnectAsync();
        Assert.True(vm.NeedsCode);
        Assert.Null(finished);

        vm.SetupCode = created.Code;
        await vm.ConnectAsync();
        Assert.Equal("Büro 3", finished?.Name);
        Assert.False(s.LobbyActive);
        Assert.Equal(created.Code, s.ActiveRooms.Single().Code);
    }

    [Fact]
    public async Task Manage_JoinRoom_IsActiveRightAway_NextToTheOthers()
    {
        await using var server = StartServer();
        var url = server.Server.BaseAddress.ToString();
        var api = new RoomApi(server.Server.CreateHandler());
        var created = await api.CreateAsync(url, "Neu");
        var s = TwoRooms();
        var applied = 0;
        var vm = new RoomsViewModel(s, Cli, api, isSetup: false)
        {
            ServerUrl = url,
            Code = created.Code,
            ApplyRooms = () => { applied++; return Task.CompletedTask; },
        };

        await vm.SubmitAsync();

        Assert.Equal(["Alle", "A", "B", "Neu"], vm.Rooms.Select(r => r.Name));
        Assert.Equal(["Alle", "B", "Neu"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal(1, applied);
        Assert.False(vm.AddedCanSwitch);
        Assert.Equal("Raum „Neu“ beigetreten", vm.AddedTitle);
        Assert.Equal("", vm.Code);
    }

    [Fact]
    public async Task Join_WithWrongCode_ShowsError()
    {
        await using var server = StartServer();
        var vm = new RoomsViewModel(new AppSettings(), Cli, new RoomApi(server.Server.CreateHandler()), isSetup: false)
        {
            ServerUrl = server.Server.BaseAddress.ToString(),
            Code = "FALSCH",
        };

        await vm.SubmitAsync();

        Assert.Contains("kennt der Server nicht", vm.Error);
        Assert.False(vm.HasAdded);
    }

    [Fact]
    public async Task Connection_SwitchesLobby_BetweenServerAndLan_RoomsStay()
    {
        await using var server = StartServer();
        var url = AppSettings.NormalizeUrl(server.Server.BaseAddress.ToString());
        var s = TwoRooms();
        var applied = 0;
        var vm = new RoomsViewModel(s, Cli, new RoomApi(server.Server.CreateHandler()), isSetup: false)
        {
            ApplyRooms = () => { applied++; return Task.CompletedTask; },
        };
        Assert.True(vm.IsServerSelected);
        Assert.Equal("https://a.example", vm.ConnectionServerUrl);

        // ins lokale Netzwerk: sofort, ohne Prüfung
        vm.IsLanSelected = true;
        Assert.True(vm.IsLan);
        Assert.Equal(1, applied);
        Assert.Equal(["Alle", "B"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal("Lokales Netzwerk", vm.Rooms[0].ServerText);
        Assert.Equal("https://a.example", vm.ServerUrl); // „Raum hinzufügen“ schlägt keinen „lan“-Server vor
        var saved = AppSettings.Load(_dir, "x");
        Assert.True(saved.IsLan);
        Assert.Equal("https://a.example", saved.LastServerUrl);

        // noch mal „Lokales Netzwerk“: nichts zu tun
        vm.IsLanSelected = true;
        Assert.Equal(1, applied);

        // zurück auf einen Server: erst mit „Verbinden“
        vm.IsServerSelected = true;
        Assert.True(vm.IsLan);
        vm.ConnectionServerUrl = url;
        await vm.ConnectServerAsync();
        Assert.Equal("", vm.ConnectionError);
        Assert.False(vm.IsLan);
        Assert.Equal(2, applied);
        Assert.Equal(url, s.ServerUrl);
        Assert.Equal(["Alle", "B"], s.ActiveRooms.Select(r => r.Name));
        Assert.Equal(url, s.ActiveRooms[0].ServerUrl);
        Assert.Equal(["A", "B"], s.Rooms.Select(r => r.Name));
    }

    [Fact]
    public async Task Connection_UnreachableServer_KeepsLan()
    {
        var s = new AppSettings { ServerUrl = "lan", LobbyActive = true };
        var vm = new RoomsViewModel(s, Cli, new RoomApi(), isSetup: false) { ApplyRooms = () => Task.CompletedTask };
        Assert.True(vm.IsLanSelected);
        Assert.Equal("", vm.ConnectionServerUrl);

        vm.IsServerSelected = true;
        vm.ConnectionServerUrl = "";
        await vm.ConnectServerAsync();

        Assert.NotEqual("", vm.ConnectionError);
        Assert.True(s.IsLan);
    }

    private static WebApplicationFactory<Program> StartServer() =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:Db", $"Data Source={Path.Combine(Path.GetTempPath(), "cb-room-" + Guid.NewGuid().ToString("N") + ".db")}"));

    [Fact]
    public async Task RoomConnections_CanBeDisposedTwice()
    {
        // Beim Beenden entsorgt der DI-Container die Instanz mehrfach (drei Registrierungen).
        var settings = new AppSettings { ServerUrl = "http://localhost:1", LobbyActive = true };
        var connections = new RoomConnections(Cli, settings, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);
        await connections.StartAsync(CancellationToken.None);
        await connections.DisposeAsync();
        await connections.DisposeAsync();
    }

    [Fact]
    public void SavedRoom_IsLobby_IsNotWrittenToSettings()
    {
        var s = new AppSettings();
        s.UseRoom(new SavedRoom("https://a.example", "A-CODE", "A"));
        s.Save(_dir);
        Assert.DoesNotContain("isLobby", File.ReadAllText(AppSettings.PathFor(_dir)));
    }

    [Theory]
    [InlineData("coffee.example.org", "https://coffee.example.org")]
    [InlineData("http://localhost:5080/", "http://localhost:5080")]
    public void CheckUrl_AddsScheme(string input, string expected) => Assert.Equal(expected, RoomApi.CheckUrl(input));

    [Theory]
    [InlineData("")]
    [InlineData("ftp://x")]
    public void CheckUrl_RejectsInvalid(string input) => Assert.Throws<RoomApiException>(() => RoomApi.CheckUrl(input));

    [Fact]
    public async Task RoomApi_CreatesAndJoins_AgainstRealServer()
    {
        await using var server = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            b.UseSetting("ConnectionStrings:Db", $"Data Source={Path.Combine(Path.GetTempPath(), "cb-room-" + Guid.NewGuid().ToString("N") + ".db")}"));
        var api = new RoomApi(server.Server.CreateHandler());
        var url = server.Server.BaseAddress.ToString();

        var created = await api.CreateAsync(url, "Büro 3");
        Assert.Equal("Büro 3", created.Name);

        var joined = await api.JoinAsync(url, created.Code.ToLowerInvariant());
        Assert.Equal("Büro 3", joined.Name);

        var ex = await Assert.ThrowsAsync<RoomApiException>(() => api.JoinAsync(url, "FALSCH"));
        Assert.Contains("kennt der Server nicht", ex.Message);
    }
}
