using System.Windows;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CoffeeBuddy.Client.Games;

/// <summary>„Herausforderungen“ (nur wenn es offene gibt): je Herausforderung an mich die drei Hände und „Ablehnen“.</summary>
public sealed class RpsMenu(RpsGames games, UserActions actions, TimeProvider time) : ITrayMenuContributor
{
    public int Order => TrayMenuOrder.OpenChallenges;

    public IEnumerable<FrameworkElement> CreateItems() => CreateNodes().Select(n => n.ToWpf());

    public IReadOnlyList<MenuNode> CreateNodes()
    {
        var open = games.Open;
        if (open.Count == 0) return [];

        var now = time.GetUtcNow();
        return
        [
            new($"Herausforderungen ({open.Count})")
            {
                Children = open.Select(challenge => new MenuNode(RpsTexts.MenuEntry(challenge, now))
                {
                    ToolTip = RpsTexts.Challenge(challenge),
                    Children =
                    [
                        .. RpsTexts.All.Select(hand => new MenuNode(RpsTexts.Button(hand)) { Click = () => Answer(challenge.Id, hand) }),
                        MenuNode.Separator,
                        new("Ablehnen") { Click = () => Answer(challenge.Id, null) },
                    ],
                }).ToList(),
            },
        ];
    }

    private void Answer(Guid challengeId, RpsHand? hand) =>
        _ = actions.RunAsync("Antwort nicht verschickt", () => games.AnswerAsync(challengeId, hand));
}

public static class GamesServiceCollectionExtensions
{
    /// <summary>Schere, Stein, Papier: Spiel-Zustand, Dialog, Benachrichtigungen und Tray-Menü (nach <c>AddRequests</c>).</summary>
    public static IServiceCollection AddGames(this IServiceCollection services)
    {
        services.AddSingleton<RpsGames>();
        services.AddSingleton<RpsComposer>();
        services.TryAddSingleton<IRpsPresenter, TrayRpsPresenter>();
        services.AddSingleton<RpsNotifications>();
        services.AddSingleton<ITrayMenuContributor, RpsMenu>();
        return services;
    }

    /// <summary>Vor dem Verbindungsaufbau erzeugen, damit keine Herausforderung verloren geht.</summary>
    public static void StartGames(this IServiceProvider services) => services.GetRequiredService<RpsNotifications>();
}
