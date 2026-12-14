using System.Numerics;
using System.Runtime.InteropServices;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>
///     The night sky as a camera with a long exposure sees it. Light is added up without a limit, the tracks of
///     the stars fade slowly, bright places shine over their surroundings and light up the smoke, and only the
///     last step makes colours of it: what is far too bright turns white, as on a photo.
/// </summary>
internal sealed class LightField : IDisposable
{
    private const int Cell = 4;
    private static readonly byte[] Film = MakeFilm();

    // Three layers of red, green and blue: tracks of coloured stars, glowing embers, and what shines right now.
    private readonly float[][] _tracks, _embers, _now, _front;
    private readonly float[][] _near, _far;
    private readonly float[] _spare;
    private readonly int _cw, _ch;
    private readonly SKBitmap _picture;
    private readonly SKPaint _paint = new();
    private float[] _smoke, _smoke2;
    private float _time, _exposure = 1, _veil;
    private SKRect _veiled;

    public LightField(int width, int height)
    {
        W = width;
        H = height;
        float[][] Planes(int n) => [new float[n], new float[n], new float[n]];
        _tracks = Planes(W * H);
        _embers = Planes(W * H);
        _now = Planes(W * H);
        _front = Planes(W * H);
        _cw = W / Cell + 2;
        _ch = H / Cell + 2;
        _near = Planes(_cw * _ch);
        _far = Planes(_cw * _ch);
        _spare = new float[_cw * _ch];
        _smoke = new float[_cw * _ch];
        _smoke2 = new float[_cw * _ch];
        _picture = new SKBitmap(new SKImageInfo(W, H, SKColorType.Bgra8888, SKAlphaType.Premul));
    }

    public int W { get; }
    public int H { get; }

    /// <summary>How much smoke is seen, 0..1.</summary>
    public float Smoke { get; set; } = 0.5f;

    /// <summary>Drift of the smoke, pixels per second.</summary>
    public float Wind { get; set; }

    /// <summary>The light in the sky on average; it falls on what stands below.</summary>
    public Vector3 GroundLight { get; private set; }

    /// <summary>Light to the brightness of a photo: soft in the highlights, and encoded for a screen.</summary>
    private static byte[] MakeFilm()
    {
        var film = new byte[4096];
        for (var i = 0; i < film.Length; i++)
        {
            var v = i / 4095f;
            v = v * v * 16; // the table is fine where it is dark
            film[i] = (byte)(255 * MathF.Pow(1 - MathF.Exp(-v * 1.15f), 1 / 1.9f) + 0.4f);
        }
        return film;
    }

    #region Adding light

    /// <summary>A track that fades without changing its colour.</summary>
    public void Track(float x0, float y0, float x1, float y1, Vector3 light) => Line(_tracks, x0, y0, x1, y1, light);

    /// <summary>A track of glowing metal or coal: it turns orange, then red, and lasts longer.</summary>
    public void Ember(float x0, float y0, float x1, float y1, Vector3 light) => Line(_embers, x0, y0, x1, y1, light);

    /// <summary>A light for this frame only. <paramref name="size"/>: 0 is one pixel, more spreads it.</summary>
    public void Dot(float x, float y, Vector3 light, float size = 0) => Dot(_now, x, y, light, size);

    /// <summary>The same for writing: <see cref="Veil"/> does not darken it.</summary>
    public void Sign(float x, float y, Vector3 light, float size = 0) => Dot(_front, x, y, light, size);

    /// <summary>Less light behind something that has to be read, 0..1. For this frame.</summary>
    public void Veil(SKRect around, float strength)
    {
        _veiled = _veil > 0 ? SKRect.Union(_veiled, around) : around;
        _veil = MathF.Max(_veil, strength);
    }

    private void Dot(float[][] to, float x, float y, Vector3 light, float size)
    {
        if (size <= 0.3f)
        {
            Add(to, x, y, light);
            return;
        }
        var r = (int)MathF.Ceiling(size * 2);
        int cx = (int)MathF.Floor(x), cy = (int)MathF.Floor(y);
        for (var py = Math.Max(0, cy - r); py <= Math.Min(H - 1, cy + r); py++)
        for (var px = Math.Max(0, cx - r); px <= Math.Min(W - 1, cx + r); px++)
        {
            float dx = px + 0.5f - x, dy = py + 0.5f - y;
            var g = MathF.Exp(-(dx * dx + dy * dy) / (size * size));
            if (g < 0.02f) continue;
            var i = py * W + px;
            to[0][i] += light.X * g;
            to[1][i] += light.Y * g;
            to[2][i] += light.Z * g;
        }
    }

    /// <summary>A puff of smoke.</summary>
    public void Puff(float x, float y, float radius, float density)
    {
        float cx = x / Cell, cy = y / Cell, r = MathF.Max(1, radius / Cell);
        for (var gy = Math.Max(1, (int)(cy - r * 1.5f)); gy <= Math.Min(_ch - 2, (int)(cy + r * 1.5f)); gy++)
        for (var gx = Math.Max(1, (int)(cx - r * 1.5f)); gx <= Math.Min(_cw - 2, (int)(cx + r * 1.5f)); gx++)
        {
            float dx = (gx - cx) / r, dy = (gy - cy) / r;
            var i = gy * _cw + gx;
            _smoke[i] = MathF.Min(1.6f, _smoke[i] + density * MathF.Exp(-(dx * dx + dy * dy) * 1.6f));
        }
    }

    private void Line(float[][] to, float x0, float y0, float x1, float y1, Vector3 light)
    {
        float dx = x1 - x0, dy = y1 - y0;
        var len = MathF.Sqrt(dx * dx + dy * dy);
        // A star that hardly moves must not pile up light in one place.
        if (len < 0.8f)
        {
            Add(to, x1, y1, light * (len / 0.8f));
            return;
        }
        var n = Math.Min(400, (int)MathF.Ceiling(len / 0.8f));
        light *= len / 0.8f / n;
        for (var i = 1; i <= n; i++)
        {
            var t = i / (float)n;
            Add(to, x0 + dx * t, y0 + dy * t, light);
        }
    }

    /// <summary>Spread over the four nearest pixels, so movement is smooth.</summary>
    private void Add(float[][] to, float x, float y, Vector3 light)
    {
        x -= 0.5f;
        y -= 0.5f;
        if (!(x >= 0 && y >= 0 && x < W - 1 && y < H - 1)) return;
        int xi = (int)x, yi = (int)y;
        float fx = x - xi, fy = y - yi;
        var i = yi * W + xi;
        float a = (1 - fx) * (1 - fy), b = fx * (1 - fy), c = (1 - fx) * fy, d = fx * fy;
        var p = to[0];
        p[i] += light.X * a; p[i + 1] += light.X * b; p[i + W] += light.X * c; p[i + W + 1] += light.X * d;
        p = to[1];
        p[i] += light.Y * a; p[i + 1] += light.Y * b; p[i + W] += light.Y * c; p[i + W + 1] += light.Y * d;
        p = to[2];
        p[i] += light.Z * a; p[i + 1] += light.Z * b; p[i + W] += light.Z * c; p[i + W + 1] += light.Z * d;
    }

    #endregion

    /// <summary>Time passes: tracks fade, smoke drifts. Before the light of the new frame is added.</summary>
    public void Fade(float dt)
    {
        _time += dt;
        var t = MathF.Exp(-dt / 0.34f);
        foreach (var p in _tracks) Scale(p, t, 0.02f * dt);
        Scale(_embers[0], MathF.Exp(-dt / 0.62f), 0.03f * dt);
        Scale(_embers[1], MathF.Exp(-dt / 0.43f), 0.03f * dt);
        Scale(_embers[2], MathF.Exp(-dt / 0.26f), 0.03f * dt);
        foreach (var p in _now) Array.Clear(p);
        foreach (var p in _front) Array.Clear(p);
        _veil = 0;
        // As a camera does, only slower: a sky full of light gets a shorter exposure.
        var all = (GroundLight.X + GroundLight.Y + GroundLight.Z) / 3;
        _exposure += (1 / (1 + 1.3f * MathF.Max(0, all - 0.12f)) - _exposure) * (1 - MathF.Exp(-dt * 3));
        Drift(dt);
    }

    private static void Scale(float[] p, float by, float less)
    {
        var v = new Vector<float>(less);
        var i = 0;
        for (; i <= p.Length - Vector<float>.Count; i += Vector<float>.Count)
            Vector.Max(Vector<float>.Zero, new Vector<float>(p, i) * by - v).CopyTo(p, i);
        for (; i < p.Length; i++) p[i] = MathF.Max(0, p[i] * by - less);
    }

    private void Drift(float dt)
    {
        var keep = MathF.Exp(-dt / 5.5f);
        var wind = Wind / Cell;
        for (var y = 1; y < _ch - 1; y++)
        for (var x = 1; x < _cw - 1; x++)
        {
            // Slow whirls, different at every height.
            var u = wind + (SmoothNoise.At(x * 0.12f, y * 0.16f + _time * 0.1f, 5) - 0.5f) * 3.4f;
            var v = -0.5f + (SmoothNoise.At(x * 0.14f + 40, y * 0.14f - _time * 0.1f, 6) - 0.5f) * 2.6f;
            var px = Math.Clamp(x - u * dt, 0, _cw - 1.01f);
            var py = Math.Clamp(y - v * dt, 0, _ch - 1.01f);
            int xi = (int)px, yi = (int)py;
            float fx = px - xi, fy = py - yi;
            var i = yi * _cw + xi;
            _smoke2[y * _cw + x] = ((_smoke[i] * (1 - fx) + _smoke[i + 1] * fx) * (1 - fy) + (_smoke[i + _cw] * (1 - fx) + _smoke[i + _cw + 1] * fx) * fy) * keep;
        }
        (_smoke, _smoke2) = (_smoke2, _smoke);
    }

    /// <summary>All light of this frame is there: shine, smoke, film.</summary>
    /// <param name="background">What is behind the light; transparent lets the canvas below through.</param>
    public unsafe SKBitmap Develop(SKColor background)
    {
        for (var c = 0; c < 3; c++)
        {
            var sum = _now[c];
            float[] a = _tracks[c], b = _embers[c];
            var i = 0;
            for (; i <= sum.Length - Vector<float>.Count; i += Vector<float>.Count)
                (new Vector<float>(sum, i) + new Vector<float>(a, i) + new Vector<float>(b, i)).CopyTo(sum, i);
            for (; i < sum.Length; i++) sum[i] += a[i] + b[i];
            if (_veil > 0) Dim(sum);
            var front = _front[c];
            var exposure = _exposure;
            for (i = 0; i <= sum.Length - Vector<float>.Count; i += Vector<float>.Count)
                (new Vector<float>(sum, i) * exposure + new Vector<float>(front, i)).CopyTo(sum, i);
            for (; i < sum.Length; i++) sum[i] = sum[i] * exposure + front[i];
            Shine(sum, _near[c], _far[c]);
        }
        Vector3 ground = default;
        for (var x = 0; x < _cw; x++)
        {
            var i = (_ch / 2) * _cw + x;
            ground += new Vector3(_far[0][i], _far[1][i], _far[2][i]);
        }
        GroundLight = ground / _cw;

        // Shine and smoke together, still coarse; both are soft anyway.
        for (var y = 0; y < _ch; y++)
        for (var x = 0; x < _cw; x++)
        {
            var i = y * _cw + x;
            var s = _smoke[i];
            if (s > 0.01f && Smoke > 0)
                s *= Smoke * 7.5f * (0.25f + 1.5f * SmoothNoise.Fbm(x * 0.21f - _time * 0.05f, y * 0.24f + _time * 0.04f, 3, 11));
            else s = 0;
            for (var c = 0; c < 3; c++) _near[c][i] = _near[c][i] * 0.28f + _far[c][i] * (0.16f + s);
        }

        var to = (uint*)_picture.GetPixels();
        var film = Film;
        var solid = background.Alpha == 255;
        var over = background.Alpha > 0 && (background.Red | background.Green | background.Blue) > 0;
        Parallel.For(0, (H + 31) / 32, part =>
        {
            float[] r = _now[0], g = _now[1], b = _now[2], sr = _near[0], sg = _near[1], sb = _near[2];
            for (var y = part * 32; y < Math.Min(H, part * 32 + 32); y++)
            {
                var gy = (y + 0.5f) / Cell;
                var yi = (int)gy;
                var fy = gy - yi;
                for (var x = 0; x < W; x++)
                {
                    var gx = (x + 0.5f) / Cell;
                    var xi = (int)gx;
                    var fx = gx - xi;
                    var k = yi * _cw + xi;
                    float p = (1 - fx) * (1 - fy), q = fx * (1 - fy), s = (1 - fx) * fy, t = fx * fy;
                    var i = y * W + x;
                    var lr = r[i] + sr[k] * p + sr[k + 1] * q + sr[k + _cw] * s + sr[k + _cw + 1] * t;
                    var lg = g[i] + sg[k] * p + sg[k + 1] * q + sg[k + _cw] * s + sg[k + _cw + 1] * t;
                    var lb = b[i] + sb[k] * p + sb[k + 1] * q + sb[k + _cw] * s + sb[k + _cw + 1] * t;
                    // Too much light reaches all three colours of the film.
                    var spill = MathF.Max(0, lr + lg + lb - 4.5f) * 0.12f;
                    uint R = Shade(film, lr + spill), G = Shade(film, lg + spill), B = Shade(film, lb + spill);
                    var alpha = solid ? 255u : Math.Max(Math.Max(R, G), Math.Max(B, background.Alpha));
                    if (over)
                    {
                        // Light in front of a lit background: never darker than either.
                        uint On(uint light, uint back) => Math.Min(alpha, light + back * background.Alpha / 255 * (255 - light) / 255);
                        R = On(R, background.Red);
                        G = On(G, background.Green);
                        B = On(B, background.Blue);
                    }
                    to[i] = alpha << 24 | R << 16 | G << 8 | B;
                }
            }
        });
        _picture.NotifyPixelsChanged();
        return _picture;
    }

    private void Dim(float[] light)
    {
        // Soft at the edge, so nobody sees a frame.
        var soft = H * 0.16f;
        for (var y = 0; y < H; y++)
        {
            var dy = MathF.Max(0, MathF.Max(_veiled.Top - y, y - _veiled.Bottom)) / soft;
            if (dy >= 1) continue;
            for (var x = 0; x < W; x++)
            {
                var dx = MathF.Max(0, MathF.Max(_veiled.Left - x, x - _veiled.Right)) / soft;
                var d = dx * dx + dy * dy;
                if (d < 1) light[y * W + x] *= 1 - _veil * (1 - d) * (1 - d);
            }
        }
    }

    private static uint Shade(byte[] film, float light) => film[(int)(MathF.Sqrt(MathF.Min(light, 16) * (1 / 16f)) * 4095)];

    /// <summary>The light as it spreads in lens and air: a narrow and a wide glow on a coarse grid.</summary>
    private void Shine(float[] light, float[] near, float[] far)
    {
        for (var y = 0; y < _ch; y++)
        for (var x = 0; x < _cw; x++)
        {
            int x0 = x * Cell - Cell / 2, y0 = y * Cell - Cell / 2;
            float sum = 0;
            for (var py = Math.Max(0, y0); py < Math.Min(H, y0 + Cell); py++)
            for (var px = Math.Max(0, x0); px < Math.Min(W, x0 + Cell); px++)
                sum += light[py * W + px];
            near[y * _cw + x] = sum / (Cell * Cell);
        }
        // Several boxes over each other are as good as round.
        Blur(near, near, 1);
        Blur(near, near, 1);
        Blur(near, far, Math.Max(1, _ch / 14));
        Blur(far, far, Math.Max(1, _ch / 11));
        Blur(far, far, Math.Max(1, _ch / 9));
    }

    /// <summary>A box over 2r + 1 cells, both ways.</summary>
    private void Blur(float[] from, float[] to, int r)
    {
        var by = 1f / (2 * r + 1);
        for (var y = 0; y < _ch; y++)
        {
            float sum = 0;
            var row = y * _cw;
            for (var x = 0; x < Math.Min(_cw, r); x++) sum += from[row + x];
            for (var x = 0; x < _cw; x++)
            {
                if (x + r < _cw) sum += from[row + x + r];
                if (x - r - 1 >= 0) sum -= from[row + x - r - 1];
                _spare[row + x] = sum * by;
            }
        }
        for (var x = 0; x < _cw; x++)
        {
            float sum = 0;
            for (var y = 0; y < Math.Min(_ch, r); y++) sum += _spare[y * _cw + x];
            for (var y = 0; y < _ch; y++)
            {
                if (y + r < _ch) sum += _spare[(y + r) * _cw + x];
                if (y - r - 1 >= 0) sum -= _spare[(y - r - 1) * _cw + x];
                to[y * _cw + x] = MathF.Max(0, sum * by);
            }
        }
    }

    /// <summary>
    ///     Makes a lake of everything below <paramref name="horizon"/>: the sky upside down, pulled apart by
    ///     the waves and darker than the sky itself.
    /// </summary>
    public unsafe void Mirror(int horizon)
    {
        var px = (uint*)_picture.GetPixels();
        for (var y = horizon; y < H; y++)
        {
            var d = y - horizon;
            var near = d / (float)Math.Max(1, H - horizon);
            for (var x = 0; x < W; x++)
            {
                // Waves get larger towards the viewer.
                var wave = SmoothNoise.At(x * (0.16f - 0.09f * near), d * (1.1f - 0.5f * near) - _time * 2.2f, _time * 0.9f, 8) - 0.5f;
                var sx = Math.Clamp(x + (int)(wave * (2 + 9 * near)), 0, W - 1);
                var up = horizon - 1 - (int)(d * 1.5f + wave * (3 + 16 * near));
                uint r = 0, g = 0, b = 0;
                for (var k = 0; k < 4; k++)
                {
                    var c = px[Math.Clamp(up - k * 2, 0, horizon - 1) * W + sx];
                    r += c >> 16 & 255;
                    g += c >> 8 & 255;
                    b += c & 255;
                }
                // Over four pixels, and what the water takes; a little blue stays.
                r = (uint)(r * 0.145f);
                g = (uint)(g * 0.155f);
                b = (uint)(b * 0.17f) + 3;
                px[y * W + x] = 0xFF000000u | r << 16 | g << 8 | Math.Min(255, b);
            }
        }
        _picture.NotifyPixelsChanged();
    }

    public void Draw(SKCanvas canvas) => canvas.DrawBitmap(_picture, 0, 0, _paint);

    public void Dispose()
    {
        _picture.Dispose();
        _paint.Dispose();
    }
}
