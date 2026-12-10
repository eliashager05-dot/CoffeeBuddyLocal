using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CoffeeBuddy.Avatar.Rig;

/// <summary>
/// Pose eines Frames (POSE0 in rig.js). Arme: [Schulter, Ellbogen, Unterarm-Verkürzung]; Beine: [Hüfte, Knie, Schuhstellung, Länge (Standard 1)].
/// Die Werte kommen fertig berechnet aus RigAnims.json; ein neues Feld in rig.js braucht hier das gleichnamige Feld.
/// </summary>
#pragma warning disable CS0649   // die Felder füllt der JSON-Leser
internal sealed class Pose
{
    public double[] Far = [];
    public double[] Near = [];
    public double[] LegF = [0, 0];
    public double[] LegN = [0, 0];
    public int Bob;
    public int Jump;
    /// <summary>Ganze Figur waagerecht versetzen (Tanzen).</summary>
    public int Dx;
    /// <summary>Oberkörper ab der Hüfte neigen: so viele Pixel nach vorn, wie der Kopf wandert (negativ = zurück).</summary>
    public int Lean;
    /// <summary>Ganze Figur in Achteldrehungen im Uhrzeigersinn drehen (Salto).</summary>
    public int Rot;
    /// <summary>Ganze Figur waagerecht spiegeln (Wirbelsturm: halbe Drehung).</summary>
    public bool Flip;
    /// <summary>Phase des Wirbelsturms um die Figur (0 = keiner) und Dicke seiner Bänder (von 24).</summary>
    public int Tornado, Swirl;
    public int[] Head = [0, 0];
    public string Eyes = "open";
    public string Mouth = "flat";
    public string Brows = "n";
    public double ItemT;
    public int Puff;
    public bool LowArm;
    /// <summary>Richtung eines Werkzeugs (Lichtschwert, Angel); null = Standardrichtung des Gegenstands.</summary>
    public double[]? Tool;
    /// <summary>Bewegungsspur des Lichtschwerts: vorherige Richtung.</summary>
    public double[]? Trail;
    /// <summary>Angel: 0 Pose hängt, 1 fliegt, 2 im Wasser, 3 Biss, 4 Fisch fliegt, 5 Fisch hängt, 6 Fisch in der nahen Hand.</summary>
    public int Cast;
    /// <summary>Lichtschwert mit beiden Händen: die nahe Hand liegt über dem Griff.</summary>
    public bool TwoHand;
    /// <summary>Angel: Richtung des gebogenen Rutenendes (Biss); null = gerade.</summary>
    public double[]? Bend;
    /// <summary>Funkeln an Klinge bzw. Fisch (0 = keins).</summary>
    public int Sparkle;
    /// <summary>Fisch zappelt.</summary>
    public bool Wiggle;
    /// <summary>Lichtschwert summt (schmalerer Schein), Bogen glüht nach, Treffer-Funken.</summary>
    public bool Hum, Afterglow, Sparks;
    /// <summary>Angel: Größe der Wellenringe, ein Fisch springt im Teich, Zzz (1–2), Ausrufezeichen beim Biss.</summary>
    public int Ripple, Zzz;
    public bool Leap, Alert;
    /// <summary>Mogg-Battle: die Jawline blitzt (1 = Funkeln am Kinn, 2 = zusätzlich am Kieferwinkel).</summary>
    public int Gleam;
}
#pragma warning restore CS0649

/// <summary>Formen eines Gesichtsteils (FACE in rig.js): Pixelraster, das an jeder Stelle aus At über das Referenz-Gesicht gelegt wird.</summary>
internal sealed record FacePart(int[][] At, Dictionary<string, string[]> Shapes);

/// <summary>
/// Animationen und Gesichtsformen des Rigs. Gepflegt werden sie nur in tools/sprite-lab/rig.js (ANIMS, ITEM_ANIMS, FACE);
/// `node export-anims.js` rechnet sie nach RigAnims.json aus, das hier als eingebettete Ressource gelesen wird.
/// </summary>
internal static class RigAnims
{
    public sealed record Anim(string Id, string Label, int Fps, int N);

    private sealed record Data(Dictionary<string, int> Fps, Anim[] Anims, Dictionary<string, FacePart> Face, JsonObject Base, JsonObject[] Poses, Dictionary<string, Dictionary<string, int[]>> Items);

    /// <summary>Gegenstand in RigAnims.json für alle, die das Rig nicht kennt (z. B. aus einer neueren Version).</summary>
    private const string UnknownItem = "*";

    /// <summary>Reihenfolge wie im Konfigurator.</summary>
    public static readonly Anim[] All;
    public static readonly IReadOnlyDictionary<string, Anim> ById;
    /// <summary>Formen für „eyes“, „brows“ und „mouth“.</summary>
    public static readonly IReadOnlyDictionary<string, FacePart> Face;
    private static readonly Pose[] Poses;
    private static readonly Dictionary<string, Dictionary<string, int[]>> Items;
    /// <summary>Tempo der Gegenstände mit eigener Animation (ITEM_ANIMS in rig.js).</summary>
    private static readonly Dictionary<string, int> ItemFps;

    static RigAnims()
    {
        // Unbekannte Felder sind ein Fehler: so fällt ein Pose-Feld auf, das in rig.js neu ist und hier noch fehlt
        var json = new JsonSerializerOptions { PropertyNameCaseInsensitive = true, IncludeFields = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
        using var stream = typeof(RigAnims).Assembly.GetManifestResourceStream("CoffeeBuddy.Avatar.Rig.RigAnims.json")
                           ?? throw new InvalidOperationException("Eingebettete Ressource RigAnims.json fehlt.");
        var d = JsonSerializer.Deserialize<Data>(stream, json) ?? throw new InvalidOperationException("RigAnims.json ist leer.");
        All = d.Anims;
        ById = All.ToDictionary(a => a.Id);
        Face = d.Face;
        Items = d.Items;
        ItemFps = d.Fps;
        // jede Pose nennt nur, was von der Grundpose abweicht
        Poses = d.Poses.Select(p =>
        {
            var o = (JsonObject)d.Base.DeepClone();
            foreach (var (k, v) in p) o[k] = v?.DeepClone();
            return o.Deserialize<Pose>(json)!;
        }).ToArray();
    }

    /// <summary>lerp in rig.js: fehlende Werte in b gelten als 1.</summary>
    public static double[] Lerp(double[] a, double[] b, double t) => a.Select((v, i) => v + ((i < b.Length ? b[i] : 1) - v) * t).ToArray();

    /// <summary>poseOf in rig.js; negative Frame-Indizes laufen rückwärts durch die Animation. Die Pose ist geteilt und darf nicht verändert werden.</summary>
    public static Pose PoseOf(string item, string anim, int i)
    {
        if (!ById.ContainsKey(anim)) throw new ArgumentException($"Unbekannte Animation „{anim}“.", nameof(anim));
        var frames = FramesOf(item, anim);
        return Poses[frames[((i % frames.Length) + frames.Length) % frames.Length]];
    }

    /// <summary>animInfo in rig.js: Länge und Tempo einer Animation mit einem Gegenstand – Werkzeuge bringen beides selbst mit.</summary>
    public static Anim InfoOf(string? item, string anim)
    {
        if (!ById.TryGetValue(anim, out var a)) throw new ArgumentException($"Unbekannte Animation „{anim}“.", nameof(anim));
        item ??= "none";
        return a with { N = FramesOf(item, anim).Length, Fps = ItemFps.GetValueOrDefault(item, a.Fps) };
    }

    private static int[] FramesOf(string item, string anim) => (Items.TryGetValue(item, out var byAnim) ? byAnim : Items[UnknownItem])[anim];
}
