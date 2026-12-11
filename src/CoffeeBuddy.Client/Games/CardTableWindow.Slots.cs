using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// „Bohnenrausch“ im Tischfenster: ein Automat mit Leuchtschrift, fünf Walzen, die nacheinander stehen bleiben,
/// Gewinnlinien zum Nachzählen, Freispiele mit Spezialsymbol (laufen von selbst) und rechts das Risiko mit der
/// blinkenden Karte. Leertaste dreht. Was der Server schon weiß, zeigt der Automat erst, wenn die Walzen stehen.
/// </summary>
public sealed partial class CardTableWindow
{
    private const double Cell = 96, ReelGap = 6, MarkWidth = 26, SlotSideWidth = 196;
    private static readonly double ReelsWidth = SlotRules.Reels * Cell + (SlotRules.Reels - 1) * ReelGap;
    private static readonly double ReelsHeight = SlotRules.Rows * Cell;
    /// <summary>Innenbreite des Automaten: Liniennummern, Rahmen, Walzen.</summary>
    private static readonly double MachineWidth = MarkWidth * 2 + ReelsWidth + 10;
    private static readonly uint[] LineColors = [0xE0533D, 0x3D8BE0, 0x4CAF50, 0xF2C14E, 0xB65FCF, 0xF08C2E, 0x2EC4B6, 0xE85D9A, 0x8BC34A, 0xC9A27A];
    private static readonly Brush Plum = Frozen(0x3A, 0x22, 0x30);
    private static readonly Brush Gold = Frozen(0xE8, 0xB8, 0x4A);
    private static readonly Brush Lcd = Frozen(0x1C, 0x17, 0x20);
    private static Dictionary<SlotSymbol, BitmapSource>? _symbolArt;

    private bool _slotBuilt, _slotSpinning;
    private int _shownSpins;
    /// <summary>Was der Automat gerade zeigt (beim Drehen noch der alte Stand).</summary>
    private SlotView? _shown;
    private int _spinBalance;
    private readonly Random _reelRandom = new();
    private readonly Grid _slot = new() { Margin = new Thickness(0, 2, 0, 6), Visibility = Visibility.Collapsed };
    private readonly StackPanel[] _strips = new StackPanel[SlotRules.Reels];
    private readonly TranslateTransform[] _stripMoves = new TranslateTransform[SlotRules.Reels];
    private readonly Canvas _winLayer = new() { Width = ReelsWidth, Height = ReelsHeight, IsHitTestVisible = false };
    private readonly Canvas _expandLayer = new() { Width = ReelsWidth, Height = ReelsHeight, IsHitTestVisible = false };
    private readonly Grid _intro = new() { Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Color.FromArgb(0xD8, 0x1C, 0x10, 0x18)) };
    private readonly Image _introSymbol = new() { Width = 128, Height = 128 };
    private readonly TextBlock _introHead = new() { FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _introSub = new() { FontSize = 15, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0) };
    private int _introTicks = -1;
    private readonly Canvas _leftMarks = new() { Width = MarkWidth, Height = ReelsHeight };
    private readonly Canvas _rightMarks = new() { Width = MarkWidth, Height = ReelsHeight };
    private readonly Dictionary<(int Line, bool Left), Border> _badges = [];
    private readonly Border _freeBanner = new() { Visibility = Visibility.Collapsed, Background = Frozen(0x5A, 0x2E, 0x6E), BorderBrush = Gold, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock _freeText = new() { Foreground = Cream, FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly Image _freeSymbol = new() { Width = 32, Height = 32, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _freeSpecial = new() { Foreground = Gold, FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _balanceText = LcdText();
    private readonly TextBlock _betText = LcdText();
    private readonly TextBlock _betLabel = new() { FontSize = 10, Foreground = Frozen(0xD9, 0xC6, 0xD2), Margin = new Thickness(2, 0, 0, 2) };
    private readonly TextBlock _winAmount = LcdText();
    private readonly Button _betDown = new() { Content = "−", MinWidth = 34, ToolTip = "Weniger Einsatz" };
    private readonly Button _betUp = new() { Content = "+", MinWidth = 34, ToolTip = "Mehr Einsatz" };
    private readonly Button _spinBtn = new() { Content = "DREHEN ▶", MinWidth = 140, FontSize = 16, Padding = new Thickness(10, 8, 10, 8), ToolTip = "Leertaste", HorizontalAlignment = HorizontalAlignment.Right };
    private readonly Button _collectBtn = new() { Content = "Einsammeln", HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _redBtn = new() { Content = "♥ Rot", MinWidth = 84, Foreground = Cream, Background = Frozen(0xC8, 0x3A, 0x3A), Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _blackBtn = new() { Content = "♠ Schwarz", MinWidth = 84, Foreground = Cream, Background = Frozen(0x2E, 0x2A, 0x30) };
    private readonly Border _gambleCard = new() { Width = 84, Height = 118, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(3), BorderBrush = Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 6) };
    private readonly TextBlock _gambleFace = new() { FontSize = 44, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _gambleHistory = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 22 };
    private readonly TextBlock _gambleInfo = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 6) };
    private readonly StackPanel _slotPlayers = new();
    private readonly TextBlock _winList = new() { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Muted, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 6, 0, 0), MinHeight = 15 };
    private readonly List<Ellipse> _bulbs = [];
    private readonly DispatcherTimer _slotTimer = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _autoSpin = new();
    private int _slotTicks;
    private DateTime _revealUntil;

    private static Dictionary<SlotSymbol, BitmapSource> SymbolArt =>
        _symbolArt ??= Enum.GetValues<SlotSymbol>().ToDictionary(s => s, s => ToBitmap(SlotArt.Symbol(s)));

    private static TextBlock LcdText() => new()
    {
        FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Frozen(0xF2, 0xC1, 0x4E), HorizontalAlignment = HorizontalAlignment.Right,
    };

    private static Image SymbolImage(SlotSymbol symbol, double size)
    {
        var img = new Image { Source = SymbolArt[symbol], Width = size, Height = size, ToolTip = SlotRules.Name(symbol) };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
        return img;
    }

    private void BuildSlots(Panel card)
    {
        _slotBuilt = true;
        // Automat (Innenbreite + Rahmen/Abstand 28) + Seite + Karte (36) + Rand (36) + Fensterrahmen (16) + Luft
        Width = MachineWidth + 28 + 14 + SlotSideWidth + 36 + 36 + 16 + 20;

        // --- Leuchtschrift mit Lämpchen ---
        var bulbsTop = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var bulbsBottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        for (var i = 0; i < 44; i++)
        {
            var bulb = new Ellipse { Width = 7, Height = 7, Margin = new Thickness(3, 0, 3, 0), Fill = Gold };
            _bulbs.Add(bulb);
            (i < 22 ? bulbsTop : bulbsBottom).Children.Add(bulb);
        }
        var title = new TextBlock
        {
            Text = "☕ BOHNENRAUSCH ☕", FontSize = 28, FontWeight = FontWeights.Bold, Foreground = Gold, HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 2, 0, 2),
            Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0x8A, 0x2E), BlurRadius = 14, ShadowDepth = 0, Opacity = 0.9 },
        };
        var marquee = new StackPanel();
        marquee.Children.Add(bulbsTop);
        marquee.Children.Add(title);
        marquee.Children.Add(bulbsBottom);

        // --- Walzen ---
        var reels = new Canvas { Width = ReelsWidth, Height = ReelsHeight, ClipToBounds = true, Background = Frozen(0x24, 0x18, 0x20) };
        for (var r = 0; r < SlotRules.Reels; r++)
        {
            _stripMoves[r] = new TranslateTransform();
            _strips[r] = new StackPanel { Width = Cell, RenderTransform = _stripMoves[r] };
            var reel = new Canvas { Width = Cell, Height = ReelsHeight, ClipToBounds = true, Background = Paper };
            reel.Children.Add(_strips[r]);
            // Wölbung: oben und unten etwas dunkler
            var shade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 0x3A, 0x22, 0x30), 0));
            shade.GradientStops.Add(new GradientStop(Colors.Transparent, 0.18));
            shade.GradientStops.Add(new GradientStop(Colors.Transparent, 0.82));
            shade.GradientStops.Add(new GradientStop(Color.FromArgb(0x70, 0x3A, 0x22, 0x30), 1));
            reel.Children.Add(new Rectangle { Width = Cell, Height = ReelsHeight, Fill = shade, IsHitTestVisible = false });
            Canvas.SetLeft(reel, r * (Cell + ReelGap));
            reels.Children.Add(reel);
        }
        reels.Children.Add(_expandLayer);
        reels.Children.Add(_winLayer);
        var introBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(_introSymbol, BitmapScalingMode.NearestNeighbor);
        introBox.Children.Add(_introHead);
        introBox.Children.Add(new Border { Child = _introSymbol, BorderBrush = Gold, BorderThickness = new Thickness(3), Background = Paper, CornerRadius = new CornerRadius(6), Padding = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) });
        introBox.Children.Add(_introSub);
        _intro.Children.Add(introBox);
        var reelWindow = new Grid { Width = ReelsWidth, Height = ReelsHeight };
        reelWindow.Children.Add(reels);
        reelWindow.Children.Add(_intro);
        BuildLineMarks();

        var reelRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        reelRow.Children.Add(_leftMarks);
        reelRow.Children.Add(new Border { BorderBrush = Ink, BorderThickness = new Thickness(3), Child = reelWindow, Margin = new Thickness(2, 0, 2, 0) });
        reelRow.Children.Add(_rightMarks);

        // --- Anzeigen und Knöpfe ---
        _betDown.Click += (_, _) => ChangeBet(-1);
        _betUp.Click += (_, _) => ChangeBet(+1);
        _spinBtn.Style = (Style)Resources["PrimaryButton"];
        _spinBtn.Click += (_, _) => SpinSlots();
        // Einsatz: −  [LCD]  +
        var bet = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        bet.Children.Add(_betLabel);
        var betRow = new StackPanel { Orientation = Orientation.Horizontal };
        betRow.Children.Add(_betDown);
        betRow.Children.Add(new Border { Background = Lcd, BorderBrush = Ink, BorderThickness = new Thickness(2), Padding = new Thickness(8, 3, 8, 3), MinWidth = 64, Margin = new Thickness(4, 0, 4, 0), Child = _betText });
        betRow.Children.Add(_betUp);
        bet.Children.Add(betRow);
        var controls = new Grid { Margin = new Thickness(0, 8, 0, 0) };
        foreach (var w in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            controls.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
        controls.Children.Add(Display("GUTHABEN", _balanceText, 92));
        Grid.SetColumn(bet, 1);
        controls.Children.Add(bet);
        var winBox = Display("GEWINN", _winAmount, 84);
        Grid.SetColumn(winBox, 2);
        controls.Children.Add(winBox);
        Grid.SetColumn(_spinBtn, 3);
        _spinBtn.VerticalAlignment = VerticalAlignment.Bottom;
        controls.Children.Add(_spinBtn);

        _freeBanner.Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _freeText, _freeSymbol, _freeSpecial } };
        RenderOptions.SetBitmapScalingMode(_freeSymbol, BitmapScalingMode.NearestNeighbor);

        var machineInner = new StackPanel { Width = MachineWidth };
        machineInner.Children.Add(marquee);
        machineInner.Children.Add(new Border { Height = 8 });
        machineInner.Children.Add(_freeBanner);
        machineInner.Children.Add(reelRow);
        machineInner.Children.Add(controls);
        machineInner.Children.Add(_winList);
        var plumBack = new LinearGradientBrush(Color.FromRgb(0x4E, 0x2C, 0x40), Color.FromRgb(0x2B, 0x1A, 0x24), 90);
        plumBack.Freeze();
        var machine = new Border
        {
            Background = plumBack, BorderBrush = Gold, BorderThickness = new Thickness(4), CornerRadius = new CornerRadius(12),
            Padding = new Thickness(10, 6, 10, 10), Child = machineInner, VerticalAlignment = VerticalAlignment.Top,
        };
        // Die Beschriftungen im Automaten hell
        _winList.Foreground = Frozen(0xD9, 0xC6, 0xD2);

        // --- Seite: Risiko und wer noch spielt ---
        _gambleCard.Child = _gambleFace;
        _redBtn.Click += (_, _) => GambleSlots(red: true);
        _blackBtn.Click += (_, _) => GambleSlots(red: false);
        _collectBtn.Style = (Style)Resources["PrimaryButton"];
        _collectBtn.Click += (_, _) => Run(() => _tables.CollectAsync(_id));
        var side = new StackPanel { Width = SlotSideWidth, Margin = new Thickness(14, 0, 0, 0) };
        side.Children.Add(new TextBlock { Text = "RISIKO", Style = (Style)Resources["Heading"] });
        side.Children.Add(_gambleInfo);
        side.Children.Add(_gambleCard);
        side.Children.Add(_gambleHistory);
        side.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 6, 0, 0), Children = { _redBtn, _blackBtn } });
        side.Children.Add(_collectBtn);
        side.Children.Add(_slotPlayers);
        side.Children.Add(Paytable());

        var layout = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        layout.Children.Add(machine);
        layout.Children.Add(side);
        _slot.Children.Add(layout);
        card.Children.Add(_slot);

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Space || _view.Game != CardGame.Slots || _view.Phase != TablePhase.Playing) return;
            e.Handled = true;
            SpinSlots();
        };
        _slotTimer.Tick += (_, _) => SlotTick();
        _slotTimer.Start();
        _autoSpin.Tick += (_, _) =>
        {
            _autoSpin.Stop();
            SpinSlots();
        };
        Closed += (_, _) =>
        {
            _slotTimer.Stop();
            _autoSpin.Stop();
        };
    }

    private static FrameworkElement Display(string label, UIElement content, double width)
    {
        var box = new StackPanel { Margin = new Thickness(0, 0, 8, 0) };
        box.Children.Add(new TextBlock { Text = label, FontSize = 10, Foreground = Frozen(0xD9, 0xC6, 0xD2), Margin = new Thickness(2, 0, 0, 2) });
        box.Children.Add(new Border { Background = Lcd, BorderBrush = Ink, BorderThickness = new Thickness(2), Padding = new Thickness(8, 3, 8, 3), MinWidth = width, Child = content });
        return box;
    }

    /// <summary>Nummern der Linien links und rechts der Walzen, auf der Höhe, wo die Linie beginnt bzw. endet.</summary>
    private void BuildLineMarks()
    {
        foreach (var left in new[] { true, false })
        {
            var canvas = left ? _leftMarks : _rightMarks;
            var reel = left ? 0 : SlotRules.Reels - 1;
            for (var row = 0; row < SlotRules.Rows; row++)
            {
                var lines = Enumerable.Range(0, SlotRules.Lines.Count).Where(l => SlotRules.Lines[l][reel] == row).ToList();
                for (var k = 0; k < lines.Count; k++)
                {
                    var line = lines[k];
                    var badge = new Border
                    {
                        Width = 22, Height = 20, CornerRadius = new CornerRadius(3), Background = Rgb(LineColors[line]),
                        BorderBrush = Ink, BorderThickness = new Thickness(1.5), ToolTip = $"Linie {line + 1}",
                        Child = new TextBlock { Text = (line + 1).ToString(), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                    };
                    Canvas.SetLeft(badge, 2);
                    Canvas.SetTop(badge, row * Cell + Cell / 2 - 10 + (k - (lines.Count - 1) / 2.0) * 22);
                    canvas.Children.Add(badge);
                    _badges[(line, left)] = badge;
                }
            }
        }
    }

    private Expander Paytable()
    {
        var list = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        foreach (var symbol in Enum.GetValues<SlotSymbol>().Reverse())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(SymbolImage(symbol, 32));
            var text = symbol == SlotSymbol.GoldenBean
                ? $"Joker und Scatter\n3/4/5 überall: {SlotRules.ScatterPays[2]}/{SlotRules.ScatterPays[3]}/{SlotRules.ScatterPays[4]}× Gesamteinsatz\nab 3: {SlotRules.FreeSpins} Freispiele"
                : $"{SlotRules.Name(symbol)}\n" + string.Join("  ", Enumerable.Range(0, SlotRules.Reels).Reverse()
                    .Where(i => SlotRules.Pays[symbol][i] > 0).Select(i => $"{i + 1}×{SlotRules.Pays[symbol][i]}"));
            row.Children.Add(new TextBlock { Text = text, FontSize = 10, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 150 });
            list.Children.Add(row);
        }
        list.Children.Add(new TextBlock
        {
            Text = "Gewinne je Linieneinsatz, von links. In den Freispielen breitet sich das Spezialsymbol über ganze Walzen aus und zahlt auf allen Linien.",
            FontSize = 10, Foreground = Muted, TextWrapping = TextWrapping.Wrap,
        });
        return new Expander
        {
            Header = "Gewinntabelle", Margin = new Thickness(0, 10, 0, 0), Foreground = Ink,
            Content = new ScrollViewer { MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
        };
    }

    // ---------- Darstellung ----------

    private void RenderSlots(CardTableView v)
    {
        if (!_slotBuilt) return;
        var playing = v.Phase != TablePhase.Lobby && v.Slots is not null;
        Show(_slot, playing);
        if (v.Slots is not { } s || !playing) return;
        Show(_seats, v.Phase == TablePhase.Finished);

        if (_shown is null)
        {
            _shown = s;
            _shownSpins = s.Spins;
            for (var r = 0; r < SlotRules.Reels; r++) SetReel(r, s.Grid);
            if (s.Spins > 0) ShowWins(s);
        }
        else if (!_slotSpinning && s.Spins != _shownSpins) StartReels(s);
        else if (!_slotSpinning)
        {
            var before = _shown;
            _shown = s;
            if (s.GambleCards.Count > before.GambleCards.Count)
            {
                _revealUntil = DateTime.UtcNow.AddMilliseconds(900);
                _sound?.Play(s.GambleWon == true ? Jingle.Ping : Jingle.Sad);
                if (s.GambleWon == false) ClearWins();
            }
        }
        RenderSlotPanel(v);
    }

    private void RenderSlotPanel(CardTableView v)
    {
        if (_shown is not { } s) return;
        var live = v.Phase == TablePhase.Playing && !_closed;
        var free = s.FreeSpinsLeft > 0;
        var idle = live && !_slotSpinning && _introTicks < 0 && !_busy;

        _balanceText.Text = (_slotSpinning ? _spinBalance : s.Balance).ToString("N0");
        _betText.Text = free ? "FREI" : SlotRules.TotalBet(s.Bet).ToString();
        _betText.HorizontalAlignment = HorizontalAlignment.Center;
        _betLabel.Text = free ? "EINSATZ · FREISPIEL" : $"EINSATZ · {s.Bet}/LINIE";
        _winAmount.Text = _slotSpinning ? "…" : (s.Pending > 0 ? s.Pending : s.Win).ToString("N0");
        _spinBtn.Content = free ? $"FREISPIEL ▶" : "DREHEN ▶";
        _spinBtn.IsEnabled = idle;
        _betDown.IsEnabled = idle && !free && s.Bet > SlotRules.Bets[0];
        _betUp.IsEnabled = idle && !free && s.Bet < SlotRules.Bets[^1];

        // Freispiele
        Show(_freeBanner, s.FreeSpinsTotal > 0 && s.Special is not null);
        if (s.Special is { } special)
        {
            var done = s.FreeSpinsTotal - s.FreeSpinsLeft;
            _freeText.Text = s.FreeSpinsLeft > 0 || _slotSpinning
                ? $"✨ FREISPIEL {Math.Max(done, 0)}/{s.FreeSpinsTotal} · {s.FreeWin:N0} Bohnen"
                : $"✨ FREISPIELE VORBEI · {s.FreeWin:N0} Bohnen";
            _freeSymbol.Source = SymbolArt[special];
            _freeSpecial.Text = SlotRules.Name(special);
        }

        // Risiko
        var canGamble = idle && s.Pending > 0 && s.GambleSteps > 0;
        _redBtn.IsEnabled = _blackBtn.IsEnabled = canGamble;
        _collectBtn.IsEnabled = idle && s.Pending > 0;
        _gambleInfo.Text = _slotSpinning ? "Die Walzen drehen sich …"
            : s.Pending > 0 ? $"Rot oder schwarz? Richtig: {s.Pending * 2:N0} Bohnen, falsch: nichts. Noch {s.GambleSteps}× möglich."
            : s.GambleWon == false ? "Daneben – der Gewinn ist weg."
            : s.GambleCards.Count > 0 && s.GambleWon == true ? $"Eingesammelt: {s.Balance:N0} Bohnen Guthaben."
            : "Gewinne aus dem Grundspiel kannst du hier verdoppeln – oder alles verlieren.";
        _gambleHistory.Children.Clear();
        foreach (var red in s.GambleCards)
            _gambleHistory.Children.Add(new Border
            {
                Width = 16, Height = 20, Margin = new Thickness(2, 0, 2, 0), CornerRadius = new CornerRadius(2), Background = Paper, BorderBrush = Ink, BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = red ? "♥" : "♠", FontSize = 11, Foreground = red ? Accent : Ink, HorizontalAlignment = HorizontalAlignment.Center },
            });
        UpdateGambleCard();

        // Wer noch am Tisch spielt
        _slotPlayers.Children.Clear();
        if (v.Slots is { Players.Count: > 1 } live2)
        {
            _slotPlayers.Children.Add(new TextBlock { Text = "AM TISCH", Style = (Style)Resources["Heading"], Margin = new Thickness(0, 12, 0, 4) });
            foreach (var p in live2.Players.OrderByDescending(p => p.Balance))
            {
                var me = CardTexts.IsMe(p.UserId, _me);
                _slotPlayers.Children.Add(new TextBlock
                {
                    Text = $"{(me ? "Du" : CardTexts.NameOf(v, p.UserId))}: {(me ? s.Balance + s.Pending : p.Balance):N0}" + (p.FreeSpinsLeft > 0 ? " ✨" : ""),
                    FontWeight = me ? FontWeights.Bold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
                    ToolTip = p.FreeSpinsLeft > 0 ? "spielt gerade Freispiele" : null,
                });
            }
        }

        _winList.Text = _slotSpinning ? "" : string.Join(" · ", CardTexts.SlotWins(s));
    }

    /// <summary>Statuszeile, solange die Walzen laufen (sonst stünde der Gewinn schon da).</summary>
    private string SlotClock(string text) =>
        _slotSpinning ? "Die Walzen drehen sich …" : _introTicks >= 0 ? "✨ Freispiele!" : text;

    private void SetReel(int reel, IReadOnlyList<SlotSymbol> grid)
    {
        var strip = _strips[reel];
        _stripMoves[reel].BeginAnimation(TranslateTransform.YProperty, null);
        _stripMoves[reel].Y = 0;
        strip.Children.Clear();
        for (var row = 0; row < SlotRules.Rows; row++) strip.Children.Add(ReelCell(SlotRules.At(grid, reel, row)));
    }

    private static Border ReelCell(SlotSymbol symbol) => new()
    {
        Width = Cell, Height = Cell, Padding = new Thickness(0), Background = Paper,
        BorderBrush = Frozen(0xE6, 0xD8, 0xC0), BorderThickness = new Thickness(0, 0, 0, 1),
        Child = SymbolImage(symbol, Cell),
    };

    private void StartReels(SlotView s)
    {
        var old = _shown!;
        _slotSpinning = true;
        _shownSpins = s.Spins;
        _autoSpin.Stop();
        ClearWins();
        var credited = old.FreeSpinsLeft > 0 || s.Triggered;
        _spinBalance = s.Balance - (credited ? s.Win : 0);
        for (var r = 0; r < SlotRules.Reels; r++)
        {
            var strip = _strips[r];
            strip.Children.Clear();
            var band = SlotRules.Strips[r];
            var start = _reelRandom.Next(band.Length);
            var filler = 9 + 4 * r;
            for (var row = 0; row < SlotRules.Rows; row++) strip.Children.Add(ReelCell(SlotRules.At(s.Grid, r, row)));
            for (var k = 0; k < filler; k++) strip.Children.Add(ReelCell(band[(start + k) % band.Length]));
            for (var row = 0; row < SlotRules.Rows; row++) strip.Children.Add(ReelCell(SlotRules.At(old.Grid, r, row)));
            var anim = new DoubleAnimation(-(filler + SlotRules.Rows) * Cell, 0, TimeSpan.FromMilliseconds(480 + 210 * r))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 },
            };
            if (r == SlotRules.Reels - 1) anim.Completed += (_, _) => ReelsStopped();
            _stripMoves[r].BeginAnimation(TranslateTransform.YProperty, anim);
        }
    }

    private void ReelsStopped()
    {
        _slotSpinning = false;
        var s = _view.Slots is { } latest && latest.Spins == _shownSpins ? latest : _shown!;
        _shown = s;
        for (var r = 0; r < SlotRules.Reels; r++) SetReel(r, s.Grid);
        if (_closed) return;
        ShowWins(s);
        var bet = SlotRules.TotalBet(s.Bet);
        if (s.Triggered) _sound?.Play(Jingle.Happy);
        else if (s.Win >= 10 * bet) _sound?.Play(Jingle.Happy);
        else if (s.Win >= 2 * bet) _sound?.Play(Jingle.Ping);
        if (s.Triggered && s.Special is not null) StartIntro(s);
        else ScheduleAutoSpin(s);
        Render(_view);
        if (_view.Slots is { } newer && newer.Spins != _shownSpins) StartReels(newer);
    }

    private void ScheduleAutoSpin(SlotView s)
    {
        if (s.FreeSpinsLeft <= 0 || _closed || _view.Phase != TablePhase.Playing) return;
        _autoSpin.Interval = TimeSpan.FromMilliseconds(s.Win > 0 ? 1900 : 900) + (s.Expanded.Count > 0 ? TimeSpan.FromMilliseconds(900) : TimeSpan.Zero);
        _autoSpin.Start();
    }

    private void StartIntro(SlotView s)
    {
        var more = s.FreeSpinsTotal > SlotRules.FreeSpins;
        _introHead.Text = more ? $"+{SlotRules.FreeSpins} FREISPIELE!" : $"{SlotRules.FreeSpins} FREISPIELE!";
        _introSub.Text = "";
        _introTicks = more ? 16 : 0;   // beim Nachschlag steht das Symbol schon fest
        _intro.Visibility = Visibility.Visible;
        _introSymbol.Source = SymbolArt[s.Special!.Value];
    }

    private void SlotTick()
    {
        _slotTicks++;
        // Lämpchen: Lauflicht, schneller, wenn's was zu feiern gibt
        var party = _slotSpinning || _introTicks >= 0 || _shown is { Win: > 0 };
        var step = party ? _slotTicks : _slotTicks / 3;
        for (var i = 0; i < _bulbs.Count; i++)
            _bulbs[i].Opacity = (i + step) % 3 == 0 ? 1 : 0.35;

        if (_introTicks >= 0 && _shown?.Special is { } special)
        {
            _introTicks++;
            if (_introTicks < 16)
                _introSymbol.Source = SymbolArt[(SlotSymbol)(_introTicks % (int)SlotSymbol.GoldenBean)];
            else
            {
                _introSymbol.Source = SymbolArt[special];
                _introSub.Text = $"Spezialsymbol: {SlotRules.Name(special)}";
            }
            if (_introTicks >= 34)
            {
                _introTicks = -1;
                _intro.Visibility = Visibility.Collapsed;
                Render(_view);
                ScheduleAutoSpin(_shown);
            }
        }
        UpdateGambleCard();
    }

    /// <summary>Risiko-Karte: blinkt rot/schwarz, solange gewählt werden kann; nach dem Tipp kurz die echte Karte.</summary>
    private void UpdateGambleCard()
    {
        if (_shown is not { } s) return;
        var reveal = DateTime.UtcNow < _revealUntil && s.GambleCards.Count > 0;
        if (reveal || s.Pending == 0 && s.GambleCards.Count > 0 && !_slotSpinning)
        {
            var red = s.GambleCards[^1];
            _gambleCard.Background = Paper;
            _gambleFace.Text = red ? "♥" : "♠";
            _gambleFace.Foreground = red ? Accent : Ink;
            _gambleCard.Opacity = 1;
        }
        else if (s.Pending > 0 && !_slotSpinning)
        {
            var red = _slotTicks / 3 % 2 == 0;
            _gambleCard.Background = red ? Frozen(0xC8, 0x3A, 0x3A) : Frozen(0x2E, 0x2A, 0x30);
            _gambleFace.Text = "?";
            _gambleFace.Foreground = Cream;
            _gambleCard.Opacity = 1;
        }
        else
        {
            _gambleCard.Background = Plum;
            _gambleFace.Text = "☕";
            _gambleFace.Foreground = Gold;
            _gambleCard.Opacity = 0.55;
        }
    }

    private void ShowWins(SlotView s)
    {
        ClearWins();
        double X(int reel) => reel * (Cell + ReelGap) + Cell / 2;
        double Y(int row) => row * Cell + Cell / 2;
        var cells = new HashSet<(int Reel, int Row)>();
        foreach (var win in s.Lines)
        {
            var rows = SlotRules.Lines[win.Line];
            var points = new PointCollection { new(-ReelGap, Y(rows[0])) };
            for (var r = 0; r < SlotRules.Reels; r++) points.Add(new Point(X(r), Y(rows[r])));
            points.Add(new Point(ReelsWidth + ReelGap, Y(rows[^1])));
            _winLayer.Children.Add(new Polyline { Points = points, Stroke = Ink, StrokeThickness = 8, StrokeLineJoin = PenLineJoin.Round, Opacity = 0.7 });
            _winLayer.Children.Add(new Polyline { Points = points, Stroke = Rgb(LineColors[win.Line]), StrokeThickness = 4, StrokeLineJoin = PenLineJoin.Round });
            for (var r = 0; r < win.Count; r++) cells.Add((r, rows[r]));
            foreach (var left in new[] { true, false })
            {
                var badge = _badges[(win.Line, left)];
                badge.BorderBrush = Brushes.White;
                badge.BorderThickness = new Thickness(2.5);
            }
        }
        if (s.ScatterWin > 0)
            for (var r = 0; r < SlotRules.Reels; r++)
                for (var row = 0; row < SlotRules.Rows; row++)
                    if (SlotRules.At(s.Grid, r, row) == SlotSymbol.GoldenBean) cells.Add((r, row));
        foreach (var (reel, row) in cells)
        {
            var frame = new Rectangle { Width = Cell - 4, Height = Cell - 4, Stroke = Gold, StrokeThickness = 4, RadiusX = 6, RadiusY = 6 };
            Canvas.SetLeft(frame, reel * (Cell + ReelGap) + 2);
            Canvas.SetTop(frame, row * Cell + 2);
            _winLayer.Children.Add(frame);
        }
        if (_winLayer.Children.Count > 0)
            _winLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(450)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });

        // Spezialsymbol breitet sich über ganze Walzen aus
        if (s.Expanded.Count > 0 && s.Special is { } special)
            foreach (var reel in s.Expanded)
            {
                var column = new StackPanel();
                for (var row = 0; row < SlotRules.Rows; row++) column.Children.Add(SymbolImage(special, Cell));
                var scale = new ScaleTransform(1, 0, Cell / 2, ReelsHeight / 2);
                var cover = new Border
                {
                    Width = Cell, Height = ReelsHeight, Background = Frozen(0xFF, 0xE9, 0xA8), BorderBrush = Gold, BorderThickness = new Thickness(3),
                    Child = column, RenderTransform = scale,
                };
                Canvas.SetLeft(cover, reel * (Cell + ReelGap));
                _expandLayer.Children.Add(cover);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(380))
                {
                    BeginTime = TimeSpan.FromMilliseconds(650), EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 },
                });
            }
    }

    private void ClearWins()
    {
        _winLayer.BeginAnimation(OpacityProperty, null);
        _winLayer.Opacity = 1;
        _winLayer.Children.Clear();
        _expandLayer.Children.Clear();
        foreach (var badge in _badges.Values)
        {
            badge.BorderBrush = Ink;
            badge.BorderThickness = new Thickness(1.5);
        }
    }

    // ---------- Aktionen ----------

    private void SpinSlots()
    {
        if (_slotSpinning || _introTicks >= 0 || _closed || _busy || _view.Phase != TablePhase.Playing || _shown is null) return;
        _autoSpin.Stop();
        Run(() => _tables.SpinAsync(_id));
    }

    private void ChangeBet(int direction)
    {
        if (_shown is not { } s) return;
        var index = SlotRules.Bets.ToList().IndexOf(s.Bet) + direction;
        if (index < 0 || index >= SlotRules.Bets.Count) return;
        var bet = SlotRules.Bets[index];
        Run(() => _tables.SetSlotBetAsync(_id, bet));
    }

    private void GambleSlots(bool red)
    {
        if (_slotSpinning || _shown is not { Pending: > 0 }) return;
        Run(() => _tables.GambleAsync(_id, red));
    }
}
