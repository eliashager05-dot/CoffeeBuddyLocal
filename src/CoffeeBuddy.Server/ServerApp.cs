using System.Security.Cryptography;
using System.Text;
using System.Threading.RateLimiting;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.Options;

namespace CoffeeBuddy.Server;

/// <summary>
/// Baut den Server (Dienste, Endpunkte, Hub). Genutzt von <c>Program</c> (eigenständiger Server) und vom Client,
/// der im lokalen Netzwerk ohne eigenen Server selbst Gastgeber sein kann.
/// </summary>
public static class ServerApp
{
    /// <summary>Größte Hub-Nachricht: ein Bild (<see cref="Images.MaxBytes"/>) als Base64 plus Rest der Nachricht.</summary>
    public const long MaxHubMessageBytes = Images.MaxBytes / 3 * 4 + 64 * 1024;

    /// <param name="configure">Läuft vor dem Bauen, z. B. für Adresse, Datenbank oder Logging.</param>
    public static WebApplication Build(WebApplicationOptions options, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(options);
        configure?.Invoke(builder);

        builder.Services.AddOptions<CoffeeBuddyOptions>()
            .Bind(builder.Configuration.GetSection(CoffeeBuddyOptions.Section));
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton(_ => new SqliteDatabase(
            builder.Configuration.GetConnectionString("Db") ?? SqliteDatabase.DefaultConnectionString));
        builder.Services.AddSingleton(sp =>
        {
            var o = sp.GetRequiredService<IOptions<CoffeeBuddyOptions>>().Value;
            var store = new RoomStore(sp.GetRequiredService<SqliteDatabase>(), sp.GetRequiredService<TimeProvider>(), o.OpenLobby);
            if (!string.IsNullOrWhiteSpace(o.TeamKey))
                store.EnsureLegacy(o.TeamKey, o.TeamName);
            return store;
        });
        builder.Services.AddSingleton<RoomManager>();
        builder.Services.AddSingleton<UnlockStore>();
        builder.Services.AddMemoryCache();
        builder.Services.AddHttpClient<IGifSearch, GiphyGifSearch>(c => c.Timeout = TimeSpan.FromSeconds(10));
        builder.Services.AddHealthChecks();
        builder.Services.AddRateLimiter(o =>
        {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy(RoomRoutes.Rooms, http =>
            {
                var perMinute = Math.Max(1, http.RequestServices.GetRequiredService<IOptions<CoffeeBuddyOptions>>().Value.RoomsPerMinute);
                return RateLimitPartition.GetFixedWindowLimiter("create-room", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = perMinute,
                    Window = TimeSpan.FromMinutes(1),
                });
            });
        });
        // Bilder in Nachrichten (Base64 im JSON) sind größer als die üblichen 32 KB.
        builder.Services.AddSignalR(o => o.MaximumReceiveMessageSize = MaxHubMessageBytes)
            .AddJsonProtocol(o => CoffeeBuddyJson.Configure(o.PayloadSerializerOptions));
        builder.Services.ConfigureHttpJsonOptions(o => CoffeeBuddyJson.Configure(o.SerializerOptions));

        var app = builder.Build();

        app.MapHealthChecks("/health");
        app.UseRateLimiter();

        // Neuen Raum anlegen: liefert den Code einmalig zurück (gespeichert wird nur sein Hash).
        app.MapPost(RoomRoutes.Rooms, (CreateRoomRequest body, HttpRequest request, RoomStore rooms, IOptions<CoffeeBuddyOptions> o) =>
        {
            var required = o.Value.CreateRoomKey;
            if (required.Length > 0)
            {
                var given = request.Headers[RoomRoutes.CreateKeyHeader].ToString();
                if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(given), Encoding.UTF8.GetBytes(required)))
                    return Results.Problem("Auf diesem Server darf nicht jeder Räume erstellen.", statusCode: StatusCodes.Status403Forbidden);
            }
            try
            {
                var (room, code) = rooms.Create(body.Name);
                return Results.Ok(new CreatedRoom(room.Id, room.Name, code));
            }
            catch (ArgumentException ex)
            {
                return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
            }
        }).RequireRateLimiting(RoomRoutes.Rooms);

        // Raum zum Code prüfen (Beitreten): 200 mit Name oder 401.
        app.MapGet(RoomRoutes.Current, (HttpRequest request, RoomStore rooms) =>
            rooms.Find(request) is { } room ? Results.Ok(new RoomInfo(room.Id, room.Name)) : Results.Unauthorized());

        app.UseMiddleware<RoomCodeMiddleware>();
        app.MapHub<BuddyHub>(HubRoutes.Buddy);

        return app;
    }
}
