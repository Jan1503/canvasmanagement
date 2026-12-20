using System.Text.Json;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.HomeAssistant;

/// <summary>
///     A dashboard of Home Assistant on the wall: its cards are arranged there and drawn here, in bitmap letters and
///     without a browser. A change in Home Assistant is on the wall at once. Instead of a dashboard it can show a
///     list of entities.
/// </summary>
[ExtensionInfo("HA Dashboard",
    "A dashboard made in Home Assistant, or a list of entities",
    "Information",
    IconResourceName = "home-assistant.svg")]
public class HomeAssistantDashboardExtension : FrameExtension
{
    private object? _source;
    private IReadOnlyList<HaView> _views = [];
    private string? _problem;
    private int _drawn;
    private double _turned;
    private int _page;
    private HaTemplate? _template;
    private string _templatePath = "";
    private (string Use, string LeaveOut) _listsFrom = ("", "");
    private IReadOnlySet<string> _use = new HashSet<string>(), _leaveOut = new HashSet<string>();

    internal HomeAssistantDashboardExtension(ICanvas canvas) : base(canvas)
    {
    }

    [ExtensionParameter("Dashboard", "Address of the dashboard in Home Assistant, such as dashboard-wall (empty = the default one). template:home, template:energy, template:security and template:room make themselves; with -demo behind they show made-up values",
        DefaultValue = "", Order = 1)]
    public string Dashboard { get; set; } = "";

    [ExtensionParameter("View", "One view: its title, address or number; for template:room the room (empty = all in turn)", DefaultValue = "", Order = 2)]
    public string View { get; set; } = "";

    [ExtensionParameter("Entities", "Entities to show instead of a dashboard, separated by commas", DefaultValue = "", Order = 3)]
    public string Entities { get; set; } = "";

    [ExtensionParameter("Title", "Heading above the entities", DefaultValue = "", Order = 4)]
    public string Title { get; set; } = "";

    [ExtensionParameter("Show Graphs", "Draw the last hours behind the numbers of the entities", DefaultValue = true, Order = 5)]
    public bool ShowGraphs { get; set; } = true;

    [ExtensionParameter("Seconds Per Page", "How long each view or page stays before the next one comes (0 = stay on the first)",
        DefaultValue = 15, MinValue = 0, MaxValue = 3600, Unit = "s", Order = 6)]
    public int SecondsPerPage { get; set; } = 15;

    [ExtensionParameter("Background Color", "Between the cards (alpha 0 for a transparent overlay)", DefaultValue = "#FF000000", Order = 7)]
    public SKColor BackgroundColor { get; set; } = new(0, 0, 0);

    [ExtensionParameter("Card Color", "Behind every card (alpha 0 for none)", DefaultValue = "#FF10151D", Order = 8)]
    public SKColor CardColor { get; set; } = new(16, 21, 29);

    [ExtensionParameter("Label Color", "Names and units", DefaultValue = "#FF8FBCEB", Order = 9)]
    public SKColor LabelColor { get; set; } = new(143, 188, 235);

    [ExtensionParameter("Value Color", "Values and headings", DefaultValue = "#FFFFFFFF", Order = 10)]
    public SKColor ValueColor { get; set; } = SKColors.White;

    [ExtensionParameter("Use Entities", "For the automatic dashboards: these count more than what they would find, separated by commas", DefaultValue = "", Order = 11)]
    public string UseEntities { get; set; } = "";

    [ExtensionParameter("Leave Out Entities", "For the automatic dashboards: never show these, separated by commas", DefaultValue = "", Order = 12)]
    public string LeaveOutEntities { get; set; } = "";

    public override string Name => "HA Dashboard";

    /// <summary>The automatic dashboards move; cards only change when a value does.</summary>
    protected override double FrameIntervalMs => TemplateWanted ? 40 : 1000;

    private bool TemplateWanted => string.IsNullOrWhiteSpace(Entities) && Dashboard.TrimStart().StartsWith("template:", StringComparison.OrdinalIgnoreCase);

    [ExtensionMethod("Next Page", "Show the next page now")]
    public void NextPage()
    {
        lock (Sync)
        {
            _page++;
            _turned = Time;
        }
    }

    protected override void OnStart()
    {
        _drawn = 0;
        _page = 0;
        _turned = 0;
        _source = null;
    }

    protected override void OnStop()
    {
        _template?.Dispose();
        _template = null;
        _templatePath = "";
    }

    protected override void OnResize(int width, int height) => _drawn = 0;

    protected override void Render(SKCanvas canvas, int width, int height, float dt)
    {
        if (SecondsPerPage <= 0)
            _turned = Time;   // only "Next Page" turns
        else if (Time - _turned >= Math.Max(3, SecondsPerPage))
        {
            _page++;
            _turned = Time;
        }

        if (TemplateWanted)
        {
            DrawTemplate(canvas, width, height, Time);
            _drawn = 0;
            return;
        }

        Read();
        // The picture stays in the back buffer, so a second in which nothing changed costs nothing.
        var mark = Mark(width, height);
        if (mark == _drawn) return;
        Draw(canvas, width, height);
        _drawn = mark;
    }

    internal void DrawTemplate(SKCanvas canvas, int width, int height, double time)
    {
        var path = PathOf(Dashboard);
        if (path != _templatePath)
        {
            _template?.Dispose();
            _template = HaTemplate.Of(path, Canvas);
            _templatePath = path;
        }
        if (_template == null)
        {
            canvas.Clear(BackgroundColor);
            HaText.Draw(canvas, Canvas, $"No dashboard \"{path}\"", SKColors.Gray, 2, 0, width - 4, height, Math.Clamp(height * 0.12f, 6, 20));
            return;
        }
        if (_listsFrom != (UseEntities, LeaveOutEntities))
        {
            _listsFrom = (UseEntities, LeaveOutEntities);
            (_use, _leaveOut) = (Ids(UseEntities).ToHashSet(StringComparer.OrdinalIgnoreCase), Ids(LeaveOutEntities).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }
        _template.View = View.Trim();
        _template.Draw(canvas, width, height, time, _page, new HaCardColors(CardColor, LabelColor, ValueColor), BackgroundColor, _use, _leaveOut);
    }

    private static string[] Ids(string list) =>
        list.Split([',', ';', ' ', '\n', '[', ']', '"'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Takes the cards again when they, or what is to be shown, changed.</summary>
    private void Read()
    {
        if (!string.IsNullOrWhiteSpace(Entities))
        {
            var wanted = (Entities, Title, ShowGraphs);
            if (wanted.Equals(_source)) return;
            _source = wanted;
            _problem = null;
            _views = [OfEntities(Entities, Title, ShowGraphs)];
            return;
        }

        var content = HomeAssistantBridge.Dashboard(PathOf(Dashboard));
        var source = (content, View);
        if (source.Equals(_source)) return;
        _source = source;
        _views = [];
        _problem = content?.Error;
        if (content?.Json == null) return;
        try
        {
            _views = Pick(HaView.Parse(content.Json), View);
            if (_views.Count == 0) _problem = View.Length > 0 ? $"No view \"{View}\" with cards" : "No cards on this dashboard";
        }
        catch (JsonException ex)
        {
            _problem = ex.Message;
        }
    }

    /// <summary>The address may be copied from the browser.</summary>
    internal static string PathOf(string typed)
    {
        var path = typed.Trim();
        if (path.Contains("://")) path = path[(path.IndexOf("://", StringComparison.Ordinal) + 3)..] is var rest && rest.IndexOf('/') is >= 0 and var slash ? rest[slash..] : "";
        path = path.Trim('/').Split('/', '?')[0];
        return path is "lovelace" ? "" : path;
    }

    internal static IReadOnlyList<HaView> Pick(IReadOnlyList<HaView> views, string wanted)
    {
        wanted = wanted.Trim();
        if (wanted.Length == 0) return views;
        var named = views.Where(v => v.Title.Equals(wanted, StringComparison.OrdinalIgnoreCase) || wanted.Equals(v.Path, StringComparison.OrdinalIgnoreCase)).Take(1).ToArray();
        return named.Length > 0 ? named : int.TryParse(wanted, out var n) && n >= 1 && n <= views.Count ? [views[n - 1]] : [];
    }

    internal static HaView OfEntities(string list, string title, bool graphs)
    {
        var tiles = Ids(list).Select(id => HaCard.ForEntity(id, graphs && HaState.DomainOf(id) is "sensor" or "number" or "input_number")).ToArray();
        return new HaView(title, null, 8, false, tiles);
    }

    /// <summary>Changes when the picture would.</summary>
    private int Mark(int width, int height)
    {
        var mark = new HashCode();
        mark.Add(_source);
        mark.Add(_page);
        mark.Add((width, height, HomeAssistantBridge.Connected, HomeAssistantBridge.Language));
        mark.Add((BackgroundColor, CardColor, LabelColor, ValueColor));
        mark.Add(DateTime.Now.Ticks / TimeSpan.TicksPerMinute);
        foreach (var card in _views.SelectMany(v => v.Blocks))
        {
            foreach (var id in card.EntityIds())
            {
                mark.Add(HomeAssistantBridge.TryGet(id, out var e) ? e.UpdatedUtc : default);
                mark.Add(HomeAssistantBridge.GetHistory(id).Length);
            }
            foreach (var leaf in card.Leaves())
                if (leaf.Kind == HaCardKind.Media || leaf.Kind == HaCardKind.Clock && leaf.Json.Flag("show_seconds")) mark.Add(DateTime.Now.Second);
                else if (leaf is { Kind: HaCardKind.Weather, Entity: { } weather }) mark.Add(HomeAssistantBridge.Forecast(weather.Id, leaf.Json.Text("forecast_type") ?? "daily"));
        }
        return mark.ToHashCode() is var hash && hash == 0 ? 1 : hash;
    }

    /// <summary>Leaves out pages of nothing but cards that cannot be drawn, such as a view that is one camera card.</summary>
    private static List<List<HaPlaced>> WithContent(List<List<HaPlaced>> pages)
    {
        var good = pages.Where(p => p.Any(x => x.Card.Kind is not (HaCardKind.Unknown or HaCardKind.Heading))).ToList();
        return good.Count > 0 ? good : pages;
    }

    internal void Draw(SKCanvas canvas, int width, int height)
    {
        Read();
        canvas.Clear(BackgroundColor);
        var heading = string.IsNullOrWhiteSpace(Entities) ? "" : Title.Trim();
        var top = heading.Length > 0 ? MathF.Round(Math.Clamp(height * 0.1f, 8, 36)) : 0;
        var pages = WithContent(_views.SelectMany(v => HaDashboardLayout.Pages(v, width, height - (int)top)).ToList());
        if (pages.Count == 0)
        {
            var text = _problem ?? (HomeAssistantBridge.Connected ? _views.Count > 0 ? "" : "Loading the dashboard…" : "Home Assistant is not connected");
            HaText.Draw(canvas, Canvas, text, SKColors.Gray, 2, 0, width - 4, height, Math.Clamp(height * 0.12f, 6, 20));
            return;
        }

        var painter = new HaCardPainter(Canvas, new HaCardColors(CardColor, LabelColor, ValueColor));
        if (top > 0) HaText.Draw(canvas, Canvas, heading, ValueColor, 2, 0, width - 4, top - 1, top - 1, SKTextAlign.Left);
        canvas.Translate(0, top);
        foreach (var card in pages[_page % pages.Count]) painter.Draw(canvas, card);
    }
}
