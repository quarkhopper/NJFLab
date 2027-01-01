namespace NJFLab.Simulator;

/// <summary>A shock hits a loose plate and drives it through a tube. That tests how air and solids push each other.</summary>
public sealed class PushScene : IScene
{
    const double Length = 4, Side = 0.1, Front = 2, Thick = 0.05, Over = 5e5, G = Gas.Gamma;
    static readonly Material Stuff = Material.Concrete;

    public string Name => "push";
    public string What => $"A shock of {Over / 1000} kPa hits a loose concrete plate of {Thick * 100} cm in a tube, and drives it away";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "solidSize", "stepSafety", "couplingEvery", "duration", "seed" };
    public Dials Standard { get; } = new(("airCell", 0.05), ("solidSize", 0.05), ("couplingEvery", 8), ("duration", 0.004));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        Gas still = Gas.Still, behind = BounceScene.Behind(still, Over);
        int cells = (int)Math.Round(Length / dials.AirCell), across = Math.Max(1, (int)Math.Round(Side / dials.AirCell));
        var air = new Air(cells, across, 1, Length / cells, [Edge.Open, Edge.Wall, Edge.Wall], [Edge.Open, Edge.Wall, Edge.Wall], depth: Side);
        if (Math.Abs(across * air.Cell - Side) > 1e-9) throw new ArgumentException($"airCell has to fit in the {Side} m of the tube a whole number of times");
        // It starts right in front of the plate, so the time it takes to get there doesn't matter
        air.Fill((x, y, z) => air.Middle(x, y, z).X < Front ? behind : still);
        var solid = new MovingSolid(TetMesh.Block(new(Thick, Side, Side), dials.SolidSize, dials.Seed, at: new(Front, 0, 0)), Stuff, dials.StepSafety);
        var both = new Exchange(air, solid, dials);
        var (moving0, heat0) = air.Energy();
        var (mass0, start) = (air.Mass(), solid.Moving);
        var curve = new List<(double, double)> { (0, 0) };
        while (air.Time < dials.Duration)
        {
            both.Advance();
            curve.Add((air.Time / dials.Duration, solid.Speed().X / 200));
        }

        var (speed, way) = Exact(behind, still, air.Time);
        var (moving, heat) = air.Energy();
        // Between the plate and the edge of the last cell there's always a strip, and the air in there belongs to what's stored
        double left = Front + solid.Away().X, right = left + Thick;
        int last = Enumerable.Range(0, cells).Last(c => (c + 0.5) * air.Cell < left), next = Enumerable.Range(0, cells).First(c => (c + 0.5) * air.Cell > right);
        double strips = Side * Side * (air[last, 0, 0].Density * (left - (last + 1) * air.Cell) + air[next, 0, 0].Density * (next * air.Cell - right));
        double entered = heat0 + moving0 - air.Left, whole = Stuff.Density * Side * Side * Thick * speed * speed / 2;
        return new(
            [
                new("Speed of the plate", "m/s", solid.Speed().X, speed, Enough: 5e-3),
                new("How far it went", "mm", 1000 * solid.Away().X, 1000 * way, Enough: 5e-3),
                new("Air lost or made at the plate", "%", 100 * Math.Abs(air.StoredMass - strips) / mass0, 0, Enough: 0.1),
                new("Energy lost in the exchange", "%", 100 * Math.Abs(both.Given - solid.LoadWork) / whole, 0, Enough: 0.5),
                new("Cells", "", cells * across, Settles: false),
                new("Tetrahedra", "", solid.Tetrahedra, Settles: false),
            ],
            entered, [("Air", moving + heat), ("Air next to the plate", air.Stored), ("The plate", solid.Moving + solid.Stretched + solid.Crushed), ("Lost in the exchange", both.Given - solid.LoadWork)],
            [new($"Speed of the plate during {dials.Duration * 1000} ms, and the exact one",
                [[.. curve], [.. Enumerable.Range(0, 101).Select(n => (n / 100.0, Exact(behind, still, air.Time * n / 100).Speed / 200))]])],
            ["The exact answer is that of a stiff plate, with the shock bouncing off it once.",
             "Air that the plate moves over leaves one cell and appears in another. In between it's in the strip next to the plate, and that's kept in the books."]);
    }

    /// <summary>
    /// The shock bounces, and then the plate runs away from the air that's pressing on it, and presses on the
    /// air in front. Both make waves that go one way only, and for those the pressure follows from the speed.
    /// </summary>
    static (double Speed, double Way) Exact(Gas behind, Gas still, double time)
    {
        double over = behind.Pressure - still.Pressure, bounced = 2 * over * (7 * still.Pressure + 4 * over) / (7 * still.Pressure + over) + still.Pressure;
        double ratio = bounced / behind.Pressure, dense = behind.Density * ((G + 1) * ratio + G - 1) / ((G - 1) * ratio + G + 1);
        double sound = Math.Sqrt(G * bounced / dense), power = 2 * G / (G - 1), speed = 0, way = 0;
        const int Steps = 2000;
        for (int n = 0; n < Steps; n++)
        {
            double half = speed + Gain(speed) * time / Steps / 2;
            way += half * time / Steps;
            speed += Gain(half) * time / Steps;
        }
        return (speed, way);

        double Gain(double v) => (bounced * Math.Pow(1 - (G - 1) / 2 * v / sound, power) - still.Pressure * Math.Pow(1 + (G - 1) / 2 * v / still.Sound, power)) / (Stuff.Density * Thick);
    }
}
