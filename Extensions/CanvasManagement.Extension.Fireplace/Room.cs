using System.Numerics;
using CanvasManagement.Interfaces;
using SkiaSharp;
using static CanvasManagement.Interfaces.Relief;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>
///     The room around the fire: a stone chimney with an oak mantel, candles and a clock, a window, firewood, and a cat
///     on the rug. Modelled once, lit by the flames. Units: <see cref="High"/> from the ceiling to the front edge of
///     the floor; the middle of the chimney is at <see cref="Middle"/>.
/// </summary>
internal sealed class Room : IDisposable
{
    public const float High = 192;
    private const float OpenW = 166, Base = 165, Skirting = 150, Beam = 45, BeamHigh = 12;

    private readonly float _s, _wide;
    private readonly int _w, _h;
    private readonly LitPicture _room;
    private readonly LitPicture? _cat, _tail;
    private readonly SKPath _opening = new();
    private readonly List<SKPoint> _wicks = new();
    private readonly List<(SKPoint At, SKColor Color, float Phase)> _lights = new();
    private readonly List<SKRect> _panes = new();
    private readonly SKPaint _fill = new() { IsAntialias = true }, _line = new() { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
    private readonly SKPaint _glowPaint = new() { BlendMode = SKBlendMode.Plus };
    private readonly Dictionary<uint, SKColorFilter> _tints = new();
    private readonly SKPath _path = new();
    private readonly SKImage _glow;
    private SKImage? _view;
    private float _viewLight = -1, _viewWarm = -1;
    private SKRect _window;
    private SKPoint _cup, _clock;
    private readonly bool _hasCup, _hasClock;
    private SKRect _catAt;
    private float _time, _twitch = 3;

    public Room(int width, int height, float scale, bool window, bool cat, bool festive)
    {
        _s = scale;
        _w = width;
        _h = height;
        _wide = width / scale;
        Middle = _wide / 2;
        var unit = Math.Clamp(scale * 2, 1.5f, 5);
        var r = new Relief((int)(_wide * unit), (int)(High * unit), unit, 0, 0);

        OpenTop = Base - Firebox.High + 3;
        var o = new SKRect(Middle - OpenW / 2, OpenTop, Middle + OpenW / 2, Base);
        Opening = new SKRect(o.Left * scale, Offset + o.Top * scale, o.Right * scale, Offset + o.Bottom * scale);
        // A flat arch.
        _opening.MoveTo(o.Left, o.Bottom);
        _opening.LineTo(o.Left, o.Top + 11);
        _opening.QuadTo(Middle, o.Top - 9, o.Right, o.Top + 11);
        _opening.LineTo(o.Right, o.Bottom);
        _opening.Close();
        _opening.Transform(SKMatrix.CreateScaleTranslation(scale, scale, 0, Offset));

        var side = Middle - OpenW / 2 - 27; // free wall on each side
        WallAndFloor(r);
        if (side > 22) LogPile(r, MathF.Max(4, side - 64), side - 5);
        if (window && side > 34) Window(r, Middle + OpenW / 2 + 27 + MathF.Max(5, (side - 62) / 2), MathF.Min(side - 8, 58));
        Chimney(r, o);
        _hasClock = true;
        _clock = new SKPoint(Middle, 27);
        Clock(r);
        Mantel(r, festive);
        if (festive) Stockings(r);
        if (side > 34)
        {
            if (festive) Tree(r, side * 0.48f);
            Table(r, _wide - side * 0.48f);
            _hasCup = true;
        }
        if (cat) Rug(r);

        var lamps = new[] { new Vector3(Middle - 46, 132, 62), new Vector3(Middle, 122, 72), new Vector3(Middle + 46, 132, 62) };
        _room = new LitPicture(r, lamps, 90, width, (int)MathF.Round(High * scale), 1.15f);

        if (cat)
        {
            var cr = new Relief((int)(64 * unit * 1.5f), (int)(34 * unit * 1.5f), unit * 1.5f, 0, 0);
            Cat(cr, false);
            var tr = new Relief((int)(64 * unit * 1.5f), (int)(34 * unit * 1.5f), unit * 1.5f, 0, 0);
            Cat(tr, true);
            // The fire is behind it: its back and ears get a warm edge.
            var behind = new[] { new Vector3(-30, -12, 8), new Vector3(16, -16, 12), new Vector3(62, -12, 8) };
            int cw = Math.Max(6, (int)(64 * scale)), ch = Math.Max(4, (int)(34 * scale));
            _cat = new LitPicture(cr, behind, 46, cw, ch, 1.25f);
            _tail = new LitPicture(tr, behind, 46, cw, ch, 1.25f);
            var cx = MathF.Min(Middle + 46, _wide - 70);
            _catAt = new SKRect(cx * scale, Offset + 154 * scale, (cx + 64) * scale, Offset + 188 * scale);
        }

        using var g = SKSurface.Create(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        g.Canvas.Clear(SKColors.Transparent);
        using var shader = SKShader.CreateRadialGradient(new SKPoint(32, 32), 32,
            new[] { SKColors.White, new SKColor(255, 255, 255, 80), new SKColor(255, 255, 255, 18), SKColors.White.WithAlpha(0) },
            new[] { 0, 0.22f, 0.6f, 1 }, SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = shader };
        g.Canvas.DrawRect(0, 0, 64, 64, p);
        _glow = g.Snapshot();
    }

    private float Middle { get; }
    private float OpenTop { get; }

    /// <summary>The room stands on the lower edge; what is left over above stays dark.</summary>
    private float Offset => _h - High * _s;

    /// <summary>Where the firebox goes, pixels.</summary>
    public SKRect Opening { get; }

    #region Models

    private static Vector3 Grain(Vector3 dark, Vector3 light, float along, float across, int seed)
    {
        var bend = SmoothNoise.Fbm(along * 0.035f, across * 0.16f, 3, seed) * 7;
        var ring = 0.5f + 0.5f * MathF.Sin(across * 1.1f + bend * 2.2f);
        return Mix(dark, light, 0.25f + 0.5f * ring * SmoothNoise.Fbm(along * 0.12f, across * 1.4f, 3, seed + 3) + 0.35f * SmoothNoise.Fbm(along * 0.5f, across * 3, 2, seed + 5));
    }

    private static void Box(Relief r, float left, float top, float right, float bottom, float z, Func<float, float, Vector3> paint, float round = 0.8f, float gloss = 0.2f)
    {
        using var p = new SKPath();
        p.AddRoundRect(new SKRect(left, top, right, bottom), round, round);
        r.Plate(p, (x, y, _, _) => paint(x, y), z, gloss: gloss);
    }

    private void WallAndFloor(Relief r)
    {
        // Dark green panelling: it takes the warm light beautifully.
        Vector3 green = Rgb(0x4C6A5E);
        Box(r, 0, 0, _wide, High, 0, (x, y) => green * (0.92f + 0.16f * SmoothNoise.Fbm(x * 0.2f, y * 0.2f, 3, 2)), 0);
        const float pw = 44;
        for (var x = Middle % pw - pw; x < _wide; x += pw)
        {
            Box(r, x + 4, 10, x + pw - 4, 88, 1.6f, (_, _) => green * 1.05f);
            Box(r, x + 6, 12, x + pw - 6, 86, 0.2f + 1.7f, (px, py) => green * (0.88f + 0.1f * SmoothNoise.Fbm(px * 0.2f, py * 0.2f, 3, 3)));
            Box(r, x + 4, 101, x + pw - 4, 142, 1.6f, (_, _) => green * 1.05f);
        }
        Box(r, 0, 92, _wide, 96, 3, (_, _) => green * 1.15f);
        Box(r, 0, Skirting - 4, _wide, Skirting + 4, 3, (_, _) => green * 1.1f);

        // Oak boards, seen flat: rows get taller towards us.
        var y0 = Skirting + 2f;
        for (var row = 0; row < 7 && y0 < High; row++)
        {
            var high = 4.4f + row * 1.35f;
            var at = -row * 37f % 90 - 20;
            while (at < _wide)
            {
                var len = 84 + 26 * SmoothNoise.At(at * 0.3f, row * 7, 5);
                var tone = 0.8f + 0.4f * SmoothNoise.At(at, row * 3.1f, 9);
                var (bx, by, bh, seed) = (at, y0, high, row * 13 + (int)at);
                Box(r, bx, by, bx + len - 0.8f, by + bh - 0.5f, 4 + row * 2.2f, (x, y) => Grain(Rgb(0x5E3A20), Rgb(0xB07A48), x, (y - by) * 3, seed) * tone, 0.4f, 0.55f);
                at += len;
            }
            y0 += high;
        }
    }

    private void Chimney(Relief r, SKRect o)
    {
        var left = o.Left - 27;
        var right = o.Right + 27;
        Box(r, left, 0, right, Base + 1, 9, (x, y) => Rgb(0x8A7E70) * (0.5f + 0.4f * SmoothNoise.Fbm(x * 0.6f, y * 0.6f, 3, 6)), 0);
        var rnd = new Random(12);
        Vector3[] tones = { Rgb(0xA89880), Rgb(0x8E8478), Rgb(0xB8A488), Rgb(0x9A8468), Rgb(0x7E7A74) };
        var y0 = 0f;
        while (y0 < Base)
        {
            var high = 8.5f + 4 * (float)rnd.NextDouble();
            if (y0 + high > Base - 4) high = Base - y0;
            var x = left - 6 * (float)rnd.NextDouble();
            while (x < right)
            {
                var len = 13 + 15 * (float)rnd.NextDouble();
                var from = MathF.Max(left, x);
                var to = MathF.Min(right, x + len);
                if (to - from > 3)
                {
                    var tone = tones[rnd.Next(tones.Length)] * (0.85f + 0.25f * (float)rnd.NextDouble());
                    var seed = rnd.Next(1000);
                    // A block with rounded edges: a ball cut off by a plate would be round, so many flat discs.
                    Stone(r, from + 0.5f, y0 + 0.5f, to - 0.5f, y0 + high - 0.5f, tone, seed);
                }
                x += len;
            }
            y0 += high;
        }

        // Cut stones round the opening, standing on edge over the arch.
        const int keys = 17;
        for (var i = 0; i < keys; i++)
        {
            var t = (i + 0.5f) / keys * 2 - 1;
            var cx = Middle + t * OpenW / 2;
            var archY = o.Top + 1 + 10 * t * t - 0.4f;
            var half = OpenW / keys / 2 - 0.5f;
            var tone = Mix(Rgb(0xB49A7C), Rgb(0x8C7660), (float)rnd.NextDouble());
            Stone(r, cx - half, archY - 12 - (i == keys / 2 ? 3 : 0), cx + half, archY + 4, tone, i * 7, 3.5f);
        }
        // Soot above the fire and a dark reveal; the fire is drawn into it later.
        // The hearth slab in front.
        Box(r, o.Left - 34, Base, o.Right + 34, Base + 6.5f, 30, (x, y) => Rgb(0x7C7670) * (0.75f + 0.5f * SmoothNoise.Fbm(x * 0.25f, y * 0.6f, 4, 15)), 1, 0.5f);
        Box(r, o.Left - 34, Base + 5.5f, o.Right + 34, Base + 10.5f, 33, (x, y) => Rgb(0x5E5852) * (0.75f + 0.5f * SmoothNoise.Fbm(x * 0.3f, y * 0.3f, 4, 16)), 1);
    }

    private static void Stone(Relief r, float left, float top, float right, float bottom, Vector3 tone, int seed, float lift = 0)
    {
        for (var k = 0; k < 4; k++)
        {
            var e = k * 0.55f;
            if (right - left < e * 2 + 1 || bottom - top < e * 2 + 1) break;
            Box(r, left + e, top + e, right - e, bottom - e, 10 + lift + k * 0.7f + (seed % 5) * 0.25f,
                (x, y) => tone * (0.62f + 0.65f * SmoothNoise.Fbm(x * 0.35f + seed, y * 0.35f, 4, seed)), 2.2f, 0.1f);
        }
    }

    private void Mantel(Relief r, bool festive)
    {
        var left = Middle - OpenW / 2 - 36;
        var right = Middle + OpenW / 2 + 36;
        for (var side = -1; side <= 1; side += 2)
        {
            var x = Middle + side * (OpenW / 2 + 18);
            for (var k = 0; k < 5; k++)
                Box(r, x - 5, Beam + BeamHigh + k * 2.6f - 1, x + 5, Beam + BeamHigh + k * 2.6f + 2, 30 - k * 4, (px, py) => Grain(Rgb(0x4E3018), Rgb(0x9A6436), py, px, 8), 0.5f);
        }
        for (var k = 0; k < 3; k++)
            Box(r, left + k * 0.5f, Beam + k * 0.6f, right - k * 0.5f, Beam + BeamHigh - k * 0.6f, 36 + k, (x, y) =>
                Grain(Rgb(0x55341A), Rgb(0xAE7440), x, y - Beam, 4) * (MathF.Abs(SmoothNoise.Fbm(x * 0.03f, y * 0.7f, 2, 44) - 0.5f) < 0.012f ? 0.45f : 1), 1.2f, 0.4f);

        // Candles in two groups.
        foreach (var (x, high, wide) in new[] { (-88f, 17f, 3.4f), (-77f, 11f, 3.8f), (-67f, 7f, 3.4f), (80f, 13f, 3.6f), (91f, 8.5f, 3.6f) })
        {
            var cx = Middle + x;
            var top = Beam - high;
            Box(r, cx - wide - 1.6f, Beam - 1.4f, cx + wide + 1.6f, Beam + 0.2f, 46, (_, _) => Rgb(0xB08A4A), 0.6f, 0.9f);
            r.Tube(new[] { new Vector3(cx, top, wide), new Vector3(cx, Beam - 1, wide) }, (px, py, _, _) =>
                Mix(Rgb(0xFFE9C8), Rgb(0xE8B070), Smooth(top, top + 12, py)), 40, 0.4f, cut: true);
            // Wax lit from inside by its own flame.
            _wicks.Add(new SKPoint(cx * _s, Offset + (top + 0.4f) * _s));
        }

        // Books lying between the candles and the clock.
        uint[] spines = { 0x7A2E2A, 0x2E4A66, 0x8A6A2C };
        for (var i = 0; i < 3; i++)
        {
            var y = Beam - 3.4f * (i + 1);
            var c = Rgb(spines[i]);
            Box(r, Middle + 36 + i * 1.5f, y, Middle + 62 - i * 2.2f, y + 3.2f, 42 - i, (x, _) => ((int)(x * 0.5f) % 11 == 2 ? Rgb(0xD8B868) : c), 0.5f, 0.3f);
        }
        if (festive) Garland(r, left, right);
        else
        {
            // A jug with dry grasses.
            var jx = Middle - 46;
            r.Ball(jx, Beam - 6, 5.2f, 6, (x, y, _, _) => Rgb(0x8FA6A8) * (0.8f + 0.3f * SmoothNoise.Fbm(x * 0.6f, y * 0.6f, 3, 4)), 40, gloss: 0.8f);
            r.Tube(new[] { new Vector3(jx, Beam - 14, 2.6f), new Vector3(jx, Beam - 8, 2.4f) }, (_, _, _, _) => Rgb(0x8FA6A8), 41, 0.8f);
            var rnd = new Random(3);
            for (var i = 0; i < 11; i++)
            {
                var a = (i - 5) * 0.13f + 0.06f * (float)rnd.NextDouble();
                var len = 15 + 9 * (float)rnd.NextDouble();
                var tx = jx + MathF.Sin(a) * len;
                var ty = Beam - 14 - MathF.Cos(a) * len;
                r.Tube(new[] { new Vector3(jx + a * 4, Beam - 14, 0.35f), new Vector3(tx, ty, 0.35f) }, (_, _, _, _) => Rgb(0xA88E5C), 38);
                r.Ball(tx, ty, 1, 2.6f, (_, _, _, _) => Rgb(0xD8BC84), 39, angle: a);
            }
        }
    }

    private void Clock(Relief r)
    {
        var (x, y) = (_clock.X, _clock.Y);
        Box(r, x - 13, Beam - 4, x + 13, Beam, 44, (px, py) => Grain(Rgb(0x3E2412), Rgb(0x84502A), px, py, 5), 0.8f, 0.5f);
        r.Ball(x, y, 15, 15, (px, py, _, _) => Grain(Rgb(0x3E2412), Rgb(0x8C562E), px, py, 6), 40, 5, gloss: 0.6f);
        Box(r, x - 12, y + 2, x + 12, Beam - 3, 41, (px, py) => Grain(Rgb(0x3E2412), Rgb(0x8C562E), px, py, 6), 2, 0.5f);
        r.Ball(x, y, 12.2f, 12.2f, (_, _, _, _) => Rgb(0xD0A24E), 45, 1.6f, gloss: 0.9f);
        r.Ball(x, y, 11, 11, (_, _, _, _) => Rgb(0xF4EAD0), 46.4f, 0.8f, gloss: 0.1f);
        for (var i = 0; i < 12; i++)
        {
            var a = i * MathF.PI / 6;
            var big = i % 3 == 0;
            r.Ball(x + MathF.Sin(a) * 9, y - MathF.Cos(a) * 9, big ? 0.95f : 0.55f, big ? 0.95f : 0.55f, (_, _, _, _) => Rgb(0x2A2018), 47, gloss: 0);
        }
    }

    private void Garland(Relief r, float left, float right)
    {
        var rnd = new Random(5);
        const int swags = 5;
        SKColor[] bulbs = { new(0xFF, 0xD0, 0x70), new(0xFF, 0xD0, 0x70), new(0xFF, 0x58, 0x40), new(0xFF, 0xD0, 0x70), new(0x70, 0xE0, 0x80), new(0xFF, 0xD0, 0x70), new(0x60, 0xA8, 0xFF) };
        float Y(float x)
        {
            var t = (x - left) / (right - left) * swags;
            var f = t - MathF.Floor(t);
            return Beam + 3 + 13 * 4 * f * (1 - f) * 0.8f;
        }
        for (var x = left; x < right; x += 0.55f)
        {
            var y = Y(x);
            for (var k = 0; k < 2; k++)
            {
                var a = (float)rnd.NextDouble() * MathF.Tau;
                var len = 2.5f + 2.6f * (float)rnd.NextDouble();
                var green = Mix(Rgb(0x1E4A28), Rgb(0x5C9A48), (float)rnd.NextDouble());
                r.Tube(new[] { new Vector3(x, y, 0.5f), new Vector3(x + MathF.Cos(a) * len, y + MathF.Sin(a) * len, 0.22f) }, (_, _, _, _) => green, 46 + 3 * (float)rnd.NextDouble(), 0.15f);
            }
        }
        for (var i = 0; i <= swags; i++)
        {
            // A red bow where it is tied up.
            var x = left + (right - left) * i / swags;
            var y = Y(Math.Clamp(x, left + 0.1f, right - 0.1f));
            for (var side = -1; side <= 1; side += 2)
            {
                r.Ball(x + side * 3, y - 0.8f, 3, 1.9f, (_, _, _, _) => Rgb(0xC8202A), 52, 1.6f, side * -0.35f, 0.6f);
                r.Tube(new[] { new Vector3(x, y, 0.9f), new Vector3(x + side * 2.6f, y + 6.5f, 1.1f) }, (_, _, _, _) => Rgb(0xA81822), 51, 0.5f);
            }
            r.Ball(x, y - 0.5f, 1.4f, 1.4f, (_, _, _, _) => Rgb(0xE03038), 54, gloss: 0.7f);
        }
        var n = 0;
        for (var x = left + 4; x < right - 2; x += 6.6f, n++)
        {
            var y = Y(x) + (n % 2 == 0 ? -1.2f : 1.6f);
            _lights.Add((new SKPoint(x * _s, Offset + y * _s), bulbs[n % bulbs.Length], n * 1.7f));
        }
        for (var i = 0; i < 26; i++)
        {
            var x = left + 4 + (right - left - 8) * (float)rnd.NextDouble();
            r.Ball(x, Y(x) + 2 * (float)rnd.NextDouble() - 1, 1, 1, (_, _, _, _) => Rgb(0xD02028), 53, gloss: 0.9f);
        }
    }

    private void Stockings(Relief r)
    {
        // They hang from the beam beside the opening, where they do not hide the fire.
        foreach (var (x, body, trim) in new[] { (-OpenW / 2 - 18f, 0xB8242Cu, 0xF2ECE0u), (OpenW / 2 + 18f, 0x2E6A44u, 0xF2ECE0u) })
        {
            var cx = Middle + x;
            var y = Beam + BeamHigh + 3;
            var c = Rgb(body);
            using var leg = Outline(V(cx - 6, y), V(cx - 6, y), V(cx + 6, y), V(cx + 6, y), V(cx + 5.6f, y + 18), V(cx + 6.4f, y + 27), V(cx - 2, y + 32), V(cx - 13, y + 31), V(cx - 14.5f, y + 25), V(cx - 8, y + 21), V(cx - 5.6f, y + 15));
            var top = y;
            r.Plate(leg, (px, py, _, _) =>
            {
                var knit = 0.86f + 0.2f * MathF.Abs(MathF.Sin(px * 2.2f + MathF.Sin(py * 1.6f)));
                var v = py - top;
                var pattern = v is > 12 and < 13.4f or > 18 and < 19.4f || v is > 14 and < 17.4f && MathF.Abs(((px - cx + 60) % 4) - 2) < (17.4f - v) * 0.55f;
                return (pattern ? Rgb(trim) : c) * knit;
            }, 46);
            for (var k = 0; k < 3; k++)
                r.Tube(new[] { new Vector3(cx - 5.5f, y + 1 + k * 2, 2.1f), new Vector3(cx + 5.5f, y + 1 + k * 2, 2.1f) }, (px, py, _, _) => Rgb(trim) * (0.85f + 0.25f * SmoothNoise.At(px * 1.5f, py * 1.5f, 3)), 47);
        }

        static Vector2 V(float a, float b) => new(a, b);
    }

    private static void LogPile(Relief r, float left, float right)
    {
        // Firewood stacked against the wall, the cut ends towards us.
        var rnd = new Random(21);
        const float rad = 5.6f;
        var bottom = Skirting + 10f;
        for (var row = 0; row < 6; row++)
        for (var x = left + rad + (row % 2) * rad; x < right - rad + 0.1f; x += rad * 2)
        {
            if (row == 5 && rnd.NextDouble() < 0.5) continue;
            var y = bottom - rad - row * rad * 1.78f;
            var size = rad * (0.9f + 0.12f * (float)rnd.NextDouble());
            var cx = x;
            var birch = rnd.NextDouble() < 0.25;
            var tone = 0.8f + 0.3f * (float)rnd.NextDouble();
            var crack = (float)rnd.NextDouble() * 6;
            var off = (float)rnd.NextDouble() * 0.3f;
            r.Ball(cx, y, size, size, (px, py, u, v) =>
            {
                var d = MathF.Sqrt((u - off) * (u - off) + v * v);
                if (u * u + v * v > 0.74f) return birch ? Rgb(0xD8D0C4) * (0.6f + 0.6f * SmoothNoise.At(px * 1.4f, py * 1.4f, 5)) : Rgb(0x5A3A24) * (0.6f + 0.8f * SmoothNoise.At(px, py, 4));
                var a = MathF.Atan2(v, u);
                var split = MathF.Abs(MathF.Sin(a * 1.5f + crack)) < 0.06f && d < 0.75f ? 0.5f : 1;
                return Mix(Rgb(0xD6A870), Rgb(0xA06C3C), 0.5f + 0.5f * MathF.Sin(d * 17)) * tone * split;
            }, 12 + (float)rnd.NextDouble() * 3, 2, gloss: 0.05f);
        }
    }

    private void Window(Relief r, float left, float wide)
    {
        var right = left + wide;
        const float top = 22, bottom = 88;
        _window = new SKRect(left, top, right, bottom);
        Vector3 white = Rgb(0xE8E2D4);
        Box(r, left - 4, top - 4, right + 4, bottom + 4, 4, (_, _) => white, 1, 0.3f);
        Box(r, left, top, right, bottom, 5, (_, _) => Rgb(0x101820), 0.3f, 0.6f);
        var mid = (left + right) / 2;
        Box(r, mid - 1.2f, top, mid + 1.2f, bottom, 7, (_, _) => white);
        Box(r, left, top + 25, right, top + 27.4f, 7, (_, _) => white);
        Box(r, left - 7, bottom + 2, right + 7, bottom + 6, 12, (_, _) => white, 1, 0.4f);
        foreach (var (a, b) in new[] { (left, mid - 1.2f), (mid + 1.2f, right) })
        foreach (var (c, d) in new[] { (top, top + 25f), (top + 27.4f, bottom) })
            _panes.Add(new SKRect(a + 0.4f, c + 0.4f, b - 0.4f, d - 0.4f));

        // Curtains: deep folds of red cloth, gathered at the side.
        for (var side = -1; side <= 1; side += 2)
        {
            var outer = side < 0 ? left - 9 : right + 9;
            var folds = 4;
            for (var i = 0; i < folds; i++)
            {
                var pts = new Vector3[8];
                for (var k = 0; k < 8; k++)
                {
                    var t = k / 7f;
                    var gather = 1 - 0.45f * MathF.Exp(-MathF.Pow((t - 0.62f) * 5, 2));
                    pts[k] = new Vector3(outer - side * (1.6f + i * 4.1f * gather), top - 8 + t * 88, 2.6f * (0.8f + 0.2f * gather));
                }
                r.Tube(pts, (x, y, u, _) => (MathF.Abs(u - 0.62f) < 0.014f ? Rgb(0xD0A850) : Rgb(0x9A2E30)) * (0.9f + 0.15f * SmoothNoise.At(x * 2, y * 2, 4)), 12 + i % 2, 0.15f);
            }
        }
        r.Tube(new[] { new Vector3(left - 13, top - 9, 1.3f), new Vector3(right + 13, top - 9, 1.3f) }, (_, _, _, _) => Rgb(0xB89048), 18, 0.9f);
        r.Ball(left - 14, top - 9, 2.2f, 2.2f, (_, _, _, _) => Rgb(0xB89048), 18, gloss: 0.9f);
        r.Ball(right + 14, top - 9, 2.2f, 2.2f, (_, _, _, _) => Rgb(0xB89048), 18, gloss: 0.9f);
    }

    private void Table(Relief r, float x)
    {
        Vector3 dark = Rgb(0x4A2C18), light = Rgb(0xA06A3C);
        const float top = 132;
        for (var side = -1; side <= 1; side += 2)
            r.Tube(new[] { new Vector3(x + side * 12, top + 2, 1.5f), new Vector3(x + side * 16, 170, 1.1f) }, (px, py, _, _) => Grain(dark, light, py, px, 3), 26, 0.3f);
        r.Tube(new[] { new Vector3(x, top + 2, 1.4f), new Vector3(x, 164, 1) }, (px, py, _, _) => Grain(dark, light, py, px, 3), 20, 0.3f);
        r.Ball(x, top, 21, 3.6f, (px, py, _, _) => Grain(dark, light, px, py * 3, 7), 28, 2, gloss: 0.5f);
        // A mug, a book, a pair of glasses on it would be too small to see.
        Box(r, x - 15, top - 5, x + 2, top - 1.6f, 32, (_, py) => py > top - 4.2f && py < top - 2.4f ? Rgb(0xE8E0C8) : Rgb(0x2C4A5E), 0.5f, 0.3f);
        r.Tube(new[] { new Vector3(x + 13.4f, top - 7.5f, 0.9f), new Vector3(x + 15.6f, top - 5.5f, 0.9f), new Vector3(x + 13, top - 3, 0.9f) }, (_, _, _, _) => Rgb(0xD8684A), 34, 0.8f);
        r.Tube(new[] { new Vector3(x + 9, top - 9.5f, 4), new Vector3(x + 9, top - 0.5f, 3.7f) }, (_, py, _, v) => MathF.Abs(py - top + 5.5f) < 0.8f ? Rgb(0xF2E6D0) : Rgb(0xD8684A), 33, 0.8f, cut: true);
        _cup = new SKPoint((x + 9) * _s, Offset + (top - 11) * _s);
    }

    private void Tree(Relief r, float x)
    {
        var rnd = new Random(8);
        const float top = 62, bottom = 160;
        r.Tube(new[] { new Vector3(x, bottom - 8, 2.6f), new Vector3(x, bottom + 5, 2.8f) }, (_, _, _, _) => Rgb(0x5A3A22), 20);
        Box(r, x - 8, bottom + 2, x + 8, bottom + 12, 26, (px, py) => Mix(Rgb(0xA04038), Rgb(0xC8584A), SmoothNoise.At(px * 0.4f, py * 0.4f, 3)), 2, 0.3f);
        for (var i = 0; i < 2100; i++)
        {
            // Branches in storeys, wide below.
            var t = MathF.Sqrt((float)rnd.NextDouble());
            var storey = MathF.Floor(t * 7) / 7;
            var within = t * 7 - MathF.Floor(t * 7);
            var half = (4 + 27 * storey) * (0.35f + 0.65f * within) + 1;
            var u = (float)rnd.NextDouble() * 2 - 1;
            var px = x + u * half;
            var py = top + t * (bottom - top) + MathF.Abs(u) * 4;
            var z = 22 + 13 * MathF.Sqrt(MathF.Max(0, 1 - u * u)) * (0.4f + t) + 2 * (float)rnd.NextDouble();
            var green = Mix(Rgb(0x1C4428), Rgb(0x5A9450), (float)rnd.NextDouble());
            r.Tube(new[] { new Vector3(px, py, 0.6f), new Vector3(px + u * 5 + (float)rnd.NextDouble() - 0.5f, py + 2.2f + 2 * (float)rnd.NextDouble(), 0.25f) }, (_, _, _, _) => green, z, 0.15f);
        }
        uint[] balls = { 0xD02830, 0xE0B048, 0xD02830, 0xD8D8E0 };
        for (var i = 0; i < 24; i++)
        {
            var t = 0.1f + 0.88f * (i + 0.5f) / 24;
            var u = MathF.Sin(i * 2.4f) * 0.8f;
            var px = x + u * (4 + 25 * t);
            var py = top + t * (bottom - top) + 3;
            if (i % 3 == 0)
            {
                var c = Rgb(balls[i / 3 % 4]);
                r.Ball(px, py, 2.5f, 2.5f, (_, _, _, _) => c, 42, gloss: 1);
            }
            else _lights.Add((new SKPoint(px * _s, Offset + py * _s), new SKColor(0xFF, 0xCC, 0x6C), i * 1.3f));
        }
        _lights.Add((new SKPoint(x * _s, Offset + (top - 2) * _s), new SKColor(0xFF, 0xE0, 0x90), 0));
        for (var k = 0; k < 5; k++)
        {
            var a = k * MathF.Tau / 5;
            r.Tube(new[] { new Vector3(x, top - 2, 1.5f), new Vector3(x + MathF.Sin(a) * 5, top - 2 - MathF.Cos(a) * 5, 0.3f) }, (_, _, _, _) => Rgb(0xF0C850), 44, 0.9f);
        }
    }

    private void Rug(Relief r)
    {
        var x = MathF.Min(Middle + 46, _wide - 70) + 32;
        r.Ball(x, 185, 54, 8.5f, (px, py, u, v) =>
        {
            var d = MathF.Sqrt(u * u + v * v);
            var wool = 0.8f + 0.35f * SmoothNoise.At(px * 1.3f, py * 2.6f, 6);
            var ring = d > 0.9f ? Rgb(0xE0D0B0) : d > 0.8f ? Rgb(0x8C3038) : d > 0.72f ? Rgb(0xE0D0B0) : d > 0.4f ? Rgb(0xA84A40) : Rgb(0xC89058);
            return ring * wool;
        }, 34, 1.5f, gloss: 0);
    }

    /// <summary>A ginger cat curled up asleep, head towards us; 64 x 34 units.</summary>
    private static void Cat(Relief r, bool tail)
    {
        Vector3 ginger = Rgb(0xDC8A44), dark = Rgb(0xA4541E), white = Rgb(0xF6EADA);
        Vector3 Fur(float x, float y, float stripes)
        {
            var hair = 0.86f + 0.28f * SmoothNoise.Fbm(x * 0.9f, y * 2.4f, 3, 7);
            return Mix(ginger, dark, Smooth(0.25f, 0.75f, MathF.Sin(stripes) * 0.5f + 0.5f + 0.35f * (SmoothNoise.Fbm(x * 0.3f, y * 0.3f, 2, 3) - 0.5f))) * hair;
        }
        if (tail)
        {
            // Laid round the front, over the paws.
            r.Tube(new[] { new Vector3(57, 22, 3), new Vector3(54, 27, 3.1f), new Vector3(46, 29.4f, 3.1f), new Vector3(36, 30, 3), new Vector3(28, 29.6f, 2.7f), new Vector3(23, 28.6f, 1.9f) },
                (x, y, u, _) => u > 0.88f ? white * 0.95f : Fur(x, y, u * 34), 22, 0.05f);
            return;
        }
        // Body, haunch, shoulder.
        r.Ball(36, 18.5f, 23, 12.6f, (x, y, u, v) => Fur(x, y, x * 0.62f + v * 1.1f), 0, 13, 0.05f, 0.05f);
        r.Ball(48, 21.5f, 10.5f, 9, (x, y, u, v) => Fur(x, y, MathF.Sqrt(u * u + v * v) * 9), 7, 10, 0.2f, 0.05f);
        r.Ball(25, 22, 9, 8, (x, y, u, v) => Fur(x, y, x * 0.5f), 6, 8, gloss: 0.05f);
        // Front paw under the chin.
        r.Tube(new[] { new Vector3(30, 27.5f, 2.9f), new Vector3(21, 29, 2.7f), new Vector3(12.5f, 29.2f, 2.5f) }, (x, y, u, _) => u > 0.6f ? white : Fur(x, y, x * 0.8f), 13, 0.05f);
        // Head, resting sideways.
        const float hx = 14.5f, hy = 20.5f;
        foreach (var (ex, lean) in new[] { (-6.2f, -2.2f), (5.4f, 2.6f) })
        {
            r.Tube(new[] { new Vector3(hx + ex, hy - 5.5f, 3.2f), new Vector3(hx + ex + lean * 0.5f, hy - 9, 1.9f), new Vector3(hx + ex + lean, hy - 12.4f, 0.4f) }, (x, y, _, _) => Fur(x, y, 0), 16, 0.05f);
            r.Tube(new[] { new Vector3(hx + ex, hy - 6, 1.8f), new Vector3(hx + ex + lean * 0.8f, hy - 10.4f, 0.4f) }, (_, _, _, _) => Rgb(0xE8A890), 19, 0);
        }
        r.Ball(hx, hy, 9.6f, 8, (x, y, u, v) => MathF.Abs(u) < 0.42f && v < -0.2f ? Fur(x, y, x * 2.6f) : Fur(x, y, MathF.Abs(u) > 0.6f ? y * 1.8f : 0), 15, 8, gloss: 0.05f);
        r.Ball(hx - 1, hy + 3.6f, 4.8f, 3.4f, (_, _, _, _) => white, 20, 5, gloss: 0.05f);
        r.Ball(hx - 1, hy + 1.9f, 1.25f, 0.85f, (_, _, _, _) => Rgb(0xD87878), 25, 1, gloss: 0.6f);
        // Eyes closed: two contented arcs, and the mouth.
        foreach (var ex in new[] { -4.9f, 3.1f })
            r.Tube(new[] { new Vector3(hx + ex - 1.9f, hy - 0.9f, 0.42f), new Vector3(hx + ex, hy + 0.5f, 0.5f), new Vector3(hx + ex + 1.9f, hy - 0.9f, 0.42f) }, (_, _, _, _) => Rgb(0x3A1E10), 25, 0);
        r.Tube(new[] { new Vector3(hx - 3, hy + 4.4f, 0.3f), new Vector3(hx - 1, hy + 3.4f, 0.3f), new Vector3(hx + 1, hy + 4.4f, 0.3f) }, (_, _, _, _) => Rgb(0x7A4030), 26, 0);
    }

    #endregion

    /// <summary>The room without the fire in its opening.</summary>
    public void Draw(SKCanvas c, in Glow light) => _room.Draw(c, new SKRect(0, Offset, _w, _h), light);

    public void ClipToOpening(SKCanvas c) => c.ClipPath(_opening, SKClipOperation.Intersect, true);

    /// <summary>A soft dark edge inside the arch, so the fire lies behind the stones.</summary>
    public void DrawReveal(SKCanvas c)
    {
        for (var i = 0; i < 3; i++)
        {
            _line.Color = new SKColor(8, 4, 2, (byte)(130 - i * 35));
            _line.StrokeWidth = (3 + i * 5) * _s;
            c.DrawPath(_opening, _line);
        }
    }

    /// <summary>Everything in the room that moves or glows by itself.</summary>
    public void DrawLife(SKCanvas c, float dt, in Glow light, DateTime now, float day, float warm, bool snow)
    {
        _time += dt;
        if (_panes.Count > 0) DrawWindow(c, light, day, warm, snow);
        if (_hasClock) DrawHands(c, light, now);

        for (var i = 0; i < _wicks.Count; i++)
        {
            var w = _wicks[i];
            // Candles stand quite still and now and then shiver.
            var draught = MathF.Max(0, SmoothNoise.At(_time * 0.4f, i * 9.1f, 4) - 0.55f) * 2;
            var lean = (SmoothNoise.At(_time * 2.2f, i * 5.3f, 8) - 0.5f) * (0.5f + 4 * draught) * _s;
            var high = (5.2f + 1.2f * SmoothNoise.At(_time * 4, i * 3.7f, 2) - draught) * _s;
            var half = 1.25f * _s;
            _path.Rewind();
            _path.MoveTo(w.X, w.Y + half * 0.4f);
            _path.CubicTo(w.X - half * 1.5f, w.Y - high * 0.2f, w.X + lean * 0.6f - half * 0.5f, w.Y - high * 0.6f, w.X + lean, w.Y - high);
            _path.CubicTo(w.X + lean * 0.6f + half * 0.5f, w.Y - high * 0.6f, w.X + half * 1.5f, w.Y - high * 0.2f, w.X, w.Y + half * 0.4f);
            Shine(c, w.X, w.Y - high * 0.3f, 24 * _s, new SKColor(0xFF, 0x98, 0x38), 0.34f + 0.05f * high / _s);
            _fill.Color = new SKColor(0xFF, 0xB0, 0x40);
            c.DrawPath(_path, _fill);
            _fill.Color = new SKColor(0xFF, 0xF2, 0xC0);
            c.DrawOval(w.X + lean * 0.3f, w.Y - high * 0.36f, half * 0.55f, high * 0.28f, _fill);
        }

        foreach (var (at, color, phase) in _lights)
        {
            var on = 0.62f + 0.38f * MathF.Sin(_time * 0.9f + phase) * MathF.Sin(_time * 0.37f + phase * 2);
            Shine(c, at.X, at.Y, 6.5f * _s, color, 0.55f * on);
            _fill.Color = Blend(color, SKColors.White, 0.45f).WithAlpha((byte)(255 * (0.55f + 0.45f * on)));
            c.DrawCircle(at, MathF.Max(0.6f, 0.95f * _s), _fill);
        }

        if (_hasCup) DrawSteam(c, light);
        if (_cat != null) DrawCat(c, dt, light);
    }

    private void DrawCat(SKCanvas c, float dt, in Glow light)
    {
        // Slow breathing; the tail's tip dreams.
        _twitch -= dt;
        if (_twitch < -0.7f) _twitch = 4 + 9 * SmoothNoise.At(_time, 1, 3);
        var breath = MathF.Sin(_time * 1.35f);
        _fill.Color = new SKColor(10, 5, 4, 120);
        c.DrawOval(_catAt.MidX, _catAt.Bottom - 4 * _s, _catAt.Width * 0.46f, 4.6f * _s, _fill);
        c.Save();
        c.Scale(1 + 0.004f * breath, 1 + 0.022f * breath, _catAt.MidX, _catAt.Bottom - 3 * _s);
        _cat!.Draw(c, _catAt, light with { Room = light.Room + 0.12f });
        c.Restore();
        c.Save();
        if (_twitch < 0) c.RotateDegrees(MathF.Sin(_twitch / 0.7f * MathF.PI * 2) * 2.4f, _catAt.Left + _catAt.Width * 0.86f, _catAt.Top + _catAt.Height * 0.7f);
        _tail!.Draw(c, _catAt, light with { Room = light.Room + 0.12f });
        c.Restore();
    }

    private void DrawSteam(SKCanvas c, in Glow light)
    {
        for (var i = 0; i < 7; i++)
        {
            var t = (_time * 0.16f + i / 7f) % 1;
            var x = _cup.X + MathF.Sin(t * 5 + _time * 0.6f) * 2.4f * t * _s;
            Shine(c, x, _cup.Y - t * 17 * _s, (2 + 4 * t) * _s, new SKColor(0xC8, 0xA8, 0x90), 0.22f * MathF.Sin(t * MathF.PI));
        }
    }

    private void DrawHands(SKCanvas c, in Glow light, DateTime now)
    {
        var x = _clock.X * _s;
        var y = Offset + _clock.Y * _s;
        _line.Color = new SKColor(0x20, 0x16, 0x10);
        void Hand(double turn, float len, float wide)
        {
            var a = (float)(turn * Math.Tau);
            _line.StrokeWidth = MathF.Max(0.8f, wide * _s);
            c.DrawLine(x - MathF.Sin(a) * 1.5f * _s, y + MathF.Cos(a) * 1.5f * _s, x + MathF.Sin(a) * len * _s, y - MathF.Cos(a) * len * _s, _line);
        }
        Hand(now.TimeOfDay.TotalHours / 12, 5.4f, 1.3f);
        Hand(now.TimeOfDay.TotalHours, 8, 0.9f);
    }

    private static SKColor Blend(SKColor a, SKColor b, float t) =>
        new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t), (byte)(a.Blue + (b.Blue - a.Blue) * t));

    private void Shine(SKCanvas c, float x, float y, float r, SKColor color, float strength)
    {
        if (!_tints.TryGetValue((uint)color, out var f)) _tints[(uint)color] = f = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn);
        _glowPaint.ColorFilter = f;
        _glowPaint.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(strength, 0, 1)));
        c.DrawImage(_glow, new SKRect(x - r, y - r, x + r, y + r), new SKSamplingOptions(SKFilterMode.Linear), _glowPaint);
    }

    /// <summary>Hills in the snow with the sky of the hour, and a cottage whose light is on when it is dark.</summary>
    private SKImage View(float day, float warm)
    {
        var w = Math.Max(8, (int)(_window.Width * _s));
        var h = Math.Max(8, (int)(_window.Height * _s));
        using var s = SKSurface.Create(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul));
        var c = s.Canvas;
        c.Scale(w / 58f, h / 66f);
        SKColor Sky(SKColor night, SKColor noon, SKColor dusk) => Blend(Blend(night, noon, day), dusk, warm);
        using var p = new SKPaint { IsAntialias = true };
        using (var sky = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 42),
                   new[] { Sky(new(0x08, 0x10, 0x2C), new(0x78, 0xA8, 0xD8), new(0x48, 0x50, 0x88)), Sky(new(0x24, 0x34, 0x64), new(0xD4, 0xE4, 0xF0), new(0xF8, 0x9C, 0x60)) }, SKShaderTileMode.Clamp))
        {
            p.Shader = sky;
            c.DrawRect(0, 0, 58, 66, p);
            p.Shader = null;
        }
        if (day < 0.5f)
        {
            for (var i = 0; i < 26; i++)
            {
                p.Color = SKColors.White.WithAlpha((byte)((90 + i * 37 % 140) * (1 - day * 2)));
                c.DrawCircle(i * 23.7f % 58, i * 11.3f % 34, 0.35f + 0.12f * (i % 3), p);
            }
            p.Color = new SKColor(0xF4, 0xF0, 0xD8, (byte)(255 * (1 - day * 2)));
            c.DrawCircle(44, 12, 4.4f, p);
        }
        void Hill(float y, float amp, float phase, SKColor color)
        {
            using var path = new SKPath();
            path.MoveTo(0, 66);
            for (var x = 0; x <= 58; x += 2) path.LineTo(x, y + amp * MathF.Sin(x * 0.11f + phase));
            path.LineTo(58, 66);
            p.Color = color;
            c.DrawPath(path, p);
        }
        void Fir(float x, float y, float size, float shade)
        {
            for (var k = 0; k < 4; k++)
            {
                using var path = new SKPath();
                var top = y - size + k * size * 0.22f;
                var half = size * (0.14f + 0.08f * k);
                path.MoveTo(x, top);
                path.LineTo(x + half, top + size * 0.36f);
                path.LineTo(x - half, top + size * 0.36f);
                path.Close();
                p.Color = Blend(Sky(new(0x0C, 0x1A, 0x24), new(0x30, 0x54, 0x46), new(0x2A, 0x34, 0x44)), SKColors.White, shade);
                c.DrawPath(path, p);
                p.Color = Sky(new(0x50, 0x64, 0x90), new(0xF4, 0xF8, 0xFC), new(0xE0, 0xB0, 0xA8)).WithAlpha(190);
                path.Rewind();
                path.MoveTo(x, top);
                path.LineTo(x - half * 0.9f, top + size * 0.32f);
                path.LineTo(x - half * 0.15f, top + size * 0.22f);
                path.Close();
                c.DrawPath(path, p);
            }
        }
        Hill(38, 3, 0.5f, Sky(new(0x22, 0x30, 0x58), new(0xB4, 0xC8, 0xDC), new(0xA8, 0x80, 0x98)));
        for (var i = 0; i < 12; i++) Fir(i * 5.3f + 1, 42 + 2 * MathF.Sin(i * 1.7f), 7 + i * 3 % 4, 0.1f);
        Hill(45, 2.4f, 2.6f, Sky(new(0x3A, 0x4A, 0x78), new(0xDC, 0xE8, 0xF2), new(0xD0, 0xA4, 0xA8)));
        // the cottage
        p.Color = Sky(new(0x18, 0x14, 0x1C), new(0x7A, 0x54, 0x3C), new(0x50, 0x38, 0x3C));
        c.DrawRect(15, 42, 11, 7, p);
        using (var roof = new SKPath())
        {
            roof.MoveTo(13, 42.5f);
            roof.LineTo(20.5f, 36.5f);
            roof.LineTo(28, 42.5f);
            roof.Close();
            p.Color = Sky(new(0x5C, 0x70, 0x9C), new(0xFC, 0xFC, 0xFF), new(0xE8, 0xC0, 0xB8));
            c.DrawPath(roof, p);
        }
        p.Color = Blend(new SKColor(0xFF, 0xC8, 0x58), new SKColor(0x50, 0x48, 0x48), day * (1 - warm));
        c.DrawRect(17, 44, 2.4f, 2.6f, p);
        c.DrawRect(21.6f, 44, 2.4f, 2.6f, p);
        Hill(53, 2, 4.4f, Sky(new(0x54, 0x68, 0x98), new(0xF6, 0xFA, 0xFF), new(0xE8, 0xC4, 0xBC)));
        Fir(45, 58, 24, 0);
        Fir(53, 60, 17, 0.04f);
        Fir(5, 60, 18, 0);
        return s.Snapshot();
    }

    private void DrawWindow(SKCanvas c, in Glow light, float day, float warm, bool snow)
    {
        if (_view == null || MathF.Abs(_viewLight - day) > 0.02f || MathF.Abs(_viewWarm - warm) > 0.02f)
        {
            _view?.Dispose();
            (_viewLight, _viewWarm) = (day, warm);
            _view = View(day, warm);
        }
        var to = new SKRect(_window.Left * _s, Offset + _window.Top * _s, _window.Right * _s, Offset + _window.Bottom * _s);
        foreach (var pane in _panes)
        {
            c.Save();
            c.ClipRect(new SKRect(pane.Left * _s, Offset + pane.Top * _s, pane.Right * _s, Offset + pane.Bottom * _s), SKClipOperation.Intersect, true);
            c.DrawImage(_view, to, new SKSamplingOptions(SKFilterMode.Linear));
            if (snow)
                for (var layer = 0; layer < 3; layer++)
                {
                    _path.Rewind();
                    var size = (0.35f + 0.22f * layer) * MathF.Max(_s, 0.8f);
                    for (var i = 0; i < 22; i++)
                    {
                        var fall = 5 + layer * 4.5f + i % 5 * 0.6f;
                        var y = (i * 17.3f + _time * fall) % 70 - 2;
                        var x = ((i * 23.9f + layer * 7 + 3 * MathF.Sin(_time * 0.7f + i) + _time * 1.1f) % 62 + 62) % 62 - 2;
                        _path.AddCircle(to.Left + x / 58 * to.Width, to.Top + y / 66 * to.Height, size);
                    }
                    _fill.Color = Blend(new SKColor(0x98, 0xA8, 0xD0), SKColors.White, day).WithAlpha((byte)(130 + 50 * layer));
                    c.DrawPath(_path, _fill);
                }
            // Frost in the corners, and the fire mirrored in the glass.
            _fill.Color = new SKColor(0xE8, 0xF2, 0xFF, 70);
            c.DrawOval(pane.Left * _s, Offset + pane.Bottom * _s, 7 * _s, 4 * _s, _fill);
            c.DrawOval(pane.Right * _s, Offset + pane.Bottom * _s, 5 * _s, 3 * _s, _fill);
            c.Restore();
        }
        Shine(c, to.Left + 12 * _s, to.Bottom - 10 * _s, 13 * _s, new SKColor(0xFF, 0x80, 0x30), 0.16f * light.Left * (1 - 0.7f * day));
    }

    public void Dispose()
    {
        _room.Dispose();
        _cat?.Dispose();
        _tail?.Dispose();
        _view?.Dispose();
        _glow.Dispose();
        _opening.Dispose();
        _path.Dispose();
        _fill.Dispose();
        _line.Dispose();
        _glowPaint.Dispose();
        foreach (var f in _tints.Values) f.Dispose();
    }
}
