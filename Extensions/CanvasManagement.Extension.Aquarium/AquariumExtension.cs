using CanvasManagement.Interfaces;
using SkiaSharp;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>The light over the reef.</summary>
public enum ReefLight
{
    Day,
    Evening,
    Night,

    /// <summary>Follows the time of day.</summary>
    Clock
}

/// <summary>
///     A coral reef. Every animal and coral is modelled once as a lit relief (<see cref="Relief"/>, <see cref="Skins"/>)
///     and then only bent: fish swim by bending their spine in depth and turn round like real ones. The still parts
///     (<see cref="Reef"/>) are one picture; light, plants and animals move over it.
/// </summary>
[ExtensionInfo("Aquarium",
    "A living coral reef: tropical fish, a school, shark, turtle, manta and jellyfish, crabs on the sand - with quiet music if you like",
    "Nature",
    IconResourceName = "aquarium.svg")]
public sealed partial class AquariumExtension : FrameExtension, ICanvasAudioSource
{
    private static readonly SKColor DefaultWater = new(0, 26, 51);

    private readonly Random _random = new();
    private readonly AquariumSound _sound = new();
    private readonly Painter _painter = new();
    private readonly List<Fish> _fish = new();
    private readonly List<School> _schools = new();
    private readonly List<Traveller> _big = new();
    private readonly List<Jelly> _jellies = new();
    private readonly List<Crab> _crabs = new();
    private readonly List<Settler> _horses = new(), _snails = new(), _stars = new(), _shells = new();
    private readonly List<Plant> _plants = new();
    private readonly List<(float Depth, int Kind, int Index)> _order = new();
    private readonly Dictionary<Species, Skin> _skins = new();
    private readonly List<Skin> _otherSkins = new();
    private Bubble[] _bubbles = Array.Empty<Bubble>();
    private Skin _shark = null!, _turtle = null!, _flipper = null!, _manta = null!, _snail = null!, _crab = null!, _claw = null!, _finger = null!;
    private Skin[] _horse = null!, _star = null!, _shell = null!;
    private Reef? _reef;
    private object? _reefFor, _animalsFor;
    private Pool _pool;
    private float _s, _t;

    internal AquariumExtension(ICanvas canvas) : base(canvas)
    {
    }

    /// <summary>The time for <see cref="ReefLight.Clock"/>; tests set it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    public override string Name => "Aquarium";

    protected override double FrameIntervalMs => 33;

    /// <summary>Music and water go on without the picture.</summary>
    protected override bool RestsUnseen => true;

    #region Parameters

    [ExtensionParameter("Fish Count", "Number of reef fish", DefaultValue = 8, MinValue = 0, MaxValue = 30)]
    public int FishCount { get; set; } = 8;

    [ExtensionParameter("School Size", "Small fish swimming together", DefaultValue = 18, MinValue = 0, MaxValue = 60)]
    public int SchoolSize { get; set; } = 18;

    [ExtensionParameter("Shark Count", "Reef sharks passing by", DefaultValue = 1, MinValue = 0, MaxValue = 5)]
    public int SharkCount { get; set; } = 1;

    [ExtensionParameter("Turtle Count", "Sea turtles passing by", DefaultValue = 1, MinValue = 0, MaxValue = 3)]
    public int TurtleCount { get; set; } = 1;

    [ExtensionParameter("Manta Count", "Manta rays passing by", DefaultValue = 1, MinValue = 0, MaxValue = 3)]
    public int MantaCount { get; set; } = 1;

    [ExtensionParameter("Jellyfish Count", "Jellyfish; they glow at night", DefaultValue = 2, MinValue = 0, MaxValue = 10)]
    public int JellyfishCount { get; set; } = 2;

    [ExtensionParameter("Crab Count", "Crabs on the sand", DefaultValue = 3, MinValue = 0, MaxValue = 10)]
    public int CrabCount { get; set; } = 3;

    [ExtensionParameter("Seahorse Count", "Seahorses between the plants", DefaultValue = 1, MinValue = 0, MaxValue = 5)]
    public int SeahorseCount { get; set; } = 1;

    [ExtensionParameter("Starfish Count", "Starfish on the sand", DefaultValue = 2, MinValue = 0, MaxValue = 8)]
    public int StarfishCount { get; set; } = 2;

    [ExtensionParameter("Snail Count", "Sea snails on the sand", DefaultValue = 2, MinValue = 0, MaxValue = 8)]
    public int SnailCount { get; set; } = 2;

    [ExtensionParameter("Shell Count", "Shells on the sand", DefaultValue = 5, MinValue = 0, MaxValue = 20)]
    public int ShellCount { get; set; } = 5;

    [ExtensionParameter("Plant Count", "Kelp and sea grass", DefaultValue = 5, MinValue = 0, MaxValue = 15)]
    public int PlantCount { get; set; } = 5;

    [ExtensionParameter("Bubble Count", "Rising bubbles", DefaultValue = 15, MinValue = 0, MaxValue = 50)]
    public int BubbleCount { get; set; } = 15;

    [ExtensionParameter("Light", "Follows the clock - bright by day, golden in the evening, glowing jellyfish at night - or always the same", DefaultValue = ReefLight.Clock)]
    public ReefLight Light { get; set; } = ReefLight.Clock;

    [ExtensionParameter("Water Color", "Colour of the water (#001a33: the reef's own blue)", DefaultValue = "#001a33")]
    public SKColor WaterColor { get; set; } = DefaultWater;

    [ExtensionParameter("Show Light Rays", "Sun rays through the water and their play on the sand", DefaultValue = true)]
    public bool ShowLightRays { get; set; } = true;

    [ExtensionParameter("Animation Speed", "How fast everything moves", DefaultValue = 0.7, MinValue = 0.1, MaxValue = 3.0)]
    public double AnimationSpeed { get; set; } = 0.7;

    [ExtensionParameter("Music", "Calm music on the wall's audio panel, made as it plays", DefaultValue = false)]
    public bool Music { get; set { field = value; _sound.Music = value; } }

    [ExtensionParameter("Water Sounds", "Bubbles and the murmur of the sea on the wall's audio panel", DefaultValue = false)]
    public bool WaterSounds { get; set { field = value; _sound.Water = value; } }

    [ExtensionParameter("Volume", "Loudness of music and water sounds (%)", DefaultValue = 60, MinValue = 0, MaxValue = 100)]
    public int Volume { get; set { field = Math.Clamp(value, 0, 100); _sound.Volume = field / 100f; } } = 60;

    #endregion

    bool ICanvasAudioSource.IsAudible => IsRunning && Volume > 0 && (Music || WaterSounds);

    void ICanvasAudioSource.Mix(Span<float> stereo, int sampleRate) => _sound.Mix(stereo, sampleRate);

    protected override void OnStart()
    {
        _t = 0;
        _reefFor = _animalsFor = null;
    }

    protected override void OnStop()
    {
        _reef?.Dispose();
        _reef = null;
        foreach (var s in _skins.Values) s.Dispose();
        foreach (var s in _otherSkins) s.Dispose();
        _skins.Clear();
        _otherSkins.Clear();
        FreePictures();
    }

    private void ModelAnimals()
    {
        if (_otherSkins.Count > 0) return;
        var made = new Skin[10];
        Parallel.For(0, made.Length, i => made[i] = Skins.Fish((Species)i));
        for (var i = 0; i < made.Length; i++) _skins[(Species)i] = made[i];

        Skin Keep(Skin s) { _otherSkins.Add(s); return s; }
        _shark = Keep(Skins.Shark());
        (_turtle, _flipper) = Skins.Turtle();
        (_crab, _claw, _finger) = Skins.Crab();
        _otherSkins.AddRange(new[] { _turtle, _flipper, _crab, _claw, _finger });
        _manta = Keep(Skins.Manta());
        _snail = Keep(Skins.Snail());
        _horse = new[] { Keep(Skins.Seahorse(0)), Keep(Skins.Seahorse(1)) };
        _star = new[] { Keep(Skins.Starfish(0)), Keep(Skins.Starfish(1)), Keep(Skins.Starfish(2)) };
        _shell = new[] { Keep(Skins.Shell(0)), Keep(Skins.Shell(1)), Keep(Skins.Shell(2)) };
    }

    private void Settle(int w, int h)
    {
        ModelAnimals();
        var reefFor = (w, h, WaterColor);
        var moved = !reefFor.Equals(_reefFor);
        if (moved)
        {
            _reefFor = reefFor;
            _s = Math.Max(0.15f, Math.Min(w / 384f, h / 192f));
            _reef?.Dispose();
            _reef = new Reef(w, h, _s, WaterColor, WaterColor != DefaultWater, _random);
            _pool = new Pool(w, h, _s, _reef.Horizon, _random);
        }
        var animalsFor = (FishCount, SchoolSize, SharkCount, TurtleCount, MantaCount, JellyfishCount, CrabCount,
            (SeahorseCount, StarfishCount, SnailCount, ShellCount, PlantCount, BubbleCount));
        if (!moved && animalsFor.Equals(_animalsFor)) return;
        _animalsFor = animalsFor;
        Populate();
    }

    private void Populate()
    {
        var pool = _pool;
        _fish.Clear();
        _schools.Clear();
        _big.Clear();
        _jellies.Clear();
        _crabs.Clear();
        foreach (var l in new[] { _horses, _snails, _stars, _shells }) l.Clear();
        _plants.Clear();

        // Two clownfish live in the anemone; the others take turns through the species, so the reef is never
        // full of one kind.
        var kinds = new[] { Species.BlueTang, Species.YellowTang, Species.MoorishIdol, Species.EmperorAngelfish, Species.Butterflyfish, Species.RoyalGramma, Species.Pufferfish };
        _random.Shuffle(kinds);
        for (int i = 0, other = 0; i < FishCount; i++)
        {
            var home = i % 8 is 0 or 1 && i / 8 < _reef!.Anemones.Count;
            var kind = home ? Species.Clownfish : kinds[other++ % kinds.Length];
            var size = kind switch
            {
                Species.Clownfish => 19f, Species.BlueTang => 34, Species.YellowTang => 29, Species.MoorishIdol => 33,
                Species.EmperorAngelfish => 39, Species.Butterflyfish => 29, Species.RoyalGramma => 23, _ => 32
            };
            var f = new Fish
            {
                Species = kind,
                Length = Math.Max(8, size * _s * pool.Next(0.88f, 1.15f)),
                Cruise = (kind == Species.Pufferfish ? 11 : pool.Next(14, 26)) * _s,
                Home = home ? _reef!.Anemones[i / 8] : null
            };
            f.Place(pool);
            _fish.Add(f);
        }

        if (SchoolSize > 0)
        {
            var first = SchoolSize > 24 ? SchoolSize * 3 / 5 : SchoolSize;
            foreach (var (n, kind) in new[] { (first, Species.Chromis), (SchoolSize - first, Species.Anthias) })
            {
                if (n <= 0) continue;
                var school = new School { Species = kind, Length = Math.Max(5, 11.5f * _s), Mates = new School.Mate[n], Depth = kind == Species.Chromis ? 0.45f : 0.7f };
                school.Place(pool);
                _schools.Add(school);
            }
        }

        void Travel(Big kind, int count, float length, float cruise)
        {
            for (var i = 0; i < count; i++)
            {
                var b = new Traveller { Kind = kind, Length = length * _s * pool.Next(0.9f, 1.1f), Cruise = cruise * _s * pool.Next(0.85f, 1.15f) };
                b.Place(pool, i == 0 && kind == Big.Shark);
                _big.Add(b);
            }
        }
        Travel(Big.Shark, SharkCount, 106, 24);
        Travel(Big.Turtle, TurtleCount, 56, 13);
        Travel(Big.Manta, MantaCount, 64, 17);

        var glow = new SKColor[] { new(0xFF, 0xA0, 0xE0), new(0xA8, 0xB8, 0xFF), new(0xFF, 0xC8, 0xA0), new(0x9C, 0xF0, 0xF0) };
        for (var i = 0; i < JellyfishCount; i++)
        {
            var j = new Jelly { Size = Math.Max(4, pool.Next(9, 15) * _s), Color = glow[_random.Next(glow.Length)] };
            j.Place(pool);
            _jellies.Add(j);
        }
        for (var i = 0; i < CrabCount; i++)
        {
            var c = new Crab { Size = Math.Max(8, pool.Next(19, 25) * _s) };
            c.Place(pool);
            _crabs.Add(c);
        }

        float Sand(float depth) => _reef!.Horizon + (pool.Height - _reef.Horizon) * (0.12f + 0.8f * depth);
        for (var i = 0; i < SeahorseCount; i++)
            _horses.Add(new Settler { X = pool.Next(0.2f, 0.8f) * pool.Width, Y = pool.Next(0.5f, 0.7f) * pool.Height, Size = Math.Max(12, pool.Next(32, 40) * _s), Phase = pool.Next(0, 6), Variant = i, To = _random.Next(2) * 2 - 1 });
        for (var i = 0; i < SnailCount; i++)
            _snails.Add(new Settler { X = pool.Next(0.15f, 0.85f) * pool.Width, Y = Sand(pool.Next(0.15f, 0.9f)), Size = Math.Max(5, pool.Next(13, 17) * _s), To = _random.Next(2) * 2 - 1 });
        for (var i = 0; i < StarfishCount; i++)
            _stars.Add(new Settler { X = pool.Next(0.12f, 0.88f) * pool.Width, Y = Sand(pool.Next(0.2f, 0.9f)), Size = Math.Max(3, pool.Next(7, 9.5f) * _s), Angle = pool.Next(0, 6), Variant = i });
        for (var i = 0; i < ShellCount; i++)
            _shells.Add(new Settler { X = pool.Next(0.1f, 0.9f) * pool.Width, Y = Sand(pool.Next(0.15f, 0.95f)), Size = Math.Max(3, pool.Next(8, 13) * _s), Angle = pool.Next(-0.7f, 0.7f), Variant = i });
        for (var i = 0; i < PlantCount; i++)
        {
            // Beside the open middle, where they do not hide everything.
            var x = i % 2 == 0 ? pool.Next(0.05f, 0.4f) : pool.Next(0.6f, 0.96f);
            _plants.Add(new Plant(x * pool.Width, Sand(pool.Next(0, 0.25f)), pool.Next(62, 118) * _s, pool.Next(0, 6), i % 3 != 2, _random.Next(1000)));
        }
        _plants.Sort((a, b) => a.Y.CompareTo(b.Y));
        _bubbles = new Bubble[BubbleCount];
        for (var i = 0; i < _bubbles.Length; i++) Rise(ref _bubbles[i], i, true);
    }

    private void Rise(ref Bubble b, int i, bool anywhere)
    {
        var vent = _reef!.Vents[i % _reef.Vents.Count];
        b.Size = Math.Max(0.8f, _pool.Next(1.1f, 3.4f) * _s);
        b.X = vent.X + _pool.Next(-2, 2) * _s;
        b.Y = anywhere ? _pool.Next(0, vent.Y) : vent.Y + _pool.Next(0, 60 * _s);
        b.Phase = _pool.Next(0, 6);
        b.Speed = (13 + 5 * b.Size / _s) * _s;
    }

    private void Move(float dt)
    {
        var pool = _pool;
        _t += dt;
        foreach (var b in _big) b.Update(pool, dt);
        foreach (var f in _fish) f.Update(pool, dt, _big);
        foreach (var s in _schools) s.Update(pool, dt, _big);
        foreach (var j in _jellies) j.Update(pool, dt);
        foreach (var c in _crabs) c.Update(pool, dt);
        foreach (var s in _snails)
        {
            s.Phase += dt;
            s.X += s.To * 1.1f * _s * dt * (0.6f + 0.4f * MathF.Sin(s.Phase * 2));
            if (s.X < pool.Width * 0.08f) s.To = 1;
            if (s.X > pool.Width * 0.92f) s.To = -1;
        }
        for (var i = 0; i < _bubbles.Length; i++)
        {
            ref var b = ref _bubbles[i];
            b.Phase += dt * 4;
            b.Y -= b.Speed * dt;
            b.X += MathF.Sin(b.Phase) * 5 * _s * dt;
            if (b.Y < 2) Rise(ref b, i, false);
        }
    }

    protected override void Render(SKCanvas canvas, int width, int height, float dt)
    {
        Settle(width, height);
        Move(Math.Min(dt, 0.1f) * (float)Math.Clamp(AnimationSpeed, 0.1, 3) / 0.7f);
        Paint(canvas, width, height);
    }
}
