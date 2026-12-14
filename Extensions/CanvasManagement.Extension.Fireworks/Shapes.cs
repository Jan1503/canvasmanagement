using System.Numerics;
using SkiaSharp;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>A light in a figure or a letter. <paramref name="Along"/>: 0..1, when a pen that draws it gets there.</summary>
internal readonly record struct Place(float X, float Y, Vector3 Color, float Along);

/// <summary>What can stand in the sky: figures, and writing in single strokes as with a sparkler.</summary>
internal static class Shapes
{
    private static readonly Vector3 Red = new(1, 0.1f, 0.08f), Pink = new(1, 0.2f, 0.5f), Gold = new(1, 0.58f, 0.16f), Green = new(0.2f, 1, 0.22f), Blue = new(0.16f, 0.36f, 1),
        White = new(1, 0.92f, 0.82f), Orange = new(1, 0.32f, 0.06f), Violet = new(0.6f, 0.18f, 1), Cyan = new(0.15f, 0.8f, 1);

    /// <summary>A figure: lines within -10..10, each with its colour. Some belong to a season.</summary>
    internal sealed record Figure(string Name, Func<DateTime, bool> Fits, params (string Path, Vector3 Color)[] Lines);

    private static bool Always(DateTime d) => true;
    private static bool Winter(DateTime d) => d.Month is 12 or 1 or 2;
    private static bool Christmas(DateTime d) => d.Month == 12 && d.Day <= 26;
    private static bool NewYear(DateTime d) => d is { Month: 12, Day: >= 27 } or { Month: 1, Day: <= 6 };

    public static readonly Figure[] Figures =
    [
        new("Heart", Always, ("M0 9C-15 -1 -8 -11 0 -4C8 -11 15 -1 0 9Z", Red), ("M0 5C-8 -1 -5 -6 0 -1.5C5 -6 8 -1 0 5Z", Pink)),
        new("Smiley", Always, (Circle(0, 0, 10), Orange), ("M-3.6 -3.2h.1M3.6 -3.2h.1M-3.6 -2h.1M3.6 -2h.1", Green), ("M-6 2.2C-3.5 7.5 3.5 7.5 6 2.2", Red)),
        new("Star", Always, ("M0 -10L2.4 -3.2L9.6 -3L3.9 1.3L5.9 8.2L0 4.2L-5.9 8.2L-3.9 1.3L-9.6 -3L-2.4 -3.2Z", Gold)),
        new("Spiral", Always, (Spiral(), Cyan)),
        new("Butterfly", Always, ("M0 -2C-3 -11 -12 -9 -9.5 -2.5C-8.8 0 -4 1 0 0.5", Violet), ("M0 -2C3 -11 12 -9 9.5 -2.5C8.8 0 4 1 0 0.5", Violet),
            ("M0 1C-5 1 -8.5 4 -6 7.5C-4 10 -1 6 0 2", Pink), ("M0 1C5 1 8.5 4 6 7.5C4 10 1 6 0 2", Pink), ("M0 -3V6M0 -3L-2.5 -7M0 -3L2.5 -7", Gold)),
        new("Cat", Always, ("M-7.5 -3L-7.8 -10L-3.6 -6.6C-1.2 -7.3 1.2 -7.3 3.6 -6.6L7.8 -10L7.5 -3C9.5 3 6 8.5 0 8.5C-6 8.5 -9.5 3 -7.5 -3Z", Gold),
            ("M-3.2 -1.2h.1M3.2 -1.2h.1", Green), ("M0 2.2h.1M0 2.8C-.6 5 -2.6 5 -3 4M0 2.8C.6 5 2.6 5 3 4", Pink), ("M-5 2L-10 1M-5 3.4L-10 4.4M5 2L10 1M5 3.4L10 4.4", White)),
        new("Flower", Always, (Petals(), Pink), (Circle(0, 0, 2.2f), Gold)),
        new("Saturn", Always, (Circle(0, 0, 5.2f), Gold), ("M-4.8 1.8C-14 5.6 -11 8 0 3.2C11 -1.6 14 -6.6 4.6 -2.6", Cyan)),
        new("Note", Always, ("M-3.4 5.8V-7.5L6 -9.5V3.8", Cyan), (Circle(-5.6f, 6.2f, 2.3f), Violet), (Circle(3.8f, 4.2f, 2.3f), Violet)),
        new("Snowflake", Winter, (Flake(), new Vector3(0.6f, 0.85f, 1))),
        new("Tree", Christmas, ("M0 -8L4 -3.4H2.2L6 1H3.8L8 6.2H-8L-3.8 1H-6L-2.2 -3.4H-4Z", Green), ("M-1.2 6.2V9.4H1.2V6.2", Orange), ("M0 -10.4V-8.6M-1.1 -9.5H1.1", Gold),
            ("M-1.4 -2.6h.1M1.8 -.4h.1M-2.8 .8h.1M.4 2.6h.1M4 4.2h.1M-4.6 4.6h.1M-1.2 4.8h.1", Red)),
        new("Clover", NewYear, ("M0 0C-9 -2 -9 -10 -4.2 -9C-1.5 -8.4 -.4 -4 0 0C.4 -4 1.5 -8.4 4.2 -9C9 -10 9 -2 0 0C9 1.4 9 8 4.6 7.6C1.6 7.2 .4 3 0 0C-.4 3 -1.6 7.2 -4.6 7.6C-9 8 -9 1.4 0 0", Green), ("M0 0C.4 4 1.6 7 3.4 10", Green)),
        new("Glass", NewYear, ("M-4 -9.5C-4.6 -1 -2.6 1.6 0 1.6C2.6 1.6 4.6 -1 4 -9.5", White), ("M0 1.6V8.4M-3.6 9H3.6", White), ("M-4 -5.4H4", Gold), ("M-1.6 -3h.1M1.2 -2h.1M0 -.4h.1M1.8 -7.6h.1M-1 -8.4h.1M0 -10.6h.1", Gold))
    ];

    private static string N(float v) => v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    private static string Circle(float x, float y, float r) => $"M{N(x - r)} {N(y)}A{N(r)} {N(r)} 0 1 1 {N(x + r)} {N(y)}A{N(r)} {N(r)} 0 1 1 {N(x - r)} {N(y)}Z";

    private static string Spiral()
    {
        var s = "M0 0";
        for (var i = 1; i <= 90; i++)
        {
            var a = i / 90f * 2.7f * MathF.Tau;
            s += $"L{N(MathF.Cos(a) * i / 9f)} {N(MathF.Sin(a) * i / 9f)}";
        }
        return s;
    }

    private static string Petals()
    {
        var s = "";
        for (var i = 0; i <= 120; i++)
        {
            var a = i / 120f * MathF.Tau;
            var r = 5.6f + 4.2f * MathF.Cos(a * 6);
            s += $"{(i == 0 ? "M" : "L")}{N(MathF.Sin(a) * r)} {N(-MathF.Cos(a) * r)}";
        }
        return s;
    }

    private static string Flake()
    {
        var s = "";
        for (var i = 0; i < 6; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / 6);
            string P(float x, float y) => $"{N(x * cos - y * sin)} {N(x * sin + y * cos)}";
            s += $"M0 0L{P(0, -10)}M{P(0, -6)}L{P(-2.8f, -8.8f)}M{P(0, -6)}L{P(2.8f, -8.8f)}M{P(0, -3.2f)}L{P(-2, -5.2f)}M{P(0, -3.2f)}L{P(2, -5.2f)}";
        }
        return s;
    }

    /// <summary>The figure as lights, about <paramref name="gap"/> apart; the figure is 20 wide and high.</summary>
    public static List<Place> Lights(Figure figure, float gap)
    {
        var all = new List<Place>();
        foreach (var (path, color) in figure.Lines) Walk(path, gap, 0, 0, 1, color, all);
        return all;
    }

    private static void Walk(string svg, float gap, float dx, float dy, float scale, Vector3 color, List<Place> to)
    {
        using var path = SKPath.ParseSvgPathData(svg);
        if (path == null) return;
        // All strokes of a sign one after the other, as a pen does it.
        float whole = 0, done = 0;
        using (var m = new SKPathMeasure(path))
            do whole += m.Length;
            while (m.NextContour());
        using var walk = new SKPathMeasure(path);
        do
        {
            var len = walk.Length;
            if (len <= 0) continue;
            var n = Math.Max(1, (int)MathF.Round(len * scale / gap));
            // A closed line would get its first light twice.
            for (var i = 0; i < n + (walk.IsClosed || n == 1 ? 0 : 1); i++)
            {
                var p = walk.GetPosition(len * i / n);
                to.Add(new Place(dx + p.X * scale, dy + p.Y * scale, color, (done + len * i / n) / whole));
            }
            done += len;
        }
        while (walk.NextContour());
    }

    #region Writing

    // Signs 14 high; width, then the strokes.
    private static readonly Dictionary<char, (float Wide, string Path)> Signs = new()
    {
        ['0'] = (8, "M4 0C-1 0 -1 14 4 14C9 14 9 0 4 0Z"),
        ['1'] = (5, "M.5 3.5L4.2 0V14"),
        ['2'] = (8, "M.5 3.5C.5 -1 7.5 -1 7.5 4C7.5 7.5 2.5 10.5 .3 14H8"),
        ['3'] = (8, "M.7 2.5C2 -1 7.5 -.5 7.5 3.5C7.5 6.3 5 6.7 3 6.7C5.5 6.7 8 7.5 8 10.3C8 15 1.5 15.2 .2 11.5"),
        ['4'] = (8, "M6 14V0L0 9.7H8"),
        ['5'] = (8, "M7.2 0H1.4L.8 6.3C3 4.3 8 4.7 8 9.3C8 15 1.5 15.2 .2 11.8"),
        ['6'] = (8, "M6.8 .6C2.5 -1 .2 4 .2 9C.2 15.5 8 15.5 8 9.6C8 4.5 1.5 4.3 .4 8.8"),
        ['7'] = (8, "M.2 0H7.8C5 4 3.3 8.5 3 14"),
        ['8'] = (8, "M4 6.5C-.5 6.5 -.5 0 4 0C8.5 0 8.5 6.5 4 6.5C-1.3 6.5 -1.3 14 4 14C9.3 14 9.3 6.5 4 6.5Z"),
        ['9'] = (8, "M1.2 13.4C5.5 15 7.8 10 7.8 5C7.8 -1.5 0 -1.5 0 4.4C0 9.5 6.5 9.7 7.6 5.2"),
        ['A'] = (8, "M0 14L4 0L8 14M1.5 9H6.5"),
        ['B'] = (8, "M0 0V14H4C9 14 9 6.7 4 6.7H0M4 6.7C8 6.7 8 0 4 0H0"),
        ['C'] = (8, "M8 2.5C5.5 -1.5 0 -.5 0 7C0 14.5 5.5 15.5 8 11.5"),
        ['D'] = (8, "M0 0V14H2.5C9.8 14 9.8 0 2.5 0Z"),
        ['E'] = (7, "M7 0H0V14H7M0 6.7H5.5"),
        ['F'] = (7, "M7 0H0V14M0 6.7H5.5"),
        ['G'] = (8, "M8 2.5C5.5 -1.5 0 -.5 0 7C0 14.5 6 15 8 12V7.5H4.8"),
        ['H'] = (8, "M0 0V14M8 0V14M0 7H8"),
        ['I'] = (2, "M1 0V14"),
        ['J'] = (6, "M6 0V10C6 15 0 15 0 10.5"),
        ['K'] = (8, "M0 0V14M7.5 0L0 8.3M2.7 5.4L8 14"),
        ['L'] = (7, "M0 0V14H7"),
        ['M'] = (10, "M0 14V0L5 9L10 0V14"),
        ['N'] = (8, "M0 14V0L8 14V0"),
        ['O'] = (9, "M4.5 0C-1.5 0 -1.5 14 4.5 14C10.5 14 10.5 0 4.5 0Z"),
        ['P'] = (8, "M0 14V0H4C9.3 0 9.3 7.8 4 7.8H0"),
        ['Q'] = (9, "M4.5 0C-1.5 0 -1.5 14 4.5 14C10.5 14 10.5 0 4.5 0ZM5.5 10L9 14.5"),
        ['R'] = (8, "M0 14V0H4C9.3 0 9.3 7.8 4 7.8H0M4 7.8L8 14"),
        ['S'] = (8, "M7.5 2.3C6 -1 .3 -.7 .3 3.4C.3 8 8 6 8 10.5C8 15 1.2 15 0 11.3"),
        ['T'] = (8, "M0 0H8M4 0V14"),
        ['U'] = (8, "M0 0V9.5C0 15.5 8 15.5 8 9.5V0"),
        ['V'] = (8, "M0 0L4 14L8 0"),
        ['W'] = (11, "M0 0L2.7 14L5.5 4L8.3 14L11 0"),
        ['X'] = (8, "M0 0L8 14M8 0L0 14"),
        ['Y'] = (8, "M0 0L4 7L8 0M4 7V14"),
        ['Z'] = (8, "M0 0H8L0 14H8"),
        ['Ä'] = (8, "M0 14L4 0L8 14M1.5 9H6.5M.8 0h.1M7.2 0h.1"),
        ['Ö'] = (9, "M4.5 2C-1.5 2 -1.5 14 4.5 14C10.5 14 10.5 2 4.5 2ZM2.2 -1h.1M6.8 -1h.1"),
        ['Ü'] = (8, "M0 2V9.5C0 15.5 8 15.5 8 9.5V2M2.2 -1h.1M5.8 -1h.1"),
        ['ß'] = (8, "M0 14V3.5C0 -1.2 7 -1.2 7 3C7 6 4 5.5 4 7.3C4 9 8 8.5 8 11.5C8 14.5 5 14.5 3.5 13.3"),
        ['♥'] = (10, "M5 13C-4 5 1.5 -2 5 3.5C8.5 -2 14 5 5 13Z"),
        ['!'] = (2, "M1 0V9.5M1 13.8h.1"),
        ['?'] = (8, "M.3 3C1 -1 7.5 -1 7.5 3.6C7.5 7 4 6.5 4 10M4 13.8h.1"),
        ['.'] = (2, "M1 13.8h.1"),
        [','] = (2, "M1.4 13L.5 16"),
        [':'] = (2, "M1 4.2h.1M1 10.8h.1"),
        ['-'] = (5, "M0 7H5"),
        ['+'] = (7, "M0 7H7M3.5 3.5V10.5"),
        ['/'] = (6, "M0 14L6 0"),
        ['\''] = (2, "M1 0V3"),
        ['&'] = (9, "M9 14L2 4.5C-.5 0 7 -1.8 6.6 2.8C6.3 5.5 .4 6.6 .4 10.6C.4 15.4 7.4 15 8.6 8.5"),
        [' '] = (4, "")
    };

    private const float High = 14, Space = 3.4f, Line = 20;

    private static float Wide(string line) => line.Sum(c => (Signs.TryGetValue(c, out var s) ? s.Wide : Signs[' '].Wide) + Space) - Space;

    /// <summary>The text with only signs that can be written.</summary>
    public static string Clean(string? text) =>
        string.Join(' ', new string((text ?? "").Select(c => c == 'ß' ? c : char.ToUpperInvariant(c)).Where(c => c == ' ' || Signs.ContainsKey(c)).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    ///     Writes a text as large as it fits into a box around (<paramref name="cx"/>, <paramref name="cy"/>), on as
    ///     many lines as make it largest. <paramref name="size"/> is the height of a sign in pixels.
    /// </summary>
    public static List<Place> Write(string text, float cx, float cy, float width, float height, Vector3 color, out float size)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var best = new List<string>();
        var scale = 0f;
        for (var n = 1; n <= words.Length; n++)
        {
            // Break the text so that the longest of n lines is as short as possible.
            foreach (var limit in Enumerable.Range(0, words.Length).SelectMany(a => Enumerable.Range(a, words.Length - a).Select(b => Wide(string.Join(' ', words[a..(b + 1)])))).Distinct().Order())
            {
                var lines = new List<string>();
                foreach (var w in words)
                    if (lines.Count > 0 && Wide(lines[^1] + " " + w) <= limit + 0.01f) lines[^1] += " " + w;
                    else lines.Add(w);
                if (lines.Count > n) continue;
                var s = MathF.Min(width / lines.Max(Wide), height / (Line * lines.Count - (Line - High)));
                if (s > scale) (scale, best) = (s, lines);
                break;
            }
        }
        size = scale * High;
        var all = new List<Place>();
        var gap = Math.Clamp(size / 22, 1.1f, 3.2f);
        var y = cy - (Line * best.Count - (Line - High)) * scale / 2;
        foreach (var line in best)
        {
            var x = cx - Wide(line) * scale / 2;
            foreach (var c in line)
            {
                var sign = Signs[c];
                if (sign.Path.Length > 0) Walk(sign.Path, gap, x, y, scale, color, all);
                x += (sign.Wide + Space) * scale;
            }
            y += Line * scale;
        }
        return all;
    }

    #endregion
}
