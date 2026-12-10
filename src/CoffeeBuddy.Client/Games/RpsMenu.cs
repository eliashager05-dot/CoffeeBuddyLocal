using System.Windows;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Tray;
using CoffeeBuddy.Shared;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// „Herausforderungen“ (nur wenn es offene gibt): je Herausforderung an mich zu Schere, Stein, Papier die drei Hände und
/// „Ablehnen“, je Mogg-Battle „Annehmen“ (wenn Fotos gehen, auch „Mit Foto annehmen“) und „Kneifen“.
/// </summary>
public sealed class RpsMenu(RpsGames games, UserActions actions, TimeProvider time, MogBattles? mogs = null,
    IMogPhotoPicker? photos = null) : ITrayMenuContributor
{
    public int Order => TrayMenuOrder.OpenChallenges;

    public IEnumerable<FrameworkElement> CreateItems() => CreateNodes().Select(n => n.ToWpf());

    public IReadOnlyList<MenuNode> CreateNodes()
    {
        var open = games.Open;
        var battles = mogs?.Open ?? [];
        if (open.Count + battles.Count == 0) return [];

        var now = time.GetUtcNow();
        return
        [
            new($"Herausforderungen ({open.Count + battles.Count})")
            {
                Children =
                [
                    .. open.Select(challenge => new MenuNode(RpsTexts.MenuEntry(challenge, now))
                    {
                        ToolTip = RpsTexts.Challenge(challenge),
                        Children =
                        [
                            .. RpsTexts.All.Select(hand => new MenuNode(RpsTexts.Button(hand)) { Click = () => Answer(challenge.Id, hand) }),
                            MenuNode.Separator,
                            new("Ablehnen") { Click = () => Answer(challenge.Id, null) },
                        ],
                    }),
                    .. battles.Select(challenge => new MenuNode(MogTexts.MenuEntry(challenge, now))
                    {
                        ToolTip = MogTexts.Challenge(challenge),
                        Children =
                        [
                            new(MogTexts.Accept) { Click = () => AnswerMog(challenge.Id, true) },
                            .. (photos is null ? (MenuNode[])[] : [new(MogTexts.AcceptWithPhoto)
                            {
                                ToolTip = MogTexts.PhotoTip,
                                Click = () => AnswerMogWithPhoto(challenge.Id),
                            }]),
                            new(MogTexts.Decline) { Click = () => AnswerMog(challenge.Id, false) },
                        ],
                    }),
                ],
            },
        ];
    }

    private void AnswerMog(Guid challengeId, bool accept) =>
        _ = actions.RunAsync("Antwort nicht verschickt", () => mogs!.AnswerAsync(challengeId, accept));

    private void AnswerMogWithPhoto(Guid challengeId) =>
        _ = actions.RunAsync("Antwort nicht verschickt", async () =>
        {
            if (await photos!.PickAsync() is { } photo) await mogs!.AnswerAsync(challengeId, true, photo);
        });

    private void Answer(Guid challengeId, RpsHand? hand) =>
        _ = actions.RunAsync("Antwort nicht verschickt", () => games.AnswerAsync(challengeId, hand));
}

public static class GamesServiceCollectionExtensions
{
    /// <summary>Schere, Stein, Papier und Mogg-Battle: Spiel-Zustand, Dialoge, Benachrichtigungen und Tray-Menü (nach <c>AddRequests</c>).</summary>
    public static IServiceCollection AddGames(this IServiceCollection services)
    {
        services.AddSingleton<RpsGames>();
        services.AddSingleton<RpsComposer>();
        services.TryAddSingleton<IRpsPresenter, TrayRpsPresenter>();
        services.AddSingleton<RpsNotifications>();
        services.AddSingleton<MogBattles>();
        services.TryAddSingleton<IMogPhotoPicker, FileMogPhotoPicker>();
        services.TryAddSingleton<IMogPresenter, TrayMogPresenter>();
        services.AddSingleton<IMogArena, MogArenaPresenter>();
        services.AddSingleton<MogNotifications>();
        services.AddSingleton<CardTables>();
        services.TryAddSingleton<ICardTableUi, CardTableWindows>();
        services.TryAddSingleton<ICardInviteDialog, CardInviteDialog>();
        services.AddSingleton<CardNotifications>();
        services.AddSingleton<ITrayMenuContributor, RpsMenu>();
        return services;
    }

    /// <summary>Vor dem Verbindungsaufbau erzeugen, damit keine Herausforderung verloren geht.</summary>
    public static void StartGames(this IServiceProvider services)
    {
        services.GetRequiredService<RpsNotifications>();
        services.GetRequiredService<MogNotifications>();
        services.GetRequiredService<CardNotifications>();
    }
}
