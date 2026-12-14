using System.Collections.Concurrent;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.Fireworks;

/// <summary>
///     What fireworks sound like from some way off, made as it plays: the thud of the mortar, a whistle now and
///     then, the bang that rolls away over the houses, and crackling stars. The picture says when.
/// </summary>
internal sealed class FireworkSound
{
    private enum Kind
    {
        Thud,
        Whistle,
        Bang,
        Crackle
    }

    private const int Voices = 28;
    private readonly ConcurrentQueue<(Kind Kind, float Power, float Pan, float Delay, float Seconds)> _asked = new();
    private readonly Voice[] _voices = new Voice[Voices];
    private readonly Random _random = new();
    private StereoReverb? _echo;
    private uint _noise = 2463534242;
    private int _next;

    private struct Voice
    {
        public Kind Kind;
        public float Level, Pan, Env, Fall, Low, Low2, Cut, CutFall, CutEnd, Phase, Hz, Snap, SnapFall, Tick;
        public int Wait, Left, Age;
    }

    public volatile float Volume = 0.5f;
    public volatile bool On;

    private void Ask(Kind kind, float power, float pan, float delay, float seconds = 1.5f)
    {
        if (On && _asked.Count < 40) _asked.Enqueue((kind, power, pan, delay, seconds));
    }

    public void Launch(float pan, bool whistle)
    {
        Ask(Kind.Thud, 0.5f, pan, 0.05f);
        if (whistle) Ask(Kind.Whistle, 0.5f, pan, 0.15f);
    }

    /// <summary>Sound is slower than light: a large shell is high up and comes later.</summary>
    public void Burst(float power, float pan, bool crackling)
    {
        Ask(Kind.Bang, power, pan, 0.12f + 0.2f * power);
        if (crackling) Ask(Kind.Crackle, 0.6f, pan, 0.6f);
    }

    /// <param name="power">0..1.</param>
    /// <param name="pan">-1..1.</param>
    /// <param name="seconds">How long.</param>
    public void Crackle(float power, float pan, float seconds = 1.2f) => Ask(Kind.Crackle, power, pan, 0.1f, seconds);

    private float Noise()
    {
        _noise ^= _noise << 13;
        _noise ^= _noise >> 17;
        _noise ^= _noise << 5;
        return _noise / 2147483648f - 1;
    }

    private float Any(float a, float b) => a + (b - a) * (float)_random.NextDouble();

    public void Mix(Span<float> stereo, int rate)
    {
        _echo ??= new StereoReverb(rate, 0.72f, 0.85f);
        while (_asked.TryDequeue(out var a)) Begin(a.Kind, a.Power, a.Pan, a.Delay, a.Seconds, rate);
        var gain = Volume * Volume * 0.95f;
        for (var f = 0; f < stereo.Length / 2; f++)
        {
            float l = 0, r = 0;
            for (var i = 0; i < Voices; i++)
            {
                ref var v = ref _voices[i];
                if (v.Left <= 0) continue;
                if (v.Wait > 0)
                {
                    v.Wait--;
                    continue;
                }
                v.Left--;
                v.Age++;
                var s = Next(ref v, rate) * v.Level;
                l += s * (1 - v.Pan * 0.6f);
                r += s * (1 + v.Pan * 0.6f);
            }
            var (el, er) = _echo.Next(l, r);
            stereo[f * 2] += MathF.Tanh((l + el * 1.5f) * gain) * 0.85f;
            stereo[f * 2 + 1] += MathF.Tanh((r + er * 1.5f) * gain) * 0.85f;
        }
    }

    private float Next(ref Voice v, int rate)
    {
        var n = Noise();
        switch (v.Kind)
        {
            case Kind.Whistle:
            {
                // Up with the rocket, thin and not quite steady.
                var t = v.Age / (float)rate;
                var hz = v.Hz * (1 + 0.45f * t) * (1 + 0.012f * MathF.Sin(t * 47));
                v.Phase += hz / rate;
                v.Phase -= MathF.Floor(v.Phase);
                var env = MathF.Min(1, t * 8) * MathF.Min(1, v.Left / (rate * 0.25f));
                v.Low += (n - v.Low) * 0.3f;
                return (MathF.Sin(v.Phase * MathF.Tau) + v.Low * 0.25f) * env;
            }
            case Kind.Crackle:
            {
                // Hundreds of tiny bangs; each one only a burst of noise.
                var t = v.Left / (float)(v.Left + v.Age);
                if (_random.NextDouble() < (20 + 150 * t * t) / rate) v.Tick = Any(0.25f, 1);
                v.Tick *= v.Fall;
                v.Low += (n * v.Tick - v.Low) * 0.42f;
                return v.Low;
            }
            default:
            {
                // Noise that gets duller while it dies away: the shock, then the rolling.
                v.Env *= v.Fall;
                v.Cut = v.CutEnd + (v.Cut - v.CutEnd) * v.CutFall;
                v.Low += (n - v.Low) * v.Cut;
                v.Low2 += (v.Low - v.Low2) * v.Cut;
                v.Snap *= v.SnapFall;
                v.Hz *= 0.99994f;
                v.Phase += v.Hz / rate;
                var attack = MathF.Min(1, v.Age / (rate * 0.002f));
                // Dull noise is quiet; the division keeps the body of it.
                return attack * (v.Low2 / MathF.Sqrt(v.Cut) * 1.9f * v.Env + MathF.Sin(v.Phase * MathF.Tau) * v.Env * v.Env * 0.8f + v.Low * v.Snap);
            }
        }
    }

    private void Begin(Kind kind, float power, float pan, float delay, float seconds, int rate)
    {
        ref var v = ref _voices[_next];
        _next = (_next + 1) % Voices;
        v = default;
        v.Kind = kind;
        v.Pan = pan;
        v.Wait = (int)(delay * rate);
        v.Env = 1;
        float Cut(float hz) => 1 - MathF.Exp(-MathF.Tau * hz / rate);
        float Decay(float seconds) => MathF.Exp(-1 / (seconds * rate));
        switch (kind)
        {
            case Kind.Thud:
                v.Level = 0.16f * power * 2;
                v.Fall = Decay(0.07f);
                v.Cut = Cut(420);
                v.CutEnd = Cut(110);
                v.CutFall = Decay(0.03f);
                v.Hz = 85;
                v.Left = (int)(rate * 0.5f);
                break;
            case Kind.Bang:
                v.Level = 0.2f + 0.42f * power;
                v.Fall = Decay(0.16f + 0.26f * power);
                v.Cut = Cut(Any(1300, 2400));
                v.CutEnd = Cut(Any(95, 150));
                v.CutFall = Decay(0.035f + 0.04f * power);
                v.Snap = 1.1f;
                v.SnapFall = Decay(0.005f);
                v.Hz = Any(52, 74);
                v.Left = (int)(rate * (1.2f + 1.4f * power));
                break;
            case Kind.Whistle:
                v.Level = 0.022f;
                v.Hz = Any(1500, 2300);
                v.Left = (int)(rate * Any(0.7f, 1.0f));
                break;
            case Kind.Crackle:
                v.Level = 0.5f * power;
                v.Fall = Decay(0.0012f);
                v.Left = (int)(rate * seconds);
                break;
        }
    }
}
