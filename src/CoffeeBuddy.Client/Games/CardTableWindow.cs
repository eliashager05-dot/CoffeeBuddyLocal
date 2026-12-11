using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Ein Kaffeeklatsch-Tisch: oben die Mitspieler (Avatar, Kartenzahl, wer dran ist), in der Mitte Stapel und Ablage,
/// unten die eigene Hand. Lobby (Zusagen), Spiel und Ergebnis im selben Fenster; der Stand kommt vom Server über
/// <see cref="CardTables"/>. Pixel-Optik wie die anderen Dialoge (<c>Theme/PixelTheme.xaml</c>).
/// Beim Blackjack stehen statt Stapel und Hand die Karten des Baristas und die Hände aller in der Mitte; Durak und
/// Tic-Tac-Toe haben ihre eigene Mitte (<c>CardTableWindow.Games.cs</c>).
/// </summary>
public sealed partial class CardTableWindow : Window
{
    private const double ContentWidth = 600;
    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);
    private static readonly Brush Accent = Frozen(0xC8, 0x50, 0x4A);
    private static readonly Brush Ink = Frozen(0x3A, 0x2A, 0x2E);
    private static readonly Brush Muted = Frozen(0x8A, 0x7A, 0x80);
    private static readonly Brush Cream = Frozen(0xF6, 0xEC, 0xD9);
    private static readonly Brush Turn = Frozen(0xF2, 0xC1, 0x4E);
    private static readonly Brush WishBack = Frozen(0x2B, 0x24, 0x33);
    private static readonly Brush Paper = Frozen(0xFF, 0xFB, 0xF2);
    private static readonly Brush Felt = Frozen(0x3F, 0x6B, 0x4A);
    private static readonly Brush Win = Frozen(0x4E, 0x8A, 0x3A);

    private readonly CardTables _tables;
    private readonly SoundService? _sound;
    private readonly string _me;
    private readonly Guid _id;
    private CardTableView _view;
    private bool _closed, _busy;
    /// <summary>Wunschkarte angeklickt: wartet auf die Sorte.</summary>
    private PlayingCard? _wishCard;

    private readonly WrapPanel _seats = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _middle = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 6) };
    // Blackjack
    private readonly StackPanel _blackjack = new() { Margin = new Thickness(0, 10, 0, 6) };
    private readonly TextBlock _dealerInfo = new() { FontWeight = FontWeights.Bold, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
    private readonly StackPanel _dealerCards = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly WrapPanel _bjHands = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Button _hit = new() { Content = "Ziehen", Margin = new Thickness(0, 0, 8, 0), MinWidth = 90, ToolTip = "Noch eine Karte" };
    private readonly Button _stand = new() { Content = "Bleiben", Margin = new Thickness(0, 0, 8, 0), MinWidth = 90, ToolTip = "Keine Karte mehr – der Barista ist dran, wenn alle fertig sind" };
    private readonly Button _double = new() { Content = "Verdoppeln", Margin = new Thickness(0, 0, 8, 0), ToolTip = "Einsatz verdoppeln, genau eine Karte ziehen und bleiben" };
    private readonly Button _nextRound = new() { Content = "Nächste Runde", Margin = new Thickness(0, 0, 8, 0), MinWidth = 120 };
    private readonly Dictionary<string, SeatChip> _chips = new(StringComparer.OrdinalIgnoreCase);
    private readonly Border _pile = new();
    private readonly TextBlock _pileCount = new() { Foreground = Muted, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ContentControl _top = new();
    private readonly TextBlock _wish = new() { FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 11 };
    private readonly TextBlock _direction = new() { Foreground = Muted, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _status = new() { FontWeight = FontWeights.Bold, FontSize = 15, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _log = new() { Foreground = Muted, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
    private readonly TextBlock _error = new() { Foreground = Accent, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _hand = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    private readonly StackPanel _wishPicker = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 8, 0, 0) };
    private readonly ToggleButton _lastBean = new() { Content = CardTexts.LastBean, Margin = new Thickness(0, 0, 8, 0), ToolTip = "Vor dem Ausspielen der vorletzten Karte rufen – sonst können dich die anderen erwischen (+2)." };
    private readonly Button _pass = new() { Content = "Passen", Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button _start = new() { Content = "Los geht's!", Margin = new Thickness(0, 0, 8, 0), MinWidth = 110 };
    private readonly Button _join = new() { Content = "Mitspielen", Margin = new Thickness(0, 0, 8, 0), MinWidth = 110 };
    private readonly Button _again = new() { Content = "Nochmal", Margin = new Thickness(0, 0, 8, 0), MinWidth = 100 };
    private readonly Button _leave = new() { MinWidth = 110 };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };

    public CardTableWindow(CardTableView view, CardTables tables, SoundService? sound = null)
    {
        _view = view;
        _id = view.TableId;
        _tables = tables;
        _sound = sound;
        _me = tables.Me;
        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Theme));

        Title = view.Game == CardGame.Shedding ? $"Coffee Buddy – {CardTexts.Name}" : $"Coffee Buddy – {CardTexts.Name}: {CardTexts.GameName(view.Game)}";
        SizeToContent = SizeToContent.Height;
        Width = ContentWidth + 36 + 16;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowActivated = !CardTexts.IsInvite(view, _me);   // Einladungen nicht mitten ins Tippen
        Background = Frozen(0x2B, 0x24, 0x33);
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;
        Foreground = Ink;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var card = new StackPanel();
        card.Children.Add(_seats);

        // Mitte: Stapel und Ablage
        var middle = _middle;
        var pileColumn = new StackPanel { Margin = new Thickness(0, 0, 24, 0) };
        _pile.Child = CardBack();
        _pile.Cursor = Cursors.Hand;
        _pile.ToolTip = "Eine Karte ziehen";
        _pile.MouseLeftButtonUp += (_, _) => Draw();
        pileColumn.Children.Add(_pile);
        pileColumn.Children.Add(_pileCount);
        middle.Children.Add(pileColumn);
        var topColumn = new StackPanel();
        topColumn.Children.Add(_top);
        topColumn.Children.Add(_wish);
        middle.Children.Add(topColumn);
        var dirColumn = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24, 0, 0, 0), Width = 90 };
        dirColumn.Children.Add(_direction);
        middle.Children.Add(dirColumn);
        card.Children.Add(middle);

        // Blackjack: Barista oben auf grünem Filz, darunter die Hände
        var dealer = new StackPanel();
        dealer.Children.Add(_dealerInfo);
        dealer.Children.Add(_dealerCards);
        _blackjack.Children.Add(new Border { Background = Felt, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6, 10, 10), HorizontalAlignment = HorizontalAlignment.Center, MinWidth = 260, Child = dealer });
        _blackjack.Children.Add(_bjHands);
        card.Children.Add(_blackjack);
        BuildGames(card);
        if (view.Game == CardGame.Saboteur) BuildSaboteur(card);
        if (view.Game == CardGame.Slots) BuildSlots(card);
        if (view.Game == CardGame.Poker) BuildPoker(card);

        card.Children.Add(_status);
        card.Children.Add(_log);
        card.Children.Add(_error);
        card.Children.Add(_wishPicker);
        card.Children.Add(_hand);

        _lastBean.Style = (Style)Resources["Chip"];
        _pass.Click += (_, _) => Run(() => _tables.PassAsync(_id));
        _start.Style = (Style)Resources["PrimaryButton"];
        _start.Click += (_, _) => Run(() => _tables.StartAsync(_id));
        _join.Style = (Style)Resources["PrimaryButton"];
        _join.Click += (_, _) => Run(() => _tables.AnswerAsync(_id, join: true));
        _again.Click += (_, _) => Again();
        _hit.Style = _stand.Style = (Style)Resources["PrimaryButton"];
        _hit.Click += (_, _) => Run(() => _tables.BlackjackAsync(_id, BlackjackAction.Hit));
        _stand.Click += (_, _) => Run(() => _tables.BlackjackAsync(_id, BlackjackAction.Stand));
        _double.Click += (_, _) => Run(() => _tables.BlackjackAsync(_id, BlackjackAction.Double));
        _nextRound.Click += (_, _) => Run(() => _tables.BlackjackAsync(_id, BlackjackAction.NextRound));
        _leave.Click += (_, _) => Close();
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, -6) };
        foreach (var b in new UIElement[] { _lastBean, _pass, _hit, _stand, _double, _nextRound, _take, _done, _rematch, _start, _join, _again, _leave })
            buttons.Children.Add(b);
        card.Children.Add(buttons);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = "☕ COFFEE BUDDY", FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = Cream,
        });
        head.Children.Add(new TextBlock
        {
            Text = view.Game == CardGame.Shedding ? $"🃏 {CardTexts.Name}" : $"🃏 {CardTexts.Name} · {CardTexts.GameName(view.Game)}", FontSize = 12, Foreground = Frozen(0xB9, 0xA9, 0xC4),
            Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
        });
        var root = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        root.Children.Add(head);
        root.Children.Add(new ContentControl { Style = (Style)Resources["Card"], Content = card });
        Content = root;

        _clock.Tick += (_, _) => UpdateClock();
        _clock.Start();
        tables.Changed += OnChanged;
        tables.Closed += OnClosed;
        Closing += (_, _) => OnClosing();
        Closed += (_, _) =>
        {
            _clock.Stop();
            tables.Changed -= OnChanged;
            tables.Closed -= OnClosed;
        };
        Render(previous: null);
    }

    public Guid TableId => _id;

    /// <summary>Was gerade angezeigt wird (Tests).</summary>
    internal CardTableView View => _view;

    private void OnChanged(CardTableView view)
    {
        if (view.TableId != _id) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closed) return;
            var previous = _view;
            _view = view;
            Render(previous);
        });
    }

    private void OnClosed(Guid id, string reason)
    {
        if (id != _id) return;
        Dispatcher.BeginInvoke(() =>
        {
            if (_closed) return;
            _closed = true;
            if (string.IsNullOrEmpty(reason))
            {
                Close();
                return;
            }
            _wishCard = null;
            Render(_view);
            _status.Text = reason;
        });
    }

    /// <summary>Fenster zu: absagen bzw. aufstehen (vorbei oder schon zu: nur vergessen).</summary>
    private void OnClosing()
    {
        if (_closed) return;
        _closed = true;
        var invite = CardTexts.IsInvite(_view, _me);
        _ = Swallow(invite ? _tables.AnswerAsync(_id, join: false) : _tables.LeaveAsync(_id));
    }

    private static async Task Swallow(Task task)
    {
        try { await task; }
        catch (Exception) { /* Tisch schon weg oder Verbindung zu: egal, das Fenster ist zu */ }
    }

    // ---------- Darstellung ----------

    private void Render(CardTableView? previous)
    {
        var v = _view;
        var myTurn = CardTexts.MyTurn(v, _me) && !_closed;

        RenderSeats(v);
        var blackjack = v.Game == CardGame.Blackjack;
        Show(_middle, v.Game == CardGame.Shedding);
        Show(_hand, v.Game == CardGame.Shedding);
        RenderBlackjack(v, myTurn);
        RenderDurak(v, myTurn);
        RenderTicTacToe(v, myTurn);
        RenderSaboteur(v);
        RenderSlots(v);
        RenderPoker(v, myTurn);

        _pile.Visibility = _pileCount.Visibility = v.Phase == TablePhase.Lobby ? Visibility.Collapsed : Visibility.Visible;
        _pileCount.Text = $"{v.DrawPile} im Stapel";
        _pile.Opacity = myTurn && !v.HasDrawn ? 1 : 0.6;
        _top.Content = v.Top is { } top ? CardFace(top, large: true) : null;
        _wish.Text = v.Wish is { } w ? $"Gewünscht: {CardRules.SortName(w)}" : "";
        _wish.Foreground = v.Wish is { } ws ? SortBrush(ws) : Ink;
        _direction.Text = v.Phase == TablePhase.Playing ? (v.Clockwise ? "↻ Richtung:\nim Uhrzeigersinn" : "↺ Richtung:\ngegen den Uhrzeiger") : "";

        _status.Foreground = myTurn ? Accent : Ink;
        UpdateClock();
        _log.Text = v.Log;

        // Hand
        _hand.Children.Clear();
        foreach (var c in v.Hand)
        {
            var playable = myTurn && !_busy && CardRules.CanPlay(c, v.Top, v.Wish);
            var face = CardFace(c, large: false);
            face.Margin = new Thickness(3, playable ? 0 : 10, 3, playable ? 10 : 0);   // spielbare stehen hervor
            face.Opacity = myTurn && !playable ? 0.45 : 1;
            face.ToolTip = CardTexts.Help(c);
            if (playable)
            {
                face.Cursor = Cursors.Hand;
                var chosen = c;
                face.MouseLeftButtonUp += (_, _) => Play(chosen);
            }
            _hand.Children.Add(face);
        }
        RenderWishPicker(myTurn);

        // Knöpfe
        var host = CardTexts.IsMe(v.HostId, _me);
        var invite = CardTexts.IsInvite(v, _me);
        Show(_lastBean, myTurn && v.Hand.Count == 2);
        if (!(myTurn && v.Hand.Count == 2)) _lastBean.IsChecked = false;
        Show(_pass, myTurn && v.HasDrawn);
        Show(_start, !_closed && v.Phase == TablePhase.Lobby && host);
        _start.IsEnabled = CardTexts.Joined(v) >= CardRules.MinPlayersFor(v.Game) && !_busy;
        Show(_join, !_closed && invite);
        Show(_again, v.Phase == TablePhase.Finished && v.Seats.Count > 1);
        var mine = CardTexts.Hand(v, _me);
        Show(_hit, blackjack && myTurn);
        Show(_stand, blackjack && myTurn);
        Show(_double, blackjack && myTurn && mine is { Cards.Count: 2 });
        Show(_nextRound, blackjack && !_closed && v.Phase == TablePhase.Playing && v.Blackjack is { RoundOver: true });
        _hit.IsEnabled = _stand.IsEnabled = _double.IsEnabled = _nextRound.IsEnabled = !_busy;
        _leave.Content = _closed || v.Phase == TablePhase.Finished ? "Schließen"
            : invite ? "Keine Zeit"
            : v.Phase == TablePhase.Lobby && host ? "Abräumen"
            : "Tisch verlassen";
        _leave.IsCancel = true;

        Sounds(previous, v);
    }

    private void Sounds(CardTableView? previous, CardTableView v)
    {
        if (previous is null || v.Game == CardGame.Slots) return;   // der Automat klingelt selbst, wenn die Walzen stehen
        if (v.Blackjack is { RoundOver: true } && previous.Blackjack is not { RoundOver: true } && CardTexts.Hand(v, _me)?.Result is { } result)
        {
            if (result != 0) _sound?.Play(result > 0 ? Jingle.Happy : Jingle.Sad);
            return;
        }
        if (v.Saboteur is { } sab)
        {
            if (sab.Phase == SaboteurPhase.Over && previous.Saboteur is not { Phase: SaboteurPhase.Over })
                _sound?.Play(sab.Winner == (sab.IAmSaboteur ? SaboteurTeam.Saboteurs : SaboteurTeam.Crew) ? Jingle.Happy : Jingle.Sad);
            else if (sab.Phase == SaboteurPhase.Meeting && previous.Saboteur is not { Phase: SaboteurPhase.Meeting })
                _sound?.Play(Jingle.Ping);
            return;
        }
        if (v.Poker is { HandOver: true } && previous.Poker is not { HandOver: true })
        {
            if (CardTexts.PokerSeat(v, _me) is { Won: > 0 }) _sound?.Play(Jingle.Happy);
            return;
        }
        if (v.TicTacToe is { RoundOver: true } t && previous.TicTacToe is not { RoundOver: true })
        {
            if (t.RoundWinnerId is { } rw) _sound?.Play(CardTexts.IsMe(rw, _me) ? Jingle.Happy : Jingle.Sad);
            return;
        }
        if (v.Phase == TablePhase.Finished && previous.Phase != TablePhase.Finished)
        {
            var won = v.Durak is { } d
                ? d.LoserId is not { } loser || !CardTexts.IsMe(loser, _me)   // beim Durak gewinnt, wer nicht der Durak ist
                : v.WinnerId is { } w && CardTexts.IsMe(w, _me);
            _sound?.Play(won ? Jingle.Happy : Jingle.Sad);
        }
        else if (CardTexts.MyTurn(v, _me) && !CardTexts.MyTurn(previous, _me))
            _sound?.Play(Jingle.Ping);
    }

    private void UpdateClock()
    {
        var text = CardTexts.Status(_view, _me);
        if (!_closed && _view.TurnEndsAt is { } end && _view.Phase != TablePhase.Finished)
            text += $" ({CardTexts.Remaining(end - DateTimeOffset.UtcNow)})";
        if (!_closed) _status.Text = _slotBuilt ? SlotClock(text) : text;
        UpdateSaboteurClock();
    }

    private void RenderSeats(CardTableView v)
    {
        foreach (var gone in _chips.Keys.Where(k => CardTexts.Seat(v, k) is null).ToList())
        {
            _seats.Children.Remove(_chips[gone].Root);
            _chips.Remove(gone);
        }
        foreach (var seat in v.Seats)
        {
            if (!_chips.TryGetValue(seat.UserId, out var chip))
            {
                chip = new SeatChip(seat, CardTexts.IsMe(seat.UserId, _me));
                var target = seat.UserId;
                chip.Catch.Click += (_, _) => Run(() => _tables.CatchAsync(_id, target));
                _chips[seat.UserId] = chip;
                _seats.Children.Add(chip.Root);
            }
            chip.Update(v, seat, _me, _closed);
        }
    }

    private void RenderBlackjack(CardTableView v, bool myTurn)
    {
        if (v.Game != CardGame.Blackjack || v.Blackjack is not { } bj)
        {
            Show(_blackjack, false);
            return;
        }
        Show(_blackjack, true);
        _dealerInfo.Text = CardTexts.DealerInfo(bj);
        _dealerCards.Children.Clear();
        foreach (var c in bj.Dealer) _dealerCards.Children.Add(FrenchFace(c, large: true, first: _dealerCards.Children.Count == 0));

        _bjHands.Children.Clear();
        foreach (var hand in bj.Hands)
        {
            var isMe = CardTexts.IsMe(hand.UserId, _me);
            var onTurn = v.CurrentId is { } c && CardTexts.IsMe(c, hand.UserId);
            var box = new StackPanel();
            box.Children.Add(new TextBlock
            {
                Text = isMe ? "Du" : CardTexts.NameOf(v, hand.UserId), FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 170,
            });
            var cards = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
            foreach (var card in hand.Cards) cards.Children.Add(FrenchFace(card, large: false, first: cards.Children.Count == 0));
            box.Children.Add(cards);
            box.Children.Add(new TextBlock
            {
                Text = $"{CardTexts.HandInfo(hand)} · Einsatz {hand.Bet}", FontSize = 11, Foreground = hand.State == HandState.Bust ? Accent : Muted,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            if (hand.Result is { } r)
                box.Children.Add(new TextBlock
                {
                    Text = $"{CardTexts.Result(r)} Bohnen", FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
                    Foreground = r > 0 ? Win : r < 0 ? Accent : Muted,
                });
            _bjHands.Children.Add(new Border
            {
                Child = box, Padding = new Thickness(8, 4, 8, 6), Margin = new Thickness(4), MinWidth = 140,
                BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(4),
                BorderBrush = onTurn ? Turn : Brushes.Transparent,
                Background = isMe ? Frozen(0xEA, 0xD9, 0xBD) : Brushes.Transparent,
                Opacity = myTurn && !isMe ? 0.8 : 1,
            });
        }
    }

    private void RenderWishPicker(bool myTurn)
    {
        _wishPicker.Children.Clear();
        if (_wishCard is null || !myTurn)
        {
            _wishCard = null;
            _wishPicker.Visibility = Visibility.Collapsed;
            return;
        }
        _wishPicker.Visibility = Visibility.Visible;
        _wishPicker.Children.Add(new TextBlock { Text = "Welche Sorte wünschst du dir?", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), FontWeight = FontWeights.Bold });
        foreach (var sort in Enum.GetValues<BeanSort>())
        {
            var b = new Button
            {
                Content = CardRules.SortName(sort), Margin = new Thickness(0, 0, 6, 0), Foreground = Cream,
                Background = SortBrush(sort), BorderBrush = Ink,
            };
            var chosen = sort;
            b.Click += (_, _) =>
            {
                var c = _wishCard;
                _wishCard = null;
                if (c is not null) Send(c, chosen);
            };
            _wishPicker.Children.Add(b);
        }
        var cancel = new Button { Content = "×", ToolTip = "Doch nicht" };
        cancel.Click += (_, _) => { _wishCard = null; Render(_view); };
        _wishPicker.Children.Add(cancel);
    }

    // ---------- Aktionen ----------

    private void Play(PlayingCard card)
    {
        if (card.IsWish)
        {
            _wishCard = card;
            Render(_view);
            return;
        }
        Send(card, null);
    }

    private void Send(PlayingCard card, BeanSort? wish)
    {
        var lastBean = _lastBean.IsChecked == true;
        _lastBean.IsChecked = false;
        Run(() => _tables.PlayAsync(_id, card, wish, lastBean));
    }

    private void Draw()
    {
        if (!CardTexts.MyTurn(_view, _me) || _view.HasDrawn || _closed) return;
        Run(() => _tables.DrawAsync(_id));
    }

    /// <summary>Gleiche Runde nochmal: neuer Tisch mit denselben Leuten.</summary>
    private void Again()
    {
        var others = _view.Seats.Where(s => !CardTexts.IsMe(s.UserId, _me)).Select(s => s.UserId).ToList();
        Run(async () =>
        {
            await _tables.OpenAsync(others, _view.Game);
            Close();
        });
    }

    /// <summary>Zug abschicken; Fehler erscheinen im Fenster.</summary>
    private async void Run(Func<Task> action)
    {
        if (_busy) return;
        _busy = true;
        _error.Text = "";
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _error.Text = RequestTexts.Error(ex);
        }
        finally
        {
            _busy = false;
            if (IsLoaded && !_closed) Render(_view);
        }
    }

    private static void Show(UIElement e, bool visible) => e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;

    // ---------- Karten ----------

    public static Brush SortBrush(BeanSort sort) => sort switch
    {
        BeanSort.Espresso => Frozen(0x5A, 0x34, 0x22),
        BeanSort.Cappuccino => Frozen(0xB8, 0x86, 0x4B),
        BeanSort.Matcha => Frozen(0x5E, 0x8C, 0x3A),
        _ => Frozen(0xC8, 0x50, 0x4A),
    };

    /// <summary>Kartenvorderseite: Sortenfarbe, großes Zeichen, Beschriftung; Wunschkarten dunkel mit vier Bohnen.</summary>
    public static Border CardFace(PlayingCard card, bool large)
    {
        double w = large ? 66 : 52, h = large ? 96 : 76;
        var grid = new Grid();
        grid.Children.Add(new TextBlock
        {
            Text = CardTexts.Symbol(card), FontSize = large ? 30 : 22, FontWeight = FontWeights.Bold, Foreground = Cream,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        });
        grid.Children.Add(new TextBlock
        {
            Text = CardTexts.Caption(card), FontSize = large ? 10 : 8.5, Foreground = Cream,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4),
        });
        if (card.IsWish)
        {
            var beans = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 0, 0) };
            foreach (var sort in Enum.GetValues<BeanSort>())
                beans.Children.Add(new Border { Width = 7, Height = 9, CornerRadius = new CornerRadius(3.5), Background = SortBrush(sort), Margin = new Thickness(1, 0, 1, 0) });
            grid.Children.Add(beans);
        }
        else
        {
            grid.Children.Add(new TextBlock
            {
                Text = "●", FontSize = 9, Foreground = Cream, Opacity = 0.7,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(5, 3, 0, 0),
            });
        }
        return new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(3), BorderBrush = Cream,
            Background = card.Sort is { } s ? SortBrush(s) : WishBack, Child = grid,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 2, BlurRadius = 0, Opacity = 0.35 },
        };
    }

    /// <summary>Französische Karte: weiß, ♥♦ rot, ♠♣ dunkel; verdeckt die Rückseite. Ab der zweiten etwas überlappend.</summary>
    public static Border FrenchFace(FrenchCard card, bool large, bool first = true)
    {
        double w = large ? 54 : 42, h = large ? 78 : 60;
        var margin = new Thickness(first ? 0 : (large ? -14 : -16), 0, 0, 0);
        var shadow = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 2, BlurRadius = 0, Opacity = 0.35 };
        if (card.Hidden)
            return new Border
            {
                Width = w, Height = h, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), BorderBrush = Cream,
                Background = WishBack, Margin = margin, Effect = shadow, ToolTip = "verdeckt",
                Child = new TextBlock { Text = "☕", FontSize = large ? 22 : 16, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        var color = card.Suit is Suit.Hearts or Suit.Diamonds ? Accent : Ink;
        var grid = new Grid();
        grid.Children.Add(new TextBlock
        {
            Text = BlackjackRules.RankName(card.Rank) + "\n" + BlackjackRules.SuitSymbol(card.Suit), FontSize = large ? 12 : 10, FontWeight = FontWeights.Bold,
            Foreground = color, LineHeight = large ? 12 : 10, LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(3, 2, 0, 0),
        });
        grid.Children.Add(new TextBlock
        {
            Text = BlackjackRules.SuitSymbol(card.Suit), FontSize = large ? 26 : 20, Foreground = color,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 8, 0, 0),
        });
        return new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(2), BorderBrush = Ink,
            Background = Paper, Child = grid, Margin = margin, Effect = shadow, ToolTip = BlackjackRules.Name(card),
        };
    }

    private static Border CardBack() => new()
    {
        Width = 66, Height = 96, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(3), BorderBrush = Cream,
        Background = WishBack,
        Child = new TextBlock { Text = "☕", FontSize = 28, Foreground = Cream, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 2, BlurRadius = 0, Opacity = 0.35 },
    };

    private static SolidColorBrush Frozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    /// <summary>Ein Platz am Tisch: kleiner Avatar, Name, Kartenzahl; gelb umrandet, wer dran ist.</summary>
    private sealed class SeatChip
    {
        private readonly AvatarView _avatar;
        private readonly TextBlock _name, _info;
        private readonly Border _frame;
        public Button Catch { get; } = new() { Content = "Erwischt!", FontSize = 10, Margin = new Thickness(0, 2, 0, 0), ToolTip = "Hat „Letzte Bohne!“ vergessen – 2 Strafkarten!" };
        public FrameworkElement Root => _frame;

        public SeatChip(TableSeat seat, bool me)
        {
            _avatar = new AvatarView
            {
                Recipe = seat.Avatar?.Sanitize() ?? new AvatarRecipe(),
                Animation = "idle",
                Loop = true,
                HorizontalAlignment = HorizontalAlignment.Center,
                // AvatarView ist ~160 DIP groß; am Tisch reicht ein Drittel (verkleinern schneidet nichts ab)
                LayoutTransform = new ScaleTransform(0.4, 0.4),
            };
            _name = new TextBlock { FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 110 };
            _info = new TextBlock { FontSize = 11, Foreground = Muted, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 110 };
            var panel = new StackPanel();
            panel.Children.Add(_avatar);
            panel.Children.Add(_name);
            panel.Children.Add(_info);
            panel.Children.Add(Catch);
            _frame = new Border
            {
                Child = panel, Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(4), Width = 122,
                BorderThickness = new Thickness(3), CornerRadius = new CornerRadius(4),
                Background = me ? Frozen(0xEA, 0xD9, 0xBD) : Brushes.Transparent,
            };
        }

        public void Update(CardTableView v, TableSeat seat, string me, bool closed)
        {
            var isMe = CardTexts.IsMe(seat.UserId, me);
            var onTurn = v.Phase == TablePhase.Playing && v.CurrentId is { } c && CardTexts.IsMe(c, seat.UserId);
            _name.Text = isMe ? $"{seat.DisplayName} (du)" : seat.DisplayName;
            _info.Text = CardTexts.SeatInfo(v, seat);
            _info.Foreground = seat.Called ? Accent : Muted;
            _frame.BorderBrush = onTurn ? Turn : Brushes.Transparent;
            _frame.Opacity = v.Phase == TablePhase.Lobby && !seat.Joined ? 0.55 : 1;
            Show(Catch, !closed && v.Phase == TablePhase.Playing && seat.Catchable && !isMe);
            var result = v.Blackjack is { RoundOver: true } ? CardTexts.Hand(v, seat.UserId)?.Result
                : v.TicTacToe is { RoundOver: true, RoundWinnerId: { } rw } ? (CardTexts.IsMe(rw, seat.UserId) ? 1 : -1)
                : v.Durak is { LoserId: { } loser } ? (CardTexts.IsMe(loser, seat.UserId) ? -1 : 1)
                : null;
            var anim = v.Durak is null && v.Phase == TablePhase.Finished && v.WinnerId is { } w
                ? (CardTexts.IsMe(w, seat.UserId) ? "dance" : "sad")
                : result > 0 ? "happy"
                : result < 0 ? "sad"
                : seat.Called ? "happy" : "idle";
            if (_avatar.Animation != anim) _avatar.Animation = anim;
        }
    }
}
