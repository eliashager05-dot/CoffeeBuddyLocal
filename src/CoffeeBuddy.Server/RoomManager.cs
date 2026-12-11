using CoffeeBuddy.Shared;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;

namespace CoffeeBuddy.Server;

/// <summary>Laufzeit-Zustand eines Raums: wer online ist, Anfragen, Nachrichten, Spiele, Kaffeebar, Profile und Stumm-Liste – getrennt von allen anderen Räumen.</summary>
public sealed class Room
{
    public Room(RoomRecord record, PresenceRegistry presence, ProfileStore profiles, IMuteStore mutes,
        RequestService requests, MessageService messages, RpsService games, MogService mogs, CardTableService cards, BarService bar)
    {
        Record = record;
        Presence = presence;
        Profiles = profiles;
        Mutes = mutes;
        Requests = requests;
        Messages = messages;
        Games = games;
        Mogs = mogs;
        Cards = cards;
        Bar = bar;
    }

    public RoomRecord Record { get; }
    public string Id => Record.Id;
    public PresenceRegistry Presence { get; }
    public ProfileStore Profiles { get; }
    public IMuteStore Mutes { get; }
    public RequestService Requests { get; }
    public MessageService Messages { get; }
    /// <summary>Schere, Stein, Papier.</summary>
    public RpsService Games { get; }
    /// <summary>Mogg-Battle.</summary>
    public MogService Mogs { get; }
    /// <summary>Kaffeeklatsch (Kartenspiel in der Gruppe).</summary>
    public CardTableService Cards { get; }
    /// <summary>Kaffeebar: wer gerade was trinkt.</summary>
    public BarService Bar { get; }

    /// <summary>SignalR-Gruppe aller Verbindungen im Raum.</summary>
    public static string Group(string roomId) => $"room:{roomId}";

    /// <summary>SignalR-Gruppe aller Verbindungen eines Nutzers im Raum.</summary>
    public static string UserGroup(string roomId, string userId) => $"room:{roomId}:user:{userId.ToLowerInvariant()}";
}

/// <summary>Erzeugt die Räume bei der ersten Verbindung und hält sie danach im Speicher.</summary>
public class RoomManager(
    SqliteDatabase db,
    IHubContext<BuddyHub, IBuddyClient> hub,
    IOptions<CoffeeBuddyOptions> options,
    TimeProvider time,
    ILoggerFactory loggers)
{
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Room> _rooms = new(StringComparer.Ordinal);

    public Room Get(RoomRecord record)
    {
        lock (_lock)
        {
            if (_rooms.TryGetValue(record.Id, out var room))
                return room;

            var presence = new PresenceRegistry();
            var mutes = new SqliteMuteStore(db, record.Id);
            var notifier = new HubRequestNotifier(hub, record.Id);
            var profiles = new ProfileStore(db, record.Id, time, loggers.CreateLogger<ProfileStore>());
            room = new Room(record, presence, profiles, mutes,
                new RequestService(presence, mutes, notifier, options, time, loggers.CreateLogger<RequestService>()),
                new MessageService(presence, mutes, notifier, time, loggers.CreateLogger<MessageService>()),
                new RpsService(presence, mutes, notifier, time, loggers.CreateLogger<RpsService>()),
                new MogService(presence, mutes, notifier, time, loggers.CreateLogger<MogService>()),
                new CardTableService(presence, mutes, notifier, time, loggers.CreateLogger<CardTableService>()),
                new BarService(presence, mutes, time, loggers.CreateLogger<BarService>()));
            _rooms[record.Id] = room;
            return room;
        }
    }

    /// <summary>Schon geladener Raum oder null (Tests).</summary>
    public Room? Find(string roomId)
    {
        lock (_lock)
            return _rooms.GetValueOrDefault(roomId);
    }
}
