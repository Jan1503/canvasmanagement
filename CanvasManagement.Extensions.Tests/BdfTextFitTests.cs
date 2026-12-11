using CanvasManagement.BdfFontManager;
using CanvasManagement.Extension.HomeAssistant;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extensions.Tests;

public class BdfTextFitTests
{
    private static readonly string[] Sizes = ["4x6", "5x8", "6x13", "6x13B", "6x13O", "7x13", "7x14", "7x14B", "8x13", "8x13O", "10x20", "tom-thumb"];

    [Theory]
    [InlineData(14, 99, "7x14")]
    [InlineData(13, 99, "8x13")] // not the oblique one, not a random one
    [InlineData(14, 6, "6x13")]
    [InlineData(14, 3, "4x6")] // nothing is narrow enough: the narrowest
    [InlineData(3, 99, "4x6")]
    public void The_choice_does_not_depend_on_the_order(int height, int charWidth, string expected)
    {
        for (var seed = 0; seed < 20; seed++)
        {
            var names = Sizes.ToArray();
            new Random(seed).Shuffle(names);
            Assert.Equal(expected, BdfFontRegistry.BestFont(names, height, charWidth));
        }
    }

    [Theory]
    [InlineData("Collector temperature")] // a smaller font
    [InlineData("A label that is far too long for any font on this tile")] // an ellipsis
    public void Long_text_stays_inside(string text)
    {
        using var mgr = new CanvasManager(128, 64);
        var canvas = mgr.GetCanvas(0, "fit");
        using var bmp = CanvasText.Render(canvas, text, SKColors.White, 14, 122);
        Assert.NotNull(bmp);
        Assert.InRange(bmp.Width, 90, 122);
    }

    public static TheoryData<string, string, int, HaTileAlign, HaBdfMode> Tiles()
    {
        var data = new TheoryData<string, string, int, HaTileAlign, HaBdfMode>();
        foreach (var (state, unit) in new[] { ("0.6", "°C"), ("-1234.56", "W"), ("104857.25", "kWh"), ("partly cloudy and windy", "") })
        foreach (var size in new[] { 0, 40 })
        foreach (var align in Enum.GetValues<HaTileAlign>())
        foreach (var bdf in new[] { HaBdfMode.Both, HaBdfMode.None })
            data.Add(state, unit, size, align, bdf);
        return data;
    }

    [Theory]
    [MemberData(nameof(Tiles))]
    public void Label_and_value_of_a_sensor_tile_are_never_cut_off(string state, string unit, int size, HaTileAlign align, HaBdfMode bdf)
    {
        using var mgr = new CanvasManager(128, 64);
        var tile = new HomeAssistantSensorExtension(mgr.GetCanvas(0, "tile"))
        {
            EntityId = "sensor.tile", Label = "Außenlufttemperatur", Align = align, ValueSize = size, BdfFont = bdf,
            ValueColor = new SKColor(255, 0, 0), LabelColor = new SKColor(0, 255, 0), ShowIcon = false
        };
        HomeAssistantBridge.Connected = true;
        HomeAssistantBridge.Set("sensor.tile", state, unit, "Tile", null, null, null);
        try
        {
            using var surface = SKSurface.Create(new SKImageInfo(128, 64));
            tile.Draw(surface.Canvas);
            using var image = surface.Snapshot();
            using var pixels = SKBitmap.FromImage(image);
            foreach (var part in new Func<SKColor, bool>[] { c => c.Red > 0, c => c.Green > 0 })
            {
                var lit = Enumerable.Range(0, 128).Where(x => Enumerable.Range(0, 64).Any(y => part(pixels.GetPixel(x, y)))).ToList();
                Assert.True(lit.Count > 10);
                Assert.InRange(lit.Min(), 2, 127);
                Assert.InRange(lit.Max(), 0, 125);
            }
        }
        finally
        {
            HomeAssistantBridge.Connected = false;
            HomeAssistantBridge.Clear();
        }
    }
}
