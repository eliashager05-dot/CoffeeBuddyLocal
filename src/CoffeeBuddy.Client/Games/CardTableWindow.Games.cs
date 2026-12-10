using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Durak und Tic-Tac-Toe im Tischfenster.</summary>
public sealed partial class CardTableWindow
{
    // Durak
    private readonly StackPanel _durak = new() { Margin = new Thickness(0, 10, 0, 6) };
    private readonly StackPanel _talon = new() { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _talonCount = new() { Foreground = Muted, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ContentControl _trumpCard = new();
    private readonly TextBlock _trumpInfo = new() { FontWeight = FontWeights.Bold, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
    private readonly WrapPanel _durakTable = new() { VerticalAlignment = VerticalAlignment.Center, MinHeight = 110 };
    private readonly WrapPanel _durakHand = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _take = new() { Content = "Aufnehmen", Margin = new Thickness(0, 0, 8, 0), MinWidth = 100, ToolTip = "Alle Karten vom Tisch auf die Hand nehmen" };
    private readonly Button _done = new() { Content = "Fertig", Margin = new Thickness(0, 0, 8, 0), MinWidth = 90, ToolTip = "Nichts mehr beilegen" };
    /// <summary>Verteidiger hat eine Karte gewählt und muss noch sagen, welchen Angriff sie schlägt.</summary>
    private FrenchCard? _durakSelected;

    // Tic-Tac-Toe
    private readonly StackPanel _ttt = new() { Margin = new Thickness(0, 10, 0, 6) };
    private readonly TextBlock _score = new() { FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Button[] _cells = new Button[9];
    private readonly Button _rematch = new() { Content = "Revanche!", Margin = new Thickness(0, 0, 8, 0), MinWidth = 110 };

    private void BuildGames(Panel card)
    {
        // Durak: links Talon und Trumpf auf grünem Filz, rechts der Tisch; darunter meine Hand
        _talon.Children.Add(MiniBack());
        _talon.Children.Add(_talonCount);
        var trump = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        trump.Children.Add(_trumpCard);
        trump.Children.Add(_trumpInfo);
        var felt = new StackPanel { Orientation = Orientation.Horizontal };
        felt.Children.Add(_talon);
        felt.Children.Add(trump);
        felt.Children.Add(_durakTable);
        _durak.Children.Add(new Border { Background = Felt, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Child = felt });
        _durak.Children.Add(_durakHand);
        card.Children.Add(_durak);

        _take.Click += (_, _) => Run(() => _tables.DurakTakeAsync(_id));
        _done.Click += (_, _) => Run(() => _tables.DurakDoneAsync(_id));

        // Tic-Tac-Toe: 3 × 3 große Felder
        _ttt.Children.Add(_score);
        var grid = new UniformGridLite();
        for (var i = 0; i < 9; i++)
        {
            var cell = i;
            var b = new Button
            {
                Width = 76, Height = 76, Margin = new Thickness(3), FontSize = 36, FontWeight = FontWeights.Bold, Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            };
            b.Click += (_, _) => Run(() => _tables.TicTacToeAsync(_id, cell));
            _cells[i] = b;
            grid.Add(b, i / 3, i % 3);
        }
        _ttt.Children.Add(grid.Root);
        card.Children.Add(_ttt);
        _rematch.Click += (_, _) => Run(() => _tables.RematchAsync(_id));
    }

    // ---------- Durak ----------

    private void RenderDurak(CardTableView v, bool myTurn)
    {
        var show = v.Game == CardGame.Durak && v.Durak is not null;
        Show(_durak, show);
        Show(_take, false);
        Show(_done, false);
        if (!show || v.Durak is not { } d) return;

        _talonCount.Text = $"{d.Talon} im Talon";
        _talon.Visibility = d.Talon > 0 ? Visibility.Visible : Visibility.Collapsed;
        _trumpCard.Content = d.TrumpCard is { } t ? FrenchFace(t, large: true) : null;
        _trumpInfo.Text = $"Trumpf {BlackjackRules.SuitSymbol(d.Trump)}";

        var playing = v.Phase == TablePhase.Playing && !_closed;
        var isOut = d.Out.Any(o => CardTexts.IsMe(o, _me));
        var defending = playing && !isOut && d.DefenderId is { } def && CardTexts.IsMe(def, _me);
        var open = d.Table.Select((p, i) => (p, i)).Where(x => x.p.Defense is null).ToList();
        if (!defending || _durakSelected is { } sel && !d.Hand.Contains(sel)) _durakSelected = null;

        // Tisch
        _durakTable.Children.Clear();
        foreach (var (pair, index) in d.Table.Select((p, i) => (p, i)))
        {
            var stack = new Grid { Width = 74, Height = 100, Margin = new Thickness(2) };
            var attack = FrenchFace(pair.Attack, large: true);
            attack.HorizontalAlignment = HorizontalAlignment.Left;
            attack.VerticalAlignment = VerticalAlignment.Top;
            stack.Children.Add(attack);
            if (pair.Defense is { } defense)
            {
                var face = FrenchFace(defense, large: false);
                face.HorizontalAlignment = HorizontalAlignment.Right;
                face.VerticalAlignment = VerticalAlignment.Bottom;
                stack.Children.Add(face);
            }
            else if (defending && _durakSelected is { } chosen && DurakRules.CanBeat(pair.Attack, chosen, d.Trump))
            {
                // Gewählte Karte: hier klicken, um diesen Angriff zu schlagen
                attack.BorderBrush = Turn;
                attack.Cursor = Cursors.Hand;
                attack.ToolTip = $"{BlackjackRules.Name(chosen)} auf {BlackjackRules.Name(pair.Attack)}";
                var target = index;
                attack.MouseLeftButtonUp += (_, _) => DurakDefend(chosen, target);
            }
            _durakTable.Children.Add(stack);
        }
        if (d.Table.Count == 0)
            _durakTable.Children.Add(new TextBlock { Text = "(noch leer)", Foreground = Cream, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) });

        // Hand
        var defenderCards = v.Seats.FirstOrDefault(s => d.DefenderId is { } x && CardTexts.IsMe(s.UserId, x))?.Cards ?? 0;
        _durakHand.Children.Clear();
        foreach (var card in d.Hand)
        {
            bool playable;
            if (!playing || isOut || _busy) playable = false;
            else if (defending) playable = open.Any(o => DurakRules.CanBeat(o.p.Attack, card, d.Trump));
            else if (d.Table.Count == 0) playable = d.AttackerId is { } a && CardTexts.IsMe(a, _me);
            else playable = DurakRules.Matches(card, d.Table) && d.Table.Count < d.Limit && open.Count < defenderCards;

            var face = FrenchFace(card, large: true);
            var selected = _durakSelected == card;
            face.Margin = new Thickness(3, playable ? 0 : 10, 3, playable ? 10 : 0);
            face.Opacity = playable || !playing ? 1 : 0.5;
            if (selected) face.BorderBrush = Turn;
            if (playable)
            {
                face.Cursor = Cursors.Hand;
                var chosen = card;
                face.MouseLeftButtonUp += (_, _) => DurakPlay(chosen);
            }
            _durakHand.Children.Add(face);
        }

        Show(_take, defending && open.Count > 0);
        var thrower = playing && !isOut && !defending && d.Table.Count > 0 && !d.Done.Any(x => CardTexts.IsMe(x, _me)) && d.Hand.Count > 0;
        Show(_done, thrower);
        _take.IsEnabled = _done.IsEnabled = !_busy;
    }

    /// <summary>Karte angeklickt: angreifen/beilegen – oder beim Verteidigen schlagen (bei mehreren offenen Angriffen erst wählen).</summary>
    private void DurakPlay(FrenchCard card)
    {
        if (_view.Durak is not { } d) return;
        var defending = d.DefenderId is { } def && CardTexts.IsMe(def, _me);
        if (!defending)
        {
            Run(() => _tables.DurakAttackAsync(_id, card));
            return;
        }
        var targets = d.Table.Select((p, i) => (p, i))
            .Where(x => x.p.Defense is null && DurakRules.CanBeat(x.p.Attack, card, d.Trump)).ToList();
        if (targets.Count == 1)
        {
            DurakDefend(card, targets[0].i);
            return;
        }
        _durakSelected = _durakSelected == card ? null : card;
        Render(_view);
    }

    private void DurakDefend(FrenchCard card, int target)
    {
        _durakSelected = null;
        Run(() => _tables.DurakDefendAsync(_id, card, target));
    }

    // ---------- Tic-Tac-Toe ----------

    private void RenderTicTacToe(CardTableView v, bool myTurn)
    {
        var show = v.Game == CardGame.TicTacToe && v.TicTacToe is not null;
        Show(_ttt, show);
        Show(_rematch, show && !_closed && v.Phase == TablePhase.Playing && v.TicTacToe is { RoundOver: true });
        _rematch.IsEnabled = !_busy;
        if (!show || v.TicTacToe is not { } t) return;

        _score.Text = $"Runde {t.Round} · {CardTexts.Score(v, _me)}";
        for (var i = 0; i < 9; i++)
        {
            var owner = t.Cells[i];
            var b = _cells[i];
            b.Content = CardTexts.Mark(t, owner);
            b.Foreground = owner is null ? Ink : CardTexts.IsMe(t.XId, owner) ? Accent : Felt;
            b.Background = t.Line?.Contains(i) == true ? Turn : Paper;
            b.IsHitTestVisible = owner is null && myTurn && !_busy && !t.RoundOver;
            b.Cursor = b.IsHitTestVisible ? Cursors.Hand : null;
            b.Opacity = owner is null && !b.IsHitTestVisible && !t.RoundOver ? 0.85 : 1;
        }
    }

    // ---------- Hilfen ----------

    private static Border MiniBack() => new()
    {
        Width = 54, Height = 78, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), BorderBrush = Cream,
        Background = WishBack,
        Child = new TextBlock { Text = "☕", FontSize = 22, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>Kleines 3 × 3-Raster ohne XAML.</summary>
    private sealed class UniformGridLite
    {
        public Grid Root { get; } = new() { HorizontalAlignment = HorizontalAlignment.Center };

        public UniformGridLite()
        {
            for (var i = 0; i < 3; i++)
            {
                Root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                Root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            }
        }

        public void Add(UIElement e, int row, int column)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, column);
            Root.Children.Add(e);
        }
    }
}
