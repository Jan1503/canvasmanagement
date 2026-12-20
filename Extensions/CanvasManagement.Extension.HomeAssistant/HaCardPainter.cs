using System.Text.RegularExpressions;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>Colours of a dashboard on the wall.</summary>
internal readonly record struct HaCardColors(SKColor Card, SKColor Label, SKColor Value);

/// <summary>Draws one card into its place, in bitmap letters and from what <see cref="HomeAssistantBridge" /> knows.</summary>
internal sealed partial class HaCardPainter(ICanvas host, HaCardColors colors)
{
    private static readonly SKColor[] Lines =
        [HaState.Blue, HaState.Orange, HaState.Green, new(200, 110, 255), HaState.Amber, HaState.Red, new(0, 200, 200), new(230, 230, 230)];

    private SKCanvas _c = null!;

    public void Draw(SKCanvas canvas, HaPlaced placed)
    {
        _c = canvas;
        var (card, r) = placed;
        // Those move, and are drawn in every frame.
        if (r.Width < 4 || r.Height < 4 || card.Kind == HaCardKind.Verpixeld) return;
        var saved = canvas.Save();
        canvas.ClipRect(r);
        if (card.Kind != HaCardKind.Heading && colors.Card.Alpha > 0)
        {
            using var back = new SKPaint { Color = colors.Card, IsAntialias = true };
            var corner = Math.Clamp(Math.Min(r.Width, r.Height) / 12, 1, 8);
            canvas.DrawRoundRect(r, corner, corner, back);
        }

        var pad = Math.Clamp(MathF.Round(Math.Min(r.Width, r.Height) * 0.06f), 1, 10);
        var box = SKRect.Create(r.Left + pad * 1.5f, r.Top + pad, r.Width - pad * 3, r.Height - pad * 2);
        switch (card.Kind)
        {
            case HaCardKind.Tile: Tile(card, box, r); break;
            case HaCardKind.Button: Button(card, box); break;
            case HaCardKind.Heading: Heading(card, box); break;
            case HaCardKind.Entities: Entities(card, box); break;
            case HaCardKind.Glance: Glance(card, box); break;
            case HaCardKind.Gauge: Gauge(card, box); break;
            case HaCardKind.Graph: Graph(card, box); break;
            case HaCardKind.Weather: Weather(card, box); break;
            case HaCardKind.Thermostat: Thermostat(card, box); break;
            case HaCardKind.Media: Media(card, box); break;
            case HaCardKind.Clock: Clock(card, box); break;
            case HaCardKind.Text: Paragraph(card, box); break;
            default: Note(card.Type.Length > 0 ? card.Type : "?", box); break;
        }
        canvas.RestoreToCount(saved);
    }

    // ── Pieces ────────────────────────────────────────────────────────────────

    private void Text(string text, SKColor color, SKRect r, float size, SKTextAlign align = SKTextAlign.Left) =>
        HaText.Draw(_c, host, text, color, r.Left, r.Top, r.Width, r.Height, MathF.Min(size, r.Height), align);

    private float Measure(string text, float size) => HaText.Measure(host, text, size, true);

    private void Note(string text, SKRect r) => Text(text, new SKColor(90, 96, 108), r, Math.Clamp(r.Height * 0.4f, 6, 20), SKTextAlign.Center);

    private void Icon(HaCardEntity on, SKRect r, SKColor? color = null)
    {
        HomeAssistantBridge.TryGet(on.Id, out var e);
        HaIcons.Draw(_c, HaState.IconOf(on), e.DeviceClass, HaState.DomainOf(on.Id), r.MidX, r.MidY, Math.Min(r.Width, r.Height), color ?? HaState.ColorOf(on));
    }

    /// <summary>A number large with its unit small beside it; both get smaller until they fit.</summary>
    private void Value((string Value, string Unit) what, SKRect r, float size, SKTextAlign align = SKTextAlign.Left, SKColor? color = null)
    {
        var (value, unit) = what;
        var white = color ?? colors.Value;
        size = MathF.Min(size, r.Height);
        if (unit.Length == 0)
        {
            Text(value, white, r, size, align);
            return;
        }

        // Units stand on the same line; "°" belongs to the number itself.
        if (unit == "°")
        {
            Text(value + unit, white, r, size, align);
            return;
        }
        for (; size >= 6; size -= size > 24 ? 3 : 1)
        {
            var small = Math.Max(6, size * 0.6f);
            var gap = Math.Max(2, size * 0.12f);
            var (w, u) = (Measure(value, size), Measure(unit, small));
            if (w + gap + u > r.Width) continue;
            var x = align switch { SKTextAlign.Right => r.Right - w - gap - u, SKTextAlign.Center => r.MidX - (w + gap + u) / 2, _ => r.Left };
            using var number = CanvasText.Render(host, value, white, size);
            using var label = CanvasText.Render(host, unit, colors.Label, small);
            if (number == null || label == null) return;
            var (nw, nh) = CanvasText.DestSize(number, size);
            var (lw, lh) = CanvasText.DestSize(label, small);
            var top = MathF.Round(r.MidY - nh / 2);
            CanvasText.Blit(_c, number, MathF.Round(x), top, nw, nh);
            // Letters stand on a line about a fifth above the lower edge of their cell.
            CanvasText.Blit(_c, label, MathF.Round(x + w + gap), MathF.Round(top + nh * 0.8f - lh * 0.8f), lw, lh);
            return;
        }
        Text($"{value} {unit}", white, r, r.Height, align);
    }

    // ── Cards ─────────────────────────────────────────────────────────────────

    private void Tile(HaCard card, SKRect r, SKRect whole)
    {
        var on = card.Entity!;
        var value = HaState.Of(on);
        var color = HaState.ColorOf(on);
        var missing = HomeAssistantBridge.TryGet(on.Id, out var e) && HaState.Missing(e.State);
        SKColor? text = missing ? HaState.Gray : null;

        if (r.Height < (r.Width < 80 ? 18 : 26))
        {
            // One line: icon, name, value.
            var icon = MathF.Min(r.Height, 20);
            Icon(on, SKRect.Create(r.Left, r.MidY - icon / 2, icon, icon));
            var rest = new SKRect(r.Left + icon + 3, r.Top, r.Right, r.Bottom);
            var size = Math.Clamp(r.Height * 0.85f, 6, 20);
            var needs = Math.Min(Measure(value.Value, size) + (value.Unit.Length > 0 ? Measure(value.Unit, Math.Max(6, size * 0.6f)) + 3 : 0), rest.Width * 0.6f);
            Value(value, new SKRect(rest.Right - needs - 1, rest.Top, rest.Right, rest.Bottom), size, SKTextAlign.Right, text);
            Text(on.Name, colors.Label, new SKRect(rest.Left, rest.Top, rest.Right - needs - 4, rest.Bottom), Math.Min(size, 14));
            return;
        }

        var nameHeight = Math.Clamp(r.Height * 0.3f, 8, 26);
        var body = new SKRect(r.Left, r.Top + nameHeight + 1, r.Right, r.Bottom);
        if (card.HasGraph)
        {
            var hours = (int)Math.Clamp(card.Json.Number("hours_to_show") ?? card.Json.Items("features").Select(f => f.Number("hours_to_show")).FirstOrDefault(h => h != null) ?? 24, 1, 72);
            Plot([(on.Id, color)], new SKRect(whole.Left, body.Top, whole.Right, whole.Bottom - 1), hours, 60);
        }
        Text(on.Name, colors.Label, new SKRect(r.Left, r.Top, r.Right, r.Top + nameHeight), nameHeight);
        var side = MathF.Min(body.Height * 0.85f, r.Width * 0.24f);
        Icon(on, SKRect.Create(body.Left, body.MidY - side / 2, side, side));
        var left = body.Left + side + Math.Max(3, side * 0.2f);
        Value(value, new SKRect(left, body.Top, body.Right, body.Bottom), Math.Min(body.Height * 0.85f, (r.Right - left) * 0.5f), color: text);
    }

    private void Button(HaCard card, SKRect r)
    {
        var on = card.Entity ?? new HaCardEntity("", card.Json);
        var name = card.Json.Text("name") ?? (card.Entity != null ? on.Name : "");
        var named = name.Length > 0 && card.Json.Flag("show_name", true);
        var shown = card.Entity != null && card.Json.Flag("show_state");
        var line = Math.Clamp(r.Height * 0.24f, 7, 24);
        var below = (named ? line : 0) + (shown ? line : 0);
        Icon(on, new SKRect(r.Left, r.Top, r.Right, r.Bottom - below - 1));
        if (named) Text(name, colors.Label, new SKRect(r.Left, r.Bottom - below, r.Right, r.Bottom - below + line), line, SKTextAlign.Center);
        if (shown) Value(HaState.Of(on), new SKRect(r.Left, r.Bottom - line, r.Right, r.Bottom), line, SKTextAlign.Center);
    }

    private void Heading(HaCard card, SKRect r)
    {
        var size = Math.Clamp(r.Height, 7, 30);
        var x = r.Left;
        if (card.Json.Text("icon") is { } icon)
        {
            var side = Math.Min(size, r.Height);
            HaIcons.Draw(_c, icon, null, "", x + side / 2, r.MidY, side, colors.Value);
            x += side + 3;
        }

        // Badges: states at the right end.
        var right = r.Right - 1;
        foreach (var badge in HaCardEntity.List(card.Json, "badges").Reverse())
        {
            var (value, unit) = HaState.Of(badge);
            var text = unit is "°" or "" ? value + unit : $"{value} {unit}";
            var w = Measure(text, size * 0.8f);
            if (right - w < x + (r.Right - r.Left) * 0.4f) break;
            Text(text, HaState.ColorOf(badge), new SKRect(right - w, r.Top, right + 1, r.Bottom), size * 0.8f);
            right -= w + 5;
        }
        Text(card.Json.Text("heading") ?? card.Json.Text("title") ?? "", card.Json.Text("heading_style") == "subtitle" ? colors.Label : colors.Value,
            new SKRect(x, r.Top, right - 2, r.Bottom), size);
    }

    /// <summary>The title of a card, if it has one; what is left of the place.</summary>
    private SKRect Title(HaCard card, SKRect r, float share)
    {
        if (card.Json.Text("title") is not { } title) return r;
        var h = Math.Clamp(r.Height * share, 7, 24);
        Text(title, colors.Value, new SKRect(r.Left, r.Top, r.Right, r.Top + h), h);
        return new SKRect(r.Left, r.Top + h + 1, r.Right, r.Bottom);
    }

    private void Entities(HaCard card, SKRect r)
    {
        var all = HaCardEntity.List(card.Json).ToArray();
        if (all.Length == 0)
        {
            Note(card.Type, r);
            return;
        }
        r = Title(card, r, 1f / (all.Length + 1));
        // More lines than can be read go side by side.
        var columns = r.Height / all.Length < 8 && r.Width > 160 ? 2 : 1;
        var lines = (int)Math.Ceiling(all.Length / (float)columns);
        var (w, h) = (r.Width / columns, r.Height / lines);
        for (var i = 0; i < all.Length; i++)
        {
            var row = SKRect.Create(r.Left + i / lines * w, r.Top + i % lines * h, w - (columns > 1 ? 4 : 0), h);
            var size = Math.Clamp(Math.Min(h * 0.8f, row.Width / 8), 6, 24);
            Icon(all[i], SKRect.Create(row.Left, row.MidY - size / 2, size, size));
            var value = HaState.Of(all[i]);
            var needs = Math.Min(Measure(value.Value, size) + (value.Unit.Length > 0 ? Measure(value.Unit, Math.Max(6, size * 0.6f)) + 4 : 0) + 1, row.Width * 0.6f);
            Value(value, new SKRect(row.Right - needs, row.Top, row.Right, row.Bottom), size, SKTextAlign.Right);
            Text(all[i].Name, colors.Label, new SKRect(row.Left + size + 3, row.Top, row.Right - needs - 3, row.Bottom), size);
        }
    }

    private void Glance(HaCard card, SKRect r)
    {
        var all = HaCardEntity.List(card.Json).ToArray();
        if (all.Length == 0) return;
        r = Title(card, r, 0.22f);
        var columns = (int)Math.Clamp(card.Json.Number("columns") ?? Math.Min(all.Length, 5), 1, all.Length);
        var lines = (int)Math.Ceiling(all.Length / (float)columns);
        var (w, h) = (r.Width / columns, r.Height / lines);
        var line = Math.Clamp(h * 0.27f, 6, 24);
        // All in the size that fits the longest.
        while (line > 6 && all.Any(e => Measure(e.Name, line) > w - 3 || Measure(string.Join(" ", HaState.Of(e).Value, HaState.Of(e).Unit).Trim(), line) > w - 3)) line--;
        for (var i = 0; i < all.Length; i++)
        {
            var cell = SKRect.Create(r.Left + i % columns * w + 1, r.Top + i / columns * h, w - 2, h);
            Text(all[i].Name, colors.Label, new SKRect(cell.Left, cell.Top, cell.Right, cell.Top + line), line, SKTextAlign.Center);
            Icon(all[i], new SKRect(cell.Left, cell.Top + line + 1, cell.Right, cell.Bottom - line - 1));
            Value(HaState.Of(all[i]), new SKRect(cell.Left, cell.Bottom - line, cell.Right, cell.Bottom), line, SKTextAlign.Center);
        }
    }

    /// <summary>An open ring: its track, how far it is filled, and the radius.</summary>
    private void Ring(SKPoint centre, float radius, float start, float sweep, IEnumerable<(float From, float To, SKColor Color)> parts)
    {
        using var paint = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(3, radius * 0.2f) };
        var r = radius - paint.StrokeWidth / 2;
        var oval = new SKRect(centre.X - r, centre.Y - r, centre.X + r, centre.Y + r);
        foreach (var (from, to, color) in parts)
        {
            paint.Color = color;
            if (to > from) _c.DrawArc(oval, start + sweep * from, sweep * (to - from), false, paint);
        }
    }

    private void Gauge(HaCard card, SKRect r)
    {
        var on = card.Entity!;
        var line = Math.Clamp(r.Height * 0.18f, 7, 24);
        Text(on.Name, colors.Label, new SKRect(r.Left, r.Bottom - line, r.Right, r.Bottom), line, SKTextAlign.Center);
        var area = new SKRect(r.Left, r.Top, r.Right, r.Bottom - line - 1);
        var radius = Math.Min(area.Width / 2, area.Height * 0.95f);
        var centre = new SKPoint(area.MidX, area.Top + (area.Height + radius) / 2);

        var (min, max) = (card.Json.Number("min") ?? 0, card.Json.Number("max") ?? 100);
        var value = HaState.Of(on);
        var raw = on.Options.Text("attribute") is { } a ? HomeAssistantBridge.Attr(on.Id, a) : HomeAssistantBridge.TryGet(on.Id, out var e) ? e.State : null;
        var parts = new List<(float, float, SKColor)> { (0, 1, new SKColor(45, 50, 60)) };
        if (HaState.TryNumber(raw, out var number) && max > min)
            parts.Add((0, (float)Math.Clamp((number - min) / (max - min), 0, 1), Severity(card, number)));
        Ring(centre, radius, 180, 180, parts);
        var inner = radius * 0.72f;
        Value(value, new SKRect(centre.X - inner, centre.Y - inner * 0.75f, centre.X + inner, centre.Y), radius * 0.5f, SKTextAlign.Center);
    }

    private static SKColor Severity(HaCard card, double value)
    {
        var steps = card.Json.Items("segments").Select(s => (From: s.Number("from") ?? 0, Color: HaState.Color(s.Text("color")) ?? HaState.Blue)).ToList();
        if (steps.Count == 0 && card.Json.Get("severity") is { ValueKind: System.Text.Json.JsonValueKind.Object } severity)
            foreach (var (name, color) in new[] { ("green", HaState.Green), ("yellow", HaState.Amber), ("red", HaState.Red) })
                if (severity.Number(name) is { } from) steps.Add((from, color));
        return steps.OrderBy(s => s.From).Where(s => s.From <= value).Select(s => (SKColor?)s.Color).LastOrDefault() ?? HaState.Blue;
    }

    private void Graph(HaCard card, SKRect r)
    {
        var all = (card.Entity is { } single ? [single] : HaCardEntity.List(card.Json)).Take(Lines.Length).ToArray();
        if (all.Length == 0) return;
        r = Title(card, r, 0.16f);
        var line = Math.Clamp(r.Height * 0.16f, 6, 20);
        var hours = (int)Math.Clamp(card.Json.Number("hours_to_show") ?? (card.Json.Number("days_to_show") is { } days ? days * 24 : 24), 1, 72);

        // The names with the values of now are the legend.
        var across = all.Length == 1 ? 1 : r.Width > 200 ? Math.Min(3, all.Length) : Math.Min(2, all.Length);
        var lines = (int)Math.Ceiling(all.Length / (float)across);
        for (var i = 0; i < all.Length; i++)
        {
            var w = r.Width / across;
            var cell = SKRect.Create(r.Left + i % across * w, r.Top + i / across * (line + 1), w - 3, line);
            var (value, unit) = HaState.Of(all[i]);
            var text = $"{value} {unit}".Trim();
            var needs = Math.Min(Measure(text, line) + 2, cell.Width * 0.6f);
            Text(text, colors.Value, new SKRect(cell.Right - needs, cell.Top, cell.Right, cell.Bottom), line, SKTextAlign.Right);
            Text(all[i].Name, all.Length == 1 ? colors.Label : Lines[i], new SKRect(cell.Left, cell.Top, cell.Right - needs - 2, cell.Bottom), line);
        }
        Plot(all.Select((e, i) => (e.Id, Lines[i])).ToArray(), new SKRect(r.Left, r.Top + lines * (line + 1) + 1, r.Right, r.Bottom), hours, (byte)(all.Length == 1 ? 90 : 0));
    }

    /// <summary>Lines of several entities on one scale, the time up to now from left to right.</summary>
    private void Plot((string Id, SKColor Color)[] entities, SKRect r, int hours, byte fill)
    {
        if (r.Height < 4) return;
        var now = DateTime.UtcNow;
        var start = now.AddHours(-hours);
        var lines = new List<(SKColor Color, List<(DateTime Utc, double Value)> Points)>();
        foreach (var (id, color) in entities)
        {
            HomeAssistantBridge.RequestHistory(id, hours);
            var samples = HomeAssistantBridge.GetHistory(id);
            var points = samples.Where(s => s.Utc >= start).Select(s => (s.Utc, s.Value)).ToList();
            // A value that has not changed since is still the value.
            var before = samples.LastOrDefault(s => s.Utc < start);
            if (before.Utc != default) points.Insert(0, (start, before.Value));
            if (points.Count > 0) points.Add((now, points[^1].Value));
            if (points.Count > 1) lines.Add((color, points));
        }
        if (lines.Count == 0) return;

        var (min, max) = (lines.Min(l => l.Points.Min(p => p.Value)), lines.Max(l => l.Points.Max(p => p.Value)));
        if (max - min < 1e-9) (min, max) = (min - 1, max + 1);
        var room = (max - min) * 0.08;
        (min, max) = (min - room, max + room);
        float X(DateTime t) => r.Left + (float)((t - start) / (now - start)) * r.Width;
        float Y(double v) => r.Bottom - (float)((v - min) / (max - min)) * r.Height;

        foreach (var (color, points) in lines)
        {
            using var path = new SKPath();
            path.MoveTo(X(points[0].Utc), Y(points[0].Value));
            foreach (var p in points.Skip(1)) path.LineTo(X(p.Utc), Y(p.Value));
            if (fill > 0)
            {
                using var area = new SKPath(path);
                area.LineTo(X(points[^1].Utc), r.Bottom);
                area.LineTo(X(points[0].Utc), r.Bottom);
                area.Close();
                using var shade = new SKPaint { Color = color.WithAlpha((byte)(fill * 0.6f)), IsAntialias = true };
                _c.DrawPath(area, shade);
            }
            // Behind a number the line is faint, or nobody could read it.
            using var stroke = new SKPaint { Color = fill is > 0 and < 90 ? color.WithAlpha(110) : color, IsAntialias = true, Style = SKPaintStyle.Stroke,
                StrokeWidth = Math.Clamp(r.Height / 50, 1, 2.5f), StrokeJoin = SKStrokeJoin.Round };
            _c.DrawPath(path, stroke);
        }
    }

    private void Weather(HaCard card, SKRect r)
    {
        var on = card.Entity;
        if (on == null || !HomeAssistantBridge.TryGet(on.Id, out var e))
        {
            Note(HomeAssistantBridge.Connected ? "?" : "–", r);
            return;
        }

        var type = card.Json.Text("forecast_type") ?? "daily";
        var days = card.Json.Flag("show_forecast", true) ? HomeAssistantBridge.Forecast(on.Id, type).Where(f => f.Utc.ToLocalTime() >= DateTime.Now.AddHours(type == "hourly" ? -1 : -24)).ToArray() : [];
        var count = (int)Math.Min(days.Length, Math.Min(card.Json.Number("forecast_slots") ?? 5, r.Width / 34));
        var current = card.Json.Flag("show_current", true);
        var top = count == 0 ? r : current ? new SKRect(r.Left, r.Top, r.Right, r.Top + r.Height * 0.45f) : new SKRect(r.Left, r.Top, r.Right, r.Top);

        if (current)
        {
            var side = Math.Min(top.Height, top.Width * 0.3f);
            HaIcons.Draw(_c, HaState.WeatherIcon(e.State), null, "weather", top.Left + side / 2, top.MidY, side * 0.95f, HaState.WeatherColor(e.State));
            var text = new SKRect(top.Left + side + 4, top.Top, top.Right, top.Bottom);
            var degrees = HomeAssistantBridge.Attr(on.Id, "temperature") is { } t ? HaState.Number(t, "", null).Item1 + "°" : "";
            var size = Math.Min(text.Height * 0.8f, text.Width * 0.35f);
            var w = Math.Min(Measure(degrees, size), text.Width * 0.55f);
            var word = HaState.Word(e.State);
            var small = Math.Clamp(text.Height * 0.45f, 7, 27);
            // Words that do not fit next to the degrees go below them.
            if (text.Height >= 20 && Measure(word, small) > text.Width - w - 5)
            {
                var split = text.Top + text.Height * 0.58f;
                Text(degrees, colors.Value, new SKRect(text.Left, text.Top, text.Right, split), Math.Min(size, split - text.Top), SKTextAlign.Center);
                Text(word, colors.Label, new SKRect(text.Left, split, text.Right, text.Bottom), Math.Min(small, text.Bottom - split), SKTextAlign.Center);
            }
            else
            {
                Text(degrees, colors.Value, new SKRect(text.Right - w - 1, text.Top, text.Right, text.Bottom), size, SKTextAlign.Right);
                Text(word, colors.Label, new SKRect(text.Left, text.Top, text.Right - w - 5, text.Bottom), small);
            }
        }

        if (count == 0) return;
        var area = new SKRect(r.Left, top.Bottom + 1, r.Right, r.Bottom);
        var cellWidth = area.Width / count;
        var line = Math.Clamp(area.Height * 0.24f, 6, 24);
        for (var i = 0; i < count; i++)
        {
            var f = days[i];
            var at = f.Utc.ToLocalTime();
            var cell = SKRect.Create(area.Left + i * cellWidth, area.Top, cellWidth, area.Height);
            Text(type == "hourly" ? at.ToString("HH") + "h" : at.ToString("ddd", HaState.Culture).TrimEnd('.'), colors.Label,
                new SKRect(cell.Left, cell.Top, cell.Right, cell.Top + line), line, SKTextAlign.Center);
            var side = Math.Min(cell.Width, cell.Height - 2 * line - 2) * 0.95f;
            HaIcons.Draw(_c, HaState.WeatherIcon(f.Condition), null, "weather", cell.MidX, cell.MidY, side, HaState.WeatherColor(f.Condition));
            var high = f.Temperature is { } h ? $"{Math.Round(h):0}°" : "";
            Text(f.Low is { } low ? $"{high}{Math.Round(low):0}°" is var both && Measure(both, line) < cell.Width - 3 ? $"{high} {Math.Round(low):0}°" : high : high, colors.Value,
                new SKRect(cell.Left, cell.Bottom - line, cell.Right, cell.Bottom), line, SKTextAlign.Center);
        }
    }

    private void Thermostat(HaCard card, SKRect r)
    {
        var on = card.Entity;
        if (on == null) return;
        HomeAssistantBridge.TryGet(on.Id, out var e);
        var line = Math.Clamp(r.Height * 0.16f, 7, 22);
        Text(on.Name, colors.Label, new SKRect(r.Left, r.Top, r.Right, r.Top + line), line, SKTextAlign.Center);
        var area = new SKRect(r.Left, r.Top + line + 1, r.Right, r.Bottom);
        var radius = Math.Min(area.Width, area.Height * 1.1f) / 2;
        var centre = new SKPoint(area.MidX, area.Top + radius);

        double Attribute(string key, double otherwise) => HomeAssistantBridge.TryAttrDouble(on.Id, key, out var v) ? v : otherwise;
        var (min, max) = (Attribute("min_temp", 7), Attribute("max_temp", 35));
        var (now, target) = (Attribute("current_temperature", double.NaN), Attribute("temperature", double.NaN));
        float Share(double v) => (float)Math.Clamp((v - min) / Math.Max(1, max - min), 0, 1);
        var color = HaState.ColorOf(on);
        var parts = new List<(float, float, SKColor)> { (0, 1, new SKColor(45, 50, 60)) };
        if (!double.IsNaN(target)) parts.Add((0, Share(target), color));
        if (!double.IsNaN(now)) parts.Add((Math.Max(0, Share(now) - 0.015f), Math.Min(1, Share(now) + 0.015f), SKColors.White));
        Ring(centre, radius, 135, 270, parts);

        string Degrees(double v) => HaState.Number(v.ToString(System.Globalization.CultureInfo.InvariantCulture), "", null).Item1 + "°";
        var inner = radius * 0.7f;
        Text(double.IsNaN(now) ? HaState.Word(e.State ?? "unknown") : Degrees(now), colors.Value,
            new SKRect(centre.X - inner, centre.Y - radius * 0.45f, centre.X + inner, centre.Y + radius * 0.15f), radius * 0.5f, SKTextAlign.Center);
        if (!double.IsNaN(target))
            Text(Degrees(target), color, new SKRect(centre.X - inner, centre.Y + radius * 0.2f, centre.X + inner, centre.Y + radius * 0.5f),
                Math.Max(7, radius * 0.28f), SKTextAlign.Center);
    }

    private void Media(HaCard card, SKRect r)
    {
        var on = card.Entity;
        if (on == null) return;
        HomeAssistantBridge.TryGet(on.Id, out var e);
        var title = HomeAssistantBridge.Attr(on.Id, "media_title");
        var plays = !string.IsNullOrWhiteSpace(title) && e.State is "playing" or "paused" or "on" or "buffering";
        var side = Math.Min(r.Height * 0.7f, r.Width * 0.22f);
        Icon(on, SKRect.Create(r.Left, r.MidY - side / 2, side, side));
        var text = new SKRect(r.Left + side + 4, r.Top, r.Right, r.Bottom);
        var first = plays ? title! : on.Name;
        var second = plays ? HomeAssistantBridge.Attr(on.Id, "media_artist") ?? HomeAssistantBridge.Attr(on.Id, "app_name") ?? on.Name : HaState.Word(e.State ?? "unknown");
        var h = text.Height;
        Text(first, plays ? colors.Value : colors.Label, new SKRect(text.Left, text.Top, text.Right, text.Top + h * 0.45f), Math.Clamp(h * 0.4f, 7, 32));
        Text(second, colors.Label, new SKRect(text.Left, text.Top + h * 0.47f, text.Right, text.Top + h * 0.82f), Math.Clamp(h * 0.3f, 6, 24));
        if (!plays || !HomeAssistantBridge.TryAttrDouble(on.Id, "media_duration", out var length) || length <= 0) return;
        HomeAssistantBridge.TryAttrDouble(on.Id, "media_position", out var position);
        // Home Assistant tells the position of a moment and lets everybody count on.
        if (e.State == "playing" && DateTimeOffset.TryParse(HomeAssistantBridge.Attr(on.Id, "media_position_updated_at"), out var since))
            position += (DateTimeOffset.UtcNow - since).TotalSeconds;
        var bar = SKRect.Create(text.Left, r.Bottom - Math.Max(2, h * 0.08f), text.Width, Math.Max(2, h * 0.08f));
        using var paint = new SKPaint { Color = new SKColor(45, 50, 60) };
        _c.DrawRect(bar, paint);
        paint.Color = HaState.Blue;
        _c.DrawRect(SKRect.Create(bar.Left, bar.Top, bar.Width * (float)Math.Clamp(position / length, 0, 1), bar.Height), paint);
    }

    private void Clock(HaCard card, SKRect r)
    {
        var now = DateTime.Now;
        if (card.Json.Text("time_zone") is { } zone && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out var there))
            now = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, there);
        r = Title(card, r, 0.22f);
        var format = card.Json.Text("time_format") is "12" ? "h:mm" : "HH:mm";
        if (card.Json.Flag("show_seconds")) format += ":ss";
        if (card.Json.Text("time_format") is "12") format += " tt";
        var line = r.Height >= 34 ? Math.Clamp(r.Height * 0.24f, 8, 27) : 0;
        Text(now.ToString(format, System.Globalization.CultureInfo.InvariantCulture), colors.Value, new SKRect(r.Left, r.Top, r.Right, r.Bottom - line),
            Math.Min((r.Height - line) * 0.95f, r.Width / format.Length * 2), SKTextAlign.Center);
        if (line == 0) return;
        var date = now.ToString("dddd, d. MMMM", HaState.Culture);
        if (Measure(date, line) > r.Width) date = now.ToString("ddd d. MMM", HaState.Culture);
        Text(date, colors.Label, new SKRect(r.Left, r.Bottom - line, r.Right, r.Bottom), line, SKTextAlign.Center);
    }

    [GeneratedRegex(@"<[^>]+>|\*\*|__|`|^\s*#+\s*|^\s*[-*]\s+|!?\[(?<t>[^\]]*)\]\([^)]*\)", RegexOptions.Multiline)]
    private static partial Regex Marks();

    private void Paragraph(HaCard card, SKRect r)
    {
        r = Title(card, r, 0.25f);
        var content = card.Json.Text("content") ?? "";
        if (content.Contains("{{") || content.Contains("{%"))
        {
            Note("markdown {{…}}", r);   // only Home Assistant can work out a template
            return;
        }
        var words = Marks().Replace(content, m => m.Groups["t"].Value).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
        for (var size = Math.Clamp(r.Height, 7, 30); size >= 6; size--)
        {
            var lines = words.SelectMany(l => Wrap(l, r.Width, size)).ToArray();
            if (lines.Length * (size + 1) > r.Height && size > 6) continue;
            for (var i = 0; i < lines.Length; i++)
                Text(lines[i], colors.Value, new SKRect(r.Left, r.Top + i * (size + 1), r.Right, r.Top + i * (size + 1) + size), size);
            return;
        }
    }

    private IEnumerable<string> Wrap(string text, float width, float size)
    {
        var line = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : line + " " + word;
            if (line.Length > 0 && Measure(longer, size) > width)
            {
                yield return line;
                line = word;
            }
            else line = longer;
        }
        if (line.Length > 0) yield return line;
    }
}
