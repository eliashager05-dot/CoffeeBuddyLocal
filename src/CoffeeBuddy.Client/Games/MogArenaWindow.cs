using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Die Mogg-Arena: beide Avatare stehen sich gegenüber und fahren sich mit dem Finger über die Jawline (Animation „mog“),
/// dann wird Kategorie für Kategorie „vermessen“ und zum Schluss das Urteil verkündet – der Sieger moggt weiter,
/// der Verlierer lässt den Kopf hängen. Pixel-Optik wie die anderen Dialoge (<c>Theme/PixelTheme.xaml</c>).
/// </summary>
public sealed class MogArenaWindow : Window
{
    private const double ContentWidth = 420;
    private static readonly TimeSpan FirstReveal = TimeSpan.FromSeconds(1.2), Step = TimeSpan.FromSeconds(0.7);

    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A));
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x3A, 0x2A, 0x2E));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x8A, 0x7A, 0x80));

    private readonly MogResult _result;
    private readonly string _me;
    private readonly SoundService? _sound;
    private readonly AvatarView _left, _right;
    private readonly TextBlock _status;
    private readonly TextBlock _verdict;
    private readonly Queue<Action> _steps = new();
    private readonly DispatcherTimer _timer = new() { Interval = Step };

    /// <param name="rematch">„Revanche“; null = kein Button.</param>
    public MogArenaWindow(MogResult result, string me, Action? rematch, SoundService? sound = null)
    {
        _result = result;
        _me = me;
        _sound = sound;
        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Theme));

        Title = $"Coffee Buddy – {MogTexts.Name}";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        ShowActivated = false;   // nicht mitten ins Tippen hinein den Fokus nehmen
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x24, 0x33));
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;
        Foreground = Ink;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var (challenger, opponent) = (result.ChallengerScore ?? new(0, 0, 0, 0), result.OpponentScore ?? new(0, 0, 0, 0));
        var card = new StackPanel { Width = ContentWidth };

        // Herausforderer links (gespiegelt, schaut nach rechts), Herausgeforderter rechts – sie schauen sich an.
        // Die AvatarView zeigt schon von sich aus 2 Bildschirmpixel je Rig-Pixel (DPI-scharf, ~160 DIP): nicht weiter vergrößern,
        // sonst passt sie nicht mehr in ihre Spalte und wird abgeschnitten.
        var stage = new Grid { Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
        // Spalten nie enger als die Avatare; beide Seiten gleich breit, damit „VS“ in der Mitte steht
        Grid.SetIsSharedSizeScope(stage, true);
        stage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Side" });
        stage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        stage.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, SharedSizeGroup = "Side" });
        _left = Fighter(result.ChallengerAvatar, mirrored: true);
        _right = Fighter(result.OpponentAvatar, mirrored: false);
        stage.Children.Add(Corner(_left, NameOf(result.ChallengerId, result.ChallengerDisplayName), 0));
        var vs = new TextBlock
        {
            Text = "VS", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Accent,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 24),
        };
        Grid.SetColumn(vs, 1);
        stage.Children.Add(vs);
        stage.Children.Add(Corner(_right, NameOf(result.OpponentId, result.OpponentDisplayName), 2));
        card.Children.Add(stage);

        _status = Styled("Hint", new TextBlock { Text = "Jawline wird vermessen …", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });
        card.Children.Add(_status);

        var table = new Grid();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        table.ColumnDefinitions.Add(new ColumnDefinition());
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(70) });
        var row = 0;
        foreach (var category in MogTexts.Categories)
        {
            int a = category.Of(challenger), b = category.Of(opponent);
            var (winnerName, best) = a >= b ? (result.ChallengerDisplayName, a) : (result.OpponentDisplayName, b);
            var line = new StackPanel();
            line.Children.Add(new TextBlock { Text = $"{category.Symbol} {category.Label}", FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center });
            line.Children.Add(new TextBlock
            {
                Text = a == b ? "beide gleich" : $"{winnerName}: {MogTexts.Line(category, best)}",
                FontSize = 11, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var cells = new UIElement[] { Score(a, a > b), line, Score(b, b > a) };
            AddRow(table, row++, cells);
            var label = category.Label;
            _steps.Enqueue(() => { Reveal(cells); _status.Text = $"{label} vermessen."; });
        }
        var total = new UIElement[]
        {
            Score(challenger.Total, challenger.Total > opponent.Total, total: true),
            new TextBlock { Text = "GESAMT", FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Score(opponent.Total, opponent.Total > challenger.Total, total: true),
        };
        AddRow(table, row, total, top: 8);
        _steps.Enqueue(() => { Reveal(total); _status.Text = "Die Jury berät …"; });
        card.Children.Add(table);

        _verdict = new TextBlock
        {
            Text = MogTexts.Verdict(result, me), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Accent,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0),
        };
        Hide(_verdict);
        card.Children.Add(_verdict);
        _steps.Enqueue(Decide);

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, -6) };
        if (rematch is not null)
        {
            var again = Styled("PrimaryButton", new Button { Content = "Revanche", MinWidth = 110 });
            again.Click += (_, _) => { rematch(); Close(); };
            buttons.Children.Add(again);
        }
        var close = new Button { Content = "Schließen", IsCancel = true, MinWidth = 90 };
        close.Click += (_, _) => Close();
        buttons.Children.Add(close);
        card.Children.Add(buttons);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = "☕ COFFEE BUDDY", FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF6, 0xEC, 0xD9)),
        });
        head.Children.Add(new TextBlock
        {
            Text = MogTexts.Name, FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0xA9, 0xC4)),
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var root = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        root.Children.Add(head);
        root.Children.Add(Styled("Card", new ContentControl { Content = card }));
        Content = root;

        _timer.Tick += (_, _) => Next();
        ContentRendered += (_, _) => Begin();
        Closed += (_, _) => _timer.Stop();
    }

    /// <summary>Urteil schon verkündet (Tests).</summary>
    internal bool Decided => _verdict.Visibility == Visibility.Visible;

    /// <summary>Was die Avatare gerade spielen: links, rechts (Tests).</summary>
    internal (string Left, string Right) Animations => (_left.Animation, _right.Animation);

    /// <summary>Alles auf einmal aufdecken (Tests).</summary>
    internal void RevealAll()
    {
        _timer.Stop();
        while (_steps.Count > 0) _steps.Dequeue()();
    }

    private void Begin()
    {
        _sound?.Play(Jingle.Hello);
        _timer.Interval = FirstReveal;
        _timer.Start();
    }

    private void Next()
    {
        _timer.Interval = Step;
        if (_steps.TryDequeue(out var step)) step();
        if (_steps.Count == 0) _timer.Stop();
    }

    private void Decide()
    {
        _status.Text = "Ergebnis:";
        Reveal([_verdict]);
        _left.Loop = _right.Loop = true;
        _left.Animation = MogTexts.ArenaAnimation(_result, _result.ChallengerId);
        _right.Animation = MogTexts.ArenaAnimation(_result, _result.OpponentId);
        var outcome = MogTexts.Outcome(_result, _me);
        if (outcome == 1) _sound?.Play(Jingle.Happy);
        else if (outcome == -1) _sound?.Play(Jingle.Sad);
    }

    private string NameOf(string userId, string name) =>
        string.Equals(userId, _me, StringComparison.OrdinalIgnoreCase) ? $"{name} (du)" : name;

    private static AvatarView Fighter(AvatarRecipe? recipe, bool mirrored) => new()
    {
        Recipe = recipe?.Sanitize() ?? new AvatarRecipe(),
        ItemOverride = "none",   // Hände frei für die Jawline (und keine Werkzeug-Animation)
        Animation = "mog",
        Loop = false,
        Mirrored = mirrored,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    private static StackPanel Corner(AvatarView avatar, string name, int column)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(avatar);
        panel.Children.Add(new TextBlock
        {
            Text = name, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170,
        });
        Grid.SetColumn(panel, column);
        return panel;
    }

    private static TextBlock Score(int tenths, bool better, bool total = false) => new()
    {
        Text = MogTexts.Value(tenths),
        FontSize = total ? 16 : 14,
        FontWeight = better ? FontWeights.Bold : FontWeights.Normal,
        Foreground = better ? Accent : Ink,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
    };

    private static void AddRow(Grid table, int row, UIElement[] cells, double top = 2)
    {
        table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (var c = 0; c < cells.Length; c++)
        {
            if (cells[c] is FrameworkElement e) e.Margin = new Thickness(0, top, 0, 2);
            Grid.SetRow(cells[c], row);
            Grid.SetColumn(cells[c], c);
            table.Children.Add(cells[c]);
            Hide(cells[c]);
        }
    }

    /// <summary>Unsichtbar, aber mit Platz: so springt das Fenster beim Aufdecken nicht.</summary>
    private static void Hide(UIElement e) => e.Visibility = Visibility.Hidden;

    private static void Reveal(IEnumerable<UIElement> cells)
    {
        foreach (var c in cells) c.Visibility = Visibility.Visible;
    }

    private T Styled<T>(string key, T element) where T : FrameworkElement
    {
        element.Style = (Style)Resources[key];
        return element;
    }
}

/// <summary>Öffnet für jedes gespielte Battle eine Arena (UI-Thread); „Revanche“ fordert die andere Person erneut heraus.</summary>
public sealed class MogArenaPresenter(MogBattles battles, UserActions actions, SoundService? sound = null) : IMogArena
{
    public void Show(MogResult result) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        var other = MogTexts.Other(result, battles.Me);
        new MogArenaWindow(result, battles.Me,
            () => _ = actions.RunAsync("Herausforderung nicht verschickt", () => battles.ChallengeAsync(other.UserId)), sound).Show();
    });
}
