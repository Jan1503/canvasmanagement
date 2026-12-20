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

    protected ICanvas Host => host;
    protected SKCanvas C { get; private set; } = null!;
    protected HaCardColors Colors { get; private set; }
    protected SKColor Background { get; private set; }

    /// <summary>1 on a wall of 384 x 192.</summary>
    protected float U { get; private set; } = 1;

    /// <summary>The ready-made dashboard of that address, or null if there is none.</summary>
    public static HaTemplate? Of(string path, ICanvas host) => path.ToLowerInvariant() switch
    {
        "template:home" => new HaHomeTemplate(host, false),
        "template:home-demo" => new HaHomeTemplate(host, true),
        "template:energy" => new HaEnergyTemplate(host, false),
        "template:energy-demo" => new HaEnergyTemplate(host, true),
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
        if (time - _read >= 1 || time < _read || _mark == 0)
        {
            _read = time;
            var mark = HashCode.Combine(Read(time, page, use, leaveOut, width, height), page, colors, background, HomeAssistantBridge.Language);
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

    protected static string T(string german, string english) =>
        HomeAssistantBridge.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase) ? german : english;

    protected static string Number(double value, int places)
    {
        var rounded = Math.Round(value, places, MidpointRounding.AwayFromZero);
        return (rounded == 0 ? 0 : rounded).ToString("F" + places, HaState.Culture);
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
