namespace NJFLab.Simulator;

/// <summary>
/// Liquid fuel that flies through the air. Each bit stands for a lot of drops of the same size, that go the same way.
/// The air slows them down and they push the air along. They turn to vapor as fast as drops do that burn, and that
/// vapor burns in the air when it gets mixed with it. What one loses, the other gets.
/// </summary>
public sealed class FuelBits
{
    const double Density = 800;     // kg/m3
    const double Drag = 0.44;       // of a ball that isn't very slow
    const double Thin = 1.8e-5;     // kg/ms, how thick the air flows
    const double Spread = 5e-5;     // kg/ms, how well vapor and heat spread in hot air
    const double Evaporates = 3e5;  // J/kg
    const double Boils = 480;       // K

    struct Bit
    {
        public Vec3 Place, Speed;
        public double Mass, Size, Drops; // all drops together (kg), how wide one is (m), and how many there are
        public int Cell;
        public Vec3 Push;
        public double Vapor, Work, Fell;
    }

    readonly Air air;
    readonly Bit[] bits;

    /// <summary>In kg.</summary>
    public double Mass { get { Home(); return bits.Sum(b => b.Mass); } }
    /// <summary>What flew out of the scene, in kg.</summary>
    public double Gone { get { Home(); return field; } private set; }
    /// <summary>Energy of their movement, in J, and what flew out of the scene with it.</summary>
    public double Moving { get { Home(); return bits.Sum(b => b.Mass * Vec3.Dot(b.Speed, b.Speed) / 2); } }
    public double MovingGone { get { Home(); return field; } private set; }
    /// <summary>In kg m/s.</summary>
    public Vec3 Push { get { Home(); return bits.Aggregate(default(Vec3), (sum, b) => sum + b.Speed * b.Mass); } }
    /// <summary>Energy in J that they got by falling.</summary>
    public double Fell { get { Home(); return field; } private set; }

    // The same drops on the graphics card, and if they went on there since they were last here
    Air.DropsOnCard? card;
    bool ahead;

    /// <param name="start">Gives the place and the speed of a bit, from three random numbers from 0 to 1.</param>
    /// <param name="size">How wide the drops are, in m. Some are up to twice as small or as large.</param>
    public FuelBits(Air air, int count, double kilos, double size, int seed, Func<double, double, double, (Vec3 Place, Vec3 Speed)> start)
    {
        this.air = air;
        bits = new Bit[count];
        var random = new Random(seed);
        for (int n = 0; n < count; n++)
        {
            var (place, speed) = start(random.NextDouble(), random.NextDouble(), random.NextDouble());
            double wide = size * Math.Pow(2, 2 * random.NextDouble() - 1), mass = kilos / count;
            bits[n] = new() { Place = place, Speed = speed, Mass = mass, Size = wide, Drops = mass / (Density * Math.PI / 6 * wide * wide * wide) };
        }
    }

    void Home()
    {
        if (!ahead) return;
        ahead = false;
        var drops = new Air.Drop[bits.Length];
        card!.Fetch(drops);
        (Gone, MovingGone, Fell) = (0, 0, 0);
        for (int n = 0; n < bits.Length; n++)
        {
            var d = drops[n];
            ref var b = ref bits[n];
            (b.Place, b.Speed, b.Mass, b.Size) = (new(d.X, d.Y, d.Z), new(d.SpeedX, d.SpeedY, d.SpeedZ), d.Gone > 0 ? 0 : d.Mass, d.Size);
            Fell += d.Fell;
            if (d.Gone == 0) continue;
            Gone += d.Mass;
            MovingGone += d.Mass * Vec3.Dot(b.Speed, b.Speed) / 2;
        }
    }

    /// <summary>Goes on by the time that the air just did.</summary>
    public void Advance(double step)
    {
        if (air.OnGraphics)
        {
            card ??= new(air, [.. bits.Select(b => new Air.Drop
            {
                X = (float)b.Place.X, Y = (float)b.Place.Y, Z = (float)b.Place.Z, SpeedX = (float)b.Speed.X, SpeedY = (float)b.Speed.Y, SpeedZ = (float)b.Speed.Z,
                Mass = (float)b.Mass, Size = (float)b.Size, Drops = (float)b.Drops, Cell = -1,
            })]);
            card.Advance(step);
            ahead = true;
            return;
        }
        Parallel.For(0, (bits.Length + 255) / 256, part =>
        {
            for (int n = part * 256; n < Math.Min(bits.Length, (part + 1) * 256); n++) if (bits[n].Mass > 0) Move(ref bits[n], step);
        });
        // One after the other, because a lot of them are in the same cell
        for (int n = 0; n < bits.Length; n++)
        {
            ref var b = ref bits[n];
            if (b.Cell >= 0 && (b.Vapor > 0 || b.Work != 0)) air.Give(b.Cell, b.Vapor, b.Push, b.Work);
            Fell += b.Fell;
            (b.Vapor, b.Push, b.Work, b.Fell) = (0, default, 0, 0);
            if (b.Cell >= 0 || b.Mass == 0) continue;
            Gone += b.Mass;
            MovingGone += b.Mass * Vec3.Dot(b.Speed, b.Speed) / 2;
            b.Mass = 0;
        }
    }

    void Move(ref Bit b, double step)
    {
        if (air.Blocked(b.Place))
        {
            Vec3 had = b.Speed;
            air.Bounce(b.Place, ref b.Place, ref b.Speed); // a wall came over it since the last step
            b.Speed = had;
        }
        b.Cell = air.CellAt(b.Place);
        if (b.Cell < 0 || air.Blocked(b.Place)) return;
        var (density, wind, temperature, oxygen) = air.Around(b.Cell);

        Vec3 against = b.Speed - wind;
        double fast = Math.Sqrt(Vec3.Dot(against, against)), reynolds = density * fast * b.Size / Thin;
        double drag = Drag + 24 / Math.Max(reynolds, 1e-3);
        double slows = 3 * drag * density * fast / (4 * Density * b.Size);
        Vec3 before = b.Speed, speed = wind + against * (1 / (1 + slows * step));

        // A drop that burns has its flame around it. The heat of that, and of the air, turns it to vapor (Spalding)
        double heat = (oxygen * air.Fuel!.Heat / air.Fuel.Oxygen + 1005 * Math.Max(0, temperature - Boils)) / Evaporates;
        double wind2 = 1 + 0.3 * Math.Sqrt(reynolds) * 0.9; // moving air takes it away faster (Ranz and Marshall)
        double vapor = Math.Min(b.Mass, b.Drops * 2 * Math.PI * b.Size * Spread * wind2 * Math.Log(1 + heat) * step);

        // The vapor goes on with the speed of the drop, and the air gets what the rest lost
        double mass = b.Mass - vapor;
        b.Push = before * b.Mass - speed * mass;
        b.Work = (b.Mass * Vec3.Dot(before, before) - mass * Vec3.Dot(speed, speed)) / 2;
        b.Vapor = vapor;
        b.Mass = mass;
        b.Size = Math.Cbrt(mass / (b.Drops * Density * Math.PI / 6));
        double falls = air.Lifts ? 9.81 * step : 0;
        b.Fell = mass * falls * (falls / 2 - speed.Y);
        b.Speed = speed + new Vec3(0, -falls, 0);
        Vec3 was = b.Place;
        b.Place += b.Speed * step;
        double moving = Vec3.Dot(b.Speed, b.Speed);
        air.Bounce(was, ref b.Place, ref b.Speed);
        b.Work += mass * (moving - Vec3.Dot(b.Speed, b.Speed)) / 2; // what hits the ground or a wall turns to heat
    }
}
