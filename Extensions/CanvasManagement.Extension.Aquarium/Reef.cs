using System.Numerics;
using System.Runtime.InteropServices;
using CanvasManagement.Interfaces;
using SkiaSharp;
using static CanvasManagement.Interfaces.Relief;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>What stands still: water, the ridges far away, sand, rocks and corals. Drawn once per size.</summary>
internal sealed class Reef : IDisposable
{
    private enum Coral { Rock, Brain, Staghorn, Table, Sponge, Fan, Mushroom, Finger }

    /// <summary>A thing that sways: its picture, where its foot is and how tall it is.</summary>
    internal sealed record Swaying(Skin Skin, float X, float Y, float Size, float Phase);

    private readonly int _w, _h;
    private readonly float _s;
    private readonly Random _random;
    private readonly List<Skin> _own = new();

    public SKImage Water { get; }

    /// <summary>A picture without its empty margins, and where it belongs.</summary>
    internal sealed record Layer(SKImage Image, int X, int Y) : IDisposable
    {
        public void Draw(SKCanvas c, SKPaint? paint = null) => c.DrawImage(Image, X, Y, paint);

        public void Dispose() => Image.Dispose();
    }

    /// <summary>Rocks and corals, behind the fish.</summary>
    public Layer Middle { get; }

    /// <summary>The corners in front of everything.</summary>
    public Layer Front { get; }

    /// <summary>How rocks, corals and corners fluoresce at night. Filtered once, not in every frame.</summary>
    public Layer Glowing { get; }

    public List<Swaying> Fans { get; } = new();

    /// <summary>Where anemones grow; the clownfish live there.</summary>
    public List<(float X, float Y, float Size)> Anemones { get; } = new();

    /// <summary>Openings in the sand where bubbles come out.</summary>
    public List<(float X, float Y)> Vents { get; } = new();

    /// <summary>Where the sand begins (its far edge).</summary>
    public float Horizon { get; }

    public Reef(int width, int height, float scale, SKColor water, bool ownWater, Random random)
    {
        _w = width;
        _h = height;
        _s = scale;
        _random = random;
        Horizon = height * 0.775f;
        Water = PaintWater(water, ownWater);
        (Middle, Front, Glowing) = Grow();
        for (var i = 0; i < 3; i++)
            Vents.Add((width * (0.16f + 0.34f * i + 0.12f * Next()), height * (0.86f + 0.08f * Next())));
    }

    private float Next() => (float)_random.NextDouble();

    private float Next(float a, float b) => a + (b - a) * Next();

    private SKImage PaintWater(SKColor own, bool isOwn)
    {
        Vector3 surface = Rgb(0x3FB4DC), middle = Rgb(0x0D6AA6), deep = Rgb(0x053A72);
        if (isOwn)
        {
            middle = new Vector3(own.Red, own.Green, own.Blue) / 255f;
            surface = Vector3.Min(Vector3.One, middle * 1.9f + new Vector3(0.12f));
            deep = middle * 0.5f;
        }
        Vector3 sandNear = Rgb(0xE6CD94), sandFar = Mix(Rgb(0x9FB094), middle, 0.45f);
        var px = new uint[_w * _h];
        var seed = _random.Next(1000);
        Parallel.For(0, _h, y =>
        {
            for (var x = 0; x < _w; x++)
            {
                var fx = x / (float)_w;
                var fy = y / (float)_h;
                // The sun stands left of the middle; the water around its light is brighter.
                var dx = (fx - 0.42f) * 1.5f;
                var sun = MathF.Exp(-(dx * dx * 4 + fy * fy * 2.6f));
                var c = Mix(Mix(middle, deep, Smooth(0.2f, 1f, fy)), surface, sun * 0.95f);
                // Ridges far away, the nearer one darker.
                for (var k = 0; k < 2; k++)
                {
                    var top = 0.6f + 0.07f * k - (0.22f - 0.05f * k) * SmoothNoise.Fbm(fx * (3.2f + k * 2) + seed, k * 9.1f, 4, seed)
                              - 0.12f * MathF.Pow(MathF.Abs(fx - 0.5f) * 2, 2.2f) * (1 - k * 0.2f) + 0.07f;
                    var grain = SmoothNoise.Fbm(fx * 50, fy * 26, 3, seed + k);
                    var rock = Mix(c, deep * (0.85f + 0.5f * grain), 0.28f + 0.24f * k);
                    c = Mix(c, rock, Smooth(top, top + 0.012f, fy));
                }
                // Sand, running away to the back.
                var edge = Horizon / _h + 0.018f * (SmoothNoise.Fbm(fx * 3.5f, 1, 3, seed + 7) - 0.5f) * 2;
                if (fy > edge)
                {
                    var t = (fy - edge) / (1 - edge);
                    var depth = 1 / (0.16f + t);
                    var sx = (fx - 0.5f) * depth * 7;
                    var sy = depth * 5;
                    var bend = SmoothNoise.Fbm(sx * 0.7f, sy * 0.7f, 2, seed + 3) * 5;
                    var ripple = MathF.Sin(sy * 5.5f + bend + sx * 0.5f) * MathF.Min(1, t * 2.2f);
                    var grain = SmoothNoise.At(x * 0.9f, y * 0.9f, seed + 5) - 0.5f;
                    var sand = Mix(sandFar, sandNear, Smooth(0, 0.75f, t));
                    sand *= 0.86f + 0.1f * ripple + 0.12f * grain * t + 0.16f * (SmoothNoise.Fbm(sx, sy, 2, seed + 4) - 0.5f);
                    sand *= 1 - 0.28f * MathF.Pow(MathF.Abs(fx - 0.45f) * 1.7f, 2);
                    c = Mix(c, sand, Smooth(0, 0.1f, t));
                }
                c = Vector3.Clamp(c, Vector3.Zero, Vector3.One) * 255;
                px[y * _w + x] = 0xFF000000u | ((uint)c.X << 16) | ((uint)c.Y << 8) | (uint)c.Z;
            }
        });
        using var bmp = new SKBitmap(new SKImageInfo(_w, _h, SKColorType.Bgra8888, SKAlphaType.Opaque));
        MemoryMarshal.AsBytes(px.AsSpan()).CopyTo(bmp.GetPixelSpan());
        return SKImage.FromBitmap(bmp);
    }

    private (Layer Middle, Layer Front, Layer Glowing) Grow()
    {
        var info = new SKImageInfo(_w, _h, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var middle = SKSurface.Create(info);
        using var front = SKSurface.Create(info);
        middle.Canvas.Clear(SKColors.Transparent);
        front.Canvas.Clear(SKColors.Transparent);

        // Two mounds, left and right, with the open sand between them where the crabs walk.
        var plan = new List<(Coral Kind, float X, float Y, float Size, bool Front)>();
        var living = new[] { Coral.Brain, Coral.Staghorn, Coral.Table, Coral.Sponge, Coral.Mushroom, Coral.Finger, Coral.Staghorn, Coral.Finger };
        foreach (var side in new[] { 0, 1 })
        {
            var wide = side == 0 ? Next(0.24f, 0.32f) : Next(0.28f, 0.37f);
            var count = Math.Max(3, (int)(7 * _w / (float)_h / 2));
            for (var i = 0; i < count; i++)
            {
                var t = (i + Next(0.1f, 0.9f)) / count; // 0 at the edge of the wall
                var x = side == 0 ? t * wide : 1 - t * wide;
                var y = 0.8f + 0.06f * t + Next(0, 0.03f);
                plan.Add((Coral.Rock, x, y, Next(0.2f, 0.28f) * (1.25f - t * 0.6f), false));
                plan.Add((living[_random.Next(living.Length)], x + Next(-0.02f, 0.02f), y - Next(0.06f, 0.13f) * (1.2f - t), Next(0.15f, 0.24f) * (1.2f - t * 0.35f), false));
                if (_random.Next(3) > 0)
                    plan.Add((living[_random.Next(living.Length)], x + Next(-0.03f, 0.03f), y + 0.035f, Next(0.09f, 0.15f), false));
            }
            Fans.Add(new Swaying(FanSkin(_random.Next(4)), (side == 0 ? wide * Next(0.35f, 0.8f) : 1 - wide * Next(0.35f, 0.8f)) * _w, 0.76f * _h, Next(0.24f, 0.32f) * 192 * _s, Next() * 6));
            plan.Add((Coral.Rock, side == 0 ? -0.01f : 1.01f, 1.05f, 0.24f, true));
            plan.Add((living[_random.Next(living.Length)], side == 0 ? 0.015f : 0.985f, 0.985f, Next(0.17f, 0.23f), true));
            plan.Add((living[_random.Next(living.Length)], side == 0 ? 0.075f : 0.925f, 1.02f, Next(0.11f, 0.15f), true));
        }
        Anemones.Add((_w * Next(0.3f, 0.37f), _h * 0.875f, 30 * _s));
        if (_w > _h * 1.7f) Anemones.Add((_w * Next(0.6f, 0.66f), _h * 0.85f, 23 * _s));
        plan.Add((Coral.Rock, Anemones[0].X / _w, 0.905f, 0.11f, false));
        if (Anemones.Count > 1) plan.Add((Coral.Rock, Anemones[1].X / _w, 0.875f, 0.085f, false));

        foreach (var (kind, x, y, size, isFront) in plan.OrderBy(p => p.Y))
        {
            var px = size * 192 * _s;
            using var image = Model(kind, _random.Next(1000), px, out var unit, out var ox, out var oy);
            var c = isFront ? front.Canvas : middle.Canvas;
            var k = px / unit;
            var left = x * _w - ox * k;
            var top = y * _h - oy * k;
            // Further back there is more water in between.
            var far = isFront ? 0 : Math.Clamp((0.9f - y) * 2.4f, 0, 0.42f);
            using var paint = new SKPaint
            {
                ColorFilter = SKColorFilter.CreateColorMatrix(new[]
                {
                    1 - far, 0, 0, 0, 0.03f * far,
                    0, 1 - far * 0.75f, 0, 0, 0.3f * far,
                    0, 0, 1 - far * 0.6f, 0, 0.48f * far,
                    0, 0, 0, 1f, 0
                })
            };
            if (kind == Coral.Rock)
                using (var shade = new SKPaint { Color = new SKColor(10, 30, 40, 90), IsAntialias = true, MaskFilter = SKMaskFilter.CreateBlur(SKBlurStyle.Normal, MathF.Max(0.6f, 3 * _s)) })
                    c.DrawOval(x * _w, y * _h, px * 0.75f, px * 0.11f, shade);
            c.DrawImage(image, new SKRect(left, top, left + image.Width * k, top + image.Height * k),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
        }
        using var a = middle.Snapshot();
        using var b = front.Snapshot();
        using var glowing = SKSurface.Create(info);
        glowing.Canvas.Clear(SKColors.Transparent);
        using var fluorescent = new SKPaint { BlendMode = SKBlendMode.Plus };
        fluorescent.ColorFilter = SKColorFilter.CreateColorMatrix(new[]
        {
            0.9f, -0.3f, -0.1f, 0, -0.1f,
            -0.3f, 0.8f, -0.1f, 0, -0.1f,
            0.1f, 0, 0.9f, 0, -0.05f,
            0, 0, 0, 1f, 0
        });
        glowing.Canvas.DrawImage(a, 0, 0, fluorescent);
        glowing.Canvas.DrawImage(b, 0, 0, fluorescent);
        using var lit = glowing.Snapshot();
        return (Trim(a), Trim(b), Trim(lit));
    }

    private static readonly uint[] Bright = { 0xFF5A8A, 0xB45CFF, 0xFF8A2A, 0x3FD6A0, 0x5C8CFF, 0xFFD23C, 0xE03C6E, 0x8CE04A };

    private static SKImage Model(Coral kind, int seed, float size, out float unit, out float ox, out float oy)
    {
        var rnd = new Random(seed);
        float N(float a, float b) => a + (b - a) * (float)rnd.NextDouble();
        unit = Math.Clamp(size * 3, 60, 260);
        ox = unit * 0.95f;
        oy = unit * 1.12f;
        var r = new Relief((int)(unit * 1.9f), (int)(unit * 1.3f), unit, ox, oy) { Ambient = 0.46f };
        var color = Rgb(Bright[rnd.Next(Bright.Length)]);
        var light = Mix(color, Vector3.One, 0.5f);
        var dark = color * 0.45f;
        switch (kind)
        {
            case Coral.Rock:
                Vector3 stone = Rgb(0xA08C78), moss = Rgb(0xB8628E), algae = Rgb(0x6C9A5C);
                for (var i = 0; i < 5; i++)
                {
                    var a = N(0.3f, 0.55f);
                    r.Ball(N(-0.35f, 0.35f), N(-0.32f, -0.1f), a, a * N(0.65f, 0.95f), (x, y, u, v) =>
                    {
                        var n = SmoothNoise.Fbm(x * 6, y * 6, 3, seed);
                        var c = stone * (0.62f + 0.7f * n);
                        c = Mix(c, moss, Smooth(0.56f, 0.7f, SmoothNoise.Fbm(x * 4, y * 4, 3, seed + 3)) * 0.8f);
                        return Mix(c, algae, Smooth(0.58f, 0.7f, SmoothNoise.Fbm(x * 5, y * 5, 3, seed + 8)) * 0.7f);
                    }, i * 0.04f, a * 0.8f, N(-0.4f, 0.4f), 0.05f, bump: 0.26f, seed: seed + i);
                }
                break;
            case Coral.Brain:
                r.Ball(0, -0.3f, 0.6f, 0.46f, (x, y, u, v) =>
                {
                    // Winding furrows: the contour lines of soft noise.
                    var ridge = MathF.Sin(SmoothNoise.Fbm(x * 4.2f, y * 4.2f, 2, seed) * 46);
                    return Mix(color * 0.5f, Mix(color, light, 0.6f), Smooth(-0.5f, 0.4f, ridge));
                }, 0, 0.45f, gloss: 0.15f);
                break;
            case Coral.Staghorn:
                void Branch(float x, float y, float angle, float len, float rad, int depth, float z)
                {
                    var x2 = x + MathF.Cos(angle) * len;
                    var y2 = y + MathF.Sin(angle) * len;
                    var last = depth == 0;
                    r.Tube(new[] { new Vector3(x, y, rad), new Vector3(x2, y2, rad * 0.78f) },
                        (px, py, u, v) => Mix(color * (0.8f + 0.4f * SmoothNoise.At(px * 40, py * 40, seed)), light, last ? Smooth(0.3f, 1, u) : 0.05f), z, 0.15f);
                    if (last) return;
                    var n = rnd.Next(2, 4);
                    for (var i = 0; i < n; i++)
                        Branch(x2, y2, angle + N(-0.75f, 0.75f), len * N(0.62f, 0.86f), rad * 0.74f, depth - 1, z + N(-0.04f, 0.05f));
                }
                for (var i = 0; i < 4; i++) Branch(N(-0.12f, 0.12f), 0, -MathF.PI / 2 + N(-0.8f, 0.8f), N(0.28f, 0.36f), 0.062f, 3, 0);
                break;
            case Coral.Table:
                r.Tube(new[] { new Vector3(0, 0, 0.16f), new Vector3(0.02f, -0.35f, 0.09f) }, (_, _, _, _) => dark, 0, 0.1f);
                for (var i = 0; i < 3; i++)
                {
                    var y0 = -0.32f - i * 0.17f;
                    var wide = 0.72f - i * 0.15f;
                    var cx = N(-0.12f, 0.12f);
                    r.Ball(cx, y0, wide, 0.085f, (x, y, u, v) => Mix(Mix(color, dark, Smooth(0.1f, 0.8f, v)), light, Smooth(0.75f, 1, MathF.Abs(u)) * 0.8f + 0.3f * Smooth(0.55f, 0.75f, SmoothNoise.At(x * 30, y * 60, seed))),
                        0.05f * i, 0.1f, N(-0.07f, 0.07f), 0.1f, bump: 0.25f, seed: seed + i);
                }
                break;
            case Coral.Sponge:
                var tubes = rnd.Next(4, 7);
                for (var i = 0; i < tubes; i++)
                {
                    var bx = (i - tubes / 2f) * 0.13f;
                    var tx = bx * 1.9f + N(-0.04f, 0.04f);
                    var ty = -N(0.5f, 1f);
                    var rad = N(0.08f, 0.115f);
                    var z = 0.06f * (i % 2);
                    r.Tube(new[] { new Vector3(bx, 0, rad * 0.7f), new Vector3((bx + tx) / 2, ty * 0.5f, rad * 0.9f), new Vector3(tx, ty, rad) },
                        (x, y, u, v) => Mix(dark, color, 0.35f + 0.65f * u) * (0.85f + 0.3f * SmoothNoise.At(x * 30, y * 16, seed)), z, 0.15f);
                    r.Ball(tx, ty - rad * 0.35f, rad * 0.95f, rad * 0.5f, (_, _, u, v) => u * u + v * v > 0.45f ? light : dark * 0.35f, z + rad, 0.004f, gloss: 0);
                }
                break;
            case Coral.Mushroom:
                for (var i = 0; i < 6; i++)
                {
                    var x0 = N(-0.5f, 0.5f);
                    var y0 = -N(0.16f, 0.5f);
                    var a = N(0.16f, 0.28f);
                    r.Tube(new[] { new Vector3(x0 * 0.6f, 0, a * 0.4f), new Vector3(x0, y0, a * 0.35f) }, (_, _, _, _) => dark, -0.1f + y0 * -0.1f, 0.1f);
                    r.Ball(x0, y0, a, a * 0.52f, (x, y, u, v) => Mix(color, light, Smooth(0.55f, 0.9f, u * u + v * v) + 0.6f * Smooth(0.62f, 0.75f, SmoothNoise.At(x * 34, y * 44, seed))),
                        0.02f * i - y0 * 0.1f, 0.12f, N(-0.2f, 0.2f), 0.25f, bump: 0.12f, seed: seed + i);
                }
                break;
            case Coral.Finger:
                for (var i = 0; i < 13; i++)
                {
                    var t = i / 12f;
                    var angle = -MathF.PI / 2 + (t - 0.5f) * 2.1f + N(-0.1f, 0.1f);
                    var len = N(0.45f, 0.85f) * (1 - MathF.Abs(t - 0.5f) * 0.5f);
                    var x1 = (t - 0.5f) * 0.4f;
                    r.Tube(new[] { new Vector3(x1, 0, 0.05f), new Vector3(x1 + MathF.Cos(angle) * len * 0.5f, MathF.Sin(angle) * len * 0.55f, 0.068f), new Vector3(x1 + MathF.Cos(angle) * len, MathF.Sin(angle) * len, 0.058f) },
                        (x, y, u, v) => Mix(Mix(dark, color, 0.3f + u), light, Smooth(0.8f, 1, u) + 0.5f * Smooth(0.68f, 0.8f, SmoothNoise.At(x * 36, y * 36, seed))), N(0, 0.1f), 0.25f);
                }
                break;
        }
        return r.ToImage();
    }

    /// <summary>A gorgonian: one plane of ever finer branches. Its foot is at (0, 0), its unit the height.</summary>
    private Skin FanSkin(int variant)
    {
        var color = Rgb(variant switch { 0 => 0xE0245Cu, 1 => 0xFF7A1Eu, 2 => 0xA040E8u, _ => 0xFFC02Au });
        const float unit = 240;
        var r = new Relief((int)(unit * 1.2f), (int)(unit * 1.08f), unit, unit * 0.6f, unit * 1.04f) { Ambient = 0.55f, Shadow = 0.2f };
        void Grow(float x, float y, float angle, float len, float rad, int depth)
        {
            var x2 = x + MathF.Cos(angle) * len;
            var y2 = y + MathF.Sin(angle) * len;
            r.Tube(new[] { new Vector3(x, y, rad), new Vector3(x2, y2, rad * 0.8f) }, (_, _, _, _) => Mix(color, Vector3.One, 0.06f * (7 - depth)), 0, 0.1f);
            if (depth == 0) return;
            Grow(x2, y2, angle - Next(0.16f, 0.42f), len * Next(0.78f, 0.92f), rad * 0.76f, depth - 1);
            Grow(x2, y2, angle + Next(0.16f, 0.42f), len * Next(0.78f, 0.92f), rad * 0.76f, depth - 1);
        }
        Grow(0, 0, -MathF.PI / 2, 0.19f, 0.03f, 6);
        var skin = new Skin(r, -0.6f, -1.04f, 0.6f, 0.04f, 16);
        _own.Add(skin);
        return skin;
    }

    private static Layer Trim(SKImage image)
    {
        using var all = SKBitmap.FromImage(image);
        var px = MemoryMarshal.Cast<byte, uint>(all.GetPixelSpan());
        int left = all.Width, top = all.Height, right = 0, bottom = 0;
        for (var y = 0; y < all.Height; y++)
        {
            var row = px.Slice(y * all.Width, all.Width);
            var first = row.IndexOfAnyExcept(0u);
            if (first < 0) continue;
            left = Math.Min(left, first);
            right = Math.Max(right, row.LastIndexOfAnyExcept(0u) + 1);
            top = Math.Min(top, y);
            bottom = y + 1;
        }
        if (right <= left) (left, top, right, bottom) = (0, 0, 1, 1);
        var part = new SKBitmap(new SKImageInfo(right - left, bottom - top, all.ColorType, all.AlphaType));
        using (part)
        {
            for (var y = top; y < bottom; y++)
                px.Slice(y * all.Width + left, right - left).CopyTo(MemoryMarshal.Cast<byte, uint>(part.GetPixelSpan())[((y - top) * part.Width)..]);
            return new Layer(SKImage.FromBitmap(part), left, top);
        }
    }

    public void Dispose()
    {
        Water.Dispose();
        Middle.Dispose();
        Front.Dispose();
        Glowing.Dispose();
        foreach (var s in _own) s.Dispose();
    }
}
