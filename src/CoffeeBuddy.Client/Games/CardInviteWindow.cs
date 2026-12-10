using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Kaffeeklatsch eröffnen: Buddies ankreuzen (2–8 Leute mit mir) und einladen.</summary>
public sealed class CardInviteWindow : Window
{
    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);

    private readonly CardTables _tables;
    private readonly Dictionary<string, CheckBox> _boxes = new(StringComparer.OrdinalIgnoreCase);
    private readonly Button _invite = new() { Content = "Einladen", MinWidth = 110, IsDefault = true };
    private readonly RadioButton _shedding = new() { Content = CardTexts.GameName(CardGame.Shedding), IsChecked = true, GroupName = "game", Margin = new Thickness(0, 0, 14, 0) };
    private readonly RadioButton _blackjack = new() { Content = CardTexts.GameName(CardGame.Blackjack), GroupName = "game" };
    private readonly TextBlock _gameHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBlock _error = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A)), TextWrapping = TextWrapping.Wrap };

    public CardInviteWindow(CardTables tables, IReadOnlyList<BuddyInfo> online, IReadOnlyCollection<string> preselected)
    {
        _tables = tables;
        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Theme));
        Title = $"Coffee Buddy – {CardTexts.Name}";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x24, 0x33));
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;
        Foreground = new SolidColorBrush(Color.FromRgb(0x3A, 0x2A, 0x2E));
        UseLayoutRounding = true;

        var card = new StackPanel { Width = 340 };
        card.Children.Add(new TextBlock { Text = "WAS WIRD GESPIELT?", Style = (Style)Resources["Heading"] });
        var games = new WrapPanel();
        games.Children.Add(_shedding);
        games.Children.Add(_blackjack);
        card.Children.Add(games);
        _gameHint.Style = (Style)Resources["Hint"];
        _shedding.Checked += (_, _) => _gameHint.Text = CardTexts.GameHint(Game);
        _blackjack.Checked += (_, _) => _gameHint.Text = CardTexts.GameHint(Game);
        _gameHint.Text = CardTexts.GameHint(Game);
        card.Children.Add(_gameHint);
        card.Children.Add(new TextBlock { Text = "WER SPIELT MIT?", Style = (Style)Resources["Heading"] });
        card.Children.Add(new TextBlock
        {
            Text = $"Bis zu {CardRules.MaxPlayers - 1} Leute aus diesem Raum. Wer zusagt, ist dabei – du startest, sobald es losgehen soll.",
            Style = (Style)Resources["Hint"], Margin = new Thickness(0, 0, 0, 8),
        });
        var people = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (online.Count == 0) people.Children.Add(new TextBlock { Text = "Niemand sonst online", Style = (Style)Resources["Hint"] });
        foreach (var buddy in online)
        {
            var box = new CheckBox { Content = buddy.DisplayName, ToolTip = buddy.UserId, IsChecked = preselected.Contains(buddy.UserId, StringComparer.OrdinalIgnoreCase) };
            box.Checked += (_, _) => Validate();
            box.Unchecked += (_, _) => Validate();
            _boxes[buddy.UserId] = box;
            people.Children.Add(box);
        }
        card.Children.Add(people);
        card.Children.Add(_error);

        _invite.Style = (Style)Resources["PrimaryButton"];
        _invite.Click += async (_, _) => await InviteAsync();
        var cancel = new Button { Content = "Abbrechen", IsCancel = true, MinWidth = 90 };
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, -6) };
        buttons.Children.Add(_invite);
        buttons.Children.Add(cancel);
        card.Children.Add(buttons);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = "☕ COFFEE BUDDY", FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF6, 0xEC, 0xD9)),
        });
        head.Children.Add(new TextBlock
        {
            Text = $"🃏 {CardTexts.Name}", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0xA9, 0xC4)),
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var root = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        root.Children.Add(head);
        root.Children.Add(new ContentControl { Style = (Style)Resources["Card"], Content = card });
        Content = root;
        Validate();
    }

    private CardGame Game => _blackjack.IsChecked == true ? CardGame.Blackjack : CardGame.Shedding;

    private List<string> Chosen => _boxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).ToList();

    private void Validate()
    {
        var count = Chosen.Count;
        _invite.IsEnabled = count is > 0 and < CardRules.MaxPlayers;
        _error.Text = count >= CardRules.MaxPlayers ? $"Höchstens {CardRules.MaxPlayers - 1} Mitspieler." : "";
    }

    private async Task InviteAsync()
    {
        _invite.IsEnabled = false;
        try
        {
            await _tables.OpenAsync(Chosen, Game);
            Close();
        }
        catch (Exception ex)
        {
            _error.Text = RequestTexts.Error(ex);
            Validate();
        }
    }
}
