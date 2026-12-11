using System.Collections.Concurrent;
using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeBuddy.Server.Tests;

public class HubFactory : WebApplicationFactory<Program>
{
    public const string Key = "test-key";
    public const string UnlockSecret = "test-unlock-secret";

    /// <summary>Eigene DB-Datei je Factory; eine zweite Factory auf derselben Datei simuliert einen Neustart.</summary>
    public string DbPath { get; init; } = Path.GetTempFileName();

    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        builder.UseSetting("CoffeeBuddy:TeamKey", Key);
        builder.UseSetting("CoffeeBuddy:UnlockSecret", UnlockSecret);
        builder.UseSetting("ConnectionStrings:Db", $"Data Source={DbPath}");
    }
}

public class BuddyHubTests(HubFactory factory) : IClassFixture<HubFactory>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private HubConnection Connect(string? key = HubFactory.Key) =>
        new HubConnectionBuilder()
            .WithUrl(new Uri(factory.Server.BaseAddress, HubRoutes.Buddy), HttpTransportType.LongPolling, o =>
            {
                o.HttpMessageHandlerFactory = _ => factory.Server.CreateHandler();
                if (key is not null)
                    o.Headers[HubRoutes.RoomCodeHeader] = key;
            })
            .AddJsonProtocol(o => CoffeeBuddyJson.Configure(o.PayloadSerializerOptions))
            .Build();

    /// <summary>Sammelt BuddiesChanged und wartet auf die erste Liste, die die Bedingung erfüllt.</summary>
    private sealed class BuddyWatcher
    {
        private readonly ConcurrentQueue<IReadOnlyList<BuddyInfo>> _seen = new();
        private readonly SemaphoreSlim _signal = new(0);

        public BuddyWatcher(HubConnection connection) =>
            connection.On<IReadOnlyList<BuddyInfo>>(nameof(IBuddyClient.BuddiesChanged), b =>
            {
                _seen.Enqueue(b);
                _signal.Release();
            });

        public async Task<IReadOnlyList<BuddyInfo>> WaitFor(Func<IReadOnlyList<BuddyInfo>, bool> predicate)
        {
            using var cts = new CancellationTokenSource(Timeout);
            while (true)
            {
                while (_seen.TryDequeue(out var list))
                    if (predicate(list))
                        return list;
                await _signal.WaitAsync(cts.Token);
            }
        }
    }

    [Fact]
    public async Task Health_ReturnsOk()
    {
        var response = await factory.CreateClient().GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("wrong-key")]
    public async Task Connect_WithoutValidKey_IsRejectedWith401(string? key)
    {
        await using var connection = Connect(key);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => connection.StartAsync());

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, ex.StatusCode);
    }

    [Fact]
    public async Task Negotiate_WithKeyInQuery_IsAccepted()
    {
        var response = await factory.CreateClient().PostAsync($"{HubRoutes.Buddy}/negotiate?negotiateVersion=1&key={HubFactory.Key}", null);
        Assert.Equal(System.Net.HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Ping_WithKey_ReturnsPong()
    {
        await using var connection = Connect();
        await connection.StartAsync();

        var pong = await connection.InvokeAsync<string>(nameof(IBuddyHub.Ping));

        Assert.StartsWith("pong ", pong);
        Assert.True(DateTimeOffset.TryParse(pong["pong ".Length..], out _));
    }

    [Fact]
    public async Task GetServerInfo_OwnServer_HasNoHostName()
    {
        await using var connection = Connect();
        await connection.StartAsync();

        var info = await connection.InvokeAsync<ServerInfo>(nameof(IBuddyHub.GetServerInfo));

        Assert.Null(info.HostName);
        Assert.Equal(AppVersion.Of(typeof(BuddyHub).Assembly), info.Version);
    }

    [Fact]
    public async Task GetServerInfo_HostedByAClient_NamesTheHost()
    {
        await using var hosted = new HubFactory();
        var server = hosted.WithWebHostBuilder(b => b.UseSetting("CoffeeBuddy:HostName", " Elias "));
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(server.Server.BaseAddress, HubRoutes.Buddy), HttpTransportType.LongPolling, o =>
            {
                o.HttpMessageHandlerFactory = _ => server.Server.CreateHandler();
                o.Headers[HubRoutes.RoomCodeHeader] = HubFactory.Key;
            })
            .AddJsonProtocol(o => CoffeeBuddyJson.Configure(o.PayloadSerializerOptions))
            .Build();
        await connection.StartAsync();

        var info = await connection.InvokeAsync<ServerInfo>(nameof(IBuddyHub.GetServerInfo));

        Assert.Equal("Elias", info.HostName);
    }

    [Fact]
    public async Task GetRequestTypes_ReturnsDefaults()
    {
        await using var connection = Connect();
        await connection.StartAsync();

        var types = await connection.InvokeAsync<IReadOnlyList<RequestType>>(nameof(IBuddyHub.GetRequestTypes));

        Assert.Equal(RequestType.Defaults, types);
    }

    [Fact]
    public async Task SetPresence_WithoutJoin_Fails()
    {
        await using var connection = Connect();
        await connection.StartAsync();

        var ex = await Assert.ThrowsAsync<HubException>(() =>
            connection.InvokeAsync(nameof(IBuddyHub.SetPresence), new PresenceState(PresenceKind.Busy, null)));

        Assert.Contains("Nicht angemeldet", ex.Message);
    }

    [Fact]
    public async Task TwoClients_SeeEachOther_PresenceIsBroadcast_AndDisconnectGoesOffline()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var aliceWatch = new BuddyWatcher(alice);
        await alice.StartAsync();
        await bob.StartAsync();

        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-t", "Alice"));
        var joined = await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-t", "Bob"));

        Assert.Contains(joined, b => b.UserId == "alice-t" && b.Online);
        await aliceWatch.WaitFor(l => l.Any(b => b.UserId == "bob-t" && b.Online));

        await bob.InvokeAsync(nameof(IBuddyHub.SetPresence), new PresenceState(PresenceKind.Busy, null));
        await aliceWatch.WaitFor(l => l.Any(b => b.UserId == "bob-t" && b.Presence.Kind == PresenceKind.Busy));

        await bob.StopAsync();
        await aliceWatch.WaitFor(l => l.Any(b => b.UserId == "bob-t" && !b.Online));
    }

    [Fact]
    public async Task SendImageMessage_LargeImage_ReachesRecipient()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var received = new TaskCompletionSource<BuddyMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.On<BuddyMessage>(nameof(IBuddyClient.ReceiveMessage), m => received.TrySetResult(m));
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-i", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-i", "Bob"));

        Assert.Equal(Images.MaxBytes, await alice.InvokeAsync<int>(nameof(IBuddyHub.GetImageLimit)));
        var image = MessageServiceTests.Png(Images.MaxBytes);
        var result = await alice.InvokeAsync<MessageResult>(nameof(IBuddyHub.SendImageMessage), new[] { "bob-i" }, Emotion.Happy, "Bild!", image);

        Assert.Empty(result.NotReached);
        var message = await received.Task.WaitAsync(Timeout);
        Assert.Equal(image, message.Image);
        Assert.Equal("Bild!", message.Text);
    }

    [Fact]
    public async Task ChallengeMog_ReachesOpponent_AndBothSeeTheSameScores()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var challenged = new TaskCompletionSource<MogChallenge>(TaskCreationOptions.RunContinuationsAsynchronously);
        var decided = new TaskCompletionSource<MogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.On<MogChallenge>(nameof(IBuddyClient.ReceiveMogChallenge), c => challenged.TrySetResult(c));
        alice.On<MogResult>(nameof(IBuddyClient.ReceiveMogResult), r => decided.TrySetResult(r));
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-m", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-m", "Bob"));

        var sent = await alice.InvokeAsync<MogChallenge>(nameof(IBuddyHub.ChallengeMog), "bob-m", "Kinn hoch!");
        var challenge = await challenged.Task.WaitAsync(Timeout);
        Assert.Equal(sent.Id, challenge.Id);
        Assert.Equal("Kinn hoch!", challenge.Text);

        var answer = await bob.InvokeAsync<MogResult>(nameof(IBuddyHub.AnswerMog), challenge.Id, true);
        var result = await decided.Task.WaitAsync(Timeout);
        Assert.Equal(MogEnd.Played, result.End);
        Assert.NotNull(result.ChallengerScore);
        Assert.Equal(answer.ChallengerScore, result.ChallengerScore);
        Assert.Equal(answer.OpponentScore, result.OpponentScore);
        Assert.Equal(answer.WinnerId, result.WinnerId);
    }

    [Fact]
    public async Task ChallengeMogWithImage_PhotosReachBothSides()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var challenged = new TaskCompletionSource<MogChallenge>(TaskCreationOptions.RunContinuationsAsynchronously);
        var decided = new TaskCompletionSource<MogResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.On<MogChallenge>(nameof(IBuddyClient.ReceiveMogChallenge), c => challenged.TrySetResult(c));
        alice.On<MogResult>(nameof(IBuddyClient.ReceiveMogResult), r => decided.TrySetResult(r));
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-p", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-p", "Bob"));
        var alicePhoto = MessageServiceTests.Png(Images.MaxBytes);
        var bobPhoto = MessageServiceTests.Png(Images.MaxBytes);

        await alice.InvokeAsync<MogChallenge>(nameof(IBuddyHub.ChallengeMogWithImage), "bob-p", "", alicePhoto);
        var challenge = await challenged.Task.WaitAsync(Timeout);
        Assert.Equal(alicePhoto, challenge.FromImage);

        var answer = await bob.InvokeAsync<MogResult>(nameof(IBuddyHub.AnswerMogWithImage), challenge.Id, bobPhoto);
        var result = await decided.Task.WaitAsync(Timeout);
        Assert.Equal(MogEnd.Played, answer.End);
        Assert.Equal(alicePhoto, answer.ChallengerImage);
        Assert.Equal(bobPhoto, result.OpponentImage);
        Assert.Equal(alicePhoto, result.ChallengerImage);
        Assert.Equal(answer.WinnerId, result.WinnerId);
    }

    [Fact]
    public async Task CardTable_InviteJoinStartAndPlay()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var aliceViews = new List<CardTableView>();
        var bobViews = new List<CardTableView>();
        alice.On<CardTableView>(nameof(IBuddyClient.CardTableChanged), v => { lock (aliceViews) aliceViews.Add(v); });
        bob.On<CardTableView>(nameof(IBuddyClient.CardTableChanged), v => { lock (bobViews) bobViews.Add(v); });
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-k", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-k", "Bob"));

        var opened = await alice.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenCardTable), new[] { "bob-k" });
        await Until(() => { lock (bobViews) return bobViews.Count == 1; });
        await bob.InvokeAsync(nameof(IBuddyHub.AnswerCardTable), opened.TableId, true);
        await alice.InvokeAsync(nameof(IBuddyHub.StartCardTable), opened.TableId);
        await Until(() => { lock (bobViews) return bobViews.Any(v => v.Phase == TablePhase.Playing); });
        // Die Ansichten kommen bei beiden unabhängig an: auch auf Alices „Playing“ warten.
        await Until(() => { lock (aliceViews) return aliceViews.Count > 0 && aliceViews[^1].Phase == TablePhase.Playing; });

        CardTableView mine;
        lock (aliceViews) mine = aliceViews[^1];
        Assert.Equal(TablePhase.Playing, mine.Phase);
        Assert.Equal(CardRules.HandSize, mine.Hand.Count);
        var current = mine.CurrentId == "alice-k" ? alice : bob;
        var view = mine.CurrentId == "alice-k" ? mine : Latest(bobViews);
        var card = view.Hand.FirstOrDefault(c => CardRules.CanPlay(c, view.Top, view.Wish));
        if (card is null)
            await current.InvokeAsync(nameof(IBuddyHub.DrawCard), opened.TableId);
        else
            await current.InvokeAsync(nameof(IBuddyHub.PlayCard), opened.TableId, card.Id, card.IsWish ? BeanSort.Matcha : (BeanSort?)null, false);
        await Until(() => Latest(aliceViews).Log != mine.Log);
        Assert.Contains(card is null ? "zieht eine Karte" : "spielt", Latest(aliceViews).Log);

        static CardTableView Latest(List<CardTableView> views)
        {
            lock (views) return views[^1];
        }
    }

    [Fact]
    public async Task Bar_OrderReachesEveryoneInTheRoom_AndSnapshotKeepsIt()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var bobSaw = new List<BarOrder>();
        bob.On<IReadOnlyList<BarOrder>>(nameof(IBuddyClient.DrinksServed), o => { lock (bobSaw) bobSaw.AddRange(o); });
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-bar", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-bar", "Bob"));

        var id = Guid.NewGuid();
        var served = await alice.InvokeAsync<IReadOnlyList<BarOrder>>(nameof(IBuddyHub.OrderDrink), id, "bob-bar", "beer");
        var order = Assert.Single(served);
        Assert.Equal(("bob-bar", "alice-bar", "Alice", "beer", id), (order.ForUserId, order.FromUserId, order.FromDisplayName, order.DrinkId, order.OrderId));

        await Until(() => { lock (bobSaw) return bobSaw.Count == 1; });
        lock (bobSaw) Assert.Equal(order, bobSaw[0]);
        var bar = await bob.InvokeAsync<IReadOnlyList<BarOrder>>(nameof(IBuddyHub.GetBar));
        Assert.Contains(order, bar);

        var error = await Assert.ThrowsAsync<HubException>(() => alice.InvokeAsync<IReadOnlyList<BarOrder>>(nameof(IBuddyHub.OrderDrink), Guid.NewGuid(), "bob-bar", "pizza"));
        Assert.Contains("gibt es an der Bar nicht", error.Message);
    }

    [Fact]
    public async Task Blackjack_OverTheWire_EnumsAndViewsArrive()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var bobViews = new List<CardTableView>();
        bob.On<CardTableView>(nameof(IBuddyClient.CardTableChanged), v => { lock (bobViews) bobViews.Add(v); });
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-b", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-b", "Bob"));

        var opened = await alice.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenCardTableFor), new[] { "bob-b" }, CardGame.Blackjack);
        Assert.Equal(CardGame.Blackjack, opened.Game);
        await bob.InvokeAsync(nameof(IBuddyHub.AnswerCardTable), opened.TableId, true);
        await alice.InvokeAsync(nameof(IBuddyHub.StartCardTable), opened.TableId);
        await Until(() => Latest().Blackjack is not null);
        Assert.Equal(CardGame.Blackjack, Latest().Game);
        Assert.Equal(2, Latest().Blackjack!.Hands.Count);

        if (Latest().CurrentId is { } current)
        {
            var log = Latest().Log;
            await (current == "alice-b" ? alice : bob).InvokeAsync(nameof(IBuddyHub.BlackjackMove), opened.TableId, BlackjackAction.Stand);
            await Until(() => Latest().Log != log);
            Assert.Contains("bleibt", Latest().Log);
        }

        CardTableView Latest()
        {
            lock (bobViews) return bobViews.Count == 0 ? opened : bobViews[^1];
        }
    }

    [Fact]
    public async Task Durak_OverTheWire_MoveRecordArrives()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var bobViews = new List<CardTableView>();
        bob.On<CardTableView>(nameof(IBuddyClient.CardTableChanged), v => { lock (bobViews) bobViews.Add(v); });
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-d", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-d", "Bob"));

        var opened = await alice.InvokeAsync<CardTableView>(nameof(IBuddyHub.OpenGameTable), new[] { "bob-d" }, CardGame.Durak);
        Assert.Equal(CardGame.Durak, opened.Game);
        await bob.InvokeAsync(nameof(IBuddyHub.AnswerCardTable), opened.TableId, true);
        await alice.InvokeAsync(nameof(IBuddyHub.StartCardTable), opened.TableId);
        await Until(() => Latest().Durak is not null);
        var view = Latest();
        Assert.Equal(6, view.Durak!.Hand.Count);

        if (view.Durak.AttackerId == "bob-d")
        {
            await bob.InvokeAsync(nameof(IBuddyHub.DurakMove), opened.TableId, new DurakMove(DurakAction.Attack, view.Durak.Hand[0].Id));
            await Until(() => Latest().Durak!.Table.Count == 1);
            Assert.Equal(view.Durak.Hand[0], Latest().Durak!.Table[0].Attack);
        }
        else
        {
            var ex = await Assert.ThrowsAsync<HubException>(() =>
                bob.InvokeAsync(nameof(IBuddyHub.DurakMove), opened.TableId, new DurakMove(DurakAction.Attack, view.Durak.Hand[0].Id)));
            Assert.Contains("Du verteidigst", ex.Message);   // zu zweit verteidigt, wer nicht angreift
        }

        CardTableView Latest()
        {
            lock (bobViews) return bobViews.Count == 0 ? opened : bobViews[^1];
        }
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(25);
        Assert.True(condition());
    }

    [Fact]
    public async Task ChallengeRps_ReachesOpponent_AndResultReachesChallenger()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var challenged = new TaskCompletionSource<RpsChallenge>(TaskCreationOptions.RunContinuationsAsynchronously);
        var decided = new TaskCompletionSource<RpsResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.On<RpsChallenge>(nameof(IBuddyClient.ReceiveRpsChallenge), c => challenged.TrySetResult(c));
        alice.On<RpsResult>(nameof(IBuddyClient.ReceiveRpsResult), r => decided.TrySetResult(r));
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-g", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-g", "Bob"));

        var sent = await alice.InvokeAsync<RpsChallenge>(nameof(IBuddyHub.ChallengeRps), "bob-g", RpsHand.Scissors, "Revanche?");
        var challenge = await challenged.Task.WaitAsync(Timeout);
        Assert.Equal(sent.Id, challenge.Id);
        Assert.Equal("Revanche?", challenge.Text);

        var answer = await bob.InvokeAsync<RpsResult>(nameof(IBuddyHub.AnswerRps), challenge.Id, (RpsHand?)RpsHand.Rock);
        Assert.Equal("bob-g", answer.WinnerId);

        var result = await decided.Task.WaitAsync(Timeout);
        Assert.Equal(RpsEnd.Played, result.End);
        Assert.Equal(RpsHand.Scissors, result.ChallengerHand);
        Assert.Equal(RpsHand.Rock, result.OpponentHand);
    }

    [Fact]
    public async Task SendRequest_ReachesRecipient_AndResponseReachesSender()
    {
        await using var alice = Connect();
        await using var bob = Connect();
        var received = new TaskCompletionSource<BuddyRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var response = new TaskCompletionSource<(Guid, BuddyResponse)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var status = new TaskCompletionSource<(string, DeliveryState)>(TaskCreationOptions.RunContinuationsAsynchronously);
        bob.On<BuddyRequest>(nameof(IBuddyClient.ReceiveRequest), r => received.TrySetResult(r));
        alice.On<Guid, BuddyResponse>(nameof(IBuddyClient.ReceiveResponse), (id, r) => response.TrySetResult((id, r)));
        alice.On<Guid, string, DeliveryState>(nameof(IBuddyClient.RecipientStatus), (_, who, s) => status.TrySetResult((who, s)));
        await alice.StartAsync();
        await bob.StartAsync();
        await alice.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("alice-r", "Alice"));
        await bob.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("bob-r", "Bob"));

        var result = await alice.InvokeAsync<SendResult>(nameof(IBuddyHub.SendRequest), "coffee", new[] { "bob-r" });

        Assert.Equal(SendStatus.Ok, result.Status);
        var request = await received.Task.WaitAsync(Timeout);
        Assert.Equal(result.RequestId, request.Id);
        Assert.Equal("alice-r", request.FromUserId);
        Assert.Equal(("bob-r", DeliveryState.Delivered), await status.Task.WaitAsync(Timeout));

        await bob.InvokeAsync(nameof(IBuddyHub.Respond), request.Id, ResponseKind.Accept, (int?)null);

        var (requestId, answer) = await response.Task.WaitAsync(Timeout);
        Assert.Equal(request.Id, requestId);
        Assert.Equal("bob-r", answer.ResponderId);
        Assert.Equal(ResponseKind.Accept, answer.Kind);
    }

    [Fact]
    public async Task User_StaysOnline_WhileAnotherConnectionRemains()
    {
        await using var first = Connect();
        await using var second = Connect();
        await using var observer = Connect();
        var watch = new BuddyWatcher(observer);
        await first.StartAsync();
        await second.StartAsync();
        await observer.StartAsync();

        await first.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("carol-t", "Carol"));
        await second.InvokeAsync<IReadOnlyList<BuddyInfo>>(nameof(IBuddyHub.Join), new Profile("carol-t", "Carol"));
        await first.StopAsync();

        var registry = factory.Services.GetRequiredService<RoomManager>().Find(RoomStore.LegacyRoomId)!.Presence;
        await watch.WaitFor(_ => true);
        Assert.Contains(registry.Snapshot(), b => b.UserId == "carol-t" && b.Online);

        await second.StopAsync();
        await watch.WaitFor(l => l.Any(b => b.UserId == "carol-t" && !b.Online));
    }
}
