using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using CoffeeBuddy.Client.Messages;
using Microsoft.Win32;

namespace CoffeeBuddy.Client.Games;

/// <summary>Datei-Dialog; das Foto wird klein gerechnet (in der Arena ist es nur so groß wie ein Avatar).</summary>
/// <remarks>
/// Aufgerufen wird aus dem Tray-Menü oder vom Overlay. Ein Dialog ohne Besitzer hängt sich an das gerade aktive Fenster –
/// beim Tray-Menü dessen Popup, das sich nach dem Klick schließt und den Dialog sofort mitnimmt; das Overlay wiederum
/// nimmt nie den Fokus. Darum erst warten, bis das Menü zu ist, und dann ein eigenes, unsichtbares Besitzerfenster
/// im Vordergrund.
/// </remarks>
public sealed class FileMogPhotoPicker : IMogPhotoPicker
{
    /// <summary>Längste Seite: reicht auch für die Kamerafahrt mit Zoom.</summary>
    public const int MaxSide = 512;

    public async Task<byte[]?> PickAsync()
    {
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);   // Tray-Menü erst ganz zumachen lassen

        var owner = new Window
        {
            Title = "Foto fürs Mogg-Battle",
            WindowStyle = WindowStyle.None,
            ResizeMode = ResizeMode.NoResize,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            Opacity = 0,
            ShowInTaskbar = false,
            Topmost = true,
            Width = 1,
            Height = 1,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
        };
        owner.Show();
        owner.Activate();
        try
        {
            var dialog = new OpenFileDialog { Title = "Foto fürs Mogg-Battle", Filter = ImageFiles.DialogFilter };
            if (dialog.ShowDialog(owner) != true) return null;
            return ImageFiles.FromFile(dialog.FileName, MaxSide);
        }
        finally
        {
            owner.Close();
        }
    }
}
