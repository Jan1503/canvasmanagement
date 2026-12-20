using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>Everything the ready-made dashboard "Room" shows of one room, from Home Assistant or made up.</summary>
/// <param name="Temperature">As Home Assistant has it; <paramref name="Celsius" /> is the same for the colour.</param>
/// <param name="Day">The temperature of the last 24 hours, the value of now at the end.</param>
internal sealed record RoomModel(string Name, double? Temperature, double? Celsius, double? Humidity, IReadOnlyList<HaSample> Day, bool Light, IReadOnlyList<HaTile> Tiles);

/// <summary>The entities behind the ready-made dashboard "Room", for every room of the house.</summary>
internal sealed class RoomPlan
{
    private const int Hours = 24;

    private sealed record Room(string Id, string Name, string[] Temperatures, string? Humidity, (string Id, string Device, string Name)[] Lights, string[] Openings,
        string[] Climates, string[] Blinds, string[] Air, string[] Motions, string[] Players);

    private Room[] _rooms = [];

    public static RoomPlan Make(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        var house = new HaHouse(use, leaveOut);
        return new RoomPlan
        {
            _rooms = HaHouse.Rooms.Select(r =>
            {
                string[] Of(Func<HaEntityState, bool> which) => house.In(r).Where(which).OrderByDescending(e => use.Contains(e.EntityId)).Select(e => e.EntityId).ToArray();
                return new Room(r.Id, r.Name, house.Temperatures(r), house.Humidity(r),
                    house.In(r).Where(e => HaHouse.Is(e, "light")).Select(e => (e.EntityId, house.PlaceOf(e.EntityId).DeviceId ?? e.EntityId, HaHouse.ThingOf(e, r.Name))).ToArray(),
                    Of(HaHouse.IsOpening), Of(e => HaHouse.Is(e, "climate")), Of(e => HaHouse.Is(e, "cover") && !HaHouse.IsOpening(e)),
                    Of(e => HaHouse.Is(e, "sensor", "carbon_dioxide")), Of(house.IsMotion), Of(e => HaHouse.Is(e, "media_player")));
            }).ToArray()
        };
    }

    /// <summary>The wanted room, or the one whose turn it is of all that have something to tell.</summary>
    public RoomModel? Read(string view, int page)
    {
        Room? room;
        if (view.Length > 0)
            room = _rooms.FirstOrDefault(r => r.Id.Equals(view, StringComparison.OrdinalIgnoreCase)) ?? _rooms.FirstOrDefault(r => r.Name.Equals(view, StringComparison.OrdinalIgnoreCase));
        else
        {
            var telling = _rooms.Where(r => Warmth(r) != null).ToArray();
            if (telling.Length == 0) telling = _rooms.Where(r => r.Lights.Length + r.Openings.Length + r.Motions.Length > 0).ToArray();
            room = telling.Length == 0 ? null : telling[page % telling.Length];
        }
        if (room == null) return null;

        var found = Warmth(room);
        (double Value, double Celsius)? warmth = found is { } f ? (f.Value, f.Celsius) : null;
        return new RoomModel(room.Name, warmth?.Value, warmth?.Celsius, HaHouse.Percent(room.Humidity), found is { } x ? Day(x.Id, x.Value) : [],
            room.Lights.Any(l => HaHouse.State(l.Id) == "on"), Tiles(room));
    }

    private static (string Id, double Value, double Celsius)? Warmth(Room room)
    {
        foreach (var id in room.Temperatures)
            if (HaHouse.Temperature(id) is { } t) return (id, t.Value, t.Celsius);
        return null;
    }

    private static HaSample[] Day(string id, double now)
    {
        // A thermostat has its temperature in an attribute, of which there is no history.
        if (HaState.DomainOf(id) == "climate") return [];
        HomeAssistantBridge.RequestHistory(id, Hours);
        var unit = HomeAssistantBridge.TryGet(id, out var e) ? e.Unit : null;
        var since = DateTime.UtcNow.AddHours(-Hours);
        var samples = HomeAssistantBridge.GetHistory(id).Where(s => s.Utc >= since && HaHouse.Temperature(s.Value, unit) != null).ToArray();
        return samples.Length == 0 ? [] : [.. samples, new HaSample(DateTime.UtcNow, now)];
    }

    private static string T(string german, string english) => HaTemplate.T(german, english);

    private static List<HaTile> Tiles(Room room)
    {
        var tiles = new List<HaTile>();
        if (room.Lights.Length > 0)
        {
            var on = room.Lights.Where(l => HaHouse.State(l.Id) == "on").DistinctBy(l => l.Device).Select(l => l.Name).Distinct().ToArray();
            tiles.Add(LightTile(on));
        }
        if (room.Openings.Length > 0)
        {
            var open = room.Openings.Count(HaHouse.IsOpen);
            var silent = room.Openings.Count(HaHouse.IsSilent);
            tiles.Add(open > 0 ? new HaTile("window-open-variant", HaState.Red, T("Fenster/Türen", "Doors, windows"), true, open == 1 ? T("Offen", "Open") : T($"{open} offen", $"{open} open"))
                : silent > 0 ? new HaTile("window-closed-variant", HaState.Amber, T("Fenster/Türen", "Doors, windows"), true, T($"{silent} ohne Meldung", $"{silent} not reporting"), "?")
                : new HaTile("window-closed-variant", HaState.Green, T("Fenster/Türen", "Doors, windows"), false, T("Zu", "Closed")));
        }
        if (room.Climates.FirstOrDefault(c => !HaHouse.IsSilent(c)) is { } climate)
            tiles.Add(ClimateTile(HomeAssistantBridge.TryAttrDouble(climate, "temperature", out var target) ? target : null, HaHouse.State(climate), HomeAssistantBridge.Attr(climate, "hvac_action")));
        if (room.Air.Select(a => HaState.TryNumber(HaHouse.State(a), out var v) ? v : (double?)null).FirstOrDefault(v => v is > 0) is { } ppm) tiles.Add(AirTile(ppm));
        if (room.Blinds.Where(b => !HaHouse.IsSilent(b)).ToArray() is { Length: > 0 } blinds)
        {
            var up = blinds.Count(b => HaHouse.State(b) != "closed");
            tiles.Add(new HaTile(up > 0 ? "window-shutter-open" : "window-shutter", up > 0 ? HaState.Blue : HaState.Gray, T("Rollläden", "Blinds"), false,
                up == 0 ? T("Zu", "Closed") : up == blinds.Length ? T("Offen", "Open") : T($"{up} von {blinds.Length} offen", $"{up} of {blinds.Length} open")));
        }
        if (room.Players.FirstOrDefault(p => HaHouse.State(p) == "playing") is { } player)
        {
            var (title, artist) = (HomeAssistantBridge.Attr(player, "media_title") ?? "", HomeAssistantBridge.Attr(player, "media_artist") ?? "");
            tiles.Add(PlayerTile(title, artist));
        }
        if (room.Motions.Where(m => !HaHouse.IsSilent(m)).ToArray() is { Length: > 0 } motions)
            tiles.Add(MotionTile(motions.Any(m => HaHouse.State(m) == "on"), motions.Max(m => HomeAssistantBridge.TryGet(m, out var e) ? e.LastChangedUtc : null)));
        return tiles;
    }

    internal static HaTile LightTile(string[] on) => on.Length == 0 ? new HaTile("lightbulb", HaState.Gray, T("Licht", "Light"), false, T("Aus", "Off"))
        : new HaTile("lightbulb", HaState.Amber, T("Licht", "Light"), false, on.Length == 1 ? [on[0], T("An", "On")] : HaTile.Names(on, T("an", "on")));

    internal static HaTile ClimateTile(double? target, string mode, string? action)
    {
        var (color, word) = mode == "off" ? (HaState.Gray, HaState.Word("off"))
            : action is "heating" or "preheating" ? (HaState.Orange, HaState.Word("heating")) : action == "cooling" ? (HaState.Blue, HaState.Word("cooling")) : (HaState.Green, "");
        var degrees = target is { } t && mode != "off" ? T("Soll ", "Set to ") + t.ToString("0.#", HaState.Culture) + "°" : "";
        return new HaTile(action == "cooling" ? "snowflake" : "radiator", color, T("Heizung", "Climate"), false,
            degrees.Length == 0 ? [word.Length > 0 ? word : HaState.Word(mode)] : [.. word.Length == 0 ? Array.Empty<string>() : [$"{degrees}, {word}"], degrees, degrees.Split(' ')[^1]]);
    }

    internal static HaTile AirTile(double ppm) => new("molecule-co2", ppm < 1000 ? HaState.Green : ppm < 1400 ? HaState.Amber : HaState.Red,
        ppm < 1000 ? T("Luft gut", "Air good") : ppm < 1400 ? T("Bald lüften", "Air soon") : T("Lüften!", "Open a window"), ppm >= 1400, $"{ppm:0} ppm");

    internal static HaTile PlayerTile(string title, string artist) => new("music", new(200, 110, 255), artist.Length > 0 ? artist : T("Läuft", "Playing"), false, title.Length > 0 ? title : T("Wiedergabe", "Playing"));

    internal static HaTile MotionTile(bool now, DateTime? last)
    {
        var minutes = last is { } at ? Math.Max(0, (int)(DateTime.UtcNow - at).TotalMinutes) : -1;
        var ago = minutes < 0 ? T("Ruhig", "Quiet") : minutes < 60 ? T($"vor {minutes} min", $"{minutes} min ago") : minutes < 48 * 60 ? T($"vor {minutes / 60} h", $"{minutes / 60} h ago")
            : T($"vor {minutes / 1440} Tagen", $"{minutes / 1440} days ago");
        return new HaTile("motion-sensor", now ? HaState.Blue : HaState.Gray, T("Bewegung", "Motion"), false, now ? T("Jetzt", "Now") : ago);
    }
}

/// <summary>Four rooms that do not exist.</summary>
internal static class RoomDemo
{
    public static RoomModel At(double seconds, string view, int page)
    {
        static string T(string german, string english) => HaTemplate.T(german, english);
        var rooms = HomeAssistantBridge.ReadyMadeViews("template:room-demo");
        var at = Enumerable.Range(0, rooms.Count).FirstOrDefault(i => view.Equals(rooms[i].View, StringComparison.OrdinalIgnoreCase) || view.Equals(rooms[i].Title, StringComparison.OrdinalIgnoreCase), page % rooms.Count);
        var now = DateTime.UtcNow;
        double[] warm = [21.6, 23.4, 18.2, 21.0], damp = [46, 55, 52, 48];
        double Degrees(double hoursAgo) => warm[at] + 1.6 * Math.Sin((now.ToLocalTime().TimeOfDay.TotalHours - hoursAgo - 9 - at) / 24 * 2 * Math.PI) + 0.35 * Math.Sin(hoursAgo * 2.1 + at);
        var degrees = Math.Round(Degrees(0) + 0.2 * Math.Sin(seconds / 15), 1);
        var day = Enumerable.Range(0, 96).Select(i => new HaSample(now.AddMinutes(-15 * (96 - i)), Degrees((96 - i) / 4.0))).Append(new HaSample(now, degrees)).ToArray();

        var evening = seconds % 40 < 26;
        string[] lamps = at switch { 0 => [T("Stehlampe", "Floor lamp"), T("Decke", "Ceiling")], 1 => [T("Arbeitsplatte", "Worktop")], 2 => [], _ => [T("Schreibtisch", "Desk")] };
        var on = evening ? lamps : [];
        var open = at == 1 && seconds % 60 > 30;
        HaTile[] tiles =
        [
            RoomPlan.LightTile(on),
            open ? new HaTile("window-open-variant", HaState.Red, T("Fenster", "Window"), true, T("Offen", "Open")) : new HaTile("window-closed-variant", HaState.Green, T("Fenster", "Window"), false, T("Zu", "Closed")),
            RoomPlan.ClimateTile(at == 2 ? 18 : 21.5, "heat", degrees < 21.5 && at != 2 ? "heating" : "idle"),
            RoomPlan.AirTile(new[] { 720, 910, 640, 1180 }[at] + Math.Round(40 * Math.Sin(seconds / 20))),
            .. at is 0 or 3 ? [RoomPlan.PlayerTile(at == 0 ? "Clair de Lune" : "Peer Gynt", at == 0 ? "Claude Debussy" : "Edvard Grieg")] : Array.Empty<HaTile>(),
            RoomPlan.MotionTile(at != 2 && seconds % 50 < 20, now.AddMinutes(-7 - at * 11))
        ];
        return new RoomModel(rooms[at].Title, degrees, degrees, Math.Round(damp[at] + 2 * Math.Sin(seconds / 30)), day, on.Length > 0, tiles);
    }
}
