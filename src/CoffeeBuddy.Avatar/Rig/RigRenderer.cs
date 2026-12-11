using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using CoffeeBuddy.Shared;
using static CoffeeBuddy.Avatar.Rig.RigColors;
using static CoffeeBuddy.Avatar.Rig.RigMasks;
using static CoffeeBuddy.Avatar.Rig.RigParts;

namespace CoffeeBuddy.Avatar.Rig;

/// <summary>
/// Port von Rig.renderFrame aus tools/sprite-lab/rig.js: Rezept + Animation + Frame → 80×80 RGBA,
/// Pixel für Pixel wie im Konfigurator. Zustandslos und thread-safe.
/// </summary>
public static partial class RigRenderer
{
    private static readonly AvatarColors DefaultColors = new();
    private static readonly ConcurrentDictionary<string, int[][][]> PaletteCache = new();

    /// <summary>Rendert einen Frame als 80*80*4 Bytes RGBA (transparenter Hintergrund).</summary>
    public static byte[] RenderFrame(AvatarRecipe recipe, string anim, int frame, RigRenderOptions? opts = null)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        opts ??= new RigRenderOptions();
        var t = DrawFrame(recipe, anim, frame, opts.Blink, opts.Info);
        var pal = Palette(recipe.Colors ?? DefaultColors, recipe.Top);
        var data = new byte[W * W * 4];
        for (var p = 0; p < W * W; p++)   // rig.js Z. 476–480
        {
            var c = t[p];
            if (c == 0) continue;
            var rgb = c >= 64 ? FxRgb[c - 64] : pal[(c - 1) >> 3][(c - 1) & 7];
            data[p * 4] = ClampByte(rgb[0]); data[p * 4 + 1] = ClampByte(rgb[1]); data[p * 4 + 2] = ClampByte(rgb[2]); data[p * 4 + 3] = 255;
        }
        if (opts.Sticker)   // rig.js Z. 481–489
        {
            var add = new List<int>();
            for (var y = 0; y < W; y++)
                for (var x = 0; x < W; x++)
                {
                    if (t[y * W + x] != 0) continue;
                    var hit = false;
                    for (var dy = -1; dy <= 1 && !hit; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                            if ((dx != 0 || dy != 0) && Inb(x + dx, y + dy) && t[(y + dy) * W + x + dx] != 0) { hit = true; break; }
                    if (hit) add.Add(y * W + x);
                }
            foreach (var p in add) { data[p * 4] = data[p * 4 + 1] = data[p * 4 + 2] = 255; data[p * 4 + 3] = 255; }
        }
        return data;
    }

    /// <summary>
    /// Nur ein Gegenstand, ohne Figur (z. B. Getränkekarte der Kaffeebar): RGBA mit transparentem Hintergrund und – wie die
    /// Figur – weißem 1-Pixel-Rand. Null für unbekannte Gegenstände und Werkzeuge ohne eigenes Bild (Lichtschwert, Angel).
    /// </summary>
    public static byte[]? RenderItem(string id, out int width, out int height, bool sticker = true)
    {
        width = height = 0;
        if (!Items.TryGetValue(id, out var item) || item.Tool || item.Grid.Length == 0) return null;
        var pad = sticker ? 1 : 0;
        int w = item.Grid.Max(r => r.Length) + 2 * pad, h = item.Grid.Length + 2 * pad;
        var t = new int[w * h];
        for (var r = 0; r < item.Grid.Length; r++)
            for (var c = 0; c < item.Grid[r].Length; c++)
                if (item.Key.TryGetValue(item.Grid[r][c], out var k) && k != 0) t[(r + pad) * w + c + pad] = k;
        var pal = Palette(DefaultColors, null);
        var data = new byte[w * h * 4];
        for (var p = 0; p < w * h; p++)
        {
            var c = t[p];
            if (c == 0) continue;
            var rgb = c >= 64 ? FxRgb[c - 64] : pal[(c - 1) >> 3][(c - 1) & 7];
            data[p * 4] = ClampByte(rgb[0]); data[p * 4 + 1] = ClampByte(rgb[1]); data[p * 4 + 2] = ClampByte(rgb[2]); data[p * 4 + 3] = 255;
        }
        if (sticker)
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (t[y * w + x] != 0) continue;
                    var hit = false;
                    for (var dy = -1; dy <= 1 && !hit; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if ((dx != 0 || dy != 0) && nx >= 0 && ny >= 0 && nx < w && ny < h && t[ny * w + nx] != 0) { hit = true; break; }
                        }
                    if (hit) { var p = (y * w + x) * 4; data[p] = data[p + 1] = data[p + 2] = data[p + 3] = 255; }
                }
        width = w;
        height = h;
        return data;
    }

    /// <summary>Uint8ClampedArray-Zuweisung: runden (half-to-even) und auf 0..255 klemmen.</summary>
    private static byte ClampByte(double v) => (byte)Math.Clamp(Math.Round(v, MidpointRounding.ToEven), 0, 255);

    // palette (rig.js Z. 471) – fehlende oder ungültige Farben fallen auf DEFAULT zurück
    private static int[][][] Palette(AvatarColors c, string? top)
    {
        var topHex = top != null && Costumes.TryGetValue(top, out var costumeHex) ? costumeHex : Pick(c.Top, DefaultColors.Top);   // Kostüme haben eine feste Farbe
        string[] hex = [Pick(c.Skin, DefaultColors.Skin), Pick(c.Hair, DefaultColors.Hair), topHex,
            Pick(c.Pants, DefaultColors.Pants), Pick(c.Shoes, DefaultColors.Shoes), Pick(c.Accent, DefaultColors.Accent)];
        return PaletteCache.GetOrAdd(string.Join(",", hex), _ => hex.Select(Ramp).ToArray());
    }

    private static string Pick(string? value, string fallback) => !string.IsNullOrEmpty(value) && HexColor().IsMatch(value) ? value : fallback;

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex HexColor();

    /// <summary>drawFrame (rig.js Z. 305–468): Materialcodes pro Pixel.</summary>
    internal static int[] DrawFrame(AvatarRecipe recipe, string anim, int i, bool blink, RigRenderInfo? info)
    {
        string item = recipe.Item ?? "none", hairStyle = recipe.Hair ?? "", top = recipe.Top ?? "", pants = recipe.Pants ?? "";
        var t = new int[W * W];
        var P = RigAnims.PoseOf(item, anim, i);
        static double LegLen(double[] a) => a.Length > 3 ? a[3] : 1;   // [Hüfte, Knie, Schuh, Länge]
        var lf0 = Limb(HipF, P.LegF[0], -P.LegF[1], TH * LegLen(P.LegF), SN * LegLen(P.LegF));
        var ln0 = Limb(HipN, P.LegN[0], -P.LegN[1], TH * LegLen(P.LegN), SN * LegLen(P.LegN));
        var lift = recipe.Legs == "rollerskates" ? 4 : 0;   // Rollschuhe heben die ganze Figur an
        int by = Round(68 - Math.Max(lf0[1][1], ln0[1][1] - 2)) + P.Jump - lift, uy = by + P.Bob;   // der tiefere Fuß steht, daraus entsteht das Wippen
        int hx = P.Head[0], hy = uy + P.Head[1];
        var hair = GetHairMasks(hairStyle);
        int? stripe = top == "striped" ? uy + 41 : null;
        var hat = recipe.Hat != null && HatClip.ContainsKey(recipe.Hat) ? recipe.Hat : "none";
        var clipY = HatClip[hat];

        // 1) Haare hinten, Kostüm-Schwanz
        if (hair.Back != null) Paint(t, Shift(hair.Back, hx, hy), Hair, new PaintOptions { Hair = true });
        var costume = Costumes.ContainsKey(top) ? top : null;
        // Kuh-Flecken: färbt Kostüm-Pixel (ohne Kontur) in den Kreisen dunkel
        void Spots(params (double Cx, double Cy, double R)[] discs)
        {
            foreach (var (cx, cy, r) in discs)
                for (var y = (int)Math.Floor(cy - r); y <= Math.Ceiling(cy + r); y++)
                    for (var x = (int)Math.Floor(cx - r); x <= Math.Ceiling(cx + r); x++)
                    {
                        if (!Inb(x, y) || Sq(x - cx) + Sq(y - cy) > r * r) continue;
                        var c = t[y * W + x];
                        if (MatOf(c) == Top && ToneOf(c) != 4) t[y * W + x] = Fx("spot");
                    }
        }
        if (costume != null)   // Schwanz hinter dem Körper: Panther lang und hochgebogen, Kuh hängend mit Quaste, Dino dick mit Zacken
        {
            var dino = costume == "dino";
            var m = Mk();
            int[][] pts = costume == "panther" ? [[49, 56], [54, 58], [58, 56], [60, 51], [60, 46], [62, 43]] : dino ? [[47, 55], [53, 60], [59, 63], [65, 63]] : [[49, 55], [53, 59], [55, 64]];
            if (dino) foreach (var (x, y) in new (double, double)[] { (52, 56), (57, 59), (62, 60.5) }) Tri(m, x - 2.2, y + 1 + uy, x + 2.2, y + 1.6 + uy, x + 1.2, y - 2.6 + uy, 2);   // Zacken obenauf
            for (var k = 1; k < pts.Length; k++) Capsule(m, pts[k - 1][0], pts[k - 1][1] + uy, pts[k][0], pts[k][1] + uy, costume == "panther" ? 1.3 : dino ? 3.2 - k * 0.6 : 1);
            Paint(t, m, Top, new PaintOptions { Sh = 0 });
            if (dino) for (var p = 0; p < W * W; p++) if (m[p] == 2 && ToneOf(t[p]) != 4) t[p] = Code(Acc, 1);
            if (costume == "cow") Stamp(t, [".oo.", "osso", "osso", ".oo."], 54, 64 + uy, TuftKey);
        }
        if (recipe.Neck == "cape")   // Umhang hinter dem Körper, weht nach hinten
        {
            var m = Mk(); Tri(m, 36, 41 + uy, 50, 41 + uy, 61, 66 + uy); Tri(m, 36, 41 + uy, 61, 66 + uy, 43, 68 + uy);
            foreach (var (x0, x1) in new[] { (48, 56), (45, 51) }) for (var y = 50; y < 66; y++) Set(m, x0 + (x1 - x0) * (y - 50) / 16.0, y + uy, 2);
            Paint(t, m, Acc, new PaintOptions { Sh = 1, Hl = 1 });
        }

        // 2) Beine und Schuhe, ferner Fuß steht 2 Pixel höher; unter kurzen Hosen und Röcken sind die Beine nackt
        var legs = recipe.Legs != null && AvatarCatalog.Legwear.Any(o => o.Id == recipe.Legs) ? recipe.Legs : "none";
        if (costume != null) pants = "long";
        var pm = costume != null ? Top : Pants;
        bool noLegs = pants is "skirt" or "tutu" or "kilt";   // Röcke: Oberschenkel nackt, keine Hosenbeine
        bool skinThigh = noLegs || pants == "dolphin", skinShin = skinThigh || pants == "shorts" || pants == "lederhose";
        bool fullLeg = pants is "long" or "baggy" or "ripped" or "cargo" or "flares" or "camo" or "jogger" or "pajama", overShoe = pants is "baggy" or "flares";
        static double[] At(double[] a, double[] b, double f) => [a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f];
        void Leg(double[] hip, double[] ang, bool near)
        {
            double[] h = [hip[0], hip[1] + by];
            var l = Limb(h, ang[0], -ang[1], TH * LegLen(ang), SN * LegLen(ang));
            double[] knee = l[0], ank = l[1];
            if (skinShin)
            {
                var s = Mk();
                if (skinThigh) Capsule(s, h[0], h[1], knee[0], knee[1], 3);
                Capsule(s, knee[0], knee[1], ank[0], ank[1], 2.8);
                Paint(t, s, Skin);
                if (legs == "sandals")   // weiße Socken bis über den Knöchel
                {
                    var s1 = At(ank, knee, 0.3);
                    var st = Mk();
                    Capsule(st, s1[0], s1[1], ank[0], ank[1], 2.9);
                    Paint(t, st, Acc);
                    for (var p = 0; p < W * W; p++) if (st[p] != 0) t[p] = Fx(ToneOf(t[p]) == 4 ? "mug3" : ToneOf(t[p]) >= 2 ? "mug2" : "cord");
                }
                if (legs == "fishnet")   // Netzstrümpfe: Rautengitter auf der Haut
                    for (var p = 0; p < W * W; p++)
                    {
                        int x = p % W, y = p / W;
                        if (s[p] != 0 && ToneOf(t[p]) != 4 && ((x + y) % 3 == 0 || ((x - y) % 3 + 3) % 3 == 0)) t[p] = Code(Skin, 4);
                    }
                if (legs is "kneesocks" or "thighhighs" or "striped")   // Strümpfe in Akzentfarbe mit dunklem Bündchen
                {
                    var thigh = legs != "kneesocks";
                    var s0 = thigh ? At(h, knee, 0.45) : At(knee, ank, 0.2);
                    var st = Mk();
                    if (thigh) Capsule(st, s0[0], s0[1], knee[0], knee[1], 3.1);
                    var k0 = thigh ? knee : s0;
                    Capsule(st, k0[0], k0[1], ank[0], ank[1], 2.9);
                    var end = thigh ? knee : ank;
                    double nx = end[0] - s0[0], ny = end[1] - s0[1], nl = double.Hypot(nx, ny);
                    if (nl == 0) nl = 1;
                    for (var p = 0; p < W * W; p++) if (st[p] != 0 && ((p % W - s0[0]) * nx + (p / W - s0[1]) * ny) / nl < 1.5) st[p] = 2;
                    Paint(t, st, Acc);
                    if (legs == "striped")   // Ringel: jede zweite Doppelzeile hell
                        for (var p = 0; p < W * W; p++)
                            if (st[p] == 1 && ToneOf(t[p]) != 4 && MatOf(t[p]) == Acc && (p / W - by) % 4 < 2) t[p] = Fx(ToneOf(t[p]) >= 2 ? "mug2" : "cord");
                }
            }
            var m = Mk();
            var hem = Mk();
            var r = pants == "baggy" ? LegR + 1 : LegR;
            if (pants == "dolphin")
            {
                var e = At(h, knee, 0.45);
                Capsule(m, h[0], h[1], e[0], e[1], LegR + 0.3); Capsule(hem, h[0], h[1], e[0], e[1], LegR + 0.3);
            }
            else if (!noLegs) Capsule(m, h[0], h[1], knee[0], knee[1], r);
            if (fullLeg) Capsule(m, knee[0], knee[1], ank[0], ank[1] + (pants == "baggy" ? 1.5 : 0), r);
            if (pants == "flares")   // Schlag ab dem Knie
                for (var k = 3; k <= 10; k++)
                {
                    var f = k / 10.0;
                    var c = At(knee, ank, f);
                    Disc(m, c[0], c[1] + f * 1.5, r + (f - 0.3) * 3.4);
                }
            if (near && !noLegs) Rect(m, 35, 57 + by, 49, 61 + by);
            int shoeX = Round(ank[0]) - 7, shoeY = Math.Min(Round(ank[1]), (near ? 70 : 68) + P.Jump - lift) + 1;
            void Shoe()   // Pfoten bzw. Hufe beim Kostüm
            {
                var pose = ang.Length > 2 ? (int)ang[2] : 0;   // ang[2] | 0
                // Schuhstellungen 3–6: der flache Schuh um den Knöchel gedreht (SHOE_TURN in rig.js), für Füße in der Luft
                var turn = pose < ShoeTurn.Length ? ShoeTurn[pose] : 0;
                var g = pose < ShoePoses.Length ? ShoePoses[pose] : ShoePoses[0];
                var t0 = t;
                if (turn != 0) t = new int[W * W];   // gedrehter Schuh: erst für sich zeichnen
                Stamp(t, g, shoeX, shoeY, costume == "cow" ? HoofKey : costume != null ? PawKey : null);
                if (legs is "sneakers" or "flipflops" or "sandals" or "slippers")
                    for (var r = 0; r < g.Length; r++)
                        for (var c = 0; c < g[r].Length; c++)
                            if (g[r][c] != '.') Px(t, shoeX + c, shoeY + r, ShoeStyle(legs, g[r][c], r, c));
                if (legs == "slippers")   // Hasenohren an der Spitze, Auge und Näschen
                {
                    Stamp(t, ["o.o.", "aoao", "oooo"], shoeX, shoeY - 2, BunnyKey);
                    Px(t, shoeX + 3, shoeY + 2, Fx("eye")); Px(t, shoeX + 1, shoeY + 3, Fx("ham"));
                }
                if (turn == 0) return;
                // um den Knöchel drehen (wie Rot in Transform) und auf die Figur legen
                var d = t;
                t = t0;
                var (rc, rs) = Rot8[turn];
                int cx = Round(ank[0]), cy = shoeY + 1;
                for (var y = cy - 14; y <= cy + 14; y++)
                    for (var x = cx - 14; x <= cx + 14; x++)
                    {
                        int u = x - cx, v = y - cy, sx = Round(cx + rc * u + rs * v), sy = Round(cy - rs * u + rc * v);
                        if (Inb(x, y) && Inb(sx, sy) && d[sy * W + sx] != 0) t[y * W + x] = d[sy * W + sx];
                    }
            }
            if (overShoe) Shoe();   // weite Hosenbeine fallen über den Schuh
            Paint(t, m, pm);
            for (var y = 57 + by; y <= 59 + by; y++)
                for (var x = 30; x < 56; x++)
                {
                    var p = y * W + x;
                    if (MatOf(t[p]) == pm && ToneOf(t[p]) == 1) t[p] = Code(pm, 2);
                }
            if (pants == "dolphin")   // Einfassung in Akzentfarbe am Saum
                for (var p = W; p < W * (W - 2); p++)
                    if (hem[p] != 0 && m[p + W] == 0) { t[p] = Code(Acc, 2); if (hem[p - W] != 0) t[p - W] = Code(Acc, 1); }
            bool OnPants(int x, int y) => Inb(x, y) && MatOf(t[y * W + x]) == pm && ToneOf(t[y * W + x]) != 4;
            if (pants == "ripped")   // Risse am Knie und am Oberschenkel, mit hellen Fäden
                foreach (var (c, w) in new[] { (knee, 2), (At(h, knee, 0.5), 1) })
                {
                    int x = Round(c[0]) - (near ? 0 : 1), y = Round(c[1]);
                    for (var k = 0; k < w; k++)
                    {
                        if (OnPants(x + k, y)) Px(t, x + k, y, Code(Skin, 1));
                        if (OnPants(x + k, y - 1)) Px(t, x + k, y - 1, Fx("cord"));
                        if (OnPants(x + k, y + 1)) Px(t, x + k, y + 1, Fx("mug2"));
                    }
                }
            if (pants == "cargo")   // aufgesetzte Seitentasche mit Klappe
            {
                var c = At(h, knee, 0.62);
                int x0 = Round(c[0]) - 1, y0 = Round(c[1]) - 2;
                for (var y = 0; y < 4; y++)
                    for (var x = 0; x < 3; x++)
                        if (OnPants(x0 + x, y0 + y)) Px(t, x0 + x, y0 + y, Code(pm, y == 0 ? 0 : y == 1 || x != 1 || y == 3 ? 3 : 2));
            }
            if (pants is "camo" or "pajama")   // Tarnflecken in hellem und dunklem Hosenton bzw. Pünktchen in Akzentfarbe
                for (var p = 0; p < W * W; p++)
                {
                    if (m[p] == 0 || MatOf(t[p]) != pm || ToneOf(t[p]) == 4) continue;
                    int x = p % W, y = p / W - by;
                    if (pants == "pajama") { if (y % 3 == 0 && (x + y) % 4 == 0) t[p] = Code(Acc, 1); continue; }
                    var n = Hash(x >> 1, y >> 1);
                    if (n < 0.3) t[p] = Code(pm, 3); else if (n > 0.72) t[p] = Code(pm, 0);
                }
            if (pants == "jogger")   // Seitenstreifen in Akzentfarbe, Bündchen am Knöchel
            {
                for (var k = 0; k <= 20; k++)
                {
                    var c = k <= 10 ? At(h, knee, k / 10.0) : At(knee, ank, (k - 10) / 10.0);
                    int x = Round(c[0]) + 1, y = Round(c[1]);
                    if (OnPants(x, y)) Px(t, x, y, Code(Acc, 1));
                }
                for (var p = 0; p < W * W; p++)
                    if (m[p] != 0 && MatOf(t[p]) == pm && ToneOf(t[p]) != 4 && Sq(p % W - ank[0]) + Sq(p / W - ank[1]) < 5) t[p] = Code(pm, p / W % 2 != 0 ? 2 : 3);
            }
            if (costume == "cow")
            {
                var c = near ? At(h, knee, 0.5) : At(knee, ank, 0.4);
                Spots((c[0], c[1], near ? 1.8 : 1.6));
            }
            if (!overShoe) Shoe();
            if (legs == "rollerskates")   // Platte und zwei Rollen unter dem Schuh
                Stamp(t, ["oooooooooooo", ".oAAo..oAAo.", ".oASo..oASo.", "..oo....oo.."], shoeX, shoeY + 6, SkateKey);
            if (legs == "rainboots")   // glatte Gummistiefel bis unters Knie mit Glanzstreifen
            {
                var b = Mk();
                var t0 = At(ank, knee, 0.75);
                Capsule(b, t0[0], t0[1], ank[0], ank[1] + 1, 3.7);
                for (var p = 0; p < W * W; p++) if (b[p] != 0 && Sq(p % W - t0[0]) + Sq(p / W - t0[1]) < 2.56) b[p] = 2;
                for (var k = 2; k <= 7; k++) { var c = At(t0, ank, k / 10.0); Set(b, c[0] - 1.5, c[1], 3); }
                Paint(t, b, Shoes, new PaintOptions { Hl = 0, Sh = 1 });
            }
            if (legs == "furboots")   // flauschiger Schaft bis über die halbe Wade, ausgefranster Rand
            {
                var b = Mk(); var o = Mk();
                var t0 = At(ank, knee, 0.6);
                int ax = Round(ank[0]), ay = Round(ank[1]);
                Capsule(b, t0[0], t0[1], ank[0], ank[1] + 1, 3.8); Capsule(o, t0[0], t0[1], ank[0], ank[1] + 1, 4.8);
                for (var y = 0; y < W; y++)
                    for (var x = 0; x < W; x++)
                    {
                        var p = y * W + x;
                        if (o[p] != 0 && b[p] == 0 && Hash(x - ax, y - ay) < 0.45) b[p] = 1;
                        if (b[p] != 0) { var n = Hash(x - ax + 7, y - ay + 3); if (n < 0.18) b[p] = 3; else if (n < 0.3) b[p] = 2; }
                    }
                Paint(t, b, Shoes, new PaintOptions { Hl = 1, Sh = 1 });
            }
        }
        Leg(HipF, P.LegF, false); Leg(HipN, P.LegN, true);
        if (pants == "lederhose")   // Hosenlatz mit Hirschhorn-Knöpfen
        {
            for (var y = 57; y <= 60; y++) { Px(t, 38, y + by, Code(Pants, 3)); Px(t, 44, y + by, Code(Pants, 3)); }
            for (var x = 39; x <= 43; x++) Px(t, x, 60 + by, Code(Pants, 3));
            Px(t, 39, 58 + by, Fx("mug2")); Px(t, 43, 58 + by, Fx("mug2"));
        }

        // Rock und Kleid: ausgestellter Saum über den Oberschenkeln, oben vom Rumpf verdeckt, mit Falten
        void Skirt(int mat, int y1, double flare = 0.32, double[]? folds = null, double spread = 0.03)
        {
            var m = Mk();
            for (var y = 54; y <= y1; y++)
            {
                var w = (y - 54) * flare;
                for (var x = Round(35 - w); x <= Round(48 + w); x++) Set(m, x, y + uy);
            }
            foreach (var f in folds ?? [37.5, 41.5, 45.5])
                for (var y = 59; y < y1; y++) Set(m, 41.5 + (f - 41.5) * (1 + (y - 54) * spread), y + uy, 2);
            Paint(t, m, mat, new PaintOptions { Sh = 1 });
        }
        if (pants == "skirt") Skirt(Pants, 65);
        if (pants == "kilt")   // Schottenrock: Karo in Akzentfarbe, Felltasche vorn
        {
            Skirt(Pants, 66, 0.2, [36.5, 39.5, 42.5, 45.5], 0.02);
            for (var y = 54 + uy; y <= 66 + uy; y++)
                for (var x = 28; x <= 56; x++)
                {
                    if (!Inb(x, y)) continue;
                    var c = t[y * W + x];
                    if (MatOf(c) != Pants || ToneOf(c) == 4) continue;
                    var tone = ToneOf(c);
                    bool hz = (y - uy) % 4 == 1, vt = x % 4 == 1;
                    t[y * W + x] = hz && vt ? Code(Acc, Math.Min(3, tone + 1)) : vt || hz ? Code(Acc, tone) : c;
                }
            Stamp(t, ["oooo", "obbo", "oaao", ".oo."], 40, 57 + uy, SporranKey);
        }
        if (pants == "tutu")   // Tüllrock: weit abstehend, gezackter Saum, Glanzpunkte
        {
            var m = Mk();
            for (var y = 54; y <= 63; y++)
            {
                var w = y < 57 ? 0 : 2 + (y - 57) * 1.25;
                for (var x = Round(35 - w); x <= Round(48 + w); x++)
                    if (y < 63 || x % 2 == 0) Set(m, x, y + uy, (byte)((y == 59 && x % 3 == 0) || (y == 61 && x % 3 == 1) ? 3 : 1));
            }
            Paint(t, m, Pants, new PaintOptions { Hl = 1, Sh = 1 });
        }
        if (top == "dress") Skirt(Top, 67);
        if (top is "labcoat" or "bathrobe") Skirt(Top, 66, 0.14, [41.5], 0);   // Kittel reicht über die Oberschenkel, vorn geknöpft
        if (top == "maid")   // Maid-Kleid: weiter Rock mit weißem Petticoat, der unten hervorschaut
        {
            Skirt(Top, 66, 0.42, [37.5, 41.5, 45.5], 0.04);
            for (var x = 20; x < 64; x++)
            {
                int c = t[(66 + uy) * W + x], c1 = t[(65 + uy) * W + x];
                if (MatOf(c) == Top) Px(t, x, 66 + uy, Fx(x % 2 != 0 ? "mug2" : "cord"));
                if (MatOf(c1) == Top && ToneOf(c1) != 4 && x % 2 == 0) Px(t, x, 65 + uy, Fx("cord"));
            }
        }
        if (top == "gown")   // Prinzessinnenkleid: bodenlanger Reifrock, Borte in Akzentfarbe am Saum, Glitzer
        {
            Skirt(Top, 71, 0.55, [35.5, 39.5, 43.5, 47.5], 0.05);
            bool On(int x, int y) { var c = t[(y + uy) * W + x]; return MatOf(c) == Top && ToneOf(c) != 4; }
            for (var x = 20; x < 64; x++) { if (On(x, 69)) Px(t, x, 69 + uy, Code(Acc, 1)); if (On(x, 70)) Px(t, x, 70 + uy, Code(Acc, 2)); }
            foreach (var (x, y) in new[] { (33, 62), (40, 66), (47, 60), (51, 66), (37, 59), (44, 63), (30, 67), (54, 63) }) if (On(x, y)) Px(t, x, y + uy, Fx("white"));
        }

        // 3) Rumpf: Pixel aus der Referenz, Varianten ändern nur Details
        Stamp(t, RefTorso, OX + 15, OY + 28 + uy, stripe: stripe);
        void Tp(int x, int y, int c) => Px(t, x, y + uy, c);
        // Karomuster: senkrechte Streifen in Akzentfarbe, waagerechte als dunkler Ton, Kreuzungen dunkler Akzent
        void Plaid(int p)
        {
            var c = t[p];
            if (MatOf(c) != Top || ToneOf(c) == 4) return;
            int tone = ToneOf(c), x = p % W, y = p / W;
            bool hz = ((y - uy - 41) % 5 + 5) % 5 < 2, vt = x % 5 < 2;
            if (hz && vt) t[p] = Code(Acc, Math.Min(3, tone + 1)); else if (vt) t[p] = Code(Acc, tone); else if (hz) t[p] = Code(Top, Math.Min(3, tone + 2));
        }
        // Hawaii-Blüten: je 6×6 Kachel zwei Blüten in Akzentfarbe mit heller Mitte
        void Flowers(int p)
        {
            var c = t[p];
            if (MatOf(c) != Top || ToneOf(c) == 4) return;
            int tx = p % W % 6, ty = ((p / W - uy) % 6 + 6) % 6;
            foreach (var (fx0, fy0) in new[] { (1, 1), (4, 4) })
            {
                var d = Math.Abs(tx - fx0) + Math.Abs(ty - fy0);
                if (d == 0) t[p] = Fx("cord"); else if (d == 1) t[p] = Code(Acc, Math.Min(3, ToneOf(c)));
            }
        }
        if (top == "flannel") for (var y = 39 + uy; y <= 57 + uy; y++) for (var x = 33; x <= 50; x++) if (Inb(x, y)) Plaid(y * W + x);
        if (top == "hawaii") for (var y = 39 + uy; y <= 57 + uy; y++) for (var x = 33; x <= 50; x++) if (Inb(x, y)) Flowers(y * W + x);
        if (top is "shirt" or "flannel" or "polo" or "hawaii")   // Kragenspitzen; Hemd mit Knopfleiste, Polo mit kurzer Leiste und Logo
        {
            var polo = top == "polo";
            for (var y = 44; y <= (polo ? 47 : 55); y++) Tp(41, y, Code(Top, 2));
            foreach (var y in polo ? new[] { 44, 46 } : [46, 50, 54]) Tp(41, y, Code(Top, 4));
            foreach (var (x, y) in ShirtCollarLight) Tp(x, y, Code(Top, 0));
            foreach (var (x, y) in ShirtCollarDark) Tp(x, y, Code(Top, 3));
            if (polo) { Tp(45, 46, Code(Acc, 1)); Tp(46, 46, Code(Acc, 1)); Tp(45, 47, Code(Acc, 2)); Tp(46, 47, Code(Acc, 2)); }
        }
        if (top == "croptop")   // endet über dem Bauchnabel: darunter Haut, Saum etwas dunkler
        {
            for (var y = 50; y <= 56; y++)
                for (var x = 34; x <= 49; x++)
                {
                    var c = t[(y + uy) * W + x];
                    if (MatOf(c) != Top) continue;
                    var tone = ToneOf(c);
                    if (y == 50) { if (tone != 4) Tp(x, y, Code(Top, 3)); }
                    else Tp(x, y, Code(Skin, tone == 4 ? 4 : tone >= 2 ? 2 : 1));
                }
            Tp(41, 54, Code(Skin, 3));
        }
        if (costume == "cow") Spots((37, 46 + uy, 2.2), (46, 51 + uy, 2.6), (40, 55 + uy, 1.8), (47, 43 + uy, 1.4));
        DrawTopDetails(t, top, uy);
        if (pants == "lederhose" && top is not ("dress" or "gown" or "apron" or "overalls" or "labcoat" or "maid" or "bathrobe"))   // Hosenträger mit Quersteg und Stickerei
        {
            var m = Mk(); Rect(m, 37, 41 + uy, 38, 56 + uy); Rect(m, 45, 41 + uy, 46, 56 + uy); Rect(m, 37, 46 + uy, 46, 48 + uy);
            Paint(t, m, Pants, new PaintOptions { Sh = 0 });
            Tp(41, 47, Code(Acc, 1)); Tp(42, 47, Code(Acc, 1)); Tp(40, 47, Fx("white")); Tp(43, 47, Fx("white"));
        }

        // 4) Kopf: berechneter Schädel, darüber das Gesicht aus der Referenz (rig.js Z. 338–356)
        var skull = Mk();
        for (var y = 12; y < 44; y++) for (var x = 24; x < 56; x++) if (InSkull(x, y)) skull[y * W + x] = 1;
        var head = Shift(skull, hx, hy);
        var before = (int[])t.Clone();
        Paint(t, head, Skin, new PaintOptions { Sh = 2 });
        for (var y = Math.Max(0, 27 + hy); y < W; y++)   // links vom Referenz-Gesicht und unter dem Kinn gilt nur die Referenz
        {
            var ri = y - 27 - hy;
            var first = ri < RefFace.Length ? FirstNonDot(RefFace[ri]) : 99;
            for (var x = 0; x < W; x++) if (head[y * W + x] != 0 && x < OX + 9 + hx + first) t[y * W + x] = before[y * W + x];
        }
        Stamp(t, RefFace, OX + 9 + hx, OY + 16 + hy);
        var beard = recipe.Beard ?? "";
        var beardLow = new List<(int P, int C)>();   // Rauschebart auf der Brust liegt über Schal, Krawatte und Co.
        if (beard == "stubble")
        {
            for (var y = 34; y <= 39; y++)
                for (var x = 30; x <= 46; x++)
                {
                    var p = (y + hy) * W + x + hx;
                    if ((x + 2 * y) % 4 == 0 && MatOf(t[p]) == Skin && ToneOf(t[p]) < 3) t[p] = Code(Hair, 0);
                }
        }
        else if (beard != "none")
        {
            var m = Mk();
            bool Face(int x, int y) { var c = t[(y + hy) * W + x + hx]; return MatOf(c) == Skin || c == Fx("mouth"); }
            if (beard == "full") for (var y = 33; y <= 40; y++) for (var x = 28; x <= 47; x++) if (Face(x, y) && (y >= 37 || x >= 44 || x <= 31)) m[y * W + x] = 1;
            if (beard == "goatee") for (var y = 37; y <= 40; y++) for (var x = 33; x <= 41; x++) if (Face(x, y)) m[y * W + x] = 1;
            if (beard == "longbeard")   // Rauschebart: Vollbart, der spitz bis auf die Brust fällt
            {
                for (var y = 33; y <= 40; y++) for (var x = 28; x <= 47; x++) if (Face(x, y) && (y >= 36 || x >= 44 || x <= 31)) m[y * W + x] = 1;
                for (var y = 40; y <= 52; y++)
                {
                    var k = (y - 40) / 12.0;
                    for (var x = Round(31 + k * 7); x <= Round(46 - k * 5); x++) m[y * W + x] = 1;
                }
                foreach (var (x0, y0) in new[] { (36, 41), (40, 43), (38, 47), (42, 46) }) for (var k = 0; k < 4; k++) Set(m, x0 + k * 0.3, y0 + k, 2);   // Strähnen
            }
            if (beard == "viking")   // Wikingerbart: Vollbart mit zwei geflochtenen Zöpfen bis auf die Brust
            {
                for (var y = 33; y <= 40; y++) for (var x = 28; x <= 47; x++) if (Face(x, y) && (y >= 37 || x >= 44 || x <= 31)) m[y * W + x] = 1;
                foreach (var x0 in new[] { 34, 41 })
                {
                    Capsule(m, x0 + 0.5, 40, x0, 47, 1.4);
                    for (var y = 42; y <= 46; y += 2) Set(m, x0, y, 2);
                }
            }
            if (beard == "pencil") { Rect(m, 35, 34, 39, 34); Set(m, 34, 35); Set(m, 40, 35); }   // dünnes Oberlippenbärtchen mit hängenden Spitzen
            if (beard == "soulpatch") { Rect(m, 36, 38, 38, 38); Set(m, 37, 39); }
            if (beard == "vandyke")   // Spitzbart mit Schnurrbart, unten spitz zulaufend
            {
                for (var y = 37; y <= 40; y++) for (var x = 34; x <= 40; x++) if (Face(x, y) && !(y == 37 && x >= 36 && x <= 38)) m[y * W + x] = 1;
                Rect(m, 35, 41, 39, 41); Rect(m, 36, 42, 38, 42); Set(m, 37, 43);
            }
            if (beard == "sideburns") for (var y = 28; y <= 36; y++) for (var x = 44; x <= 47; x++) if (Face(x, y) && x >= (y >= 34 ? 45 : 44)) m[y * W + x] = 1;
            if (beard == "chinstrap") for (var y = 30; y <= 40; y++) for (var x = 28; x <= 47; x++) if (Face(x, y) && (y >= 39 || (x >= 45 && y >= 31) || (x >= 43 && y >= 37))) m[y * W + x] = 1;
            if (beard is not ("sideburns" or "chinstrap" or "pencil" or "soulpatch")) { Rect(m, 34, 34, 40, 34); Rect(m, 33, 35, 35, 35); Rect(m, 39, 35, 41, 35); }
            if (beard == "handlebar") foreach (var (x, y) in new[] { (32, 35), (31, 34), (31, 33), (30, 32), (42, 35), (43, 34), (43, 33), (44, 32) }) m[y * W + x] = 1;   // hochgezwirbelte Enden
            Paint(t, Shift(m, hx, hy), Hair, new PaintOptions { Hair = true, Soft = true });
            if (P.Mouth == "flat") Stamp(t, ["mmm"], 36 + hx, 36 + hy);
            if (beard == "viking")   // Perlen in Akzentfarbe
                foreach (var x in new[] { 34, 41 }) { Px(t, x + hx, 44 + hy, Code(Acc, 1)); Px(t, x + 1 + hx, 44 + hy, Code(Acc, 2)); Px(t, x + hx, 45 + hy, Code(Acc, 3)); }
            if (beard is "longbeard" or "viking")
                for (var y = 41; y < W; y++)
                    for (var x = 0; x < W; x++)
                        if (m[y * W + x] != 0 && Inb(x + hx, y + hy)) { var q = (y + hy) * W + x + hx; beardLow.Add((q, t[q])); }
        }
        Expression(t, hx, hy, P, blink);

        // 5) Haare, Ohr, Kopfbedeckung (rig.js Z. 359–404)
        // Rasterfrisuren: Krone und Kochmütze sitzen schmal oben im Haar, darunter nichts kappen; sonst bekommt die Schnittkante eine Kontur
        var hairClip = hair.Drape && hat is "crown" or "chef" ? 0 : clipY;
        if (hair.Grid != null)
        {
            Stamp(t, hair.Grid, OX + hx, OY + hy, HairKey, minRow: hairClip != 0 ? hairClip - OY : 0);
            if (hair.Drape && hairClip != 0 && hairClip - OY < hair.Grid.Length)
            {
                var r = hair.Grid[hairClip - OY];
                for (var c = 0; c < r.Length; c++)
                    if (r[c] is >= '1' and <= '5' && Inb(OX + c + hx, hairClip + hy)) t[(hairClip + hy) * W + OX + c + hx] = Code(Hair, 4);
            }
        }
        else
        {
            var hf = hair.Front;
            if (clipY != 0) { hf = (byte[])hf.Clone(); Array.Clear(hf, 0, clipY * W); }
            Paint(t, Shift(hf, hx, hy), Hair, new PaintOptions { Hair = true, Soft = true });
        }
        if (!hair.Drape)   // Schlagschatten der Haare auf der Stirn; Rasterfrisuren bringen ihn selbst mit
            for (var y = 2; y < W; y++)
            for (var x = 0; x < W; x++)
            {
                var p = y * W + x;
                if (y - hy < 27 && head[p] != 0 && MatOf(t[p]) == Skin && ToneOf(t[p]) < 2 && (MatOf(t[p - W]) == Hair || MatOf(t[p - 2 * W]) == Hair)) t[p] = Code(Skin, 2);
            }
        if (hair.Ear || (clipY != 0 && hair.Back == null && hairStyle != "bob" && hairStyle != "afro")) Stamp(t, RefEar, OX + 28 + hx, OY + 19 + hy);
        var hairTop = 15;   // oberste belegte Zeile über der Kopfmitte, relativ zum Kopf
        for (var y = 1; y < 30 + hy; y++)
            if (Enumerable.Range(39, 5).Any(x => t[y * W + x + hx] != 0)) { hairTop = y - hy; break; }
        if (top == "maid" && hat == "none")   // Rüschenhaube: weißes Band mit gezacktem Rand auf dem Scheitel
        {
            int TopAt(int x) { for (var y = 1; y < 40 + hy; y++) if (t[y * W + x + hx] != 0) return y - hy; return 20; }
            for (var x = 33; x <= 50; x++)
            {
                var y0 = TopAt(x) + 2;
                Px(t, x + hx, y0 - 1 + hy, Fx(x % 2 != 0 ? "mug3" : "cord")); Px(t, x + hx, y0 + hy, Fx("cord")); Px(t, x + hx, y0 + 1 + hy, Fx("mug2"));
                if (x % 2 == 0) Px(t, x + hx, y0 - 2 + hy, Fx("mug3"));
            }
        }
        if (hat == "catears" || (hat == "none" && costume != null)) DrawEars(t, hat, costume, hx, hy);
        if (hat is not ("none" or "headphones" or "catears")) DrawHat(t, hat, hx, hy, hairTop);
        if (hat == "headphones")
        {
            // Bügel: Viertelbogen von der Ohrmuschel hinauf zum Scheitel, Höhe nach der Frisur; hinter dem Scheitel verdeckt
            int cx = 41 + hx, cy = 29 + hy;
            double rx = 10, ry = cy - (hairTop + hy) + 0.2;
            byte[] Arc(double t0, double t1)
            {
                var m = Mk();
                for (var a = t0; a <= t1; a += 1.5) Disc(m, cx + rx * Math.Cos(a * Math.PI / 180), cy - ry * Math.Sin(a * Math.PI / 180), 1.9);
                return m;
            }
            var seen = (int[])t.Clone();
            Paint(t, Arc(90, 128), Acc, new PaintOptions { Hl = 1, Sh = 0 });
            for (var p = 0; p < W * W; p++) if (seen[p] != 0) t[p] = seen[p];
            Paint(t, Arc(2, 90), Acc, new PaintOptions { Hl = 1, Sh = 0 });
            // Muschel: runde Schale, Polster (dunkel) zur Gesichtsseite
            Stamp(t, PhoneCup, 47 + hx, 28 + hy, PhoneKey);
        }

        // 6) Gesichts-Extras und Brille (rig.js Z. 407–426)
        var extra = string.IsNullOrEmpty(recipe.Extra) ? "none" : recipe.Extra;
        void Fp(int x, int y, int c) => Px(t, x + hx, y + hy, c);
        if (extra == "freckles") foreach (var (x, y) in new[] { (30, 34), (32, 33), (34, 34), (40, 34), (42, 33), (44, 34) }) { if (MatOf(t[(y + hy) * W + x + hx]) == Skin) Fp(x, y, Code(Skin, 3)); }
        if (extra == "blush") foreach (var (x, y) in new[] { (30, 34), (31, 34), (42, 34), (43, 34), (44, 34) }) { if (MatOf(t[(y + hy) * W + x + hx]) == Skin) Fp(x, y, Fx("blush")); }
        if (extra == "earring" && hair.Ear) { Fp(50, 36, Fx("gold")); Fp(50, 37, Fx("gold")); Fp(51, 37, Fx("gold")); }
        if (extra == "plaster") { for (var x = 41; x <= 44; x++) { Fp(x, 33, Fx("cord")); Fp(x, 34, Fx("mug2")); } Fp(42, 33, Fx("mug2")); }
        bool OnSkin(int x, int y) => MatOf(t[(y + hy) * W + x + hx]) == Skin;
        if (extra == "scar")
            foreach (var (x, y, c) in new[] { (45, 29, 4), (44, 30, 4), (44, 31, 4), (43, 32, 4), (43, 33, 4), (42, 34, 4), (43, 30, 3), (45, 31, 3), (42, 33, 3), (44, 33, 3) })
                if (OnSkin(x, y)) Fp(x, y, Code(Skin, c));
        if (extra == "warpaint")
            foreach (var (x, y) in new[] { (29, 34), (30, 34), (31, 34), (32, 34), (30, 36), (31, 36), (32, 36), (41, 34), (42, 34), (43, 34), (44, 34), (41, 36), (42, 36), (43, 36) })
                if (OnSkin(x, y)) Fp(x, y, Code(Acc, y == 34 ? 1 : 2));
        if (extra == "mole") Fp(41, 37, Code(Skin, 4));
        if (extra == "piercing") { Fp(33, 34, Fx("canO")); Fp(32, 35, Fx("canS")); Fp(32, 36, Fx("can1")); Fp(33, 36, Fx("canS")); Fp(34, 35, Fx("canO")); }   // silberner Ring am Nasenflügel
        if (extra == "lashes") foreach (var ex in new[] { 32, 39 }) { Fp(ex - 1, 29, Fx("eye")); Fp(ex - 2, 30, Fx("eye")); Fp(ex + 2, 29, Fx("eye")); }   // Wimpernschlag an den Lidern
        if (extra == "lipstick")   // Lippen in Kräftigrot, beim geschlossenen Mund auch die Unterlippe
        {
            for (var y = 34; y <= 38; y++) for (var x = 33; x <= 41; x++) if (t[(y + hy) * W + x + hx] == Fx("mouth")) Fp(x, y, Fx("lip"));
            if (P.Mouth == "flat") { Fp(37, 37, Fx("lip")); Fp(36, 37, Fx("heart2")); }
        }
        if (extra == "whiskers")   // Schnurrhaare und rosa Nasenspitze
        {
            foreach (var (x, y) in new[] { (27, 33), (28, 33), (29, 34), (26, 35), (27, 35), (28, 35), (29, 35), (27, 37), (28, 36), (43, 34), (44, 33), (45, 33), (43, 35), (44, 35), (45, 35), (46, 35), (43, 36), (44, 37) }) Fp(x, y, Fx("frame"));
            Fp(34, 34, Fx("ham")); Fp(35, 34, Fx("ham"));
        }
        if (extra == "teardrop") { Fp(41, 34, Fx("frame")); Fp(40, 35, Fx("frame")); Fp(41, 35, Fx("frame")); }
        if (extra == "eyebags") foreach (var ex in new[] { 32, 39 }) { Fp(ex - 1, 33, Code(Skin, 2)); Fp(ex, 33, Code(Skin, 3)); Fp(ex + 1, 33, Code(Skin, 3)); Fp(ex + 2, 33, Code(Skin, 2)); }
        if (extra == "sweat") Stamp(t, ["..o.", ".oao", "oaab", "oabb", ".oo."], 45 + hx, 24 + hy, SweatKey);
        var g = recipe.Glasses ?? "";
        if (g == "heart")   // Herzbrille: zwei rosa Herzen, Bügel in Herzrot
        {
            foreach (var ex in new[] { 32, 39 }) Stamp(t, [".oo.oo.", "oaaobbo", "oabbbbo", ".obbbo.", "..obo..", "...o..."], ex - 3 + hx, 29 + hy, HeartKey);
            for (var x = 43; x <= 48; x++) Fp(x, 31, Fx("heartO"));
        }
        else if (g == "anaglyph")   // 3D-Brille: Papprahmen, links rot, rechts cyan
        {
            for (var y = 29; y <= 34; y++)
                for (var x = 29; x <= 43; x++)
                {
                    if (y == 34 && x is 36 or 37) continue;   // Aussparung für die Nase
                    var lens = y > 29 && y < 34 && ((x > 29 && x < 35) || (x > 37 && x < 43));
                    Fp(x, y, lens ? Fx(x < 36 ? "red3d" : "cyan3d") : Fx("cord"));
                }
            Fp(33, 30, Fx("white")); Fp(41, 30, Fx("white"));
            for (var x = 44; x <= 48; x++) Fp(x, 31, Fx("cord"));
        }
        else if (g == "browline")   // Hornbrille: dicker Steg oben, unten dünner Rand
        {
            foreach (var ex in new[] { 32, 39 })
                for (var y = 29; y <= 34; y++)
                    for (var x = ex - 2; x <= ex + 3; x++)
                    {
                        bool side = x == ex - 2 || x == ex + 3;
                        if (y <= 30) Fp(x, y, Fx(y == 29 && side ? "frame" : "brow"));
                        else if ((side || y == 34) && !(side && y == 34)) Fp(x, y, Fx("frame"));
                        if (y == 31 && x == ex + 2) Fp(x, y, Fx("white"));
                    }
            Fp(36, 30, Fx("brow"));
            for (var x = 43; x <= 48; x++) Fp(x, 30, Fx("brow"));
        }
        else if (g == "visor")   // Cyber-Visor: durchgehendes Band in Akzentfarbe mit Lichtstreifen
        {
            for (var y = 29; y <= 33; y++)
                for (var x = 28; x <= 46; x++)
                {
                    if (x is 28 or 46 && y is 29 or 33) continue;
                    Fp(x, y, y is 29 or 33 || x is 28 or 46 ? Code(Acc, 4) : Code(Acc, y == 30 ? 0 : y == 31 ? 1 : 2));
                }
            foreach (var x in new[] { 31, 32, 33, 39, 40 }) Fp(x, 31, Fx("white"));
            Fp(30, 30, Fx("white"));
            for (var x = 47; x <= 49; x++) { Fp(x, 30, Fx("frame")); Fp(x, 31, Fx("frame")); }
        }
        else if (g == "aviator")   // Pilotenbrille: Tropfengläser mit Goldrand und Doppelsteg
        {
            foreach (var ex in new[] { 32, 39 }) Stamp(t, ["oooooo", "owaaao", "oaaabo", "oabbbo", ".obbo.", "..oo.."], ex - 2 + hx, 29 + hy, AviatorKey);
            Fp(36, 29, Fx("gold"));
            for (var x = 43; x <= 48; x++) Fp(x, 30, Fx("gold"));
        }
        else if (g == "cateye")   // Katzenaugenbrille: Rahmen in Akzentfarbe mit spitzen Ecken nach außen
        {
            Stamp(t, ["o......", ".oppppo", ".o....o", ".o....o", "..oooo."], 29 + hx, 29 + hy, CateyeKey);
            Stamp(t, ["......o", "oppppo.", "o....o.", "o....o.", ".oooo.."], 37 + hx, 29 + hy, CateyeKey);
            Fp(36, 30, Code(Acc, 3));
            for (var x = 44; x <= 48; x++) Fp(x, 30, Code(Acc, 3));
            Fp(34, 31, Fx("white")); Fp(41, 31, Fx("white"));
        }
        else if (g == "ski")   // Skibrille: großes verspiegeltes Glas, Band in Akzentfarbe
        {
            for (var y = 29; y <= 34; y++)
                for (var x = 28; x <= 46; x++)
                {
                    if ((x is 28 or 46 && y is 29 or 34) || (y == 34 && x >= 36 && x <= 37)) continue;
                    Fp(x, y, y is 29 or 34 || x is 28 or 46 || (y == 33 && x is 35 or 38) ? Fx("frame") : Fx(y <= 30 ? "ski1" : y <= 32 ? "ski2" : "wine1"));
                }
            Fp(30, 30, Fx("white")); Fp(31, 30, Fx("white")); Fp(30, 31, Fx("white")); Fp(41, 30, Fx("white"));
            for (var x = 47; x <= 50; x++) { Fp(x, 30, Code(Acc, 1)); Fp(x, 31, Code(Acc, 1)); Fp(x, 32, Code(Acc, 3)); }
        }
        else if (g == "pixel")   // Pixel-Sonnenbrille: schwarz mit Treppenglanz
            Stamp(t, ["oooooooooooooooooooo", ".owoooo.owoooo", "..owooo..owooo", "...ooo....ooo"], 29 + hx, 29 + hy, PixelKey);
        else if (g != "none")
        {
            var dark = g == "sun" || g == "patch";
            var f = Fx(dark ? "sun" : "frame");
            foreach (var ex in g == "monocle" ? [39] : g == "patch" ? [32] : new[] { 32, 39 })
            {
                int x0 = ex - 2, x1 = ex + 3, y0 = 29, y1 = 34;
                for (var y = y0; y <= y1; y++)
                    for (var x = x0; x <= x1; x++)
                    {
                        bool border = x == x0 || x == x1 || y == y0 || y == y1, corner = (x == x0 || x == x1) && (y == y0 || y == y1);
                        if (g != "square" && corner) continue;
                        if (border || dark) Fp(x, y, f);
                    }
                if (g == "sun") { Fp(ex - 1, 30, Fx("sunHi")); Fp(ex, 30, Fx("sunHi")); Fp(ex - 1, 31, Fx("sunHi")); }
                else if (g != "patch") { Fp(ex + 2, 30, Fx("white")); Fp(ex + 2, 31, Fx("gl2")); }   // Glanz im Glas
            }
            if (g == "monocle") foreach (var (x, y) in new[] { (42, 35), (43, 36), (43, 37), (44, 38), (44, 39), (45, 40), (45, 41) }) Fp(x, y, Fx("gold"));
            else if (g == "patch") { for (var k = 0; k <= 10; k++) Fp(36 + k, 29 - Round(k * 0.45), f); Fp(29, 29, f); }
            else { Fp(36, 31, f); for (var x = 43; x <= 48; x++) Fp(x, 31, f); }
        }

        if (hat == "headphones" && g != "none") Stamp(t, PhoneCup, 47 + hx, 28 + hy, PhoneKey);   // Brillenbügel verschwinden unter der Ohrmuschel

        // 6b) Hals: Schal, Krawatte, Fliege, Ausweis (rig.js Z. 429–446)
        DrawNeck(t, string.IsNullOrEmpty(recipe.Neck) ? "none" : recipe.Neck, uy);
        foreach (var (q, c) in beardLow) t[q] = c;

        // 7) Arme: naher Arm, dann ferner Arm mit Hand und Gegenstand (rig.js Z. 449–466)
        if (info != null) info.Item = null;
        var nearHand = (X: 0, Y: 0);
        void Arm(double[] sh, double[] ang, bool withItem)
        {
            double[] s = [sh[0], sh[1] + uy];
            var l = Limb(s, ang[0], ang[1], UA, FA * (ang.Length > 2 ? ang[2] : 1));
            double[] el = l[0], wr = l[1], d2 = l[2];
            double[] hand = [wr[0] + d2[0] * 2.5, wr[1] + d2[1] * 2.5];
            int hxr = Round(hand[0]), hyr = Round(hand[1]);
            if (top is "tshirt" or "dress" or "gown" or "polo" or "croptop" or "hawaii" or "jersey" or "maid" or "tanktop")
            {
                var sk = Mk(); Capsule(sk, s[0], s[1], el[0], el[1], 2.7); Capsule(sk, el[0], el[1], wr[0], wr[1], 2.7); Paint(t, sk, Skin);
                var d1 = Dir(ang[0]);
                var m = Mk();
                if (top is "gown" or "maid") { Capsule(m, s[0], s[1], s[0] + d1[0] * 2.6, s[1] + d1[1] * 2.6, ArmR + 1.3); Paint(t, m, Top, new PaintOptions { Hl = 1, Merge = [s[0], s[1], 5.5] }); }   // Puffärmel
                else if (top != "tanktop") { Capsule(m, s[0], s[1], s[0] + d1[0] * 3.4, s[1] + d1[1] * 3.4, ArmR + 0.2); Paint(t, m, Top, new PaintOptions { Merge = [s[0], s[1], 5.5] }); }
                if (top == "maid")   // weiße Manschette am Puffärmel
                {
                    for (var p = 0; p < W * W; p++)
                        if (m[p] != 0 && MatOf(t[p]) == Top && (p % W - s[0]) * d1[0] + (p / W - s[1]) * d1[1] > 2.6) t[p] = Fx(ToneOf(t[p]) == 4 ? "mug3" : "cord");
                }
                if (top == "hawaii") for (var p = 0; p < W * W; p++) if (m[p] != 0) Flowers(p);
                if (top == "jersey")   // Ärmelbündchen in Akzentfarbe
                    for (var p = 0; p < W * W; p++)
                        if (m[p] != 0 && MatOf(t[p]) == Top && ToneOf(t[p]) != 4 && (p % W - s[0]) * d1[0] + (p / W - s[1]) * d1[1] > 2.4) t[p] = Code(Acc, ToneOf(t[p]));
            }
            else
            {
                var m = Mk(); Capsule(m, s[0], s[1], el[0], el[1], ArmR); Capsule(m, el[0], el[1], wr[0], wr[1], ArmR);
                Paint(t, m, Top, new PaintOptions { Stripe = stripe, Merge = [s[0], s[1], 5.5] });
                if (top == "flannel") for (var p = 0; p < W * W; p++) if (m[p] != 0) Plaid(p);
                if (costume == "cow") Spots((el[0], el[1], 1.6));
            }
            // Strähnen über der Schulter, Hand und Gegenstand davor
            if (hair.Drape) Stamp(t, hair.Grid!, OX + hx, OY + hy, HairKey, minRow: Math.Max(DrapeRow, clipY != 0 ? clipY - OY : 0));
            var it = withItem && item != "none" ? Items.GetValueOrDefault(item) : null;
            if (!withItem) nearHand = (hxr, hyr);
            if (it is { Tool: true })   // die Hand umgreift den Griff, beim Zweihandgriff auch die nahe Hand weiter unten
            {
                DrawTool(t, item, hxr, hyr, P, uy, hx, hy, nearHand); Stamp(t, RefHand, hxr - 4, hyr - 3);
                if (P.TwoHand || P.Cast == 6) Stamp(t, RefHand, nearHand.X - 4, nearHand.Y - 3);
                return;
            }
            if (!(it != null && it.HideHand && P.ItemT == 0 && !P.LowArm)) Stamp(t, RefHand, hxr - 4, hyr - 3);
            if (it != null)
            {
                var off = RigAnims.Lerp(it.Hold, it.Mouth, P.ItemT);
                int ox = hxr + Round(off[0]), oy = hyr + Round(off[1]);
                Stamp(t, it.Grid, ox, oy, it.Key);
                if (info != null) info.Item = new RigItemInfo(ox, oy, it.Grid[0].Length, it.Grid.Length, P.ItemT == 1);
            }
        }
        Arm(ShN, P.Near, false);
        Arm(ShF, P.Far, true);
        if (P.Gleam > 0)   // Mogg: die Jawline blitzt – großes Funkeln am Kinn, bei 2 ein kleines am Kieferwinkel
        {
            int gx = 31 + hx, gy = 41 + hy;
            foreach (var k in new[] { -2, -1, 1, 2 }) { Px(t, gx + k, gy, Fx("gold")); Px(t, gx, gy + k, Fx("gold")); }
            Px(t, gx, gy, Fx("white"));
            if (P.Gleam > 1) { int sx = 45 + hx, sy = 38 + hy; Px(t, sx, sy, Fx("white")); Px(t, sx - 1, sy, Fx("gold")); Px(t, sx + 1, sy, Fx("gold")); Px(t, sx, sy - 1, Fx("gold")); Px(t, sx, sy + 1, Fx("gold")); }
        }
        if (info != null) { info.Mouth = (36 + hx, 36 + hy); info.Puff = P.Puff; }
        if (P.Dx != 0 || P.Rot != 0 || P.Flip || P.Lean != 0) Transform(t, P, by, info);
        if (P.Tornado != 0) Tornado(t, P.Tornado, P.Swirl);
        return t;
    }

    // cos/sin der Achteldrehungen als Literale wie in rig.js, damit beide Bit für Bit gleich rechnen
    private const double R2 = 0.7071067811865476;
    private static readonly int[] ShoeTurn = [0, 0, 0, 1, 2, 7, 6];
    private static readonly (double C, double S)[] Rot8 = [(1, 0), (R2, R2), (0, 1), (-R2, R2), (-1, 0), (-R2, -R2), (0, -1), (R2, -R2)];

    private static readonly int[] Wob = [0, 1, 1, 1, 0, -1, -1, -1];

    /// <summary>
    /// Wirbelsturm in Akzentfarbe: Trichter mit Spitze am Boden, der sich windet (Wob). Gebogene Ringe (k) steigen mit der Phase auf,
    /// Licht und Schatten (sh) laufen als Spiralbänder seitwärts, das wirkt wie Drehen. swirl = Dicke der Ringe von 24:
    /// klein lässt die Figur durchscheinen, 24 verhüllt sie ganz.
    /// </summary>
    private static void Tornado(int[] t, int phase, int swirl)
    {
        if (swirl >= 24) Array.Clear(t);   // ganz geschlossen: die Figur ist im Wirbel verschwunden
        for (var y = 6; y <= 76; y++)
        {
            int hw = 2 + (76 - y) * 2 / 5, cx = 41 + Wob[(phase + (y >> 3)) % 8];
            for (var x = cx - hw; x <= cx + hw; x++)
            {
                int u = x - cx + hw, d = u - hw, k = (y * 3 + d * d * 12 / (hw * hw + 1) + phase * 7) % 24;
                if (k >= swirl) continue;
                var sh = (u * 3 + 240 - y * 2 + phase * 9) % 24;   // schräge Spiralbänder, laufen seitwärts
                var edge = u < 2 || u > 2 * hw - 2;
                Px(t, x, y, k == 0 && sh < 8 ? Fx("white") : Code(Acc, edge || sh >= 15 ? 3 : sh < 8 ? 1 : 2));
            }
        }
        if (swirl < 12) return;
        for (var s = 0; s < 6; s++)   // Funken, die um den Wirbel fliegen
        {
            int sx = 41 + (phase * 7 + s * 13) % 56 - 28, sy = 8 + (phase * 5 + s * 11) % 56;
            Px(t, sx, sy, Fx("white")); Px(t, sx + 1, sy, Fx("white")); Px(t, sx + 2, sy, Code(Acc, 1)); Px(t, sx - 1, sy, Code(Acc, 1));
        }
    }

    /// <summary>Ganze Figur versetzen (Dx), in Achteldrehungen um die Körpermitte drehen (Rot, im Uhrzeigersinn) und spiegeln (Flip).</summary>
    private static void Transform(int[] t, Pose P, int by, RigRenderInfo? info)
    {
        var src = (int[])t.Clone();
        var (c, s) = Rot8[P.Rot & 7];
        double cx = 41.5, cy = 50.5 + by;
        // lean: Oberkörper ab der Hüfte zeilenweise scheren – so viele Pixel nach vorn (links), wie der Kopf 24 Zeilen über der Hüfte wandert
        var hip = 58 + by;
        int Shear(int y) => y < hip ? Round(P.Lean * (hip - y) / 24.0) : 0;
        Array.Clear(t);
        for (var y = 0; y < W; y++)
            for (var x = 0; x < W; x++)
            {
                double u = (P.Flip ? 83 - x : x) - P.Dx - cx, v = y - cy;
                int sx = Round(cx + c * u + s * v), sy = Round(cy - s * u + c * v);
                var lx = sx + Shear(sy);
                if (Inb(lx, sy)) t[y * W + x] = src[sy * W + lx];
            }
        if (info == null) return;
        var mx = info.Mouth.X - Shear(info.Mouth.Y);
        info.Mouth = (P.Flip ? 83 - P.Dx - mx : mx + P.Dx, info.Mouth.Y);
        if (info.Item is { } it) info.Item = P.Rot != 0 || P.Flip ? null : it with { X = it.X + P.Dx - Shear(it.Y) };
    }

    private static readonly int[] Pond = [10, 74];   // Mitte des Teichs vor den Füßen

    /// <summary>
    /// Werkzeuge (drawTool in rig.js): Lichtschwert bzw. Angel ab der Hand (hx, hy) entlang P.Tool.
    /// ox, oy = Kopfversatz (für Zzz und !), nh = nahe Hand (hält den gefangenen Fisch).
    /// </summary>
    private static void DrawTool(int[] t, string id, int hx, int hy, Pose P, int uy, int ox, int oy, (int X, int Y) nh)
    {
        var d = P.Tool ?? Items[id].Dir!;
        byte[] ToolMask(double x, double y, double[] v, double k0, double k1, double r) { var m = Mk(); Capsule(m, x + v[0] * k0, y + v[1] * k0, x + v[0] * k1, y + v[1] * k1, r); return m; }
        static bool EdgeOf(byte[] m, int p)
        {
            int x = p % W, y = p / W;
            return !Inb(x + 1, y) || m[p + 1] == 0 || !Inb(x - 1, y) || m[p - 1] == 0 || !Inb(x, y + 1) || m[p + W] == 0 || !Inb(x, y - 1) || m[p - W] == 0;
        }
        static double[] Unit(double x, double y) { var l = Math.Sqrt(x * x + y * y); return [x / l, y / l]; }
        void Star(int x, int y, int arm) { Px(t, x, y, Fx("white")); Px(t, x - 1, y, arm); Px(t, x + 1, y, arm); Px(t, x, y - 1, arm); Px(t, x, y + 1, arm); }   // Funkeln
        if (id == "saber")   // Lichtschwert: Hieb-Bogen, summende Klinge in Akzentfarbe mit weißem Kern, Metallgriff
        {
            if (P.Trail is { } tr)   // Bogen zwischen alter und neuer Klingenrichtung, nur eine schmale Sichel außen; Nachglühen gepunktet
            {
                var mid = Unit(tr[0] + d[0], tr[1] + d[1]);
                var m = Mk();
                Tri(m, hx, hy, hx + tr[0] * 16, hy + tr[1] * 16, hx + mid[0] * 16, hy + mid[1] * 16);
                Tri(m, hx, hy, hx + mid[0] * 16, hy + mid[1] * 16, hx + d[0] * 16, hy + d[1] * 16);
                for (var p = 0; p < W * W; p++)
                {
                    int x = p % W, y = p / W;
                    var r2 = Sq(x - hx) + Sq(y - hy);
                    if (m[p] != 0 && r2 >= 121 && (!P.Afterglow || (x + y) % 2 == 0)) t[p] = Code(Acc, P.Afterglow || r2 >= 225 ? 1 : 0);
                }
            }
            byte[] glow = ToolMask(hx, hy, d, 4, 16, P.Hum ? 1.3 : 1.7), core = ToolMask(hx, hy, d, 4, 16, 0.8);
            for (var p = 0; p < W * W; p++) if (glow[p] != 0) t[p] = core[p] != 0 ? Fx("white") : Code(Acc, 0);
            var hilt = ToolMask(hx, hy, d, -6, 3, 1.2);   // langer Griff für zwei Hände
            for (var p = 0; p < W * W; p++) if (hilt[p] != 0) t[p] = Fx(EdgeOf(hilt, p) ? "canO" : "canS");
            Px(t, Round(hx + d[0] * 3), Round(hy + d[1] * 3), Fx("frame")); Px(t, Round(hx - d[0] * 6), Round(hy - d[1] * 6), Fx("canO"));
            int sx = Round(hx + d[0] * 16), sy = Round(hy + d[1] * 16);
            if (P.Sparks)   // Treffer-Funken
                foreach (var (x, y, c) in new[] { (-2, -1, "gold"), (1, -3, "white"), (-1, 2, "gold"), (3, 1, "white"), (-4, 1, "beerHi"), (2, 3, "gold") }) Px(t, sx + x, sy + y, Fx(c));
            if (P.Sparkle > 0) Star(sx - 2, sy - 2, Code(Acc, 0));
            if (P.Sparkle > 1) { Star(sx + 3, sy + 1, Fx("gold")); Px(t, sx - 4, sy + 3, Fx("white")); }
            return;
        }
        // Angel: Teich vor den Füßen mit Wellen, Rute mit Korkgriff und Rolle (biegt sich in einer Kurve), Schnur zur Pose bzw. zum Fisch
        var cast = P.Cast;
        int px0 = Pond[0], py0 = Pond[1] + uy;
        if (cast >= 2)
        {
            for (var y = py0 - 2; y <= py0 + 2; y++)
                for (var x = px0 - 9; x <= px0 + 9; x++)
                {
                    var e = Sq((x - px0) / 9.2) + Sq((y - py0) / 2.3);
                    if (e > 1) continue;
                    Px(t, x, y, Fx(e > 0.6 ? "gl3" : (x + y) % 5 == 0 ? "gl1" : "gl2"));
                }
            if (P.Leap) { Stamp(t, FishLeap, px0 - 8, py0 - 7, FishKey); Px(t, px0 - 6, py0 - 2, Fx("white")); Px(t, px0 - 4, py0 - 3, Fx("gl1")); }   // ein Fisch springt
        }
        var rod = Mk();
        (double[] V, double L)[] segs = P.Bend is { } bend ? [(d, 8), (Unit(d[0] + bend[0], d[1] + bend[1]), 7), (bend, 6)] : [(d, 20)];
        double jx = hx - d[0] * 3, jy = hy - d[1] * 3;
        for (var k = 0; k < segs.Length; k++)
        {
            var (v, l) = segs[k];
            var len = k == 0 ? l + 3 : l;
            Capsule(rod, jx, jy, jx + v[0] * len, jy + v[1] * len, 0.7);
            jx += v[0] * len; jy += v[1] * len;
        }
        for (var p = 0; p < W * W; p++) if (rod[p] != 0) t[p] = Fx(EdgeOf(rod, p) ? "brO" : "br2");
        var grip = ToolMask(hx, hy, d, -4, 2, 1.2);
        for (var p = 0; p < W * W; p++) if (grip[p] != 0) t[p] = Fx(EdgeOf(grip, p) ? "brO" : "br1");
        int rx = Round(hx + d[0] * 3 + d[1] * 2), ry = Round(hy + d[1] * 3 - d[0] * 2);   // Rolle unter der Rute
        Stamp(t, [".o.", "oso", ".o."], rx - 1, ry - 1, ReelKey);
        int tx = Round(jx), ty = Round(jy);
        if (cast == 6)   // Fisch vom Haken, stolz in der nahen Hand
        {
            Stamp(t, P.Wiggle ? FishWiggle : Fish, nh.X - 5, nh.Y + 1, FishKey);
            Px(t, tx, ty + 1, Fx("mug3")); Px(t, tx, ty + 2, Fx("mug3"));
        }
        else
        {
            var (ex, ey) = cast switch { 0 => (tx, ty + 5), 1 => (tx - 9, ty + 3), 2 => (px0, py0 - 2), 3 => (px0, py0 - 1), 4 => (tx - 4, ty + 10), _ => (tx, ty + 7) };
            var n = Math.Max(Math.Max(Math.Abs(ex - tx), Math.Abs(ey - ty)), 1);
            for (var k = 1; k < n; k++) Px(t, Round(tx + (double)((ex - tx) * k) / n), Round(ty + (double)((ey - ty) * k) / n), Fx("mug3"));
            if (cast is 2 or 3)   // Wellenringe um die Pose, beim Biss weiter
            {
                var r = (P.Ripple != 0 ? P.Ripple : 2) + (cast == 3 ? 1 : 0);
                foreach (var sxn in new[] { -1, 1 }) { Px(t, ex + sxn * r, ey + 2, Fx("gl1")); Px(t, ex + sxn * (r + 2), ey + 2, Fx("white")); Px(t, ex + sxn * (r - 1), ey + 1, Fx("gl1")); }
            }
            if (cast == 3) { foreach (var (x, y) in new[] { (-3, -1), (3, -1), (-2, -3), (2, -3), (0, -4) }) Px(t, ex + x, ey + y, Fx("white")); }   // Biss: Pose taucht ab, es spritzt
            else if (cast >= 4)
            {
                Stamp(t, P.Wiggle ? FishWiggle : Fish, ex, ey - 2, FishKey);
                if (cast == 4) foreach (var (x, y) in new[] { (-2, 4), (3, 5), (8, 3), (1, 7), (11, 6), (6, 8) }) Px(t, ex + x, ey + y, Fx(y > 5 ? "gl2" : "gl1"));   // Tropfen
            }
            else { Px(t, ex, ey, Fx("red")); Px(t, ex + 1, ey, Fx("red")); Px(t, ex, ey - 1, Fx("white")); Px(t, ex + 1, ey - 1, Fx("white")); }
        }
        if (P.Sparkle > 0 && cast >= 5)
        {
            var (fx0, fy0) = cast == 6 ? (nh.X - 5, nh.Y + 1) : (tx, ty + 5);
            Star(fx0 + 13, fy0, Fx("gold"));
            if (P.Sparkle > 1) Star(fx0 - 2, fy0 - 2, Fx("gold"));
        }
        if (P.Zzz > 0) { Stamp(t, ZSmall, 57 + ox, 18 + oy, ZzzKey); if (P.Zzz > 1) Stamp(t, ZBig, 61 + ox, 11 + oy, ZzzKey); }   // döst
        if (P.Alert) Stamp(t, Bang, 47 + ox, 5 + oy, BangKey);   // Biss!
    }

    /// <summary>Schuhe, die das Schuhraster umfärben (shoeStyle in rig.js): r = Zeile (5 = Sohle), c = Spalte (0 = Spitze), ch = F (Fläche) oder G (Kontur).</summary>
    private static int ShoeStyle(string legs, char ch, int r, int c) => legs switch
    {
        "sneakers" => r == 5 ? Fx("cord") : ch == 'F' && (r == 2 || r == 3) && c >= 5 && c <= 7 ? Code(Acc, 1) : ch == 'F' && r == 1 && c % 2 == 0 ? Fx("cord") : Code(Shoes, ch == 'G' ? 4 : 1),
        "flipflops" => r == 5 ? Code(Shoes, 1) : r == 2 && (c == 4 || c == 5) ? Code(Shoes, 3) : Code(Skin, ch == 'G' ? 4 : 1),
        "sandals" => r == 5 ? Code(Shoes, 4) : ch == 'F' && (r == 1 || r == 3) ? Code(Shoes, 1) : Fx(ch == 'G' ? "mug3" : "cord"),
        _ => r == 5 ? Fx("mug2") : Fx(ch == 'G' ? "mug3" : "cord"),   // Hasenpantoffeln: flauschig weiß
    };

    // Kopfhörer-Muschel: runde Schale, Polster (dunkel) zur Gesichtsseite
    private static readonly string[] PhoneCup = ["..OOOO..", ".ODHAAO.", "ODDHAAAO", "ODDAAAAO", "ODDAAAAO", "ODDAASAO", "ODDAAASO", "ODDAASSO", "ODDASSSO", ".ODSSSO.", "..OOOO.."];

    private static int FirstNonDot(string row)
    {
        var i = 0;
        while (i < row.Length && row[i] == '.') i++;
        return i < row.Length ? i : -1;   // row.search(/[^.]/)
    }

    // Gesichtsausdruck: legt die Formen aus RigAnims.Face über Augen, Brauen und Mund des Referenz-Gesichts (expression und FACE_KEY in rig.js)
    private static readonly Dictionary<char, int> FaceKey = new()
    {
        ['s'] = Code(Skin, 1), ['d'] = Code(Skin, 4), ['m'] = Fx("mouth"), ['t'] = Fx("tongue"), ['e'] = Fx("eye"), ['b'] = Code(Hair, 4),
    };

    private static void Expression(int[] t, int hx, int hy, Pose P, bool blink)
    {
        FaceShape(t, hx, hy, "eyes", blink && P.Eyes == "open" ? "closed" : P.Eyes);
        FaceShape(t, hx, hy, "brows", P.Brows);
        FaceShape(t, hx, hy, "mouth", P.Mouth);
    }

    private static void FaceShape(int[] t, int hx, int hy, string part, string id)
    {
        var f = RigAnims.Face[part];
        if (!f.Shapes.TryGetValue(id, out var rows)) throw new InvalidOperationException($"Unbekannte Form „{id}“ für {part}.");
        foreach (var at in f.At)
            for (var r = 0; r < rows.Length; r++)
                for (var c = 0; c < rows[r].Length; c++)
                    if (rows[r][c] != '.') Px(t, at[0] + c + hx, at[1] + r + hy, FaceKey[rows[r][c]]);
    }

    // Details der Oberteile auf dem Referenz-Rumpf
    private static void DrawTopDetails(int[] t, string top, int uy)
    {
        void Tp(int x, int y, int c) => Px(t, x, y + uy, c);
        switch (top)
        {
            case "hoodie":
            {
                var m = Mk(); Capsule(m, 35.5, 41.6 + uy, 38, 42.6 + uy, 2); Capsule(m, 44.5, 42.8 + uy, 49.5, 42 + uy, 2.1);   // flacher Kapuzenwulst auf den Schultern
                Paint(t, m, Top, new PaintOptions { Sh = 1 });
                for (var x = 38; x <= 45; x++) Tp(x, 50, Code(Top, 2));
                for (var y = 51; y <= 55; y++) { Tp(37, y, Code(Top, 2)); Tp(46, y, Code(Top, 2)); }
                foreach (var x in new[] { 39, 43 }) { for (var y = 43; y <= 47; y++) Tp(x, y, Fx("cord")); Tp(x, 48, Fx("mug3")); }
                break;
            }
            case "cardigan":
                for (var y = 43; y <= 56; y++) for (var x = 38; x <= 43; x++) Tp(x, y, Code(Acc, x == 38 || x == 43 ? 2 : 1));
                break;
            case "gown":   // Borte am Ausschnitt, Gürtel, spitze Taille
                for (var x = 35; x <= 48; x++) { var c = t[(41 + uy) * W + x]; if (MatOf(c) == Top && ToneOf(c) != 4) Tp(x, 41, Code(Acc, 0)); }
                for (var x = 36; x <= 47; x++) { Tp(x, 55, Code(Acc, 1)); Tp(x, 56, Code(Acc, 3)); }
                Tp(40, 57, Code(Acc, 3)); Tp(41, 57, Code(Acc, 1)); Tp(42, 57, Code(Acc, 1)); Tp(43, 57, Code(Acc, 3)); Tp(41, 58, Code(Acc, 3)); Tp(42, 58, Code(Acc, 3));
                break;
            case "dress":   // Gürtel
                for (var x = 36; x <= 47; x++) { Tp(x, 55, Code(Acc, 1)); Tp(x, 56, Code(Acc, 3)); }
                break;
            case "maid":   // weiße Schürze mit Latz und Rüschenkante, Bubikragen, Bund mit Schleife
            {
                void Apron(int x, int y, bool edge) => Tp(x, y, Fx(edge ? "mug3" : "cord"));
                for (var y = 45; y <= 52; y++) for (var x = 38; x <= 45; x++) Apron(x, y, x == 38 || x == 45 || y == 45);
                for (var x = 38; x <= 45; x += 2) Tp(x, 44, Fx("cord"));
                for (var y = 53; y <= 64; y++)
                {
                    var w = (y - 53) * 0.3;
                    int x0 = Round(37 - w), x1 = Round(46 + w);
                    for (var x = x0; x <= x1; x++) Apron(x, y, x == x0 || x == x1);
                    if (y >= 56 && y < 64) Tp(x1 - 1, y, Fx("mug2"));
                }
                for (var x = 36; x <= 48; x++) Tp(x, 64, Fx(x % 2 != 0 ? "mug2" : "cord"));
                for (var x = 36; x <= 47; x++) Tp(x, 54, Code(Top, 3));
                Tp(48, 53, Fx("cord")); Tp(49, 54, Fx("cord")); Tp(48, 55, Fx("mug2")); Tp(49, 56, Fx("mug2"));   // Schleife hinten
                foreach (var (x, y) in new[] { (36, 40), (37, 40), (38, 41), (39, 41), (40, 42), (43, 42), (44, 41), (45, 41), (46, 40), (47, 40) }) Tp(x, y, Fx("cord"));
                Tp(41, 42, Fx("mug2")); Tp(42, 42, Fx("mug2")); Tp(36, 41, Fx("mug3")); Tp(47, 41, Fx("mug3"));
                break;
            }
            case "tanktop":   // Tanktop: schmale Träger, Schultern und Ausschnitt frei
                for (var y = 39; y <= 44; y++)
                    for (var x = 33; x <= 50; x++)
                    {
                        var c = t[(y + uy) * W + x];
                        if (MatOf(c) != Top || x is 37 or 38 or 45 or 46) continue;
                        var tone = ToneOf(c);
                        if (y == 44 && x > 38 && x < 45) Tp(x, y, Code(Top, 3)); else Tp(x, y, Code(Skin, tone == 4 ? 4 : tone >= 2 ? 2 : 1));
                    }
                break;
            case "superhero":   // Superheld: Wappen mit Blitz auf der Brust
                Stamp(t, ["ooooooo", "oaaawao", "oaawaao", ".owwwo.", "..oawo.", "...wo.."], 38, 45 + uy, HeroKey);
                break;
            case "xmas":   // Weihnachtspulli: Bordüre mit Rauten, Schneeflocken
                for (var y = 46; y <= 50; y++)
                    for (var x = 33; x <= 50; x++)
                    {
                        var c = t[(y + uy) * W + x];
                        if (MatOf(c) != Top || ToneOf(c) == 4) continue;
                        if (y == 46 || y == 50) Tp(x, y, Code(Acc, 1));
                        else if (Math.Abs(x % 4 - 1.5) + Math.Abs(y - 48) <= 1.5) Tp(x, y, Fx("cord"));
                    }
                foreach (var (x, y) in new[] { (37, 43), (44, 42), (40, 53), (46, 55), (36, 55) })
                {
                    var c = t[(y + uy) * W + x];
                    if (MatOf(c) == Top && ToneOf(c) != 4) Tp(x, y, Fx("cord"));
                }
                break;
            case "bathrobe":   // Bademantel: Schalkragen, Haut im Ausschnitt, Gürtel in Akzentfarbe
                for (var y = 41; y <= 49; y++)
                {
                    var w = (49 - y) * 0.42;
                    for (var x = 36; x <= 47; x++)
                    {
                        var d = Math.Abs(x - 41.5);
                        if (d <= w) Tp(x, y, Code(Skin, y == 41 ? 2 : 1));
                        else if (d <= w + 2) Tp(x, y, Code(Top, d <= w + 1 ? 0 : 2));
                    }
                }
                for (var x = 35; x <= 48; x++) { Tp(x, 53, Code(Acc, 1)); Tp(x, 54, Code(Acc, 3)); }
                Tp(39, 55, Code(Acc, 1)); Tp(39, 56, Code(Acc, 1)); Tp(40, 55, Code(Acc, 3)); Tp(38, 57, Code(Acc, 1)); Tp(40, 57, Code(Acc, 2));
                break;
            case "jersey":   // Trikot: V-Kragen und Nummer 10 vorn in Akzentfarbe
            {
                for (var i = 0; i <= 3; i++) { Tp(37 + i, 41 + i, Code(Acc, 1)); Tp(46 - i, 41 + i, Code(Acc, 2)); }
                string[] dg = ["xxx.xxx", ".xx.x.x", "..x.x.x", "..x.x.x", "..x.xxx"];   // „1“ und „0“
                for (var y = 0; y < dg.Length; y++) for (var x = 0; x < dg[y].Length; x++) if (dg[y][x] == 'x') Tp(38 + x, 47 + y, Code(Acc, y == 4 ? 2 : 1));
                Tp(38, 47, Code(Top, 1)); Tp(39, 47, Code(Acc, 1));
                break;
            }
            case "dino":   // heller Bauch
                for (var y = 45; y <= 57; y++)
                    for (var x = 35; x <= 46; x++)
                    {
                        var c = t[(y + uy) * W + x];
                        if (MatOf(c) != Top || ToneOf(c) == 4 || Sq((x - 40.5) / 4.6) + Sq((y - 51.5) / 6.6) > 1) continue;
                        Tp(x, y, Fx((y - 45) % 3 == 0 ? "mate1" : "mateL"));
                    }
                break;
            case "blazer" or "labcoat" or "tuxedo":   // Revers: V-Ausschnitt mit Hemd in Akzentfarbe (Smoking: weiß), helle Revers-Kante, Knöpfe, Brusttasche
                for (var y = 41; y <= 49; y++)
                {
                    var w = (49 - y) * 0.42;
                    for (var x = 36; x <= 47; x++)
                    {
                        var d = Math.Abs(x - 41.5);
                        if (d <= w) Tp(x, y, top == "tuxedo" ? Fx(y == 41 ? "mug2" : "cord") : Code(Acc, y == 41 ? 2 : 1));
                        else if (d <= w + 1) Tp(x, y, Code(Top, 4));
                        else if (d <= w + 2) Tp(x, y, Code(Top, 0));
                    }
                }
                foreach (var y in new[] { 51, 54 }) Tp(41, y, Code(Top, 4));
                for (var x = 44; x <= 46; x++) Tp(x, 46, Code(Top, 3));
                if (top == "tuxedo")   // Fliege, Einstecktuch
                {
                    Stamp(t, ["o...o", "ooAoo", "o...o"], 39, 42 + uy, TuxKey);
                    Tp(44, 45, Fx("cord")); Tp(45, 45, Fx("cord")); Tp(45, 44, Fx("cord"));
                }
                if (top == "labcoat") { Tp(44, 44, Fx("blue")); Tp(44, 45, Fx("blue")); Tp(46, 45, Fx("red")); Tp(45, 45, Fx("frame")); }   // Stifte in der Brusttasche
                break;
            case "overalls":   // Latz und Träger in Hosenfarbe, goldene Knöpfe
            {
                var m = Mk(); Rect(m, 37, 48 + uy, 46, 57 + uy); Rect(m, 37, 41 + uy, 38, 47 + uy); Rect(m, 45, 41 + uy, 46, 47 + uy);
                for (var x = 39; x <= 44; x++) m[(51 + uy) * W + x] = 2;
                Paint(t, m, Pants, new PaintOptions { Sh = 1 });
                Tp(38, 48, Fx("gold")); Tp(45, 48, Fx("gold"));
                break;
            }
            case "apron":   // Barista-Schürze in Akzentfarbe: Latz, Bänder, breiter Rock über den Oberschenkeln, Tasche
            {
                var m = Mk(); Rect(m, 38, 46 + uy, 45, 52 + uy); Rect(m, 36, 53 + uy, 47, 62 + uy);
                for (var x = 36; x <= 47; x++) m[(53 + uy) * W + x] = 2;
                for (var y = 57; y <= 59; y++) for (var x = 39; x <= 44; x++) if (y == 57 || x == 39 || x == 44) m[(y + uy) * W + x] = 2;
                Paint(t, m, Acc, new PaintOptions { Sh = 1 });
                for (var y = 41; y <= 45; y++) { Tp(38, y, Code(Acc, 3)); Tp(45, y, Code(Acc, 3)); }
                Tp(48, 53, Code(Acc, 3)); Tp(49, 54, Code(Acc, 3)); Tp(48, 55, Code(Acc, 3));
                break;
            }
        }
    }

    // Katzenohren bzw. Kostüm-Kopf (Panther: spitze Ohren, Kuh: Schlappohren und Hörner), sitzen auf der Frisur
    private static void DrawEars(int[] t, string hat, string? costume, int hx, int hy)
    {
        int TopAt(int x) { for (var y = 1; y < 40 + hy; y++) if (t[y * W + x + hx] != 0) return y - hy; return 20; }   // oberste belegte Zeile der Spalte, relativ zum Kopf
        if (costume == "cow" && hat == "none")
        {
            var m = Mk(); Capsule(m, 50.5, 23, 55, 27, 1.9); Capsule(m, 30.5, 22.5, 27, 26, 1.6);
            Paint(t, Shift(m, hx, hy), Top, new PaintOptions { Sh = 1 });
            foreach (var (x, y) in new[] { (52, 24), (53, 25), (54, 26), (29, 24), (28, 25) }) Px(t, x + hx, y + hy, Fx("ham"));
            Stamp(t, ["o...", "oo..", "oao.", "oabo", ".oao"], 32 + hx, TopAt(34) - 3 + hy, HornKey);
            Stamp(t, ["...o", "..oo", ".oao", "obao", "oao."], 45 + hx, TopAt(47) - 3 + hy, HornKey);
            return;
        }
        if (costume == "dino" && hat == "none")   // Rückenzacken in Akzentfarbe vom Scheitel bis in den Nacken
        {
            var d = Mk();
            foreach (var (x, dy) in new[] { (37, 0), (42, 0), (47, 1), (51, 3) })
            {
                var b = TopAt(x) + 2;
                Tri(d, x - 2.6, b, x + 2.6, b + dy * 0.6, x + 0.8, b - 6);
            }
            Tri(d, 52.5, 27, 56, 31, 58, 24);
            Paint(t, Shift(d, hx, hy), Acc, new PaintOptions { Hl = 1, Sh = 1 });
            return;
        }
        var mat = hat == "catears" ? Acc : Top;
        int fb = TopAt(34) + 3, bb = TopAt(47) + 3;
        var ears = Mk(); var inner = Mk();
        Tri(ears, 29.5, fb + 1, 37.5, fb - 1, 31.5, fb - 7); Tri(ears, 44, bb - 1, 52, bb + 1, 50, bb - 7);
        Tri(inner, 31.5, fb, 35.5, fb - 1, 32.2, fb - 4.5); Tri(inner, 46, bb - 1, 50, bb, 49.4, bb - 4.5);
        Paint(t, Shift(ears, hx, hy), mat, new PaintOptions { Hl = 1, Sh = 1 });
        var sim = Shift(inner, hx, hy);
        for (var p = 0; p < W * W; p++) if (sim[p] != 0 && MatOf(t[p]) == mat && ToneOf(t[p]) != 4) t[p] = Fx("ham");
    }

    // Kopfbedeckungen außer Kopfhörern; hairTop = oberste Haarzeile relativ zum Kopf
    private static void DrawHat(int[] t, string hat, int hx, int hy, int hairTop)
    {
        var m = Mk();
        void Hp(int x, int y, int c) => Px(t, x + hx, y + hy, c);
        int TopAt(int x) { for (var y = 1; y < 40 + hy; y++) if (t[y * W + x + hx] != 0) return y - hy; return 20; }   // oberste belegte Zeile der Spalte, relativ zum Kopf
        var o = new PaintOptions { Hl = 2, Sh = 2, Soft = true };
        Action? post = null;
        void Dome(double g, int lim) { for (var y = 6; y <= lim; y++) for (var x = 20; x < 62; x++) if (InSkull(x, y, g)) m[y * W + x] = 1; }
        switch (hat)
        {
            case "beanie": case "pompom":
                // runde Strickkuppel, darunter ein gerippter Umschlag
                for (var y = 9; y <= 21; y++) for (var x = 20; x < 62; x++) if (Sq((x - 40.5) / 14.3) + Sq((y - 23) / 12.0) <= 1) m[y * W + x] = 1;
                for (var y = 22; y <= 25; y++) for (var x = 20; x < 62; x++) if (InSkull(x, y, 3.6)) m[y * W + x] = (byte)(y == 22 ? 2 : x % 2 == 0 ? 3 : 1);
                o = new PaintOptions { Hl = 1, Sh = 2, Soft = true };
                if (hat == "pompom")
                    post = () =>
                    {
                        var b = Mk(); Disc(b, 41 + hx, 8.6 + hy, 3.1); b[(8 + hy) * W + 40 + hx] = 3; b[(10 + hy) * W + 42 + hx] = 2;
                        Paint(t, b, Acc, new PaintOptions { Hl = 1, Sh = 1 });
                    };
                break;
            case "cap":
                for (var y = 11; y <= 24; y++) for (var x = 20; x < 62; x++) if (Sq((x - 41) / 13.6) + Sq((y - 24.5) / 11.6) <= 1) m[y * W + x] = 1;
                for (var i = 0; i <= 9; i++) Set(m, 40 - i * 0.45, 14 + i, 2);                        // Naht
                Capsule(m, 20.5, 24.8, 33, 23.6, 1.9); Set(m, 41, 13, 3); Set(m, 42, 13, 3);           // Schirm, Knopf
                o = new PaintOptions { Hl = 1, Sh = 2, Soft = true };
                break;
            case "tophat": Rect(m, 31, 8, 50, 20); Capsule(m, 25, 21, 56, 21, 1.6); Rect(m, 32, 16, 49, 18, 3); break;
            case "cowboy":
                Rect(m, 33, 12, 48, 20); Rect(m, 32, 14, 49, 20); m[12 * W + 40] = 0; m[12 * W + 41] = 0;
                Capsule(m, 23, 21, 58, 21, 1.7); Disc(m, 23, 19.6, 1.6); Disc(m, 58, 19.6, 1.6); Rect(m, 33, 18, 48, 19, 2);
                break;
            case "crown":
                Rect(m, 31, 15, 50, 21);
                foreach (var cx in new[] { 32.5, 38, 43, 48.5 }) Tri(m, cx - 2.6, 15, cx + 2.6, 15, cx, 9);
                post = () =>
                {
                    Hp(35, 18, Fx("gemR")); Hp(36, 18, Fx("gemR")); Hp(40, 18, Fx("gemB")); Hp(41, 18, Fx("gemB")); Hp(45, 18, Fx("gemR")); Hp(46, 18, Fx("gemR"));
                };
                break;
            case "chef": Rect(m, 32, 15, 49, 22); Disc(m, 34, 13, 4.5); Disc(m, 41, 11.5, 5); Disc(m, 48, 13, 4.5); Rect(m, 33, 19, 48, 19, 2); break;
            case "party":
            {
                // sitzt oben auf der Frisur, leicht schräg; Höhe richtet sich nach den Haaren
                int bse = Math.Min(hairTop + 5, 21), tip = Math.Max(8, bse - 12);
                var half = Math.Max(4.5, (bse - tip) * 0.62);   // Breite passt sich der Höhe an, damit der Kegel nicht flach wird
                Tri(m, 43 - half, bse, 43 + half, bse - 1, 44, tip); Capsule(m, 43 - half, bse, 43 + half, bse - 1, 0.7);
                for (var y = tip; y < bse; y++) for (var x = 30; x < 54; x++) if (m[y * W + x] != 0 && (x + y) % 4 == 0) m[y * W + x] = 3;
                o = new PaintOptions { Hl = 0, Sh = 1, Soft = true };
                post = () => { var b = Mk(); Disc(b, 44 + hx, tip - 1 + hy, 1.5); Paint(t, b, Acc, new PaintOptions { Hl = 1, Sh = 0 }); };   // Bommel in Hutfarbe
                break;
            }
            case "headband":
                for (var y = 21; y <= 24; y++) for (var x = 20; x < 62; x++) if (InSkull(x, y, 2.6)) m[y * W + x] = 1;
                o = new PaintOptions { Sh = 1, Soft = true };
                break;
            case "bow":
            {
                var by2 = Math.Max(hairTop + 3, 14);   // sitzt seitlich oben auf den Haaren bzw. auf dem Kopf
                Tri(m, 47, by2, 41.5, by2 - 4.5, 41.5, by2 + 4.5); Tri(m, 47, by2, 52.5, by2 - 4.5, 52.5, by2 + 4.5); Disc(m, 47, by2, 1.7); Set(m, 47, by2, 2);
                o = new PaintOptions { Hl = 1, Sh = 1 };
                break;
            }
            case "wizard":   // hoher Spitzhut mit geknickter Spitze, Hutband und Sternen
                Tri(m, 30, 20, 52, 20, 45, 5); Capsule(m, 45, 6, 50, 2, 1.3); Capsule(m, 24, 21.5, 57, 21.5, 1.8); Rect(m, 32, 17, 50, 18, 2);
                post = () =>
                {
                    foreach (var (x, y) in new[] { (40, 12), (44, 9), (37, 15), (47, 14) }) Hp(x, y, Fx("gold"));
                    Hp(43, 10, Fx("white")); Hp(39, 13, Fx("beerHi"));
                };
                break;
            case "viking":   // Helmkuppel mit Nietenband und zwei Hörnern
                Dome(2.4, 22);
                for (var y = 21; y <= 23; y++) for (var x = 20; x < 62; x++) if (InSkull(x, y, 2.8)) m[y * W + x] = (byte)(y == 21 ? 2 : 1);
                for (var y = 10; y <= 20; y++) Set(m, 41, y, 3);
                post = () =>
                {
                    Stamp(t, ["o......", "oo.....", "oao....", "oaao...", ".oaaoo.", ".oaaabo", "..oaabo", "...oooo"], 23 + hx, 11 + hy, HornKey);
                    Stamp(t, ["......o", ".....oo", "....oao", "...oaao", ".ooaao.", "obaaao.", "obaao..", "oooo..."], 52 + hx, 11 + hy, HornKey);
                    foreach (var x in new[] { 26, 31, 36, 46, 51, 56 }) if (InSkull(x, 22, 2.8)) Hp(x, 22, Code(Acc, 0));
                };
                break;
            case "beret":   // flache Baskenmütze, schräg auf den Haaren, mit Stiel
            {
                var b = Math.Min(hairTop + 3, 19);
                for (var y = b - 5; y <= b + 1; y++)
                    for (var x = 24; x < 58; x++)
                        if (Sq((x - 39) / 12.5) + Sq((y - b + 1.5 - (x - 39) * 0.08) / 3.6) <= 1) m[y * W + x] = 1;
                Capsule(m, 42, b - 5, 43, b - 7, 0.8);
                for (var x = 30; x <= 48; x++) if (m[(b + 1) * W + x] != 0) m[(b + 1) * W + x] = 2;
                o = new PaintOptions { Hl = 1, Sh = 1, Soft = true };
                break;
            }
            case "halo":   // schwebender goldener Ring
                post = () =>
                {
                    var top = hairTop;
                    for (var x = 33; x <= 49; x++) top = Math.Min(top, TopAt(x));   // über der höchsten Stelle, auch über Dutt und Knoten
                    var cy = Math.Max(top - 4, 3);
                    for (var a = 0; a < 360; a += 4)
                    {
                        int x = Round(41 + 8.5 * Math.Cos(a * Math.PI / 180)), y = Round(cy + 2.2 * Math.Sin(a * Math.PI / 180));
                        Hp(x, y, Fx(a > 200 && a < 300 ? "beerHi" : a < 180 ? "beer2" : "gold"));
                    }
                    Hp(36, cy - 2, Fx("white")); Hp(37, cy - 2, Fx("white"));
                };
                break;
            case "bucket":   // Fischerhut: runde Kuppel, Krempe hängt rundum schräg nach unten
                for (var y = 9; y <= 21; y++) for (var x = 20; x < 62; x++) if (Sq((x - 40.5) / 11.6) + Sq((y - 21) / 11.5) <= 1) m[y * W + x] = 1;
                for (var y = 20; y <= 24; y++)
                {
                    var w = 12.5 + (y - 20) * 0.9;
                    for (var x = Round(40.5 - w); x <= Round(40.5 + w); x++) Set(m, x, y, (byte)(y == 20 ? 2 : 1));
                }
                o = new PaintOptions { Hl = 1, Sh = 1, Soft = true };
                break;
            case "pirate":   // Dreispitz: Krempe hochgeschlagen, seitlich spitz, vorn ein Totenkopf
                for (var x = 22; x <= 59; x++)
                {
                    var e = Sq((x - 40.5) / 18.5);
                    for (var y = Round(17 - 7 * e); y <= Round(22 - 2 * e); y++) Set(m, x, y);
                }
                Rect(m, 33, 11, 48, 16);
                for (var x = 24; x <= 57; x++) Set(m, x, 20 - 4 * Sq((x - 40.5) / 17), 2);
                post = () => Stamp(t, [".www.", "wewew", "wwwww", ".w.w."], 39 + hx, 13 + hy, SkullKey);
                break;
            case "flowers":   // Blumenkranz: Blüten rund um den Kopf, dazwischen Blätter
                post = () =>
                {
                    int[] fl = [31, 36, 41, 46, 51];   // jede Blüte liegt auf der Haar- bzw. Kopfkontur ihrer Spalte
                    for (var i = 0; i < fl.Length; i++)
                    {
                        var x = fl[i];
                        int y = TopAt(x) + 1, pe = Fx(i % 2 == 1 ? "lei2" : "lei1");
                        if (i < 4) { Hp(x + 2, TopAt(x + 2) + 1, Fx("lettuce")); Hp(x + 3, TopAt(x + 3) + 1, Fx("lettuce")); }
                        Hp(x, y - 1, pe); Hp(x - 1, y, pe); Hp(x + 1, y, pe); Hp(x, y + 1, pe); Hp(x, y, Fx(i % 2 == 1 ? "white" : "lei2"));
                    }
                };
                break;
            case "antlers":   // Rentiergeweih auf einem Haarreif, der der Haar- bzw. Kopfkontur folgt, dazu eine rote Nase
            {
                for (var x = 31; x <= 51; x++) { var t0 = TopAt(x); Set(m, x, t0); Set(m, x, t0 + 1); }
                o = new PaintOptions { Sh = 0, Soft = true };
                int lb = TopAt(33), rb = TopAt(49);   // Fuß des Geweihs steckt im Reif
                post = () =>
                {
                    Stamp(t, [".o..o..", ".ao.ao.", "..aoa..", "o..ba..", "ao.ba..", ".aaba..", "...ba..", "...oo.."], 29 + hx, lb - 6 + hy, AntlerKey);
                    Stamp(t, ["..o..o.", ".oa.oa.", "..aoa..", "..ab..o", "..ab.oa", "..abaa.", "..ab...", "..oo..."], 47 + hx, rb - 6 + hy, AntlerKey);
                    Hp(34, 34, Fx("red")); Hp(35, 34, Fx("red")); Hp(34, 35, Fx("gemR")); Hp(35, 33, Fx("white"));
                };
                break;
            }
            case "propeller":   // Propellermütze: Kappe mit rotem Mittelteil, kleiner Schirm, Propeller obenauf
                Dome(2.2, 23); Capsule(m, 21.5, 23.6, 31, 23, 1.5);
                for (var y = 12; y <= 21; y++) { Set(m, 34, y, 2); Set(m, 47, y, 2); }
                post = () =>
                {
                    var sm = Shift(m, hx, hy);
                    for (var p = 0; p < W * W; p++)
                    {
                        var x = p % W - hx;
                        if (sm[p] == 1 && x >= 35 && x <= 46 && MatOf(t[p]) == Acc && ToneOf(t[p]) != 4) t[p] = Fx(ToneOf(t[p]) <= 1 ? "gemR" : "red");
                    }
                    Stamp(t, ["rrrr.bbbb", "...ooo...", "....o....", "....o...."], 37 + hx, 10 + hy, PropKey);
                };
                break;
            case "santa":
                Dome(3.2, 22); Capsule(m, 47, 12, 56, 19, 3);
                post = () =>
                {
                    for (var y = 22; y <= 25; y++)
                        for (var x = 20; x < 62; x++)
                            if (InSkull(x, y, 3.6)) Hp(x, y, Fx(!InSkull(x - 1, y, 3.6) || !InSkull(x + 1, y, 3.6) || y == 25 ? "mug3" : y == 22 ? "white" : "mug1"));
                    for (var y = -3; y <= 3; y++)
                        for (var x = -3; x <= 3; x++)
                            if (x * x + y * y <= 8) Hp(58 + x, 22 + y, Fx(x * x + y * y > 4 ? "mug3" : x + y > 1 ? "mug2" : "white"));
                };
                break;
        }
        Paint(t, Shift(m, hx, hy), Acc, o);
        post?.Invoke();
    }

    // Hals: Schal, Krawatte, Fliege, Ausweis, Kette
    private static void DrawNeck(int[] t, string neck, int uy)
    {
        void Np(int x, int y, int c) => Px(t, x, y + uy, c);
        if (neck == "scarf")
        {
            var m = Mk(); Rect(m, 35, 39 + uy, 47, 42 + uy);
            foreach (var (x, y) in new[] { (35, 39), (47, 39), (35, 42), (47, 42) }) m[(y + uy) * W + x] = 0;
            Rect(m, 43, 43 + uy, 46, 50 + uy);
            for (var x = 36; x <= 46; x += 3) m[(41 + uy) * W + x] = 2;
            Paint(t, m, Acc, new PaintOptions { Sh = 1 }); Np(43, 51, Code(Acc, 4)); Np(45, 51, Code(Acc, 4));
        }
        else if (neck == "tie")
            Stamp(t, ["w.OOO.w", "wwOAOww", ".wOSOw.", "..OAO..", "..OAO..", ".OAAAO.", ".OASAO.", ".OAAAO.", ".OAAAO.", ".OAAAO.", "..OAO..", "...O..."], 38, 40 + uy, NeckKey);
        else if (neck == "bowtie")
            Stamp(t, ["OO.....OO", "OAOO.OOAO", "OAAASAAAO", "OASO.OSAO", "OO.....OO"], 37, 40 + uy, NeckKey);
        else if (neck == "badge")
        {
            for (var i = 0; i <= 8; i++) { Np(37 + Round(i * 0.5), 41 + i, Code(Acc, 1)); Np(45 - Round(i * 0.5), 41 + i, Code(Acc, 2)); }
            for (var y = 50; y <= 55; y++)
                for (var x = 39; x <= 43; x++)
                    Np(x, y, x == 39 || x == 43 || y == 50 || y == 55 ? Fx("frame") : y == 51 ? Code(Acc, 1) : Fx("white"));
            Np(41, 53, Fx("mug3"));
        }
        else if (neck == "necklace")
        {
            foreach (var (x, y) in new[] { (38, 42), (39, 43), (40, 44), (41, 44), (42, 44), (43, 43), (44, 42) }) Np(x, y, Fx("gold"));
            Np(41, 45, Fx("gemB"));
        }
        else if (neck == "diamonds")   // Steinchen abwechselnd weiß und eisblau, darunter ein geschliffener Diamant
        {
            var chain = new[] { (37, 41), (38, 42), (39, 43), (40, 44), (41, 44), (42, 44), (43, 43), (44, 42), (45, 41) };
            for (var i = 0; i < chain.Length; i++) Np(chain[i].Item1, chain[i].Item2, Fx(i % 2 == 1 ? "gl2" : "white"));
            Stamp(t, [".ooo.", "oabco", ".obo.", "..o.."], 39, 45 + uy, DiamondKey);
        }
        else if (neck == "lei")   // Blumenkette: Blüten abwechselnd pink und gelb mit Blättchen
        {
            var flowers = new[] { (36, 41), (37, 44), (40, 46), (43, 46), (46, 44), (47, 41) };
            for (var i = 0; i < flowers.Length; i++)
            {
                var (x, y) = flowers[i];
                var pe = Fx(i % 2 == 1 ? "lei2" : "lei1");
                Np(x, y - 1, pe); Np(x - 1, y, pe); Np(x + 1, y, pe); Np(x, y + 1, pe); Np(x, y, Fx(i % 2 == 1 ? "lei1" : "lei2"));
                if (i < 5) Np(x + (i < 2 ? 1 : 2), y + (i < 2 ? 2 : 1), Fx("lettuce"));
            }
        }
        else if (neck == "cape")   // Schließe des Umhangs, der Umhang selbst hängt hinter dem Körper
        {
            foreach (var x in new[] { 36, 37, 46, 47 }) { Np(x, 40, Code(Acc, 1)); Np(x, 41, Code(Acc, 2)); }
            Np(35, 41, Code(Acc, 4)); Np(48, 41, Code(Acc, 4));
            Stamp(t, [".oo.", "oabo", "obbo", ".oo."], 40, 40 + uy, MedalKey);
        }
        else if (neck == "bandana")   // Halstuch: Dreieck in Akzentfarbe mit Pünktchen
        {
            var m = Mk(); Tri(m, 34.5, 40.5 + uy, 48.5, 40.5 + uy, 42, 49 + uy);
            Paint(t, m, Acc, new PaintOptions { Sh = 1, Hl = 1 });
            for (var y = 42; y <= 47; y++)
                for (var x = 36; x <= 47; x++)
                    if ((x + y * 2) % 4 == 0 && y % 2 == 0)
                    {
                        var c = t[(y + uy) * W + x];
                        if (MatOf(c) == Acc && ToneOf(c) != 4) Np(x, y, Fx("cord"));
                    }
        }
        else if (neck == "medal")   // Medaille am Band: „Buddy des Monats“
        {
            for (var i = 0; i <= 7; i++) { Np(37 + Round(i * 0.5), 41 + i, Code(Acc, 1)); Np(38 + Round(i * 0.5), 41 + i, Code(Acc, 3)); Np(46 - Round(i * 0.5), 41 + i, Code(Acc, 2)); }
            Stamp(t, [".ooo.", "ohggo", "oghso", "oggso", ".ooo."], 39, 48 + uy, MedalKey);
        }
        else if (neck == "pearls")   // zwei Reihen Perlen
        {
            var a = new[] { (37, 41), (38, 42), (39, 43), (40, 44), (41, 44), (42, 44), (43, 43), (44, 42), (45, 41) };
            for (var i = 0; i < a.Length; i++) Np(a[i].Item1, a[i].Item2, Fx(i % 2 == 1 ? "mug2" : "white"));
            var b = new[] { (36, 42), (37, 44), (38, 45), (40, 46), (42, 46), (44, 45), (45, 44), (46, 42) };
            for (var i = 0; i < b.Length; i++) Np(b[i].Item1, b[i].Item2, Fx(i % 2 == 1 ? "white" : "mug2"));
        }
        else if (neck == "bell")   // Halsband in Akzentfarbe mit Glöckchen
        {
            for (var x = 35; x <= 48; x++) { var end = x is 35 or 48; Np(x, 40, Code(Acc, end ? 4 : 1)); Np(x, 41, Code(Acc, end ? 4 : 3)); }
            Stamp(t, [".oo.", "ohgo", "ohgo", "ogso", "oooo", ".so."], 40, 42 + uy, MedalKey);
        }
        else if (neck == "whistle")   // Trillerpfeife am Band
        {
            for (var i = 0; i <= 7; i++) { Np(37 + Round(i * 0.4), 41 + i, Code(Acc, 1)); Np(45 - Round(i * 0.4), 41 + i, Code(Acc, 2)); }
            Stamp(t, ["ooooo..", "oaaaaoo", "oabbbao", "oooooo."], 38, 49 + uy, WhistleKey);
        }
        else if (neck == "camera")   // Kamera am Riemen
        {
            for (var i = 0; i <= 6; i++) { Np(36 + Round(i * 0.2), 41 + i, Code(Acc, 1)); Np(46 - Round(i * 0.2), 41 + i, Code(Acc, 2)); }
            Stamp(t, [".ooo.....", "ooooooooo", "oasoooaso", "oaoghoaao", "oaoggoaao", "oaaoooaao", "ooooooooo"], 37, 47 + uy, CameraKey);
        }
    }
}
