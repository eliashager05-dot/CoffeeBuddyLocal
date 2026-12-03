using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace CoffeeBuddy.Client.Messages;

/// <summary>Empfangenes Bild groß ansehen (Klick auf das Bild in der Sprechblase). Klick, Esc oder Enter schließt.</summary>
public sealed class ImageViewerWindow : Window
{
    public ImageViewerWindow(byte[] data, string fromName)
    {
        Title = $"Coffee Buddy – Bild von {fromName}";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.CanMinimize;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Topmost = true;
        Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x24, 0x33));

        var area = SystemParameters.WorkArea;
        var image = new Image
        {
            Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly,
            MaxWidth = area.Width * 0.85, MaxHeight = area.Height * 0.85, Cursor = Cursors.Hand,
        };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        ImageFiles.Show(image, data);
        image.MouseLeftButtonUp += (_, _) => Close();
        Content = new Border { Padding = new Thickness(8), Child = image };
        KeyDown += (_, e) =>
        {
            if (e.Key is Key.Escape or Key.Enter or Key.Space) Close();
        };
    }
}
