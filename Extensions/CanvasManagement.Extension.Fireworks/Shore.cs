using System.Numerics;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>The dark town below the sky. The fireworks shine on it, and behind some windows there is light.</summary>
internal sealed class Shore : IDisposable
{
    private readonly SKPath _houses = new();
    private readonly List<(SKRect At, SKColor Color)> _windows = new();
    private readonly SKPaint _paint = new() { IsAntialias = false };

    /// <param name="width">Pixels.</param>
    /// <param name="ground">The row the houses stand on.</param>
    /// <param name="high">Height of the tallest houses.</param>
    /// <param name="windows">Whether they are near enough to have windows.</param>
    public Shore(int width, int ground, float high, bool windows)
    {
        var random = new Random(11);
        float Any(float a, float b) => a + (b - a) * (float)random.NextDouble();
        for (var x = -2f; x < width;)
        {
            var w = MathF.Round(MathF.Max(3, high * Any(0.3f, 0.85f)));
            // Lower in the middle, so there is room for the sky.
            var h = MathF.Round(high * (0.3f + 0.7f * SmoothNoise.At(x * 0.031f, 2.5f, 3)) * Any(0.65f, 1));
            var top = ground - h;
            _houses.AddRect(new SKRect(x, top, x + w, ground));
            var roof = random.Next(6);
            if (roof == 0 && high > 12)
            {
                // A church.
                _houses.MoveTo(x, top);
                _houses.LineTo(x + w / 2, top - h * 0.6f);
                _houses.LineTo(x + w, top);
                _houses.Close();
            }
            else if (roof < 3)
            {
                _houses.MoveTo(x - 1, top);
                _houses.LineTo(x + w / 2, top - w * 0.35f);
                _houses.LineTo(x + w + 1, top);
                _houses.Close();
            }
            else if (roof == 3 && high > 12) _houses.AddRect(new SKRect(x + w * 0.6f, top - h * 0.25f, x + w * 0.6f + 1, top));
            if (windows)
                for (var wy = top + 2; wy < ground - 2; wy += 4)
                for (var wx = x + 2; wx < x + w - 2; wx += 3)
                    if (random.Next(5) == 0)
                        _windows.Add((new SKRect(wx, wy, wx + 1, wy + 2), new SKColor(255, (byte)random.Next(150, 205), (byte)random.Next(60, 120), (byte)random.Next(60, 170))));
            x += w;
        }
    }

    public void Draw(SKCanvas c, Vector3 light)
    {
        byte B(float dark, float l) => (byte)Math.Clamp(dark + 46 * MathF.Sqrt(MathF.Max(0, l)), 0, 70);
        _paint.Color = new SKColor(B(3, light.X), B(4, light.Y), B(7, light.Z));
        c.DrawPath(_houses, _paint);
        foreach (var (at, color) in _windows)
        {
            _paint.Color = color;
            c.DrawRect(at, _paint);
        }
    }

    public void Dispose()
    {
        _houses.Dispose();
        _paint.Dispose();
    }
}
