using System.Numerics;
using System.Runtime.InteropServices;
using CanvasManagement.Interfaces;
using SkiaSharp;
using static CanvasManagement.Interfaces.Relief;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>
///     The inside of the fireplace: sooty bricks, logs on a grate, a bed of embers, and the flames. Units: the box
///     is <see cref="High"/> units high, whatever its size in pixels.
/// </summary>
internal sealed class Firebox : IDisposable
{
    public const float High = 104, Floor = 97;
    private static readonly uint[] Colors = MakeColors();

    private readonly int _w, _h;
    private readonly float _wide, _scale;
    private readonly LitPicture _bricks;
    private readonly Wood?[] _piles = new Wood?[6];
    private readonly CancellationTokenSource _end = new();
    private readonly Task _carpenter;
    private readonly Fluid _air, _behind;
    private readonly SKBitmap _flames, _front, _embers, _haze;
    private readonly SKPaint _add = new() { BlendMode = SKBlendMode.Plus };
    private readonly Spark[] _sparks = new Spark[90];
    private readonly Random _random;
    private float _time, _flare, _left = 0.8f, _centre = 0.9f, _right = 0.8f, _untilSpark, _change = 1, _changeTime = 1, _low;
    private Pile _pile, _old;
    private float _alive = 1;

    private struct Spark
    {
        public float X, Y, Px, Py, Vx, Vy, Life, Age, Size;
    }

    /// <param name="width">Pixels.</param>
    /// <param name="height">Pixels.</param>
    /// <param name="random">For everything that happens by chance.</param>
    /// <param name="pile">How the wood lies at first.</param>
    public Firebox(int width, int height, Random random, Pile pile = Pile.Full)
    {
        _random = random;
        _w = Math.Max(8, width);
        _h = Math.Max(8, height);
        _scale = _h / High;
        _wide = _w / _scale;
        var rows = Math.Clamp(_h, 40, 116);
        _air = new Fluid(Math.Clamp((int)(rows * (_w / (float)_h)), 24, 300), rows);
        // A second fire of its own behind the first, coarser because it is dimmer.
        _behind = new Fluid(Math.Max(20, _air.W * 5 / 8), Math.Max(30, _air.H * 5 / 8), 37);

        var unit = Math.Clamp(_scale * 2, 2.5f, 6);
        Relief New(float light) => new((int)(_wide * unit), (int)(High * unit), unit, 0, 0) { Ambient = light };
        var lamps = new[] { new Vector3(_wide * 0.28f, 66, 34), new Vector3(_wide * 0.5f, 58, 38), new Vector3(_wide * 0.72f, 66, 34) };

        var wall = New(0.3f);
        Wall(wall);
        _bricks = new LitPicture(wall, lamps, 52, _w, _h, 0.95f);

        _pile = _old = pile;
        _low = Low(pile);
        _piles[(int)pile] = new Wood(this, pile, unit, lamps);
        // The others later, while this one burns; each takes a moment.
        _carpenter = Task.Run(() =>
        {
            for (var i = 0; i < _piles.Length && !_end.IsCancellationRequested; i++)
                if (_piles[i] == null) Volatile.Write(ref _piles[i], new Wood(this, (Pile)i, unit, lamps));
        });

        var info = new SKImageInfo(_w, _h, SKColorType.Bgra8888, SKAlphaType.Premul);
        _flames = new SKBitmap(info);
        _front = new SKBitmap(info);
        _embers = new SKBitmap(info);
        _embers.Erase(SKColors.Transparent);
        _haze = new SKBitmap(new SKImageInfo(Math.Max(4, _w / 8), Math.Max(4, _h / 8), SKColorType.Bgra8888, SKAlphaType.Premul));
        for (var i = 0; i < 70; i++)
        {
            _air.Step(0.001f);
            _behind.Step(0.001f);
        }
    }

    /// <summary>One state of the wood: its picture in the lights of the fire, and where it glows.</summary>
    private sealed class Wood : IDisposable
    {
        public readonly LitPicture Logs;
        public readonly float[] Ember;

        public Wood(Firebox box, Pile pile, float unit, Vector3[] lamps)
        {
            Relief New(float light) => new((int)(box._wide * unit), (int)(High * unit), unit, 0, 0) { Ambient = light };
            var logs = New(0.3f);
            var glow = New(0);
            glow.Shadow = 0;
            glow.Light = new Vector3(0, 0.01f, -1);
            box.Stack(logs, glow, pile);
            Logs = new LitPicture(logs, lamps, 40, box._w, box._h, 0.62f);
            Ember = new float[box._w * box._h];
            using var big = glow.ToImage();
            using var small = Relief.Shrink(big, box._w, box._h);
            using var px = SKBitmap.FromImage(small);
            for (var y = 0; y < box._h; y++)
            for (var x = 0; x < box._w; x++)
                Ember[y * box._w + x] = px.GetPixel(x, y).Red / 255f;
        }

        public void Dispose() => Logs.Dispose();
    }

    /// <summary>How much lower the flames sit than on a full pile.</summary>
    private static float Low(Pile pile) => pile switch { Pile.Slumped => 4, Pile.Broken => 8, Pile.Remains => 12, Pile.First => 6, _ => 0 };

    /// <summary>All states of the wood are there.</summary>
    internal bool Ready => _carpenter.IsCompleted;

    /// <summary>
    ///     How the wood should lie. It falls in with a shower of sparks, new logs drop into place, and new wood
    ///     chars slowly.
    /// </summary>
    public void Arrange(Pile pile)
    {
        if (pile == _pile || _change < 1 || Volatile.Read(ref _piles[(int)pile]) == null) return;
        _old = _pile;
        _pile = pile;
        _change = 0;
        _embers.Erase(SKColors.Transparent);
        if (pile == Pile.Full) _changeTime = 45;
        else if (pile is Pile.First or Pile.Fresh)
        {
            _changeTime = 0.22f;
            for (var i = 0; i < 2; i++) Pop(0.55f);
        }
        else
        {
            _changeTime = 0.4f;
            _flare = MathF.Max(_flare, 0.35f);
            for (var i = 0; i < 3; i++) Pop(1);
        }
    }

    /// <summary>How much the embers glow, about 1.</summary>
    public float Embers { get; set; } = 1;

    /// <summary>0..1: a few small flames to a blaze.</summary>
    public float Size { get; set; } = 0.7f;

    /// <summary>1 while the wood burns well; towards 0 single flames come and go over the embers.</summary>
    public float Alive { get; set; } = 1;

    /// <summary>1: a lively fire; less of it burns calmly.</summary>
    public float Speed { get; set; } = 0.5f;

    /// <summary>Called when the wood pops: power 0..1 and where (-1..1).</summary>
    public Action<float, float>? Popped { get; set; }

    /// <summary>The light the fire gives right now, about 1 each.</summary>
    public Glow Light(float room) => new(_left, _centre, _right, room);

    /// <summary>One pile of wood. Only a very wide, low picture gets more, end to end, so it is still one long fire.</summary>
    private int Piles => _wide <= 330 ? 1 : (int)MathF.Round((_wide - 60) / PileStep);

    private const float PileStep = 108;

    /// <summary>How long the logs are: shorter in a narrow box, longer in a wide one.</summary>
    private float Stretch => Piles > 1 ? 1 : MathF.Min(_wide / 165, Math.Clamp(_wide / 190, 1, 1.45f));

    /// <summary>How far a place is from the middle of the fire, as if the pile had its normal length.</summary>
    private float Off(float x) => MathF.Max(0, MathF.Abs(x - _wide / 2) - (Piles - 1) * PileStep / 2) / Stretch;

    #region Models

    private void Wall(Relief r)
    {
        // A box seen from the front: the side walls run back and catch the light, the back wall is full of soot.
        var deep = MathF.Min(31, _wide * 0.2f);
        const float eye = 40, small = 0.8f, bw = 19, bh = 9.2f;
        using (var all = new SKPath())
        {
            all.AddRect(new SKRect(0, 0, _wide, High));
            r.Plate(all, (_, _, _, _) => Vector3.Zero, -30);
        }
        r.Field((x, y) =>
        {
            var edge = MathF.Min(x, _wide - x);
            var d = MathF.Min(1, edge / deep); // 0 in front, 1 at the back
            var side = d < 1;
            // Perspective: how far back a point of the side wall lies, and its height there.
            var back = side ? d * small / (1 - d * (1 - small)) : 1;
            var v = eye + (y - eye) / (1 - back * (1 - small)) ;
            var u = side ? back * 34 : x - deep + 400;
            var row = (int)MathF.Floor((v + 200) / bh);
            var ru = u + (row % 2 == 0 ? 0 : bw / 2);
            var col = (int)MathF.Floor(ru / bw);
            float fu = ru - col * bw, fv = v + 200 - row * bh;
            var joint = MathF.Min(MathF.Min(fu, bw - fu) * (side ? 0.6f : 1), MathF.Min(fv, bh - fv));
            var seed = col * 37 + row * 91 + (x < _wide / 2 ? 0 : 7);
            var tone = SmoothNoise.At(seed * 0.73f, 3.1f, 5);
            var n = SmoothNoise.Fbm(u * 0.35f, v * 0.35f, 4, 21);
            var spots = Smooth(0.62f, 0.8f, SmoothNoise.Fbm(u * 0.8f + 9, v * 0.8f, 3, 33));
            var brick = Mix(Rgb(0xA85A38), Rgb(0xD08A58), tone) * (0.62f + 0.65f * n) * (1 - 0.45f * spots);
            var mortar = Rgb(0xC8A684) * (0.6f + 0.4f * n);
            var c = Mix(mortar, brick, Smooth(0.35f, 0.9f, joint));
            var soot = side ? Smooth(60, 5, y) * 0.55f + back * 0.25f : 0.45f + 0.45f * Smooth(96, 30, y) * Smooth(1.2f, 0.2f, MathF.Abs(x / _wide - 0.5f) * 2);
            c = Mix(c, Rgb(0x1A1310), Math.Clamp(soot + (n - 0.5f) * 0.5f, 0, 0.88f));
            var z = (side ? (1 - d) * 34 : 0) - Smooth(0.9f, 0.2f, joint) * 0.8f + n * 0.5f;
            return (z, c);
        });
        // The floor of ash.
        using var ash = new SKPath();
        ash.MoveTo(0, High);
        ash.LineTo(deep, Floor - 10);
        ash.LineTo(_wide - deep, Floor - 10);
        ash.LineTo(_wide, High);
        ash.Close();
        r.Plate(ash, (x, y, _, _) => Rgb(0x6E645C) * (0.4f + 0.8f * SmoothNoise.Fbm(x * 0.5f, y * 1.2f, 4, 8)), 35);
    }

    private void Stack(Relief logs, Relief glow, Pile pile)
    {
        var old = pile is not (Pile.Full or Pile.Slumped); // a thick bed of embers
        var piles = Piles;
        var f = Stretch;
        var reach = MathF.Min(_wide / 2, 104 * MathF.Max(1, f)) / f;

        // The bed: lumps of charcoal, bright inside.
        var rnd = new Random(7);
        for (var i = 0; i < _wide * (old ? 1.15f : 0.75f); i++)
        {
            var x = (float)rnd.NextDouble() * _wide;
            var at = Off(x) / reach;
            if (at > 0.9f || rnd.NextDouble() < at * at * 0.8) continue;
            var y = Floor - 1 + (float)rnd.NextDouble() * 5 - (1 - at) * (old ? 9 : 6) * (float)rnd.NextDouble();
            var size = 1.6f + 2.6f * (float)rnd.NextDouble();
            var hot = (1 - at * 0.8f) * (0.5f + 0.5f * (float)rnd.NextDouble());
            var z = 8 + (y - 88) * 0.6f;
            logs.Ball(x, y, size * 1.3f, size, (px, py, _, _) => Rgb(0x3A322E) * (0.6f + 0.9f * SmoothNoise.Fbm(px * 0.9f, py * 0.9f, 3, 3)), z, bump: 0.35f, seed: i);
            glow.Ball(x, y, size * 1.3f, size, (px, py, u, v) =>
                new Vector3(hot * (0.25f + 0.75f * Smooth(0.35f, 0.75f, SmoothNoise.Fbm(px * 0.8f, py * 0.8f, 3, 31))) * (0.55f + 0.45f * Smooth(-0.6f, 0.9f, v))), z, glow: 1, bump: 0.35f, seed: i);
        }

        for (var g = 0; g < piles; g++)
        {
            var cx = _wide / 2 + (g - (piles - 1) / 2f) * PileStep;
            // The grate: bars and two dogs with knobs.
            for (var side = -1; side <= 1; side += 2)
            {
                if (side < 0 ? g > 0 : g < piles - 1) continue;
                var x = cx + side * 60 * f;
                Iron(new Vector3(x, Floor + 3, 1.6f), new Vector3(x, 72, 1.5f));
                logs.Ball(x, 70, 3, 3, (_, _, _, _) => Rgb(0x4A4642), 22, gloss: 0.9f);
                glow.Ball(x, 70, 3, 3, (_, _, _, _) => Vector3.Zero, 22);
            }
            Iron(new Vector3(cx - 64 * f, 95, 1.8f), new Vector3(cx + 64 * f, 95, 1.8f));
            for (var t = -4; t <= 4; t++) Iron(new Vector3(cx + t * 12.5f * f, 95, 1.2f), new Vector3(cx + t * 12.5f * f, 85.5f, 1.2f));

            var n = g * 10;
            switch (pile)
            {
                case Pile.Full:
                case Pile.Fresh:
                    var burnt = pile == Pile.Full ? 1 : 0.1f;
                    Log(cx - 62 * f, 77, cx + 56 * f, 81, 9.5f, -4, 1 + n, burnt);
                    Log(cx - 52 * f, 88, cx + 66 * f, 86, 9, 10, 2 + n, burnt);
                    Log(cx - 40 * f, 78, cx + 18 * f, 59, 7.6f, 5, 3 + n, burnt);
                    Log(cx + 50 * f, 75, cx - 14 * f, 63, 6.8f, 13, 4 + n, burnt);
                    break;
                case Pile.Slumped:
                    Log(cx - 61 * f, 80, cx + 55 * f, 83, 8, -4, 1 + n, 1.2f);
                    Log(cx - 52 * f, 89, cx + 65 * f, 88, 7.8f, 10, 2 + n, 1.2f);
                    Log(cx - 45 * f, 81, cx + 16 * f, 70, 6.2f, 5, 3 + n, 1.25f);
                    Log(cx + 49 * f, 80, cx - 15 * f, 73, 5.4f, 13, 4 + n, 1.25f);
                    break;
                case Pile.Broken:
                    Log(cx - 59 * f, 85, cx + 4 * f, 88, 6.2f, -4, 1 + n, 1.5f);
                    Log(cx + 10 * f, 90, cx + 53 * f, 85, 6, -4, 5 + n, 1.5f);
                    Log(cx - 50 * f, 89, cx - 6 * f, 93, 6.4f, 10, 2 + n, 1.5f);
                    Log(cx + 4 * f, 93, cx + 62 * f, 89, 6.2f, 10, 6 + n, 1.5f);
                    Log(cx - 30 * f, 84, cx + 12 * f, 79, 4.6f, 13, 3 + n, 1.6f);
                    break;
                case Pile.First:
                    Log(cx - 62 * f, 79, cx + 56 * f, 82, 9.5f, -4, 1 + n, 0.1f);
                    Log(cx - 36 * f, 92, cx - 12 * f, 93, 4.4f, 8, 7 + n, 2);
                    Log(cx - 52 * f, 88, cx + 66 * f, 86, 9, 10, 2 + n, 0.1f);
                    break;
                case Pile.Remains:
                    Log(cx - 55 * f, 91, cx - 24 * f, 92, 4.6f, -2, 1 + n, 2);
                    Log(cx - 30 * f, 93, cx - 4 * f, 91, 4.4f, 9, 7 + n, 2);
                    Log(cx + 2 * f, 91, cx + 30 * f, 93, 4.2f, 7, 8 + n, 2);
                    Log(cx + 34 * f, 92, cx + 57 * f, 90, 4.6f, 3, 6 + n, 2);
                    Log(cx - 12 * f, 88, cx + 10 * f, 86, 3.4f, 12, 3 + n, 2);
                    break;
            }
        }

        void Iron(Vector3 a, Vector3 b)
        {
            logs.Tube(new[] { a, b }, (_, _, _, _) => Rgb(0x2C2826), 24, 0.5f);
            glow.Tube(new[] { a, b }, (_, _, _, _) => Vector3.Zero, 24);
        }

        void Log(float ax, float ay, float bx, float by, float radius, float z, int seed, float burn)
        {
            // 0.1: bark; 1: charred where the fire is; 2: charcoal from end to end.
            var shift = (burn - 1) * 0.6f;
            // Not quite straight, with the bark's ridges along it.
            radius *= MathF.Min(1.12f, 0.45f + 0.65f * f);
            const int bits = 22;
            var pts = new Vector3[bits];
            for (var i = 0; i < bits; i++)
            {
                var t = i / (bits - 1f);
                var bow = MathF.Sin(t * 3.1f) * 1.4f * (seed % 2 == 0 ? 1 : -1);
                pts[i] = new Vector3(ax + (bx - ax) * t, ay + (by - ay) * t + bow, radius * (0.84f + 0.2f * SmoothNoise.At(t * 5, seed, 6) + 0.14f * SmoothNoise.At(t * 17, seed, 7)));
            }
            float Crack(float x, float y, float u, float v)
            {
                // Burnt wood breaks into blocks: long cracks along, short ones across.
                var along = MathF.Abs(SmoothNoise.Fbm(u * 5 + seed, v * 3.2f, 2, seed) - 0.5f);
                var across = MathF.Abs(SmoothNoise.Fbm(u * 26, v * 2 + seed, 2, seed + 40) - 0.5f);
                return MathF.Max(Smooth(0.05f, 0, along), Smooth(0.035f, 0, across));
            }
            logs.Tube(pts, (x, y, u, v) =>
            {
                var ridge = SmoothNoise.Fbm(u * 14, v * 7 + seed * 3, 3, seed);
                var burnt = Smooth(0.95f, 0.5f, MathF.Abs(u - 0.5f) * 2 - shift + (SmoothNoise.Fbm(u * 8, v * 3, 2, seed + 9) - 0.5f) * 0.8f);
                var bark = Mix(Rgb(0x2E1C12), Rgb(0x8A6040), Smooth(0.25f, 0.75f, ridge));
                var coal = Mix(Rgb(0x120E0D), Rgb(0x5C544E), Smooth(0.5f, 0.85f, SmoothNoise.Fbm(u * 18 + 3, v * 5, 3, seed + 2)));
                return Mix(bark, coal, burnt) * (1 - 0.75f * Crack(x, y, u, v));
            }, z, 0.12f, cut: true);
            glow.Tube(pts, (x, y, u, v) =>
            {
                var middle = Smooth(1, 0.35f, MathF.Abs(u - 0.5f) * 2 - shift) * MathF.Min(1, burn);
                var under = 0.25f + 0.75f * Smooth(-0.5f, 0.9f, v * MathF.Sign(bx - ax));
                var rim = Smooth(0.5f, 0.9f, SmoothNoise.Fbm(u * 9, v * 2.5f, 3, seed + 70)) * 0.45f;
                return new Vector3(middle * (under * 0.95f * Crack(x, y, u, v) + rim * under));
            }, z, glow: 1, cut: true);
            // The sawn end.
            var left = ax < bx;
            var ex = left ? ax : bx;
            var ey = left ? ay : by;
            radius *= 0.92f;
            logs.Ball(ex, ey, radius * 0.3f, radius * 0.97f, (x, y, u, v) =>
            {
                var ring = MathF.Sqrt(u * u + v * v);
                return Mix(Mix(Rgb(0xC69A66), Rgb(0x8A5A34), 0.5f + 0.5f * MathF.Sin(ring * 19)) * (ring > 0.86f ? 0.45f : 1), Rgb(0x2A2422), (burn - 1) * 1.6f);
            }, z + radius * 0.93f, 0.4f);
            glow.Ball(ex, ey, radius * 0.3f, radius * 0.97f, (_, _, _, _) => Vector3.Zero, z + radius * 0.93f, 0.4f);
        }
    }

    /// <summary>Heat to colour as glowing soot has it: dark red, orange, yellow, nearly white.</summary>
    private static uint[] MakeColors()
    {
        var c = new uint[1024];
        for (var i = 0; i < c.Length; i++)
        {
            var t = i / 1023f * 1.6f;
            byte B(float e) => (byte)(255 * (1 - MathF.Exp(-e)));
            var r = B(3.6f * MathF.Pow(t, 1.9f));
            var g = B(1.15f * MathF.Pow(t, 3.1f));
            var b = B(0.13f * MathF.Pow(t, 5.6f));
            c[i] = ((uint)r << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
        }
        return c;
    }

    #endregion

    /// <summary>Stirs the fire: it flares up and throws sparks.</summary>
    public void Poke()
    {
        _flare = 1;
        for (var i = 0; i < 4; i++) Pop(0.9f);
    }

    private void Pop(float power)
    {
        var at = 0.5f + ((float)_random.NextDouble() - 0.5f) * 0.6f;
        var x = at * _w;
        var y = (66 + 18 * (float)_random.NextDouble()) * _scale;
        var n = (int)(3 + power * power * 24);
        var lean = ((float)_random.NextDouble() - 0.5f) * 1.2f;
        for (var i = 0; i < n; i++) Throw(x, y, power, lean);
        _air.Feed((int)(at * _air.W), (int)(y / _h * _air.H), 1.3f, 0.5f * power, lean * 0.3f);
        Popped?.Invoke(power, at * 2 - 1);
    }

    private void Throw(float x, float y, float power, float lean)
    {
        for (var i = 0; i < _sparks.Length; i++)
        {
            ref var s = ref _sparks[i];
            if (s.Age < s.Life) continue;
            var a = -MathF.PI / 2 + lean + ((float)_random.NextDouble() - 0.5f) * 1.9f;
            var v = (45 + 130 * power * (float)_random.NextDouble()) * _scale;
            s = new Spark { X = x, Y = y, Px = x, Py = y, Vx = MathF.Cos(a) * v, Vy = MathF.Sin(a) * v, Life = 0.5f + 1.5f * (float)_random.NextDouble(), Size = 0.6f + 0.5f * (float)_random.NextDouble() };
            return;
        }
    }

    public void Update(float dt)
    {
        var flow = dt * Speed;
        _time += flow;
        _flare = MathF.Max(0, _flare - dt * 0.45f);
        _change = MathF.Min(1, _change + dt / _changeTime);
        _low += (Low(_pile) - _low) * (1 - MathF.Exp(-dt * 3));
        _alive = MathF.Min(1, Alive + _flare * 0.6f);
        var size = Math.Clamp(Size + _flare * 0.45f, 0.02f, 1.3f);
        _air.Cooling = _behind.Cooling = 2.35f - 1.2f * size + 0.5f * (1 - _alive);
        _air.Wind = _behind.Wind = (SmoothNoise.At(_time * 0.3f, 3) - 0.5f) * 0.8f;
        var steps = Math.Max(1, (int)MathF.Ceiling(flow / 0.018f));
        for (var s = 0; s < steps; s++)
        {
            Burn(_air, size, 0, flow / steps);
            Burn(_behind, size, 400, flow / steps);
        }
        Shine(1 - MathF.Exp(-flow * 15));

        _untilSpark -= dt;
        if (_untilSpark <= 0)
        {
            var r = (float)_random.NextDouble();
            _untilSpark = (0.35f + 3.6f * (float)_random.NextDouble()) / (0.4f + size);
            if (r < 0.45f) Pop(MathF.Pow((float)_random.NextDouble(), 1.6f));
            else Throw((0.3f + 0.4f * (float)_random.NextDouble()) * _w, 70 * _scale, 0.15f, 0);
        }
        dt *= 0.4f + 0.6f * Speed;
        for (var i = 0; i < _sparks.Length; i++)
        {
            ref var s = ref _sparks[i];
            if (s.Age >= s.Life) continue;
            s.Age += dt;
            s.Px = s.X;
            s.Py = s.Y;
            // Carried by the hot air, pulled down by their weight.
            var (ax, ay) = _air.Air(s.X / _w * _air.W, s.Y / _h * _air.H);
            var cell = _h / (float)_air.H;
            var k = 1 - MathF.Exp(-dt * 2.2f);
            s.Vx += (ax * cell * 0.55f - s.Vx) * k + (SmoothNoise.At(i * 3.3f, _time * 3) - 0.5f) * 260 * _scale * dt;
            s.Vy += (ay * cell * 0.55f - s.Vy) * k + 55 * _scale * dt;
            s.X += s.Vx * dt;
            s.Y += s.Vy * dt;
            if (s.Y > (Floor + 3) * _scale)
            {
                s.Y = (Floor + 3) * _scale;
                s.Vy *= -0.35f;
                s.Vx *= 0.5f;
            }
        }
    }

    private void Burn(Fluid air, float size, float other, float dt)
    {
        int w = air.W, h = air.H;
        var unit = h / High;
        for (var x = 1; x < w - 1; x++)
        {
            // Where the flames sit: on the upper edge of the wood, best in the middle.
            var ux = (x + 0.5f) / w * _wide;
            var off = Off(ux);
            var seat = Smooth(62, 34, off) * (0.75f + 0.25f * MathF.Cos(MathF.Min(1, off / 62) * MathF.PI));
            if (seat <= 0) continue;
            // Places that burn well wander slowly; on top of that the quick flutter.
            var place = SmoothNoise.At(ux * 0.055f + other, _time * 0.22f, 2);
            // The heart of the fire never goes out, so it stays one fire.
            place += (0.62f - place) * 0.6f * _alive * Smooth(34, 8, off);
            var quick = SmoothNoise.At(ux * 0.17f + other, _time * 2.7f, 9);
            var power = seat * (0.35f + 0.8f * size) * (0.35f + 0.95f * place + 0.55f * quick) * (0.72f + 0.28f * _alive);
            // A dying fire: small flames that come and go, but each is a real one.
            var weak = 1 - _alive;
            if (power < 0.3f - 0.06f * weak) continue;
            var heat = MathF.Min(1.6f, power * (1.7f + 0.9f * weak)) * Smooth(0.28f - 0.06f * weak, 0.6f - 0.25f * weak, power);
            var top = (int)((82 + _low - 8 * seat) * unit);
            for (var y = top; y < top + MathF.Max(2, 7 * unit); y++) air.Feed(x, y, heat, 0.36f * power * dt);
        }
        air.Step(dt);
    }

    /// <summary>What the flames give the room: the heat in each third, a little sluggish as the eye is.</summary>
    private void Shine(float quick)
    {
        Span<float> sum = stackalloc float[3];
        var heat = _air.Heat;
        int w = _air.W, h = _air.H;
        for (var y = 2; y < h; y += 3)
        for (var x = 0; x < w; x += 3)
        {
            var t = heat[y * w + x];
            sum[x * 3 / w] += t * t;
        }
        var norm = 9f * 11 / (w * h) * 3;
        float Next(float old, float s, float share) => old + (MathF.Min(1.6f, 0.22f + 0.16f * (1 - _alive) * Embers + MathF.Sqrt(s * norm) * share) - old) * quick;
        _left = Next(_left, sum[0], 1.05f);
        _centre = Next(_centre, sum[1], 0.72f);
        _right = Next(_right, sum[2], 1.05f);
    }

    private static uint ColorOf(float heat)
    {
        // Really white is only the very hottest.
        if (heat > 0.95f) heat = 0.95f + (heat - 0.95f) * 0.45f;
        return Colors[Math.Clamp((int)(heat * (1023 / 1.6f)), 0, 1023)];
    }

    /// <summary>The heat with the fine fibres of the flames in it.</summary>
    private void Fibres(Fluid air, ref float[]? fibres)
    {
        var heat = air.Heat;
        var strand = air.Strand;
        fibres ??= new float[heat.Length];
        _comb ??= new float[2048];
        // A comb of bright and dark lines over where the gas came from, changing slowly.
        var span = air.W / (float)air.H;
        for (var i = 0; i < _comb.Length; i++)
        {
            var x = i / (float)_comb.Length * span * High;
            var fine = SmoothNoise.At(x * 0.45f, _time * 2.2f, 51);
            var wide = SmoothNoise.At(x * 0.17f, _time * 1.3f, 52);
            _comb[i] = 0.46f + 0.42f * fine + 0.75f * Smooth(0.2f, 0.85f, wide);
        }
        for (var i = 0; i < heat.Length; i++)
        {
            var h = heat[i];
            if (h <= 0.02f) { fibres[i] = 0; continue; }
            var at = Math.Clamp(strand[i] / span, 0, 0.9999f) * (_comb.Length - 1);
            var k = (int)at;
            var line = _comb[k] + (_comb[Math.Min(k + 1, _comb.Length - 1)] - _comb[k]) * (at - k);
            // Where the gas has just caught fire it is one bright sheet; the fibres show as it rises.
            fibres[i] = h * (1 + (line - 1) * Smooth(1.5f, 0.75f, h));
        }
    }

    private float[]? _fibres, _fibresBehind, _comb, _tongues, _feet;

    private void PaintFlames()
    {
        Fibres(_air, ref _fibres);
        Fibres(_behind, ref _fibresBehind);
        var back = MemoryMarshal.Cast<byte, uint>(_flames.GetPixelSpan());
        var front = MemoryMarshal.Cast<byte, uint>(_front.GetPixelSpan());
        // Both places as shares of the box, so the two fires may have different grids.
        static float At(float[] heat, int w, int h, float u, float v)
        {
            var x = u * w - 0.5f;
            var y = v * h - 0.5f;
            x = Math.Clamp(x, 0, w - 1.001f);
            y = Math.Clamp(y, 0, h - 1.001f);
            int xi = (int)x, yi = (int)y;
            float fx = x - xi, fy = y - yi;
            var i = yi * w + xi;
            return (heat[i] * (1 - fx) + heat[i + 1] * fx) * (1 - fy) + (heat[i + w] * (1 - fx) + heat[i + w + 1] * fx) * fy;
        }
        // In front only single tongues lick up between the logs.
        _tongues ??= new float[_w];
        _feet ??= new float[_w];
        for (var x = 0; x < _w; x++) _feet[x] = 101 - 20 * SmoothNoise.At(x / _scale * 0.12f, _time * 0.3f, 63);
        for (var x = 0; x < _w; x++)
            _tongues[x] = SmoothNoise.At(x / _scale * 0.075f, _time * 0.45f, 61) + 0.14f * SmoothNoise.At(x / _scale * 0.2f, _time * 2, 62);
        for (var y = 0; y < _h; y++)
        {
            var v = (y + 0.5f) / _h;
            // Seen in front of the logs: the fire behind once more, lower and thinner.
            var unitY = (y + 0.5f) / _scale;
            var fy = (82 + _low - (91 + _low * 0.5f - unitY) * 1.75f) / High;
            var rise = Smooth(0.01f, 0.3f, fy); // tips fade out before the simulation ends
            // They sway, and they are pointed: higher up less of each is left.
            var sway = (SmoothNoise.At(unitY * 0.07f + _time * 1.6f, 4.7f, 64) - 0.5f) * 12 * _scale;
            var tip = 0.36f + 0.32f * Smooth(92, 62, unitY);
            for (var x = 0; x < _w; x++)
            {
                var u = (x + 0.5f) / _w;
                // Each tongue has its own foot, and it is thin there.
                var low = Smooth(_feet[x], _feet[x] - 13, unitY);
                var near = At(_fibres!, _air.W, _air.H, u, v);
                var far = At(_fibresBehind!, _behind.W, _behind.H, u, 1 - (1 - v) * 1.1f) * 0.8f;
                back[y * _w + x] = ColorOf(MathF.Sqrt(near * near + far * far) * 1.15f - 0.1f);
                front[y * _w + x] = fy < 0.01f || low <= 0 ? 0 : ColorOf((At(_fibresBehind!, _behind.W, _behind.H, u, fy) - 0.4f) * 1.15f * low * rise * Smooth(tip, tip + 0.28f, _tongues[Math.Clamp((int)(x + sway), 0, _w - 1)]));
            }
        }
        _flames.NotifyPixelsChanged();
        _front.NotifyPixelsChanged();
    }

    private void PaintEmbers()
    {
        var to = MemoryMarshal.Cast<byte, uint>(_embers.GetPixelSpan());
        var breath = (0.75f + 0.25f * _centre) * Embers;
        float[] now = _piles[(int)_pile]!.Ember, before = _piles[(int)_old]!.Ember;
        for (var y = _h * 2 / 5; y < _h; y++)
        {
            var uy = y / _scale;
            for (var x = 0; x < _w; x++)
            {
                var i = y * _w + x;
                var p = now[i] + (before[i] - now[i]) * (1 - _change);
                if (p <= 0.01f)
                {
                    to[i] = 0;
                    continue;
                }
                // A breath of air wanders over the embers.
                var n = SmoothNoise.At(x / _scale * 0.085f + _time * 0.12f, uy * 0.13f, _time * 0.55f, 77);
                to[i] = ColorOf(MathF.Pow(p, 0.8f) * breath * (0.5f + 1.2f * n));
            }
        }
        _embers.NotifyPixelsChanged();
    }

    /// <summary>A small soft picture of the flames: the glow in the air around them.</summary>
    private void PaintHaze()
    {
        var to = MemoryMarshal.Cast<byte, uint>(_haze.GetPixelSpan());
        int w = _haze.Width, h = _haze.Height, gw = _air.W, gh = _air.H;
        var heat = _air.Heat;
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            float sum = 0;
            int n = 0;
            int x0 = Math.Max(0, (x - 1) * gw / w), x1 = Math.Min(gw, (x + 2) * gw / w), y0 = Math.Max(0, (y - 1) * gh / h), y1 = Math.Min(gh, (y + 2) * gh / h);
            for (var gy = y0; gy < y1; gy += 2)
            for (var gx = x0; gx < x1; gx += 2, n++)
                sum += heat[gy * gw + gx];
            var v = n == 0 ? 0 : sum / n;
            // Nothing at the rim, so the stretched picture has no edge.
            v *= MathF.Min(1, MathF.Min(x, w - 1 - x) / 3f) * MathF.Min(1, MathF.Min(y, h - 1 - y) / 2f);
            to[y * w + x] = 0xFF000000u | ((uint)Math.Min(255, v * 235) << 16) | ((uint)Math.Min(255, v * 105) << 8) | (uint)Math.Min(255, v * 30);
        }
        _haze.NotifyPixelsChanged();
    }

    public void Draw(SKCanvas c, float left, float top, float room)
    {
        var to = new SKRect(left, top, left + _w, top + _h);
        var light = Light(room);
        PaintFlames();
        PaintEmbers();
        PaintHaze();
        _bricks.Draw(c, to, light);
        _add.Color = SKColors.White;
        c.DrawBitmap(_flames, left, top); // bright flames hide the bricks, thin ones do not
        DrawWood(c, to, light);
        c.DrawBitmap(_embers, left, top, _add);
        c.DrawBitmap(_front, left, top);

        _spark.StrokeWidth = MathF.Max(0.8f, _scale * 0.9f);
        for (var i = 0; i < _sparks.Length; i++)
        {
            ref var s = ref _sparks[i];
            if (s.Age >= s.Life) continue;
            var t = 1 - s.Age / s.Life;
            _spark.Color = new SKColor(ColorOf(0.45f + 1.1f * t * s.Size)).WithAlpha(255);
            c.DrawLine(left + s.Px, top + s.Py, left + s.X + 0.01f, top + s.Y, _spark);
        }
    }

    private void DrawWood(SKCanvas c, SKRect to, Glow light)
    {
        LitPicture now = _piles[(int)_pile]!.Logs, before = _piles[(int)_old]!.Logs;
        if (_change >= 1)
        {
            now.Draw(c, to, light);
            return;
        }
        void Faded(LitPicture wood, float strength, float down)
        {
            var at = to;
            at.Offset(0, down * _scale);
            _fade.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(strength, 0, 1)));
            c.SaveLayer(to, _fade);
            wood.Draw(c, at, light);
            c.Restore();
        }
        // New logs come from above, old ones sink; charring only changes the colour.
        var laid = _pile is Pile.First or Pile.Fresh;
        var sinks = !laid && _pile != Pile.Full;
        if (sinks) Faded(before, (1 - _change) * 1.6f, 9 * _change * _change);
        else before.Draw(c, to, light);
        Faded(now, _change * (sinks ? 1.6f : 1), laid ? -14 * (1 - _change) : 0);
    }

    private readonly SKPaint _fade = new();
    private readonly SKPaint _spark = new() { BlendMode = SKBlendMode.Plus, IsAntialias = true, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };

    /// <summary>The glow of the flames over everything near them; drawn last.</summary>
    public void DrawHaze(SKCanvas c, SKRect to, float strength, bool flip = false)
    {
        using var img = SKImage.FromBitmap(_haze);
        _add.Color = SKColors.White.WithAlpha((byte)(255 * Math.Clamp(strength, 0, 1)));
        c.Save();
        if (flip) c.Scale(1, -1, 0, to.MidY);
        c.DrawImage(img, to, new SKSamplingOptions(SKCubicResampler.Mitchell), _add);
        c.Restore();
        _add.Color = SKColors.White;
    }

    public void Dispose()
    {
        _end.Cancel();
        _carpenter.Wait();
        _end.Dispose();
        _bricks.Dispose();
        foreach (var pile in _piles) pile?.Dispose();
        _fade.Dispose();
        _flames.Dispose();
        _front.Dispose();
        _embers.Dispose();
        _haze.Dispose();
        _add.Dispose();
        _spark.Dispose();
    }
}
