using System.Reflection;

namespace CoffeeBuddy.Client.Lan;

/// <summary>
/// Giphy-Schlüssel für den eingebauten Server (lokales Netzwerk, Team-Code): ohne ihn bleibt die GIF-Suche leer.
/// Kommt aus den Einstellungen (<see cref="AppSettings.GiphyApiKey"/>) oder, falls dort leer, aus dem Build
/// (Release-Workflow: Repository-Secret <c>GIPHY_API_KEY</c> → MSBuild-Eigenschaft <c>GiphyApiKey</c> → AssemblyMetadata).
/// </summary>
public static class GiphyKey
{
    public const string MetadataName = "GiphyApiKey";

    /// <summary>Im Build hinterlegter Schlüssel; null, wenn keiner.</summary>
    public static string? Built { get; } = typeof(GiphyKey).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == MetadataName)?.Value is { Length: > 0 } key ? key : null;

    /// <summary>Schlüssel aus den Einstellungen, sonst aus dem Build; null = GIFs aus.</summary>
    public static string? Resolve(AppSettings? settings) =>
        settings?.GiphyApiKey is { } own && !string.IsNullOrWhiteSpace(own) ? own.Trim() : Built;
}
