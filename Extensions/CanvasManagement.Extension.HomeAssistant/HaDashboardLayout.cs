using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>A card and its place on the wall.</summary>
internal readonly record struct HaPlaced(HaCard Card, SKRect Rect);

/// <summary>
///     Puts the cards of a view on a wall, which cannot scroll: everything gets smaller until it fits. How many
///     columns stand side by side is what leaves the smallest card largest. What would get too small to read
///     goes to further pages.
/// </summary>
internal static class HaDashboardLayout
{
    // What a tile needs to be read: one line of text beside an icon.
    private const float UnitHeight = 24, TileWidth = 90;
    private const float Readable = 0.62f;
    private const int MaxPages = 12;

    /// <summary>The pages of a view; cards that are not visible now are left out.</summary>
    public static List<List<HaPlaced>> Pages(HaView view, int width, int height)
    {
        var blocks = view.Blocks.Where(b => b.Visible).ToList();
        if (blocks.Count == 0) return [];
        var (best, score) = Fit(view, blocks, width, height);
        var pages = new List<List<HaPlaced>> { best };
        if (score >= Readable) return pages;

        // One long section is cut between its rows, several between them.
        var parts = blocks.Count > 1 ? blocks : Cut(blocks[0]);
        for (var n = 2; n <= Math.Min(parts.Count, MaxPages); n++)
        {
            var tries = Share(parts, n).Select(p => Fit(view, p, width, height)).ToList();
            var worst = tries.Min(t => t.Score);
            if (worst <= score) continue;
            score = worst;
            pages = tries.Select(t => t.Placed).ToList();
            if (score >= Readable) break;
        }
        return pages;
    }

    private static List<HaCard> Cut(HaCard block) => block.Kind != HaCardKind.Group ? [block]
        : HaCard.Rows(block.Children.Where(c => c.Visible)).Select(r => HaCard.Group(r.Cards)).ToList();

    /// <summary>In order, with about the same height on every page.</summary>
    private static List<List<HaCard>> Share(List<HaCard> parts, int pages)
    {
        var total = parts.Sum(p => p.Units);
        var shared = Enumerable.Range(0, pages).Select(_ => new List<HaCard>()).ToList();
        float before = 0;
        for (var i = 0; i < parts.Count; i++)
        {
            var page = (int)((before + parts[i].Units / 2) / total * pages);
            // Every page gets at least one.
            page = Math.Clamp(page, Math.Max(0, pages - (parts.Count - i)), Math.Min(pages - 1, i));
            shared[page].Add(parts[i]);
            before += parts[i].Units;
        }
        return shared.Where(p => p.Count > 0).ToList();
    }

    private static (List<HaPlaced> Placed, float Score) Fit(HaView view, List<HaCard> blocks, int width, int height)
    {
        var gap = Gap(width, height);
        (List<HaPlaced> Placed, float Score) best = ([], -1);
        for (var columns = 1; columns <= Math.Min(view.MaxColumns, blocks.Sum(b => b.SectionSpan)); columns++)
        {
            var placed = new List<HaPlaced>();
            var even = view.Aligned ? InRows(blocks, columns, width, height, gap, placed) : InColumns(blocks, columns, width, height, gap, placed);
            var score = placed.Min(p => Math.Min(p.Rect.Height / (UnitHeight * Needed(p.Card)), p.Rect.Width / NeededWidth(p.Card)));
            if (!even) score *= 0.9f;
            if (score > best.Score) best = (placed, score);
        }
        return best;
    }

    public static float Gap(int width, int height) => Math.Clamp(MathF.Round(Math.Min(width, height) / 96f), 1, 4);

    private static float Needed(HaCard card) => card.Kind == HaCardKind.Heading ? 0.45f : card.Units;

    private static float NeededWidth(HaCard card) => card.Kind switch
    {
        HaCardKind.Button or HaCardKind.Gauge or HaCardKind.Clock => 50,
        HaCardKind.Weather or HaCardKind.Media or HaCardKind.Graph or HaCardKind.Verpixeld => 120,
        _ => TileWidth
    };

    /// <summary>Sections side by side, the rows below each other.</summary>
    private static bool InRows(List<HaCard> blocks, int columns, float width, float height, float gap, List<HaPlaced> placed)
    {
        var rows = new List<List<(HaCard Block, int Span)>>();
        var used = columns;
        foreach (var block in blocks)
        {
            var span = Math.Min(block.SectionSpan, columns);
            if (used + span > columns)
            {
                rows.Add([]);
                used = 0;
            }
            rows[^1].Add((block, span));
            used += span;
        }

        float Units(List<(HaCard Block, int Span)> row) => row.Max(x => VisibleUnits(x.Block));
        var unit = (height - gap * (rows.Count - 1)) / rows.Sum(Units);
        float y = 0;
        foreach (var row in rows)
        {
            // What a short row leaves free goes to its sections.
            var spans = row.Sum(x => x.Span);
            var column = (width - gap * (spans - 1)) / spans;
            float x = 0, h = Units(row) * unit;
            foreach (var (block, span) in row)
            {
                var w = column * span + gap * (span - 1);
                Place(block, new SKRect(x, y, x + w, y + h), gap, placed);
                x += w + gap;
            }
            y += h + gap;
        }
        return rows.All(r => r.Sum(x => x.Span) == columns);
    }

    /// <summary>Every card goes to the shortest column; a column fills the whole height.</summary>
    private static bool InColumns(List<HaCard> blocks, int columns, float width, float height, float gap, List<HaPlaced> placed)
    {
        var stacks = Enumerable.Range(0, columns).Select(_ => (Units: 0f, Cards: new List<HaCard>())).ToArray();
        foreach (var block in blocks)
        {
            var shortest = 0;
            for (var i = 1; i < columns; i++)
                if (stacks[i].Units < stacks[shortest].Units - 0.01f) shortest = i;
            stacks[shortest].Cards.Add(block);
            stacks[shortest].Units += VisibleUnits(block);
        }

        var w = (width - gap * (columns - 1)) / columns;
        for (var i = 0; i < columns; i++)
        {
            var (units, cards) = stacks[i];
            var unit = (height - gap * (cards.Count - 1)) / units;
            float y = 0;
            foreach (var card in cards)
            {
                var h = VisibleUnits(card) * unit;
                Place(card, new SKRect(i * (w + gap), y, i * (w + gap) + w, y + h), gap, placed);
                y += h + gap;
            }
        }
        return stacks.Max(s => s.Units) - stacks.Min(s => s.Units) < 0.5f;
    }

    /// <summary>The height without cards that are hidden now.</summary>
    private static float VisibleUnits(HaCard card) => card.Kind != HaCardKind.Group || card.Children.All(c => c.Visible)
        ? card.Units : Math.Max(0.1f, HaCard.Rows(card.Children.Where(c => c.Visible)).Sum(r => r.Units));

    private static void Place(HaCard card, SKRect rect, float gap, List<HaPlaced> placed)
    {
        if (card.Kind != HaCardKind.Group)
        {
            placed.Add(new HaPlaced(card, new SKRect(MathF.Round(rect.Left), MathF.Round(rect.Top), MathF.Round(rect.Right), MathF.Round(rect.Bottom))));
            return;
        }

        var rows = HaCard.Rows(card.Children.Where(c => c.Visible));
        var unit = (rect.Height - gap * (rows.Count - 1)) / rows.Sum(r => r.Units);
        var y = rect.Top;
        foreach (var (units, cards) in rows)
        {
            var spans = cards.Sum(c => c.Span);
            var x = rect.Left;
            var h = units * unit;
            foreach (var child in cards)
            {
                var w = (rect.Width - gap * (cards.Count - 1)) * child.Span / spans;
                Place(child, new SKRect(x, y, x + w, y + h), gap, placed);
                x += w + gap;
            }
            y += h + gap;
        }
    }
}
