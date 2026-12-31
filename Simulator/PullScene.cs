namespace NJFLab.Simulator;

/// <summary>Test 3: a block that's pulled breaks at its strength, and that takes the right energy.</summary>
/// <param name="stronger">How much stronger it is away from the weakest place. At 0 it can break anywhere, and starts to nearly everywhere.</param>
public sealed class PullScene(double stronger = 0.05) : IScene
{
    // Short enough that the crack opens calmly. A longer one has more energy in it than the crack can take, and snaps
    const double Length = 0.3, Thick = 0.1, Weakest = 0.17, Over = 0.05;
    static readonly Material Stuff = Material.Concrete;

    public string Name => "pull";
    public string What => $"A concrete block of {Length} x {Thick} x {Thick} m is slowly pulled apart. It's weakest at {Weakest} m, and {stronger * 100}% stronger from {Over} m away from there";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "solidSize", "stepSafety", "duration", "framesPerSecond", "slice", "seed" };
    public Dials Standard { get; } = new(("duration", 0.02), ("framesPerSecond", 2500));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        double width = dials.Slice > 0 ? Math.Min(dials.Slice, Thick) : Thick, area = Thick * width;
        double far = 1.5 * (Stuff.CrackOpening + Stuff.Strength / Stuff.Stiffness * Length), speed = far / dials.Duration;
        // The tetrahedra lean over, so there are no flat rows of them that happen to be just where the crack has to go
        var solid = new MovingSolid(TetMesh.Block(new(Length, Thick, width), dials.SolidSize, dials.Seed, lean: 0.5), Stuff, dials.StepSafety,
            p => 1 + stronger * Math.Min(1, Math.Abs(p.X - Weakest) / Over));
        var pull = new Grip(0, _ => speed);
        solid.Hold(new(0, _ => 0), p => p.X == 0);
        solid.Hold(pull, p => p.X == Length);
        solid.Push(p => new(speed * p.X / Length, 0, 0)); // already on its way, or it starts with a knock
        double start = -1, highest = 0, off = 0;
        var curve = new List<(double, double)> { (0, 0) };
        var moments = new List<Picture>();
        var frames = new FrameClock(dials, save);
        while (solid.Time < dials.Duration)
        {
            frames.Tick(solid);
            solid.Advance();
            double now = solid.Moving + solid.Stretched + solid.Cracked;
            if (start < 0) start = now;
            double stress = pull.Force / area, part = solid.Time / dials.Duration;
            highest = Math.Max(highest, stress);
            off = Math.Max(off, Math.Abs(now - start - solid.Work));
            curve.Add((part, 0.4 * stress / Stuff.Strength));
            if (moments.Count < 3 && part >= new[] { 0.25, 0.6, 0.999 }[moments.Count])
                moments.Add(solid.SideView($"After {Dials.Text(100 * Math.Round(part, 2))}% of the pull, movement drawn 400 times larger", 400));
        }

        return new(
            [
                new("Strength", "MPa", highest / 1e6, Stuff.Strength / 1e6, Enough: 0.015),
                new("Energy of the crack", "J/m2", solid.Cracked / area, Stuff.CrackEnergy, Enough: 0.03),
                new("Pieces", "", solid.Pieces, 2, Settles: false),
                new("Tetrahedra", "", solid.Tetrahedra, Settles: false),
                new("Sides that let go", "", solid.Opened, Settles: false),
                new("Time step", "µs", solid.Step * 1e6, Settles: false),
            ],
            solid.Work + start, [("The crack", solid.Cracked), ("Movement", solid.Moving), ("Stretched material", solid.Stretched)],
            [new("Force (up) against how far it's pulled (right)", [[.. curve]]), .. moments],
            [
                $"The zone where a crack forms is about {Dials.Text(Stuff.Stiffness * Stuff.CrackEnergy / Stuff.Strength / Stuff.Strength)} m long in this concrete. The tetrahedra have to be a good deal smaller than that, and here they are.",
                "It's pulled in a limited time, and the pull still goes up a bit while the crack gets going. A longer duration brings the strength closer to the exact one.",
                "The crack finds its way between the tetrahedra by chance, so its energy differs by a few percent from one seed to another.",
                $"At the worst moment, {Dials.Text(100 * off / solid.Work)}% of the energy was missing or too much.",
            ]);
    }
}
