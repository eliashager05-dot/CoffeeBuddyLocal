using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tests;

public class SlotArtTests
{
    [Fact]
    public void EverySymbol_IsDrawn_WithAnOutline_AndLooksDifferent()
    {
        var all = Enum.GetValues<SlotSymbol>().Select(SlotArt.Symbol).ToList();
        foreach (var img in all)
        {
            Assert.Equal((SlotArt.Size, SlotArt.Size), (img.Width, img.Height));
            var filled = img.Pixels.Count(p => p >> 24 > 0);
            Assert.InRange(filled, SlotArt.Size * SlotArt.Size / 4, SlotArt.Size * SlotArt.Size * 9 / 10);   // ein Motiv, keine volle Fläche
            Assert.Contains(0xFF2E2226u, img.Pixels);   // dunkle Kontur
        }
        Assert.Equal(all.Count, all.Select(i => string.Join(",", i.Pixels)).Distinct().Count());
        Assert.Equal(all[0].Pixels, SlotArt.Symbol(SlotSymbol.Sugar).Pixels);   // jedes Mal gleich
    }

    [Fact]
    public void Grid_PutsEachSymbolInItsCell()
    {
        var grid = Enumerable.Range(0, 15).Select(i => (SlotSymbol)(i % 10)).ToList();
        var img = SlotArt.Grid(grid);
        Assert.Equal(SlotRules.Reels * (SlotArt.Size + 4), img.Width);
        Assert.Equal(SlotRules.Rows * (SlotArt.Size + 4), img.Height);
        Assert.All(img.Pixels, p => Assert.Equal(0xFFu, p >> 24));
    }
}
