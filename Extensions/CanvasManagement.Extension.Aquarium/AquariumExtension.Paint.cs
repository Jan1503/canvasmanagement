using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Aquarium;

public sealed partial class AquariumExtension
{
    private const int CausticW = 96, CausticH = 22, SurfaceH = 8;
    private static readonly SKSamplingOptions Soft = new(SKFilterMode.Linear);
    private static readonly ushort[] RayIndex = { 0, 1, 3, 1, 4, 3, 1, 2, 4, 2, 5, 4, 3, 4, 6, 4, 7, 6, 4, 5, 7, 5, 8, 7, 6, 7, 9, 7, 10, 9, 7, 8, 10, 8, 11, 10 };

    private readonly SKPaint _fill = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
    private readonly SKPaint _line = new() { Style = SKPaintStyle.Stroke, IsAntialias = true, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round };
    private readonly SKPaint _add = new() { BlendMode = SKBlendMode.Plus, IsAntialias = true };
    private readonly SKPaint _multiply = new() { BlendMode = SKBlendMode.Multiply };
    private readonly SKPaint _rays = new() { BlendMode = SKBlendMode.Plus, Color = SKColors.White };
    private readonly SKPaint _tinted = new() { BlendMode = SKBlendMode.Plus };
    private readonly SKPaint _fluorescent = new()
    {
        BlendMode = SKBlendMode.Plus,
        ColorFilter = SKColorFilter.CreateColorMatrix(new[]
        {
            0.9f, -0.3f, -0.1f, 0, -0.1f,
            -0.3f, 0.8f, -0.1f, 0, -0.1f,
            0.1f, 0, 0.9f, 0, -0.05f,
            0, 0, 0, 1f, 0
        })
    };
    private readonly SKPath _path = new(), _path2 = new();
    private readonly SKBitmap _caustic = new(new SKImageInfo(CausticW, CausticH, SKColorType.Bgra8888, SKAlphaType.Premul));
    private readonly SKBitmap _surface = new(new SKImageInfo(CausticW, SurfaceH, SKColorType.Bgra8888, SKAlphaType.Premul));
    private readonly SKPoint[] _rayAt = new SKPoint[12];
    private readonly SKColor[] _rayColor = new SKColor[12];
    private readonly Dictionary<uint, SKColorFilter> _filters = new();
    private SKImage? _glow, _bubble;
    private int _frame;

    /// <summary>A plant: where it stands, how tall, kelp with leaves or a tuft of grass.</summary>
    private sealed record Plant(float X, float Y, float Height, float Phase, bool Kelp, int Seed);

    private void FreePictures()
    {
        _glow?.Dispose();
        _bubble?.Dispose();
        _glow = _bubble = null;
    }

    /// <summary>How much night and evening there is.</summary>
    private (float Night, float Evening) Daylight()
    {
        switch (Light)
        {
            case ReefLight.Evening: return (0, 1);
            case ReefLight.Night: return (1, 0);
            case ReefLight.Clock:
                var h = (float)Now().TimeOfDay.TotalHours;
                float Near(float at, float wide) => MathF.Max(0, 1 - MathF.Abs(h - at) / wide);
                var night = h < 12 ? 1 - Relief.Smooth(5.5f, 7.5f, h) : Relief.Smooth(19.5f, 21.5f, h);
                return (night, MathF.Min(1, 1.4f * MathF.Max(Near(6.8f, 1.2f), Near(19.3f, 2f))) * (1 - night * 0.6f));
            default: return (0, 0);
        }
    }

    /// <summary>Water between us and a thing takes the red away.</summary>
    private static SKColor Tint(float depth)
    {
        var d = Math.Clamp(depth, 0, 1);
        return new SKColor((byte)(255 - 135 * d), (byte)(255 - 74 * d), (byte)(255 - 26 * d));
    }

    private void Paint(SKCanvas c, int w, int h)
    {
        var (night, evening) = Daylight();
        var sun = (1 - night) * (1 - 0.35f * evening);
        _painter.Canvas = c;
        c.DrawImage(_reef!.Water, 0, 0);
        if (_frame++ % 2 == 0) MakeCaustics();
        PaintSurface(c, w, h, 0.35f + 0.65f * sun);
        if (ShowLightRays) PaintRays(c, w, h, 0.18f + 0.82f * sun, evening);

        _order.Clear();
        for (var i = 0; i < _schools.Count; i++) _order.Add((_schools[i].Depth, 0, i));
        for (var i = 0; i < _big.Count; i++) if (!_big[i].Away) _order.Add((_big[i].Depth, 1, i));
        for (var i = 0; i < _fish.Count; i++) _order.Add((_fish[i].Depth, 2, i));
        for (var i = 0; i < _jellies.Count; i++) _order.Add((0.3f + 0.001f * i, 3, i));
        _order.Sort(static (a, b) => b.Depth.CompareTo(a.Depth));

        // The far ones swim behind the reef.
        var k = 0;
        for (; k < _order.Count && _order[k].Depth > 0.55f; k++) PaintAnimal(c, _order[k].Kind, _order[k].Index);

        foreach (var p in _plants) if (p.Y < h * 0.82f) PaintPlant(c, p);
        foreach (var f in _reef.Fans)
            _painter.Sway(f.Skin, f.X, f.Y, f.Size, 0.1f * MathF.Sin(_t * 0.9f + f.Phase) + 0.03f * MathF.Sin(_t * 2.1f + f.Phase), Tint(0.25f));
        c.DrawImage(_reef.Middle, 0, 0);
        if (ShowLightRays)
            using (var img = SKImage.FromBitmap(_caustic))
            {
                _add.Color = SKColors.White.WithAlpha((byte)(95 * sun + 22));
                c.DrawImage(img, new SKRect(0, _reef.Horizon - h * 0.02f, w, h), Soft, _add);
            }
        foreach (var p in _plants) if (p.Y >= h * 0.82f) PaintPlant(c, p);

        foreach (var s in _shells) Lying(c, _shell[s.Variant % 3], s, 0.8f);
        foreach (var s in _stars) Lying(c, _star[s.Variant % 3], s, 0.62f);
        foreach (var s in _snails)
        {
            Shadow(c, s.X, s.Y + s.Size * 0.16f, s.Size * 0.6f);
            c.Save();
            c.Translate(s.X, s.Y);
            c.Scale(s.To * (1 + 0.05f * MathF.Sin(s.Phase * 2)), 1);
            _painter.Plain(_snail, s.Size, SKColors.White);
            c.Restore();
        }
        foreach (var crab in _crabs) PaintCrab(c, crab, h);
        foreach (var (x, y, size) in _reef.Anemones) PaintAnemone(c, x, y, size);
        foreach (var s in _horses)
        {
            c.Save();
            c.Translate(s.X + MathF.Sin(_t * 0.31f + s.Phase) * 8 * _s, s.Y + MathF.Sin(_t * 0.8f + s.Phase) * 4 * _s);
            c.RotateRadians(MathF.Sin(_t * 0.6f + s.Phase) * 0.09f);
            c.Scale(s.To, 1);
            _painter.Plain(_horse[s.Variant % 2], s.Size, SKColors.White);
            c.Restore();
        }
        for (; k < _order.Count; k++) PaintAnimal(c, _order[k].Kind, _order[k].Index);
        PaintBubbles(c);
        c.DrawImage(_reef.Front, 0, 0);
        PaintDust(c, w, h);

        if (night > 0.01f || evening > 0.01f)
        {
            float Grade(float eve, float dark) => (1 + (eve - 1) * evening) * (1 + (dark - 1) * night);
            _multiply.Color = new SKColor((byte)(255 * Grade(0.98f, 0.17f)), (byte)(255 * Grade(0.72f, 0.31f)), (byte)(255 * Grade(0.66f, 0.58f)));
            c.DrawRect(0, 0, w, h, _multiply);
        }
        if (night > 0.02f) PaintNight(c, w, h, night);
    }

    private void PaintAnimal(SKCanvas c, int kind, int i)
    {
        switch (kind)
        {
            case 0:
                var school = _schools[i];
                var skin = _skins[school.Species];
                var tint = Tint(school.Depth * 0.6f);
                foreach (ref var m in school.Mates.AsSpan())
                    _painter.Fish(skin, m.X, m.Y, school.Length * m.Size, m.Yaw, Math.Clamp(m.Vy / (MathF.Abs(m.Vx) + school.Length), -0.4f, 0.4f), m.Phase, 0.2f, 4.5f, tint);
                break;
            case 1:
                PaintBig(c, _big[i]);
                break;
            case 2:
                var f = _fish[i];
                _painter.Fish(_skins[f.Species], f.X, f.Y, f.Length * (1 - 0.3f * f.Depth), f.Yaw, f.Pitch, f.Phase, f.Beat, 4.2f, Tint(f.Depth * 0.8f));
                break;
            default:
                PaintJelly(c, _jellies[i], 1);
                break;
        }
    }

    private void PaintBig(SKCanvas c, Traveller b)
    {
        var tint = Tint(b.Depth * 0.8f);
        var size = b.Length * (1 - 0.25f * b.Depth);
        switch (b.Kind)
        {
            case Big.Shark:
                _painter.Fish(_shark, b.X, b.Y, size, b.To > 0 ? 0.12f : MathF.PI - 0.12f, b.Pitch, b.Phase, 0.17f, 5f, tint);
                break;
            case Big.Manta:
                _painter.Manta(_manta, b.X, b.Y, size, b.To, -b.Pitch, b.Phase, tint);
                break;
            default:
                var beat = MathF.Sin(b.Phase);
                var twist = MathF.Cos(b.Phase);
                c.Save();
                c.Translate(b.X, b.Y - beat * size * 0.03f);
                c.Scale(-b.To, 1);
                c.RotateRadians(-b.Pitch);
                c.Translate(-0.4f * size, 0);
                Flipper(0.3f, -0.02f, 0.75f, 0.62f);
                _painter.Plain(_turtle, size, tint);
                Flipper(0.2f, 0.1f, 1, 1);
                c.Restore();
                break;

                void Flipper(float x, float y, float scale, float light)
                {
                    c.Save();
                    c.Translate(x * size, y * size);
                    c.RotateRadians(0.5f + beat * 0.95f);
                    c.Scale(scale, scale * (0.78f + 0.3f * twist));
                    _painter.Plain(_flipper, size, Painter.Shade(tint, light));
                    c.Restore();
                }
        }
    }

    private void PaintJelly(SKCanvas c, Jelly j, float strength)
    {
        var q = j.Squeeze;
        var r = j.Size;
        var wide = r * (1.05f - 0.3f * q);
        var tall = r * (0.85f + 0.3f * q);
        c.Save();
        c.Translate(j.X, j.Y);
        c.RotateRadians(j.Tilt);
        byte A(int a) => (byte)(a * strength);

        // Tentacles first: fine ones at the rim, frilly arms in the middle.
        _line.StrokeWidth = MathF.Max(0.7f, 0.75f * _s);
        _line.Color = j.Color.WithAlpha(A(130));
        _path.Rewind();
        for (var i = 0; i < 9; i++)
        {
            var x = (i / 8f - 0.5f) * 1.8f * wide;
            _path.MoveTo(x, 0);
            for (var s = 1; s <= 6; s++)
                _path.LineTo(x * (1 - s * 0.05f) + MathF.Sin(j.Phase * 0.9f - s * 0.75f + i) * r * 0.06f * s,
                    s * r * (0.36f + 0.08f * (i * 7 % 5)) * (1 + q * 0.12f));
        }
        c.DrawPath(_path, _line);
        _line.StrokeWidth = MathF.Max(1, 1.9f * _s);
        _line.Color = j.Color.WithAlpha(A(150));
        _path.Rewind();
        for (var i = 0; i < 3; i++)
        {
            var x = (i - 1) * wide * 0.3f;
            _path.MoveTo(x, 0);
            for (var s = 1; s <= 5; s++)
                _path.LineTo(x + MathF.Sin(j.Phase * 0.8f - s * 0.9f + i * 2) * r * 0.1f * s, s * r * 0.33f);
        }
        c.DrawPath(_path, _line);

        // The bell: clear skin, a brighter rim, the rings inside.
        _path.Rewind();
        _path.MoveTo(-wide, 0);
        _path.CubicTo(-wide * 1.05f, -tall * 1.25f, wide * 1.05f, -tall * 1.25f, wide, 0);
        _path.QuadTo(wide * 0.7f, r * 0.16f, wide * 0.5f, 0);
        _path.QuadTo(wide * 0.25f, r * 0.18f, 0, 0);
        _path.QuadTo(-wide * 0.25f, r * 0.18f, -wide * 0.5f, 0);
        _path.QuadTo(-wide * 0.7f, r * 0.16f, -wide, 0);
        _fill.Color = j.Color.WithAlpha(A(115));
        c.DrawPath(_path, _fill);
        _fill.Color = SKColors.White.WithAlpha(A(95));
        c.DrawOval(-wide * 0.18f, -tall * 0.62f, wide * 0.5f, tall * 0.2f, _fill);
        _fill.Color = new SKColor((byte)(j.Color.Red * 0.8f), (byte)(j.Color.Green * 0.55f), (byte)(j.Color.Blue * 0.85f), A(150));
        for (var i = 0; i < 3; i++) c.DrawOval((i - 1) * wide * 0.42f, -tall * 0.34f, wide * 0.17f, tall * 0.15f, _fill);
        _line.StrokeWidth = MathF.Max(0.7f, 0.9f * _s);
        _line.Color = Painter.Shade(j.Color, 1.25f).WithAlpha(A(220));
        c.DrawPath(_path, _line);
        c.Restore();
    }

    private void Shadow(SKCanvas c, float x, float y, float half)
    {
        _fill.Color = new SKColor(40, 34, 30, 85);
        c.DrawOval(x, y, half, half * 0.26f, _fill);
    }

    private void Lying(SKCanvas c, Skin skin, Settler s, float flat)
    {
        Shadow(c, s.X + s.Size * 0.1f, s.Y + s.Size * 0.22f * flat, s.Size * 0.62f);
        c.Save();
        c.Translate(s.X, s.Y);
        c.Scale(1, flat); // seen from the side: what lies flat looks shorter
        c.RotateRadians(s.Angle);
        _painter.Plain(skin, s.Size, SKColors.White);
        c.Restore();
    }

    private void PaintCrab(SKCanvas c, Crab crab, int h)
    {
        var z = crab.Size * (0.72f + 0.38f * crab.Depth);
        var floor = _reef!.Horizon + (h - _reef.Horizon) * (0.14f + 0.78f * crab.Depth);
        var up = z * (0.33f + 0.025f * MathF.Sin(crab.Walk * 2) + 0.012f * MathF.Sin(crab.Bob));
        Shadow(c, crab.X, floor + z * 0.02f, z);
        c.Save();
        c.Translate(crab.X, floor - up);

        // Four legs a side: hip, high knee, foot. They step in two groups, as crabs do.
        for (var side = -1; side <= 1; side += 2)
        for (var i = 3; i >= 0; i--)
        {
            var step = crab.Walk + i % 2 * MathF.PI + (side > 0 ? 0.6f : 0);
            var swing = MathF.Sin(step) * 0.09f * z;
            var lift = MathF.Max(0, MathF.Cos(step)) * 0.07f * z;
            var hipX = side * z * (0.36f - i * 0.045f);
            var hipY = z * i * 0.045f;
            var footX = side * z * (1.1f - i * 0.17f) + swing;
            var footY = up + z * (0.03f * i - 0.05f) - lift;
            var kneeX = side * z * (0.84f - i * 0.12f) + swing * 0.6f;
            var kneeY = -z * (0.2f - i * 0.06f) - lift * 0.6f;
            _path.Rewind();
            _path.MoveTo(hipX, hipY);
            _path.LineTo(kneeX, kneeY);
            _path.LineTo(kneeX * 0.4f + footX * 0.6f + side * z * 0.06f, kneeY + (footY - kneeY) * 0.45f);
            _path.LineTo(footX, footY);
            TwoTone(c, new SKColor(0x7A, 0x18, 0x10), MathF.Max(1.4f, z * 0.085f), new SKColor(0xF0, 0x62, 0x30), MathF.Max(0.7f, z * 0.045f));
        }

        for (var side = -1; side <= 1; side += 2)
        {
            var waves = crab.Wave > 0 && side < 0 == crab.LeftClaw;
            var raise = waves ? 0.5f + 0.5f * MathF.Sin(crab.Bob * 3) : 0;
            var wristX = side * z * (0.66f + 0.06f * raise);
            var wristY = -z * (0.2f + 0.26f * raise);
            _path.Rewind();
            _path.MoveTo(side * z * 0.38f, -z * 0.04f);
            _path.LineTo(side * z * 0.63f, -z * (0.02f + 0.16f * raise));
            _path.LineTo(wristX, wristY);
            TwoTone(c, new SKColor(0x8A, 0x1C, 0x12), MathF.Max(2, z * 0.16f), new SKColor(0xE4, 0x48, 0x22), MathF.Max(1.2f, z * 0.1f));
            c.Save();
            c.Translate(wristX, wristY);
            c.Scale(-side, 1);
            c.RotateRadians(-0.12f + 0.35f * raise);
            c.Save();
            c.Translate(-z * 0.055f, -z * 0.3f);
            c.RotateRadians(-0.05f - 0.65f * crab.Open);
            _painter.Plain(_finger, z * 1.05f, SKColors.White);
            c.Restore();
            _painter.Plain(_claw, z * 1.05f, SKColors.White);
            c.Restore();
        }
        _painter.Plain(_crab, z, SKColors.White);
        c.Restore();
    }

    private void TwoTone(SKCanvas c, SKColor under, float wide, SKColor over, float narrow)
    {
        _line.Color = under;
        _line.StrokeWidth = wide;
        c.DrawPath(_path, _line);
        _line.Color = over;
        _line.StrokeWidth = narrow;
        c.DrawPath(_path, _line);
    }

    private void PaintAnemone(SKCanvas c, float x, float y, float size)
    {
        // The foot, then rows of soft arms, the back row first and darker.
        _fill.Color = new SKColor(0x8E, 0x3C, 0x62);
        c.DrawOval(x, y - size * 0.06f, size * 0.4f, size * 0.24f, _fill);
        for (var row = 0; row < 3; row++)
        {
            _path.Rewind();
            _path2.Rewind();
            var n = 11 - row;
            for (var i = 0; i < n; i++)
            {
                var t = (i / (n - 1f) - 0.5f) * 2;
                var sway = MathF.Sin(_t * 1.15f + i * 0.5f + row) * 0.16f + MathF.Sin(_t * 0.63f + t * 2) * 0.14f;
                var len = size * (0.92f - 0.16f * row - 0.24f * t * t);
                var angle = t * (1.02f + 0.1f * row) + sway;
                var x0 = x + t * size * 0.34f;
                var y0 = y - size * (0.22f - 0.09f * row) + t * t * size * 0.06f;
                var x2 = x0 + MathF.Sin(angle) * len;
                var y2 = y0 - MathF.Cos(angle) * len;
                _path.MoveTo(x0, y0);
                _path.QuadTo(x0 + MathF.Sin(angle * 0.45f) * len * 0.55f, y0 - len * 0.55f, x2, y2);
                _path2.AddCircle(x2, y2, MathF.Max(0.7f, size * 0.055f));
            }
            TwoTone(c, row switch { 0 => new SKColor(0x4E, 0x2C, 0x50), 1 => new SKColor(0x7A, 0x3E, 0x58), _ => new SKColor(0x9A, 0x50, 0x5C) }, MathF.Max(1.6f, size * 0.12f),
                row switch { 0 => new SKColor(0x8E, 0x58, 0x78), 1 => new SKColor(0xC8, 0x84, 0x8E), _ => new SKColor(0xF0, 0xB4, 0xA0) }, MathF.Max(0.9f, size * 0.062f));
            _fill.Color = row switch { 0 => new SKColor(0xC8, 0x80, 0xC0), 1 => new SKColor(0xF0, 0xA8, 0xD8), _ => new SKColor(0xFF, 0xDC, 0xF0) };
            c.DrawPath(_path2, _fill);
        }
    }

    private void PaintPlant(SKCanvas c, Plant p)
    {
        // The same numbers every frame: the plant keeps its shape.
        var rnd = (uint)p.Seed * 2654435761u + 1;
        float N()
        {
            rnd ^= rnd << 13;
            rnd ^= rnd >> 17;
            rnd ^= rnd << 5;
            return (rnd & 0xFFFF) / 65535f;
        }

        var light = p.Y < _pool.Height * 0.82f ? 0.72f : 1f;
        if (!p.Kelp)
        {
            // A tuft of grass: tapered blades in two greens.
            for (var tone = 0; tone < 2; tone++)
            {
                _path.Rewind();
                for (var i = 0; i < 9; i++)
                {
                    var x = p.X + (N() - 0.5f) * p.Height * 0.34f;
                    var len = p.Height * (0.4f + 0.45f * N());
                    var lean = (N() - 0.5f) * 0.5f;
                    var b = MathF.Max(0.9f, p.Height * 0.022f);
                    var foot = p.Y + (i % 4) * 1.6f * _s;
                    var bend = (lean + 0.2f * MathF.Sin(_t * 0.95f + p.Phase + i * 0.35f)) * len;
                    _path.MoveTo(x - b, foot);
                    _path.CubicTo(x - b, foot - len * 0.4f, x + bend * 0.3f - b, foot - len * 0.7f, x + bend, foot - len);
                    _path.CubicTo(x + bend * 0.3f + b, foot - len * 0.7f, x + b, foot - len * 0.4f, x + b, foot);
                    _path.Close();
                }
                _fill.Color = Painter.Shade(tone == 0 ? new SKColor(0x2E, 0x7A, 0x3A) : new SKColor(0x6C, 0xC0, 0x4A), light);
                c.DrawPath(_path, _fill);
            }
            return;
        }

        // Kelp: a stem that gives way to the water, leaves left and right with a lighter half.
        _path.Rewind();
        _path2.Rewind();
        const int parts = 9;
        Span<SKPoint> stem = stackalloc SKPoint[parts + 1];
        for (var i = 0; i <= parts; i++)
        {
            var t = i / (float)parts;
            var off = (MathF.Sin(_t * 0.8f + p.Phase - t * 2.4f) * 0.11f + MathF.Sin(_t * 0.37f + p.Phase) * 0.08f) * t * p.Height;
            stem[i] = new SKPoint(p.X + off, p.Y - t * p.Height);
        }
        for (var i = 1; i <= parts; i++)
        {
            var len = p.Height * (0.21f - 0.1f * i / parts) * (0.85f + 0.3f * N());
            for (var side = -1; side <= 1; side += 2)
            {
                var top = i == parts;
                if (top && side > 0) continue;
                var a = top ? -MathF.PI / 2 : side > 0 ? -0.5f : MathF.PI + 0.5f;
                a += 0.28f * MathF.Sin(_t * 1.25f + p.Phase - i * 0.6f + side);
                var at = top ? stem[i] : new SKPoint((stem[i].X + stem[i - 1].X) / 2, (stem[i].Y + stem[i - 1].Y) / 2 + side * p.Height * 0.02f);
                float ux = MathF.Cos(a), uy = MathF.Sin(a), nx = -uy, ny = ux;
                var tipX = at.X + ux * len;
                var tipY = at.Y + uy * len;
                var midX = at.X + ux * len * 0.45f;
                var midY = at.Y + uy * len * 0.45f;
                var b = len * 0.3f;
                _path.MoveTo(at.X, at.Y);
                _path.QuadTo(midX + nx * b, midY + ny * b, tipX, tipY);
                _path.QuadTo(midX - nx * b, midY - ny * b, at.X, at.Y);
                var u = side > 0 ? -1 : 1;
                _path2.MoveTo(at.X, at.Y);
                _path2.QuadTo(midX + nx * b * u, midY + ny * b * u, tipX, tipY);
                _path2.Close();
            }
        }
        _fill.Color = Painter.Shade(new SKColor(0x5A, 0x78, 0x1E), light);
        c.DrawPath(_path, _fill);
        _fill.Color = Painter.Shade(new SKColor(0xA4, 0xB0, 0x34), light);
        c.DrawPath(_path2, _fill);
        _path.Rewind();
        _path.MoveTo(stem[0]);
        for (var i = 1; i <= parts; i++) _path.LineTo(stem[i]);
        _line.Color = Painter.Shade(new SKColor(0x6E, 0x5C, 0x1E), light);
        _line.StrokeWidth = MathF.Max(1, p.Height * 0.02f);
        c.DrawPath(_path, _line);
    }

    private void PaintBubbles(SKCanvas c)
    {
        if (_bubbles.Length == 0) return;
        _bubble ??= MakeBubble();
        foreach (ref var b in _bubbles.AsSpan())
        {
            // They grow on the way up.
            var r = b.Size * (1.25f - 0.45f * b.Y / _pool.Height);
            var squash = 1 + 0.12f * MathF.Sin(b.Phase * 1.7f);
            c.DrawImage(_bubble, new SKRect(b.X - r * squash, b.Y - r / squash, b.X + r * squash, b.Y + r / squash),
                new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        }
    }

    private static SKImage MakeBubble()
    {
        using var s = SKSurface.Create(new SKImageInfo(48, 48, SKColorType.Bgra8888, SKAlphaType.Premul));
        s.Canvas.Clear(SKColors.Transparent);
        using var p = new SKPaint { IsAntialias = true };
        using (var shader = SKShader.CreateRadialGradient(new SKPoint(24, 24), 24,
                   new[] { new SKColor(200, 240, 255, 18), new SKColor(200, 240, 255, 50), new SKColor(225, 250, 255, 215), new SKColor(225, 250, 255, 0) },
                   new[] { 0, 0.6f, 0.88f, 1 }, SKShaderTileMode.Clamp))
        {
            p.Shader = shader;
            s.Canvas.DrawCircle(24, 24, 24, p);
            p.Shader = null;
        }
        p.Color = SKColors.White.WithAlpha(245);
        s.Canvas.DrawOval(16, 15, 6, 4.5f, p);
        p.Color = SKColors.White.WithAlpha(110);
        s.Canvas.DrawOval(31, 34, 4, 3, p);
        return s.Snapshot();
    }

    private SKImage Glow()
    {
        if (_glow != null) return _glow;
        using var s = SKSurface.Create(new SKImageInfo(64, 64, SKColorType.Bgra8888, SKAlphaType.Premul));
        s.Canvas.Clear(SKColors.Transparent);
        using var shader = SKShader.CreateRadialGradient(new SKPoint(32, 32), 32,
            new[] { SKColors.White, new SKColor(255, 255, 255, 90), new SKColor(255, 255, 255, 22), SKColors.White.WithAlpha(0) },
            new[] { 0, 0.25f, 0.6f, 1 }, SKShaderTileMode.Clamp);
        using var p = new SKPaint { Shader = shader };
        s.Canvas.DrawRect(0, 0, 64, 64, p);
        return _glow = s.Snapshot();
    }

    private void Shine(SKCanvas c, float x, float y, float r, SKColor color, float strength)
    {
        var key = (uint)color;
        if (!_filters.TryGetValue(key, out var f)) _filters[key] = f = SKColorFilter.CreateBlendMode(color, SKBlendMode.SrcIn);
        _tinted.ColorFilter = f;
        _tinted.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(strength, 0, 1)));
        c.DrawImage(Glow(), new SKRect(x - r, y - r, x + r, y + r), Soft, _tinted);
    }

    /// <summary>Specks that drift through the light.</summary>
    private void PaintDust(SKCanvas c, int w, int h)
    {
        _path.Rewind();
        for (var i = 0; i < 46; i++)
        {
            var x = Part(i * 0.618034f) * w + MathF.Sin(_t * 0.23f + i) * 9 * _s + _t * 1.4f * _s;
            var y = Part(i * 0.7548f) * h * 0.85f + MathF.Sin(_t * 0.31f + i * 2) * 6 * _s;
            _path.AddCircle((x % w + w) % w, y, 0.5f + 0.18f * (i % 3));
        }
        _fill.Color = new SKColor(225, 245, 255, 62);
        c.DrawPath(_path, _fill);
    }

    private static float Part(float x) => x - MathF.Floor(x);

    /// <summary>At night the corals fluoresce, the jellyfish are lamps and the plankton sparkles.</summary>
    private void PaintNight(SKCanvas c, int w, int h, float night)
    {
        _fluorescent.Color = SKColors.White.WithAlpha((byte)(64 * night * (0.85f + 0.15f * MathF.Sin(_t * 0.5f))));
        c.DrawImage(_reef!.Middle, 0, 0, _fluorescent);
        c.DrawImage(_reef.Front, 0, 0, _fluorescent);
        foreach (var (x, y, size) in _reef.Anemones) Shine(c, x, y - size * 0.7f, size * 1.9f, new SKColor(0x60, 0xFF, 0xD8), 0.28f * night);
        foreach (var j in _jellies)
        {
            Shine(c, j.X, j.Y + j.Size * 0.3f, j.Size * (4.6f + j.Squeeze), j.Color, 0.5f * night);
            PaintJelly(c, j, 0.8f * night);
        }
        for (var i = 0; i < 34; i++)
        {
            var twinkle = MathF.Sin(_t * (0.5f + 0.05f * (i % 9)) + i * 2.4f);
            if (twinkle < 0.35f) continue;
            var x = Part(i * 0.618034f + 0.3f) * w + MathF.Sin(_t * 0.2f + i) * 12 * _s;
            var y = Part(i * 0.7548f + 0.1f) * h * 0.9f + MathF.Cos(_t * 0.17f + i) * 8 * _s;
            Shine(c, x, y, MathF.Max(1.6f, 2.6f * _s), new SKColor(0x70, 0xF0, 0xFF), (twinkle - 0.35f) * 1.4f * night);
        }
    }

    private void PaintSurface(SKCanvas c, int w, int h, float strength)
    {
        using var img = SKImage.FromBitmap(_surface);
        _add.Color = SKColors.White.WithAlpha((byte)(165 * strength));
        c.DrawImage(img, new SKRect(0, 0, w, h * 0.12f), Soft, _add);
    }

    private void PaintRays(SKCanvas c, int w, int h, float strength, float evening)
    {
        var tint = Relief.Mix(new(0.72f, 0.95f, 1f), new(1f, 0.72f, 0.5f), evening);
        for (var i = 0; i < 8; i++)
        {
            // Fan out from a sun above the picture; each ray comes and goes on its own.
            var a = (i - 3.3f) * 0.2f + 0.05f * MathF.Sin(_t * 0.13f + i * 1.9f);
            var power = SmoothNoise.At(_t * 0.22f + i * 7.3f, i * 3.1f, 5);
            power = MathF.Max(0, power - 0.22f) * 0.5f * strength;
            var top = w * 0.42f + MathF.Tan(a) * h * 0.45f;
            var bottom = w * 0.42f + MathF.Tan(a) * h * 1.45f;
            var half = w * (0.012f + 0.013f * (i * 5 % 4));
            for (var row = 0; row < 4; row++)
            {
                var t = row / 3f;
                var x = top + (bottom - top) * t;
                var wide = half * (0.7f + 1.5f * t);
                var alpha = power * row switch { 0 => 0.85f, 1 => 0.75f, 2 => 0.34f, _ => 0 };
                for (var k = 0; k < 3; k++)
                {
                    _rayAt[row * 3 + k] = new SKPoint(x + (k - 1) * wide, h * 0.93f * t);
                    _rayColor[row * 3 + k] = new SKColor((byte)(tint.X * 255), (byte)(tint.Y * 255), (byte)(tint.Z * 255), (byte)(k == 1 ? alpha * 255 : 0));
                }
            }
            using var v = SKVertices.CreateCopy(SKVertexMode.Triangles, _rayAt, null, _rayColor, RayIndex);
            c.DrawVertices(v, SKBlendMode.Modulate, _rays);
        }
    }

    /// <summary>The net of light that waves throw on the sand, made small and then stretched over it.</summary>
    private void MakeCaustics()
    {
        var floor = _caustic.GetPixelSpan();
        for (var y = 0; y < CausticH; y++)
        {
            var depth = 1 / (0.22f + y / (float)CausticH);
            var fade = Relief.Smooth(0, 0.35f, y / (float)CausticH);
            for (var x = 0; x < CausticW; x++)
                Put(floor, y * CausticW + x, Ripple((x / (float)CausticW - 0.5f) * depth * 5.2f + 40, depth * 3.1f + 20) * fade);
        }
        var top = _surface.GetPixelSpan();
        for (var y = 0; y < SurfaceH; y++)
        for (var x = 0; x < CausticW; x++)
            Put(top, y * CausticW + x, (0.22f + 1.1f * Ripple(x * 0.11f, (SurfaceH - y) * 0.42f)) * MathF.Pow(1 - y / (float)SurfaceH, 1.6f));

        static void Put(Span<byte> to, int i, float v)
        {
            var b = (byte)(255 * Math.Clamp(v, 0, 1));
            to[i * 4] = to[i * 4 + 3] = b;
            to[i * 4 + 1] = (byte)(b * 0.98f);
            to[i * 4 + 2] = (byte)(b * 0.86f);
        }
    }

    /// <summary>Waves that bend each other; where they meet, light gathers in lines.</summary>
    private float Ripple(float x, float y)
    {
        var t = _t * 0.55f;
        float ix = x, iy = y, sum = 0;
        for (var n = 0; n < 3; n++)
        {
            var tt = t * (1 - 0.6f / (n + 1)) + n;
            var nx = x + MathF.Cos(tt - ix) + MathF.Sin(tt + iy);
            iy = y + MathF.Sin(tt - iy) + MathF.Cos(tt + ix);
            ix = nx;
            var a = MathF.Sin(ix + tt);
            var b = MathF.Cos(iy + tt);
            sum += MathF.Min(1, 0.16f / MathF.Sqrt(a * a + b * b + 0.0004f));
        }
        sum /= 3;
        return MathF.Min(1, sum * sum * 2.4f);
    }
}
