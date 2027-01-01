namespace NJFLab.Simulator;

/// <summary>Test 6: a shock bounces off a stiff wall, and presses on it a lot harder than it did on its way.</summary>
public sealed class BounceScene : IScene
{
    const double Length = 2, Start = 0.5, Over = 5e5, G = Gas.Gamma;

    public string Name => "bounce";
    public string What => $"A shock of {Over / 1000} kPa above still air goes through a tube, and bounces off the wall at the end";
    public IReadOnlySet<string> Uses { get; } = new HashSet<string> { "airCell", "graphics", "stepSafety", "duration" };
    public Dials Standard { get; } = new(("airCell", 0.02), ("duration", 0.003));

    public RunResult Run(Dials dials, Action<Frame>? save = null)
    {
        Gas still = Gas.Still, behind = Behind(still, Over);
        // The exact answer: the bounced shock has to stop the air again
        double bounced = 2 * Over * (7 * still.Pressure + 4 * Over) / (7 * still.Pressure + Over) + still.Pressure;
        double ratio = bounced / behind.Pressure, dense = ((G + 1) * ratio + G - 1) / ((G - 1) * ratio + G + 1);
        double back = behind.Speed.X / (dense - 1);

        int cells = (int)Math.Round(Length / dials.AirCell);
        var air = new Air(cells, 1, 1, Length / cells, [Edge.Open, Edge.Wall, Edge.Wall], [Edge.Wall, Edge.Wall, Edge.Wall]) { OnGraphics = dials.OnGraphics };
        air.Fill((x, y, z) => air.Middle(x, y, z).X < Start ? behind : still);
        var (moving0, heat0) = air.Energy();
        var wall = new List<(double Time, double Pressure)>();
        while (air.Time < dials.Duration)
        {
            air.Advance(dials.StepSafety, dials.Duration);
            wall.Add((air.Time, air.PressuresAt([air.Middle(cells - 1, 0, 0)])[0]));
        }

        double half = (behind.Pressure + bounced) / 2;
        int hit = wall.FindIndex(w => w.Pressure > half);
        int front = Enumerable.Range(0, cells).First(i => air[i, 0, 0].Pressure > half);
        if (hit < 1 || front == 0) throw new ArgumentException("The shock has to have bounced, and not be back at the start. Change duration");
        double time = wall[hit - 1].Time + (wall[hit].Time - wall[hit - 1].Time) * (half - wall[hit - 1].Pressure) / (wall[hit].Pressure - wall[hit - 1].Pressure);
        double a = air[front - 1, 0, 0].Pressure, b = air[front, 0, 0].Pressure;
        double place = air.Middle(front - 1, 0, 0).X + (half - a) / (b - a) * air.Cell;
        var (moving, heat) = air.Energy();
        return new(
            [
                new("Pressure on the wall", "kPa", (wall[^1].Pressure - still.Pressure) / 1000, (bounced - still.Pressure) / 1000, Enough: 2e-3),
                new("Speed of the bounced shock", "m/s", (Length - place) / (air.Time - time), back, Enough: 2e-3),
                new("Cells", "", cells, Settles: false),
                new("Steps", "", air.Steps, Settles: false),
            ],
            moving0 + heat0 - air.Left, [("Movement", moving), ("Heat", heat)],
            [new($"Pressure on the wall during {dials.Duration * 1000} ms", [[.. wall.Select(w => (w.Time / dials.Duration, 0.4 * w.Pressure / bounced))]])],
            [$"The air behind the shock keeps coming in on the left. That's {Dials.Text(-air.Left / (moving0 + heat0) * 100)}% on top of the energy that was there at the start, and counts as energy that went in."]);
    }

    /// <summary>The air right behind a shock that goes in to still air.</summary>
    internal static Gas Behind(Gas still, double over)
    {
        double ratio = over / still.Pressure + 1, dense = ((G + 1) * ratio + G - 1) / ((G - 1) * ratio + G + 1);
        double shock = still.Sound * Math.Sqrt(1 + (G + 1) / (2 * G) * (ratio - 1));
        return new(still.Density * dense, new(shock * (1 - 1 / dense), 0, 0), still.Pressure + over);
    }
}
