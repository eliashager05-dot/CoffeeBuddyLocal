using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using CoffeeBuddy.Avatar;
using CoffeeBuddy.Avatar.Rig;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Client.Sound;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Overlay;

/// <summary>
/// Ein Auftritt: Avatar läuft unten rechts auf dem Monitor unter der Maus herein, Sprechblase mit Antwort-Buttons.
/// Transparent, immer oben, stiehlt nie den Fokus. Schließt sich selbst, sobald der Avatar hinausgelaufen ist.
/// </summary>
public partial class OverlayWindow : Window
{
    /// <summary>Abstand des Avatars zum rechten Rand (DIP).</summary>
    private const double AvatarMargin = 12;

    private readonly OverlayItem _item;
    private readonly TimeProvider _time;
    private MonitorArea? _monitor;
    private OverlayChoreographer? _choreographer;
    private ITimer? _demoTimer;
    private bool _bubbleShown;
    private bool _demoStarted;
    private readonly SoundService? _sound;
    private readonly OverlayEffects _effects;
    private readonly Dictionary<(string Anim, int Frame), RigRenderInfo> _infos = [];
    private string? _lastAnim;

    public OverlayWindow(OverlayItem item, AvatarRecipe recipe, string text, TimeProvider time, SoundService? sound = null)
    {
        _item = item;
        _time = time;
        _sound = sound;
        _effects = new OverlayEffects(time);
        InitializeComponent();

        Avatar.Recipe = recipe;
        Avatar.ItemOverride = ItemOf(item.Request.TypeId, recipe);
        BubbleText.Text = text;
        ItemIcon.Source = ItemIconOf(Avatar.ItemOverride);
        if (item.Mode == OverlayMode.Mog) Avatar.ItemOverride = "none";   // Hände frei für die Jawline
        if (item.Image is { } image && Messages.ImageFiles.Show(GifImage, image))
        {
            Height += GifHeight; // Platz für das Bild über der Blase
            GifImage.Visibility = Visibility.Visible;
            GifImage.Cursor = System.Windows.Input.Cursors.Hand;
            GifImage.ToolTip = "Klicken zum Vergrößern";
            GifImage.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                new Messages.ImageViewerWindow(image, item.Request.FromDisplayName).Show();
            };
        }
        else if (item.GifId is { } gifId && Gifs.IsValidId(gifId))
        {
            Height += GifHeight; // Platz für das GIF über der Blase
            _ = ShowGifAsync(gifId);
        }
        foreach (var hand in Games.RpsTexts.All)
        {
            // Symbol über dem Namen: so passen drei Hände und „Nein“ neben den Avatar.
            var content = new StackPanel();
            content.Children.Add(new TextBlock { Text = Games.RpsTexts.Symbol(hand), FontSize = 18, HorizontalAlignment = HorizontalAlignment.Center });
            content.Children.Add(new TextBlock { Text = Games.RpsTexts.Label(hand), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
            var button = new Button
            {
                Content = content, Tag = hand, Style = (Style)FindResource("AcceptButton"), Padding = new Thickness(6, 2, 6, 2),
                ToolTip = $"{Games.RpsTexts.Label(hand)} nehmen",
            };
            button.Click += OnHandClick;
            ChallengeButtons.Children.Insert(ChallengeButtons.Children.Count - 1, button);
        }
        foreach (var minutes in IncomingRequestStore.LaterChoices)
        {
            var button = new Button { Content = $"{minutes} Min.", Tag = minutes, Style = (Style)FindResource("PixelButton") };
            button.Click += OnLaterMinutesClick;
            LaterButtons.Children.Insert(LaterButtons.Children.Count - 1, button);
        }

        SourceInitialized += OnSourceInitialized;
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place);
        ContentRendered += (_, _) => Start();
        Closed += OnClosed;
    }

    /// <summary>Zusätzliche Fensterhöhe, wenn die Blase ein GIF zeigt (DIP).</summary>
    private const double GifHeight = 170;

    private async Task ShowGifAsync(string gifId)
    {
        if (await Messages.GifLoader.ShowAsync(GifImage, Gifs.Url(gifId))) GifImage.Visibility = Visibility.Visible;
    }

    /// <summary>Klick auf eine Antwort (UI-Thread). Bei „Später“ mit Minuten.</summary>
    public event Action<ResponseKind, int?>? Responded;

    /// <summary>Klick auf „Antworten“ bei einer Nachricht bzw. „Revanche“ nach einer Herausforderung (UI-Thread).</summary>
    public event Action? ReplyRequested;

    /// <summary>Herausforderung: Hand gewählt oder abgelehnt (null). Danach wartet der Avatar auf <see cref="ShowResult"/> (UI-Thread).</summary>
    public event Action<RpsHand?>? HandChosen;

    public OverlayItem Item => _item;

    /// <summary>Aktuelle Phase (Tests).</summary>
    internal OverlayPhase Phase => _choreographer?.Phase ?? OverlayPhase.Waiting;

    /// <summary>Klick auf eine Antwort wie über die Buttons (Tests).</summary>
    internal void Click(ResponseKind kind, int? laterMinutes = null) => Answer(kind, laterMinutes);

    /// <summary>Anfrage zurückgezogen oder anderweitig erledigt: ohne Reaktion hinaus.</summary>
    public void Withdraw() => _choreographer?.Withdraw();

    /// <summary>Gegenstand in der Hand = Anfragetyp (beim Getränk das Lieblingsgetränk des Avatars), sofern das Rig ihn kennt.</summary>
    public static string? ItemOf(string typeId, AvatarRecipe? avatar = null) =>
        RequestType.ItemOf(typeId, avatar) is var item && item != "none" && AvatarCatalog.Items.Any(i => i.Id == item) ? item : null;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var source = (HwndSource)PresentationSource.FromVisual(this)!;
        OverlayNative.MakeNonActivating(source.Handle);
        source.AddHook(WndProc);
        var (x, y) = OverlayNative.CursorPosition();
        var monitors = OverlayNative.Monitors();
        if (monitors.Count > 0) _monitor = OverlayPlacement.MonitorAt(monitors, x, y);
        Place();
    }

    /// <summary>Unten rechts in den Arbeitsbereich; nach einem DPI-Wechsel erneut, weil Windows die Größe anpasst.</summary>
    private void Place()
    {
        if (_monitor is null || PresentationSource.FromVisual(this) is not HwndSource source) return;
        OverlayNative.MoveWindow(source.Handle, OverlayPlacement.WindowRect(_monitor, Width, Height));
    }

    private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != OverlayNative.WM_MOUSEACTIVATE) return IntPtr.Zero;
        handled = true;
        return OverlayNative.MA_NOACTIVATE;
    }

    private void Start()
    {
        if (_choreographer is not null) return;
        double dpi = _monitor?.DpiScale ?? VisualTreeHelper.GetDpi(this).DpiScaleX;
        int distance = RigCatalog.Size * PixelScaler.Factor(dpi) + OverlayPlacement.ToPixels(AvatarMargin, dpi);
        _choreographer = new OverlayChoreographer(_time, distance, mode: _item.Mode, reaction: _item.Reaction, emotion: _item.Emotion,
            item: Avatar.ItemOverride ?? Avatar.Recipe.Item);
        _choreographer.Changed += () => Dispatcher.BeginInvoke(Apply);
        CompositionTarget.Rendering += OnRendering;
        _choreographer.Start();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (_choreographer is null) return;
        double dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        WalkOffset.X = _choreographer.Offset / dpi;
        UpdateEffects(dpi);
    }

    /// <summary>Juice pro gezeichnetem Frame: Blinzeln, Hüpfer, Squash, Schatten und Partikel.</summary>
    private void UpdateEffects(double dpi)
    {
        string anim = Avatar.Animation;
        int frame = Avatar.CurrentFrame;
        _effects.Update(new EffectInput(anim, frame, Avatar.Mirrored, _choreographer!.IsMoving, Avatar.ItemOverride, InfoOf(anim, frame)));
        if (Avatar.Blink != _effects.Blink) Avatar.Blink = _effects.Blink;

        double unit = PixelScaler.Factor(dpi) / dpi;
        BounceOffset.Y = -_effects.Bounce * unit;
        SquashScale.ScaleX = _effects.Squash ? (RigCatalog.Size + 1.0) / RigCatalog.Size : 1;
        SquashScale.ScaleY = _effects.Squash ? (RigCatalog.Size - 1.0) / RigCatalog.Size : 1;
        BackEffects.Show(_effects.Back());
        FrontEffects.Show(_effects.Front());
    }

    /// <summary>Lage von Gegenstand und Mund im Frame (für Dampf und Rauch), je Frame einmal berechnet.</summary>
    private RigRenderInfo InfoOf(string anim, int frame)
    {
        if (_infos.TryGetValue((anim, frame), out var info)) return info;
        info = new RigRenderInfo();
        if (RigCatalog.Anims.Any(a => a.Id == anim))
            RigRenderer.RenderFrame(Avatar.Recipe with { Item = Avatar.ItemOverride ?? Avatar.Recipe.Item }, anim, frame, new RigRenderOptions { Info = info });
        return _infos[(anim, frame)] = info;
    }

    private void Apply()
    {
        if (_choreographer is not { } c) return;
        Avatar.Mirrored = c.Mirrored;
        Avatar.Loop = c.Loop;
        Avatar.Animation = c.Animation;
        if (c.Phase != OverlayPhase.Waiting && c.Animation != _lastAnim)
        {
            if (c.Phase == OverlayPhase.WalkIn) _sound?.Play(Jingle.Hello);
            else if (c.Animation is "happy" or "backflip" or "dance" or "spin" or "mog") _sound?.Play(Jingle.Happy);
            else if (c.Animation == "sad") _sound?.Play(Jingle.Sad);
            _lastAnim = c.Animation;
        }

        if (c.BubbleVisible && !_bubbleShown) PopBubble();
        else if (!c.BubbleVisible && _bubbleShown) HideBubble();

        if (c.Phase == OverlayPhase.Idle && _item.DemoResponse is { } demo && !_demoStarted) RunDemo(demo);
        if (c.Phase == OverlayPhase.Done) Close();
    }

    /// <summary>Sprechblase ploppt mit Overshoot auf.</summary>
    private void PopBubble()
    {
        _bubbleShown = true;
        AnswerButtons.Visibility = _item.Mode == OverlayMode.Request ? Visibility.Visible : Visibility.Collapsed;
        LaterButtons.Visibility = Visibility.Collapsed;
        ChallengeButtons.Visibility = _item.Mode == OverlayMode.Challenge && _choreographer?.Resolved != true ? Visibility.Visible : Visibility.Collapsed;
        MogButtons.Visibility = _item.Mode == OverlayMode.Mog ? Visibility.Visible : Visibility.Collapsed;
        ReminderButtons.Visibility = _item.Mode is OverlayMode.Reminder or OverlayMode.Message ? Visibility.Visible : Visibility.Collapsed;
        ReplyButton.Content = _item.ReplyLabel ?? "Antworten";
        ReplyButton.Visibility = _item.Mode == OverlayMode.Message && !_item.IsLocal ? Visibility.Visible : Visibility.Collapsed;
        Bubble.Visibility = Visibility.Visible;
        var pop = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 },
        };
        BubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        BubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }

    private void HideBubble()
    {
        _bubbleShown = false;
        BubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        BubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        Bubble.Visibility = Visibility.Hidden;
    }

    /// <summary>Debug „Alle Animationen abspielen“: einmal benutzen, dann selbst antworten.</summary>
    private void RunDemo(ResponseKind response)
    {
        _demoStarted = true;
        _choreographer!.PlayUse();
        var delay = OverlayChoreographer.AnimationLength("use", Avatar.ItemOverride ?? Avatar.Recipe.Item) + TimeSpan.FromSeconds(1);
        _demoTimer = _time.CreateTimer(_ => Dispatcher.BeginInvoke(() => Answer(response, response == ResponseKind.Later ? IncomingRequestStore.LaterChoices[0] : null)),
            null, delay, Timeout.InfiniteTimeSpan);
    }

    private void Answer(ResponseKind kind, int? laterMinutes)
    {
        if (_choreographer?.Respond(kind) == true) Responded?.Invoke(kind, laterMinutes);
    }

    private void OnAcceptClick(object sender, RoutedEventArgs e) => Answer(ResponseKind.Accept, null);

    /// <summary>
    /// Mogg-Battle: Foto wählen; null = abgebrochen. Ist es gesetzt, gibt es „📷 Mit Foto“.
    /// Fehler meldet der Aufrufer selbst und liefert dann null.
    /// </summary>
    public Func<Task<byte[]?>>? PickMogPhoto
    {
        get => _pickMogPhoto;
        set
        {
            _pickMogPhoto = value;
            MogPhotoButton.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    private Func<Task<byte[]?>>? _pickMogPhoto;

    /// <summary>Mogg-Battle mit Foto angenommen (statt <see cref="Responded"/>).</summary>
    public event Action<byte[]>? MogPhotoChosen;

    private async void OnMogPhotoClick(object sender, RoutedEventArgs e) => await AcceptWithPhotoAsync();

    /// <summary>Foto wählen und damit annehmen; während der Dialog offen ist, wartet der Avatar.</summary>
    internal async Task AcceptWithPhotoAsync()
    {
        if (_item.Mode != OverlayMode.Mog || _pickMogPhoto is not { } pick || _choreographer is not { } c || !c.Pause()) return;
        var photo = await pick();
        if (photo is null)
        {
            c.Resume();
            return;
        }
        if (c.Respond(ResponseKind.Accept)) MogPhotoChosen?.Invoke(photo);
    }
    private void OnDeclineClick(object sender, RoutedEventArgs e) => Answer(ResponseKind.Decline, null);

    private void OnOkClick(object sender, RoutedEventArgs e) => _choreographer?.Dismiss();

    /// <summary>Nachricht beantworten: Avatar geht, der Dialog öffnet sich mit dem Absender als Empfänger.</summary>
    private void OnReplyClick(object sender, RoutedEventArgs e) => Reply();

    internal void Reply()
    {
        if (_item.Mode != OverlayMode.Message && !(_item.Mode == OverlayMode.Challenge && _choreographer?.Resolved == true)) return;
        _choreographer?.Dismiss();
        ReplyRequested?.Invoke();
    }

    private void OnHandClick(object sender, RoutedEventArgs e) => Choose((RpsHand)((Button)sender).Tag);

    private void OnChallengeDeclineClick(object sender, RoutedEventArgs e) => Choose(null);

    /// <summary>Herausforderung beantworten wie über die Buttons (Tests). null = ablehnen.</summary>
    internal void Choose(RpsHand? hand)
    {
        if (_item.Mode != OverlayMode.Challenge || _choreographer is not { } c) return;
        if (hand is null)
        {
            if (c.Respond(ResponseKind.Decline)) HandChosen?.Invoke(null);
            return;
        }
        if (!c.Hold()) return;
        ChallengeButtons.Visibility = Visibility.Collapsed;
        BubbleText.Text = $"Du: {Games.RpsTexts.Button(hand.Value)} … und {_item.Request.FromDisplayName}?";
        HandChosen?.Invoke(hand);
    }

    /// <summary>
    /// Herausforderung entschieden: Ergebnis in die Blase, der Avatar spielt <paramref name="emotion"/>,
    /// dazu „Revanche“ und „OK“.
    /// </summary>
    public void ShowResult(string text, Emotion emotion)
    {
        if (_item.Mode != OverlayMode.Challenge || _choreographer?.Resolve(emotion) != true) return;
        BubbleText.Text = text;
        ChallengeButtons.Visibility = Visibility.Collapsed;
        ReminderButtons.Visibility = Visibility.Visible;
        ReplyButton.Content = _item.ReplyLabel ?? "Revanche";
        ReplyButton.Visibility = _item.IsLocal ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnLaterClick(object sender, RoutedEventArgs e)
    {
        AnswerButtons.Visibility = Visibility.Collapsed;
        LaterButtons.Visibility = Visibility.Visible;
    }

    private void OnLaterBackClick(object sender, RoutedEventArgs e)
    {
        LaterButtons.Visibility = Visibility.Collapsed;
        AnswerButtons.Visibility = Visibility.Visible;
    }

    private void OnLaterMinutesClick(object sender, RoutedEventArgs e) =>
        Answer(ResponseKind.Later, (int)((Button)sender).Tag);

    private void OnClosed(object? sender, EventArgs e)
    {
        CompositionTarget.Rendering -= OnRendering;
        _demoTimer?.Dispose();
        _choreographer?.Dispose();
    }

    /// <summary>Kleines Bild des Gegenstands aus dem Rig (Ausschnitt eines Idle-Frames), null ohne Gegenstand.</summary>
    private static BitmapSource? ItemIconOf(string? item)
    {
        if (item is null) return null;
        const int scale = 2;
        var recipe = new AvatarRecipe { Item = item };
        var info = new RigRenderInfo();
        RigRenderer.RenderFrame(recipe, "idle", 0, new RigRenderOptions { Info = info });
        if (info.Item is not { } r) return null;
        var full = AvatarFrameCache.Render(recipe, "idle", 0, sticker: false, scale: scale);
        int x = Math.Clamp(r.X, 0, RigCatalog.Size - 1), y = Math.Clamp(r.Y, 0, RigCatalog.Size - 1);
        int w = Math.Min(r.W, RigCatalog.Size - x), h = Math.Min(r.H, RigCatalog.Size - y);
        if (w <= 0 || h <= 0) return null;
        var icon = new CroppedBitmap(full, new Int32Rect(x * scale, y * scale, w * scale, h * scale));
        icon.Freeze();
        return icon;
    }
}
