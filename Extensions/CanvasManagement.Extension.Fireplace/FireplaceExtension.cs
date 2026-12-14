using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>What is shown.</summary>
public enum FireScene
{
    /// <summary>The room where there is space for it, else the fire alone.</summary>
    Automatic,
    Room,
    CloseUp
}

/// <summary>Christmas decoration.</summary>
public enum FireDecoration
{
    /// <summary>From the first of December to the sixth of January.</summary>
    InSeason,
    Always,
    Never
}

/// <summary>The light outside the window and in the room.</summary>
public enum FireDaylight
{
    /// <summary>Follows the time of day.</summary>
    Clock,
    Day,
    Evening,
    Night
}

/// <summary>
///     A wood fire: the flames are real moving air (<see cref="Fluid"/>), not a loop, and they light the logs, the
///     stones and the whole room. The crackling is made as it plays, and the loud pops belong to the sparks.
/// </summary>
[ExtensionInfo("Fireplace",
    "A crackling wood fire in a stone fireplace: real flames that light the room, a window with the time of day, a sleeping cat",
    "Nature",
    IconResourceName = "fireplace.svg")]
public sealed class FireplaceExtension : FrameExtension, ICanvasAudioSource
{
    private const float Near = 1.22f;
    private readonly Random _random = new();
    private readonly FireSound _sound = new();
    private Firebox? _box;
    private Room? _room;
    private object? _madeFor;
    private BurnCycle _cycle = new();

    internal FireplaceExtension(ICanvas canvas) : base(canvas)
    {
    }

    /// <summary>Today's time; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>How much faster than in life the wood burns down; for tests.</summary>
    internal float Haste { get; set; } = 1;

    public override string Name => "Fireplace";

    protected override double FrameIntervalMs => 33;

    #region Parameters

    [ExtensionParameter("Fire Size", "From a few small flames to a blaze (%)", DefaultValue = 70, MinValue = 10, MaxValue = 100)]
    public int FireSize { get; set { field = Math.Clamp(value, 10, 100); _sound.Size = field / 100f; } } = 70;

    [ExtensionParameter("Burn Time", "Minutes until the wood has burnt down and new logs are put on; 0 = it always burns high", DefaultValue = 30, MinValue = 0, MaxValue = 240, Unit = "min")]
    public int BurnTime { get; set => field = Math.Clamp(value, 0, 240); } = 30;

    [ExtensionParameter("Flame Speed", "From calm, slow flames to a lively fire (%)", DefaultValue = 50, MinValue = 20, MaxValue = 100)]
    public int FlameSpeed { get; set => field = Math.Clamp(value, 20, 100); } = 50;

    [ExtensionParameter("Scene", "The whole room, or only the fire", DefaultValue = FireScene.Automatic)]
    public FireScene Scene { get; set; } = FireScene.Automatic;

    [ExtensionParameter("Daylight", "The light outside and in the room", DefaultValue = FireDaylight.Clock)]
    public FireDaylight Daylight { get; set; } = FireDaylight.Clock;

    [ExtensionParameter("Decoration", "Christmas tree, garland and stockings", DefaultValue = FireDecoration.InSeason)]
    public FireDecoration Decoration { get; set; } = FireDecoration.InSeason;

    [ExtensionParameter("Cat", "A cat asleep in front of the fire", DefaultValue = true)]
    public bool Cat { get; set; } = true;

    [ExtensionParameter("Window", "A window with a view", DefaultValue = true)]
    public bool Window { get; set; } = true;

    [ExtensionParameter("Snow", "It snows outside", DefaultValue = true)]
    public bool Snow { get; set; } = true;

    [ExtensionParameter("Fire Sounds", "Crackling, popping and the breath of the flames on the wall's audio panel", DefaultValue = true)]
    public bool FireSounds { get; set { field = value; _sound.Fire = value; } } = true;

    [ExtensionParameter("Music", "Soft piano, made as it plays, on the wall's audio panel", DefaultValue = false)]
    public bool Music { get; set { field = value; _sound.Music = value; } }

    [ExtensionParameter("Volume", "Loudness of fire and music (%)", DefaultValue = 50, MinValue = 0, MaxValue = 100)]
    public int Volume { get; set { field = Math.Clamp(value, 0, 100); _sound.Volume = field / 100f; } } = 50;

    [ExtensionMethod("Poke the Fire", "Stir the embers: the fire flares up and sparks fly", Category = "Fire", Order = 1)]
    public void Poke()
    {
        lock (Sync) _box?.Poke();
    }

    [ExtensionMethod("Add Wood", "Puts new logs on the fire", Category = "Fire", Order = 2)]
    public void AddWood()
    {
        lock (Sync) _cycle.AddWood();
    }

    #endregion

    bool ICanvasAudioSource.IsAudible => IsRunning && Volume > 0 && (FireSounds || Music);

    void ICanvasAudioSource.Mix(Span<float> stereo, int sampleRate) => _sound.Mix(stereo, sampleRate);

    protected override void OnStart()
    {
        _madeFor = null;
        _cycle = new BurnCycle();
    }

    protected override void OnStop() => Clear();

    private void Clear()
    {
        _room?.Dispose();
        _box?.Dispose();
        _room = null;
        _box = null;
    }

    private static bool InSeason(DateTime d) => d.Month == 12 || d is { Month: 1, Day: <= 6 };

    private void Build(int w, int h, DateTime now)
    {
        // The room needs height to be more than a smudge, and some width.
        var room = Scene switch
        {
            FireScene.Room => true,
            FireScene.CloseUp => false,
            _ => h >= 96 && w >= h * 1.05f
        };
        var festive = Decoration == FireDecoration.Always || Decoration == FireDecoration.InSeason && InSeason(now);
        var madeFor = (w, h, room, room && festive, room && Cat, room && Window);
        if (madeFor.Equals(_madeFor)) return;
        _madeFor = madeFor;
        Clear();
        if (room)
        {
            _room = new Room(w, h, MathF.Min(h / Room.High, w / 200f), Window, Cat, festive);
            _box = new Firebox((int)MathF.Ceiling(_room.Opening.Width), (int)MathF.Ceiling(_room.Opening.Height), _random, _cycle.Pile);
        }
        else _box = new Firebox((int)(w * Near), (int)(h * Near), _random, _cycle.Pile);
        _box.Popped = _sound.Pop;
    }

    /// <summary>How light it is outside, and how much of it is dawn or dusk.</summary>
    private (float Day, float Warm) Sky(DateTime now)
    {
        switch (Daylight)
        {
            case FireDaylight.Day: return (1, 0);
            case FireDaylight.Evening: return (0.45f, 0.9f);
            case FireDaylight.Night: return (0, 0);
        }
        // The length of the day over the year, for central Europe.
        var h = (float)now.TimeOfDay.TotalHours;
        var season = MathF.Cos((now.DayOfYear + 10) / 365.25f * MathF.Tau);
        var half = 6.1f - 2.1f * season;
        var summer = TimeZoneInfo.Local.IsDaylightSavingTime(now) ? 1 : 0;
        var up = 12.3f + summer - half;
        var down = 12.3f + summer + half;
        var day = Relief.Smooth(up - 0.7f, up + 0.9f, h) * (1 - Relief.Smooth(down - 0.9f, down + 0.7f, h));
        var warm = MathF.Max(MathF.Max(0, 1 - MathF.Abs(h - up) / 1.1f), MathF.Max(0, 1 - MathF.Abs(h - down) / 1.1f));
        return (day, warm * 0.9f);
    }

    protected override void Render(SKCanvas canvas, int width, int height, float dt)
    {
        var now = Now();
        Build(width, height, now);
        dt = Math.Min(dt, 0.05f);
        var box = _box!;
        _cycle.Minutes = BurnTime;
        _cycle.Update(dt * Haste);
        box.Size = FireSize / 100f * _cycle.Flames;
        box.Alive = Math.Min(1, _cycle.Flames * 3.2f);
        box.Embers = _cycle.Embers;
        box.Arrange(_cycle.Pile);
        _sound.Size = box.Size;
        box.Speed = FlameSpeed / 100f;
        box.Update(dt);
        canvas.Clear(SKColors.Black);
        if (_room == null)
        {
            // So near that the flames run out of the picture.
            float x = width * (1 - Near) / 2, y = height * (1 - Near);
            box.Draw(canvas, x, y, 0.05f);
            box.DrawHaze(canvas, new SKRect(x, y, width - x, height), 0.22f);
            return;
        }

        var (day, warm) = Sky(now);
        var light = box.Light(0.21f + 0.34f * day);
        _room.Draw(canvas, light);
        var o = _room.Opening;
        canvas.Save();
        _room.ClipToOpening(canvas);
        box.Draw(canvas, o.Left, o.Top, 0.06f + 0.08f * day);
        _room.DrawReveal(canvas);
        canvas.Restore();
        _room.DrawLife(canvas, dt, light, now, day, warm, Snow);
        box.DrawHaze(canvas, new SKRect(o.Left - o.Width * 0.22f, o.Top - o.Height * 0.3f, o.Right + o.Width * 0.22f, o.Bottom + o.Height * 0.1f), 0.2f);
        // The slab and the boards shine a little.
        box.DrawHaze(canvas, new SKRect(o.Left - o.Width * 0.1f, o.Bottom - o.Height * 0.02f, o.Right + o.Width * 0.1f, o.Bottom + o.Height * 0.36f), 0.3f, true);
    }
}
