using System.Collections.Concurrent;
using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>
///     The sound of burning wood, made as it plays: the breath of the flames, a steady fine crackle in clusters,
///     and the loud pops the picture announces when sparks fly.
/// </summary>
internal sealed class FireSound
{
    private const int Voices = 24;
    private readonly Random _random = new();
    private readonly Crack[] _cracks = new Crack[Voices];
    private readonly ConcurrentQueue<(float Power, float Pan)> _pops = new();
    private readonly Queue<(double At, float Power, float Pan)> _after = new();
    private AmbientMusic? _music;
    private StereoReverb? _room;
    private float _brownL, _brownR, _lowL, _lowR, _low2L, _low2R, _slowL, _slowR, _hissL, _hissR, _fade, _breath = 0.5f, _breathTo = 0.5f, _busy = 0.5f, _busyTo = 0.5f;
    private double _clock, _breathNext, _busyNext;
    private int _next;
    private uint _noise = 88172645;

    /// <summary>One crack: a tiny burst of noise that makes two resonances of the wood ring.</summary>
    private struct Crack
    {
        public float Burst, BurstDecay, Soft, Level, Pan, G1, G2;
        public float A1, A2, B1, B2, C1, C2, D1, D2;
        public int Left;
    }

    public volatile bool Fire = true, Music;
    public volatile float Volume = 0.5f, Size = 0.7f;

    /// <summary>A pop, at once. <paramref name="power"/> 0..1, <paramref name="pan"/> -1..1.</summary>
    public void Pop(float power, float pan)
    {
        if (_pops.Count < 8) _pops.Enqueue((power, pan));
    }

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
        var frames = stereo.Length / 2;
        var seconds = frames / (float)rate;
        _clock += seconds;
        _fade = MathF.Min(1, _fade + seconds / 2);
        var gain = Volume * Volume * _fade * 1.6f;
        if (Music) (_music ??= new AmbientMusic(AmbientMood.Hearth, rate)).Mix(stereo, gain * 0.42f);
        if (!Fire)
        {
            _pops.Clear();
            return;
        }
        _room ??= new StereoReverb(rate, 0.15f, 0.7f);
        Plan(seconds, rate);

        var glide = 1 - MathF.Exp(-seconds * 5);
        _breath += (_breathTo - _breath) * glide;
        var roar = (0.3f + 0.9f * _breath) * (0.15f + 0.4f * Size);
        var hiss = (0.2f + _breath * _breath) * 0.010f * (0.4f + Size);
        for (var f = 0; f < frames; f++)
        {
            float a = Noise(), b = Noise();
            _brownL = _brownL * 0.995f + a * 0.05f;
            _brownR = _brownR * 0.995f + (a * 0.3f + b * 0.7f) * 0.05f;
            _lowL += (_brownL - _lowL) * 0.045f;
            _lowR += (_brownR - _lowR) * 0.045f;
            _low2L += (_lowL - _low2L) * 0.07f;
            _low2R += (_lowR - _low2R) * 0.07f;
            _slowL += (_low2L - _slowL) * 0.013f;
            _slowR += (_low2R - _slowR) * 0.013f;
            _hissL += (a - _hissL) * 0.35f;
            _hissR += (b - _hissR) * 0.35f;
            float l = 0, r = 0;
            for (var i = 0; i < Voices; i++)
            {
                ref var c = ref _cracks[i];
                if (c.Left <= 0) continue;
                c.Left--;
                // Wood has no edge as sharp as a digital click.
                c.Soft += (Noise() * c.Burst - c.Soft) * 0.42f;
                var x = c.Soft;
                c.Burst *= c.BurstDecay;
                var y1 = x + c.A1 * c.B1 + c.A2 * c.B2;
                c.B2 = c.B1;
                c.B1 = y1;
                var y2 = x + c.C1 * c.D1 + c.C2 * c.D2;
                c.D2 = c.D1;
                c.D1 = y2;
                var s = (x * 0.9f + y1 * c.G1 + y2 * c.G2) * c.Level;
                l += s * (1 - c.Pan * 0.7f);
                r += s * (1 + c.Pan * 0.7f);
            }
            var (wl, wr) = _room.Next(l, r);
            l = (_low2L - _slowL) * roar + (a - _hissL) * hiss + l + wl * 0.9f;
            r = (_low2R - _slowR) * roar + (b - _hissR) * hiss + r + wr * 0.9f;
            // Soft knee: a loud pop stays a pop and does not clip.
            stereo[f * 2] += MathF.Tanh(l * gain * 1.1f) * 0.85f;
            stereo[f * 2 + 1] += MathF.Tanh(r * gain * 1.1f) * 0.85f;
        }
    }

    private void Plan(float seconds, int rate)
    {
        if (_clock > _breathNext)
        {
            _breathNext = _clock + Any(0.12f, 0.6f);
            _breathTo = MathF.Pow(Any(0, 1), 1.6f);
        }
        if (_clock > _busyNext)
        {
            // Wood crackles in spells: quiet for seconds, then all at once.
            _busyNext = _clock + Any(0.4f, 3.5f);
            _busyTo = MathF.Pow(Any(0, 1), 2.2f);
        }
        _busy += (_busyTo - _busy) * (1 - MathF.Exp(-seconds * 4));
        var often = (1.6f + 26 * _busy) * (0.4f + 0.8f * Size);
        if (_random.NextDouble() < often * seconds)
        {
            // Many faint ones, few loud ones.
            var power = 0.05f * MathF.Pow(Any(0.02f, 1), -0.55f);
            Strike(MathF.Min(0.42f, power), Any(-0.8f, 0.8f), rate, Any(1400, 5200), Any(0.0004f, 0.0016f), Any(0.0012f, 0.005f));
        }
        while (_pops.TryDequeue(out var p))
        {
            Strike(0.4f + 0.6f * p.Power, p.Pan, rate, Any(650, 1500), Any(0.0012f, 0.003f), Any(0.007f, 0.016f));
            Strike(0.25f + 0.3f * p.Power, p.Pan, rate, Any(2200, 4200), 0.0005f, 0.003f);
            var n = _random.Next(2, 4 + (int)(9 * p.Power));
            var at = _clock;
            for (var i = 0; i < n; i++)
            {
                at += Any(0.015f, 0.09f);
                _after.Enqueue((at, Any(0.06f, 0.3f), p.Pan + Any(-0.2f, 0.2f)));
            }
        }
        while (_after.TryPeek(out var next) && next.At <= _clock)
        {
            _after.Dequeue();
            Strike(next.Power, next.Pan, rate, Any(1800, 5600), Any(0.0003f, 0.0012f), Any(0.001f, 0.004f));
        }
    }

    private void Strike(float level, float pan, int rate, float hz, float burst, float ring)
    {
        ref var c = ref _cracks[_next];
        _next = (_next + 1) % Voices;
        c = default;
        c.Level = level;
        c.Pan = Math.Clamp(pan, -1, 1);
        c.Burst = 1;
        c.BurstDecay = MathF.Exp(-1 / (burst * rate));
        c.Left = (int)(rate * (burst + ring) * 9);
        var r1 = MathF.Exp(-1 / (ring * rate));
        var r2 = MathF.Exp(-1 / (ring * 0.6f * rate));
        var other = MathF.Min(hz * Any(1.6f, 2.4f), rate * 0.4f);
        c.A1 = 2 * r1 * MathF.Cos(MathF.Tau * hz / rate);
        c.A2 = -r1 * r1;
        c.G1 = 2.6f * MathF.Sqrt(1 - r1 * r1);
        c.G2 = 2.1f * MathF.Sqrt(1 - r2 * r2);
        c.C1 = 2 * r2 * MathF.Cos(MathF.Tau * other / rate);
        c.C2 = -r2 * r2;
    }
}
