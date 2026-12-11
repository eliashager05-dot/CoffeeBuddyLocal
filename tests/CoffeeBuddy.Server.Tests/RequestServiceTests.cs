using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace CoffeeBuddy.Server.Tests;

/// <summary>Merkt sich jede Nachricht an einen Nutzer statt sie über SignalR zu schicken.</summary>
public sealed class FakeNotifier : IRequestNotifier
{
    public sealed record Sent(string To, string Method, object?[] Args);

    public List<Sent> Messages { get; } = [];

    public IBuddyClient User(string userId) => new Client(this, userId);

    public IReadOnlyList<Sent> To(string userId, string method) =>
        Messages.Where(m => m.To == userId && m.Method == method).ToList();

    public IReadOnlyList<(string Recipient, DeliveryState State)> Statuses(string sender) =>
        To(sender, nameof(IBuddyClient.RecipientStatus)).Select(m => ((string)m.Args[1]!, (DeliveryState)m.Args[2]!)).ToList();

    private sealed class Client(FakeNotifier owner, string userId) : IBuddyClient
    {
        private Task Add(string method, params object?[] args)
        {
            lock (owner.Messages)
                owner.Messages.Add(new Sent(userId, method, args));
            return Task.CompletedTask;
        }

        public Task BuddiesChanged(IReadOnlyList<BuddyInfo> buddies) => Add(nameof(BuddiesChanged), buddies);
        public Task ReceiveRequest(BuddyRequest request) => Add(nameof(ReceiveRequest), request);
        public Task RequestWithdrawn(Guid requestId) => Add(nameof(RequestWithdrawn), requestId);
        public Task RecipientStatus(Guid requestId, string recipientId, DeliveryState state) =>
            Add(nameof(RecipientStatus), requestId, recipientId, state);
        public Task ReceiveResponse(Guid requestId, BuddyResponse response) => Add(nameof(ReceiveResponse), requestId, response);
        public Task LaterConfirmed(Guid requestId, DateTimeOffset at, string withId) =>
            Add(nameof(LaterConfirmed), requestId, at, withId);
        public Task Reminder(Guid requestId, string withId, string typeId) => Add(nameof(Reminder), requestId, withId, typeId);
        public Task ReceiveMessage(BuddyMessage message) => Add(nameof(ReceiveMessage), message);
        public Task ReceiveRpsChallenge(RpsChallenge challenge) => Add(nameof(ReceiveRpsChallenge), challenge);
        public Task ReceiveRpsResult(RpsResult result) => Add(nameof(ReceiveRpsResult), result);
        public Task ReceiveMogChallenge(MogChallenge challenge) => Add(nameof(ReceiveMogChallenge), challenge);
        public Task ReceiveMogResult(MogResult result) => Add(nameof(ReceiveMogResult), result);
        public Task CardTableChanged(CardTableView view) => Add(nameof(CardTableChanged), view);
        public Task CardTableClosed(Guid tableId, string reason) => Add(nameof(CardTableClosed), tableId, reason);
        public Task DrinksServed(IReadOnlyList<BarOrder> orders) => Add(nameof(DrinksServed), orders);
    }
}

public class RequestServiceTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(Start);
    private readonly PresenceRegistry _registry = new();
    private readonly InMemoryMuteStore _mutes = new();
    private readonly FakeNotifier _notifier = new();
    private readonly RequestService _service;

    public RequestServiceTests()
    {
        _service = new RequestService(_registry, _mutes, _notifier,
            Options.Create(new CoffeeBuddyOptions { TeamKey = "k" }), _time, NullLogger<RequestService>.Instance);
        foreach (var user in new[] { "alice", "bob", "carol" })
            _registry.Add($"c-{user}", new Profile(user, char.ToUpper(user[0]) + user[1..]));
        _registry.Add("c-dave", new Profile("dave", "Dave"));
        _registry.Remove("c-dave", "dave");
    }

    private async Task<Guid> Send(string typeId = "coffee", params string[]? targets)
    {
        var result = await _service.SendRequest("alice", typeId, targets is { Length: 0 } ? null : targets);
        Assert.Equal(SendStatus.Ok, result.Status);
        return result.RequestId!.Value;
    }

    private IReadOnlyList<FakeNotifier.Sent> Received(string user) => _notifier.To(user, nameof(IBuddyClient.ReceiveRequest));
    private IReadOnlyList<FakeNotifier.Sent> Withdrawn(string user) => _notifier.To(user, nameof(IBuddyClient.RequestWithdrawn));

    [Fact]
    public async Task Send_ToAll_DeliversToEveryOnlineBuddyExceptSender()
    {
        var id = await Send();

        var request = (BuddyRequest)Assert.Single(Received("bob")).Args[0]!;
        Assert.Equal(id, request.Id);
        Assert.Equal("alice", request.FromUserId);
        Assert.Equal("Alice", request.FromDisplayName);
        Assert.Equal(Start.AddMinutes(5), request.ExpiresAt);
        Assert.Single(Received("carol"));
        Assert.Empty(Received("alice"));
        Assert.Empty(Received("dave"));
        Assert.Equal([("bob", DeliveryState.Delivered), ("carol", DeliveryState.Delivered)],
            _notifier.Statuses("alice").OrderBy(s => s.Recipient));
    }

    [Fact]
    public async Task Send_ToSingleTarget_DeliversOnlyThere_AndIgnoresUnknownTargets()
    {
        await Send("coffee", "Bob", "nobody", "dave");

        Assert.Single(Received("bob"));
        Assert.Empty(Received("carol"));
        Assert.Equal([("bob", DeliveryState.Delivered)], _notifier.Statuses("alice"));
    }

    [Fact]
    public async Task Send_UnknownType_Throws()
    {
        await Assert.ThrowsAsync<HubException>(() => _service.SendRequest("alice", "beer", null));
    }

    [Theory]
    [InlineData("coffee", 5)]
    [InlineData("water", 5)]
    [InlineData("cigarette", 5)]
    [InlineData("lunch", 15)]
    public async Task Request_ExpiresAfterValidityOfItsType(string typeId, int minutes)
    {
        var id = await Send(typeId, "bob");

        _time.Advance(TimeSpan.FromMinutes(minutes) - TimeSpan.FromSeconds(1));
        Assert.Empty(Withdrawn("bob"));
        Assert.True(_service.IsActive(id));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(id, Assert.Single(Withdrawn("bob")).Args[0]);
        Assert.Contains(("bob", DeliveryState.Expired), _notifier.Statuses("alice"));
        Assert.False(_service.IsActive(id));
        await Assert.ThrowsAsync<HubException>(() => _service.Respond("bob", id, ResponseKind.Accept, null));
    }

    [Fact]
    public async Task Cooldown_AllowsOneRequestPerFiveMinutesPerSender()
    {
        await Send();
        _time.Advance(TimeSpan.FromMinutes(2));

        var blocked = await _service.SendRequest("alice", "water", null);
        Assert.Equal(SendStatus.Cooldown, blocked.Status);
        Assert.Null(blocked.RequestId);
        Assert.Equal(TimeSpan.FromMinutes(3), blocked.Remaining);

        var other = await _service.SendRequest("bob", "coffee", null);
        Assert.Equal(SendStatus.Ok, other.Status);

        _time.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(SendStatus.Ok, (await _service.SendRequest("alice", "water", null)).Status);
    }

    [Fact]
    public async Task Muted_RecipientGetsNothing_SenderSeesDelivered()
    {
        _service.SetMuted("bob", "alice", true);

        await Send("coffee", "bob");
        Assert.Empty(Received("bob"));
        Assert.Equal([("bob", DeliveryState.Delivered)], _notifier.Statuses("alice"));

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(Withdrawn("bob"));

        _service.SetMuted("bob", "alice", false);
        _time.Advance(TimeSpan.FromMinutes(5));
        await Send("coffee", "bob");
        Assert.Single(Received("bob"));
    }

    [Theory]
    [InlineData(PresenceKind.Busy)]
    [InlineData(PresenceKind.DoNotDisturb)]
    public async Task BusyRecipient_IsBuffered_AndGetsRequestWhenFree(PresenceKind kind)
    {
        _registry.SetPresence("bob", new PresenceState(kind, null));

        var id = await Send("coffee", "bob");
        Assert.Empty(Received("bob"));
        Assert.Equal([("bob", DeliveryState.Buffered)], _notifier.Statuses("alice"));

        _time.Advance(TimeSpan.FromMinutes(2));
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Free, null));
        await _service.DeliverBuffered("bob");

        Assert.Equal(id, ((BuddyRequest)Assert.Single(Received("bob")).Args[0]!).Id);
        Assert.Equal(("bob", DeliveryState.Delivered), _notifier.Statuses("alice")[^1]);

        await _service.DeliverBuffered("bob");
        Assert.Single(Received("bob"));
    }

    [Fact]
    public async Task BufferedRequest_IsNotDeliveredAfterExpiry()
    {
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Busy, null));
        await Send("coffee", "bob");

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Empty(Withdrawn("bob"));
        Assert.Equal(("bob", DeliveryState.Expired), _notifier.Statuses("alice")[^1]);

        _registry.SetPresence("bob", new PresenceState(PresenceKind.Free, null));
        await _service.DeliverBuffered("bob");
        Assert.Empty(Received("bob"));
    }

    [Fact]
    public async Task DoNotDisturbUntil_DeliversBufferedRequestWhenUntilIsReached()
    {
        _registry.SetPresence("bob", new PresenceState(PresenceKind.DoNotDisturb, Start.AddMinutes(3)));
        await Send("coffee", "bob");
        Assert.Empty(Received("bob"));

        _time.Advance(TimeSpan.FromMinutes(3));

        Assert.Single(Received("bob"));
    }

    [Fact]
    public async Task AwayRecipient_GetsNothing_SenderSeesAway()
    {
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Away, null));

        await Send("coffee", "bob");

        Assert.Empty(Received("bob"));
        Assert.Equal([("bob", DeliveryState.Away)], _notifier.Statuses("alice"));
        _registry.SetPresence("bob", new PresenceState(PresenceKind.Free, null));
        await _service.DeliverBuffered("bob");
        Assert.Empty(Received("bob"));
    }

    [Theory]
    [InlineData(ResponseKind.Accept, null)]
    [InlineData(ResponseKind.Decline, null)]
    [InlineData(ResponseKind.Later, 10)]
    public async Task Respond_GoesToSender(ResponseKind kind, int? laterMinutes)
    {
        var id = await Send();
        _time.Advance(TimeSpan.FromMinutes(1));

        await _service.Respond("bob", id, kind, laterMinutes);

        var sent = Assert.Single(_notifier.To("alice", nameof(IBuddyClient.ReceiveResponse)));
        Assert.Equal(id, sent.Args[0]);
        Assert.Equal(new BuddyResponse("bob", kind, laterMinutes, Start.AddMinutes(1)), sent.Args[1]);
    }

    [Fact]
    public async Task Respond_CarriesResponderAvatar()
    {
        var avatar = new AvatarRecipe { Name = "Bob" };
        _registry.SetAvatar("bob", avatar);
        var id = await Send();

        await _service.Respond("bob", id, ResponseKind.Accept, null);

        var sent = Assert.Single(_notifier.To("alice", nameof(IBuddyClient.ReceiveResponse)));
        Assert.Same(avatar, ((BuddyResponse)sent.Args[1]!).ResponderAvatar);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(30)]
    public async Task Respond_Later_OnlyWith5_10_Or15Minutes(int? minutes)
    {
        var id = await Send();
        await Assert.ThrowsAsync<HubException>(() => _service.Respond("bob", id, ResponseKind.Later, minutes));
    }

    [Fact]
    public async Task Respond_AcceptIsFinal_OtherAnswersCanChange()
    {
        var id = await Send();

        await _service.Respond("bob", id, ResponseKind.Decline, null);
        await _service.Respond("bob", id, ResponseKind.Accept, null);
        await Assert.ThrowsAsync<HubException>(() => _service.Respond("bob", id, ResponseKind.Decline, null));

        Assert.Equal(2, _notifier.To("alice", nameof(IBuddyClient.ReceiveResponse)).Count);
    }

    [Fact]
    public async Task Respond_OnlyByRecipientsWhoGotTheRequest()
    {
        _service.SetMuted("carol", "alice", true);
        var id = await Send();

        await Assert.ThrowsAsync<HubException>(() => _service.Respond("alice", id, ResponseKind.Accept, null));
        await Assert.ThrowsAsync<HubException>(() => _service.Respond("carol", id, ResponseKind.Accept, null));
        await Assert.ThrowsAsync<HubException>(() => _service.Respond("bob", Guid.NewGuid(), ResponseKind.Accept, null));
    }

    [Fact]
    public async Task Expiry_WithdrawsOnlyUnansweredDeliveries()
    {
        var id = await Send();
        await _service.Respond("bob", id, ResponseKind.Decline, null);

        _time.Advance(TimeSpan.FromMinutes(5));

        Assert.Empty(Withdrawn("bob"));
        Assert.Single(Withdrawn("carol"));
        Assert.DoesNotContain(("bob", DeliveryState.Expired), _notifier.Statuses("alice"));
        Assert.Contains(("carol", DeliveryState.Expired), _notifier.Statuses("alice"));
    }

    [Fact]
    public async Task AcceptLater_ConfirmsToBoth_AndRemindsBothAtAgreedTime()
    {
        var id = await Send("coffee", "bob");
        _time.Advance(TimeSpan.FromMinutes(2));
        await _service.Respond("bob", id, ResponseKind.Later, 15);
        var at = Start.AddMinutes(17);

        await _service.AcceptLater("alice", id, "bob");

        Assert.Equal([id, at, "bob"], Assert.Single(_notifier.To("alice", nameof(IBuddyClient.LaterConfirmed))).Args);
        Assert.Equal([id, at, "alice"], Assert.Single(_notifier.To("bob", nameof(IBuddyClient.LaterConfirmed))).Args);

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.True(_service.IsActive(id));
        Assert.Empty(Withdrawn("bob"));

        _time.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Empty(_notifier.To("alice", nameof(IBuddyClient.Reminder)));

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal([id, "bob", "coffee"], Assert.Single(_notifier.To("alice", nameof(IBuddyClient.Reminder))).Args);
        Assert.Equal([id, "alice", "coffee"], Assert.Single(_notifier.To("bob", nameof(IBuddyClient.Reminder))).Args);
        Assert.False(_service.IsActive(id));
    }

    [Fact]
    public async Task AcceptLater_OnlyBySender_AndOnlyForLaterAnswers()
    {
        var id = await Send();
        await _service.Respond("bob", id, ResponseKind.Later, 5);
        await _service.Respond("carol", id, ResponseKind.Accept, null);

        await Assert.ThrowsAsync<HubException>(() => _service.AcceptLater("carol", id, "bob"));
        await Assert.ThrowsAsync<HubException>(() => _service.AcceptLater("alice", id, "carol"));
        Assert.Empty(_notifier.To("bob", nameof(IBuddyClient.LaterConfirmed)));
    }

    [Fact]
    public async Task AcceptLater_IsPossibleAfterExpiry_UntilTheProposedTime()
    {
        var id = await Send("coffee", "bob");
        _time.Advance(TimeSpan.FromMinutes(4));
        await _service.Respond("bob", id, ResponseKind.Later, 10);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(_service.IsActive(id));

        await _service.AcceptLater("alice", id, "bob");
        Assert.Single(_notifier.To("bob", nameof(IBuddyClient.LaterConfirmed)));

        _time.Advance(TimeSpan.FromMinutes(9));
        Assert.Single(_notifier.To("bob", nameof(IBuddyClient.Reminder)));
        Assert.False(_service.IsActive(id));
    }

    [Fact]
    public async Task UnconfirmedLater_IsRemovedWhenTheProposedTimePasses()
    {
        var id = await Send("coffee", "bob");
        _time.Advance(TimeSpan.FromMinutes(4));
        await _service.Respond("bob", id, ResponseKind.Later, 5);

        _time.Advance(TimeSpan.FromMinutes(1));
        Assert.True(_service.IsActive(id));

        _time.Advance(TimeSpan.FromMinutes(4));
        Assert.False(_service.IsActive(id));
        await Assert.ThrowsAsync<HubException>(() => _service.AcceptLater("alice", id, "bob"));
        Assert.Empty(_notifier.To("bob", nameof(IBuddyClient.Reminder)));
    }

    [Fact]
    public async Task WithdrawRequest_ClosesImmediately_OnlyBySender()
    {
        var id = await Send("coffee", "bob");

        await Assert.ThrowsAsync<HubException>(() => _service.WithdrawRequest("bob", id));
        Assert.Empty(Withdrawn("bob"));

        await _service.WithdrawRequest("alice", id);

        Assert.Equal(id, Assert.Single(Withdrawn("bob")).Args[0]);
        Assert.Equal(("bob", DeliveryState.Expired), _notifier.Statuses("alice")[^1]);
        Assert.False(_service.IsActive(id));

        _time.Advance(TimeSpan.FromMinutes(5));
        Assert.Single(Withdrawn("bob"));
    }
}
