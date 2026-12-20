using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>One room: how warm it is and was, in the colour of that warmth, and what is on, open or playing there.</summary>
internal sealed class HaRoomTemplate(ICanvas host, bool demo) : HaTemplate(host)
{
    private readonly HaPlanner<RoomPlan> _planner = new(RoomPlan.Make);
    private RoomModel? _room;
    private SKRect _hero, _tiles, _graph;
    private SKPoint _end;
    private bool _small;

    protected override int Read(double time, int page, IReadOnlySet<string> use, IReadOnlySet<string> leaveOut, int width, int height)
    {
        _room = demo ? RoomDemo.At(time, View, page) : HomeAssistantBridge.Connected ? _planner.Get(use, leaveOut).Read(View, page) : null;
        Arrange(width, height);
        var mark = new HashCode();
        mark.Add((HomeAssistantBridge.Connected, DateTime.Now.Ticks / TimeSpan.TicksPerMinute));
        if (_room == null) return mark.ToHashCode();
        mark.Add((_room.Name, _room.Temperature, _room.Humidity, _room.Light, _room.Day.Count));
        foreach (var tile in _room.Tiles) mark.Add(tile.Mark);
        return mark.ToHashCode();
    }

    private void Arrange(int w, int h)
    {
        var gap = Math.Max(1, MathF.Round(3 * U));
        _small = w < 190 && h < 190 || h < 60 || w < 100;
        (_hero, _tiles) = (new SKRect(0, 0, w, h), SKRect.Empty);
        if (!_small && _room?.Tiles.Count > 0 && Part != "warmth")
            if (w >= h * 1.2f)
            {
                // A few tiles leave the warmth more room.
                var tiles = _room.Tiles.Count <= 4 ? Math.Min(w * 0.5f, Math.Max(120, 150 * U)) : w * 0.5f;
                _hero.Right = MathF.Round(Math.Min(w - tiles, Math.Max(w * 0.5f, h * 2.4f)));
                _tiles = new SKRect(_hero.Right + gap, 0, w, h);
            }
            else
            {
                _hero.Bottom = MathF.Round(h * 0.5f);
                _tiles = new SKRect(0, _hero.Bottom + gap, w, h);
            }
        _graph = _room?.Day.Count > 2 && _hero.Height >= 60 ? new SKRect(_hero.Left, MathF.Round(_hero.Top + _hero.Height * 0.66f), _hero.Right, _hero.Bottom) : SKRect.Empty;
    }

    private SKColor Tone => _room?.Celsius is { } c ? HaHomeTemplate.Warmth(c) : _room?.Light == true ? HaState.Amber : HaState.Blue;

    protected override void DrawBack(int width, int height)
    {
        if (_room == null) return;
        var tone = Tone;
        var light = _room.Light;
        // Lamps that are on make the room brighter, from above.
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, _hero.Top), new SKPoint(0, _hero.Bottom),
                   [light ? GameFx.Lerp(GameFx.Shade(tone, 0.4f), new SKColor(120, 84, 30), 0.6f) : GameFx.Shade(tone, 0.14f), GameFx.Shade(tone, light ? 0.22f : 0.12f)], SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader })
            C.DrawRect(_hero, paint);
        if (_graph.IsEmpty) return;

        // As warm as it was, hour by hour: the curve has the colours of its degrees.
        var samples = _room.Day;
        var (min, max) = (samples.Min(s => s.Value), samples.Max(s => s.Value));
        var middle = (min + max) / 2;
        // A tenth of a degree is no mountain.
        var span = Math.Max(max - min, 2) * 1.15;
        var area = new SKRect(_graph.Left, _graph.Top + Math.Max(2, 4 * U), _graph.Right - Math.Max(3, 6 * U), _graph.Bottom - _graph.Height * 0.2f);
        var (start, length) = (samples[^1].Utc.AddHours(-24), TimeSpan.FromHours(24).TotalSeconds);
        float X(DateTime utc) => area.Left + area.Width * (float)((utc - start).TotalSeconds / length);
        float Y(double value) => area.MidY - area.Height * (float)((value - middle) / span);
        using var line = new SKPath();
        line.MoveTo(X(samples[0].Utc), Y(samples[0].Value));
        foreach (var s in samples.Skip(1)) line.LineTo(X(s.Utc), Y(s.Value));
        _end = new SKPoint(X(samples[^1].Utc), Y(samples[^1].Value));
        using var body = new SKPath(line);
        body.LineTo(_end.X, _graph.Bottom);
        body.LineTo(X(samples[0].Utc), _graph.Bottom);
        body.Close();
        double Celsius(double value) => _room.Temperature is { } own && _room.Celsius is { } c && Math.Abs(own - c) > 0.01 ? (value - 32) / 1.8 : value;
        var (hot, cold) = (HaHomeTemplate.Warmth(Celsius(middle + span / 2)), HaHomeTemplate.Warmth(Celsius(middle - span / 2)));
        using var fill = new SKPaint { IsAntialias = true };
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, area.Top), new SKPoint(0, _graph.Bottom), [hot.WithAlpha(150), cold.WithAlpha(40)], SKShaderTileMode.Clamp))
        {
            fill.Shader = shader;
            C.DrawPath(body, fill);
        }
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, area.Top), new SKPoint(0, area.Bottom), [hot, cold], SKShaderTileMode.Clamp))
        {
            fill.Shader = shader;
            fill.Style = SKPaintStyle.Stroke;
            fill.StrokeJoin = SKStrokeJoin.Round;
            fill.StrokeWidth = Math.Max(1, 1.6f * U);
            C.DrawPath(line, fill);
        }
    }

    protected override void DrawMoving(int width, int height, double time)
    {
        if (_room == null) return;
        var saved = C.Save();
        C.ClipRect(_hero);
        var (w, h, t) = (_hero.Width, _hero.Height, (float)(time % 100000));
        var s = Math.Max(1, Math.Min(w / 190, h / 192));
        using var paint = new SKPaint { IsAntialias = true };
        // Dust in the light, rising with the warmth.
        var tone = _room.Light ? new SKColor(255, 214, 130) : GameFx.Lerp(Tone, SKColors.White, 0.3f);
        var speed = 2 + 4 * (float)Math.Clamp(((_room.Celsius ?? 18) - 16) / 10, 0, 1);
        for (var i = 0; i < Math.Min(60, w * h / 900); i++)
        {
            var (a, b, c) = (Noise(i, 1), Noise(i, 2), Noise(i, 3));
            var y = h - (a * h + t * speed * s * (0.5f + b)) % h;
            var x = (c * w + MathF.Sin(t * 0.3f * (0.5f + b) + i) * 7 * s + w) % w;
            var fade = MathF.Sin(MathF.PI * y / h);
            paint.Color = tone.WithAlpha((byte)(fade * (_room.Light ? 130 : 60) * (0.6f + 0.4f * MathF.Sin(t * 0.8f + i * 3))));
            C.DrawCircle(_hero.Left + x, _hero.Top + y, (0.7f + b) * s * 0.8f, paint);
        }
        if (!_graph.IsEmpty)
        {
            // The moment that is now.
            var way = t * 0.5f % 1;
            var dot = Math.Max(1.5f, 2.2f * U);
            paint.Color = Tone.WithAlpha((byte)(170 * (1 - way)));
            C.DrawCircle(_end, dot * (1 + way * 2.4f), paint);
            paint.Color = SKColors.White;
            C.DrawCircle(_end, dot, paint);
        }
        C.RestoreToCount(saved);
    }

    protected override void DrawFront(int width, int height)
    {
        if (_room == null)
        {
            var text = !demo && !HomeAssistantBridge.Connected ? T("Home Assistant ist nicht verbunden", "Home Assistant is not connected")
                : View.Length > 0 ? T($"Raum \"{View}\" nicht gefunden", $"No room \"{View}\"") : T("Keine Räume in Home Assistant", "No rooms in Home Assistant");
            Text(text, Colors.Label, 2, 0, width - 4, height, Math.Clamp(height * 0.1f, 6, 24), SKTextAlign.Center);
            return;
        }
        if (!_tiles.IsEmpty) Tiles(_room.Tiles, _tiles);

        var pad = Math.Max(2, MathF.Round(Math.Min(_hero.Width, _hero.Height) * 0.04f));
        var r = new SKRect(_hero.Left + pad, _hero.Top + pad, _hero.Right - pad, (_graph.IsEmpty ? _hero.Bottom : _graph.Top) - (_graph.IsEmpty ? pad : 0));
        // On a small wall the tiles are only their icons.
        if (_small && _room.Tiles.Count > 0 && r.Height >= 24)
        {
            var side = MathF.Round(Math.Clamp(r.Height * 0.24f, 7, 28));
            var shown = Math.Min(_room.Tiles.Count, (int)(r.Width / (side * 1.25f)));
            for (var i = 0; i < shown; i++) Icon(_room.Tiles[i].Icon, r.Left + r.Width * (i + 0.5f) / shown, r.Bottom - side / 2, side, _room.Tiles[i].Color);
            r.Bottom -= side + 1;
        }
        var clock = DateTime.Now.ToString("HH:mm");
        var name = Math.Clamp(r.Height * 0.2f, 7, 44);
        // Name and clock in one size; "Upstairs - Kitchen" is the kitchen if that makes it easier to read.
        var title = _room.Name;
        var wanted = name * 0.75f;
        while (Measure(title + " " + clock, wanted) > r.Width && title.IndexOf(" - ", StringComparison.Ordinal) is > 0 and var dash && title.Length - dash > 5) title = title[(dash + 3)..];
        var both = r.Width >= 90 && Measure(title + " " + clock, Math.Max(7, name * 0.5f)) <= r.Width;
        var letters = Fitting([both ? title + " " + clock : title], r.Width, name);
        if (both) Text(clock, Colors.Label, r.Left, r.Top, r.Width, name, letters, SKTextAlign.Right);
        HaText.Draw(C, Host, title, Colors.Value, r.Left, r.Top, r.Width, name, letters, SKTextAlign.Left, shrinkToWidth: false);
        r.Top += name + 1;

        if (_room.Temperature is not { } degrees)
        {
            Icon(_room.Light ? "lightbulb" : "home", r.MidX, r.MidY, Math.Min(r.Height, r.Width) * 0.7f, Tone);
            return;
        }
        var big = Number(degrees, 1) + "°";
        var damp = _room.Humidity is { } percent ? $"{percent:0}%" : "";
        var low = !_graph.IsEmpty ? _room.Day.Min(s => s.Value) : 0;
        var high = !_graph.IsEmpty ? _room.Day.Max(s => s.Value) : 0;
        var small = Math.Clamp(r.Height * 0.25f, 7, 40);
        string[] aside = !_graph.IsEmpty && r.Height >= small * 3 && r.Width >= 100 ? [damp, $"↑{Number(high, 1)}°", $"↓{Number(low, 1)}°"] : [damp];
        var mark = r.Width >= 80 ? small : 0;
        var column = aside.Length == 1 && damp.Length == 0 ? 0 : Math.Min(r.Width * 0.34f, aside.Max(a => Measure(a, small)) + mark + 2);
        // The warmth of now is what one looks for; the rest makes do with what is left.
        var digits = Fitting(aside.Select(a => a.TrimStart('↑', '↓')), column - mark - 1, small);
        Text(big, Colors.Value, r.Left, r.Top, r.Width - column - pad, r.Height, Math.Min(r.Height * 0.96f, 150));
        var row = r.Height / aside.Length;
        for (var i = 0; i < aside.Length; i++)
        {
            if (aside[i].Length == 0) continue;
            var (x, y) = (r.Right - column, r.Top + i * row);
            var color = i == 0 ? HaState.Blue : i == 1 ? HaState.Orange : new SKColor(90, 200, 255);
            if (mark > 0) Icon(i == 0 ? "water-percent" : i == 1 ? "arrow-up" : "arrow-down", x + small / 2, y + row / 2, small, color);
            Text(i == 0 ? aside[i] : aside[i][1..], i == 0 ? Colors.Value : Colors.Label, x + mark + 1, y, column - mark - 1, row, digits, SKTextAlign.Right);
        }
        if (_graph.IsEmpty) return;
        var hours = Math.Clamp(_graph.Height * 0.2f, 6, 22);
        var labels = _graph.Width / 4 - pad >= Measure("00:00", hours) ? 4 : 2;
        for (var i = 0; i < labels; i++)
        {
            var at = DateTime.Now.AddHours(-24 + i * 24 / labels);
            Text(at.ToString("HH:mm"), Colors.Value.WithAlpha(170), _graph.Left + (_graph.Width - Math.Max(3, 6 * U)) * i / labels + pad, _graph.Bottom - hours - 1, _graph.Width / labels - pad, hours, hours);
        }
    }
}
