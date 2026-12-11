using System.Windows;
using CoffeeBuddy.Client.Bar;
using CoffeeBuddy.Client.Editor;
using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Client.Overlay;
using CoffeeBuddy.Client.Presence;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Rooms;
using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Client.Updates;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CoffeeBuddy.Client;

public partial class App : Application
{
    private Mutex? _singleInstance;
    private IHost? _host;

    private string _dataDir = CommandLine.DefaultDataDir;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // Sonst beendet sich die App bei einem Fehler wortlos (kein Fenster, kein Tray-Icon).
        DispatcherUnhandledException += (_, args) =>
        {
            ReportCrash(args.Exception);
            args.Handled = true;
            Shutdown(3);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => ReportCrash(args.ExceptionObject as Exception);

        CommandLine cli;
        try { cli = CommandLine.Parse(e.Args); }
        catch (ArgumentException ex)
        {
            MessageBox.Show(ex.Message + "\n\nAufruf: CoffeeBuddy.Client [--user <id>] [--data <ordner>] [--server <url>] [--gallery]", "Coffee Buddy");
            Shutdown(2);
            return;
        }

#if DEBUG
        if (cli.Gallery)
        {
            var gallery = new AnimationGalleryWindow();
            gallery.Closed += (_, _) => Shutdown();
            gallery.Show();
            return;
        }
#endif

        _dataDir = cli.DataDir;
        _singleInstance = new Mutex(true, $"CoffeeBuddy-{cli.UserId}", out bool first);
        if (!first && !(cli.Restarted && AppRestart.WaitForPreviousInstance(_singleInstance)))
        {
            _singleInstance.Dispose();
            _singleInstance = null;
            MessageBox.Show($"Coffee Buddy läuft für „{cli.UserId}“ bereits.", "Coffee Buddy");
            Shutdown(1);
            return;
        }

        var settings = AppSettings.Load(cli.DataDir, defaultDisplayName: cli.UserId == Environment.UserName.ToLowerInvariant()
            ? Environment.UserName : cli.UserId);
        if (cli.ServerUrl is not null) settings.ServerUrl = cli.ServerUrl;
        if (!settings.IsConfigured)
        {
            // Der Server steckt nicht im Build: beim ersten Start danach fragen; man landet dann im offenen Bereich „Alle“.
            if (RoomsController.RunSetup(settings, cli, new RoomApi()) is null) { Shutdown(); return; }
        }
        settings.Save(cli.DataDir);

        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddDebug();
        builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(cli.DataDir, "logs")));
        builder.Services.AddSingleton(cli);
        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddBuddyConnection();
        builder.Services.AddSingleton<BuddyDirectory>();
        builder.Services.AddSingleton<TrayIconService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<TrayIconService>());
        builder.Services.AddSingleton<ITrayMenuContributor, OnlineBuddiesMenu>();
        builder.Services.AddRooms();
        builder.Services.AddSingleton<ITrayMenuContributor, ExitMenu>();
        builder.Services.AddRequests();
        builder.Services.AddGames();
        builder.Services.AddBar();
        builder.Services.AddAvatarEditor();
        builder.Services.AddOverlay();
        builder.Services.AddPresence();
        builder.Services.AddUpdates();
#if DEBUG
        builder.Services.AddSingleton<ITrayMenuContributor, DebugMenu>();
#endif
        _host = builder.Build();
        _host.Services.GetRequiredService<BuddyDirectory>();
        _host.Services.StartRequests();
        _host.Services.StartGames();
        _host.Services.StartBar();
        _host.Services.StartAvatarEditor();
        _host.Services.StartPresence();
        await _host.StartAsync();
        _host.Services.GetRequiredService<ILogger<App>>().LogInformation("Coffee Buddy gestartet für {UserId} → {Server} (Räume: {Rooms})", cli.UserId, settings.ServerUrl, settings.ActiveRoomNames);
    }

    /// <summary>Schreibt den Fehler nach <c>&lt;data&gt;/logs/crash.log</c> und zeigt ihn an.</summary>
    private void ReportCrash(Exception? ex)
    {
        var path = WriteCrashLog(ex);
        try
        {
            MessageBox.Show($"Coffee Buddy ist auf einen Fehler gestoßen und wird beendet.\n\n{ex?.Message}\n\nDetails: {path}",
                "Coffee Buddy", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception) { }
    }

    /// <summary>Hängt den Fehler an <c>&lt;data&gt;/logs/crash.log</c> an; liefert den Pfad.</summary>
    private string WriteCrashLog(Exception? ex)
    {
        var path = Path.Combine(_dataDir, "logs", "crash.log");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception) { }
        return path;
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_host is not null)
        {
            _host.Services.GetRequiredService<TrayIconService>().Close();
            var host = _host;
            try
            {
                Task.Run(async () =>
                {
                    await host.StopAsync(TimeSpan.FromSeconds(5));
                    host.Dispose();
                }).Wait(TimeSpan.FromSeconds(6));
            }
            catch (Exception ex)
            {
                // Beim Beenden nur protokollieren: kein Fehlerfenster, und der Mutex muss trotzdem frei werden (Neustart wartet darauf).
                WriteCrashLog(ex);
            }
        }
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
