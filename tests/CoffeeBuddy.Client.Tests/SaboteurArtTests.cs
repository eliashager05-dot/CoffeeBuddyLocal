using CoffeeBuddy.Client.Games;
using CoffeeBuddy.Shared;

namespace CoffeeBuddy.Client.Tests;

public class SaboteurArtTests
{
    [Fact]
    public void Map_CoversEverything_AndIsTheSameEveryTime()
    {
        var map = SaboteurArt.Map();
        Assert.Equal(SaboteurMap.Width * SaboteurArt.P, map.Width);
        Assert.Equal(SaboteurMap.Height * SaboteurArt.P, map.Height);
        Assert.All(map.Pixels, p => Assert.Equal(0xFFu, p >> 24));   // keine Löcher
        Assert.Equal(map.Pixels, SaboteurArt.Map().Pixels);           // kein Flackern zwischen Fenstern
        Assert.Equal(map.Pixels.Length * 4, map.ToBgra().Length);
    }

    [Fact]
    public void Walls_StandAboveTheRooms_FloorsDifferPerRoom()
    {
        var map = SaboteurArt.Map();
        uint At(double x, double y) => map.Get((int)(x * SaboteurArt.P), (int)(y * SaboteurArt.P));
        var theke = SaboteurMap.Rooms.First(r => r.Name == "Theke");
        var pause = SaboteurMap.Rooms.First(r => r.Name == "Pausenraum");
        // Wandvorderseite direkt über dem Pausenraum ist nicht Boden des Pausenraums
        Assert.NotEqual(At(pause.X + 3.5, pause.Y + 2.5), At(pause.X + 3.5, pause.Y - 0.5));
        // Schachbrett an der Theke: benachbarte Fliesen unterscheiden sich
        Assert.NotEqual(At(theke.X + 4.25, theke.Y + 3.25), At(theke.X + 4.75, theke.Y + 3.25));
    }

    [Fact]
    public void Sprites_AreDrawn_ForEveryStationAndProp()
    {
        foreach (var s in SaboteurMap.Stations)
        {
            var img = SaboteurArt.Station(s.Id);
            Assert.Equal((SaboteurArt.P, SaboteurArt.SpriteHeight), (img.Width, img.Height));
            Assert.InRange(img.TopRow(), 0, SaboteurArt.SpriteHeight - 10);
        }
        foreach (var kind in Enum.GetValues<SaboteurPropKind>())
            Assert.Contains(SaboteurArt.Prop(kind).Pixels, p => p >> 24 == 0xFF);
        Assert.Equal(SaboteurMap.Width * 4, SaboteurArt.Minimap(4).Width);
    }

    [Fact]
    public void PixelImage_BlendsAndClips()
    {
        var img = new PixelImage(4, 4);
        img.Fill(0, 0, 4, 4, 0xFF000000);
        img.Set(1, 1, 0x80FFFFFF);
        img.Set(-1, 9, 0xFFFFFFFF);   // außerhalb: nichts
        Assert.Equal(0xFF808080u, img.Get(1, 1));
        Assert.Equal(1, new Func<int>(() => { var t = new PixelImage(2, 3); t.Set(0, 1, 0xFF112233); return t.TopRow(); })());
    }
}
