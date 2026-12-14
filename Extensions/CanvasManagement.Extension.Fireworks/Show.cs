using System.Numerics;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>Colours of the stars.</summary>
public enum FireworkColors
{
    /// <summary>Everything the pyrotechnician has.</summary>
    Mixed,
    Gold,
    RedAndGold,
    Ice,
    Pastel
}

/// <summary>Kinds of shells.</summary>
internal enum Shell
{
    Peony,
    Chrysanthemum,
    Dahlia,
    TwoColors,
    Changing,
    Willow,
    Kamuro,
    Palm,
    Ring,
    Saturn,
    Crossette,
    Strobe,
    Crackle,
    Comets,
    Bees
}

/// <summary>
///     The fireworks themselves: rockets, stars that fly, burn and fall, writing in the sky, and the choice of what
///     comes next. Distances are pixels; everything scales with the height of the sky.
/// </summary>
internal sealed class Show
{
    private static readonly Vector3 Red = new(1, 0.025f, 0.02f), Green = new(0.05f, 0.85f, 0.07f), Blue = new(0.05f, 0.17f, 1), Violet = new(0.42f, 0.05f, 1), Pink = new(1, 0.07f, 0.4f),
        Turquoise = new(0.03f, 0.75f, 0.6f), Lemon = new(0.9f, 0.75f, 0.05f), Orange = new(1, 0.22f, 0.015f), Silver = new(1, 0.9f, 0.8f), Gold = new(1, 0.52f, 0.14f), Ice = new(0.4f, 0.75f, 1);

    private struct Star
    {
        public float X, Y, Vx, Vy, Age, Life, Drag, Fall, Light, Track, Ember, Head, Size, Change, Twinkle, Sparks, Swirl;
        public int Seed;
        public Vector3 Color, Later;
        public Ending End;
    }

    private enum Ending : byte
    {
        Fade,
        Split,
        Crackle
    }

    private sealed class Rocket
    {
        public float X0, Y0, X1, Y1, Age, Time, Px, Py, Light, Bend;
        public Vector3 Color;
        public required Action<float, float> Burst;
    }

    private sealed class Writing
    {
        public required List<Place> Lights;
        public float Age, Draw, Hold, Size, Cx, Cy;
        public bool Bang;
        public SKRect Box;
    }

    private readonly LightField _sky;
    private readonly Random _random;
    private readonly FireworkSound _sound;
    private readonly Star[] _stars = new Star[14000];
    private readonly List<Rocket> _rockets = new();
    private readonly List<(float At, Action Do)> _later = new();
    private readonly List<Writing> _writings = new();
    private readonly float _ground, _unit;
    private int _count;
    private float _time, _next = 0.2f, _sinceFigure, _sinceWriting = 12, _sinceFinale;
    private string? _lastFigure, _steady;
    private List<Place> _steadyLights = new();
    private float _steadySize;
    private SKRect _steadyBox;
    private bool _nameNext;

    /// <param name="sky">Where the light goes.</param>
    /// <param name="ground">The row rockets start from.</param>
    /// <param name="random">For everything that happens by chance.</param>
    /// <param name="sound">Hears what happens.</param>
    public Show(LightField sky, int ground, Random random, FireworkSound sound)
    {
        _sky = sky;
        _ground = ground;
        _unit = ground / 128f;
        _random = random;
        _sound = sound;
    }

    /// <summary>0.1: a shell now and then; 1: no pause at all.</summary>
    public float Intensity { get; set; } = 0.5f;

    /// <summary>Size of the shells, 0.1..1.</summary>
    public float Size { get; set; } = 0.6f;

    /// <summary>How often figures appear, 0..1.</summary>
    public float Figures { get; set; } = 0.5f;

    public FireworkColors Colors { get; set; }

    /// <summary>What is written now and then, in turn; empty for nothing.</summary>
    public string Year { get; set; } = "";

    public string Message { get; set; } = "";

    public DateTime Today { get; set; }

    /// <summary>Nothing new goes up (the last seconds of a countdown).</summary>
    public bool Waiting { get; set; }

    internal int Stars => _count;

    private float Any(float a, float b) => a + (b - a) * (float)_random.NextDouble();
    private float Any() => (float)_random.NextDouble();
    private bool Chance(float p) => _random.NextDouble() < p;
    private float W => _sky.W;

    /// <summary>How many shells fit next to each other.</summary>
    private float Wide => Math.Clamp(W / _ground / 1.5f, 0.6f, 5);

    private float Radius(float share = 1) => MathF.Min(_ground * (0.17f + 0.36f * Size), W * 0.46f) * share;

    private float Pan(float x) => Math.Clamp(x / W * 2 - 1, -1, 1) * 0.8f;

    private void Later(float seconds, Action what) => _later.Add((_time + seconds, what));

    private Vector3 Pick() => Colors switch
    {
        FireworkColors.Gold => Of(Gold, Gold, Silver, Lemon),
        FireworkColors.RedAndGold => Of(Red, Red, Gold, Gold, Orange, Silver),
        FireworkColors.Ice => Of(Ice, Blue, Silver, Turquoise, Ice),
        FireworkColors.Pastel => Vector3.Lerp(Of(Pink, Violet, Turquoise, Lemon, Ice, Orange), Vector3.One, 0.38f),
        _ => Of(Red, Green, Blue, Violet, Pink, Turquoise, Lemon, Orange, Silver, Gold, Red, Gold)
    };

    private Vector3 Other(Vector3 than)
    {
        for (var i = 0; i < 6; i++)
            if (Pick() is var c && Vector3.Distance(c, than) > 0.35f) return c;
        return Silver;
    }

    private T Of<T>(params T[] a) => a[_random.Next(a.Length)];

    #region Shells

    private ref Star New()
    {
        // When everything is full the newest replaces any other one; nobody sees it in that crowd.
        var i = _count < _stars.Length ? _count++ : _random.Next(_stars.Length);
        _stars[i] = default;
        _stars[i].Seed = _random.Next(1 << 20);
        _stars[i].Change = 2;
        return ref _stars[i];
    }

    /// <summary>A direction in space, seen from the front.</summary>
    private Vector2 Ball()
    {
        var z = Any(-1, 1);
        var (sin, cos) = MathF.SinCos(Any(0, MathF.Tau));
        return new Vector2(cos, sin) * MathF.Sqrt(1 - z * z);
    }

    /// <summary>Fewer stars in small shells, so they stay single lines.</summary>
    private int Amount(float stars, float radius) => Math.Max(8, (int)(stars * Math.Clamp(radius / 46, 0.28f, 2.2f)));

    private void Flash(float x, float y, float radius, Vector3 color, float power = 1)
    {
        ref var s = ref New();
        s.X = x;
        s.Y = y;
        s.Life = 0.22f;
        s.Color = Vector3.Lerp(color, Vector3.One, 0.55f);
        s.Later = color;
        s.Light = 17 * power;
        s.Head = 1;
        s.Size = MathF.Max(0.8f, radius * 0.05f);
        _sky.Puff(x, y, radius * 0.5f, 0.3f * power);
    }

    /// <summary>A shell opens.</summary>
    public void Burst(Shell kind, float x, float y, float radius)
    {
        var color = Pick();
        var second = Other(color);
        Flash(x, y, radius, color);
        _sound.Burst(Math.Clamp(radius / (_ground * 0.45f), 0.2f, 1), Pan(x), kind is Shell.Crackle or Shell.Strobe);
        switch (kind)
        {
            case Shell.Peony:
                Sphere(x, y, radius, Amount(150, radius), color, second, 1.5f, 0.75f, 0);
                break;
            case Shell.Chrysanthemum:
                Sphere(x, y, radius * 1.05f, Amount(150, radius), color, color, 1.9f, 1.15f, 0.25f);
                break;
            case Shell.Dahlia:
                // Few, strong, long lines.
                Sphere(x, y, radius * 1.12f, Amount(64, radius), color, second, 1.7f, 2.1f, 0.5f);
                break;
            case Shell.TwoColors:
                Sphere(x, y, radius, Amount(130, radius), color, color, 1.7f, 1.0f, 0.1f);
                Sphere(x, y, radius * 0.45f, Amount(60, radius), second, second, 1.5f, 1.2f, 0);
                break;
            case Shell.Changing:
                Sphere(x, y, radius, Amount(140, radius), color, second, 2.1f, 0.9f, 0.1f, change: 0.45f);
                break;
            case Shell.Willow:
                Sphere(x, y, radius * 1.1f, Amount(90, radius), Gold, Gold, 3.4f, 0.1f, 1.5f, drag: 1.5f, fall: 1.15f, sparks: 2.5f);
                break;
            case Shell.Kamuro:
                Sphere(x, y, radius * 1.15f, Amount(170, radius), Silver, Gold, 2.9f, 0.1f, 1.25f, drag: 1.9f, fall: 0.9f, sparks: 5, twinkle: 0.6f);
                break;
            case Shell.Palm:
                var arms = _random.Next(9, 14);
                for (var i = 0; i < arms; i++)
                {
                    var a = (i + Any(-0.3f, 0.3f)) / arms * MathF.Tau;
                    var v = radius * 1.25f * Any(0.75f, 1.05f);
                    for (var k = 0; k < 5; k++)
                    {
                        ref var s = ref Launch(x, y, MathF.Cos(a + Any(-0.05f, 0.05f)) * v * (1 - k * 0.05f), MathF.Sin(a + Any(-0.05f, 0.05f)) * v * (1 - k * 0.05f) - radius * 0.15f, 1.5f, 2.3f, Gold);
                        s.Ember = 1.5f;
                        s.Head = 0.8f;
                        s.Sparks = 9;
                        s.Fall = 1.2f;
                    }
                }
                break;
            case Shell.Ring:
                Hoop(x, y, radius, Amount(44, radius), color, Any(0.2f, 1), Any(-0.6f, 0.6f));
                if (Chance(0.5f)) Hoop(x, y, radius * 0.9f, Amount(44, radius), second, Any(0.2f, 1), Any(1, 2));
                break;
            case Shell.Saturn:
                Sphere(x, y, radius * 0.55f, Amount(90, radius), color, color, 1.7f, 0.8f, 0);
                Hoop(x, y, radius * 1.1f, Amount(56, radius), second, Any(0.18f, 0.35f), Any(-0.5f, 0.5f));
                break;
            case Shell.Crossette:
                for (var i = 0; i < 18; i++)
                {
                    var d = Ball();
                    ref var s = ref Launch(x, y, d.X * radius, d.Y * radius, 1.9f, 0.85f, Chance(0.5f) ? color : Silver);
                    s.Track = 1.5f;
                    s.Head = 2;
                    s.End = Ending.Split;
                }
                break;
            case Shell.Strobe:
                Sphere(x, y, radius, Amount(90, radius), color, color, 1.1f, 0.7f, 0);
                for (var i = Amount(110, radius); i > 0; i--)
                {
                    var d = Ball() * Any(0.3f, 1);
                    ref var s = ref Launch(x, y, d.X * radius, d.Y * radius, 2.2f, Any(1.8f, 3.4f), Silver);
                    s.Twinkle = 1;
                    s.Head = 3.2f;
                    s.Fall = 0.45f;
                }
                break;
            case Shell.Crackle:
                Sphere(x, y, radius, Amount(90, radius), Gold, Gold, 1.5f, 0.15f, 1.2f, end: Ending.Crackle);
                Later(1.1f, () => _sound.Crackle(1, Pan(x)));
                break;
            case Shell.Comets:
                // Single lights with a smoking tail, thrown to one side rather than evenly.
                var lean = Any(-0.5f, 0.5f) * radius;
                for (var i = Amount(46, radius); i > 0; i--)
                {
                    var d = Ball() * Any(0.5f, 1.35f) * radius;
                    var main = Chance(0.6f);
                    ref var s = ref Launch(x, y, d.X + lean, d.Y, 1.35f, Any(1.6f, 2.6f), main ? color : Of(Silver, Ice));
                    s.Track = 0;
                    s.Ember = 0;
                    s.Head = main ? 4.5f : 3;
                    s.Size = main ? 1.1f * MathF.Max(1, _unit) : 0.5f;
                    s.Swirl = 0.5f;
                    s.Fall = 0.5f;
                    s.Sparks = 5;
                    s.Track = 0.32f;
                    s.Later = Vector3.Lerp(s.Color, new Vector3(0.7f, 0.5f, 1), 0.6f);
                    s.Change = 3; // the tail has this colour from the start
                }
                break;
            case Shell.Bees:
                for (var i = Amount(40, radius); i > 0; i--)
                {
                    var d = Ball() * Any(0.4f, 1) * radius * 0.8f;
                    ref var s = ref Launch(x, y, d.X, d.Y, 1.6f, Any(1.4f, 2.4f), Chance(0.5f) ? color : Gold);
                    s.Swirl = 4;
                    s.Track = 1.1f;
                    s.Ember = 0.4f;
                    s.Head = 1.5f;
                    s.Fall = 0.2f;
                }
                break;
        }
    }

    private void Sphere(float x, float y, float radius, int n, Vector3 color, Vector3 later, float life, float track, float ember, float drag = 2.3f, float fall = 0.7f, float sparks = 0, float twinkle = 0, float change = 2, Ending end = Ending.Fade)
    {
        for (var i = 0; i < n; i++)
        {
            var d = Ball() * Any(0.93f, 1.05f) * radius;
            ref var s = ref Launch(x, y, d.X, d.Y, drag, life * Any(0.82f, 1.12f), color);
            s.Later = later;
            s.Change = change;
            s.Track = track;
            s.Ember = ember;
            s.Head = ember > 0.9f ? 0.7f : 1.6f;
            s.Fall = fall;
            s.Sparks = sparks;
            s.Twinkle = twinkle;
            s.End = end;
        }
    }

    private void Hoop(float x, float y, float radius, int n, Vector3 color, float flat, float turn)
    {
        var (sin, cos) = MathF.SinCos(turn);
        for (var i = 0; i < n; i++)
        {
            var (b, a) = MathF.SinCos((i + 0.5f) / n * MathF.Tau);
            b *= flat;
            ref var s = ref Launch(x, y, (a * cos - b * sin) * radius, (a * sin + b * cos) * radius, 2.3f, Any(1.5f, 1.8f), color);
            s.Track = 0.35f;
            s.Head = 2.6f;
        }
    }

    /// <summary>A star that will come <paramref name="dx"/>, <paramref name="dy"/> far when air stops it and nothing pulls.</summary>
    private ref Star Launch(float x, float y, float dx, float dy, float drag, float life, Vector3 color)
    {
        ref var s = ref New();
        s.X = x;
        s.Y = y;
        s.Vx = dx * drag;
        s.Vy = dy * drag;
        s.Drag = drag;
        s.Life = life;
        s.Color = s.Later = color;
        s.Light = 1;
        s.Head = 1.6f;
        s.Fall = 0.7f;
        return ref s;
    }

    /// <summary>A shell that bursts into a figure. All stars are slowed alike, so it keeps its form while it grows.</summary>
    public void Picture(Shapes.Figure figure, float x, float y, float radius)
    {
        Flash(x, y, radius, Silver, 0.8f);
        _sound.Burst(0.6f, Pan(x), false);
        var (sin, cos) = MathF.SinCos(Any(-0.16f, 0.16f));
        foreach (var p in Shapes.Lights(figure, 10f / radius * Math.Clamp(radius / 13, 2.2f, 4.6f)))
        {
            var dx = p.X / 10 * radius;
            var dy = p.Y / 10 * radius;
            ref var s = ref Launch(x, y, dx * cos - dy * sin, dx * sin + dy * cos, 3.4f, Any(3.1f, 3.5f), p.Color);
            s.Head = 3.4f;
            s.Track = 0.1f;
            s.Fall = 0.22f;
            s.Size = radius > 55 ? 0.9f : 0;
        }
    }

    /// <summary>A rocket goes up and bursts at its highest point.</summary>
    public void Rise(float from, float x, float y, Action<float, float> burst, float light = 1, Vector3? color = null)
    {
        _sound.Launch(Pan(from), Chance(0.22f));
        _rockets.Add(new Rocket
        {
            X0 = from, Y0 = _ground, X1 = x, Y1 = y, Px = from, Py = _ground,
            Time = Any(1.15f, 1.35f) * MathF.Sqrt(MathF.Max(0.2f, (_ground - y) / _ground)),
            Light = light, Color = color ?? Gold, Bend = Any(-1, 1), Burst = burst
        });
        // The mortar lights up the smoke around it.
        ref var s = ref New();
        s.X = from;
        s.Y = _ground - 1;
        s.Life = 0.2f;
        s.Light = 7;
        s.Head = 1;
        s.Size = 1.2f * _unit;
        s.Color = s.Later = Gold;
        _sky.Puff(from, _ground - 3 * _unit, 5 * _unit, 0.35f);
    }

    /// <summary>Stars thrown up from the ground in a narrow cone.</summary>
    public void Mine(float x, float lean, float height, Vector3 color)
    {
        _sound.Launch(Pan(x), false);
        for (var i = Amount(40, _ground * 0.4f); i > 0; i--)
        {
            var a = lean + Any(-0.16f, 0.16f);
            var far = height * Any(0.35f, 1.15f);
            ref var s = ref Launch(x, _ground, MathF.Sin(a) * far, -MathF.Cos(a) * far, 1.5f, Any(0.9f, 1.5f), Chance(0.75f) ? color : Silver);
            s.Track = 0.7f;
            s.Ember = 0.35f;
            s.Fall = 1;
        }
        _sky.Puff(x, _ground - 6 * _unit, 9 * _unit, 0.3f);
    }

    #endregion

    #region Writing

    /// <summary>Writes with sparklers into the sky.</summary>
    public void Write(string text, float hold = 4.5f)
    {
        text = Shapes.Clean(text);
        if (text.Length == 0 || Waiting || _writings.Any(w => !w.Bang)) return; // one after the other
        var lights = Shapes.Write(text, W / 2, _ground * 0.4f, W * 0.9f, _ground * 0.5f, new Vector3(1, 0.62f, 0.24f), out var size);
        _writings.Add(new Writing { Lights = lights, Draw = 1.9f, Hold = hold, Size = size, Box = Around(lights) });
        _sound.Crackle(0.35f, 0, 1.9f + hold * 0.5f);
    }

    private static float Thin(float size) => 1 + 1.3f * Math.Clamp((70 - size) / 30, 0, 1);

    private static SKRect Around(List<Place> lights) => new(lights.Min(p => p.X), lights.Min(p => p.Y), lights.Max(p => p.X), lights.Max(p => p.Y));

    /// <summary>One number of a countdown: it bursts open and falls apart within its second.</summary>
    public void Bang(string number, Vector3 color)
    {
        float cx = W / 2, cy = _ground * 0.46f;
        var lights = Shapes.Write(number, cx, cy, W * 0.8f, _ground * 0.7f, color, out var size);
        _writings.Add(new Writing { Lights = lights, Hold = 0.74f, Size = size, Bang = true, Cx = cx, Cy = cy });
        Flash(cx, cy, size * 0.6f, color, 0.8f);
        _sound.Burst(0.45f, 0, false);
    }

    /// <summary>The time left, shown as long as this is called every frame.</summary>
    public void Clock(string text)
    {
        if (text != _steady)
        {
            _steady = text;
            _steadyLights = Shapes.Write(text, W / 2, _ground * 0.42f, W * 0.72f, _ground * 0.3f, new Vector3(1, 0.7f, 0.36f), out _steadySize);
            _steadyBox = Around(_steadyLights);
        }
        _sky.Veil(_steadyBox, 0.8f);
        foreach (var p in _steadyLights) _sky.Sign(p.X, p.Y, p.Color * (Thin(_steadySize) * Any(1.3f, 2.2f)), _steadySize > 60 ? 0.8f : 0);
    }

    /// <summary>True while something is to be read.</summary>
    public bool IsWriting => _writings.Count > 0;

    private void UpdateWriting(float dt)
    {
        for (var k = _writings.Count - 1; k >= 0; k--)
        {
            var w = _writings[k];
            var before = w.Age;
            w.Age += dt;
            var big = w.Size > 60 ? 0.85f : 0.45f;
            if (w.Bang)
            {
                var open = 1 - MathF.Exp(-w.Age * 15);
                if (w.Age < w.Hold)
                    foreach (var p in w.Lights)
                        _sky.Sign(w.Cx + (p.X - w.Cx) * open, w.Cy + (p.Y - w.Cy) * open, p.Color * Any(1.6f, 3.4f), big);
                else
                {
                    // Without a track: the next number comes at once.
                    foreach (var p in w.Lights)
                    {
                        Spark(p.X, p.Y, (p.X - w.Cx) * 2.4f, (p.Y - w.Cy) * 2.4f, p.Color, Any(0.12f, 0.4f), 1.4f);
                        if (_count < _stars.Length) _stars[_count - 1].Ember = 0;
                    }
                    _writings.RemoveAt(k);
                }
                continue;
            }
            // Thin strokes need more light to be as bright.
            var light = Thin(w.Size);
            _sky.Veil(w.Box, 0.85f * MathF.Min(1, w.Age * 2) * MathF.Min(1, (w.Draw + w.Hold - w.Age) * 2));
            // Small writing has to stay clean to be read.
            var sparks = Math.Clamp((w.Size - 9) / 30, 0.05f, 1);
            foreach (var p in w.Lights)
            {
                var at = (p.Along * 0.62f + p.X / W * 0.38f) * w.Draw;
                if (w.Age < at) continue;
                if (before < at)
                {
                    _sky.Dot(p.X, p.Y, Vector3.One * 5, 1.3f * MathF.Max(0.6f, _unit));
                    for (var i = 0; i < 5; i++)
                        if (Chance(sparks)) Spark(p.X, p.Y, Any(-40, 40) * _unit, Any(-45, 30) * _unit, Gold, Any(0.2f, 0.7f), 1.3f);
                }
                _sky.Sign(p.X, p.Y, p.Color * (light * Any(1.2f, 3.2f)), big);
                if (Chance(1.5f * dt * sparks)) Spark(p.X, p.Y, Any(-9, 9) * _unit, Any(-6, 10) * _unit, Gold, Any(0.4f, 1.1f), 0.8f);
            }
            if (w.Age < w.Draw + w.Hold) continue;
            // It burns down: every light falls.
            foreach (var p in w.Lights) Spark(p.X, p.Y, Any(-7, 7) * _unit, Any(-10, 8) * _unit, p.Color, Any(0.6f, 1.7f), 1.5f);
            _writings.RemoveAt(k);
        }
    }

    private void Spark(float x, float y, float vx, float vy, Vector3 color, float life, float light)
    {
        ref var s = ref New();
        s.X = x;
        s.Y = y;
        s.Vx = vx;
        s.Vy = vy;
        s.Drag = 1.8f;
        s.Life = life;
        s.Color = s.Later = color;
        s.Light = light;
        s.Ember = 0.4f;
        s.Head = 0.9f;
        s.Fall = 1;
    }

    #endregion

    #region What comes next

    private Shell AnyShell() => _random.Next(100) switch
    {
        < 14 => Shell.Peony,
        < 26 => Shell.Chrysanthemum,
        < 38 => Shell.Dahlia,
        < 47 => Shell.TwoColors,
        < 54 => Shell.Changing,
        < 61 => Shell.Willow,
        < 69 => Shell.Kamuro,
        < 76 => Shell.Palm,
        < 80 => Shell.Ring,
        < 84 => Shell.Saturn,
        < 88 => Shell.Crossette,
        < 92 => Shell.Strobe,
        < 95 => Shell.Crackle,
        < 98 => Shell.Comets,
        _ => Shell.Bees
    };

    /// <summary>One shell, anywhere or at a place (shares of the sky).</summary>
    public void Single(float? atX = null, float? atY = null, Shell? kind = null, float share = 1)
    {
        var r = Radius(share * Any(0.75f, 1.12f));
        var x = (atX ?? Any(0.1f, 0.9f)) * W;
        var y = (atY ?? Any(0.24f, 0.5f)) * _ground;
        var k = kind ?? AnyShell();
        Rise(Math.Clamp(x + Any(-0.16f, 0.16f) * _ground, 2, W - 2), x, y, (bx, by) => Burst(k, bx, by, r));
    }

    private void Scene()
    {
        var pause = 2.6f - 2.3f * Intensity;
        var n = Wide;
        _sinceFigure++;
        _sinceWriting++;
        _sinceFinale++;
        if ((Year.Length > 0 || Message.Length > 0) && _sinceWriting > 16 && Chance(0.35f))
        {
            _sinceWriting = 0;
            _nameNext = Message.Length > 0 && (!_nameNext || Year.Length == 0);
            Write(_nameNext ? Message : Year);
            // Beside and below it, so that it can be read.
            for (var i = 0; i < 2; i++)
            {
                var t = 1.5f + i * 1.6f;
                Later(t, () => Single(Any(0.02f, 0.12f), Any(0.5f, 0.7f), null, 0.5f));
                Later(t + 0.5f, () => Single(Any(0.88f, 0.98f), Any(0.5f, 0.7f), null, 0.5f));
            }
            _next = _time + 6.8f;
            return;
        }
        if (Figures > 0 && !IsWriting && _sinceFigure > 3 && Chance(Figures * 0.4f))
        {
            _sinceFigure = 0;
            Figure();
            _next = _time + 2.2f + pause;
            return;
        }
        if (_sinceFinale > 30 && Intensity > 0.3f)
        {
            _sinceFinale = 0;
            Finale(6 + 5 * Intensity);
            return;
        }
        switch (_random.Next(10))
        {
            case < 4:
                for (var i = (int)MathF.Round(n * Any(0.6f, 1.3f)); i >= 0; i--) Later(i * Any(0.15f, 0.5f), () => Single());
                break;
            case 4:
            case 5:
            {
                // The same from both sides, then the middle.
                var k = AnyShell();
                var off = Any(0.16f, 0.32f);
                var y = Any(0.3f, 0.48f);
                Single(0.5f - off, y, k, 0.9f);
                Single(0.5f + off, y, k, 0.9f);
                Later(0.7f, () => Single(0.5f, 0.28f, null, 1.1f));
                break;
            }
            case 6:
            {
                // A fan of mines, then something large above it.
                var c = Pick();
                var m = Math.Max(3, (int)(3 * n));
                for (var i = 0; i < m; i++)
                {
                    var t = (i + 0.5f) / m;
                    Later(MathF.Abs(t - 0.5f) * 0.9f, () => Mine(t * W, (t - 0.5f) * 0.7f, _ground * 0.62f, c));
                }
                Later(0.8f, () => Single(Any(0.35f, 0.65f), 0.27f, null, 1.15f));
                break;
            }
            case 7:
            {
                // One after the other across the sky.
                var k = AnyShell();
                var m = Math.Max(3, (int)(2.6f * n));
                var back = Chance(0.5f);
                for (var i = 0; i < m; i++)
                {
                    var t = (i + 0.5f) / m;
                    Later(i * 0.17f, () => Single(back ? 1 - t : t, 0.36f, k, 0.7f));
                }
                break;
            }
            case 8:
            {
                // A golden curtain.
                var m = Math.Max(1, (int)MathF.Round(1.5f * n));
                for (var i = 0; i < m; i++)
                {
                    var t = (i + 0.5f) / m;
                    Single(t, 0.25f, m > 1 && Chance(0.5f) ? Shell.Kamuro : Shell.Willow, 1.1f);
                }
                _next = _time + 2.6f + pause;
                return;
            }
            default:
            {
                // A bouquet from one place.
                var x = Any(0.25f, 0.75f) * W;
                for (var i = -2; i <= 2; i++)
                {
                    var a = i * 0.34f;
                    var r = Radius(0.62f);
                    var k = AnyShell();
                    var up = _ground * (0.74f - 0.05f * MathF.Abs(i));
                    Later(MathF.Abs(i) * 0.1f, () => Rise(x, x + MathF.Sin(a) * up, _ground - MathF.Cos(a) * up, (bx, by) => Burst(k, bx, by, r), 1.8f));
                }
                break;
            }
        }
        _next = _time + Any(0.7f, 1.3f) * (0.7f + pause);
    }

    /// <summary>A figure at the sky, chosen by season unless named.</summary>
    public void Figure(string? name = null)
    {
        var fit = Shapes.Figures.Where(f => name == null ? f.Fits(Today) && f.Name != _lastFigure : f.Name == name).ToArray();
        if (fit.Length == 0) return;
        var figure = Of(fit);
        _lastFigure = figure.Name;
        var r = MathF.Min(_ground * 0.36f, W * 0.4f);
        var room = MathF.Max(0.02f, 0.5f - r * 1.2f / W);
        var x = W * (0.5f + Any(-room, room) * 0.8f);
        Rise(x + Any(-8, 8) * _unit, x, _ground * 0.42f, (bx, by) => Picture(figure, bx, by, r));
        // A wide sky goes on beside it.
        for (var i = 0; i < Wide * 1.6f; i++)
        {
            var at = Any(0.04f, 0.96f);
            if (MathF.Abs(at * W - x) > r + Radius()) Later(0.4f + i * 0.5f, () => Single(at));
        }
    }

    /// <summary>Everything at once, in the end golden.</summary>
    public void Finale(float seconds)
    {
        var rate = 3.1f * MathF.Pow(Wide, 0.8f);
        for (var t = 0f; t < seconds; t += Any(0.6f, 1.4f) / rate)
        {
            var late = t / seconds;
            Later(t, () => Single(null, Any(0.18f, 0.62f), null, Any(0.6f, 0.9f) + 0.25f * late));
            if (Chance(0.2f)) Later(t, () => Mine(Any(0.05f, 0.95f) * W, Any(-0.35f, 0.35f), _ground * Any(0.4f, 0.65f), Pick()));
        }
        var m = Math.Max(1, (int)MathF.Round(2 * Wide));
        for (var i = 0; i < m; i++)
        {
            var at = (i + 0.5f) / m;
            Later(seconds + 0.2f, () => Single(at, 0.22f, Shell.Kamuro, 1.2f));
        }
        _next = MathF.Max(_next, _time + seconds + 4.2f);
    }

    /// <summary>The moment a countdown ends: everything goes up, and what there is to say is written into it.</summary>
    public void Celebrate(string first, string second)
    {
        Quiet();
        Finale(16);
        var at = 0.1f;
        foreach (var text in new[] { first, second })
        {
            if (text.Length == 0) continue;
            Later(at, () => Write(text, 4.5f));
            at += 7;
        }
        _sinceWriting = 0;
    }

    /// <summary>Nothing planned any more; what is in the sky burns on.</summary>
    public void Quiet()
    {
        _later.Clear();
        _rockets.Clear();
        // What is written burns down now.
        foreach (var w in _writings)
            if (!w.Bang) w.Age = MathF.Max(w.Age, w.Draw + w.Hold);
        _next = _time + 0.5f;
    }

    /// <summary>The next scene waits at least this long.</summary>
    public void Pause(float seconds) => _next = MathF.Max(_next, _time + seconds);

    #endregion

    public void Update(float dt)
    {
        _time += dt;
        if (!Waiting && _time >= _next) Scene();
        for (var i = _later.Count - 1; i >= 0; i--)
        {
            var (at, what) = _later[i];
            if (at > _time) continue;
            _later.RemoveAt(i);
            what();
        }
        UpdateRockets(dt);
        UpdateStars(dt);
        UpdateWriting(dt);
    }

    private void UpdateRockets(float dt)
    {
        for (var i = _rockets.Count - 1; i >= 0; i--)
        {
            var r = _rockets[i];
            r.Age += dt;
            var t = MathF.Min(1, r.Age / r.Time);
            // Fast at first, slower and slower: a throw.
            var rise = 1 - (1 - t) * (1 - t);
            var x = r.X0 + (r.X1 - r.X0) * t + (MathF.Sin(t * MathF.PI) * 2.2f * r.Bend + MathF.Sin(r.Age * 31 + r.Bend * 9) * 0.35f) * _unit;
            var y = r.Y0 + (r.Y1 - r.Y0) * rise;
            var light = r.Light * (1 - 0.65f * t);
            _sky.Ember(r.Px, r.Py, x, y, r.Color * light * Any(0.5f, 2));
            _sky.Dot(x, y, new Vector3(1, 0.8f, 0.5f) * 2.4f * light);
            for (var k = 0; k < 3; k++)
                if (Chance(0.75f * light)) Spark(x, y, Any(-9, 9) * _unit, Any(5, 45) * _unit, r.Color, Any(0.15f, 0.6f), 0.8f);
            if (Chance(dt * 25)) _sky.Puff(x, y, 2.5f * _unit, 0.12f);
            r.Px = x;
            r.Py = y;
            if (t < 1) continue;
            _rockets.RemoveAt(i);
            r.Burst(x, y);
        }
    }

    private void UpdateStars(float dt)
    {
        var gravity = 34 * _unit;
        var wind = _sky.Wind;
        for (var i = _count - 1; i >= 0; i--)
        {
            ref var s = ref _stars[i];
            s.Age += dt;
            if (s.Age >= s.Life)
            {
                var old = s;
                _stars[i] = _stars[--_count];
                if (old.End == Ending.Split)
                    for (var k = 0; k < 4; k++)
                    {
                        var (sin, cos) = MathF.SinCos(k * MathF.PI / 2 + old.Seed);
                        ref var n = ref Launch(old.X, old.Y, cos * 15 * _unit, sin * 15 * _unit, 2.6f, Any(0.6f, 0.8f), old.Color);
                        n.Track = 1.4f;
                        n.Head = 1.8f;
                    }
                else if (old.End == Ending.Crackle)
                    for (var k = 0; k < 4; k++)
                    {
                        ref var n = ref Launch(old.X + Any(-5, 5) * _unit, old.Y + Any(-5, 5) * _unit, 0, 0, 1, Any(0.05f, 0.9f), Silver);
                        n.Light = 0;
                        n.Twinkle = 2; // dark until its last moment
                        n.Head = 1;
                    }
                continue;
            }
            float x = s.X, y = s.Y;
            if (s.Drag > 0)
            {
                var e = 1 / (1 + s.Drag * dt);
                s.Vx = wind + (s.Vx - wind) * e;
                // Drag works on the fall as well; that gives a willow its even, slow curtain.
                s.Vy = (s.Vy + s.Fall * gravity * dt) * e;
                if (s.Swirl > 0)
                {
                    var a = s.Age * (7 + s.Seed % 7) * (s.Seed % 2 == 0 ? 1 : -1) + s.Seed;
                    s.Vx += MathF.Cos(a) * s.Swirl * 150 * _unit * dt;
                    s.Vy += MathF.Sin(a) * s.Swirl * 150 * _unit * dt;
                }
                s.X += s.Vx * dt;
                s.Y += s.Vy * dt;
                if (s.Y >= _ground)
                {
                    s.Life = 0;
                    s.End = Ending.Fade;
                    continue;
                }
            }
            var p = s.Age / s.Life;
            var light = s.Light;
            if (s.Twinkle == 2)
            {
                // One tiny flash at the end.
                if (s.Life - s.Age < 0.05f) _sky.Dot(s.X, s.Y, s.Color * 6, 0.5f * _unit);
                continue;
            }
            // It catches fire brightly, burns evenly and goes out.
            if (s.Age < 0.12f && s.Drag > 0) light *= 1 + 1.1f * (1 - s.Age / 0.12f);
            if (p > 0.62f) light *= MathF.Pow((1 - p) / 0.38f, 1.3f);
            if (s.Drag == 0) light *= (1 - p) * (1 - p);
            var color = s.Color;
            if (p > s.Change) color = Vector3.Lerp(s.Color, s.Later, MathF.Min(1, (p - s.Change) * 9));
            var flicker = 1f;
            if (s.Twinkle > 0)
            {
                var on = ((s.Seed * 31 + (int)(s.Age * 13 + s.Seed % 13)) * 7919 & 1023) / 1023f > 0.72f;
                flicker = on ? 2.4f : 1 - s.Twinkle * 0.94f;
            }
            if (s.Track > 0) _sky.Track(x, y, s.X, s.Y, (s.Change == 3 ? s.Later : color) * (light * s.Track * flicker));
            if (s.Ember > 0)
            {
                // Uneven, like the glitter that falls off it.
                var r = Any();
                _sky.Ember(x, y, s.X, s.Y, Vector3.Lerp(color, Gold, 0.75f) * (light * s.Ember * (0.25f + 2.2f * r * r * r)));
            }
            if (s.Head > 0) _sky.Dot(s.X, s.Y, color * (light * s.Head * flicker), s.Size);
            if (s.Sparks > 0 && p < 0.85f && Chance(s.Sparks * dt))
                Spark(s.X, s.Y, s.Vx * 0.2f + Any(-5, 5) * _unit, s.Vy * 0.2f + Any(-3, 6) * _unit, Gold, Any(0.3f, 0.9f), 0.9f * light);
        }
    }
}
