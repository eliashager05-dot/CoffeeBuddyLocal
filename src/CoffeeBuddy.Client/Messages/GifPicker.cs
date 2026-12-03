using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CoffeeBuddy.Client.Requests;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Messages;

/// <summary>
/// „GIF hinzufügen“ im Nachrichten-Dialog: aufklappen zeigt beliebte GIFs, Suchfeld sucht bei Giphy (über den Server),
/// Klick auf eine Kachel wählt sie, erneuter Klick hebt die Auswahl auf. Gesucht wird erst beim Aufklappen bzw. mit Enter,
/// damit das Abrufkontingent des Giphy-Keys nicht bei jedem Tastendruck schrumpft.
/// </summary>
public sealed class GifPicker : Expander
{
    private const double TileWidth = 96, TileHeight = 72;

    private static readonly Brush Selection = new SolidColorBrush(Color.FromRgb(0xC8, 0x50, 0x4A));

    private readonly Func<string, Task<IReadOnlyList<GifInfo>>> _search;
    private readonly TextBox _query = new() { MaxLength = Gifs.MaxQueryLength, Width = 226, Margin = new Thickness(0, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly WrapPanel _tiles = new() { Width = 300 };
    private readonly TextBlock _status = new() { Opacity = 0.7, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxWidth = 300, Margin = new Thickness(0, 4, 0, 0) };
    private readonly Dictionary<string, Border> _borders = [];
    private CancellationTokenSource? _loading;
    private bool _loaded;

    public GifPicker(Func<string, Task<IReadOnlyList<GifInfo>>> search)
    {
        _search = search;
        Header = "GIF hinzufügen";
        // Implizite Stile gelten nur für den exakten Typ; so greift das Expander-Aussehen des Fensters auch hier.
        SetResourceReference(StyleProperty, typeof(Expander));
        Margin = new Thickness(0, 4, 0, 0);

        var searchButton = new Button { Content = "Suchen", MinWidth = 70, Margin = new Thickness(0) };
        searchButton.Click += async (_, _) => await SearchAsync();
        _query.KeyDown += async (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true; // sonst „Senden“ (IsDefault)
            await SearchAsync();
        };
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 4) };
        bar.Children.Add(_query);
        bar.Children.Add(searchButton);

        var panel = new StackPanel();
        panel.Children.Add(bar);
        panel.Children.Add(new ScrollViewer
        {
            Content = _tiles, Height = 3 * (TileHeight + 4) + 4, Width = 320,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        panel.Children.Add(_status);
        panel.Children.Add(new TextBlock { Text = "Powered by GIPHY", FontSize = 10, Opacity = 0.6, Margin = new Thickness(0, 2, 0, 0), HorizontalAlignment = HorizontalAlignment.Right });
        Content = panel;

        Expanded += async (_, _) =>
        {
            if (_loaded) return;
            _loaded = true;
            await SearchAsync();
        };
    }

    /// <summary>Gewähltes GIF; null = keins.</summary>
    public string? SelectedId { get; private set; }

    private async Task SearchAsync()
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        _status.Text = "Lade …";
        try
        {
            var gifs = await _search(_query.Text.Trim());
            if (loading.IsCancellationRequested) return;
            ShowTiles(gifs, loading.Token);
            _status.Text = gifs.Count == 0 ? "Keine GIFs gefunden" : "";
        }
        catch (Exception ex)
        {
            if (loading.IsCancellationRequested) return;
            _status.Text = RequestTexts.Error(ex);
        }
    }

    private void ShowTiles(IReadOnlyList<GifInfo> gifs, CancellationToken ct)
    {
        _tiles.Children.Clear();
        _borders.Clear();
        // Gewähltes GIF bleibt gewählt, auch wenn es in den neuen Ergebnissen nicht vorkommt.
        foreach (var gif in gifs)
        {
            var image = new Image { Stretch = Stretch.UniformToFill, Width = TileWidth - 6, Height = TileHeight - 6 };
            var border = new Border
            {
                Width = TileWidth, Height = TileHeight, Margin = new Thickness(0, 0, 4, 4), Padding = new Thickness(0),
                BorderThickness = new Thickness(3), BorderBrush = gif.Id == SelectedId ? Selection : Brushes.Transparent,
                Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xF7, 0xE6)), ClipToBounds = true,
                Cursor = Cursors.Hand, ToolTip = string.IsNullOrWhiteSpace(gif.Title) ? null : gif.Title, Child = image,
            };
            border.MouseLeftButtonUp += (_, _) => Toggle(gif.Id);
            _borders[gif.Id] = border;
            _tiles.Children.Add(border);
            _ = GifLoader.ShowAsync(image, Gifs.PreviewUrl(gif.Id), ct);
        }
    }

    /// <summary>Auswahl aufheben (z. B. weil stattdessen ein Bild mitgeht).</summary>
    public void Clear()
    {
        if (SelectedId is { } id) Toggle(id);
    }

    private void Toggle(string id)
    {
        if (SelectedId is { } old && _borders.TryGetValue(old, out var previous)) previous.BorderBrush = Brushes.Transparent;
        SelectedId = SelectedId == id ? null : id;
        if (SelectedId is not null && _borders.TryGetValue(SelectedId, out var current)) current.BorderBrush = Selection;
        Header = SelectedId is null ? "GIF hinzufügen" : "GIF hinzufügen (1 gewählt)";
    }
}
