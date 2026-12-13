using System.Numerics;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>How strong the parts of the fire shine, and the light that is there without it.</summary>
internal readonly record struct Glow(float Left, float Centre, float Right, float Room);

/// <summary>
///     One thing in four lights: the room's own and the left, middle and right of the fire. Added up with the
///     strength the flames have right now, light and shadows move as in front of a real fire.
/// </summary>
internal sealed class LitPicture : IDisposable
{
    private static readonly Vector3 Fire = new(1.5f, 0.74f, 0.3f);
    private readonly SKImage _room, _left, _centre, _right;
    private readonly SKPaint _base = new(), _add = new() { BlendMode = SKBlendMode.Plus };

    /// <param name="relief">The thing, in units.</param>
    /// <param name="lamps">Left, middle, right.</param>
    /// <param name="reach">How far the fire shines, units.</param>
    /// <param name="width">Pixels of the finished pictures.</param>
    /// <param name="height">Pixels of the finished pictures.</param>
    /// <param name="power">Brightness of the fire light.</param>
    public LitPicture(Relief relief, Vector3[] lamps, float reach, int width, int height, float power = 1)
    {
        SKImage Small(SKImage big)
        {
            using (big) return Relief.Shrink(big, width, height);
        }
        relief.Shadow = 0.5f;
        relief.Light = Vector3.Normalize(new Vector3(0.55f, -0.5f, 0.7f));
        relief.Ambient = 0.35f;
        _room = Small(relief.ToImage());
        relief.Shadow = 0.8f;
        _left = Small(relief.ToImage(lamps[0], Fire * power, reach));
        _centre = Small(relief.ToImage(lamps[1], Fire * power, reach));
        _right = Small(relief.ToImage(lamps[2], Fire * power, reach));
    }

    /// <summary>Draws it; <paramref name="solid"/>: it covers what is behind it, also where it is dark.</summary>
    public void Draw(SKCanvas c, SKRect to, in Glow g, bool solid = true)
    {
        var soft = new SKSamplingOptions(SKFilterMode.Linear);
        if (solid)
        {
            _base.BlendMode = SKBlendMode.SrcOver;
            var r = (byte)(255 * Math.Clamp(g.Room, 0, 1));
            if (_shade != r)
            {
                _shade = r;
                _base.ColorFilter?.Dispose();
                // The room's light has the cool colour of a window.
                _base.ColorFilter = SKColorFilter.CreateBlendMode(new SKColor((byte)(r * 0.82f), (byte)(r * 0.9f), r), SKBlendMode.Modulate);
            }
            c.DrawImage(_room, to, soft, _base);
        }
        Add(c, _left, to, g.Left, soft);
        Add(c, _centre, to, g.Centre, soft);
        Add(c, _right, to, g.Right, soft);
    }

    private int _shade = -1;

    private void Add(SKCanvas c, SKImage image, SKRect to, float strength, SKSamplingOptions soft)
    {
        _add.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(strength * 0.62f, 0, 1)));
        c.DrawImage(image, to, soft, _add);
    }

    public void Dispose()
    {
        _room.Dispose();
        _left.Dispose();
        _centre.Dispose();
        _right.Dispose();
        _base.Dispose();
        _add.Dispose();
    }
}
