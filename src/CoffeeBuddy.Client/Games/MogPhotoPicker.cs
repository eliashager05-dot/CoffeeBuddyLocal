using System.Windows;
using CoffeeBuddy.Client.Messages;
using Microsoft.Win32;

namespace CoffeeBuddy.Client.Games;

/// <summary>Foto fürs Mogg-Battle wählen (auf dem UI-Thread).</summary>
public interface IMogPhotoPicker
{
    /// <summary>Versandfertiges Foto oder null (abgebrochen). Wirft mit lesbarer Meldung, wenn das Bild nicht taugt.</summary>
    byte[]? Pick(Window? owner = null);
}

/// <summary>Datei-Dialog; das Foto wird klein gerechnet (in der Arena ist es nur so groß wie ein Avatar).</summary>
public sealed class FileMogPhotoPicker : IMogPhotoPicker
{
    /// <summary>Längste Seite: reicht auch für die Kamerafahrt mit Zoom.</summary>
    public const int MaxSide = 512;

    public byte[]? Pick(Window? owner = null)
    {
        var dialog = new OpenFileDialog { Title = "Foto fürs Mogg-Battle", Filter = ImageFiles.DialogFilter };
        if ((owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner)) != true) return null;
        return ImageFiles.FromFile(dialog.FileName, MaxSide);
    }
}
