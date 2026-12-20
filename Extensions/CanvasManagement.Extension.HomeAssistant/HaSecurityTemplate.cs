using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>A shield that says at a glance whether all is well, what watches over the house, and what happened last.</summary>
internal sealed class HaSecurityTemplate(ICanvas host, bool demo) : HaTemplate(host)
{
    private readonly HaPlanner<SecurityPlan> _planner = new(SecurityPlan.Make);
    private SecurityModel _now = new(SafeLevel.Unknown, "", "", [], [], false);
    private SKRect _hero, _tiles, _events;
    private SKPoint _shield;
    private float _radius;
    private bool _small;
    private int _page;

    private SKColor Tone => _now.Level switch
    {
        SafeLevel.Safe => HaState.Green,
        SafeLevel.Silent => HaState.Amber,
        SafeLevel.Open => HaState.Orange,
        SafeLevel.Bell => HaState.Blue,
        SafeLevel.Alarm => HaState.Red,
        _ => HaState.Gray
    };

    private bool ShowsHero => !_hero.IsEmpty && (!_small || _page == 0);

    protected override int Read(double time, int page, IReadOnlySet<string> use, IReadOnlySet<string> leaveOut, int width, int height)
    {
        // What was true before the connection broke may be wrong by now.
        _now = demo ? SecurityDemo.At(time)
            : !HomeAssistantBridge.Connected ? new SecurityModel(SafeLevel.Unknown, T("Keine Verbindung", "No connection"), "Home Assistant", [], [], false)
            : _planner.Get(use, leaveOut).Read();
        Arrange(width, height);
        var pages = new[] { 0, 1, 2 }.Where(p => p == 0 || _small && (p == 1 ? _now.Tiles.Count : _now.Events.Count) > 0).ToArray();
        // An alarm does not wait for its turn.
        _page = _now.Level is SafeLevel.Alarm or SafeLevel.Bell ? 0 : pages[page % pages.Length];
        var mark = new HashCode();
        mark.Add((_now.Level, _now.Title, _now.Detail, _now.Motion, _page, DateTime.Now.Ticks / TimeSpan.TicksPerMinute));
        foreach (var tile in _now.Tiles) mark.Add(tile.Mark);
        foreach (var e in _now.Events) mark.Add((e.Name, e.Word, e.Utc.Ticks / TimeSpan.TicksPerMinute));
        return mark.ToHashCode();
    }

    private void Arrange(int w, int h)
    {
        var gap = Math.Max(1, MathF.Round(3 * U));
        _small = w < 190 && h < 190 || h < 60 || w < 100;
        var whole = new SKRect(0, 0, w, h);
        (_hero, _tiles, _events) = (whole, whole, whole);
        if (!_small && _now.Tiles.Count > 0)
        {
            var wide = w >= h * 1.2f;
            _hero = wide ? new SKRect(0, 0, MathF.Round(Math.Min(w * 0.36f, h * 1.1f)), h) : new SKRect(0, 0, w, MathF.Round(h * 0.34f));
            var rest = wide ? new SKRect(_hero.Right + gap, 0, w, h) : new SKRect(0, _hero.Bottom + gap, w, h);
            (_tiles, _events) = (rest, SKRect.Empty);
            if (_now.Events.Count > 0)
                if (rest.Width > rest.Height * 4)
                {
                    _tiles.Right = MathF.Round(rest.Left + rest.Width * 0.6f);
                    _events = new SKRect(_tiles.Right + gap, rest.Top, rest.Right, rest.Bottom);
                }
                else
                {
                    _tiles.Bottom = MathF.Round(rest.Top + rest.Height * (wide ? 0.58f : 0.52f));
                    _events = new SKRect(rest.Left, _tiles.Bottom + gap, rest.Right, rest.Bottom);
                }
        }
        if (Part is "shield" or "tiles" or "events")
        {
            _small = false;
            (_hero, _tiles, _events) = (Part == "shield" ? whole : SKRect.Empty, Part == "tiles" ? whole : SKRect.Empty, Part == "events" ? whole : SKRect.Empty);
        }
        // The shield above its words, or beside them where it is wide and low.
        var low = _hero.Width > _hero.Height * 1.5f;
        _radius = MathF.Floor(low ? Math.Min(_hero.Height * 0.42f, _hero.Width * 0.22f) : Math.Min(_hero.Height * 0.29f, _hero.Width * 0.4f));
        _shield = low ? new SKPoint(MathF.Round(_hero.Left + _radius * 1.2f), MathF.Round(_hero.MidY)) : new SKPoint(MathF.Round(_hero.MidX), MathF.Round(_hero.Top + _radius * 1.16f));
    }

    protected override void DrawBack(int width, int height)
    {
        if (!ShowsHero) return;
        var tone = Tone;
        using var shader = SKShader.CreateRadialGradient(_shield, Math.Max(_hero.Width, _hero.Height) * 0.75f,
            [GameFx.Shade(tone, 0.34f), GameFx.Shade(tone, 0.07f)], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader };
        C.DrawRect(_hero, paint);
        using var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, StrokeWidth = Math.Max(1, _radius * 0.07f), Color = tone.WithAlpha(90) };
        C.DrawCircle(_shield, _radius, ring);
    }

    protected override void DrawMoving(int width, int height, double time)
    {
        if (!ShowsHero) return;
        var saved = C.Save();
        C.ClipRect(_hero);
        var tone = Tone;
        var t = (float)(time % 100000);
        using var paint = new SKPaint { IsAntialias = true };
        if (_now.Level is SafeLevel.Alarm)
        {
            // Swells and fades once in two seconds; that is hard to miss, and nothing flickers.
            paint.Color = tone.WithAlpha((byte)(70 + 70 * MathF.Sin(t * MathF.PI)));
            C.DrawRect(_hero, paint);
        }
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = Math.Max(1, _radius * 0.05f);
        if (_now.Motion || _now.Level is SafeLevel.Alarm or SafeLevel.Bell)
            for (var i = 0; i < 3; i++)
            {
                var way = (t * 0.35f + i / 3f) % 1;
                paint.Color = (_now.Level is SafeLevel.Alarm or SafeLevel.Bell ? tone : HaState.Blue).WithAlpha((byte)(150 * (1 - way)));
                C.DrawCircle(_shield, _radius * (1 + way * 0.8f), paint);
            }
        // Somebody is on watch: a light that goes around, with a tail.
        paint.StrokeWidth = Math.Max(1, _radius * 0.1f);
        var bounds = new SKRect(_shield.X - _radius, _shield.Y - _radius, _shield.X + _radius, _shield.Y + _radius);
        if (_now.Level != SafeLevel.Unknown)
            for (var i = 0; i < 12; i++)
            {
                paint.Color = GameFx.Lerp(tone, SKColors.White, i == 0 ? 0.6f : 0).WithAlpha((byte)(255 * (1 - i / 12f)));
                C.DrawArc(bounds, t * 60 % 360 - i * 8, 8.5f, false, paint);
            }
        C.RestoreToCount(saved);
    }

    protected override void DrawFront(int width, int height)
    {
        if (ShowsHero) Hero();
        if (_now.Tiles.Count > 0 && !_tiles.IsEmpty && (!_small || _page == 1)) Tiles(_now.Tiles, _tiles);
        if (_now.Events.Count > 0 && (!_small || _page == 2) && !_events.IsEmpty) Events(_events);
    }

    private void Hero()
    {
        var icon = _now.Level switch
        {
            SafeLevel.Safe => "shield-check",
            SafeLevel.Silent => "shield-alert",
            SafeLevel.Open => "shield-off",
            SafeLevel.Bell => "bell-ring",
            SafeLevel.Alarm => "alert",
            _ => "shield-alert"
        };
        Icon(icon, _shield.X, _shield.Y, _radius * 1.4f, GameFx.Lerp(Tone, SKColors.White, 0.25f));
        var pad = Math.Max(2, MathF.Round(3 * U));
        var low = _hero.Width > _hero.Height * 1.5f;
        var r = low ? new SKRect(_shield.X + _radius * 1.2f + pad, _hero.Top + pad, _hero.Right - pad, _hero.Bottom - pad)
            : new SKRect(_hero.Left + pad, _shield.Y + _radius * 1.16f, _hero.Right - pad, _hero.Bottom - pad);
        var clock = DateTime.Now.ToString("HH:mm");
        string[] lines = _now.Detail.Length == 0 ? [_now.Title, clock] : r.Height >= 40 ? [_now.Title, _now.Detail, clock] : [_now.Title, _now.Detail];
        var row = r.Height / lines.Length;
        for (var i = 0; i < lines.Length; i++)
        {
            var size = Math.Clamp(row * (i == 0 ? 0.9f : 0.72f), 7, i == 0 ? 60 : 44);
            HaText.Draw(C, Host, lines[i], i == 0 ? Colors.Value : lines[i] == clock ? Colors.Label : GameFx.Lerp(Tone, SKColors.White, 0.55f), r.Left, r.Top + i * row, r.Width, row,
                Fitting([lines[i]], r.Width, size), SKTextAlign.Center, shrinkToWidth: false);
        }
    }

    private void Events(SKRect r)
    {
        Card(r);
        var pad = Math.Max(1, MathF.Round(3 * U));
        var row = Math.Clamp((r.Height - pad * 2) / 5, Math.Max(9, 14 * U), Math.Max(12, 24 * U));
        var count = Math.Min(_now.Events.Count, Math.Max(1, (int)((r.Height - pad * 2) / row)));
        row = Math.Min((r.Height - pad * 2) / count, row * 1.25f);
        var size = MathF.Round(Math.Clamp(row * 0.72f, 6, 30));
        var time = Measure("00:00", size) + pad * 2;
        var side = row * 0.85f;
        for (var i = 0; i < count; i++)
        {
            var e = _now.Events[i];
            var (y, x) = (r.Top + pad + i * row, r.Left + pad * 2);
            Text(e.Utc.ToLocalTime().ToString("HH:mm"), Colors.Label, x, y, time, row, size);
            x += time;
            Icon(e.Icon, x + side / 2, y + row / 2, side, e.Color);
            x += side + pad;
            var w = r.Right - pad * 2 - x;
            // Where it was counts more than what it was; the icon says that too.
            var word = Measure(e.Name, size) + Measure(e.Word, size) + size < w ? Measure(e.Word, size) + 1 : 0;
            if (word > 0) Text(e.Word, GameFx.Lerp(e.Color, SKColors.White, 0.3f), x + w - word, y, word, row, size, SKTextAlign.Right);
            HaText.Draw(C, Host, e.Name, Colors.Value, x, y, w - word, row, size, SKTextAlign.Left, shrinkToWidth: false);
        }
    }
}
