using System.Diagnostics;
using System.Reflection;
using CanvasManagement.Extension.SceneClips;

namespace CanvasManagement.Extensions.Tests;

/// <summary>Scene Clips: what comes next, and that a folder of clips really reaches the wall.</summary>
public class SceneClipsTests
{
    private static readonly DateTime Start = new(2026, 12, 21, 12, 0, 0);

    private static ClipList List(params (string Place, string Action, string Mood)[] clips) => new(384, 192,
        clips.Select(c => c.Place).Distinct().ToList(),
        clips.Select((c, i) => new SceneClip($"{c.Place}/{c.Action}-{i}.mp4", c.Place, c.Action, c.Mood)).ToList());

    [Fact]
    public void Every_clip_of_a_place_comes_once_before_any_comes_again()
    {
        var list = List(("pond", "a", "calm"), ("pond", "e", "calm"), ("pond", "b", "funny"), ("pond", "c", "highlight"),
            ("pond", "d", "calm"));
        for (var seed = 0; seed < 50; seed++)
        {
            var picker = new ClipPicker(list, new Random(seed));
            var round = Enumerable.Range(0, 5).Select(_ => picker.Next(Start, TimeSpan.FromHours(1))!).ToList();
            Assert.Equal(5, round.Distinct().Count());
            Assert.NotEqual(round[^1], picker.Next(Start, TimeSpan.FromHours(1))); // no repeat across the seam
        }
    }

    [Fact]
    public void The_same_action_and_two_highlights_do_not_follow_each_other()
    {
        var list = List(("pond", "a", "calm"), ("pond", "a", "calm"), ("pond", "b", "highlight"), ("pond", "c", "highlight"),
            ("pond", "d", "calm"), ("pond", "e", "calm"));
        for (var seed = 0; seed < 50; seed++)
        {
            var picker = new ClipPicker(list, new Random(seed));
            SceneClip? last = null;
            for (var i = 0; i < 60; i++)
            {
                var clip = picker.Next(Start, TimeSpan.FromHours(1))!;
                if (last is not null)
                {
                    Assert.False(clip.Mood == "highlight" && last.Mood == "highlight", $"seed {seed}: two highlights");
                    Assert.NotEqual(last.Action, clip.Action);
                }

                last = clip;
            }
        }
    }

    [Fact]
    public void Calm_clips_come_early_in_a_round()
    {
        var clips = Enumerable.Range(0, 4).Select(i => ("pond", $"calm{i}", "calm"))
            .Append(("pond", "big", "highlight")).ToArray();
        var list = List(clips);
        var firstPlace = 0;
        for (var seed = 0; seed < 400; seed++)
            if (new ClipPicker(list, new Random(seed)).Next(Start, TimeSpan.FromHours(1))!.Mood == "highlight")
                firstPlace++;
        Assert.InRange(firstPlace, 0, 40); // 1 in 17 by weight, 1 in 5 without
    }

    [Fact]
    public void The_camera_moves_on_after_a_while()
    {
        var list = List(("pond", "a", "calm"), ("pond", "b", "calm"), ("meadow", "c", "calm"), ("meadow", "d", "calm"));
        var picker = new ClipPicker(list, new Random(1));
        var stay = TimeSpan.FromMinutes(4);
        var first = picker.Next(Start, stay)!.Place;
        Assert.Equal(first, picker.Next(Start.AddMinutes(3), stay)!.Place);
        Assert.NotEqual(first, picker.Next(Start.AddMinutes(4), stay)!.Place);
        Assert.Null(new ClipPicker(ClipList.Empty, new Random(1)).Next(Start, stay));
    }

    [Fact]
    public void Clips_in_a_folder_reach_the_wall()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sceneclips-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "pond"));
        try
        {
            if (!MakeClip(Path.Combine(folder, "pond", "a.mp4"))) return; // no ffmpeg on this machine
            File.WriteAllText(Path.Combine(folder, "clips.json"), """
                {"width":128,"height":64,"places":[{"id":"pond","name":"Pond"}],
                 "clips":[{"file":"pond/a.mp4","place":"pond","action":"blink","mood":"calm"}]}
                """);
            using var mgr = new CanvasManager(128, 64);
            var canvas = mgr.GetCanvas(0, "clips");
            var extension = (SceneClipsExtension)Activator.CreateInstance(typeof(SceneClipsExtension),
                BindingFlags.Instance | BindingFlags.NonPublic, null, [canvas], null)!;
            extension.DirectoryPath = folder;
            extension.Start();
            try
            {
                Assert.True(SpinWait.SpinUntil(() => canvas.Stats.Snapshot().Frames > 10, 20000), "no frames");
                Assert.Equal(1, extension.ClipCount);
                Assert.Equal("pond/blink", extension.NowPlaying);
            }
            finally
            {
                extension.Dispose();
            }
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static bool MakeClip(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("ffmpeg",
                $"-hide_banner -loglevel error -y -f lavfi -i testsrc=size=128x64:rate=16 -t 1 -pix_fmt yuv420p \"{path}\"")
            {
                UseShellExecute = false, CreateNoWindow = true
            })!;
            process.WaitForExit(30000);
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
