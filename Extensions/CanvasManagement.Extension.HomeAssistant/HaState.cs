using System.Globalization;
using System.Text.Json;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>The state of an entity as people read it: in the language of Home Assistant, rounded, with its unit.</summary>
internal static class HaState
{
    private static readonly Dictionary<string, string> German = new(StringComparer.Ordinal)
    {
        ["on"] = "An", ["off"] = "Aus", ["open"] = "Offen", ["closed"] = "Zu", ["opening"] = "Öffnet", ["closing"] = "Schließt",
        ["home"] = "Zuhause", ["not_home"] = "Unterwegs", ["locked"] = "Abgeschlossen", ["unlocked"] = "Offen", ["jammed"] = "Klemmt",
        ["unavailable"] = "Nicht da", ["unknown"] = "Unbekannt", ["idle"] = "Bereit", ["playing"] = "Spielt", ["buffering"] = "Lädt", ["recording"] = "Nimmt auf", ["streaming"] = "Überträgt", ["paused"] = "Pause",
        ["standby"] = "Standby", ["heat"] = "Heizen", ["cool"] = "Kühlen", ["auto"] = "Auto", ["heat_cool"] = "Auto", ["dry"] = "Trocknen",
        ["fan_only"] = "Lüften", ["heating"] = "Heizt", ["cooling"] = "Kühlt", ["drying"] = "Trocknet", ["fan"] = "Lüftet",
        ["preheating"] = "Heizt vor", ["defrosting"] = "Taut ab", ["cleaning"] = "Reinigt", ["docked"] = "In der Station", ["returning"] = "Fährt zurück",
        ["mowing"] = "Mäht", ["charging"] = "Lädt", ["discharging"] = "Entlädt", ["armed_home"] = "Scharf (zuhause)", ["armed_away"] = "Scharf",
        ["armed_night"] = "Scharf (Nacht)", ["disarmed"] = "Unscharf", ["triggered"] = "Alarm", ["above_horizon"] = "Tag", ["below_horizon"] = "Nacht",
        ["clear-night"] = "Klar", ["cloudy"] = "Bewölkt", ["fog"] = "Nebel", ["hail"] = "Hagel", ["lightning"] = "Gewitter",
        ["lightning-rainy"] = "Gewitter", ["partlycloudy"] = "Teils bewölkt", ["pouring"] = "Starkregen", ["rainy"] = "Regen", ["snowy"] = "Schnee",
        ["snowy-rainy"] = "Schneeregen", ["sunny"] = "Sonnig", ["windy"] = "Windig", ["windy-variant"] = "Windig", ["exceptional"] = "Unwetter"
    };

    private static readonly Dictionary<string, string> English = new(StringComparer.Ordinal)
    {
        ["not_home"] = "Away", ["clear-night"] = "Clear", ["partlycloudy"] = "Partly cloudy", ["lightning-rainy"] = "Thunderstorm",
        ["lightning"] = "Thunderstorm", ["snowy-rainy"] = "Sleet", ["windy-variant"] = "Windy", ["above_horizon"] = "Day", ["below_horizon"] = "Night"
    };

    /// <summary>What on and off mean for a binary sensor: German on, off, English on, off.</summary>
    private static (string, string, string, string)? OnOff(string? deviceClass) => deviceClass switch
    {
        "door" or "window" or "garage_door" or "opening" => ("Offen", "Zu", "Open", "Closed"),
        "lock" => ("Offen", "Abgeschlossen", "Unlocked", "Locked"),
        "motion" => ("Bewegung", "Ruhig", "Motion", "Clear"),
        "occupancy" or "presence" => ("Anwesend", "Frei", "Detected", "Clear"),
        "moisture" => ("Nass", "Trocken", "Wet", "Dry"),
        "smoke" or "gas" or "carbon_monoxide" => ("ALARM", "Ok", "ALARM", "Ok"),
        "problem" or "safety" or "tamper" => ("Problem", "Ok", "Problem", "Ok"),
        "battery" => ("Schwach", "Normal", "Low", "Normal"),
        "connectivity" => ("Verbunden", "Getrennt", "Connected", "Offline"),
        "battery_charging" => ("Lädt", "Lädt nicht", "Charging", "Not charging"),
        "update" => ("Update", "Aktuell", "Update", "Up to date"),
        _ => null
    };

    private static bool IsGerman => HomeAssistantBridge.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);

    public static CultureInfo Culture
    {
        get
        {
            try { return CultureInfo.GetCultureInfo(HomeAssistantBridge.Language); }
            catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
        }
    }

    public static bool TryNumber(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    public static string DomainOf(string entityId) => entityId.IndexOf('.') is > 0 and var dot ? entityId[..dot] : "";

    public static bool Missing(string state) => state is "unavailable" or "unknown" or "";

    /// <summary>A word of Home Assistant, such as a state, for people.</summary>
    public static string Word(string state)
    {
        if ((IsGerman ? German : English).TryGetValue(state, out var word)) return word;
        // "some_state" is a key, anything with a capital or a blank was written for people.
        if (state.Length == 0 || state.Any(c => char.IsUpper(c) || c == ' ')) return state;
        var text = state.Replace('_', ' ');
        return char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];
    }

    /// <summary>Number (or words) and unit of an entity on a card.</summary>
    public static (string Value, string Unit) Of(HaCardEntity on)
    {
        if (!HomeAssistantBridge.TryGet(on.Id, out var e)) return (HomeAssistantBridge.Connected ? "?" : "–", "");
        if (on.Options.Text("attribute") is { } attribute)
            return Number(HomeAssistantBridge.Attr(on.Id, attribute) ?? "–", on.Options.Text("unit") ?? "", null);

        // "state_content" lists what to show instead of the state: parts of it and attributes.
        var content = on.Options.Text("state_content") is { } one ? [one]
            : on.Options.Items("state_content").Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToArray();
        if (content.Length > 0 && content is not ["state"])
            return (string.Join(" · ", content.Select(c => Part(e, c)).Where(t => t.Length > 0)), "");
        return State(e, on.Options.Text("unit"));
    }

    private static string Part(HaEntityState e, string what)
    {
        if (what == "state")
        {
            var (value, unit) = State(e, null);
            return unit.Length > 0 ? $"{value} {unit}" : value;
        }
        if (what is "last_changed" or "last_updated") return e.LastChangedUtc is { } t ? Ago(DateTime.UtcNow - t) : "";
        if (what == "name") return e.FriendlyName ?? "";
        var raw = HomeAssistantBridge.Attr(e.EntityId, what) ?? "";
        return TryNumber(raw, out _) ? Number(raw, "", null).Value : Word(raw);
    }

    private static (string Value, string Unit) State(HaEntityState e, string? unit)
    {
        var domain = DomainOf(e.EntityId);
        if (Missing(e.State)) return (Word(e.State.Length == 0 ? "unknown" : e.State), "");
        if (domain == "binary_sensor" && OnOff(e.DeviceClass) is { } words)
            return (e.State == "on" ? IsGerman ? words.Item1 : words.Item3 : IsGerman ? words.Item2 : words.Item4, "");
        if (domain == "climate" && HomeAssistantBridge.Attr(e.EntityId, "current_temperature") is { } now)
            return Number(now, "°", null);
        if (domain == "weather" && HomeAssistantBridge.Attr(e.EntityId, "temperature") is { } outside)
            return ($"{Word(e.State)} {Number(outside, "", null).Value}°", "");
        if (domain is "person" or "device_tracker") return (Word(e.State), "");
        if (domain == "light" && e.State == "on" && HomeAssistantBridge.TryAttrDouble(e.EntityId, "brightness", out var level))
            return (Math.Max(1, Math.Round(level / 2.55)).ToString(CultureInfo.InvariantCulture), "%");
        // Not every moment says that it is one, an uptime for example does not.
        if (e.DeviceClass is "timestamp" || (e.State.Length > 15 && e.State[4] == '-' && e.State[10] == 'T') || domain is "button" or "event" or "scene" or "input_datetime" or "date")
            if (DateTimeOffset.TryParse(e.State, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var at))
                return (Moment(at.LocalDateTime, e.State.Length > 10), "");
        return e.Unit != null || TryNumber(e.State, out _)
            ? Number(e.State, unit ?? e.Unit ?? "", HomeAssistantBridge.Precisions.TryGetValue(e.EntityId, out var p) ? p : null)
            : (Word(e.State), unit ?? "");
    }

    private static string Moment(DateTime at, bool hasTime)
    {
        var day = at.Date == DateTime.Today ? "" : at.ToString(IsGerman ? "d.M." : "MMM d", Culture);
        if (!hasTime) return day.Length > 0 ? day : IsGerman ? "Heute" : "Today";
        return $"{day} {at:HH:mm}".Trim();
    }

    private static string Ago(TimeSpan t)
    {
        var (n, unit) = t.TotalMinutes < 60 ? ((int)Math.Max(0, t.TotalMinutes), "min") : t.TotalHours < 48 ? ((int)t.TotalHours, "h")
            : ((int)t.TotalDays, IsGerman ? "T" : "d");
        return IsGerman ? $"vor {n} {unit}" : $"{n} {unit} ago";
    }

    /// <param name="decimals">As set in Home Assistant; without, as many as a wall has use for.</param>
    public static (string Value, string Unit) Number(string raw, string unit, int? decimals)
    {
        if (!TryNumber(raw, out var value)) return (raw, unit);
        var size = Math.Abs(value);
        var given = raw.IndexOf('.') is >= 0 and var dot ? raw.Length - dot - 1 : 0;
        var places = Math.Clamp(decimals ?? Math.Min(given, size >= 1000 ? 0 : size >= 10 ? 1 : 2), 0, 6);
        var rounded = Math.Round(value, places, MidpointRounding.AwayFromZero);
        if (rounded == 0) rounded = 0;   // no "-0"
        return (rounded.ToString((size >= 10000 ? "N" : "F") + places, Culture), unit);
    }

    // ── Colours and icons ─────────────────────────────────────────────────────

    public static readonly SKColor Blue = new(80, 170, 255), Amber = new(255, 185, 50), Green = new(80, 210, 100), Red = new(255, 70, 55),
        Orange = new(255, 130, 40), Gray = new(105, 115, 130);

    private static readonly Dictionary<string, SKColor> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["primary"] = Blue, ["accent"] = Amber, ["disabled"] = Gray, ["red"] = new(244, 67, 54), ["pink"] = new(233, 60, 130),
        ["purple"] = new(176, 80, 220), ["deep-purple"] = new(130, 90, 230), ["indigo"] = new(90, 110, 230), ["blue"] = new(50, 150, 243),
        ["light-blue"] = new(60, 190, 250), ["cyan"] = new(0, 200, 220), ["teal"] = new(0, 180, 160), ["green"] = new(76, 190, 80),
        ["light-green"] = new(150, 210, 80), ["lime"] = new(205, 220, 57), ["yellow"] = new(255, 235, 59), ["amber"] = new(255, 193, 7),
        ["orange"] = new(255, 152, 0), ["deep-orange"] = new(255, 100, 40), ["brown"] = new(150, 100, 70), ["light-grey"] = new(190, 190, 190),
        ["grey"] = new(140, 140, 140), ["dark-grey"] = new(95, 95, 95), ["blue-grey"] = new(110, 140, 160), ["black"] = new(60, 60, 60), ["white"] = SKColors.White
    };

    /// <summary>A colour as cards name it: a name, or #rrggbb.</summary>
    public static SKColor? Color(string? name) => name == null ? null
        : Named.TryGetValue(name, out var known) ? known : name.StartsWith('#') && SKColor.TryParse(name, out var c) ? c : null;

    /// <summary>The colour of an icon: that of the card while the entity is active, else one that fits the state.</summary>
    public static SKColor ColorOf(HaCardEntity on)
    {
        if (!HomeAssistantBridge.TryGet(on.Id, out var e) || Missing(e.State)) return Gray;
        var domain = DomainOf(on.Id);
        if (e.State is "off" or "closed" or "idle" or "standby" or "not_home" or "docked" or "disarmed") return Gray;
        if (Color(on.Options.Text("color")) is { } own) return own;
        return domain switch
        {
            "binary_sensor" when e.DeviceClass is "smoke" or "gas" or "carbon_monoxide" or "problem" or "safety" or "tamper" or "moisture" or "battery" => Red,
            "lock" => e.State == "locked" ? Green : Red,
            "alarm_control_panel" => e.State == "triggered" ? Red : Green,
            "person" or "device_tracker" => Green,
            "climate" => HomeAssistantBridge.Attr(on.Id, "hvac_action") switch { "heating" or "preheating" => Orange, "cooling" => Blue, _ => Green },
            "sensor" when e.DeviceClass == "battery" && TryNumber(e.State, out var level) => level <= 15 ? Red : level <= 35 ? Amber : Green,
            "sensor" or "number" or "weather" or "media_player" or "sun" or "input_number" => Blue,
            _ => Amber
        };
    }

    /// <summary>Icon of the card or the entity; some follow the state.</summary>
    public static string? IconOf(HaCardEntity on)
    {
        if (on.Options.Text("icon") is { } own) return own;
        if (!HomeAssistantBridge.TryGet(on.Id, out var e)) return null;
        if (!string.IsNullOrWhiteSpace(e.Icon)) return e.Icon;
        return (DomainOf(on.Id), e.DeviceClass, e.State) switch
        {
            ("weather", _, var condition) => WeatherIcon(condition),
            ("binary_sensor", "door", "on") => "door-open",
            ("binary_sensor", "window", "on") => "window-open-variant",
            ("binary_sensor", "garage_door", "on") => "garage-open",
            ("binary_sensor", "opening", "on") => "square-outline",
            ("binary_sensor", "connectivity", "off") => "lan-disconnect",
            ("lock", _, "unlocked") => "lock-open",
            ("cover", "garage", "open") => "garage-open",
            ("cover", "garage", _) => "garage",
            ("cover", _, "open") => "window-shutter-open",
            ("cover", _, _) => "window-shutter",
            ("calendar", _, _) => "calendar",
            ("vacuum", _, _) => "robot-vacuum",
            ("lawn_mower", _, _) => "robot-mower",
            ("camera", _, _) => "video",
            ("device_tracker", _, _) => "account",
            ("scene", _, _) => "palette",
            ("button" or "input_button", _, _) => "gesture-tap-button",
            ("water_heater", _, _) => "water-boiler",
            ("sun", _, "below_horizon") => "weather-night",
            _ => null
        };
    }

    public static string WeatherIcon(string condition) => condition switch
    {
        "clear-night" => "weather-night",
        "partlycloudy" => "weather-partly-cloudy",
        "exceptional" => "alert-circle-outline",
        _ => "weather-" + condition
    };

    public static SKColor WeatherColor(string condition) => condition switch
    {
        "sunny" => new SKColor(255, 205, 50),
        "clear-night" => new SKColor(170, 180, 255),
        "rainy" or "pouring" or "snowy-rainy" or "hail" => new SKColor(90, 160, 255),
        "lightning" or "lightning-rainy" => new SKColor(255, 225, 90),
        "partlycloudy" => new SKColor(255, 225, 140),
        "exceptional" => Red,
        _ => new SKColor(200, 212, 228)
    };
}
