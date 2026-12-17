using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CanvasManagement;

/// <summary>
///     Sleeps until a <see cref="Stopwatch" /> tick on Linux with <c>clock_nanosleep</c> and a 1 us timer slack,
///     so a frame deadline is met without spinning through the last 1.5 ms (Thread.Sleep only has ~1 ms
///     granularity). Elsewhere <see cref="Available" /> is false and the caller keeps its sleep + spin.
/// </summary>
internal static class PreciseSleep
{
    private const int ClockMonotonic = 1;
    private const int PrSetTimerSlack = 29;

    [ThreadStatic] private static bool _slackSet;

    public static bool Available { get; } = Probe();

    /// <summary>Sleeps until <paramref name="deadlineTicks" /> of <paramref name="sw" /> (returns at once when past).</summary>
    public static void Until(Stopwatch sw, long deadlineTicks)
    {
        if (!_slackSet)
        {
            _slackSet = true;
            try { _ = prctl(PrSetTimerSlack, 1000, 0, 0, 0); }
            catch (Exception) { }
        }

        var left = deadlineTicks - sw.ElapsedTicks;
        if (left <= 0) return;
        var ns = (long)(left * (1_000_000_000.0 / Stopwatch.Frequency));
        var ts = new Timespec { Sec = (nint)(ns / 1_000_000_000), Nsec = (nint)(ns % 1_000_000_000) };
        _ = clock_nanosleep(ClockMonotonic, 0, ref ts, IntPtr.Zero);   // EINTR: the caller loops
    }

    private static bool Probe()
    {
        if (!OperatingSystem.IsLinux()) return false;
        try
        {
            var ts = new Timespec { Sec = 0, Nsec = 1 };
            return clock_nanosleep(ClockMonotonic, 0, ref ts, IntPtr.Zero) == 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Timespec
    {
        public nint Sec;
        public nint Nsec;
    }

    [DllImport("libc", EntryPoint = "clock_nanosleep")]
    private static extern int clock_nanosleep(int clockId, int flags, ref Timespec request, IntPtr remain);

    [DllImport("libc", EntryPoint = "prctl")]
    private static extern int prctl(int option, nuint arg2, nuint arg3, nuint arg4, nuint arg5);
}
