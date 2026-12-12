using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.AnalogClock;

// What moves, drawn in every frame.
public sealed partial class AnalogClockExtension
{
    private void DrawMoving(SKCanvas c, DateTime now)
    {
        var at = Angles(now);
        switch (ClockStyle)
        {
            case ClockStyle.Rings:
                MoveRings(c, now, at.Second);
                return;
            case ClockStyle.Orbit:
                MovePlanets(c, at);
                return;
            case ClockStyle.Neon:
                Glow(c, _parts.Hour, at.Hour, _look.Hour, _r * 0.06f);
                Glow(c, _parts.Minute, at.Minute, _look.Minute, _r * 0.05f);
                if (ShowSeconds) Glow(c, _parts.Second, at.Second, _look.Second, _r * 0.025f);
                Hub(c, _look.Second, 0.06f);
                return;
            case ClockStyle.Radar:
                MoveRadar(c, at);
                return;
            case ClockStyle.Skeleton:
                MoveWheels(c, now);
                break;
            case ClockStyle.Modern when ShowSeconds:
                _stroke.StrokeWidth = Math.Max(1.2f, _r * 0.045f);
                _stroke.Color = _look.Second;
                Arc(c, _r * 0.94f, at.Second);
                break;
            case ClockStyle.Chronograph when _r >= 24:
                MoveSmallDials(c, now);
                break;
        }

        DrawHand(c, _parts.Hour, at.Hour, _look.Hour);
        DrawHand(c, _parts.Minute, at.Minute, _look.Minute);
        if (ClockStyle != ClockStyle.Railway) Hub(c, _look.Minute, 0.07f);
        if (!ShowSeconds) return;
        DrawHand(c, _parts.Second, at.Second, _look.Second);
        Hub(c, _look.Second, 0.045f);
    }

    private void DrawHand(SKCanvas c, Hand hand, float angle, SKColor color)
    {
        if (hand.Shape == null) return;
        if (_look.Face.Alpha > 0 && _r >= 24)
        {
            c.Save();
            c.Translate(_r * 0.018f, _r * 0.03f); // the shadow falls the same way at any angle
            c.RotateDegrees(angle);
            _fill.Color = SKColors.Black.WithAlpha(60);
            c.DrawPath(hand.Shape, _fill);
            c.Restore();
        }
        c.Save();
        c.RotateDegrees(angle);
        _fill.Color = color;
        c.DrawPath(hand.Shape, _fill);
        if (hand.Inlay != null)
        {
            _fill.Color = hand.InlayColor;
            c.DrawPath(hand.Inlay, _fill);
        }
        c.Restore();
    }

    private void Hub(SKCanvas c, SKColor color, float size)
    {
        _fill.Color = color;
        c.DrawCircle(0, 0, Math.Max(1.2f, _r * size), _fill);
    }

    private void Glow(SKCanvas c, Hand hand, float angle, SKColor color, float width)
    {
        if (hand.Shape == null) return;
        c.Save();
        c.RotateDegrees(angle);
        Tube(c, hand.Shape, color, Math.Max(1, width));
        c.Restore();
    }

    /// <summary>A glowing tube: wide and faint outside, nearly white inside.</summary>
    private void Tube(SKCanvas c, SKPath path, SKColor color, float width)
    {
        _stroke.StrokeCap = SKStrokeCap.Round;
        for (var i = 4; i >= 1; i--)
        {
            _stroke.StrokeWidth = width * (1 + i * 1.1f);
            _stroke.Color = color.WithAlpha((byte)(70 - i * 13));
            c.DrawPath(path, _stroke);
        }
        _stroke.StrokeWidth = width * 1.3f;
        _stroke.Color = color;
        c.DrawPath(path, _stroke);
        _stroke.StrokeWidth = width * 0.5f;
        _stroke.Color = ClockLook.Lighter(color, 0.7f);
        c.DrawPath(path, _stroke);
        _stroke.StrokeCap = SKStrokeCap.Butt;
    }

    private void Arc(SKCanvas c, float radius, float degrees)
    {
        _stroke.StrokeCap = SKStrokeCap.Round;
        c.DrawArc(new SKRect(-radius, -radius, radius, radius), -90, Math.Clamp(degrees, 0.1f, 360), false, _stroke);
        _stroke.StrokeCap = SKStrokeCap.Butt;
    }

    private void MoveRings(SKCanvas c, DateTime now, float second)
    {
        var minutes = now.Minute + now.Second / 60f;
        ReadOnlySpan<(float Degrees, SKColor Color)> rings =
        [
            ((now.Hour % 12 + minutes / 60) * 30, _look.Hour),
            (minutes * 6, _look.Minute),
            (second, _look.Second)
        ];
        for (var i = 0; i < (ShowSeconds ? 3 : 2); i++)
        {
            _stroke.StrokeWidth = RingWidth;
            _stroke.Color = rings[i].Color;
            Arc(c, RingRadius(i), rings[i].Degrees);
            // a bright head shows where the ring ends, also when it is almost full
            Dot(c, rings[i].Degrees, RingRadius(i), RingWidth * 0.3f, ClockLook.Lighter(rings[i].Color, 0.75f));
        }

        var room = (RingRadius(ShowSeconds ? 2 : 1) - RingWidth / 2) * 2 - 2;
        if (!ShowNumbers || room < 18) return;
        var time = now.ToString("HH:mm");
        if (_parts.DigitsFor != time)
        {
            _parts.Digits?.Dispose();
            _parts.Digits = TextImage(time, _look.Marks,
                CanvasText.ResolveSize(FontSize, Math.Clamp(room * 0.45f, 6, 40)), room);
            _parts.DigitsFor = time;
        }
        if (_parts.Digits != null) DrawCentred(c, _parts.Digits, 0, 0);
    }

    private void MovePlanets(SKCanvas c, (float Hour, float Minute, float Second) at)
    {
        if (ShowSeconds)
        {
            // a comet with its tail
            for (var i = 14; i >= 1; i--)
                Dot(c, at.Second - i * 2.6f, _r * Orbits[2], _r * 0.045f * (1 - i / 16f),
                    _look.Second.WithAlpha((byte)(150 - i * 10)));
            Dot(c, at.Second, _r * Orbits[2], Math.Max(1.2f, _r * 0.05f), _look.Second);
        }
        Planet(c, at.Minute, Orbits[1], 0.1f, _look.Minute);
        if (_r >= 24)
        {
            var p = Polar(at.Minute, _r * Orbits[1]);
            c.Save();
            c.Translate(p.X, p.Y);
            c.RotateDegrees(-20);
            _stroke.StrokeWidth = Math.Max(0.8f, _r * 0.022f);
            _stroke.Color = ClockLook.Lighter(_look.Minute, 0.6f);
            c.DrawArc(new SKRect(-_r * 0.17f, -_r * 0.05f, _r * 0.17f, _r * 0.05f), -25, 230, false, _stroke);
            c.Restore();
        }
        Planet(c, at.Hour, Orbits[0], 0.115f, _look.Hour);
    }

    /// <summary>A planet, dark on the side away from the sun.</summary>
    private void Planet(SKCanvas c, float angle, float orbit, float size, SKColor color)
    {
        var p = Polar(angle, _r * orbit);
        var radius = Math.Max(1.8f, _r * size);
        var toSun = Polar(angle, -radius * 0.28f);
        _fill.Color = ClockLook.Darker(color, 0.45f);
        c.DrawCircle(p, radius, _fill);
        _fill.Color = color;
        c.DrawCircle(p.X + toSun.X, p.Y + toSun.Y, radius * 0.72f, _fill);
        _fill.Color = ClockLook.Lighter(color, 0.55f);
        c.DrawCircle(p.X + toSun.X * 1.7f, p.Y + toSun.Y * 1.7f, radius * 0.3f, _fill);
    }

    private void MoveRadar(SKCanvas c, (float Hour, float Minute, float Second) at)
    {
        if (ShowSeconds && _parts.Beam != null)
        {
            c.Save();
            c.RotateDegrees(at.Second - 90); // the gradient ends at three o'clock
            c.DrawCircle(0, 0, _r * 0.93f, _parts.Beam);
            c.Restore();
        }
        if (ShowTickMarks)
            for (var i = 0; i < 12; i++)
            {
                // an hour lights up when the beam passes
                var since = ShowSeconds ? ((at.Second - i * 30) % 360 + 360) % 360 / 360 : 0.5f;
                Dot(c, i * 30, _r * 0.82f, Math.Max(0.8f, _r * (i % 3 == 0 ? 0.045f : 0.03f)),
                    ClockLook.Lighter(_look.Marks, 0.8f * MathF.Pow(1 - since, 4))
                        .WithAlpha((byte)(110 + 145 * MathF.Pow(1 - since, 3))));
            }
        Glow(c, _parts.Hour, at.Hour, _look.Hour, _r * 0.05f);
        Glow(c, _parts.Minute, at.Minute, _look.Minute, _r * 0.032f);
        Hub(c, _look.Hour, 0.05f);
    }

    private void MoveWheels(SKCanvas c, DateTime now)
    {
        if (_parts.Wheel == null) return;
        var brass = _look.Rim.Alpha > 0 ? _look.Rim : _look.Marks;
        var turn = now.TimeOfDay.TotalSeconds * 12;
        // x, y and size in radii; neighbours turn against each other
        Turn(-0.2f, 0.3f, 0.36f, 1, ClockLook.Darker(brass, 0.45f));
        Turn(0.36f, 0.12f, 0.26f, -1, new SKColor(0xFF6E7B8C));
        Turn(0.1f, -0.36f, 0.3f, 1, ClockLook.Darker(brass, 0.55f));
        Turn(-0.38f, -0.2f, 0.2f, -1, new SKColor(0xFF566270));
        return;

        void Turn(float x, float y, float size, int way, SKColor color)
        {
            c.Save();
            c.Translate(x * _r, y * _r);
            c.RotateDegrees((float)(turn * way * 0.36 / size % 360));
            c.Scale(size * _r);
            _fill.Color = color;
            c.DrawPath(_parts.Wheel, _fill);
            c.Restore();
        }
    }

    /// <summary>Right: weekday, Monday first. Bottom: seconds. Left: the hour out of 24.</summary>
    private void MoveSmallDials(SKCanvas c, DateTime now)
    {
        var dials = SmallDials();
        Small(dials[0], ((int)now.DayOfWeek + 6) % 7 * 360f / 7);
        Small(dials[1], now.Second * 6);
        Small(dials[2], (now.Hour + now.Minute / 60f) * 15);
        return;

        void Small((float X, float Y) at, float angle)
        {
            var tip = Polar(angle, _r * SmallDial * 0.75f);
            _stroke.StrokeWidth = Math.Max(0.9f, _r * 0.022f);
            _stroke.Color = _look.Face;
            c.DrawLine(at.X, at.Y, at.X + tip.X, at.Y + tip.Y, _stroke);
            _fill.Color = _look.Second;
            c.DrawCircle(at.X, at.Y, Math.Max(0.8f, _r * 0.025f), _fill);
        }
    }
}
