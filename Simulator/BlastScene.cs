namespace NJFLab.Simulator;

/// <summary>Test 5: a bomb in the open, compared to blasts that were measured.</summary>
public sealed class BlastScene : IScene
{
    const double Kilos = 100; // of TNT
    const double Reach = 16;  // m
    static readonly double Scale = Math.Cbrt(Kilos), Radius = Bomb.Radius(Kilos);
    static readonly double[] Distances = [Scale, 2 * Scale, 3 * Scale];

    public string Name => "blast";
    public string What => $"{Kilos} kg of TNT goes off in the open, far from the ground. The pressure is measured at {string.Join(", ", Distances.Select(d => $"{d:0.0}"))} m";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "graphics", "stepSafety", "duration", "slice" };
    public Dials Standard { get; } = new(("airCell", 0.4), ("graphics", 1), ("duration", 0.022));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        // It's the same on all sides, so one eighth of it between three mirrors is enough. The slice is a
        // round one: a flat slice would be a long bar of explosives, and that's a different blast
        bool round = dials.Slice > 0;
        int cells = (int)Math.Round(Reach / dials.AirCell), copies = round ? 2 : 8;
        var air = new Air(cells, cells, round ? 1 : cells, Reach / cells, [Edge.Wall, Edge.Wall, Edge.Wall], [Edge.Open, Edge.Open, round ? Edge.Wall : Edge.Open], round, fuel: Fuel.Tnt) { Lifts = false, OnGraphics = dials.OnGraphics && !round };
        var (_, heat0) = air.Energy();
        Bomb.Put(air, default, Kilos, copies);

        double d2 = Math.Sqrt(0.5), d3 = Math.Sqrt(1.0 / 3);
        Vec3[] ways = round ? [new(1, 0, 0), new(0, 1, 0), new(d2, d2, 0)] : [new(1, 0, 0), new(d2, d2, 0), new(d3, d3, d3)];
        var seen = Distances.Select(_ => ways.Select(_ => new List<(double Time, double Over)> { (0, 0) }).ToArray()).ToArray();
        var places = Distances.SelectMany(d => ways.Select(w => w * d)).ToArray();
        var pictures = new List<Picture>();
        (double Part, double Top)[] moments = [(0.1, 1000), (0.4, 200), (1, 80)];
        foreach (var (part, top) in moments)
        {
            double until = part * dials.Duration;
            while (air.Time < until)
            {
                air.Advance(dials.StepSafety, until);
                var found = air.PressuresAt(places);
                for (int n = 0; n < places.Length; n++) seen[n / ways.Length][n % ways.Length].Add((air.Time, found[n] - Gas.Still.Pressure));
            }
            pictures.Add(Look(air, until, top));
        }

        var numbers = new List<Number>();
        double near = 0, far = 0;
        for (int d = 0; d < Distances.Length; d++)
        {
            var highest = seen[d].Select(s => s.Max(v => v.Over)).ToArray();
            if (seen[d].Any(s => s.MaxBy(v => v.Over).Time >= 0.999 * dials.Duration)) throw new ArgumentException("The blast didn't get to all places in this time. Make duration longer");
            var (pressure, time) = Measured(Distances[d]);
            numbers.Add(new($"Pressure at {Distances[d]:0.0} m", "kPa", highest.Average() / 1000, pressure / 1000, Enough: 0.15));
            numbers.Add(new($"Arrival at {Distances[d]:0.0} m", "ms", 1000 * seen[d].Average(Arrival), 1000 * time, Enough: 0.05));
            if (d == 0) near = Spread(highest); else far = Spread(highest);
        }
        numbers.Add(new($"Difference between directions at {Distances[^1]:0.0} m", "%", 100 * far, 0));
        numbers.Add(new("Burned afterwards", "%", 100 * copies * air.Burned / Kilos, Enough: 0.1));
        numbers.Add(new("Cells", "", (double)air.Wide * air.High * air.Deep, Settles: false));
        numbers.Add(new("Steps", "", air.Steps, Settles: false));

        var (moving, heat) = air.Energy();
        return new(numbers, Kilos * Bomb.EnergyPerKilo + copies * air.BurnedHeat, [("Glow", copies * air.Glowed), ("Movement", copies * moving), ("Heat", copies * (heat - heat0)), ("Left the scene", copies * air.Left)],
            [Lines(air), .. pictures],
            [
                "Here 'exact' is measured: the curves of Kingery and Bulmash for a blast far from the ground, in the version of Jeon, Lee and Han (2016) that's within 1% of those. Within 15% for the pressure and 5% for the time counts as good.",
                $"The bomb is a ball of hot gas with the size ({2 * Radius * 100:0} cm across), the mass and the energy of the TNT. What's left of it keeps burning where it mixes with air. That helps the pressure further away, but at 10 cm cells it's still about 10% below the measured one at 13.9 m.",
                "A shock is about two cells thick, and right behind it the pressure drops fast. So with large cells the top is cut off, and the highest pressure is too low.",
                $"At {Distances[0]:0.0} m the pressure differs {Dials.Text(100 * near)}% between directions. The bomb is {2 * Radius / air.Cell:0.0} cells across, and with only a few it isn't round.",
                round ? "This is a round slice, so the thickness of the slice doesn't matter." : "This is one eighth of the blast between three mirrors.",
            ]);
    }

    static double Spread(double[] values) => (values.Max() - values.Min()) / values.Average();

    /// <summary>When it was halfway to the highest pressure. That's the middle of the shock.</summary>
    static double Arrival(List<(double Time, double Over)> seen)
    {
        double half = seen.Max(s => s.Over) / 2;
        int n = seen.FindIndex(s => s.Over > half);
        var (a, b) = (seen[n - 1], seen[n]);
        return a.Time + (b.Time - a.Time) * (half - a.Over) / (b.Over - a.Over);
    }

    /// <summary>
    /// Highest pressure above still air (Pa) and time of arrival (s), as measured for TNT far from the ground.
    /// Tables 1 and 5 of Jeon, Lee and Han, doi.org/10.9712/KASS.2016.16.4.117, for 0.71 to 10 m/kg^(1/3).
    /// </summary>
    internal static (double Pressure, double Time) Measured(double distance)
    {
        double z = distance / Scale;
        if (z is < 0.71 or > 10) throw new ArgumentOutOfRangeException(nameof(distance));
        return (1e6 * Curve(-0.028310, -2.2324, -0.43379, 1.1615, -0.42023), 1e-3 * Scale * Curve(-0.27471, 1.8687, 0.19437, -0.67341, 0.24074));

        double Curve(double a, double b, double c, double d, double e)
        {
            double l = Math.Log10(z);
            return Math.Pow(10, a + l * (b + l * (c + l * (d + l * e))));
        }
    }

    static Picture Lines(Air air)
    {
        var line = Enumerable.Range(0, air.Wide).Select(x => (air.Middle(x, 0, 0).X, (air[x, 0, 0].Pressure - Gas.Still.Pressure) / 1000 / 15)).ToArray();
        return new($"Pressure against distance at the end, up to {Reach} m", [line]);
    }

    static Picture Look(Air air, double time, double top) =>
        new($"After {time * 1000:0.0} ms, {Reach} x {Reach} m with the bomb in the lower left", [], new(air.Wide, air.High,
            [.. Enumerable.Range(0, air.Wide * air.High).Select(i => (float)Math.Clamp((air[i % air.Wide, i / air.Wide, 0].Pressure - Gas.Still.Pressure) / 1000 / top, 0, 1))],
            $"dark is {top} kPa above still air, or more"));
}
