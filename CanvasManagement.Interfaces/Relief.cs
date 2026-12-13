using System.Numerics;
using System.Runtime.InteropServices;
using SkiaSharp;

namespace CanvasManagement.Interfaces;

/// <summary>Smooth value noise, always the same for the same place. Results are 0..1.</summary>
public static class SmoothNoise
{
    private static float Hash(int x, int y, int z)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + z * 2147483647 * 31 + z * 1274126177);
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f;
        }
    }

    public static float At(float x, float y, int seed = 0)
    {
        var xi = (int)MathF.Floor(x);
        var yi = (int)MathF.Floor(y);
        var fx = x - xi;
        var fy = y - yi;
        fx = fx * fx * (3 - 2 * fx);
        fy = fy * fy * (3 - 2 * fy);
        var a = Hash(xi, yi, seed);
        var b = Hash(xi + 1, yi, seed);
        var c = Hash(xi, yi + 1, seed);
        var d = Hash(xi + 1, yi + 1, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>The same with a third axis (time, for noise that changes).</summary>
    public static float At(float x, float y, float z, int seed)
    {
        var zi = (int)MathF.Floor(z);
        var fz = z - zi;
        fz = fz * fz * (3 - 2 * fz);
        var a = At(x, y, seed + zi * 57);
        var b = At(x, y, seed + (zi + 1) * 57);
        return a + (b - a) * fz;
    }

    /// <summary>Several octaves: clouds, stone, sand.</summary>
    public static float Fbm(float x, float y, int octaves, int seed = 0)
    {
        float sum = 0, amp = 0.5f, total = 0;
        for (var i = 0; i < octaves; i++)
        {
            sum += amp * At(x, y, seed + i * 19);
            total += amp;
            amp *= 0.5f;
            x = x * 2.03f + 17.3f;
            y = y * 2.03f - 9.1f;
        }
        return sum / total;
    }
}

/// <summary>
///     Models a thing as a height field out of balls, tubes and plates and lights it like clay, so that sprites
///     come out round and with shadows instead of flat. Slow (milliseconds): for pictures made once, never per frame.
///     Coordinates are free units; <c>unit</c> says how many pixels one is.
/// </summary>
public sealed class Relief
{
    /// <summary>Colour at a place: x/y in units, u along (tubes, bodies) and v across (-1..1).</summary>
    public delegate Vector3 Paint(float x, float y, float u, float v);

    private const float Empty = -1e9f;
    private readonly float[] _z;
    private readonly Vector3[] _color;
    private readonly float[] _gloss;
    private readonly float[] _glow;
    private readonly float[] _alpha;
    private readonly float _unit, _ox, _oy;

    /// <param name="width">Pixels.</param>
    /// <param name="height">Pixels.</param>
    /// <param name="unit">Pixels per unit.</param>
    /// <param name="originX">Pixel where x = 0 is.</param>
    /// <param name="originY">Pixel where y = 0 is (y grows downwards).</param>
    public Relief(int width, int height, float unit, float originX, float originY)
    {
        Width = width;
        Height = height;
        _unit = unit;
        _ox = originX;
        _oy = originY;
        var n = width * height;
        _z = new float[n];
        Array.Fill(_z, Empty);
        _color = new Vector3[n];
        _gloss = new float[n];
        _glow = new float[n];
        _alpha = new float[n];
    }

    public int Width { get; }
    public int Height { get; }

    /// <summary>Direction to the light: up, a little from the left, towards the viewer.</summary>
    public Vector3 Light { get; set; } = Vector3.Normalize(new Vector3(-0.25f, -0.8f, 0.6f));

    /// <summary>Light that comes from everywhere.</summary>
    public float Ambient { get; set; } = 0.42f;

    /// <summary>How strong a part nearer to the viewer or the light darkens what lies behind it (0 = none).</summary>
    public float Shadow { get; set; } = 0.45f;

    public static Vector3 Rgb(uint hex) =>
        new(((hex >> 16) & 255) / 255f, ((hex >> 8) & 255) / 255f, (hex & 255) / 255f);

    public static Vector3 Mix(Vector3 a, Vector3 b, float t) => Vector3.Lerp(a, b, Math.Clamp(t, 0f, 1f));

    public static float Smooth(float from, float to, float x)
    {
        var t = Math.Clamp((x - from) / (to - from), 0f, 1f);
        return t * t * (3 - 2 * t);
    }

    public bool Filled(int x, int y) => x >= 0 && y >= 0 && x < Width && y < Height && _z[y * Width + x] > Empty;

    /// <summary>An ellipsoid.</summary>
    public void Ball(float cx, float cy, float rx, float ry, Paint paint, float z = 0, float depth = -1,
        float angle = 0, float gloss = 0.3f, float glow = 0, float bump = 0, int seed = 0)
    {
        if (depth < 0) depth = MathF.Min(rx, ry);
        var ca = MathF.Cos(angle);
        var sa = MathF.Sin(angle);
        var r = MathF.Max(rx, ry);
        Each(cx - r, cy - r, cx + r, cy + r, (i, x, y) =>
        {
            var dx = x - cx;
            var dy = y - cy;
            var lx = (dx * ca + dy * sa) / rx;
            var ly = (-dx * sa + dy * ca) / ry;
            var d = lx * lx + ly * ly;
            if (bump > 0) d *= 1 + bump * (SmoothNoise.Fbm(x / r * 3, y / r * 3, 4, seed) - 0.5f) * 2;
            if (d >= 1) return;
            var h = z + depth * MathF.Sqrt(1 - d);
            if (bump > 0) h += bump * depth * 0.5f * (SmoothNoise.Fbm(x / r * 6, y / r * 6, 4, seed + 5) - 0.5f);
            Put(i, h, paint(x, y, lx, ly), gloss, glow, 1);
        });
    }

    /// <summary>A round tube through points (x, y, radius); <paramref name="cut"/>: with sawn ends instead of round ones.</summary>
    public void Tube(ReadOnlySpan<Vector3> points, Paint paint, float z = 0, float gloss = 0.3f, float glow = 0, bool cut = false)
    {
        float total = 0;
        for (var k = 1; k < points.Length; k++) total += Distance(points[k - 1], points[k]);
        float before = 0;
        for (var k = 1; k < points.Length; k++)
        {
            var a = points[k - 1];
            var b = points[k];
            var len = Distance(a, b);
            var r = MathF.Max(a.Z, b.Z);
            var start = before;
            var ab = new Vector2(b.X - a.X, b.Y - a.Y);
            var ab2 = MathF.Max(1e-9f, ab.LengthSquared());
            bool first = cut && k == 1, last = cut && k == points.Length - 1;
            Each(MathF.Min(a.X, b.X) - r, MathF.Min(a.Y, b.Y) - r, MathF.Max(a.X, b.X) + r, MathF.Max(a.Y, b.Y) + r,
                (i, x, y) =>
                {
                    var px = x - a.X;
                    var py = y - a.Y;
                    var t = (px * ab.X + py * ab.Y) / ab2;
                    if (first && t < 0 || last && t > 1) return;
                    t = Math.Clamp(t, 0f, 1f);
                    var rad = a.Z + (b.Z - a.Z) * t;
                    var ex = px - ab.X * t;
                    var ey = py - ab.Y * t;
                    var d2 = ex * ex + ey * ey;
                    if (d2 >= rad * rad) return;
                    var side = (ab.X * py - ab.Y * px) / MathF.Sqrt(ab2);
                    Put(i, z + MathF.Sqrt(rad * rad - d2), paint(x, y, total <= 0 ? 0 : (start + len * t) / total, side / rad),
                        gloss, glow, 1);
                });
            before += len;
        }
    }

    /// <summary>
    ///     A body along x from 0 to <paramref name="length"/> with an upper and a lower outline (points x, height),
    ///     round in cross-section: fish, sharks.
    /// </summary>
    public void Body(float length, Vector2[] top, Vector2[] bottom, Paint paint, float thickness = 0.5f, float gloss = 0.5f)
    {
        float max = 0;
        foreach (var p in top) max = MathF.Max(max, p.Y);
        foreach (var p in bottom) max = MathF.Max(max, p.Y);
        Each(0, -max, length, max, (i, x, y) =>
        {
            var u = x / length;
            var up = Curve(top, u);
            var down = Curve(bottom, u);
            var half = (up + down) / 2;
            if (half <= 0.0005f) return;
            var mid = (down - up) / 2;
            var v = (y - mid) / half;
            if (MathF.Abs(v) >= 1) return;
            Put(i, half * thickness * 2 * MathF.Sqrt(1 - v * v), paint(x, y, u, v), gloss, 0, 1);
        });
    }

    /// <summary>
    ///     A thin plate with the given outline (fins, leaves, shells): <paramref name="rays"/> ribs run out from
    ///     (<paramref name="rayX"/>, <paramref name="rayY"/>); the paint gets u = distance from there, v = angle.
    /// </summary>
    public void Plate(SKPath outline, Paint paint, float z = 0, float rays = 0, float rayX = 0, float rayY = 0,
        float ribs = 0.012f, float gloss = 0.25f, float alpha = 1, float glow = 0)
    {
        // A mask of just the part that is needed.
        var b = outline.Bounds;
        var mx = Math.Clamp((int)(b.Left * _unit + _ox) - 2, 0, Width - 1);
        var my = Math.Clamp((int)(b.Top * _unit + _oy) - 2, 0, Height - 1);
        var mw = Math.Clamp((int)(b.Right * _unit + _ox) + 3, mx + 1, Width) - mx;
        var mh = Math.Clamp((int)(b.Bottom * _unit + _oy) + 3, my + 1, Height) - my;
        using var mask = new SKBitmap(new SKImageInfo(mw, mh, SKColorType.Alpha8, SKAlphaType.Premul));
        mask.Erase(SKColors.Transparent);
        using (var c = new SKCanvas(mask))
        using (var p = new SKPaint { Color = SKColors.White, IsAntialias = false })
        {
            c.Translate(_ox - mx, _oy - my);
            c.Scale(_unit);
            c.DrawPath(outline, p);
        }
        var bytes = mask.GetPixelSpan().ToArray();
        var stride = mask.RowBytes;
        Each(b.Left, b.Top, b.Right, b.Bottom, (i, x, y) =>
        {
            int px = i % Width - mx, py = i / Width - my;
            if (px < 0 || py < 0 || px >= mw || py >= mh || bytes[py * stride + px] < 128) return;
            var dx = x - rayX;
            var dy = y - rayY;
            var d = MathF.Sqrt(dx * dx + dy * dy);
            var angle = MathF.Atan2(dy, dx);
            var h = z;
            if (rays > 0) h += ribs * MathF.Sin(angle * rays) * MathF.Min(1, d * 6);
            Put(i, h, paint(x, y, d, angle), gloss, glow, alpha);
        });
    }

    /// <summary>The whole picture as a height field: depth and colour for every place.</summary>
    public void Field(Func<float, float, (float Z, Vector3 Color)> at, float gloss = 0.05f) =>
        Each(-_ox / _unit, -_oy / _unit, (Width - _ox) / _unit, (Height - _oy) / _unit, (i, x, y) =>
        {
            var (z, color) = at(x, y);
            Put(i, z, color, gloss, 0, 1);
        });

    /// <summary>A closed outline through points; a point given twice in a row is a corner.</summary>
    public static SKPath Outline(params Vector2[] p)
    {
        var path = new SKPath();
        var n = p.Length;
        path.MoveTo(p[0].X, p[0].Y);
        for (var i = 0; i < n; i++)
        {
            var a = p[(i + n - 1) % n];
            var b = p[i];
            var c = p[(i + 1) % n];
            var d = p[(i + 2) % n];
            if (b == c) continue;
            var t1 = (c - a) / 6;
            var t2 = (d - b) / 6;
            if (a == b) t1 = (c - b) / 3;
            if (c == d) t2 = (c - b) / 3;
            path.CubicTo(b.X + t1.X, b.Y + t1.Y, c.X - t2.X, c.Y - t2.Y, c.X, c.Y);
        }
        path.Close();
        return path;
    }

    /// <summary>Smooth interpolation in points sorted by X.</summary>
    public static float Curve(Vector2[] p, float x)
    {
        if (x <= p[0].X) return p[0].Y;
        if (x >= p[^1].X) return p[^1].Y;
        var i = 1;
        while (p[i].X < x) i++;
        var a = p[Math.Max(0, i - 2)];
        var b = p[i - 1];
        var c = p[i];
        var d = p[Math.Min(p.Length - 1, i + 1)];
        var w = c.X - b.X;
        var t = (x - b.X) / w;
        var m1 = (c.Y - a.Y) / MathF.Max(1e-6f, c.X - a.X) * w;
        var m2 = (d.Y - b.Y) / MathF.Max(1e-6f, d.X - b.X) * w;
        var t2 = t * t;
        var t3 = t2 * t;
        return (2 * t3 - 3 * t2 + 1) * b.Y + (t3 - 2 * t2 + t) * m1 + (3 * t2 - 2 * t3) * c.Y + (t3 - t2) * m2;
    }

    /// <summary>The lit picture with transparency around it.</summary>
    public SKImage ToImage()
    {
        var px = new uint[Width * Height];
        var half = Vector3.Normalize(Light + new Vector3(0, 0, 1));
        var flat = MathF.Sqrt(Light.X * Light.X + Light.Y * Light.Y);
        var lx = flat > 0 ? Light.X / flat : 0;
        var ly = flat > 0 ? Light.Y / flat : -1;
        var rise = Light.Z / MathF.Max(0.1f, flat);
        Parallel.For(0, Height, y =>
        {
            for (var x = 0; x < Width; x++)
            {
                var i = y * Width + x;
                var z = _z[i];
                if (z <= Empty) continue;
                var n = Vector3.Normalize(new Vector3(-Slope(x, y, 1, 0, z), -Slope(x, y, 0, 1, z), 1));
                var diffuse = MathF.Max(0, Vector3.Dot(n, Light));
                var dark = 0f;
                if (Shadow > 0)
                    for (var s = 2; s <= 22; s += 2)
                    {
                        var sx = x + (int)(lx * s);
                        var sy = y + (int)(ly * s);
                        if (sx < 0 || sy < 0 || sx >= Width || sy >= Height) break;
                        var over = (_z[sy * Width + sx] - z) * _unit - s * rise;
                        if (over > 0) dark = MathF.Max(dark, MathF.Min(1, over / 3) * (1 - s / 30f));
                    }
                diffuse *= 1 - dark * Shadow * 1.6f;
                var sky = Ambient * (0.85f - 0.2f * n.Y) * (1 - dark * Shadow * 0.5f);
                var rim = 0.65f + 0.35f * MathF.Min(1, n.Z * 1.8f); // edges turn away from the viewer
                var spec = MathF.Pow(MathF.Max(0, Vector3.Dot(n, half)), 26) * _gloss[i] * (1 - dark);
                var c = _color[i] * ((sky + diffuse * 0.82f) * rim);
                c += new Vector3(spec * 0.75f);
                c = Vector3.Max(c, _color[i] * _glow[i]);
                c = Vector3.Clamp(c, Vector3.Zero, Vector3.One);
                var a = _alpha[i];
                px[i] = ((uint)(a * 255) << 24) | ((uint)(c.X * a * 255) << 16) | ((uint)(c.Y * a * 255) << 8) | (uint)(c.Z * a * 255);
            }
        });
        using var bmp = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        MemoryMarshal.AsBytes(px.AsSpan()).CopyTo(bmp.GetPixelSpan());
        return SKImage.FromBitmap(bmp);
    }

    /// <summary>
    ///     The same thing lit by one lamp only, at <paramref name="lamp"/> (units, z towards the viewer), with the
    ///     shadows it throws. Add several of these up with changing strength and the light flickers and moves.
    /// </summary>
    public SKImage ToImage(Vector3 lamp, Vector3 color, float reach, float wrap = 0.12f)
    {
        var px = new uint[Width * Height];
        Parallel.For(0, Height, y =>
        {
            for (var x = 0; x < Width; x++)
            {
                var i = y * Width + x;
                var z = _z[i];
                if (z <= Empty) continue;
                var to = lamp - new Vector3((x + 0.5f - _ox) / _unit, (y + 0.5f - _oy) / _unit, z);
                var far = to.Length();
                var dir = to / MathF.Max(far, 1e-4f);
                var n = Vector3.Normalize(new Vector3(-Slope(x, y, 1, 0, z), -Slope(x, y, 0, 1, z), 1));
                var light = MathF.Max(0, (Vector3.Dot(n, dir) + wrap) / (1 + wrap)) / (1 + far * far / (reach * reach));
                var flat = MathF.Sqrt(to.X * to.X + to.Y * to.Y);
                if (Shadow > 0 && light > 0.002f && flat > 1e-4f)
                {
                    float dark = 0, s = 1.5f / _unit;
                    for (var k = 0; k < 36 && s < flat; k++, s *= 1.13f)
                    {
                        var sx = x + (int)(to.X / flat * s * _unit);
                        var sy = y + (int)(to.Y / flat * s * _unit);
                        if (sx < 0 || sy < 0 || sx >= Width || sy >= Height) break;
                        var over = _z[sy * Width + sx] - (z + to.Z * s / flat);
                        if (over > 0) dark = MathF.Max(dark, MathF.Min(1, over / (0.06f * s + 1.5f / _unit)));
                    }
                    light *= 1 - dark * Shadow;
                }
                var half = Vector3.Normalize(dir + new Vector3(0, 0, 1));
                var spec = MathF.Pow(MathF.Max(0, Vector3.Dot(n, half)), 22) * _gloss[i] * light;
                var c = Vector3.Clamp((_color[i] * light + new Vector3(spec * 0.6f)) * color, Vector3.Zero, Vector3.One);
                var a = _alpha[i];
                px[i] = ((uint)(a * 255) << 24) | ((uint)(c.X * a * 255) << 16) | ((uint)(c.Y * a * 255) << 8) | (uint)(c.Z * a * 255);
            }
        });
        using var bmp = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Bgra8888, SKAlphaType.Premul));
        MemoryMarshal.AsBytes(px.AsSpan()).CopyTo(bmp.GetPixelSpan());
        return SKImage.FromBitmap(bmp);
    }

    /// <summary>The same picture smaller, filtered well.</summary>
    public static SKImage Shrink(SKImage image, int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
        surface.Canvas.Clear(SKColors.Transparent);
        surface.Canvas.DrawImage(image, new SKRect(0, 0, width, height),
            new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        return surface.Snapshot();
    }

    private float Slope(int x, int y, int dx, int dy, float z)
    {
        var a = At(x - dx, y - dy);
        var b = At(x + dx, y + dy);
        float s;
        if (a <= Empty && b <= Empty) s = 0;
        else if (a <= Empty) s = b - z;
        else if (b <= Empty) s = z - a;
        else s = (b - a) / 2;
        return Math.Clamp(s * _unit, -3f, 3f);
    }

    private float At(int x, int y) => x < 0 || y < 0 || x >= Width || y >= Height ? Empty : _z[y * Width + x];

    private static float Distance(Vector3 a, Vector3 b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private void Put(int i, float z, Vector3 color, float gloss, float glow, float alpha)
    {
        if (z <= _z[i]) return;
        _z[i] = z;
        _color[i] = color;
        _gloss[i] = gloss;
        _glow[i] = glow;
        _alpha[i] = MathF.Max(alpha, _alpha[i]);
    }

    private void Each(float left, float top, float right, float bottom, Action<int, float, float> at)
    {
        var x0 = Math.Max(0, (int)(left * _unit + _ox) - 1);
        var x1 = Math.Min(Width - 1, (int)(right * _unit + _ox) + 1);
        var y0 = Math.Max(0, (int)(top * _unit + _oy) - 1);
        var y1 = Math.Min(Height - 1, (int)(bottom * _unit + _oy) + 1);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
            at(y * Width + x, (x + 0.5f - _ox) / _unit, (y + 0.5f - _oy) / _unit);
    }
}
