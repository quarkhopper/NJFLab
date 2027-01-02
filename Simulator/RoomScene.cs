namespace NJFLab.Simulator;

/// <summary>
/// A fire inside a closed building with windows, that can't break. To see how it fills a room and comes out. The
/// building is always 16 x 12 x 8 m on the inside. The air in there is enough to burn about 130 kg.
/// </summary>
public sealed class RoomScene : IScene
{
    const double Drop = 0.001; // m

    public string Name => "room";
    public string What => "Jet fuel goes off inside a closed building with ten windows and walls that can't break. It's 16 x 12 x 8 m inside";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "sizes", "fuel", "fuelBits", "fingers", "soot", "sootBurns", "backscatter", "humidity", "dust", "slowSound", "calm", "graphics", "stepSafety", "duration", "framesPerSecond", "space", "seed" };
    public Dials Standard { get; } = new(("airCell", 0.8), ("fuel", 30), ("fuelBits", 1e6), ("fingers", 0.12), ("slowSound", 0.3), ("graphics", 1), ("stepSafety", 0.8), ("duration", 3), ("framesPerSecond", 30));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        double kilos = dials.Kilos, cell = dials.AirCell, large = cell * dials.Coarser, radius = 0.3 * Math.Cbrt(kilos / 10), charge = kilos / 100, burst = charge * Bomb.EnergyPerKilo / 2;
        int Cells(double meters) => Math.Max(1, (int)Math.Round(meters / cell));
        // Everything starts and ends at the side of a cell, or a wall would have holes
        int wall = Cells(0.4), wide = 2 * Cells(8), high = Cells(8), deep = 2 * Cells(6), around = Cells(dials.Space * Math.Max(20, 4 * Math.Cbrt(kilos))), left = around + wall, front = around + wall;
        int tall = high + wall + Cells(dials.Space * Math.Max(24, 4 * Math.Cbrt(kilos)));
        var air = new Air((wide + 2 * left) / dials.Coarser, tall / dials.Coarser, (deep + 2 * front) / dials.Coarser, large, [Edge.Still, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene with { SootAfter = dials.Soot })
            { SlowSound = dials.SlowSound, Coarser = dials.Coarser, SootBurns = dials.SootBurns, Backscatter = dials.Backscatter, Humidity = dials.Humidity, FogTimes = dials.FogTimes, Ground = dials.Dust > 0 ? Ground.Soil : null, DustTimes = dials.Dust, Seed = dials.Seed, Calm = dials.Calm, OnGraphics = dials.OnGraphics };
        int low = Cells(2.4), top = Cells(4.8);
        air.Block(at =>
        {
            int x = (int)(at.X / cell) - left, y = (int)(at.Y / cell), z = (int)(at.Z / cell) - front;
            if (x < -wall || x >= wide + wall || z < -wall || z >= deep + wall || y >= high + wall) return false;
            bool sideX = x < 0 || x >= wide, sideZ = z < 0 || z >= deep;
            if (!sideX && !sideZ && y < high) return false;
            return y < low || y >= top || sideX && sideZ || !(sideZ ? Window(x, wide, 3) : Window(z, deep, 2));
        });
        bool Window(int at, int length, int count) => Enumerable.Range(0, count).Any(n =>
        {
            double middle = length * (n + 0.5) / count, half = 1.2 / cell;
            return at >= Math.Round(middle - half) && at < Math.Round(middle + half);
        });
        var (points, tets) = air.Blocks(new((left + wide / 2.0) * cell, 0, (front + deep / 2.0) * cell));
        Vec3 zero = new((left + wide / 2.0) * cell, 0, (front + deep / 2.0) * cell), bomb = zero + new Vec3(0, 3.5, 0);
        bool Inside(Vec3 at) => Math.Abs(at.X - zero.X) < wide * cell / 2 && Math.Abs(at.Z - zero.Z) < deep * cell / 2 && at.Y < high * cell;
        // Large cells that are all in the room, right under the ceiling
        int under = high / dials.Coarser - 1, cornerX = (left + dials.Coarser - 1) / dials.Coarser, cornerZ = (front + dials.Coarser - 1) / dials.Coarser;

        var (moving0, heat0) = air.Energy();
        air.AddBall(bomb, radius, charge, burst);
        var rough = new WeakSpots(dials.Seed, 0.9, dials.Fingers);
        double fastest = Math.Sqrt(burst / (0.3 * kilos));
        var bits = new FuelBits(air, dials.FuelBits, kilos, Drop, dials.Seed, (a, b, c) =>
        {
            double up = 2 * a - 1, flat = Math.Sqrt(1 - up * up), angle = 2 * Math.PI * b, far = radius * Math.Cbrt(c);
            Vec3 from = new Vec3(flat * Math.Cos(angle), up, flat * Math.Sin(angle)) * far;
            return (bomb + from, from * (fastest / radius * rough.Strength(from + new Vec3(10, 10, 10))));
        });
        double thrown = bits.Moving + burst;

        Vec3[] ceiling = [air.Middle(air.Wide / 2, under, air.Deep / 2)];
        double hardest = 0, fastestWind = 0, outside = 0, most = 0, furthest = 0, cells = 0;
        var pressure = new List<(double Time, double Value)>();
        var pictures = new List<Picture>();
        double[] moments = [0.03, 0.1, 0.3, 1];
        var frames = new FrameClock(dials, save);
        const int Looks = 200;
        for (int n = 1; n <= Looks; n++)
        {
            double until = dials.Duration * n / Looks;
            while (air.Time < until)
            {
                frames.Tick(air.Time, () => new(air.Time, points, tets, air.Picture(zero)));
                double before = air.Time;
                air.Advance(dials.StepSafety, until);
                hardest = Math.Max(hardest, air.PressuresAt(ceiling)[0] - Gas.Still.Pressure);
                bits.Advance(air.Time - before);
            }
            pressure.Add((air.Time, air[cornerX, under, cornerZ].Pressure - Gas.Still.Pressure));
            cells += air.CellsNow / (double)Looks;
            double all = 0, gone = 0;
            air.EachBurning((at, here, hot, gas) =>
            {
                all += here;
                Vec3 far = at - zero;
                if (Inside(at)) return;
                gone += here;
                if (hot > 1000) fastestWind = Math.Max(fastestWind, Math.Sqrt(Vec3.Dot(gas.Speed, gas.Speed)));
                if (hot < 1000) return;
                furthest = Math.Max(furthest, Math.Max(Math.Abs(far.X) - (wide / 2 + wall) * cell, Math.Abs(far.Z) - (deep / 2 + wall) * cell));
            });
            outside = all > 0 ? gone / all : 0;
            most = Math.Max(most, outside);
            if (pictures.Count < moments.Length && n >= moments[pictures.Count] * Looks) pictures.Add(Look());
        }
        frames.Tick(air.Time, () => new(air.Time, points, tets, air.Picture(zero)));

        var (moving, heat) = air.Energy();
        double highest = Math.Max(1, pressure.Max(p => Math.Abs(p.Value)));
        return new(
            [
                new("Highest pressure on the ceiling", "kPa", hardest / 1000, Enough: 0.1),
                new("Fastest wind in what comes out", "m/s", fastestWind, Enough: 0.15),
                new("How far flames come out of the windows", "m", furthest, Enough: 0.15),
                new("Part of what was burning that's outside at the end", "%", 100 * outside, Enough: 0.1),
                new("Burned", "%", 100 * air.Burned / kilos, Enough: 0.05),
                new("Part of the heat that's light and rays", "%", 100 * air.Glowed / air.BurnedHeat, Enough: 0.1),
                new("Still drops", "%", 100 * bits.Mass / kilos, Settles: false),
                new("Fuel that got lost", "%", 100 * (1 - (air.FuelLeft() + air.Burned + bits.Mass + bits.Gone) / kilos), Settles: false),
                new("Cells", "", Math.Round(cells), Settles: false),
                new("Steps", "", air.Steps, Settles: false),
            ],
            thrown + air.BurnedHeat + air.Lifted + bits.Fell,
            [("Movement", moving - moving0), ("Movement of the drops", bits.Moving + bits.MovingGone), ("Heat", heat - heat0), ("Light and rays", air.Glowed), ("Left the scene", air.Left)],
            [new($"Pressure in a corner of the room during {dials.Duration} s, up to {Dials.Text(Math.Round(highest / 1000, 1))} kPa", [[.. pressure.Select(p => (p.Time / dials.Duration, p.Value / highest / 2))]]), .. pictures],
            [
                "The walls never move, never break and take no heat from the air. Light and rays that hit them are gone.",
                $"The walls are {Dials.Text(Math.Round(wall * cell, 2))} m thick, because they're at least one cell. The building and its windows are rounded to whole cells.",
                "Drops that hit a wall stick to it, and burn there.",
                "Fuel burns as soon as it's mixed with air. It doesn't need a spark, and can't go out.",
                .. dials.SlowSound > 0 ? [$"Sound was slowed down {Dials.Text(Math.Round(air.Slower, 1))} times at the end. Heat that left the scene since then partly counts as still there."] : Array.Empty<string>(),
            ]);

        Picture Look()
        {
            int z = air.Deep / 2;
            return new($"Heat after {Dials.Text(Math.Round(air.Time, 2))} s, cut through the middle", [], new(air.Wide, air.High,
                [.. Enumerable.Range(0, air.Wide * air.High).Select(i => air.Blocked(air.Middle(i % air.Wide, i / air.Wide, z)) ? 0.3f : (float)Math.Clamp((air.FireAt(i % air.Wide, i / air.Wide, z).Temperature - 300) / 2000, 0, 1))],
                "dark is 2300 K, or more, and the walls are gray"));
        }
    }
}
