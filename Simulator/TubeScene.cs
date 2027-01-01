namespace NJFLab.Simulator;

/// <summary>Test 4: the shock tube of Sod. A sheet between high and low pressure disappears, and that has an exact answer.</summary>
public sealed class TubeScene : IScene
{
    const double Length = 1, Sheet = 0.5;
    static readonly Gas Full = new(1, default, 1e5), Thin = new(0.125, default, 1e4);

    public string Name => "tube";
    public string What => $"A closed tube of {Length} m, with 1 bar on the left of a sheet and 0.1 bar on the right. The sheet disappears";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "graphics", "stepSafety", "duration" };
    public Dials Standard { get; } = new(("airCell", 0.01), ("duration", 0.0006));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        int cells = (int)Math.Round(Length / dials.AirCell);
        var air = new Air(cells, 1, 1, Length / cells, [Edge.Wall, Edge.Wall, Edge.Wall], [Edge.Wall, Edge.Wall, Edge.Wall]) { OnGraphics = dials.OnGraphics };
        air.Fill((x, y, z) => air.Middle(x, y, z).X < Sheet ? Full : Thin);
        var (moving0, heat0) = air.Energy();
        while (air.Time < dials.Duration) air.Advance(dials.StepSafety, dials.Duration);

        var exact = new Sod(Full, Thin);
        if (Sheet + exact.Shock * air.Time > Length || Sheet - Full.Sound * air.Time < 0) throw new ArgumentException("The exact answer is only for before it reaches the ends. Make duration shorter");
        var middles = Enumerable.Range(0, cells).Select(x => air.Middle(x, 0, 0).X).ToArray();
        double off = middles.Select((x, i) => Math.Abs(air[i, 0, 0].Density - exact.Density((x - Sheet) / air.Time))).Average();
        // The shock is where the pressure is halfway
        double half = (exact.Pressure + Thin.Pressure) / 2;
        int at = Enumerable.Range(0, cells).Last(i => air[i, 0, 0].Pressure > half);
        double a = air[at, 0, 0].Pressure, b = air[at + 1, 0, 0].Pressure;
        double shock = (middles[at] + (a - half) / (a - b) * air.Cell - Sheet) / air.Time;
        var (moving, heat) = air.Energy();
        return new(
            [
                new("Speed of the shock", "m/s", shock, exact.Shock, Enough: 2e-3),
                new("Pressure behind it", "kPa", air.PressureAt(new(Sheet + 0.95 * exact.Speed * air.Time, 0, 0)) / 1000, exact.Pressure / 1000),
                new("Average difference in density", "%", 100 * off / Full.Density, 0),
                new("Cells", "", cells, Settles: false),
                new("Steps", "", air.Steps, Settles: false),
            ],
            moving0 + heat0, [("Movement", moving), ("Heat", heat)],
            [new("Density along the tube at the end, and the exact one",
                [
                    [.. middles.Select((x, i) => (x, 0.35 * air[i, 0, 0].Density))],
                    [.. Enumerable.Range(0, 1001).Select(i => i / 1000.0 * Length).Select(x => (x, 0.35 * exact.Density((x - Sheet) / air.Time)))],
                ])],
            ["The two steps in the density are the shock, on the right, and the place where the air from both sides meets. That second one gets smeared out more, because nothing makes it sharp again."]);
    }

    /// <summary>The exact answer: a fan of thinning air to the left, and a shock to the right.</summary>
    sealed class Sod
    {
        const double G = Gas.Gamma;
        readonly Gas left, right;
        public double Pressure { get; }
        public double Speed { get; }
        public double Shock { get; }

        public Sod(Gas left, Gas right)
        {
            (this.left, this.right) = (left, right);
            double low = right.Pressure, high = left.Pressure;
            for (int i = 0; i < 100; i++)
            {
                double p = (low + high) / 2;
                if (Fan(p) > Shocked(p)) low = p; else high = p;
            }
            Pressure = low;
            Speed = Fan(low);
            Shock = right.Sound * Math.Sqrt((G + 1) / (2 * G) * low / right.Pressure + (G - 1) / (2 * G));
        }

        // How fast the air in the middle goes, seen from both sides. At the right pressure that's the same
        double Fan(double p) => 2 * left.Sound / (G - 1) * (1 - Math.Pow(p / left.Pressure, (G - 1) / (2 * G)));
        double Shocked(double p) => (p - right.Pressure) * Math.Sqrt(2 / ((G + 1) * right.Density) / (p + (G - 1) / (G + 1) * right.Pressure));

        /// <summary>At a place that's this many meters from the sheet for each second that passed.</summary>
        public double Density(double speed)
        {
            double part = (G - 1) / (G + 1), ratio = Pressure / right.Pressure;
            double behind = left.Density * Math.Pow(Pressure / left.Pressure, 1 / G);
            if (speed < -left.Sound) return left.Density;
            if (speed < Speed - Math.Sqrt(G * Pressure / behind)) return left.Density * Math.Pow(2 / (G + 1) - part * speed / left.Sound, 2 / (G - 1));
            if (speed < Speed) return behind;
            return speed < Shock ? right.Density * (ratio + part) / (part * ratio + 1) : right.Density;
        }
    }
}
