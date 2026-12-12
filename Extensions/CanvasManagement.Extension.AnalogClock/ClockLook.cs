using SkiaSharp;

namespace CanvasManagement.Extension.AnalogClock;

/// <summary>The colours of a clock. A fully transparent face or rim is not drawn.</summary>
internal readonly record struct ClockLook(
    SKColor Face, SKColor Rim, SKColor Marks, SKColor Hour, SKColor Minute, SKColor Second)
{
    private static SKColor C(uint rgb) => new(0xFF000000 | rgb);

    /// <summary>How a style looks while the user has not chosen colours.</summary>
    public static ClockLook Of(ClockStyle style) => style switch
    {
        ClockStyle.Minimalist => new(SKColors.Empty, SKColors.Empty, C(0x8A94A6), C(0xFFFFFF), C(0xFFFFFF), C(0xFF6A3D)),
        ClockStyle.Roman => new(C(0xFFF6E0), C(0xD9A441), C(0x2B2118), C(0x1E4FB8), C(0x1E4FB8), C(0xC22A2A)),
        ClockStyle.Modern => new(C(0x2A313D), C(0x56627A), C(0xAEB9CC), C(0xFFFFFF), C(0xFFFFFF), C(0x19D3C5)),
        ClockStyle.Railway => new(C(0xFFFFFF), C(0x9AA3AD), C(0x101010), C(0x101010), C(0x101010), C(0xE8112D)),
        ClockStyle.Skeleton => new(SKColors.Empty, C(0xC8963C), C(0xE8D9B0), C(0xFFD36B), C(0xFFD36B), C(0xFF4D4D)),
        ClockStyle.Retro => new(C(0xF7E7C1), C(0x7A3E14), C(0x5A2C0E), C(0x5A2C0E), C(0x5A2C0E), C(0xF26B1D)),
        ClockStyle.Neon => new(C(0x0A0414), C(0x00E5FF), C(0xFF2BD6), C(0xFF2BD6), C(0x00E5FF), C(0xFFE95C)),
        ClockStyle.Diver => new(C(0x0B1420), C(0x1453C4), C(0xC9FFD2), C(0xF2F6FA), C(0xF2F6FA), C(0xFF7A1A)),
        ClockStyle.Chronograph => new(C(0xF4F4EE), C(0x2A2D33), C(0x15171B), C(0x15171B), C(0x15171B), C(0xE3172A)),
        ClockStyle.Rings => new(SKColors.Empty, SKColors.Empty, C(0xFFFFFF), C(0xFF2D6F), C(0x9BF22E), C(0x1FD0FF)),
        ClockStyle.Radar => new(C(0x02180B), C(0x1F8F4A), C(0x2BC466), C(0xB8FFCF), C(0xB8FFCF), C(0x35FF7C)),
        ClockStyle.Orbit => new(C(0x070B22), SKColors.Empty, C(0x5D6BA8), C(0xFF9A3C), C(0x3FA9FF), C(0xFFFFFF)),
        _ => new(C(0xFBFAF4), C(0xB9C2CC), C(0x14161A), C(0x14161A), C(0x14161A), C(0xE01B24))
    };

    public static SKColor Mix(SKColor a, SKColor b, float t) => new(
        (byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t),
        (byte)(a.Blue + (b.Blue - a.Blue) * t), a.Alpha);

    public static SKColor Lighter(SKColor c, float t) => Mix(c, SKColors.White, t);
    public static SKColor Darker(SKColor c, float t) => Mix(c, SKColors.Black, t);
}
