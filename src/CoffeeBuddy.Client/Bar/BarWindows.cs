using System.Windows;
using CoffeeBuddy.Client.Sound;
using Microsoft.Extensions.DependencyInjection;

namespace CoffeeBuddy.Client.Bar;

/// <summary>Höchstens ein Kaffeebar-Fenster, mitten auf dem Bildschirm.</summary>
public sealed class BarWindows(BarState bar, BuddyDirectory directory, IBuddyConnection connection, SoundService? sound = null) : IBarWindow
{
    private BarWindow? _window;
    private volatile bool _open;

    public bool IsOpen => _open;

    public void Show()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null) return;
        dispatcher.BeginInvoke(() =>
        {
            if (_window is { } open)
            {
                if (open.WindowState == WindowState.Minimized) open.WindowState = WindowState.Normal;
                open.Activate();
                return;
            }
            var window = new BarWindow(bar, directory, connection.Me.UserId, sound);
            window.Closed += (_, _) =>
            {
                _window = null;
                _open = false;
            };
            _window = window;
            _open = true;
            window.Show();
            window.Activate();
        });
    }
}

public static class BarServiceCollectionExtensions
{
    public static IServiceCollection AddBar(this IServiceCollection services) => services
        .AddSingleton<BarState>()
        .AddSingleton<IBarWindow, BarWindows>()
        .AddSingleton<BarNotifications>();

    /// <summary>Vor dem Verbindungsaufbau erzeugen, damit der erste Stand und keine Bestellung verloren geht.</summary>
    public static void StartBar(this IServiceProvider services) => services.GetRequiredService<BarNotifications>();
}
