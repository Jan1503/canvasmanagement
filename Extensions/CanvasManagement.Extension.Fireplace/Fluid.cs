using System.Numerics;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>
///     Hot air in a box: heat rises, drags the air along, curls and cools. Solved on a grid (stable fluids), so
///     flames lean, split, lick and merge by themselves instead of following a pattern.
/// </summary>
internal sealed class Fluid
{
    private const int Sweeps = 14;
    private float[] _u, _v, _heat, _strand, _u2, _v2, _heat2, _strand2, _p, _p2, _div;
    private readonly float[] _curl, _noise, _gas;
    private float _time;

    /// <param name="width">Cells.</param>
    /// <param name="height">Cells.</param>
    /// <param name="start">Two of them with different starts burn differently.</param>
    public Fluid(int width, int height, float start = 0)
    {
        _time = start;
        W = width;
        H = height;
        var n = W * H;
        _u = new float[n];
        _v = new float[n];
        _heat = new float[n];
        _u2 = new float[n];
        _v2 = new float[n];
        _heat2 = new float[n];
        _strand = new float[n];
        _strand2 = new float[n];
        _p = new float[n];
        _p2 = new float[n];
        _div = new float[n];
        _curl = new float[n];
        _gas = new float[n];
        _noise = new float[NoiseSize * NoiseSize];
        for (var y = 0; y < NoiseSize; y++)
        for (var x = 0; x < NoiseSize; x++)
            _noise[y * NoiseSize + x] = Tile(x / (float)NoiseSize, y / (float)NoiseSize);
    }

    private const int NoiseSize = 128;

    public int W { get; }
    public int H { get; }
    public float[] Heat => _heat;

    /// <summary>
    ///     Where on the wood the gas in a cell came from. It travels with the air, so a pattern over it draws the fine
    ///     fibres that flames have, along the way the gas really took.
    /// </summary>
    public float[] Strand => _strand;

    /// <summary>How fast heat is lost; more of it makes a lower fire.</summary>
    public float Cooling { get; set; } = 1;

    /// <summary>How much burning gas expands (per second).</summary>
    public float Expansion { get; set; } = 5;

    /// <summary>A draught from the side, in box heights per second squared.</summary>
    public float Wind { get; set; }

    // Noise that repeats, so the cooling pattern can scroll for ever.
    private static float Tile(float x, float y)
    {
        float N(float fx, float fy, int f, int seed)
        {
            float px = fx * f, py = fy * f;
            int xi = (int)px, yi = (int)py;
            float tx = px - xi, ty = py - yi;
            tx = tx * tx * (3 - 2 * tx);
            ty = ty * ty * (3 - 2 * ty);
            float G(int a, int b) => SmoothNoise.At(a % f, b % f, seed);
            return (G(xi, yi) * (1 - tx) + G(xi + 1, yi) * tx) * (1 - ty) + (G(xi, yi + 1) * (1 - tx) + G(xi + 1, yi + 1) * tx) * ty;
        }
        return 0.5f * N(x, y, 8, 1) + 0.32f * N(x, y, 16, 2) + 0.18f * N(x, y, 32, 3);
    }

    /// <summary>Puts heat into a cell (the hotter wins) and pushes the air there.</summary>
    public void Feed(int x, int y, float heat, float up = 0, float side = 0)
    {
        if (x < 1 || y < 1 || x >= W - 1 || y >= H - 1) return;
        var i = y * W + x;
        if (heat > _heat[i]) _heat[i] += (heat - _heat[i]) * 0.5f;
        _v[i] -= up * H;
        _gas[i] = heat;
        _strand[i] = x / (float)H;
        _u[i] += side * H;
    }

    public void Step(float dt)
    {
        _time += dt;
        Forces(dt);
        Project();
        Advect(dt);
    }

    private void Forces(float dt)
    {
        int w = W, h = H;
        for (var y = 1; y < h - 1; y++)
        for (var x = 1; x < w - 1; x++)
        {
            var i = y * w + x;
            _curl[i] = (_v[i + 1] - _v[i - 1] - _u[i + w] + _u[i - w]) * 0.5f;
        }
        var buoyancy = 5.2f * h * dt;
        var swirl = 11f * dt;
        for (var y = 1; y < h - 1; y++)
        {
            // Towards the sides and the top the air is calm.
            for (var x = 1; x < w - 1; x++)
            {
                var i = y * w + x;
                var gx = MathF.Abs(_curl[i + 1]) - MathF.Abs(_curl[i - 1]);
                var gy = MathF.Abs(_curl[i + w]) - MathF.Abs(_curl[i - w]);
                var len = MathF.Sqrt(gx * gx + gy * gy) + 1e-3f;
                _u[i] += gy / len * _curl[i] * swirl + Wind * h * dt * _heat[i];
                _v[i] += -gx / len * _curl[i] * swirl - MathF.Min(_heat[i], 1.4f) * buoyancy;
            }
        }
    }

    private void Project()
    {
        int w = W, h = H;
        for (var y = 0; y < h; y++)
        {
            _u[y * w] = _u[y * w + w - 1] = 0;
            _u[y * w + 1] = MathF.Max(0, _u[y * w + 1]);
            _u[y * w + w - 2] = MathF.Min(0, _u[y * w + w - 2]);
        }
        for (var x = 0; x < w; x++)
        {
            _v[(h - 1) * w + x] = 0;
            _v[x] = _v[w + x]; // open at the top
            _u[x] = _u[w + x];
        }
        for (var y = 1; y < h - 1; y++)
        for (var x = 1; x < w - 1; x++)
        {
            var i = y * w + x;
            // Burning gas expands: that keeps a wide fire wide instead of drawing it into one column.
            _div[i] = (_u[i + 1] - _u[i - 1] + _v[i + w] - _v[i - w]) * 0.5f - _gas[i] * Expansion;
        }
        Array.Clear(_gas);
        var quarter = new Vector<float>(0.25f);
        for (var s = 0; s < Sweeps; s++)
        {
            for (var y = 1; y < h - 1; y++)
            {
                var i = y * w + 1;
                var end = y * w + w - 1;
                for (; i <= end - Vector<float>.Count; i += Vector<float>.Count)
                    ((new Vector<float>(_p, i - 1) + new Vector<float>(_p, i + 1) + new Vector<float>(_p, i - w) + new Vector<float>(_p, i + w)
                      - new Vector<float>(_div, i)) * quarter).CopyTo(_p2, i);
                for (; i < end; i++) _p2[i] = (_p[i - 1] + _p[i + 1] + _p[i - w] + _p[i + w] - _div[i]) * 0.25f;
                _p2[y * w] = _p2[y * w + 1];
                _p2[y * w + w - 1] = _p2[y * w + w - 2];
            }
            Array.Copy(_p2, (h - 2) * w, _p2, (h - 1) * w, w);
            Array.Clear(_p2, 0, w);
            (_p, _p2) = (_p2, _p);
        }
        for (var y = 1; y < h - 1; y++)
        for (var x = 1; x < w - 1; x++)
        {
            var i = y * w + x;
            _u[i] -= (_p[i + 1] - _p[i - 1]) * 0.5f;
            _v[i] -= (_p[i + w] - _p[i - w]) * 0.5f;
        }
    }

    private void Advect(float dt)
    {
        int w = W, h = H;
        var keep = MathF.Exp(-dt * 0.9f);
        var grain = NoiseSize / (h * 1.15f);
        var scroll = _time * 1.25f * NoiseSize;
        Parallel.For(0, (h + 15) / 16, part =>
        {
            for (var y = Math.Max(1, part * 16); y < Math.Min(h - 1, part * 16 + 16); y++)
            for (var x = 1; x < w - 1; x++)
            {
                var i = y * w + x;
                var px = Math.Clamp(x - _u[i] * dt, 0.5f, w - 1.5f);
                var py = Math.Clamp(y - _v[i] * dt, 0.5f, h - 1.5f);
                int xi = (int)px, yi = (int)py;
                float fx = px - xi, fy = py - yi;
                var k = yi * w + xi;
                float a = (1 - fx) * (1 - fy), b = fx * (1 - fy), c = (1 - fx) * fy, d = fx * fy;
                _u2[i] = (_u[k] * a + _u[k + 1] * b + _u[k + w] * c + _u[k + w + 1] * d) * keep;
                _v2[i] = (_v[k] * a + _v[k + 1] * b + _v[k + w] * c + _v[k + w + 1] * d) * keep;
                var t = _heat[k] * a + _heat[k + 1] * b + _heat[k + w] * c + _heat[k + w + 1] * d;
                // Uneven cooling that rises with the flame tears it into tongues.
                var n = _noise[((int)(y * grain + scroll) & (NoiseSize - 1)) * NoiseSize + ((int)(x * grain) & (NoiseSize - 1))];
                var loss = Cooling * (0.45f + 6.5f * MathF.Max(0, n - 0.38f) + 0.7f * t * t);
                _heat2[i] = MathF.Max(0, t - loss * dt);
                _strand2[i] = _strand[k] * a + _strand[k + 1] * b + _strand[k + w] * c + _strand[k + w + 1] * d;
            }
        });
        (_u, _u2) = (_u2, _u);
        (_v, _v2) = (_v2, _v);
        (_heat, _heat2) = (_heat2, _heat);
        (_strand, _strand2) = (_strand2, _strand);
    }

    /// <summary>The air's speed at a place (cells per second).</summary>
    public (float X, float Y) Air(float x, float y)
    {
        var i = Math.Clamp((int)y, 1, H - 2) * W + Math.Clamp((int)x, 1, W - 2);
        return (_u[i], _v[i]);
    }
}
