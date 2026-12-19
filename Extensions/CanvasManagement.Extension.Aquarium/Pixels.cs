using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>
///     The two effects that touch (nearly) every pixel, written straight into the opaque 32-bit frame. Skia does
///     them with its general pipeline, which costs several times as much.
/// </summary>
internal sealed class Pixels
{
    /// <summary>A shaft of light: position, half width and strength at four heights, strongest in its middle.</summary>
    public struct Ray
    {
        public float Top, Bottom, Half, Power;
    }

    private static readonly float[] Fade = { 0.85f, 0.75f, 0.34f, 0 };
    private float[] _light = Array.Empty<float>();
    private byte[] _pattern = Array.Empty<byte>();

    /// <summary>Adds the rays to the top <paramref name="height"/> rows.</summary>
    public void Add(SKBitmap frame, ReadOnlySpan<Ray> rays, float height, Vector3 tint)
    {
        var w = frame.Width;
        if (_light.Length < w) _light = new float[w];
        var light = _light.AsSpan(0, w);
        var all = frame.GetPixelSpan();
        var bgra = frame.ColorType == SKColorType.Bgra8888;
        float c0 = bgra ? tint.Z : tint.X, c1 = tint.Y, c2 = bgra ? tint.X : tint.Z;
        var rows = Math.Min(frame.Height, (int)MathF.Ceiling(height - 0.5f));
        for (var y = 0; y < rows; y++)
        {
            var t = (y + 0.5f) / height;
            var band = Math.Min(2, (int)(t * 3));
            var fade = (Fade[band] + (Fade[band + 1] - Fade[band]) * (t * 3 - band)) * 255;
            int from = w, to = 0;
            foreach (ref readonly var ray in rays)
            {
                var strength = ray.Power * fade;
                if (strength < 0.5f) continue;
                var middle = ray.Top + (ray.Bottom - ray.Top) * t - 0.5f;
                var half = ray.Half * (0.7f + 1.5f * t);
                var a = Math.Max(0, (int)MathF.Ceiling(middle - half));
                var b = Math.Min(w - 1, (int)MathF.Floor(middle + half));
                if (a > b) continue;
                from = Math.Min(from, a);
                to = Math.Max(to, b + 1);
                var slope = strength / half;
                for (var x = a; x <= b; x++) light[x] += strength - MathF.Abs(x - middle) * slope;
            }
            if (from >= to) continue;
            var row = all.Slice(y * frame.RowBytes, w * 4);
            for (var x = from; x < to; x++)
            {
                var v = light[x];
                if (v <= 0) continue;
                var o = x * 4;
                row[o] = (byte)Math.Min(255, row[o] + (int)(v * c0 + 0.5f));
                row[o + 1] = (byte)Math.Min(255, row[o + 1] + (int)(v * c1 + 0.5f));
                row[o + 2] = (byte)Math.Min(255, row[o + 2] + (int)(v * c2 + 0.5f));
            }
            light[from..to].Clear();
        }
        frame.NotifyPixelsChanged();
    }

    /// <summary>Multiplies the whole frame with a colour.</summary>
    public void Multiply(SKBitmap frame, SKColor color)
    {
        var bgra = frame.ColorType == SKColorType.Bgra8888;
        if (_pattern.Length == 0) _pattern = new byte[Vector<byte>.Count];
        for (var i = 0; i < _pattern.Length; i += 4)
        {
            _pattern[i] = bgra ? color.Blue : color.Red;
            _pattern[i + 1] = color.Green;
            _pattern[i + 2] = bgra ? color.Red : color.Blue;
            _pattern[i + 3] = 255;
        }
        Vector.Widen(new Vector<byte>(_pattern), out var lowFactor, out var highFactor);
        var half = new Vector<ushort>(128);
        var all = frame.GetPixelSpan();
        for (var y = 0; y < frame.Height; y++)
        {
            var row = all.Slice(y * frame.RowBytes, frame.Width * 4);
            var blocks = MemoryMarshal.Cast<byte, Vector<byte>>(row);
            foreach (ref var block in blocks)
            {
                Vector.Widen(block, out var low, out var high);
                low = low * lowFactor + half;
                high = high * highFactor + half;
                block = Vector.Narrow((low + (low >>> 8)) >>> 8, (high + (high >>> 8)) >>> 8);
            }
            for (var i = blocks.Length * Vector<byte>.Count; i < row.Length; i++)
            {
                var v = row[i] * _pattern[i % _pattern.Length] + 128;
                row[i] = (byte)((v + (v >> 8)) >> 8);
            }
        }
        frame.NotifyPixelsChanged();
    }
}
