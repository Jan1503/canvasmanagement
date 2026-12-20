using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

internal enum SafeLevel { Unknown, Safe, Silent, Open, Bell, Alarm }

/// <summary>Something that happened: when, where and what.</summary>
internal sealed record SafeEvent(DateTime Utc, string Icon, SKColor Color, string Name, string Word);

/// <summary>Everything the ready-made dashboard "Security" shows, from Home Assistant or made up.</summary>
/// <param name="Motion">Somebody moves right now.</param>
internal sealed record SecurityModel(SafeLevel Level, string Title, string Detail, IReadOnlyList<HaTile> Tiles, IReadOnlyList<SafeEvent> Events, bool Motion);

/// <summary>One thing that watches, as it is now.</summary>
/// <param name="Word">What it is called when it reports: a person, a motion, smoke.</param>
internal sealed record SafeThing(string Name, string State, DateTime? Since, string Word = "")
{
    public bool IsSilent => HaState.Missing(State);
}

/// <summary>What watches over the house, whether it comes from Home Assistant or is made up.</summary>
internal sealed record SafeThings(IReadOnlyList<SafeThing> Openings, IReadOnlyList<SafeThing> Locks, IReadOnlyList<SafeThing> Fire, IReadOnlyList<SafeThing> Water,
    IReadOnlyList<SafeThing> Motions, IReadOnlyList<SafeThing> People, IReadOnlyList<SafeThing> Panels, IReadOnlyList<SafeThing> Bells, IReadOnlyList<string> LowBatteries)
{
    private static string T(string german, string english) => HaTemplate.T(german, english);

    private static bool IsOpen(SafeThing t) => t.State is "on" or "open" or "opening" or "closing" or "unlocked" or "unlocking" or "jammed";

    private static string[] NamesOf(IEnumerable<SafeThing> things) => things.Select(t => t.Name).Distinct().ToArray();

    public SecurityModel Judge(DateTime utc)
    {
        var open = NamesOf(Openings.Where(IsOpen));
        var unlocked = NamesOf(Locks.Where(IsOpen));
        var burning = Fire.Where(t => t.State == "on").ToArray();
        var wet = Water.Where(t => t.State == "on").ToArray();
        var triggered = Panels.Where(t => t.State == "triggered").ToArray();
        var moving = Motions.Where(t => t.State == "on").ToArray();
        var silent = Openings.Concat(Locks).Concat(Fire).Concat(Water).Count(t => t.IsSilent);
        var bell = Bells.Where(b => !b.IsSilent && utc - Moment(b) is { TotalSeconds: > -5 and < 45 }).Select(b => b.Name).FirstOrDefault();

        // What is worst has the word.
        var alarms = burning.Concat(wet).Concat(triggered).ToArray();
        var away = NamesOf(Openings.Where(IsOpen).Concat(Locks.Where(IsOpen)));
        var (level, title, detail) =
            alarms.Length > 0 ? (SafeLevel.Alarm, alarms.Select(a => a.Word).Distinct().Count() == 1 ? alarms[0].Word : "Alarm", string.Join(", ", NamesOf(alarms)))
            : bell != null ? (SafeLevel.Bell, T("Es klingelt", "Doorbell"), bell)
            : away.Length > 0 ? (SafeLevel.Open, away.Length == 1 ? T("Offen", "Open") : T($"{away.Length} offen", $"{away.Length} open"), string.Join(", ", away))
            : silent > 0 ? (SafeLevel.Silent, T("Nichts offen", "Nothing open"), T($"{silent} ohne Meldung", $"{silent} not reporting"))
            : Openings.Count + Locks.Count + Fire.Count + Water.Count + Panels.Count > 0 ? (SafeLevel.Safe, T("Alles sicher", "All secure"), "")
            : (SafeLevel.Unknown, T("Keine Melder", "No sensors"), "");

        return new SecurityModel(level, title, detail, Tiles(open, unlocked, burning, wet, moving), Events(utc), moving.Length > 0);
    }

    private static DateTime? Moment(SafeThing bell) =>
        DateTimeOffset.TryParse(bell.State, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at) ? at.UtcDateTime : null;

    private List<HaTile> Tiles(string[] open, string[] unlocked, SafeThing[] burning, SafeThing[] wet, SafeThing[] moving)
    {
        var tiles = new List<HaTile>();

        // How many are fine, with those nobody hears from.
        (bool Alert, SKColor Color, string[] Ways) Fine(IReadOnlyList<SafeThing> things, string good)
        {
            var silent = things.Count(t => t.IsSilent);
            return silent == 0 ? (false, HaState.Green, [good])
                : silent == things.Count ? (true, HaState.Amber, [T("Ohne Meldung", "Not reporting"), "?"])
                : (true, HaState.Amber, [$"{good}, {silent} {T("ohne Meldung", "not reporting")}", $"{good} ({silent}?)"]);
        }

        if (Openings.Count > 0)
        {
            var (alert, color, ways) = open.Length > 0 ? (true, HaState.Red, HaTile.Names(open, T("offen", "open"))) : Fine(Openings, T("Zu", "Closed"));
            tiles.Add(new HaTile(open.Length > 0 ? "window-open-variant" : "window-closed-variant", color, T("Fenster/Türen", "Doors, windows"), alert, ways));
        }
        if (Locks.Count > 0)
        {
            var (alert, color, ways) = unlocked.Length > 0
                ? (true, HaState.Red, Locks.Count == 1 ? [T("Nicht abgeschlossen", "Unlocked"), T("Offen", "Open")] : HaTile.Names(unlocked, T("offen", "unlocked")))
                : Fine(Locks, T("Abgeschlossen", "Locked"));
            tiles.Add(new HaTile(unlocked.Length > 0 ? "lock-open-variant" : "lock", color, Locks.Count == 1 ? Locks[0].Name : T("Schlösser", "Locks"), alert, [.. ways, .. unlocked.Length > 0 ? Array.Empty<string>() : [T("Zu", "Locked")]]));
        }
        foreach (var panel in Panels)
            tiles.Add(new HaTile(panel.State == "triggered" ? "alarm-light" : panel.State == "disarmed" ? "shield-off" : "shield-lock",
                panel.State == "triggered" ? HaState.Red : panel.State == "disarmed" || panel.IsSilent ? HaState.Gray : HaState.Green, T("Alarmanlage", "Alarm"), panel.State == "triggered",
                HaState.Word(panel.IsSilent ? "unavailable" : panel.State)));
        if (Fire.Count > 0)
        {
            var (alert, color, ways) = burning.Length > 0 ? (true, HaState.Red, HaTile.Names(NamesOf(burning), T("melden", "alarms")))
                : Fine(Fire, $"{Fire.Count(f => !f.IsSilent)} ok");
            tiles.Add(new HaTile(burning.Length > 0 ? "fire" : "smoke-detector", color, T("Rauchmelder", "Smoke detectors"), alert, ways));
        }
        if (Water.Count > 0)
        {
            var (alert, color, ways) = wet.Length > 0 ? (true, HaState.Red, HaTile.Names(NamesOf(wet), T("nass", "wet"))) : Fine(Water, T("Trocken", "Dry"));
            tiles.Add(new HaTile("water", color, T("Wasser", "Water"), alert, ways));
        }
        if (LowBatteries.Count > 0)
            tiles.Add(new HaTile("battery-alert", HaState.Amber, T("Batterie schwach", "Battery low"), true, HaTile.Names(LowBatteries, T("Geräte", "devices"))));
        if (Motions.Count > 0)
            tiles.Add(new HaTile("motion-sensor", moving.Length > 0 ? HaState.Blue : HaState.Gray, T("Bewegung", "Motion"), false,
                moving.Length > 0 ? HaTile.Names(NamesOf(moving), T("Orte", "places")) : [T("Ruhig", "Quiet")]));
        var home = NamesOf(People.Where(p => p.State == "home"));
        if (People.Any(p => !p.IsSilent))
            tiles.Add(new HaTile("home-account", home.Length > 0 ? HaState.Green : HaState.Gray, T("Zuhause", "At home"), false,
                home.Length > 0 ? HaTile.Names(home, T("Personen", "people")) : [T("Niemand", "Nobody")]));
        return tiles;
    }

    private SafeEvent[] Events(DateTime utc)
    {
        IEnumerable<SafeEvent> Of(IEnumerable<SafeThing> things, Func<SafeThing, (string Icon, SKColor Color, string Word)> what) =>
            things.Where(t => !t.IsSilent && t.Since != null).Select(t =>
            {
                var (icon, color, word) = what(t);
                return new SafeEvent(t.Since!.Value, icon, color, t.Name, word);
            });

        var all = Of(Openings, t => IsOpen(t) ? ("door-open", HaState.Red, T("auf", "opened")) : ("door-closed", HaState.Green, T("zu", "closed")))
            .Concat(Of(Locks, t => IsOpen(t) ? ("lock-open-variant", HaState.Red, T("aufgeschlossen", "unlocked")) : ("lock", HaState.Green, T("abgeschlossen", "locked"))))
            .Concat(Of(Motions, t => ("motion-sensor", HaState.Blue, t.Word)))
            .Concat(Of(Fire.Concat(Water).Where(t => t.State == "on"), t => ("alert", HaState.Red, t.Word)))
            .Concat(Of(People, t => t.State == "home" ? ("home-account", HaState.Green, T("gekommen", "came home")) : ("account-arrow-right", HaState.Gray, T("gegangen", "left"))))
            .ToArray();
        // After a restart of Home Assistant everything seems to have changed at once.
        var real = all.Where(e => all.Count(o => Math.Abs((o.Utc - e.Utc).TotalSeconds) < 5) <= 5);
        return real.Concat(Bells.Where(b => Moment(b) != null).Select(b => new SafeEvent(Moment(b)!.Value, "bell-ring", HaState.Amber, b.Name, T("Klingel", "Doorbell"))))
            .Where(e => utc - e.Utc < TimeSpan.FromHours(24)).OrderByDescending(e => e.Utc).DistinctBy(e => (e.Name, e.Word)).Take(12).ToArray();
    }
}

/// <summary>The entities behind the ready-made dashboard "Security".</summary>
internal sealed class SecurityPlan
{
    private sealed record Watcher(string Id, string Name, string Kind = "");

    private Watcher[] _openings = [], _locks = [], _fire = [], _water = [], _motions = [], _people = [], _panels = [], _bells = [];
    private (string[] Batteries, string Name)[] _powered = [];

    public static SecurityPlan Make(IReadOnlySet<string> use, IReadOnlySet<string> leaveOut)
    {
        var house = new HaHouse(use, leaveOut);
        var shown = house.All.Where(house.Shown).ToArray();
        Watcher[] Of(Func<HaEntityState, bool> which) => shown.Where(which).Select(e => new Watcher(e.EntityId, house.NameOf(e), e.DeviceClass ?? "")).ToArray();

        var plan = new SecurityPlan
        {
            _openings = Of(HaHouse.IsOpening),
            // A lock is known by its name: the hall has more than one door.
            _locks = shown.Where(e => HaHouse.Is(e, "lock")).Select(e => new Watcher(e.EntityId, HaHouse.ThingOf(e, ""))).ToArray(),
            _fire = Of(e => HaHouse.IsDanger(e) && e.DeviceClass != "moisture"),
            _water = Of(e => HaHouse.Is(e, "binary_sensor", "moisture")),
            _motions = shown.Where(house.IsMotion).Select(e => new Watcher(e.EntityId, house.NameOf(e), HaHouse.SeesPerson().IsMatch(e.EntityId) ? "person" : "")).ToArray(),
            _people = house.All.Where(e => HaHouse.Is(e, "person")).Select(e => new Watcher(e.EntityId, e.FriendlyName ?? e.EntityId)).ToArray(),
            _panels = Of(e => HaHouse.Is(e, "alarm_control_panel")),
            _bells = Of(HaHouse.IsBell)
        };
        // Batteries of what watches, not those of phones and remote controls.
        plan._powered = plan._openings.Concat(plan._locks).Concat(plan._fire).Concat(plan._water).Concat(plan._motions)
            .Select(w => (Batteries: HomeAssistantBridge.TryGet(w.Id, out var e) ? house.Beside(e).Where(x => x.DeviceClass == "battery").Select(x => x.EntityId).ToArray() : Array.Empty<string>(), w.Name))
            .Where(w => w.Batteries.Length > 0).DistinctBy(w => w.Batteries[0]).ToArray();
        return plan;
    }

    private static bool IsLow(string id) => HaHouse.State(id) is var state && (state == "on" || HaState.TryNumber(state, out var level) && level <= 10);

    public SecurityModel Read()
    {
        static SafeThing[] Now(Watcher[] watchers, Func<Watcher, string>? word = null) => watchers
            .Select(w => HomeAssistantBridge.TryGet(w.Id, out var e) ? new SafeThing(w.Name, e.State, e.LastChangedUtc, word?.Invoke(w) ?? "") : new SafeThing(w.Name, "", null)).ToArray();

        return new SafeThings(Now(_openings), Now(_locks),
            Now(_fire, w => w.Kind switch { "gas" => "Gas", "carbon_monoxide" => "CO", _ => HaTemplate.T("Rauch", "Smoke") }),
            Now(_water, _ => HaTemplate.T("Wasser", "Water")),
            Now(_motions, w => w.Kind == "person" ? "Person" : HaTemplate.T("Bewegung", "Motion")),
            Now(_people), Now(_panels, _ => "Alarm"), Now(_bells),
            _powered.Where(p => p.Batteries.Any(IsLow)).Select(p => p.Name).Distinct().ToArray()).Judge(DateTime.UtcNow);
    }
}

/// <summary>Two minutes in front of a house that does not exist.</summary>
internal static class SecurityDemo
{
    public static SecurityModel At(double seconds)
    {
        static string T(string german, string english) => HaTemplate.T(german, english);
        var now = DateTime.UtcNow;
        var t = seconds % 120;
        // On from, until; before its time it was the other way round for long.
        SafeThing Thing(string name, double from, double until, double before, string on = "on", string off = "off", string word = "") =>
            t < from ? new(name, off, now.AddMinutes(-before), word) : t < until ? new(name, on, now.AddSeconds(from - t), word) : new(name, off, now.AddSeconds(until - t), word);

        var (kitchen, bath, hall, drive, garden) = (T("Küche", "Kitchen"), T("Bad", "Bathroom"), T("Flur", "Hallway"), T("Einfahrt", "Driveway"), T("Garten", "Garden"));
        var motion = T("Bewegung", "Motion");
        return new SafeThings(
            [Thing(T("Haustür", "Front door"), 46, 54, 73), Thing(kitchen, 70, 95, 190), Thing(bath, 78, 90, 412), Thing(T("Garage", "Garage"), 500, 501, 95)],
            [Thing(T("Haustür", "Front door"), 44, 58, 72, "unlocked", "locked")],
            [Thing(kitchen, 104, 116, 2000, word: T("Rauch", "Smoke")), .. Enumerable.Range(0, 6).Select(i => new SafeThing("R" + i, "off", now.AddDays(-3)))],
            [Thing(T("Keller", "Cellar"), 500, 501, 2000, word: T("Wasser", "Water"))],
            [Thing(drive, 22, 40, 64, word: "Person"), Thing(hall, 47, 62, 21, word: motion), Thing(garden, 8, 16, 35, word: motion), Thing(kitchen, 64, 100, 48, word: motion)],
            [new("Anna", "home", now.AddMinutes(-260)), t < 48 ? new("Ben", "not_home", now.AddMinutes(-540)) : new("Ben", "home", now.AddSeconds(48 - t)), new("Mia", "home", now.AddMinutes(-310))],
            [], [new(T("Haustür", "Front door"), (t < 30 ? now.AddMinutes(-137) : now.AddSeconds(30 - t)).ToString("o"), null)], []).Judge(now);
    }
}
