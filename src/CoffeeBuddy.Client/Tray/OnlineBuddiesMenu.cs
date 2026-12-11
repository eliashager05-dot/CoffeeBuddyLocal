using System.Windows;
using CoffeeBuddy.Client.Bar;
using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Client.Messages;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tray;

/// <summary>
/// Verbindungszustand und die Buddies, die gerade online sind (alle zusammen auch als <see cref="BarTexts.Name"/>). Je Person ein Untermenü mit allem, was man ihr
/// schicken kann: jeder Anfragetyp, „Nachricht“ mit den Emotionen, „Schere, Stein, Papier …“, „Mogg-Battle“, „Kaffeeklatsch“, „Tic-Tac-Toe“ und „Stummschalten“
/// bzw. „Stumm aufheben“.
/// </summary>
public sealed class OnlineBuddiesMenu(
    IBuddyConnection connection,
    BuddyDirectory directory,
    RequestTypeCatalog types,
    OutgoingRequestStore outgoing,
    MuteList mutes,
    UserActions actions,
    MessageComposer composer,
    RpsComposer? games = null,
    MogBattles? mogs = null,
    IMogPhotoPicker? photos = null,
    ICardInviteDialog? cards = null,
    IBarWindow? bar = null) : ITrayMenuContributor
{
    public int Order => TrayMenuOrder.Buddies;

    public IEnumerable<FrameworkElement> CreateItems() => CreateNodes().Select(n => n.ToWpf());

    public IReadOnlyList<MenuNode> CreateNodes()
    {
        if (connection.Status != ConnectionStatus.Connected)
            return [MenuNode.Info(connection.Status == ConnectionStatus.Connecting ? "Verbinde mit Server …" : "Keine Verbindung zum Server")];

        var online = directory.Buddies
            .Where(b => b.Online && !string.Equals(b.UserId, connection.Me.UserId, StringComparison.OrdinalIgnoreCase))
            .OrderBy(b => b.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var me = directory.MyAvatar;
        var nodes = new List<MenuNode> { MenuNode.Info(online.Count == 0 ? "Niemand sonst online" : $"Online ({online.Count})") };
        if (bar is not null)
            nodes.Add(new MenuNode(BarTexts.MenuEntry) { ToolTip = BarTexts.MenuTip, Click = bar.Show });
        if (cards is not null && online.Count > 0)
        {
            nodes.Add(new MenuNode(CardTexts.MenuEntry) { ToolTip = CardTexts.MenuTip, Click = () => cards.Show([]) });
            nodes.Add(new MenuNode(CardTexts.SaboteurEntry) { ToolTip = CardTexts.SaboteurTip, Click = () => cards.Show([], CardGame.Saboteur) });
        }
        if (cards is not null)
            nodes.Add(new MenuNode(CardTexts.SlotsEntry) { ToolTip = CardTexts.SlotsTip, Click = () => cards.Show([], CardGame.Slots) });
        foreach (var buddy in online)
        {
            var muted = mutes.IsMuted(buddy.UserId);
            var children = types.Types
                .Select(type => new MenuNode(type.For(me).Label)
                {
                    Click = () => _ = actions.RunAsync("Anfrage nicht verschickt",
                        () => outgoing.SendAsync(type.Id, [buddy.UserId])),
                })
                .ToList();
            children.Add(MenuNode.Separator);
            children.Add(new MenuNode("Nachricht")
            {
                Children = MessageTexts.All
                    .Select(e => new MenuNode(MessageTexts.Label(e)) { Click = () => composer.Compose([buddy.UserId], e) })
                    .ToList(),
            });
            if (games is not null)
                children.Add(new MenuNode($"{RpsTexts.Name} …") { Click = () => games.Challenge(buddy.UserId) });
            if (mogs is not null)
                children.Add(MogEntry(mogs, buddy.UserId));
            if (cards is not null)
            {
                children.Add(new MenuNode(CardTexts.MenuEntry) { ToolTip = CardTexts.MenuTip, Click = () => cards.Show([buddy.UserId]) });
                children.Add(new MenuNode(CardTexts.TicTacToeEntry)
                {
                    ToolTip = CardTexts.TicTacToeTip, Click = () => cards.Show([buddy.UserId], CardGame.TicTacToe),
                });
            }
            children.Add(MenuNode.Separator);
            children.Add(new MenuNode(muted ? "Stumm aufheben" : "Stummschalten")
            {
                Click = () => _ = actions.RunAsync("Stummschalten fehlgeschlagen",
                    () => mutes.SetMutedAsync(buddy.UserId, !muted)),
            });
            nodes.Add(new MenuNode(muted ? $"{buddy.DisplayName} (stumm)" : buddy.DisplayName)
            {
                ToolTip = buddy.UserId,
                Children = children,
            });
        }
        return nodes;
    }

    /// <summary>„Mogg-Battle“: mit Avatar oder – wenn Fotos gehen – als Untermenü auch mit eigenem Foto.</summary>
    private MenuNode MogEntry(MogBattles mogs, string buddy)
    {
        const string failed = "Herausforderung nicht verschickt";
        if (photos is null)
            return new MenuNode($"💪 {MogTexts.Name}")
            {
                ToolTip = MogTexts.ChallengeTip,
                Click = () => _ = actions.RunAsync(failed, () => mogs.ChallengeAsync(buddy)),
            };
        return new MenuNode($"💪 {MogTexts.Name}")
        {
            ToolTip = MogTexts.ChallengeTip,
            Children =
            [
                new(MogTexts.WithAvatar) { Click = () => _ = actions.RunAsync(failed, () => mogs.ChallengeAsync(buddy)) },
                new(MogTexts.WithPhoto)
                {
                    ToolTip = MogTexts.PhotoTip,
                    Click = () => _ = actions.RunAsync(failed, async () =>
                    {
                        if (await photos.PickAsync() is { } photo) await mogs.ChallengeAsync(buddy, photo: photo);
                    }),
                },
            ],
        };
    }
}
