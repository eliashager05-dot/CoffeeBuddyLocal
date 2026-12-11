using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>Ein Pixelbild (ARGB) ohne WPF – damit sich die Grafik auch in Tests und Vorschauen rendern lässt.</summary>
public sealed class PixelImage(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public uint[] Pixels { get; } = new uint[width * height];

    public uint Get(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height ? Pixels[y * Width + x] : 0;

    /// <summary>Setzt ein Pixel; halbtransparente Farben werden darübergelegt.</summary>
    public void Set(int x, int y, uint c)
    {
        if (x < 0 || y < 0 || x >= Width || y >= Height) return;
        var a = c >> 24;
        if (a == 0) return;
        ref var p = ref Pixels[y * Width + x];
        if (a == 255 || p >> 24 == 0) { p = c; return; }
        p = SaboteurArt.Mix(p, c | 0xFF000000, a / 255.0) | (p & 0xFF000000);
    }

    public void Fill(int x, int y, int w, int h, uint c)
    {
        for (var j = y; j < y + h; j++)
            for (var i = x; i < x + w; i++)
                Set(i, j, c);
    }

    public void Outline(int x, int y, int w, int h, uint c)
    {
        Fill(x, y, w, 1, c);
        Fill(x, y + h - 1, w, 1, c);
        Fill(x, y, 1, h, c);
        Fill(x + w - 1, y, 1, h, c);
    }

    public void Ellipse(double cx, double cy, double rx, double ry, uint c)
    {
        for (var j = (int)Math.Floor(cy - ry); j <= (int)Math.Ceiling(cy + ry); j++)
            for (var i = (int)Math.Floor(cx - rx); i <= (int)Math.Ceiling(cx + rx); i++)
            {
                var dx = (i + 0.5 - cx) / rx;
                var dy = (j + 0.5 - cy) / ry;
                if (dx * dx + dy * dy <= 1) Set(i, j, c);
            }
    }

    /// <summary>Oberste Zeile mit sichtbaren Pixeln (für Markierungen über Möbeln).</summary>
    public int TopRow()
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                if (Pixels[y * Width + x] >> 24 > 0x80) return y;
        return Height;
    }

    /// <summary>BGRA-Bytes (nicht vormultipliziert) für WPF.</summary>
    public byte[] ToBgra()
    {
        var bytes = new byte[Pixels.Length * 4];
        for (var i = 0; i < Pixels.Length; i++)
        {
            var c = Pixels[i];
            bytes[i * 4] = (byte)c;
            bytes[i * 4 + 1] = (byte)(c >> 8);
            bytes[i * 4 + 2] = (byte)(c >> 16);
            bytes[i * 4 + 3] = (byte)(c >> 24);
        }
        return bytes;
    }
}

/// <summary>
/// Die Rösterei als Pixel-Art, von schräg oben: Böden je Raum, Wände mit sichtbarer Vorderseite (wie bei vielen
/// Top-Down-Spielen), Lüftungsgitter und die Einrichtung. Alles wird hier gezeichnet, keine fremden Grafiken.
/// </summary>
public static class SaboteurArt
{
    /// <summary>Pixel je Kachel.</summary>
    public const int P = 32;

    /// <summary>Wandvorderseite in Kacheln.</summary>
    public const int WallRows = 2;

    /// <summary>Möbel-Sprites sind eine Kachel breit und zwei hoch; unten bündig mit ihrer Kachel.</summary>
    public const int SpriteHeight = 2 * P;

    public static int MapWidth => SaboteurMap.Width * P;
    public static int MapHeight => SaboteurMap.Height * P;

    private const uint Outline = 0xFF2E2226, WallTop = 0xFF3D2F36, WallTopRim = 0xFF5A4650, Void = 0xFF1C1720;

    // ---------- Farben ----------

    public static uint Rgb(uint rgb) => 0xFF000000 | rgb;

    public static uint Shade(uint c, double f)
    {
        byte S(int shift) => (byte)Math.Clamp((int)Math.Round(((c >> shift) & 0xFF) * f), 0, 255);
        return (c & 0xFF000000) | ((uint)S(16) << 16) | ((uint)S(8) << 8) | S(0);
    }

    public static uint Mix(uint a, uint b, double t)
    {
        byte M(int shift) => (byte)Math.Round(((a >> shift) & 0xFF) * (1 - t) + ((b >> shift) & 0xFF) * t);
        return 0xFF000000 | ((uint)M(16) << 16) | ((uint)M(8) << 8) | M(0);
    }

    /// <summary>Feste Zufallszahl 0..1 je Position (immer gleich, damit die Map nicht flackert).</summary>
    private static double Noise(int x, int y, int seed = 0)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + seed * 982451653);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xFFFF) / 65535.0;
        }
    }

    // ---------- Map ----------

    private enum Cell { Void, Floor, Face, Top }

    private static (Cell Kind, int Depth) Classify(int x, int y)
    {
        if (SaboteurMap.IsFloor(x, y)) return (Cell.Floor, 0);
        for (var d = 1; d <= WallRows; d++)
        {
            if (SaboteurMap.IsFloor(x, y + d)) return (Cell.Face, d);
            if (y + d >= SaboteurMap.Height) break;
        }
        for (var j = -1; j <= 1; j++)
            for (var i = -1; i <= 1; i++)
                if (SaboteurMap.IsFloor(x + i, y + j) || (Classify2(x + i, y + j))) return (Cell.Top, 0);
        return (Cell.Void, 0);
    }

    private static bool Classify2(int x, int y)
    {
        if (SaboteurMap.IsFloor(x, y)) return false;
        for (var d = 1; d <= WallRows; d++)
            if (SaboteurMap.IsFloor(x, y + d)) return true;
        return false;
    }

    /// <summary>Zu welchem Raum gehört eine Bodenkachel (Gänge: null).</summary>
    private static string? RoomOf(int x, int y) => SaboteurMap.RoomAt(x + 0.5, y + 0.5)?.Name;

    /// <summary>Die ganze Map ohne Möbel und Figuren.</summary>
    public static PixelImage Map()
    {
        var img = new PixelImage(MapWidth, MapHeight);
        var cells = new (Cell Kind, int Depth)[SaboteurMap.Width, SaboteurMap.Height];
        for (var x = 0; x < SaboteurMap.Width; x++)
            for (var y = 0; y < SaboteurMap.Height; y++)
                cells[x, y] = Classify(x, y);
        Cell KindAt(int x, int y) => x < 0 || y < 0 || x >= SaboteurMap.Width || y >= SaboteurMap.Height ? Cell.Void : cells[x, y].Kind;

        for (var cy = 0; cy < SaboteurMap.Height; cy++)
            for (var cx = 0; cx < SaboteurMap.Width; cx++)
            {
                var (kind, depth) = cells[cx, cy];
                switch (kind)
                {
                    case Cell.Floor:
                        DrawFloor(img, cx, cy, KindAt);
                        break;
                    case Cell.Face:
                        DrawFace(img, cx, cy, depth, RoomOf(cx, cy + depth), KindAt);
                        break;
                    case Cell.Top:
                        DrawTop(img, cx, cy, KindAt);
                        break;
                    default:
                        for (var j = 0; j < P; j++)
                            for (var i = 0; i < P; i++)
                                img.Set(cx * P + i, cy * P + j, Noise(cx * P + i, cy * P + j, 9) < 0.04 ? 0xFF241E29 : Void);
                        break;
                }
            }

        DrawRug(img, 20, 13, 6, 4);
        DrawDecorations(img, cells);
        foreach (var v in SaboteurMap.Vents) DrawVent(img, v.X * P, v.Y * P);
        DrawLoadingLines(img);
        return img;
    }

    private static void DrawFloor(PixelImage img, int cx, int cy, Func<int, int, Cell> kindAt)
    {
        var room = RoomOf(cx, cy);
        for (var j = 0; j < P; j++)
            for (var i = 0; i < P; i++)
            {
                int px = cx * P + i, py = cy * P + j;
                var c = FloorColor(room, cx, cy, px, py);
                // Schatten unter der Wand und an den Seiten, damit der Raum Tiefe bekommt
                if (kindAt(cx, cy - 1) != Cell.Floor && j < 8) c = Shade(c, 0.62 + j * 0.045);
                if (kindAt(cx - 1, cy) != Cell.Floor && i < 4) c = Shade(c, 0.72 + i * 0.06);
                if (kindAt(cx + 1, cy) != Cell.Floor && i >= P - 3) c = Shade(c, 0.8);
                // Schwelle zwischen Raum und Gang
                if (j == 0 && kindAt(cx, cy - 1) == Cell.Floor && RoomOf(cx, cy - 1) != room) c = Shade(c, 0.7);
                if (i == 0 && kindAt(cx - 1, cy) == Cell.Floor && RoomOf(cx - 1, cy) != room) c = Shade(c, 0.7);
                img.Set(px, py, c);
            }
    }

    private static uint FloorColor(string? room, int cx, int cy, int px, int py)
    {
        var n = Noise(px, py);
        switch (room)
        {
            case "Röstraum":   // dunkle Dielen
            case null:          // Gänge: helle Dielen
            {
                var dark = room is not null;
                var plank = py / 8;
                var offset = (int)(Noise(plank, 0, 3) * 64);
                var end = (px + offset) % 64 == 0;
                var baseC = dark ? 0xFF7E5236u : 0xFFB48C5Eu;
                var tone = Shade(baseC, 0.92 + Noise(plank, (px + offset) / 64, 5) * 0.16);
                if (py % 8 == 7 || end) return Shade(tone, 0.72);
                if (py % 8 == 0) tone = Shade(tone, 1.08);
                return n < 0.08 ? Shade(tone, 0.94) : tone;
            }
            case "Theke":   // Schachbrett-Fliesen
            {
                var even = ((px / 16) + (py / 16)) % 2 == 0;
                var c = even ? 0xFFEDE0C4u : 0xFF9C6B4Bu;
                if (px % 16 == 15 || py % 16 == 15) return Shade(c, 0.85);
                return n < 0.05 ? Shade(c, 0.97) : c;
            }
            case "Mühle":   // Steinplatten
            {
                var row = py / 16;
                var sx = px + (row % 2) * 8;
                var c = Shade(0xFFB3AA9Au, 0.93 + Noise(sx / 16, row, 7) * 0.12);
                if (py % 16 == 15 || sx % 16 == 15) return 0xFF8A8174;
                return n < 0.1 ? Shade(c, 0.95) : c;
            }
            case "Lager":   // Beton
            {
                var c = Shade(0xFFA0968Au, 0.95 + n * 0.08);
                if (px % 64 == 0 || py % 64 == 0) return Shade(c, 0.88);
                return Noise(px, py, 2) < 0.03 ? Shade(c, 0.8) : c;
            }
            case "Pausenraum":   // warme Dielen, senkrecht
            {
                var plank = px / 8;
                var offset = (int)(Noise(plank, 1, 4) * 64);
                var tone = Shade(0xFFC99A63u, 0.93 + Noise(plank, (py + offset) / 64, 6) * 0.14);
                if (px % 8 == 7 || (py + offset) % 64 == 0) return Shade(tone, 0.76);
                return n < 0.07 ? Shade(tone, 0.95) : tone;
            }
            case "Labor":   // kleine weiße Fliesen
            {
                var c = 0xFFE3ECE8u;
                if (px % 8 == 7 || py % 8 == 7) return 0xFFB7C9C2;
                return n < 0.05 ? 0xFFD8E3DE : c;
            }
            case "Lieferrampe":   // dunkler Beton
            {
                var c = Shade(0xFF8F8E84u, 0.94 + n * 0.1);
                return Noise(px, py, 8) < 0.04 ? Shade(c, 0.82) : c;
            }
            case "Büro":   // Teppich
            {
                var c = 0xFFB8A6BEu;
                return ((px + py) % 4 == 0) ? 0xFFAE9BB4 : n < 0.15 ? 0xFFC0AFC6 : c;
            }
            default:
                return 0xFF999999;
        }
    }

    private static (uint Paper, uint Pattern) Wallpaper(string? room) => room switch
    {
        "Röstraum" => (0xFFB5674E, 0xFFA45B44),
        "Theke" => (0xFF6E9A7E, 0xFF628C71),
        "Mühle" => (0xFF8C94A8, 0xFF7F879B),
        "Lager" => (0xFF9A8B72, 0xFF8D7F67),
        "Pausenraum" => (0xFFE0B860, 0xFFD3A951),
        "Labor" => (0xFFCFE0DA, 0xFFC0D3CC),
        "Lieferrampe" => (0xFF7D8088, 0xFF71747C),
        "Büro" => (0xFF8E7BA6, 0xFF826F99),
        _ => (0xFFC4A57E, 0xFFB79870),
    };

    private static void DrawFace(PixelImage img, int cx, int cy, int depth, string? room, Func<int, int, Cell> kindAt)
    {
        var (paper, pattern) = Wallpaper(room);
        const uint trim = 0xFF5A3A2A, panel = 0xFF8A5C3E, panelDark = 0xFF6F4830, baseboard = 0xFF3E2A22;
        var leftEdge = kindAt(cx - 1, cy) != Cell.Face;
        var rightEdge = kindAt(cx + 1, cy) != Cell.Face;
        for (var j = 0; j < P; j++)
            for (var i = 0; i < P; i++)
            {
                int px = cx * P + i, py = cy * P + j;
                var fy = (WallRows - depth) * P + j;   // 0 = Oberkante der Wand
                uint c;
                if (fy < 4) c = fy == 0 ? 0xFF7A5442 : trim;
                else if (fy < 38)
                {
                    c = room switch
                    {
                        "Theke" or "Büro" => px % 8 < 4 ? paper : pattern,                     // Streifen
                        "Pausenraum" => (px / 4 + fy / 4) % 4 == 0 ? pattern : paper,          // Rauten
                        "Labor" or "Mühle" or "Lieferrampe" => (fy - 4) % 12 == 11 || ((px + (fy - 4) / 12 * 12) % 24 == 0) ? Shade(paper, 0.88) : paper,   // Kacheln/Platten
                        _ => (px % 12 == 0 && fy % 6 < 3) ? pattern : paper,
                    };
                    if (fy < 8) c = Shade(c, 0.86);   // Schatten der Leiste
                }
                else if (fy < 41) c = fy == 38 ? 0xFF7A5442 : trim;
                else if (fy < 58) c = (px % 16 == 0) ? panelDark : (fy == 41 ? Shade(panel, 1.12) : panel);
                else c = baseboard;
                if ((leftEdge && i < 2) || (rightEdge && i >= P - 2)) c = Shade(c, 0.6);
                img.Set(px, py, c);
            }
    }

    private static void DrawTop(PixelImage img, int cx, int cy, Func<int, int, Cell> kindAt)
    {
        for (var j = 0; j < P; j++)
            for (var i = 0; i < P; i++)
            {
                int px = cx * P + i, py = cy * P + j;
                var c = WallTop;
                // Kante zu Boden oder Wandfläche
                if ((j >= P - 3 && kindAt(cx, cy + 1) is Cell.Floor or Cell.Face)
                    || (i < 3 && kindAt(cx - 1, cy) is Cell.Floor)
                    || (i >= P - 3 && kindAt(cx + 1, cy) is Cell.Floor)
                    || (j < 3 && kindAt(cx, cy - 1) is Cell.Floor))
                    c = WallTopRim;
                if ((j == P - 1 && kindAt(cx, cy + 1) is Cell.Floor or Cell.Face)
                    || (i == 0 && kindAt(cx - 1, cy) is Cell.Floor)
                    || (i == P - 1 && kindAt(cx + 1, cy) is Cell.Floor)
                    || (j == 0 && kindAt(cx, cy - 1) is Cell.Floor))
                    c = Outline;
                img.Set(px, py, c);
            }
    }

    private static void DrawVent(PixelImage img, int x, int y)
    {
        img.Fill(x + 2, y + 4, 28, 24, 0xFF5E6068);
        img.Outline(x + 2, y + 4, 28, 24, Outline);
        img.Fill(x + 5, y + 7, 22, 18, 0xFF24252B);
        for (var j = y + 8; j < y + 24; j += 4) img.Fill(x + 5, j, 22, 2, 0xFF7C7F88);
        foreach (var (sx, sy) in new[] { (x + 3, y + 5), (x + 28, y + 5), (x + 3, y + 26), (x + 28, y + 26) }) img.Set(sx, sy, 0xFFB7BAC2);
    }

    private static void DrawRug(PixelImage img, int cx, int cy, int w, int h)
    {
        int x0 = cx * P + 8, y0 = cy * P + 8, x1 = (cx + w) * P - 8, y1 = (cy + h) * P - 8;
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
            {
                var edge = Math.Min(Math.Min(x - x0, x1 - 1 - x), Math.Min(y - y0, y1 - 1 - y));
                uint c = edge < 2 ? 0xFF7A2E25 : edge < 8 ? ((x + y) % 8 < 4 ? 0xFFE0A84A : 0xFFC9483A) : edge < 10 ? 0xFFE0A84A : 0xFFB33E32;
                if (edge >= 10 && (Math.Abs((x - x0) - (y - y0)) % 24 < 2 || Math.Abs((x1 - x) - (y - y0)) % 24 < 2)) c = 0xFF9A3229;
                img.Set(x, y, c);
            }
    }

    /// <summary>Gelbe Markierung an der Lieferrampe.</summary>
    private static void DrawLoadingLines(PixelImage img)
    {
        var r = SaboteurMap.Rooms.First(r => r.Name == "Lieferrampe");
        var y = (r.Y + r.H) * P - 6;
        for (var x = r.X * P + 6; x < (r.X + r.W) * P - 6; x++)
            img.Fill(x, y - 4, 1, 4, ((x / 8) % 2 == 0) ? 0xFFE8C23A : 0xFF2E2A28);
    }

    // ---------- Wandschmuck ----------

    private static void DrawDecorations(PixelImage img, (Cell Kind, int Depth)[,] cells)
    {
        foreach (var (kind, cx, room) in WallDecor)
        {
            var r = SaboteurMap.Rooms.First(x => x.Name == room);
            var top = r.Y - WallRows;   // obere Wandzeile
            if (top < 0 || cells[cx, top].Kind != Cell.Face || cells[cx, r.Y - 1].Kind != Cell.Face) continue;
            int x = cx * P, y = top * P;
            switch (kind)
            {
                case "window":
                    img.Fill(x + 2, y + 8, 28, 24, 0xFF5A3A2A);
                    img.Fill(x + 4, y + 10, 24, 20, 0xFF9FD3E8);
                    img.Fill(x + 4, y + 22, 24, 8, 0xFFB7E0EE);
                    img.Fill(x + 15, y + 10, 2, 20, 0xFF5A3A2A);
                    img.Fill(x + 4, y + 19, 24, 2, 0xFF5A3A2A);
                    img.Fill(x + 6, y + 12, 3, 2, 0xFFFFFFFF);
                    img.Fill(x + 1, y + 32, 30, 3, 0xFF7A5442);
                    break;
                case "shelf":
                    img.Fill(x + 1, y + 26, 30, 3, 0xFF5A3A2A);
                    for (var k = 0; k < 3; k++)
                    {
                        var jx = x + 4 + k * 9;
                        img.Fill(jx, y + 16, 6, 10, 0xFFCFE3E6);
                        img.Fill(jx + 1, y + 19, 4, 7, k == 1 ? 0xFF3E2418 : 0xFF6B3E22);
                        img.Fill(jx, y + 14, 6, 2, 0xFFC9483A);
                    }
                    break;
                case "board":   // Kreidetafel mit Karte
                    img.Fill(x + 2, y + 7, 28, 26, 0xFF7A5442);
                    img.Fill(x + 4, y + 9, 24, 22, 0xFF2F3A33);
                    for (var k = 0; k < 4; k++) img.Fill(x + 6, y + 12 + k * 5, 10 + (k * 7) % 9, 1, 0xFFE8E4D8);
                    img.Fill(x + 20, y + 12, 5, 4, 0xFFE0A84A);
                    break;
                case "clock":
                    img.Ellipse(x + 16, y + 20, 9, 9, Outline);
                    img.Ellipse(x + 16, y + 20, 7.5, 7.5, 0xFFF6ECD9);
                    img.Fill(x + 16, y + 14, 1, 7, Outline);
                    img.Fill(x + 16, y + 20, 5, 1, Outline);
                    break;
                case "picture":
                    img.Fill(x + 6, y + 10, 20, 18, 0xFF7A5442);
                    img.Fill(x + 8, y + 12, 16, 14, 0xFF9FD3E8);
                    img.Fill(x + 8, y + 20, 16, 6, 0xFF5E9A4E);
                    img.Ellipse(x + 19, y + 16, 2.5, 2.5, 0xFFF2C14E);
                    break;
                case "poster":   // Bohne
                    img.Fill(x + 7, y + 8, 18, 24, 0xFFF6ECD9);
                    img.Outline(x + 7, y + 8, 18, 24, 0xFF8A7A80);
                    img.Ellipse(x + 16, y + 19, 5, 7, 0xFF6B3E22);
                    img.Fill(x + 16, y + 13, 1, 12, 0xFF3E2418);
                    break;
                case "pinboard":
                    img.Fill(x + 3, y + 8, 26, 22, 0xFFB98A56);
                    img.Outline(x + 3, y + 8, 26, 22, 0xFF5A3A2A);
                    img.Fill(x + 6, y + 11, 8, 8, 0xFFF6ECD9);
                    img.Fill(x + 17, y + 12, 9, 6, 0xFFF2C14E);
                    img.Fill(x + 9, y + 21, 10, 6, 0xFF9FD3E8);
                    img.Set(x + 10, y + 11, 0xFFC9483A);
                    img.Set(x + 21, y + 12, 0xFFC9483A);
                    break;
                case "door":   // Rolltor
                    img.Fill(x, y + 6, 32, 52, 0xFF6C6F77);
                    for (var k = y + 8; k < y + 58; k += 4) img.Fill(x, k, 32, 1, 0xFF55585F);
                    img.Fill(x + 12, y + 52, 8, 2, 0xFF2E2A28);
                    break;
            }
        }
    }

    private static readonly (string Kind, int X, string Room)[] WallDecor =
    [
        ("shelf", 6, "Röstraum"), ("window", 10, "Röstraum"),
        ("board", 20, "Theke"), ("window", 26, "Theke"),
        ("shelf", 34, "Mühle"), ("clock", 40, "Mühle"),
        ("shelf", 11, "Lager"),
        ("window", 19, "Pausenraum"), ("picture", 25, "Pausenraum"), ("clock", 27, "Pausenraum"),
        ("poster", 36, "Labor"), ("shelf", 42, "Labor"),
        ("door", 26, "Lieferrampe"), ("door", 27, "Lieferrampe"),
        ("picture", 35, "Büro"), ("pinboard", 41, "Büro"),
    ];

    // ---------- Möbel und Stationen ----------

    /// <summary>Kasten von schräg oben: Deckfläche (tiefe Pixel) über der Vorderseite (hohe Pixel), unten bündig.</summary>
    private static void Box(PixelImage img, int x, int w, int front, int depth, uint top, uint face, int bottom = SpriteHeight - 2)
    {
        var frontTop = bottom - front;
        var topTop = frontTop - depth;
        img.Fill(x, topTop, w, depth, top);
        img.Fill(x, topTop, w, 1, Shade(top, 1.12));
        img.Fill(x, frontTop, w, front, face);
        img.Fill(x, frontTop, w, 1, Shade(face, 0.8));
        img.Outline(x, topTop, w, bottom - topTop, Outline);
    }

    private static void Shadow(PixelImage img, int w = 26) => img.Ellipse(16, SpriteHeight - 3, w / 2.0, 4, 0x48000000);

    /// <summary>Sprite einer Aufgaben-Station (32×64).</summary>
    public static PixelImage Station(int id)
    {
        var img = new PixelImage(P, SpriteHeight);
        Shadow(img, 30);
        const uint wood = 0xFFA06B44, woodTop = 0xFFC48A5A, metal = 0xFFA8ADB5, metalDark = 0xFF6F747C;
        switch (id)
        {
            case 0:   // Trommelröster
                Box(img, 2, 28, 22, 12, 0xFF9E4A3A, 0xFF7E3A2E);
                img.Ellipse(16, 51, 8, 7, 0xFFC9A24A);
                img.Ellipse(16, 51, 5.5, 4.5, 0xFF2E2226);
                img.Ellipse(15, 50, 2, 1.5, 0xFF6B3E22);
                img.Fill(10, 14, 12, 14, metal);          // Trichter
                img.Fill(8, 12, 16, 3, metalDark);
                img.Outline(10, 14, 12, 14, Outline);
                img.Fill(12, 16, 8, 4, 0xFF6B3E22);
                img.Fill(24, 2, 4, 26, metalDark);        // Abluft
                img.Outline(24, 2, 4, 26, Outline);
                break;
            case 1:   // Röstgrad: Tisch mit Probeschalen
                Box(img, 3, 26, 12, 14, woodTop, wood);
                foreach (var (sx, c) in new[] { (9, 0xFFC08850u), (16, 0xFF8A5530u), (23, 0xFF4A2A18u) })
                {
                    img.Ellipse(sx, 42, 3.5, 2.5, 0xFFF6ECD9);
                    img.Ellipse(sx, 42, 2.5, 1.5, c);
                }
                break;
            case 2:   // Theke mit Siebträgermaschine und Milchkännchen
                Box(img, 1, 30, 18, 14, woodTop, wood);
                img.Fill(5, 18, 18, 14, metal);
                img.Outline(5, 18, 18, 14, Outline);
                img.Fill(7, 20, 14, 3, metalDark);
                img.Set(19, 25, 0xFFE24A3A);
                img.Fill(10, 28, 6, 4, 0xFF3A3A3E);
                img.Fill(24, 24, 4, 7, 0xFFE8E8EC);
                img.Outline(24, 24, 4, 7, Outline);
                break;
            case 3:   // Kasse
                Box(img, 1, 30, 18, 14, woodTop, wood);
                img.Fill(7, 22, 16, 10, 0xFF4A4A52);
                img.Outline(7, 22, 16, 10, Outline);
                img.Fill(9, 18, 10, 5, 0xFF2E2226);
                img.Fill(10, 19, 8, 3, 0xFF7FD08A);
                img.Ellipse(26, 34, 2, 1.2, 0xFFF2C14E);
                break;
            case 4:   // Kaffeemühle
                Box(img, 6, 20, 16, 10, metal, metalDark);
                img.Fill(9, 14, 14, 14, metal);
                img.Outline(9, 14, 14, 14, Outline);
                img.Fill(8, 4, 16, 11, 0xCCCFE3E6);
                img.Outline(8, 4, 16, 11, Outline);
                img.Fill(9, 8, 14, 6, 0xFF6B3E22);
                img.Fill(22, 20, 6, 3, 0xFF2E2226);
                break;
            case 5:   // große Mühle mit Rad
                Box(img, 2, 28, 26, 10, metal, 0xFF8C929C);
                img.Ellipse(16, 46, 8, 8, metalDark);
                img.Ellipse(16, 46, 6, 6, metal);
                img.Fill(15, 39, 2, 14, metalDark);
                img.Fill(9, 45, 14, 2, metalDark);
                img.Fill(10, 14, 12, 12, 0xFF8C929C);
                img.Outline(10, 14, 12, 12, Outline);
                break;
            case 6:   // Sackstapel auf Palette
                Pallet(img);
                Sack(img, 3, 36);
                Sack(img, 15, 36);
                Sack(img, 9, 26);
                break;
            case 7:   // Vorratsregal mit Klemmbrett
                ShelfUnit(img);
                img.Fill(20, 44, 8, 10, 0xFFF6ECD9);
                img.Outline(20, 44, 8, 10, 0xFF8A7A80);
                img.Fill(22, 43, 4, 2, metalDark);
                break;
            case 8:   // Verkostungstisch mit Tassen
                Box(img, 1, 30, 14, 14, 0xFFEDEFF0, 0xFFBFC6C9);
                foreach (var sx in new[] { 7, 15, 23 })
                {
                    img.Ellipse(sx, 38, 3.5, 2.5, 0xFFFFFFFF);
                    img.Ellipse(sx, 38, 2.5, 1.5, 0xFF6B3E22);
                }
                break;
            case 9:   // Labortisch mit Kolben
                Box(img, 1, 30, 14, 14, 0xFFEDEFF0, 0xFFBFC6C9);
                img.Fill(9, 24, 4, 8, 0xCCCFE3E6);
                img.Ellipse(11, 34, 6, 4, 0xCC6FB8E0);
                img.Fill(20, 26, 3, 11, 0xCCCFE3E6);
                img.Fill(20, 31, 3, 6, 0xFF7FD08A);
                img.Fill(24, 26, 3, 11, 0xCCCFE3E6);
                img.Fill(24, 33, 3, 4, 0xFFE24A3A);
                break;
            case 10:   // Paketstapel
                Pallet(img);
                Box(img, 3, 14, 12, 8, 0xFFD9B27A, 0xFFB98F58, SpriteHeight - 6);
                Box(img, 16, 13, 14, 8, 0xFFD9B27A, 0xFFB98F58, SpriteHeight - 6);
                Box(img, 7, 16, 10, 7, 0xFFE2BF8A, 0xFFC49B64, SpriteHeight - 22);
                img.Fill(10, 46, 6, 4, 0xFFF6ECD9);
                break;
            case 11:   // Flaschenkiste
                Box(img, 3, 26, 14, 10, 0xFF3E7A4A, 0xFF2E5E38);
                for (var k = 0; k < 4; k++)
                {
                    img.Fill(6 + k * 6, 26, 4, 14, 0xFF5EA86A);
                    img.Fill(7 + k * 6, 22, 2, 5, 0xFF5EA86A);
                    img.Outline(6 + k * 6, 26, 4, 14, 0xFF1E3E24);
                }
                img.Fill(4, 40, 24, 8, 0xFF3E7A4A);
                img.Outline(3, 38, 26, 10, Outline);
                break;
            case 12:   // Schreibtisch mit Laptop
                Box(img, 1, 30, 16, 14, woodTop, wood);
                img.Fill(8, 22, 16, 11, 0xFF3A3A42);
                img.Fill(10, 24, 12, 8, 0xFF6FB8E0);
                img.Fill(6, 33, 20, 3, 0xFF8C929C);
                break;
            default:   // Schreibtisch mit Dienstplan
                Box(img, 1, 30, 16, 14, woodTop, wood);
                img.Fill(6, 30, 12, 8, 0xFFF6ECD9);
                for (var k = 0; k < 3; k++) img.Fill(8, 32 + k * 2, 8, 1, 0xFF8A7A80);
                img.Fill(21, 31, 6, 1, 0xFF2F5FD0);
                img.Fill(20, 22, 8, 10, 0xFFF2C14E);
                break;
        }
        return img;
    }

    /// <summary>Sprite eines Möbelstücks (32×64).</summary>
    public static PixelImage Prop(SaboteurPropKind kind)
    {
        var img = new PixelImage(P, SpriteHeight);
        switch (kind)
        {
            case SaboteurPropKind.Plant:
                Shadow(img, 22);
                img.Fill(9, 46, 14, 14, 0xFFC0683E);
                img.Fill(8, 44, 16, 4, 0xFFD27A4C);
                img.Outline(9, 46, 14, 14, Outline);
                foreach (var (lx, ly, r) in new[] { (16.0, 30.0, 9.0), (10.0, 36.0, 6.0), (22.0, 36.0, 6.0), (16.0, 22.0, 6.0), (12.0, 26.0, 5.0), (21.0, 27.0, 5.0) })
                    img.Ellipse(lx, ly, r, r, 0xFF2E7A3E);
                foreach (var (lx, ly, r) in new[] { (15.0, 27.0, 5.0), (11.0, 34.0, 3.0), (21.0, 33.0, 3.0), (17.0, 20.0, 3.0) })
                    img.Ellipse(lx, ly, r, r, 0xFF4E9E4E);
                break;
            case SaboteurPropKind.Sacks:
                Shadow(img, 28);
                Sack(img, 2, 38);
                Sack(img, 15, 38);
                Sack(img, 8, 29);
                break;
            case SaboteurPropKind.Barrel:
                Shadow(img, 22);
                img.Fill(7, 30, 18, 31, 0xFF9A6438);
                img.Ellipse(16, 30, 9, 4, 0xFFB57A48);
                for (var k = 0; k < 18; k += 6) img.Fill(7 + k + 2, 32, 1, 28, 0xFF7E4E2A);
                img.Fill(7, 36, 18, 2, 0xFF4A4A52);
                img.Fill(7, 52, 18, 2, 0xFF4A4A52);
                img.Outline(7, 30, 18, 31, Outline);
                break;
            case SaboteurPropKind.Crates:
                Shadow(img, 28);
                Box(img, 3, 26, 22, 10, 0xFFC49A62, 0xFFA97E48);
                img.Fill(3, 40, 26, 2, 0xFF7E5A30);
                img.Fill(3, 50, 26, 2, 0xFF7E5A30);
                for (var k = 0; k < 6; k++) img.Set(5 + k * 4, 46 - k, 0xFF7E5A30);
                break;
            case SaboteurPropKind.Table:
                Shadow(img, 24);
                img.Fill(14, 40, 4, 20, 0xFF5A3A2A);
                img.Fill(9, 58, 14, 2, 0xFF5A3A2A);
                img.Ellipse(16, 38, 13, 7, 0xFF7A5442);
                img.Ellipse(16, 37, 12, 6, 0xFFC48A5A);
                img.Ellipse(11, 36, 2.5, 1.8, 0xFFFFFFFF);
                img.Ellipse(11, 36, 1.5, 1, 0xFF6B3E22);
                img.Ellipse(21, 38, 2.5, 1.8, 0xFFFFFFFF);
                break;
            case SaboteurPropKind.Armchair:
                Shadow(img, 28);
                Box(img, 3, 26, 12, 12, 0xFF4E8A5A, 0xFF3E6E48);
                img.Fill(3, 22, 26, 18, 0xFF5E9E68);            // Lehne
                img.Outline(3, 22, 26, 18, Outline);
                img.Fill(1, 34, 6, 20, 0xFF3E6E48);
                img.Fill(25, 34, 6, 20, 0xFF3E6E48);
                img.Outline(1, 34, 6, 20, Outline);
                img.Outline(25, 34, 6, 20, Outline);
                break;
            case SaboteurPropKind.Shelf:
                ShelfUnit(img);
                break;
            case SaboteurPropKind.Bell:
                img.Ellipse(16, SpriteHeight - 5, 8, 3, 0x48000000);
                img.Fill(14, 44, 4, 16, 0xFF5A3A2A);
                img.Fill(10, 58, 12, 3, 0xFF5A3A2A);
                img.Fill(8, 40, 16, 5, 0xFF8A5C3E);
                img.Outline(8, 40, 16, 5, Outline);
                img.Ellipse(16, 36, 6, 6, 0xFFE0B040);
                img.Fill(10, 36, 13, 4, 0xFFE0B040);
                img.Ellipse(14, 33, 2, 2, 0xFFFFE39A);
                img.Fill(15, 28, 2, 3, 0xFFC9483A);
                break;
        }
        return img;
    }

    private static void Pallet(PixelImage img)
    {
        Shadow(img, 30);
        img.Fill(2, 54, 28, 8, 0xFFB08A5A);
        for (var k = 2; k < 30; k += 9) img.Fill(k, 58, 4, 4, 0xFF7E5A30);
        img.Outline(2, 54, 28, 8, Outline);
    }

    private static void Sack(PixelImage img, int x, int y)
    {
        img.Ellipse(x + 7.5, y + 9, 8, 9, 0xFFC9A877);
        img.Ellipse(x + 7, y + 8, 6, 6, 0xFFD8BA8A);
        img.Fill(x + 5, y, 6, 3, 0xFFB08F5E);
        img.Fill(x + 4, y + 8, 7, 1, 0xFF8A6A40);
        img.Fill(x + 6, y + 6, 3, 1, 0xFF6B3E22);
    }

    private static void ShelfUnit(PixelImage img)
    {
        Shadow(img, 30);
        img.Fill(2, 4, 28, 58, 0xFF8A5C3E);
        img.Outline(2, 4, 28, 58, Outline);
        for (var k = 0; k < 4; k++)
        {
            var sy = 8 + k * 14;
            img.Fill(4, sy, 24, 11, 0xFF5A3A2A);
            for (var j = 0; j < 3; j++)
            {
                var c = ((k + j) % 3) switch { 0 => 0xFFCFE3E6u, 1 => 0xFFD9B27Au, _ => 0xFFC9483Au };
                img.Fill(6 + j * 7, sy + 3, 5, 8, c);
                img.Fill(6 + j * 7, sy + 3, 5, 1, Shade(c, 1.15));
            }
            img.Fill(3, sy + 11, 26, 2, 0xFFA06B44);
        }
    }

    // ---------- Übersichtskarte ----------

    /// <summary>Kleine Übersicht für die Seitenleiste (Räume in ihrer Farbe, Gänge, Schächte).</summary>
    public static PixelImage Minimap(int scale)
    {
        var img = new PixelImage(SaboteurMap.Width * scale, SaboteurMap.Height * scale);
        img.Fill(0, 0, img.Width, img.Height, 0xFF2B2433);
        foreach (var h in SaboteurMap.Halls) img.Fill(h.X * scale, h.Y * scale, h.W * scale, h.H * scale, 0xFF8C7C6C);
        foreach (var r in SaboteurMap.Rooms)
        {
            img.Fill(r.X * scale, r.Y * scale, r.W * scale, r.H * scale, Rgb(r.Color));
            img.Outline(r.X * scale, r.Y * scale, r.W * scale, r.H * scale, 0xFF3A2A2E);
        }
        foreach (var v in SaboteurMap.Vents) img.Fill(v.X * scale + 1, v.Y * scale + 1, scale - 1, scale - 1, 0xFF4A4A50);
        return img;
    }
}
