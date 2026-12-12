using System.Runtime.InteropServices;
using CanvasManagement.Extension.AnalogClock;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extensions.Tests;

public class AnalogClockTests
{
    private static readonly DateTime TenPastTen = new(2026, 5, 13, 10, 8, 37, 700);

    /// <summary>One frame at a fixed time. With CLOCK_SHEET=file.png the styles also go to a picture to look at.</summary>
    private static SKBitmap Frame(int size, Action<AnalogClockExtension> setup, DateTime? time = null)
    {
        using var mgr = new CanvasManager(size, size);
        var canvas = mgr.GetCanvas(0, "clock");
        using var clock = new AnalogClockExtension(canvas) { Now = () => time ?? TenPastTen, BackgroundColor = SKColors.Transparent };
        setup(clock);
        clock.Start();
        Thread.Sleep(150);
        var frame = new SKBitmap(size, size);
        var pixels = new byte[frame.ByteCount];
        Marshal.Copy(canvas.GetPixels(), pixels, 0, pixels.Length);
        Marshal.Copy(pixels, 0, frame.GetPixels(), pixels.Length);
        clock.Stop();
        return frame;
    }

    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    [InlineData(128)]
    public void Every_style_shows_a_clock_and_leaves_the_corners_free(int size)
    {
        foreach (var style in Enum.GetValues<ClockStyle>())
        {
            using var frame = Frame(size, c => c.ClockStyle = style);
            Assert.Equal(0, frame.GetPixel(0, 0).Alpha);
            Assert.Equal(0, frame.GetPixel(size - 1, size - 1).Alpha);
            Assert.True(frame.Pixels.Count(p => p.Alpha > 200) > size * size / 80, $"{style} at {size} is nearly empty");
            Assert.True(frame.Pixels.Where(p => p.Alpha > 200).Distinct().Count() > 5, $"{style} at {size} has no drawing");
        }
    }

    [Fact]
    public void Own_colours_win_over_the_style()
    {
        using var frame = Frame(128, c => { c.ClockStyle = ClockStyle.Railway; c.FaceColor = new SKColor(0, 0, 200); });
        var face = frame.GetPixel(64, 100);
        Assert.True(face.Blue > 120 && face.Red < 60, face.ToString());
    }

    [Fact]
    public void Sheet()
    {
        if (Environment.GetEnvironmentVariable("CLOCK_SHEET") is not { } file) return;
        var styles = Enum.GetValues<ClockStyle>();
        using var sheet = new SKBitmap(7 * 264, 2 * 264 + 2 * 136);
        using var c = new SKCanvas(sheet);
        c.Clear(SKColors.Black);
        for (var i = 0; i < styles.Length; i++)
        {
            using var large = Frame(128, x => { x.ClockStyle = styles[i]; x.ShowDate = i % 2 == 0; });
            using var small = Frame(64, x => x.ClockStyle = styles[i]);
            using var a = SKImage.FromBitmap(large);
            using var b = SKImage.FromBitmap(small);
            c.DrawImage(a, SKRect.Create(i % 7 * 264, i / 7 * 400, 256, 256), new SKSamplingOptions(SKFilterMode.Nearest));
            c.DrawImage(b, SKRect.Create(i % 7 * 264 + 64, i / 7 * 400 + 262, 128, 128), new SKSamplingOptions(SKFilterMode.Nearest));
        }
        c.Flush();
        using var data = sheet.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(file, data.ToArray());
    }
}
