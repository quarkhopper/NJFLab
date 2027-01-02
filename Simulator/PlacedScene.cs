using System.Text.Json;
using System.Text.Json.Serialization;

namespace NJFLab.Simulator;

/// <summary>What can be placed. A light only matters for the picture, and not for the simulation.</summary>
public enum Kind { Bomb, Box, Model, Light }

/// <summary>Something that was placed in a scene. In meters from the middle, with the ground at 0.</summary>
/// <param name="Y">How high the middle of a bomb is, or the underside of a box.</param>
/// <param name="Turn">How far a box is turned around its middle, seen from above, in degrees.</param>
/// <param name="Fuel">In kg, for a bomb.</param>
/// <param name="Delay">When a bomb goes off, in seconds after the start.</param>
/// <param name="Model">The file of a model, in the folder with models. It gets stretched to the size that's given here.</param>
/// <param name="Stuffs">What each part of a model is made of (the names of Stuff.All), if that isn't what was guessed.</param>
public sealed record Thing(Kind Kind, string Name = "", double X = 0, double Y = 0, double Z = 0, double Wide = 1, double High = 1, double Deep = 1, double Turn = 0, double Fuel = 10, double Delay = 0, string Model = "", string[]? Stuffs = null, double Grip = -1, double Seams = 100, Seam[]? Links = null);

/// <summary>How strong it is where two parts of a model meet, in % of what's normal. The parts count from 0.</summary>
public sealed record Seam(int A, int B, double Strength);

/// <summary>
/// Whatever somebody placed: bombs with fuel that each go off at their own moment, and boxes that can't break. The simulation only gets cells that
/// are blocked or open from it.
/// </summary>
public sealed class PlacedScene(IReadOnlyList<Thing> things, Func<string, Model>? models = null) : IScene
{
    const double Drop = 0.001; // m

    public PlacedScene() : this([new(Kind.Bomb, Y: 7)]) { }

    /// <param name="file">JSON, with a list called "things".</param>
    /// <param name="models">The folder with the models that are in it.</param>
    public static PlacedScene Load(string file, string? models = null)
    {
        var read = JsonSerializer.Deserialize<Saved>(File.ReadAllText(file), new JsonSerializerOptions { PropertyNameCaseInsensitive = true, Converters = { new JsonStringEnumConverter() } });
        return new([.. (read?.Things ?? throw new ArgumentException($"There's nothing in {file}")).Where(t => t.Kind != Kind.Light)], name => Model.Load(Path.Combine(models ?? throw new ArgumentException("This scene has a model, so it needs the folder with models"), Path.GetFileName(name))));
    }
    sealed record Saved(List<Thing>? Things);

    public string Name => "placed";
    public string What => "Bombs and boxes that were placed in the app. Bombs can go off at different moments, and the boxes can't break. Imported buildings can";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "fuelBits", "fingers", "soot", "sootBurns", "backscatter", "humidity", "dust", "slowSound", "calm", "graphics", "stepSafety", "duration", "framesPerSecond", "space", "seed", "breaks", "burning", "wallDust" };
    public Dials Standard { get; } = new(("airCell", 0.25), ("fuelBits", 1e6), ("backscatter", 1), ("graphics", 1), ("breaks", 1), ("burning", 100), ("wallDust", 100), ("duration", 1.5), ("framesPerSecond", 30));

    /// <summary>How many cells there are below and above 0 in x and z, and how many up.</summary>
    (int LowX, int HighX, int Up, int LowZ, int HighZ) Size(Dials dials)
    {
        double cell = dials.AirCell, lowX = 0, highX = 0, up = 0, lowZ = 0, highZ = 0;
        foreach (var t in things)
        {
            // A fire gets as wide as it does in the open, and a box only needs some air around it
            double times = Math.Cbrt(t.Fuel / 10), turn = t.Turn * Math.PI / 180, x = 10 * times * dials.Space, z = x, top = t.Y + 17 * times * Math.Max(dials.Space, 1);
            if (t.Kind != Kind.Bomb)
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
        var bombs = things.Where(t => t.Kind == Kind.Bomb).ToArray();
        var boxes = things.Where(t => t.Kind == Kind.Box).ToArray();
        var shapes = things.Where(t => t.Kind == Kind.Model).ToArray();
        if (bombs.Length == 0) throw new ArgumentException("There's no bomb in this scene, so nothing would happen");
        if (bombs.FirstOrDefault(b => !(b.Fuel > 0)) is { } empty) throw new ArgumentException($"{empty.Name} has no fuel");
        if (boxes.Concat(shapes).FirstOrDefault(b => !(b.Wide > 0 && b.High > 0 && b.Deep > 0)) is { } flat) throw new ArgumentException($"{flat.Name} has no size");
        bombs = [.. bombs.OrderBy(b => b.Delay)]; // the same order as they were placed in, if they go off together
        if (bombs[^1].Delay >= dials.Duration) throw new ArgumentException($"{bombs[^1].Name} goes off after the end. Make the film longer, or its delay shorter");
        bool late = bombs[^1].Delay > 0;
        double cell = dials.AirCell, kilos = bombs.Sum(b => b.Fuel);
        var (lowX, highX, up, lowZ, highZ) = Size(dials);
        double many = (double)(lowX + highX) * up * (lowZ + highZ);
        if (many > 60e6) throw new ArgumentException($"This scene would have {many / 1e6:0} million cells, and 60 million is the most. Make airCell larger");
        var air = new Air(lowX + highX, up, lowZ + highZ, cell, [Edge.Still, Edge.Wall, Edge.Still], [Edge.Still, Edge.Still, Edge.Still], fuel: Fuel.Kerosene with { SootAfter = dials.Soot })
            { SlowSound = late ? 0 : dials.SlowSound, SootBurns = dials.SootBurns, Backscatter = dials.Backscatter, Humidity = dials.Humidity, FogTimes = dials.FogTimes, Ground = dials.Dust > 0 ? Ground.Soil : null, Dusty = dials.WallDust > 0 && dials.Breaks && dials.OnGraphics && shapes.Length > 0, DustTimes = dials.Dust, Seed = dials.Seed, Calm = dials.Calm, OnGraphics = dials.OnGraphics };
        Vec3 zero = new(lowX * cell, 0, lowZ * cell);
        int wide = lowX + highX, deep = lowZ + highZ;
        int CellOf(Vec3 at) => (int)(at.X / cell) + wide * ((int)(at.Y / cell) + up * (int)(at.Z / cell));
        // The app draws the models themselves, so only the cells of boxes go along with the frames
        bool[] drawn = new bool[wide * up * deep], walls = drawn;
        if (boxes.Length > 0)
            Parallel.For(0, drawn.Length, i => drawn[i] = boxes.Any(b => In(b, new Vec3((i % wide + 0.5) * cell, (i / wide % up + 0.5) * cell, (i / wide / up + 0.5) * cell) - zero)));
        var breaking = dials.Breaks && dials.OnGraphics && shapes.Length > 0 ? new Breaking(air, zero) : null;
        if (shapes.Length > 0)
        {
            walls = [.. drawn];
            foreach (var t in shapes)
            {
                var model = (models ?? throw new ArgumentException($"{t.Name} is a model, and there are none"))(t.Model);
                double turn = t.Turn * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn);
                Vec3 Place(System.Numerics.Vector3 p)
                {
                    double x = p.X * t.Wide / Math.Max(model.Size.X, 1e-6), z = p.Z * t.Deep / Math.Max(model.Size.Z, 1e-6);
                    return zero + new Vec3(t.X + cos * x - sin * z, t.Y + p.Y * t.High / Math.Max(model.Size.Y, 1e-6), t.Z + sin * x + cos * z);
                }
                Stuff StuffOf(int n) => Stuff.Of(t.Stuffs is { } own && n < own.Length && own[n] != "" ? own[n] : model.Parts[n].Stuff);
                // A window only stops the air if it can break
                if (breaking != null) breaking.Add(model, Place, StuffOf, t.Grip, t.Seams, t.Links);
                else model.Mark(walls, wide, up, deep, cell, Place, n => StuffOf(n).Stops);
            }
        }
        foreach (int n in breaking?.Cells ?? []) walls[n] = true;
        if (boxes.Length + shapes.Length > 0) air.Block(at => walls[CellOf(at)]);
        breaking?.Stand(new WeakSpots(dials.Seed, 0.9, 2).Strength);
        if (dials.Burning + dials.WallDust > 0) breaking?.Kindle(dials.Burning, dials.WallDust);
        var shards = save == null ? null : breaking?.Cut(dials.Seed);

        var (points, tets) = boxes.Length > 0 ? air.Blocks(zero, drawn) : ([], []);

        // The first frame says how everything is cut
        Frame Look() { var cut = shards ?? breaking?.New(); shards = null; return new(air.Time, points, tets, air.Picture(zero), cut, breaking?.Moved(), breaking?.Pieces.Forces(), breaking?.Pieces.Burnt()); }

        // Anything thinner than a cell would have holes
        bool In(Thing b, Vec3 at)
        {
            double turn = b.Turn * Math.PI / 180, cos = Math.Cos(turn), sin = Math.Sin(turn), x = at.X - b.X, z = at.Z - b.Z;
            double least = (Math.Abs(cos * sin) < 1e-6 ? 0.51 : 0.87) * cell;
            return Math.Abs(cos * x + sin * z) < Math.Max(b.Wide / 2, least) && Math.Abs(cos * z - sin * x) < Math.Max(b.Deep / 2, least)
                && Math.Abs(at.Y - b.Y - b.High / 2) < Math.Max(b.High / 2, 0.51 * cell);
        }

        var (moving0, heat0) = air.Energy();
        double thrown = 0;
        var flying = new List<FuelBits>();
        var rough = new WeakSpots(dials.Seed, 0.9, dials.Fingers);

        // Each bit has as much fuel as any other, so a large bomb gets more of them
        void GoOff(Thing[] now, int first)
        {
            var starts = new List<(Vec3 At, double Radius, double Fastest, int Until)>();
            double mine = now.Sum(b => b.Fuel), sum = 0;
            int count = Math.Max(now.Length, (int)Math.Round(dials.FuelBits * (mine / kilos))), next = 0, which = 0;
            foreach (var b in now)
            {
                double radius = 0.3 * Math.Cbrt(b.Fuel / 10), charge = b.Fuel / 100, burst = charge * Bomb.EnergyPerKilo / 2;
                Vec3 at = zero + new Vec3(b.X, Math.Max(b.Y, radius), b.Z);
                air.AddBall(at, radius, charge, burst);
                thrown += burst;
                sum += b.Fuel;
                starts.Add((at, radius, Math.Sqrt(burst / (0.3 * b.Fuel)), (int)Math.Round(count * sum / mine)));
            }
            var bits = new FuelBits(air, count, mine, Drop, dials.Seed + first, (a, b, c) =>
            {
                while (which < starts.Count - 1 && next >= starts[which].Until) which++;
                next++;
                var (at, radius, fastest, _) = starts[which];
                double high = 2 * a - 1, flat = Math.Sqrt(1 - high * high), angle = 2 * Math.PI * b, far = radius * Math.Cbrt(c);
                Vec3 from = new Vec3(flat * Math.Cos(angle), high, flat * Math.Sin(angle)) * far;
                return (at + from, from * (fastest / radius * rough.Strength(from + new Vec3(10 + 50 * (first + which), 10, 10))));
            });
            thrown += bits.Moving;
            flying.Add(bits);
        }

        foreach (var b in bombs)
        {
            double radius = 0.3 * Math.Cbrt(b.Fuel / 10);
            Vec3 at = zero + new Vec3(b.X, Math.Max(b.Y, radius), b.Z);
            Vec3[] around = [default, new(radius, 0, 0), new(-radius, 0, 0), new(0, radius, 0), new(0, -radius, 0), new(0, 0, radius), new(0, 0, -radius)];
            if (around.Any(way => air.Blocked(at + way * 0.99))) throw new ArgumentException($"{b.Name} is in a wall, or too close to one. It needs {radius:0.0} m of room around it");
        }

        var frames = new FrameClock(dials, save);
        int gone = 0;
        while (air.Time < dials.Duration)
        {
            if (gone < bombs.Length && bombs[gone].Delay <= air.Time + 1e-9)
            {
                var now = bombs[gone..].TakeWhile(b => b.Delay <= air.Time + 1e-9).ToArray();
                GoOff(now, gone);
                gone += now.Length;
            }
            frames.Tick(air.Time, Look);
            double before = air.Time;
            air.Advance(dials.StepSafety, gone < bombs.Length ? Math.Min(bombs[gone].Delay, dials.Duration) : dials.Duration);
            foreach (var bits in flying) bits.Advance(air.Time - before);
            breaking?.Advance();
        }
        frames.Tick(air.Time, Look);

        breaking?.Pieces.Fetch();
        breaking?.Pieces.FetchHeat();
        var (wood, smoke) = breaking?.Pieces.GaveOff ?? default;
        var (moving, heat) = air.Energy();
        return new(
            [
                new("Burned", "%", 100 * air.Burned / (kilos + wood), Enough: 0.05),
                new("Part of the heat that's light and rays", "%", 100 * air.Glowed / air.BurnedHeat, Enough: 0.1),
                new("Fuel that got lost", "%", 100 * (1 - (air.FuelLeft() + air.Burned + flying.Sum(b => b.Mass + b.Gone)) / (kilos + wood)), Settles: false),
                .. Broken(),
                new("Cells", "", many, Settles: false),
                new("Steps", "", air.Steps, Settles: false),
            ],
            thrown + air.BurnedHeat + air.Lifted + flying.Sum(b => b.Fell) + (breaking?.Freed ?? 0),
            [("Movement", moving - moving0), ("Movement of the drops", flying.Sum(b => b.Moving + b.MovingGone)), ("Heat", heat - heat0), ("Light and rays", air.Glowed), ("Left the scene", air.Left), ("Heat that walls took from the wind", breaking?.Pieces.FromWind.Counted ?? 0)],
            [],
            [
                breaking == null ? "The boxes and models never move, never break and take no heat from the air. What's thinner than a cell is made as thick as one."
                    : "Walls break between pieces as large as a cell, and loose ones split in bits down to 4 cm. What walls that still stand take from the air stays in the air.",
                .. breaking?.Pieces.Full == true ? ["There were too many bits to split any further."] : Array.Empty<string>(),
                .. breaking?.Pieces.TooLarge.Count > 0 ? [$"The pieces are too large to follow the cracks in: {string.Join(", ", breaking.Pieces.TooLarge)}. Those take more energy to break than they really do."] : Array.Empty<string>(),
                .. dials.Calm > 0 ? [$"{Dials.Text(Math.Round(100 * air.Awake))}% of the air was worked out, and the rest was calm."] : Array.Empty<string>(),
                .. late && dials.SlowSound > 0 ? ["Sound wasn't slowed down, because there are bombs that go off later."] : Array.Empty<string>(),
                .. !late && dials.SlowSound > 0 ? [$"Sound was slowed down {Dials.Text(Math.Round(air.Slower, 1))} times at the end. Heat that left the scene since then partly counts as still there."] : Array.Empty<string>(),
            ]);

        IEnumerable<Number> Broken()
        {
            if (breaking == null) yield break;
            var p = breaking.Pieces;
            double went = p.Pushed + p.Fell, has = p.Moving + p.StretchedMore + p.Cracked + p.Faded;
            yield return new("Pieces of wall", "", breaking.Cells.Length, Settles: false);
            yield return new("Bits that split off", "", p.Count - breaking.Cells.Length, Settles: false);
            yield return new("Wall that's gone from its place", "%", 100.0 * breaking.Opened / breaking.Cells.Length, Settles: false);
            foreach (var stuff in Stuff.All) if (breaking.Gone(stuff) is { } gone) yield return new($"{stuff.Name} that's gone from its place", "%", 100 * gone, Settles: false);
            yield return new("Energy of the cracks", "kJ", p.Cracked / 1000, Settles: false);
            yield return new("Push of the air on the walls", "kJ", p.Pushed / 1000, Settles: false);
            if (dials.Burning + dials.WallDust > 0)
            {
                yield return new("Hottest wall", "C", p.Hottest - 273.15, Settles: false);
                yield return new("Pieces of wall that caught fire", "%", 100 * p.CaughtFire, Settles: false);
                yield return new("Gas from the walls, counted as fuel", "kg", wood, Settles: false);
                yield return new("Smoke from the walls", "kg", smoke, Settles: false);
                yield return new("Dust from the walls", "kg", p.Dust, Settles: false);
            }
            yield return new("Energy of the walls that got lost", "%", went > 0 ? 100 * (1 - has / went) : 0, Settles: false);
        }
    }
}
