using SkiaSharp;

namespace CanvasManagement.Extension.AnalogClock;

// The shapes of the hands, all pointing up from the centre, and the wheel of the skeleton clock.
public sealed partial class AnalogClockExtension
{
    private void Hands(SKPath hour, SKPath minute, SKPath? second)
    {
        _parts.Hour = new Hand(_parts.Own(hour));
        _parts.Minute = new Hand(_parts.Own(minute));
        if (second != null) _parts.Second = new Hand(_parts.Own(second));
    }

    /// <summary>The same width all along, round ends.</summary>
    private static SKPath Baton(float length, float tail, float width)
    {
        width = Math.Max(1, width);
        var path = new SKPath();
        path.AddRoundRect(SKRect.Create(-width / 2, -length, width, length + tail + width / 2), width / 2, width / 2);
        return path;
    }

    /// <summary>Straight ends, a little wider at the tail.</summary>
    private static SKPath Bar(float length, float tail, float foot, float tip)
    {
        foot = Math.Max(1.6f, foot);
        tip = Math.Max(1.2f, tip);
        var path = new SKPath();
        path.AddPoly([new(-foot / 2, tail), new(-tip / 2, -length), new(tip / 2, -length), new(foot / 2, tail)]);
        return path;
    }

    /// <summary>A long pointed lozenge.</summary>
    private static SKPath Dauphine(float length, float width)
    {
        width = Math.Max(1.8f, width);
        var path = new SKPath();
        path.AddPoly([
            new(0, -length), new(width / 2, -length * 0.15f), new(width * 0.3f, length * 0.22f),
            new(-width * 0.3f, length * 0.22f), new(-width / 2, -length * 0.15f)
        ]);
        return path;
    }

    /// <summary>Thin, with a ring near the tip.</summary>
    private static SKPath Breguet(float length, float width)
    {
        width = Math.Max(1.5f, width);
        var path = Bar(length, length * 0.15f, width, Math.Max(0.8f, width * 0.4f));
        if (length < 14) return path;
        path.AddCircle(0, -length * 0.68f, width * 1.35f);
        path.AddCircle(0, -length * 0.68f, width * 0.65f, SKPathDirection.CounterClockwise);
        return path;
    }

    /// <summary>Widest near the tip. <paramref name="start"/> is where it begins above the centre.</summary>
    private static SKPath Sword(float length, float width, float start = 0)
    {
        width = Math.Max(1.6f, width);
        var path = new SKPath();
        path.AddPoly([
            new(-width * 0.3f, -start), new(-width / 2, -length * 0.78f), new(0, -length),
            new(width / 2, -length * 0.78f), new(width * 0.3f, -start)
        ]);
        return path;
    }

    /// <summary>Only the frame of a hand, if there is room for a hole.</summary>
    private static SKPath Outlined(float length, float width)
    {
        width = Math.Max(2, width);
        var path = Sword(length, width);
        if (width < 4) return path;
        path.FillType = SKPathFillType.EvenOdd;
        using var hole = Sword(length * 0.84f, width * 0.5f, length * 0.25f);
        path.AddPath(hole);
        return path;
    }

    private SKPath Needle(float length)
    {
        var width = Math.Max(0.9f, _r * 0.022f);
        var path = new SKPath();
        path.AddPoly([new(-width, _r * 0.2f), new(-width / 2, -length), new(width / 2, -length), new(width, _r * 0.2f)]);
        return path;
    }

    /// <summary>The station clock's second hand.</summary>
    private SKPath Paddle()
    {
        var width = Math.Max(0.5f, _r * 0.02f);
        var path = new SKPath();
        path.AddPoly([new(-width, _r * 0.25f), new(-width, -_r * 0.5f), new(width, -_r * 0.5f), new(width, _r * 0.25f)]);
        path.AddCircle(0, -_r * 0.56f, _r * 0.1f);
        return path;
    }

    private static SKPath Line(float length)
    {
        var path = new SKPath();
        path.MoveTo(0, 0);
        path.LineTo(0, -length);
        return path;
    }

    /// <summary>A toothed wheel with five spokes and radius 1.</summary>
    private static SKPath Wheel()
    {
        const int teeth = 16;
        const float step = 360f / teeth;
        var path = new SKPath { FillType = SKPathFillType.EvenOdd };
        var points = new SKPoint[teeth * 4];
        for (var i = 0; i < teeth; i++)
        {
            points[i * 4] = Polar(i * step, 0.84f);
            points[i * 4 + 1] = Polar((i + 0.15f) * step, 1);
            points[i * 4 + 2] = Polar((i + 0.45f) * step, 1);
            points[i * 4 + 3] = Polar((i + 0.6f) * step, 0.84f);
        }
        path.AddPoly(points);
        for (var i = 0; i < 5; i++)
            path.AddPoly([
                Polar(i * 72 + 12, 0.28f), Polar(i * 72 + 8, 0.66f), Polar(i * 72 + 36, 0.7f),
                Polar(i * 72 + 64, 0.66f), Polar(i * 72 + 60, 0.28f)
            ]);
        return path;
    }
}
