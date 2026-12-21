using System.Text.RegularExpressions;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>
///     The entities of a home by what they are for: the sensor that measures the air of a room and not the chip of a
///     plug, the doors of the house and not that of the dryer, people in front of a camera and not every leaf.
/// </summary>
/// <param name="use">Entities that count more than what would be found.</param>
/// <param name="leaveOut">Entities that are never shown.</param>
internal sealed partial class HaHouse(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
{
    private readonly IReadOnlyDictionary<string, HaPlace> _places = HomeAssistantBridge.Places;
    private readonly Dictionary<string, HaRoom> _roomById = HomeAssistantBridge.Rooms.DistinctBy(r => r.Id).ToDictionary(r => r.Id);
    private ILookup<string, HaEntityState>? _byDevice, _byRoom;

    public HaEntityState[] All { get; } = HomeAssistantBridge.All().Where(e => !leaveOut.Contains(e.EntityId)).ToArray();

    /// <summary>Warm, but no air: a body, or the weather of a whole town.</summary>
    [GeneratedRegex(@"haut|skin|body|k(ö|oe|o)rper|withings|fever|fieber", RegexOptions.IgnoreCase)]
    private static partial Regex NoRoom();

    [GeneratedRegex(@"openweathermap|owm|weather|wetter|forecast|met_no|pirate|accuweather|dwd|outdoor|outside|au(ß|ss)en", RegexOptions.IgnoreCase)]
    private static partial Regex Weather();

    [GeneratedRegex("device_temp|chip|cpu|proze?ssor|board|boiler|kessel|vorlauf|r(ue|u)cklauf|supply|return_temp|flow_temp|water|wasser|target|soll|setpoint|dew|taupunkt|feels|gef(ue|u)hlt|fridge|freezer|gefrier|kuehl|kuhl|oven|backofen|min_temp|max_temp",
        RegexOptions.IgnoreCase)]
    private static partial Regex NotAir();

    /// <summary>Things with a door that is no door of the house. A laundry room still has windows.</summary>
    [GeneratedRegex("trockner|dryer|waschmasch|washing_?machine|washer|sp(ue|u|ü)l(er|masch)|fridge|refrigerat|freezer|gefrier|k(ue|u|ü)hlschr|oven|backofen|microwave|mikrowelle|vacuum|staubsaug|saugrob|briefkasten|mailbox|letterbox",
        RegexOptions.IgnoreCase)]
    private static partial Regex Appliance();

    /// <summary>What a tablet or a browser sees, and what a camera takes for a motion.</summary>
    [GeneratedRegex("camera_motion|kiosk|focus|doorbell|browser_mod", RegexOptions.IgnoreCase)]
    private static partial Regex NotMotion();

    [GeneratedRegex(@"person_occupancy(_\d+)?$", RegexOptions.IgnoreCase)]
    public static partial Regex SeesPerson();

    [GeneratedRegex(@"doorbell|t(ue|u)rklingel|haus.*klingel", RegexOptions.IgnoreCase)]
    private static partial Regex Bell();

    // Hidden entities have no place but are in the states, like those that are in no registry at all.
    private ILookup<string, HaEntityState> ByDevice => _byDevice ??= All.Where(e => PlaceOf(e.EntityId).DeviceId != null).ToLookup(e => PlaceOf(e.EntityId).DeviceId!);

    private ILookup<string, HaEntityState> ByRoom => _byRoom ??= All.Where(e => Shown(e) && PlaceOf(e.EntityId).RoomId != null).ToLookup(e => PlaceOf(e.EntityId).RoomId!);

    public HaPlace PlaceOf(string id) => _places.GetValueOrDefault(id);

    public bool Shown(HaEntityState e) => use.Contains(e.EntityId) || _places.TryGetValue(e.EntityId, out var p) && !p.Auxiliary;

    public static bool Is(HaEntityState e, string domain, params string[] classes) =>
        HaState.DomainOf(e.EntityId) == domain && (classes.Length == 0 || classes.Contains(e.DeviceClass));

    /// <summary>All of the device the entity belongs to, with what is only for diagnosis.</summary>
    public IEnumerable<HaEntityState> Beside(HaEntityState e) => PlaceOf(e.EntityId).DeviceId is { } id ? ByDevice[id] : [];

    public IEnumerable<HaEntityState> In(HaRoom room) => ByRoom[room.Id];

    /// <summary>The ground floor first, then up, then the cellar, then what is on no floor, then the garden.</summary>
    public static IEnumerable<HaRoom> Rooms => HomeAssistantBridge.Rooms
        .OrderBy(r => r.Outside).ThenBy(r => r.Level switch { null => 1000, < 0 => 500 - r.Level.Value, _ => r.Level.Value })
        .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase);

    // ── What it is ────────────────────────────────────────────────────────────

    public static bool IsOpening(HaEntityState e) =>
        (Is(e, "binary_sensor", "window", "door", "garage_door", "opening") || Is(e, "cover", "garage", "gate", "door")) &&
        !Appliance().IsMatch(e.EntityId) && !Appliance().IsMatch(e.FriendlyName ?? "");

    public static bool IsDanger(HaEntityState e) => Is(e, "binary_sensor", "smoke", "gas", "carbon_monoxide", "moisture");

    public static bool IsBell(HaEntityState e) => Is(e, "event") && (e.DeviceClass == "doorbell" || Bell().IsMatch(e.EntityId));

    public bool IsMotion(HaEntityState e)
    {
        if (!Is(e, "binary_sensor", "motion", "occupancy", "presence") || NotMotion().IsMatch(e.EntityId) || NotMotion().IsMatch(e.FriendlyName ?? "")) return false;
        // A camera that knows people also reports cars, cats and rain.
        return use.Contains(e.EntityId) || SeesPerson().IsMatch(e.EntityId) || !Beside(e).Any(x => SeesPerson().IsMatch(x.EntityId));
    }

    // ── Warmth ────────────────────────────────────────────────────────────────

    private int Score(HaEntityState e, HaRoom room)
    {
        if (use.Contains(e.EntityId)) return 100;
        if (e.EntityId.Equals(room.TemperatureEntity, StringComparison.OrdinalIgnoreCase)) return 90;
        if (NotAir().IsMatch(e.EntityId) || NoRoom().IsMatch(e.EntityId) || NoRoom().IsMatch(e.FriendlyName ?? "")) return -1;
        var device = Beside(e).ToArray();
        if (IsWeather(e, room)) return -1;
        if (Is(e, "climate")) return 30;
        // A plug or a relay measures its own warmth.
        if (device.Any(x => Is(x, "sensor", "power", "current") || Is(x, "light"))) return -1;
        if (device.Any(x => Is(x, "sensor", "humidity") && !NotAir().IsMatch(x.EntityId))) return 40;
        return device.Any(x => Is(x, "switch")) ? 5 : device.Any(x => Is(x, "binary_sensor", "motion", "occupancy")) ? 15 : 20;
    }

    /// <summary>What measures the air of a room, the best first; another one helps out while it is away.</summary>
    public string[] Temperatures(HaRoom room) => In(room)
        .Where(e => Is(e, "sensor", "temperature") || Is(e, "climate") && HomeAssistantBridge.Attr(e.EntityId, "current_temperature") != null)
        .Select(e => (e.EntityId, Score: Score(e, room))).Where(e => e.Score >= 0)
        .OrderByDescending(e => e.Score).ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).ToArray();

    /// <summary>In a room with a roof neither the forecast nor a weather station tells how warm or damp it is.</summary>
    private bool IsWeather(HaEntityState e, HaRoom room) =>
        !room.Outside && (Weather().IsMatch(e.EntityId) || Weather().IsMatch(e.FriendlyName ?? "") ||
                          Beside(e).Any(x => Is(x, "sensor", "pressure", "atmospheric_pressure", "wind_speed", "precipitation", "precipitation_intensity")));

    public string? Humidity(HaRoom room) => room.HumidityEntity ?? In(room).Where(e => Is(e, "sensor", "humidity") && !NotAir().IsMatch(e.EntityId) && !IsWeather(e, room))
        .OrderByDescending(e => use.Contains(e.EntityId)).ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).FirstOrDefault();

    // ── Names ─────────────────────────────────────────────────────────────────

    /// <summary>The room, as that says most; else the name without what it measures.</summary>
    public string NameOf(HaEntityState e) =>
        PlaceOf(e.EntityId).RoomId is { } id && _roomById.TryGetValue(id, out var room) ? room.Name : Short(e.FriendlyName ?? e.EntityId);

    /// <summary>The thing within its room: "OG - Kitchen - Ceiling Light" in the kitchen is the ceiling.</summary>
    public static string ThingOf(HaEntityState e, string room)
    {
        var name = Floor().Replace(Short(e.FriendlyName ?? e.EntityId), "");
        foreach (var known in new[] { room, Floor().Replace(room, "") })
            if (name.Length > known.Length + 2 && name.StartsWith(known, StringComparison.OrdinalIgnoreCase) && !char.IsLetterOrDigit(name[known.Length]))
                return name[known.Length..].TrimStart(' ', '-', ':', '–');
        return name;
    }

    private static string Short(string name)
    {
        for (var shorter = What().Replace(name, ""); shorter != name && shorter.Length > 1; shorter = What().Replace(name, "")) name = shorter;
        return name;
    }

    [GeneratedRegex(@"[\s-]+(belegung|occupancy|person|motion|bewegung|bewegungsmelder|t(ü|ue)rkontakt|fensterkontakt|kontakt|contact|licht|light|doorbell( \d+)?)$", RegexOptions.IgnoreCase)]
    private static partial Regex What();

    [GeneratedRegex(@"^\p{Lu}{2}\s+-\s+")]
    private static partial Regex Floor();

    // ── States of now ─────────────────────────────────────────────────────────

    public static string State(string id) => HomeAssistantBridge.TryGet(id, out var e) ? e.State : "";

    public static bool IsOpen(string id) => State(id) is "on" or "unlocked" or "unlocking" or "open" or "opening" or "closing" or "jammed";

    /// <summary>It does not report, so nobody knows; that must not look like "closed".</summary>
    public static bool IsSilent(string id) => HaState.Missing(State(id));

    public static double? Percent(string? id) => id != null && HaState.TryNumber(State(id), out var v) && v is > 0 and <= 100 ? v : null;

    /// <summary>Degrees as Home Assistant has them, if air can be that warm; broken sensors say 999 or -48.</summary>
    public static (double Value, double Celsius)? Temperature(string id)
    {
        if (!HomeAssistantBridge.TryGet(id, out var e)) return null;
        if (HaState.DomainOf(id) != "climate") return HaState.TryNumber(e.State, out var value) ? Temperature(value, e.Unit) : null;
        if (!HomeAssistantBridge.TryAttrDouble(id, "current_temperature", out var now)) return null;
        // A thermostat does not say its unit. Set to 18 it counts in Celsius, and then 68 is the water of a boiler.
        var fahrenheit = HomeAssistantBridge.TryAttrDouble(id, "temperature", out var target) ? target > 45 : now > 45;
        // A heating circuit tells the water it sends, not the air of a room.
        return Temperature(now, fahrenheit ? "°F" : "°C") is { Celsius: <= 35 } air ? air : null;
    }

    public static (double Value, double Celsius)? Temperature(double value, string? unit)
    {
        // Without a unit: nobody lives at 45 °C.
        var celsius = unit?.Contains('F') ?? value > 45 ? (value - 32) / 1.8 : value;
        return celsius is > -35 and < 55 ? (value, celsius) : null;
    }

    /// <summary>
    ///     The first of the sensors (the best first) that measures now. Indoors one that says 5 or 35 degrees only
    ///     helps out: it is more likely to hang at a window or lie in the sun than the room to be that cold.
    /// </summary>
    public static (string Id, double Value, double Celsius)? Warmth(IEnumerable<string> sensors, bool outside)
    {
        (string, double, double)? fallback = null;
        foreach (var id in sensors)
            if (Temperature(id) is { } t)
            {
                if (outside || t.Celsius is >= 12 and <= 32) return (id, t.Value, t.Celsius);
                fallback ??= (id, t.Value, t.Celsius);
            }
        return fallback;
    }
}
