using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>
///     A dashboard nobody has to make. What stands still is kept in two pictures, one behind and one in front of
///     what moves, so a frame costs two copies and a handful of dots.
/// </summary>
internal abstract class HaTemplate(ICanvas host) : IDisposable
{
    protected static readonly SKColor Track = new(38, 46, 60);

    private SKBitmap? _back, _front;
    private SKCanvas? _backCanvas, _frontCanvas;
    private SKImage? _backImage, _frontImage;
    private double _read = double.NegativeInfinity;
    private int _mark;
    private string _view = "", _part = "";

    protected ICanvas Host => host;
    protected SKCanvas C { get; private set; } = null!;
    protected HaCardColors Colors { get; private set; }
    protected SKColor Background { get; private set; }

    /// <summary>Which of several things to show, such as a room; empty for all in turn.</summary>
    public string View { get; set; } = "";

    /// <summary>Only one part, such as the sky of home; empty for the whole.</summary>
    public string Part { get; set; } = "";

    /// <summary>1 on a wall of 384 x 192.</summary>
    protected float U { get; private set; } = 1;

    /// <summary>The ready-made dashboard of that address, or null if there is none.</summary>
    public static HaTemplate? Of(string path, ICanvas host) => path.ToLowerInvariant() switch
    {
        "template:home" => new HaHomeTemplate(host, false),
        "template:home-demo" => new HaHomeTemplate(host, true),
        "template:energy" => new HaEnergyTemplate(host, false),
        "template:energy-demo" => new HaEnergyTemplate(host, true),
        "template:security" => new HaSecurityTemplate(host, false),
        "template:security-demo" => new HaSecurityTemplate(host, true),
        "template:room" => new HaRoomTemplate(host, false),
        "template:room-demo" => new HaRoomTemplate(host, true),
        _ => null
    };

    /// <summary>Takes the values of now; the result changes when the picture that stands still has to be drawn again.</summary>
    protected abstract int Read(double time, int page, IReadOnlySet<string> use, IReadOnlySet<string> leaveOut, int width, int height);

    protected abstract void DrawBack(int width, int height);
    protected abstract void DrawMoving(int width, int height, double time);
    protected abstract void DrawFront(int width, int height);

    public void Draw(SKCanvas canvas, int width, int height, double time, int page, HaCardColors colors, SKColor background,
        IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        if (_back == null || _back.Width != width || _back.Height != height)
        {
            Free();
            _back = new SKBitmap(width, height);
            _front = new SKBitmap(width, height);
            (_backCanvas, _frontCanvas) = (new SKCanvas(_back), new SKCanvas(_front));
            _read = double.NegativeInfinity;
            _mark = 0;
        }
        U = Math.Min(width / 384f, height / 192f);
        (Colors, Background) = (colors, background);
        if (time - _read >= 1 || time < _read || _mark == 0 || View != _view || Part != _part)
        {
            (_view, _part) = (View, Part);
            _read = time;
            var mark = HashCode.Combine(Read(time, page, use, leaveOut, width, height), page, View, Part, colors, background, HomeAssistantBridge.Language);
            if (mark == 0) mark = 1;
            if (mark != _mark)
            {
                _mark = mark;
                _backImage?.Dispose();
                _frontImage?.Dispose();
                C = _backCanvas!;
                C.Clear(background);
                DrawBack(width, height);
                C = _frontCanvas!;
                C.Clear(SKColors.Transparent);
                DrawFront(width, height);
                _backImage = SKImage.FromBitmap(_back);
                _frontImage = SKImage.FromBitmap(_front!);
            }
        }
        C = canvas;
        canvas.Clear(SKColors.Transparent);
        canvas.DrawImage(_backImage, 0, 0);
        DrawMoving(width, height, time);
        canvas.DrawImage(_frontImage, 0, 0);
    }

    // ── Pieces ────────────────────────────────────────────────────────────────

    protected void Text(string text, SKColor color, float x, float y, float w, float h, float size, SKTextAlign align = SKTextAlign.Left) =>
        HaText.Draw(C, host, text, color, x, y, w, h, MathF.Min(size, h), align);

    protected float Measure(string text, float size) => HaText.Measure(host, text, size, true);

    /// <summary>The largest size, up to the wanted one, in which all texts fit the width.</summary>
    protected float Fitting(IEnumerable<string> texts, float width, float size, float least = 6)
    {
        var all = texts.ToArray();
        while (size > least && all.Any(t => Measure(t, size) > width)) size--;
        return size;
    }

    protected void Icon(string name, float cx, float cy, float size, SKColor color, string domain = "") =>
        HaIcons.Draw(C, name, null, domain, cx, cy, size, color);

    protected void Card(SKRect r, SKColor? color = null)
    {
        var fill = color ?? Colors.Card;
        if (fill.Alpha == 0) return;
        using var paint = new SKPaint { Color = fill, IsAntialias = true };
        var corner = Math.Clamp(Math.Min(r.Width, r.Height) / 10, 1, 8);
        C.DrawRoundRect(r, corner, corner, paint);
    }

    protected void Rect(float x, float y, float w, float h, SKColor color)
    {
        if (w <= 0 || h <= 0) return;
        using var paint = new SKPaint { Color = color, IsAntialias = false };
        C.DrawRect(x, y, w, h, paint);
    }

    protected internal static string T(string german, string english) =>
        HomeAssistantBridge.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? german : english;

    /// <summary>A number from 0 to 1 that always is the same for the same drop, star or cloud.</summary>
    protected static float Noise(int i, int of)
    {
        var x = unchecked((uint)(i * 374761393 + of * 668265263));
        x = unchecked((x ^ (x >> 13)) * 1274126177);
        return (x ^ (x >> 16)) / (float)uint.MaxValue;
    }

    protected static string Number(double value, int places)
    {
        var rounded = Math.Round(value, places, MidpointRounding.AwayFromZero);
        return (rounded == 0 ? 0 : rounded).ToString("F" + places, HaState.Culture);
    }

    /// <summary>Columns and rows in which the most tiles have room, close to the wanted shape.</summary>
    protected static (int Columns, int Rows) Tiling(SKRect area, int count, float leastWidth, float leastHeight, float wanted)
    {
        var (mostColumns, mostRows) = (Math.Max(1, (int)(area.Width / leastWidth)), Math.Max(1, (int)(area.Height / leastHeight)));
        var (best, ugly) = ((1, 1), float.MaxValue);
        for (var c = 1; c <= mostColumns; c++)
        {
            var r = Math.Min(mostRows, (int)Math.Ceiling(count / (float)c));
            var missing = Math.Max(0, count - c * r);
            var shape = area.Width / c / (area.Height / r);
            var bad = missing * 100 + Math.Max(0, c * r - count) * 0.6f + Math.Abs(MathF.Log(shape / wanted));
            if (bad < ugly) (best, ugly) = ((c, r), bad);
        }
        return best;
    }

    /// <summary>As many of the tiles as can be read there; they are in the order of their weight.</summary>
    protected void Tiles(IReadOnlyList<HaTile> tiles, SKRect area)
    {
        if (tiles.Count == 0) return;
        var gap = Math.Max(1, MathF.Round(3 * U));
        var (columns, rows) = Tiling(area, tiles.Count, Math.Max(62, 92 * U), Math.Max(20, 26 * U), 3.2f);
        // A few tiles do not have to fill a whole wall.
        var high = Math.Min(area.Height, rows * Math.Max(40, 66 * U));
        area = SKRect.Create(area.Left, area.MidY - high / 2, area.Width, high);
        var (w, h) = ((area.Width + gap) / columns, (area.Height + gap) / rows);
        var shown = Math.Min(tiles.Count, columns * rows);
        for (var i = 0; i < shown; i++)
        {
            var (column, row) = (i % columns, i / columns);
            // The last one takes the room that is left in its row.
            var right = i == shown - 1 ? area.Right : MathF.Round(area.Left + (column + 1) * w - gap);
            Tile(tiles[i], new SKRect(MathF.Round(area.Left + column * w), MathF.Round(area.Top + row * h), right, MathF.Round(area.Top + (row + 1) * h - gap)));
        }
    }

    private void Tile(HaTile tile, SKRect r)
    {
        Card(r);
        if (tile.Alert) Card(r, tile.Color.WithAlpha(70));
        var edge = Math.Max(1, MathF.Round(2 * U));
        Rect(r.Left, r.Top + 1, edge, r.Height - 2, tile.Color);
        var side = Math.Clamp(Math.Min(r.Height * 0.7f, r.Width * 0.24f), 7, 56);
        Icon(tile.Icon, r.Left + edge * 2 + side / 2 + 1, r.MidY, side, tile.Color);
        var x = r.Left + edge * 3 + side + 2;
        var w = r.Right - x - edge;
        var label = Math.Clamp(r.Height * 0.32f, 6, 26);
        var value = Math.Clamp(r.Height * 0.46f, 7, 40);
        var top = r.MidY - (label + value + 1) / 2;
        // "Doors, windows" are "Doors" if there is no room for more.
        var name = Measure(tile.Label, Math.Max(6, label * 0.7f)) <= w ? tile.Label : tile.Label.Split(' ', ',', '/')[0];
        HaText.Draw(C, host, name, Colors.Label, x, top, w, label, Fitting([name], w, label), SKTextAlign.Left, shrinkToWidth: false);
        // A shorter way to say it before letters get too small to read.
        var least = Math.Max(7, value * 0.7f);
        var text = tile.Ways.FirstOrDefault(t => Measure(t, least) <= w) ?? tile.Ways[^1];
        HaText.Draw(C, host, text, Colors.Value, x, top + label + 1, w, value, Fitting([text], w, value, least), SKTextAlign.Left, shrinkToWidth: false);
    }

    private void Free()
    {
        _backImage?.Dispose();
        _frontImage?.Dispose();
        _backCanvas?.Dispose();
        _frontCanvas?.Dispose();
        _back?.Dispose();
        _front?.Dispose();
        (_back, _front, _backCanvas, _frontCanvas, _backImage, _frontImage) = (null, null, null, null, null, null);
    }

    public void Dispose() => Free();
}

/// <summary>One thing with an icon, what it is and how it is.</summary>
/// <param name="Alert">Something to look after.</param>
/// <param name="Ways">How to say it, the longest first.</param>
internal sealed record HaTile(string Icon, SKColor Color, string Label, bool Alert, params string[] Ways)
{
    /// <summary>For comparing, as arrays are only equal to themselves.</summary>
    public int Mark => HashCode.Combine(Icon, Color, Label, Alert, Ways[0], Ways[^1]);

    /// <summary>All names, or how many there are.</summary>
    public static string[] Names(IReadOnlyCollection<string> names, string many) => names.Count == 1 ? [names.First()] : [string.Join(", ", names), $"{names.Count} {many}", names.Count.ToString()];
}

/// <summary>Makes a plan again when Home Assistant was rearranged, and now and then for entities that came since.</summary>
internal sealed class HaPlanner<T>(Func<IReadOnlySet<string>, IReadOnlySet<string>, T> make) where T : class
{
    private T? _plan;
    private object? _from;
    private DateTime _at;

    public T Get(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        var from = (HomeAssistantBridge.Places, HomeAssistantBridge.Rooms, HomeAssistantBridge.Energy, HomeAssistantBridge.Connected, use, leaveOut);
        if (_plan != null && from.Equals(_from) && DateTime.UtcNow - _at < TimeSpan.FromSeconds(30)) return _plan;
        (_from, _at) = (from, DateTime.UtcNow);
        return _plan = make(use, leaveOut);
    }
}
