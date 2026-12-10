namespace CoffeeBuddy.Client.Games;

/// <summary>Foto fürs Mogg-Battle wählen (auf dem UI-Thread aufrufen).</summary>
public interface IMogPhotoPicker
{
    /// <summary>Versandfertiges Foto oder null (abgebrochen). Wirft mit lesbarer Meldung, wenn das Bild nicht taugt.</summary>
    Task<byte[]?> PickAsync();
}
