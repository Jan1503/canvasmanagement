using CanvasManagement.Extension.HouseView;
using SkiaSharp;

namespace CanvasManagement.Extensions.Tests;

public class HouseViewTests
{
    [Fact]
    public void A_stream_name_is_added_to_the_base()
    {
        var cam = new HouseCamera { Stream = "Carport_1_sub" };
        Assert.Equal("rtsp://192.168.10.5:8554/Carport_1_sub", cam.Url("rtsp://192.168.10.5:8554/"));
    }

    [Fact]
    public void A_full_url_is_used_as_it_is()
    {
        var cam = new HouseCamera { Stream = "http://192.168.11.2/flv?port=1935&app=bcs&stream=channel0_ext.bcs" };
        Assert.Equal(cam.Stream, cam.Url("rtsp://nas:8554"));
    }

    [Fact]
    public void Passwords_never_reach_the_log()
    {
        Assert.Equal("rtsp://admin:***@cam/x", CameraFeed.Redact("rtsp://admin:geheim@cam/x"));
        Assert.Equal("rtsp://nas:8554/x", CameraFeed.Redact("rtsp://nas:8554/x"));
    }

    [Fact]
    public void Rtsp_goes_over_tcp_and_files_play_in_real_time()
    {
        var rtsp = CameraFeed.Arguments("rtsp://nas:8554/x", 384, 216, 10);
        Assert.Contains("tcp", rtsp);
        Assert.Contains("nobuffer", rtsp);
        Assert.DoesNotContain("-re", rtsp);

        var file = CameraFeed.Arguments(@"C:\clips\cam.mp4", 384, 216, 10);
        Assert.Contains("-re", file);
        Assert.DoesNotContain("nobuffer", file);
        Assert.Contains("fps=10,scale=384:216:flags=area", file);
    }

    [Fact]
    public void Cover_crops_the_sides_of_a_wide_picture_for_a_square_cell()
    {
        var src = HouseViewExtension.Cover(384, 216, new SKRect(0, 0, 100, 100));
        Assert.Equal(216, src.Width, 1);
        Assert.Equal(216, src.Height, 1);
        Assert.Equal(84, src.Left, 1);
    }

    [Theory]
    [InlineData(6, 384, 192, 2, 3)]
    [InlineData(6, 512, 128, 2, 3)]
    [InlineData(3, 256, 128, 2, 2)]
    [InlineData(4, 256, 128, 2, 2)]
    [InlineData(1, 512, 128, 1, 1)]
    public void Grid_fits_the_wall(int count, int width, int height, int rows, int cols) =>
        Assert.Equal((rows, cols), HouseViewExtension.GridShape(count, width, height));
}

public class HouseViewLensTests
{
    [Fact]
    public void The_centre_stays_and_the_edges_are_pushed_out()
    {
        const double k = 0.175;
        var zoom = LensMap.FillZoom(k, 216 / 384.0);
        var (cxs, cys) = LensMap.Source(191.5, 107.5, 191.5, 107.5, 192, k, zoom);
        Assert.Equal(191.5, cxs, 3);
        Assert.Equal(107.5, cys, 3);
        // A point near the right edge of the straight picture comes from nearer the centre of the camera
        // picture than a plain zoom would put it: the squeezed edge is stretched out again.
        var (ex, _) = LensMap.Source(383, 107.5, 191.5, 107.5, 192, k, zoom);
        Assert.True(ex - 191.5 < (383 - 191.5) * zoom);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(35)]
    [InlineData(60)]
    [InlineData(100)]
    public void No_black_edges_at_any_strength(int strength)
    {
        var k = LensMap.StrengthToK(strength);
        var zoom = LensMap.FillZoom(k, 216 / 384.0);
        Assert.True(zoom >= 1);
        foreach (var (x, y) in new[] { (0.0, 0.0), (191.5, 0.0), (383.0, 0.0), (0.0, 107.5), (383.0, 215.0), (191.5, 215.0) })
        {
            var (sx, sy) = LensMap.Source(x, y, 191.5, 107.5, 192, k, zoom);
            Assert.InRange(sx, -0.6, 383.6);
            Assert.InRange(sy, -0.6, 215.6);
        }
    }

    [Fact]
    public void Straightening_a_flat_grey_frame_keeps_it_grey()
    {
        var map = LensMap.For(64, 36, 35)!;
        var src = new byte[64 * 36 * 4];
        for (var i = 0; i < src.Length; i += 4) { src[i] = 100; src[i + 1] = 150; src[i + 2] = 200; src[i + 3] = 255; }
        var dst = new byte[src.Length];
        map.Apply(src, dst);
        for (var i = 0; i < dst.Length; i += 4)
        {
            Assert.InRange(dst[i], 99, 101);
            Assert.InRange(dst[i + 2], 199, 201);
        }
    }

    [Fact]
    public void Crop_keeps_the_middle_of_the_picture()
    {
        var cam = new HouseCamera { CropTop = 10, CropBottom = 20, CropLeft = 5, CropRight = 5 };
        var r = cam.CropRect(400, 200);
        Assert.Equal(new SKRect(20, 20, 380, 160), r);
        var src = HouseViewExtension.Cover(r, new SKRect(0, 0, 360, 140));
        Assert.Equal(r, src);
    }
}

public class HouseViewBandTests
{
    [Fact]
    public void Band_starts_overlap_by_the_transition_and_wrap_after_one_round()
    {
        var starts = HouseViewExtension.BandStarts([300, 400, 300], 20, out var total);
        Assert.Equal([0, 280, 660], starts);
        Assert.Equal(940, total);
    }

    [Fact]
    public void The_step_glide_starts_and_ends_gently()
    {
        Assert.Equal(0, HouseViewExtension.Ease(0));
        Assert.Equal(1, HouseViewExtension.Ease(1));
        Assert.Equal(0.5, HouseViewExtension.Ease(0.5), 6);
        Assert.True(HouseViewExtension.Ease(0.1) < 0.1);
    }

    [Theory]
    [InlineData(100, 100, 1)]
    [InlineData(50, 100, 1.25)]
    [InlineData(200, 100, 0.8)]
    [InlineData(81, 100, 1.111)]
    [InlineData(4, 100, 1)]
    public void Brightness_moves_half_way_to_the_mean_within_limits(float luma, float mean, float gain) =>
        Assert.Equal(gain, HouseViewExtension.Gain(luma, mean), 2);

    [Fact]
    public void Mean_brightness_of_a_grey_frame_is_its_grey()
    {
        var frame = new byte[64 * 36 * 4];
        for (var i = 0; i < frame.Length; i += 4) { frame[i] = 120; frame[i + 1] = 120; frame[i + 2] = 120; frame[i + 3] = 255; }
        Assert.Equal(120, CameraFeed.MeanLuma(frame), 0);
    }
}

public class HouseViewStitchTests
{
    [Fact]
    public void A_homography_is_found_from_four_or_more_point_pairs()
    {
        // A known perspective mapping; the solver must recover it from the points it produces.
        var truth = new[] { 1.1, 0.05, 30.0, -0.02, 0.95, 12.0, 0.0004, -0.0002, 1.0 };
        (double, double) Map(double x, double y)
        {
            var w = truth[6] * x + truth[7] * y + 1;
            return ((truth[0] * x + truth[1] * y + truth[2]) / w, (truth[3] * x + truth[4] * y + truth[5]) / w);
        }
        var pairs = new List<(SKPoint, SKPoint)>();
        foreach (var (x, y) in new[] { (10.0, 20.0), (300.0, 25.0), (290.0, 200.0), (15.0, 190.0), (150.0, 100.0) })
        {
            var (u, v) = Map(x, y);
            pairs.Add((new SKPoint((float)x, (float)y), new SKPoint((float)u, (float)v)));
        }
        var h = Homography.Solve(pairs)!;
        var (mx, my) = h.Map(200, 150);
        var (ex, ey) = Map(200, 150);
        Assert.Equal(ex, mx, 1);
        Assert.Equal(ey, my, 1);
        var back = h.Invert()!.Map(mx, my);
        Assert.Equal(200, back.X, 1);
        Assert.Equal(150, back.Y, 1);
    }

    [Fact]
    public void Three_points_are_not_enough()
    {
        Assert.Null(Homography.Solve([(new SKPoint(0, 0), new SKPoint(1, 1)), (new SKPoint(5, 0), new SKPoint(6, 1)),
            (new SKPoint(0, 5), new SKPoint(1, 6))]));
    }

    [Fact]
    public void Points_survive_text_round_trip()
    {
        var pts = new List<(SKPoint, SKPoint)> { (new SKPoint(0.1f, 0.25f), new SKPoint(0.7f, 0.3333f)) };
        var text = HouseStitch.FormatPoints(pts);
        Assert.Equal("0.1 0.25 0.7 0.3333", text);
        Assert.Equal(pts, HouseStitch.ParsePoints(text));
    }

    /// <summary>
    ///     Two cameras side by side that see the same scene shifted by 60 % of the picture: the right one's
    ///     x = 0.0–0.4 is the left one's x = 0.6–1.0. The join must be 1.6 pictures wide with the seam in that overlap.
    /// </summary>
    [Fact]
    public void Shifted_neighbours_join_into_a_wider_picture()
    {
        var stitch = new HouseStitch
        {
            Left = "A", Right = "B", Seam = 50, Feather = 5,
            Points = "0.7 0.2 0.1 0.2; 0.9 0.2 0.3 0.2; 0.9 0.8 0.3 0.8; 0.7 0.8 0.1 0.8; 0.8 0.5 0.2 0.5"
        };
        var cam = new HouseCamera();
        var layout = StitchLayout.Build(stitch, cam, cam, 400, 200, out var error)!;
        Assert.True(layout != null, error);
        Assert.Equal(0, layout.Out.Left, 1);
        Assert.Equal(640, layout.Out.Right, 1);
        Assert.Equal(200, layout.Out.Height, 1);
        Assert.InRange(layout.SeamX, 240, 400);
        Assert.Equal(320, layout.SeamX, 1);
    }

    [Fact]
    public void Pictures_without_overlap_are_refused_with_a_reason()
    {
        var stitch = new HouseStitch { Points = "0.1 0.1 0.1 0.1; 0.3 0.1 0.3 0.1; 0.3 0.3 0.3 0.3; 0.1 0.3 0.1 0.3" };
        var cam = new HouseCamera();
        Assert.Null(StitchLayout.Build(stitch, cam, cam, 400, 200, out var error));
        Assert.Contains("adds nothing", error);
    }
}

public class HouseViewPointSpreadTests
{
    /// <summary>The first real try: all four points along the house corner in the right picture.</summary>
    [Fact]
    public void Points_along_one_edge_are_refused()
    {
        var stitch = new HouseStitch { Points = "0.68 0.21 0.08 0.37; 0.685 0.36 0.09 0.52; 0.85 0.44 0.13 0.65; 0.85 0.19 0.11 0.34" };
        var cam = new HouseCamera();
        Assert.Null(StitchLayout.Build(stitch, cam, cam, 640, 360, out var error));
        Assert.Contains("one line", error);
    }

    [Fact]
    public void Spread_points_are_thick_and_a_line_is_thin()
    {
        Assert.True(StitchLayout.Thinness([new(0.1f, 0.1f), new(0.4f, 0.1f), new(0.4f, 0.8f), new(0.1f, 0.8f)]) > 0.1f);
        Assert.True(StitchLayout.Thinness([new(0.1f, 0.1f), new(0.2f, 0.4f), new(0.3f, 0.7f), new(0.35f, 0.85f)]) < 0.02f);
    }
}
