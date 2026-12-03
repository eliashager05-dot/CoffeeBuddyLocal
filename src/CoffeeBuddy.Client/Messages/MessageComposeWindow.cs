using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Messages;

/// <summary>
/// Nachricht verfassen: Empfänger und Gefühl als Kacheln wählen, optional kurzer Text und GIF oder ein Bild vom PC
/// (Datei wählen, mit Strg+V einfügen oder ins Fenster ziehen).
/// Pixel-Optik wie Avatar-Editor und Räume-Fenster (<c>Theme/PixelTheme.xaml</c>).
/// </summary>
public sealed class MessageComposeWindow : Window
{
    private const double ContentWidth = 320;

    private static readonly Uri Theme = new("/CoffeeBuddy.Client;component/Theme/PixelTheme.xaml", UriKind.Relative);
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A));

    private readonly MessageSender _sender;
    private readonly Dictionary<string, CheckBox> _recipients = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Emotion, RadioButton> _emotions = [];
    private readonly TextBox _text = new()
    {
        MaxLength = BuddyMessage.MaxTextLength, Height = 64, Margin = new Thickness(0, 0, 0, 2),
        TextWrapping = TextWrapping.Wrap, AcceptsReturn = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
    };
    private readonly TextBlock _counter = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _error = new()
    {
        Foreground = Accent, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        Visibility = Visibility.Collapsed,
    };
    private readonly Button _send = new() { Content = "Senden", IsDefault = true, MinWidth = 90 };
    private readonly TextBlock _replyTo = new() { FontStyle = FontStyles.Italic, Margin = new Thickness(0, 0, 0, 10), Visibility = Visibility.Collapsed };
    private readonly TextBlock _subtitle = new()
    {
        Text = "Nachricht", FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0xA9, 0xC4)),
        Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    private readonly GifPicker _gif;
    private readonly Image _preview = new()
    {
        MaxWidth = ContentWidth, MaxHeight = 140, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
        HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0),
    };
    private readonly TextBlock _imageInfo = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 150 };
    private readonly Button _removeImage = new() { Content = "Entfernen", Visibility = Visibility.Collapsed };
    private readonly StackPanel _imageBox = new() { Visibility = Visibility.Collapsed };

    /// <summary>Gewähltes Bild, schon versandfertig (<see cref="ImageFiles"/>); null = keins.</summary>
    internal byte[]? SelectedImage { get; private set; }

    public MessageComposeWindow(MessageSender sender, IReadOnlyList<BuddyInfo> buddies, IEnumerable<string> preselected, Emotion emotion,
        Func<string, Task<IReadOnlyList<GifInfo>>> searchGifs)
    {
        _sender = sender;
        Resources.MergedDictionaries.Add((ResourceDictionary)Application.LoadComponent(Theme));
        _gif = new GifPicker(searchGifs);

        Title = "Coffee Buddy – Nachricht";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x24, 0x33));
        FontFamily = new FontFamily("Cascadia Mono, Consolas, Courier New");
        FontSize = 13;
        Foreground = new SolidColorBrush(Color.FromRgb(0x3A, 0x2A, 0x2E));
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;

        var card = new StackPanel { Width = ContentWidth };
        Styled("Hint", _replyTo);
        card.Children.Add(_replyTo);

        card.Children.Add(Heading("AN"));
        var people = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        if (buddies.Count == 0) people.Children.Add(Styled("Hint", new TextBlock { Text = "Niemand sonst online", Margin = new Thickness(0, 0, 0, 6) }));
        foreach (var buddy in buddies)
        {
            var box = new CheckBox { Content = buddy.DisplayName, ToolTip = buddy.UserId };
            box.Checked += (_, _) => Validate();
            box.Unchecked += (_, _) => Validate();
            _recipients[buddy.UserId] = box;
            people.Children.Add(box);
        }
        card.Children.Add(people);

        card.Children.Add(Heading("GEFÜHL"));
        var feelings = new WrapPanel { Margin = new Thickness(0, 0, 0, 8) };
        foreach (var e in MessageTexts.All)
        {
            var radio = new RadioButton { Content = MessageTexts.Label(e), GroupName = "emotion" };
            _emotions[e] = radio;
            feelings.Children.Add(radio);
        }
        card.Children.Add(feelings);

        var textHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
        DockPanel.SetDock(_counter, Dock.Right);
        textHeader.Children.Add(Styled("Hint", _counter));
        textHeader.Children.Add(Heading("TEXT (OPTIONAL)"));
        card.Children.Add(textHeader);
        _text.TextChanged += (_, _) => UpdateCounter();
        card.Children.Add(_text);
        card.Children.Add(_gif);
        card.Children.Add(ImagePanel());
        card.Children.Add(_error);

        Styled("PrimaryButton", _send);
        var cancel = new Button { Content = "Abbrechen", IsCancel = true, MinWidth = 90 };
        _send.Click += async (_, _) => await SendAsync();
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, -6) };
        buttons.Children.Add(_send);
        buttons.Children.Add(cancel);
        card.Children.Add(buttons);

        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        head.Children.Add(new TextBlock
        {
            Text = "☕ COFFEE BUDDY", FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center,
            Foreground = new SolidColorBrush(Color.FromRgb(0xF6, 0xEC, 0xD9)),
        });
        head.Children.Add(_subtitle);

        var root = new StackPanel { Margin = new Thickness(18, 12, 18, 6) };
        root.Children.Add(head);
        root.Children.Add(Styled("Card", new ContentControl { Content = card }));
        Content = root;

        Preset(preselected, emotion);
        UpdateCounter();
        AllowDrop = true;
        PreviewDragOver += OnDragOver;
        PreviewDrop += OnDrop;
        PreviewKeyDown += OnPreviewKeyDown;
        Loaded += (_, _) => _text.Focus();
    }

    /// <summary>Empfänger dazu ankreuzen und Emotion setzen (auch bei schon offenem Fenster).</summary>
    public void Preset(IEnumerable<string> preselected, Emotion emotion)
    {
        foreach (var id in preselected)
            if (_recipients.TryGetValue(id, out var box)) box.IsChecked = true;
        _emotions[emotion].IsChecked = true;
        Validate();
    }

    /// <summary>Zeigt, worauf geantwortet wird („Antwort auf: Bob: Kaffee?“).</summary>
    public void SetReplyTo(string quote)
    {
        Title = "Coffee Buddy – Antworten";
        _subtitle.Text = "Antworten";
        _replyTo.Text = $"Antwort auf: {quote}";
        _replyTo.Visibility = Visibility.Visible;
    }

    private IReadOnlyList<string> Selected => _recipients.Where(r => r.Value.IsChecked == true).Select(r => r.Key).ToList();

    private Emotion SelectedEmotion => _emotions.First(e => e.Value.IsChecked == true).Key;

    private void Validate() => _send.IsEnabled = Selected.Count > 0;

    private void UpdateCounter() => _counter.Text = $"{_text.Text.Length}/{BuddyMessage.MaxTextLength}";

    private T Styled<T>(string key, T element) where T : FrameworkElement
    {
        element.Style = (Style)Resources[key];
        return element;
    }

    private TextBlock Heading(string text) => Styled("Heading", new TextBlock { Text = text });

    private async Task SendAsync()
    {
        if (Selected.Count == 0) return;
        _send.IsEnabled = false;
        ShowError("");
        try
        {
            await _sender.SendAsync(Selected, SelectedEmotion, _text.Text, SelectedImage is null ? _gif.SelectedId : null, SelectedImage);
            Close();
        }
        catch (Exception ex)
        {
            ShowError(RequestTexts.Error(ex));
            Validate();
        }
    }

    private FrameworkElement ImagePanel()
    {
        var choose = new Button { Content = "Bild vom PC …", ToolTip = "PNG, JPG, GIF … – oder mit Strg+V einfügen bzw. ins Fenster ziehen" };
        choose.Click += (_, _) => ChooseFile();
        _removeImage.Click += (_, _) => SetImage(null);
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        bar.Children.Add(choose);
        bar.Children.Add(_removeImage);
        bar.Children.Add(Styled("Hint", _imageInfo));
        _imageInfo.Text = "oder Strg+V / hierher ziehen";
        _imageBox.Children.Add(_preview);

        var panel = new StackPanel();
        panel.Children.Add(bar);
        panel.Children.Add(_imageBox);
        return panel;
    }

    private void ChooseFile()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Bild auswählen", Filter = ImageFiles.DialogFilter };
        if (dialog.ShowDialog(this) == true) LoadImage(() => ImageFiles.FromFile(dialog.FileName));
    }

    /// <summary>Bild übernehmen; Fehler erscheinen unter dem Text.</summary>
    internal void LoadImage(Func<byte[]> load)
    {
        try
        {
            Mouse.OverrideCursor = Cursors.Wait;
            SetImage(load());
            ShowError("");
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            ShowError(ex.Message);
        }
        finally
        {
            Mouse.OverrideCursor = null;
        }
    }

    private void SetImage(byte[]? image)
    {
        SelectedImage = image;
        _preview.Source = null;
        if (image is null)
        {
            _imageBox.Visibility = Visibility.Collapsed;
            _removeImage.Visibility = Visibility.Collapsed;
            _imageInfo.Text = "oder Strg+V / hierher ziehen";
            _gif.IsEnabled = true;
            return;
        }
        // Statt GIF, nicht zusätzlich.
        _gif.Clear();
        _gif.IsExpanded = false;
        _gif.IsEnabled = false;
        ImageFiles.Show(_preview, image);
        _imageBox.Visibility = Visibility.Visible;
        _removeImage.Visibility = Visibility.Visible;
        var size = ImageFiles.SizeOf(image);
        _imageInfo.Text = (size is { } s ? $"{s.Width}×{s.Height}, " : "") + $"{Math.Max(1, image.Length / 1024)} KB";
    }

    private static string? DroppedImage(IDataObject data) =>
        data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files
            ? files.FirstOrDefault(ImageFiles.LooksLikeImage)
            : null;

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Effects = DroppedImage(e.Data) is null ? DragDropEffects.None : DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled = true;
        if (DroppedImage(e.Data) is { } path) LoadImage(() => ImageFiles.FromFile(path));
        else ShowError("Das ist keine Bilddatei.");
    }

    /// <summary>Strg+V mit einem Bild (Bildschirmfoto, kopiertes Bild oder Bilddatei) hängt es an; Text fügt das Textfeld ein.</summary>
    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || (Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        Func<byte[]>? load = null;
        try
        {
            if (Clipboard.ContainsData("PNG") && Clipboard.GetData("PNG") is MemoryStream png)
            {
                var bytes = png.ToArray();
                load = () => ImageFiles.FromBytes(bytes);
            }
            else if (Clipboard.ContainsImage() && Clipboard.GetImage() is BitmapSource bitmap)
                load = () => ImageFiles.FromBitmap(bitmap);
            else if (Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList().Cast<string>().FirstOrDefault(ImageFiles.LooksLikeImage) is { } path)
                load = () => ImageFiles.FromFile(path);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or System.Runtime.InteropServices.ExternalException)
        {
            return; // Zwischenablage gerade gesperrt: normal einfügen lassen
        }
        if (load is null) return;
        e.Handled = true;
        LoadImage(load);
    }

    private void ShowError(string text)
    {
        _error.Text = text;
        _error.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }
}
