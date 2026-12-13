using SkiaSharp;

namespace CanvasManagement.Extension.Aquarium;

/// <summary>The pool as the animals see it.</summary>
internal readonly record struct Pool(float Width, float Height, float Scale, float Floor, Random Random)
{
    public float Next() => (float)Random.NextDouble();
    public float Next(float a, float b) => a + (b - a) * (float)Random.NextDouble();
}

/// <summary>A reef fish: it wanders, turns round, sinks and climbs, and gets out of a shark's way.</summary>
internal sealed class Fish
{
    public required Species Species;
    public required float Length, Cruise;
    public float X, Y, Depth, Yaw, Pitch, Phase;

    /// <summary>The anemone of a clownfish.</summary>
    public (float X, float Y, float Size)? Home;

    private int _to = 1;
    private float _speed, _vy, _aimY, _untilAim, _untilTurn, _fear;

    public void Place(in Pool pool)
    {
        X = pool.Next(0, pool.Width);
        Depth = pool.Next(0, 0.8f);
        _to = pool.Random.Next(2) * 2 - 1;
        Yaw = _to > 0 ? 0 : MathF.PI;
        Phase = pool.Next(0, 6);
        _speed = Cruise;
        Aim(pool);
        Y = _aimY;
        if (Home is { } h) { X = h.X; Y = h.Y - h.Size; Depth = 0.1f; }
    }

    private void Aim(in Pool pool)
    {
        _untilAim = pool.Next(3, 9);
        _untilTurn = MathF.Max(_untilTurn, pool.Next(0, 4));
        _aimY = Home is { } h
            ? h.Y - h.Size * pool.Next(0.55f, 1.5f)
            : pool.Height * pool.Next(0.12f, 0.74f);
    }

    public void Update(in Pool pool, float dt, List<Traveller> big)
    {
        _untilAim -= dt;
        _untilTurn -= dt;
        _fear = MathF.Max(0, _fear - dt * 0.7f);
        if (_untilAim <= 0) Aim(pool);

        float left = Length * 0.4f, right = pool.Width - Length * 0.4f;
        if (Home is { } h) { left = h.X - h.Size * 1.5f; right = h.X + h.Size * 1.5f; }
        else if (_untilTurn <= 0)
        {
            _untilTurn = pool.Next(6, 20);
            if (pool.Next() < 0.45f) _to = -_to;
        }
        // A fish may look out of the picture for a moment before it comes back.
        if (X < left && _to < 0 || X > right && _to > 0) { _to = -_to; _untilTurn = pool.Next(5, 14); }

        foreach (var b in big)
        {
            if (!b.Scary || b.Away) continue;
            var dx = X - b.X;
            var dy = Y - b.Y;
            if (dx * dx / 2.6f + dy * dy > 45 * 45 * pool.Scale * pool.Scale || Home != null) continue;
            _fear = 1;
            _to = dx > 0 ? 1 : -1;
            _aimY = Math.Clamp(Y + MathF.Sign(dy + 0.01f) * 30 * pool.Scale, pool.Height * 0.1f, pool.Height * 0.76f);
        }

        var aimYaw = _to > 0 ? 0 : MathF.PI;
        var turn = aimYaw - Yaw;
        Yaw += Math.Clamp(turn, -dt * (3.2f + _fear * 5), dt * (3.2f + _fear * 5));
        var wish = Cruise * (0.75f + 0.45f * MathF.Sin(Phase * 0.07f + Length)) * (1 + _fear * 2.2f) * (Home != null ? 0.6f : 1);
        if (MathF.Abs(turn) > 0.3f) wish *= 0.45f;
        _speed += (wish - _speed) * MathF.Min(1, dt * 1.6f);
        _vy += (Math.Clamp((_aimY - Y) * 0.6f, -_speed * 0.5f, _speed * 0.5f) - _vy) * MathF.Min(1, dt * 1.4f);
        X += MathF.Cos(Yaw) * _speed * dt;
        Y += _vy * dt;
        Pitch += (Math.Clamp(_vy / MathF.Max(4 * pool.Scale, _speed), -0.5f, 0.5f) * 0.7f - Pitch) * MathF.Min(1, dt * 3);
        Phase += dt * (3.2f + _speed / Length * 9 + MathF.Min(3, MathF.Abs(turn)) * 2);
    }

    public float Beat => 0.16f + 0.1f * _fear;
}

/// <summary>A school of small fish: each keeps its own loose place around the one in front.</summary>
internal sealed class School
{
    public required Species Species;
    public required float Length;
    public required Mate[] Mates;
    public float Depth;
    private float _x, _y, _time, _lead = 1, _until;

    public struct Mate
    {
        public float X, Y, Vx, Vy, Yaw, Phase, OffX, OffY, Wait, Size;
    }

    public void Place(in Pool pool)
    {
        _x = pool.Next(0.2f, 0.8f) * pool.Width;
        _y = pool.Next(0.2f, 0.5f) * pool.Height;
        _time = pool.Next(0, 100);
        _lead = pool.Random.Next(2) * 2 - 1;
        _until = pool.Next(5, 12);
        for (var i = 0; i < Mates.Length; i++)
        {
            ref var m = ref Mates[i];
            // a lens: wide and flat, denser in the middle
            var a = pool.Next(0, MathF.Tau);
            var r = MathF.Sqrt(pool.Next()) * MathF.Sqrt(Mates.Length) * Length * 0.62f;
            m.OffX = MathF.Cos(a) * r * 1.3f;
            m.OffY = MathF.Sin(a) * r * 0.62f;
            m.X = _x + m.OffX;
            m.Y = _y + m.OffY;
            m.Yaw = _lead > 0 ? 0 : MathF.PI;
            m.Phase = pool.Next(0, 6);
            m.Wait = pool.Next(0.6f, 1.5f);
            m.Size = pool.Next(0.82f, 1.15f);
        }
    }

    public void Update(in Pool pool, float dt, List<Traveller> big)
    {
        _time += dt;
        _until -= dt;
        var speed = Length * 1.5f;
        if (_x < pool.Width * 0.1f && _lead < 0 || _x > pool.Width * 0.9f && _lead > 0 || _until <= 0)
        {
            if (_until > 0 || pool.Next() < 0.5f) _lead = -_lead;
            _until = pool.Next(8, 20);
        }
        _x += _lead * speed * dt;
        var aimY = pool.Height * (0.36f + 0.2f * MathF.Sin(_time * 0.11f) + 0.08f * MathF.Sin(_time * 0.29f + 1));
        _y += (aimY - _y) * dt * 0.5f;
        for (var i = 0; i < Mates.Length; i++)
        {
            ref var m = ref Mates[i];
            var jx = MathF.Sin(_time * 0.7f * m.Wait + i) * Length * 0.5f;
            var jy = MathF.Cos(_time * 0.9f * m.Wait + i * 1.7f) * Length * 0.4f;
            var ax = (_x + m.OffX + jx - m.X) * 1.1f * m.Wait;
            var ay = (_y + m.OffY + jy - m.Y) * 1.4f * m.Wait;
            foreach (var b in big)
            {
                if (!b.Scary || b.Away) continue;
                var dx = m.X - b.X;
                var dy = m.Y - b.Y;
                var d2 = dx * dx / 2.6f + dy * dy;
                var r = 42 * pool.Scale;
                if (d2 > r * r) continue;
                var f = (1 - MathF.Sqrt(d2) / r) * 260 * pool.Scale;
                ax += MathF.Sign(dx + 0.01f) * f * 0.5f;
                ay += MathF.Sign(dy + 0.01f) * f;
            }
            m.Vx += (ax - m.Vx) * MathF.Min(1, dt * 2.2f);
            m.Vy += (ay - m.Vy) * MathF.Min(1, dt * 2.2f);
            m.X += m.Vx * dt;
            m.Y = Math.Clamp(m.Y + m.Vy * dt, Length * 0.4f, pool.Height * 0.8f);
            var aim = m.Vx > speed * 0.15f ? 0 : m.Vx < -speed * 0.15f ? MathF.PI : m.Yaw > MathF.PI / 2 ? MathF.PI : 0;
            m.Yaw += Math.Clamp(aim - m.Yaw, -dt * 6 * m.Wait, dt * 6 * m.Wait);
            m.Phase += dt * (8 + MathF.Abs(m.Vx) / Length * 6);
        }
    }
}

internal enum Big { Shark, Turtle, Manta }

/// <summary>A big animal: it crosses the picture, stays away for a while and comes back somewhere else.</summary>
internal sealed class Traveller
{
    public required Big Kind;
    public required float Length, Cruise;
    public float X, Y, Phase, Pitch, Depth, Power;
    public int To = 1;
    private float _away, _time, _base, _swing;

    public bool Scary => Kind == Big.Shark;
    public bool Away => _away > 0;

    public void Place(in Pool pool, bool atOnce)
    {
        To = pool.Random.Next(2) * 2 - 1;
        Enter(pool);
        if (atOnce) X = pool.Next(0.15f, 0.85f) * pool.Width;
        else _away = pool.Next(4, 22);
    }

    private void Enter(in Pool pool)
    {
        X = To > 0 ? -Length * 0.95f : pool.Width + Length * 0.95f;
        _base = pool.Height * Kind switch
        {
            Big.Shark => pool.Next(0.2f, 0.52f),
            Big.Turtle => pool.Next(0.22f, 0.5f),
            _ => pool.Next(0.2f, 0.4f)
        };
        _swing = pool.Next(0.03f, 0.08f) * pool.Height;
        _time = pool.Next(0, 10);
        Depth = pool.Next(0.05f, 0.55f);
        Phase = pool.Next(0, 6);
    }

    public void Update(in Pool pool, float dt)
    {
        if (_away > 0) { _away -= dt; return; }
        _time += dt;
        var last = Y;
        Y = _base + _swing * MathF.Sin(_time * 0.32f);
        // Turtles and mantas push and glide.
        Power = Kind == Big.Shark ? 1 : 0.75f + 0.45f * MathF.Max(0, MathF.Cos(Phase));
        var speed = Cruise * Power;
        X += To * speed * dt;
        var slope = last == 0 ? 0 : (Y - last) / MathF.Max(0.01f, speed * dt);
        Pitch += (Math.Clamp(slope, -0.4f, 0.4f) * 0.8f - Pitch) * MathF.Min(1, dt * 2);
        Phase += dt * Kind switch { Big.Shark => 2.6f, Big.Turtle => 1.9f, _ => 1.5f };
        if (To > 0 && X > pool.Width + Length || To < 0 && X < -Length)
        {
            To = pool.Next() < 0.65f ? -To : To;
            Enter(pool);
            _away = Kind == Big.Shark ? pool.Next(2, 9) : pool.Next(8, 30);
        }
    }
}

/// <summary>A jellyfish: it pushes itself up in beats and sinks in between.</summary>
internal sealed class Jelly
{
    public required float Size;
    public required SKColor Color;
    public float X, Y, Phase, Tilt, Drift;

    public void Place(in Pool pool)
    {
        X = pool.Next(0.06f, 0.94f) * pool.Width;
        Y = pool.Next(0.15f, 0.6f) * pool.Height;
        Phase = pool.Next(0, 6);
        Drift = pool.Next(-1, 1);
    }

    /// <summary>1 = bell closed, 0 = wide open.</summary>
    public float Squeeze => MathF.Pow(0.5f + 0.5f * MathF.Sin(Phase), 2);

    public void Update(in Pool pool, float dt)
    {
        Phase += dt * 2.1f;
        var push = MathF.Max(0, MathF.Cos(Phase));
        Y += (4.2f - 12.5f * push) * pool.Scale * dt;
        X += (Drift * 2.2f + MathF.Sin(Phase * 0.17f) * 2) * pool.Scale * dt;
        Tilt = MathF.Sin(Phase * 0.17f + 1) * 0.22f;
        if (Y < -Size * 3) { Y = pool.Height * 0.8f; X = pool.Next(0.06f, 0.94f) * pool.Width; }
        if (Y > pool.Height * 0.7f) Y -= 9 * pool.Scale * dt;
        if (X < -Size) X = pool.Width + Size;
        if (X > pool.Width + Size) X = -Size;
    }
}

/// <summary>A crab: walks sideways in spurts, stops, waves a claw.</summary>
internal sealed class Crab
{
    public required float Size;
    public float X, Depth, Walk, Wave, Open, Bob;
    public bool LeftClaw;
    private float _until, _speed, _wish;

    public void Place(in Pool pool)
    {
        X = pool.Next(0.15f, 0.85f) * pool.Width;
        Depth = pool.Next(0.2f, 0.95f);
        _until = pool.Next(0, 2);
    }

    public void Update(in Pool pool, float dt)
    {
        _until -= dt;
        if (_until <= 0)
        {
            var what = pool.Next();
            _wish = what < 0.55f ? (pool.Random.Next(2) * 2 - 1) * Size * pool.Next(0.5f, 1.5f) : 0;
            Wave = what > 0.8f ? 1 : 0;
            LeftClaw = pool.Random.Next(2) == 0;
            _until = _wish != 0 ? pool.Next(1, 4) : pool.Next(1.5f, 5);
            if (X < pool.Width * 0.06f) _wish = MathF.Abs(_wish);
            if (X > pool.Width * 0.94f) _wish = -MathF.Abs(_wish);
        }
        _speed += (_wish - _speed) * MathF.Min(1, dt * 6);
        X += _speed * dt;
        Walk += _speed / Size * dt * 9;
        Bob += dt * 2;
        // The claws nip now and then, faster when it waves.
        Open = MathF.Pow(MathF.Max(0, MathF.Sin(Bob * (Wave > 0 ? 3.4f : 0.9f) + Size)), 3);
    }
}

/// <summary>Seahorse, snail, starfish, shell: they stay (almost) where they are.</summary>
internal sealed class Settler
{
    public float X, Y, Size, Angle, Phase;
    public int Variant, To = 1;
}

internal struct Bubble
{
    public float X, Y, Size, Phase, Speed;
}
