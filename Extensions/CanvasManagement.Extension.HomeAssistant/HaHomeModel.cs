using System.Text.RegularExpressions;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>A room as the ready-made dashboard shows it.</summary>
/// <param name="Temperature">As Home Assistant has it; <paramref name="Celsius" /> is the same for the colour.</param>
internal sealed record HomeRoom(string Name, double? Temperature, double? Celsius, double? Humidity, int LightsOn, bool Open);

internal sealed record HomePerson(string Name, bool Home);

/// <summary>Everything the ready-made dashboard "Home" shows, from Home Assistant or made up.</summary>
internal sealed record HomeModel(string? Condition, double? Outside, IReadOnlyList<HaForecast> Days, IReadOnlyList<HomeRoom> Rooms,
    int LightsOn, IReadOnlyList<string> Open, IReadOnlyList<string> Alarms, IReadOnlyList<HomePerson> People, bool HasOpenings, bool HasLights,
    bool Night);

/// <summary>
///     Finds out which of the thousands of entities are worth showing: the sensor that measures the air of a room and
///     not the chip of a plug, doors and windows, lights, people and the weather.
/// </summary>
internal sealed partial class HomePlan
{
    private sealed record Room(string Name, string[] Temperatures, string? RoomHumidity, (string Id, string Device)[] Lights, string[] Openings);

    private string? _weather;
    private Room[] _rooms = [];
    private (string Id, string Name)[] _openings = [], _alarms = [];
    private (string Id, string Device)[] _lights = [];
    private string[] _people = [];

    [GeneratedRegex("device_temp|chip|cpu|proze?ssor|board|boiler|kessel|vorlauf|r(ue|u)cklauf|supply|return_temp|flow_temp|water|wasser|target|soll|setpoint|dew|taupunkt|feels|gef(ue|u)hlt|fridge|freezer|gefrier|kuehl|kuhl|oven|backofen|min_temp|max_temp",
        RegexOptions.IgnoreCase)]
    private static partial Regex NotAir();

    /// <param name="use">Entities that count more than what would be found.</param>
    /// <param name="leaveOut">Entities that are never shown.</param>
    public static HomePlan Make(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        var places = HomeAssistantBridge.Places;
        var all = HomeAssistantBridge.All().Where(e => !leaveOut.Contains(e.EntityId)).ToArray();
        // Hidden entities have no place but are in the states, like those that are in no registry at all.
        var byDevice = all.Where(e => places.TryGetValue(e.EntityId, out var p) && p.DeviceId != null).ToLookup(e => places[e.EntityId].DeviceId!);
        HaPlace PlaceOf(string id) => places.GetValueOrDefault(id);
        bool Shown(HaEntityState e) => use.Contains(e.EntityId) || places.TryGetValue(e.EntityId, out var p) && !p.Auxiliary;
        bool Is(HaEntityState e, string domain, params string[] classes) =>
            HaState.DomainOf(e.EntityId) == domain && (classes.Length == 0 || classes.Contains(e.DeviceClass));

        int Score(HaEntityState e, HaRoom room)
        {
            if (use.Contains(e.EntityId)) return 100;
            if (e.EntityId.Equals(room.TemperatureEntity, StringComparison.OrdinalIgnoreCase)) return 90;
            if (NotAir().IsMatch(e.EntityId)) return -1;
            if (Is(e, "climate")) return 30;
            var device = PlaceOf(e.EntityId).DeviceId is { } id ? byDevice[id].ToArray() : [];
            // A plug or a relay measures its own warmth.
            if (device.Any(x => Is(x, "sensor", "power", "current") || Is(x, "light"))) return -1;
            if (device.Any(x => Is(x, "sensor", "humidity") && !NotAir().IsMatch(x.EntityId))) return 40;
            return device.Any(x => Is(x, "switch")) ? 5 : device.Any(x => Is(x, "binary_sensor", "motion", "occupancy")) ? 15 : 20;
        }

        bool Measures(HaEntityState e) => Is(e, "sensor", "temperature") || Is(e, "climate") && HomeAssistantBridge.Attr(e.EntityId, "current_temperature") != null;
        var inRoom = all.Where(e => Shown(e) && PlaceOf(e.EntityId).RoomId != null).ToLookup(e => PlaceOf(e.EntityId).RoomId!);
        (string, string) Light(HaEntityState e) => (e.EntityId, PlaceOf(e.EntityId).DeviceId ?? e.EntityId);

        var rooms = HomeAssistantBridge.Rooms
            // The ground floor first, then up, then the cellar, then what is on no floor.
            .OrderBy(r => r.Level switch { null => 1000, < 0 => 500 - r.Level.Value, _ => r.Level.Value })
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new Room(r.Name,
                inRoom[r.Id].Where(Measures).Select(e => (e.EntityId, Score: Score(e, r))).Where(e => e.Score >= 0)
                    .OrderByDescending(e => e.Score).ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).ToArray(),
                r.HumidityEntity ?? inRoom[r.Id].Where(e => Is(e, "sensor", "humidity") && !NotAir().IsMatch(e.EntityId)).OrderByDescending(e => use.Contains(e.EntityId))
                    .ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).FirstOrDefault(),
                inRoom[r.Id].Where(e => Is(e, "light")).Select(Light).ToArray(),
                inRoom[r.Id].Where(IsOpening).Select(e => e.EntityId).ToArray()))
            .ToArray();

        string NameOf(HaEntityState e) =>
            PlaceOf(e.EntityId).RoomId is { } id && HomeAssistantBridge.Rooms.FirstOrDefault(r => r.Id == id) is { } room ? room.Name : e.FriendlyName ?? e.EntityId;
        bool IsOpening(HaEntityState e) => Is(e, "binary_sensor", "window", "door", "garage_door", "opening") && !NotAir().IsMatch(e.EntityId);

        return new HomePlan
        {
            _rooms = rooms,
            _weather = all.Where(e => Is(e, "weather") && !HaState.Missing(e.State))
                .OrderByDescending(e => use.Contains(e.EntityId)).ThenByDescending(e => e.EntityId is "weather.home" or "weather.forecast_home")
                .ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).FirstOrDefault(),
            _openings = all.Where(e => Shown(e) && (IsOpening(e) || Is(e, "lock"))).Select(e => (e.EntityId, NameOf(e))).ToArray(),
            _alarms = all.Where(e => Shown(e) && (Is(e, "binary_sensor", "smoke", "gas", "carbon_monoxide", "moisture") || Is(e, "alarm_control_panel")))
                .Select(e => (e.EntityId, NameOf(e))).ToArray(),
            _lights = all.Where(e => Is(e, "light") && Shown(e) && PlaceOf(e.EntityId).RoomId != null).Select(Light).ToArray(),
            _people = all.Where(e => Is(e, "person")).Select(e => e.EntityId).ToArray()
        };
    }

    public HomeModel Read()
    {
        static string State(string id) => HomeAssistantBridge.TryGet(id, out var e) ? e.State : "";
        static int On((string Id, string Device)[] lights) => lights.Where(l => State(l.Id) == "on").Select(l => l.Device).Distinct().Count();
        static bool IsOpen(string id) => State(id) is "on" or "unlocked" or "open";
        static double? Percent(string? id) => id != null && HaState.TryNumber(State(id), out var v) && v is > 0 and <= 100 ? v : null;

        var rooms = new List<HomeRoom>();
        foreach (var room in _rooms)
        {
            var warmth = room.Temperatures.Select(Temperature).FirstOrDefault(t => t != null);
            var open = room.Openings.Any(IsOpen);
            if (warmth == null && room.Lights.Length == 0 && room.Openings.Length == 0) continue;
            rooms.Add(new HomeRoom(room.Name, warmth?.Value, warmth?.Celsius, warmth == null ? null : Percent(room.RoomHumidity), On(room.Lights), open));
        }
        // A wall full of rooms that only have a lamp says little; they help out where hardly any measures.
        if (rooms.Count(r => r.Temperature != null) >= 3) rooms.RemoveAll(r => r.Temperature == null);

        double? outside = _weather != null && HomeAssistantBridge.TryAttrDouble(_weather, "temperature", out var degrees) ? degrees : null;
        return new HomeModel(_weather == null ? null : State(_weather), outside,
            _weather == null ? [] : HomeAssistantBridge.Forecast(_weather, "daily").Where(d => d.Utc.ToLocalTime().Date >= DateTime.Today).ToArray(),
            rooms, On(_lights),
            _openings.Where(o => IsOpen(o.Id)).Select(o => o.Name).Distinct().ToArray(),
            _alarms.Where(a => State(a.Id) is "on" or "triggered").Select(a => a.Name).Distinct().ToArray(),
            _people.Where(p => !HaState.Missing(State(p))).Select(p => new HomePerson(HomeAssistantBridge.TryGet(p, out var e) ? e.FriendlyName ?? p : p, State(p) == "home")).ToArray(),
            _openings.Length > 0, _lights.Length > 0, State("sun.sun") is { Length: > 0 } sun ? sun == "below_horizon" : DateTime.Now.Hour is < 7 or >= 20);
    }

    /// <summary>Degrees as Home Assistant has them, if air can be that warm; broken sensors say 999 or -48.</summary>
    private static (double Value, double Celsius)? Temperature(string id)
    {
        if (!HomeAssistantBridge.TryGet(id, out var e)) return null;
        var text = HaState.DomainOf(id) == "climate" ? HomeAssistantBridge.Attr(id, "current_temperature") : e.State;
        if (!HaState.TryNumber(text, out var value)) return null;
        var celsius = IsFahrenheit(e.Unit, value) ? (value - 32) / 1.8 : value;
        return celsius is > -35 and < 55 ? (value, celsius) : null;
    }

    /// <summary>A thermostat does not say its unit, but nobody lives at 45 °C.</summary>
    private static bool IsFahrenheit(string? unit, double value) => unit?.Contains('F') ?? value > 45;
}

/// <summary>A home that does not exist, so a wall has something to show before there is a Home Assistant.</summary>
internal static class HomeDemo
{
    private static readonly string[] Sky = ["sunny", "partlycloudy", "rainy", "snowy", "clear-night", "lightning-rainy", "cloudy"];

    public static HomeModel At(double seconds)
    {
        var german = HomeAssistantBridge.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        string[] names = german ? ["Wohnzimmer", "Küche", "Bad", "Schlafzimmer", "Kinderzimmer", "Büro", "Flur", "Garten"]
            : ["Living room", "Kitchen", "Bathroom", "Bedroom", "Kids' room", "Office", "Hallway", "Garden"];
        double[] warm = [21.6, 22.4, 23.8, 18.3, 21.1, 22.9, 19.7, 9.4], damp = [46, 52, 64, 51, 48, 41, 47, 78];
        var weather = (int)(seconds / 20) % Sky.Length;
        // Every few seconds something happens somewhere.
        bool Now(int room, int every, int lasts) => (int)(seconds / 4 + room * 5) % every < lasts;
        var rooms = names.Select((n, i) => (Name: n, Warm: Math.Round(warm[i] + 0.4 * Math.Sin(seconds / 25 + i * 1.7), 1))).Select((r, i) => new HomeRoom(r.Name, r.Warm, r.Warm,
            Math.Round(damp[i] + 2 * Math.Sin(seconds / 33 + i)),
            i < 7 && Now(i, 9, 4) ? 1 + i % 3 : 0, i is 1 or 3 && Now(i, 13, 4))).ToArray();
        var today = DateTime.Today.AddHours(12).ToUniversalTime();
        double[] high = [19, 17, 13, 1, 12, 16, 15];
        return new HomeModel(Sky[weather], high[weather],
            Enumerable.Range(0, 5).Select(i => new HaForecast(today.AddDays(i), Sky[new[] { 0, 1, 2, 6, 5 }[i]], 19 - i * 2, 9 - i)).ToArray(),
            rooms, rooms.Sum(r => r.LightsOn), rooms.Where(r => r.Open).Select(r => r.Name).ToArray(), [],
            [new("Anna", true), new("Ben", (int)(seconds / 30) % 2 == 0), new("Mia", true)], true, true, Sky[weather] == "clear-night");
    }
}
