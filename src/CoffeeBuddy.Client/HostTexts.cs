using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client;

/// <summary>Was man über einen Server bzw. Gastgeber weiß (<see cref="BuddyConnection.Server"/>).</summary>
/// <param name="Info">Antwort auf <see cref="IBuddyHub.GetServerInfo"/>; null = (noch) keine.</param>
/// <param name="TooOld">Der Server kennt die Frage nicht: älter als <see cref="AppVersion.ServerInfoSince"/>.</param>
/// <param name="Hosted">Lokales Netzwerk oder Team-Code: ein PC aus dem Team ist Gastgeber (kein eigener Server).</param>
/// <param name="SelfHosting">Dieser PC ist gerade selbst Gastgeber.</param>
public sealed record ServerDetails(ServerInfo? Info, bool TooOld, bool Hosted, bool SelfHosting = false)
{
    public string? Version => Info?.Version;
    public string? HostName => Info?.HostName;
}

/// <summary>„Wer hostet?“ und Hinweise, wer auf welche Version aktualisieren muss. Ohne WPF, damit testbar.</summary>
public static class HostTexts
{
    /// <summary>Kurz für die Raumliste: „Gastgeber: Elias · 1.0.22“, „Server-Version 1.0.22“ …; leer, wenn man nichts weiß.</summary>
    /// <param name="mine">Eigene Version (<see cref="AppVersion.Current"/>).</param>
    public static string Describe(ServerDetails? server, string? mine)
    {
        if (server is null) return "";
        var older = Older(server, mine) ? $" – älter als deine ({mine})" : "";
        if (server.Hosted)
        {
            if (server.SelfHosting) return "Gastgeber: dieser PC" + (mine is null ? "" : $" · {mine}");
            if (server.TooOld) return $"Gastgeber: ein anderer PC · Version vor {AppVersion.ServerInfoSince} – bitte updaten";
            if (server.Info is null) return "";
            var who = server.HostName ?? "ein anderer PC";
            return $"Gastgeber: {who}" + (server.Version is { } v ? $" · {v}" : "") + older;
        }
        if (server.TooOld) return $"Server-Version vor {AppVersion.ServerInfoSince}";
        return server.Version is { } version ? $"Server-Version {version}{older}" : "";
    }

    /// <summary>Der Server/Gastgeber hat sicher eine ältere Version als man selbst.</summary>
    public static bool Older(ServerDetails? server, string? mine) =>
        server is not null && (server.TooOld ? mine is not null && !AppVersion.IsOlder(mine, AppVersion.ServerInfoSince) : AppVersion.IsOlder(server.Version, mine));

    /// <summary>
    /// Ein Server ohne eine Funktion (die Methode ist ihm unbekannt): wer muss worauf aktualisieren?
    /// </summary>
    /// <param name="lacks">Was fehlt, als Satzende nach „Dieser Server“: „kann noch kein Poker“, „hat noch keine Kaffeebar“.</param>
    /// <param name="without">Dasselbe nach „ohne“: „Poker“, „Kaffeebar“.</param>
    /// <param name="lan">Lokales Netzwerk: dort kann man den eigenen PC zum Gastgeber machen.</param>
    public static string Missing(ServerDetails? server, string? mine, string lacks, string without, bool lan = false)
    {
        var target = mine is null ? "die neueste Version" : mine;
        var version = server?.Version is { } v ? $" {v}" : server is { TooOld: true } ? $" vor {AppVersion.ServerInfoSince}" : "";
        if (server is not { Hosted: true })
            return $"Dieser Server{(version.Length > 0 ? $" (Version{version})" : "")} {lacks}. Bitte den Server auf {target} updaten.";

        var tip = lan ? LanHostTip : "";
        if (server.HostName is { } name)
            return $"{name} ist gerade Gastgeber und hat noch Coffee Buddy{version} – ohne {without}. " +
                   $"Bitte {name} auf {target} updaten und Coffee Buddy neu starten, dann geht’s.{tip}";
        return $"Der Gastgeber (ein anderer PC im Team) hat noch eine ältere Coffee-Buddy-Version{version} ohne {without}. " +
               $"Bitte den Gastgeber auf {target} updaten und neu starten, dann geht’s.{tip}";
    }

    /// <summary>Nur im lokalen Netzwerk: dort kann man den eigenen (neuen) PC zum Gastgeber machen.</summary>
    public const string LanHostTip = " Oder schalte unter „Räume“ → „Verbindung“ „Dieser PC ist Gastgeber“ ein.";
}
