namespace CanvasManagement.Extension.HouseView;

/// <summary>
///     Straightens the barrel distortion of a wide-angle camera. A wide lens squeezes the edges towards the
///     centre, so straight lines bow outwards. For each pixel of the straight picture the table holds where it
///     lies in the camera picture (division model: a point at distance r from the centre, in half-widths,
///     was recorded at r / (1 + k·r²)), with bilinear weights. Straightening pushes the edges out, so the
///     picture is scaled back as far as possible without black corners. Built once per size and strength;
///     applying it is a lookup per pixel.
/// </summary>
internal sealed class LensMap
{
    private readonly int _width;
    private readonly int _height;
    private readonly int[] _offset;   // byte offset of the top-left source pixel, -1 outside
    private readonly byte[] _fx;
    private readonly byte[] _fy;

    private LensMap(int width, int height, double k)
    {
        _width = width;
        _height = height;
        K = k;
        var n = width * height;
        _offset = new int[n];
        _fx = new byte[n];
        _fy = new byte[n];

        var cx = (width - 1) / 2.0;
        var cy = (height - 1) / 2.0;
        var half = width / 2.0;
        var aspect = height / (double)width;
        Zoom = FillZoom(k, aspect);
        var stride = width * 4;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var (sx, sy) = Source(x, y, cx, cy, half, k, Zoom);
            var i = y * width + x;
            var x0 = (int)Math.Floor(sx);
            var y0 = (int)Math.Floor(sy);
            if (x0 < 0 || y0 < 0 || x0 >= width - 1 || y0 >= height - 1)
            {
                // The last row and column: clamp instead of losing the edge pixel.
                x0 = Math.Clamp(x0, 0, width - 2);
                y0 = Math.Clamp(y0, 0, height - 2);
                if (sx < -0.5 || sy < -0.5 || sx > width - 0.5 || sy > height - 0.5)
                {
                    _offset[i] = -1;
                    continue;
                }
                sx = Math.Clamp(sx, x0, x0 + 1);
                sy = Math.Clamp(sy, y0, y0 + 1);
            }
            _offset[i] = y0 * stride + x0 * 4;
            _fx[i] = (byte)Math.Round((sx - x0) * 255);
            _fy[i] = (byte)Math.Round((sy - y0) * 255);
        }
    }

    public double K { get; }

    /// <summary>How far the straight picture is scaled back to show more of the camera picture (≥ 1).</summary>
    public double Zoom { get; }

    /// <summary>Strength 0–100 as on the parameter; 0 needs no map.</summary>
    public static double StrengthToK(int strength) => Math.Clamp(strength, 0, 100) / 100.0 * 0.5;

    public static LensMap? For(int width, int height, int strength)
    {
        var k = StrengthToK(strength);
        return k <= 0 ? null : new LensMap(width, height, k);
    }

    public bool Fits(int width, int height, double k) => width == _width && height == _height && k == K;

    internal static (double X, double Y) Source(double x, double y, double cx, double cy, double half, double k,
        double zoom)
    {
        var px = (x - cx) / half * zoom;
        var py = (y - cy) / half * zoom;
        var f = 1 / (1 + k * (px * px + py * py));
        return (cx + px * f * half, cy + py * f * half);
    }

    /// <summary>
    ///     The largest scale (≥ 1) at which every edge of the straight picture still comes from inside the
    ///     camera picture, so nothing black shows. The middles of the top and bottom edge run out first: a point
    ///     there at height a·z comes from a·z / (1 + k·a²·z²), which must stay within a (the left and right
    ///     middles and the corners are pulled in further). <paramref name="aspect" /> is height / width.
    /// </summary>
    internal static double FillZoom(double k, double aspect)
    {
        if (k <= 0) return 1;
        var q = k * aspect * aspect;
        // z / (1 + q·z²) = 1  →  q·z² − z + 1 = 0; the smaller root is the limit. Without a root the edge
        // never leaves the picture; 3 keeps the zoom sensible.
        var disc = 1 - 4 * q;
        if (disc < 0) return 3;
        var z = (1 - Math.Sqrt(disc)) / (2 * q);
        return Math.Clamp(z, 1, 3);
    }

    /// <summary>Straightens a BGRA frame from <paramref name="src" /> into <paramref name="dst" />.</summary>
    public unsafe void Apply(byte[] src, byte[] dst)
    {
        var n = _width * _height;
        var stride = _width * 4;
        fixed (byte* s = src, d = dst)
        fixed (int* off = _offset)
        fixed (byte* fxs = _fx, fys = _fy)
        {
            for (var i = 0; i < n; i++)
            {
                var o = off[i];
                var p = d + i * 4;
                if (o < 0)
                {
                    p[0] = 0;
                    p[1] = 0;
                    p[2] = 0;
                    p[3] = 255;
                    continue;
                }
                int fx = fxs[i], fy = fys[i];
                int w00 = (255 - fx) * (255 - fy), w10 = fx * (255 - fy), w01 = (255 - fx) * fy, w11 = fx * fy;
                var a = s + o;
                var b = a + 4;
                var c = a + stride;
                var e = c + 4;
                for (var ch = 0; ch < 3; ch++)
                    p[ch] = (byte)((a[ch] * w00 + b[ch] * w10 + c[ch] * w01 + e[ch] * w11 + 32512) / 65025);
                p[3] = 255;
            }
        }
    }
}
