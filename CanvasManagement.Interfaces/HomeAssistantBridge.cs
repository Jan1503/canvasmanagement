using System.Collections.Concurrent;
using System.Globalization;

namespace CanvasManagement.Interfaces;

/// <summary>
///     A single live entity state pulled from Home Assistant.
/// </summary>
public readonly record struct HaEntityState(
    string EntityId,
    string State,
    string? Unit,
    string? FriendlyName,
    string? Icon,
    string? DeviceClass,
    DateTime? LastChangedUtc,
    DateTime UpdatedUtc);

/// <summary>Host overlay payload for a Home Assistant persistent notification.</summary>
public readonly record struct HaNotification(
    string Title,
    string Message,
    string? NotificationId,
    string? Severity);

/// <summary>A single numeric history sample for an entity.</summary>
public readonly record struct HaSample(DateTime Utc, double Value);

/// <summary>A dashboard of Home Assistant. The path is empty for the default one.</summary>
public readonly record struct HaDashboardInfo(string Path, string Title);

/// <summary>A view of a dashboard, with what the parameter View of the extension needs to find it.</summary>
public readonly record struct HaViewInfo(string Title, string View);

/// <summary>The cards of a dashboard as Home Assistant stores them, or why there are none.</summary>
/// <param name="Version">Changes with every load.</param>
public sealed record HaDashboardContent(string? Json, string? Error, int Version);

/// <summary>What the weather will be at a time (a day or an hour).</summary>
public readonly record struct HaForecast(DateTime Utc, string Condition, double? Temperature, double? Low);

/// <summary>A room (area) of the house. The sensors are those its settings in Home Assistant name.</summary>
/// <param name="Level">Number of the floor, 0 for the ground floor; null when the room is on none.</param>
/// <param name="Floor">Name of the floor, such as "Garden".</param>
public sealed partial record HaRoom(string Id, string Name, int? Level, string? TemperatureEntity = null, string? HumidityEntity = null, string? Floor = null)
{
    /// <summary>A garden, a terrace or a driveway, by its name or that of its floor: rooms with weather.</summary>
    public bool Outside => OutsideWords().IsMatch(Name) || Floor != null && OutsideWords().IsMatch(Floor);

    [System.Text.RegularExpressions.GeneratedRegex(@"au(ß|ss)en|outdoor|outside|exterior|garten|garden|terrass|balkon|balcon|carport|einfahrt|driveway|innenhof|hof\b|yard|patio|vorgarten",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex OutsideWords();
}

/// <summary>Where an entity belongs: its room and its device.</summary>
/// <param name="Auxiliary">For settings and diagnosis rather than for people.</param>
public readonly record struct HaPlace(string? RoomId, string? DeviceId, bool Auxiliary);

/// <summary>
///     Something that takes or gives energy, as the energy dashboard of Home Assistant has it. Energy is named by
///     statistics (kWh), power by entities; <see cref="Rate" /> is positive towards the house.
/// </summary>
/// <param name="Rate">One sensor for both directions.</param>
/// <param name="RateFrom">Power towards the house where each direction has a sensor of its own, as <paramref name="RateTo" /> away from it.</param>
public sealed record HaEnergyPart(string? EnergyFrom, string? EnergyTo = null, string? Rate = null, bool Inverted = false,
    string? RateFrom = null, string? RateTo = null, string? Charge = null, string? Name = null);

/// <summary>What the energy dashboard of Home Assistant is made of.</summary>
public sealed record HaEnergy(IReadOnlyList<HaEnergyPart> Grid, IReadOnlyList<HaEnergyPart> Solar, IReadOnlyList<HaEnergyPart> Battery,
    IReadOnlyList<HaEnergyPart> Devices)
{
    public static readonly HaEnergy None = new([], [], [], []);
}

/// <summary>
///     In-process bridge between the host's Home Assistant connection (verpixeld) and extensions loaded as
///     plugins. The host keeps this populated from its WebSocket connection; extensions only read it, so the
///     long-lived token never has to live in an extension parameter or a saved layout.
/// </summary>
public static class HomeAssistantBridge
{
    private const int MaxHistoryPoints = 512;

    private static readonly ConcurrentDictionary<string, HaEntityState> States =
        new(StringComparer.OrdinalIgnoreCase);

    // Numeric history is only buffered for entities a graph/sparkline has registered interest in (Watched),
    // to bound memory. Seeded marks entities whose backlog has been fetched from the HA History API.
    private static readonly ConcurrentDictionary<string, List<HaSample>> History =
        new(StringComparer.OrdinalIgnoreCase);

    // Value: how many hours the graphs want to see.
    private static readonly ConcurrentDictionary<string, int> Watched = new(StringComparer.OrdinalIgnoreCase);
    private static readonly ConcurrentDictionary<string, byte> Seeded = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True once the host has authenticated and received an initial state snapshot.</summary>
    public static bool Connected { get; set; }

    public static void Set(string entityId, string state, string? unit, string? friendlyName,
        string? icon = null, string? deviceClass = null, DateTime? lastChangedUtc = null)
    {
        if (string.IsNullOrWhiteSpace(entityId)) return;
        States[entityId] = new HaEntityState(entityId, state ?? string.Empty, unit, friendlyName, icon,
            deviceClass, lastChangedUtc, DateTime.UtcNow);
    }

    public static bool TryGet(string entityId, out HaEntityState value)
    {
        if (!string.IsNullOrWhiteSpace(entityId)) return States.TryGetValue(entityId, out value);
        value = default;
        return false;
    }

    /// <summary>All currently-known entities (used to offer a picker in the GUI).</summary>
    public static IReadOnlyList<HaEntityState> All()
    {
        return States.Values.OrderBy(s => s.EntityId, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static void Clear()
    {
        States.Clear();
        History.Clear();
        Watched.Clear();
        Seeded.Clear();
        Extra.Clear();
        DashboardContents.Clear();
        Forecasts.Clear();
        Precisions = new Dictionary<string, int>();
        Dashboards = [];
        DashboardViews = new Dictionary<string, IReadOnlyList<HaViewInfo>>();
        Rooms = [];
        Places = new Dictionary<string, HaPlace>();
        Energy = null;
        EnergyHours = new Dictionary<string, double[]>();
        _energyWanted = default;
    }

    /// <summary>An extension asked for something the host has not fetched yet.</summary>
    public static event Action? Requested;

    // ── Dashboards ───────────────────────────────────────────────────────────

    private static readonly ConcurrentDictionary<string, HaDashboardContent?> DashboardContents =
        new(StringComparer.OrdinalIgnoreCase);

    private static int _dashboardVersion;

    /// <summary>The dashboards there are, for lists to pick from.</summary>
    public static IReadOnlyList<HaDashboardInfo> Dashboards { get; set; } = [];

    /// <summary>
    ///     Dashboards nobody has to make: they find rooms, weather and energy in Home Assistant by themselves. Those
    ///     with made-up values are there without Home Assistant too.
    /// </summary>
    public static IReadOnlyList<HaDashboardInfo> ReadyMade()
    {
        var german = Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        (string Path, string Title)[] all = german ? [("home", "Zuhause"), ("energy", "Energie"), ("security", "Sicherheit"), ("room", "Raum")]
            : [("home", "Home"), ("energy", "Energy"), ("security", "Security"), ("room", "Room")];
        var demo = all.Select(d => new HaDashboardInfo($"template:{d.Path}-demo", $"{d.Title} (Demo)"));
        return (Connected ? all.Select(d => new HaDashboardInfo("template:" + d.Path, $"{d.Title} ({(german ? "automatisch" : "automatic")})")).Concat(demo) : demo).ToArray();
    }

    /// <summary>What can be picked by itself from a dashboard nobody has to make: the rooms.</summary>
    public static IReadOnlyList<HaViewInfo> ReadyMadeViews(string path)
    {
        if (path == "template:room-demo")
            return Language.StartsWith("de", StringComparison.OrdinalIgnoreCase)
                ? [new("Wohnzimmer", "living"), new("Küche", "kitchen"), new("Schlafzimmer", "bedroom"), new("Kinderzimmer", "kids")]
                : [new("Living room", "living"), new("Kitchen", "kitchen"), new("Bedroom", "bedroom"), new("Kids' room", "kids")];
        if (path != "template:room") return [];
        // Thermostats that never report make no room.
        var used = Places.Where(p => p.Value is { RoomId: not null, Auxiliary: false } && TryGet(p.Key, out var e) && e.State is not ("unavailable" or "unknown" or "") &&
                                     (e.EntityId.StartsWith("light.", StringComparison.OrdinalIgnoreCase) || e.EntityId.StartsWith("climate.", StringComparison.OrdinalIgnoreCase) ||
                                      e.DeviceClass is "temperature" or "window" or "door" or "motion" or "occupancy" or "carbon_dioxide"))
            .Select(p => p.Value.RoomId!).ToHashSet();
        return Rooms.Where(r => used.Contains(r.Id)).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => new HaViewInfo(r.Name, r.Id)).ToArray();
    }

    /// <summary>The views worth showing by the path of their dashboard; a little later than the list of dashboards.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<HaViewInfo>> DashboardViews { get; set; } = new Dictionary<string, IReadOnlyList<HaViewInfo>>();

    /// <summary>Language of Home Assistant, such as "de".</summary>
    public static string Language { get; set; } = "en";

    /// <summary>
    ///     One card of a dashboard drawn by itself as a PNG, for a preview in Home Assistant: the card as JSON, the
    ///     canvas whose letters to use, width and height. Set by the extension "HA Dashboard" once its type is ready;
    ///     null before. The answer is null for a card that cannot be drawn.
    /// </summary>
    public static Func<ICanvas, string, int, int, byte[]?>? CardPicture { get; set; }

    /// <summary>Decimals by entity, as set (or suggested) in Home Assistant.</summary>
    public static IReadOnlyDictionary<string, int> Precisions { get; set; } = new Dictionary<string, int>();

    /// <summary>The cards of a dashboard; null until the host has fetched them (asking makes it do so).</summary>
    public static HaDashboardContent? Dashboard(string path)
    {
        if (DashboardContents.TryGetValue(path, out var content)) return content;
        if (DashboardContents.TryAdd(path, null)) Requested?.Invoke();
        return null;
    }

    /// <summary>The dashboards extensions asked for.</summary>
    public static IReadOnlyList<string> WantedDashboards() => DashboardContents.Keys.ToArray();

    public static void SetDashboard(string path, string? json, string? error = null) =>
        DashboardContents[path] = new HaDashboardContent(json, error, Interlocked.Increment(ref _dashboardVersion));

    // ── The house ────────────────────────────────────────────────────────────

    private static DateTime _energyWanted;

    public static IReadOnlyList<HaRoom> Rooms { get; set; } = [];

    /// <summary>Room and device by entity; without those that are hidden or disabled in Home Assistant.</summary>
    public static IReadOnlyDictionary<string, HaPlace> Places { get; set; } = new Dictionary<string, HaPlace>();

    /// <summary>The energy dashboard; null until the host has read it, which it does after <see cref="WantEnergy" />.</summary>
    public static HaEnergy? Energy { get; set; }

    /// <summary>kWh of today by statistic, for each of the 24 hours (local time).</summary>
    public static IReadOnlyDictionary<string, double[]> EnergyHours { get; set; } = new Dictionary<string, double[]>();

    /// <summary>Something on the wall shows energy; call it again now and then, or the host stops reading it.</summary>
    public static void WantEnergy()
    {
        var isNew = !EnergyWanted;
        _energyWanted = DateTime.UtcNow;
        if (isNew) Requested?.Invoke();
    }

    public static bool EnergyWanted => DateTime.UtcNow - _energyWanted < TimeSpan.FromMinutes(2);

    // ── Weather forecasts ────────────────────────────────────────────────────

    private static readonly ConcurrentDictionary<(string Entity, string Type), (DateTime Asked, IReadOnlyList<HaForecast> Items)>
        Forecasts = new();

    /// <summary>The forecast ("daily", "hourly" or "twice_daily"); empty until the host has fetched it.</summary>
    public static IReadOnlyList<HaForecast> Forecast(string entityId, string type)
    {
        var isNew = !Forecasts.ContainsKey((entityId, type));
        var items = Forecasts.AddOrUpdate((entityId, type), _ => (DateTime.UtcNow, []), (_, old) => (DateTime.UtcNow, old.Items)).Items;
        if (isNew) Requested?.Invoke();
        return items;
    }

    /// <summary>Forecasts something on the wall has asked for in the last minutes.</summary>
    public static IReadOnlyList<(string Entity, string Type)> WantedForecasts() =>
        Forecasts.Where(f => DateTime.UtcNow - f.Value.Asked < TimeSpan.FromMinutes(5)).Select(f => f.Key).ToArray();

    public static void SetForecast(string entityId, string type, IReadOnlyList<HaForecast> items) =>
        Forecasts.AddOrUpdate((entityId, type), _ => (DateTime.UtcNow, items), (_, old) => (old.Asked, items));

    /// <summary>Raised when a persistent notification should appear on the wall.</summary>
    public static event Action<HaNotification>? Notification;

    public static void RaiseNotification(string title, string message,
        string? notificationId = null, string? severity = null) =>
        Notification?.Invoke(new HaNotification(title ?? "", message ?? "", notificationId, severity));

    private static readonly ConcurrentDictionary<string, Dictionary<string, string>> Extra =
        new(StringComparer.OrdinalIgnoreCase);

    public static void SetExtra(string entityId, Dictionary<string, string> attrs)
    {
        if (!string.IsNullOrWhiteSpace(entityId)) Extra[entityId] = attrs;
    }

    public static string? Attr(string entityId, string key)
    {
        if (string.IsNullOrWhiteSpace(entityId) || !Extra.TryGetValue(entityId, out var d)) return null;
        return d.TryGetValue(key, out var v) ? v : null;
    }

    /// <summary>All scalar attributes the host stored for this entity (empty if unknown).</summary>
    public static IReadOnlyDictionary<string, string> Attrs(string entityId)
    {
        if (string.IsNullOrWhiteSpace(entityId) || !Extra.TryGetValue(entityId, out var d))
            return EmptyAttrs;
        return d;
    }

    private static readonly IReadOnlyDictionary<string, string> EmptyAttrs =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    public static bool TryAttrDouble(string entityId, string key, out double value)
    {
        value = 0;
        var s = Attr(entityId, key);
        return s != null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    // ── Numeric history ──────────────────────────────────────────────────────

    /// <summary>Registers interest in an entity's history (called by graph/sparkline extensions each render).</summary>
    /// <param name="hours">How far back; the longest of all graphs of this entity counts.</param>
    public static void RequestHistory(string entityId, int hours = 6)
    {
        if (string.IsNullOrWhiteSpace(entityId)) return;
        if (Watched.TryGetValue(entityId, out var has) && has >= hours) return;
        Watched[entityId] = hours;
        Seeded.TryRemove(entityId, out _);
        Requested?.Invoke();
    }

    /// <summary>The hours the graphs of an entity show.</summary>
    public static int HistoryHours(string entityId) => Watched.GetValueOrDefault(entityId, 6);

    public static bool IsWatched(string entityId)
    {
        return !string.IsNullOrEmpty(entityId) && Watched.ContainsKey(entityId);
    }

    /// <summary>Watched entities whose backlog hasn't been seeded from the History API yet.</summary>
    public static IReadOnlyList<string> GetUnseededWatched()
    {
        return Watched.Keys.Where(k => !Seeded.ContainsKey(k)).ToArray();
    }

    public static void MarkSeeded(string entityId)
    {
        if (!string.IsNullOrWhiteSpace(entityId)) Seeded[entityId] = 1;
    }

    /// <summary>Appends a live sample (no-op if the entity isn't being watched by a graph).</summary>
    public static void AddSample(string entityId, double value, DateTime utc)
    {
        if (!IsWatched(entityId)) return;
        var list = History.GetOrAdd(entityId, _ => new List<HaSample>(MaxHistoryPoints));
        lock (list)
        {
            if (list.Count > 0 && utc <= list[^1].Utc) utc = list[^1].Utc.AddMilliseconds(1);
            list.Add(new HaSample(utc, value));
            if (list.Count > MaxHistoryPoints) Thin(entityId, list);
        }
    }

    /// <summary>Merges a fetched backlog (from the History API) with any live samples already collected.</summary>
    public static void SeedHistory(string entityId, IEnumerable<HaSample> samples)
    {
        if (string.IsNullOrWhiteSpace(entityId)) return;
        var list = History.GetOrAdd(entityId, _ => new List<HaSample>(MaxHistoryPoints));
        lock (list)
        {
            var merged = samples.Concat(list).OrderBy(s => s.Utc).ToList();
            list.Clear();
            list.AddRange(merged);
            if (list.Count > MaxHistoryPoints) Thin(entityId, list);
        }
    }

    /// <summary>
    ///     A sensor that reports every second fills the list within minutes. Dropping the oldest would leave a graph
    ///     of hours with those minutes only, so every stretch of time keeps its last value instead.
    /// </summary>
    private static void Thin(string entityId, List<HaSample> list)
    {
        var end = list[^1].Utc;
        var start = end.AddHours(-HistoryHours(entityId));
        var step = (end - start) / (MaxHistoryPoints / 2);
        var kept = list.Where(s => s.Utc >= start).GroupBy(s => (s.Utc - start).Ticks / step.Ticks).Select(g => g.Last()).ToList();
        list.Clear();
        list.AddRange(kept);
    }

    public static HaSample[] GetHistory(string entityId)
    {
        if (string.IsNullOrEmpty(entityId) || !History.TryGetValue(entityId, out var list))
            return Array.Empty<HaSample>();
        lock (list) return list.ToArray();
    }
}
