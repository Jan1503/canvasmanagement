using CanvasManagement.Extension.HomeAssistant;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extensions.Tests;

/// <summary>The dashboards that make themselves: what they pick from a Home Assistant full of entities, and that they can be drawn.</summary>
public sealed class HaTemplateTests : IDisposable
{
    private static readonly HashSet<string> Nothing = [];
    private readonly Dictionary<string, HaPlace> _places = [];

    public HaTemplateTests()
    {
        HomeAssistantBridge.Clear();
        HomeAssistantBridge.Connected = true;
        HomeAssistantBridge.Language = "en";
    }

    public void Dispose()
    {
        HomeAssistantBridge.Clear();
        HomeAssistantBridge.Connected = false;
        HomeAssistantBridge.Language = "en";
    }

    private void Add(string id, string state, string? unit = null, string? kind = null, string? room = null, string? device = null, bool auxiliary = false, string? name = null)
    {
        HomeAssistantBridge.Set(id, state, unit, name ?? id, null, kind);
        _places[id] = new HaPlace(room, device, auxiliary);
        HomeAssistantBridge.Places = new Dictionary<string, HaPlace>(_places, StringComparer.OrdinalIgnoreCase);
    }

    private static HomeModel Home(params string[] use) => HomePlan.Make(use.ToHashSet(), Nothing).Read();

    private static void Rooms(params HaRoom[] rooms) => HomeAssistantBridge.Rooms = rooms;

    [Fact]
    public void A_room_is_as_warm_as_its_air_not_as_its_plugs()
    {
        Rooms(new HaRoom("kitchen", "Kitchen", 0));
        Add("sensor.a_plug_temperature", "41.0", "°C", "temperature", "kitchen", "plug");
        Add("sensor.a_plug_power", "12", "W", "power", "kitchen", "plug");
        Add("sensor.a_window_device_temperature", "25", "°C", "temperature", "kitchen", "window");
        Add("sensor.hub_chip_temperature", "50", "°C", "temperature", "kitchen", "hub");
        Add("sensor.motion_temperature", "22.9", "°C", "temperature", "kitchen", "motion");
        Add("binary_sensor.motion", "off", null, "motion", "kitchen", "motion");
        Add("sensor.climate_temperature", "21.4", "°C", "temperature", "kitchen", "climate");
        Add("sensor.climate_humidity", "48", "%", "humidity", "kitchen", "climate");

        var room = Assert.Single(Home().Rooms);
        Assert.Equal((21.4, 48.0), (room.Temperature, room.Humidity));
    }

    [Fact]
    public void Neither_skin_nor_the_weather_of_the_town_is_a_room()
    {
        Rooms(new HaRoom("k", "Kitchen", 1), new HaRoom("o", "Office", -1), new HaRoom("g", "Lawn", null, Floor: "Outside"));
        Add("sensor.openweathermap_temperature", "5.8", "°C", "temperature", "k", "owm");
        Add("sensor.openweathermap_humidity", "99", "%", "humidity", "k", "owm");
        Add("sensor.station_temperature", "6.1", "°C", "temperature", "k", "station");
        Add("sensor.station_pressure", "1013", "hPa", "pressure", "k", "station");
        Add("sensor.kitchen_motion_temperature", "22.3", "°C", "temperature", "k", "motion");
        Add("sensor.withings_hauttemperatur", "35.1", "°C", "temperature", "o", "watch");
        Add("sensor.lawn_temperature", "4.9", "°C", "temperature", "g", "lawn");
        var rooms = Home().Rooms;
        Assert.Equal((22.3, null), (rooms.Single(r => r.Name == "Kitchen").Temperature, rooms.Single(r => r.Name == "Kitchen").Humidity));
        Assert.DoesNotContain(rooms, r => r.Name == "Office");
        // The garden is cold, and last.
        Assert.Equal(("Lawn", 4.9), (rooms[^1].Name, rooms[^1].Temperature));
    }

    [Fact]
    public void A_cold_window_sill_only_helps_out()
    {
        Rooms(new HaRoom("b", "Bedroom", 1));
        Add("sensor.a_window", "4.2", "°C", "temperature", "b", "a");
        Add("sensor.b_bed", "19.5", "°C", "temperature", "b", "b");
        Assert.Equal(19.5, Home().Rooms[0].Temperature);
        Add("sensor.b_bed", "unavailable", "°C", "temperature", "b", "b");
        Assert.Equal(4.2, Home().Rooms[0].Temperature);
    }

    [Theory]
    [InlineData("18", "68.5", null)]
    [InlineData("21", "21.4", 21.4)]
    [InlineData("70", "71", 71.0)]
    [InlineData("18", "41.5", null)]
    public void A_thermostat_counts_in_the_unit_of_its_target(string target, string now, double? shown)
    {
        Rooms(new HaRoom("h", "Hall", 0));
        Add("climate.boiler", "auto", null, null, "h", "c");
        HomeAssistantBridge.SetExtra("climate.boiler", new() { ["temperature"] = target, ["current_temperature"] = now });
        Assert.Equal(shown, HaHouse.Temperature("climate.boiler")?.Value);
    }

    [Fact]
    public void Settings_of_the_room_count_more_and_the_user_most()
    {
        Rooms(new HaRoom("bath", "Bath", 1, "sensor.chosen"));
        Add("sensor.climate_temperature", "21", "°C", "temperature", "bath", "climate");
        Add("sensor.climate_humidity", "48", "%", "humidity", "bath", "climate");
        Add("sensor.chosen", "23", "°C", "temperature", "bath", "other");
        Add("sensor.mine", "24", "°C", "temperature", "bath", "third");

        Assert.Equal(23, Home().Rooms[0].Temperature);
        Assert.Equal(24, Home("sensor.mine").Rooms[0].Temperature);
        Assert.Equal(21, HomePlan.Make(Nothing, new HashSet<string> { "sensor.chosen" }).Read().Rooms[0].Temperature);
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("888.8")]
    [InlineData("-48.5")]
    public void A_sensor_that_is_away_or_broken_leaves_its_place_to_the_next(string state)
    {
        Rooms(new HaRoom("hall", "Hall", 0, "sensor.first"));
        Add("sensor.first", state, "°C", "temperature", "hall", "a");
        Add("sensor.second", "19.5", "°C", "temperature", "hall", "b");
        Assert.Equal(19.5, Home().Rooms[0].Temperature);
    }

    [Fact]
    public void Fahrenheit_stays_fahrenheit_but_gets_the_right_colour()
    {
        Rooms(new HaRoom("hall", "Hall", 0));
        Add("sensor.warm", "70", "°F", "temperature", "hall", "a");
        var room = Home().Rooms[0];
        Assert.Equal(70, room.Temperature);
        Assert.Equal(21.1, room.Celsius!.Value, 0.1);
    }

    [Fact]
    public void Rooms_come_floor_by_floor_and_cellar_last()
    {
        Rooms(new HaRoom("x", "Garden", null), new HaRoom("c", "Cellar", -1), new HaRoom("b", "Bedroom", 1), new HaRoom("k", "Kitchen", 0));
        foreach (var id in new[] { "x", "c", "b", "k" }) Add("sensor." + id, "20", "°C", "temperature", id, id);
        Assert.Equal(["Kitchen", "Bedroom", "Cellar", "Garden"], Home().Rooms.Select(r => r.Name));
    }

    [Fact]
    public void What_is_open_on_or_burning_is_told_once_by_its_room()
    {
        Rooms(new HaRoom("k", "Kitchen", 0));
        Add("binary_sensor.window_left", "on", null, "window", "k", "w1");
        Add("binary_sensor.window_right", "on", null, "window", "k", "w2");
        Add("binary_sensor.fridge_door", "on", null, "door", "k", "f");
        Add("light.lamp", "on", null, null, "k", "lamp");
        Add("light.lamp_segment", "on", null, null, "k", "lamp");
        Add("light.status", "on", null, null, "k", "plug", auxiliary: true);
        Add("binary_sensor.smoke", "on", null, "smoke", "k", "s");
        Add("person.one", "home", name: "One");
        Add("person.two", "not_home", name: "Two");
        Add("person.three", "unknown", name: "Three");

        var home = Home();
        Assert.Equal(["Kitchen"], home.Open);
        Assert.Equal(["Kitchen"], home.Alarms);
        Assert.Equal(1, home.LightsOn);
        Assert.Equal([new HomePerson("One", true), new HomePerson("Two", false)], home.People);
    }

    [Fact]
    public void The_sun_of_home_assistant_says_whether_it_is_night()
    {
        HomeAssistantBridge.Set("sun.sun", "below_horizon", null, null);
        Assert.True(Home().Night);
        HomeAssistantBridge.Set("sun.sun", "above_horizon", null, null);
        Assert.False(Home().Night);
    }

    [Fact]
    public void Hidden_entities_stay_hidden()
    {
        Rooms(new HaRoom("k", "Kitchen", 0));
        HomeAssistantBridge.Set("binary_sensor.hidden", "on", null, "Hidden", null, "window");
        Assert.Empty(Home().Open);
    }

    // ── Energy ────────────────────────────────────────────────────────────────

    private static EnergyModel Energy() => EnergyPlan.Make(Nothing, Nothing).Read();

    private static double[] Hours(double first, double second) => [first, second, .. new double[22]];

    [Fact]
    public void Power_is_found_beside_a_counter_and_phases_are_not_the_whole()
    {
        Add("sensor.meter_total_energy", "900", "kWh", "energy", null, "meter");
        Add("sensor.meter_phase_1_power", "400", "W", "power", null, "meter");
        Add("sensor.meter_total_power", "1.1", "kW", "power", null, "meter");
        Add("sensor.kitchen_toaster_energy", "3", "kWh", "energy", "k", "toaster", name: "OG - Kitchen - Toaster Energy");
        Add("sensor.kitchen_toaster_power", "800", "W", "power", "k", "toaster");
        Rooms(new HaRoom("k", "Kitchen", 0));
        HomeAssistantBridge.Energy = new HaEnergy([new("sensor.meter_total_energy")], [], [], [new("sensor.kitchen_toaster_energy")]);
        HomeAssistantBridge.EnergyHours = new Dictionary<string, double[]> { ["sensor.meter_total_energy"] = Hours(0.5, 0.75) };

        var energy = Energy();
        Assert.Equal(1100, energy.House);
        Assert.Equal(1.25, energy.Used);
        Assert.Equal(new EnergyUser("Toaster", 800, null), Assert.Single(energy.Users));
    }

    [Fact]
    public void What_the_card_names_is_shown_first_and_what_it_leaves_out_not_at_all()
    {
        Add("sensor.meter_power", "1500", "W", "power", null, "meter");
        Add("sensor.toaster_energy", "3", "kWh", "energy", "k", "toaster");
        Add("sensor.toaster_power", "800", "W", "power", "k", "toaster");
        Add("sensor.tv_energy", "60", "kWh", "energy", "k", "tv");
        Add("sensor.tv_power", "0", "W", "power", "k", "tv");
        Add("sensor.kettle_energy", "20", "kWh", "energy", "k", "kettle");
        Add("sensor.kettle_power", "2000", "W", "power", "k", "kettle");
        Add("sensor.lamp_current", "0.1", "A", "current", "k", "lamp", name: "Lamp Current");
        Add("sensor.lamp_power", "16", "W", "power", "k", "lamp", name: "Lamp Power");
        Rooms(new HaRoom("k", "Kitchen", 0));
        HomeAssistantBridge.Energy = new HaEnergy([new("sensor.meter", Rate: "sensor.meter_power")], [], [],
            [new("sensor.toaster_energy"), new("sensor.tv_energy"), new("sensor.kettle_energy")]);

        // The counter of one, the current of a plug that is no device of the energy dashboard, and the power of one to leave out.
        var users = EnergyPlan.Make(new HashSet<string> { "sensor.tv_energy", "sensor.lamp_current", "sensor.meter_power", "sensor.tv_power", "sensor.lamp_power" },
            new HashSet<string> { "sensor.kettle_power" }).Read().Users;
        Assert.Equal([("sensor.toaster_energy", 800d, -1), ("sensor.tv_energy", 0d, 0), ("Lamp", 16d, 1)], users.Select(u => (u.Name, u.Watts ?? -1, u.Chosen)));
    }

    [Fact]
    public void Sun_battery_and_grid_add_up_to_the_house()
    {
        foreach (var (id, watts) in new[] { ("sun", "4000"), ("to_battery", "1000"), ("from_battery", "0"), ("feed", "1500") }) Add("sensor." + id, watts, "W", "power");
        Add("sensor.charge", "77", "%", "battery");
        HomeAssistantBridge.Energy = new HaEnergy([new("grid_in", "grid_out", "sensor.feed", Inverted: true)], [new("solar", Rate: "sensor.sun")],
            [new("battery_out", "battery_in", RateFrom: "sensor.from_battery", RateTo: "sensor.to_battery", Charge: "sensor.charge")], []);
        HomeAssistantBridge.EnergyHours = new Dictionary<string, double[]>
        {
            ["grid_in"] = Hours(1, 0), ["grid_out"] = Hours(0, 2), ["solar"] = Hours(0, 5), ["battery_in"] = Hours(0, 1), ["battery_out"] = Hours(0.5, 0)
        };

        var energy = Energy();
        Assert.Equal(1500, energy.House);
        Assert.Equal([4000, -1000, -1500], energy.Sources.Select(s => s.Watts));
        Assert.Equal(77, energy.Sources[1].Charge);
        Assert.Equal([1.5, 2.0], energy.UsedByHour.Take(2));
    }

    [Fact]
    public void Two_tariffs_of_one_meter_are_one_power()
    {
        Add("sensor.meter_day", "1", "kWh", "energy", null, "meter");
        Add("sensor.meter_night", "1", "kWh", "energy", null, "meter");
        Add("sensor.meter_power", "500", "W", "power", null, "meter");
        HomeAssistantBridge.Energy = new HaEnergy([new("sensor.meter_day"), new("sensor.meter_night")], [], [], []);
        Assert.Equal(500, Energy().House);
    }

    [Fact]
    public void A_missing_part_makes_no_wrong_total()
    {
        Add("sensor.sun", "4000", "W", "power");
        Add("sensor.grid", "unavailable", "W", "power");
        HomeAssistantBridge.Energy = new HaEnergy([new("g", Rate: "sensor.grid")], [new("s", Rate: "sensor.sun")], [], []);
        Assert.Null(Energy().House);
    }

    [Fact]
    public void Without_chosen_devices_those_that_measure_are_taken()
    {
        Rooms(new HaRoom("k", "Kitchen", 0));
        Add("sensor.meter", "9", "kWh", "energy", "k", "meter");
        Add("sensor.meter_power", "900", "W", "power", "k", "meter");
        Add("sensor.fridge_power", "80", "W", "power", "k", "fridge", name: "Fridge Leistung");
        Add("sensor.roomless_power", "70", "W", "power", null, "x");
        HomeAssistantBridge.Energy = new HaEnergy([new("sensor.meter")], [], [], []);
        Assert.Equal("Fridge", Assert.Single(Energy().Users).Name);
    }

    [Fact]
    public void An_empty_energy_dashboard_is_said_so()
    {
        Assert.Contains("Loading", Energy().Problem);
        HomeAssistantBridge.Energy = HaEnergy.None;
        Assert.Contains("empty", Energy().Problem);
    }

    // ── Security ──────────────────────────────────────────────────────────────

    private static SecurityModel Security() => SecurityPlan.Make(Nothing, Nothing).Read();

    private static HaTile Tile(IEnumerable<HaTile> tiles, string icon) => Assert.Single(tiles, t => t.Icon == icon);

    private void Ago(string id, string state, string? kind, double minutes, string? room = null, string? device = null, string? name = null)
    {
        Add(id, state, null, kind, room, device, name: name);
        HomeAssistantBridge.Set(id, state, null, name ?? id, null, kind, DateTime.UtcNow.AddMinutes(-minutes));
    }

    [Fact]
    public void The_door_of_a_dryer_is_no_door_of_the_house()
    {
        Rooms(new HaRoom("l", "Laundry", -1));
        Add("binary_sensor.dryer_door", "on", null, "door", "l", "d");
        Add("binary_sensor.waschetrockner_tur", "on", null, "door", "l", "w");
        Add("binary_sensor.waschkuche_fenster", "off", null, "window", "l", "f");
        Assert.Equal(SafeLevel.Safe, Security().Level);
        Assert.Empty(Home().Open);
    }

    [Fact]
    public void A_contact_that_does_not_report_is_not_closed()
    {
        Add("binary_sensor.front_door", "off", null, "door");
        Add("binary_sensor.back_door", "unavailable", null, "door");
        var now = Security();
        Assert.Equal(SafeLevel.Silent, now.Level);
        Assert.True(Tile(now.Tiles, "window-closed-variant").Alert);
        Assert.Equal(1, Home().Silent);
    }

    [Theory]
    [InlineData("lock.door", "unlocked", null, SafeLevel.Open)]
    [InlineData("lock.door", "jammed", null, SafeLevel.Open)]
    [InlineData("lock.door", "locked", null, SafeLevel.Safe)]
    [InlineData("cover.gate", "open", "garage", SafeLevel.Open)]
    [InlineData("cover.blind", "open", "shutter", SafeLevel.Unknown)]
    [InlineData("binary_sensor.smoke", "on", "smoke", SafeLevel.Alarm)]
    [InlineData("binary_sensor.leak", "on", "moisture", SafeLevel.Alarm)]
    [InlineData("binary_sensor.smoke", "unavailable", "smoke", SafeLevel.Silent)]
    [InlineData("alarm_control_panel.home", "triggered", null, SafeLevel.Alarm)]
    public void The_shield_tells_the_worst(string id, string state, string? kind, object level)
    {
        Add(id, state, null, kind);
        Assert.Equal(level, Security().Level);
    }

    [Fact]
    public void A_camera_that_knows_people_only_reports_people()
    {
        Ago("binary_sensor.drive_motion", "on", "motion", 0, device: "camera", name: "Drive Motion");
        Ago("binary_sensor.drive_car_occupancy", "on", "occupancy", 0, device: "camera", name: "Drive Car occupancy");
        Ago("binary_sensor.drive_person_occupancy", "off", "occupancy", 12, device: "camera", name: "Drive Person occupancy");
        Ago("binary_sensor.tablet_camera_motion", "on", "motion", 0, name: "Tablet");
        Ago("binary_sensor.a1b2c3_motion", "on", "motion", 0, name: "browser_mod_a1b2c3");
        var now = Security();
        Assert.False(now.Motion);
        var last = Assert.Single(now.Events);
        Assert.Equal(("Drive", "Person"), (last.Name, last.Word));
    }

    [Fact]
    public void A_restart_of_home_assistant_is_no_news()
    {
        for (var i = 0; i < 9; i++) Ago($"binary_sensor.motion_{i}", "off", "motion", 30, name: $"Place {i}");
        Ago("binary_sensor.hall", "off", "motion", 10, name: "Hall");
        Assert.Equal(["Hall"], Security().Events.Select(e => e.Name));
    }

    [Fact]
    public void Who_rings_is_on_the_wall_for_a_moment()
    {
        Add("lock.door", "locked");
        Add("event.front_doorbell", DateTime.UtcNow.AddSeconds(-5).ToString("o"), null, "doorbell", name: "Front");
        Assert.Equal((SafeLevel.Bell, "Front"), (Security().Level, Security().Detail));
        Add("event.front_doorbell", DateTime.UtcNow.AddMinutes(-5).ToString("o"), null, "doorbell", name: "Front");
        Assert.Equal((SafeLevel.Safe, 1), (Security().Level, Security().Events.Count));
    }

    [Fact]
    public void Empty_batteries_count_where_something_watches()
    {
        Add("binary_sensor.door", "off", null, "door", device: "contact", name: "Door");
        Add("sensor.door_battery", "4", "%", "battery", device: "contact", auxiliary: true);
        Add("sensor.phone_battery", "2", "%", "battery", device: "phone");
        Assert.Equal(["Door"], Tile(Security().Tiles, "battery-alert").Ways);
    }

    // ── Room ──────────────────────────────────────────────────────────────────

    private static RoomModel? Room(string view, int page = 0) => RoomPlan.Make(Nothing, Nothing).Read(view, page);

    [Fact]
    public void A_room_is_found_by_its_name_or_id_or_takes_its_turn()
    {
        Rooms(new HaRoom("k", "Kitchen", 0), new HaRoom("b", "Bedroom", 1), new HaRoom("s", "Store", 0));
        Add("sensor.k", "22", "°C", "temperature", "k", "a");
        Add("sensor.b", "18", "°C", "temperature", "b", "b");
        Add("switch.s", "on", null, null, "s", "s");
        Add("climate.s", "unavailable", null, null, "s", "t");
        Assert.Equal("Bedroom", Room("bedroom")?.Name);
        Assert.Equal("Bedroom", Room("B")?.Name);
        Assert.Null(Room("cinema"));
        Assert.Equal(["Kitchen", "Bedroom", "Kitchen"], Enumerable.Range(0, 3).Select(i => Room("", i)!.Name));
        // Nothing is known of the store, so nobody can pick it.
        Assert.Equal([new HaViewInfo("Bedroom", "b"), new HaViewInfo("Kitchen", "k")], HomeAssistantBridge.ReadyMadeViews("template:room"));
    }

    [Fact]
    public void A_room_tells_what_is_on_there_and_how_warm_it_was()
    {
        Rooms(new HaRoom("k", "Kitchen", 0));
        Add("sensor.k", "22", "°C", "temperature", "k", "a");
        Add("light.ceiling", "on", null, null, "k", "l1", name: "Kitchen Ceiling Light");
        Add("light.worktop", "off", null, null, "k", "l2", name: "Kitchen Worktop");
        Add("sensor.co2", "1500", "ppm", "carbon_dioxide", "k", "a");
        Add("climate.k", "heat", null, null, "k", "c");
        HomeAssistantBridge.SetExtra("climate.k", new() { ["temperature"] = "21.5", ["hvac_action"] = "heating" });
        Room("k");
        Assert.True(HomeAssistantBridge.IsWatched("sensor.k"));
        HomeAssistantBridge.SeedHistory("sensor.k", [new(DateTime.UtcNow.AddHours(-30), 5), new(DateTime.UtcNow.AddHours(-3), 20), new(DateTime.UtcNow.AddHours(-2), 888)]);

        var room = Room("k")!;
        Assert.Equal([20, 22], room.Day.Select(s => s.Value));
        Assert.True(room.Light);
        Assert.Equal("Ceiling", Tile(room.Tiles, "lightbulb").Ways[0]);
        Assert.Equal("Set to 21.5°, Heating", Tile(room.Tiles, "radiator").Ways[0]);
        Assert.True(Tile(room.Tiles, "molecule-co2").Alert);
    }

    // ── On the wall ───────────────────────────────────────────────────────────

    [Fact]
    public void Made_up_ones_are_offered_without_home_assistant()
    {
        Assert.Equal(8, HomeAssistantBridge.ReadyMade().Count);
        HomeAssistantBridge.Connected = false;
        Assert.All(HomeAssistantBridge.ReadyMade(), d => Assert.EndsWith("-demo", d.Path));
    }

    public static TheoryData<string, int, int> Walls()
    {
        var all = new TheoryData<string, int, int>();
        foreach (var path in new[] { "template:home", "template:home-demo", "template:energy", "template:energy-demo", "template:security", "template:security-demo", "template:room", "template:room-demo", "template:nonsense" })
            foreach (var (w, h) in new[] { (384, 192), (64, 32), (64, 64), (128, 64), (64, 256), (512, 64), (768, 384) }) all.Add(path, w, h);
        return all;
    }

    [Theory]
    [MemberData(nameof(Walls))]
    public void Every_one_draws_on_every_wall(string path, int width, int height)
    {
        using var manager = new CanvasManager(width, height);
        var extension = new HomeAssistantDashboardExtension(manager.GetCanvas(0, "t")) { Dashboard = path };
        using var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        for (var second = 0; second < 180; second += 9)
        {
            extension.DrawTemplate(canvas, width, height, second);
            extension.NextPage();
        }
        canvas.Flush();
        Assert.Contains(bitmap.Pixels, p => p.Red + p.Green + p.Blue > 200);
    }
}
