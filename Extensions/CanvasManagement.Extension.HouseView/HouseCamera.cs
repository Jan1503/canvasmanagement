using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HouseView;

/// <summary>One camera of the house view, in ring order.</summary>
public class HouseCamera
{
    [ExtensionParameter("Name", "Shown on the wall", DefaultValue = "", Order = 1)]
    public string Name { get; set; } = "";

    [ExtensionParameter("Stream",
        "Restream name (e.g. Carport_1_sub, added to Stream Base) or a full URL (rtsp://, http://)",
        DefaultValue = "", Order = 2)]
    public string Stream { get; set; } = "";

    [ExtensionParameter("Enabled", "Show this camera", DefaultValue = true, Order = 3)]
    public bool Enabled { get; set; } = true;

    [ExtensionParameter("Lens", "Barrel correction for this camera (-1 = the extension's Lens Correction)",
        DefaultValue = -1, MinValue = -1, MaxValue = 100, Order = 4)]
    public int Lens { get; set; } = -1;

    [ExtensionParameter("Crop Top", "Cut off at the top, e.g. the time stamp or a roof edge", DefaultValue = 0,
        MinValue = 0, MaxValue = 45, Unit = "%", Order = 5)]
    public int CropTop { get; set; }

    [ExtensionParameter("Crop Bottom", "Cut off at the bottom, e.g. the camera name", DefaultValue = 0, MinValue = 0,
        MaxValue = 45, Unit = "%", Order = 6)]
    public int CropBottom { get; set; }

    [ExtensionParameter("Crop Left", "Cut off on the left", DefaultValue = 0, MinValue = 0, MaxValue = 45, Unit = "%",
        Order = 7)]
    public int CropLeft { get; set; }

    [ExtensionParameter("Crop Right", "Cut off on the right", DefaultValue = 0, MinValue = 0, MaxValue = 45,
        Unit = "%", Order = 8)]
    public int CropRight { get; set; }

    /// <summary>The part of a <paramref name="w" />×<paramref name="h" /> picture that is kept.</summary>
    internal SkiaSharp.SKRect CropRect(int w, int h) => new(
        w * Math.Clamp(CropLeft, 0, 45) / 100f, h * Math.Clamp(CropTop, 0, 45) / 100f,
        w * (1 - Math.Clamp(CropRight, 0, 45) / 100f), h * (1 - Math.Clamp(CropBottom, 0, 45) / 100f));

    /// <summary>Full URL: a name is appended to the base, a URL or file path is used as it is.</summary>
    internal string Url(string streamBase)
    {
        var s = Stream.Trim();
        if (s.Contains("://", StringComparison.Ordinal) || Path.IsPathRooted(s)) return s;
        return streamBase.Trim().TrimEnd('/') + "/" + s.TrimStart('/');
    }

    // Top and bottom 5 % hide the camera's time stamp and name; the garden house camera loses the roof edge.
    internal static List<HouseCamera> Defaults() =>
    [
        new() { Name = "Carport 1", Stream = "Carport_1_sub", CropTop = 5, CropBottom = 5 },
        new() { Name = "Carport 2", Stream = "Carport_2_sub", CropTop = 5, CropBottom = 5 },
        new() { Name = "Gartenhaus", Stream = "Gartenhaus_sub", CropTop = 22, CropBottom = 5 },
        new() { Name = "Terrasse links", Stream = "Terrasse_links_sub", CropTop = 5, CropBottom = 5 },
        new() { Name = "Terrasse rechts", Stream = "Terrasse_rechts_sub", CropTop = 5, CropBottom = 5 },
        new() { Name = "Carport 3", Stream = "Carport_3_sub", CropTop = 5, CropBottom = 5 }
    ];
}

public enum BandMotion
{
    /// <summary>The band glides along steadily.</summary>
    Scroll,

    /// <summary>One camera at a time in the middle, then an eased glide to the next.</summary>
    Step
}

public enum BandTransition
{
    /// <summary>Neighbours blend softly into each other.</summary>
    Blend,

    /// <summary>Each camera fades to black at its edges: a dark valley between them.</summary>
    Dark,

    /// <summary>A plain cut with a thin dark line.</summary>
    Cut
}

public enum HouseViewMode
{
    /// <summary>All cameras around the house as one band that scrolls across the wall.</summary>
    Band,

    /// <summary>All cameras at once, in two rows.</summary>
    Grid
}
