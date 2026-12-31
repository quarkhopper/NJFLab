namespace NJFLab.Simulator;

/// <summary>Test 2: a knock travels through a bar at the speed of sound of the material.</summary>
public sealed class KnockScene : IScene
{
    // The knock is a lot longer than the bar is thick, or it wouldn't stay in one shape on its way
    const double Length = 4, Thick = 0.05, KnockLength = 0.6, KnockSpeed = 0.1, First = 1, Second = 3;
    static readonly Material Stuff = Material.Concrete;
    static double Sound => Math.Sqrt(Stuff.Stiffness / Stuff.Density);

    public string Name => "knock";
    public string What => $"A loose concrete bar of {Length} m long and {Thick} x {Thick} m thick gets a knock on the left end, and the time it takes from about {First} to about {Second} m is measured";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "solidSize", "stepSafety", "duration", "framesPerSecond", "slice", "seed" };
    public Dials Standard { get; } = new(("solidSize", 0.05), ("duration", 0.0012), ("framesPerSecond", 25000));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        double width = dials.Slice > 0 ? Math.Min(dials.Slice, Thick) : Thick, takes = KnockLength / Sound;
        var solid = new MovingSolid(TetMesh.Block(new(Length, Thick, width), dials.SolidSize, dials.Seed), Stuff, dials.StepSafety);
        solid.Hold(new(0, t => t < takes ? KnockSpeed * Math.Pow(Math.Sin(Math.PI * t / takes), 2) : 0), p => p.X == 0);

        double around = 0.75 * dials.SolidSize;
        var measure = new[] { First, Second }.Select(x => solid.SpeedAt(0, p => Math.Abs(p.X - x) < around)).ToArray();
        var stations = measure.Select(m => new Station(m.Place.X)).ToArray();

        var frames = new FrameClock(dials, save);
        double off = 0;
        while (solid.Time < dials.Duration)
        {
            frames.Tick(solid);
            solid.Advance();
            for (int s = 0; s < 2; s++) stations[s].Add(solid.Time - solid.Step / 2, measure[s].Speed());
            if (solid.Work > 0) off = Math.Max(off, Math.Abs(solid.Moving + solid.Stretched - solid.Work));
        }

        double speed = (stations[1].X - stations[0].X) / (stations[1].Arrival() - stations[0].Arrival());
        return new(
            [
                new("Speed of the knock", "m/s", speed, Sound),
                new("Energy that arrives", "%", 100 * stations[1].Squared / (KnockSpeed * KnockSpeed * takes * 3 / 8), 100),
                new("Ripples behind it", "%", 100 * stations[1].Ripples(takes) / KnockSpeed, 0),
                new("Tetrahedra", "", solid.Tetrahedra, Settles: false),
                new("Time step", "µs", solid.Step * 1e6, Settles: false),
            ],
            solid.Work, [("Movement", solid.Moving), ("Stretched material", solid.Stretched)],
            [Passing(stations)],
            [
                $"The speed of sound here is that of a thin bar, that can get thicker while it's pressed: the root of E / density. Sound inside of a large block is {Dials.Text(100 * (Math.Sqrt((Stuff.Lambda + 2 * Stuff.Shear) / Stuff.Density) / Sound - 1))}% faster.",
                "A knock that isn't endlessly long goes a tiny bit slower than that and changes its shape a bit, in reality too.",
                "The ripples behind it come from the tetrahedra: a knock has to be a good deal longer than those are.",
                $"At the worst moment, {Dials.Text(off / solid.Work * 100)}% of the energy was missing or too much.",
            ]);
    }

    static Picture Passing(Station[] stations)
    {
        double last = stations[1].Seen[^1].Time;
        return new($"Speed of the bar while the knock passes at {First} m and at {Second} m, over {last * 1000:0.0} ms",
            [.. stations.Select(s => s.Seen.Select(v => (v.Time / last, 0.2 * v.Speed / KnockSpeed)).ToArray())]);
    }

    /// <summary>A place where the speed is written down.</summary>
    sealed class Station(double x)
    {
        public double X => x;
        public List<(double Time, double Speed)> Seen { get; } = [];
        public double Highest => Seen.Max(s => s.Speed);
        public void Add(double time, double speed) => Seen.Add((time, speed));

        /// <summary>The speed squared, added up over time. The energy that passes goes with that.</summary>
        public double Squared => Seen.Zip(Seen.Skip(1), (a, b) => (b.Time - a.Time) * (a.Speed * a.Speed + b.Speed * b.Speed) / 2).Sum();

        /// <summary>The highest speed right after the knock, when it should be still again.</summary>
        public double Ripples(double takes)
        {
            double top = Seen.MaxBy(s => s.Speed).Time;
            return Seen.Where(s => s.Time > top + 0.6 * takes && s.Time < top + takes).Max(s => Math.Abs(s.Speed));
        }

        /// <summary>When it was halfway to its highest speed.</summary>
        public double Arrival()
        {
            double half = Highest / 2;
            if (Highest < 0.5 * KnockSpeed || Seen[^1].Speed > half) throw new InvalidOperationException("The knock didn't pass in this time. Make duration longer");
            int n = Seen.FindIndex(s => s.Speed >= half);
            var (a, b) = (Seen[n - 1], Seen[n]);
            return a.Time + (b.Time - a.Time) * (half - a.Speed) / (b.Speed - a.Speed);
        }
    }
}
