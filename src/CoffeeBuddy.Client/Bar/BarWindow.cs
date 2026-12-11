using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Bar;

/// <summary>
/// Die Kaffeebar: alle, die gerade online sind, sitzen nebeneinander hinter einem langen Tresen, links steht der Barista an
/// der Siebträgermaschine. Unten bestellt man für sich, für jemanden (Platz anklicken) oder eine Runde für alle; das Glas
/// rutscht über den Tresen, und wer eins hat, nippt ab und zu daran.
/// </summary>
internal sealed class BarWindow : Window
{
    // Szene in DIP; ein Rig-Pixel = 2 DIP (wie AvatarView bei 100 %), damit die Figuren pixelscharf bleiben.
    private const double SceneHeight = 444, TableTop = 330, SeatWidth = 140, LeftPad = 210, RightPad = 70, MinSceneWidth = 860;
    private const double RigPixel = 2, AvatarSize = 160;
    /// <summary>Hüfthöhe der Figur (Rig-Pixel): so tief steckt sie hinter dem Tresen und „sitzt“.</summary>
    private const double Waist = 62;
    private const double AvatarTop = TableTop - Waist * RigPixel;
    private const double MachineX = 128, BaristaLeft = 18;
    private static readonly TimeSpan SipEvery = TimeSpan.FromSeconds(25);
    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);

    private static readonly Brush Ink = Frozen(0x3A, 0x2A, 0x2E);
    private static readonly Brush Cream = Frozen(0xF6, 0xEC, 0xD9);
    private static readonly Brush Paper = Frozen(0xFF, 0xF7, 0xE6);
    private static readonly Brush Accent = Frozen(0xC8, 0x50, 0x4A);
    private static readonly Brush Muted = Frozen(0x8A, 0x74, 0x68);
    private static readonly Brush Wall = Frozen(0x3B, 0x2B, 0x33);
    private static readonly Brush WallDark = Frozen(0x31, 0x24, 0x2B);
    private static readonly Brush Wood = Frozen(0x8A, 0x5A, 0x3A);
    private static readonly Brush WoodLight = Frozen(0xB0, 0x7A, 0x4A);
    private static readonly Brush WoodTop = Frozen(0xD4, 0x9A, 0x60);
    private static readonly Brush WoodDark = Frozen(0x5A, 0x3A, 0x2A);
    private static readonly Brush WoodLine = Frozen(0x4A, 0x2E, 0x22);
    private static readonly Brush Brass = Frozen(0xE2, 0xA8, 0x3A);
    private static readonly Brush BrassDark = Frozen(0xA8, 0x74, 0x24);
    private static readonly Brush Chrome = Frozen(0xC8, 0xCC, 0xD4);
    private static readonly Brush ChromeDark = Frozen(0x7A, 0x80, 0x8C);

    /// <summary>Der Barista: immer derselbe, mit Schürze und Fliege.</summary>
    private static readonly AvatarRecipe BaristaRecipe = new()
    {
        Name = BarTexts.Barista, Hair = "bun", Beard = "mustache", Top = "apron", Neck = "bowtie", Pants = "long", Item = "none",
        Colors = new AvatarColors { Hair = "#2e2a33", Top = "#ece6dc", Pants = "#2e2c36", Accent = "#3c3844" },
    };

    private readonly BarState _bar;
    private readonly BuddyDirectory _directory;
    private readonly SoundService? _sound;
    private readonly string _me;
    private readonly Random _random = new();

    private readonly Canvas _scene = new() { Height = SceneHeight, ClipToBounds = true };
    private readonly Canvas _back = new();
    private readonly Canvas _people = new();
    private readonly Canvas _front = new();
    private readonly Canvas _effects = new();
    private readonly AvatarView _barista = new() { Recipe = BaristaRecipe, Mirrored = true, ItemOverride = "none" };
    private readonly Dictionary<string, Seat> _seats = new(StringComparer.OrdinalIgnoreCase);
    private readonly WrapPanel _forChips = new();
    private readonly WrapPanel _drinks = new();
    private readonly TextBlock _log = new() { TextWrapping = TextWrapping.Wrap, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) };
    private readonly TextBlock _count = new() { FontWeight = FontWeights.Bold, Foreground = Accent, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private string _for;
    private IReadOnlyList<string> _order = [];
    private bool _closed;

    private sealed class Seat
    {
        public required string UserId { get; init; }
        public required AvatarView Avatar { get; init; }
        public required TextBlock Name { get; init; }
        public required TextBlock Status { get; init; }
        public required Ellipse Dot { get; init; }
        public required Border Plate { get; init; }
        public double Center { get; init; }
        public string? Drink { get; set; }
        public bool Busy { get; set; }
        /// <summary>Gläser auf dem Weg hierher: bis sie ankommen, bleibt die Hand, wie sie ist.</summary>
        public int Pending { get; set; }
        public DateTimeOffset LastSip { get; set; } = DateTimeOffset.UtcNow;
    }

    public BarWindow(BarState bar, BuddyDirectory directory, string me, SoundService? sound = null)
    {
        _bar = bar;
        _directory = directory;
        _sound = sound;
        _me = me;
        _for = me;
        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Theme));

        Title = $"Coffee Buddy – {BarTexts.Name}";
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Frozen(0x2B, 0x24, 0x33);
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;
        Foreground = Ink;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);

        _scene.Children.Add(_back);
        _scene.Children.Add(_people);
        _scene.Children.Add(_front);
        _scene.Children.Add(_effects);
        var frame = new Border
        {
            BorderBrush = Ink, BorderThickness = new Thickness(3), Background = Wall,
            Child = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = _scene },
        };

        var panel = new StackPanel();
        var forRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var forLabel = new TextBlock { Text = "Für:", FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 10, 0) };
        DockPanel.SetDock(forLabel, Dock.Left);
        DockPanel.SetDock(_count, Dock.Right);
        forRow.Children.Add(forLabel);
        forRow.Children.Add(_count);
        forRow.Children.Add(_forChips);
        panel.Children.Add(forRow);
        foreach (var drink in BarRules.Menu) _drinks.Children.Add(DrinkButton(drink));
        panel.Children.Add(_drinks);
        panel.Children.Add(_log);
        var card = new ContentControl { Content = panel, Margin = new Thickness(0, 12, 0, 0) };
        card.SetResourceReference(StyleProperty, "Card");

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(frame);
        root.Children.Add(card);
        Content = root;

        _bar.Served += OnServed;
        _bar.Changed += OnChanged;
        _directory.Changed += OnBuddies;
        _clock.Tick += (_, _) => Tick();
        _barista.ToolTip = BarTexts.Barista;
        _barista.Completed += (_, _) =>
        {
            _barista.Loop = true;
            _barista.Animation = "idle";
        };
        Loaded += (_, _) =>
        {
            _clock.Start();
            _ = _bar.RefreshAsync();
            if (_seats.TryGetValue(_me, out var mine)) Play(mine, "wave");
        };
        Closed += (_, _) =>
        {
            _closed = true;
            _clock.Stop();
            _bar.Served -= OnServed;
            _bar.Changed -= OnChanged;
            _directory.Changed -= OnBuddies;
        };
        Rebuild();
    }

    // ---------------------------------------------------------------- Personen

    /// <summary>Wer an der Bar sitzt: alle Online-Buddies nach Namen, ich in der Mitte.</summary>
    private List<BuddyInfo> Guests()
    {
        var all = _directory.Buddies.Where(b => b.Online).ToList();
        var mine = all.FirstOrDefault(b => Same(b.UserId, _me));
        var others = all.Where(b => !Same(b.UserId, _me))
            .OrderBy(b => b.DisplayName, StringComparer.CurrentCultureIgnoreCase).ToList();
        mine ??= new BuddyInfo(_me, "Du", new PresenceState(PresenceKind.Free, null), true, _directory.MyAvatar);
        others.Insert(others.Count / 2, mine);
        return others;
    }

    private void OnBuddies(IReadOnlyList<BuddyInfo> _) => Dispatcher.BeginInvoke(() =>
    {
        if (_closed) return;
        var guests = Guests();
        if (guests.Select(g => g.UserId).SequenceEqual(_order, StringComparer.OrdinalIgnoreCase)) UpdatePlates(guests);
        else Rebuild();
    });

    /// <summary>Szene neu aufbauen (andere Leute oder andere Reihenfolge).</summary>
    private void Rebuild()
    {
        var guests = Guests();
        _order = guests.Select(g => g.UserId).ToList();
        var width = Math.Max(MinSceneWidth, LeftPad + guests.Count * SeatWidth + RightPad);
        _scene.Width = width;
        MaxWidth = Math.Max(640, SystemParameters.WorkArea.Width * 0.92);
        Width = Math.Min(width + 32 + 6 + 22, MaxWidth);   // Rand, Rahmen, Fensterrahmen

        _back.Children.Clear();
        _people.Children.Clear();
        _front.Children.Clear();
        _effects.Children.Clear();
        _seats.Clear();
        DrawBack(width);
        DrawBarista();
        for (var i = 0; i < guests.Count; i++) AddSeat(guests[i], LeftPad + i * SeatWidth + SeatWidth / 2);
        DrawCounter(width);
        foreach (var seat in _seats.Values) _front.Children.Add(seat.Plate);
        if (!_seats.ContainsKey(_for) && _for != BarRules.Round) _for = _me;
        UpdatePlates(guests);
        SyncDrinks();
    }

    private void AddSeat(BuddyInfo guest, double center)
    {
        var avatar = new AvatarView
        {
            Recipe = guest.Avatar ?? new AvatarRecipe(),
            ItemOverride = "none",
            // Alle schauen zur Mitte: links Sitzende nach rechts gespiegelt.
            Mirrored = center < _scene.Width / 2,
            Blink = false,
            Cursor = Cursors.Hand,
        };
        Canvas.SetLeft(avatar, center - AvatarSize / 2);
        Canvas.SetTop(avatar, AvatarTop);
        _people.Children.Add(avatar);

        var name = new TextBlock { FontWeight = FontWeights.Bold, Foreground = Ink, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = SeatWidth - 34 };
        var dot = new Ellipse { Width = 8, Height = 8, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
        var status = new TextBlock { FontSize = 11, Foreground = Muted };
        var nameRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        nameRow.Children.Add(dot);
        nameRow.Children.Add(name);
        var stack = new StackPanel();
        stack.Children.Add(nameRow);
        stack.Children.Add(new Border { Child = status, HorizontalAlignment = HorizontalAlignment.Center });
        var plate = new Border
        {
            Background = Cream, BorderBrush = Ink, BorderThickness = new Thickness(2), Padding = new Thickness(6, 2, 6, 3),
            Width = SeatWidth - 16, Child = stack, Cursor = Cursors.Hand,
        };
        Canvas.SetLeft(plate, center - (SeatWidth - 16) / 2);
        Canvas.SetTop(plate, TableTop + 26);

        var seat = new Seat { UserId = guest.UserId, Avatar = avatar, Name = name, Status = status, Dot = dot, Plate = plate, Center = center };
        _seats[guest.UserId] = seat;
        MouseButtonEventHandler pick = (_, e) => { Choose(guest.UserId); e.Handled = true; };
        avatar.MouseLeftButtonUp += pick;
        plate.MouseLeftButtonUp += pick;
        avatar.Completed += (_, _) =>
        {
            seat.Busy = false;
            seat.Avatar.Loop = true;
            seat.Avatar.Animation = "idle";
        };
    }

    private void UpdatePlates(IReadOnlyList<BuddyInfo> guests)
    {
        foreach (var guest in guests)
        {
            if (!_seats.TryGetValue(guest.UserId, out var seat)) continue;
            var mine = Same(guest.UserId, _me);
            seat.Name.Text = mine ? "Du" : guest.DisplayName;
            seat.Status.Text = BarTexts.Status(guest.Presence);
            seat.Dot.Fill = StatusBrush(guest.Presence.Kind);
            if (guest.Avatar is { } recipe && recipe != seat.Avatar.Recipe) seat.Avatar.Recipe = recipe;
            seat.Avatar.ToolTip = $"{(mine ? "Du" : guest.DisplayName)} – {BarTexts.Status(guest.Presence)}" +
                                  (mine ? "" : "\nKlick: etwas für diese Person bestellen");
        }
        _count.Text = BarTexts.Count(guests.Count);
        UpdateChips(guests);
    }

    private void UpdateChips(IReadOnlyList<BuddyInfo> guests)
    {
        _forChips.Children.Clear();
        _forChips.Children.Add(Chip(_me, BarTexts.ForMe));
        if (guests.Count > 1) _forChips.Children.Add(Chip(BarRules.Round, "🍻 " + BarTexts.ForAll));
        foreach (var guest in guests.Where(g => !Same(g.UserId, _me)))
            _forChips.Children.Add(Chip(guest.UserId, guest.DisplayName));
        foreach (var seat in _seats.Values)
            seat.Plate.BorderBrush = _for == BarRules.Round || Same(seat.UserId, _for) ? Accent : Ink;
    }

    private RadioButton Chip(string userId, string label)
    {
        var chip = new RadioButton { Content = label, GroupName = "bar-for", IsChecked = Same(userId, _for) };
        chip.Checked += (_, _) => Choose(userId);
        return chip;
    }

    private void Choose(string userId)
    {
        if (Same(_for, userId)) return;
        _for = userId;
        UpdateChips(Guests().Where(g => _seats.ContainsKey(g.UserId)).ToList());
        if (_seats.TryGetValue(userId, out var seat) && !seat.Busy) Play(seat, "wave");
    }

    private Button DrinkButton(AvatarOption drink)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        if (AvatarFrameCache.RenderItem(drink.Id, scale: 2) is { } icon)
            row.Children.Add(new Image
            {
                Source = icon, Width = icon.PixelWidth, Height = icon.PixelHeight, Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center, SnapsToDevicePixels = true,
            });
        row.Children.Add(new TextBlock { Text = drink.Label, VerticalAlignment = VerticalAlignment.Center });
        var button = new Button { Content = row, Padding = new Thickness(6, 3, 8, 3), ToolTip = $"{drink.Label} bestellen" };
        button.Click += async (_, _) => await OrderAsync(drink.Id);
        return button;
    }

    private async Task OrderAsync(string drinkId)
    {
        _drinks.IsEnabled = false;
        try
        {
            await _bar.OrderAsync(_for, drinkId);
        }
        catch (Exception ex)
        {
            _log.Foreground = Accent;
            _log.Text = $"{BarTexts.OrderFailed}: {Requests.RequestTexts.Error(ex)}";
        }
        finally
        {
            await Task.Delay(BarRules.Cooldown);
            if (!_closed) _drinks.IsEnabled = true;
        }
    }

    // ---------------------------------------------------------------- Getränke

    private void OnChanged() => Dispatcher.BeginInvoke(() =>
    {
        if (_closed) return;
        if (_bar.Problem is { } problem)
        {
            _log.Foreground = Accent;
            _log.Text = problem;
        }
        SyncDrinks();
    });

    /// <summary>Gläser in den Händen an den Stand anpassen (leer gewordene verschwinden), außer mitten in einer Animation.</summary>
    private void SyncDrinks()
    {
        foreach (var seat in _seats.Values)
        {
            if (seat.Pending > 0) continue;
            var drink = _bar.GlassOf(seat.UserId)?.DrinkId;
            if (drink == seat.Drink) continue;
            seat.Drink = drink;
            seat.Avatar.ItemOverride = drink ?? "none";
        }
        if (_seats.Count <= 1 && _bar.Problem is null && string.IsNullOrEmpty(_log.Text))
        {
            _log.Foreground = Muted;
            _log.Text = BarTexts.Nobody;
        }
    }

    private void Tick()
    {
        SyncDrinks();
        // Ab und zu nippt jemand an seinem Glas.
        var now = DateTimeOffset.UtcNow;
        var thirsty = _seats.Values.Where(s => s.Drink is not null && !s.Busy && s.Pending == 0 && now - s.LastSip > SipEvery).ToList();
        if (thirsty.Count > 0 && _random.Next(3) == 0)
            Sip(thirsty[_random.Next(thirsty.Count)]);
    }

    private void Sip(Seat seat)
    {
        seat.LastSip = DateTimeOffset.UtcNow;
        Play(seat, "use");
    }

    private static void Play(Seat seat, string animation)
    {
        seat.Busy = true;
        seat.Avatar.Loop = false;
        seat.Avatar.Animation = animation;
    }

    private void OnServed(IReadOnlyList<BarOrder> orders) => Dispatcher.BeginInvoke(() =>
    {
        if (_closed) return;
        foreach (var group in orders.GroupBy(o => o.OrderId))
        {
            var list = group.ToList();
            var round = list.Count > 1;
            var first = list[0];
            Bubble(first.FromUserId, BarTexts.Call(first, round));
            _log.Foreground = Muted;
            _log.Text = BarTexts.Log(first, round, _directory.NameOf, _me);
            After(TimeSpan.FromMilliseconds(700), () =>
            {
                BubbleAt(_barista, BaristaLeft + AvatarSize / 2, BarTexts.BaristaReply(first, round));
                _barista.Loop = false;
                _barista.Animation = "happy";
            });
            for (var i = 0; i < list.Count; i++)
            {
                var order = list[i];
                if (_seats.TryGetValue(order.ForUserId, out var seat)) seat.Pending++;
                After(TimeSpan.FromMilliseconds(1000 + i * 220), () => Slide(order));
            }
            var forMe = list.Any(o => Same(o.ForUserId, _me) && BarRules.IsGift(o));
            _sound?.Play(forMe ? Jingle.Happy : Jingle.Ping);
        }
    });

    /// <summary>Das Glas rutscht von der Maschine über den Tresen zu seinem Platz.</summary>
    private void Slide(BarOrder order)
    {
        if (_closed) return;
        if (!_seats.TryGetValue(order.ForUserId, out var seat)) return;   // inzwischen gegangen
        if (AvatarFrameCache.RenderItem(order.DrinkId, scale: 2) is not { } bitmap)
        {
            Serve(seat, order);
            return;
        }
        var glass = new Image { Source = bitmap, Width = bitmap.PixelWidth, Height = bitmap.PixelHeight };
        var from = MachineX + 40;
        var to = seat.Center - bitmap.PixelWidth / 2.0;
        Canvas.SetLeft(glass, from);
        Canvas.SetTop(glass, TableTop - bitmap.PixelHeight + 4);
        _effects.Children.Add(glass);
        var duration = TimeSpan.FromMilliseconds(Math.Clamp(Math.Abs(to - from) * 1.4, 350, 1400));
        var slide = new DoubleAnimation(from, to, duration) { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } };
        slide.Completed += (_, _) =>
        {
            _effects.Children.Remove(glass);
            Serve(seat, order);
        };
        glass.BeginAnimation(Canvas.LeftProperty, slide);
    }

    /// <summary>Glas in die Hand, ein erster Schluck; Beschenkte bedanken sich.</summary>
    private void Serve(Seat seat, BarOrder order)
    {
        seat.Pending = Math.Max(0, seat.Pending - 1);
        seat.Drink = order.DrinkId;
        seat.Avatar.ItemOverride = order.DrinkId;
        seat.LastSip = DateTimeOffset.UtcNow;
        Play(seat, "use");
        if (BarRules.IsGift(order))
            After(TimeSpan.FromMilliseconds(500), () => Bubble(seat.UserId, BarTexts.Thanks(order)));
    }

    // ---------------------------------------------------------------- Sprechblasen

    private void Bubble(string userId, string text)
    {
        if (_seats.TryGetValue(userId, out var seat)) BubbleAt(seat.Avatar, seat.Center, text);
    }

    private void BubbleAt(FrameworkElement owner, double center, string text)
    {
        foreach (var old in _effects.Children.OfType<Border>().Where(b => ReferenceEquals(b.Tag, owner)).ToList())
            _effects.Children.Remove(old);
        var bubble = new Border
        {
            Tag = owner, Background = Paper, BorderBrush = Ink, BorderThickness = new Thickness(2), Padding = new Thickness(7, 3, 7, 4),
            MaxWidth = SeatWidth - 8, IsHitTestVisible = false,
            Child = new TextBlock { Text = text, FontWeight = FontWeights.Bold, FontSize = 12, Foreground = Ink, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
        };
        bubble.Measure(new Size(SeatWidth - 8, double.PositiveInfinity));
        var size = bubble.DesiredSize;
        var left = Math.Clamp(center - size.Width / 2, 4, _scene.Width - size.Width - 4);
        Canvas.SetLeft(bubble, left);
        Canvas.SetTop(bubble, AvatarTop + 14 - size.Height);
        _effects.Children.Add(bubble);
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.2))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.7))));
        fade.Completed += (_, _) => _effects.Children.Remove(bubble);
        bubble.BeginAnimation(OpacityProperty, fade);
    }

    private void After(TimeSpan delay, Action action)
    {
        var timer = new DispatcherTimer { Interval = delay };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            if (!_closed) action();
        };
        timer.Start();
    }

    // ---------------------------------------------------------------- Kulisse

    private void DrawBarista()
    {
        Canvas.SetLeft(_barista, BaristaLeft);
        Canvas.SetTop(_barista, AvatarTop);
        _people.Children.Add(_barista);
    }

    /// <summary>Wand mit Holzvertäfelung, Regalen voller Flaschen, Neon-Schild und Hängelampen.</summary>
    private void DrawBack(double width)
    {
        Rect(_back, 0, 0, width, SceneHeight, Wall);
        // Vertäfelung unten an der Wand
        Rect(_back, 0, 214, width, TableTop - 214, WallDark);
        for (var x = 0.0; x < width; x += 48) Rect(_back, x, 214, 2, TableTop - 214, Frozen(0x2A, 0x1E, 0x25));
        Rect(_back, 0, 210, width, 4, WoodDark);

        // Regale mit Flaschen
        var random = new Random(7);
        foreach (var shelfY in new[] { 128.0, 198.0 })
        {
            double x = 190;
            while (x < width - 50)
            {
                x += Bottle(x, shelfY, random) + 4 + random.Next(0, 7);
                if (random.Next(9) == 0) x += 26;   // Lücke im Regal
            }
            Rect(_back, 170, shelfY, width - 200, 6, WoodLight);
            Rect(_back, 170, shelfY + 6, width - 200, 3, WoodDark);
            foreach (var bx in new[] { 190.0, width - 60 }) Rect(_back, bx, shelfY + 9, 6, 10, WoodDark);
        }

        // Neon-Schild
        var neon = new TextBlock
        {
            Text = "☕ KAFFEEBAR", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Frozen(0xFF, 0xB3, 0xD4),
            Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0x4F, 0x9A), BlurRadius = 18, ShadowDepth = 0, Opacity = 1 },
        };
        var sign = new Border
        {
            BorderBrush = Frozen(0x6A, 0xE8, 0xE0), BorderThickness = new Thickness(3), Padding = new Thickness(16, 2, 16, 4),
            CornerRadius = new CornerRadius(6), Child = neon,
            Effect = new DropShadowEffect { Color = Color.FromRgb(0x2A, 0xC8, 0xC0), BlurRadius = 14, ShadowDepth = 0, Opacity = 0.9 },
        };
        sign.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Canvas.SetLeft(sign, (width - sign.DesiredSize.Width) / 2 + 60);
        Canvas.SetTop(sign, 30);
        _back.Children.Add(sign);
        Flicker(neon);

        // Hängelampen mit warmem Lichtkegel
        for (var x = 300.0; x < width - 80; x += 260)
        {
            if (Math.Abs(x - (width / 2 + 60)) < 170) continue;   // nicht vors Schild
            Rect(_back, x - 1, 0, 2, 44, Ink);
            _back.Children.Add(new Polygon
            {
                Points = [new Point(x - 60, SceneHeight), new Point(x + 60, SceneHeight), new Point(x + 14, 58), new Point(x - 14, 58)],
                Fill = Frozen(0xFF, 0xE2, 0x9A, 0x14), IsHitTestVisible = false,
            });
            _back.Children.Add(new Polygon
            {
                Points = [new Point(x - 8, 44), new Point(x + 8, 44), new Point(x + 16, 58), new Point(x - 16, 58)],
                Fill = Brass, Stroke = Ink, StrokeThickness = 2,
            });
            Rect(_back, x - 5, 58, 10, 4, Frozen(0xFF, 0xF1, 0xB8));
        }

        // Tafel mit dem Tagesangebot über dem Barista
        var board = new Border
        {
            Background = Frozen(0x24, 0x2A, 0x28), BorderBrush = WoodLight, BorderThickness = new Thickness(4),
            Padding = new Thickness(8, 4, 8, 6), Width = 150,
            Child = new TextBlock
            {
                Text = "HEUTE\nFlat White\nMate eiskalt\nRunde = Liebe",
                Foreground = Frozen(0xEC, 0xE8, 0xDC), FontSize = 12, LineHeight = 16,
            },
        };
        Canvas.SetLeft(board, 18);
        Canvas.SetTop(board, 92);
        _back.Children.Add(board);
    }

    /// <summary>Eine Flasche ins Regal; liefert ihre Breite.</summary>
    private double Bottle(double x, double shelfY, Random random)
    {
        (byte R, byte G, byte B)[] glass = [(0x4C, 0x9A, 0x5C), (0x7A, 0x3A, 0x2A), (0xC8, 0x50, 0x4A), (0xE2, 0xA8, 0x3A), (0x3C, 0x74, 0xA4), (0xE8, 0xE0, 0xD0), (0x86, 0x62, 0xB8), (0x2E, 0x4A, 0x3A)];
        var (r, g, b) = glass[random.Next(glass.Length)];
        var w = random.Next(3) == 0 ? 14 : 10;
        var h = random.Next(26, 44);
        var neck = random.Next(2) == 0;
        var top = shelfY - h;
        var body = Frozen(r, g, b);
        if (neck)
        {
            Rect(_back, x + w / 2.0 - 2, top, 4, 10, Ink);
            Rect(_back, x + w / 2.0 - 1, top + 1, 2, 9, body);
            top += 10;
            h -= 10;
        }
        Rect(_back, x, top, w, h, Ink);
        Rect(_back, x + 2, top + 2, w - 4, h - 2, body);
        Rect(_back, x + 3, top + 4, 2, h - 8, Frozen(255, 255, 255, 0x55));
        if (h > 16) Rect(_back, x + 2, top + h / 2.0 - 3, w - 4, 7, Cream);
        return w;
    }

    /// <summary>Tresen über die ganze Breite: Holzplatte, Front mit Brettern, Messingstange; Siebträgermaschine links.</summary>
    private void DrawCounter(double width)
    {
        // Maschine auf dem Tresen (hinter der Platte)
        var mx = MachineX;
        Rect(_front, mx, TableTop - 58, 64, 58, Ink);
        Rect(_front, mx + 3, TableTop - 55, 58, 52, Chrome);
        Rect(_front, mx + 3, TableTop - 55, 58, 8, ChromeDark);
        Rect(_front, mx + 10, TableTop - 42, 44, 14, Accent);
        Rect(_front, mx + 14, TableTop - 39, 8, 8, Cream);
        Rect(_front, mx + 26, TableTop - 39, 8, 8, Cream);
        Rect(_front, mx + 18, TableTop - 26, 8, 10, ChromeDark);
        Rect(_front, mx + 38, TableTop - 26, 8, 10, ChromeDark);
        Rect(_front, mx + 44, TableTop - 70, 14, 15, Ink);   // Bohnenbehälter
        Rect(_front, mx + 46, TableTop - 68, 10, 12, Frozen(0x5A, 0x3A, 0x2A));
        Steam(mx + 22, TableTop - 66);

        // Platte und Front
        Rect(_front, 0, TableTop - 4, width, 4, Ink);
        Rect(_front, 0, TableTop, width, 14, WoodTop);
        Rect(_front, 0, TableTop + 4, width, 10, WoodLight);
        Rect(_front, 0, TableTop + 14, width, 4, Ink);
        Rect(_front, 0, TableTop + 18, width, SceneHeight - TableTop - 18, Wood);
        for (var x = 24.0; x < width; x += 56) Rect(_front, x, TableTop + 18, 3, SceneHeight - TableTop - 18, WoodLine);
        Rect(_front, 0, TableTop + 18, width, 3, WoodDark);
        // Messingstange für die Füße
        Rect(_front, 0, SceneHeight - 30, width, 6, BrassDark);
        Rect(_front, 0, SceneHeight - 30, width, 3, Brass);
        for (var x = 60.0; x < width; x += 180) Rect(_front, x, SceneHeight - 24, 6, 24, BrassDark);
    }

    private void Steam(double x, double y)
    {
        for (var i = 0; i < 3; i++)
        {
            var puff = new Rectangle { Width = 4, Height = 4, Fill = Frozen(255, 255, 255, 0xB0), IsHitTestVisible = false };
            Canvas.SetLeft(puff, x + i * 6);
            Canvas.SetTop(puff, y);
            _front.Children.Add(puff);
            var rise = new DoubleAnimation(y, y - 26, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(i * 0.6) };
            var fade = new DoubleAnimation(0.9, 0, TimeSpan.FromSeconds(1.8)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(i * 0.6) };
            puff.BeginAnimation(Canvas.TopProperty, rise);
            puff.BeginAnimation(OpacityProperty, fade);
        }
    }

    /// <summary>Neon flackert ab und zu kurz.</summary>
    private static void Flicker(UIElement neon)
    {
        var flicker = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, Duration = TimeSpan.FromSeconds(9) };
        flicker.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        flicker.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.35, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(7.0))));
        flicker.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(7.1))));
        flicker.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.5, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(7.25))));
        flicker.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(7.4))));
        neon.BeginAnimation(OpacityProperty, flicker);
    }

    private static void Rect(Canvas canvas, double x, double y, double w, double h, Brush fill)
    {
        var rect = new Rectangle { Width = Math.Max(0, w), Height = Math.Max(0, h), Fill = fill, SnapsToDevicePixels = true, IsHitTestVisible = false };
        Canvas.SetLeft(rect, x);
        Canvas.SetTop(rect, y);
        canvas.Children.Add(rect);
    }

    private static Brush StatusBrush(PresenceKind kind) => kind switch
    {
        PresenceKind.Busy => Frozen(0xE2, 0xA8, 0x3A),
        PresenceKind.DoNotDisturb => Frozen(0xC8, 0x50, 0x4A),
        PresenceKind.Away => Frozen(0x9A, 0x9A, 0xA6),
        _ => Frozen(0x4C, 0x9A, 0x5C),
    };

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
