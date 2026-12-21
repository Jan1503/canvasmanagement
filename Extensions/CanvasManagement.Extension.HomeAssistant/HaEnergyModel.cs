using System.Text.RegularExpressions;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.HomeAssistant;

internal enum EnergyKind { Solar, Battery, Grid }

/// <summary>Where the house has its power from. Positive watts come in; below zero the house gives.</summary>
internal sealed record EnergySource(EnergyKind Kind, double? Watts, double? Charge, double? In, double? Out);

/// <param name="Chosen">Its place among those the card names under "use", which are always shown and first; -1 for the others.</param>
internal sealed record EnergyUser(string Name, double? Watts, double? Today, int Chosen = -1);

/// <summary>Everything the ready-made dashboard "Energy" shows, from Home Assistant or made up. Hours are kWh.</summary>
/// <param name="Hour">The hour of the day that is now, with the part of it that is over.</param>
internal sealed record EnergyModel(double? House, IReadOnlyList<EnergySource> Sources, IReadOnlyList<EnergyUser> Users, double[] UsedByHour, double[] SolarByHour,
    double Hour, string? Problem)
{
    public double Used => UsedByHour.Sum();
}

/// <summary>Turns the energy dashboard of Home Assistant into sensors to read; power is looked up on the device where it names none.</summary>
internal sealed partial class EnergyPlan
{
    /// <summary>Sensors of one source or user: towards the house, and away from it.</summary>
    private sealed record Meter(string Name, string[] Plus, string[] Minus, string[] EnergyFrom, string[] EnergyTo, string? Charge = null, int Chosen = -1);

    private Meter[] _solar = [], _battery = [], _grid = [], _users = [];
    private bool _configured;

    [GeneratedRegex(@"(^|_)(l[123]|phase|phase_?[123abc]|[abc])(_|$)", RegexOptions.IgnoreCase)]
    private static partial Regex Phase();

    [GeneratedRegex("return|export|produc|einspeis|feed|to_grid|discharg", RegexOptions.IgnoreCase)]
    private static partial Regex Away();

    public static EnergyPlan Make(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        var plan = new EnergyPlan();
        if (HomeAssistantBridge.Energy is not { } energy) return plan;
        var places = HomeAssistantBridge.Places;
        var power = HomeAssistantBridge.All().Where(e => HaState.DomainOf(e.EntityId) == "sensor" && e.DeviceClass == "power" && !leaveOut.Contains(e.EntityId) &&
                                                         places.ContainsKey(e.EntityId)).ToArray();
        var byDevice = power.Where(e => places[e.EntityId].DeviceId != null).ToLookup(e => places[e.EntityId].DeviceId!);

        // The sensor whose name is most like that of the counter, as a device may have several sockets.
        string? Beside(string? counter, bool? away = null)
        {
            if (counter == null || !places.TryGetValue(counter, out var place) || place.DeviceId == null) return null;
            return byDevice[place.DeviceId].Where(e => away == null || Away().IsMatch(e.EntityId) == away)
                .OrderByDescending(e => use.Contains(e.EntityId)).ThenBy(e => Phase().IsMatch(e.EntityId.Split('.')[^1]) && !Phase().IsMatch(counter.Split('.')[^1]))
                .ThenByDescending(e => e.EntityId.Zip(counter).TakeWhile(c => c.First == c.Second).Count())
                .ThenBy(e => e.EntityId.Length).ThenBy(e => e.EntityId, StringComparer.Ordinal).Select(e => e.EntityId).FirstOrDefault();
        }

        Meter[] Sources(IReadOnlyList<HaEnergyPart> parts)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            return parts.Select(p =>
            {
                string?[] plus, minus;
                if (p.Rate != null) (plus, minus) = (p.Inverted ? [] : [p.Rate], p.Inverted ? [p.Rate] : []);
                else if (p.RateFrom != null || p.RateTo != null) (plus, minus) = ([p.RateFrom], [p.RateTo]);
                else if (p.EnergyTo != null && Beside(p.EnergyFrom, false) is { } from && Beside(p.EnergyTo, true) is { } to) (plus, minus) = ([from], [to]);
                else (plus, minus) = ([Beside(p.EnergyFrom)], []);
                // Two tariffs are two counters but one power.
                return new Meter(p.Name ?? "", plus.OfType<string>().Where(seen.Add).ToArray(), minus.OfType<string>().Where(seen.Add).ToArray(),
                    p.EnergyFrom == null ? [] : [p.EnergyFrom], p.EnergyTo == null ? [] : [p.EnergyTo], p.Charge);
            }).ToArray();
        }

        plan._solar = Sources(energy.Solar);
        plan._battery = Sources(energy.Battery);
        plan._grid = Sources(energy.Grid);
        plan._configured = plan._solar.Length + plan._battery.Length + plan._grid.Length > 0;

        plan._users = energy.Devices.Where(d => d.EnergyFrom == null || !leaveOut.Contains(d.EnergyFrom)).Select(d => (Part: d, Rate: d.Rate ?? Beside(d.EnergyFrom)))
            .Select(d => new Meter(d.Part.Name ?? NameOf(d.Part.EnergyFrom ?? d.Rate ?? ""), d.Rate == null ? [] : [d.Rate], [], d.Part.EnergyFrom == null ? [] : [d.Part.EnergyFrom], []))
            .ToArray();
        if (plan._users.Length == 0)
        {
            // Nobody named any: every device that measures power, except the meter of the house itself.
            var meters = plan._solar.Concat(plan._battery).Concat(plan._grid).SelectMany(m => m.Plus.Concat(m.Minus)).Select(id => places.GetValueOrDefault(id).DeviceId).OfType<string>().ToHashSet();
            plan._users = byDevice.Where(d => !meters.Contains(d.Key)).SelectMany(d => d)
                .Where(e => use.Contains(e.EntityId) || !places[e.EntityId].Auxiliary && places[e.EntityId].RoomId != null && !Phase().IsMatch(e.EntityId.Split('.')[^1]))
                .Select(e => new Meter(NameOf(e.EntityId), [e.EntityId], [], [], [])).ToArray();
        }

        // What the card names is shown, whichever of its sensors was picked: the counter, the power or the current of the plug.
        string? DeviceOf(string id) => places.TryGetValue(id, out var p) ? p.DeviceId : null;
        bool Means(Meter m, string id) => m.Plus.Concat(m.EnergyFrom).Contains(id, StringComparer.OrdinalIgnoreCase) ||
                                          DeviceOf(id) is { } device && m.Plus.Concat(m.EnergyFrom).Any(x => DeviceOf(x) == device);
        var users = plan._users.Where(m => !leaveOut.Any(id => Means(m, id))).ToList();
        var chosen = 0;
        foreach (var id in use)
        {
            if (plan._grid.Concat(plan._solar).Concat(plan._battery).Any(m => Means(m, id))) continue;
            // Two sensors of one device are one device.
            var at = users.FindIndex(m => Means(m, id));
            if (at >= 0)
            {
                if (users[at].Chosen < 0) users[at] = users[at] with { Chosen = chosen++ };
            }
            else if (power.Any(e => e.EntityId == id) || Beside(id) is not null)
            {
                var watts = power.Any(e => e.EntityId == id) ? id : Beside(id)!;
                var counter = HomeAssistantBridge.TryGet(id, out var e) && e.DeviceClass == "energy" ? id : null;
                users.Add(new Meter(NameOf(counter ?? watts), [watts], [], counter == null ? [] : [counter], [], Chosen: chosen++));
            }
        }
        plan._users = users.ToArray();
        return plan;
    }

    [GeneratedRegex(@"\s+(energy\s+)?(leistung|power|energie|energy|verbrauch|consumption|energieverbrauch|wirkleistung|summation delivered|total)$", RegexOptions.IgnoreCase)]
    private static partial Regex What();

    [GeneratedRegex(@"^\p{Lu}{2}\s+-\s+")]
    private static partial Regex Floor();

    /// <summary>The device without what it measures: "OG - Kitchen - Toaster Power" is the toaster.</summary>
    internal static string NameOf(string id)
    {
        var name = HomeAssistantBridge.TryGet(id, out var e) ? e.FriendlyName ?? id : id;
        for (var shorter = What().Replace(name, ""); shorter != name; shorter = What().Replace(name, "")) name = shorter;
        if (Floor().IsMatch(name)) name = Floor().Replace(name, "");
        // The room in front of the thing is known to whoever lives there.
        if (HomeAssistantBridge.Places.TryGetValue(id, out var p) && HomeAssistantBridge.Rooms.FirstOrDefault(r => r.Id == p.RoomId) is { } room &&
            name.Length > room.Name.Length + 2 && name.StartsWith(room.Name, StringComparison.OrdinalIgnoreCase) && !char.IsLetterOrDigit(name[room.Name.Length]))
            name = name[room.Name.Length..].TrimStart(' ', '-', ':', '–');
        return name;
    }

    private static double? Watts(string id) =>
        HomeAssistantBridge.TryGet(id, out var e) && HaState.TryNumber(e.State, out var v) ? v * (e.Unit switch { "kW" => 1000, "MW" => 1e6, "mW" => 0.001, _ => 1 }) : null;

    private static double? Net(Meter m)
    {
        var (plus, minus) = (m.Plus.Select(Watts).OfType<double>().ToArray(), m.Minus.Select(Watts).OfType<double>().ToArray());
        return plus.Length + minus.Length == 0 ? null : plus.Sum() - minus.Sum();
    }

    private static double[]? Hours(IEnumerable<string> statistics)
    {
        double[]? sum = null;
        foreach (var id in statistics)
            if (HomeAssistantBridge.EnergyHours.TryGetValue(id, out var hours))
                for (var i = 0; i < 24; i++) (sum ??= new double[24])[i] += hours[i];
        return sum;
    }

    public EnergyModel Read()
    {
        var german = HomeAssistantBridge.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        var used = new double[24];
        var solar = Hours(_solar.SelectMany(m => m.EnergyFrom)) ?? new double[24];
        var sources = new List<EnergySource>();
        foreach (var (kind, meters) in new[] { (EnergyKind.Solar, _solar), (EnergyKind.Battery, _battery), (EnergyKind.Grid, _grid) })
        {
            if (meters.Length == 0) continue;
            var net = meters.Select(Net).OfType<double>().ToArray();
            var charge = meters.Select(m => m.Charge != null && HomeAssistantBridge.TryGet(m.Charge, out var e) && HaState.TryNumber(e.State, out var v) ? v : (double?)null).OfType<double>().ToArray();
            var (from, to) = (Hours(meters.SelectMany(m => m.EnergyFrom)), Hours(meters.SelectMany(m => m.EnergyTo)));
            for (var i = 0; i < 24; i++) used[i] += (from?[i] ?? 0) - (to?[i] ?? 0);
            sources.Add(new EnergySource(kind, net.Length == 0 ? null : net.Sum(), charge.Length == 0 ? null : charge.Average(), from?.Sum(), to?.Sum()));
        }
        for (var i = 0; i < 24; i++) used[i] = Math.Max(0, used[i]);

        var users = _users.Select(m => new EnergyUser(m.Name, Net(m), Hours(m.EnergyFrom)?.Sum(), m.Chosen)).ToArray();
        // A total of which a part is missing would be wrong.
        double? house = sources.Count > 0 && sources.All(s => s.Watts != null) ? Math.Max(0, sources.Sum(s => s.Watts!.Value)) : null;
        var problem = HomeAssistantBridge.Energy == null ? german ? "Energie wird geladen…" : "Loading energy…"
            : !_configured && users.Length == 0 ? german ? "Das Energie-Dashboard in Home Assistant ist noch leer" : "The energy dashboard in Home Assistant is still empty" : null;
        return new EnergyModel(house, sources, users, used, solar, DateTime.Now.TimeOfDay.TotalHours, problem);
    }
}

/// <summary>A day of a house with sun on the roof and a battery in the cellar, in three minutes.</summary>
internal static class EnergyDemo
{
    private const double DaySeconds = 180;

    private static double SunAt(double hour) => hour is > 6 and < 20 ? 6400 * Math.Pow(Math.Sin((hour - 6) / 14 * Math.PI), 1.6) * (0.9 + 0.1 * Math.Sin(hour * 9)) : 0;

    private static double[] UsersAt(double hour)
    {
        static double When(double hour, double from, double to, double watts) => hour >= from && hour < to ? watts : 0;
        return
        [
            When(hour, 11, 15.5, 3700), When(hour, 5, 8, 900) + When(hour, 17, 22, 1100) + 180, When(hour, 9, 10.5, 1900), When(hour, 12, 12.8, 2300) + When(hour, 18, 19.2, 2600),
            When(hour, 17, 23.3, 140) + 4, 60 + 45 * Math.Max(0, Math.Sin(hour * 12)), When(hour, 8, 17, 210)
        ];
    }

    private static (double House, double Battery, double Grid, double Charge) At(double hour, double charge)
    {
        var (sun, house) = (SunAt(hour), UsersAt(hour).Sum() + 230);
        var battery = sun > house ? charge < 100 ? -Math.Min(3000, sun - house) : 0 : charge > 8 ? Math.Min(3000, house - sun) : 0;
        return (house, battery, house - sun - battery, Math.Clamp(charge - battery * 0.25 / 100, 5, 100));
    }

    public static EnergyModel Model(double seconds)
    {
        var german = HomeAssistantBridge.Language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        var now = (10 + seconds / DaySeconds * 24) % 24;
        var (used, solar) = (new double[24], new double[24]);
        double charge = 35, gridIn = 0, gridOut = 0, batteryIn = 0, batteryOut = 0;
        var state = At(0, charge);
        for (var hour = 0.0; hour <= now; hour += 0.25)
        {
            state = At(hour, charge);
            charge = state.Charge;
            used[(int)hour] += state.House / 4000;
            solar[(int)hour] += SunAt(hour) / 4000;
            gridIn += Math.Max(0, state.Grid) / 4000;
            gridOut += Math.Max(0, -state.Grid) / 4000;
            batteryIn += Math.Max(0, state.Battery) / 4000;
            batteryOut += Math.Max(0, -state.Battery) / 4000;
        }
        state = At(now, charge);
        string[] names = german ? ["Wallbox", "Wärmepumpe", "Waschmaschine", "Herd", "Fernseher", "Kühlschrank", "Büro"]
            : ["Car charger", "Heat pump", "Washing machine", "Stove", "TV", "Fridge", "Office"];
        return new EnergyModel(state.House,
            [new(EnergyKind.Solar, SunAt(now), null, solar.Sum(), null), new(EnergyKind.Battery, state.Battery, Math.Round(charge), batteryIn, batteryOut), new(EnergyKind.Grid, state.Grid, null, gridIn, gridOut)],
            UsersAt(now).Select((w, i) => new EnergyUser(names[i], Math.Round(w), null)).ToArray(), used, solar, now, null);
    }
}
