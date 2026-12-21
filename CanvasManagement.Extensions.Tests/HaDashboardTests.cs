using CanvasManagement.Extension.HomeAssistant;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extensions.Tests;

/// <summary>Dashboards of Home Assistant on a wall: reading the cards, arranging and drawing them.</summary>
public sealed class HaDashboardTests : IDisposable
{
    private const string Sections = """
        {"views":[
          {"title":"Home","path":"home","type":"sections","max_columns":4,"sections":[
            {"type":"grid","cards":[
              {"type":"heading","heading":"Power","badges":[{"type":"entity","entity":"sensor.a"}]},
              {"type":"tile","entity":"sensor.a","name":"Phase 1"},
              {"type":"tile","entity":"sensor.b","features":[{"type":"trend-graph"}]},
              {"type":"gauge","entity":"sensor.a","max":5000,"severity":{"green":0,"red":2000},"grid_options":{"columns":12,"rows":3}}]},
            {"type":"grid","cards":[
              {"type":"weather-forecast","entity":"weather.home","forecast_type":"daily"},
              {"type":"clock","show_seconds":true},
              {"type":"custom:mini-graph-card","entities":["sensor.a",{"entity":"sensor.b"}]},
              {"type":"map","entities":["person.x"]}]}]},
          {"title":"Hidden","subview":true,"cards":[{"type":"tile","entity":"sensor.a"}]},
          {"title":"Old","cards":[
            {"type":"entities","title":"List","entities":["sensor.a",{"entity":"binary_sensor.door","name":"Door"},{"type":"divider"}]},
            {"type":"horizontal-stack","cards":[{"type":"button","entity":"light.x"},{"type":"thermostat","entity":"climate.x"}]},
            {"type":"glance","entities":["sensor.a","sensor.b"]},
            {"type":"media-control","entity":"media_player.x"},
            {"type":"markdown","content":"**Hello** [there](http://x)"},
            {"type":"conditional","conditions":[{"entity":"binary_sensor.door","state":"on"}],"card":{"type":"tile","entity":"binary_sensor.door"}}]}]}
        """;

    public HaDashboardTests()
    {
        HomeAssistantBridge.Clear();
        HomeAssistantBridge.Connected = true;
        HomeAssistantBridge.Language = "en";
        HomeAssistantBridge.Set("sensor.a", "2082.48", "W", "Phase", null, "power");
        HomeAssistantBridge.Set("sensor.b", "-9.1", "°C", "Outside", null, "temperature");
        HomeAssistantBridge.Set("binary_sensor.door", "off", null, "Door", null, "door");
        HomeAssistantBridge.Set("light.x", "on", null, "Lamp");
        HomeAssistantBridge.Set("climate.x", "heat", null, "Bath");
        HomeAssistantBridge.SetExtra("climate.x", new() { ["current_temperature"] = "21.5", ["temperature"] = "22", ["hvac_action"] = "heating" });
        HomeAssistantBridge.Set("weather.home", "cloudy", null, "Home");
        HomeAssistantBridge.SetExtra("weather.home", new() { ["temperature"] = "3.2" });
        HomeAssistantBridge.Set("media_player.x", "playing", null, "Radio");
        HomeAssistantBridge.SetExtra("media_player.x", new() { ["media_title"] = "Song", ["media_duration"] = "200", ["media_position"] = "20" });
    }

    public void Dispose()
    {
        HomeAssistantBridge.Connected = false;
        HomeAssistantBridge.Language = "en";
        HomeAssistantBridge.Clear();
    }

    [Fact]
    public void Reads_views_and_cards()
    {
        var views = HaView.Parse(Sections);
        Assert.Equal(["Home", "Old"], views.Select(v => v.Title));
        Assert.Equal([HaCardKind.Heading, HaCardKind.Tile, HaCardKind.Tile, HaCardKind.Gauge, HaCardKind.Weather, HaCardKind.Clock, HaCardKind.Graph, HaCardKind.Unknown],
            views[0].Blocks.SelectMany(b => b.Leaves()).Select(c => c.Kind));
        Assert.Equal("Old", Assert.Single(HomeAssistantDashboardExtension.Pick(views, "2")).Title);
        Assert.Equal("Home", Assert.Single(HomeAssistantDashboardExtension.Pick(views, "HOME")).Title);
        Assert.Empty(HomeAssistantDashboardExtension.Pick(views, "nothing"));
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("lovelace", "")]
    [InlineData("/wall-board/0", "wall-board")]
    [InlineData("http://ha.local:8123/wall-board/home?edit=1", "wall-board")]
    [InlineData("http://ha.local:8123", "")]
    public void The_address_may_come_from_the_browser(string typed, string path) =>
        Assert.Equal(path, HomeAssistantDashboardExtension.PathOf(typed));

    [Theory]
    [InlineData(64, 32)]
    [InlineData(128, 64)]
    [InlineData(384, 192)]
    [InlineData(768, 384)]
    [InlineData(128, 512)]
    public void Every_card_is_inside_and_none_covers_another(int width, int height)
    {
        foreach (var view in HaView.Parse(Sections))
        {
            var pages = HaDashboardLayout.Pages(view, width, height);
            Assert.Equal(view.Blocks.SelectMany(b => b.Leaves()).Count(c => c.Json.ToString() is var j && !j.Contains("\"tile\",\"entity\":\"binary")),
                pages.Sum(p => p.Count));
            foreach (var page in pages)
                for (var i = 0; i < page.Count; i++)
                {
                    var r = page[i].Rect;
                    Assert.True(r.Left >= 0 && r.Top >= 0 && r.Right <= width + 1 && r.Bottom <= height + 1, r.ToString());
                    for (var k = 0; k < i; k++) Assert.False(SKRect.Inflate(r, -1, -1).IntersectsWith(SKRect.Inflate(page[k].Rect, -1, -1)));
                }
        }
    }

    [Fact]
    public void A_wide_wall_puts_sections_side_by_side_and_a_narrow_one_below_each_other()
    {
        var view = HaView.Parse("""{"views":[{"type":"sections","sections":[{"cards":[{"type":"tile","entity":"sensor.a"}]},{"cards":[{"type":"tile","entity":"sensor.b"}]}]}]}""")[0];
        var wide = HaDashboardLayout.Pages(view, 512, 64)[0];
        Assert.Equal(wide[0].Rect.Top, wide[1].Rect.Top);
        var narrow = HaDashboardLayout.Pages(view, 64, 128)[0];
        Assert.Equal(narrow[0].Rect.Left, narrow[1].Rect.Left);
    }

    [Fact]
    public void What_would_be_too_small_goes_to_further_pages()
    {
        var view = HomeAssistantDashboardExtension.OfEntities(string.Join(", ", Enumerable.Repeat("sensor.a", 40)), "", true);
        var pages = HaDashboardLayout.Pages(view, 128, 64);
        Assert.InRange(pages.Count, 3, 12);
        Assert.Equal(40, pages.Sum(p => p.Count));
        Assert.Single(HaDashboardLayout.Pages(view, 1024, 512));
    }

    [Fact]
    public void Conditions_show_and_hide_cards()
    {
        var old = HaView.Parse(Sections)[1];
        int Cards() => HaDashboardLayout.Pages(old, 768, 384).Sum(p => p.Count);
        var before = Cards();
        HomeAssistantBridge.Set("binary_sensor.door", "on", null, "Door", null, "door");
        Assert.Equal(before + 1, Cards());

        static bool Met(string json) => HaConditions.Met(System.Text.Json.JsonDocument.Parse(json).RootElement);
        Assert.True(Met("""[{"condition":"numeric_state","entity":"sensor.a","above":2000,"below":3000}]"""));
        Assert.False(Met("""[{"condition":"numeric_state","entity":"sensor.a","below":2000}]"""));
        Assert.True(Met("""[{"condition":"or","conditions":[{"condition":"state","entity":"light.x","state":"off"},{"condition":"state","entity":"light.x","state_not":"off"}]}]"""));
        Assert.False(Met("""[{"condition":"not","conditions":[{"condition":"state","entity":"light.x","state":["on","x"]}]}]"""));
        Assert.True(Met("""[{"condition":"screen","media_query":"(min-width: 1px)"}]"""));
    }

    [Fact]
    public void States_are_for_people()
    {
        static (string, string) Of(string id, string options = "{}") => HaState.Of(new HaCardEntity(id, System.Text.Json.JsonDocument.Parse(options).RootElement));
        Assert.Equal(("2082", "W"), Of("sensor.a"));
        Assert.Equal(("Closed", ""), Of("binary_sensor.door"));
        HomeAssistantBridge.Precisions = new Dictionary<string, int> { ["sensor.a"] = 1 };
        Assert.Equal(("2082.5", "W"), Of("sensor.a"));
        HomeAssistantBridge.Language = "de";
        Assert.Equal(("2082,5", "W"), Of("sensor.a"));
        HomeAssistantBridge.Set("camera.gate", "recording", null, "Gate");
        Assert.Equal(("Nimmt auf", ""), Of("camera.gate"));
        HomeAssistantBridge.Set("sensor.uptime", "2020-11-12T12:03:06+00:00", null, "Uptime");
        Assert.StartsWith("12.11. ", Of("sensor.uptime").Item1);
        Assert.Equal(("Zu", ""), Of("binary_sensor.door"));
        Assert.Equal(("Bewölkt 3,2°", ""), Of("weather.home"));
        Assert.Equal(("22", ""), Of("climate.x", """{"attribute":"temperature"}"""));
        Assert.Equal(("?", ""), Of("sensor.nothing"));
    }

    [Theory]
    [InlineData(64, 32)]
    [InlineData(384, 192)]
    [InlineData(768, 384)]
    public void Draws_every_page(int width, int height)
    {
        using var walls = new CanvasManager(width, height);
        var tile = new HomeAssistantDashboardExtension(walls.GetCanvas(0, "dash")) { Dashboard = "wall-board" };
        using var picture = new SKBitmap(width, height);
        using var canvas = new SKCanvas(picture);
        tile.Draw(canvas, width, height);
        Assert.Contains("wall-board", HomeAssistantBridge.WantedDashboards());
        HomeAssistantBridge.SetDashboard("wall-board", Sections);
        for (var page = 0; page < 12; page++)
        {
            canvas.ResetMatrix();
            tile.Draw(canvas, width, height);
            canvas.Flush();
            Assert.True(picture.Pixels.Count(p => p.Red > 150 || p.Green > 150 || p.Blue > 150) > 20, $"page {page} is dark");
            tile.NextPage();
        }
    }

    internal const string Made = """
        {"views":[{"title":"Wall","sections":[
          {"cards":[{"type":"custom:verpixeld-home","show":"sky","demo":true,"grid_options":{"columns":12,"rows":4}},
                    {"type":"tile","entity":"sensor.a"}]},
          {"cards":[{"type":"custom:verpixeld-room","area":"Kitchen","demo":true},
                    {"type":"custom:verpixeld-security","show":"events","demo":true}]},
          {"cards":[{"type":"custom:verpixeld-energy","demo":true}]}]}]}
        """;

    [Fact]
    public void Verpixeld_cards_are_the_automatic_dashboards()
    {
        var cards = HaView.Parse(Made)[0].Blocks.SelectMany(b => b.Leaves()).ToArray();
        Assert.Equal([HaCardKind.Verpixeld, HaCardKind.Tile, HaCardKind.Verpixeld, HaCardKind.Verpixeld, HaCardKind.Verpixeld], cards.Select(c => c.Kind));
        Assert.Equal("template:room-demo", HaCard.VerpixeldPath("verpixeld-room", cards[2].Json));
        Assert.Equal(HaCardKind.Unknown, HaCard.Parse(System.Text.Json.JsonSerializer.SerializeToElement(new { type = "custom:verpixeld-toaster" })).Kind);
    }

    [Fact]
    public void One_card_is_a_picture_for_the_editor()
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(HomeAssistantDashboardExtension).TypeHandle);
        using var walls = new CanvasManager(64, 32);
        var draw = HomeAssistantBridge.CardPicture!;
        var room = draw(walls.GetCanvas(0, "dash"), """{"type":"custom:verpixeld-room","demo":true,"area":"Kitchen"}""", 160, 96);
        using var picture = SKBitmap.Decode(room);
        Assert.Equal((160, 96), (picture.Width, picture.Height));
        Assert.True(picture.Pixels.Count(p => p.Red > 150 || p.Green > 150 || p.Blue > 150) > 20);
        Assert.NotNull(draw(walls.GetCanvas(0, "dash"), """{"type":"tile","entity":"sensor.a"}""", 64, 24));
        Assert.Null(draw(walls.GetCanvas(0, "dash"), """{"type":"custom:toaster"}""", 64, 24));
        Assert.Null(draw(walls.GetCanvas(0, "dash"), "no card", 64, 24));
        Assert.Null(draw(walls.GetCanvas(0, "dash"), """{"type":"tile","entity":"sensor.a"}""", 5000, 24));
    }

    [Theory]
    [InlineData(64, 32)]
    [InlineData(384, 192)]
    [InlineData(512, 384)]
    public void Verpixeld_cards_move(int width, int height)
    {
        using var walls = new CanvasManager(width, height);
        var tile = new HomeAssistantDashboardExtension(walls.GetCanvas(0, "dash")) { Dashboard = "wall-board" };
        HomeAssistantBridge.SetDashboard("wall-board", Made);
        using var picture = new SKBitmap(width, height);
        using var canvas = new SKCanvas(picture);
        tile.Draw(canvas, width, height);
        canvas.Flush();
        Assert.True(picture.Pixels.Count(p => p.Red > 150 || p.Green > 150 || p.Blue > 150) > 20, "dark");
        Assert.True(tile.MovingCount > 0);
    }

    [Fact]
    public void Views_of_unknown_cards_only_are_left_out()
    {
        using var walls = new CanvasManager(128, 64);
        var tile = new HomeAssistantDashboardExtension(walls.GetCanvas(0, "dash")) { Dashboard = "wall-board" };
        SKColor[] Drawn()
        {
            using var picture = new SKBitmap(128, 64);
            using var canvas = new SKCanvas(picture);
            tile.Draw(canvas, 128, 64);
            canvas.Flush();
            return picture.Pixels;
        }

        const string camera = """{"title":"Cam","type":"panel","cards":[{"type":"custom:frigate-card","cameras":[]}]}""";
        HomeAssistantBridge.SetDashboard("wall-board", $$"""{"views":[{"title":"A","cards":[{"type":"tile","entity":"sensor.a"}]},{{camera}}]}""");
        var first = Drawn();
        tile.NextPage();
        Assert.Equal(first, Drawn());
        // Asked for by name it says what is missing.
        tile.View = "Cam";
        Assert.NotEqual(first, Drawn());
    }

    [Fact]
    public void A_busy_sensor_keeps_its_old_history()
    {
        HomeAssistantBridge.RequestHistory("sensor.busy", 6);
        var start = DateTime.UtcNow.AddHours(-6);
        for (var i = 0; i < 6 * 3600; i++) HomeAssistantBridge.AddSample("sensor.busy", i, start.AddSeconds(i));
        var kept = HomeAssistantBridge.GetHistory("sensor.busy");
        Assert.InRange(kept.Length, 200, 512);
        Assert.True(kept[0].Utc < start.AddMinutes(5));
        Assert.Equal(6 * 3600 - 1, kept[^1].Value);
    }
}
