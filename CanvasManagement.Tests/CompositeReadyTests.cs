using SkiaSharp;

namespace CanvasManagement.Tests;

public class CompositeReadyTests
{
    [Fact]
    public void CompositeReady_gets_the_frame_before_the_brightness()
    {
        using var manager = new CanvasManager(32, 16);
        manager.GetCanvas(0, "Main").Clear(new SKColor(200, 100, 50));
        manager.Brightness = 0.5f;
        SKColor seen = default;
        manager.CompositeReady += (_, bmp) => seen = bmp.GetPixel(4, 4);

        manager.ComposeFrame();

        Assert.Equal(new SKColor(200, 100, 50), seen);
        Assert.Equal(new SKColor(100, 50, 25), manager.CompositeBitmap.GetPixel(4, 4));
    }

    [Fact]
    public void CompositeReady_still_sees_the_picture_while_the_wall_is_off()
    {
        using var manager = new CanvasManager(32, 16);
        manager.GetCanvas(0, "Main").Clear(new SKColor(10, 20, 30));
        manager.Brightness = 0f;
        SKColor seen = default;
        manager.CompositeReady += (_, bmp) => seen = bmp.GetPixel(1, 1);

        manager.ComposeFrame();

        Assert.Equal(new SKColor(10, 20, 30), seen);
        Assert.Equal(SKColors.Black, manager.CompositeBitmap.GetPixel(1, 1));
    }

    [Fact]
    public void Composite_turns_black_when_no_canvas_is_left()
    {
        using var manager = new CanvasManager(32, 16);
        var main = manager.GetCanvas(0, "Main");
        main.Clear(new SKColor(10, 200, 30));
        manager.ComposeFrame();
        Assert.Equal(new SKColor(10, 200, 30), manager.CompositeBitmap.GetPixel(2, 2));

        manager.RemoveCanvas(main);
        manager.ComposeFrame();

        Assert.Equal(SKColors.Black, manager.CompositeBitmap.GetPixel(2, 2));
    }
}
