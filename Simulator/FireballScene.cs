namespace NJFLab.Simulator;

/// <summary>
/// Test 10: fuel that's thrown out burns in the open, compared to the size of real fireballs. It starts when the
/// charge has just gone off, and the drops fly outward faster the further out they were.
/// </summary>
public sealed class FireballScene : IScene
{
    const double Drop = 0.001; // m
    const double Visible = 1000;                       // K, when soot starts to glow clearly

    public string Name => "fireball";
    public string What => $"Jet fuel in drops of {Drop * 1000} mm is thrown out by 1% as much TNT, above the ground, and burns. 10 kg starts at 7 m";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "sizes", "fuel", "fuelBits", "fingers", "soot", "sootBurns", "backscatter", "humidity", "dust", "height", "slowSound", "calm", "graphics", "stepSafety", "duration", "framesPerSecond", "slice", "space", "seed" };
    public Dials Standard { get; } = new(("airCell", 0.5), ("fuelBits", 1e6), ("graphics", 1), ("duration", 1.5), ("framesPerSecond", 60));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        // The slice is a quarter between two mirrors here. Eddies need all three directions, so a flat one burns differently
        // Everything is as large as a fire of this much fuel gets, compared to one of 10 kg
        double Kilos = dials.Kilos, times = Math.Cbrt(Kilos / 10), Wide = 20 * times * dials.Space, High = 24 * times, Up = Math.Max(7 * dials.Height, 0.5) * times, Radius = 0.3 * times, Charge = Kilos / 100;
        double Burst = Charge * Bomb.EnergyPerKilo / 2;      // J, half of it throws the fuel, and the rest is in the hot gas
        double Fastest = Math.Sqrt(Burst / (0.3 * Kilos));   // for a speed that goes up with the distance
        bool quarter = dials.Slice > 0;
        int half = (int)Math.Round(Wide / 2 / dials.AirCell / dials.Coarser), wide = quarter ? half : 2 * half, copies = quarter ? 4 : 1;
        double cell = Wide / 2 / half;
        Edge low = quarter ? Edge.Mirror : Edge.Still;
        var air = new Air(wide, (int)Math.Round(High / cell), wide, cell, [low, Edge.Wall, low], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene with { SootAfter = dials.Soot }) { SlowSound = dials.SlowSound, Coarser = dials.Coarser, SootBurns = dials.SootBurns, Backscatter = dials.Backscatter, Humidity = dials.Humidity, FogTimes = dials.FogTimes, Ground = dials.Dust > 0 ? Ground.Soil : null, DustTimes = dials.Dust, Seed = dials.Seed, Calm = dials.Calm, OnGraphics = dials.OnGraphics };
        Vec3 at = quarter ? new(0, Up, 0) : new(half * cell, Up, half * cell);
        var (moving0, heat0) = air.Energy();
        var rough = new WeakSpots(dials.Seed, 0.9, dials.Fingers); // it comes out in fingers
        air.AddBall(at, Radius, Charge / copies, Burst / copies);
        var bits = new FuelBits(air, Math.Max(1, dials.FuelBits / copies), Kilos / copies, Drop, dials.Seed, (a, b, c) =>
        {
            double up = 2 * a - 1, flat = Math.Sqrt(1 - up * up), angle = (quarter ? 0.5 : 2) * Math.PI * b, far = Radius * Math.Cbrt(c);
            Vec3 from = new Vec3(flat * Math.Cos(angle), up, flat * Math.Sin(angle)) * far;
            return (at + from, from * (Fastest / Radius * rough.Strength(from + new Vec3(10, 10, 10))));
        });
        double thrown = bits.Moving + Burst / copies;

        double widest = 0, highest = 0, hottest = 0, glowBefore = 0, brightest = 0;
        double cells = 0;
        var width = new List<(double, double)>();
        var power = new List<(double Time, double Watt)>();
        var pictures = new List<Picture>();
        double[] moments = [0.05, 0.3, 0.6, 1];
        var frames = new FrameClock(dials, save);
        const int Looks = 200;
        for (int n = 1; n <= Looks; n++)
        {
            double until = dials.Duration * n / Looks, from = air.Time;
            while (air.Time < until)
            {
                frames.Tick(air.Time, () => new(air.Time, [], [], air.Picture(at)));
                double before = air.Time;
                air.Advance(dials.StepSafety, until);
                bits.Advance(air.Time - before);
            }
            cells += air.CellsNow / (double)Looks;
            var (across, top, hot) = Size(air, copies);
            (widest, highest, hottest) = (Math.Max(widest, across), Math.Max(highest, top), Math.Max(hottest, hot));
            width.Add((air.Time / dials.Duration, across / Wide));
            power.Add((air.Time, copies * (air.Glowed - glowBefore) / (until - from)));
            glowBefore = air.Glowed;
            if (pictures.Count < moments.Length && n >= moments[pictures.Count] * Looks) pictures.Add(Look(air, at));
        }
        frames.Tick(air.Time, () => new(air.Time, [], [], air.Picture(at)));
        brightest = power.Max(p => p.Watt);
        // It's over when most of the light it ever gives is out
        double all = power.Sum(p => p.Watt), sum = 0;
        double over = power.First(p => (sum += p.Watt) >= 0.9 * all).Time;

        var (moving, heat) = air.Energy();
        double size = Math.Cbrt(Kilos);
        return new(
            [
                new("How wide it gets", "m", widest, 5.8 * size, Enough: 0.1),
                new("How long it lasts", "s", over, 0.45 * size, Enough: 0.15),
                new("How high it gets", "m", highest, Enough: 0.1),
                new("Burned", "%", 100 * copies * air.Burned / Kilos, Enough: 0.05),
                new("Part of the heat that's light and rays", "%", 100 * air.Glowed / air.BurnedHeat, Enough: 0.1),
                new("Brightest", "MW", brightest / 1e6, Enough: 0.15),
                new("Still drops", "%", 100 * copies * bits.Mass / Kilos, Settles: false),
                new("Hottest", "K", hottest, Settles: false),
                new("Fuel that got lost", "%", 100 * (1 - copies * (air.FuelLeft() + air.Burned + bits.Mass + bits.Gone) / Kilos), Settles: false),
                new("Cells", "", Math.Round(cells), Settles: false),
                new("Steps", "", air.Steps, Settles: false),
            ],
            copies * (thrown + air.BurnedHeat + air.Lifted + bits.Fell),
            [("Movement", copies * (moving - moving0)), ("Movement of the drops", copies * (bits.Moving + bits.MovingGone)), ("Heat", copies * (heat - heat0)), ("Light and rays", copies * air.Glowed), ("Left the scene", copies * air.Left)],
            [new($"How wide it is during {dials.Duration} s, up to {Wide} m", [[.. width]]), new("How bright it is", [[.. power.Select(p => (p.Time / dials.Duration, p.Watt / brightest / 2))]]), .. pictures],
            [
                "Here 'exact' is measured: 5.8 m and 0.45 s, times the third root of the kilos, from many real fireballs (Roberts 1982, CCPS). Four large ones differ up to 23% from that in size and 31% in time, and this one is much smaller than those.",
                $"How wide it is goes by the part that's hotter than {Visible} K, seen from the side: a circle with the same area, as the average of two sides. It lasts until 90% of the light is out.",
                "Fuel burns as soon as it's mixed with air. It doesn't need a spark, and can't go out.",
                "Hot air has the same 'springiness' (1.4) as cold air here, so it gets a bit too large for its heat.",
                .. dials.SlowSound > 0 ? [$"Sound was slowed down {Dials.Text(Math.Round(air.Slower, 1))} times at the end. Heat that left the scene since then partly counts as still there."] : Array.Empty<string>(),
                .. quarter ? ["This is one quarter between two mirrors, so all four quarters are the same."] : Array.Empty<string>(),
            ]);
    }

    /// <summary>How wide and how high the glowing part is (m), and the hottest place (K). Real fireballs are measured from the side, so this is too.</summary>
    static (double Across, double Top, double Hottest) Size(Air air, int copies)
    {
        var (wide, high, deep) = air.FineSize;
        double cell = air.FineCell;
        var rows = new (int Seen, double Hot)[high];
        air.Home(); // once, before all threads ask
        Parallel.For(0, high, y =>
        {
            var front = new bool[wide];
            for (int z = 0; z < deep; z++)
            {
                bool side = false;
                for (int x = 0; x < wide; x++)
                {
                    double hot = air.FineFireAt(x, y, z).Temperature;
                    rows[y].Hot = Math.Max(rows[y].Hot, hot);
                    if (hot >= Visible) front[x] = side = true;
                }
                if (side) rows[y].Seen++;
            }
            rows[y].Seen += front.Count(f => f);
        });
        // Two sides were counted. A quarter has half of what's seen from each side
        double area = rows.Sum(r => (double)r.Seen) / 2 * cell * cell * (copies == 4 ? 2 : 1);
        int top = Array.FindLastIndex(rows, r => r.Seen > 0) + 1;
        return (2 * Math.Sqrt(area / Math.PI), top * cell, rows.Max(r => r.Hot));
    }
    static Picture Look(Air air, Vec3 at)
    {
        var (wide, high, deep) = air.FineSize;
        int z = Math.Min(deep - 1, (int)(at.Z / air.FineCell));
        return new($"Heat after {Dials.Text(Math.Round(air.Time, 2))} s, cut through the middle", [], new(wide, high,
            [.. Enumerable.Range(0, wide * high).Select(i => (float)Math.Clamp((air.FineFireAt(i % wide, i / wide, z).Temperature - 300) / 2000, 0, 1))],
            "dark is 2300 K, or more"));
    }
}