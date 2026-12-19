using System.Runtime.InteropServices;
using CanvasManagement.Extension.Aquarium;
using CanvasManagement.Extension.Fireplace;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extensions.Tests;

/// <summary>The reef and the wood fire: light by the clock, every size, sound only when wanted.</summary>
public class ChillSceneTests
{
    private static DateTime At(int hour, int month = 6) => new(2026, month, 15, hour, 0, 0);

    /// <summary>Runs an extension until it has drawn for a while; the mean colour of its last frame.</summary>
    private static (float R, float G, float B) Run(int w, int h, Func<ICanvas, FrameExtension> make)
    {
        using var mgr = new CanvasManager(w, h);
        var canvas = mgr.GetCanvas(0, "chill");
        using var ext = make(canvas);
        ext.Start();
        // The models are made with the first frame; then give the flames time to rise.
        Assert.True(SpinWait.SpinUntil(() => canvas.Stats.Snapshot().Frames > 0, 30000), "no frame");
        Thread.Sleep(1800);
        var px = new byte[w * h * 4];
        Marshal.Copy(canvas.GetPixels(), px, 0, px.Length);
        ext.Stop();
        float r = 0, g = 0, b = 0;
        for (var i = 0; i < px.Length; i += 4)
        {
            b += px[i];
            g += px[i + 1];
            r += px[i + 2];
        }
        return (r / (w * h), g / (w * h), b / (w * h));
    }

    private static float Loudness(ICanvasAudioSource source, float seconds)
    {
        var block = new float[720];
        double sum = 0;
        var n = (int)(seconds * 48000 / 360);
        for (var i = 0; i < n; i++)
        {
            Array.Clear(block);
            source.Mix(block, 48000);
            foreach (var s in block)
            {
                Assert.True(MathF.Abs(s) < 1.5f, $"sample {s}");
                sum += s * s;
            }
        }
        return (float)Math.Sqrt(sum / (n * 720.0));
    }

    [Fact]
    public void The_reef_is_bright_at_noon_and_dark_at_night()
    {
        var noon = Run(192, 96, c => new AquariumExtension(c) { Now = () => At(12) });
        var night = Run(192, 96, c => new AquariumExtension(c) { Now = () => At(23) });
        Assert.True(noon.G > 2 * night.G, $"{noon} / {night}");
        Assert.True(night.B > 15 && night.B > night.R, $"{night}");
    }

    [Theory]
    [InlineData(32, 16)]
    [InlineData(64, 64)]
    [InlineData(96, 192)]
    [InlineData(256, 32)]
    public void Both_fit_every_canvas(int w, int h)
    {
        var reef = Run(w, h, c => new AquariumExtension(c) { Light = ReefLight.Day, FishCount = 30, SchoolSize = 60 });
        Assert.True(reef.B > 40, $"{reef}");
        var fire = Run(w, h, c => new FireplaceExtension(c));
        Assert.True(fire.R > 15 && fire.R > 1.5f * fire.B, $"{fire}");
    }

    [Fact]
    public void A_hidden_reef_rests_and_goes_on_when_shown()
    {
        using var mgr = new CanvasManager(64, 32);
        var canvas = mgr.GetCanvas(0, "chill");
        canvas.Hide();
        using var reef = new AquariumExtension(canvas);
        var frames = 0;
        reef.Now = () =>   // asked once per drawn frame
        {
            Interlocked.Increment(ref frames);
            return At(12);
        };
        reef.Start();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref frames) > 0, 30000), "no first frame");
        Thread.Sleep(400);
        Assert.Equal(1, Volatile.Read(ref frames));
        canvas.Show();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref frames) > 3, 5000), "still resting");
        reef.Stop();
    }

    [Fact]
    public void An_empty_reef_is_allowed()
    {
        var reef = Run(128, 64, c => new AquariumExtension(c)
        {
            Light = ReefLight.Day, FishCount = 0, SchoolSize = 0, SharkCount = 0, TurtleCount = 0, MantaCount = 0, JellyfishCount = 0, CrabCount = 0,
            SeahorseCount = 0, StarfishCount = 0, SnailCount = 0, ShellCount = 0, PlantCount = 0, BubbleCount = 0, ShowLightRays = false
        });
        Assert.True(reef.B > 40, $"{reef}");
    }

    [Fact]
    public void The_room_is_lighter_by_day_and_decorated_in_December()
    {
        FireplaceExtension Room(ICanvas c, DateTime time) => new(c) { Now = () => time, Scene = FireScene.Room };
        var noon = Run(384, 192, c => Room(c, At(12)));
        var night = Run(384, 192, c => Room(c, At(23)));
        Assert.True(noon.B > 1.3f * night.B, $"{noon} / {night}");
        var december = Run(384, 192, c => Room(c, At(12, 12)));
        Assert.True(MathF.Abs(december.R - noon.R) + MathF.Abs(december.G - noon.G) + MathF.Abs(december.B - noon.B) > 1, $"{noon} / {december}");
    }

    [Fact]
    public void Sound_only_when_wanted()
    {
        using var mgr = new CanvasManager(64, 32);
        using var fire = new FireplaceExtension(mgr.GetCanvas(0, "fire"));
        using var reef = new AquariumExtension(mgr.GetCanvas(1, "reef"));
        ICanvasAudioSource a = fire, b = reef;
        Assert.False(a.IsAudible); // not running
        fire.Start();
        reef.Start();
        Assert.True(a.IsAudible);
        Assert.False(b.IsAudible); // music and water are off unless asked for
        reef.Music = true;
        Assert.True(b.IsAudible);
        var quiet = Loudness(a, 12);
        Assert.True(quiet > 0.005f, $"fire {quiet}");
        Assert.True(Loudness(b, 12) > 0.005f);
        fire.Volume = 0;
        Assert.False(a.IsAudible);
        fire.Stop();
        reef.Stop();
        Assert.False(b.IsAudible);
    }

    [Fact]
    public void Poking_works_before_and_during_the_fire()
    {
        using var mgr = new CanvasManager(64, 64);
        var canvas = mgr.GetCanvas(0, "fire");
        using var fire = new FireplaceExtension(canvas);
        fire.Poke();
        fire.Start();
        Assert.True(SpinWait.SpinUntil(() => canvas.Stats.Snapshot().Frames > 0, 30000));
        fire.Poke();
        Thread.Sleep(300);
        fire.Stop();
        fire.Poke();
    }
}
