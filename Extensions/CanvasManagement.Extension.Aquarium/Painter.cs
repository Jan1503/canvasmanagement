using SkiaSharp;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>Draws skins on bent meshes, tinted. The arrays are reused; only Skia's own copy is made per mesh.</summary>
internal sealed class Painter
{
    private const int WingX = 10, WingY = 13;

    // A fish of the school is a dozen pixels long and needs fewer pieces to bend than a shark.
    private readonly Mesh _strip = new(18, 2), _small = new(8, 2);
    private readonly Mesh _wing = new(WingX, WingY);
    private readonly Mesh _sway = new(2, 8);
    private readonly Mesh _quad = new(2, 2);

    public SKCanvas Canvas = null!;

    private sealed class Mesh
    {
        public readonly SKPoint[] At, Tex;
        public readonly SKColor[] Color;
        public readonly ushort[] Index;
        public readonly int W, H;

        public Mesh(int w, int h)
        {
            W = w;
            H = h;
            At = new SKPoint[w * h];
            Tex = new SKPoint[w * h];
            Color = new SKColor[w * h];
            Index = new ushort[(w - 1) * (h - 1) * 6];
            var k = 0;
            for (var y = 0; y < h - 1; y++)
            for (var x = 0; x < w - 1; x++)
            {
                var a = (ushort)(y * w + x);
                Index[k++] = a;
                Index[k++] = (ushort)(a + 1);
                Index[k++] = (ushort)(a + w);
                Index[k++] = (ushort)(a + 1);
                Index[k++] = (ushort)(a + w + 1);
                Index[k++] = (ushort)(a + w);
            }
        }
    }

    private void Submit(Mesh m, SKPaint paint, bool tinted = true)
    {
        using var v = SKVertices.CreateCopy(SKVertexMode.Triangles, m.At, m.Tex, tinted ? m.Color : null, m.Index);
        Canvas.DrawVertices(v, SKBlendMode.Modulate, paint);
    }

    public static SKColor Shade(SKColor c, float f) => new(
        (byte)Math.Clamp(c.Red * f, 0, 255), (byte)Math.Clamp(c.Green * f, 0, 255), (byte)Math.Clamp(c.Blue * f, 0, 255), c.Alpha);

    /// <summary>
    ///     A fish seen from the side whose spine bends towards and away from the viewer, as real ones do: the tail
    ///     gets shorter and longer instead of wagging up and down. <paramref name="yaw"/> 0 swims right, pi left.
    /// </summary>
    public void Fish(Skin skin, float x, float y, float length, float yaw, float pitch, float phase, float beat, float waves, SKColor tint)
    {
        var (image, paint) = skin.For(skin.Width * length);
        var cos = MathF.Cos(yaw);
        // Never thinner than the fish is wide: it has a front.
        if (MathF.Abs(cos) < 0.2f) cos = cos < 0 ? -0.2f : 0.2f;
        var sin = MathF.Sin(yaw);
        var cp = MathF.Cos(pitch);
        var sp = MathF.Sin(pitch) * MathF.Sign(cos);
        var m = length < 24 ? _small : _strip;
        var columns = m.W;
        const float pivot = 0.38f;
        var du = skin.Width / (columns - 1);
        // First the bent spine, then shifted so the pivot stays where the fish is.
        Span<float> along = stackalloc float[columns];
        Span<float> side = stackalloc float[columns];
        float run = 0, at = 0, pivotRun = 0, last = 0;
        for (var i = 0; i < columns; i++)
        {
            var u = skin.Left + i * du;
            var c = MathF.Max(0, u);
            var z = beat * (0.04f + 0.9f * c * c) * MathF.Sin(phase - c * waves);
            if (i > 0)
            {
                var dz = Math.Clamp(z - last, -du * 0.9f, du * 0.9f);
                run += MathF.Sqrt(du * du - dz * dz);
            }
            last = z;
            along[i] = run;
            side[i] = z;
            if (u <= pivot) { pivotRun = run; at = u; }
        }
        pivotRun += pivot - at;
        for (var i = 0; i < columns; i++)
        {
            var a = pivotRun - along[i];
            var dx = (a * cos - side[i] * sin) * length;
            var depth = a * sin + side[i] * cos;
            var near = 1 + depth * 0.22f;
            var slope = i == 0 ? 0 : (side[i] - side[i - 1]) / du;
            var color = Shade(tint, 0.97f + 0.3f * Math.Clamp(slope * MathF.Sign(cos), -0.6f, 0.6f) - 0.18f * MathF.Abs(sin));
            var tx = (i + 0f) / (columns - 1) * image.Width;
            for (var j = 0; j < 2; j++)
            {
                var dy = (j == 0 ? skin.Top : skin.Bottom) * length * near;
                var k = j * columns + i;
                m.At[k] = new SKPoint(x + dx * cp - dy * sp, y + dx * sp + dy * cp);
                m.Tex[k] = new SKPoint(tx, j == 0 ? 0 : image.Height);
                m.Color[k] = color;
            }
        }
        Submit(m, paint);
    }

    /// <summary>A manta, seen a little from below, with beating wings.</summary>
    public void Manta(Skin skin, float x, float y, float length, int direction, float tilt, float phase, SKColor tint)
    {
        var (image, paint) = skin.For(skin.Width * length);
        var m = _wing;
        for (var j = 0; j < WingY; j++)
        {
            // Far wing first, the near one is drawn over it.
            var v = skin.Top + (skin.Bottom - skin.Top) * j / (WingY - 1);
            var reach = MathF.Abs(v);
            for (var i = 0; i < WingX; i++)
            {
                var u = skin.Left + skin.Width * i / (WingX - 1);
                var lift = 0.62f * MathF.Pow(reach, 1.45f) * MathF.Sin(phase - reach * 1.5f - u * 0.5f) + 0.1f * reach;
                var fold = 1 - 0.25f * MathF.Abs(MathF.Sin(phase)) * reach;
                var dx = (0.38f - u) * direction + v * 0.1f * direction;
                var dy = -lift + v * fold * 0.42f;
                var k = j * WingX + i;
                m.At[k] = new SKPoint(x + dx * length, y + (dy + dx * direction * -tilt) * length);
                m.Tex[k] = new SKPoint(i / (float)(WingX - 1) * image.Width, j / (float)(WingY - 1) * image.Height);
                m.Color[k] = Shade(tint, 1 + 0.3f * MathF.Cos(phase - reach * 1.5f) * reach * MathF.Sign(v));
            }
        }
        Submit(m, paint);
    }

    /// <summary>A plant with its foot at (x, y), bent the more the higher it gets.</summary>
    public void Sway(Skin skin, float x, float y, float size, float bend, SKColor tint)
    {
        var (image, paint) = skin.For(skin.Width * size);
        var m = _sway;
        for (var j = 0; j < 8; j++)
        {
            var t = j / 7f;
            var v = skin.Top + (skin.Bottom - skin.Top) * t;
            var off = bend * v * v * size;
            for (var i = 0; i < 2; i++)
            {
                var k = j * 2 + i;
                m.At[k] = new SKPoint(x + (i == 0 ? skin.Left : skin.Right) * size + off, y + v * size);
                m.Tex[k] = new SKPoint(i * image.Width, t * image.Height);
                m.Color[k] = tint;
            }
        }
        Submit(m, paint);
    }

    /// <summary>A skin as it is, turned, mirrored and stretched by the canvas' transform.</summary>
    public void Plain(Skin skin, float size, SKColor tint)
    {
        var t = Canvas.TotalMatrix;
        var scale = MathF.Max(MathF.Sqrt(t.ScaleX * t.ScaleX + t.SkewY * t.SkewY), 0.01f);
        var (image, paint) = skin.For(skin.Width * size * scale);
        var m = _quad;
        for (var k = 0; k < 4; k++)
        {
            var i = k & 1;
            var j = k >> 1;
            m.At[k] = new SKPoint((i == 0 ? skin.Left : skin.Right) * size, (j == 0 ? skin.Top : skin.Bottom) * size);
            m.Tex[k] = new SKPoint(i * image.Width, j * image.Height);
            m.Color[k] = tint;
        }
        Submit(m, paint, tint != SKColors.White);
    }
}
