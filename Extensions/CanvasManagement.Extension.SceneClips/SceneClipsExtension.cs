using System.Diagnostics;
using System.Runtime.InteropServices;
using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.SceneClips;

/// <summary>
///     Endless footage from a few fixed camera places, made of short clips that start and end on the same resting
///     picture. The tool tools/SceneClips makes them and writes clips.json; this only plays. Clips of one place follow each
///     other without a visible cut, because each ends where the next begins.
/// </summary>
[ExtensionInfo("Scene Clips",
    "Endless scenes from short clips made by the Scene Clips tool (clips.json in a folder)",
    "Media Players",
    IconResourceName = "sceneclips.svg")]
public sealed class SceneClipsExtension : ICanvasExtension, IDisposable
{
    private readonly ICanvas _canvas;
    private readonly Lock _lock = new();
    private string _directory = "Media/Capybaras";
    private CancellationTokenSource? _cts;
    private Thread? _thread;
    private Process? _ffmpeg;
    private bool _disposed;

    internal SceneClipsExtension(ICanvas canvas) => _canvas = canvas ?? throw new ArgumentNullException(nameof(canvas));

    [ExtensionParameter("Directory", "Folder with clips.json, relative to the program or absolute",
        DefaultValue = "Media/Capybaras", Order = 1)]
    public string DirectoryPath
    {
        get => _directory;
        set
        {
            var v = (value ?? "").Trim();
            if (_directory == v) return;
            _directory = v;
            if (IsRunning) Restart();
        }
    }

    [ExtensionParameter("Minutes per Place", "How long the camera stays at one place before it cuts to another",
        DefaultValue = 4, MinValue = 1, MaxValue = 60, Unit = "min", Order = 2)]
    public int MinutesPerPlace { get; set; } = 4;

    [ExtensionParameter("Now Playing", "Current clip (read-only)", ReadOnly = true, Order = 10)]
    public string NowPlaying { get; private set; } = "";

    [ExtensionParameter("Clip Count", "Clips in clips.json (read-only)", ReadOnly = true, Order = 11)]
    public int ClipCount { get; private set; }

    public string Name => "Scene Clips";
    public bool IsRunning { get; private set; }

    [ExtensionMethod("Next", "Skip to the next clip", Category = "Playback", IconName = "skip", Order = 10)]
    public void Next() => StopFFmpeg();

    public void Start()
    {
        lock (_lock)
        {
            if (IsRunning) return;
            IsRunning = true;
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _thread = new Thread(() => Play(token)) { Name = "SceneClips", IsBackground = true };
            _thread.Start();
        }
    }

    public void Stop()
    {
        Thread? thread;
        lock (_lock)
        {
            if (!IsRunning) return;
            IsRunning = false;
            _cts?.Cancel();
            thread = _thread;
            _thread = null;
        }

        StopFFmpeg();
        thread?.Join(2000);
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop();
    }

    private void Restart()
    {
        Stop();
        Start();
    }

    private string Folder()
    {
        var raw = string.IsNullOrWhiteSpace(_directory) ? "Media/Capybaras" : _directory;
        return Path.IsPathRooted(raw) ? raw : Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, raw));
    }

    /// <summary>One clip after the other until stopped. clips.json is read again whenever it changes.</summary>
    private void Play(CancellationToken token)
    {
        var list = ClipList.Empty;
        var picker = new ClipPicker(list, Random.Shared);
        var stamp = DateTime.MinValue;
        var frame = new SKBitmap(new SKImageInfo(_canvas.Width, _canvas.Height, SKColorType.Bgra8888));
        try
        {
            while (!token.IsCancellationRequested)
                frame = PlayNext(frame, ref list, ref picker, ref stamp, token);
        }
        finally
        {
            frame.Dispose();
        }
    }

    private SKBitmap PlayNext(SKBitmap frame, ref ClipList list, ref ClipPicker picker, ref DateTime stamp,
        CancellationToken token)
    {
        if (frame.Width != _canvas.Width || frame.Height != _canvas.Height)
        {
            frame.Dispose();
            frame = new SKBitmap(new SKImageInfo(_canvas.Width, _canvas.Height, SKColorType.Bgra8888));
        }

        {
            var folder = Folder();
            var index = Path.Combine(folder, "clips.json");
            try
            {
                var changed = File.Exists(index) ? File.GetLastWriteTimeUtc(index) : DateTime.MinValue;
                if (changed != stamp)
                {
                    list = changed == DateTime.MinValue ? ClipList.Empty : ClipList.Load(index);
                    picker = new ClipPicker(list, Random.Shared);
                    stamp = changed;
                    ClipCount = list.Clips.Count;
                    Console.WriteLine($"[SceneClips] {list.Clips.Count} clip(s) at {list.Places.Count} place(s) in {folder}");
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException
                                          or KeyNotFoundException or InvalidOperationException)
            {
                // Probably written right now; the old list stays.
                Console.WriteLine($"[SceneClips] clips.json: {e.Message}");
            }

            var clip = picker.Next(DateTime.UtcNow, TimeSpan.FromMinutes(Math.Max(1, MinutesPerPlace)));
            var path = clip is null ? null : Path.Combine(folder, clip.File);
            if (path is null || !File.Exists(path))
            {
                ShowStatus(frame, clip is null ? "No clips" : "Missing clip", clip?.File ?? folder);
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(clip is null ? 10 : 2));
                return frame;
            }

            NowPlaying = $"{clip!.Place}/{clip.Action}";
            if (!PlayFile(path, frame, token)) token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2));
            return frame;
        }
    }

    /// <summary>
    ///     Decodes one file at its own speed (-re) straight into the size of the canvas. The last frame stays on the wall
    ///     until the next clip begins, and both show the same resting picture.
    /// </summary>
    private bool PlayFile(string path, SKBitmap frame, CancellationToken token)
    {
        var (width, height) = (frame.Width, frame.Height);
        var start = new ProcessStartInfo("ffmpeg")
        {
            RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in (string[])
                 [
                     "-hide_banner", "-loglevel", "error", "-nostdin", "-re", "-i", path, "-map", "0:v:0", "-an",
                     "-vf", $"scale={width}:{height}:flags=bilinear", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"
                 ])
            start.ArgumentList.Add(argument);

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new InvalidOperationException("ffmpeg did not start");
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowStatus(frame, "ffmpeg missing", e.Message);
            return false;
        }

        lock (_lock) _ffmpeg = process;
        process.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrEmpty(e.Data)) Console.WriteLine($"[SceneClips/FFmpeg] {e.Data}");
        };
        process.BeginErrorReadLine();
        var frames = 0;
        try
        {
            var size = width * height * 4;
            var buffer = new byte[size];
            var stream = process.StandardOutput.BaseStream;
            while (!token.IsCancellationRequested)
            {
                var read = 0;
                while (read < size)
                {
                    var n = stream.Read(buffer, read, size - read);
                    if (n == 0) return frames > 0;
                    read += n;
                }

                // The canvas was resized: the next clip starts at the new size.
                if (_canvas.Width != width || _canvas.Height != height) return true;
                Marshal.Copy(buffer, 0, frame.GetPixels(), size);
                _canvas.SubmitCompletedFrame(frame);
                frames++;
            }

            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidOperationException)
        {
            return frames > 0;
        }
        finally
        {
            StopFFmpeg();
        }
    }

    private void StopFFmpeg()
    {
        Process? process;
        lock (_lock)
        {
            process = _ffmpeg;
            _ffmpeg = null;
        }

        if (process is null) return;
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
                process.WaitForExit(1000);
            }
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // Already gone.
        }

        process.Dispose();
    }

    private void ShowStatus(SKBitmap frame, string title, string detail)
    {
        if (!IsRunning) return;
        using var canvas = new SKCanvas(frame);
        canvas.Clear(new SKColor(12, 10, 16));
        CanvasText.Draw(canvas, _canvas, title, new SKColor(255, 200, 80), 6, frame.Height * 0.42f,
            Math.Max(10, frame.Height * 0.16f), SKTextAlign.Left, true, frame.Width - 12);
        CanvasText.Draw(canvas, _canvas, detail, new SKColor(210, 210, 220), 6, frame.Height * 0.68f,
            Math.Max(8, frame.Height * 0.10f), SKTextAlign.Left, true, frame.Width - 12);
        canvas.Flush();
        _canvas.SubmitCompletedFrame(frame);
    }
}
