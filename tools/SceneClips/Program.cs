using SceneClips;

// SceneClips [work folder]. Without a folder %LOCALAPPDATA%\SceneClips is used. Open http://localhost:5090 afterwards.
var folder = Path.GetFullPath(args.FirstOrDefault(a => !a.StartsWith('-'))
    ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SceneClips"));
// The work folder holds the gateway key and every generated file: never let it sit inside a git checkout.
for (var dir = new DirectoryInfo(folder); dir is not null; dir = dir.Parent)
    if (Directory.Exists(Path.Combine(dir.FullName, ".git")) || File.Exists(Path.Combine(dir.FullName, ".git")))
    {
        Console.Error.WriteLine($"The work folder {folder} lies inside the git checkout {dir.FullName}. Choose a folder outside any repository.");
        return 1;
    }
Directory.CreateDirectory(folder);
var examples = Path.Combine(AppContext.BaseDirectory, "examples");
foreach (var name in (string[])["scenes.json", "settings.json"])
    if (!File.Exists(Path.Combine(folder, name)))
        File.Copy(Path.Combine(examples, name), Path.Combine(folder, name));

int port;
try
{
    port = Json.Read<Settings>(Path.Combine(folder, "settings.json")).Port;
    Json.Read<Scenes>(Path.Combine(folder, "scenes.json"));
}
catch (InvalidDataException e)
{
    Console.Error.WriteLine($"{e.Message} Folder: {folder}");
    return 1;
}
var builder = WebApplication.CreateSlimBuilder();
// Only this computer: the page can order jobs with the key in settings.json.
builder.WebHost.UseUrls($"http://localhost:{port}");
builder.Services.AddSingleton(s => new Workshop(folder, s.GetRequiredService<ILogger<Workshop>>()));
builder.Services.AddHostedService<Syncer>();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = Json.Options.PropertyNamingPolicy;
    foreach (var converter in Json.Options.Converters) o.SerializerOptions.Converters.Add(converter);
});
var app = builder.Build();

app.Use(async (http, next) =>
{
    try
    {
        await next(http);
    }
    catch (InvalidOperationException e)
    {
        http.Response.StatusCode = 400;
        await http.Response.WriteAsJsonAsync(new { error = e.Message });
    }
});
app.MapGet("/", () => Results.File(Path.Combine(AppContext.BaseDirectory, "wwwroot", "index.html"), "text/html"));
app.MapGet("/api/overview", (Workshop w) =>
{
    var state = w.Snapshot();
    var settings = w.Settings;
    return new
    {
        configured = settings.GatewayUrl != "" && settings.GatewayKey != "",
        publish_folder = settings.PublishFolder,
        wall = new { width = settings.WallWidth, height = settings.WallHeight },
        places = w.Scenes.Places.Select(p => new
        {
            p.Id, p.Name, p.Still,
            chosen = state.Chosen.GetValueOrDefault(p.Id),
            stills = state.Items.Where(i => i.Kind == ItemKind.Still && i.Place == p.Id),
            actions = p.Actions.Select(a => new
            {
                a.Id, a.Prompt, a.Mood, a.Count,
                clips = state.Items.Where(i => i.Kind == ItemKind.Clip && i.Place == p.Id && i.Action == a.Id)
            })
        })
    };
});
app.MapPost("/api/places/{place}/stills", (string place, Workshop w) => w.OrderStills(place));
app.MapPost("/api/places/{place}/choose", (string place, ChooseRequest body, Workshop w) => w.Choose(place, body.File));
app.MapPost("/api/places/{place}/clips", (string place, Workshop w) => new { ordered = w.OrderClips(place) });
app.MapPost("/api/items/{key}/keep", (string key, Workshop w) => w.Judge(key, true));
app.MapPost("/api/items/{key}/discard", (string key, Workshop w) => w.Judge(key, false));
app.MapPost("/api/publish", async (Workshop w, CancellationToken ct) => new { published = await w.PublishAsync(ct) });
app.MapGet("/files/{**path}", (string path, Workshop w) =>
{
    // Only pictures and clips: settings.json beside them holds the key.
    var full = Path.GetFullPath(Path.Combine(w.Folder, path));
    var allowed = ((string[])["stills", "clips"]).Any(f =>
        full.StartsWith(Path.Combine(Path.GetFullPath(w.Folder), f) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    if (!allowed || !File.Exists(full)) return Results.NotFound();
    return Results.File(full, full.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? "video/mp4" : "image/png",
        enableRangeProcessing: true);
});

Console.WriteLine($"Work folder {folder}. Open http://localhost:{port}");
app.Run();
return 0;

internal sealed record ChooseRequest(string File);

/// <summary>Sends new orders and collects finished ones in the background.</summary>
internal sealed class Syncer(Workshop workshop, ILogger<Syncer> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await workshop.SyncAsync(stoppingToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                log.LogWarning("Sync: {Message}", e.Message);
            }

            await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
    }
}
