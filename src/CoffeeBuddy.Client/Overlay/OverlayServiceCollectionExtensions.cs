using CoffeeBuddy.Client.Requests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CoffeeBuddy.Client.Overlay;

public static class OverlayServiceCollectionExtensions
{
    /// <summary>Avatar-Overlay statt Tray-Benachrichtigung für eingehende Anfragen (nach <c>AddRequests</c> aufrufen).</summary>
    public static IServiceCollection AddOverlay(this IServiceCollection services)
    {
        services.AddSingleton<Sound.SoundService>();
        services.AddSingleton<Tray.ITrayMenuContributor, Sound.SoundMenu>();
        services.AddSingleton<OverlayRequestPresenter>();
        services.Replace(ServiceDescriptor.Singleton<IIncomingRequestPresenter>(sp => sp.GetRequiredService<OverlayRequestPresenter>()));
        services.Replace(ServiceDescriptor.Singleton<Games.IMogPresenter>(sp => sp.GetRequiredService<OverlayRequestPresenter>()));
        // Erzeugt mit RequestNotifications (StartRequests), hört dann auf Antworten.
        services.AddSingleton<ResponseReactionPresenter>();
        services.Replace(ServiceDescriptor.Singleton<IReminderPresenter>(sp => sp.GetRequiredService<ResponseReactionPresenter>()));
        services.Replace(ServiceDescriptor.Singleton<Messages.IMessagePresenter>(sp => sp.GetRequiredService<ResponseReactionPresenter>()));
        services.Replace(ServiceDescriptor.Singleton<Games.IRpsPresenter>(sp => sp.GetRequiredService<ResponseReactionPresenter>()));
#if DEBUG
        services.AddSingleton<Tray.ITrayMenuContributor, OverlayDebugMenu>();
#endif
        return services;
    }
}
