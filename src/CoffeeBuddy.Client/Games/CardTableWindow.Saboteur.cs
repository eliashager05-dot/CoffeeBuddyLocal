using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// „Saboteur in der Rösterei“ im Tischfenster: die Rösterei als Pixel-Art von schräg oben (Böden, Wände mit
/// Vorderseite, Möbel), alle mit ihrem eigenen Avatar, eine Kamera, die mir folgt, Dunkelheit außerhalb meiner Sicht;
/// rechts Übersichtskarte, Aufgaben und Knöpfe; in der Krisensitzung statt der Map die Abstimmung mit Chat.
/// Laufen mit WASD oder Pfeiltasten, E benutzen, Q koffeinfrei machen, R melden.
/// </summary>
public sealed partial class CardTableWindow
{
    private const double P = SaboteurArt.P;
    private const double ViewWidth = 860, ViewHeight = 500;
    private const double SidebarWidth = 210;
    private const int MiniScale = 4;
    private static readonly TimeSpan Glide = SaboteurRules.Tick + TimeSpan.FromMilliseconds(20);

    private bool _sabBuilt;
    private readonly Grid _sab = new() { Margin = new Thickness(0, 4, 0, 6), Visibility = Visibility.Collapsed };
    private readonly Grid _sabPlay = new();
    private readonly Canvas _world = new() { Width = SaboteurArt.MapWidth, Height = SaboteurArt.MapHeight };
    private readonly TranslateTransform _camera = new();
    private readonly Rectangle _fog = new() { Width = ViewWidth, Height = ViewHeight, IsHitTestVisible = false };
    private readonly RadialGradientBrush _fogMask = new() { MappingMode = BrushMappingMode.Absolute };
    private readonly Dictionary<int, Image> _stationViews = [];
    private readonly Dictionary<int, int> _stationTops = [];
    private Image? _bellView;
    private readonly Rectangle _ventGlow = new() { Width = P, Height = P, Stroke = Brushes.Gold, StrokeThickness = 2, RadiusX = 3, RadiusY = 3, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Canvas _taskMarks = new() { IsHitTestVisible = false };
    private readonly Dictionary<string, Actor> _actors = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _walkCheck = new() { Interval = TimeSpan.FromMilliseconds(120) };

    // Seitenleiste
    private readonly Canvas _miniDots = new() { IsHitTestVisible = false };
    private readonly Ellipse _miniMe = new() { Width = 7, Height = 7, Fill = Brushes.White, Stroke = Brushes.Black, StrokeThickness = 1.5 };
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
    private readonly ScrollViewer _chatScroll = new() { Height = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBox _chatInput = new() { MaxLength = SaboteurRules.MaxChatLength, Margin = new Thickness(0, 6, 6, 0), MinWidth = 300 };
    private readonly Button _chatSend = new() { Content = "Senden", Margin = new Thickness(0, 6, 0, 0) };

    private readonly HashSet<Key> _keys = [];
    private (int Dx, int Dy) _sentDirection;
    private bool _cameraPlaced;

    /// <summary>Eine Figur auf der Map: Avatar mit Namen und Schatten; merkt sich, ob sie gerade läuft.</summary>
    private sealed class Actor
    {
        public required Grid Root { get; init; }
        public required AvatarView Avatar { get; init; }
        public required TextBlock Name { get; init; }
        public double X = double.NaN, Y = double.NaN;
        public DateTime MovedAt;
        public bool Body;
    }

    private static Button SideButton(string text) => new() { Content = text, Margin = new Thickness(0, 0, 0, 6), HorizontalAlignment = HorizontalAlignment.Stretch };

    private void BuildSaboteur(Panel card)
    {
        _sabBuilt = true;
        Width = ViewWidth + SidebarWidth + 12 + 30 + 36 + 16;

        // --- Welt: Map-Bild, Möbel, Stationen (nach Tiefe sortiert), Figuren kommen dazu ---
        var map = new Image { Source = ToBitmap(SaboteurArt.Map()), Width = SaboteurArt.MapWidth, Height = SaboteurArt.MapHeight };
        RenderOptions.SetBitmapScalingMode(map, BitmapScalingMode.NearestNeighbor);
        Panel.SetZIndex(map, int.MinValue);
        _world.Children.Add(map);
        foreach (var st in SaboteurMap.Stations)
        {
            var art = SaboteurArt.Station(st.Id);
            _stationTops[st.Id] = art.TopRow();
            var img = Sprite(art, st.X, st.Y, CardTexts.TaskName(st.Id));
            _stationViews[st.Id] = img;
            _world.Children.Add(img);
        }
        foreach (var prop in SaboteurMap.Props)
        {
            var img = Sprite(SaboteurArt.Prop(prop.Kind), prop.X, prop.Y,
                prop.Kind == SaboteurPropKind.Bell ? "Glocke: Krisensitzung einberufen (einmal pro Person)" : null);
            if (!prop.Solid) Panel.SetZIndex(img, (int)((prop.Y + 0.4) * P));   // man läuft davor und dahinter vorbei
            if (prop.Kind == SaboteurPropKind.Bell) _bellView = img;
            _world.Children.Add(img);
        }
        Panel.SetZIndex(_ventGlow, int.MinValue + 1);
        _world.Children.Add(_ventGlow);
        Panel.SetZIndex(_taskMarks, int.MaxValue);
        _world.Children.Add(_taskMarks);
        _world.RenderTransform = _camera;

        _fogMask.GradientStops.Add(new GradientStop(Colors.Transparent, 0));
        _fogMask.GradientStops.Add(new GradientStop(Colors.Transparent, 0.78));
        _fogMask.GradientStops.Add(new GradientStop(Colors.Black, 1));
        _fog.Fill = new SolidColorBrush(Color.FromArgb(0xD2, 0x10, 0x0C, 0x16));
        _fog.OpacityMask = _fogMask;

        var viewport = new Grid { Width = ViewWidth, Height = ViewHeight, ClipToBounds = true, Background = Frozen(0x1C, 0x17, 0x20) };
        viewport.Children.Add(new Canvas { Children = { _world } });
        viewport.Children.Add(_fog);
        var mapFrame = new Border { BorderBrush = Ink, BorderThickness = new Thickness(3), Child = viewport, VerticalAlignment = VerticalAlignment.Top };

        // --- Seitenleiste ---
        var side = new StackPanel { Width = SidebarWidth, Margin = new Thickness(12, 0, 0, 0) };
        var mini = new Image { Source = ToBitmap(SaboteurArt.Minimap(MiniScale)), Width = SaboteurMap.Width * MiniScale, Height = SaboteurMap.Height * MiniScale };
        RenderOptions.SetBitmapScalingMode(mini, BitmapScalingMode.NearestNeighbor);
        _miniDots.Children.Add(_miniMe);
        side.Children.Add(new Border
        {
            BorderBrush = Ink, BorderThickness = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 8),
            Child = new Grid { Children = { mini, _miniDots } },
        });
        side.Children.Add(_role);
        side.Children.Add(new TextBlock { Text = "TEAM-FORTSCHRITT", Style = (Style)Resources["Heading"] });
        _progressFill.Background = Win;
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
            Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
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
        var left = new StackPanel { Width = 400, Margin = new Thickness(0, 0, 18, 0) };
        left.Children.Add(_meetingHead);
        left.Children.Add(_meetingInfo);
        left.Children.Add(_voteList);
        left.Children.Add(_skipVote);
        _skipVote.Click += (_, _) => Fire(new SaboteurMove(SaboteurAction.Vote));
        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = "WER WAR'S?", Style = (Style)Resources["Heading"] });
        _chatScroll.Content = _chatLines;
        right.Children.Add(new Border { BorderBrush = Ink, BorderThickness = new Thickness(2), Background = Paper, Padding = new Thickness(6), Child = _chatScroll, Width = 560 });
        var input = new DockPanel();
        DockPanel.SetDock(_chatSend, Dock.Right);
        input.Children.Add(_chatSend);
        input.Children.Add(_chatInput);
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
        _walkCheck.Tick += (_, _) => StopIdleWalkers();
        _walkCheck.Start();
        Closed += (_, _) => _walkCheck.Stop();
    }

    private static BitmapSource ToBitmap(PixelImage img)
    {
        var bmp = BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, img.ToBgra(), img.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Möbel/Station: unten bündig mit ihrer Kachel, nach Tiefe sortiert (wer davor steht, verdeckt sie).</summary>
    private static Image Sprite(PixelImage art, int x, int y, string? tip)
    {
        var img = new Image { Source = ToBitmap(art), Width = art.Width, Height = art.Height, ToolTip = tip };
        RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.NearestNeighbor);
        Canvas.SetLeft(img, x * P);
        Canvas.SetTop(img, (y + 1) * P - art.Height);
        Panel.SetZIndex(img, (int)((y + 1) * P) - 1);
        return img;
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
        if (meeting)
        {
            _cameraPlaced = false;   // nach der Sitzung stehen alle woanders: Kamera springt
            RenderMeeting(v, s);
        }
        else RenderMap(v, s);
    }

    private void RenderMap(CardTableView v, SaboteurView s)
    {
        var me = s.Players.FirstOrDefault(p => CardTexts.IsMe(p.UserId, _me));
        var ghost = me is null || me.Asleep;
        var over = s.Phase == SaboteurPhase.Over;
        var roaming = s.Phase == SaboteurPhase.Roaming && !_closed && v.Phase == TablePhase.Playing;

        // Kamera folgt mir (am Rand bleibt sie stehen)
        var (fx, fy) = me is null ? (SaboteurMap.Spawn.X, SaboteurMap.Spawn.Y) : (me.X, me.Y);
        var camX = Math.Clamp(fx * P - ViewWidth / 2, 0, SaboteurArt.MapWidth - ViewWidth);
        var camY = Math.Clamp(fy * P - 20 - ViewHeight / 2, 0, SaboteurArt.MapHeight - ViewHeight);
        var jump = !_cameraPlaced || Math.Abs(-_camera.X - camX) > 3 * P || Math.Abs(-_camera.Y - camY) > 3 * P;
        Animate(_camera, TranslateTransform.XProperty, -camX, jump);
        Animate(_camera, TranslateTransform.YProperty, -camY, jump);
        _cameraPlaced = true;

        // Dunkelheit außerhalb meiner Sicht; Geister und das Spielende sehen alles
        _fog.Visibility = ghost || over ? Visibility.Collapsed : Visibility.Visible;
        var vision = (s.IAmSaboteur ? SaboteurRules.SaboteurVision : SaboteurRules.CrewVision) * P;
        _fogMask.RadiusX = _fogMask.RadiusY = vision;
        var center = new Point(fx * P - camX, fy * P - 24 - camY);
        if (jump)
        {
            _fogMask.BeginAnimation(RadialGradientBrush.CenterProperty, null);
            _fogMask.BeginAnimation(RadialGradientBrush.GradientOriginProperty, null);
            _fogMask.Center = _fogMask.GradientOrigin = center;
        }
        else
        {
            _fogMask.BeginAnimation(RadialGradientBrush.CenterProperty, new PointAnimation(center, Glide));
            _fogMask.BeginAnimation(RadialGradientBrush.GradientOriginProperty, new PointAnimation(center, Glide));
        }

        // Figuren und Schlafende
        var avatars = v.Seats.ToDictionary(x => x.UserId, x => x.Avatar, StringComparer.OrdinalIgnoreCase);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var body in s.Bodies)
        {
            var key = "body:" + body.UserId;
            wanted.Add(key);
            var actor = ActorFor(key, v, body.UserId, avatars, body: true);
            Place(actor, body.X, body.Y);
        }
        var target = roaming && me is not null ? SabotageTarget(s, me) : null;
        foreach (var p in s.Players)
        {
            wanted.Add(p.UserId);
            var actor = ActorFor(p.UserId, v, p.UserId, avatars, body: false);
            var mine = CardTexts.IsMe(p.UserId, _me);
            actor.Root.Opacity = p.Asleep ? 0.45 : mine && s.Vent is not null ? 0.35 : 1;
            actor.Name.Foreground = p.Saboteur ? Accent : mine ? Turn : Brushes.White;
            actor.Avatar.Effect = target is not null && target.UserId == p.UserId
                ? new DropShadowEffect { Color = Colors.Red, ShadowDepth = 0, BlurRadius = 10, Opacity = 1 } : null;
            Place(actor, p.X, p.Y);
        }
        foreach (var gone in _actors.Keys.Where(k => !wanted.Contains(k)).ToList())
        {
            _world.Children.Remove(_actors[gone].Root);
            _actors.Remove(gone);
        }

        // Meine Aufgaben: „!“ über der Station, die nächste benutzbare leuchtet
        _taskMarks.Children.Clear();
        foreach (var task in s.Tasks.Where(t => !t.Done))
        {
            var st = SaboteurMap.Stations[task.Station];
            var mark = new TextBlock
            {
                Text = "!", FontSize = 20, FontWeight = FontWeights.Bold, Foreground = s.IAmSaboteur ? Muted : Turn,
                Effect = new DropShadowEffect { ShadowDepth = 1.5, BlurRadius = 0, Opacity = 1, Color = Colors.Black },
                RenderTransform = new TranslateTransform(),
            };
            Canvas.SetLeft(mark, st.X * P + 12);
            Canvas.SetTop(mark, (st.Y + 1) * P - SaboteurArt.SpriteHeight + _stationTops[st.Id] - 28);
            mark.RenderTransform.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(0, -5, TimeSpan.FromMilliseconds(450)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            _taskMarks.Children.Add(mark);
        }
        var use = roaming && me is not null ? UseTarget(s, me) : null;
        foreach (var (id, img) in _stationViews)
            img.Effect = use is { Action: SaboteurAction.Task, Station: var sid } && sid == id ? Glow() : null;
        if (_bellView is not null) _bellView.Effect = use?.Action == SaboteurAction.Bell ? Glow() : null;
        if (use is { Action: SaboteurAction.VentIn, Vent: { } vent })
        {
            Canvas.SetLeft(_ventGlow, SaboteurMap.Vents[vent].X * P);
            Canvas.SetTop(_ventGlow, SaboteurMap.Vents[vent].Y * P);
            _ventGlow.Visibility = Visibility.Visible;
        }
        else _ventGlow.Visibility = Visibility.Collapsed;

        // Übersichtskarte
        _miniDots.Children.Clear();
        foreach (var task in s.Tasks.Where(t => !t.Done))
        {
            var st = SaboteurMap.Stations[task.Station];
            _miniDots.Children.Add(PlaceMini(new Rectangle { Width = 4, Height = 4, Fill = s.IAmSaboteur ? Muted : Turn }, st.X + 0.5, st.Y + 0.5));
        }
        if (me is not null) _miniDots.Children.Add(PlaceMini(_miniMe, me.X, me.Y));

        RenderSidebar(v, s, me, use?.Action);
    }

    private static DropShadowEffect Glow() => new() { Color = Color.FromRgb(0xFF, 0xE0, 0x6A), ShadowDepth = 0, BlurRadius = 12, Opacity = 1 };

    private static UIElement PlaceMini(FrameworkElement e, double x, double y)
    {
        Canvas.SetLeft(e, x * MiniScale - e.Width / 2);
        Canvas.SetTop(e, y * MiniScale - e.Height / 2);
        return e;
    }

    private Actor ActorFor(string key, CardTableView v, string userId, Dictionary<string, AvatarRecipe?> avatars, bool body)
    {
        if (_actors.TryGetValue(key, out var actor)) return actor;
        var recipe = (avatars.GetValueOrDefault(userId) ?? new AvatarRecipe()).Sanitize();
        var avatar = new AvatarView { Recipe = recipe, Animation = "idle", Blink = body };
        var frame = new Viewbox { Width = 80, Height = 80, Child = avatar, Stretch = Stretch.Uniform };
        RenderOptions.SetBitmapScalingMode(frame, BitmapScalingMode.NearestNeighbor);
        var name = new TextBlock
        {
            Text = (body ? "💤 " : "") + CardTexts.NameOf(v, userId), FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 110,
            Effect = new DropShadowEffect { ShadowDepth = 1, BlurRadius = 0, Opacity = 1, Color = Colors.Black },
        };
        // 120 breit, 100 hoch: Name oben, Avatar darunter, die Füße liegen bei (60, 97)
        var root = new Grid { Width = 120, Height = 100, IsHitTestVisible = false };
        root.Children.Add(new Ellipse
        {
            Width = 30, Height = 9, Fill = new SolidColorBrush(Color.FromArgb(0x55, 0, 0, 0)),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 92, 0, 0),
        });
        frame.HorizontalAlignment = HorizontalAlignment.Center;
        frame.VerticalAlignment = VerticalAlignment.Top;
        frame.Margin = new Thickness(0, 20, 0, 0);
        if (body)
        {
            // liegt auf der Seite
            frame.RenderTransformOrigin = new Point(0.5, 0.8);
            frame.RenderTransform = new RotateTransform(-90);
            frame.Margin = new Thickness(0, 26, 0, 0);
            name.Margin = new Thickness(0, 30, 0, 0);
        }
        root.Children.Add(frame);
        root.Children.Add(name);
        actor = new Actor { Root = root, Avatar = avatar, Name = name, Body = body };
        _actors[key] = actor;
        _world.Children.Add(root);
        return actor;
    }

    /// <summary>Figur an ihre Stelle; kleine Schritte gleiten in einem Takt dorthin, Sprünge (Schacht, Sitzung) nicht.</summary>
    private static void Place(Actor actor, double x, double y)
    {
        var moved = !double.IsNaN(actor.X) && (Math.Abs(actor.X - x) > 0.01 || Math.Abs(actor.Y - y) > 0.01);
        var jump = double.IsNaN(actor.X) || Math.Abs(actor.X - x) > 3 || Math.Abs(actor.Y - y) > 3;
        if (!actor.Body && moved && !jump)
        {
            actor.MovedAt = DateTime.UtcNow;
            if (Math.Abs(x - actor.X) > 0.01) actor.Avatar.Mirrored = x < actor.X;
            actor.Avatar.Animation = "walk";
        }
        actor.X = x;
        actor.Y = y;
        Panel.SetZIndex(actor.Root, (int)(y * P));
        Animate(actor.Root, Canvas.LeftProperty, x * P - 60, jump);
        Animate(actor.Root, Canvas.TopProperty, y * P - 97, jump);
    }

    /// <summary>Wer seit einem Moment nicht mehr weitergekommen ist, bleibt stehen.</summary>
    private void StopIdleWalkers()
    {
        var now = DateTime.UtcNow;
        foreach (var actor in _actors.Values)
            if (actor.Avatar.Animation == "walk" && now - actor.MovedAt > TimeSpan.FromMilliseconds(260))
                actor.Avatar.Animation = "idle";
    }

    private static void Animate(DependencyObject target, DependencyProperty property, double to, bool jump)
    {
        var animatable = (IAnimatable)target;
        if (jump)
        {
            animatable.BeginAnimation(property, null);
            target.SetValue(property, to);
            return;
        }
        animatable.BeginAnimation(property, new DoubleAnimation(to, Glide));
    }

    private void RenderSidebar(CardTableView v, SaboteurView s, SaboteurPlayer? me, SaboteurAction? use)
    {
        var asleep = me is null || me.Asleep;
        _role.Text = s.IAmSaboteur ? "🕵️ Du bist SABOTEUR" : "☕ Du gehörst zum TEAM";
        _role.Foreground = s.IAmSaboteur ? Accent : Ink;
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
            row.Children.Add(Head(seat.Avatar, asleep));
            var received = s.Voted.Count(x => x.Value != "?" && CardTexts.IsMe(x.Value, seat.UserId));
            var status = asleep ? "😴" : s.Voted.Keys.Any(k => CardTexts.IsMe(k, seat.UserId)) ? (result ? "" : "✓ hat abgestimmt") : "";
            if (result && received > 0) status = $"{received}× gewählt {status}";
            if (canVote && !asleep)
            {
                var b = new Button { Content = "Stimme", Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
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

    /// <summary>Nur der Kopf des Avatars (für die Abstimmungsliste).</summary>
    private static FrameworkElement Head(AvatarRecipe? recipe, bool asleep)
    {
        var avatar = new AvatarView { Recipe = (recipe ?? new AvatarRecipe()).Sanitize(), Animation = asleep ? "sad" : "idle", Loop = !asleep, Blink = asleep };
        var box = new Viewbox { Width = 60, Height = 60, Child = avatar };
        RenderOptions.SetBitmapScalingMode(box, BitmapScalingMode.NearestNeighbor);
        Canvas.SetLeft(box, -14);
        Canvas.SetTop(box, -6);
        return new Border
        {
            Width = 32, Height = 32, Margin = new Thickness(0, 0, 8, 0), BorderBrush = Ink, BorderThickness = new Thickness(2),
            Background = Paper, Opacity = asleep ? 0.5 : 1,
            Child = new Canvas { ClipToBounds = true, Children = { box } },
        };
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
        if (UseTarget(s, me) is { } use)
        {
            if (use.Action == SaboteurAction.Task) _sentDirection = (0, 0);   // eine Aufgabe hält mich an
            Fire(new SaboteurMove(use.Action));
        }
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

    /// <summary>„E“: Aufgabe vor Schacht vor Glocke – mit der Station bzw. dem Schacht, der leuchten soll.</summary>
    private static (SaboteurAction Action, int? Station, int? Vent)? UseTarget(SaboteurView s, SaboteurPlayer me)
    {
        if (s.Vent is not null) return null;
        if (!s.IAmSaboteur)
        {
            var station = s.Tasks.Where(t => !t.Done).Select(t => SaboteurMap.Stations[t.Station])
                .FirstOrDefault(st => Near(me, st.X + 0.5, st.Y + 0.5, SaboteurRules.UseRange));
            if (station is not null) return (SaboteurAction.Task, station.Id, null);
        }
        if (me.Asleep) return null;
        if (s.IAmSaboteur && SaboteurMap.Vents.FirstOrDefault(v => Near(me, v.X + 0.5, v.Y + 0.5, SaboteurRules.UseRange)) is { } vent)
            return (SaboteurAction.VentIn, null, vent.Id);
        if (s.BellLeft && Near(me, SaboteurMap.Bell.X + 0.5, SaboteurMap.Bell.Y + 0.5, SaboteurRules.UseRange + 0.5))
            return (SaboteurAction.Bell, null, null);
        return null;
    }

    private static SaboteurPlayer? SabotageTarget(SaboteurView s, SaboteurPlayer me) =>
        !s.IAmSaboteur || me.Asleep || s.Vent is not null ? null
            : s.Players.Where(p => !p.Asleep && !p.Saboteur && p.UserId != me.UserId && Near(me, p.X, p.Y, SaboteurRules.SabotageRange))
                .MinBy(p => SaboteurRules.Distance(me.X, me.Y, p.X, p.Y));

    private static bool SabotageReady(SaboteurView s) => s.SabotageReadyAt is not { } t || t <= DateTimeOffset.UtcNow;

    private static bool Near(SaboteurPlayer me, double x, double y, double range) => SaboteurRules.Distance(me.X, me.Y, x, y) <= range;

    /// <summary>Farben der Plätze (für die Namen im Chat), soweit bekannt.</summary>
    private static Dictionary<string, int> SeatColors(CardTableView v)
    {
        // Farben vergibt der Server in Sitzreihenfolge beim Start
        var colors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < v.Seats.Count; i++) colors[v.Seats[i].UserId] = i % SaboteurRules.Colors.Count;
        if (v.Saboteur is { } s)
            foreach (var p in s.Players) colors[p.UserId] = p.Color;
        return colors;
    }

    private static SolidColorBrush Rgb(uint rgb) => Frozen((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
}
