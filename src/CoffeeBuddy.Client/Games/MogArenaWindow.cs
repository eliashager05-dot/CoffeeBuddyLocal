using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Avatar.Rig;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Die Mogg-Arena: beide Avatare stehen sich gegenüber. Die Kamera zoomt erst auf den Herausforderer, der seine Jawline
/// und sein Seitenprofil flext (Animation „mog“), schwenkt dann zum Herausgeforderten, der dasselbe tut, und zoomt wieder
/// heraus. Dann wird Kategorie für Kategorie „vermessen“ und zum Schluss das Urteil verkündet – der Sieger moggt weiter,
/// der Verlierer lässt den Kopf hängen. Pixel-Optik wie die anderen Dialoge (<c>Theme/PixelTheme.xaml</c>).
/// Wer mit Foto antritt (<see cref="MogResult.ChallengerImage"/>), steht als gerahmtes Foto im Ring: es wackelt mit dem Kinn,
/// dreht sich fürs „Seitenprofil“ um und funkelt; am Ende bekommt der Sieger eine Krone, der Verlierer wird grau.
/// </summary>
public sealed class MogArenaWindow : Window
{
    private const double ContentWidth = 420;
    /// <summary>Vergrößerung beim Zoom auf einen Avatar: ganzzahlig, damit die Pixel scharf bleiben (Kopf und Oberkörper füllen das Bild).</summary>
    private const double Zoom = 2;
    /// <summary>Wohin die Kamera beim Zoom zielt: Mitte des Avatars, knapp über dem Mund (Rig-Zeile ~28 von 80) – Haare, Kinn und Hand im Bild.</summary>
    private const double FocusY = 0.35;
    private static readonly TimeSpan ZoomIn = TimeSpan.FromSeconds(0.6), Pan = TimeSpan.FromSeconds(0.8), ZoomOut = TimeSpan.FromSeconds(0.6);
    private static readonly TimeSpan Step = TimeSpan.FromSeconds(0.7), Pause = TimeSpan.FromSeconds(0.4);
    /// <summary>Länge von „mog“ und ab wann der Avatar sich fürs Seitenprofil umdreht (Frame 25, siehe rig.js).</summary>
    private static readonly TimeSpan MogLength = Length("mog"), SideProfileAt = TimeSpan.FromSeconds(25.0 / RigCatalog.AnimOf("mog", "none").Fps);

    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A));
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x3A, 0x2A, 0x2E));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x8A, 0x7A, 0x80));

    private readonly MogResult _result;
    private readonly string _me;
    private readonly SoundService? _sound;
    private readonly Fighter _left, _right;
    private readonly TextBlock _status;
    private readonly TextBlock _verdict;
    private readonly Grid _camera = new();
    private readonly ScaleTransform _zoom = new();
    private readonly TranslateTransform _pan = new();
    /// <summary>Ablauf: je Schritt die Wartezeit davor und was dann passiert.</summary>
    private readonly Queue<(TimeSpan Wait, Action Do)> _steps = new();
    private readonly DispatcherTimer _timer = new();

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
        _left = Fighter.Of(result.ChallengerAvatar, result.ChallengerImage, mirrored: true);
        _right = Fighter.Of(result.OpponentAvatar, result.OpponentImage, mirrored: false);
        stage.Children.Add(Corner(_left, NameOf(result.ChallengerId, result.ChallengerDisplayName), 0));
        var vs = new TextBlock
        {
            Text = "VS", FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Accent,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 10, 24),
        };
        Grid.SetColumn(vs, 1);
        stage.Children.Add(vs);
        stage.Children.Add(Corner(_right, NameOf(result.OpponentId, result.OpponentDisplayName), 2));
        // Kamera: die Bühne wird skaliert und verschoben, das Fenster dahinter schneidet ab
        _camera.Children.Add(stage);
        _camera.RenderTransform = new TransformGroup { Children = { _zoom, _pan } };
        card.Children.Add(new Border { ClipToBounds = true, Child = _camera });

        _status = Styled("Hint", new TextBlock { Text = "Ring frei …", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 8) });
        card.Children.Add(_status);

        // Erst flext jeder für sich, die Kamera ganz nah dran
        Flex(_left, result.ChallengerDisplayName, first: true);
        Flex(_right, result.OpponentDisplayName, first: false);
        _steps.Enqueue((Pause, () => { _right.Idle(); Camera(1, 0, 0, ZoomOut); _status.Text = "Die Jury vermisst …"; }));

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
            _steps.Enqueue((Step, () => { Reveal(cells); _status.Text = $"{label} vermessen."; }));
        }
        var total = new UIElement[]
        {
            Score(challenger.Total, challenger.Total > opponent.Total, total: true),
            new TextBlock { Text = "GESAMT", FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            Score(opponent.Total, opponent.Total > challenger.Total, total: true),
        };
        AddRow(table, row, total, top: 8);
        _steps.Enqueue((Step, () => { Reveal(total); _status.Text = "Die Jury berät …"; }));
        card.Children.Add(table);

        _verdict = new TextBlock
        {
            Text = MogTexts.Verdict(result, me), FontSize = 18, FontWeight = FontWeights.Bold, Foreground = Accent,
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 12, 0, 0),
        };
        Hide(_verdict);
        card.Children.Add(_verdict);
        _steps.Enqueue((Step, Decide));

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

    /// <summary>Was die Avatare (oder Fotos) gerade spielen: links, rechts (Tests).</summary>
    internal (string Left, string Right) Animations => (_left.Animation, _right.Animation);

    /// <summary>Wer als Foto antritt: links, rechts (Tests).</summary>
    internal (bool Left, bool Right) Photos => (_left is PhotoFighter, _right is PhotoFighter);

    /// <summary>Alles auf einmal aufdecken (Tests).</summary>
    internal void RevealAll()
    {
        _timer.Stop();
        while (_steps.Count > 0) _steps.Dequeue().Do();
    }

    private void Begin()
    {
        _sound?.Play(Jingle.Hello);
        Schedule();
    }

    /// <summary>Nächsten Schritt nach seiner Wartezeit ausführen.</summary>
    private void Schedule()
    {
        if (!_steps.TryPeek(out var next)) return;
        _timer.Interval = next.Wait;
        _timer.Start();
    }

    private void Next()
    {
        _timer.Stop();
        if (_steps.TryDequeue(out var step)) step.Do();
        Schedule();
    }

    /// <summary>
    /// Ein Avatar flext allein: die Kamera zoomt auf ihn (beim zweiten schwenkt sie hinüber), er fährt sich über die
    /// Jawline, dreht sich fürs Seitenprofil um und blitzt; danach steht er wieder still.
    /// </summary>
    private void Flex(Fighter fighter, string name, bool first)
    {
        var other = first ? null : _left;
        _steps.Enqueue((Pause, () =>
        {
            other?.Idle();
            Focus(fighter, first ? ZoomIn : Pan);
            _status.Text = $"📐 {name} flext die Jawline …";
        }));
        _steps.Enqueue((first ? ZoomIn : Pan, fighter.Flex));
        _steps.Enqueue((SideProfileAt, () => _status.Text = "👤 … und das Seitenprofil!"));
        _steps.Enqueue((MogLength - SideProfileAt, () => _status.Text = $"✨ {name} hat geflext."));
    }

    /// <summary>Kamera auf Kinnhöhe eines Avatars (bzw. die Mitte eines Fotos) richten, mit <see cref="Zoom"/>.</summary>
    private void Focus(Fighter fighter, TimeSpan duration)
    {
        var view = fighter.View;
        var p = view.TranslatePoint(new Point(view.ActualWidth / 2, view.ActualHeight * fighter.FocusY), _camera);
        Camera(Zoom, _camera.ActualWidth / 2 - Zoom * p.X, _camera.ActualHeight / 2 - Zoom * p.Y, duration);
    }

    private void Camera(double scale, double x, double y, TimeSpan duration)
    {
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseInOut };
        DoubleAnimation To(double value) => new(value, duration) { EasingFunction = ease };
        _zoom.BeginAnimation(ScaleTransform.ScaleXProperty, To(scale));
        _zoom.BeginAnimation(ScaleTransform.ScaleYProperty, To(scale));
        _pan.BeginAnimation(TranslateTransform.XProperty, To(x));
        _pan.BeginAnimation(TranslateTransform.YProperty, To(y));
    }

    private static TimeSpan Length(string anim)
    {
        var info = RigCatalog.AnimOf(anim, "none");
        return TimeSpan.FromSeconds((double)info.FrameCount / info.Fps);
    }

    private void Decide()
    {
        _status.Text = "Ergebnis:";
        Reveal([_verdict]);
        _left.End(MogTexts.ArenaAnimation(_result, _result.ChallengerId));
        _right.End(MogTexts.ArenaAnimation(_result, _result.OpponentId));
        var outcome = MogTexts.Outcome(_result, _me);
        if (outcome == 1) _sound?.Play(Jingle.Happy);
        else if (outcome == -1) _sound?.Play(Jingle.Sad);
    }

    private string NameOf(string userId, string name) =>
        string.Equals(userId, _me, StringComparison.OrdinalIgnoreCase) ? $"{name} (du)" : name;

    private static StackPanel Corner(Fighter fighter, string name, int column)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(fighter.View);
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

    /// <summary>Eine Seite im Ring: Avatar oder Foto.</summary>
    private abstract class Fighter
    {
        public abstract FrameworkElement View { get; }
        /// <summary>Wohin die Kamera beim Zoom zielt (Anteil der Höhe).</summary>
        public abstract double FocusY { get; }
        /// <summary>„idle“, „mog“ oder die Schluss-Animation (<see cref="MogTexts.ArenaAnimation"/>).</summary>
        public abstract string Animation { get; }
        /// <summary>Jawline und Seitenprofil flexen (so lang wie „mog“).</summary>
        public abstract void Flex();
        public abstract void Idle();
        /// <summary>Urteil: „mog“ (gewonnen), „sad“ (verloren) oder „wave“ (Gleichstand), in Schleife.</summary>
        public abstract void End(string animation);

        /// <summary>Mit gültigem Foto ein <see cref="PhotoFighter"/>, sonst der Avatar.</summary>
        public static Fighter Of(AvatarRecipe? recipe, byte[]? photo, bool mirrored) =>
            photo is not null && PhotoFighter.TryCreate(photo) is { } fighter ? fighter : new AvatarFighter(recipe, mirrored);
    }

    private sealed class AvatarFighter(AvatarRecipe? recipe, bool mirrored) : Fighter
    {
        private readonly AvatarView _avatar = new()
        {
            Recipe = recipe?.Sanitize() ?? new AvatarRecipe(),
            ItemOverride = "none",   // Hände frei für die Jawline (und keine Werkzeug-Animation)
            Animation = "idle",
            Loop = true,
            Mirrored = mirrored,
            HorizontalAlignment = HorizontalAlignment.Center,
        };

        public override FrameworkElement View => _avatar;
        public override double FocusY => MogArenaWindow.FocusY;
        public override string Animation => _avatar.Animation;

        public override void Flex() => Play("mog", loop: false);
        public override void Idle() => Play("idle", loop: true);
        public override void End(string animation) => Play(animation, loop: true);

        private void Play(string animation, bool loop)
        {
            _avatar.Loop = loop;
            _avatar.Animation = animation;
        }
    }

    /// <summary>
    /// Foto im Bilderrahmen, so groß wie ein Avatar. Flexen: das Kinn wackelt (Drehung), zum Seitenprofil dreht sich das
    /// Foto um (gespiegelt) und wieder zurück, dann funkelt es. Am Ende: Krone und Hüpfen, grau und schief oder ein Winken.
    /// </summary>
    private sealed class PhotoFighter : Fighter
    {
        /// <summary>Gesamtgröße wie eine <see cref="AvatarView"/> (80 Rig-Pixel × 2).</summary>
        private const double Size = 160;
        private static readonly Brush Frame = new SolidColorBrush(Color.FromRgb(0xF6, 0xEC, 0xD9));
        private static readonly Brush Gold = new SolidColorBrush(Color.FromRgb(0xF2, 0xC1, 0x4E));

        private readonly Grid _root = new() { Width = Size, Height = Size, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly Image _image = new() { Stretch = Stretch.UniformToFill };
        private readonly ScaleTransform _flip = new();
        private readonly RotateTransform _tilt = new();
        private readonly TranslateTransform _hop = new();
        private readonly TextBlock _sparkle = Badge("✨", HorizontalAlignment.Right, VerticalAlignment.Top, new Thickness(0, 0, 2, 0));
        private readonly TextBlock _crown = Badge("👑", HorizontalAlignment.Center, VerticalAlignment.Top, new Thickness(0, -10, 0, 0));
        private string _animation = "idle";
        /// <summary>Animiertes GIF: das zeichnet sein Bild selbst, grau machen geht dann nicht.</summary>
        private bool _animated;

        private PhotoFighter()
        {
            RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
            var frame = new Border
            {
                Width = 128, Height = 148, Margin = new Thickness(0, 8, 0, 4),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom,
                BorderBrush = Frame, BorderThickness = new Thickness(4), Background = Brushes.Black,
                Child = _image, ClipToBounds = true,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { _flip, _tilt, _hop } },
            };
            _root.Children.Add(frame);
            _root.Children.Add(_sparkle);
            _root.Children.Add(_crown);
        }

        public static PhotoFighter? TryCreate(byte[] photo)
        {
            var fighter = new PhotoFighter { _animated = Images.Format(photo) == "gif" };
            return Messages.ImageFiles.Show(fighter._image, photo) ? fighter : null;
        }

        public override FrameworkElement View => _root;
        public override double FocusY => 0.5;
        public override string Animation => _animation;

        public override void Flex()
        {
            _animation = "mog";
            var length = MogLength.TotalSeconds;
            var side = SideProfileAt.TotalSeconds;
            // Kinn vor, Kinn zurück: Wackeln bis zum Seitenprofil
            var wobble = new DoubleAnimationUsingKeyFrames { Duration = SideProfileAt };
            var swings = new[] { 0.0, -6, 6, -6, 6, -3, 0 };
            for (var i = 0; i < swings.Length; i++)
                wobble.KeyFrames.Add(new EasingDoubleKeyFrame(swings[i], KeyTime.FromTimeSpan(TimeSpan.FromSeconds(side * i / (swings.Length - 1)))));
            _tilt.BeginAnimation(RotateTransform.AngleProperty, wobble);
            // Seitenprofil: umdrehen, kurz halten, zurück
            var turn = new DoubleAnimationUsingKeyFrames { Duration = MogLength };
            turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(SideProfileAt)));
            turn.KeyFrames.Add(new EasingDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(side + 0.25))));
            turn.KeyFrames.Add(new DiscreteDoubleKeyFrame(-1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(length - 0.5))));
            turn.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(length - 0.25))));
            _flip.BeginAnimation(ScaleTransform.ScaleXProperty, turn);
            // Zum Schluss ein Funkeln
            var gleam = new DoubleAnimationUsingKeyFrames { Duration = MogLength, FillBehavior = FillBehavior.Stop };
            gleam.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(length - 0.6))));
            gleam.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(length - 0.45))));
            gleam.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(MogLength)));
            _sparkle.BeginAnimation(UIElement.OpacityProperty, gleam);
        }

        public override void Idle()
        {
            _animation = "idle";
            _tilt.BeginAnimation(RotateTransform.AngleProperty, null);
            _flip.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _sparkle.BeginAnimation(UIElement.OpacityProperty, null);
        }

        public override void End(string animation)
        {
            Idle();
            _animation = animation;
            switch (animation)
            {
                case "mog":   // Krone auf, hüpfen und funkeln
                    _crown.Opacity = 1;
                    _hop.BeginAnimation(TranslateTransform.YProperty, Swing(0, -6, 0.35));
                    _sparkle.BeginAnimation(UIElement.OpacityProperty, Swing(0.2, 1, 0.5));
                    break;
                case "sad":   // grau, schief und ein Stück abgesackt
                    if (!_animated && _image.Source is BitmapSource color) _image.Source = Gray(color);
                    _image.Opacity = 0.7;
                    _tilt.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 8, TimeSpan.FromSeconds(0.6))
                    {
                        EasingFunction = new BounceEase { EasingMode = EasingMode.EaseOut, Bounces = 2 },
                    });
                    _hop.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, 4, TimeSpan.FromSeconds(0.6)));
                    break;
                default:      // Gleichstand: freundliches Hin und Her
                    _tilt.BeginAnimation(RotateTransform.AngleProperty, Swing(-4, 4, 0.5));
                    break;
            }
        }

        private static DoubleAnimation Swing(double from, double to, double seconds) => new(from, to, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };

        private static BitmapSource Gray(BitmapSource color)
        {
            var gray = new FormatConvertedBitmap(color, PixelFormats.Gray8, null, 0);
            gray.Freeze();
            return gray;
        }

        private static TextBlock Badge(string text, HorizontalAlignment h, VerticalAlignment v, Thickness margin) => new()
        {
            Text = text, FontSize = 26, Foreground = Gold, Opacity = 0, IsHitTestVisible = false,
            FontFamily = new FontFamily("Segoe UI Emoji"),
            HorizontalAlignment = h, VerticalAlignment = v, Margin = margin,
        };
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
