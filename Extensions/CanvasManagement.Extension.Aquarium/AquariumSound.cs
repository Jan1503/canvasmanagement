using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>Music and the sound of the water. Runs on the audio thread; the extension only sets the switches.</summary>
internal sealed class AquariumSound
{
    private const int Voices = 10;
    private readonly Random _random = new();
    private readonly Blob[] _blobs = new Blob[Voices];
    private AmbientMusic? _music;
    private StereoReverb? _room;
    private float _brown, _low, _low2, _rumble, _fade, _time;
    private double _untilBlobs = 1;
    private int _left, _next;
    private uint _noise = 2463534242;

    private struct Blob
    {
        public float Phase, Hz, Rise, Level, Decay, Pan;
    }

    public volatile bool Music, Water;
    public volatile float Volume = 0.6f;

    public void Mix(Span<float> stereo, int rate)
    {
        var frames = stereo.Length / 2;
        var seconds = frames / (float)rate;
        _fade = MathF.Min(1, _fade + seconds / 3); // comes in softly
        var gain = Volume * Volume * _fade;
        if (Music) (_music ??= new AmbientMusic(AmbientMood.Ocean, rate)).Mix(stereo, gain * 1.25f);
        if (!Water) return;
        _room ??= new StereoReverb(rate, 0.6f, 0.8f);
        _time += seconds;
        Plan(seconds, rate);
        var swell = 0.65f + 0.35f * MathF.Sin(_time * 0.43f) * MathF.Sin(_time * 0.17f + 1);
        for (var f = 0; f < frames; f++)
        {
            _noise ^= _noise << 13;
            _noise ^= _noise >> 17;
            _noise ^= _noise << 5;
            var white = _noise / 2147483648f - 1;
            _brown = _brown * 0.996f + white * 0.06f;
            _low += (_brown - _low) * 0.03f;
            _low2 += (_low - _low2) * 0.03f;
            _rumble += (_low2 - _rumble) * 0.009f; // speakers and rooms only boom below 70 Hz
            var bed = (_low2 - _rumble) * 0.5f * swell;
            float l = 0, r = 0;
            for (var i = 0; i < Voices; i++)
            {
                ref var b = ref _blobs[i];
                if (b.Level < 0.0005f) continue;
                b.Phase += b.Hz / rate;
                if (b.Phase >= 1) b.Phase -= 1;
                b.Hz *= b.Rise;
                b.Level *= b.Decay;
                var s = MathF.Sin(b.Phase * MathF.Tau) * b.Level;
                l += s * (1 - b.Pan) * 0.5f;
                r += s * (1 + b.Pan) * 0.5f;
            }
            var (wl, wr) = _room.Next(l, r);
            stereo[f * 2] += (bed + l * 0.5f + wl * 1.4f) * gain;
            stereo[f * 2 + 1] += (bed + r * 0.5f + wr * 1.4f) * gain;
        }
    }

    /// <summary>Bubbles come in little runs, not evenly.</summary>
    private void Plan(float seconds, int rate)
    {
        _untilBlobs -= seconds;
        if (_untilBlobs > 0) return;
        if (_left <= 0)
        {
            _left = _random.Next(2, 10);
            _untilBlobs = 0.8 + _random.NextDouble() * 4.5;
            return;
        }
        _left--;
        _untilBlobs = 0.03 + _random.NextDouble() * 0.13;
        ref var b = ref _blobs[_next];
        _next = (_next + 1) % Voices;
        b.Phase = 0;
        b.Hz = 260 + (float)_random.NextDouble() * 620;
        b.Rise = 1 + 7.5f / rate * (0.6f + (float)_random.NextDouble());
        b.Level = 0.03f + 0.07f * (float)_random.NextDouble();
        b.Decay = MathF.Exp(-1f / (rate * (0.018f + 0.03f * (float)_random.NextDouble())));
        b.Pan = (float)_random.NextDouble() * 1.4f - 0.7f;
    }
}
