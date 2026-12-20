using System.Globalization;
using System.Text.Json;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>Whether a card (or a section) is there to see. Conditions a wall cannot know count as met.</summary>
internal static class HaConditions
{
    public static bool Met(JsonElement conditions) =>
        conditions.ValueKind != JsonValueKind.Array || conditions.EnumerateArray().All(One);

    private static bool One(JsonElement c)
    {
        if (c.ValueKind != JsonValueKind.Object) return true;
        // Conditional cards of old have no "condition".
        switch (c.Text("condition") ?? "state")
        {
            case "and": return Met(c.Get("conditions"));
            case "or": return c.Items("conditions") is not { Count: > 0 } any || any.Any(One);
            case "not": return c.Items("conditions") is not { Count: > 0 } none || !none.Any(One);
            case "state":
            {
                if (c.Text("entity") is not { } id) return true;
                var state = HomeAssistantBridge.TryGet(id, out var e) ? e.State : "unavailable";
                if (c.Has("state")) return Values(c.Get("state")).Contains(state);
                return !c.Has("state_not") || !Values(c.Get("state_not")).Contains(state);
            }
            case "numeric_state":
            {
                if (c.Text("entity") is not { } id) return true;
                if (!HomeAssistantBridge.TryGet(id, out var e) || !HaState.TryNumber(e.State, out var value)) return false;
                return (Limit(c.Get("above")) is not { } low || value > low) && (Limit(c.Get("below")) is not { } high || value < high);
            }
            default: return true;
        }
    }

    private static IEnumerable<string> Values(JsonElement v) =>
        v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(x => x.ToString()) : [v.ToString()];

    /// <summary>A number, or the state of the entity that is named.</summary>
    private static double? Limit(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Undefined) return null;
        var text = v.ToString();
        if (HaState.TryNumber(text, out var number)) return number;
        return HomeAssistantBridge.TryGet(text, out var e) && HaState.TryNumber(e.State, out number) ? number : null;
    }

    /// <summary>The entities the conditions look at.</summary>
    public static IEnumerable<string> Entities(JsonElement conditions)
    {
        if (conditions.ValueKind != JsonValueKind.Array) yield break;
        foreach (var c in conditions.EnumerateArray())
        {
            if (c.Text("entity") is { } id) yield return id;
            foreach (var limit in new[] { "above", "below" })
                if (c.Get(limit) is { ValueKind: JsonValueKind.String } other) yield return other.GetString()!;
            foreach (var inner in Entities(c.Get("conditions"))) yield return inner;
        }
    }
}

/// <summary>Reading the cards without caring what is missing or has another type.</summary>
internal static class JsonReading
{
    public static JsonElement Get(this JsonElement o, string key) =>
        o.ValueKind == JsonValueKind.Object && o.TryGetProperty(key, out var v) ? v : default;

    public static bool Has(this JsonElement o, string key) => o.Get(key).ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);

    public static string? Text(this JsonElement o, string key) =>
        o.Get(key) is { ValueKind: JsonValueKind.String } v && v.GetString() is { Length: > 0 } s ? s : null;

    public static double? Number(this JsonElement o, string key) => o.Get(key) switch
    {
        { ValueKind: JsonValueKind.Number } v => v.GetDouble(),
        { ValueKind: JsonValueKind.String } v when HaState.TryNumber(v.GetString(), out var n) => n,
        _ => null
    };

    public static bool Flag(this JsonElement o, string key, bool otherwise = false) => o.Get(key).ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => otherwise
    };

    public static IReadOnlyList<JsonElement> Items(this JsonElement o, string key) =>
        o.Get(key) is { ValueKind: JsonValueKind.Array } v ? v.EnumerateArray().ToArray() : [];
}

/// <summary>An entity on a card: its id and what the card says about it.</summary>
internal sealed record HaCardEntity(string Id, JsonElement Options)
{
    /// <summary>The name on the card, else the one of the entity.</summary>
    public string Name => NameOf(Options) ?? (HomeAssistantBridge.TryGet(Id, out var e) && !string.IsNullOrWhiteSpace(e.FriendlyName)
        ? e.FriendlyName! : Id);

    /// <summary>A name is a text, or a list of parts of which only fixed texts are known here.</summary>
    private static string? NameOf(JsonElement options)
    {
        if (options.Text("name") is { } text) return text;
        var name = options.Get("name");
        var parts = name.ValueKind switch
        {
            JsonValueKind.Array => name.EnumerateArray().ToArray(),
            JsonValueKind.Object => [name],
            _ => []
        };
        return parts.Length > 0 && parts.All(p => p.Text("type") == "text" && p.Has("text"))
            ? string.Join(" ", parts.Select(p => p.Text("text"))) : null;
    }

    public static IEnumerable<HaCardEntity> List(JsonElement card, string key = "entities")
    {
        foreach (var e in card.Items(key))
            if (e.ValueKind == JsonValueKind.String && e.GetString() is { Length: > 0 } id) yield return new HaCardEntity(id, default);
            else if (e.Text("entity") is { } named) yield return new HaCardEntity(named, e);
    }
}

/// <summary>What a card looks like on the wall.</summary>
internal enum HaCardKind { Group, Tile, Button, Heading, Entities, Glance, Gauge, Graph, Weather, Thermostat, Media, Clock, Text, Verpixeld, Unknown }

/// <summary>A card, or a group of cards that flow in rows of <see cref="Columns" /> columns.</summary>
internal sealed class HaCard
{
    public const int Columns = 12;

    public HaCardKind Kind { get; private init; }
    public JsonElement Json { get; private init; }
    public IReadOnlyList<HaCard> Children { get; private init; } = [];
    public IReadOnlyList<JsonElement> Conditions { get; private init; } = [];

    /// <summary>Width in columns of the group around it.</summary>
    public int Span { get; private set; } = Columns;

    /// <summary>Height; 1 is a tile. For a group the sum of its rows.</summary>
    public float Units { get; private init; } = 1;

    /// <summary>For the note that stands in place of an unknown card.</summary>
    public string Type { get; private init; } = "";

    /// <summary>A section may be as wide as several.</summary>
    public int SectionSpan { get; private init; } = 1;

    public bool Visible => Conditions.All(HaConditions.Met) && (Kind != HaCardKind.Group || Children.Any(c => c.Visible));

    public HaCardEntity? Entity => Json.Text("entity") is { } id ? new HaCardEntity(id, Json) : null;

    /// <summary>All entities whose state this card shows or depends on.</summary>
    public IEnumerable<string> EntityIds() =>
        Conditions.SelectMany(HaConditions.Entities)
            .Concat(Entity is { } e ? [e.Id] : [])
            .Concat(HaCardEntity.List(Json).Select(x => x.Id))
            .Concat(HaCardEntity.List(Json, "badges").Select(x => x.Id))
            .Concat(Children.SelectMany(c => c.EntityIds()));

    public IEnumerable<HaCard> Leaves() => Kind == HaCardKind.Group ? Children.SelectMany(c => c.Leaves()) : [this];

    public static HaCard Group(IEnumerable<HaCard> children, JsonElement json = default, int sectionSpan = 1)
    {
        var all = children.ToArray();
        var conditions = new[] { json.Get("visibility") }.Where(v => v.ValueKind == JsonValueKind.Array).ToArray();
        return new HaCard { Kind = HaCardKind.Group, Children = all, Json = json, Conditions = conditions,
            Units = Math.Max(0.1f, Rows(all).Sum(r => r.Units)), SectionSpan = Math.Max(1, sectionSpan) };
    }

    /// <summary>The cards of a group in rows; a row is as high as its highest card.</summary>
    public static List<(float Units, List<HaCard> Cards)> Rows(IEnumerable<HaCard> cards)
    {
        var rows = new List<(float Units, List<HaCard> Cards)>();
        var used = Columns;
        foreach (var card in cards)
        {
            if (used + card.Span > Columns)
            {
                rows.Add((0, []));
                used = 0;
            }
            used += card.Span;
            rows[^1].Cards.Add(card);
            rows[^1] = (Math.Max(rows[^1].Units, card.Units), rows[^1].Cards);
        }
        return rows;
    }

    /// <summary>A tile for an entity that is on no dashboard.</summary>
    public static HaCard ForEntity(string entityId, bool graph) => Parse(JsonSerializer.SerializeToElement(new
    {
        type = "tile", entity = entityId, features = graph ? new[] { new { type = "trend-graph" } } : null
    }));

    public static HaCard ForHeading(string text) => Parse(JsonSerializer.SerializeToElement(new { type = "heading", heading = text }));

    public static HaCard Parse(JsonElement json, int depth = 0)
    {
        var type = json.Text("type") ?? "";
        var custom = type.StartsWith("custom:", StringComparison.Ordinal);
        if (custom) type = type[7..];

        // Cards around one other card: conditional, mod-card and the like.
        if (json.Get("card") is { ValueKind: JsonValueKind.Object } inner && !json.Has("entity") && depth < 8)
        {
            var child = Parse(inner, depth + 1);
            var group = new HaCard { Kind = HaCardKind.Group, Json = json, Children = [child], Units = child.Units, Conditions = ConditionsOf(json) };
            group.Span = SpanOf(json, child.Span);
            return group;
        }

        if (json.Items("cards") is { Count: > 0 } inside && depth < 8)
        {
            var children = inside.Select(c => Parse(c, depth + 1)).ToArray();
            var across = type switch
            {
                "grid" => Math.Clamp((int)(json.Number("columns") ?? 3), 1, Columns),
                "horizontal-stack" => Math.Clamp(children.Length, 1, Columns),
                _ => 1
            };
            foreach (var c in children) c.Span = Columns / across;
            var stack = new HaCard { Kind = HaCardKind.Group, Json = json, Children = children, Conditions = ConditionsOf(json),
                Units = RowsWanted(json) ?? Math.Max(0.1f, Rows(children).Sum(r => r.Units)) };
            stack.Span = SpanOf(json, Columns);
            return stack;
        }

        var kind = KindOf(type, custom, json);
        var card = new HaCard { Kind = kind, Json = json, Type = type, Conditions = ConditionsOf(json),
            Units = kind == HaCardKind.Heading ? 0.6f : RowsWanted(json) ?? UnitsOf(kind, json) };
        card.Span = SpanOf(json, kind is HaCardKind.Tile or HaCardKind.Button or HaCardKind.Gauge or HaCardKind.Clock ? Columns / 2 : Columns);
        return card;
    }

    private static JsonElement[] ConditionsOf(JsonElement json) =>
        new[] { json.Get("visibility"), json.Get("conditions") }.Where(v => v.ValueKind == JsonValueKind.Array).ToArray();

    private static HaCardKind KindOf(string type, bool custom, JsonElement json)
    {
        switch (type)
        {
            case "tile" or "entity" or "sensor" or "light" or "statistic" or "picture-entity" or "humidifier" or "alarm-panel" or "plant-status"
                when json.Has("entity"): return HaCardKind.Tile;
            case "button" or "entity-button" when !custom: return HaCardKind.Button;
            case "heading" or "mushroom-title-card": return HaCardKind.Heading;
            case "entities" when !custom: return HaCardKind.Entities;
            case "glance": return HaCardKind.Glance;
            case "gauge": return HaCardKind.Gauge;
            case "history-graph" or "statistics-graph": return HaCardKind.Graph;
            case "weather-forecast": return HaCardKind.Weather;
            case "thermostat": return HaCardKind.Thermostat;
            case "media-control": return HaCardKind.Media;
            case "clock": return HaCardKind.Clock;
            case "markdown": return HaCardKind.Text;
        }
        if (!custom) return HaCardKind.Unknown;
        // The automatic dashboards, or a part of one, as a card.
        if (VerpixeldPath(type, json) != null) return HaCardKind.Verpixeld;

        // Cards from HACS look different, but what they show is an entity or several.
        var entity = json.Text("entity") ?? "";
        if (type.Contains("graph") && (entity.Length > 0 || json.Has("entities"))) return HaCardKind.Graph;
        if (type.Contains("gauge") && entity.Length > 0) return HaCardKind.Gauge;
        if (HaCardEntity.List(json).Any()) return HaCardKind.Entities;
        return entity.Split('.')[0] switch
        {
            "" => HaCardKind.Unknown,
            "weather" => HaCardKind.Weather,
            "climate" => HaCardKind.Thermostat,
            "media_player" => HaCardKind.Media,
            _ => HaCardKind.Tile
        };
    }

    /// <summary>The address of the automatic dashboard a custom:verpixeld- card draws, such as template:room-demo.</summary>
    public static string? VerpixeldPath(string type, JsonElement json) =>
        type.StartsWith("verpixeld-", StringComparison.Ordinal) && type[10..] is "home" or "energy" or "security" or "room" && json.ValueKind == JsonValueKind.Object
            ? "template:" + type[10..] + (json.Flag("demo") ? "-demo" : "") : null;

    public bool HasGraph => Kind == HaCardKind.Tile &&
        (Json.Text("graph") == "line" || Json.Items("features").Any(f => f.Text("type") is "trend-graph" or "history-chart"));

    private static float UnitsOf(HaCardKind kind, JsonElement json) => kind switch
    {
        HaCardKind.Tile => json.Text("graph") == "line" || json.Has("features") && json.Items("features").Any(f => f.Text("type") == "trend-graph") ? 1.6f
            : json.Text("type") == "tile" ? 1 : 1.3f,
        HaCardKind.Button => 1.5f,
        HaCardKind.Entities => Math.Max(1, HaCardEntity.List(json).Count() * 0.6f + (json.Has("title") ? 0.6f : 0)),
        HaCardKind.Glance => 1.6f * MathF.Ceiling(HaCardEntity.List(json).Count() / 5f) + (json.Has("title") ? 0.6f : 0),
        HaCardKind.Gauge => 2.2f,
        HaCardKind.Graph => 2.4f,
        HaCardKind.Weather => json.Flag("show_forecast", true) ? 3 : 1.6f,
        HaCardKind.Thermostat => 3,
        HaCardKind.Media => 1.8f,
        HaCardKind.Clock => json.Text("clock_size") switch { "large" => 2.4f, "medium" => 2, _ => 1.5f },
        HaCardKind.Text => Math.Max(0.8f, (json.Text("content") ?? "").Split('\n').Length * 0.45f),
        HaCardKind.Verpixeld => json.Text("show") is { } part ? part is "events" or "shield" or "warmth" ? 3 : 4 : json.Text("type") == "custom:verpixeld-room" ? 4 : 6,
        _ => 1
    };

    private static float? RowsWanted(JsonElement json) =>
        (json.Get("grid_options").Number("rows") ?? json.Get("layout_options").Number("grid_rows")) is { } rows and > 0 ? (float)Math.Min(rows, 20) : null;

    private static int SpanOf(JsonElement json, int otherwise)
    {
        if (json.Get("grid_options") is { ValueKind: JsonValueKind.Object } options)
            return options.Text("columns") == "full" ? Columns : Math.Clamp((int)(options.Number("columns") ?? otherwise), 1, Columns);
        // Before there were twelve columns, there were four.
        return json.Get("layout_options").Number("grid_columns") is { } of4 ? Math.Clamp((int)of4 * 3, 1, Columns) : otherwise;
    }
}

/// <summary>One view of a dashboard.</summary>
/// <param name="Aligned">Sections stand in rows; without, cards fill up columns.</param>
internal sealed record HaView(string Title, string? Path, int MaxColumns, bool Aligned, IReadOnlyList<HaCard> Blocks)
{
    /// <summary>The views of a dashboard without those that only open from another.</summary>
    /// <exception cref="JsonException">This is no dashboard.</exception>
    public static IReadOnlyList<HaView> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement.Clone();
        return root.Items("views").Where(v => !v.Flag("subview") && HasCards(v)).Select((v, i) =>
        {
            var name = v.Text("title") ?? v.Text("path") ?? (i + 1).ToString(CultureInfo.InvariantCulture);
            if (v.Text("type") == "panel" && v.Items("cards") is { Count: > 0 } one)
                return new HaView(name, v.Text("path"), 1, false, [HaCard.Parse(one[0])]);
            if (v.Items("sections") is { Count: > 0 } sections)
            {
                // Cards beside the sections stand in front of them.
                var loose = v.Items("cards").Select(c => HaCard.Parse(c)).ToArray();
                var blocks = sections.Select(s => HaCard.Group(
                    (s.Text("title") is { } title ? [HaCard.ForHeading(title)] : Array.Empty<HaCard>()).Concat(s.Items("cards").Select(c => HaCard.Parse(c))),
                    s, (int)(s.Number("column_span") ?? 1)));
                return new HaView(name, v.Text("path"), (int)Math.Clamp(v.Number("max_columns") ?? 4, 1, 10), true, loose.Concat(blocks).ToArray());
            }
            return new HaView(name, v.Text("path"), 6, false, v.Items("cards").Select(c => HaCard.Parse(c)).ToArray());
        }).ToArray();
    }

    private static bool HasCards(JsonElement view) => view.Items("cards").Count > 0 || view.Items("sections").Any(s => s.Items("cards").Count > 0);
}
