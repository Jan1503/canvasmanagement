using CanvasManagement.Interfaces;

namespace CanvasManagement.Extension.Fireplace;

/// <summary>How the wood lies.</summary>
internal enum Pile
{
    /// <summary>Four logs in full flame.</summary>
    Full,
    /// <summary>Thinner, the upper ones have slid down.</summary>
    Slumped,
    /// <summary>Broken in the middle.</summary>
    Broken,
    /// <summary>Charred pieces in the embers.</summary>
    Remains,
    /// <summary>Two new logs on the embers.</summary>
    First,
    /// <summary>All new logs, not yet charred.</summary>
    Fresh
}

/// <summary>
///     The life of a fire: it burns high, the wood falls in, the flames get small, at last they only flicker over
///     the embers. Then somebody puts new wood on it and it grows again.
/// </summary>
internal sealed class BurnCycle
{
    /// <summary>Seconds from the first new log to the full fire.</summary>
    public const float BuildTime = 60;

    private const float FirstLogs = 1.5f, AllLogs = 5.5f;
    private float _burnt, _build = -1, _from;
    private bool _onEmbers;

    /// <summary>Minutes from full flame to the last flicker; 0: it never burns down.</summary>
    public int Minutes { get; set; }

    public Pile Pile { get; private set; } = Pile.Full;

    /// <summary>Size of the flames, 1 to almost nothing.</summary>
    public float Flames { get; private set; } = 1;

    /// <summary>How much the embers glow, about 1.</summary>
    public float Embers { get; private set; } = 1;

    /// <summary>New wood, now.</summary>
    public void AddWood()
    {
        if (_build >= 0) return;
        _build = 0;
        _from = Flames;
        _onEmbers = Pile is Pile.Broken or Pile.Remains;
    }

    public void Update(float dt)
    {
        if (_build >= 0)
        {
            _build += dt;
            // The new wood takes some heat first, then it catches fire.
            var low = MathF.Min(_from, 0.12f);
            Flames = _build < AllLogs
                ? _from + (low - _from) * Relief.Smooth(0, AllLogs, _build)
                : low + (1 - low) * MathF.Pow(Relief.Smooth(AllLogs, BuildTime, _build), 0.8f);
            Embers += (1 - Embers) * (1 - MathF.Exp(-dt / 12));
            if (_build >= BuildTime)
            {
                _build = -1;
                _burnt = 0;
                Pile = Pile.Full;
            }
            else if (_build >= AllLogs) Pile = Pile.Fresh;
            else if (_build >= FirstLogs && _onEmbers) Pile = Pile.First;
            return;
        }
        if (Minutes <= 0)
        {
            if (_burnt > 0.4f) AddWood();
            else _burnt = 0;
        }
        else _burnt += dt / (Minutes * 60);

        Flames = 1 - 0.8f * Relief.Smooth(0.3f, 0.84f, _burnt) - 0.14f * Relief.Smooth(0.8f, 0.92f, _burnt);
        // Without flames in front of them they seem brighter; in the end ash covers them.
        Embers = 1 + 0.55f * Relief.Smooth(0.55f, 0.84f, _burnt) - 0.45f * Relief.Smooth(0.88f, 1, _burnt);
        Pile = _burnt switch { < 0.42f => Pile.Full, < 0.63f => Pile.Slumped, < 0.81f => Pile.Broken, _ => Pile.Remains };
        if (_burnt >= 1) AddWood();
    }
}
