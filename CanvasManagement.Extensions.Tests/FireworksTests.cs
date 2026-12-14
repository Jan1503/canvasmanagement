using System.Numerics;
using System.Runtime.InteropServices;
using CanvasManagement.Extension.Fireplace;
using CanvasManagement.Extension.Fireworks;
using CanvasManagement.Interfaces;
using SkiaSharp;
using Pile = CanvasManagement.Extension.Fireplace.Pile;

namespace CanvasManagement.Extensions.Tests;

/// <summary>Fireworks: the countdown, figures and writing, every size; and the wood that burns down.</summary>
public class FireworksTests
{
    private const string Name = "test";
    private static readonly DateTime Evening = new(2026, 12, 31, 23, 50, 0);

    [Theory]
    [InlineData("", "2027-01-01 00:00")]
    [InlineData("20:00", "2027-01-01 20:00")]
    [InlineData("23:55", "2026-12-31 23:55")]
    [InlineData("2027-06-30 20:00", "2027-06-30 20:00")]
    [InlineData("30.6.2027 20:00", "2027-06-30 20:00")]
    [InlineData("2026-06-30 20:00", null)]
    [InlineData("soon", null)]
    public void The_countdown_knows_its_end(string text, string? expected) =>
        Assert.Equal(expected == null ? null : DateTime.Parse(expected), Countdown.Next(text, Evening));

    [Theory]
    [InlineData(59.2, "1:00")]
    [InlineData(0.1, "0:01")]
    [InlineData(600, "10:00")]
    [InlineData(3725, "1:02:05")]
    public void The_time_left_is_readable(double seconds, string expected) => Assert.Equal(expected, Countdown.Text(TimeSpan.FromSeconds(seconds)));

    [Fact]
    public void In_December_the_next_year_counts()
    {
        Assert.Equal(2027, Countdown.Year(Evening));
        Assert.Equal(2027, Countdown.Year(Evening.AddDays(1)));
    }

    [Fact]
    public void Every_figure_fits_its_square()
    {
        foreach (var figure in Shapes.Figures)
        {
            var lights = Shapes.Lights(figure, 1);
            Assert.True(lights.Count > 20, figure.Name);
            Assert.All(lights, p => Assert.True(MathF.Abs(p.X) < 13 && MathF.Abs(p.Y) < 11.5f, $"{figure.Name} {p}"));
        }
    }

    [Theory]
    [InlineData("2027", 384, 192)]
    [InlineData("HAPPY NEW YEAR", 64, 64)]
    [InlineData("Alles Gute zum Geburtstag, Jörg! ♥ 漢", 256, 64)]
    public void Writing_stays_in_its_box(string text, int w, int h)
    {
        var lights = Shapes.Write(Shapes.Clean(text), w / 2f, h / 2f, w, h, Vector3.One, out var size);
        Assert.True(size > 5, $"{size}");
        Assert.All(lights, p => Assert.True(p.X >= -1 && p.X <= w + 1 && p.Y >= -size * 0.2f && p.Y <= h + size * 0.2f, $"{p}"));
    }

    private static float Light(Func<IntPtr> pixels, int w, int h)
    {
        var px = new byte[w * h * 4];
        Marshal.Copy(pixels(), px, 0, px.Length);
        float sum = 0;
        for (var i = 0; i < px.Length; i += 4) sum += px[i] + px[i + 1] + px[i + 2];
        return sum / (w * h);
    }

    private static float Brightest(int w, int h, float seconds, Action<FireworksExtension> set)
    {
        using var mgr = new CanvasManager(w, h);
        var canvas = mgr.GetCanvas(0, Name);
        using var ext = new FireworksExtension(canvas) { Intensity = 100 };
        set(ext);
        ext.Start();
        float most = 0;
        for (var i = 0; i < seconds * 10; i++)
        {
            Thread.Sleep(100);
            most = MathF.Max(most, Light(canvas.GetPixels, w, h));
        }
        ext.Stop();
        return most;
    }

    [Theory]
    [InlineData(32, 16, FireworkGround.None)]
    [InlineData(64, 64, FireworkGround.Lake)]
    [InlineData(64, 192, FireworkGround.City)]
    [InlineData(512, 64, FireworkGround.Lake)]
    public void It_lights_up_every_canvas(int w, int h, FireworkGround ground) =>
        Assert.True(Brightest(w, h, 4, e => { e.Ground = ground; e.Text = "Hello"; }) > 12);

    [Fact]
    public void The_countdown_ends_in_a_finale()
    {
        var end = DateTime.Now.AddSeconds(3);
        // As if it were New Year's Eve.
        DateTime Clock() => new DateTime(2027, 1, 1) + (DateTime.Now - end);
        using var mgr = new CanvasManager(192, 96);
        var canvas = mgr.GetCanvas(0, Name);
        using var ext = new FireworksExtension(canvas) { Now = Clock };
        ext.Start();
        Thread.Sleep(300);
        ext.Write(); // nothing may stand behind the numbers
        Thread.Sleep(1200);
        Assert.True(ext.Running!.Waiting); // an empty sky for the last numbers
        Assert.True(Light(canvas.GetPixels, 192, 96) > 1);
        Thread.Sleep(2500);
        Assert.False(ext.Running.Waiting);
        Assert.True(ext.Running.IsWriting);
        ext.Stop();
    }

    [Fact]
    public void Nothing_is_celebrated_that_passed_long_ago()
    {
        var late = false;
        using var mgr = new CanvasManager(64, 32);
        using var ext = new FireworksExtension(mgr.GetCanvas(0, Name)) { ShowYear = FireworkYear.Never, Figures = 0 };
        ext.Now = () => late ? Evening.AddHours(3) : Evening;
        ext.Start();
        Thread.Sleep(300);
        late = true;
        Thread.Sleep(600);
        Assert.False(ext.Running!.IsWriting);
        ext.Stop();
    }

    [Fact]
    public void Buttons_work_at_any_time()
    {
        using var mgr = new CanvasManager(128, 64);
        using var ext = new FireworksExtension(mgr.GetCanvas(0, Name));
        void All()
        {
            ext.Launch();
            ext.Figure();
            ext.Write();
            ext.Finale();
            ext.CountdownNow();
        }
        All();
        ext.Start();
        Thread.Sleep(300);
        All();
        Thread.Sleep(300);
        ext.Stop();
        All();
    }

    [Fact]
    public void A_transparent_sky_lets_the_canvas_below_through()
    {
        using var sky = new LightField(32, 32);
        sky.Fade(0.03f);
        sky.Dot(16, 16, Vector3.One * 5);
        var picture = sky.Develop(SKColors.Transparent);
        Assert.InRange(picture.GetPixel(0, 0).Alpha, 0, 3);
        Assert.True(picture.GetPixel(16, 16).Alpha > 200 || picture.GetPixel(15, 15).Alpha > 200);
    }

    [Fact]
    public void Sound_only_when_wanted()
    {
        using var mgr = new CanvasManager(64, 32);
        using var ext = new FireworksExtension(mgr.GetCanvas(0, Name)) { Intensity = 100 };
        ICanvasAudioSource sound = ext;
        ext.Start();
        Assert.False(sound.IsAudible);
        ext.Sound = true;
        Assert.True(sound.IsAudible);
        ext.Finale();
        var block = new float[4800];
        float peak = 0;
        for (var i = 0; i < 60; i++)
        {
            Thread.Sleep(50);
            Array.Clear(block);
            sound.Mix(block, 48000);
            peak = MathF.Max(peak, block.Max(MathF.Abs));
        }
        Assert.InRange(peak, 0.02f, 1);
        ext.Stop();
    }

    [Fact]
    public void Wood_burns_down_and_is_put_on_again()
    {
        var fire = new BurnCycle { Minutes = 10 };
        var seen = new List<Pile> { fire.Pile };
        float least = 1, jump = 0, before = fire.Flames;
        for (var t = 0f; t < 600 + BurnCycle.BuildTime + 5; t += 0.1f)
        {
            fire.Update(0.1f);
            if (fire.Pile != seen[^1]) seen.Add(fire.Pile);
            least = MathF.Min(least, fire.Flames);
            jump = MathF.Max(jump, MathF.Abs(fire.Flames - before));
            before = fire.Flames;
        }
        Assert.Equal([Pile.Full, Pile.Slumped, Pile.Broken, Pile.Remains, Pile.First, Pile.Fresh, Pile.Full], seen);
        Assert.InRange(least, 0.01f, 0.1f);
        Assert.True(fire.Flames > 0.95f);
        Assert.True(jump < 0.03f, $"{jump}");
    }

    [Fact]
    public void Without_a_burn_time_it_burns_for_ever()
    {
        var fire = new BurnCycle { Minutes = 0 };
        for (var i = 0; i < 100000; i++) fire.Update(0.05f);
        Assert.Equal(Pile.Full, fire.Pile);
        Assert.Equal(1, fire.Flames);
        // Switched off when it is nearly out: new wood first.
        fire.Minutes = 1;
        for (var i = 0; i < 1100; i++) fire.Update(0.05f);
        Assert.Equal(Pile.Remains, fire.Pile);
        fire.Minutes = 0;
        for (var i = 0; i < 1400; i++) fire.Update(0.05f);
        Assert.Equal(Pile.Full, fire.Pile);
        Assert.Equal(1, fire.Flames);
    }

    [Fact]
    public void The_fire_is_darker_when_it_has_burnt_down()
    {
        using var mgr = new CanvasManager(96, 64);
        var canvas = mgr.GetCanvas(0, Name);
        using var ext = new FireplaceExtension(canvas) { Scene = FireScene.CloseUp, BurnTime = 1, Haste = 12 };
        ext.Start();
        Assert.True(SpinWait.SpinUntil(() => canvas.Stats.Snapshot().Frames > 0, 30000));
        Thread.Sleep(900);
        var full = Light(canvas.GetPixels, 96, 64);
        var least = full;
        for (var i = 0; i < 45; i++)
        {
            Thread.Sleep(100);
            least = MathF.Min(least, Light(canvas.GetPixels, 96, 64));
        }
        Assert.True(least < full * 0.6f, $"{full} / {least}");
        ext.AddWood();
        ext.Stop();
    }
}
