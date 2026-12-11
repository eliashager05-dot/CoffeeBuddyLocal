using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Games;

/// <summary>
/// Die Symbole von „Bohnenrausch“ als Pixel-Art (32×32, im Fenster dreifach vergrößert): alles hier gezeichnet, mit
/// Licht von links oben und dunkler Kontur.
/// </summary>
public static class SlotArt
{
    public const int Size = 32;

    private const uint Line = 0xFF2E2226;

    private static uint Rgb(uint rgb) => 0xFF000000 | rgb;

    public static PixelImage Symbol(SlotSymbol symbol)
    {
        var img = new PixelImage(Size, Size);
        switch (symbol)
        {
            case SlotSymbol.Sugar: Sugar(img); break;
            case SlotSymbol.Cookie: Cookie(img); break;
            case SlotSymbol.Croissant: Croissant(img); break;
            case SlotSymbol.Donut: Donut(img); break;
            case SlotSymbol.MilkJug: MilkJug(img); break;
            case SlotSymbol.Grinder: Grinder(img); break;
            case SlotSymbol.Portafilter: Portafilter(img); break;
            case SlotSymbol.MokaPot: MokaPot(img); break;
            case SlotSymbol.RoastMaster: RoastMaster(img); break;
            default: GoldenBean(img); break;
        }
        Contour(img, Line);
        if (symbol == SlotSymbol.GoldenBean) Sparkles(img);
        return img;
    }

    // ---------- Werkzeuge ----------

    /// <summary>Kontur: jedes leere Pixel neben einem gefüllten wird dunkel.</summary>
    private static void Contour(PixelImage img, uint color)
    {
        var mask = img.Pixels.Select(p => p >> 24 > 0x60).ToArray();
        for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                if (mask[y * img.Width + x]) continue;
                bool Filled(int i, int j) => i >= 0 && j >= 0 && i < img.Width && j < img.Height && mask[j * img.Width + i];
                if (Filled(x - 1, y) || Filled(x + 1, y) || Filled(x, y - 1) || Filled(x, y + 1)) img.Pixels[y * img.Width + x] = color;
            }
    }

    private static void Clear(PixelImage img, double cx, double cy, double rx, double ry)
    {
        for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                var dx = (x + 0.5 - cx) / rx;
                var dy = (y + 0.5 - cy) / ry;
                if (dx * dx + dy * dy <= 1) img.Pixels[y * img.Width + x] = 0;
            }
    }

    /// <summary>Gedrehte Ellipse mit Licht von links oben: Glanz, Grundfarbe, Schatten.</summary>
    private static void Blob(PixelImage img, double cx, double cy, double rx, double ry, double angle, uint color, double shine = 0.55)
    {
        var (sin, cos) = Math.SinCos(angle);
        for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                var px = x + 0.5 - cx;
                var py = y + 0.5 - cy;
                var u = (px * cos + py * sin) / rx;
                var v = (-px * sin + py * cos) / ry;
                var d = u * u + v * v;
                if (d > 1) continue;
                // Licht von links oben, in Bildkoordinaten
                var nx = px / rx;
                var ny = py / ry;
                var light = -(nx * 0.65 + ny * 0.75);
                var c = light > shine ? SaboteurArt.Shade(color, 1.28)
                    : light < -0.45 || d > 0.82 && light < 0 ? SaboteurArt.Shade(color, 0.74)
                    : color;
                img.Set(x, y, c);
            }
    }

    /// <summary>Gefülltes Vieleck (gerade-ungerade-Regel).</summary>
    private static void Poly(PixelImage img, uint color, params (double X, double Y)[] pts)
    {
        for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
            {
                double px = x + 0.5, py = y + 0.5;
                var inside = false;
                for (int i = 0, j = pts.Length - 1; i < pts.Length; j = i++)
                {
                    var (xi, yi) = pts[i];
                    var (xj, yj) = pts[j];
                    if (yi > py != yj > py && px < (xj - xi) * (py - yi) / (yj - yi) + xi) inside = !inside;
                }
                if (inside) img.Set(x, y, color);
            }
    }

    private static void Stroke(PixelImage img, double x0, double y0, double x1, double y1, double width, uint color)
    {
        var steps = (int)Math.Ceiling(Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0)) * 2) + 1;
        for (var s = 0; s <= steps; s++)
        {
            var t = (double)s / steps;
            img.Ellipse(x0 + (x1 - x0) * t, y0 + (y1 - y0) * t, width / 2, width / 2, color);
        }
    }

    private static void Dot(PixelImage img, int x, int y, uint c) => img.Set(x, y, c);

    // ---------- Symbole ----------

    private static void Sugar(PixelImage img)
    {
        uint top = Rgb(0xFFFFFF), left = Rgb(0xE4DFEA), right = Rgb(0xC4BCD0);
        Poly(img, top, (16, 5), (28, 11), (16, 17), (4, 11));
        Poly(img, left, (4, 11), (16, 17), (16, 29), (4, 23));
        Poly(img, right, (16, 17), (28, 11), (28, 23), (16, 29));
        // Kristalle
        foreach (var (x, y) in new[] { (9, 15), (12, 20), (7, 21), (11, 25), (14, 13), (20, 20), (24, 16), (22, 25), (19, 9), (12, 10) })
            Dot(img, x, y, x < 16 && y > 12 ? Rgb(0xFFFFFF) : y <= 12 ? Rgb(0xD8D2E2) : Rgb(0xE8E2F0));
        Stroke(img, 16, 17, 16, 28.5, 1, Rgb(0xB0A8BE));
    }

    private static void Cookie(PixelImage img)
    {
        var dough = Rgb(0xD9A35B);
        Blob(img, 16, 16.5, 12.5, 12, 0, dough);
        img.Ellipse(16, 16.5, 9.5, 9, SaboteurArt.Mix(dough, Rgb(0xE8B872), 0.35) & 0x80FFFFFF);
        Clear(img, 27.5, 6.5, 5.5, 5.5);   // angebissen
        var choc = Rgb(0x5A3522);
        foreach (var (x, y) in new[] { (10, 11), (17, 9), (21, 15), (12, 19), (18, 21), (8, 16), (24, 21), (14, 25), (20, 26) })
        {
            img.Fill(x, y, 2, 2, choc);
            Dot(img, x, y, Rgb(0x7A4B32));
        }
        foreach (var (x, y) in new[] { (15, 14), (22, 11), (9, 22), (25, 16) }) Dot(img, x, y, Rgb(0xA8743A));
    }

    private static void Croissant(PixelImage img)
    {
        var bake = Rgb(0xE2A246);
        // Bogen aus fünf Wülsten, die mittlere am dicksten
        var parts = new (double X, double Y, double R)[] { (5.5, 21, 3.6), (9.5, 14.5, 5.2), (16, 12, 6.6), (22.5, 14.5, 5.2), (26.5, 21, 3.6) };
        foreach (var (x, y, r) in parts.OrderBy(p => p.R)) Blob(img, x, y, r, r * 1.05, 0, bake, 0.4);
        // Falzlinien zwischen den Wülsten
        Stroke(img, 7, 15, 8.5, 21, 1, Rgb(0xA8682A));
        Stroke(img, 25, 15, 23.5, 21, 1, Rgb(0xA8682A));
        Stroke(img, 12.5, 9, 12.5, 18, 1, Rgb(0xA8682A));
        Stroke(img, 19.5, 9, 19.5, 18, 1, Rgb(0xA8682A));
        foreach (var (x, y) in new[] { (15, 8), (17, 8), (9, 11), (22, 11) }) Dot(img, x, y, Rgb(0xFFE7A8));
    }

    private static void Donut(PixelImage img)
    {
        Blob(img, 16, 17, 13, 11.5, 0, Rgb(0xD39A5E));
        // Glasur mit welligem Rand
        var icing = Rgb(0xF08CB4);
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var dx = (x + 0.5 - 16) / 11;
                var dy = (y + 0.5 - 16) / 9.3;
                var angle = Math.Atan2(dy, dx);
                var wobble = 1 + 0.08 * Math.Sin(angle * 7);
                if (dx * dx + dy * dy <= wobble * wobble)
                    img.Set(x, y, dx * 0.6 + dy * 0.8 < -0.55 ? Rgb(0xFFC0DA) : dx * 0.6 + dy * 0.8 > 0.6 ? Rgb(0xD86A98) : icing);
            }
        Clear(img, 16, 16, 3.6, 3.1);
        // Teig im Loch
        for (var y = 0; y < Size; y++)
            for (var x = 0; x < Size; x++)
            {
                var dx = (x + 0.5 - 16) / 4.6;
                var dy = (y + 0.5 - 16) / 4.1;
                var d = dx * dx + dy * dy;
                if (d <= 1 && d > 0.62 && img.Get(x, y) >> 24 > 0) img.Pixels[y * Size + x] = Rgb(0xB87A44);
            }
        var colors = new uint[] { Rgb(0xFFF3B0), Rgb(0x7FD1E8), Rgb(0xFFFFFF), Rgb(0x8BD06A), Rgb(0xFF9A4A) };
        var spots = new[] { (9, 12), (12, 9), (20, 9), (23, 13), (24, 19), (20, 22), (11, 22), (7, 17), (16, 23), (15, 9) };
        for (var i = 0; i < spots.Length; i++)
        {
            var (x, y) = spots[i];
            var c = colors[i % colors.Length];
            Dot(img, x, y, c);
            Dot(img, x + (i % 2 == 0 ? 1 : 0), y + (i % 2 == 0 ? 0 : 1), c);
        }
    }

    private static void MilkJug(PixelImage img)
    {
        uint steel = Rgb(0xC3CAD3), dark = Rgb(0x8E97A3), light = Rgb(0xF2F5F8);
        // Henkel rechts
        Stroke(img, 23, 12, 28, 13, 2.4, dark);
        Stroke(img, 28, 13, 28, 21, 2.4, dark);
        Stroke(img, 28, 21, 23, 23, 2.4, dark);
        // Körper: oben schmal, unten breit, Ausguss links
        Poly(img, steel, (9, 9), (23, 9), (25, 28), (7, 28));
        Poly(img, steel, (9, 9), (4, 6.5), (5, 9), (9, 12));
        for (var y = 9; y < 28; y++)
        {
            var t = (y - 9) / 19.0;
            var l = 9 - 2 * t;
            var r = 23 + 2 * t;
            for (var x = (int)l; x < (int)r; x++)
            {
                var f = (x - l) / (r - l);
                if (f < 0.18) img.Set(x, y, light);
                else if (f < 0.28) img.Set(x, y, steel);
                else if (f > 0.78) img.Set(x, y, dark);
            }
        }
        img.Fill(8, 26, 17, 2, dark);
        // Milchschaum oben
        img.Ellipse(16, 9, 7.5, 2, Rgb(0xFFFBF2));
        Dot(img, 13, 8, Rgb(0xE8E0D4));
        Dot(img, 18, 9, Rgb(0xE8E0D4));
        // Ein Tropfen am Ausguss
        img.Ellipse(4.5, 9, 1.1, 1.3, Rgb(0xFFFBF2));
    }

    private static void Grinder(PixelImage img)
    {
        uint wood = Rgb(0xA0663A), woodDark = Rgb(0x75462A), woodLight = Rgb(0xC98A55), brass = Rgb(0xD9AE4C);
        // Kasten
        img.Fill(6, 16, 20, 13, wood);
        img.Fill(6, 16, 20, 2, woodLight);
        img.Fill(6, 27, 20, 2, woodDark);
        img.Fill(23, 18, 3, 9, woodDark);
        // Schublade mit Knauf
        img.Fill(9, 21, 12, 5, woodDark);
        img.Fill(10, 22, 10, 3, Rgb(0x8A5532));
        img.Ellipse(15, 23.5, 1.4, 1.4, brass);
        // Mahlwerk-Schale
        Poly(img, brass, (8, 11), (24, 11), (21, 16), (11, 16));
        img.Fill(9, 11, 14, 1, Rgb(0xF3D27A));
        img.Fill(12, 14, 9, 2, Rgb(0xB08A34));
        // Bohnen in der Schale
        img.Ellipse(13, 10.5, 1.6, 1.2, Rgb(0x5A3522));
        img.Ellipse(17, 10, 1.6, 1.2, Rgb(0x6A4028));
        img.Ellipse(20, 10.6, 1.4, 1.1, Rgb(0x5A3522));
        // Kurbel
        Stroke(img, 16, 10, 16, 5, 1.6, Rgb(0x6E6A72));
        Stroke(img, 16, 5, 25, 5, 1.6, Rgb(0x6E6A72));
        Stroke(img, 25, 5, 25, 2.5, 1.4, Rgb(0x6E6A72));
        img.Ellipse(25, 2.2, 2, 1.8, Rgb(0x2E2A30));
        img.Ellipse(16, 5, 1.6, 1.6, brass);
    }

    private static void Portafilter(PixelImage img)
    {
        // Griff schräg nach rechts unten
        Stroke(img, 18, 18, 29, 28, 4.2, Rgb(0x2E2A30));
        Stroke(img, 18.5, 17, 28.5, 26.5, 1, Rgb(0x5A5560));
        Stroke(img, 15, 15, 19, 19, 3, Rgb(0x9AA2AE));
        // Sieb von schräg oben
        Blob(img, 12.5, 13, 10.5, 8.5, 0, Rgb(0xB9C1CB), 0.35);
        img.Ellipse(12.5, 12.5, 8, 6.2, Rgb(0x8E97A3));
        // Kaffeepuck
        img.Ellipse(12.5, 12.8, 7, 5.4, Rgb(0x4A2C1E));
        foreach (var (x, y) in new[] { (9, 11), (12, 9), (15, 12), (11, 14), (14, 15), (8, 13), (16, 10) }) Dot(img, x, y, Rgb(0x6B4430));
        foreach (var (x, y) in new[] { (10, 10), (13, 13) }) Dot(img, x, y, Rgb(0x8A5A3E));
        // Glanz am Rand
        Dot(img, 5, 10, Rgb(0xF2F5F8));
        Dot(img, 6, 9, Rgb(0xF2F5F8));
        Dot(img, 7, 8, Rgb(0xF2F5F8));
    }

    private static void MokaPot(PixelImage img)
    {
        uint alu = Rgb(0xBFC4CC);
        // Henkel und Griff
        Stroke(img, 22, 9, 28, 10, 2.6, Rgb(0x2E2A30));
        Stroke(img, 28, 10, 26, 19, 2.6, Rgb(0x2E2A30));
        // Oberteil: nach oben breiter
        Poly(img, alu, (11, 16), (21, 16), (23, 7), (9, 7));
        // Ausguss
        Poly(img, alu, (9, 7), (5, 5.5), (6, 8), (10, 10));
        // Taille
        img.Fill(11, 16, 10, 2, Rgb(0x6E7480));
        // Unterteil: nach unten breiter
        Poly(img, alu, (11, 18), (21, 18), (24, 29), (8, 29));
        // Facetten (achteckig)
        for (var y = 7; y < 29; y++)
        {
            if (y is 16 or 17) continue;
            double l, r;
            if (y < 16) { var t = (16 - y) / 9.0; l = 11 - 2 * t; r = 21 + 2 * t; }
            else { var t = (y - 18) / 11.0; l = 11 - 3 * t; r = 21 + 3 * t; }
            for (var x = (int)Math.Ceiling(l); x < (int)r; x++)
            {
                var f = (x - l) / (r - l);
                var c = f < 0.22 ? Rgb(0xE6EAEF) : f < 0.5 ? alu : f < 0.78 ? Rgb(0xA3A9B3) : Rgb(0x868C97);
                img.Set(x, y, c);
            }
        }
        // Deckel mit Knopf
        img.Fill(9, 6, 14, 2, Rgb(0x9AA0AA));
        img.Ellipse(16, 4.5, 2.2, 1.6, Rgb(0x2E2A30));
        // Dampf
        foreach (var (x, y) in new[] { (4, 3), (3, 2), (4, 1) }) Dot(img, x, y, 0xC0FFFFFF);
    }

    private static void RoastMaster(PixelImage img)
    {
        uint skin = Rgb(0xE8B48A), skinDark = Rgb(0xC98F68), hair = Rgb(0x7A3B26), scarf = Rgb(0xC8504A), apron = Rgb(0x3F6B4A), shirt = Rgb(0xF6ECD9);
        // Schultern mit Hemd und Schürze
        Poly(img, shirt, (4, 31), (7, 24), (25, 24), (28, 31));
        Poly(img, apron, (10, 31), (11, 25), (21, 25), (22, 31));
        img.Fill(11, 24, 2, 3, apron);
        img.Fill(19, 24, 2, 3, apron);
        img.Ellipse(16, 28, 1.6, 1.1, Rgb(0xF6D04D));   // goldene Bohne als Anstecker
        // Hals
        img.Fill(14, 20, 4, 5, skinDark);
        // Haare hinten (Zopf rechts)
        img.Ellipse(16, 13, 8.5, 8.5, hair);
        Stroke(img, 23, 15, 26, 22, 2.6, hair);
        img.Ellipse(26, 23, 1.6, 1.6, scarf);
        // Gesicht
        img.Ellipse(16, 14.5, 6.3, 7, skin);
        img.Fill(10, 16, 2, 3, skinDark);
        img.Fill(21, 16, 1, 3, skinDark);
        // Kopftuch
        Poly(img, scarf, (7.5, 10.5), (10, 5), (16, 3.5), (22, 5), (24.5, 10.5), (16, 9));
        foreach (var (x, y) in new[] { (12, 6), (16, 5), (20, 6), (10, 9), (22, 9), (14, 8), (18, 8) }) Dot(img, x, y, Rgb(0xFFFBF2));
        // Ponyfransen
        img.Fill(10, 10, 3, 2, hair);
        img.Fill(19, 10, 3, 2, hair);
        // Augen, Wangen, Lächeln
        img.Fill(13, 14, 1, 2, Line);
        img.Fill(19, 14, 1, 2, Line);
        Dot(img, 12, 12, hair);
        Dot(img, 13, 12, hair);
        Dot(img, 19, 12, hair);
        Dot(img, 20, 12, hair);
        img.Set(12, 17, 0x90E07070);
        img.Set(20, 17, 0x90E07070);
        img.Fill(15, 18, 3, 1, Rgb(0x9A4A3A));
        Dot(img, 14, 17, Rgb(0x9A4A3A));
        Dot(img, 18, 17, Rgb(0x9A4A3A));
        Dot(img, 16, 16, skinDark);
    }

    private static void GoldenBean(PixelImage img)
    {
        const double angle = -0.55;
        Blob(img, 16, 16, 13, 9.6, angle, Rgb(0xF2C23E), 0.45);
        // Furche in der Mitte (S-Kurve entlang der langen Achse)
        var (sin, cos) = Math.SinCos(angle);
        for (var t = -9.5; t <= 9.5; t += 0.25)
        {
            var off = 1.8 * Math.Sin(t / 9.5 * Math.PI);
            var x = 16 + t * cos - off * sin;
            var y = 16 + t * sin + off * cos;
            img.Set((int)x, (int)y - 1, Rgb(0xFFE88A));
            img.Set((int)x, (int)y, Rgb(0x8A5A12));
            img.Set((int)x, (int)y + 1, Rgb(0x8A5A12));
            img.Set((int)x, (int)y + 2, Rgb(0xB8862A));
        }
        // Glanzlicht
        foreach (var (x, y) in new[] { (7, 17), (7, 16), (8, 14), (9, 13), (10, 12), (11, 11) }) Dot(img, x, y, Rgb(0xFFF6C8));
    }

    private static void Sparkles(PixelImage img)
    {
        void Star(int x, int y, int r)
        {
            for (var i = -r; i <= r; i++)
            {
                img.Set(x + i, y, Math.Abs(i) == r ? 0xB0FFF6C8 : 0xFFFFF6C8);
                img.Set(x, y + i, Math.Abs(i) == r ? 0xB0FFF6C8 : 0xFFFFF6C8);
            }
            img.Set(x, y, 0xFFFFFFFF);
        }
        Star(27, 5, 2);
        Star(4, 26, 2);
        Star(28, 25, 1);
    }

    // ---------- Ganzes Bild (Vorschau/Tests) ----------

    /// <summary>Ein Raster wie auf den Walzen: jedes Symbol in einer Zelle mit Papierhintergrund.</summary>
    public static PixelImage Grid(IReadOnlyList<SlotSymbol> grid)
    {
        const int cell = Size + 4;
        var img = new PixelImage(SlotRules.Reels * cell, SlotRules.Rows * cell);
        for (var r = 0; r < SlotRules.Reels; r++)
            for (var row = 0; row < SlotRules.Rows; row++)
            {
                img.Fill(r * cell, row * cell, cell, cell, (r + row) % 2 == 0 ? Rgb(0xFFFBF2) : Rgb(0xF6ECD9));
                var sym = Symbol(SlotRules.At(grid, r, row));
                for (var y = 0; y < Size; y++)
                    for (var x = 0; x < Size; x++)
                        img.Set(r * cell + 2 + x, row * cell + 2 + y, sym.Get(x, y));
            }
        return img;
    }
}
