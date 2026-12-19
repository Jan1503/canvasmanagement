using System.Numerics;
using CanvasManagement.Interfaces;
using SkiaSharp;
using static CanvasManagement.Interfaces.Relief;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>
///     A modelled animal in the sizes it is needed: the sprite is drawn bent, and drawn much smaller than it is
///     stored it would flicker. Fish look left here: x runs from the nose (0) to the tail root (1), y downwards.
/// </summary>
internal sealed class Skin : IDisposable
{
    private readonly List<(SKImage Image, SKPaint Paint)> _levels = new();

    /// <summary>What the picture covers, in body lengths.</summary>
    public readonly float Left, Top, Right, Bottom;

    public Skin(Relief relief, float left, float top, float right, float bottom, int smallest)
    {
        Left = left;
        Top = top;
        Right = right;
        Bottom = bottom;
        var image = relief.ToImage();
        while (true)
        {
            _levels.Add((image, new SKPaint
            {
                IsAntialias = true,
                Shader = image.ToShader(SKShaderTileMode.Clamp, SKShaderTileMode.Clamp, new SKSamplingOptions(SKFilterMode.Linear))
            }));
            var w = (int)(image.Width / 1.3f);
            if (w < smallest) break;
            image = Shrink(image, w, Math.Max(2, (int)(image.Height / 1.3f)));
        }
    }

    public float Width => Right - Left;

    /// <summary>The picture that is just big enough for <paramref name="width"/> pixels.</summary>
    public (SKImage Image, SKPaint Paint) For(float width)
    {
        for (var i = _levels.Count - 1; i >= 0; i--)
            if (_levels[i].Image.Width >= width) return _levels[i];
        return _levels[0];
    }

    public void Draw(SKCanvas c, float unit, SKPaint? paint = null)
    {
        c.DrawImage(For(Width * unit * Scale(c)).Image, new SKRect(Left * unit, Top * unit, Right * unit, Bottom * unit),
            new SKSamplingOptions(SKFilterMode.Linear), paint);
    }

    private static float Scale(SKCanvas c)
    {
        var m = c.TotalMatrix;
        return MathF.Sqrt(m.ScaleX * m.ScaleX + m.SkewY * m.SkewY);
    }

    public void Dispose()
    {
        foreach (var (image, paint) in _levels)
        {
            paint.Shader?.Dispose();
            paint.Dispose();
            image.Dispose();
        }
        _levels.Clear();
    }
}

internal enum Species
{
    Clownfish, BlueTang, YellowTang, MoorishIdol, EmperorAngelfish, Butterflyfish, RoyalGramma, Pufferfish, Chromis, Anthias
}

/// <summary>Models every animal of the reef. Colours and markings follow the real ones.</summary>
internal static class Skins
{
    private static Vector2 P(float x, float y) => new(x, y);

    private static Vector2[] Pts(params float[] xy)
    {
        var p = new Vector2[xy.Length / 2];
        for (var i = 0; i < p.Length; i++) p[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
        return p;
    }

    private static Vector3 Scales(Vector3 c, float x, float y, float amount)
    {
        // Rows of overlapping arcs; the bigger ones still show on the wall as a shimmer.
        const float n = 26;
        var row = MathF.Floor(y * n);
        var fx = x * n * 0.8f + (((int)row & 1) == 0 ? 0 : 0.5f);
        var dx = fx - MathF.Floor(fx) - 0.5f;
        var dy = y * n - row;
        var arc = MathF.Sqrt(dx * dx * 1.6f + dy * dy);
        return c * (1 - amount * Smooth(0.75f, 1.05f, arc));
    }

    private static void Eye(Relief r, float x, float y, float size, Vector3 iris, float z = 0.5f)
    {
        r.Ball(x, y, size * 1.18f, size * 1.18f, (_, _, _, _) => iris * 0.35f, z, size * 0.1f, gloss: 0);
        r.Ball(x, y, size, size, (_, _, u, v) => u * u + v * v < 0.36f ? new Vector3(0.02f) : iris, z + 0.01f, size * 0.3f, gloss: 0.4f);
        r.Ball(x + size * 0.32f, y - size * 0.36f, size * 0.3f, size * 0.3f, (_, _, _, _) => Vector3.One, z + 0.05f, 0.01f, gloss: 0, glow: 1);
    }

    private static void Fin(Relief r, Vector3 color, Vector3 edge, float edgeWidth, float rayX, float rayY, float rays,
        float alpha, params float[] xy)
    {
        var pts = Pts(xy);
        using var path = Outline(pts);
        if (edgeWidth > 0)
        {
            r.Plate(path, (_, _, _, _) => edge, 0, rays, rayX, rayY, alpha: alpha, gloss: 0.2f);
            using var inner = new SKPath();
            var b = path.Bounds;
            // Towards the ray origin everything is fin, at the far side the edge shows.
            var m = SKMatrix.CreateScale(1 - edgeWidth / MathF.Max(0.05f, b.Width), 1 - edgeWidth / MathF.Max(0.05f, b.Height), rayX, rayY);
            path.Transform(m, inner);
            r.Plate(inner, (_, _, d, a) => color * (0.86f + 0.14f * MathF.Sin(a * rays)), 0.002f, rays, rayX, rayY, alpha: alpha, gloss: 0.2f);
        }
        else
            r.Plate(path, (_, _, d, a) => color * (0.86f + 0.14f * MathF.Sin(a * rays)), 0, rays, rayX, rayY, alpha: alpha, gloss: 0.2f);
    }

    public static Skin Fish(Species species)
    {
        const float unit = 190, left = -0.08f, right = 1.42f, top = -0.62f, bottom = 0.5f;
        var r = new Relief((int)((right - left) * unit), (int)((bottom - top) * unit), unit, -left * unit, -top * unit)
        {
            Ambient = 0.5f
        };
        switch (species)
        {
            case Species.Clownfish: Clownfish(r); break;
            case Species.BlueTang: BlueTang(r); break;
            case Species.YellowTang: YellowTang(r); break;
            case Species.MoorishIdol: MoorishIdol(r); break;
            case Species.EmperorAngelfish: Emperor(r); break;
            case Species.Butterflyfish: Butterfly(r); break;
            case Species.RoyalGramma: Gramma(r); break;
            case Species.Pufferfish: Puffer(r); break;
            case Species.Chromis: Small(r, Rgb(0x3FD8D0), Rgb(0xC9FFF0), Rgb(0x59D7FF)); break;
            default: Small(r, Rgb(0xFF7A3C), Rgb(0xFFC27A), Rgb(0xFF5CA8)); break;
        }
        return new Skin(r, left, top, right, bottom, 12);
    }

    private static void Clownfish(Relief r)
    {
        Vector3 orange = Rgb(0xFF7410), deep = Rgb(0xE24A00), black = Rgb(0x140A08), white = Rgb(0xFDFBF4);
        Fin(r, orange, black, 0.05f, 0.92f, 0, 16, 1, 0.95f, -0.07f, 0.95f, -0.07f, 1.1f, -0.16f, 1.25f, -0.14f, 1.3f, 0, 1.25f, 0.14f, 1.1f, 0.16f, 0.95f, 0.07f, 0.95f, 0.07f);
        Fin(r, orange, black, 0.035f, 0.55f, 0.1f, 22, 1, 0.26f, -0.16f, 0.26f, -0.16f, 0.36f, -0.31f, 0.48f, -0.3f, 0.57f, -0.25f, 0.7f, -0.32f, 0.83f, -0.25f, 0.88f, -0.08f, 0.88f, -0.08f);
        Fin(r, orange, black, 0.035f, 0.65f, 0, 22, 1, 0.6f, 0.15f, 0.6f, 0.15f, 0.7f, 0.31f, 0.82f, 0.25f, 0.87f, 0.08f, 0.87f, 0.08f);
        Fin(r, orange, black, 0.04f, 0.34f, 0.1f, 20, 1, 0.3f, 0.17f, 0.3f, 0.17f, 0.38f, 0.36f, 0.5f, 0.32f, 0.48f, 0.18f, 0.48f, 0.18f);
        r.Body(1, Pts(0, 0, 0.02f, 0.05f, 0.08f, 0.12f, 0.2f, 0.19f, 0.4f, 0.23f, 0.6f, 0.2f, 0.82f, 0.11f, 1, 0.08f),
            Pts(0, 0, 0.02f, 0.045f, 0.08f, 0.11f, 0.2f, 0.18f, 0.4f, 0.22f, 0.6f, 0.19f, 0.82f, 0.11f, 1, 0.08f),
            (x, y, u, v) =>
            {
                var c = Scales(Mix(orange, deep, Smooth(0.1f, 0.9f, -v) * 0.55f), x, y, 0.12f);
                float b1 = u - 0.29f - 0.05f * (1 - v * v), b2 = u - 0.585f + 0.06f * MathF.Max(0, 1 - 5 * v * v), b3 = u - 0.93f;
                var d = MathF.Min(MathF.Abs(b1) - 0.055f, MathF.Min(MathF.Abs(b2) - 0.062f, MathF.Abs(b3) - 0.03f));
                return d < 0 ? white : d < 0.022f ? black : c;
            }, 0.55f);
        Fin(r, orange, black, 0.035f, 0.4f, 0.06f, 18, 0.95f, 0.4f, 0.02f, 0.4f, 0.02f, 0.5f, -0.03f, 0.57f, 0.05f, 0.5f, 0.14f, 0.4f, 0.1f, 0.4f, 0.1f);
        Eye(r, 0.135f, -0.045f, 0.042f, Rgb(0xC8641E));
    }

    private static void BlueTang(Relief r)
    {
        Vector3 blue = Rgb(0x1E50F0), bright = Rgb(0x3C86FF), black = Rgb(0x05071A), yellow = Rgb(0xFFD91A);
        Fin(r, yellow, black, 0.02f, 0.9f, 0, 14, 1, 0.94f, -0.05f, 0.94f, -0.05f, 1.12f, -0.2f, 1.34f, -0.27f, 1.34f, -0.27f, 1.2f, -0.08f, 1.18f, 0.05f, 1.34f, 0.25f, 1.34f, 0.25f, 1.12f, 0.19f, 0.94f, 0.05f, 0.94f, 0.05f);
        Fin(r, blue, black, 0.03f, 0.55f, 0.35f, 60, 1, 0.2f, -0.2f, 0.2f, -0.2f, 0.4f, -0.36f, 0.65f, -0.34f, 0.88f, -0.2f, 0.92f, -0.05f, 0.92f, -0.05f);
        Fin(r, blue, black, 0.03f, 0.55f, -0.35f, 60, 1, 0.42f, 0.25f, 0.42f, 0.25f, 0.55f, 0.34f, 0.72f, 0.31f, 0.88f, 0.19f, 0.92f, 0.05f, 0.92f, 0.05f);
        r.Body(1, Pts(0, 0, 0.03f, 0.06f, 0.1f, 0.16f, 0.22f, 0.24f, 0.45f, 0.28f, 0.68f, 0.23f, 0.88f, 0.1f, 1, 0.05f),
            Pts(0, 0.01f, 0.03f, 0.05f, 0.1f, 0.12f, 0.25f, 0.22f, 0.45f, 0.27f, 0.68f, 0.22f, 0.88f, 0.1f, 1, 0.05f),
            (x, y, u, v) =>
            {
                var c = Scales(Mix(bright, blue, Smooth(-0.2f, 0.9f, MathF.Abs(v))), x, y, 0.1f);
                // The black palette: from the eye along the back to the tail, with a blue island in it.
                var island = MathF.Pow((u - 0.47f) / 0.2f, 2) + MathF.Pow((v + 0.12f) / 0.3f, 2);
                var dark = u > 0.12f && v < 0.34f - 1.1f * MathF.Pow(u - 0.5f, 2) * 3 && v > -0.86f && island > 1;
                var tail = u > 0.84f && MathF.Abs(v) < (u - 0.8f) * 5;
                if (tail) return yellow;
                return dark ? black : c;
            }, 0.4f);
        Fin(r, yellow, yellow, 0, 0.27f, 0.06f, 16, 0.92f, 0.28f, 0.03f, 0.28f, 0.03f, 0.42f, 0.02f, 0.45f, 0.11f, 0.33f, 0.14f, 0.28f, 0.09f, 0.28f, 0.09f);
        Eye(r, 0.115f, -0.07f, 0.036f, Rgb(0xE8B04A));
    }

    private static void YellowTang(Relief r)
    {
        Vector3 yellow = Rgb(0xFFDE14), deep = Rgb(0xF0A800);
        Fin(r, yellow, deep, 0.02f, 0.9f, 0, 14, 1, 0.94f, -0.05f, 0.94f, -0.05f, 1.15f, -0.17f, 1.28f, -0.23f, 1.28f, -0.23f, 1.2f, -0.05f, 1.2f, 0.05f, 1.28f, 0.22f, 1.28f, 0.22f, 1.15f, 0.16f, 0.94f, 0.05f, 0.94f, 0.05f);
        Fin(r, yellow, deep, 0.03f, 0.5f, 0.4f, 70, 1, 0.22f, -0.22f, 0.22f, -0.22f, 0.36f, -0.45f, 0.6f, -0.5f, 0.82f, -0.38f, 0.93f, -0.05f, 0.93f, -0.05f);
        Fin(r, yellow, deep, 0.03f, 0.5f, -0.4f, 70, 1, 0.4f, 0.28f, 0.4f, 0.28f, 0.55f, 0.46f, 0.72f, 0.43f, 0.86f, 0.28f, 0.93f, 0.05f, 0.93f, 0.05f);
        r.Body(1, Pts(0, 0, 0.04f, 0.035f, 0.11f, 0.11f, 0.22f, 0.25f, 0.42f, 0.34f, 0.65f, 0.29f, 0.86f, 0.12f, 1, 0.045f),
            Pts(0, 0.02f, 0.04f, 0.045f, 0.11f, 0.09f, 0.24f, 0.22f, 0.42f, 0.32f, 0.65f, 0.28f, 0.86f, 0.12f, 1, 0.045f),
            (x, y, u, v) => u > 0.9f && MathF.Abs(v) < 0.3f ? Rgb(0xFFFFE8) : Scales(Mix(yellow, deep, Smooth(0.3f, 1f, MathF.Abs(v))), x, y, 0.09f), 0.32f);
        Fin(r, deep, deep, 0, 0.27f, 0.04f, 16, 0.9f, 0.28f, 0.02f, 0.28f, 0.02f, 0.4f, -0.02f, 0.44f, 0.07f, 0.33f, 0.12f, 0.28f, 0.08f, 0.28f, 0.08f);
        Eye(r, 0.15f, -0.07f, 0.034f, Rgb(0xD8B060));
    }

    private static void MoorishIdol(Relief r)
    {
        Vector3 white = Rgb(0xFFF8DC), yellow = Rgb(0xFFD61E), black = Rgb(0x0B0A10);
        // The long pennant of the back fin.
        r.Tube(new[] { new Vector3(0.42f, -0.3f, 0.035f), new Vector3(0.55f, -0.46f, 0.022f), new Vector3(0.78f, -0.56f, 0.015f), new Vector3(1.08f, -0.56f, 0.01f), new Vector3(1.36f, -0.48f, 0.006f) },
            (_, _, _, _) => white, 0, 0.1f);
        Fin(r, black, white, 0.02f, 0.9f, 0, 14, 1, 0.94f, -0.05f, 0.94f, -0.05f, 1.12f, -0.15f, 1.24f, -0.18f, 1.24f, -0.18f, 1.2f, 0, 1.24f, 0.18f, 1.24f, 0.18f, 1.12f, 0.15f, 0.94f, 0.05f, 0.94f, 0.05f);
        Fin(r, yellow, black, 0.03f, 0.5f, 0.4f, 70, 1, 0.3f, -0.26f, 0.3f, -0.26f, 0.45f, -0.46f, 0.66f, -0.4f, 0.86f, -0.28f, 0.94f, -0.05f, 0.94f, -0.05f);
        Fin(r, black, white, 0.02f, 0.5f, -0.4f, 70, 1, 0.45f, 0.28f, 0.45f, 0.28f, 0.6f, 0.45f, 0.75f, 0.38f, 0.88f, 0.24f, 0.94f, 0.05f, 0.94f, 0.05f);
        r.Body(1, Pts(0, 0, 0.03f, 0.028f, 0.12f, 0.055f, 0.2f, 0.17f, 0.32f, 0.31f, 0.48f, 0.36f, 0.7f, 0.26f, 0.88f, 0.1f, 1, 0.05f),
            Pts(0, 0.01f, 0.03f, 0.035f, 0.12f, 0.06f, 0.2f, 0.14f, 0.34f, 0.27f, 0.5f, 0.32f, 0.7f, 0.25f, 0.88f, 0.1f, 1, 0.05f),
            (x, y, u, v) =>
            {
                var bow = 0.03f * (1 - v * v);
                if (u < 0.035f) return black;
                if (u > 0.06f && u < 0.125f && v < 0.05f) return Rgb(0xFF8A1E);
                if (u + bow > 0.2f && u + bow < 0.37f) return black;
                if (u - bow > 0.66f && u - bow < 0.86f) return black;
                if (u > 0.95f) return black;
                return Mix(white, yellow, Smooth(0.45f, 0.64f, u));
            }, 0.28f);
        Eye(r, 0.235f, -0.06f, 0.034f, Rgb(0xB0502A));
    }

    private static void Emperor(Relief r)
    {
        Vector3 blue = Rgb(0x2036C8), yellow = Rgb(0xFFE13A), mask = Rgb(0x0A1038), pale = Rgb(0x9FD8FF), orange = Rgb(0xFFA21C);
        Fin(r, orange, yellow, 0.02f, 0.88f, 0, 16, 1, 0.93f, -0.08f, 0.93f, -0.08f, 1.08f, -0.17f, 1.24f, -0.15f, 1.28f, 0, 1.24f, 0.15f, 1.08f, 0.17f, 0.93f, 0.08f, 0.93f, 0.08f);
        Fin(r, Rgb(0x3458E0), yellow, 0.025f, 0.5f, 0.4f, 70, 1, 0.26f, -0.26f, 0.26f, -0.26f, 0.45f, -0.42f, 0.7f, -0.42f, 0.98f, -0.3f, 1.02f, -0.22f, 0.93f, -0.07f, 0.93f, -0.07f);
        Fin(r, mask, Rgb(0x3F7CFF), 0.025f, 0.5f, -0.4f, 70, 1, 0.42f, 0.28f, 0.42f, 0.28f, 0.6f, 0.42f, 0.8f, 0.37f, 0.97f, 0.24f, 0.93f, 0.07f, 0.93f, 0.07f);
        r.Body(1, Pts(0, 0, 0.03f, 0.06f, 0.1f, 0.14f, 0.24f, 0.26f, 0.45f, 0.31f, 0.68f, 0.27f, 0.88f, 0.14f, 1, 0.08f),
            Pts(0, 0.01f, 0.03f, 0.06f, 0.1f, 0.13f, 0.25f, 0.25f, 0.45f, 0.31f, 0.68f, 0.27f, 0.88f, 0.14f, 1, 0.08f),
            (x, y, u, v) =>
            {
                if (u < 0.085f) return Mix(Rgb(0xC9D6E8), pale, v);
                if (u < 0.2f + 0.03f * v) return MathF.Abs(u - 0.195f) < 0.012f ? Rgb(0x4FB0FF) : u < 0.1f ? Rgb(0x4FB0FF) : mask;
                if (u < 0.3f - 0.06f * v && v > -0.4f) return u > 0.285f - 0.06f * v ? Rgb(0x4FB0FF) : mask;
                var stripe = MathF.Sin((y * 1.0f + (u - 0.3f) * 0.22f) * 62);
                return Mix(blue, yellow, Smooth(-0.15f, 0.35f, stripe));
            }, 0.36f);
        Fin(r, mask, mask, 0, 0.3f, 0.06f, 16, 0.9f, 0.31f, 0.02f, 0.31f, 0.02f, 0.43f, 0.02f, 0.46f, 0.11f, 0.36f, 0.16f, 0.31f, 0.1f, 0.31f, 0.1f);
        Eye(r, 0.145f, -0.055f, 0.036f, Rgb(0xE8A030));
    }

    private static void Butterfly(Relief r)
    {
        Vector3 yellow = Rgb(0xFFE02A), white = Rgb(0xFFFBEA), black = Rgb(0x15121A);
        Fin(r, yellow, white, 0.025f, 0.9f, 0, 14, 1, 0.94f, -0.05f, 0.94f, -0.05f, 1.1f, -0.14f, 1.22f, -0.14f, 1.22f, 0.14f, 1.1f, 0.14f, 0.94f, 0.05f, 0.94f, 0.05f);
        Fin(r, yellow, black, 0.02f, 0.5f, 0.4f, 70, 1, 0.25f, -0.26f, 0.25f, -0.26f, 0.45f, -0.41f, 0.7f, -0.42f, 0.9f, -0.28f, 0.94f, -0.05f, 0.94f, -0.05f);
        Fin(r, yellow, white, 0.02f, 0.5f, -0.4f, 70, 1, 0.42f, 0.29f, 0.42f, 0.29f, 0.58f, 0.41f, 0.76f, 0.39f, 0.9f, 0.26f, 0.94f, 0.05f, 0.94f, 0.05f);
        r.Body(1, Pts(0, 0, 0.04f, 0.02f, 0.11f, 0.07f, 0.2f, 0.21f, 0.4f, 0.32f, 0.64f, 0.29f, 0.86f, 0.12f, 1, 0.055f),
            Pts(0, 0.01f, 0.04f, 0.028f, 0.11f, 0.07f, 0.22f, 0.2f, 0.42f, 0.31f, 0.64f, 0.28f, 0.86f, 0.12f, 1, 0.055f),
            (x, y, u, v) =>
            {
                if (MathF.Abs(u - 0.175f - 0.02f * v) < 0.035f) return black; // hides the eye
                var spot = MathF.Pow((u - 0.72f) / 0.085f, 2) + MathF.Pow((y + 0.13f) / 0.07f, 2);
                if (spot < 1) return black;
                if (spot < 1.6f) return white;
                var c = Mix(white, yellow, Smooth(0.35f, 0.75f, u - 0.25f * v));
                var line = MathF.Sin((u + MathF.Abs(v) * 0.16f) * 56);
                return line > 0.72f && u > 0.26f && u < 0.64f ? Mix(c, Rgb(0x6A7088), 0.6f) : c;
            }, 0.28f);
        Eye(r, 0.17f, -0.05f, 0.03f, Rgb(0x605040));
    }

    private static void Gramma(Relief r)
    {
        Vector3 purple = Rgb(0xA81EE0), yellow = Rgb(0xFFCB10);
        Fin(r, yellow, yellow, 0, 0.9f, 0, 16, 1, 0.94f, -0.05f, 0.94f, -0.05f, 1.12f, -0.14f, 1.3f, -0.15f, 1.3f, -0.15f, 1.22f, 0, 1.3f, 0.15f, 1.3f, 0.15f, 1.12f, 0.14f, 0.94f, 0.05f, 0.94f, 0.05f);
        Fin(r, Rgb(0xC03CE8), Rgb(0xFFB020), 0.015f, 0.5f, 0.4f, 60, 1, 0.26f, -0.13f, 0.26f, -0.13f, 0.4f, -0.24f, 0.66f, -0.25f, 0.88f, -0.22f, 0.9f, -0.06f, 0.9f, -0.06f);
        Fin(r, yellow, purple, 0.015f, 0.6f, -0.2f, 40, 1, 0.56f, 0.13f, 0.56f, 0.13f, 0.7f, 0.24f, 0.88f, 0.2f, 0.9f, 0.05f, 0.9f, 0.05f);
        Fin(r, purple, purple, 0, 0.32f, 0.05f, 18, 1, 0.3f, 0.13f, 0.3f, 0.13f, 0.42f, 0.28f, 0.6f, 0.33f, 0.46f, 0.16f, 0.46f, 0.16f);
        r.Body(1, Pts(0, 0, 0.03f, 0.05f, 0.1f, 0.1f, 0.25f, 0.155f, 0.45f, 0.165f, 0.7f, 0.12f, 0.9f, 0.07f, 1, 0.055f),
            Pts(0, 0.01f, 0.03f, 0.05f, 0.1f, 0.09f, 0.25f, 0.14f, 0.45f, 0.15f, 0.7f, 0.115f, 0.9f, 0.07f, 1, 0.055f),
            (x, y, u, v) =>
            {
                var edge = 0.52f + 0.14f * (SmoothNoise.At(u * 30, v * 7, 3) - 0.5f) * 2;
                return Scales(u < edge ? purple : yellow, x, y, 0.12f);
            }, 0.6f);
        Eye(r, 0.12f, -0.03f, 0.036f, Rgb(0x80D0FF));
    }

    private static void Puffer(Relief r)
    {
        Vector3 back = Rgb(0xC98A35), belly = Rgb(0xFFF6E0), spot = Rgb(0x4A2A14), fin = Rgb(0xE8B868);
        Fin(r, fin, spot, 0.02f, 0.92f, 0, 12, 1, 0.95f, -0.05f, 0.95f, -0.05f, 1.1f, -0.11f, 1.24f, -0.1f, 1.27f, 0, 1.24f, 0.1f, 1.1f, 0.11f, 0.95f, 0.05f, 0.95f, 0.05f);
        Fin(r, fin, fin, 0, 0.78f, 0, 18, 1, 0.72f, -0.15f, 0.72f, -0.15f, 0.8f, -0.31f, 0.91f, -0.27f, 0.85f, -0.09f, 0.85f, -0.09f);
        Fin(r, fin, fin, 0, 0.78f, 0, 18, 1, 0.74f, 0.15f, 0.74f, 0.15f, 0.82f, 0.28f, 0.91f, 0.23f, 0.86f, 0.08f, 0.86f, 0.08f);
        r.Body(1, Pts(0, 0.03f, 0.02f, 0.075f, 0.08f, 0.13f, 0.2f, 0.225f, 0.4f, 0.27f, 0.6f, 0.23f, 0.82f, 0.1f, 1, 0.05f),
            Pts(0, 0.03f, 0.02f, 0.06f, 0.08f, 0.12f, 0.2f, 0.25f, 0.42f, 0.34f, 0.62f, 0.27f, 0.82f, 0.1f, 1, 0.05f),
            (x, y, u, v) =>
            {
                var c = Mix(back, belly, Smooth(-0.05f, 0.45f, v));
                var n = SmoothNoise.At(x * 15, y * 15, 11);
                if (v < 0.25f && n > 0.62f) c = Mix(c, spot, Smooth(0.62f, 0.7f, n));
                if (u < 0.035f && MathF.Abs(v) < 0.5f) c = Rgb(0xF2CFA0);
                return c;
            }, 0.7f, 0.35f);
        // Short spines, seen as a fringe.
        for (var i = 0; i < 26; i++)
        {
            var u = 0.2f + (i % 13) * 0.043f;
            var below = i >= 13;
            var y = below ? 0.2f + 0.14f * MathF.Sin((u - 0.1f) * 4.2f) : -0.14f - 0.13f * MathF.Sin((u - 0.1f) * 4.2f);
            r.Tube(new[] { new Vector3(u, y * 0.95f, 0.012f), new Vector3(u + 0.025f, y + (below ? 0.035f : -0.035f), 0.003f) },
                (_, _, _, _) => below ? belly : back, 0.02f, 0);
        }
        Fin(r, fin, fin, 0, 0.36f, 0.03f, 20, 0.95f, 0.36f, -0.05f, 0.36f, -0.05f, 0.47f, -0.11f, 0.53f, 0, 0.47f, 0.1f, 0.36f, 0.08f, 0.36f, 0.08f);
        Eye(r, 0.15f, -0.085f, 0.062f, Rgb(0xFFE9A0));
    }

    private static void Small(Relief r, Vector3 back, Vector3 belly, Vector3 fin)
    {
        Fin(r, fin, fin, 0, 0.9f, 0, 12, 0.95f, 0.94f, -0.05f, 0.94f, -0.05f, 1.15f, -0.19f, 1.38f, -0.25f, 1.38f, -0.25f, 1.16f, 0, 1.38f, 0.25f, 1.38f, 0.25f, 1.15f, 0.19f, 0.94f, 0.05f, 0.94f, 0.05f);
        Fin(r, fin, fin, 0, 0.5f, 0.3f, 40, 0.95f, 0.28f, -0.15f, 0.28f, -0.15f, 0.42f, -0.27f, 0.62f, -0.2f, 0.8f, -0.1f, 0.8f, -0.1f);
        Fin(r, fin, fin, 0, 0.6f, -0.2f, 40, 0.95f, 0.5f, 0.14f, 0.5f, 0.14f, 0.62f, 0.24f, 0.8f, 0.1f, 0.8f, 0.1f);
        r.Body(1, Pts(0, 0, 0.04f, 0.06f, 0.15f, 0.13f, 0.38f, 0.185f, 0.6f, 0.15f, 0.85f, 0.07f, 1, 0.05f),
            Pts(0, 0, 0.04f, 0.055f, 0.15f, 0.12f, 0.38f, 0.175f, 0.6f, 0.14f, 0.85f, 0.07f, 1, 0.05f),
            (x, y, u, v) => Scales(Mix(back, belly, Smooth(-0.1f, 0.7f, v)), x, y, 0.1f), 0.5f, 0.7f);
        Eye(r, 0.13f, -0.03f, 0.05f, Rgb(0xE8F4FF));
    }

    /// <summary>A blacktip reef shark: bronze grey above, white below, a pale band on the flank, black fin tips.</summary>
    public static Skin Shark()
    {
        const float unit = 420, left = -0.03f, right = 1.36f, top = -0.34f, bottom = 0.3f;
        var r = new Relief((int)((right - left) * unit), (int)((bottom - top) * unit), unit, -left * unit, -top * unit) { Ambient = 0.46f };
        Vector3 grey = Rgb(0x8797A2), dark = Rgb(0x62727E), white = Rgb(0xF2F6F4), black = Rgb(0x14181C);

        void Tipped(float tipX, float tipY, float reach, float z, Vector3 color, params float[] xy)
        {
            using var path = Outline(Pts(xy));
            r.Plate(path, (x, y, _, _) =>
            {
                var d = MathF.Sqrt((x - tipX) * (x - tipX) + (y - tipY) * (y - tipY));
                return Mix(black, color, Smooth(reach * 0.75f, reach * 1.15f, d));
            }, z, gloss: 0.15f);
        }

        // tail: the upper lobe is the long one
        Tipped(1.325f, -0.3f, 0.075f, 0, dark, 0.96f, -0.035f, 0.96f, -0.035f, 1.1f, -0.11f, 1.325f, -0.305f, 1.325f, -0.305f, 1.26f, -0.14f, 1.14f, -0.015f, 1.13f, 0.03f, 1.2f, 0.165f, 1.2f, 0.165f, 1.07f, 0.1f, 0.96f, 0.035f, 0.96f, 0.035f);
        // far pectoral, mostly hidden
        Tipped(0.47f, 0.2f, 0.06f, 0, dark * 0.75f, 0.31f, 0.06f, 0.31f, 0.06f, 0.4f, 0.14f, 0.48f, 0.205f, 0.48f, 0.205f, 0.45f, 0.12f, 0.43f, 0.06f, 0.43f, 0.06f);
        // back fins, belly fins
        Tipped(0.525f, -0.255f, 0.075f, 0, dark, 0.39f, -0.1f, 0.39f, -0.1f, 0.455f, -0.2f, 0.525f, -0.262f, 0.525f, -0.262f, 0.515f, -0.17f, 0.555f, -0.085f, 0.555f, -0.085f);
        Tipped(0.86f, -0.095f, 0.028f, 0, dark, 0.79f, -0.045f, 0.79f, -0.045f, 0.83f, -0.085f, 0.865f, -0.1f, 0.865f, -0.1f, 0.865f, -0.065f, 0.89f, -0.04f, 0.89f, -0.04f);
        Tipped(0.725f, 0.14f, 0.035f, 0, grey, 0.63f, 0.06f, 0.63f, 0.06f, 0.68f, 0.115f, 0.73f, 0.145f, 0.73f, 0.145f, 0.725f, 0.09f, 0.74f, 0.05f, 0.74f, 0.05f);
        Tipped(0.88f, 0.1f, 0.03f, 0, grey, 0.8f, 0.04f, 0.8f, 0.04f, 0.845f, 0.085f, 0.885f, 0.105f, 0.885f, 0.105f, 0.88f, 0.065f, 0.9f, 0.035f, 0.9f, 0.035f);

        r.Body(1, Pts(0, 0.012f, 0.02f, 0.032f, 0.08f, 0.058f, 0.18f, 0.086f, 0.32f, 0.108f, 0.45f, 0.11f, 0.6f, 0.092f, 0.78f, 0.054f, 0.92f, 0.034f, 1, 0.034f),
            Pts(0, 0.012f, 0.02f, 0.024f, 0.08f, 0.046f, 0.18f, 0.074f, 0.32f, 0.1f, 0.45f, 0.1f, 0.6f, 0.08f, 0.78f, 0.046f, 0.92f, 0.03f, 1, 0.034f),
            (x, y, u, v) =>
            {
                var wave = 0.06f * SmoothNoise.At(u * 14, 0, 4);
                var line = 0.16f + 0.1f * MathF.Sin(u * 5) + wave;
                // the pale band that runs forward into the grey
                var band = u > 0.5f && u < 0.86f ? 0.26f * (1 - MathF.Abs(u - 0.68f) / 0.18f) : 0;
                var c = Mix(Mix(dark, grey, Smooth(-0.95f, -0.1f, v)), white * (1 + 0.95f * Smooth(0.1f, 0.9f, v)), Smooth(line - band - 0.05f, line - band + 0.1f, v));
                for (var g = 0; g < 5; g++)
                {
                    var gx = 0.232f + g * 0.02f + 0.012f * v;
                    if (v > -0.28f && v < 0.42f && MathF.Abs(u - gx) < 0.0032f) c *= 0.4f;
                }
                // the mouth: a line under the snout, turned down
                var mouth = 0.5f + 1.6f * (u - 0.062f) * (u > 0.062f ? 1 : 0);
                if (u > 0.058f && u < 0.135f && MathF.Abs(v - mouth) < 0.05f) c *= 0.28f;
                if (MathF.Abs(u - 0.03f) < 0.006f && MathF.Abs(v - 0.35f) < 0.14f) c *= 0.4f;
                return c * (0.96f + 0.08f * SmoothNoise.Fbm(x * 40, y * 40, 2, 9));
            }, 0.75f, 0.4f);
        Tipped(0.5f, 0.235f, 0.07f, 0.06f, grey, 0.3f, 0.045f, 0.3f, 0.045f, 0.36f, 0.13f, 0.505f, 0.245f, 0.505f, 0.245f, 0.455f, 0.13f, 0.425f, 0.06f, 0.425f, 0.06f);
        r.Ball(0.102f, -0.012f, 0.0135f, 0.0135f, (_, _, _, _) => Rgb(0xC8CCB8), 0.2f, 0.002f, gloss: 0);
        r.Ball(0.102f, -0.012f, 0.0098f, 0.0098f, (_, _, _, _) => new Vector3(0.01f), 0.21f, 0.004f, gloss: 0.6f);
        r.Ball(0.099f, -0.016f, 0.0035f, 0.0035f, (_, _, _, _) => Vector3.One, 0.23f, 0.001f, gloss: 0, glow: 1);
        return new Skin(r, left, top, right, bottom, 60);
    }

    /// <summary>Shell, head and hind flippers of a green turtle; the front flippers are drawn apart, they move.</summary>
    public static (Skin Body, Skin Flipper) Turtle()
    {
        const float unit = 260, left = -0.28f, right = 1.15f, top = -0.4f, bottom = 0.4f;
        var r = new Relief((int)((right - left) * unit), (int)((bottom - top) * unit), unit, -left * unit, -top * unit) { Ambient = 0.48f };
        Vector3 skin = Rgb(0x6F8A4A), pale = Rgb(0xE6DFAE), plate = Rgb(0x8A5A28), ray = Rgb(0xD8A44C), seam = Rgb(0xE8D49A);

        Vector3 Leather(float x, float y, float _, float v)
        {
            var n = Cells(x * 22, y * 22);
            return Mix(pale, skin * (0.8f + 0.4f * n.Id), Smooth(0.06f, 0.16f, n.Edge));
        }

        using (var hind = Outline(Pts(0.82f, 0.02f, 0.82f, 0.02f, 1, 0.08f, 1.12f, 0.2f, 1.1f, 0.26f, 0.94f, 0.2f, 0.8f, 0.12f, 0.8f, 0.12f)))
            r.Plate(hind, Leather, 0, gloss: 0.1f);
        r.Tube(new[] { new Vector3(0.16f, 0.03f, 0.085f), new Vector3(0.02f, -0.02f, 0.08f), new Vector3(-0.12f, -0.05f, 0.088f), new Vector3(-0.19f, -0.035f, 0.062f), new Vector3(-0.235f, -0.02f, 0.03f) },
            (x, y, u, v) => y > 0.015f ? pale : Leather(x, y, u, v), 0, 0.2f);
        // belly plate, then the dome over it
        r.Ball(0.52f, 0.1f, 0.44f, 0.11f, (_, _, _, _) => pale, 0, 0.1f, 0.05f);
        r.Ball(0.5f, 0.02f, 0.5f, 0.25f, (x, y, u, v) =>
        {
            var n = Cells(u * 3.1f + 0.2f, v * 2.1f + 0.4f);
            var rays = 0.5f + 0.5f * MathF.Sin(MathF.Atan2(n.Y, n.X) * 9 + n.Id * 6);
            var c = Mix(plate * (0.75f + 0.5f * n.Id), ray, rays * 0.6f * Smooth(0.1f, 0.5f, MathF.Sqrt(n.X * n.X + n.Y * n.Y)));
            c = Mix(seam, c, Smooth(0.025f, 0.09f, n.Edge));
            return v > 0.62f ? Mix(c, seam * 0.9f, 0.7f) : c;
        }, 0.05f, 0.24f, 0.05f, 0.45f);
        r.Ball(-0.145f, -0.065f, 0.024f, 0.024f, (_, _, _, _) => new Vector3(0.02f), 0.3f, 0.01f, gloss: 0.5f);
        r.Ball(-0.15f, -0.074f, 0.008f, 0.008f, (_, _, _, _) => Vector3.One, 0.35f, 0.001f, gloss: 0, glow: 1);

        const float fl = -0.1f, fr = 0.75f, ft = -0.16f, fb = 0.22f;
        var f = new Relief((int)((fr - fl) * unit), (int)((fb - ft) * unit), unit, -fl * unit, -ft * unit) { Ambient = 0.5f };
        using (var wing = Outline(Pts(-0.06f, -0.06f, 0.1f, -0.11f, 0.35f, -0.1f, 0.56f, 0.0f, 0.7f, 0.15f, 0.7f, 0.15f, 0.5f, 0.12f, 0.3f, 0.1f, 0.1f, 0.1f, -0.06f, 0.06f)))
            f.Plate(wing, Leather, 0.02f, gloss: 0.15f);
        return (new Skin(r, left, top, right, bottom, 40), new Skin(f, fl, ft, fr, fb, 20));
    }

    /// <summary>Distorted cells (a Voronoi pattern): distance to the next edge, a value per cell, place in the cell.</summary>
    public static (float Edge, float Id, float X, float Y) Cells(float x, float y, int seed = 0)
    {
        float d1 = 9, d2 = 9, id = 0, ox = 0, oy = 0;
        var xi = (int)MathF.Floor(x);
        var yi = (int)MathF.Floor(y);
        for (var j = -1; j <= 1; j++)
        for (var i = -1; i <= 1; i++)
        {
            var cx = xi + i + 0.5f + 0.7f * (SmoothNoise.At(xi + i, yi + j, 31 + seed) - 0.5f);
            var cy = yi + j + 0.5f + 0.7f * (SmoothNoise.At(xi + i, yi + j, 67 + seed) - 0.5f);
            var d = MathF.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
            if (d < d1)
            {
                d2 = d1;
                d1 = d;
                id = SmoothNoise.At(xi + i, yi + j, 97 + seed);
                ox = x - cx;
                oy = y - cy;
            }
            else if (d < d2) d2 = d;
        }
        return (d2 - d1, id, ox, oy);
    }

    /// <summary>A manta from above, nose to the right; drawn over a bent grid, so the wings beat.</summary>
    public static Skin Manta()
    {
        const float unit = 190, left = -0.2f, right = 1.35f, top = -0.82f, bottom = 0.82f;
        var r = new Relief((int)((right - left) * unit), (int)((bottom - top) * unit), unit, -left * unit, -top * unit) { Ambient = 0.55f, Shadow = 0.2f };
        Vector3 dark = Rgb(0x27313D), grey = Rgb(0x54667A), white = Rgb(0xE4ECF0);
        r.Tube(new[] { new Vector3(0.72f, 0, 0.03f), new Vector3(0.95f, 0.01f, 0.014f), new Vector3(1.32f, 0, 0.006f) }, (_, _, _, _) => dark, 0, 0.1f);
        foreach (var s in new[] { -1f, 1f })
        {
            r.Tube(new[] { new Vector3(0.08f, 0.13f * s, 0.045f), new Vector3(-0.04f, 0.15f * s, 0.032f), new Vector3(-0.15f, 0.11f * s, 0.018f) }, (_, _, _, _) => grey, 0.02f, 0.2f);
            using var wing = Outline(P(0.03f, 0.1f * s), P(0.1f, 0.3f * s), P(0.3f, 0.6f * s), P(0.52f, 0.8f * s), P(0.52f, 0.8f * s), P(0.52f, 0.5f * s), P(0.66f, 0.2f * s), P(0.76f, 0), P(0.76f, 0), P(0.02f, 0), P(0.02f, 0));
            r.Plate(wing, (x, y, _, _) =>
            {
                var a = MathF.Abs(y);
                var c = Mix(dark, grey, Smooth(0.5f, 0.8f, a) * 0.6f + 0.25f * SmoothNoise.Fbm(x * 9, y * 9, 3, 5));
                // the pale patches on the shoulders
                var patch = Smooth(0.2f, 0.28f, x + a * 0.1f) * (1 - Smooth(0.32f, 0.42f, x - a * 0.35f)) * Smooth(0.08f, 0.15f, a) * (1 - Smooth(0.36f, 0.5f, a));
                return Mix(c, white, patch * 0.9f);
            }, 0, gloss: 0.15f);
        }
        r.Ball(0.36f, 0, 0.36f, 0.12f, (x, y, u, v) => Mix(dark, grey, 0.35f * SmoothNoise.Fbm(x * 9, y * 9, 3, 5) + 0.2f), 0, 0.07f, gloss: 0.3f);
        return new Skin(r, left, top, right, bottom, 50);
    }

    /// <summary>A seahorse: a curled tube with rings, a crown and a snout. Unit: its height.</summary>
    public static Skin Seahorse(int variant)
    {
        const float unit = 230, left = -0.42f, right = 0.36f, top = -0.56f, bottom = 0.56f;
        var r = new Relief((int)((right - left) * unit), (int)((bottom - top) * unit), unit, -left * unit, -top * unit) { Ambient = 0.5f };
        var color = variant % 2 == 0 ? Rgb(0xFFB428) : Rgb(0xFF7A5A);
        var shade = variant % 2 == 0 ? Rgb(0xC85A10) : Rgb(0xB02C50);
        var light = Rgb(0xFFF0B0);
        using (var fin = Outline(P(-0.1f, -0.16f), P(-0.1f, -0.16f), P(-0.27f, -0.14f), P(-0.28f, -0.02f), P(-0.13f, 0.04f), P(-0.13f, 0.04f)))
            r.Plate(fin, (_, _, d, a) => Mix(light, color, 0.5f + 0.5f * MathF.Sin(a * 26)), 0, 26, 0.1f, -0.05f, alpha: 0.85f);
        var body = new List<Vector3>
        {
            new(0.06f, -0.38f, 0.075f), new(0.0f, -0.34f, 0.075f), new(-0.05f, -0.26f, 0.07f), new(-0.05f, -0.16f, 0.1f),
            new(-0.02f, -0.05f, 0.125f), new(0.0f, 0.05f, 0.115f), new(-0.03f, 0.14f, 0.08f), new(-0.07f, 0.23f, 0.055f),
            new(-0.09f, 0.32f, 0.044f), new(-0.06f, 0.41f, 0.036f), new(0.02f, 0.46f, 0.03f), new(0.1f, 0.44f, 0.025f),
            new(0.135f, 0.37f, 0.02f), new(0.1f, 0.31f, 0.016f), new(0.045f, 0.32f, 0.012f), new(0.04f, 0.365f, 0.009f)
        };
        r.Tube(body.ToArray(), (x, y, u, v) =>
        {
            var ring = MathF.Sin(u * 92);
            var c = Mix(color, shade, Smooth(0.1f, -0.9f, v) * 0.6f);
            c = Mix(c, light, Smooth(0.1f, 0.8f, v) * 0.5f * (u > 0.2f && u < 0.55f ? 1 : 0.3f));
            return c * (ring > 0.55f ? 1.18f : ring < -0.4f ? 0.72f : 0.95f);
        }, 0, 0.35f);
        r.Tube(new[] { new Vector3(0.07f, -0.36f, 0.06f), new Vector3(0.16f, -0.32f, 0.03f), new Vector3(0.27f, -0.285f, 0.024f), new Vector3(0.3f, -0.275f, 0.032f) },
            (_, _, u, _) => Mix(color, light, u * 0.5f), 0.02f);
        foreach (var (x, y) in new[] { (-0.02f, -0.5f), (0.03f, -0.53f), (0.075f, -0.5f), (-0.07f, -0.43f), (-0.125f, -0.3f) })
            r.Tube(new[] { new Vector3(0.03f + x * 0.3f, -0.4f + (y + 0.4f) * 0.4f, 0.026f), new Vector3(x, y, 0.008f) }, (_, _, u, _) => Mix(color, light, u), 0.01f);
        Eye(r, 0.085f, -0.385f, 0.027f, Rgb(0xFFE890), 0.3f);
        return new Skin(r, left, top, right, bottom, 14);
    }

    /// <summary>The crab's shell (unit: its width), one claw (from its joint at 0,0 upwards) and its movable finger.</summary>
    public static (Skin Shell, Skin Claw, Skin Finger) Crab()
    {
        Vector3 red = Rgb(0xE8401C), deep = Rgb(0x9C1C10), light = Rgb(0xFFB070), dark = Rgb(0x2A0A08);
        const float unit = 200;
        var r = new Relief((int)(1.2f * unit), (int)(0.86f * unit), unit, 0.6f * unit, 0.5f * unit) { Ambient = 0.46f };
        using (var shell = Outline(P(-0.5f, -0.1f), P(-0.5f, -0.1f), P(-0.4f, -0.22f), P(-0.2f, -0.3f), P(0, -0.32f), P(0.2f, -0.3f), P(0.4f, -0.22f), P(0.5f, -0.1f), P(0.5f, -0.1f), P(0.4f, 0.1f), P(0.22f, 0.24f), P(0, 0.27f), P(-0.22f, 0.24f), P(-0.4f, 0.1f)))
            r.Plate(shell, (_, _, _, _) => deep, 0);
        for (var i = 0; i < 4; i++) // teeth along the front edge
            foreach (var s in new[] { -1f, 1f })
                r.Ball(s * (0.28f + i * 0.067f), -0.265f + i * 0.047f, 0.04f, 0.04f, (_, _, _, _) => light, 0.02f, 0.03f);
        r.Ball(0, -0.04f, 0.47f, 0.285f, (x, y, u, v) =>
        {
            var c = Mix(red, deep, Smooth(0.2f, 1, u * u + v * v) * 0.7f);
            c = Mix(c, light, Smooth(0.62f, 0.8f, SmoothNoise.At(x * 16, y * 16, 8)) * 0.55f);
            var groove = MathF.Abs(MathF.Sqrt(u * u + (v - 0.5f) * (v - 0.5f)) - 0.62f);
            return c * (0.7f + 0.3f * Smooth(0, 0.07f, groove));
        }, 0.02f, 0.2f, gloss: 0.55f);
        // face: mouth plates, eyes on stalks
        r.Ball(0, 0.16f, 0.15f, 0.085f, (x, _, _, _) => MathF.Abs(x) < 0.01f ? dark : light, 0.1f, 0.06f);
        foreach (var s in new[] { -1f, 1f })
        {
            r.Tube(new[] { new Vector3(s * 0.11f, -0.2f, 0.032f), new Vector3(s * 0.135f, -0.38f, 0.026f) }, (_, _, _, _) => red, 0.14f);
            r.Ball(s * 0.14f, -0.42f, 0.058f, 0.058f, (_, _, _, _) => new Vector3(0.02f), 0.2f, 0.05f, gloss: 0.5f);
            r.Ball(s * 0.14f - 0.018f, -0.44f, 0.018f, 0.018f, (_, _, _, _) => Vector3.One, 0.3f, 0.01f, gloss: 0, glow: 1);
        }
        var shellSkin = new Skin(r, -0.6f, -0.5f, 0.6f, 0.36f, 10);

        var c1 = new Relief((int)(0.5f * unit), (int)(0.7f * unit), unit, 0.25f * unit, 0.6f * unit) { Ambient = 0.46f };
        c1.Ball(0, -0.17f, 0.135f, 0.19f, (x, y, u, v) => Mix(red, light, Smooth(0.6f, 0.8f, SmoothNoise.At(x * 18, y * 18, 2)) * 0.5f + Smooth(0.3f, 0.9f, v) * 0.25f), 0, 0.12f, 0.15f, 0.6f);
        c1.Tube(new[] { new Vector3(0.07f, -0.27f, 0.07f), new Vector3(0.12f, -0.42f, 0.045f), new Vector3(0.07f, -0.55f, 0.012f) }, (_, _, u, _) => Mix(red, dark, Smooth(0.55f, 0.9f, u)), 0.01f, 0.6f);
        var claw = new Skin(c1, -0.25f, -0.6f, 0.25f, 0.1f, 8);
        var f = new Relief((int)(0.36f * unit), (int)(0.4f * unit), unit, 0.18f * unit, 0.34f * unit) { Ambient = 0.46f };
        f.Tube(new[] { new Vector3(0, 0, 0.052f), new Vector3(-0.055f, -0.13f, 0.04f), new Vector3(0.01f, -0.27f, 0.011f) }, (_, _, u, _) => Mix(red, dark, Smooth(0.55f, 0.9f, u)), 0, 0.6f);
        return (shellSkin, claw, new Skin(f, -0.18f, -0.34f, 0.18f, 0.06f, 6));
    }

    /// <summary>A starfish lying on the sand. Unit: its radius.</summary>
    public static Skin Starfish(int variant)
    {
        var color = (variant % 3) switch { 0 => Rgb(0xFF6A1E), 1 => Rgb(0xE82C50), _ => Rgb(0x3F6CFF) };
        var dots = (variant % 3) switch { 0 => Rgb(0xFFE0A0), 1 => Rgb(0xFFC0B0), _ => Rgb(0xA8D8FF) };
        const float unit = 90;
        var r = new Relief((int)(2.2f * unit), (int)(2.2f * unit), unit, 1.1f * unit, 1.1f * unit);
        for (var i = 0; i < 5; i++)
        {
            var a = i * MathF.Tau / 5 - MathF.PI / 2;
            var bend = a + 0.25f;
            r.Tube(new[]
            {
                new Vector3(0, 0, 0.3f), new Vector3(MathF.Cos(a) * 0.55f, MathF.Sin(a) * 0.55f, 0.19f),
                new Vector3(MathF.Cos(a) * 0.6f + MathF.Cos(bend) * 0.36f, MathF.Sin(a) * 0.6f + MathF.Sin(bend) * 0.36f, 0.07f)
            }, (_, _, u, v) => MathF.Abs(v) < 0.16f && MathF.Sin(u * 60) > 0 || MathF.Abs(MathF.Abs(v) - 0.6f) < 0.12f && MathF.Sin(u * 46) > 0.3f ? dots : color, 0, 0.2f);
        }
        return new Skin(r, -1.1f, -1.1f, 1.1f, 1.1f, 8);
    }

    /// <summary>A sea snail with its house, facing right. Unit: its length.</summary>
    public static Skin Snail()
    {
        const float unit = 150;
        var r = new Relief((int)(1.3f * unit), (int)(0.9f * unit), unit, 0.65f * unit, 0.65f * unit);
        Vector3 body = Rgb(0xE8C890), foot = Rgb(0xB08850), shell = Rgb(0xD06A28), band = Rgb(0xFFE6B8);
        r.Tube(new[] { new Vector3(-0.5f, 0.15f, 0.03f), new Vector3(-0.2f, 0.12f, 0.08f), new Vector3(0.2f, 0.11f, 0.09f), new Vector3(0.43f, 0.06f, 0.075f), new Vector3(0.5f, 0, 0.055f) }, (_, y, _, v) => Mix(body, foot, Smooth(0, 1, v)), 0);
        foreach (var x in new[] { 0.46f, 0.53f })
        {
            r.Tube(new[] { new Vector3(x - 0.02f, 0, 0.018f), new Vector3(x + 0.05f, -0.17f, 0.012f) }, (_, _, _, _) => body, 0.05f);
            r.Ball(x + 0.05f, -0.18f, 0.026f, 0.026f, (_, _, _, _) => new Vector3(0.05f), 0.1f, 0.02f);
        }
        // whorls: each one smaller and higher than the last
        for (var i = 0; i < 5; i++)
        {
            var s = MathF.Pow(0.68f, i);
            r.Ball(-0.02f - 0.33f * (1 - s), -0.12f - 0.36f * (1 - s), 0.34f * s, 0.27f * s,
                (_, _, u, v) => Mix(shell * 0.85f, band, Smooth(0.1f, 0.5f, MathF.Sin((v * 1.2f + u * 0.4f) * 9))), 0.02f * i, 0.25f * s, 0.7f, 0.6f);
        }
        return new Skin(r, -0.65f, -0.65f, 0.65f, 0.25f, 8);
    }

    /// <summary>A shell on the sand: scallop, turret or conch. Unit: its size.</summary>
    public static Skin Shell(int variant)
    {
        const float unit = 110;
        var r = new Relief((int)(1.2f * unit), (int)(1.2f * unit), unit, 0.6f * unit, 0.6f * unit);
        switch (variant % 3)
        {
            case 0:
                Vector3 pink = Rgb(0xFFB09A), cream = Rgb(0xFFF0DC);
                using (var fan = Outline(P(0, 0.42f), P(0, 0.42f), P(-0.3f, 0.2f), P(-0.48f, -0.1f), P(-0.3f, -0.38f), P(0, -0.46f), P(0.3f, -0.38f), P(0.48f, -0.1f), P(0.3f, 0.2f)))
                    r.Plate(fan, (_, _, d, a) => Mix(cream, pink, 0.5f + 0.35f * MathF.Sin(d * 26)) * (0.8f + 0.2f * MathF.Sin(a * 22)), 0, 22, 0, 0.5f, 0.03f);
                break;
            case 1:
                for (var i = 0; i < 8; i++)
                {
                    var s = 1 - i * 0.115f;
                    r.Ball(-0.28f + i * 0.105f, 0.18f - i * 0.058f, 0.16f * s, 0.2f * s, (_, _, _, v) => Mix(Rgb(0xF6E2C0), Rgb(0xA8683C), Smooth(0.2f, 0.6f, MathF.Sin(v * 7))), 0, 0.14f * s, -0.5f, 0.5f);
                }
                break;
            default:
                r.Ball(0.05f, 0.05f, 0.4f, 0.27f, (_, _, u, v) => Mix(Rgb(0xF8D8B0), Rgb(0xD88C50), 0.5f + 0.5f * MathF.Sin(u * 12 + v * 3)), 0, 0.25f, -0.35f, 0.6f);
                r.Ball(0.1f, 0.14f, 0.28f, 0.1f, (_, _, _, _) => Rgb(0xFF9C88), 0.14f, 0.06f, -0.35f, 0.8f);
                r.Ball(-0.3f, 0.18f, 0.13f, 0.12f, (_, _, u, _) => Mix(Rgb(0xF8D8B0), Rgb(0xC07840), 0.5f + 0.5f * MathF.Sin(u * 9)), 0.06f, 0.1f);
                break;
        }
        return new Skin(r, -0.6f, -0.6f, 0.6f, 0.6f, 6);
    }
}
