using SkiaSharp;

namespace CanvasManagement.Extension.HouseView;

/// <summary>
///     A plane-to-plane mapping (3×3, last entry 1) found from point pairs. Two cameras that hang close
///     together (the carport pair) are related by one for the whole picture; two further apart (the terrace
///     pair) by one for the ground they both see.
/// </summary>
internal sealed class Homography
{
    private readonly double[] _h;

    private Homography(double[] h) => _h = h;

    public double this[int i] => _h[i];

    public (double X, double Y) Map(double x, double y)
    {
        var w = _h[6] * x + _h[7] * y + _h[8];
        return ((_h[0] * x + _h[1] * y + _h[2]) / w, (_h[3] * x + _h[4] * y + _h[5]) / w);
    }

    public SKMatrix ToMatrix() => new((float)_h[0], (float)_h[1], (float)_h[2], (float)_h[3], (float)_h[4],
        (float)_h[5], (float)_h[6], (float)_h[7], (float)_h[8]);

    public Homography? Invert()
    {
        var h = _h;
        var a = h[4] * h[8] - h[5] * h[7];
        var b = h[5] * h[6] - h[3] * h[8];
        var c = h[3] * h[7] - h[4] * h[6];
        var det = h[0] * a + h[1] * b + h[2] * c;
        if (Math.Abs(det) < 1e-12) return null;
        var inv = new[]
        {
            a, h[2] * h[7] - h[1] * h[8], h[1] * h[5] - h[2] * h[4],
            b, h[0] * h[8] - h[2] * h[6], h[2] * h[3] - h[0] * h[5],
            c, h[1] * h[6] - h[0] * h[7], h[0] * h[4] - h[1] * h[3]
        };
        for (var i = 0; i < 9; i++) inv[i] /= det;
        return Normalised(inv);
    }

    /// <summary>
    ///     The mapping that takes each <c>From</c> to its <c>To</c>, least squares over all pairs (at least 4,
    ///     no three of the first four on one line). Points are normalised first so the sums stay well conditioned.
    /// </summary>
    public static Homography? Solve(IReadOnlyList<(SKPoint From, SKPoint To)> pairs)
    {
        if (pairs.Count < 4) return null;
        var (tf, from) = Normalise(pairs.Select(p => p.From).ToList());
        var (tt, to) = Normalise(pairs.Select(p => p.To).ToList());

        // h = (h0..h7), h8 = 1:  X·(h6 x + h7 y + 1) = h0 x + h1 y + h2, same for Y.
        var ata = new double[8, 8];
        var atb = new double[8];
        for (var i = 0; i < from.Count; i++)
        {
            var (x, y) = from[i];
            var (u, v) = to[i];
            double[] r1 = [x, y, 1, 0, 0, 0, -x * u, -y * u];
            double[] r2 = [0, 0, 0, x, y, 1, -x * v, -y * v];
            Accumulate(ata, atb, r1, u);
            Accumulate(ata, atb, r2, v);
        }
        var sol = SolveLinear(ata, atb);
        if (sol == null) return null;
        double[] hn = [sol[0], sol[1], sol[2], sol[3], sol[4], sol[5], sol[6], sol[7], 1];

        // Undo the normalisation: H = Tto⁻¹ · Hn · Tfrom.
        var h = Multiply(Multiply(InvertSimilarity(tt), hn), tf);
        return Math.Abs(h[8]) < 1e-12 ? null : Normalised(h);
    }

    private static Homography Normalised(double[] h)
    {
        var s = h[8];
        return new Homography(h.Select(v => v / s).ToArray());
    }

    private static void Accumulate(double[,] ata, double[] atb, double[] row, double rhs)
    {
        for (var i = 0; i < 8; i++)
        {
            atb[i] += row[i] * rhs;
            for (var j = 0; j < 8; j++) ata[i, j] += row[i] * row[j];
        }
    }

    /// <summary>Gaussian elimination with partial pivoting; null when the points do not pin a mapping down.</summary>
    private static double[]? SolveLinear(double[,] a, double[] b)
    {
        const int n = 8;
        var m = new double[n, n + 1];
        for (var i = 0; i < n; i++)
        {
            for (var j = 0; j < n; j++) m[i, j] = a[i, j];
            m[i, n] = b[i];
        }
        for (var c = 0; c < n; c++)
        {
            var p = c;
            for (var r = c + 1; r < n; r++)
                if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
            if (Math.Abs(m[p, c]) < 1e-10) return null;
            if (p != c)
                for (var j = 0; j <= n; j++) (m[c, j], m[p, j]) = (m[p, j], m[c, j]);
            for (var r = 0; r < n; r++)
            {
                if (r == c) continue;
                var f = m[r, c] / m[c, c];
                if (f == 0) continue;
                for (var j = c; j <= n; j++) m[r, j] -= f * m[c, j];
            }
        }
        var x = new double[n];
        for (var i = 0; i < n; i++) x[i] = m[i, n] / m[i, i];
        return x;
    }

    /// <summary>Centroid to the origin, mean distance √2.</summary>
    private static (double[] T, List<(double X, double Y)> Points) Normalise(List<SKPoint> pts)
    {
        double cx = pts.Average(p => p.X), cy = pts.Average(p => p.Y);
        var d = pts.Average(p => Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy)));
        var s = d > 1e-9 ? Math.Sqrt(2) / d : 1;
        double[] t = [s, 0, -s * cx, 0, s, -s * cy, 0, 0, 1];
        return (t, pts.Select(p => (s * (p.X - cx), s * (p.Y - cy))).ToList());
    }

    private static double[] InvertSimilarity(double[] t)
    {
        var s = t[0];
        return [1 / s, 0, -t[2] / s, 0, 1 / s, -t[5] / s, 0, 0, 1];
    }

    private static double[] Multiply(double[] a, double[] b)
    {
        var r = new double[9];
        for (var i = 0; i < 3; i++)
        for (var j = 0; j < 3; j++)
            r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        return r;
    }
}
