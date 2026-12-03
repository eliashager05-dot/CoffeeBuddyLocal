using System.IO;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CoffeeBuddy.Client.Messages;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tests;

/// <summary>Bilder vom PC: verkleinern, Format, Transparenz, Fehler; dazu der Nachrichten-Dialog mit Bild.</summary>
[Collection(DesktopWindowCollection.Name)]
public sealed class ImageFilesTests
{
    private static void RunSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ex; }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null) throw new AggregateException(error);
    }

    /// <summary>Zufallsrauschen: lässt sich kaum komprimieren, wie ein großes Foto im schlimmsten Fall.</summary>
    private static BitmapSource Noise(int width, int height, PixelFormat format, byte? alpha = null)
    {
        var bytesPerPixel = format.BitsPerPixel / 8;
        var pixels = new byte[width * height * bytesPerPixel];
        new Random(42).NextBytes(pixels);
        if (alpha is { } a)
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = a;
        return BitmapSource.Create(width, height, 96, 96, format, null, pixels, width * bytesPerPixel);
    }

    private static byte[] Encode(BitmapEncoder encoder, BitmapSource bitmap)
    {
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static BitmapSource Decoded(byte[] data) => ImageFiles.Decode(data) ?? throw new InvalidOperationException("nicht lesbar");

    [Fact]
    public void LargePhoto_IsScaledDownAndFits() => RunSta(() =>
    {
        var file = Encode(new PngBitmapEncoder(), Noise(3000, 2000, PixelFormats.Bgr24));
        Assert.True(file.Length > Images.MaxBytes);

        var result = ImageFiles.FromBytes(file);

        Assert.True(Images.IsValid(result));
        var bitmap = Decoded(result);
        Assert.True(Math.Max(bitmap.PixelWidth, bitmap.PixelHeight) <= ImageFiles.MaxSide);
        Assert.Equal(3.0 / 2.0, (double)bitmap.PixelWidth / bitmap.PixelHeight, 1);
    });

    [Fact]
    public void SmallScreenshot_StaysPng() => RunSta(() =>
    {
        var pixels = new byte[400 * 300 * 3];
        for (var i = 0; i < pixels.Length; i += 3) pixels[i] = (byte)(i / 1200 % 2 * 255); // Streifen, gut komprimierbar
        var bitmap = BitmapSource.Create(400, 300, 96, 96, PixelFormats.Bgr24, null, pixels, 400 * 3);

        var result = ImageFiles.FromBitmap(bitmap);

        Assert.Equal("png", Images.Format(result));
        Assert.Equal((400, 300), ImageFiles.SizeOf(result));
    });

    [Fact]
    public void Transparency_IsKept() => RunSta(() =>
    {
        var result = ImageFiles.FromBitmap(Noise(64, 64, PixelFormats.Bgra32, alpha: 128));

        Assert.Equal("png", Images.Format(result));
        var bgra = new FormatConvertedBitmap(Decoded(result), PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        bgra.CopyPixels(new System.Windows.Int32Rect(10, 10, 1, 1), pixel, 4, 0);
        Assert.Equal(128, pixel[3]);
    });

    [Fact]
    public void ClipboardBitmapWithZeroAlpha_IsOpaque() => RunSta(() =>
    {
        var result = ImageFiles.FromBitmap(Noise(64, 64, PixelFormats.Bgra32, alpha: 0));

        var bgra = new FormatConvertedBitmap(Decoded(result), PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        bgra.CopyPixels(new System.Windows.Int32Rect(10, 10, 1, 1), pixel, 4, 0);
        Assert.Equal(255, pixel[3]);
    });

    [Fact]
    public void SmallGif_IsSentUnchanged() => RunSta(() =>
    {
        var gif = Encode(new GifBitmapEncoder(), Noise(50, 50, PixelFormats.Bgr24));
        Assert.Same(gif, ImageFiles.FromBytes(gif));
    });

    [Fact]
    public void NotAnImage_Throws() => RunSta(() =>
    {
        Assert.Throws<InvalidOperationException>(() => ImageFiles.FromBytes("kein Bild"u8.ToArray()));
        Assert.False(ImageFiles.Show(new Image(), "kein Bild"u8.ToArray()));
    });

    [Fact]
    public void FromFile_ReadsAndConverts() => RunSta(() =>
    {
        var path = Path.Combine(Path.GetTempPath(), $"coffeebuddy-{Guid.NewGuid():N}.bmp");
        File.WriteAllBytes(path, Encode(new BmpBitmapEncoder(), Noise(120, 80, PixelFormats.Bgr24)));
        try
        {
            var result = ImageFiles.FromFile(path);
            Assert.True(Images.IsValid(result));
            Assert.Equal((120, 80), ImageFiles.SizeOf(result));
        }
        finally { File.Delete(path); }
        Assert.Throws<InvalidOperationException>(() => ImageFiles.FromFile(path));
    });

    [Fact]
    public void ComposeWindow_ImageReplacesGif_AndIsSent() => RunSta(() =>
    {
        using var f = new RequestsFixture();
        var sender = new MessageSender(f.Connection, f.Directory, f.Notifier);
        var window = new MessageComposeWindow(sender, [RequestsFixture.Buddy("bob", "Bob")], ["bob"], Emotion.Wave,
            _ => Task.FromResult<IReadOnlyList<GifInfo>>([]));
        var image = ImageFiles.FromBitmap(Noise(40, 30, PixelFormats.Bgr24));

        window.LoadImage(() => image);

        Assert.Same(image, window.SelectedImage);
        var send = MessageComposeWindowFind.Buttons(window).Single(b => Equals(b.Content, "Senden"));
        send.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Contains(f.Connection.Calls, c => c == $"SendMessage bob Wave  image:{image.Length}");

        window.LoadImage(() => throw new InvalidOperationException("kaputt"));
        Assert.Same(image, window.SelectedImage);
    });
}

internal static class MessageComposeWindowFind
{
    public static IEnumerable<Button> Buttons(System.Windows.DependencyObject root)
    {
        foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {
            if (child is Button b) yield return b;
            foreach (var nested in Buttons(child)) yield return nested;
        }
    }
}
