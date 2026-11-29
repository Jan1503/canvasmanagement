using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HouseView;

/// <summary>
///     The house cameras as one picture. Each camera is decoded by its own FFmpeg process into a small
///     frame; the wall shows them as a band around the house that scrolls slowly, with soft transitions
///     between neighbours, or all at once in two rows.
/// </summary>
[ExtensionInfo("House View",
    "Several cameras around the house as one picture: a scrolling band or a grid",
    "Media Players",
    IconResourceName = "houseview.svg",
    SetupPage = "setup.html")]
public sealed class HouseViewExtension : FrameExtension
{
    private static readonly SKSamplingOptions Smooth = new(SKFilterMode.Linear, SKMipmapMode.None);

    private readonly SKPaint _image = new() { IsAntialias = false };
    private readonly SKPaint _dim = new() { Color = new SKColor(0, 0, 0, 150) };
    private readonly SKPaint _empty = new() { Color = new SKColor(18, 22, 30) };
    private readonly SKPaint _fade = new() { BlendMode = SKBlendMode.DstIn };
    private List<CameraFeed> _feeds = [];
    private string _signature = "";
    private double _offset;
    private int _decodeW = 384;
    private int _decodeH = 216;
    private int _stepK;
    private double _stepClock;
    private double _stepFrom;
    private float[] _gains = [];

    internal HouseViewExtension(ICanvas canvas) : base(canvas)
    {
    }

    public override string Name => "House View";

    [ExtensionParameter("Stream Base",
        "Where the restream names live, e.g. Frigate's go2rtc: rtsp://<NAS IP>:8554. In Docker, host.docker.internal is the NAS itself (needs extra_hosts host-gateway in the compose file)",
        DefaultValue = "rtsp://host.docker.internal:8554", Order = 1)]
    public string StreamBase { get; set; } = "rtsp://host.docker.internal:8554";

    [ExtensionParameter("Cameras", "The cameras in their order around the house", Order = 2)]
    public List<HouseCamera> Cameras { get; set; } = HouseCamera.Defaults();

    [ExtensionParameter("Joined Pairs",
        "Neighbouring cameras that are joined into one picture without a gap. Set the points with the Set up button",
        Order = 2)]
    public List<HouseStitch> Stitches { get; set; } =
    [
        new() { Left = "Carport 2", Right = "Carport 1" },
        new() { Left = "Terrasse links", Right = "Terrasse rechts" }
    ];

    [ExtensionParameter("View", "Band: one strip around the house that scrolls. Grid: all at once in two rows",
        DefaultValue = HouseViewMode.Band, Order = 3)]
    public HouseViewMode View { get; set; } = HouseViewMode.Band;

    [ExtensionParameter("Scroll Speed", "How fast the band moves (0 = stands still)", DefaultValue = 12,
        MinValue = 0, MaxValue = 120, Unit = "px/s", Order = 4)]
    public int ScrollSpeed { get; set; } = 12;

    [ExtensionParameter("Transition", "Width of the transition between neighbouring cameras in the band",
        DefaultValue = 32, MinValue = 0, MaxValue = 120, Unit = "px", Order = 5)]
    public int Transition { get; set; } = 32;

    [ExtensionParameter("Transition Style", "Blend: soft cross-fade. Dark: a dark valley. Cut: a thin line",
        DefaultValue = BandTransition.Blend, Order = 5)]
    public BandTransition TransitionStyle { get; set; } = BandTransition.Blend;

    [ExtensionParameter("Motion", "Scroll: steady glide. Step: one camera at a time, then on to the next",
        DefaultValue = BandMotion.Scroll, Order = 5)]
    public BandMotion Motion { get; set; } = BandMotion.Scroll;

    [ExtensionParameter("Hold", "Step motion: seconds each camera stays in the middle", DefaultValue = 6,
        MinValue = 1, MaxValue = 60, Unit = "s", Order = 5)]
    public int HoldSeconds { get; set; } = 6;

    [ExtensionParameter("Match Brightness",
        "Evens out cameras that are much brighter or darker than the rest, so the band looks like one picture",
        DefaultValue = true, Order = 5)]
    public bool MatchBrightness { get; set; } = true;

    [ExtensionParameter("Show Names", "Camera name in the corner", DefaultValue = true, Order = 6)]
    public bool ShowNames { get; set; } = true;

    [ExtensionParameter("Camera FPS", "Frames per second taken from each camera", DefaultValue = 10, MinValue = 1,
        MaxValue = 25, Order = 7)]
    public int CameraFps { get; set; } = 10;

    [ExtensionParameter("Decode Width", "Width each camera is decoded at (16:9). Larger is sharper and costs more CPU",
        DefaultValue = 384, MinValue = 160, MaxValue = 960, Unit = "px", Order = 8)]
    public int DecodeWidth { get; set; } = 384;

    [ExtensionParameter("Lens Correction",
        "Straightens the bent edges of wide-angle cameras (0 = off). One value fits all cameras of the same model; a camera's own Lens overrides it",
        DefaultValue = 35, MinValue = 0, MaxValue = 100, Order = 9)]
    public int LensCorrection { get; set; } = 35;

    [ExtensionParameter("Setup Camera",
        "0 = normal view. 1, 2, ... shows that camera alone with a grid, to set Lens and Crop (cropped parts dimmed)",
        DefaultValue = 0, MinValue = 0, MaxValue = 12, Order = 10)]
    public int SetupCamera { get; set; }

    protected override double FrameIntervalMs => 1000.0 / 30;

    protected override void OnStart()
    {
        _offset = 0;
        _stepK = 0;
        _stepClock = 0;
        _stepFrom = double.NaN;
        _signature = "";
    }

    protected override void OnStop() => ReplaceFeeds([]);

    /// <summary>The cameras and decode settings as one string: when it changes, the feeds start again.</summary>
    private string Signature()
    {
        var parts = new List<string> { StreamBase, DecodeWidth.ToString(), CameraFps.ToString() };
        foreach (var c in Cameras ?? [])
            if (c.Enabled && !string.IsNullOrWhiteSpace(c.Stream))
                parts.Add(c.Name + "|" + c.Url(StreamBase));
        return string.Join("\n", parts);
    }

    private void SyncFeeds()
    {
        var sig = Signature();
        if (sig == _signature) return;
        _signature = sig;

        var width = Math.Clamp(DecodeWidth, 160, 960) & ~1;
        var height = (width * 9 / 16) & ~1;
        _decodeW = width;
        _decodeH = height;
        var fps = Math.Clamp(CameraFps, 1, 25);
        var feeds = new List<CameraFeed>();
        foreach (var c in Cameras ?? [])
        {
            if (!c.Enabled || string.IsNullOrWhiteSpace(c.Stream)) continue;
            var name = string.IsNullOrWhiteSpace(c.Name) ? c.Stream : c.Name;
            var feed = new CameraFeed(name, c.Url(StreamBase), width, height, fps);
            feed.Start();
            feeds.Add(feed);
        }
        ReplaceFeeds(feeds);
    }

    private void ReplaceFeeds(List<CameraFeed> feeds)
    {
        var old = _feeds;
        _feeds = feeds;
        if (old.Count > 0)
            _ = Task.Run(() =>
            {
                foreach (var f in old) f.Dispose();
            });
    }

    protected override void Render(SKCanvas canvas, int width, int height, float dt)
    {
        SyncFeeds();
        canvas.Clear(SKColors.Black);
        var feeds = _feeds;
        if (feeds.Count == 0)
        {
            Label(canvas, "No cameras", width / 2f, height / 2f + 4, 9, SKTextAlign.Center, SKColors.Gray);
            return;
        }

        // Lens and crop change live, without starting the streams again.
        _active = ActiveCameras();
        for (var i = 0; i < feeds.Count; i++)
        {
            var cam = CameraAt(i);
            feeds[i].LensStrength = cam is { Lens: >= 0 } ? cam.Lens : LensCorrection;
        }

        UpdateGains(feeds, dt);

        if (SetupCamera > 0)
            RenderSetup(canvas, feeds, Math.Min(SetupCamera, feeds.Count) - 1, width, height);
        else if (View == HouseViewMode.Grid)
            RenderGrid(canvas, feeds, width, height);
        else
            RenderBand(canvas, feeds, width, height, dt);
    }

    private List<HouseCamera> _active = [];

    /// <summary>
    ///     Brightness gain per camera: half-way towards the mean of all live cameras, within ±25 %, eased over
    ///     a few seconds so a cloud or a light switching on does not flicker the band.
    /// </summary>
    private void UpdateGains(List<CameraFeed> feeds, float dt)
    {
        if (_gains.Length != feeds.Count)
            _gains = Enumerable.Repeat(1f, feeds.Count).ToArray();
        float sum = 0;
        var n = 0;
        foreach (var f in feeds)
            if (f.IsLive && f.Luma > 8)
            {
                sum += f.Luma;
                n++;
            }
        var mean = n > 0 ? sum / n : 0;
        var ease = 1 - MathF.Exp(-dt / 2f);
        for (var i = 0; i < feeds.Count; i++)
        {
            var want = MatchBrightness ? Gain(feeds[i].Luma, mean) : 1f;
            _gains[i] += (want - _gains[i]) * ease;
        }
    }

    internal static float Gain(float luma, float mean)
    {
        if (luma <= 8 || mean <= 8) return 1;
        return Math.Clamp(MathF.Sqrt(mean / luma), 0.8f, 1.25f);
    }

    private float GainAt(int i) => i < _gains.Length ? _gains[i] : 1f;

    private List<HouseCamera> ActiveCameras()
    {
        var list = new List<HouseCamera>();
        foreach (var c in Cameras ?? [])
            if (c.Enabled && !string.IsNullOrWhiteSpace(c.Stream))
                list.Add(c);
        return list;
    }

    /// <summary>The settings of feed <paramref name="i" /> (feeds follow the enabled cameras in order).</summary>
    private HouseCamera? CameraAt(int i) => i < _active.Count ? _active[i] : null;

    /// <summary>
    ///     One camera on the whole wall, uncropped, with a grid: straight edges of the house should run along
    ///     the lines. The parts that Crop cuts off are dimmed and outlined.
    /// </summary>
    private void RenderSetup(SKCanvas canvas, List<CameraFeed> feeds, int index, int width, int height)
    {
        var feed = feeds[index];
        var cam = CameraAt(index);
        // The whole picture, letterboxed: nothing of it is hidden while setting up.
        var shown = new SKRect(0, 0, width, height);
        feed.Draw(img =>
        {
            var scale = Math.Min(width / (float)img.Width, height / (float)img.Height);
            var w = img.Width * scale;
            var h = img.Height * scale;
            shown = SKRect.Create((width - w) / 2, (height - h) / 2, w, h);
            canvas.DrawImage(img, new SKRect(0, 0, img.Width, img.Height), shown, Smooth, _image);
        });

        using var grid = new SKPaint { Color = new SKColor(0, 255, 200, 110), StrokeWidth = 1, IsAntialias = false };
        for (var i = 1; i < 8; i++)
        {
            var x = MathF.Round(shown.Left + shown.Width * i / 8f) + 0.5f;
            canvas.DrawLine(x, shown.Top, x, shown.Bottom, grid);
        }
        for (var i = 1; i < 6; i++)
        {
            var y = MathF.Round(shown.Top + shown.Height * i / 6f) + 0.5f;
            canvas.DrawLine(shown.Left, y, shown.Right, y, grid);
        }

        if (cam != null)
        {
            var c = cam.CropRect(1000, 1000);
            var keep = new SKRect(shown.Left + shown.Width * c.Left / 1000, shown.Top + shown.Height * c.Top / 1000,
                shown.Left + shown.Width * c.Right / 1000, shown.Top + shown.Height * c.Bottom / 1000);
            using var shade = new SKPaint { Color = new SKColor(0, 0, 0, 170) };
            canvas.DrawRect(new SKRect(shown.Left, shown.Top, shown.Right, keep.Top), shade);
            canvas.DrawRect(new SKRect(shown.Left, keep.Bottom, shown.Right, shown.Bottom), shade);
            canvas.DrawRect(new SKRect(shown.Left, keep.Top, keep.Left, keep.Bottom), shade);
            canvas.DrawRect(new SKRect(keep.Right, keep.Top, shown.Right, keep.Bottom), shade);
            using var edge = new SKPaint { Color = new SKColor(255, 180, 80), Style = SKPaintStyle.Stroke, StrokeWidth = 1 };
            canvas.DrawRect(new SKRect(keep.Left + 0.5f, keep.Top + 0.5f, keep.Right - 0.5f, keep.Bottom - 0.5f), edge);
        }

        var lens = cam is { Lens: >= 0 } ? cam.Lens : LensCorrection;
        Label(canvas, $"{index + 1}: {feed.Name}  lens {lens}", 3, 11, 9, SKTextAlign.Left, SKColors.White);
        if (!feed.IsLive)
            Label(canvas, feed.Failed ? "offline" : "connecting", width / 2f, height / 2f + 4, 9, SKTextAlign.Center,
                new SKColor(255, 180, 80));
    }

    private void RenderGrid(SKCanvas canvas, List<CameraFeed> feeds, int width, int height)
    {
        var (rows, cols) = GridShape(feeds.Count, width, height);
        for (var i = 0; i < feeds.Count; i++)
        {
            int r = i / cols, c = i % cols;
            // Integer edges so neighbouring cells meet without a gap.
            var x0 = c * width / cols;
            var x1 = (c + 1) * width / cols;
            var y0 = r * height / rows;
            var y1 = (r + 1) * height / rows;
            DrawTile(canvas, feeds[i], CameraAt(i), GainAt(i), new SKRect(x0, y0, x1, y1), 0, BandTransition.Blend);
        }
    }

    /// <summary>One place in the band: a camera, or two cameras joined into one picture.</summary>
    private sealed class BandTile
    {
        public required int Left { get; init; }
        public int Right { get; init; } = -1;
        public StitchLayout? Layout { get; init; }
        public required string Name { get; init; }
    }

    private readonly Dictionary<string, (StitchLayout? Layout, string Error)> _layouts = new();

    /// <summary>The layout of a joined pair, cached: it only changes with the points, seam, feather or crop.</summary>
    private (StitchLayout? Layout, string Error) Layout(HouseStitch stitch, HouseCamera left, HouseCamera right)
    {
        var key = string.Join("|", stitch.Points, stitch.Seam, stitch.Feather, left.CropTop, left.CropBottom,
            left.CropLeft, left.CropRight, right.CropTop, right.CropBottom, right.CropLeft, right.CropRight,
            _decodeW, _decodeH);
        if (_layouts.TryGetValue(key, out var hit)) return hit;
        if (_layouts.Count > 32) _layouts.Clear();
        var layout = StitchLayout.Build(stitch, left, right, _decodeW, _decodeH, out var error);
        return _layouts[key] = (layout, error);
    }

    private int FeedIndex(List<CameraFeed> feeds, string name)
    {
        for (var i = 0; i < feeds.Count; i++)
            if (string.Equals(feeds[i].Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))
                return i;
        return -1;
    }

    /// <summary>
    ///     The band in order around the house. A joined pair takes the place of whichever of its two cameras
    ///     comes first; left and right inside the pair follow the pair, not the camera order.
    /// </summary>
    private List<BandTile> BuildTiles(List<CameraFeed> feeds)
    {
        var used = new bool[feeds.Count];
        var tiles = new List<BandTile>();
        for (var i = 0; i < feeds.Count; i++)
        {
            if (used[i]) continue;
            used[i] = true;
            BandTile? joined = null;
            foreach (var st in Stitches ?? [])
            {
                if (!st.Enabled) continue;
                int l = FeedIndex(feeds, st.Left), r = FeedIndex(feeds, st.Right);
                if (l < 0 || r < 0 || l == r || (l != i && r != i)) continue;
                var other = l == i ? r : l;
                if (used[other]) continue;
                var (lc, rc) = (CameraAt(l), CameraAt(r));
                if (lc == null || rc == null) continue;
                var (layout, _) = Layout(st, lc, rc);
                if (layout == null) continue;
                used[other] = true;
                joined = new BandTile { Left = l, Right = r, Layout = layout, Name = feeds[l].Name + " + " + feeds[r].Name };
                break;
            }
            tiles.Add(joined ?? new BandTile { Left = i, Name = feeds[i].Name });
        }
        return tiles;
    }

    /// <summary>
    ///     Width of each tile in the band: as wide as its picture is at the wall's height, so a camera with the
    ///     roof edge cut off, or a joined pair, is wider and nothing of it is lost.
    /// </summary>
    private int[] TileWidths(List<BandTile> tiles, int height)
    {
        var widths = new int[tiles.Count];
        for (var i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            float aspect;
            if (t.Layout != null)
            {
                aspect = t.Layout.Out.Width / Math.Max(1f, t.Layout.Out.Height);
            }
            else
            {
                var crop = CameraAt(t.Left)?.CropRect(1600, 900) ?? new SKRect(0, 0, 1600, 900);
                aspect = crop.Width / Math.Max(1f, crop.Height);
            }
            widths[i] = (int)Math.Round(Math.Clamp(height * aspect, height * 0.8f, height * 6f));
        }
        return widths;
    }

    /// <summary>
    ///     Where each camera starts in the band, neighbours overlapping by <paramref name="overlap" />; the band
    ///     goes once around the house in <paramref name="total" /> pixels and then starts over.
    /// </summary>
    internal static double[] BandStarts(int[] widths, int overlap, out double total)
    {
        var starts = new double[widths.Length];
        double x = 0;
        for (var i = 0; i < widths.Length; i++)
        {
            starts[i] = x;
            x += widths[i] - overlap;
        }
        total = x;
        return starts;
    }

    /// <summary>Smooth start and stop for the step glide (0..1 → 0..1).</summary>
    internal static double Ease(double t)
    {
        t = Math.Clamp(t, 0, 1);
        return t * t * (3 - 2 * t);
    }

    private void RenderBand(SKCanvas canvas, List<CameraFeed> feeds, int width, int height, float dt)
    {
        var tiles = BuildTiles(feeds);
        var widths = TileWidths(tiles, height);
        var style = TransitionStyle;
        var overlap = style == BandTransition.Blend ? Math.Clamp(Transition, 0, widths.Min() / 2) : 0;
        var starts = BandStarts(widths, overlap, out var total);
        var fade = style == BandTransition.Blend ? overlap : 0;

        // A band shorter than the wall stands still, centred.
        if (total + overlap <= width)
        {
            var x = (width - (total + overlap)) / 2;
            for (var i = 0; i < tiles.Count; i++)
                DrawTile(canvas, feeds, tiles[i],
                    new SKRect((float)(x + starts[i]), 0, (float)(x + starts[i] + widths[i]), height), i == 0 ? 0 : fade,
                    style);
            return;
        }

        if (Motion == BandMotion.Step)
        {
            // Unwrapped: tile k of lap k / n sits in the middle of the wall at this offset.
            double Target(int k)
            {
                var n = tiles.Count;
                var i = ((k % n) + n) % n;
                var lap = Math.Floor(k / (double)n);
                return starts[i] + lap * total + widths[i] / 2.0 - width / 2.0;
            }

            const double glide = 1.6;
            if (double.IsNaN(_stepFrom)) _stepFrom = Target(_stepK);
            _stepClock += dt;
            var hold = Math.Max(1, HoldSeconds);
            if (_stepClock >= hold + glide)
            {
                _stepClock -= hold + glide;
                _stepK++;
                _stepFrom = Target(_stepK);
            }
            var t = _stepClock <= hold ? 0 : Ease((_stepClock - hold) / glide);
            _offset = t == 0 ? Target(_stepK) : _stepFrom + (Target(_stepK + 1) - _stepFrom) * t;
        }
        else
        {
            _offset += ScrollSpeed * dt;
        }

        // The band wraps around the house. Left to right, so each tile blends in over the one before it.
        var off = ((_offset % total) + total) % total;
        for (var lap = -1; lap <= 1; lap++)
        for (var i = 0; i < tiles.Count; i++)
        {
            var x = starts[i] + lap * total - off;
            if (x >= width || x + widths[i] <= 0) continue;
            DrawTile(canvas, feeds, tiles[i], new SKRect((float)x, 0, (float)(x + widths[i]), height), fade, style);
        }
    }

    private void DrawTile(SKCanvas canvas, CameraFeed feed, HouseCamera? cam, float gain, SKRect dest, int fadeIn,
        BandTransition style) =>
        DrawTile(canvas, [feed], new BandTile { Left = 0, Name = feed.Name }, dest, fadeIn, style, cam, gain);

    /// <summary>
    ///     One tile into <paramref name="dest" />, cropped to fill it. With <paramref name="fadeIn" /> &gt; 0
    ///     the left edge blends in over what is already there.
    /// </summary>
    private void DrawTile(SKCanvas canvas, List<CameraFeed> feeds, BandTile tile, SKRect dest, int fadeIn,
        BandTransition style, HouseCamera? camOverride = null, float? gainOverride = null)
    {
        var layered = fadeIn > 0;
        if (layered) canvas.SaveLayer(dest, null);

        var left = feeds[tile.Left];
        var right = tile.Right >= 0 ? feeds[tile.Right] : null;
        bool drawn;
        if (tile.Layout != null && right != null)
        {
            drawn = DrawJoined(canvas, left, right, tile.Layout, dest, Cover(tile.Layout.Out, dest), GainAt(tile.Left),
                GainAt(tile.Right));
        }
        else
        {
            var cam = camOverride ?? CameraAt(tile.Left);
            var gain = gainOverride ?? GainAt(tile.Left);
            drawn = left.Draw(img =>
            {
                var crop = cam?.CropRect(img.Width, img.Height) ?? new SKRect(0, 0, img.Width, img.Height);
                using var filter = MathF.Abs(gain - 1) > 0.01f ? GainFilter(gain) : null;
                _image.ColorFilter = filter;
                canvas.DrawImage(img, Cover(crop, dest), dest, Smooth, _image);
                _image.ColorFilter = null;
            });
        }

        var live = left.IsLive && (right?.IsLive ?? true);
        var failed = left.Failed || (right?.Failed ?? false);
        if (drawn && style != BandTransition.Blend)
            DrawEdges(canvas, dest, style);
        if (!drawn)
            canvas.DrawRect(dest, _empty);
        else if (!live)
            canvas.DrawRect(dest, _dim);

        if (ShowNames)
        {
            var size = Math.Clamp(dest.Height / 16f, 7f, 13f);
            Label(canvas, tile.Name, dest.Left + 3 + fadeIn, dest.Bottom - 3, size, SKTextAlign.Left, SKColors.White);
        }
        if (!live)
        {
            var state = drawn ? "reconnecting" : failed ? "offline" : "connecting";
            Label(canvas, state, dest.MidX + fadeIn / 2f, dest.MidY + 4, 9, SKTextAlign.Center, new SKColor(255, 180, 80));
        }

        if (layered)
        {
            using var shader = SKShader.CreateLinearGradient(new SKPoint(dest.Left, 0), new SKPoint(dest.Left + fadeIn, 0),
                [SKColors.Transparent, SKColors.Black], SKShaderTileMode.Clamp);
            _fade.Shader = shader;
            canvas.DrawRect(new SKRect(dest.Left, dest.Top, dest.Left + fadeIn, dest.Bottom), _fade);
            _fade.Shader = null;
            canvas.Restore();
        }
    }

    /// <summary>
    ///     Two cameras as one picture: the left one up to the seam, the right one drawn through the homography
    ///     beyond it, blended over <see cref="StitchLayout.Feather" />. <paramref name="src" /> is the part of the
    ///     joined picture (left camera pixels) that goes into <paramref name="dest" />.
    /// </summary>
    private bool DrawJoined(SKCanvas canvas, CameraFeed leftFeed, CameraFeed rightFeed, StitchLayout layout,
        SKRect dest, SKRect src, float gainLeft, float gainRight)
    {
        var drawn = false;
        leftFeed.Draw(li => rightFeed.Draw(ri =>
        {
            drawn = true;
            canvas.Save();
            canvas.ClipRect(dest);
            canvas.Translate(dest.Left, dest.Top);
            canvas.Scale(dest.Width / src.Width, dest.Height / src.Height);
            canvas.Translate(-src.Left, -src.Top);

            var half = layout.Feather / 2;
            canvas.Save();
            var lc = layout.LeftCrop;
            canvas.ClipRect(new SKRect(lc.Left, lc.Top, Math.Min(lc.Right, layout.SeamX + half + 1), lc.Bottom));
            using (var fl = MathF.Abs(gainLeft - 1) > 0.01f ? GainFilter(gainLeft) : null)
            {
                _image.ColorFilter = fl;
                canvas.DrawImage(li, 0, 0, Smooth, _image);
            }
            canvas.Restore();

            var band = new SKRect(layout.SeamX - half, src.Top, src.Right, src.Bottom);
            canvas.Save();
            canvas.ClipRect(band);
            canvas.SaveLayer(band, null);
            canvas.Save();
            canvas.Concat(layout.RightToLeft.ToMatrix());
            canvas.ClipRect(layout.RightCrop);
            using (var fr = MathF.Abs(gainRight - 1) > 0.01f ? GainFilter(gainRight) : null)
            {
                _image.ColorFilter = fr;
                canvas.DrawImage(ri, 0, 0, Smooth, _image);
            }
            _image.ColorFilter = null;
            canvas.Restore();
            if (layout.Feather > 0.5f)
            {
                using var shader = SKShader.CreateLinearGradient(new SKPoint(layout.SeamX - half, 0),
                    new SKPoint(layout.SeamX + half, 0), [SKColors.Transparent, SKColors.Black], SKShaderTileMode.Clamp);
                _fade.Shader = shader;
                canvas.DrawRect(new SKRect(layout.SeamX - half, src.Top, layout.SeamX + half, src.Bottom), _fade);
                _fade.Shader = null;
            }
            canvas.Restore(); // layer
            canvas.Restore(); // band clip
            canvas.Restore();
        }));
        return drawn;
    }

    // ---- Setup page (Web/setup.html, served by the host as this extension's SetupPage) --------------
    // Called through /api/layout/invoke; they are no [ExtensionMethod]s, so no buttons appear for them.

    /// <summary>The straightened, uncropped picture of a camera as a JPEG data URI, or "error: …".</summary>
    public string Snapshot(string camera)
    {
        var feeds = _feeds;
        var i = FeedIndex(feeds, camera);
        if (i < 0) return "error: no running camera called " + camera;
        string? uri = null;
        feeds[i].Draw(img => uri = DataUri(img));
        return uri ?? "error: no picture yet from " + camera;
    }

    /// <summary>
    ///     The joined picture for the points being set, before they are saved, as a JPEG data URI; or
    ///     "error: …" saying what is wrong with the points.
    /// </summary>
    public string StitchPreview(string left, string right, string points, int seam, int feather)
    {
        var feeds = _feeds;
        int li = FeedIndex(feeds, left), ri = FeedIndex(feeds, right);
        if (li < 0 || ri < 0) return "error: both cameras must be running";
        var lc = CameraByName(left);
        var rc = CameraByName(right);
        if (lc == null || rc == null) return "error: unknown camera";
        var stitch = new HouseStitch { Left = left, Right = right, Points = points, Seam = seam, Feather = feather };
        var layout = StitchLayout.Build(stitch, lc, rc, _decodeW, _decodeH, out var error);
        if (layout == null) return "error: " + error;

        var w = (int)Math.Ceiling(layout.Out.Width);
        var h = (int)Math.Ceiling(layout.Out.Height);
        using var surface = SKSurface.Create(new SKImageInfo(Math.Max(1, w), Math.Max(1, h)));
        if (surface == null) return "error: could not draw";
        surface.Canvas.Clear(SKColors.Black);
        var dest = new SKRect(0, 0, w, h);
        lock (Sync)
            if (!DrawJoined(surface.Canvas, feeds[li], feeds[ri], layout, dest, layout.Out, 1, 1))
                return "error: no picture yet";
        // Mark the seam so it can be judged.
        using var seamPaint = new SKPaint { Color = new SKColor(255, 180, 80, 160), StrokeWidth = 1 };
        var sx = layout.SeamX - layout.Out.Left;
        surface.Canvas.DrawLine(sx, 0, sx, 6, seamPaint);
        surface.Canvas.DrawLine(sx, h - 6, sx, h, seamPaint);
        using var image = surface.Snapshot();
        return DataUri(image);
    }

    private HouseCamera? CameraByName(string name)
    {
        foreach (var c in Cameras ?? [])
            if (string.Equals(string.IsNullOrWhiteSpace(c.Name) ? c.Stream : c.Name, name?.Trim(),
                    StringComparison.OrdinalIgnoreCase))
                return c;
        return null;
    }

    private static string DataUri(SKImage image)
    {
        using var data = image.Encode(SKEncodedImageFormat.Jpeg, 88);
        return "data:image/jpeg;base64," + Convert.ToBase64String(data.AsSpan());
    }

    private static SKColorFilter GainFilter(float g) => SKColorFilter.CreateColorMatrix(
    [
        g, 0, 0, 0, 0,
        0, g, 0, 0, 0,
        0, 0, g, 0, 0,
        0, 0, 0, 1, 0
    ]);

    /// <summary>Dark: both edges fade to black over half the transition. Cut: a one-pixel dark line on the left.</summary>
    private void DrawEdges(SKCanvas canvas, SKRect dest, BandTransition style)
    {
        if (style == BandTransition.Cut)
        {
            using var line = new SKPaint { Color = new SKColor(0, 0, 0, 220) };
            canvas.DrawRect(new SKRect(dest.Left, dest.Top, dest.Left + 1, dest.Bottom), line);
            return;
        }
        var w = Math.Clamp(Transition / 2f, 1f, dest.Width / 3f);
        using var paint = new SKPaint();
        using (var left = SKShader.CreateLinearGradient(new SKPoint(dest.Left, 0), new SKPoint(dest.Left + w, 0),
                   [SKColors.Black, SKColors.Transparent], SKShaderTileMode.Clamp))
        {
            paint.Shader = left;
            canvas.DrawRect(new SKRect(dest.Left, dest.Top, dest.Left + w, dest.Bottom), paint);
        }
        using (var right = SKShader.CreateLinearGradient(new SKPoint(dest.Right - w, 0), new SKPoint(dest.Right, 0),
                   [SKColors.Transparent, SKColors.Black], SKShaderTileMode.Clamp))
        {
            paint.Shader = right;
            canvas.DrawRect(new SKRect(dest.Right - w, dest.Top, dest.Right, dest.Bottom), paint);
        }
    }

    /// <summary>
    ///     Rows and columns whose cells come closest to the cameras' 16:9, so little is cropped on any wall:
    ///     six cameras are 2×3 on 384×192 and on 512×128, three on 256×128 are 2×2 with one cell free.
    /// </summary>
    internal static (int Rows, int Cols) GridShape(int count, int width, int height)
    {
        var best = (Rows: 1, Cols: Math.Max(1, count));
        var bestScore = double.MaxValue;
        for (var rows = 1; rows <= Math.Max(1, count); rows++)
        {
            var cols = (count + rows - 1) / rows;
            if ((rows - 1) * cols >= count) continue; // an empty last row
            var aspect = (double)width / cols / ((double)height / rows);
            var score = Math.Abs(Math.Log(aspect / (16 / 9.0)));
            if (score < bestScore)
            {
                bestScore = score;
                best = (rows, cols);
            }
        }
        return best;
    }

    /// <summary>The centred part of a <paramref name="w" />×<paramref name="h" /> image with the aspect of <paramref name="dest" />.</summary>
    internal static SKRect Cover(int w, int h, SKRect dest) => Cover(new SKRect(0, 0, w, h), dest);

    /// <summary>The centred part of <paramref name="src" /> with the aspect of <paramref name="dest" />.</summary>
    internal static SKRect Cover(SKRect src, SKRect dest)
    {
        var want = dest.Width / dest.Height;
        var have = src.Width / src.Height;
        if (have > want)
        {
            var cw = src.Height * want;
            return new SKRect(src.MidX - cw / 2, src.Top, src.MidX + cw / 2, src.Bottom);
        }
        var ch = src.Width / want;
        return new SKRect(src.Left, src.MidY - ch / 2, src.Right, src.MidY + ch / 2);
    }

    private void Label(SKCanvas canvas, string text, float x, float y, float size, SKTextAlign align, SKColor color)
    {
        // A dark copy one pixel down-right keeps the name readable on a bright picture.
        CanvasText.Draw(canvas, Canvas, text, new SKColor(0, 0, 0, 200), x + 1, y + 1, size, align, true);
        CanvasText.Draw(canvas, Canvas, text, color, x, y, size, align, true);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing) return;
        ReplaceFeeds([]);
        _image.Dispose();
        _dim.Dispose();
        _empty.Dispose();
        _fade.Dispose();
    }
}
