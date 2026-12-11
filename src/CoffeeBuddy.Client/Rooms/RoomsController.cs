using System.Windows;
using CoffeeBuddy.Client.Tray;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace CoffeeBuddy.Client.Rooms;

/// <summary>Öffnet die Raum-Verwaltung (höchstens ein Fenster, nicht modal) bzw. beim ersten Start modal.</summary>
public sealed class RoomsController(AppSettings settings, CommandLine cli, RoomApi api, RoomConnections connections,
    Lan.LanNetwork lan, ILogger<RoomsController> logger)
{
    private RoomsWindow? _window;

    public void Open() => Application.Current?.Dispatcher.BeginInvoke(Show);

    private void Show()
    {
        if (_window is not null)
        {
            if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
            _window.Activate();
            return;
        }
        var window = _window = Create(settings, cli, api, isSetup: false, connections, logger, lan);
        var viewModel = (RoomsViewModel)window.DataContext;
        // Verbindungszustände live nachziehen, solange das Fenster offen ist.
        Action refresh = () => window.Dispatcher.BeginInvoke(viewModel.Reload);
        connections.RoomsChanged += refresh;
        window.Closed += (_, _) =>
        {
            connections.RoomsChanged -= refresh;
            _window = null;
        };
        window.Show();
        window.Activate();
    }

    /// <summary>Erster Start: fragt modal nur nach dem Server; danach ist man im offenen Bereich „Alle“.</summary>
    /// <returns>Der gewählte Raum, schon in <paramref name="settings"/> eingetragen; null = abgebrochen.</returns>
    public static SavedRoom? RunSetup(AppSettings settings, CommandLine cli, RoomApi api)
    {
        var window = Create(settings, cli, api, isSetup: true, connections: null, NullLogger.Instance);
        if (window.ShowDialog() != true || window.Room is not { } room) return null;
        // Sicherstellen, dass der gewählte Raum auch aktiv ist (sonst startet die App ohne Server-Adresse).
        settings.UseRoom(room);
        return room;
    }

    private static RoomsWindow Create(AppSettings settings, CommandLine cli, RoomApi api, bool isSetup,
        RoomConnections? connections, ILogger logger, Lan.LanNetwork? lan = null)
    {
        RoomsWindow? window = null;
        var viewModel = new RoomsViewModel(settings, cli, api, isSetup)
        {
            Confirm = question => window?.Ask(question) ?? false,
            SetClipboard = SetClipboard,
            ApplyRooms = async () =>
            {
                if (connections is null) return;
                try { await connections.ApplyRoomsAsync(); }
                catch (Exception ex) { logger.LogError(ex, "Räume nicht übernommen"); }
            },
            LanHostChanged = async () =>
            {
                if (lan is null) return;
                try { await lan.PreferenceChangedAsync(); }
                catch (Exception ex) { logger.LogError(ex, "Gastgeber-Einstellung nicht übernommen"); }
            },
            IsLanHosting = () => lan?.IsHosting == true,
            HostOf = room => connections is null ? "" : HostTexts.Describe(connections.ServerOf(room), CoffeeBuddy.Shared.AppVersion.Current),
            StatusOf = room => connections?.Rooms.FirstOrDefault(r => r.Room.SameAs(room)) is { Room: not null } r ? r.Status : null,
        };
        window = new RoomsWindow(viewModel);
        return window;
    }

    private static void SetClipboard(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception) { MessageBox.Show($"Raum-Code: {text}", "Coffee Buddy"); }
    }
}

/// <summary>Tray-Eintrag „Räume …“ – alles Weitere passiert im Fenster.</summary>
public sealed class RoomsMenu(RoomsController rooms) : ITrayMenuContributor
{
    public int Order => TrayMenuOrder.Rooms;

    public IEnumerable<FrameworkElement> CreateItems() => CreateNodes().Select(n => n.ToWpf());

    public IReadOnlyList<MenuNode> CreateNodes() => [new MenuNode("Räume …") { Click = rooms.Open }];
}

public static class RoomsServiceCollectionExtensions
{
    /// <summary>Raum-Verwaltung: HTTP-Aufrufe, Fenster und Tray-Eintrag.</summary>
    public static IServiceCollection AddRooms(this IServiceCollection services) => services
        .AddSingleton<RoomApi>()
        .AddSingleton<RoomsController>()
        .AddSingleton<ITrayMenuContributor, RoomsMenu>();
}
