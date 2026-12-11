using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tests;

public class HostTextsTests
{
    private static ServerDetails Hosted(string? version, string? name) => new(new ServerInfo(version, name), TooOld: false, Hosted: true);
    private static readonly ServerDetails OldHost = new(null, TooOld: true, Hosted: true);

    [Fact]
    public void Describe_TeamHost_NamesHostAndVersion()
    {
        Assert.Equal("Gastgeber: Elias · 1.0.22", HostTexts.Describe(Hosted("1.0.22", "Elias"), "1.0.22"));
        Assert.Equal("Gastgeber: Elias · 1.0.22 – älter als deine (1.0.23)", HostTexts.Describe(Hosted("1.0.22", "Elias"), "1.0.23"));
        Assert.Equal("Gastgeber: Elias · 1.0.23", HostTexts.Describe(Hosted("1.0.23", "Elias"), "1.0.22"));   // neuer ist kein Problem
        Assert.Equal("Gastgeber: ein anderer PC", HostTexts.Describe(Hosted(null, null), null));
        Assert.Equal("Gastgeber: dieser PC · 1.0.22", HostTexts.Describe(Hosted("1.0.22", "Elias") with { SelfHosting = true }, "1.0.22"));
        Assert.Equal("Gastgeber: ein anderer PC · Version vor 1.0.22 – bitte updaten", HostTexts.Describe(OldHost, "1.0.22"));
        Assert.Equal("", HostTexts.Describe(null, "1.0.22"));
    }

    [Fact]
    public void Describe_OwnServer_ShowsVersion()
    {
        var server = new ServerDetails(new ServerInfo("1.0.22", null), false, Hosted: false);
        Assert.Equal("Server-Version 1.0.22", HostTexts.Describe(server, "1.0.22"));
        Assert.Equal("Server-Version 1.0.22 – älter als deine (1.0.24)", HostTexts.Describe(server, "1.0.24"));
        Assert.Equal("", HostTexts.Describe(server with { Info = new ServerInfo(null, null) }, "1.0.22"));   // Entwicklungsstand
        Assert.Equal("Server-Version vor 1.0.22", HostTexts.Describe(new ServerDetails(null, true, false), "1.0.22"));
    }

    [Fact]
    public void Older_ComparesWithMine()
    {
        Assert.True(HostTexts.Older(Hosted("1.0.21", "Elias"), "1.0.22"));
        Assert.False(HostTexts.Older(Hosted("1.0.22", "Elias"), "1.0.22"));
        Assert.True(HostTexts.Older(OldHost, "1.0.22"));
        Assert.False(HostTexts.Older(OldHost, null));     // eigene Version unbekannt (Entwicklungsstand)
        Assert.False(HostTexts.Older(null, "1.0.22"));
    }

    [Fact]
    public void Missing_SaysWhoHasToUpdateToWhat()
    {
        Assert.Equal(
            "Elias ist gerade Gastgeber und hat noch Coffee Buddy 1.0.22 – ohne Poker. Bitte Elias auf 1.0.23 updaten und Coffee Buddy neu starten, dann geht’s.",
            HostTexts.Missing(Hosted("1.0.22", "Elias"), "1.0.23", "kann noch kein Poker", "Poker"));
        Assert.Equal(
            "Der Gastgeber (ein anderer PC im Team) hat noch eine ältere Coffee-Buddy-Version vor 1.0.22 ohne Kaffeebar. Bitte den Gastgeber auf 1.0.23 updaten und neu starten, dann geht’s."
            + HostTexts.LanHostTip,
            HostTexts.Missing(OldHost, "1.0.23", "hat noch keine Kaffeebar", "Kaffeebar", lan: true));
        Assert.Equal(
            "Dieser Server (Version 1.0.20) hat noch keine Kaffeebar. Bitte den Server auf 1.0.23 updaten.",
            HostTexts.Missing(new ServerDetails(new ServerInfo("1.0.20", null), false, false), "1.0.23", "hat noch keine Kaffeebar", "Kaffeebar"));
        Assert.Equal(
            "Dieser Server kann noch kein Poker. Bitte den Server auf die neueste Version updaten.",
            HostTexts.Missing(null, null, "kann noch kein Poker", "Poker"));
    }
}
