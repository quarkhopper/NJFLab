namespace NJFLab.Simulator;

/// <summary>
/// Sound that goes slower than it really does, once the shock wave is gone. The steps have to follow sound, and that
/// goes about 50 times faster than a fire moves by then. What moves the fire is the difference in density, and how
/// much burning makes the air expand. Both stay the same when all heat and the pressure of still air get just as many
/// times smaller. Only sound notices, because that gets slower by the root of it.
///
/// So the air keeps its heat divided by <see cref="slow"/>, and everything that reads or changes heat counts with
/// that. It's an optimization: sound, and wind that's nearly as fast, aren't right anymore.
/// </summary>
public sealed partial class Air
{
    const double ShockGone = 0.02;  // the pressure is nowhere further off than this part
    const double Doubling = 0.01;   // s. Faster than this, slowing down makes wind by itself

    double slow = 1, setAside, wind, pressureOff, lastSlow = -1;

    /// <summary>Which part of the speed of sound in cold air the wind may have. 0 is real sound.</summary>
    public double SlowSound { get; init; }
    /// <summary>How many times slower sound goes now.</summary>
    public double Slower => Math.Sqrt(slow);

    /// <summary>Gives back if anything changed.</summary>
    bool SlowDown()
    {
        if (Walls is { Fixed: false }) throw new InvalidOperationException("Slower sound doesn't work with walls that move yet");
        if (lastSlow < 0)
        {
            if (pressureOff > ShockGone) return false;
            lastSlow = Time;
        }
        double times = Math.Max(1, SlowSound * Gas.Still.Sound / Math.Max(wind, 1));
        double next = Math.Min(times * times, slow * Math.Pow(2, (Time - lastSlow) / Doubling));
        if (Math.Abs(next / slow - 1) < 0.02) return false;
        double part = slow / next;
        foreach (var a in Grids()) a.Divide(part, next);
        lastSlow = Time;
        return true;
    }

    /// <summary>What's taken out is remembered, so the energy still adds up.</summary>
    void Divide(double part, double by)
    {
        if (OnGraphics) { DivideOnCard(part, by); return; }
        setAside += ElasticSolid.SumChunks(count, (from, to) =>
        {
            double sum = 0;
            for (int i = from; i < to; i++)
            {
                double less = (now[4][i] - Moving(i, now[0][i])) * (1 - part);
                now[4][i] -= less;
                if (!Skip(i)) sum += less * Room(i % Wide);
            }
            return sum;
        });
        slow = by;
    }
}