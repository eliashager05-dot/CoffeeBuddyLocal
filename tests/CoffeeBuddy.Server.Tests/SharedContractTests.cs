using System.Text.Json;
using System.Text.RegularExpressions;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Server.Tests;

public class SharedContractTests
{
    // DEFAULT aus tools/sprite-lab/rig.js, wie „Rezept kopieren“ es liefert (JSON.stringify)
    private const string DefaultRecipeJson =
        """{"name":"Ben","hair":"messy","beard":"none","glasses":"none","hat":"none","neck":"none","extra":"none","top":"sweater","pants":"long","legs":"none","item":"coffee","drink":"water","colors":{"skin":"#fccc8c","hair":"#663d31","top":"#3c74a4","pants":"#62a6ba","shoes":"#335a86","accent":"#e9b949"}}""";

    [Fact]
    public void Recipe_RoundTripsConfiguratorJson()
    {
        var recipe = JsonSerializer.Deserialize<AvatarRecipe>(DefaultRecipeJson, CoffeeBuddyJson.Options)!;

        Assert.Equal(new AvatarRecipe(), recipe);
        Assert.Equal(DefaultRecipeJson, JsonSerializer.Serialize(recipe, CoffeeBuddyJson.Options));
    }

    [Fact]
    public void Recipe_RoundTripsNonDefaultValues()
    {
        const string json =
            """{"name":"Alice","hair":"afro","beard":"full","glasses":"sun","hat":"crown","neck":"tie","extra":"blush","top":"hoodie","pants":"shorts","legs":"thighhighs","item":"lunch","drink":"beer","colors":{"skin":"#5e3a2a","hair":"#8a5ac8","top":"#2f4a78","pants":"#b8b2ac","shoes":"#e2a83a","accent":"#e8823c"}}""";
        var recipe = JsonSerializer.Deserialize<AvatarRecipe>(json, CoffeeBuddyJson.Options)!;
        Assert.Equal(json, JsonSerializer.Serialize(recipe, CoffeeBuddyJson.Options));
        Assert.Equal(recipe, recipe.Sanitize());
    }

    [Fact]
    public void Sanitize_ReplacesUnknownIdsAndInvalidColors()
    {
        var bad = new AvatarRecipe
        {
            Name = "",
            Hair = "dreadlocks",
            Hat = "cowboy",
            Item = "kebab",
            Drink = "lunch",
            Colors = new AvatarColors { Skin = "red", Hair = "#ABCDEF", Accent = "#12345" },
        };

        var s = bad.Sanitize();

        Assert.Equal("Ben", s.Name);
        Assert.Equal("messy", s.Hair);
        Assert.Equal("cowboy", s.Hat);
        Assert.Equal("coffee", s.Item);
        Assert.Equal("water", s.Drink);
        Assert.Equal("#fccc8c", s.Colors.Skin);
        Assert.Equal("#abcdef", s.Colors.Hair);
        Assert.Equal("#e9b949", s.Colors.Accent);
    }

    [Fact]
    public void Enums_SerializeAsCamelCaseStrings()
    {
        var json = JsonSerializer.Serialize(new PresenceState(PresenceKind.DoNotDisturb, null), CoffeeBuddyJson.Options);
        Assert.Equal("""{"kind":"doNotDisturb","until":null}""", json);
    }

    public static TheoryData<string, string> CatalogObjects => new()
    {
        { "HAIRSTYLES", nameof(AvatarCatalog.Hairstyles) },
        { "BEARDS", nameof(AvatarCatalog.Beards) },
        { "GLASSES", nameof(AvatarCatalog.Glasses) },
        { "HATS", nameof(AvatarCatalog.Hats) },
        { "NECK", nameof(AvatarCatalog.Neck) },
        { "EXTRAS", nameof(AvatarCatalog.Extras) },
        { "TOPS", nameof(AvatarCatalog.Tops) },
        { "PANTS_STYLES", nameof(AvatarCatalog.PantsStyles) },
        { "LEGWEAR", nameof(AvatarCatalog.Legwear) },
        { "ITEMS", nameof(AvatarCatalog.Items) },
    };

    [Theory]
    [MemberData(nameof(CatalogObjects))]
    public void Catalog_MatchesRigJs(string jsName, string property)
    {
        var options = (IReadOnlyList<AvatarOption>)typeof(AvatarCatalog).GetProperty(property)!.GetValue(null)!;
        var block = RigObject(jsName);
        // Top-Level-Schlüssel: "id: { label: "…"" – Reihenfolge und Labels wie in rig.js
        var rig = Regex.Matches(block, @"(\w+):\s*\{\s*label:\s*""([^""]*)""")
            .Select(m => new AvatarOption(m.Groups[1].Value, m.Groups[2].Value)).ToList();

        Assert.NotEmpty(rig);
        Assert.Equal(rig, options);
    }

    [Fact]
    public void RequestTypes_MatchRigItems()
    {
        foreach (var t in RequestType.Defaults)
            Assert.Contains(AvatarCatalog.Items, o => o.Id == t.Id && o.Label == t.Label);
    }

    [Fact]
    public void Drinks_AreRigItems()
    {
        Assert.Contains(AvatarCatalog.Drinks, d => d.Id == RequestType.DrinkId);
        foreach (var d in AvatarCatalog.Drinks) Assert.Contains(d, AvatarCatalog.Items);
        // gleiche Liste und Reihenfolge wie DRINKS in rig.js
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "sprite-lab", "rig.js"));
        var list = Regex.Match(text, @"const DRINKS = \[([^\]]*)\]").Groups[1].Value;
        Assert.Equal(Regex.Matches(list, @"""(\w+)""").Select(m => m.Groups[1].Value), AvatarCatalog.Drinks.Select(d => d.Id));
    }

    [Theory]
    [InlineData("wine", "Wein", "will Wein!")]
    [InlineData("bubbletea", "Bubble Tea", "will Bubble Tea!")]
    public void DrinkType_UsesNewFavourites(string drink, string label, string verb)
    {
        var water = RequestType.Defaults.Single(t => t.Id == RequestType.DrinkId);
        var sender = new AvatarRecipe { Drink = drink };

        Assert.Equal(label, water.For(sender).Label);
        Assert.Equal(verb, water.For(sender).Verb);
        Assert.Equal(drink, RequestType.ItemOf(water.Id, sender));
    }

    [Theory]
    [InlineData("beer", "Bier", "will Bier!", "beer")]
    [InlineData("monster", "Monster Ultra White", "will Monster Ultra White!", "monster")]
    [InlineData("water", "Wasser", "will Wasser!", "water")]
    [InlineData("coffee", "Wasser", "will Wasser!", "water")]   // kein Getränk: bleibt Wasser
    public void DrinkType_UsesSendersFavourite(string drink, string label, string verb, string item)
    {
        var water = RequestType.Defaults.Single(t => t.Id == RequestType.DrinkId);
        var sender = new AvatarRecipe { Drink = drink };

        Assert.Equal(label, water.For(sender).Label);
        Assert.Equal(verb, water.For(sender).Verb);
        Assert.Equal(item, RequestType.ItemOf(water.Id, sender));
    }

    [Fact]
    public void OtherTypes_IgnoreFavouriteDrink()
    {
        var coffee = RequestType.Defaults.Single(t => t.Id == "coffee");
        var sender = new AvatarRecipe { Drink = "beer" };

        Assert.Equal(coffee, coffee.For(sender));
        Assert.Equal("coffee", RequestType.ItemOf("coffee", sender));
        Assert.Equal("water", RequestType.ItemOf("water", null));
    }

    private static string RigObject(string name)
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "tools", "sprite-lab", "rig.js"));
        var start = text.IndexOf($"const {name} = {{", StringComparison.Ordinal);
        Assert.True(start >= 0, $"{name} nicht in rig.js gefunden");
        int i = text.IndexOf('{', start), depth = 0;
        for (var j = i; j < text.Length; j++)
        {
            if (text[j] == '{') depth++;
            else if (text[j] == '}' && --depth == 0) return text[(i + 1)..j];
        }
        throw new InvalidOperationException($"{name} nicht abgeschlossen");
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "CoffeeBuddy.sln"))) return dir.FullName;
        throw new InvalidOperationException("CoffeeBuddy.sln nicht gefunden");
    }

    [Theory]
    [InlineData("1.0.21", "1.0.22", true)]
    [InlineData("1.0.9", "1.0.10", true)]       // Zahlen, nicht Text vergleichen
    [InlineData("1.0.22", "1.0.22", false)]
    [InlineData("1.1.0", "1.0.22", false)]
    [InlineData(null, "1.0.22", false)]         // unbekannt ist nicht „sicher älter“
    [InlineData("1.0.21", null, false)]
    [InlineData("1.0.21-beta", "1.0.22", true)]
    public void AppVersion_IsOlder(string? version, string? than, bool older) =>
        Assert.Equal(older, AppVersion.IsOlder(version, than));

    [Theory]
    [InlineData("1.0.22", "1.0.22")]
    [InlineData(" 1.0.22 ", "1.0.22")]
    [InlineData("1.0.0", null)]                 // Vorgabe ohne gesetzte Version
    [InlineData("", null)]
    [InlineData(null, null)]
    public void AppVersion_Normalize(string? raw, string? expected) =>
        Assert.Equal(expected, AppVersion.Normalize(raw));
}
