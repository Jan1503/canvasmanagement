using System.Text.Json;

namespace CanvasManagement.Extension.SceneClips;

/// <summary>One clip of clips.json, as the Scene Clips tool writes it.</summary>
public sealed record SceneClip(string File, string Place, string Action, string Mood);

/// <summary>The contents of clips.json.</summary>
public sealed record ClipList(int Width, int Height, IReadOnlyList<string> Places, IReadOnlyList<SceneClip> Clips)
{
    public static readonly ClipList Empty = new(0, 0, [], []);

    public static ClipList Load(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var root = document.RootElement;
        var clips = root.GetProperty("clips").EnumerateArray()
            .Select(c => new SceneClip(c.GetProperty("file").GetString() ?? "", c.GetProperty("place").GetString() ?? "",
                c.TryGetProperty("action", out var a) ? a.GetString() ?? "" : "",
                c.TryGetProperty("mood", out var m) ? m.GetString() ?? "calm" : "calm"))
            .Where(c => c.File != "")
            .ToList();
        return new ClipList(
            root.TryGetProperty("width", out var w) ? w.GetInt32() : 0,
            root.TryGetProperty("height", out var h) ? h.GetInt32() : 0,
            clips.Select(c => c.Place).Distinct().ToList(),
            clips);
    }
}

/// <summary>
///     Decides what comes next, so that watching for a long time does not feel like a loop. The camera stays at one place
///     for a while, then cuts to another. At a place every clip is shown once before any comes again. Within such a round
///     calm clips tend to come early and highlights late, so highlights stay rare when the camera moves on before the
///     round is over; two highlights never follow each other, and the same action is not shown twice in a row if there
///     is another. How often a mood appears in the long run is decided by how many clips of it were kept.
/// </summary>
public sealed class ClipPicker(ClipList list, Random random)
{
    private readonly Dictionary<string, HashSet<SceneClip>> _shown = [];
    private string? _place;
    private DateTime _placeSince;
    private SceneClip? _last;

    public string? Place => _place;

    public SceneClip? Next(DateTime now, TimeSpan stay)
    {
        if (list.Clips.Count == 0) return null;
        if (_place is null || now - _placeSince >= stay || !list.Clips.Any(c => c.Place == _place))
        {
            var others = list.Places.Where(p => p != _place).ToList();
            _place = others.Count > 0 ? others[random.Next(others.Count)] : _place ?? list.Places[0];
            _placeSince = now;
        }

        var here = list.Clips.Where(c => c.Place == _place).ToList();
        if (!_shown.TryGetValue(_place, out var shown)) _shown[_place] = shown = [];
        var fresh = here.Where(c => !shown.Contains(c)).ToList();
        if (fresh.Count == 0)
        {
            shown.Clear();
            fresh = here;
        }

        // Avoid what would look like repetition. If only such clips are left in the round, one that was already shown
        // goes in between; the others stay for later.
        var choice = Fitting(fresh);
        if (!choice.All(Fits)) choice = Fitting(here);

        var clip = Weighted(choice);
        shown.Add(clip);
        _last = clip;
        return clip;
    }

    private bool Fits(SceneClip clip) =>
        clip != _last && !(clip.Mood == "highlight" && _last?.Mood == "highlight")
                      && (clip.Action != _last?.Action || clip.Place != _last?.Place);

    private List<SceneClip> Fitting(List<SceneClip> clips)
    {
        var choice = Prefer(clips, c => !(c.Mood == "highlight" && _last?.Mood == "highlight"));
        choice = Prefer(choice, c => c.Action != _last?.Action || c.Place != _last?.Place);
        return Prefer(choice, c => c != _last);
    }

    private static List<SceneClip> Prefer(List<SceneClip> clips, Func<SceneClip, bool> wanted)
    {
        var better = clips.Where(wanted).ToList();
        return better.Count > 0 ? better : clips;
    }

    private SceneClip Weighted(List<SceneClip> clips)
    {
        var total = clips.Sum(Weight);
        var point = random.NextDouble() * total;
        foreach (var clip in clips)
        {
            point -= Weight(clip);
            if (point < 0) return clip;
        }

        return clips[^1];
    }

    private static double Weight(SceneClip clip) => clip.Mood switch
    {
        "highlight" => 1,
        "funny" => 2,
        _ => 4
    };
}
