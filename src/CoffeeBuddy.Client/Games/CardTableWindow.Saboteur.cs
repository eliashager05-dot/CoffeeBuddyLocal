using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// „Saboteur in der Rösterei“ im Tischfenster: die Map (Räume, Gänge, Stationen, Lüftungsschächte, Glocke), alle
/// Figuren, die ich sehe (sanft animiert zwischen den Takten des Servers), Nebel außerhalb meiner Sicht, Aufgaben und
/// Knöpfe; in der Krisensitzung statt der Map die Abstimmung mit Chat. Laufen mit WASD oder Pfeiltasten, E benutzen,
/// Q koffeinfrei machen, R melden.
/// </summary>
public sealed partial class CardTableWindow
{
    private const double Tile = 16;
    private const double SidebarWidth = 210;

    private bool _sabBuilt;
    private readonly Grid _sab = new() { Margin = new Thickness(0, 4, 0, 6), Visibility = Visibility.Collapsed };
    private readonly Grid _sabPlay = new();
    private readonly Canvas _map = new() { Width = SaboteurMap.Width * Tile, Height = SaboteurMap.Height * Tile, ClipToBounds = true };
    private readonly Canvas _markers = new();
    private readonly Canvas _actors = new();
    private readonly Rectangle _fog = new() { Width = SaboteurMap.Width * Tile, Height = SaboteurMap.Height * Tile, IsHitTestVisible = false };
    private readonly RadialGradientBrush _fogMask = new() { MappingMode = BrushMappingMode.Absolute };
    private readonly Dictionary<string, FrameworkElement> _actorViews = new(StringComparer.OrdinalIgnoreCase);

    // Seitenleiste
    private readonly TextBlock _role = new() { FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
    private readonly Border _progressFill = new() { HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly TextBlock _progressText = new() { FontSize = 11, Foreground = Muted };
    private readonly StackPanel _taskList = new() { Margin = new Thickness(0, 2, 0, 8) };
    private readonly TextBlock _taskTimer = new() { FontWeight = FontWeights.Bold, Foreground = Accent, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _sabActions = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button _useBtn = SideButton("Benutzen (E)");
    private readonly Button _reportBtn = SideButton("😴 Melden (R)");
    private readonly Button _sabotageBtn = SideButton("☕ Koffeinfrei (Q)");
    private readonly Button _ventOutBtn = SideButton("Raus aus dem Schacht");
    private readonly StackPanel _ventTargets = new();

    // Krisensitzung
    private readonly Grid _meeting = new() { Visibility = Visibility.Collapsed };
    private readonly TextBlock _meetingHead = new() { FontSize = 18, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _meetingInfo = new() { TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 0, 0, 8) };
    private readonly StackPanel _voteList = new();
    private readonly Button _skipVote = new() { Content = "Überspringen", Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly StackPanel _chatLines = new();
    private readonly ScrollViewer _chatScroll = new() { Height = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _chatInput = new() { MaxLength = SaboteurRules.MaxChatLength, Margin = new Thickness(0, 6, 6, 0), MinWidth = 260 };
    private readonly Button _chatSend = new() { Content = "Senden", Margin = new Thickness(0, 6, 0, 0) };

    private readonly HashSet<Key> _keys = [];
    private (int Dx, int Dy) _sentDirection;

    private static Button SideButton(string text) => new() { Content = text, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Stretch };

    private void BuildSaboteur(Panel card)
    {
        _sabBuilt = true;
        Width = SaboteurMap.Width * Tile + SidebarWidth + 36 + 30 + 16 + 16;

        // --- Map ---
        _map.Children.Add(new Rectangle { Width = _map.Width, Height = _map.Height, Fill = WishBack });
        foreach (var hall in SaboteurMap.Halls)
            _map.Children.Add(Place(new Rectangle { Width = hall.W * Tile, Height = hall.H * Tile, Fill = Frozen(0x8C, 0x7C, 0x6C) }, hall.X, hall.Y));
        foreach (var room in SaboteurMap.Rooms)
        {
            _map.Children.Add(Place(new Rectangle
            {
                Width = room.W * Tile, Height = room.H * Tile, Fill = Rgb(room.Color), Stroke = Frozen(0x3A, 0x2A, 0x2E), StrokeThickness = 2,
            }, room.X, room.Y));
            _map.Children.Add(Place(new TextBlock
            {
                Text = room.Name.ToUpperInvariant(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Ink, Opacity = 0.55,
                Margin = new Thickness(4, 2, 0, 0),
            }, room.X, room.Y));
        }
        foreach (var station in SaboteurMap.Stations)
            _map.Children.Add(Place(new Border
            {
                Width = Tile - 2, Height = Tile - 2, Margin = new Thickness(1), CornerRadius = new CornerRadius(2),
                Background = Frozen(0x6B, 0x5B, 0x4B), BorderBrush = Ink, BorderThickness = new Thickness(1), ToolTip = CardTexts.TaskName(station.Id),
            }, station.X, station.Y));
        foreach (var vent in SaboteurMap.Vents)
            _map.Children.Add(Place(new Border
            {
                Width = Tile, Height = Tile, Background = Frozen(0x4A, 0x4A, 0x50), BorderBrush = Ink, BorderThickness = new Thickness(1),
                ToolTip = $"Lüftungsschacht ({vent.Room})",
                Child = new TextBlock { Text = "≡", FontSize = 13, Foreground = Frozen(0xB0, 0xB0, 0xB8), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -3, 0, 0) },
            }, vent.X, vent.Y));
        _map.Children.Add(Place(new TextBlock
        {
            Text = "🔔", FontSize = 14, ToolTip = "Glocke: Krisensitzung einberufen (einmal pro Person)",
        }, SaboteurMap.Bell.X, SaboteurMap.Bell.Y));
        _map.Children.Add(_markers);
        _fogMask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        _fogMask.GradientStops.Add(new GradientStop(Colors.Transparent, 0.8));
        _fogMask.GradientStops.Add(new GradientStop(Colors.Black, 1));
        _fog.Fill = new SolidColorBrush(Color.FromArgb(0xC8, 0x14, 0x10, 0x18));
        _fog.OpacityMask = _fogMask;
        _map.Children.Add(_fog);
        _map.Children.Add(_actors);
        var mapFrame = new Border { BorderBrush = Ink, BorderThickness = new Thickness(3), Child = _map, VerticalAlignment = VerticalAlignment.Top };

        // --- Seitenleiste ---
        var side = new StackPanel { Width = SidebarWidth, Margin = new Thickness(12, 0, 0, 0) };
        side.Children.Add(_role);
        side.Children.Add(new TextBlock { Text = "TEAM-FORTSCHRITT", Style = (Style)Resources["Heading"] });
        _progressFill.Background = Frozen(0x4E, 0x8A, 0x3A);
        side.Children.Add(new Border
        {
            Height = 14, BorderBrush = Ink, BorderThickness = new Thickness(2), Background = Paper,
            Child = new Grid { Children = { _progressFill } },
        });
        side.Children.Add(_progressText);
        side.Children.Add(new TextBlock { Text = "DEINE AUFGABEN", Style = (Style)Resources["Heading"], Margin = new Thickness(0, 10, 0, 0) });
        side.Children.Add(_taskList);
        side.Children.Add(_taskTimer);
        _useBtn.Style = (Style)Resources["PrimaryButton"];
        foreach (var b in new UIElement[] { _useBtn, _reportBtn, _sabotageBtn, _ventTargets, _ventOutBtn }) _sabActions.Children.Add(b);
        side.Children.Add(_sabActions);
        side.Children.Add(new TextBlock
        {
            Text = "Laufen: WASD oder Pfeiltasten\nE benutzen · R melden · Q koffeinfrei", FontSize = 11, Foreground = Muted,
            Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap,
        });

        _sabPlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _sabPlay.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _sabPlay.Children.Add(mapFrame);
        Grid.SetColumn(side, 1);
        _sabPlay.Children.Add(side);

        _useBtn.Click += (_, _) => Use();
        _reportBtn.Click += (_, _) => Fire(new SaboteurMove(SaboteurAction.Report));
        _sabotageBtn.Click += (_, _) => Sabotage();
        _ventOutBtn.Click += (_, _) => Fire(new SaboteurMove(SaboteurAction.VentOut));

        // --- Krisensitzung ---
        var left = new StackPanel { Width = 360, Margin = new Thickness(0, 0, 18, 0) };
        left.Children.Add(_meetingHead);
        left.Children.Add(_meetingInfo);
        left.Children.Add(_voteList);
        left.Children.Add(_skipVote);
        _skipVote.Click += (_, _) => Fire(new SaboteurMove(SaboteurAction.Vote));
        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = "WER WAR'S?", Style = (Style)Resources["Heading"] });
        _chatScroll.Content = _chatLines;
        right.Children.Add(new Border { BorderBrush = Ink, BorderThickness = new Thickness(2), Background = Paper, Padding = new Thickness(6), Child = _chatScroll, Width = 400 });
        var input = new StackPanel { Orientation = Orientation.Horizontal };
        input.Children.Add(_chatInput);
        input.Children.Add(_chatSend);
        right.Children.Add(input);
        _chatSend.Click += (_, _) => SendChat();
        _chatInput.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            SendChat();
        };
        _meeting.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _meeting.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _meeting.Children.Add(left);
        Grid.SetColumn(right, 1);
        _meeting.Children.Add(right);

        _sab.Children.Add(_sabPlay);
        _sab.Children.Add(_meeting);
        card.Children.Add(_sab);

        PreviewKeyDown += (_, e) => OnKey(e, down: true);
        PreviewKeyUp += (_, e) => OnKey(e, down: false);
        Deactivated += (_, _) =>
        {
            _keys.Clear();
            SendDirection();
        };
    }

    // ---------- Darstellung ----------

    private void RenderSaboteur(CardTableView v)
    {
        if (!_sabBuilt) return;
        var playing = v.Phase != TablePhase.Lobby && v.Saboteur is not null;
        Show(_sab, playing);
        if (v.Saboteur is not { } s || !playing) return;
        Show(_seats, v.Phase == TablePhase.Finished);

        var meeting = s.Phase is SaboteurPhase.Meeting or SaboteurPhase.Result;
        Show(_sabPlay, !meeting);
        Show(_meeting, meeting);
        if (s.Phase != SaboteurPhase.Roaming)
        {
            _keys.Clear();
            _sentDirection = (0, 0);
        }
        if (meeting) RenderMeeting(v, s);
        else RenderMap(v, s);
    }

    private void RenderMap(CardTableView v, SaboteurView s)
    {
        var me = s.Players.FirstOrDefault(p => CardTexts.IsMe(p.UserId, _me));
        var ghost = me is null || me.Asleep;

        // Nebel: rund um mich frei, sonst dunkel; Geister und das Spielende sehen alles
        var vision = (s.IAmSaboteur ? SaboteurRules.SaboteurVision : SaboteurRules.CrewVision) * Tile;
        _fog.Visibility = ghost || s.Phase == SaboteurPhase.Over ? Visibility.Collapsed : Visibility.Visible;
        if (me is not null)
        {
            var center = new Point(me.X * Tile, me.Y * Tile);
            _fogMask.Center = _fogMask.GradientOrigin = center;
            _fogMask.RadiusX = _fogMask.RadiusY = vision;
        }

        // Meine Aufgaben als Marker auf der Map
        _markers.Children.Clear();
        foreach (var task in s.Tasks)
        {
            var station = SaboteurMap.Stations[task.Station];
            _markers.Children.Add(Place(new TextBlock
            {
                Text = task.Done ? "✓" : "!", FontSize = 13, FontWeight = FontWeights.Bold,
                Foreground = task.Done ? Win : s.IAmSaboteur ? Muted : Turn,
                Margin = new Thickness(4, -14, 0, 0), IsHitTestVisible = false,
            }, station.X, station.Y));
        }

        // Figuren und Schlafende
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var body in s.Bodies)
        {
            var key = "body:" + body.UserId;
            wanted.Add(key);
            if (!_actorViews.TryGetValue(key, out var element))
            {
                element = BodyView(v, body);
                _actorViews[key] = element;
                _actors.Children.Add(element);
            }
            MoveTo(element, body.X, body.Y, animate: false);
        }
        foreach (var p in s.Players)
        {
            var key = p.UserId;
            wanted.Add(key);
            if (!_actorViews.TryGetValue(key, out var element))
            {
                element = ActorView(v, p);
                _actorViews[key] = element;
                _actors.Children.Add(element);
            }
            element.Opacity = p.Asleep ? 0.45 : 1;
            if (element is FrameworkElement { Tag: TextBlock name })
                name.Foreground = p.Saboteur ? Accent : Brushes.White;
            MoveTo(element, p.X, p.Y, animate: true);
        }
        foreach (var gone in _actorViews.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _actors.Children.Remove(_actorViews[gone]);
            _actorViews.Remove(gone);
        }

        RenderSidebar(v, s, me);
    }

    private void RenderSidebar(CardTableView v, SaboteurView s, SaboteurPlayer? me)
    {
        var asleep = me is null || me.Asleep;
        _role.Text = s.IAmSaboteur ? "🕵️ Du bist SABOTEUR" : "☕ Du gehörst zum TEAM";
        _role.Foreground = s.IAmSaboteur ? Accent : Ink;
        if (me is not null) _role.Text += $" ({CardTexts.ColorName(me.Color)})";
        if (asleep) _role.Text += " – 😴 eingeschlafen";
        _progressFill.Width = Math.Max(0, (SidebarWidth - 4) * s.Progress);
        _progressText.Text = $"{Math.Round(s.Progress * 100)} % erledigt";

        _taskList.Children.Clear();
        if (s.IAmSaboteur)
            _taskList.Children.Add(new TextBlock { Text = "(nur Tarnung – zählt nicht)", FontSize = 11, Foreground = Muted });
        foreach (var task in s.Tasks)
            _taskList.Children.Add(new TextBlock
            {
                Text = (task.Done ? "✓ " : "• ") + CardTexts.TaskName(task.Station), FontSize = 11, TextWrapping = TextWrapping.Wrap,
                Foreground = task.Done ? Win : Ink, TextDecorations = task.Done ? TextDecorations.Strikethrough : null,
            });

        // Knöpfe je nach dem, was in der Nähe ist
        var roaming = s.Phase == SaboteurPhase.Roaming && !_closed && v.Phase == TablePhase.Playing;
        var use = roaming && me is not null ? UseTarget(s, me) : null;
        Show(_useBtn, use is not null && s.Vent is null);
        _useBtn.Content = use switch
        {
            SaboteurAction.Task => "Aufgabe erledigen (E)",
            SaboteurAction.VentIn => "🕳️ In die Lüftung (E)",
            SaboteurAction.Bell => "🔔 Glocke läuten (E)",
            _ => "Benutzen (E)",
        };
        Show(_reportBtn, roaming && !asleep && s.Vent is null && me is not null && s.Bodies.Any(b => Near(me, b.X, b.Y, SaboteurRules.ReportRange)));
        Show(_sabotageBtn, roaming && s.IAmSaboteur && !asleep && s.Vent is null);
        _sabotageBtn.IsEnabled = me is not null && SabotageTarget(s, me) is not null && SabotageReady(s);

        _ventTargets.Children.Clear();
        Show(_ventOutBtn, roaming && s.Vent is not null);
        if (roaming && s.Vent is { } inVent)
        {
            var from = SaboteurMap.Vents[inVent];
            foreach (var to in SaboteurMap.Vents.Where(x => x.Group == from.Group && x.Id != from.Id))
            {
                var b = SideButton($"→ {to.Room}");
                var id = to.Id;
                b.Click += (_, _) => Fire(new SaboteurMove(SaboteurAction.VentTo, Vent: id));
                _ventTargets.Children.Add(b);
            }
        }
    }

    private void RenderMeeting(CardTableView v, SaboteurView s)
    {
        var result = s.Phase == SaboteurPhase.Result;
        _meetingHead.Text = result ? "🗳️ ERGEBNIS" : "🚨 KRISENSITZUNG";
        _meetingInfo.Text = result
            ? string.Join("\n", CardTexts.VoteLines(v).Prepend(v.Log))
            : s.Found is { } found
                ? $"{CardTexts.NameOf(v, s.CalledBy)} hat {CardTexts.NameOf(v, found)} schlafend gefunden. Wer war's?"
                : $"{CardTexts.NameOf(v, s.CalledBy)} hat die Glocke geläutet. Wer verhält sich verdächtig?";

        var meAwake = !s.Asleep.Any(a => CardTexts.IsMe(a, _me));
        var canVote = !result && meAwake && s.MyVote is null && !_closed && v.Phase == TablePhase.Playing;
        var colors = SeatColors(v);
        _voteList.Children.Clear();
        foreach (var seat in v.Seats)
        {
            var asleep = s.Asleep.Any(a => CardTexts.IsMe(a, seat.UserId));
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 4), LastChildFill = true };
            row.Children.Add(new Ellipse
            {
                Width = 14, Height = 14, Margin = new Thickness(0, 0, 8, 0), Stroke = Ink, StrokeThickness = 1.5,
                Fill = colors.TryGetValue(seat.UserId, out var c) ? Rgb(SaboteurRules.Colors[c]) : Muted,
            });
            var received = s.Voted.Count(x => x.Value != "?" && CardTexts.IsMe(x.Value, seat.UserId));
            var status = asleep ? "😴" : s.Voted.Keys.Any(k => CardTexts.IsMe(k, seat.UserId)) ? (result ? "" : "✓ hat abgestimmt") : "";
            if (result && received > 0) status = $"{received}× gewählt {status}";
            if (canVote && !asleep)
            {
                var b = new Button { Content = "Stimme", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0) };
                var target = seat.UserId;
                b.Click += (_, _) => Fire(new SaboteurMove(SaboteurAction.Vote, Target: target));
                DockPanel.SetDock(b, Dock.Right);
                row.Children.Add(b);
            }
            if (s.MyVote is { Length: > 0 } my && CardTexts.IsMe(my, seat.UserId)) status = ("👉 deine Stimme " + status).Trim();
            row.Children.Add(new TextBlock
            {
                Text = $"{seat.DisplayName}{(CardTexts.IsMe(seat.UserId, _me) ? " (du)" : "")}  {status}",
                FontWeight = asleep ? FontWeights.Normal : FontWeights.Bold, Opacity = asleep ? 0.5 : 1,
                TextDecorations = asleep ? TextDecorations.Strikethrough : null, VerticalAlignment = VerticalAlignment.Center,
            });
            _voteList.Children.Add(row);
        }
        Show(_skipVote, canVote);
        _skipVote.Content = s.MyVote == "" ? "Übersprungen ✓" : "Überspringen";

        _chatLines.Children.Clear();
        foreach (var line in s.Chat)
        {
            var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) };
            tb.Inlines.Add(new System.Windows.Documents.Run(CardTexts.NameOf(v, line.UserId) + ": ")
            {
                FontWeight = FontWeights.Bold,
                Foreground = colors.TryGetValue(line.UserId, out var c) ? Rgb(SaboteurRules.Colors[c]) : Ink,
            });
            tb.Inlines.Add(new System.Windows.Documents.Run(line.Text));
            _chatLines.Children.Add(tb);
        }
        _chatScroll.ScrollToEnd();
        _chatInput.IsEnabled = _chatSend.IsEnabled = !result && meAwake && !_closed;
    }

    /// <summary>Countdowns (Sitzung, Aufgabe, Sabotage) – jede Sekunde.</summary>
    private void UpdateSaboteurClock()
    {
        if (!_sabBuilt || _view.Saboteur is not { } s) return;
        var now = DateTimeOffset.UtcNow;
        _taskTimer.Text = s.TaskUntil is { } until ? $"⏳ Aufgabe läuft … {Math.Max(0, Math.Ceiling((until - now).TotalSeconds))} s – stehen bleiben!" : "";
        if (s.SabotageReadyAt is { } ready && ready > now)
            _sabotageBtn.Content = $"☕ Koffeinfrei ({Math.Ceiling((ready - now).TotalSeconds)} s)";
        else
            _sabotageBtn.Content = "☕ Koffeinfrei (Q)";
        if (s.Phase is SaboteurPhase.Meeting or SaboteurPhase.Result && s.PhaseEndsAt is { } end)
            _meetingHead.Text = (s.Phase == SaboteurPhase.Result ? "🗳️ ERGEBNIS" : "🚨 KRISENSITZUNG") + $"  ({CardTexts.Remaining(end - now)})";
    }

    private FrameworkElement ActorView(CardTableView v, SaboteurPlayer p)
    {
        var me = CardTexts.IsMe(p.UserId, _me);
        var name = new TextBlock
        {
            Text = CardTexts.NameOf(v, p.UserId), FontSize = 9, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 76,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { ShadowDepth = 1, BlurRadius = 0, Opacity = 0.9 },
        };
        var figure = new Grid { Width = Tile, Height = Tile, HorizontalAlignment = HorizontalAlignment.Center };
        figure.Children.Add(new Ellipse { Fill = Rgb(SaboteurRules.Colors[p.Color]), Stroke = me ? Turn : Ink, StrokeThickness = me ? 2.5 : 1.5 });
        // kleiner Milchschaum-Klecks als „Gesicht“
        figure.Children.Add(new Ellipse { Width = 7, Height = 4, Fill = Cream, Margin = new Thickness(5, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top });
        var panel = new StackPanel { Width = 80, IsHitTestVisible = false, Tag = name };
        panel.Children.Add(name);
        panel.Children.Add(figure);
        return panel;
    }

    private static FrameworkElement BodyView(CardTableView v, SaboteurBody body)
    {
        var panel = new StackPanel { Width = 80, IsHitTestVisible = false };
        panel.Children.Add(new TextBlock { Text = "💤 " + CardTexts.NameOf(v, body.UserId), FontSize = 9, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center });
        panel.Children.Add(new Ellipse
        {
            Width = Tile, Height = Tile * 0.55, Fill = Rgb(SaboteurRules.Colors[body.Color]), Stroke = Ink, StrokeThickness = 1.5,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, Tile * 0.25, 0, 0),
        });
        return panel;
    }

    /// <summary>Figur an die Stelle setzen; kleine Schritte gleiten in einem Takt dorthin, Sprünge (Schacht, Sitzung) nicht.</summary>
    private static void MoveTo(FrameworkElement element, double x, double y, bool animate)
    {
        var left = x * Tile - 40;
        var top = y * Tile - 12 - Tile / 2;
        var currentLeft = Canvas.GetLeft(element);
        var currentTop = Canvas.GetTop(element);
        var jump = double.IsNaN(currentLeft) || Math.Abs(currentLeft - left) > 3 * Tile || Math.Abs(currentTop - top) > 3 * Tile;
        if (!animate || jump)
        {
            element.BeginAnimation(Canvas.LeftProperty, null);
            element.BeginAnimation(Canvas.TopProperty, null);
            Canvas.SetLeft(element, left);
            Canvas.SetTop(element, top);
            return;
        }
        var duration = SaboteurRules.Tick + TimeSpan.FromMilliseconds(20);
        element.BeginAnimation(Canvas.LeftProperty, new DoubleAnimation(left, duration));
        element.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(top, duration));
    }

    // ---------- Eingaben ----------

    private void OnKey(KeyEventArgs e, bool down)
    {
        if (_view.Saboteur is not { } s || _closed || e.OriginalSource is TextBox) return;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.W or Key.A or Key.S or Key.D or Key.Up or Key.Down or Key.Left or Key.Right)
        {
            e.Handled = true;   // sonst wandert der Fokus zwischen den Knöpfen
            if (down) _keys.Add(key);
            else _keys.Remove(key);
            SendDirection();
            return;
        }
        if (!down || e.IsRepeat || s.Phase != SaboteurPhase.Roaming) return;
        switch (key)
        {
            case Key.E:
                Use();
                e.Handled = true;
                break;
            case Key.Q:
                Sabotage();
                e.Handled = true;
                break;
            case Key.R:
                Fire(new SaboteurMove(SaboteurAction.Report));
                e.Handled = true;
                break;
        }
    }

    /// <summary>Gedrückte Tasten → Richtung; nur Änderungen gehen an den Server.</summary>
    private void SendDirection()
    {
        var dx = (_keys.Contains(Key.D) || _keys.Contains(Key.Right) ? 1 : 0) - (_keys.Contains(Key.A) || _keys.Contains(Key.Left) ? 1 : 0);
        var dy = (_keys.Contains(Key.S) || _keys.Contains(Key.Down) ? 1 : 0) - (_keys.Contains(Key.W) || _keys.Contains(Key.Up) ? 1 : 0);
        if (_view.Saboteur is not { Phase: SaboteurPhase.Roaming }) (dx, dy) = (0, 0);
        if ((dx, dy) == _sentDirection) return;
        _sentDirection = (dx, dy);
        Fire(new SaboteurMove(SaboteurAction.Move, dx, dy), quiet: true);
    }

    private void Use()
    {
        if (_view.Saboteur is not { } s || s.Players.FirstOrDefault(p => CardTexts.IsMe(p.UserId, _me)) is not { } me) return;
        if (UseTarget(s, me) is { } action) Fire(new SaboteurMove(action));
    }

    private void Sabotage()
    {
        if (_view.Saboteur is not { IAmSaboteur: true } s || s.Players.FirstOrDefault(p => CardTexts.IsMe(p.UserId, _me)) is not { } me) return;
        Fire(new SaboteurMove(SaboteurAction.Sabotage, Target: SabotageTarget(s, me)?.UserId));
    }

    private void SendChat()
    {
        var text = _chatInput.Text;
        _chatInput.Clear();
        Fire(new SaboteurMove(SaboteurAction.Chat, Text: text));
    }

    /// <summary>Zug abschicken, ohne andere Eingaben zu blockieren; Fehler erscheinen im Fenster (Laufen: still).</summary>
    private async void Fire(SaboteurMove move, bool quiet = false)
    {
        try
        {
            if (!quiet) _error.Text = "";
            await _tables.SaboteurAsync(_id, move);
        }
        catch (Exception ex)
        {
            if (!quiet && !_closed) _error.Text = RequestTexts.Error(ex);
        }
    }

    // ---------- Was ist in der Nähe? (der Server prüft es noch einmal) ----------

    /// <summary>„E“: Aufgabe vor Schacht vor Glocke.</summary>
    private static SaboteurAction? UseTarget(SaboteurView s, SaboteurPlayer me)
    {
        if (s.Vent is not null) return null;
        if (!s.IAmSaboteur && s.Tasks.Any(t => !t.Done && Near(me, SaboteurMap.Stations[t.Station].X + 0.5, SaboteurMap.Stations[t.Station].Y + 0.5, SaboteurRules.UseRange)))
            return SaboteurAction.Task;
        if (me.Asleep) return null;
        if (s.IAmSaboteur && SaboteurMap.Vents.Any(v => Near(me, v.X + 0.5, v.Y + 0.5, SaboteurRules.UseRange)))
            return SaboteurAction.VentIn;
        if (s.BellLeft && Near(me, SaboteurMap.Bell.X + 0.5, SaboteurMap.Bell.Y + 0.5, SaboteurRules.UseRange + 0.5))
            return SaboteurAction.Bell;
        return null;
    }

    private static SaboteurPlayer? SabotageTarget(SaboteurView s, SaboteurPlayer me) =>
        me.Asleep || s.Vent is not null ? null
            : s.Players.Where(p => !p.Asleep && !p.Saboteur && p.UserId != me.UserId && Near(me, p.X, p.Y, SaboteurRules.SabotageRange))
                .MinBy(p => SaboteurRules.Distance(me.X, me.Y, p.X, p.Y));

    private static bool SabotageReady(SaboteurView s) => s.SabotageReadyAt is not { } t || t <= DateTimeOffset.UtcNow;

    private static bool Near(SaboteurPlayer me, double x, double y, double range) => SaboteurRules.Distance(me.X, me.Y, x, y) <= range;

    /// <summary>Farben der Plätze, soweit bekannt (aus allem, was ich gerade sehe oder gesehen habe).</summary>
    private Dictionary<string, int> SeatColors(CardTableView v)
    {
        // Farben vergibt der Server in Sitzreihenfolge beim Start
        var colors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < v.Seats.Count; i++) colors[v.Seats[i].UserId] = i % SaboteurRules.Colors.Count;
        if (v.Saboteur is { } s)
            foreach (var p in s.Players) colors[p.UserId] = p.Color;
        return colors;
    }

    private static T Place<T>(T element, double x, double y) where T : UIElement
    {
        Canvas.SetLeft(element, x * Tile);
        Canvas.SetTop(element, y * Tile);
        return element;
    }

    private static SolidColorBrush Rgb(uint rgb) => Frozen((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
