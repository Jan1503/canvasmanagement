using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>A room as the ready-made dashboard shows it.</summary>
/// <param name="Temperature">As Home Assistant has it; <paramref name="Celsius" /> is the same for the colour.</param>
internal sealed record HomeRoom(string Name, double? Temperature, double? Celsius, double? Humidity, int LightsOn, bool Open);

internal sealed record HomePerson(string Name, bool Home);

/// <summary>Everything the ready-made dashboard "Home" shows, from Home Assistant or made up.</summary>
/// <param name="Silent">Doors and windows that do not report.</param>
internal sealed record HomeModel(string? Condition, double? Outside, IReadOnlyList<HaForecast> Days, IReadOnlyList<HomeRoom> Rooms,
    int LightsOn, IReadOnlyList<string> Open, IReadOnlyList<string> Alarms, IReadOnlyList<HomePerson> People, bool HasOpenings, bool HasLights,
    bool Night, int Silent = 0);

/// <summary>The entities behind the ready-made dashboard "Home".</summary>
internal sealed class HomePlan
{
    private sealed record Room(string Name, string[] Temperatures, string? RoomHumidity, (string Id, string Device)[] Lights, string[] Openings);

    private string? _weather;
    private Room[] _rooms = [];
    private (string Id, string Name)[] _openings = [], _alarms = [];
    private (string Id, string Device)[] _lights = [];
    private string[] _people = [];

    public static HomePlan Make(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        var house = new HaHouse(use, leaveOut);
        (string, string) Light(HaEntityState e) => (e.EntityId, house.PlaceOf(e.EntityId).DeviceId ?? e.EntityId);

        return new HomePlan
        {
            _rooms = HaHouse.Rooms.Select(r => new Room(r.Name, house.Temperatures(r), house.Humidity(r),
                house.In(r).Where(e => HaHouse.Is(e, "light")).Select(Light).ToArray(),
                house.In(r).Where(HaHouse.IsOpening).Select(e => e.EntityId).ToArray())).ToArray(),
            _weather = house.All.Where(e => HaHouse.Is(e, "weather") && !HaState.Missing(e.State))
                .OrderByDescending(e => use.Contains(e.EntityId)).ThenByDescending(e => e.EntityId is "weather.home" or "weather.forecast_home")
                .ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).FirstOrDefault(),
            _openings = house.All.Where(e => house.Shown(e) && (HaHouse.IsOpening(e) || HaHouse.Is(e, "lock"))).Select(e => (e.EntityId, house.NameOf(e))).ToArray(),
            _alarms = house.All.Where(e => house.Shown(e) && (HaHouse.IsDanger(e) || HaHouse.Is(e, "alarm_control_panel")))
                .Select(e => (e.EntityId, house.NameOf(e))).ToArray(),
            _lights = house.All.Where(e => HaHouse.Is(e, "light") && house.Shown(e) && house.PlaceOf(e.EntityId).RoomId != null).Select(Light).ToArray(),
            _people = house.All.Where(e => HaHouse.Is(e, "person")).Select(e => e.EntityId).ToArray()
        };
    }

    public HomeModel Read()
    {
        static int On((string Id, string Device)[] lights) => lights.Where(l => HaHouse.State(l.Id) == "on").Select(l => l.Device).Distinct().Count();

        var rooms = new List<HomeRoom>();
        foreach (var room in _rooms)
        {
            var warmth = room.Temperatures.Select(HaHouse.Temperature).FirstOrDefault(t => t != null);
            var open = room.Openings.Any(HaHouse.IsOpen);
            if (warmth == null && room.Lights.Length == 0 && room.Openings.Length == 0) continue;
            rooms.Add(new HomeRoom(room.Name, warmth?.Value, warmth?.Celsius, warmth == null ? null : HaHouse.Percent(room.RoomHumidity), On(room.Lights), open));
        }
        // A wall full of rooms that only have a lamp says little; they help out where hardly any measures.
        if (rooms.Count(r => r.Temperature != null) >= 3) rooms.RemoveAll(r => r.Temperature == null);

        double? outside = _weather != null && HomeAssistantBridge.TryAttrDouble(_weather, "temperature", out var degrees) ? degrees : null;
        return new HomeModel(_weather == null ? null : HaHouse.State(_weather), outside,
            _weather == null ? [] : HomeAssistantBridge.Forecast(_weather, "daily").Where(d => d.Utc.ToLocalTime().Date >= DateTime.Today).ToArray(),
            rooms, On(_lights),
            _openings.Where(o => HaHouse.IsOpen(o.Id)).Select(o => o.Name).Distinct().ToArray(),
            _alarms.Where(a => HaHouse.State(a.Id) is "on" or "triggered").Select(a => a.Name).Distinct().ToArray(),
            _people.Where(p => !HaHouse.IsSilent(p)).Select(p => new HomePerson(HomeAssistantBridge.TryGet(p, out var e) ? e.FriendlyName ?? p : p, HaHouse.State(p) == "home")).ToArray(),
            _openings.Length > 0, _lights.Length > 0, HaHouse.State("sun.sun") is { Length: > 0 } sun ? sun == "below_horizon" : DateTime.Now.Hour is < 7 or >= 20,
            _openings.Count(o => HaHouse.IsSilent(o.Id)));
    }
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
