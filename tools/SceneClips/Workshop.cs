using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace SceneClips;

/// <summary>
///     Everything the tool does, around one folder: scenes.json (what to make), settings.json (where to order), state.json
///     (what was ordered and how it was judged), and the files themselves. Whatever is ordered waits in the gateway, so
///     this program may be closed at any time.
/// </summary>
public sealed class Workshop(string folder, ILogger<Workshop> log)
{
    private readonly Lock _lock = new();
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private State _state = Json.Read<State>(Path.Combine(folder, "state.json"));

    public string Folder => folder;
    public Settings Settings => Json.Read<Settings>(Path.Combine(folder, "settings.json"));
    public Scenes Scenes => Json.Read<Scenes>(Path.Combine(folder, "scenes.json"));

    /// <summary>A copy of the state, for showing.</summary>
    public State Snapshot()
    {
        lock (_lock) return new State { Items = [.. _state.Items], Chosen = new(_state.Chosen) };
    }

    // ---- ordering ---------------------------------------------------------------------------------------------

    public void OrderStills(string placeId)
    {
        var place = FindPlace(placeId);
        Change(s =>
        {
            for (var i = 0; i < Settings.StillCandidates; i++)
                s.Items.Add(new Item { Kind = ItemKind.Still, Place = place.Id, State = ItemState.New });
        });
    }

    public void Choose(string placeId, string file)
    {
        FindPlace(placeId);
        Change(s =>
        {
            if (!s.Items.Any(i => i is { Kind: ItemKind.Still, File: not null } && i.Place == placeId && i.File == file))
                throw new InvalidOperationException("no such picture");
            s.Chosen[placeId] = file;
        });
    }

    /// <summary>Orders as many clips as are missing for each action: wanted minus kept and minus those still on their way.</summary>
    public int OrderClips(string placeId)
    {
        var place = FindPlace(placeId);
        var added = 0;
        Change(s =>
        {
            if (!s.Chosen.ContainsKey(place.Id)) throw new InvalidOperationException("choose a resting picture first");
            foreach (var action in place.Actions)
            {
                var have = s.Items.Count(i => i.Kind == ItemKind.Clip && i.Place == place.Id && i.Action == action.Id
                                              && i.State is ItemState.New or ItemState.Ordered or ItemState.Ready
                                                  or ItemState.Kept);
                for (; have < action.Count; have++, added++)
                    s.Items.Add(new Item { Kind = ItemKind.Clip, Place = place.Id, Action = action.Id, State = ItemState.New });
            }
        });
        return added;
    }

    public void Judge(string key, bool keep) => Change(s =>
    {
        var item = s.Items.FirstOrDefault(i => i.Key == key) ?? throw new InvalidOperationException("no such clip");
        if (item.State is not (ItemState.Ready or ItemState.Kept or ItemState.Discarded))
            throw new InvalidOperationException("the clip is not ready");
        item.State = keep ? ItemState.Kept : ItemState.Discarded;
    });

    // ---- talking to the gateway -------------------------------------------------------------------------------

    /// <summary>Sends what is new and collects what is done. Called every few seconds; does nothing without settings.</summary>
    public async Task SyncAsync(CancellationToken ct)
    {
        var settings = Settings;
        if (settings.GatewayUrl == "" || settings.GatewayKey == "") return;
        var scenes = Scenes;
        foreach (var item in Snapshot().Items.Where(i => i.State is ItemState.New or ItemState.Ordered))
        {
            try
            {
                if (item.State == ItemState.New) await SendAsync(item, scenes, settings, ct);
                else await CollectAsync(item, settings, ct);
            }
            catch (HttpRequestException e) when (e.StatusCode is null)
            {
                return; // the gateway is away; everything waits there or here
            }
            catch (GatewayRefused e)
            {
                log.LogWarning("{Kind} {Place}/{Action}: {Message}", item.Kind, item.Place, item.Action, e.Message);
                Update(item.Key, i =>
                {
                    i.State = ItemState.Failed;
                    i.Error = e.Message;
                });
            }
        }
    }

    private async Task SendAsync(Item item, Scenes scenes, Settings settings, CancellationToken ct)
    {
        var place = scenes.Places.FirstOrDefault(p => p.Id == item.Place) ?? throw new GatewayRefused("the place is gone");
        JsonObject inputs;
        string recipe;
        if (item.Kind == ItemKind.Still)
        {
            recipe = settings.StillRecipe;
            inputs = new JsonObject { ["prompt"] = Join(place.Still, scenes.StillStyle), ["negative_prompt"] = scenes.StillNegative };
        }
        else
        {
            var action = place.Actions.FirstOrDefault(a => a.Id == item.Action) ?? throw new GatewayRefused("the action is gone");
            string still;
            lock (_lock) still = _state.Chosen.GetValueOrDefault(place.Id) ?? throw new GatewayRefused("no resting picture");
            recipe = settings.ClipRecipe;
            inputs = new JsonObject
            {
                ["prompt"] = Join(action.Prompt, scenes.ClipStyle),
                ["negative_prompt"] = scenes.ClipNegative,
                ["image"] = await UploadAsync(Path.Combine(folder, still), settings, ct)
            };
        }

        var body = new JsonObject
        {
            ["recipe"] = recipe, ["inputs"] = inputs, ["priority"] = settings.Priority, ["idempotency_key"] = item.Key
        };
        var answer = await ReadAsync(await SendRequestAsync(HttpMethod.Post, "v1/jobs", settings, JsonContent.Create(body), ct), ct);
        Update(item.Key, i =>
        {
            i.JobId = answer["id"]!.GetValue<string>();
            i.Seed = answer["inputs"]?["seed"]?.GetValue<long>();
            i.State = ItemState.Ordered;
        });
    }

    private async Task<string> UploadAsync(string file, Settings settings, CancellationToken ct)
    {
        var content = new ByteArrayContent(await File.ReadAllBytesAsync(file, ct));
        content.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        var answer = await ReadAsync(await SendRequestAsync(HttpMethod.Post, "v1/assets", settings, content, ct), ct);
        return answer["id"]!.GetValue<string>();
    }

    private async Task CollectAsync(Item item, Settings settings, CancellationToken ct)
    {
        var job = await ReadAsync(await SendRequestAsync(HttpMethod.Get, $"v1/jobs/{item.JobId}", settings, null, ct), ct);
        switch (job["state"]?.GetValue<string>())
        {
            case "succeeded":
                var extension = item.Kind == ItemKind.Still ? ".png" : ".mp4";
                var name = item.Kind == ItemKind.Still
                    ? Path.Combine("stills", item.Place, item.Key + extension)
                    : Path.Combine("clips", item.Place, $"{item.Action}-{item.Key[..8]}{extension}");
                var path = Path.Combine(folder, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                using (var response = await SendRequestAsync(HttpMethod.Get, $"v1/jobs/{item.JobId}/results/0", settings, null, ct))
                {
                    await using var target = File.Create(path + ".part");
                    await response.Content.CopyToAsync(target, ct);
                }

                File.Move(path + ".part", path, true);
                Update(item.Key, i =>
                {
                    i.File = name.Replace('\\', '/');
                    i.State = ItemState.Ready;
                });
                log.LogInformation("{Kind} {Place}/{Action} is ready", item.Kind, item.Place, item.Action);
                break;
            case "failed" or "canceled":
                throw new GatewayRefused(job["error"]?.GetValue<string>() ?? job["state"]!.GetValue<string>());
        }
    }

    private async Task<HttpResponseMessage> SendRequestAsync(HttpMethod method, string path, Settings settings,
        HttpContent? content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(new Uri(settings.GatewayUrl.TrimEnd('/') + "/"), path))
            { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.GatewayKey);
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.IsSuccessStatusCode) return response;
        var text = await response.Content.ReadAsStringAsync(ct);
        response.Dispose();
        // Busy or away: try again later. Everything else will not get better by asking again.
        if (response.StatusCode is HttpStatusCode.ServiceUnavailable or HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway
            or HttpStatusCode.GatewayTimeout)
            throw new HttpRequestException(text);
        throw new GatewayRefused($"{(int)response.StatusCode}: {text}");
    }

    private static async Task<JsonObject> ReadAsync(HttpResponseMessage response, CancellationToken ct)
    {
        using (response) return await response.Content.ReadFromJsonAsync<JsonObject>(ct) ?? [];
    }

    // ---- publishing -------------------------------------------------------------------------------------------

    /// <summary>
    ///     Writes every kept clip in wall size into the publish folder, keeps the full-size masters beside them, and
    ///     writes clips.json last, so the wall never sees a list with missing files. Clips no longer kept are removed.
    /// </summary>
    public async Task<int> PublishAsync(CancellationToken ct)
    {
        var settings = Settings;
        if (settings.PublishFolder == "") throw new InvalidOperationException("settings.json has no publish_folder");
        var scenes = Scenes;
        var state = Snapshot();
        var kept = state.Items.Where(i => i is { Kind: ItemKind.Clip, State: ItemState.Kept, File: not null }).ToList();
        var target = settings.PublishFolder;
        var clips = new JsonArray();
        var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in kept)
        {
            var place = scenes.Places.FirstOrDefault(p => p.Id == item.Place);
            var action = place?.Actions.FirstOrDefault(a => a.Id == item.Action);
            if (place is null || action is null) continue;
            var name = $"{place.Id}/{Path.GetFileName(item.File)}";
            var wall = Path.Combine(target, name);
            var master = Path.Combine(target, "masters", name);
            Directory.CreateDirectory(Path.GetDirectoryName(wall)!);
            Directory.CreateDirectory(Path.GetDirectoryName(master)!);
            var source = Path.Combine(folder, item.File!);
            if (!File.Exists(master)) File.Copy(source, master);
            if (!File.Exists(wall)) await ScaleAsync(source, wall, settings, ct);
            written.Add(Path.GetFullPath(wall));
            written.Add(Path.GetFullPath(master));
            clips.Add(new JsonObject
            {
                ["file"] = name, ["place"] = place.Id, ["action"] = action.Id, ["mood"] = action.Mood
            });
        }

        var places = new JsonArray([
            .. scenes.Places.Where(p => kept.Any(i => i.Place == p.Id))
                .Select(p => (JsonNode)new JsonObject { ["id"] = p.Id, ["name"] = p.Name })
        ]);
        Json.Write(Path.Combine(target, "clips.json"), new JsonObject
        {
            ["width"] = settings.WallWidth, ["height"] = settings.WallHeight, ["places"] = places, ["clips"] = clips
        });

        foreach (var file in Directory.EnumerateFiles(target, "*.mp4", SearchOption.AllDirectories).ToList())
            if (!written.Contains(Path.GetFullPath(file)))
                File.Delete(file);
        return clips.Count;
    }

    /// <summary>Exactly the size of the wall, so the computer behind it has nothing to scale.</summary>
    private static async Task ScaleAsync(string source, string target, Settings settings, CancellationToken ct)
    {
        var start = new ProcessStartInfo("ffmpeg") { RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in (string[])
                 [
                     "-hide_banner", "-loglevel", "error", "-y", "-i", source, "-an",
                     "-vf", $"scale={settings.WallWidth}:{settings.WallHeight}:flags=lanczos",
                     "-c:v", "libx264", "-crf", "16", "-preset", "slow", "-pix_fmt", "yuv420p", "-movflags", "+faststart",
                     target + ".part.mp4"
                 ])
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start");
        var errors = await process.StandardError.ReadToEndAsync(ct);
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0) throw new InvalidOperationException($"ffmpeg: {errors.Trim()}");
        File.Move(target + ".part.mp4", target, true);
    }

    // ---- helpers ----------------------------------------------------------------------------------------------

    private Place FindPlace(string id) =>
        Scenes.Places.FirstOrDefault(p => p.Id == id) ?? throw new InvalidOperationException($"no place '{id}'");

    private static string Join(string text, string style) => style == "" ? text : $"{text.TrimEnd(' ', '.')}. {style}";

    private void Update(string key, Action<Item> change) => Change(s =>
    {
        if (s.Items.FirstOrDefault(i => i.Key == key) is { } item) change(item);
    });

    private void Change(Action<State> change)
    {
        lock (_lock)
        {
            change(_state);
            Json.Write(Path.Combine(folder, "state.json"), _state);
        }
    }

    private sealed class GatewayRefused(string message) : Exception(message);
}
