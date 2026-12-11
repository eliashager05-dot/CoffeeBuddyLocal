using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace CoffeeBuddy.Server;

/// <summary>
/// Lebenszyklus einer Anfrage (PLAN.md Abschnitt 3): Zustellung je Empfänger, Puffer bei Busy/DoNotDisturb,
/// Cooldown, Ablauf, Antworten und Später-Verabredung. Einzige Quelle für Ablaufzeiten; alles nur im Speicher.
/// </summary>
/// <remarks>
/// Zustand ändert sich nur unter <see cref="_lock"/>; Nachrichten an Clients werden dabei gesammelt
/// und erst nach dem Lock verschickt.
/// </remarks>
public class RequestService(
    PresenceRegistry registry,
    IMuteStore mutes,
    IRequestNotifier notifier,
    IOptions<CoffeeBuddyOptions> options,
    TimeProvider time,
    ILogger<RequestService> logger)
{
    public static IReadOnlyList<int> LaterChoices { get; } = [5, 10, 15];

    private readonly Lock _lock = new();
    private readonly Dictionary<Guid, ActiveRequest> _requests = new();
    private readonly Dictionary<string, DateTimeOffset> _lastSent = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<ITimer> _timers = [];

    /// <summary>Anfrage ist noch im Speicher (gültig oder wartet auf eine Verabredung).</summary>
    public bool IsActive(Guid requestId)
    {
        lock (_lock)
            return _requests.ContainsKey(requestId);
    }

    /// <param name="targets">null = alle Online außer dem Absender; unbekannte und Offline-Ziele werden ignoriert.</param>
    public async Task<SendResult> SendRequest(string from, string typeId, string[]? targets)
    {
        var type = options.Value.EffectiveRequestTypes.FirstOrDefault(t => t.Id == typeId)
                   ?? throw new HubException($"Unbekannter Anfragetyp: {typeId}");
        var sender = registry.Find(from) ?? throw new HubException("Nicht angemeldet");
        var outbox = new List<Func<Task>>();
        BuddyRequest dto;

        lock (_lock)
        {
            var now = time.GetUtcNow();
            var cooldown = TimeSpan.FromMinutes(options.Value.CooldownMinutes);
            if (_lastSent.TryGetValue(sender.UserId, out var last) && now - last < cooldown)
                return SendResult.Cooldown(cooldown - (now - last));
            _lastSent[sender.UserId] = now;

            dto = new BuddyRequest(Guid.NewGuid(), type.Id, sender.UserId, sender.DisplayName, sender.Avatar,
                now, now.AddMinutes(type.ValidityMinutes));
            var request = new ActiveRequest(dto);
            _requests[dto.Id] = request;

            foreach (var recipient in ResolveRecipients(sender.UserId, targets))
            {
                var entry = new RecipientEntry(recipient.UserId);
                request.Recipients[recipient.UserId] = entry;

                if (mutes.IsMuted(recipient.UserId, sender.UserId))
                {
                    entry.State = RecipientState.Muted;
                    Status(outbox, request, entry, DeliveryState.Delivered);
                    continue;
                }

                switch (Effective(recipient.Presence, now))
                {
                    case PresenceKind.Away:
                        entry.State = RecipientState.Away;
                        Status(outbox, request, entry, DeliveryState.Away);
                        break;
                    case PresenceKind.Busy or PresenceKind.DoNotDisturb:
                        entry.State = RecipientState.Buffered;
                        Status(outbox, request, entry, DeliveryState.Buffered);
                        if (recipient.Presence.Until is { } until)
                        {
                            var userId = recipient.UserId;
                            Schedule(until, () => DeliverBuffered(userId));
                        }
                        break;
                    default:
                        Deliver(outbox, request, entry);
                        break;
                }
            }

            Schedule(dto.ExpiresAt, () => Close(dto.Id));
        }

        logger.LogInformation("{From} fragt {Type} an ({RequestId})", sender.UserId, type.Id, dto.Id);
        await SendAll(outbox);
        return SendResult.Ok(dto.Id);
    }

    /// <summary>Nach Präsenz-Wechsel oder Join: ist der Nutzer jetzt frei, bekommt er seine gepufferten, noch gültigen Anfragen.</summary>
    public async Task DeliverBuffered(string userId)
    {
        var outbox = new List<Func<Task>>();
        lock (_lock)
        {
            var now = time.GetUtcNow();
            var info = registry.Find(userId);
            if (info is not { Online: true } || Effective(info.Presence, now) != PresenceKind.Free)
                return;

            foreach (var request in _requests.Values)
                if (!request.Closed && now < request.Dto.ExpiresAt
                    && request.Recipients.TryGetValue(userId, out var entry)
                    && entry.State == RecipientState.Buffered)
                    Deliver(outbox, request, entry);
        }
        await SendAll(outbox);
    }

    /// <summary>Nur der Absender; wirkt wie der Ablauf, nur sofort.</summary>
    public Task WithdrawRequest(string from, Guid requestId)
    {
        lock (_lock)
            if (!string.Equals(Get(requestId).From, from, StringComparison.OrdinalIgnoreCase))
                throw new HubException("Nur der Absender kann die Anfrage zurückziehen");
        return Close(requestId);
    }

    public async Task Respond(string responder, Guid requestId, ResponseKind kind, int? laterMinutes)
    {
        if (kind == ResponseKind.Later && (laterMinutes is not { } m || !LaterChoices.Contains(m)))
            throw new HubException("„Später“ geht nur mit 5, 10 oder 15 Minuten");

        var outbox = new List<Func<Task>>();
        lock (_lock)
        {
            var now = time.GetUtcNow();
            var request = Get(requestId);
            if (request.Closed || now >= request.Dto.ExpiresAt)
                throw new HubException("Die Anfrage ist nicht mehr gültig");
            if (!request.Recipients.TryGetValue(responder, out var entry) || entry.State != RecipientState.Delivered)
                throw new HubException("Diese Anfrage ging nicht an dich");
            if (entry.Response?.Kind == ResponseKind.Accept)
                throw new HubException("Du hast schon zugesagt");
            if (entry.Confirmed)
                throw new HubException("Ihr seid schon verabredet");

            var response = new BuddyResponse(entry.UserId, kind, kind == ResponseKind.Later ? laterMinutes : null, now,
                registry.Find(entry.UserId)?.Avatar);
            entry.Response = response;
            outbox.Add(() => notifier.User(request.From).ReceiveResponse(request.Id, response));
        }
        await SendAll(outbox);
    }

    /// <summary>Absender bestätigt das „Später“ eines Empfängers; beide bekommen zur vereinbarten Zeit eine Erinnerung.</summary>
    public async Task AcceptLater(string from, Guid requestId, string responderId)
    {
        var outbox = new List<Func<Task>>();
        lock (_lock)
        {
            var now = time.GetUtcNow();
            var request = Get(requestId);
            if (!string.Equals(request.From, from, StringComparison.OrdinalIgnoreCase))
                throw new HubException("Nur der Absender kann das bestätigen");
            if (!request.Recipients.TryGetValue(responderId, out var entry) || entry.LaterAt is not { } at)
                throw new HubException("Es gibt keine „Später“-Antwort von diesem Buddy");
            if (entry.Confirmed)
                return;
            if (now >= at)
                throw new HubException("Der Zeitpunkt ist schon vorbei");

            entry.Confirmed = true;
            var (sender, buddy, typeId) = (request.From, entry.UserId, request.Dto.TypeId);
            outbox.Add(() => notifier.User(sender).LaterConfirmed(requestId, at, buddy));
            outbox.Add(() => notifier.User(buddy).LaterConfirmed(requestId, at, sender));
            Schedule(at, () => SendAll(
            [
                () => notifier.User(sender).Reminder(requestId, buddy, typeId),
                () => notifier.User(buddy).Reminder(requestId, sender, typeId),
            ]));
        }
        await SendAll(outbox);
    }

    public void SetMuted(string userId, string buddyId, bool muted) => mutes.SetMuted(userId, buddyId, muted);

    /// <summary>Ablauf oder Rückzug: offene Overlays schließen, dem Absender Unbeantwortete als abgelaufen melden.</summary>
    private async Task Close(Guid requestId)
    {
        var outbox = new List<Func<Task>>();
        lock (_lock)
        {
            if (!_requests.TryGetValue(requestId, out var request) || request.Closed)
                return;
            request.Closed = true;

            foreach (var entry in request.Recipients.Values.Where(e => e.Response is null))
            {
                if (entry.State == RecipientState.Delivered)
                {
                    var userId = entry.UserId;
                    outbox.Add(() => notifier.User(userId).RequestWithdrawn(requestId));
                }
                if (entry.State != RecipientState.Away)
                    Status(outbox, request, entry, DeliveryState.Expired);
            }
            RemoveWhenDone(request);
        }
        await SendAll(outbox);
    }

    /// <summary>Entfernt eine geschlossene Anfrage, sobald keine Später-Verabredung mehr möglich oder offen ist.</summary>
    private void RemoveWhenDone(ActiveRequest request)
    {
        var now = time.GetUtcNow();
        var pending = request.Recipients.Values
            .Select(e => e.LaterAt)
            .Where(at => at > now)
            .Max();
        if (pending is null)
        {
            _requests.Remove(request.Id);
            return;
        }
        if (request.CleanupScheduled)
            return;
        request.CleanupScheduled = true;
        Schedule(pending.Value, () =>
        {
            lock (_lock)
            {
                request.CleanupScheduled = false;
                RemoveWhenDone(request);
            }
            return Task.CompletedTask;
        });
    }

    private IEnumerable<BuddyInfo> ResolveRecipients(string from, string[]? targets)
    {
        var candidates = targets is null
            ? registry.Snapshot()
            : targets.Distinct(StringComparer.OrdinalIgnoreCase).Select(registry.Find).OfType<BuddyInfo>();
        return candidates.Where(b => b.Online && !string.Equals(b.UserId, from, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Erreichbar für Nachrichten, Spiele und Einladungen: frei oder beschäftigt. „Beschäftigt“ kommt oft automatisch (Mikrofon
    /// oder Kamera in Benutzung, z. B. im Discord-Sprachkanal, oder Vollbild) – gerade dann spielt man oft zusammen.
    /// Nur „Nicht stören“ und abwesend halten fern. (Kaffee-Anfragen warten dagegen, bis jemand frei ist.)
    /// </summary>
    internal static bool Reachable(PresenceState presence, DateTimeOffset now) =>
        Effective(presence, now) is PresenceKind.Free or PresenceKind.Busy;

    /// <summary>Busy/DoNotDisturb mit erreichtem „Until“ gilt als frei.</summary>
    internal static PresenceKind Effective(PresenceState presence, DateTimeOffset now) =>
        presence.Kind is PresenceKind.Busy or PresenceKind.DoNotDisturb && presence.Until <= now
            ? PresenceKind.Free
            : presence.Kind;

    private ActiveRequest Get(Guid requestId) =>
        _requests.TryGetValue(requestId, out var request)
            ? request
            : throw new HubException("Die Anfrage gibt es nicht mehr");

    private void Deliver(List<Func<Task>> outbox, ActiveRequest request, RecipientEntry entry)
    {
        entry.State = RecipientState.Delivered;
        var (userId, dto) = (entry.UserId, request.Dto);
        outbox.Add(() => notifier.User(userId).ReceiveRequest(dto));
        Status(outbox, request, entry, DeliveryState.Delivered);
    }

    private void Status(List<Func<Task>> outbox, ActiveRequest request, RecipientEntry entry, DeliveryState state)
    {
        var (sender, id, recipient) = (request.From, request.Id, entry.UserId);
        outbox.Add(() => notifier.User(sender).RecipientStatus(id, recipient, state));
    }

    private async Task SendAll(IEnumerable<Func<Task>> outbox)
    {
        foreach (var send in outbox)
        {
            try
            {
                await send();
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Nachricht an Client fehlgeschlagen");
            }
        }
    }

    /// <summary>Einmal-Timer über den <see cref="TimeProvider"/>; die Referenz wird bis zum Auslösen gehalten.</summary>
    private void Schedule(DateTimeOffset at, Func<Task> action)
    {
        lock (_lock)
        {
            ITimer? timer = null;
            timer = time.CreateTimer(_ =>
            {
                lock (_lock)
                    _timers.Remove(timer!);
                timer?.Dispose();
                _ = Run(action);
            }, null, at - time.GetUtcNow() is var due && due > TimeSpan.Zero ? due : TimeSpan.Zero, Timeout.InfiniteTimeSpan);
            _timers.Add(timer);
        }
    }

    private async Task Run(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Zeitgesteuerte Aktion fehlgeschlagen");
        }
    }
}
