using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using CoffeeBuddy.Client.Lan;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client;

/// <summary>Fehler beim Beitreten oder Erstellen, mit einer Meldung für den Nutzer.</summary>
public sealed class RoomApiException(string message, Exception? inner = null) : Exception(message, inner)
{
    /// <summary>Der Server hat keinen offenen Bereich: man kommt nur mit einem Raum-Code hinein.</summary>
    public bool CodeRequired { get; init; }
}

/// <summary>HTTP-Aufrufe für Räume: Server prüfen, Code prüfen (beitreten) und neuen Raum erstellen.</summary>
public sealed class RoomApi(HttpMessageHandler? handler = null)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    /// <summary>Erster Start: prüft den Server und liefert seinen offenen Bereich „Alle“ (ohne Code).</summary>
    public async Task<SavedRoom> ConnectAsync(string serverUrl, CancellationToken ct = default)
    {
        var url = CheckUrl(serverUrl);
        // Lokales Netzwerk: kein Server zu prüfen, den Gastgeber sucht die Verbindung selbst (Lan.LanNetwork).
        if (LocalNetwork.Is(url)) return SavedRoom.Lobby(LocalNetwork.ServerUrl);
        // Team-Code: der Vermittlungsserver wird erst beim Verbinden gesucht (Lan.TeamNetwork).
        if (TeamCode.Is(url)) return SavedRoom.Lobby(url);
        using var client = CreateClient(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, RoomRoutes.Current);
        using var response = await SendAsync(client, request, url, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new RoomApiException("Dieser Server lässt nur mit Raum-Code hinein. Bitte den Code eingeben.") { CodeRequired = true };
        await EnsureOk(response, ct);
        var room = await response.Content.ReadFromJsonAsync<RoomInfo>(CoffeeBuddyJson.Options, ct)
                   ?? throw new RoomApiException("Unerwartete Antwort vom Server.");
        return new SavedRoom(url, "", room.Name);
    }

    /// <summary>Prüft den Code und liefert den Raum dazu.</summary>
    public async Task<SavedRoom> JoinAsync(string serverUrl, string code, CancellationToken ct = default)
    {
        var url = CheckUrl(serverUrl);
        if (!AppSettings.IsServerUrl(url)) throw new RoomApiException(LanRoomsUnsupported);
        code = code.Trim();
        if (code.Length == 0) throw new RoomApiException("Bitte den Raum-Code eingeben.");

        using var client = CreateClient(url);
        using var request = new HttpRequestMessage(HttpMethod.Get, RoomRoutes.Current);
        request.Headers.Add(HubRoutes.RoomCodeHeader, code);
        using var response = await SendAsync(client, request, url, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new RoomApiException("Diesen Raum-Code kennt der Server nicht.");
        await EnsureOk(response, ct);
        var room = await response.Content.ReadFromJsonAsync<RoomInfo>(CoffeeBuddyJson.Options, ct)
                   ?? throw new RoomApiException("Unerwartete Antwort vom Server.");
        return new SavedRoom(url, code, room.Name);
    }

    /// <summary>Legt einen Raum an; der zurückgegebene Code ist das Einzige, womit man ihm beitreten kann.</summary>
    public async Task<SavedRoom> CreateAsync(string serverUrl, string name, string? createKey = null, CancellationToken ct = default)
    {
        var url = CheckUrl(serverUrl);
        if (!AppSettings.IsServerUrl(url)) throw new RoomApiException(LanRoomsUnsupported);
        name = name.Trim();
        if (name.Length == 0) throw new RoomApiException("Bitte einen Namen für den Raum eingeben.");

        using var client = CreateClient(url);
        using var request = new HttpRequestMessage(HttpMethod.Post, RoomRoutes.Rooms)
        {
            Content = JsonContent.Create(new CreateRoomRequest(name), options: CoffeeBuddyJson.Options),
        };
        if (!string.IsNullOrWhiteSpace(createKey))
            request.Headers.Add(RoomRoutes.CreateKeyHeader, createKey.Trim());
        using var response = await SendAsync(client, request, url, ct);
        if (response.StatusCode == HttpStatusCode.Forbidden)
            throw new RoomApiException("Auf diesem Server dürfen nur Berechtigte Räume erstellen (Ersteller-Schlüssel fehlt oder ist falsch).");
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new RoomApiException("Gerade wurden zu viele Räume erstellt. Bitte gleich noch mal versuchen.");
        await EnsureOk(response, ct);
        var room = await response.Content.ReadFromJsonAsync<CreatedRoom>(CoffeeBuddyJson.Options, ct)
                   ?? throw new RoomApiException("Unerwartete Antwort vom Server.");
        return new SavedRoom(url, room.Code, room.Name);
    }

    private const string LanRoomsUnsupported =
        "Im lokalen Netzwerk und mit Team-Code gibt es nur den offenen Bereich „Alle“. Räume mit Code brauchen einen Coffee-Buddy-Server.";

    /// <summary>Ergänzt fehlendes <c>https://</c> und prüft, dass es eine http(s)-Adresse ist.
    /// <see cref="LocalNetwork.ServerUrl"/> („lan“) steht für das lokale Netzwerk ohne Server, <c>team:…</c> für einen Team-Code.</summary>
    public static string CheckUrl(string serverUrl)
    {
        var url = AppSettings.NormalizeUrl(serverUrl);
        if (url.Length == 0) throw new RoomApiException("Bitte die Server-Adresse eingeben.");
        if (LocalNetwork.Is(url)) return LocalNetwork.ServerUrl;
        if (TeamCode.Is(url))
            return TeamCode.CodeOf(url) is { } code ? TeamCode.Scheme + code
                : throw new RoomApiException("Der Team-Code ist ungültig (Beispiel: K7QM-2XRT-9HWD).");
        if (!url.Contains("://", StringComparison.Ordinal)) url = "https://" + url;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            throw new RoomApiException("Die Server-Adresse ist ungültig (Beispiel: https://coffee.example.org).");
        return url;
    }

    private HttpClient CreateClient(string url) =>
        new(handler ?? new HttpClientHandler(), disposeHandler: handler is null)
        {
            BaseAddress = new Uri(url + "/"),
            Timeout = Timeout,
        };

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpRequestMessage request, string url, CancellationToken ct)
    {
        // Relative Pfade ohne führenden Slash, damit ein Server unter einem Unterpfad (https://host/coffee) funktioniert.
        request.RequestUri = new Uri(request.RequestUri!.OriginalString.TrimStart('/'), UriKind.Relative);
        try
        {
            return await client.SendAsync(request, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new RoomApiException($"Der Server {url} ist nicht erreichbar.", ex);
        }
    }

    private static async Task EnsureOk(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return;
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw new RoomApiException("Unter dieser Adresse läuft kein Coffee-Buddy-Server (oder er ist zu alt für Räume).");
        string? detail = null;
        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemBody>(CoffeeBuddyJson.Options, ct);
            detail = problem?.Detail;
        }
        catch (Exception) { }
        throw new RoomApiException(detail ?? $"Der Server antwortet mit {(int)response.StatusCode} {response.ReasonPhrase}.");
    }

    private sealed record ProblemBody(string? Detail);
}
