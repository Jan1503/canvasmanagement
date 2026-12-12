using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.AnalogClock;

// What stands still: dial, rim, marks, numerals.
public sealed partial class AnalogClockExtension
{
    private const float SmallDial = 0.2f;
    private static readonly string[] RomanNumerals = ["XII", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI"];
    private static readonly float[] Orbits = [0.36f, 0.62f, 0.88f];

    private float RingWidth => _r * 0.17f;

    private void DrawStill(int width, int height, DateTime now)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var c = new SKCanvas(bitmap))
        {
            c.Clear(SKColors.Transparent);
            c.Translate(width / 2f, height / 2f);
            switch (ClockStyle)
            {
                case ClockStyle.Minimalist: Minimalist(c); break;
                case ClockStyle.Roman: Roman(c); break;
                case ClockStyle.Modern: Modern(c); break;
                case ClockStyle.Railway: Railway(c); break;
                case ClockStyle.Skeleton: Skeleton(c); break;
                case ClockStyle.Retro: Retro(c); break;
                case ClockStyle.Neon: Neon(c); break;
                case ClockStyle.Diver: Diver(c); break;
                case ClockStyle.Chronograph: Chronograph(c); break;
                case ClockStyle.Rings: Rings(c); break;
                case ClockStyle.Radar: Radar(c); break;
                case ClockStyle.Orbit: Orbit(c); break;
                default: Classic(c); break;
            }
            if (ShowDate) DateWindow(c, now);
        }
        _parts.Still = _parts.Own(SKImage.FromBitmap(bitmap));
    }

    private void Classic(SKCanvas c)
    {
        var inner = Face(c, 0.07f);
        Marks(c, inner - 1, _r * 0.1f, _r * 0.045f, Math.Max(1.2f, _r * 0.035f));
        Numerals(c, inner - _r * 0.15f, null);
        Hands(Dauphine(_r * 0.5f, _r * 0.1f), Dauphine(_r * 0.78f, _r * 0.08f), Needle(_r * 0.84f));
    }

    private void Minimalist(SKCanvas c)
    {
        if (_look.Face.Alpha > 0) Face(c, 0);
        if (ShowTickMarks)
            for (var i = 0; i < 12; i++)
                Dot(c, i * 30, _r * 0.93f, Math.Max(0.7f, _r * (i % 3 == 0 ? 0.05f : 0.025f)),
                    i == 0 ? _look.Second : _look.Marks);
        Hands(Baton(_r * 0.5f, 0, _r * 0.1f), Baton(_r * 0.82f, 0, _r * 0.065f),
            Baton(_r * 0.86f, _r * 0.18f, _r * 0.03f));
    }

    private void Roman(SKCanvas c)
    {
        var inner = Face(c, 0.09f);
        Marks(c, inner - 1, _r * 0.05f, _r * 0.03f, Math.Max(1, _r * 0.03f));
        Numerals(c, inner - _r * 0.07f, RomanNumerals);
        Hands(Breguet(_r * 0.5f, _r * 0.07f), Breguet(_r * 0.78f, _r * 0.055f), Needle(_r * 0.84f));
    }

    private void Modern(SKCanvas c)
    {
        var inner = Face(c, 0.03f);
        Marks(c, inner - _r * 0.07f, _r * 0.13f, _r * 0.03f, Math.Max(1.2f, _r * 0.04f));
        Hands(Baton(_r * 0.48f, _r * 0.1f, _r * 0.1f), Baton(_r * 0.74f, _r * 0.1f, _r * 0.07f), Needle(_r * 0.8f));
    }

    private void Railway(SKCanvas c)
    {
        var inner = Face(c, 0.05f);
        Marks(c, inner - _r * 0.03f, _r * 0.22f, _r * 0.07f, Math.Max(1.6f, _r * 0.075f), Math.Max(0.8f, _r * 0.03f));
        Hands(Bar(_r * 0.56f, _r * 0.2f, _r * 0.13f, _r * 0.105f), Bar(_r * 0.86f, _r * 0.2f, _r * 0.105f, _r * 0.075f),
            Paddle());
    }

    private void Skeleton(SKCanvas c)
    {
        if (_look.Face.Alpha > 0) Face(c, 0);
        var rim = _look.Rim.Alpha > 0 ? _r * 0.035f * BorderWidth : 0;
        Rim(c, _r, rim);
        Marks(c, _r - rim - 1, _r * 0.15f, _r * 0.04f, Math.Max(1.2f, _r * 0.045f));
        Hands(Outlined(_r * 0.5f, _r * 0.13f), Outlined(_r * 0.78f, _r * 0.1f), Needle(_r * 0.84f));
        _parts.Wheel = _parts.Own(Wheel());
    }

    private void Retro(SKCanvas c)
    {
        var inner = Face(c, 0.11f);
        // rings like on a seventies wallpaper
        SKColor[] rings =
        [
            _look.Second, ClockLook.Mix(_look.Second, new SKColor(0xFFFFC94D), 0.6f),
            _look.Rim.Alpha == 0 ? _look.Marks : _look.Rim
        ];
        for (var i = 0; i < 3; i++)
        {
            _fill.Color = rings[i];
            c.DrawCircle(0, 0, _r * (0.42f - i * 0.1f), _fill);
        }
        _fill.Color = _look.Face;
        c.DrawCircle(0, 0, _r * 0.13f, _fill);
        if (ShowTickMarks)
            for (var i = 0; i < 12; i++) Dot(c, i * 30, inner - _r * 0.06f, Math.Max(0.8f, _r * 0.03f), _look.Second);
        Numerals(c, inner - _r * 0.15f, null);
        Hands(Baton(_r * 0.47f, _r * 0.08f, _r * 0.14f), Baton(_r * 0.76f, _r * 0.08f, _r * 0.1f), Needle(_r * 0.8f));
    }

    private void Neon(SKCanvas c)
    {
        Ball(c, 0, 0, _r, _look.Face);
        var rim = _look.Rim.Alpha > 0;
        if (rim)
        {
            using var ring = new SKPath();
            ring.AddCircle(0, 0, _r * 0.9f);
            Tube(c, ring, _look.Rim, Math.Max(1, _r * 0.02f * BorderWidth));
        }
        if (ShowTickMarks)
            for (var i = 0; i < 12; i++)
            {
                using var mark = new SKPath();
                mark.MoveTo(Polar(i * 30, _r * 0.76f));
                mark.LineTo(Polar(i * 30, _r * (i % 3 == 0 ? 0.6f : 0.7f)));
                Tube(c, mark, i % 3 == 0 || !rim ? _look.Marks : _look.Rim, Math.Max(1, _r * 0.03f));
            }
        Hands(Line(_r * 0.42f), Line(_r * 0.66f), Line(_r * 0.76f));
    }

    private void Diver(SKCanvas c)
    {
        var bezel = _look.Rim.Alpha > 0 ? _r * 0.1f * BorderWidth : 0;
        var inner = _r - bezel;
        if (bezel > 0)
        {
            Ring(c, _r, bezel, _look.Rim);
            for (var i = 1; i < 12; i++)
                if (i % 3 == 0) Spoke(c, i * 30, _r - bezel * 0.2f, inner + bezel * 0.2f, Math.Max(1.2f, _r * 0.045f), SKColors.White);
                else Dot(c, i * 30, _r - bezel / 2, Math.Max(0.7f, bezel * 0.13f), SKColors.White);
            Triangle(c, _r - bezel * 0.15f, inner + bezel * 0.15f, bezel * 0.42f, SKColors.White);
        }
        Ball(c, 0, 0, inner, _look.Face);
        if (ShowTickMarks)
        {
            if (_r >= 34) Minutes(c, inner - 1, _r * 0.03f, 0.8f, ClockLook.Mix(_look.Marks, _look.Face, 0.45f));
            for (var i = 1; i < 12; i++)
                if (i % 3 == 0) Spoke(c, i * 30, inner - _r * 0.06f, inner - _r * 0.24f, _r * 0.085f, _look.Marks);
                else Dot(c, i * 30, inner - _r * 0.13f, _r * 0.055f, _look.Marks);
            Triangle(c, inner - _r * 0.05f, inner - _r * 0.23f, _r * 0.1f, _look.Marks);
        }
        var second = Needle(_r * 0.7f);
        second.AddCircle(0, -_r * 0.42f, _r * 0.055f);
        Hands(Sword(_r * 0.42f, _r * 0.17f), Sword(_r * 0.66f, _r * 0.13f), second);
        if (_r < 20) return;
        _parts.Hour = _parts.Hour with
            { Inlay = _parts.Own(Sword(_r * 0.37f, _r * 0.09f, _r * 0.12f)), InlayColor = _look.Marks };
        _parts.Minute = _parts.Minute with
            { Inlay = _parts.Own(Sword(_r * 0.61f, _r * 0.06f, _r * 0.12f)), InlayColor = _look.Marks };
    }

    private void Chronograph(SKCanvas c)
    {
        var bezel = _look.Rim.Alpha > 0 ? _r * 0.055f * BorderWidth : 0;
        var inner = _r - bezel;
        if (bezel > 0)
        {
            Ring(c, _r, bezel, _look.Rim);
            if (_r >= 34)
                for (var i = 0; i < 60; i += 2)
                    Spoke(c, i * 6, _r - bezel * 0.3f, inner + bezel * 0.25f, 0.8f,
                        ClockLook.Lighter(_look.Rim, i % 5 == 0 ? 0.9f : 0.45f));
        }
        Ball(c, 0, 0, inner, _look.Face);
        Marks(c, inner - 1, _r * 0.13f, _r * 0.04f, Math.Max(1.2f, _r * 0.05f));
        if (_r >= 24)
            foreach (var (x, y) in SmallDials())
            {
                var size = _r * SmallDial;
                Ball(c, x, y, size, _look.Marks);
                _fill.Color = ClockLook.Mix(_look.Marks, _look.Face, 0.8f);
                for (var i = 0; i < 12; i += _r >= 40 ? 1 : 3)
                {
                    var p = Polar(i * 30, size * 0.82f);
                    c.DrawCircle(x + p.X, y + p.Y, Math.Max(0.5f, _r * 0.011f), _fill);
                }
            }
        Hands(Baton(_r * 0.48f, _r * 0.08f, _r * 0.085f), Baton(_r * 0.74f, _r * 0.08f, _r * 0.065f), Needle(_r * 0.8f));
    }

    private (float X, float Y)[] SmallDials() => [(_r * 0.4f, 0), (0, _r * 0.4f), (-_r * 0.4f, 0)];

    private void Rings(SKCanvas c)
    {
        if (_look.Face.Alpha > 0) Face(c, 0);
        SKColor[] colors = [_look.Hour, _look.Minute, _look.Second];
        _stroke.StrokeWidth = RingWidth;
        for (var i = 0; i < (ShowSeconds ? 3 : 2); i++)
        {
            _stroke.Color = ClockLook.Darker(colors[i], 0.78f);
            c.DrawCircle(0, 0, RingRadius(i), _stroke);
        }
    }

    private float RingRadius(int ring) => _r - RingWidth * (0.5f + ring * 1.18f);

    private void Radar(SKCanvas c)
    {
        Ball(c, 0, 0, _r, _look.Face);
        _stroke.StrokeWidth = 1;
        _stroke.Color = _look.Marks.WithAlpha(70);
        for (var i = 1; i < 4; i++) c.DrawCircle(0, 0, _r * 0.235f * i, _stroke);
        c.DrawLine(-_r * 0.9f, 0, _r * 0.9f, 0, _stroke);
        c.DrawLine(0, -_r * 0.9f, 0, _r * 0.9f, _stroke);
        if (ShowTickMarks && _r >= 28) Minutes(c, _r * 0.94f, _r * 0.04f, 0.8f, _look.Marks.WithAlpha(130));
        Rim(c, _r, _r * 0.02f * BorderWidth);
        Hands(Line(_r * 0.46f), Line(_r * 0.72f), null);

        // The beam points right and fades away against the direction it turns in.
        var glow = _look.Second;
        var shader = _parts.Own(SKShader.CreateSweepGradient(new SKPoint(0, 0),
            [glow.WithAlpha(0), glow.WithAlpha(0), glow.WithAlpha(50), glow.WithAlpha(170)], [0f, 0.6f, 0.86f, 1f]));
        _parts.Beam = _parts.Own(new SKPaint { IsAntialias = true, Shader = shader });
    }

    private void Orbit(SKCanvas c)
    {
        if (_look.Face.Alpha > 0)
        {
            Ball(c, 0, 0, _r, _look.Face);
            var random = new Random(7);
            for (var i = 0; i < _r; i++)
            {
                var p = Polar(random.NextSingle() * 360, _r * 0.97f * MathF.Sqrt(random.NextSingle()));
                _fill.Color = SKColors.White.WithAlpha((byte)random.Next(40, 150));
                c.DrawRect(MathF.Floor(p.X), MathF.Floor(p.Y), 1, 1, _fill);
            }
        }
        Rim(c, _r, _r * 0.02f * BorderWidth);
        for (var orbit = 0; orbit < (ShowSeconds ? 3 : 2); orbit++)
        {
            var radius = _r * Orbits[orbit];
            _stroke.StrokeWidth = 1;
            _stroke.Color = _look.Marks.WithAlpha(130);
            c.DrawCircle(0, 0, radius, _stroke);
            if (!ShowTickMarks) continue;
            for (var i = 0; i < 12; i += _r >= 40 ? 1 : 3)
                Dot(c, i * 30, radius, Math.Max(0.6f, _r * (i % 3 == 0 ? 0.022f : 0.012f)), ClockLook.Lighter(_look.Marks, 0.3f));
        }
        for (var i = 4; i >= 0; i--) // the sun and its glow
        {
            _fill.Color = ClockLook.Mix(new SKColor(0xFFFFE9A0), new SKColor(0xFFFF8A00), i / 4f)
                .WithAlpha((byte)(i == 0 ? 255 : 150 - i * 32));
            c.DrawCircle(0, 0, _r * (0.12f + i * 0.025f), _fill);
        }
    }

    // ---- parts of a dial ----

    /// <summary>Dial with its rim; returns the radius inside the rim.</summary>
    private float Face(SKCanvas c, float rim)
    {
        var width = _look.Rim.Alpha > 0 ? _r * rim * BorderWidth / 2f : 0;
        Ball(c, 0, 0, _r - width / 2, _look.Face);
        Rim(c, _r, width);
        return _r - width;
    }

    /// <summary>A disc lit from the upper left.</summary>
    private static void Ball(SKCanvas c, float x, float y, float radius, SKColor color)
    {
        if (radius <= 0 || color.Alpha == 0) return;
        using var shader = SKShader.CreateRadialGradient(new SKPoint(x - radius * 0.35f, y - radius * 0.4f), radius * 1.6f,
            [ClockLook.Lighter(color, 0.1f), color, ClockLook.Darker(color, 0.28f)], [0f, 0.45f, 1f], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = shader };
        c.DrawCircle(x, y, radius, paint);
    }

    private void Rim(SKCanvas c, float radius, float width)
    {
        if (width <= 0 || _look.Rim.Alpha == 0) return;
        Ring(c, radius, width, _look.Rim);
        _stroke.StrokeWidth = Math.Max(0.6f, _r * 0.012f);
        _stroke.Color = SKColors.Black.WithAlpha(110);
        c.DrawCircle(0, 0, radius - width, _stroke);
    }

    /// <summary>A metal ring: light and shade change around it.</summary>
    private static void Ring(SKCanvas c, float radius, float width, SKColor color)
    {
        var light = ClockLook.Lighter(color, 0.45f);
        var dark = ClockLook.Darker(color, 0.4f);
        using var shader = SKShader.CreateSweepGradient(new SKPoint(0, 0),
            [color, dark, color, light, color, dark, color, light, color],
            [0f, 0.12f, 0.3f, 0.4f, 0.5f, 0.62f, 0.7f, 0.82f, 1f]);
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = width, Shader = shader };
        c.DrawCircle(0, 0, radius - width / 2, paint);
    }

    private void Marks(SKCanvas c, float outer, float hourLength, float minuteLength, float hourWidth, float minuteWidth = 0.8f)
    {
        if (!ShowTickMarks) return;
        if (_r >= 28)
            Minutes(c, outer, minuteLength, minuteWidth, ClockLook.Mix(_look.Marks, _look.Face, _look.Face.Alpha == 0 ? 0 : 0.3f));
        for (var i = 0; i < 12; i++) Spoke(c, i * 30, outer, outer - hourLength, hourWidth, _look.Marks);
    }

    private void Minutes(SKCanvas c, float outer, float length, float width, SKColor color)
    {
        for (var i = 0; i < 60; i++)
            if (i % 5 != 0) Spoke(c, i * 6, outer, outer - Math.Max(1, length), width, color);
    }

    private void Spoke(SKCanvas c, float angle, float outer, float inner, float width, SKColor color)
    {
        _stroke.StrokeWidth = width;
        _stroke.Color = color;
        c.DrawLine(Polar(angle, inner), Polar(angle, outer), _stroke);
    }

    private void Dot(SKCanvas c, float angle, float distance, float radius, SKColor color)
    {
        _fill.Color = color;
        c.DrawCircle(Polar(angle, distance), radius, _fill);
    }

    private void Triangle(SKCanvas c, float outer, float inner, float halfWidth, SKColor color)
    {
        using var path = new SKPath();
        path.AddPoly([new(-halfWidth, -outer), new(halfWidth, -outer), new(0, -inner)]);
        _fill.Color = color;
        c.DrawPath(path, _fill);
    }

    /// <summary>Numerals inside <paramref name="outer"/>; all twelve only where they do not touch each other.</summary>
    private void Numerals(SKCanvas c, float outer, string[]? texts)
    {
        if (!ShowNumbers || _r < 18) return;
        var size = CanvasText.ResolveSize(FontSize, Math.Clamp(_r * (texts == null ? 0.27f : 0.22f), 6, 40));
        var step = _r >= (texts == null ? 30 : 44) ? 1 : 3;
        var way = ClockStyle == ClockStyle.CounterClockwise ? -1 : 1;
        for (var i = 0; i < 12; i += step)
        {
            using var text = TextImage(texts?[i] ?? (i == 0 ? 12 : i).ToString(), _look.Marks, size);
            if (text == null) continue;
            // As far out as the text's own box allows in this direction.
            var (sin, cos) = MathF.SinCos(i * 30 * way * MathF.PI / 180);
            var distance = outer - (MathF.Abs(sin) * text.Width + MathF.Abs(cos) * text.Height) / 2;
            DrawCentred(c, text, sin * distance, -cos * distance);
        }
    }

    private void DateWindow(SKCanvas c, DateTime now)
    {
        if (_r < 24 || ClockStyle is ClockStyle.Minimalist or ClockStyle.Skeleton or ClockStyle.Neon or ClockStyle.Rings
                or ClockStyle.Radar or ClockStyle.Orbit) return;
        using var text = TextImage(now.Day.ToString(), new SKColor(0xFF14161A), Math.Clamp(_r * 0.2f, 6, 24));
        if (text == null) return;
        var y = ClockStyle == ClockStyle.Chronograph ? -_r * 0.36f : _r * 0.36f;
        var box = SKRect.Create(MathF.Round(-text.Width / 2f) - 2, MathF.Round(y - text.Height / 2f) - 2, text.Width + 4, text.Height + 4);
        _fill.Color = new SKColor(0xFFF2F4F7);
        c.DrawRect(box, _fill);
        _stroke.StrokeWidth = 1;
        _stroke.Color = new SKColor(0xFF7B838F);
        c.DrawRect(box, _stroke);
        DrawCentred(c, text, 0, y);
    }

    /// <summary>The text cut to its ink, so it can be centred by what is seen.</summary>
    private SKBitmap? TextImage(string text, SKColor color, float size, float maxWidth = 0)
    {
        using var source = UseBdfFont ? CanvasText.Render(Canvas, text, color, size, maxWidth) : SkiaText(text, color, size, maxWidth);
        if (source == null) return null;
        int left = source.Width, top = source.Height, right = -1, bottom = -1;
        for (var y = 0; y < source.Height; y++)
        for (var x = 0; x < source.Width; x++)
        {
            if (source.GetPixel(x, y).Alpha < 20) continue;
            left = Math.Min(left, x);
            right = Math.Max(right, x);
            top = Math.Min(top, y);
            bottom = y;
        }
        if (right < 0) return null;
        var ink = new SKBitmap(right - left + 1, bottom - top + 1);
        using var c = new SKCanvas(ink);
        c.Clear(SKColors.Transparent);
        c.DrawBitmap(source, -left, -top);
        return ink;
    }

    private static SKBitmap SkiaText(string text, SKColor color, float size, float maxWidth)
    {
        using var font = new SKFont { Size = size };
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        var width = font.MeasureText(text);
        if (maxWidth > 0 && width > maxWidth)
        {
            font.Size *= maxWidth / width;
            width = maxWidth;
        }
        var bitmap = new SKBitmap((int)width + 4, (int)(size * 1.5f) + 2);
        using var c = new SKCanvas(bitmap);
        c.Clear(SKColors.Transparent);
        c.DrawText(text, 2, size * 1.1f, font, paint);
        return bitmap;
    }

    /// <summary>On whole pixels, or a bitmap font gets soft.</summary>
    private static void DrawCentred(SKCanvas c, SKBitmap text, float x, float y)
    {
        var origin = c.TotalMatrix.MapPoint(x - text.Width / 2f, y - text.Height / 2f);
        c.Save();
        c.ResetMatrix();
        c.DrawBitmap(text, MathF.Round(origin.X), MathF.Round(origin.Y));
        c.Restore();
    }

    private static SKPoint Polar(float degrees, float distance)
    {
        var (sin, cos) = MathF.SinCos(degrees * MathF.PI / 180);
        return new SKPoint(sin * distance, -cos * distance);
    }
}
