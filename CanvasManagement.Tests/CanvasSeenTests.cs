using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Tests;

public class CanvasSeenTests
{
    private static readonly SKColor Red = new(255, 0, 0), Blue = new(0, 0, 255);

    [Fact]
    public void Opaque_canvases_cover_together_and_gaps_count()
    {
        using var manager = new CanvasManager(48, 16);
        var below = manager.GetCanvas(0, 0, 48, 16, 1, "below");
        var left = manager.GetCanvas(0, 0, 32, 16, 2, "left");
        var right = manager.GetCanvas(32, 0, 16, 8, 3, "right");
        below.Clear(Red);
        left.Clear(Blue);
        right.Clear(Blue);

        manager.ComposeFrame();
        Assert.True(below.IsSeen);   // the lower right corner is open
        Assert.Equal(Red, manager.CompositeBitmap.GetPixel(40, 12));

        var corner = manager.GetCanvas(32, 8, 16, 8, 4, "corner");
        corner.Clear(Blue);
        manager.ComposeFrame();
        Assert.False(below.IsSeen);
        Assert.True(left.IsSeen && right.IsSeen && corner.IsSeen);

        corner.Hide();
        manager.ComposeFrame();
        Assert.True(below.IsSeen);
        Assert.False(corner.IsSeen);
        Assert.Equal(Red, manager.CompositeBitmap.GetPixel(40, 12));
    }

    [Fact]
    public void Transparent_and_translucent_canvases_cover_nothing()
    {
        using var manager = new CanvasManager(32, 16);
        var below = manager.GetCanvas(0, 0, 32, 16, 1, "below");
        var above = manager.GetCanvas(0, 0, 32, 16, 2, "above");
        below.Clear(Red);
        above.MakeTransparent();

        above.TransparentBackground = true;
        manager.ComposeFrame();
        Assert.True(below.IsSeen);
        Assert.Equal(Red, manager.CompositeBitmap.GetPixel(5, 5));

        above.TransparentBackground = false;   // now layered opaque, whatever its pixels say
        manager.ComposeFrame();
        Assert.False(below.IsSeen);

        above.Opacity = 0.5f;
        manager.ComposeFrame();
        Assert.True(below.IsSeen);

        below.Opacity = 0;
        Assert.False(below.IsSeen);
    }

    [Fact]
    public void A_loop_rests_after_its_first_tick_and_goes_on()
    {
        int ticks = 0, rests = 0;
        var seen = false;
        using var loop = new ExtensionLoop(60, _ => { Interlocked.Increment(ref ticks); return Task.CompletedTask; })
        {
            Rests = () => !Volatile.Read(ref seen),
            OnRest = () => Interlocked.Increment(ref rests)
        };
        loop.Start();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref rests) == 1, 5000));
        Thread.Sleep(200);
        Assert.Equal(1, Volatile.Read(ref ticks));
        Assert.Equal(1, Volatile.Read(ref rests));
        Volatile.Write(ref seen, true);
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref ticks) > 5, 5000));
    }
}
