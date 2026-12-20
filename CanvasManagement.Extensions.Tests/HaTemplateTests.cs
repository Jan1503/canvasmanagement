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

    // ── On the wall ───────────────────────────────────────────────────────────

    [Fact]
    public void Made_up_ones_are_offered_without_home_assistant()
    {
        Assert.Equal(4, HomeAssistantBridge.ReadyMade().Count);
        HomeAssistantBridge.Connected = false;
        Assert.All(HomeAssistantBridge.ReadyMade(), d => Assert.EndsWith("-demo", d.Path));
    }

    public static TheoryData<string, int, int> Walls()
    {
        var all = new TheoryData<string, int, int>();
        foreach (var path in new[] { "template:home", "template:home-demo", "template:energy", "template:energy-demo", "template:nonsense" })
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
