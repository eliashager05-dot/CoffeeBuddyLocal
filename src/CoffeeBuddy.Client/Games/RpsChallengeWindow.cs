using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Zu Schere, Stein, Papier herausfordern: Gegner und eigene Hand wählen, optional eine kurze Nachricht dazu.
/// Pixel-Optik wie der Nachrichten-Dialog (<c>Theme/PixelTheme.xaml</c>).
/// </summary>
public sealed class RpsChallengeWindow : Window
{
    private const double ContentWidth = 320;

    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A));

    private readonly RpsGames _games;
    private readonly Dictionary<string, RadioButton> _opponents = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<RpsHand, RadioButton> _hands = [];
    private readonly TextBox _text = new()
    {
        MaxLength = BuddyMessage.MaxTextLength, Height = 48, Margin = new Thickness(0, 0, 0, 2),
        TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly TextBlock _error = new()
    {
        Foreground = Accent, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        Visibility = Visibility.Collapsed,
    };
    private readonly Button _send = new() { Content = "Herausfordern", IsDefault = true, MinWidth = 120 };

    public RpsChallengeWindow(RpsGames games, IReadOnlyList<BuddyInfo> buddies, string? opponent)
    {
        _games = games;
        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Theme));

        Title = $"Coffee Buddy – {RpsTexts.Name}";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x24, 0x33));
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;
        Foreground = new SolidColorBrush(Color.FromRgb(0x3A, 0x2A, 0x2E));
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var card = new StackPanel { Width = ContentWidth };
        card.Children.Add(Heading("GEGEN"));
        var people = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (buddies.Count == 0) people.Children.Add(Styled("Hint", new TextBlock { Text = "Niemand sonst online", Margin = new Thickness(0, 0, 0, 6) }));
        foreach (var buddy in buddies)
        {
            var radio = new RadioButton { Content = buddy.DisplayName, ToolTip = buddy.UserId, GroupName = "opponent" };
            radio.Checked += (_, _) => Validate();
            _opponents[buddy.UserId] = radio;
            people.Children.Add(radio);
        }
        card.Children.Add(people);

        card.Children.Add(Heading("DEINE HAND"));
        card.Children.Add(Styled("Hint", new TextBlock
        {
            Text = "Bleibt geheim, bis die andere Person gewählt hat.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4),
        }));
        // Drei gleich breite Spalten: alle Hände in einer Zeile.
        var hands = new System.Windows.Controls.Primitives.UniformGrid { Columns = RpsTexts.All.Count, Rows = 1, Margin = new Thickness(0, 0, -6, 8) };
        foreach (var hand in RpsTexts.All)
        {
            var radio = new RadioButton { Content = RpsTexts.Button(hand), GroupName = "hand", HorizontalAlignment = HorizontalAlignment.Stretch };
            radio.Checked += (_, _) => Validate();
            _hands[hand] = radio;
            hands.Children.Add(radio);
        }
        card.Children.Add(hands);

        card.Children.Add(Heading("NACHRICHT (OPTIONAL)"));
        card.Children.Add(_text);
        card.Children.Add(_error);

        Styled("PrimaryButton", _send);
        var cancel = new Button { Content = "Abbrechen", IsCancel = true, MinWidth = 90 };
        _send.Click += async (_, _) => await SendAsync();
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, -6) };
        buttons.Children.Add(_send);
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
            Text = RpsTexts.Name, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0xA9, 0xC4)),
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });

        var root = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        root.Children.Add(head);
        root.Children.Add(Styled("Card", new ContentControl { Content = card }));
        Content = root;

        Preset(opponent);
        Validate();
    }

    /// <summary>Gegner vorauswählen (auch bei schon offenem Fenster); null = nichts ändern.</summary>
    public void Preset(string? opponent)
    {
        if (opponent is not null && _opponents.TryGetValue(opponent, out var radio)) radio.IsChecked = true;
        Validate();
    }

    /// <summary>Gewählter Gegner (Tests).</summary>
    internal string? SelectedOpponent => _opponents.FirstOrDefault(o => o.Value.IsChecked == true).Key;

    /// <summary>Gewählte Hand (Tests).</summary>
    internal RpsHand? SelectedHand => _hands.Where(h => h.Value.IsChecked == true).Select(h => (RpsHand?)h.Key).FirstOrDefault();

    /// <summary>Hand wählen wie per Klick (Tests).</summary>
    internal void Choose(RpsHand hand) => _hands[hand].IsChecked = true;

    internal TextBox Text => _text;

    private void Validate() => _send.IsEnabled = SelectedOpponent is not null && SelectedHand is not null;

    private T Styled<T>(string key, T element) where T : FrameworkElement
    {
        element.Style = (Style)Resources[key];
        return element;
    }

    private TextBlock Heading(string text) => Styled("Heading", new TextBlock { Text = text });

    internal async Task SendAsync()
    {
        if (SelectedOpponent is not { } opponent || SelectedHand is not { } hand) return;
        _send.IsEnabled = false;
        ShowError("");
        try
        {
            await _games.ChallengeAsync(opponent, hand, _text.Text);
            Close();
        }
        catch (Exception ex)
        {
            ShowError(RequestTexts.Error(ex));
            Validate();
        }
    }

    private void ShowError(string text)
    {
        _error.Text = text;
        _error.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>Öffnet den Herausforderungs-Dialog; höchstens einer, ist er offen, wird nur der Gegner übernommen. UI-Thread.</summary>
public sealed class RpsComposer(IBuddyConnection connection, BuddyDirectory directory, RpsGames games)
{
    private RpsChallengeWindow? _window;

    /// <param name="opponent">Vorausgewählter Gegner; null = keiner.</param>
    public void Challenge(string? opponent)
    {
        if (_window is { } open)
        {
            open.Preset(opponent);
            open.Activate();
            return;
        }
        _window = new RpsChallengeWindow(games, Opponents(opponent), opponent);
        _window.Closed += (_, _) => _window = null;
        _window.Show();
        _window.Activate();
    }

    /// <summary>Alle anderen, die online sind, plus den Vorausgewählten (Revanche, auch wenn er gerade beschäftigt ist).</summary>
    internal IReadOnlyList<BuddyInfo> Opponents(string? opponent) =>
        directory.Buddies
            .Where(b => !string.Equals(b.UserId, connection.Me.UserId, StringComparison.OrdinalIgnoreCase))
            .Where(b => b.Online || string.Equals(b.UserId, opponent, StringComparison.OrdinalIgnoreCase))
            .OrderBy(b => b.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
