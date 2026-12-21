using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>Where the power of the house comes from and who takes it, as a stream of dots; below it the hours of today.</summary>
internal sealed class HaEnergyTemplate(ICanvas host, bool demo) : HaTemplate(host)
{
    private static readonly SKColor Sun = new(255, 190, 40), Grid = new(80, 150, 255), Battery = new(70, 215, 120), Use = new(190, 120, 255);

    private static readonly SKColor[] UserColors = [new(255, 110, 130), new(255, 150, 80), Use, new(80, 200, 230), new(120, 220, 150), new(150, 165, 190)];

    /// <summary>A way power takes. The points are a pixel or so apart, so a dot only has to look one up.</summary>
    private sealed record Stream(SKPoint[] Points, SKColor Color, float Watts);

    private readonly HaPlanner<EnergyPlan> _planner = new(EnergyPlan.Make);
    private readonly List<Stream> _streams = [];
    private EnergyModel _energy = new(null, [], [], new double[24], new double[24], 0, null);
    private EnergyUser[] _users = [];
    private SKRect _flow, _list, _day;
    private bool _tall;
    private SKPoint _house;
    private float _radius, _node;

    protected override int Read(double time, int page, IReadOnlySet<string> use, IReadOnlySet<string> leaveOut, int width, int height)
    {
        if (!demo) HomeAssistantBridge.WantEnergy();
        _energy = demo ? EnergyDemo.Model(time) : _planner.Get(use, leaveOut).Read();
        Arrange(width, height);
        var mark = new HashCode();
        mark.Add((_energy.House, (int)(_energy.Hour * 12), _energy.Problem, HomeAssistantBridge.Connected));
        foreach (var source in _energy.Sources) mark.Add(source);
        foreach (var user in _users) mark.Add(user);
        foreach (var kwh in _energy.UsedByHour) mark.Add(kwh);
        return mark.ToHashCode();
    }

    private SKPoint Source(int i) => new(_flow.Left + _node * 1.35f, _flow.Top + _flow.Height * (i + 0.5f) / Math.Max(1, _energy.Sources.Count));
    private float RowHeight => _list.Height / Math.Max(1, _users.Length);

    private void Arrange(int w, int h)
    {
        var day = h >= 90 && _energy.Used > 0.005 ? MathF.Round(h * 0.28f) : 0;
        _day = day > 0 ? new SKRect(0, h - day, w, h) : SKRect.Empty;
        _flow = new SKRect(0, 0, w, h - day);
        // Beside the house if there is room for their names, below it on a tall wall or a narrow card.
        _tall = h >= 100 && (h > w || w < 190);
        var withUsers = (w >= 190 || _tall) && _energy.Users.Count > 0;
        _list = new SKRect(MathF.Round(w * 0.62f), 0, w, _flow.Bottom);
        if (_tall && withUsers) (_list, _flow) = (new SKRect(0, MathF.Round(_flow.Bottom * 0.52f), w, _flow.Bottom - 2), new SKRect(0, 0, w, MathF.Round(_flow.Bottom * 0.5f)));
        var rows = Math.Clamp((int)(_list.Height / Math.Max(13, 23 * U)), 1, 8);
        // Those the card names first and always, then what draws most.
        var chosen = _energy.Users.Where(u => u.Chosen >= 0).OrderBy(u => u.Chosen).ToArray();
        var others = _energy.Users.Where(u => u.Chosen < 0 && u.Watts >= 1).OrderByDescending(u => u.Watts).ToArray();
        if (chosen.Length + others.Length == 0) others = _energy.Users.Where(u => u.Today > 0).OrderByDescending(u => u.Today).ToArray();
        _users = !withUsers ? [] : chosen.Concat(others).Take(rows).ToArray();
        var beside = _users.Length > 0 && !_tall;
        _radius = MathF.Round(Math.Min(_flow.Height * (beside ? 0.36f : 0.44f), w * (beside ? 0.125f : 0.2f)));
        _house = new SKPoint(MathF.Round(w * (beside ? 0.4f : 0.72f)), MathF.Round(_flow.MidY));
        _node = MathF.Round(Math.Min(_flow.Height / Math.Max(2, _energy.Sources.Count) * 0.33f, w * 0.06f));
    }

    private static SKColor ColorOf(EnergyKind kind) => kind switch { EnergyKind.Solar => Sun, EnergyKind.Battery => Battery, _ => Grid };

    private static SKColor ColorOfUser(int i) => UserColors[Math.Min(i, UserColors.Length - 1)];

    // ── Streams ───────────────────────────────────────────────────────────────

    /// <param name="bend">Where it turns: 0.5 in the middle, more keeps the line level for longer.</param>
    private static SKPoint[] Curve(SKPoint a, SKPoint b, float bend = 0.5f)
    {
        var middle = a.X + (b.X - a.X) * bend;
        using var path = new SKPath();
        path.MoveTo(a);
        path.CubicTo(middle, a.Y, middle, b.Y, b.X, b.Y);
        // Measured along the line, so dots keep their distance in the bend too.
        using var measure = new SKPathMeasure(path);
        var steps = Math.Max(2, (int)measure.Length);
        return Enumerable.Range(0, steps + 1).Select(i => measure.GetPosition(measure.Length * i / steps)).ToArray();
    }

    private float LineOf(double watts) => Math.Clamp(MathF.Round((1 + (float)Math.Sqrt(Math.Abs(watts)) / 18) * Math.Max(0.7f, U)), 1, 9 * Math.Max(1, U));

    protected override void DrawBack(int width, int height)
    {
        _streams.Clear();
        if (_energy.Problem != null) return;
        for (var i = 0; i < _energy.Sources.Count; i++)
        {
            var (s, at) = (_energy.Sources[i], Source(i));
            // They come together at the ring, not in the middle of it.
            var points = Curve(new SKPoint(at.X + _node, at.Y), new SKPoint(_house.X - _radius, _house.Y + (i - (_energy.Sources.Count - 1) / 2f) * _radius * 0.4f), 0.95f);
            if (s.Watts < 0) Array.Reverse(points);
            _streams.Add(new Stream(points, ColorOf(s.Kind), (float)Math.Abs(s.Watts ?? 0)));
        }
        for (var i = 0; i < _users.Length && !_tall; i++)
        {
            var from = new SKPoint(_house.X + _radius, _house.Y + (i - (_users.Length - 1) / 2f) * _radius * 1.2f / _users.Length);
            _streams.Add(new Stream(Curve(from, new SKPoint(_list.Left - 2, _list.Top + RowHeight * (i + 0.5f))), ColorOfUser(i), (float)(_users[i].Watts ?? 0)));
        }
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeCap = SKStrokeCap.Round };
        foreach (var stream in _streams)
        {
            using var path = new SKPath();
            path.AddPoly(stream.Points, false);
            paint.StrokeWidth = stream.Watts < 1 ? 1 : LineOf(stream.Watts);
            paint.Color = stream.Watts < 1 ? Track : GameFx.Shade(stream.Color, 0.32f);
            C.DrawPath(path, paint);
        }
    }

    protected override void DrawMoving(int width, int height, double time)
    {
        using var paint = new SKPaint { IsAntialias = true };
        foreach (var (points, color, watts) in _streams)
        {
            if (watts < 1) continue;
            // More power: closer and bigger. All at one speed, or the dots would jump whenever a value changes.
            var apart = watts switch { < 30 => 32, < 150 => 24, < 800 => 16, _ => 8 } * Math.Max(0.5f, U);
            var size = Math.Max(1, LineOf(watts) * 0.5f);
            var (glow, core) = (color.WithAlpha(90), GameFx.Lerp(color, SKColors.White, 0.45f));
            for (var at = (float)(time * 34 * Math.Max(0.5f, U) % apart); at < points.Length; at += apart)
            {
                var p = points[(int)at];
                paint.Color = glow;
                C.DrawCircle(p.X, p.Y, size * 1.9f, paint);
                paint.Color = core;
                C.DrawCircle(p.X, p.Y, size, paint);
            }
        }
    }

    // ── Values ────────────────────────────────────────────────────────────────

    private static (string Value, string Unit) Power(double watts)
    {
        var w = Math.Abs(watts);
        return w >= 1000 ? (Number(w / 1000, w >= 10000 ? 1 : 2), "kW") : (Number(w, 0), "W");
    }

    private static string Short(double? watts) => watts is { } w && Power(w) is var (value, unit) ? $"{value} {unit}" : "–";

    protected override void DrawFront(int width, int height)
    {
        if (_energy.Problem != null)
        {
            var text = demo || HomeAssistantBridge.Connected ? _energy.Problem : T("Home Assistant ist nicht verbunden", "Home Assistant is not connected");
            Text(text, Colors.Label, 2, 0, width - 4, height, Math.Clamp(height * 0.1f, 6, 24), SKTextAlign.Center);
            return;
        }
        for (var i = 0; i < _energy.Sources.Count; i++) DrawSource(_energy.Sources[i], Source(i));
        DrawHouse();
        DrawUsers();
        if (!_day.IsEmpty) DrawDay();
    }

    private void Ring(SKPoint at, float radius, float wide, IEnumerable<(double Share, SKColor Color)> parts)
    {
        using var paint = new SKPaint { IsAntialias = true, Color = Background.WithAlpha(255) };
        C.DrawCircle(at, radius, paint);
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = wide;
        var r = radius - wide / 2;
        paint.Color = Track;
        C.DrawCircle(at, r, paint);
        var start = -90f;
        foreach (var (share, color) in parts)
        {
            var sweep = (float)(360 * Math.Clamp(share, 0, 1));
            paint.Color = color;
            if (sweep > 0.5f) C.DrawArc(new SKRect(at.X - r, at.Y - r, at.X + r, at.Y + r), start, sweep, false, paint);
            start += sweep;
        }
    }

    private void DrawSource(EnergySource s, SKPoint at)
    {
        var color = ColorOf(s.Kind);
        var idle = s.Watts is null or (> -1 and < 1);
        Ring(at, _node, Math.Max(1, MathF.Round(_node * 0.14f)), [(s is { Kind: EnergyKind.Battery, Charge: { } charge } ? charge / 100 : idle ? 0 : 1, color)]);
        var icon = s.Kind switch
        {
            EnergyKind.Solar => "white-balance-sunny",
            EnergyKind.Battery => s.Watts < -1 ? "battery-charging" : "battery",
            _ => "transmission-tower"
        };
        Icon(icon, at.X, at.Y, _node * 1.15f, idle ? HaState.Gray : color);
        // Beside the circle, above and below the line that leaves it.
        var left = at.X + _node + Math.Max(2, 3 * U);
        var w = _house.X - _radius - left - 2;
        var size = Math.Clamp(_node * 0.8f, 7, 34);
        // Where the sources are close together, the top one is not cut off above.
        Text(Short(s.Watts), idle ? Colors.Label : Colors.Value, left, Math.Max(_flow.Top, at.Y - size - _node * 0.28f), w * 0.95f, size, size);
        if (_flow.Height / _energy.Sources.Count < 32) return;
        var small = Math.Clamp(_node * 0.55f, 6, 24);
        var below = s is { Kind: EnergyKind.Battery, Charge: { } level } ? $"{level:0}%"
            : s.Kind == EnergyKind.Grid ? s.Watts < -1 ? T("Einspeisung", "Export") : T("Netz", "Grid") : s.Kind == EnergyKind.Battery ? T("Akku", "Battery") : T("Sonne", "Solar");
        Text(below, color, left, at.Y + _node * 0.32f, w * 0.75f, small, small);
    }

    private void DrawHouse()
    {
        var inflow = _energy.Sources.Where(s => s.Watts > 0).Sum(s => s.Watts!.Value);
        Ring(_house, _radius, Math.Max(2, MathF.Round(_radius * 0.14f)), _energy.Sources.Where(s => s.Watts > 0).Select(s => (s.Watts!.Value / Math.Max(1, inflow), ColorOf(s.Kind))));
        var inner = _radius * 0.74f;
        var tall = _radius >= 22;
        if (tall) Icon("home", _house.X, _house.Y - _radius * 0.42f, _radius * 0.48f, Colors.Label);
        // Where the meter tells no power, what was used today.
        var (value, unit) = _energy.House is { } watts ? Power(watts) : _energy.Used > 0 ? (Number(_energy.Used, 1), "kWh") : ("–", "");
        var size = Math.Max(7, _radius * (tall ? 0.6f : 0.75f));
        Text(value, Colors.Value, _house.X - inner, _house.Y - _radius * (tall ? 0.2f : 0.55f), inner * 2, size, size, SKTextAlign.Center);
        var small = Math.Max(6, _radius * 0.3f);
        Text(unit, Colors.Label, _house.X - inner, _house.Y + _radius * (tall ? 0.38f : 0.2f), inner * 2, small, small, SKTextAlign.Center);
    }

    // What it drew today while it draws nothing now; "0 W" for what has done nothing all day.
    private static string ValueOf(EnergyUser user) =>
        user.Watts is > 0 ? Short(user.Watts) : user.Today is >= 0.05 and var today ? $"{Number(today, 1)} kWh" : user.Watts != null ? Short(0) : "–";

    private void DrawUsers()
    {
        if (_users.Length == 0) return;
        var most = Math.Max(1, _users.Max(u => u.Watts ?? 0));
        var mark = Math.Max(1, MathF.Round(2 * U));
        var x = _list.Left + mark * 2;
        var w = _list.Right - x - mark * 2;
        // All in the size in which the longest name fits beside its value; what is still too long then is cut.
        var size = MathF.Round(Math.Clamp(Math.Min(RowHeight * 0.62f, 18 * Math.Max(0.7f, U)), 6, 40));
        var least = Math.Max(6, size * 0.65f);
        bool Fits(string name, EnergyUser user) => Measure(name, size) + Measure(ValueOf(user), size) + 5 <= w;
        // "Cellar - Office - Socket - Screen" is the screen, if there is no room for more.
        var names = _users.Select(u =>
        {
            var name = u.Name;
            while (!Fits(name, u) && name.IndexOf(" - ", StringComparison.Ordinal) is > 0 and var at && name.Length - at - 3 >= 3) name = name[(at + 3)..];
            return name;
        }).ToArray();
        while (size > least && _users.Where((u, i) => !Fits(names[i], u)).Any()) size--;
        var bar = Math.Max(1, MathF.Round(size * 0.22f));
        for (var i = 0; i < _users.Length; i++)
        {
            var (user, value, color) = (_users[i], ValueOf(_users[i]), ColorOfUser(i));
            var needs = Measure(value, size) + 1;
            var top = MathF.Round(_list.Top + RowHeight * (i + 0.5f) - (size + bar + 2) / 2);
            Rect(_list.Left, top, mark, size + bar + 2, color);
            HaText.Draw(C, Host, names[i], Colors.Label, x, top, w - needs - 3, size, size, SKTextAlign.Left, shrinkToWidth: false);
            Text(value, Colors.Value, x + w - needs, top, needs, size, size, SKTextAlign.Right);
            Rect(x, top + size + 1, w, bar, Track);
            Rect(x, top + size + 1, MathF.Round(w * (float)((user.Watts ?? 0) / most)), bar, color);
        }
    }

    private void DrawDay()
    {
        var pad = Math.Max(2, MathF.Round(3 * U));
        Card(new SKRect(_day.Left, _day.Top + 1, _day.Right, _day.Bottom));
        var text = MathF.Round(_day.Width * (_tall ? 0.36f : 0.27f));
        var solar = _energy.SolarByHour.Sum();
        var lines = new List<(string Text, SKColor Color)> { (T("Heute", "Today"), Colors.Label), ($"{Number(_energy.Used, 1)} kWh", Colors.Value) };
        if (solar > 0.05)
        {
            var bought = _energy.Sources.Where(s => s.Kind == EnergyKind.Grid).Sum(s => s.In ?? 0);
            lines.Add(($"{Math.Clamp(100 * (1 - bought / Math.Max(0.01, _energy.Used)), 0, 100):0}% {T("autark", "own")}", Battery));
        }
        else if (_energy.Hour >= 1) lines.Add(($"Ø {Short(_energy.Used / _energy.Hour * 1000)}", Colors.Label));
        var row = (_day.Height - pad * 2) / lines.Count;
        for (var i = 0; i < lines.Count; i++)
            Text(lines[i].Text, lines[i].Color, _day.Left + pad * 2, _day.Top + pad + i * row, text - pad * 2, row, Math.Clamp(row * (i == 1 ? 1 : 0.85f), 6, 34));

        var area = new SKRect(_day.Left + text + pad, _day.Top + pad * 1.5f, _day.Right - pad * 2, _day.Bottom - pad);
        var small = _day.Height >= 34 ? Math.Clamp(_day.Height * 0.2f, 6, 20) : 0;
        area.Bottom = MathF.Round(area.Bottom - small);
        var top = Math.Max(0.1, Math.Max(_energy.UsedByHour.Max(), _energy.SolarByHour.Max()));
        var cell = area.Width / 24;
        float High(double kwh) => MathF.Round(area.Height * (float)(Math.Max(0, kwh) / top));
        for (var hour = 0; hour < 24; hour++)
        {
            var (x, next) = (MathF.Round(area.Left + hour * cell), MathF.Round(area.Left + (hour + 1) * cell));
            var w = Math.Max(1, next - x - Math.Max(1, MathF.Round(cell * 0.18f)));
            Rect(x, area.Bottom - 1, w, 1, Track);
            var now = hour == (int)_energy.Hour;
            // Sun behind, what was used in front of it.
            var (sun, used) = (High(_energy.SolarByHour[hour]), High(_energy.UsedByHour[hour]));
            Rect(x, area.Bottom - sun, w, sun, now ? Sun : GameFx.Shade(Sun, 0.6f));
            Rect(x, area.Bottom - used, solar > 0.05 ? Math.Max(1, MathF.Round(w * 0.6f)) : w, used, now ? Use : GameFx.Shade(Use, 0.75f));
            if (small > 0 && hour % 6 == 0) Text(hour.ToString("00"), Colors.Label, x, area.Bottom + 1, cell * 3, small - 1, small - 1);
        }
    }
}
