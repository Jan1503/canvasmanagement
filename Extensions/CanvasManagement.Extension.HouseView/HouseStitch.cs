using System.Globalization;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HouseView;

/// <summary>
///     Two neighbouring cameras joined into one picture without a gap. The points are set on the extension's
///     setup page (Web/setup.html): the same spot clicked in both pictures, at least four times.
/// </summary>
public class HouseStitch
{
    [ExtensionParameter("Enabled", "Join these two cameras", DefaultValue = true, Order = 1)]
    public bool Enabled { get; set; } = true;

    [ExtensionParameter("Left", "Name of the left camera", DefaultValue = "", Order = 2)]
    public string Left { get; set; } = "";

    [ExtensionParameter("Right", "Name of the right camera", DefaultValue = "", Order = 3)]
    public string Right { get; set; } = "";

    [ExtensionParameter("Points",
        "Matching points, set with the Set up button: \"lx ly rx ry; ...\" as fractions of the straightened picture",
        DefaultValue = "", Order = 4)]
    public string Points { get; set; } = "";

    [ExtensionParameter("Seam", "Where in the overlap the pictures meet (0 = left edge, 100 = right edge)",
        DefaultValue = 50, MinValue = 0, MaxValue = 100, Unit = "%", Order = 5)]
    public int Seam { get; set; } = 50;

    [ExtensionParameter("Feather", "Width of the soft blend at the seam, in % of a picture's width",
        DefaultValue = 6, MinValue = 0, MaxValue = 30, Unit = "%", Order = 6)]
    public int Feather { get; set; } = 6;

    internal static List<(SKPoint Left, SKPoint Right)> ParsePoints(string text)
    {
        var list = new List<(SKPoint, SKPoint)>();
        foreach (var part in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var n = part.Split([' ', ',', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (n.Length != 4) continue;
            var v = new float[4];
            var ok = true;
            for (var i = 0; i < 4; i++)
                ok &= float.TryParse(n[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]);
            if (ok) list.Add((new SKPoint(v[0], v[1]), new SKPoint(v[2], v[3])));
        }
        return list;
    }

    internal static string FormatPoints(IEnumerable<(SKPoint Left, SKPoint Right)> points) =>
        string.Join("; ", points.Select(p => string.Create(CultureInfo.InvariantCulture,
            $"{p.Left.X:0.####} {p.Left.Y:0.####} {p.Right.X:0.####} {p.Right.Y:0.####}")));
}

/// <summary>
///     Where the joined picture lies, in the left camera's pixels: the left camera as it is, the right one
///     drawn through <see cref="RightToLeft" /> beyond the seam, a soft blend <see cref="Feather" /> wide.
/// </summary>
internal sealed class StitchLayout
{
    public required Homography RightToLeft { get; init; }
    public required SKRect Out { get; init; }
    public required SKRect LeftCrop { get; init; }
    public required SKRect RightCrop { get; init; }
    public required float SeamX { get; init; }
    public required float Feather { get; init; }

    public static StitchLayout? Build(HouseStitch stitch, HouseCamera left, HouseCamera right, int w, int h,
        out string error)
    {
        var pts = HouseStitch.ParsePoints(stitch.Points);
        if (pts.Count < 4)
        {
            error = $"needs 4 or more point pairs ({pts.Count} set)";
            return null;
        }
        // Points on (nearly) one line, e.g. all along a house corner, leave the mapping free across the line:
        // it then stretches the picture wildly. Ask for spread-out points instead.
        if (Thinness(pts.Select(p => p.Left)) < 0.04f || Thinness(pts.Select(p => p.Right)) < 0.04f)
        {
            error = "the points lie almost on one line: spread them over the overlap, not only along one edge";
            return null;
        }
        var pairs = pts.Select(p => (new SKPoint(p.Right.X * w, p.Right.Y * h), new SKPoint(p.Left.X * w, p.Left.Y * h)))
            .ToList();
        var hm = Homography.Solve(pairs);
        if (hm == null)
        {
            error = "the points do not define a mapping (three on one line?)";
            return null;
        }

        var lc = left.CropRect(w, h);
        var rc = right.CropRect(w, h);
        var tl = hm.Map(rc.Left, rc.Top);
        var tr = hm.Map(rc.Right, rc.Top);
        var bl = hm.Map(rc.Left, rc.Bottom);
        var br = hm.Map(rc.Right, rc.Bottom);
        var corners = new[] { tl, tr, bl, br };
        // Each corner must land in front of the camera (positive w) and somewhere sensible.
        if (corners.Any(c => !double.IsFinite(c.X) || !double.IsFinite(c.Y) || Math.Abs(c.X) > w * 8 || Math.Abs(c.Y) > h * 8) ||
            !InFront(hm, rc))
        {
            error = "the points give an impossible mapping: check that each pair marks the same spot";
            return null;
        }

        var ovStart = (float)Math.Max(tl.X, bl.X);
        var ovEnd = lc.Right;
        if (ovEnd - ovStart < w * 0.02f)
        {
            error = "the pictures do not overlap: the right camera must continue the left one";
            return null;
        }

        var outRight = (float)Math.Min(tr.X, br.X);
        var top = (float)Math.Max(lc.Top, Math.Max(tl.Y, tr.Y));
        var bottom = (float)Math.Min(lc.Bottom, Math.Min(bl.Y, br.Y));
        // A tilted right camera would cut the joined picture very thin; then keep the left camera's height
        // and accept dark corners.
        if (bottom - top < lc.Height * 0.6f)
        {
            top = lc.Top;
            bottom = lc.Bottom;
        }
        if (outRight <= ovEnd)
        {
            error = "the right camera adds nothing to the left one";
            return null;
        }

        var feather = Math.Min(Math.Clamp(stitch.Feather, 0, 30) / 100f * w, ovEnd - ovStart);
        var seam = ovStart + (ovEnd - ovStart) * Math.Clamp(stitch.Seam, 0, 100) / 100f;
        seam = Math.Clamp(seam, ovStart + feather / 2, ovEnd - feather / 2);

        error = "";
        return new StitchLayout
        {
            RightToLeft = hm,
            Out = new SKRect(lc.Left, top, outRight, bottom),
            LeftCrop = lc,
            RightCrop = rc,
            SeamX = seam,
            Feather = feather
        };
    }

    /// <summary>
    ///     How wide the points spread in their thinnest direction (fractions of the picture): the square root
    ///     of the smaller eigenvalue of their covariance. Points on one line give about 0.
    /// </summary>
    internal static float Thinness(IEnumerable<SKPoint> points)
    {
        var list = points.ToList();
        if (list.Count < 2) return 0;
        double mx = list.Average(p => p.X), my = list.Average(p => p.Y);
        double sxx = 0, syy = 0, sxy = 0;
        foreach (var p in list)
        {
            sxx += (p.X - mx) * (p.X - mx);
            syy += (p.Y - my) * (p.Y - my);
            sxy += (p.X - mx) * (p.Y - my);
        }
        sxx /= list.Count;
        syy /= list.Count;
        sxy /= list.Count;
        var half = (sxx + syy) / 2;
        var root = Math.Sqrt(Math.Max(0, half * half - (sxx * syy - sxy * sxy)));
        return (float)Math.Sqrt(Math.Max(0, half - root));
    }

    private static bool InFront(Homography hm, SKRect rc)
    {
        foreach (var (x, y) in new[] { (rc.Left, rc.Top), (rc.Right, rc.Top), (rc.Left, rc.Bottom), (rc.Right, rc.Bottom) })
            if (hm[6] * x + hm[7] * y + hm[8] <= 0)
                return false;
        return true;
    }
}
