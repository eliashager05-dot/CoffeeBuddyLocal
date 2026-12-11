using System.Reflection;

namespace CoffeeBuddy.Shared;

/// <summary>Was ein Server über sich sagt (<see cref="IBuddyHub.GetServerInfo"/>): für „Wer hostet?“ und klare Update-Hinweise.</summary>
/// <param name="Version">Coffee-Buddy-Version des Servers bzw. Gastgebers, z. B. „1.0.22“; null = unbekannt (Entwicklungsstand).</param>
/// <param name="HostName">Team-Code und lokales Netzwerk: Name dessen, dessen PC gerade Gastgeber ist; null bei einem eigenen Server.</param>
public record ServerInfo(string? Version, string? HostName);

/// <summary>Versionsnummern von Coffee Buddy (die Release-Pipeline setzt sie mit <c>-p:Version=…</c>).</summary>
public static class AppVersion
{
    /// <summary>Ab dieser Version beantwortet ein Server <see cref="IBuddyHub.GetServerInfo"/>; wer es nicht kann, ist älter.</summary>
    public const string ServerInfoSince = "1.0.22";

    /// <summary>Version dieser Coffee-Buddy-Dateien; null in Entwicklungsständen (ohne gesetzte Version).</summary>
    public static string? Current { get; } = Of(typeof(AppVersion).Assembly);

    /// <summary>„1.0.22“ aus der Assembly (ohne Build-Anhang wie „+abc123“); null, wenn keine Version gesetzt wurde.</summary>
    public static string? Of(Assembly assembly)
    {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (version?.IndexOf('+') is int plus and >= 0) version = version[..plus];
        return Normalize(version);
    }

    /// <summary>Leer oder die Vorgabe „1.0.0“ (nicht gesetzt) = unbekannt.</summary>
    public static string? Normalize(string? version) =>
        string.IsNullOrWhiteSpace(version) || version.Trim() is "1.0.0" or "1.0.0.0" or "0.0.0" ? null : version.Trim();

    /// <summary><paramref name="version"/> ist sicher älter als <paramref name="than"/> (unlesbare Versionen sind es nicht).</summary>
    public static bool IsOlder(string? version, string? than) =>
        Parse(version) is { } a && Parse(than) is { } b && a < b;

    private static Version? Parse(string? version)
    {
        if (version is null) return null;
        var dash = version.IndexOf('-');
        return Version.TryParse(dash >= 0 ? version[..dash] : version, out var v) ? v : null;
    }
}
