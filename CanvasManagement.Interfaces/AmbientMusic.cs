namespace CanvasManagement.Interfaces;

/// <summary>A room: eight damped delay lines per side and four all-passes. One instance per sound, audio thread only.</summary>
public sealed class StereoReverb
{
    private static readonly int[] Combs = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
    private static readonly int[] Passes = { 556, 441, 341, 225 };
    private readonly float[][] _comb = new float[16][];
    private readonly float[] _low = new float[16];
    private readonly int[] _at = new int[16];
    private readonly float[][] _pass = new float[8][];
    private readonly int[] _passAt = new int[8];
    private readonly float _feedback, _damp;

    /// <param name="sampleRate">Of the sound.</param>
    /// <param name="size">0 = small room, 1 = cathedral.</param>
    /// <param name="damp">0 = bright, 1 = dull.</param>
    public StereoReverb(int sampleRate, float size, float damp)
    {
        _feedback = 0.7f + Math.Clamp(size, 0, 1) * 0.28f;
        _damp = Math.Clamp(damp, 0, 1) * 0.6f;
        for (var i = 0; i < 16; i++)
            _comb[i] = new float[Math.Max(8, (Combs[i % 8] + (i >= 8 ? 23 : 0)) * sampleRate / 44100)];
        for (var i = 0; i < 8; i++)
            _pass[i] = new float[Math.Max(8, (Passes[i % 4] + (i >= 4 ? 23 : 0)) * sampleRate / 44100)];
    }

    /// <summary>The reverberation of one sample, without the sample itself.</summary>
    public (float Left, float Right) Next(float left, float right)
    {
        var input = (left + right) * 0.03f + 1e-20f;
        float l = 0, r = 0;
        for (var i = 0; i < 16; i++)
        {
            var buf = _comb[i];
            var v = buf[_at[i]];
            _low[i] = v * (1 - _damp) + _low[i] * _damp;
            buf[_at[i]] = input + _low[i] * _feedback;
            if (++_at[i] == buf.Length) _at[i] = 0;
            if (i < 8) l += v; else r += v;
        }
        for (var i = 0; i < 8; i++)
        {
            var buf = _pass[i];
            var v = buf[_passAt[i]];
            ref var x = ref i < 4 ? ref l : ref r;
            buf[_passAt[i]] = x + v * 0.5f;
            x = v - x;
            if (++_passAt[i] == buf.Length) _passAt[i] = 0;
        }
        return (l, r);
    }
}

/// <summary>Which place the music is for.</summary>
public enum AmbientMood
{
    /// <summary>Wide and slow: floating chords, high bells.</summary>
    Ocean,

    /// <summary>Warm and near: a soft piano over low strings.</summary>
    Hearth
}

/// <summary>
///     Calm music made as it plays, so it never repeats and needs no file: slow chords that melt into each other,
///     and single notes of the same scale over them. Call <see cref="Mix"/> from
///     <see cref="ICanvasAudioSource.Mix"/>.
/// </summary>
public sealed class AmbientMusic
{
    // Every chord shares notes with its neighbours, so any order sounds settled.
    private static readonly int[][] OceanChords =
    {
        new[] { 38, 50, 57, 61, 64, 69 }, // D maj9
        new[] { 35, 47, 54, 57, 62, 66 }, // B m7
        new[] { 43, 50, 55, 59, 62, 69 }, // G add9
        new[] { 40, 52, 55, 59, 62, 66 }, // E m9
        new[] { 45, 52, 57, 59, 64, 69 }  // A sus2
    };

    private static readonly int[][] HearthChords =
    {
        new[] { 41, 48, 53, 57, 60, 64 }, // F maj7
        new[] { 38, 45, 53, 57, 60, 65 }, // D m7
        new[] { 46, 53, 58, 62, 65, 69 }, // Bb maj7
        new[] { 43, 50, 55, 58, 62, 65 }, // G m7
        new[] { 36, 48, 55, 58, 62, 64 }  // C9
    };

    private static readonly int[] OceanScale = { 69, 71, 74, 76, 78, 81, 83, 86 };
    private static readonly int[] HearthScale = { 60, 62, 65, 67, 69, 72, 74, 77 };

    private const int PadVoices = 18;
    private const int Notes = 12;

    private readonly AmbientMood _mood;
    private readonly Random _random;
    private readonly int _rate;
    private readonly StereoReverb _reverb;
    private readonly Pad[] _pads = new Pad[PadVoices];
    private readonly Note[] _notes = new Note[Notes];
    private readonly float[] _echoL, _echoR;
    private int _echoAtL, _echoAtR, _padAt, _noteAt, _chord, _lastNote = 3;
    private double _untilChord, _untilNote = 4;
    private float _lfo, _lowL, _lowR;

    private struct Pad
    {
        public double Phase, Phase2;
        public float Step, Step2, Level, Target, Pan;
    }

    private struct Note
    {
        public double Phase;
        public float Step, Level, Decay, Attack, Pan;
    }

    public AmbientMusic(AmbientMood mood, int sampleRate, int seed = 0)
    {
        _mood = mood;
        _rate = sampleRate;
        _random = seed == 0 ? new Random() : new Random(seed);
        _reverb = new StereoReverb(sampleRate, mood == AmbientMood.Ocean ? 0.85f : 0.55f, 0.6f);
        _echoL = new float[(int)(sampleRate * 0.53)];
        _echoR = new float[(int)(sampleRate * 0.71)];
    }

    /// <summary>Adds the music to an interleaved stereo buffer.</summary>
    public void Mix(Span<float> stereo, float gain)
    {
        var frames = stereo.Length / 2;
        var seconds = frames / (double)_rate;
        Compose(seconds);
        var ocean = _mood == AmbientMood.Ocean;
        // Chords fade over seconds: one step per block is far below hearing.
        var glide = 1 - (float)Math.Exp(-seconds / (ocean ? 3.2 : 2.2));
        for (var i = 0; i < PadVoices; i++)
        {
            ref var p = ref _pads[i];
            p.Level += (p.Target - p.Level) * glide;
        }
        _lfo += (float)seconds;
        var swell = 0.85f + 0.15f * MathF.Sin(_lfo * 0.37f);
        var bright = (ocean ? 0.06f : 0.045f) * (1 + 0.5f * MathF.Sin(_lfo * 0.19f + 1));
        Span<float> padL = stackalloc float[frames];
        Span<float> padR = stackalloc float[frames];
        padL.Clear();
        padR.Clear();
        for (var i = 0; i < PadVoices; i++)
        {
            ref var p = ref _pads[i];
            if (p.Level < 0.0005f) continue;
            var l = p.Level * (1 - p.Pan) * 0.5f * swell;
            var r = p.Level * (1 + p.Pan) * 0.5f * swell;
            for (var f = 0; f < frames; f++)
            {
                // Two slightly different pitches beat against each other: that is what makes it float.
                var s = Wave(p.Phase) + Wave(p.Phase2);
                p.Phase += p.Step;
                p.Phase2 += p.Step2;
                if (p.Phase >= 1) p.Phase -= 1;
                if (p.Phase2 >= 1) p.Phase2 -= 1;
                padL[f] += s * l;
                padR[f] += s * r;
            }
        }
        for (var f = 0; f < frames; f++)
        {
            _lowL += (padL[f] - _lowL) * bright * 2;
            _lowR += (padR[f] - _lowR) * bright * 2;
            float l = 0, r = 0;
            for (var i = 0; i < Notes; i++)
            {
                ref var n = ref _notes[i];
                if (n.Level < 0.0002f) continue;
                n.Attack = MathF.Min(1, n.Attack + (ocean ? 0.0006f : 0.004f));
                var t = (float)n.Phase;
                var s = MathF.Sin(t * MathF.Tau);
                s += ocean
                    ? 0.22f * n.Level * 4 * MathF.Sin(t * MathF.Tau * 3.01f) + 0.1f * MathF.Sin(t * MathF.Tau * 2)
                    : 0.45f * n.Level * 3 * MathF.Sin(t * MathF.Tau * 2) + 0.16f * n.Level * 4 * MathF.Sin(t * MathF.Tau * 3);
                s *= n.Level * n.Attack;
                n.Phase += n.Step;
                if (n.Phase >= 1000) n.Phase -= 1000;
                n.Level *= n.Decay;
                l += s * (1 - n.Pan) * 0.5f;
                r += s * (1 + n.Pan) * 0.5f;
            }
            var il = _echoAtL;
            var ir = _echoAtR;
            var el = _echoL[il];
            var er = _echoR[ir];
            _echoL[il] = l + er * 0.34f;
            _echoR[ir] = r + el * 0.34f;
            if (++_echoAtL == _echoL.Length) _echoAtL = 0;
            if (++_echoAtR == _echoR.Length) _echoAtR = 0;
            l += el * 0.5f + _lowL;
            r += er * 0.5f + _lowR;
            var (wl, wr) = _reverb.Next(l, r);
            stereo[f * 2] += (l * 0.55f + wl * 1.1f) * gain;
            stereo[f * 2 + 1] += (r * 0.55f + wr * 1.1f) * gain;
        }
    }

    /// <summary>A sine with a little of a soft saw in it (cheap: a parabola and its octave).</summary>
    private static float Wave(double phase)
    {
        var x = (float)phase * 2 - 1;
        var s = 4 * x * (1 - MathF.Abs(x));
        var y = x * 2;
        if (y > 1) y -= 2; else if (y < -1) y += 2;
        return s + 0.28f * 4 * y * (1 - MathF.Abs(y));
    }

    private void Compose(double seconds)
    {
        var ocean = _mood == AmbientMood.Ocean;
        _untilChord -= seconds;
        if (_untilChord <= 0)
        {
            _untilChord = (ocean ? 13 : 9) + _random.NextDouble() * 5;
            var chords = ocean ? OceanChords : HearthChords;
            _chord = (_chord + 1 + _random.Next(chords.Length - 1)) % chords.Length;
            for (var i = 0; i < PadVoices; i++) _pads[i].Target = 0;
            var chord = chords[_chord];
            for (var i = 0; i < chord.Length; i++)
            {
                var hz = SoundSynth.Midi(chord[i]);
                ref var p = ref _pads[_padAt];
                _padAt = (_padAt + 1) % PadVoices;
                p.Phase = _random.NextDouble();
                p.Phase2 = _random.NextDouble();
                p.Step = hz / _rate;
                p.Step2 = hz * (1.0025f + 0.002f * (float)_random.NextDouble()) / _rate;
                p.Level = 0;
                p.Target = (i == 0 ? 0.055f : 0.062f - i * 0.004f) * (ocean ? 1 : 0.8f);
                p.Pan = i == 0 ? 0 : (i % 2 == 0 ? 0.55f : -0.55f);
            }
        }

        _untilNote -= seconds;
        if (_untilNote > 0) return;
        _untilNote = ocean ? 1.2 + _random.NextDouble() * 3.6 : 0.55 + _random.Next(1, 5) * 0.55;
        var scale = ocean ? OceanScale : HearthScale;
        // Small steps most of the time, so it is a tune and not a lottery.
        _lastNote = Math.Clamp(_lastNote + _random.Next(-2, 3), 0, scale.Length - 1);
        Strike(scale[_lastNote], 0.16f + 0.1f * (float)_random.NextDouble());
        if (_random.NextDouble() < 0.28) Strike(scale[Math.Max(0, _lastNote - 2)], 0.12f);
    }

    private void Strike(int note, float level)
    {
        ref var n = ref _notes[_noteAt];
        _noteAt = (_noteAt + 1) % Notes;
        n.Phase = 0;
        n.Step = SoundSynth.Midi(note) / _rate;
        n.Level = level;
        n.Attack = 0;
        n.Decay = (float)Math.Exp(-1.0 / (_rate * (_mood == AmbientMood.Ocean ? 1.5 : 1.1)));
        n.Pan = (float)_random.NextDouble() * 1.2f - 0.6f;
    }
}
