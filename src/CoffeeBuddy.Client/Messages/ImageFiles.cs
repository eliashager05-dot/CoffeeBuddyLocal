using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using CoffeeBuddy.Shared;
using XamlAnimatedGif;

namespace CoffeeBuddy.Client.Messages;

/// <summary>
/// Bilder vom eigenen PC für Nachrichten: vor dem Senden auf höchstens <see cref="MaxSide"/> Pixel und
/// <see cref="Images.MaxBytes"/> bringen, beim Empfänger anzeigen (UI-Thread).
/// </summary>
/// <remarks>
/// Neu kodiert wird immer (außer kleinen GIFs, die animiert bleiben sollen): das verkleinert Fotos und entfernt
/// nebenbei Metadaten wie den Aufnahmeort. Bildschirmfotos bleiben als PNG scharf, Fotos werden JPEG.
/// </remarks>
public static class ImageFiles
{
    /// <summary>Längste Seite nach dem Verkleinern.</summary>
    public const int MaxSide = 1280;
    private const int MinSide = 200;
    /// <summary>Größere Dateien werden gar nicht erst geöffnet.</summary>
    public const long MaxFileBytes = 50 * 1024 * 1024;

    /// <summary>Für den Datei-Dialog.</summary>
    public const string DialogFilter = "Bilder|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.tif;*.tiff;*.webp;*.ico|Alle Dateien|*.*";

    private static readonly string[] Extensions = [".png", ".jpg", ".jpeg", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".ico"];

    public static bool LooksLikeImage(string path) =>
        Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Datei lesen und versandfertig machen. Wirft <see cref="InvalidOperationException"/> mit lesbarer Meldung.</summary>
    /// <param name="maxSide">Längste Seite nach dem Verkleinern (höchstens <see cref="MaxSide"/>).</param>
    public static byte[] FromFile(string path, int maxSide = MaxSide)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new InvalidOperationException("Die Datei gibt es nicht (mehr).");
        if (info.Length > MaxFileBytes) throw new InvalidOperationException($"Die Datei ist zu groß (höchstens {MaxFileBytes / 1024 / 1024} MB).");
        return FromBytes(File.ReadAllBytes(path), maxSide);
    }

    /// <summary>Dateiinhalt versandfertig machen.</summary>
    /// <param name="maxSide">Längste Seite nach dem Verkleinern (höchstens <see cref="MaxSide"/>).</param>
    public static byte[] FromBytes(byte[] data, int maxSide = MaxSide)
    {
        if (Images.Format(data) == "gif" && data.Length <= Images.MaxBytes) return data; // bleibt animiert
        return Encode(Decode(data) ?? throw new InvalidOperationException("Das Bild kann Coffee Buddy nicht lesen."),
            Math.Clamp(maxSide, MinSide, MaxSide));
    }

    /// <summary>Bild (z. B. aus der Zwischenablage) versandfertig machen.</summary>
    public static byte[] FromBitmap(BitmapSource bitmap) => Encode(bitmap);

    /// <summary>Erstes Bild der Datei, nach EXIF-Ausrichtung gedreht; null, wenn es kein lesbares Bild ist.</summary>
    internal static BitmapSource? Decode(byte[] data)
    {
        try
        {
            using var stream = new MemoryStream(data, writable: false);
            var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            if (decoder.Frames.Count == 0) return null;
            var frame = decoder.Frames[0];
            var angle = Orientation(frame) switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
            return angle == 0 ? frame : new TransformedBitmap(frame, new RotateTransform(angle));
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or IOException or ArgumentException
                                       or InvalidOperationException or System.Runtime.InteropServices.COMException or OverflowException)
        {
            return null;
        }
    }

    private static int Orientation(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata is BitmapMetadata meta && meta.GetQuery("System.Photo.Orientation") is ushort value ? value : 1;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException
                                       or System.Runtime.InteropServices.COMException)
        {
            return 1;
        }
    }

    private static byte[] Encode(BitmapSource source, int maxSide = MaxSide)
    {
        if (source.PixelWidth <= 0 || source.PixelHeight <= 0) throw new InvalidOperationException("Das Bild ist leer.");
        for (var side = maxSide; side >= MinSide; side = side * 3 / 4)
        {
            var (pixels, width, height) = Pixels(source, side);
            var stride = width * 4;
            var transparent = HasTransparency(pixels);
            var bgra = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, stride);

            // PNG zuerst: hält Text und Kanten von Bildschirmfotos scharf und bewahrt Transparenz.
            var png = Save(new PngBitmapEncoder(), transparent ? bgra : new FormatConvertedBitmap(bgra, PixelFormats.Bgr24, null, 0));
            if (png.Length <= Images.MaxBytes) return png;

            Flatten(pixels);
            var opaque = new FormatConvertedBitmap(BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgr32, null, pixels, stride),
                PixelFormats.Bgr24, null, 0);
            foreach (var quality in (int[])[85, 70])
            {
                var jpeg = Save(new JpegBitmapEncoder { QualityLevel = quality }, opaque);
                if (jpeg.Length <= Images.MaxBytes) return jpeg;
            }
        }
        throw new InvalidOperationException("Das Bild lässt sich nicht klein genug machen.");
    }

    /// <summary>Auf höchstens <paramref name="side"/> Pixel verkleinert, als Bgra32.</summary>
    private static (byte[] Pixels, int Width, int Height) Pixels(BitmapSource source, int side)
    {
        var scale = Math.Min(1.0, (double)side / Math.Max(source.PixelWidth, source.PixelHeight));
        BitmapSource scaled = scale < 1 ? new TransformedBitmap(source, new ScaleTransform(scale, scale)) : source;
        var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth, height = bgra.PixelHeight;
        var pixels = new byte[width * height * 4];
        bgra.CopyPixels(pixels, width * 4, 0);

        // Manche Programme legen 32-Bit-Bilder mit Alpha 0 in die Zwischenablage: gemeint ist dann „undurchsichtig“.
        var allZero = true;
        for (var i = 3; i < pixels.Length; i += 4)
            if (pixels[i] != 0) { allZero = false; break; }
        if (allZero)
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return (pixels, width, height);
    }

    private static bool HasTransparency(byte[] bgra)
    {
        for (var i = 3; i < bgra.Length; i += 4)
            if (bgra[i] != 255) return true;
        return false;
    }

    /// <summary>Transparente Stellen auf Weiß (JPEG kennt keine Transparenz).</summary>
    private static void Flatten(byte[] bgra)
    {
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var a = bgra[i + 3];
            if (a == 255) continue;
            for (var c = 0; c < 3; c++) bgra[i + c] = (byte)((bgra[i + c] * a + 255 * (255 - a)) / 255);
            bgra[i + 3] = 255;
        }
    }

    private static byte[] Save(BitmapEncoder encoder, BitmapSource bitmap)
    {
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Zeigt ein empfangenes Bild (GIFs animiert). false = kein gültiges Bild.</summary>
    public static bool Show(Image image, byte[] data)
    {
        if (!Images.IsValid(data)) return false;
        if (Images.Format(data) == "gif")
        {
            AnimationBehavior.SetRepeatBehavior(image, RepeatBehavior.Forever);
            AnimationBehavior.SetSourceStream(image, new MemoryStream(data, writable: false));
            return true;
        }
        var bitmap = Decode(data);
        if (bitmap is null) return false;
        bitmap.Freeze();
        image.Source = bitmap;
        return true;
    }

    /// <summary>Pixelgröße des Bilds; null, wenn es nicht lesbar ist.</summary>
    public static (int Width, int Height)? SizeOf(byte[] data) =>
        Decode(data) is { } bitmap ? (bitmap.PixelWidth, bitmap.PixelHeight) : null;
}
