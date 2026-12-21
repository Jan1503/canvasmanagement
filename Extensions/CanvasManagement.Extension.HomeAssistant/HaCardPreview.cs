using System.Diagnostics;
using System.Text.Json;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>
///     One card drawn by itself, as it is on the wall, for the editor of Home Assistant. The last few cards are kept,
///     so what moves goes on moving from one picture to the next and what was read need not be read again.
/// </summary>
internal static class HaCardPreview
{
    private const int Kept = 12;
    private static readonly Lock Sync = new();
    private static readonly Dictionary<string, (HomeAssistantDashboardExtension Card, long Used)> Cards = [];
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static byte[]? Draw(ICanvas canvas, string json, int width, int height)
    {
        if (width is < 8 or > 1024 || height is < 8 or > 1024) return null;
        HaCard card;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            card = HaCard.Parse(doc.RootElement.Clone());
        }
        catch (JsonException)
        {
            return null;
        }
        if (card.Kind == HaCardKind.Unknown) return null;

        lock (Sync)
        {
            var key = json + "@" + canvas.GetHashCode();
            if (!Cards.TryGetValue(key, out var kept))
            {
                if (Cards.Count >= Kept)
                {
                    var oldest = Cards.MinBy(c => c.Value.Used);
                    Cards.Remove(oldest.Key);
                    oldest.Value.Card.Forget();
                }
                kept = (new HomeAssistantDashboardExtension(canvas) { Fixed = new HaView("", null, 1, false, [card]) }, 0);
            }
            Cards[key] = (kept.Card, Clock.ElapsedTicks);
            using var picture = new SKBitmap(width, height);
            using (var drawn = new SKCanvas(picture)) kept.Card.Draw(drawn, width, height, Clock.Elapsed.TotalSeconds);
            using var image = SKImage.FromBitmap(picture);
            using var png = image.Encode(SKEncodedImageFormat.Png, 100);
            return png.ToArray();
        }
    }
}
