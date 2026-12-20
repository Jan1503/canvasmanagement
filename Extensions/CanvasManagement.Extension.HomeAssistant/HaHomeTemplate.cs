using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>Clock and weather under a sky that looks like the one outside, the rooms with their warmth, and what is open or on.</summary>
internal sealed class HaHomeTemplate(ICanvas host, bool demo) : HaTemplate(host)
{
    private readonly HaPlanner<HomePlan> _planner = new(HomePlan.Make);
    private HomeModel _home = new(null, null, [], [], 0, [], [], [], false, false, false);
    private SKRect _hero, _tiles, _line;
    private int _columns = 1, _rows = 1, _page, _roomPages = 1;
    private bool _small;

    private int Pages => _small ? 1 + (_home.Rooms.Count > 0 ? _roomPages : 0) : _roomPages;

    protected override int Read(double time, int page, IReadOnlySet<string> use, IReadOnlySet<string> leaveOut, int width, int height)
    {
        _home = demo ? HomeDemo.At(time) : _planner.Get(use, leaveOut).Read();
        Arrange(width, height);
        _page = page % Pages;
        var mark = new HashCode();
        mark.Add((_home.Condition, _home.Night, _home.Outside, _home.LightsOn, DateTime.Now.Ticks / TimeSpan.TicksPerMinute, HomeAssistantBridge.Connected, _page));
        foreach (var room in _home.Rooms) mark.Add(room);
        foreach (var day in _home.Days) mark.Add(day);
        foreach (var name in _home.Open.Concat(_home.Alarms)) mark.Add(name);
        foreach (var person in _home.People) mark.Add(person);
        return mark.ToHashCode();
    }

    private void Arrange(int w, int h)
    {
        var gap = Math.Max(1, MathF.Round(3 * U));
        // On a small wall the sky and the rooms take turns.
        _small = w < 190 && h < 190 || h < 60 || w < 100;
        var whole = new SKRect(0, 0, w, h);
        if (_small || _home.Rooms.Count == 0) (_hero, _tiles) = (whole, whole);
        else if (w >= h * 1.2f)
        {
            _hero = new SKRect(0, 0, MathF.Round(w * 0.38f), h);
            _tiles = new SKRect(_hero.Right + gap, 0, w, h);
        }
        else
        {
            _hero = new SKRect(0, 0, w, MathF.Round(h * 0.42f));
            _tiles = new SKRect(0, _hero.Bottom + gap, w, h);
        }
        var line = Math.Clamp(MathF.Round(h * 0.1f), 8, 36);
        _line = _small || _home.Rooms.Count == 0 ? SKRect.Empty : new SKRect(_tiles.Left, _tiles.Bottom - line, _tiles.Right, _tiles.Bottom);
        if (!_line.IsEmpty) _tiles.Bottom = _line.Top - gap;

        // As many tiles as can be read; the biggest if there are few rooms.
        var (mostColumns, mostRows) = (Math.Max(1, (int)(_tiles.Width / Math.Max(54, 74 * U))), Math.Max(1, (int)(_tiles.Height / Math.Max(26, 36 * U))));
        var count = Math.Max(1, _home.Rooms.Count);
        var ugly = float.MaxValue;
        for (var c = 1; c <= mostColumns; c++)
        {
            var r = Math.Min(mostRows, (int)Math.Ceiling(count / (float)c));
            var missing = Math.Max(0, count - c * r);
            var shape = _tiles.Width / c / (_tiles.Height / r);
            var bad = missing * 100 + Math.Max(0, c * r - count) * 0.6f + Math.Abs(MathF.Log(shape / 1.7f));
            if (bad < ugly) (_columns, _rows, ugly) = (c, r, bad);
        }
        _roomPages = (int)Math.Ceiling(count / (float)(_columns * _rows));
    }

    private bool ShowsHero => !_small || _page == 0;

    // ── Sky ───────────────────────────────────────────────────────────────────

    /// <summary>The weather; Home Assistant only tells the night when it is clear.</summary>
    private string Sky => (_home.Condition ?? "partlycloudy") switch
    {
        "partlycloudy" when _home.Night => _home.Condition == null ? "clear-night" : "partlycloudy-night",
        "sunny" when _home.Night => "clear-night",
        var sky => sky
    };

    private (SKColor Top, SKColor Bottom) SkyColors() => Sky switch
    {
        "sunny" => (new(8, 62, 140), new(58, 130, 190)),
        "clear-night" or "partlycloudy-night" => (new(5, 8, 34), new(34, 30, 84)),
        "partlycloudy" => (new(12, 52, 112), new(62, 102, 142)),
        "rainy" or "pouring" or "snowy-rainy" or "hail" => (new(12, 24, 44), new(32, 54, 80)),
        "lightning" or "lightning-rainy" => (new(18, 14, 40), new(46, 40, 76)),
        "snowy" => (new(30, 46, 76), new(84, 106, 136)),
        _ => (new(24, 36, 54), new(58, 74, 94))
    };

    protected override void DrawBack(int width, int height)
    {
        if (!ShowsHero) return;
        var (top, bottom) = SkyColors();
        using var shader = SKShader.CreateLinearGradient(new SKPoint(0, _hero.Top), new SKPoint(0, _hero.Bottom), [top, bottom], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        C.DrawRect(_hero, paint);
    }

    /// <summary>A number from 0 to 1 that always is the same for the same drop, star or cloud.</summary>
    private static float Noise(int i, int of)
    {
        var x = unchecked((uint)(i * 374761393 + of * 668265263));
        x = unchecked((x ^ (x >> 13)) * 1274126177);
        return (x ^ (x >> 16)) / (float)uint.MaxValue;
    }

    protected override void DrawMoving(int width, int height, double time)
    {
        if (!ShowsHero) return;
        var saved = C.Save();
        C.ClipRect(_hero);
        var (w, h, t) = (_hero.Width, _hero.Height, (float)(time % 100000));
        var s = Math.Max(1, Math.Min(w / 146, h / 192));
        using var paint = new SKPaint { IsAntialias = true };
        var sky = Sky;

        if (sky is "clear-night" or "partlycloudy-night")
            for (var i = 0; i < w * h / 420; i++)
            {
                paint.Color = SKColors.White.WithAlpha((byte)(70 + 130 * (0.5 + 0.5 * Math.Sin(t * (0.6 + Noise(i, 3)) + i))));
                var dot = i % 7 == 0 ? MathF.Round(1.6f * s) : MathF.Round(s);
                C.DrawRect(_hero.Left + MathF.Floor(Noise(i, 1) * w), _hero.Top + MathF.Floor(Noise(i, 2) * h * 0.8f), dot, dot, paint);
            }
        if (sky is "sunny" or "partlycloudy" or "windy")
        {
            // Slow rays from the corner.
            var (cx, cy, reach) = (_hero.Right - w * 0.1f, _hero.Top + h * 0.06f, MathF.Max(w, h));
            paint.Color = new SKColor(255, 220, 120, (byte)(sky == "sunny" ? 34 : 18));
            for (var i = 0; i < 12; i++)
            {
                var a = i * MathF.PI / 6 + t * 0.05f;
                var wide = 0.09f + 0.03f * MathF.Sin(t * 0.4f + i * 2);
                using var ray = new SKPath();
                ray.MoveTo(cx, cy);
                ray.LineTo(cx + MathF.Cos(a - wide) * reach, cy + MathF.Sin(a - wide) * reach);
                ray.LineTo(cx + MathF.Cos(a + wide) * reach, cy + MathF.Sin(a + wide) * reach);
                C.DrawPath(ray, paint);
            }
            GameFx.GlowDisc(C, cx, cy, Math.Min(w, h) * 0.14f, new SKColor(255, 205, 80), 0.6f);
        }
        if (sky is not ("sunny" or "clear-night"))
        {
            paint.Color = new SKColor(205, 218, 235, (byte)(sky is "partlycloudy" ? 40 : 26));
            for (var i = 0; i < 5; i++)
            {
                var size = h * (0.1f + 0.07f * Noise(i, 5));
                var way = w + size * 6;
                var x = (Noise(i, 6) * way + t * (1.2f + Noise(i, 7) * 1.6f) * s * (sky.StartsWith("windy") ? 5 : 1)) % way - size * 3;
                var y = h * (0.04f + 0.3f * Noise(i, 8));
                using var cloud = new SKPath { FillType = SKPathFillType.Winding };
                cloud.AddCircle(_hero.Left + x - size, _hero.Top + y + size * 0.3f, size * 0.7f);
                cloud.AddCircle(_hero.Left + x, _hero.Top + y, size);
                cloud.AddCircle(_hero.Left + x + size * 1.1f, _hero.Top + y + size * 0.25f, size * 0.75f);
                C.DrawPath(cloud, paint);
            }
        }
        if (sky is "rainy" or "pouring" or "lightning-rainy" or "snowy-rainy" or "hail")
        {
            paint.StrokeWidth = Math.Max(1, MathF.Round(s * 0.8f));
            paint.IsAntialias = false;
            for (var i = 0; i < w * h / (sky == "pouring" ? 260 : 480); i++)
            {
                var near = 0.5f + Noise(i, 1) * 0.5f;
                var y = (Noise(i, 2) * h * 1.2f + t * h * 0.75f * near) % (h * 1.2f) - h * 0.1f;
                var x = _hero.Left + Noise(i, 3) * w * 1.15f - y * 0.1f;
                paint.Color = new SKColor(130, 180, 255, (byte)(50 + 90 * near));
                C.DrawLine(x, _hero.Top + y, x - 1.1f * s * near, _hero.Top + y + 8 * s * near, paint);
            }
        }
        if (sky is "snowy" or "snowy-rainy")
            for (var i = 0; i < w * h / 420; i++)
            {
                var near = 0.4f + Noise(i, 4) * 0.6f;
                var y = (Noise(i, 5) * h * 1.1f + t * 13 * s * near) % (h * 1.1f);
                var x = _hero.Left + (Noise(i, 6) * w + MathF.Sin(t * 0.9f * near + i) * 4 * s + w) % w;
                paint.Color = SKColors.White.WithAlpha((byte)(70 + 140 * near));
                var dot = MathF.Max(1, MathF.Round(1.9f * s * near));
                C.DrawRect(MathF.Round(x), _hero.Top + MathF.Round(y), dot, dot, paint);
            }
        if (sky is "lightning" or "lightning-rainy" && t % 9 < 0.5f)
        {
            // One flash that fades; nothing on a wall should flicker.
            paint.Color = new SKColor(220, 225, 255, (byte)(70 * (1 - t % 9 / 0.5f)));
            C.DrawRect(_hero, paint);
        }
        C.RestoreToCount(saved);
    }

    // ── Values ────────────────────────────────────────────────────────────────

    protected override void DrawFront(int width, int height)
    {
        if (ShowsHero) Hero();
        if (_home.Rooms.Count > 0 && (!_small || _page > 0))
        {
            var first = (_small ? _page - 1 : _page) * _columns * _rows;
            var gap = Math.Max(1, MathF.Round(3 * U));
            var (w, h) = ((_tiles.Width + gap) / _columns, (_tiles.Height + gap) / _rows);
            var shown = _home.Rooms.Skip(first).Take(_columns * _rows).ToArray();
            var tile = new SKSize(MathF.Floor(w - gap), MathF.Floor(h - gap));
            // All names in one size, or the picture gets restless.
            var name = Fitting(shown.Select(r => r.Name), tile.Width * 0.9f, Math.Clamp(tile.Height * 0.27f, 7, 30), Math.Max(6, tile.Height * 0.17f));
            for (var i = 0; i < shown.Length; i++)
                Room(shown[i], SKRect.Create(MathF.Round(_tiles.Left + i % _columns * w), MathF.Round(_tiles.Top + i / _columns * h), tile.Width, tile.Height), name);
        }
        if (!_line.IsEmpty) Line(_line);
    }

    private void Hero()
    {
        var r = _hero;
        var pad = Math.Max(2, MathF.Round(Math.Min(r.Width, r.Height) * 0.04f));
        var (x, w) = (r.Left + pad, r.Width - pad * 2);
        var now = DateTime.Now;
        var soft = new SKColor(205, 222, 245);
        var days = _home.Days.Take((int)Math.Min(5, w / Math.Max(28, 40 * U))).ToArray();
        // From wide and low to tall: the clock beside the weather, or above it.
        var wide = w > r.Height * 1.5f;
        var clock = wide ? Math.Min(r.Height * 0.46f, w * 0.2f) : Math.Min(r.Height * 0.27f, w * 0.38f);
        var line = Math.Clamp(clock * 0.36f, 7, 40);
        var half = wide ? w * 0.5f : w;
        var date = now.ToString(T("dddd, d. MMMM", "dddd, MMMM d"), HaState.Culture);
        if (Measure(date, line) > half) date = now.ToString(T("ddd, d. MMM", "ddd, MMM d"), HaState.Culture);
        var align = wide ? SKTextAlign.Left : SKTextAlign.Center;
        // Without weather the clock has the place for itself.
        var first = _home.Condition == null && (demo || HomeAssistantBridge.Connected) ? r.MidY - (clock + line) / 2 : r.Top + pad;
        Text(now.ToString("HH:mm"), Colors.Value, x, first, half, clock, clock, align);
        Text(date, soft, x, first + clock, half, line, line, align);

        var below = r.Top + pad + clock + line + pad * 0.5f;
        var strip = days.Length > 1 && r.Bottom - below > (wide ? 22 : 50) ? wide ? r.Bottom - below - pad : (r.Bottom - below) * 0.5f : 0;
        var weather = wide ? new SKRect(x + half, r.Top + pad, x + w, strip > 0 ? below : r.Bottom - pad) : new SKRect(x, below, x + w, r.Bottom - strip - pad);
        if (_home.Condition is { } condition && weather.Height >= 8)
        {
            var side = Math.Min(weather.Height * 0.85f, weather.Width * 0.34f);
            var degrees = _home.Outside is { } o ? Number(o, 0) + "°" : "";
            var word = HaState.Word(condition);
            var small = weather.Height >= 26 ? Math.Clamp(weather.Height * 0.3f, 7, 26) : 0;
            var big = Math.Min((weather.Height - small) * 0.95f, weather.Width * 0.34f);
            var text = Math.Max(Measure(degrees, big), small > 0 ? Math.Min(Measure(word, small), weather.Width - side - 4) : 0);
            var left = weather.MidX - (side + 4 + text) / 2;
            var night = Sky == "partlycloudy-night" && side >= 12;
            Icon(night ? "weather-night-partly-cloudy" : HaState.WeatherIcon(condition), left + side / 2, weather.MidY, side, HaState.WeatherColor(night ? "clear-night" : condition), "weather");
            var top = weather.MidY - (big + small) / 2;
            Text(degrees, Colors.Value, left + side + 4, top, text + 1, big, big, SKTextAlign.Center);
            if (small > 0) Text(word, soft, left + side + 4, top + big, text + 1, small, small, SKTextAlign.Center);
        }
        else if (!demo && !HomeAssistantBridge.Connected)
            Text(T("Home Assistant ist nicht verbunden", "Home Assistant is not connected"), soft, weather.Left, weather.Top, weather.Width, weather.Height, line, SKTextAlign.Center);

        if (strip <= 0) return;
        var area = new SKRect(r.Left, r.Bottom - strip, r.Right, r.Bottom);
        Rect(area.Left, area.Top, area.Width, area.Height, new SKColor(0, 0, 0, 80));
        var cell = area.Width / days.Length;
        var row = Math.Clamp(area.Height * 0.25f, 6, 24);
        for (var i = 0; i < days.Length; i++)
        {
            var left = area.Left + i * cell;
            Text(days[i].Utc.ToLocalTime().ToString("ddd", HaState.Culture).TrimEnd('.'), soft, left, area.Top + 1, cell, row, row, SKTextAlign.Center);
            Icon(HaState.WeatherIcon(days[i].Condition), left + cell / 2, area.MidY, Math.Min(cell * 0.8f, area.Height - row * 2 - 3), HaState.WeatherColor(days[i].Condition), "weather");
            var high = days[i].Temperature is { } t ? $"{Math.Round(t):0}°" : "";
            var both = days[i].Low is { } low ? $"{high} {Math.Round(low):0}°" : high;
            Text(Measure(both, row) < cell - 3 ? both : high, Colors.Value, left, area.Bottom - row - 1, cell, row, row, SKTextAlign.Center);
        }
    }

    private static readonly (double At, SKColor Color)[] Steps =
    [
        (0, new(120, 170, 255)), (12, new(60, 150, 255)), (17, new(40, 200, 220)), (20.5, new(80, 215, 110)), (23, new(190, 215, 60)), (25.5, new(255, 165, 40)), (29, new(255, 75, 50))
    ];

    /// <summary>From blue over green to red, with green where people feel well.</summary>
    internal static SKColor Warmth(double celsius)
    {
        if (celsius <= Steps[0].At) return Steps[0].Color;
        for (var i = 1; i < Steps.Length; i++)
            if (celsius <= Steps[i].At) return GameFx.Lerp(Steps[i - 1].Color, Steps[i].Color, (float)((celsius - Steps[i - 1].At) / (Steps[i].At - Steps[i - 1].At)));
        return Steps[^1].Color;
    }

    private void Room(HomeRoom room, SKRect r, float nameSize)
    {
        var warmth = room.Celsius is { } celsius ? Warmth(celsius) : HaState.Gray;
        Card(r);
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, r.Top), new SKPoint(0, r.Bottom), [warmth.WithAlpha(10), warmth.WithAlpha(62)], SKShaderTileMode.Clamp))
        using (var paint = new SKPaint { Shader = shader })
            C.DrawRect(r, paint);
        var edge = Math.Max(1, MathF.Round(r.Height * 0.045f));
        Rect(r.Left, r.Bottom - edge, r.Width, edge, warmth);

        var pad = Math.Max(2, MathF.Round(r.Width * 0.05f));
        var (x, w) = (r.Left + pad, r.Width - pad * 2);
        var y = r.Top + Math.Max(1, MathF.Round(r.Height * 0.05f));
        Text(room.Name, Colors.Label, x, y, w, nameSize, nameSize);
        var body = new SKRect(x, y + nameSize, x + w, r.Bottom - edge - 1);

        var side = Math.Clamp(body.Height * 0.42f, 6, 34);
        var right = body.Right;
        if (room.LightsOn > 0) Icon("lightbulb", right - side / 2, body.Top + side * 0.6f, side, HaState.Amber, "light");
        if (room.Open) Icon("window-open-variant", right - side / 2 - (room.LightsOn > 0 ? side : 0), body.Top + side * 0.6f, side, HaState.Red, "binary_sensor");
        if (room.Temperature is not { } degrees)
        {
            var state = room.LightsOn > 0 ? T("Licht an", "Light on") : room.Open ? T("Offen", "Open") : "–";
            Text(state, Colors.Value, x, body.Top, body.Width - side - 2, body.Height, Math.Min(body.Height * 0.5f, 30));
            return;
        }
        var taken = (room.LightsOn > 0 ? side : 0) + (room.Open ? side : 0);
        var damp = room.Humidity is { } percent ? $"{percent:0}%" : "";
        var small = Math.Clamp(body.Height * 0.36f, 6, 28);
        var wet = damp.Length > 0 ? Measure(damp, small) : 0;
        Text(Number(degrees, 1) + "°", Colors.Value, x, body.Top, w - Math.Max(taken, wet) - 2, body.Height, Math.Min(body.Height * 0.88f, 72));
        if (wet > 0) Text(damp, Colors.Label, right - wet, body.Bottom - small, wet + 1, small, small, SKTextAlign.Right);
    }

    /// <summary>One line for what one looks at before going to bed.</summary>
    private void Line(SKRect r)
    {
        var alarm = _home.Alarms.Count > 0;
        Card(r, alarm ? new SKColor(190, 20, 15) : null);
        var size = Math.Clamp(r.Height * 0.72f, 6, 26);
        var side = r.Height * 0.8f;
        var (x, right) = (r.Left + r.Height * 0.2f, r.Right - r.Height * 0.2f);
        void Put(string icon, string text, SKColor color, float most)
        {
            Icon(icon, x + side / 2, r.MidY, side, color);
            x += side + 2;
            var w = Math.Min(Measure(text, size) + 1, most - side - 2);
            Text(text, Colors.Value, x, r.Top, w, r.Height, size);
            x += w + size * 0.8f;
        }

        if (alarm)
        {
            Put("alert", $"Alarm: {string.Join(", ", _home.Alarms)}", SKColors.White, right - x);
            return;
        }

        // Who is at home, from the right.
        foreach (var person in _home.People.Reverse())
        {
            var w = Measure(person.Name, size) + size * 0.5f;
            if (right - w < r.Left + r.Width * 0.55f) break;
            Text(person.Name, person.Home ? HaState.Green : HaState.Gray, right - w, r.Top, w + 1, r.Height, size, SKTextAlign.Right);
            right -= w + 2;
        }
        if (_home.HasLights) Put("lightbulb", _home.LightsOn.ToString(), _home.LightsOn > 0 ? HaState.Amber : HaState.Gray, right - x);
        if (!_home.HasOpenings) return;
        if (_home.Open.Count == 0) Put("shield-check", T("Alles zu", "All closed"), HaState.Green, right - x);
        else
        {
            string[] ways = [string.Join(", ", _home.Open), $"{_home.Open.Count} {T("offen", "open")}", _home.Open.Count.ToString()];
            Put("window-open-variant", ways.FirstOrDefault(t => Measure(t, size) < right - x - side - 4) ?? ways[^1], HaState.Red, right - x);
        }
    }
}
