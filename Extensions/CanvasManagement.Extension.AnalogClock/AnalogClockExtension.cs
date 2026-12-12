using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.AnalogClock;

/// <summary>
///     An analog clock in several styles. What stands still (dial, rim, numerals) is drawn once into a picture;
///     a frame only adds what moves. Everything is measured in the radius, so it works from 32 pixels up.
///     Edges are smoothed: hands at odd angles look torn without it, even at one LED per pixel.
/// </summary>
[ExtensionInfo("Analog Clock",
    "The time with hands, in 14 styles: station clock, diver, chronograph, neon, radar, planets and more",
    "Clocks",
    IconResourceName = "clock.svg")]
public sealed partial class AnalogClockExtension : FrameExtension
{
    // Where a colour still has this value, the style decides.
    private static readonly SKColor DefaultFace = SKColors.White;
    private static readonly SKColor DefaultDark = SKColors.Black;
    private static readonly SKColor DefaultSecond = SKColors.Red;

    private readonly SKPaint _fill = new() { Style = SKPaintStyle.Fill, IsAntialias = true };
    private readonly SKPaint _stroke = new() { Style = SKPaintStyle.Stroke, IsAntialias = true };
    private readonly Parts _parts = new();
    private object? _drawnFor;
    private ClockLook _look;
    private float _r;

    internal AnalogClockExtension(ICanvas canvas) : base(canvas)
    {
    }

    /// <summary>The time to show; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    [ExtensionParameter("Clock Style", "The design of the clock", DefaultValue = ClockStyle.Classic)]
    public ClockStyle ClockStyle { get; set; } = ClockStyle.Classic;

    [ExtensionParameter("Background Color",
        "Colour around the clock. Fully transparent, and with \"Transparent background\" on for the canvas, only the clock itself is seen",
        DefaultValue = "#000000")]
    public SKColor BackgroundColor { get; set; } = SKColors.Black;

    [ExtensionParameter("Face Color", "Colour of the dial (white: as the style has it)", DefaultValue = "#FFFFFF")]
    public SKColor FaceColor { get; set; } = DefaultFace;

    [ExtensionParameter("Hour Hand Color", "Colour of the hour hand (black: as the style has it)",
        DefaultValue = "#000000")]
    public SKColor HourHandColor { get; set; } = DefaultDark;

    [ExtensionParameter("Minute Hand Color", "Colour of the minute hand (black: as the style has it)",
        DefaultValue = "#000000")]
    public SKColor MinuteHandColor { get; set; } = DefaultDark;

    [ExtensionParameter("Second Hand Color", "Colour of the second hand (red: as the style has it)",
        DefaultValue = "#FF0000")]
    public SKColor SecondHandColor { get; set; } = DefaultSecond;

    [ExtensionParameter("Markings Color", "Colour of numerals and marks (black: as the style has it)",
        DefaultValue = "#000000")]
    public SKColor MarkingsColor { get; set; } = DefaultDark;

    [ExtensionParameter("Border Color", "Colour of the rim (black: as the style has it)", DefaultValue = "#000000")]
    public SKColor BorderColor { get; set; } = DefaultDark;

    [ExtensionParameter("Border Width", "Thickness of the rim (0 = none, 2 = as the style has it)",
        MinValue = 0, MaxValue = 10, DefaultValue = 2)]
    public int BorderWidth { get; set => field = Math.Clamp(value, 0, 10); } = 2;

    [ExtensionParameter("Show Seconds", "Show the seconds", DefaultValue = true)]
    public bool ShowSeconds { get; set; } = true;

    [ExtensionParameter("Smooth Seconds", "The second hand glides instead of ticking", DefaultValue = false)]
    public bool SmoothSeconds { get; set; }

    [ExtensionParameter("Show Numbers", "Show numerals (Rings: the time as digits)", DefaultValue = true)]
    public bool ShowNumbers { get; set; } = true;

    [ExtensionParameter("Show Tick Marks", "Show the marks of hours and minutes", DefaultValue = true)]
    public bool ShowTickMarks { get; set; } = true;

    [ExtensionParameter("Show Date", "A small window with the day of the month, on styles with a dial",
        DefaultValue = false)]
    public bool ShowDate { get; set; }

    [ExtensionParameter("Use BDF Font", "Crisp bitmap font for the numerals", DefaultValue = true)]
    public bool UseBdfFont { get; set; } = true;

    [ExtensionParameter("Font Size", "Height of the numerals (0 = auto)", DefaultValue = 0, MinValue = 0,
        MaxValue = 48, Unit = "px")]
    public int FontSize { get; set; }

    [ExtensionParameter("Current Time", "Current time displayed (read-only)", ReadOnly = true)]
    public string CurrentTime => Now().ToString("HH:mm:ss");

    public override string Name => "Analog Clock";

    protected override void OnStop()
    {
        _parts.Clear();
        _drawnFor = null;
    }

    protected override void Render(SKCanvas canvas, int width, int height, float dt)
    {
        var now = Now();
        var key = (width, height, ClockStyle, Look(), BorderWidth,
            (ShowSeconds, ShowNumbers, ShowTickMarks, ShowDate, UseBdfFont, FontSize, now.Date));
        if (!key.Equals(_drawnFor))
        {
            _parts.Clear();
            _r = Math.Max(4, Math.Min(width, height) / 2f - 0.5f);
            _look = Look();
            DrawStill(width, height, now);
            _drawnFor = key;
        }

        canvas.Clear(BackgroundColor);
        canvas.DrawImage(_parts.Still, 0, 0);
        canvas.Translate(width / 2f, height / 2f);
        DrawMoving(canvas, now);
    }

    private ClockLook Look()
    {
        var own = ClockLook.Of(ClockStyle);
        return new ClockLook(
            FaceColor == DefaultFace ? own.Face : FaceColor,
            BorderWidth == 0 ? SKColors.Empty : BorderColor == DefaultDark ? own.Rim : BorderColor,
            MarkingsColor == DefaultDark ? own.Marks : MarkingsColor,
            HourHandColor == DefaultDark ? own.Hour : HourHandColor,
            MinuteHandColor == DefaultDark ? own.Minute : MinuteHandColor,
            SecondHandColor == DefaultSecond ? own.Second : SecondHandColor);
    }

    /// <summary>Where the hands stand, in degrees clockwise from the top.</summary>
    private (float Hour, float Minute, float Second) Angles(DateTime now)
    {
        var part = now.Millisecond / 1000.0;
        var station = ClockStyle == ClockStyle.Railway;
        var second = now.Second + part;
        var minute = now.Minute + (station ? Tick(second) - 1 : second / 60);
        var hour = now.Hour % 12 + (now.Minute + second / 60) / 60;

        // A station clock's second hand needs 58.5 s for a turn, then waits for the minute.
        if (!SmoothSeconds) second = now.Second + Tick(part) - 1;
        else if (station) second = Math.Min(60, second / 58.5 * 60);

        var way = ClockStyle == ClockStyle.CounterClockwise ? -1 : 1;
        return ((float)(hour * 30 * way), (float)(minute * 6 * way), (float)(second * 6 * way));
    }

    /// <summary>A hand that jumps: from 0 to 1 within a moment, swinging a little past it.</summary>
    private static double Tick(double seconds) =>
        seconds > 0.4 ? 1 : 1 - Math.Exp(-seconds * 16) * Math.Cos(seconds * 38);

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        _fill.Dispose();
        _stroke.Dispose();
    }

    /// <summary>What is made once per size and setting.</summary>
    private sealed class Parts
    {
        private readonly List<IDisposable> _owned = [];
        public SKPaint? Beam;
        public SKBitmap? Digits;
        public string? DigitsFor;
        public Hand Hour, Minute, Second;
        public SKImage? Still;
        public SKPath? Wheel;

        public T Own<T>(T part) where T : IDisposable
        {
            _owned.Add(part);
            return part;
        }

        public void Clear()
        {
            foreach (var part in _owned) part.Dispose();
            _owned.Clear();
            Digits?.Dispose();
            Digits = null;
            DigitsFor = null;
            Hour = Minute = Second = default;
            Still = null;
            Wheel = null;
            Beam = null;
        }
    }

    /// <summary>A hand pointing up from the centre; the inlay is its luminous part.</summary>
    private readonly record struct Hand(SKPath? Shape, SKPath? Inlay = null, SKColor InlayColor = default);
}
