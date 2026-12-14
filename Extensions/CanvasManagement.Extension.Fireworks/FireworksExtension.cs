using System.Numerics;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>What lies below the sky.</summary>
public enum FireworkGround
{
    /// <summary>Only the sky.</summary>
    None,
    City,
    Lake
}

/// <summary>When the year is written into the sky.</summary>
public enum FireworkYear
{
    Always,
    /// <summary>From 27 December to 6 January.</summary>
    AroundNewYear,
    Never
}

/// <summary>How long before its end the countdown is seen.</summary>
public enum FireworkCountdown
{
    Off,
    LastMinute,
    LastTenMinutes,
    LastHour,
    LastDay
}

/// <summary>
///     Fireworks as on a photo with a long exposure: every star draws its track, light adds up and shines into the
///     smoke. Shells of fifteen kinds, figures, the year and a text written with sparklers, and a countdown.
/// </summary>
[ExtensionInfo("Fireworks",
    "Photo-like fireworks: shells of many kinds with glowing trails and smoke, figures, the year or your own text in the sky, and a countdown to New Year",
    "Visual Effects",
    IconResourceName = "fireworks.svg")]
public sealed class FireworksExtension : FrameExtension, ICanvasAudioSource
{
    private readonly Random _random = new();
    private readonly FireworkSound _sound = new();
    private LightField? _sky;
    private Show? _show;
    private Shore? _shore;
    private (int W, int H, FireworkGround Ground) _madeFor;
    private int _horizon;
    private DateTime? _target, _started;
    private int _second = -1;
    private float _drift;

    internal FireworksExtension(ICanvas canvas) : base(canvas)
    {
    }

    /// <summary>The clock; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    internal Show? Running => _show;

    public override string Name => "Fireworks";

    protected override double FrameIntervalMs => 1000.0 / 40;

    #region Parameters

    [ExtensionParameter("Intensity", "From a shell now and then to a show without pauses (%)", DefaultValue = 50, MinValue = 10, MaxValue = 100)]
    public int Intensity { get; set => field = Math.Clamp(value, 10, 100); } = 50;

    [ExtensionParameter("Shell Size", "How far the shells open (%)", DefaultValue = 60, MinValue = 10, MaxValue = 100)]
    public int ShellSize { get; set => field = Math.Clamp(value, 10, 100); } = 60;

    [ExtensionParameter("Colors", "Colours of the stars", DefaultValue = FireworkColors.Mixed)]
    public FireworkColors Colors { get; set; } = FireworkColors.Mixed;

    [ExtensionParameter("Figures", "How often a heart, a smiley, a cat and others appear; some belong to a season (%, 0 = never)", DefaultValue = 50, MinValue = 0, MaxValue = 100)]
    public int Figures { get; set => field = Math.Clamp(value, 0, 100); } = 50;

    [ExtensionParameter("Show Year", "The year, written with sparklers now and then; in December already the next one", DefaultValue = FireworkYear.Always)]
    public FireworkYear ShowYear { get; set; } = FireworkYear.Always;

    [ExtensionParameter("Text", "Your own text in the sky, for example HAPPY BIRTHDAY; empty for none", DefaultValue = "")]
    public string Text { get; set => field = value is { Length: > 60 } ? value[..60] : value ?? ""; } = "";

    [ExtensionParameter("Countdown", "How long before its end the countdown is seen", DefaultValue = FireworkCountdown.LastHour)]
    public FireworkCountdown Countdown { get; set; } = FireworkCountdown.LastHour;

    [ExtensionParameter("Countdown To", "Empty for New Year, a time for every day (20:00), or a date (2027-06-30 20:00)", DefaultValue = "")]
    public string CountdownTo { get; set { field = value ?? ""; _target = null; } } = "";

    [ExtensionParameter("Ground", "Only the sky, a dark town, or a lake that reflects everything", DefaultValue = FireworkGround.None)]
    public FireworkGround Ground { get; set; } = FireworkGround.None;

    [ExtensionParameter("Smoke", "Smoke that drifts away, lit by the shells (%)", DefaultValue = 50, MinValue = 0, MaxValue = 100)]
    public int Smoke { get; set => field = Math.Clamp(value, 0, 100); } = 50;

    [ExtensionParameter("Background Color", "Colour of the sky; a transparent one shows what lies below", DefaultValue = "#000000")]
    public SKColor BackgroundColor { get; set; } = SKColors.Black;

    [ExtensionParameter("Sound", "Bangs, whistles and crackling on the wall's audio panel", DefaultValue = false)]
    public bool Sound { get; set { field = value; _sound.On = value; } }

    [ExtensionParameter("Volume", "Loudness of the fireworks (%)", DefaultValue = 50, MinValue = 0, MaxValue = 100)]
    public int Volume { get; set { field = Math.Clamp(value, 0, 100); _sound.Volume = field / 100f; } } = 50;

    [ExtensionMethod("Launch", "One more shell", Category = "Show", Order = 1)]
    public void Launch()
    {
        lock (Sync) _show?.Single();
    }

    [ExtensionMethod("Figure", "A figure in the sky", Category = "Show", Order = 2)]
    public void Figure()
    {
        lock (Sync) _show?.Figure();
    }

    [ExtensionMethod("Write", "Writes the text, or the year when there is none", Category = "Show", Order = 3)]
    public void Write()
    {
        lock (Sync) _show?.Write(Shapes.Clean(Text) is { Length: > 0 } text ? text : YearText(Now()));
    }

    [ExtensionMethod("Finale", "Everything at once", Category = "Show", Order = 4)]
    public void Finale()
    {
        lock (Sync) _show?.Finale(9);
    }

    [ExtensionMethod("Countdown Now", "Counts down from ten, then the big finale", Category = "Show", Order = 5)]
    public void CountdownNow()
    {
        lock (Sync) _started = Now().AddSeconds(10.9);
    }

    #endregion

    bool ICanvasAudioSource.IsAudible => IsRunning && Sound && Volume > 0;

    void ICanvasAudioSource.Mix(Span<float> stereo, int sampleRate) => _sound.Mix(stereo, sampleRate);

    private static string YearText(DateTime now) => Fireworks.Countdown.Year(now).ToString();

    protected override void OnStart()
    {
        _madeFor = default;
        _target = _started = null;
        _second = -1;
    }

    protected override void OnStop() => Clear();

    private void Clear()
    {
        _sky?.Dispose();
        _shore?.Dispose();
        _sky = null;
        _shore = null;
        _show = null;
    }

    private void Build(int w, int h)
    {
        if (_madeFor == (w, h, Ground)) return;
        _madeFor = (w, h, Ground);
        Clear();
        _horizon = Ground == FireworkGround.Lake ? (int)(h * 0.76f) : h;
        _sky = new LightField(w, h);
        _show = new Show(_sky, _horizon, _random, _sound);
        if (Ground == FireworkGround.City) _shore = new Shore(w, h, h * 0.2f, h >= 64);
        else if (Ground == FireworkGround.Lake) _shore = new Shore(w, _horizon, h * 0.06f, false);
    }

    /// <summary>Runs the countdown; true while its time is shown.</summary>
    private bool Count(Show show, DateTime now)
    {
        // The one started by hand goes first.
        _target ??= Fireworks.Countdown.Next(CountdownTo, now);
        var target = _started ?? (Countdown == FireworkCountdown.Off ? null : _target);
        var left = target - now;
        if (target is { } end && left <= TimeSpan.Zero)
        {
            var byHand = _started != null;
            _started = null;
            _target = null;
            _second = -1;
            show.Waiting = false;
            // A wall that was off at that moment does not celebrate later.
            if (left > TimeSpan.FromSeconds(-5))
            {
                var newYear = end is { Month: 1, Day: 1, Hour: 0, Minute: 0 };
                var text = Shapes.Clean(Text);
                if (newYear) show.Celebrate(end.Year.ToString(), text.Length > 0 ? text : "HAPPY NEW YEAR");
                else if (byHand && text.Length == 0) show.Celebrate(YearText(now), "");
                else show.Celebrate(text, "");
            }
            return false;
        }
        var window = _started != null ? TimeSpan.FromSeconds(11) : Countdown switch
        {
            FireworkCountdown.LastMinute => TimeSpan.FromMinutes(1),
            FireworkCountdown.LastTenMinutes => TimeSpan.FromMinutes(10),
            FireworkCountdown.LastHour => TimeSpan.FromHours(1),
            FireworkCountdown.LastDay => TimeSpan.FromDays(1),
            _ => TimeSpan.Zero
        };
        if (left is not { } rest || rest > window)
        {
            show.Waiting = false;
            _second = -1;
            return false;
        }
        var second = (int)Math.Ceiling(rest.TotalSeconds);
        // The sky gets empty for the last ten.
        var last = second <= 12;
        if (last && !show.Waiting) show.Quiet();
        show.Waiting = last;
        if (second > 10)
        {
            if (_started == null) show.Clock(Fireworks.Countdown.Text(rest));
            return true;
        }
        if (second != _second)
        {
            _second = second;
            show.Bang(second.ToString(), second > 3 ? new Vector3(1, 0.62f, 0.22f) : new Vector3(1, 0.12f, 0.07f));
            for (var side = 0; side < 2; side++)
                show.Mine(Canvas.Width * (side == 0 ? 0.06f : 0.94f), side == 0 ? 0.12f : -0.12f, _horizon * 0.42f, second > 3 ? new Vector3(1, 0.5f, 0.12f) : new Vector3(1, 0.1f, 0.06f));
        }
        return true;
    }

    protected override void Render(SKCanvas canvas, int width, int height, float dt)
    {
        Build(width, height);
        var now = Now();
        var sky = _sky!;
        var show = _show!;
        dt = Math.Min(dt, 0.05f);
        show.Intensity = Intensity / 100f;
        show.Size = ShellSize / 100f;
        show.Figures = Figures / 100f;
        show.Colors = Colors;
        show.Today = now;
        show.Message = Shapes.Clean(Text);
        show.Year = ShowYear == FireworkYear.Always || ShowYear == FireworkYear.AroundNewYear && now is { Month: 12, Day: >= 27 } or { Month: 1, Day: <= 6 } ? YearText(now) : "";
        _drift += dt;
        sky.Wind = (SmoothNoise.At(_drift * 0.04f, 9) - 0.35f) * 14 * height / 128f;
        sky.Smoke = Smoke / 100f;

        sky.Fade(dt);
        if (Count(show, now)) show.Year = show.Message = ""; // the time is what there is to read
        show.Update(dt);

        var background = Ground == FireworkGround.Lake ? BackgroundColor.WithAlpha(255) : BackgroundColor;
        sky.Develop(background);
        if (Ground == FireworkGround.Lake) sky.Mirror(_horizon);
        canvas.Clear(SKColors.Transparent);
        sky.Draw(canvas);
        _shore?.Draw(canvas, sky.GroundLight);
    }
}
