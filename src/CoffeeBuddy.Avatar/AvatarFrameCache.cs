using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoffeeBuddy.Avatar.Rig;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Avatar;

/// <summary>Schlüssel eines gecachten Frames.</summary>
public sealed record AvatarFrameKey(string RecipeHash, string Anim, int Frame, string? ItemOverride, bool Mirrored, bool Blink, bool Sticker, int Scale);

/// <summary>
/// Cache gerenderter Rig-Frames als eingefrorene <see cref="BitmapSource"/> (Bgra32), bereits gespiegelt
/// und pixelscharf skaliert. LRU mit Obergrenze; threadsicher.
/// </summary>
public sealed class AvatarFrameCache(int capacity = 2000)
{
    public static AvatarFrameCache Shared { get; } = new();

    private readonly object _gate = new();
    private readonly Dictionary<AvatarFrameKey, LinkedListNode<(AvatarFrameKey Key, BitmapSource Bitmap)>> _map = new();
    private readonly LinkedList<(AvatarFrameKey Key, BitmapSource Bitmap)> _lru = new();

    public int Count { get { lock (_gate) return _map.Count; } }

    /// <summary>Hash des kanonischen Rezept-JSON.</summary>
    public static string RecipeHash(AvatarRecipe recipe) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(recipe, CoffeeBuddyJson.Options))));

    public BitmapSource Get(AvatarRecipe recipe, string anim, int frame, string? itemOverride = null,
        bool mirrored = false, bool blink = false, bool sticker = true, int scale = 1)
    {
        var key = new AvatarFrameKey(RecipeHash(recipe), anim, frame, itemOverride, mirrored, blink, sticker, scale);
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var hit))
            {
                _lru.Remove(hit);
                _lru.AddFirst(hit);
                return hit.Value.Bitmap;
            }
        }

        var bitmap = Render(recipe, anim, frame, itemOverride, mirrored, blink, sticker, scale);
        lock (_gate)
        {
            if (_map.TryGetValue(key, out var raced)) return raced.Value.Bitmap;
            _map[key] = _lru.AddFirst((key, bitmap));
            while (_map.Count > capacity)
            {
                _map.Remove(_lru.Last!.Value.Key);
                _lru.RemoveLast();
            }
        }
        return bitmap;
    }

    /// <summary>Rendert ohne Cache (RGBA→BGRA, Spiegeln, Skalieren) und friert das Ergebnis ein.</summary>
    public static BitmapSource Render(AvatarRecipe recipe, string anim, int frame, string? itemOverride = null,
        bool mirrored = false, bool blink = false, bool sticker = true, int scale = 1)
    {
        const int size = RigCatalog.Size;
        var r = itemOverride is null ? recipe : recipe with { Item = itemOverride };
        var pixels = RigRenderer.RenderFrame(r, anim, frame, new RigRenderOptions { Blink = blink, Sticker = sticker });
        if (mirrored) pixels = PixelScaler.Mirror(pixels, size, size);
        pixels = PixelScaler.Scale(PixelScaler.RgbaToBgra(pixels), size, size, scale);
        int s = size * scale;
        var bitmap = BitmapSource.Create(s, s, 96, 96, PixelFormats.Bgra32, null, pixels, s * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>Nur ein Gegenstand (<see cref="RigRenderer.RenderItem"/>), <paramref name="scale"/>-fach vergrößert; null, wenn es kein Bild gibt.</summary>
    public static BitmapSource? RenderItem(string id, int scale = 1, bool sticker = true)
    {
        if (RigRenderer.RenderItem(id, out var w, out var h, sticker) is not { } rgba) return null;
        var pixels = PixelScaler.Scale(PixelScaler.RgbaToBgra(rgba), w, h, scale);
        var bitmap = BitmapSource.Create(w * scale, h * scale, 96, 96, PixelFormats.Bgra32, null, pixels, w * scale * 4);
        bitmap.Freeze();
        return bitmap;
    }
}
