using System.Text.Json;

namespace NJFLab.Simulator;

/// <summary>Something that was placed in a scene. In meters from the middle, with the ground at 0.</summary>
/// <param name="Kind">"bomb" or "box".</param>
/// <param name="Y">How high the middle of a bomb is, or the underside of a box.</param>
/// <param name="Turn">How far a box is turned around its middle, seen from above, in degrees.</param>
/// <param name="Fuel">In kg, for a bomb.</param>
public sealed record Thing(string Kind, string Name = "", double X = 0, double Y = 0, double Z = 0, double Wide = 1, double High = 1, double Deep = 1, double Turn = 0, double Fuel = 10);

/// <summary>
/// Whatever somebody placed: bombs with fuel that all go off at once, and boxes that can't break. The simulation only gets cells that
/// are blocked or open from it.
/// </summary>
public sealed class PlacedScene(IReadOnlyList<Thing> things) : IScene
{
    const double Drop = 0.001; // m

    public PlacedScene() : this([new("bomb", Y: 7)]) { }

    /// <param name="file">JSON, with a list called "things".</param>
    public static PlacedScene Load(string file)
    {
        var read = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        return new(read?.Things ?? throw new ArgumentException($"There's nothing in {file}"));
    }
    sealed record Saved(List<Thing>? Things);

    public string Name => "placed";
    public string What => "Bombs and boxes that were placed in the app. All bombs go off at once, and the boxes can't break";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "fuelBits", "fingers", "soot", "sootBurns", "backscatter", "humidity", "dust", "slowSound", "graphics", "stepSafety", "duration", "framesPerSecond", "space", "seed" };
    public Dials Standard { get; } = new(("airCell", 0.25), ("fuelBits", 1e6), ("backscatter", 1), ("graphics", 1), ("duration", 1.5), ("framesPerSecond", 30));

    /// <summary>How many cells there are below and above 0 in x and z, and how many up.</summary>
    (int LowX, int HighX, int Up, int LowZ, int HighZ) Size(Dials dials)
    {
        double cell = dials.AirCell, lowX = 0, highX = 0, up = 0, lowZ = 0, highZ = 0;
        foreach (var t in things)
        {
            // A fire gets as wide as it does in the open, and a box only needs some air around it
            double times = Math.Cbrt(t.Fuel / 10), turn = t.Turn * Math.PI / 180, x = 10 * times * dials.Space, z = x, top = t.Y + 17 * times;
            if (t.Kind == "box")
            {
                x = (Math.Abs(Math.Cos(turn)) * t.Wide + Math.Abs(Math.Sin(turn)) * t.Deep) / 2 + 4 * cell;
                z = (Math.Abs(Math.Sin(turn)) * t.Wide + Math.Abs(Math.Cos(turn)) * t.Deep) / 2 + 4 * cell;
                top = t.Y + t.High + 4 * cell;
            }
            (lowX, highX, up) = (Math.Min(lowX, t.X - x), Math.Max(highX, t.X + x), Math.Max(up, top));
            (lowZ, highZ) = (Math.Min(lowZ, t.Z - z), Math.Max(highZ, t.Z + z));
        }
        int Cells(double meters) => (int)Math.Ceiling(meters / cell - 1e-6);
        return (Cells(-lowX), Cells(highX), Cells(up), Cells(-lowZ), Cells(highZ));
    }

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        var bombs = things.Where(t => t.Kind == "bomb").ToArray();
        var boxes = things.Where(t => t.Kind == "box").ToArray();
        if (bombs.Length == 0) throw new ArgumentException("There's no bomb in this scene, so nothing would happen");
        if (bombs.FirstOrDefault(b => !(b.Fuel > 0)) is { } empty) throw new ArgumentException($"{empty.Name} has no fuel");
        if (boxes.FirstOrDefault(b => !(b.Wide > 0 && b.High > 0 && b.Deep > 0)) is { } flat) throw new ArgumentException($"{flat.Name} has no size");
        double cell = dials.AirCell, kilos = bombs.Sum(b => b.Fuel);
        var (lowX, highX, up, lowZ, highZ) = Size(dials);
        double many = (double)(lowX + highX) * up * (lowZ + highZ);
        if (many > 60e6) throw new ArgumentException($"This scene would have {many / 1e6:0} million cells, and 60 million is the most. Make airCell larger");
        var air = new Air(lowX + highX, up, lowZ + highZ, cell, [Edge.Still, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene with { SootAfter = dials.Soot })
            { SlowSound = dials.SlowSound, SootBurns = dials.SootBurns, Backscatter = dials.Backscatter, Humidity = dials.Humidity, FogTimes = dials.FogTimes, Ground = dials.Dust > 0 ? Ground.Soil : null, DustTimes = dials.Dust, Seed = dials.Seed, OnGraphics = dials.OnGraphics };
        Vec3 zero = new(lowX * cell, 0, lowZ * cell);
        if (boxes.Length > 0) air.Block(at => boxes.Any(b => In(b, at - zero)));
        var (points, tets) = boxes.Length > 0 ? air.Blocks(zero) : ([], []);

        // Anything thinner than a cell would have holes
        bool In(Thing b, Vec3 at)
        {
            double turn = b.Turn * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn), x = at.X - b.X, z = at.Z - b.Z;
            double least = (Math.Abs(cos * sin) < 1e-6 ? 0.51 : 0.87) * cell;
            return Math.Abs(cos * x + sin * z) < Math.Max(b.Wide / 2, least) && Math.Abs(cos * z - sin * x) < Math.Max(b.Deep / 2, least)
                && Math.Abs(at.Y - b.Y - b.High / 2) < Math.Max(b.High / 2, 0.51 * cell);
        }

        var (moving0, heat0) = air.Energy();
        double bursts = 0;
        var starts = new List<(Vec3 At, double Radius, double Fastest, int Until)>();
        foreach (var b in bombs)
        {
            double radius = 0.3 * Math.Cbrt(b.Fuel / 10), charge = b.Fuel / 100, burst = charge * Bomb.EnergyPerKilo / 2;
            Vec3 at = zero + new Vec3(b.X, Math.Max(b.Y, radius), b.Z);
            Vec3[] around = [default, new(radius, 0, 0), new(-radius, 0, 0), new(0, radius, 0), new(0, -radius, 0), new(0, 0, radius), new(0, 0, -radius)];
            if (around.Any(way => air.Blocked(at + way * 0.99))) throw new ArgumentException($"{b.Name} is in a box, or too close to one. It needs {radius:0.0} m of room around it");
            air.AddBall(at, radius, charge, burst);
            bursts += burst;
            starts.Add((at, radius, Math.Sqrt(burst / (0.3 * b.Fuel)), 0));
        }
        // Each bit has as much fuel as any other, so a large bomb gets more of them
        int count = Math.Max(bombs.Length, dials.FuelBits), next = 0, which = 0;
        double sum = 0;
        for (int n = 0; n < bombs.Length; n++) { sum += bombs[n].Fuel; starts[n] = starts[n] with { Until = (int)Math.Round(count * sum / kilos) }; }
        var rough = new WeakSpots(dials.Seed, 0.9, dials.Fingers);
        var bits = new FuelBits(air, count, kilos, Drop, dials.Seed, (a, b, c) =>
        {
            while (which < starts.Count - 1 && next >= starts[which].Until) which++;
            next++;
            var (at, radius, fastest, _) = starts[which];
            double high = 2 * a - 1, flat = Math.Sqrt(1 - high * high), angle = 2 * Math.PI * b, far = radius * Math.Cbrt(c);
            Vec3 from = new Vec3(flat * Math.Cos(angle), high, flat * Math.Sin(angle)) * far;
            return (at + from, from * (fastest / radius * rough.Strength(from + new Vec3(10 + 50 * which, 10, 10))));
        });
        double thrown = bits.Moving + bursts;

        var frames = new FrameClock(dials, save);
        while (air.Time < dials.Duration)
        {
            frames.Tick(air.Time, () => new(air.Time, points, tets, air.Picture(zero)));
            double before = air.Time;
            air.Advance(dials.StepSafety, dials.Duration);
            bits.Advance(air.Time - before);
        }
        frames.Tick(air.Time, () => new(air.Time, points, tets, air.Picture(zero)));

        var (moving, heat) = air.Energy();
        return new(
            [
                new("Burned", "%", 100 * air.Burned / kilos, Enough: 0.05),
                new("Part of the heat that's light and rays", "%", 100 * air.Glowed / air.BurnedHeat, Enough: 0.1),
                new("Fuel that got lost", "%", 100 * (1 - (air.FuelLeft() + air.Burned + bits.Mass + bits.Gone) / kilos), Settles: false),
                new("Cells", "", many, Settles: false),
                new("Steps", "", air.Steps, Settles: false),
            ],
            thrown + air.BurnedHeat + air.Lifted + bits.Fell,
            [("Movement", moving - moving0), ("Movement of the drops", bits.Moving + bits.MovingGone), ("Heat", heat - heat0), ("Light and rays", air.Glowed), ("Left the scene", air.Left)],
            [],
            [
                "The boxes never move, never break and take no heat from the air. What's thinner than a cell is made as thick as one.",
                .. dials.SlowSound > 0 ? [$"Sound was slowed down {Dials.Text(Math.Round(air.Slower, 1))} times at the end. Heat that left the scene since then partly counts as still there."] : Array.Empty<string>(),
            ]);
    }
}
