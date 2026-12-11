using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Poker im Tischfenster: ein ovaler Filztisch, alle sitzen ringsum (ich unten), in der Mitte Brett und Pot, vor jedem
/// sein Einsatz, der Geber-Knopf wandert mit. Darunter meine Karten mit der aktuellen Hand und die Knöpfe zum Passen,
/// Schieben/Mitgehen und Erhöhen (Schieberegler mit Mindest-, Halber-Pot- und Pot-Knopf).
/// </summary>
public sealed partial class CardTableWindow
{
    private const double PokerWidth = 760, PokerHeight = 446;
    private const double FeltX = 100, FeltY = 92, FeltW = 560, FeltH = 260;
    private static readonly Brush FeltRim = Frozen(0x7A, 0x4B, 0x32);
    private static readonly Brush ChipBrush = Frozen(0xF6, 0xEC, 0xD9);

    private bool _pokerBuilt;
    private readonly Grid _poker = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 4, 0, 6) };
    private readonly Canvas _pokerTable = new() { Width = PokerWidth, Height = PokerHeight };
    private readonly Canvas _pokerBets = new() { Width = PokerWidth, Height = PokerHeight, IsHitTestVisible = false };
    private readonly StackPanel _board = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _potText = new() { FontWeight = FontWeights.Bold, FontSize = 15, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    private readonly TextBlock _stageText = new() { FontSize = 11, Foreground = Frozen(0xCF, 0xE3, 0xC8), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Dictionary<string, PokerSeatBox> _pokerSeats = new(StringComparer.OrdinalIgnoreCase);
    private readonly StackPanel _myCards = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _myHand = new() { FontWeight = FontWeights.Bold, FontSize = 15, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), MinWidth = 220 };
    private readonly Button _pkFold = new() { Content = "Passen", MinWidth = 86, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _pkCall = new() { Content = "Schieben", MinWidth = 120, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _pkRaise = new() { Content = "Erhöhen", MinWidth = 150, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _pkAllIn = new() { Content = "All-in", MinWidth = 90 };
    private readonly Slider _pkSlider = new() { Width = 170, VerticalAlignment = VerticalAlignment.Center, IsSnapToTickEnabled = true, TickFrequency = PokerRules.SmallBlind, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _pkMin = new() { Content = "Min", FontSize = 11, Margin = new Thickness(0, 0, 4, 0) };
    private readonly Button _pkHalf = new() { Content = "½ Pot", FontSize = 11, Margin = new Thickness(0, 0, 4, 0) };
    private readonly Button _pkPot = new() { Content = "Pot", FontSize = 11 };
    private readonly StackPanel _pkRaiseBox = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Center };
    /// <summary>Für welche Entscheidung der Regler steht (neue Entscheidung: zurück aufs Minimum).</summary>
    private (int Hand, PokerStage Stage, int Bet) _sliderFor;

    /// <summary>Ein Platz am Pokertisch: Karten, Avatar, Name, Bohnen, letzte Aktion.</summary>
    private sealed class PokerSeatBox
    {
        public required StackPanel Root { get; init; }
        public required Border Frame { get; init; }
        public required AvatarView Avatar { get; init; }
        public required TextBlock Name { get; init; }
        public required TextBlock Stack { get; init; }
        public required TextBlock Action { get; init; }
        public required StackPanel Cards { get; init; }
    }

    private void BuildPoker(Panel card)
    {
        _pokerBuilt = true;
        Width = PokerWidth + 36 + 36 + 16 + 10;

        // Filz mit Holzrand
        var feltBrush = new RadialGradientBrush(Color.FromRgb(0x4C, 0x80, 0x58), Color.FromRgb(0x2C, 0x52, 0x37));
        feltBrush.Freeze();
        var felt = new Border
        {
            Width = FeltW, Height = FeltH, CornerRadius = new CornerRadius(FeltH / 2), Background = feltBrush,
            BorderBrush = FeltRim, BorderThickness = new Thickness(12),
            Effect = new DropShadowEffect { ShadowDepth = 4, BlurRadius = 0, Opacity = 0.35 },
        };
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(_stageText);
        middle.Children.Add(_board);
        middle.Children.Add(_potText);
        felt.Child = middle;
        Canvas.SetLeft(felt, FeltX);
        Canvas.SetTop(felt, FeltY);
        _pokerTable.Children.Add(felt);
        _pokerTable.Children.Add(_pokerBets);

        // Meine Karten und Knöpfe
        var mine = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        mine.Children.Add(_myCards);
        mine.Children.Add(_myHand);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        _pkCall.Style = _pkRaise.Style = (Style)Resources["PrimaryButton"];
        actions.Children.Add(_pkFold);
        actions.Children.Add(_pkCall);
        actions.Children.Add(_pkRaise);
        actions.Children.Add(_pkAllIn);
        _pkRaiseBox.Children.Add(new TextBlock { Text = "Einsatz:", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Foreground = Muted });
        _pkRaiseBox.Children.Add(_pkSlider);
        _pkRaiseBox.Children.Add(_pkMin);
        _pkRaiseBox.Children.Add(_pkHalf);
        _pkRaiseBox.Children.Add(_pkPot);

        _pkFold.Click += (_, _) => PokerMove(new PokerMove(PokerAction.Fold));
        _pkCall.Click += (_, _) =>
        {
            if (_view.Poker is not { } p || CardTexts.PokerSeat(_view, _me) is not { } me) return;
            PokerMove(new PokerMove(p.CurrentBet > me.Bet ? PokerAction.Call : PokerAction.Check));
        };
        _pkRaise.Click += (_, _) => PokerMove(new PokerMove(PokerAction.Raise, (int)_pkSlider.Value));
        _pkAllIn.Click += (_, _) => PokerMove(new PokerMove(PokerAction.AllIn));
        _pkSlider.ValueChanged += (_, _) => UpdateRaiseLabel();
        _pkMin.Click += (_, _) => _pkSlider.Value = _pkSlider.Minimum;
        _pkHalf.Click += (_, _) => _pkSlider.Value = PotRaise(0.5);
        _pkPot.Click += (_, _) => _pkSlider.Value = PotRaise(1);

        var layout = new StackPanel();
        layout.Children.Add(new Border { Child = _pokerTable, HorizontalAlignment = HorizontalAlignment.Center });
        layout.Children.Add(mine);
        layout.Children.Add(actions);
        layout.Children.Add(_pkRaiseBox);
        _poker.Children.Add(layout);
        card.Children.Add(_poker);
    }

    private void RenderPoker(CardTableView v, bool myTurn)
    {
        if (!_pokerBuilt) return;
        var playing = v.Phase != TablePhase.Lobby && v.Poker is not null;
        Show(_poker, playing);
        if (v.Poker is not { } p || !playing) return;
        Show(_seats, v.Phase == TablePhase.Finished);

        // Brett und Pot
        _stageText.Text = $"Hand {p.Hand} · {CardTexts.StageName(p.Stage)}";
        _board.Children.Clear();
        for (var i = 0; i < 5; i++)
        {
            if (i < p.Board.Count)
            {
                var face = FrenchFace(p.Board[i], large: true);
                face.Margin = new Thickness(3, 0, 3, 0);
                if (p.Highlight.Contains(p.Board[i].Id)) Glow(face);
                _board.Children.Add(face);
            }
            else
                _board.Children.Add(new Border
                {
                    Width = 54, Height = 78, Margin = new Thickness(3, 0, 3, 0), CornerRadius = new CornerRadius(5),
                    BorderBrush = Frozen(0x6C, 0x9A, 0x74), BorderThickness = new Thickness(2), Opacity = 0.6,
                });
        }
        var winners = p.Players.Where(s => s.Won > 0).ToList();
        _potText.Text = p.HandOver && winners.Count > 0
            ? string.Join(" · ", winners.Select(w => $"{(CardTexts.IsMe(w.UserId, _me) ? "Du" : CardTexts.NameOf(v, w.UserId))} +{w.Won}"))
            : p.Pot > 0 ? $"Pot: {p.Pot}" : "";

        // Plätze ringsum, ich unten
        foreach (var gone in _pokerSeats.Keys.Where(k => p.Players.All(s => !CardTexts.IsMe(s.UserId, k))).ToList())
        {
            _pokerTable.Children.Remove(_pokerSeats[gone].Root);
            _pokerSeats.Remove(gone);
        }
        _pokerBets.Children.Clear();
        var n = p.Players.Count;
        var meIndex = Math.Max(0, p.Players.ToList().FindIndex(s => CardTexts.IsMe(s.UserId, _me)));
        const double cx = PokerWidth / 2, cy = FeltY + FeltH / 2, rx = 300, ry = 163;
        for (var i = 0; i < n; i++)
        {
            var seat = p.Players[i];
            var angle = Math.PI / 2 + 2 * Math.PI * ((i - meIndex + n) % n) / n;
            var (sin, cos) = Math.SinCos(angle);
            var x = cx + rx * cos;
            var y = cy + ry * sin;
            var box = SeatBox(v, seat);
            UpdateSeatBox(v, p, box, seat);
            Canvas.SetLeft(box.Root, x - 75);
            Canvas.SetTop(box.Root, y - 54);

            // Einsatz an der Innenkante des Platzes (seitlich daneben bzw. darunter/darüber), Geber-Knopf dazu
            var side = Math.Abs(cos) > 0.3;
            var bx = side ? x - Math.Sign(cos) * 113 : x;
            var by = side ? y + 18 : y - Math.Sign(sin) * 68;
            if (seat.Bet > 0)
            {
                var pill = new Border
                {
                    Background = ChipBrush, BorderBrush = Ink, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(9), Padding = new Thickness(6, 0, 6, 1),
                    Child = BetLabel(seat.Bet),
                };
                pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(pill, bx - pill.DesiredSize.Width / 2);
                Canvas.SetTop(pill, by - 10);
                _pokerBets.Children.Add(pill);
            }
            if (CardTexts.IsMe(seat.UserId, p.DealerId))
            {
                var button = new Border
                {
                    Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Background = Brushes.White, BorderBrush = Ink, BorderThickness = new Thickness(2),
                    ToolTip = "Gibt in dieser Hand",
                    Child = new TextBlock { Text = "D", FontWeight = FontWeights.Bold, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                };
                Canvas.SetLeft(button, side ? bx - 11 : bx + 40);
                Canvas.SetTop(button, side ? by + 14 : by - 11);
                _pokerBets.Children.Add(button);
            }
        }

        // Meine Karten groß, darunter die Knöpfe
        var mine = CardTexts.PokerSeat(v, _me);
        _myCards.Children.Clear();
        foreach (var c in mine?.Cards ?? Array.Empty<FrenchCard>())
        {
            var face = FrenchFace(c, large: true, first: _myCards.Children.Count == 0);
            if (p.Highlight.Contains(c.Id)) Glow(face);
            _myCards.Children.Add(face);
        }
        var hand = CardTexts.MyPokerHand(p, _me);
        _myHand.Text = mine is { Out: true } ? "Ausgeschieden – du schaust zu."
            : mine is null || mine.Cards.Count == 0 ? "Du bist in der nächsten Hand dabei."
            : mine.Folded ? $"Gepasst{(hand.Length > 0 ? $" ({hand})" : "")}"
            : hand.Length > 0 ? $"Deine Hand: {hand}" : "";
        _myHand.Foreground = mine is { Won: > 0 } ? Win : Ink;

        var canAct = myTurn && !_busy && !_closed && mine is not null && !p.HandOver;
        var toCall = mine is null ? 0 : Math.Min(p.CurrentBet - mine.Bet, mine.Stack);
        var maxTo = mine is null ? 0 : mine.Bet + mine.Stack;
        Show(_pkFold, canAct);
        Show(_pkCall, canAct);
        Show(_pkAllIn, canAct && mine!.Stack > 0);
        _pkCall.Content = toCall > 0 ? (toCall >= mine!.Stack ? $"Mitgehen {toCall} (All-in)" : $"Mitgehen {toCall}") : "Schieben";
        _pkAllIn.Content = mine is null ? "All-in" : $"All-in ({mine.Stack})";
        var canRaise = canAct && maxTo > p.MinRaiseTo;
        Show(_pkRaise, canRaise);
        Show(_pkRaiseBox, canRaise);
        if (canRaise)
        {
            _pkSlider.Minimum = p.MinRaiseTo;
            _pkSlider.Maximum = maxTo;
            _pkSlider.SmallChange = PokerRules.BigBlind;
            _pkSlider.LargeChange = PokerRules.BigBlind * 5;
            var key = (p.Hand, p.Stage, p.CurrentBet);
            if (key != _sliderFor || _pkSlider.Value < p.MinRaiseTo || _pkSlider.Value > maxTo)
            {
                _sliderFor = key;
                _pkSlider.Value = p.MinRaiseTo;
            }
            UpdateRaiseLabel();
        }
    }

    private PokerSeatBox SeatBox(CardTableView v, PokerSeat seat)
    {
        if (_pokerSeats.TryGetValue(seat.UserId, out var box)) return box;
        var recipe = CardTexts.Seat(v, seat.UserId)?.Avatar?.Sanitize() ?? new AvatarRecipe();
        var avatar = new AvatarView
        {
            Recipe = recipe, Animation = "idle", Loop = true, VerticalAlignment = VerticalAlignment.Center,
            LayoutTransform = new ScaleTransform(0.3, 0.3),
        };
        var name = new TextBlock { FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 88, FontSize = 12 };
        var stack = new TextBlock { FontSize = 12 };
        var action = new TextBlock { FontSize = 10, Foreground = Accent, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 88 };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        text.Children.Add(name);
        text.Children.Add(stack);
        text.Children.Add(action);
        var inner = new StackPanel { Orientation = Orientation.Horizontal };
        inner.Children.Add(avatar);
        inner.Children.Add(text);
        var frame = new Border
        {
            Child = inner, Background = Paper, BorderBrush = Ink, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(6),
            Padding = new Thickness(3, 2, 6, 2), Width = 150,
            Effect = new DropShadowEffect { ShadowDepth = 2, BlurRadius = 0, Opacity = 0.3 },
        };
        var cards = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Height = 46, Margin = new Thickness(0, 0, 0, 2) };
        var root = new StackPanel { Width = 150 };
        root.Children.Add(cards);
        root.Children.Add(frame);
        box = new PokerSeatBox { Root = root, Frame = frame, Avatar = avatar, Name = name, Stack = stack, Action = action, Cards = cards };
        _pokerSeats[seat.UserId] = box;
        _pokerTable.Children.Add(root);
        return box;
    }

    /// <summary>Einsatz: ein gezeichneter Chip und die Zahl (Münz-Emojis kann WPF nicht darstellen).</summary>
    private static FrameworkElement BetLabel(int bet)
    {
        var chip = new Grid { Width = 13, Height = 13, Margin = new Thickness(0, 1, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        chip.Children.Add(new System.Windows.Shapes.Ellipse { Fill = Frozen(0xC0, 0x39, 0x2B), Stroke = Ink, StrokeThickness = 1.5 });
        chip.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Margin = new Thickness(3), Stroke = Brushes.White, StrokeThickness = 1.5, StrokeDashArray = [1.2, 1.2],
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(chip);
        row.Children.Add(new TextBlock { Text = bet.ToString(), FontWeight = FontWeights.Bold, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
        return row;
    }

    private void UpdateSeatBox(CardTableView v, PokerView p, PokerSeatBox box, PokerSeat seat)
    {
        var isMe = CardTexts.IsMe(seat.UserId, _me);
        var onTurn = v.CurrentId is { } c && CardTexts.IsMe(c, seat.UserId);
        box.Name.Text = isMe ? "Du" : CardTexts.NameOf(v, seat.UserId);
        box.Stack.Text = seat.Out ? "ausgeschieden" : CardTexts.Beans(seat.Stack) + (seat.Rebuys > 0 ? $"  ({seat.Rebuys}× nachgekauft)" : "");
        box.Stack.ToolTip = seat.Out ? "Pleite – schaut nur noch zu" : seat.Rebuys > 0 ? $"Hat {seat.Rebuys}× {PokerRules.StartStack} Bohnen nachgekauft" : null;
        var blind = CardTexts.IsMe(seat.UserId, p.SmallBlindId ?? "") ? "SB" : CardTexts.IsMe(seat.UserId, p.BigBlindId ?? "") ? "BB" : null;
        box.Action.Text = p.HandOver && seat.Won > 0 ? $"🏆 +{seat.Won}" + (seat.HandName is { } hn ? $" · {hn}" : "")
            : seat.HandName ?? seat.LastAction ?? (seat.AllIn ? "All-in" : blind ?? "");
        box.Action.Foreground = p.HandOver && seat.Won > 0 ? Win : Accent;
        box.Action.ToolTip = box.Action.Text.Length > 0 ? box.Action.Text : null;
        box.Frame.BorderBrush = onTurn ? Turn : p.HandOver && seat.Won > 0 ? Win : Ink;
        box.Frame.BorderThickness = new Thickness(onTurn || p.HandOver && seat.Won > 0 ? 3 : 2);
        box.Frame.Background = isMe ? Frozen(0xEA, 0xD9, 0xBD) : Paper;
        // Gepasst: blass, aber der Kasten bleibt deckend (sonst scheint der Filz durch)
        box.Frame.Child.Opacity = box.Cards.Opacity = seat.Out ? 0.35 : seat.Folded ? 0.45 : 1;
        var anim = p.HandOver && seat.Won > 0 ? "happy" : seat.Folded || seat.Out ? "sad" : "idle";
        if (box.Avatar.Animation != anim) box.Avatar.Animation = anim;

        box.Cards.Children.Clear();
        foreach (var card in seat.Cards)
        {
            var face = FrenchFace(card, large: false, first: box.Cards.Children.Count == 0);
            face.LayoutTransform = new ScaleTransform(0.75, 0.75);
            if (p.Highlight.Contains(card.Id) && !card.Hidden) Glow(face);
            box.Cards.Children.Add(face);
        }
    }

    private static void Glow(Border face)
    {
        face.BorderBrush = Turn;
        face.BorderThickness = new Thickness(3);
        face.RenderTransform = new TranslateTransform(0, -5);
    }

    private void UpdateRaiseLabel()
    {
        if (_view.Poker is not { } p || CardTexts.PokerSeat(_view, _me) is not { } me) return;
        var to = (int)_pkSlider.Value;
        var allIn = to >= me.Bet + me.Stack;
        _pkRaise.Content = (p.CurrentBet == 0 ? $"Setzen {to}" : $"Erhöhen auf {to}") + (allIn ? " (All-in)" : "");
    }

    /// <summary>Erhöhung um einen Anteil des Pots (nachdem ich mitgegangen bin), auf Small-Blind-Schritte gerundet.</summary>
    private double PotRaise(double share)
    {
        if (_view.Poker is not { } p || CardTexts.PokerSeat(_view, _me) is not { } me) return _pkSlider.Minimum;
        var toCall = p.CurrentBet - me.Bet;
        var to = p.CurrentBet + (p.Pot + toCall) * share;
        to = Math.Round(to / PokerRules.SmallBlind) * PokerRules.SmallBlind;
        return Math.Clamp(to, _pkSlider.Minimum, _pkSlider.Maximum);
    }

    private void PokerMove(PokerMove move) => Run(() => _tables.PokerAsync(_id, move));
}
