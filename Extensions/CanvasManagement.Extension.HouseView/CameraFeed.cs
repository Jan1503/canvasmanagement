using System.Diagnostics;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace CanvasManagement.Extension.HouseView;

/// <summary>
///     One camera: an FFmpeg process that decodes the stream into small BGRA frames on a pipe. The newest
///     frame is kept as an immutable image for the renderer. A stream that ends, fails or stalls for 10 s is
///     started again after 3 s; until then the last picture stays (the renderer dims it).
/// </summary>
internal sealed partial class CameraFeed : IDisposable
{
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Stall = TimeSpan.FromSeconds(10);

    private readonly string _url;
    private readonly int _width;
    private readonly int _height;
    private readonly int _fps;
    private readonly CancellationTokenSource _cts = new();
    private readonly object _gate = new();
    private SKImage? _image;
    private Process? _process;
    private Task? _run;
    private long _lastFrameTicks;
    private bool _disposed;

    public CameraFeed(string name, string url, int width, int height, int fps)
    {
        Name = name;
        _url = url;
        _width = width;
        _height = height;
        _fps = fps;
    }

    public string Name { get; }

    /// <summary>Last FFmpeg error line (passwords hidden); empty while it runs fine.</summary>
    public string LastError { get; private set; } = "";

    /// <summary>Barrel correction 0–100 (0 off). Read for every frame, so a change shows at once.</summary>
    public int LensStrength { get; set; }

    /// <summary>The last attempt ended without a single frame (unreachable, wrong name, refused).</summary>
    public bool Failed { get; private set; }

    /// <summary>A frame came within the last few seconds.</summary>
    public bool IsLive => Environment.TickCount64 - Interlocked.Read(ref _lastFrameTicks) < 3000 &&
                          Interlocked.Read(ref _lastFrameTicks) != 0;

    /// <summary>Mean brightness 0–255 of the last frame (after straightening); 0 before the first one.</summary>
    public float Luma => Volatile.Read(ref _luma);

    private float _luma;

    /// <summary>Mean brightness of a BGRA frame, from every 7th pixel (enough for an average).</summary>
    internal static float MeanLuma(byte[] bgra)
    {
        long sum = 0;
        var n = 0;
        for (var i = 0; i + 3 < bgra.Length; i += 28)
        {
            sum += (bgra[i] + 5 * bgra[i + 1] + 2 * bgra[i + 2]) >> 3;
            n++;
        }
        return n == 0 ? 0 : (float)sum / n;
    }

    public bool HasPicture
    {
        get
        {
            lock (_gate) return _image != null;
        }
    }

    public void Start() => _run ??= Task.Run(() => RunAsync(_cts.Token));

    /// <summary>Draws the newest frame (if any) under the feed's lock, so it cannot be freed meanwhile.</summary>
    public bool Draw(Action<SKImage> draw)
    {
        lock (_gate)
        {
            if (_image == null) return false;
            draw(_image);
            return true;
        }
    }

    private async Task RunAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await DecodeAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
            }

            try
            {
                await Task.Delay(Retry, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    internal static List<string> Arguments(string url, int width, int height, int fps)
    {
        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin" };
        if (url.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("rtsps://", StringComparison.OrdinalIgnoreCase))
            args.AddRange(["-rtsp_transport", "tcp", "-timeout", "10000000"]);
        if (url.Contains("://", StringComparison.Ordinal))
            args.AddRange(["-fflags", "nobuffer", "-flags", "low_delay"]);
        else if (IsStill(url))
            args.AddRange(["-loop", "1", "-framerate", fps.ToString()]); // a still picture as a camera (setup, tests)
        else
            // A local file (tests, demos): played like a live camera. No low-delay flags here: with -re
            // they hold the first frame back for seconds.
            args.AddRange(["-re", "-stream_loop", "-1"]);
        args.AddRange(["-i", url, "-an", "-sn", "-dn",
            "-vf", $"fps={fps},scale={width}:{height}:flags=area", "-pix_fmt", "bgra", "-f", "rawvideo", "pipe:1"]);
        return args;
    }

    private static bool IsStill(string url) =>
        url.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || url.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase) ||
        url.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    private async Task DecodeAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo("ffmpeg")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var a in Arguments(_url, _width, _height, _fps)) psi.ArgumentList.Add(a);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("ffmpeg did not start");
        lock (_gate)
        {
            if (_disposed)
            {
                Kill(proc);
                return;
            }
            _process = proc;
        }

        var safe = Redact(_url);
        proc.ErrorDataReceived += (_, e) =>
        {
            if (!string.IsNullOrWhiteSpace(e.Data)) LastError = e.Data.Replace(_url, safe);
        };
        proc.BeginErrorReadLine();

        var started = Environment.TickCount64;
        var frames = 0;
        using var watchdog = new Timer(_ =>
        {
            var last = Interlocked.Read(ref _lastFrameTicks);
            var since = Environment.TickCount64 - Math.Max(last, started);
            if (since > Stall.TotalMilliseconds)
            {
                LastError = $"no picture for {Stall.TotalSeconds:0} s";
                Kill(proc);
            }
        }, null, 1000, 1000);
        await using var cancel = ct.Register(() => Kill(proc));

        var frameBytes = _width * _height * 4;
        var buffer = new byte[frameBytes];
        var straight = new byte[frameBytes];
        LensMap? map = null;
        var info = new SKImageInfo(_width, _height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        var stdout = proc.StandardOutput.BaseStream;
        while (!ct.IsCancellationRequested)
        {
            var n = await stdout.ReadAtLeastAsync(buffer, frameBytes, false, ct).ConfigureAwait(false);
            if (n < frameBytes) break; // stream ended or the process was killed

            var k = LensMap.StrengthToK(LensStrength);
            if (k <= 0)
                map = null;
            else if (map == null || !map.Fits(_width, _height, k))
                map = LensMap.For(_width, _height, LensStrength);
            map?.Apply(buffer, straight);

            var frame = map == null ? buffer : straight;
            Volatile.Write(ref _luma, MeanLuma(frame));
            var image = SKImage.FromPixelCopy(info, frame);
            if (image == null) continue;
            SKImage? old;
            lock (_gate)
            {
                old = _image;
                _image = image;
            }
            old?.Dispose();
            Interlocked.Exchange(ref _lastFrameTicks, Environment.TickCount64);
            LastError = "";
            Failed = false;
            frames++;
        }
        if (frames == 0) Failed = true;

        Kill(proc);
        lock (_gate)
            if (ReferenceEquals(_process, proc)) _process = null;
    }

    private static void Kill(Process proc)
    {
        try
        {
            if (!proc.HasExited) proc.Kill(true);
        }
        catch
        {
            // already gone
        }
    }

    /// <summary>The URL without a password, for messages.</summary>
    internal static string Redact(string url) => Credentials().Replace(url, "//$1:***@");

    [GeneratedRegex(@"//([^:/@]+):[^@/]*@")]
    private static partial Regex Credentials();

    public void Dispose()
    {
        Process? proc;
        SKImage? image;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            proc = _process;
            _process = null;
            image = _image;
            _image = null;
        }
        _cts.Cancel();
        if (proc != null) Kill(proc);
        image?.Dispose();
        // _cts stays undisposed: the decode task may still register on its token while it winds down.
    }
}
