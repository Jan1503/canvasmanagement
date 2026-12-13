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

    /// <summary>
    ///     One crack: a few tiny tears in a row, each a burst of noise through a wide band. Nothing in it rings:
    ///     a short tone that dies away is what a bursting bubble sounds like, not wood.
    /// </summary>
    private struct Crack
    {
        public float Burst, BurstDecay, Force, Level, Pan, Soft, Thud, Gap;
        public Band Wood, Body;
        public int Tears, Wait, Left;
    }

    /// <summary>A band-pass that is too wide to have a pitch.</summary>
    private struct Band
    {
        private float _g, _k, _a, _s1, _s2;

        public void Tune(float hz, float q, int rate)
        {
            _g = MathF.Tan(MathF.PI * hz / rate);
            _k = 1 / q;
            _a = 1 / (1 + _g * (_g + _k));
        }

        public float Next(float x)
        {
            var v1 = _a * (_s1 + _g * (x - _s2));
            var v2 = _s2 + _g * v1;
            _s1 = 2 * v1 - _s1;
            _s2 = 2 * v2 - _s2;
            return v1 * _k;
        }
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
                if (c.Tears > 0 && --c.Wait <= 0)
                {
                    c.Tears--;
                    c.Burst = c.Force;
                    c.Force *= 0.65f + 0.25f * Noise();
                    c.Wait = (int)(c.Gap * (1 + 0.8f * Noise()));
                }
                var tear = Noise() * c.Burst;
                // Wood has no edge as sharp as a digital click, and the room swallows the highest part.
                c.Soft += (c.Wood.Next(tear) * 1.5f + tear * 0.06f - c.Soft) * 0.36f;
                var s = c.Soft;
                if (c.Thud > 0) s += c.Body.Next(c.Burst) * c.Thud * 0.5f;
                c.Burst *= c.BurstDecay;
                s *= c.Level;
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
            // Many faint ones, few loud ones; the loud ones come from deeper in the log.
            var power = MathF.Min(0.42f, 0.05f * MathF.Pow(Any(0.02f, 1), -0.55f));
            var deep = Math.Clamp((power - 0.05f) / 0.37f, 0, 1);
            Strike(power, Any(-0.8f, 0.8f), rate, Any(800, 2100) * (1 - 0.5f * deep), Any(0.0007f, 0.0018f) * (1 + deep), _random.Next(1, 4), deep);
        }
        while (_pops.TryDequeue(out var p))
        {
            Strike(0.5f + 0.6f * p.Power, p.Pan, rate, Any(420, 900), Any(0.0025f, 0.005f), _random.Next(2, 5), 1.6f);
            Strike(0.25f + 0.25f * p.Power, p.Pan, rate, Any(1100, 1900), 0.0009f, 2, 0);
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
            Strike(next.Power, next.Pan, rate, Any(700, 1900), Any(0.0006f, 0.0016f), _random.Next(1, 3), next.Power);
        }
    }

    /// <param name="hz">Middle of the band, 400 (a thick log) to 2100 (a splinter).</param>
    /// <param name="burst">How long one tear takes to die away, in seconds.</param>
    /// <param name="thud">How much of the log's body is heard, 0 for none.</param>
    private void Strike(float level, float pan, int rate, float hz, float burst, int tears, float thud)
    {
        ref var c = ref _cracks[_next];
        _next = (_next + 1) % Voices;
        c = default;
        // A lower band lets less of the noise through.
        c.Level = level * 5.6f * MathF.Sqrt(1800 / hz);
        c.Pan = Math.Clamp(pan, -1, 1);
        c.Force = 1;
        c.BurstDecay = MathF.Exp(-1 / (burst * rate));
        c.Tears = tears;
        c.Gap = Any(0.002f, 0.007f) * rate;
        c.Thud = thud;
        c.Wood.Tune(hz, 0.75f, rate);
        c.Body.Tune(Any(130, 260), 0.8f, rate);
        c.Left = (int)(rate * (burst * 8 + 0.012f) + c.Gap * 1.8f * tears);
    }
}
