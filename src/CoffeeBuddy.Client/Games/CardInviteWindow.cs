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
    private readonly Dictionary<CardGame, RadioButton> _games = Enum.GetValues<CardGame>().ToDictionary(g => g,
        g => new RadioButton { Content = CardTexts.GameName(g), GroupName = "game", Margin = new Thickness(0, 0, 14, 4) });
    private readonly TextBlock _gameHint = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 10) };
    private readonly TextBlock _error = new() { Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A)), TextWrapping = TextWrapping.Wrap };

    public CardInviteWindow(CardTables tables, IReadOnlyList<BuddyInfo> online, IReadOnlyCollection<string> preselected,
        CardGame game = CardGame.Shedding)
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
        foreach (var radio in _games.Values)
        {
            games.Children.Add(radio);
            radio.Checked += (_, _) =>
            {
                _gameHint.Text = CardTexts.GameHint(Game);
                Validate();
            };
        }
        card.Children.Add(games);
        _gameHint.Style = (Style)Resources["Hint"];
        (_games.GetValueOrDefault(game) ?? _games[CardGame.Shedding]).IsChecked = true;
        _gameHint.Text = CardTexts.GameHint(Game);
        card.Children.Add(_gameHint);
        card.Children.Add(new TextBlock { Text = "WER SPIELT MIT?", Style = (Style)Resources["Heading"] });
        card.Children.Add(new TextBlock
        {
            Text = "Leute aus diesem Raum. Wer zusagt, ist dabei – du startest, sobald es losgehen soll.",
            Style = (Style)Resources["Hint"], Margin = new Thickness(0, 0, 0, 8),
        });
        var people = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (online.Count == 0) people.Children.Add(new TextBlock { Text = "Niemand sonst online", Style = (Style)Resources["Hint"] });
        var now = DateTimeOffset.UtcNow;
        foreach (var buddy in online)
        {
            var reachable = CardTexts.CanInvite(buddy, now);
            var box = new CheckBox
            {
                Content = CardTexts.InviteLabel(buddy, now),
                ToolTip = reachable ? buddy.UserId : "Gerade nicht einladbar – erst wenn „Nicht stören“ bzw. abwesend vorbei ist.",
                IsChecked = reachable && preselected.Contains(buddy.UserId, StringComparer.OrdinalIgnoreCase),
                IsEnabled = reachable,
            };
            ToolTipService.SetShowOnDisabled(box, true);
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

    private CardGame Game => _games.FirstOrDefault(g => g.Value.IsChecked == true).Key;

    private List<string> Chosen => _boxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).ToList();

    private void Validate()
    {
        var count = Chosen.Count;
        var max = CardRules.MaxPlayersFor(Game) - 1;
        var min = CardRules.MinPlayersFor(Game) - 1;
        _invite.IsEnabled = (count > 0 || min == 0) && count >= min && count <= max;
        _invite.Content = count == 0 && min == 0 ? "Allein spielen" : "Einladen";
        _error.Text = count > 0 && count < min ? $"Für {CardTexts.GameName(Game)} braucht es mindestens {min} Mitspieler."
            : count <= max ? ""
            : max == 1 ? $"{CardTexts.GameName(Game)} spielt man zu zweit – wähl genau einen Buddy."
            : $"Höchstens {max} Mitspieler bei {CardTexts.GameName(Game)}.";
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
            Validate();   // Knopf wieder freigeben – danach die Meldung setzen, sonst löscht Validate sie gleich wieder
            _error.Text = RequestTexts.Error(ex);
        }
    }
}
