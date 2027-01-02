namespace NJFLab.Simulator;

/// <summary>One concrete wall, fixed at the edges, and one bomb.</summary>
public sealed class WallScene : IScene
{
    const double Room = 4, Edge0 = 0.5, Wide = 3, Front = 2, Thick = 0.2, Distance = 1, Kilos = 40;
    static readonly Material Stuff = Material.Concrete;
    static readonly Vec3 Place = new(Front - Distance, Room / 2, Room / 2);

    public string Name => "wall";
    public string What => $"{Kilos} kg of TNT goes off {Distance} m in front of a concrete wall of {Wide} x {Wide} m, {Thick * 100} cm thick. The wall has no steel in it, and is fixed at all four edges in something that doesn't move";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "solidSize", "stepSafety", "couplingEvery", "duration", "flight", "framesPerSecond", "slice", "seed" };
    public Dials Standard { get; } = new(("airCell", 0.2), ("solidSize", 0.1), ("couplingEvery", 24), ("duration", 0.03), ("flight", 2), ("framesPerSecond", 250));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        bool flat = dials.Slice > 0;
        double deep = flat ? dials.Slice : Wide;
        int cells = (int)Math.Round(Room / dials.AirCell);
        // In a slice the bomb is a bar. It gets as much TNT per meter as the real one has, spread over twice the distance to the wall
        double kilos = flat ? Kilos / (2 * Distance) * deep : Kilos;
        Edge side = flat ? Edge.Wall : Edge.Still;
        var air = new Air(cells, cells, flat ? 1 : cells, Room / cells, [Edge.Still, Edge.Still, side], [Edge.Still, Edge.Still, side], depth: deep);
        var solid = new MovingSolid(TetMesh.Block(new(Thick, Wide, deep), dials.SolidSize, dials.Seed, at: new(Front, Edge0, flat ? 0 : Edge0)),
            Stuff, dials.StepSafety, new WeakSpots(dials.Seed).Strength);
        for (int axis = 0; axis < 3; axis++)
            solid.Hold(new(axis, _ => 0), p => OnEdge(p.Y) || (flat ? axis == 2 && (p.Z == 0 || p.Z == deep) : OnEdge(p.Z)));
        // Around the wall there's something stiff, so the blast only gets past when the wall breaks
        var both = new Exchange(air, solid, dials, p => p.X > Front && p.X < Front + Thick && (Outside(p.Y) || !flat && Outside(p.Z)));
        var (moving0, heat0) = air.Energy();
        Bomb.Put(air, Place, kilos);

        Vec3 middle = Place with { X = Front + Thick / 2, Z = flat ? deep / 2 : Place.Z }, before = Place with { X = Front - 0.2, Z = middle.Z };
        bool InMiddle(Vec3 p) => (p.Y - middle.Y) * (p.Y - middle.Y) + (flat ? 0 : (p.Z - middle.Z) * (p.Z - middle.Z)) < 0.5 * 0.5;
        double highest = 0;
        var away = new List<(double, double)> { (0, 0) };
        var pressure = new List<(double, double)> { (0, 0) };
        var moments = new List<Picture>();
        var frames = new FrameClock(dials, save);
        double[] looks = [0.05, 0.3, 0.9999];
        while (air.Time < dials.Duration)
        {
            frames.Tick(solid);
            both.Advance();
            double part = air.Time / dials.Duration, now = air.PressureAt(before) - Gas.Still.Pressure;
            highest = Math.Max(highest, now);
            pressure.Add((part, now / 50e6));
            away.Add((part, solid.Away(InMiddle).X));
            if (moments.Count / 2 < looks.Length && part >= looks[moments.Count / 2]) AddLook(air.Time);
        }
        frames.Tick(solid);

        var pieces = solid.PieceMasses();
        double all = pieces.Sum(p => p.Mass), loose = pieces.Where(p => !p.Held).Sum(p => p.Mass), area = Wide * deep;
        var (moving, heat) = air.Energy();
        double lost = both.Given - solid.LoadWork;
        var flown = new List<Number>();
        var flying = new List<string>();
        if (save != null && !flat && dials.Flight > 0)
        {
            // The blast is over for the wall by now, and most of the cracking too
            var chunks = new Chunks([solid]);
            double begin = chunks.Energy, until = chunks.Time + dials.Flight;
            for (int n = 1; n <= (int)(dials.Flight * dials.FramesPerSecond); n++)
            {
                chunks.Advance(Math.Min(solid.Time + n / dials.FramesPerSecond, until));
                save(chunks.Frame());
            }
            double heavy = chunks.Loose.Sum(c => c.Mass);
            flown.Add(new("How far the loose chunks flew on average", "m", chunks.Loose.Sum(c => c.Mass * (c.At.X - middle.X)) / heavy, Settles: false));
            flown.Add(new("Energy missing after the flight", "%", 100 * (1 - (chunks.Energy + chunks.Bumped + chunks.Dragged - chunks.PushedOut) / begin), Settles: false));
            flying.Add($"After {dials.Duration} s the loose chunks fly on as stiff pieces. They don't break any further then, the wind doesn't push them, and what was still held stays where it is.");
        }
        return new(
            [
                new("Highest pressure 20 cm before the middle", "MPa", highest / 1e6, Enough: 0.1),
                new("Push on the wall", "kPa ms", both.Push / area, Enough: 0.05),
                new("How far the middle moved", "cm", 100 * solid.Away(InMiddle).X, Enough: 0.1),
                new("Speed of the middle", "m/s", solid.Speed(InMiddle).X, Enough: 0.1),
                new("Energy of the cracks", "kJ", solid.Cracked / 1000, Enough: 0.15),
                new("That the cracks should have taken", "kJ", solid.CracksExpected / 1000, Settles: false),
                new("Energy of crushing", "kJ", solid.Crushed / 1000, Enough: 0.15),
                new("Part of the wall that moved over 10 cm", "%", 100 * solid.PartMoved(0.1), Enough: 0.1),
                // One thread that still holds makes a whole chunk count as not loose, so this one jumps
                new("Part of the wall that's loose", "%", 100 * loose / all, Settles: false),
                new("Open from front to back", "%", 100 * both.Open(Edge0, Edge0 + Wide), Settles: false),
                new("Loose pieces over 1 kg", "", pieces.Count(p => !p.Held && p.Mass > 1), Settles: false),
                new("Heaviest loose piece", "kg", pieces.Where(p => !p.Held).Select(p => p.Mass).DefaultIfEmpty().Max(), Settles: false),
                new("All loose pieces", "", pieces.Count(p => !p.Held), Settles: false),
                .. flown,
                new("Cells", "", (double)air.Wide * air.High * air.Deep, Settles: false),
                new("Tetrahedra", "", solid.Tetrahedra, Settles: false),
            ],
            kilos * Bomb.EnergyPerKilo,
            [
                ("Air", moving + heat - moving0 - heat0), ("Left the scene", air.Left), ("Air next to the wall", air.Stored),
                ("Movement of the wall", solid.Moving), ("Stretched concrete", solid.Stretched), ("Cracks", solid.Cracked), ("Crushed concrete", solid.Crushed), ("Lost in the exchange", lost),
            ],
            [
                new($"How far the middle moved during {dials.Duration * 1000} ms", [[.. away]]),
                new("Pressure 20 cm before the middle", [[.. pressure]]), .. moments.Where((_, n) => n % 2 == 0), .. moments.Where((_, n) => n % 2 == 1),
            ],
            [
                "Crushed concrete changes shape here but stays solid. Real concrete turns to powder there, and a fast load makes it stronger. Both aren't in here.",
                "Loose pieces don't feel each other, except for the two sides of a crack. They can move through each other.",
                $"The zone where a crack forms is about {Dials.Text(Stuff.Stiffness * Stuff.CrackEnergy / Stuff.Strength / Stuff.Strength)} m long. The tetrahedra have to be a good deal smaller, so 0.1 m is only a sketch.",
                "What the cracks should have taken goes by how far each of them opened. They take a bit more, from chunks that rub and bump where they broke off.",
                .. flying,
                .. flat ? ["This is a slice, so the bomb is a long bar. It hits harder than the real one."] : Array.Empty<string>(),
            ]);

        void AddLook(double time)
        {
            moments.Add(solid.SideView($"The wall after {Dials.Text(Math.Round(time * 1000, 1))} ms, from the side", 1, flat ? 0 : null));
            double top = moments.Count == 1 ? 5e6 : 3e5;
            int z = air.Deep / 2;
            moments.Add(new($"The air after {Dials.Text(Math.Round(time * 1000, 1))} ms, with the wall in the middle", [], new(air.Wide, air.High,
                [.. Enumerable.Range(0, air.Wide * air.High).Select(i => (float)Math.Clamp((air[i % air.Wide, i / air.Wide, z].Pressure - Gas.Still.Pressure) / top, 0, 1))],
                $"dark is {Dials.Text(top / 1000)} kPa above still air, or more")));
        }
    }

    static bool OnEdge(double at) => Math.Abs(at - Edge0) < 1e-9 || Math.Abs(at - Edge0 - Wide) < 1e-9;
    static bool Outside(double at) => at < Edge0 || at > Edge0 + Wide;
}

/// <summary>
/// Makes the material a bit stronger in some places than in others. It only depends on the place in meters, so
/// it's the same wall at each resolution. There are spots of three sizes: 40, 20 and 10 cm for concrete.
/// </summary>
public sealed class WeakSpots(int seed, double most = 0.3, double largest = 0.4)
{
    public double Strength(Vec3 place) => 1 + most * (0.5 * Spot(place, largest) + 0.3 * Spot(place, largest / 2) + 0.2 * Spot(place, largest / 4));

    /// <summary>Goes smoothly from one random value between -1 and 1 to the next, with one value in each direction per size.</summary>
    double Spot(Vec3 place, double size)
    {
        double x = place.X / size, y = place.Y / size, z = place.Z / size, sum = 0;
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y), k = (int)Math.Floor(z);
        for (int n = 0; n < 8; n++)
            sum += Part(x - i, n & 1) * Part(y - j, n >> 1 & 1) * Part(z - k, n >> 2) * Random(i + (n & 1), j + (n >> 1 & 1), k + (n >> 2), size);
        return sum;

        static double Part(double at, int side)
        {
            double smooth = at * at * (3 - 2 * at);
            return side == 1 ? smooth : 1 - smooth;
        }
    }

    double Random(int i, int j, int k, double size)
    {
        ulong n = (ulong)(uint)i * 0x9E3779B97F4A7C15 ^ (ulong)(uint)j * 0xC2B2AE3D27D4EB4F ^ (ulong)(uint)k * 0x165667B19E3779F9 ^ (ulong)(uint)seed << 32 ^ (ulong)(size * 1000);
        n = (n ^ n >> 30) * 0xBF58476D1CE4E5B9;
        n = (n ^ n >> 27) * 0x94D049BB133111EB;
        return (n ^ n >> 31) / (double)ulong.MaxValue * 2 - 1;
    }
}
