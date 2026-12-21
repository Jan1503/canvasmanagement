using System.Text.Json;
using System.Text.Json.Serialization;

namespace SceneClips;

/// <summary>What to make: places with a resting picture each, and what happens there. Written by hand (scenes.json).</summary>
public sealed class Scenes
{
    /// <summary>Added to every picture prompt: the look of all places.</summary>
    public string StillStyle { get; set; } = "";

    public string StillNegative { get; set; } = "";

    /// <summary>Added to every clip prompt: camera and light.</summary>
    public string ClipStyle { get; set; } = "";

    public string ClipNegative { get; set; } = "";
    public List<Place> Places { get; set; } = [];
}

public sealed class Place
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>The resting picture. Every clip of the place starts and ends with it.</summary>
    public string Still { get; set; } = "";

    public List<SceneAction> Actions { get; set; } = [];
}

public sealed class SceneAction
{
    public string Id { get; set; } = "";
    public string Prompt { get; set; } = "";

    /// <summary>calm, funny or highlight. The wall shows calm ones most often.</summary>
    public string Mood { get; set; } = "calm";

    /// <summary>How many good clips of this action are wanted.</summary>
    public int Count { get; set; } = 2;
}

public sealed class Settings
{
    public string GatewayUrl { get; set; } = "";
    public string GatewayKey { get; set; } = "";

    /// <summary>Where the wall reads the clips, for example a share on the NAS.</summary>
    public string PublishFolder { get; set; } = "";

    public int WallWidth { get; set; } = 384;
    public int WallHeight { get; set; } = 192;
    public int StillCandidates { get; set; } = 4;
    public string StillRecipe { get; set; } = "text-to-image";
    public string ClipRecipe { get; set; } = "loop-video";
    public string Priority { get; set; } = "batch";
    public int Port { get; set; } = 5090;
}

public enum ItemKind
{
    Still,
    Clip
}

public enum ItemState
{
    /// <summary>Known here, not yet confirmed by the gateway. Sent again with the same key, so never twice.</summary>
    New,
    Ordered,
    Ready,
    Kept,
    Discarded,
    Failed
}

/// <summary>One picture or clip: ordered, made, and judged.</summary>
public sealed class Item
{
    public string Key { get; set; } = Guid.NewGuid().ToString("N");
    public ItemKind Kind { get; set; }
    public string Place { get; set; } = "";
    public string? Action { get; set; }
    public ItemState State { get; set; }
    public string? JobId { get; set; }
    public string? File { get; set; }
    public string? Error { get; set; }
    public long? Seed { get; set; }
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class State
{
    public List<Item> Items { get; set; } = [];

    /// <summary>The resting picture chosen for each place (file below the work folder).</summary>
    public Dictionary<string, string> Chosen { get; set; } = [];
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static T Read<T>(string path) where T : new()
    {
        if (!File.Exists(path)) return new T();
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (JsonException e)
        {
            // The usual slip is a Windows path: in JSON a backslash must be doubled.
            var hint = e.Message.Contains("escapable", StringComparison.Ordinal)
                ? " Write backslashes in paths twice (D:\\\\Clips) or use slashes (D:/Clips)."
                : "";
            throw new InvalidDataException(
                $"{Path.GetFileName(path)} is not valid JSON at line {e.LineNumber + 1}, field {e.Path}.{hint}", e);
        }
    }

    /// <summary>Writes beside and then replaces, so a crash never leaves half a file.</summary>
    public static void Write<T>(string path, T value)
    {
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, Options));
        File.Move(temporary, path, true);
    }
}
