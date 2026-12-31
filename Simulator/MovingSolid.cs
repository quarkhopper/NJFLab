namespace NJFLab.Simulator;

/// <summary>Moves some points in one direction in a given way, no matter how hard they pull back.</summary>
public sealed class Grip(int axis, Func<double, double> speed)
{
    public int Axis => axis;
    /// <summary>In m/s, at a time.</summary>
    public Func<double, double> Speed => speed;
    /// <summary>How hard it has to pull to do that, in N.</summary>
    public double Force { get; internal set; }
}

/// <summary>
/// A solid that moves, and can crack. Each step follows from the one before (leapfrog). The energy adds
/// up exactly for that, so when it doesn't there's a mistake, or the step is too long.
/// </summary>
public sealed class MovingSolid
{
    readonly ElasticSolid solid;
    readonly Cracks? cracks;
    readonly double density;
    readonly List<Vec3> points;
    double[] moved, speeds, forces, masses; // speeds are half a step behind
    byte[] held;                            // for x, y and z of each point: which grip has it, or 0
    readonly List<Grip> grips = [];
    double waiting; // work of the grips in the second half of the last step

    public double Time { get; private set; }
    public double Step { get; }
    /// <summary>Energy in J: put in by the grips, in the movement, in bent and stretched material, and in cracks.</summary>
    public double Work { get; private set; }
    public double Moving { get; private set; }
    public double Stretched { get; private set; }
    public double Cracked => cracks?.Energy ?? 0;
    public int Pieces => cracks?.Pieces() ?? 1;
    public int Opened => cracks?.Opened ?? 0;
    public int Tetrahedra => solid.Mesh.Count;

    /// <param name="strength">Leave it out for a solid that can't crack.</param>
    public MovingSolid(TetMesh mesh, Material material, double stepSafety, Func<Vec3, double>? strength = null)
    {
        solid = new(mesh, material);
        density = material.Density;
        Step = stepSafety * solid.LongestStep(density);
        points = [.. mesh.Points];
        int size = points.Count * 3;
        (moved, speeds, forces, masses, held) = (new double[size], new double[size], new double[size], new double[points.Count], new byte[size]);
        if (strength != null) cracks = new(solid, material, strength);
        Weigh();
    }

    void Weigh()
    {
        Array.Clear(masses);
        for (int s = 0; s < solid.Tets.Length; s++) masses[solid.Tets[s]] += ElasticSolid.MassPart(s % 10) * density * solid.Volume(s / 10);
    }

    public void Hold(Grip grip, Func<Vec3, bool> which)
    {
        grips.Add(grip);
        for (int p = 0; p < points.Count; p++)
            if (which(points[p])) held[p * 3 + grip.Axis] = (byte)grips.Count;
    }

    /// <summary>Sets how everything moves at the start.</summary>
    public void Push(Func<Vec3, Vec3> speed)
    {
        for (int p = 0; p < points.Count; p++)
        {
            Vec3 v = speed(points[p]);
            (speeds[p * 3], speeds[p * 3 + 1], speeds[p * 3 + 2]) = (v.X, v.Y, v.Z);
        }
    }

    public void Advance()
    {
        Stretched = solid.StretchTets(moved);
        if (cracks != null)
        {
            int before = points.Count;
            if (cracks.Spread(Copy) && points.Count > before)
            {
                solid.FindSlots(points.Count);
                Weigh();
            }
            cracks.Hold(moved, Step);
        }
        solid.AddUp(forces);

        var pulls = new double[grips.Count];
        double next = Time + Step / 2;
        double[] goals = [.. grips.Select(g => g.Speed(next))];
        Work += waiting;
        waiting = 0;
        for (int i = 0; i < points.Count * 3; i++)
        {
            if (held[i] == 0) continue;
            int g = held[i] - 1;
            double pull = masses[i / 3] * (goals[g] - speeds[i]) / Step + forces[i];
            pulls[g] += pull;
            if (Time > 0) Work += pull * speeds[i] * Step / 2;
            waiting += pull * goals[g] * Step / 2;
        }
        for (int g = 0; g < pulls.Length; g++) grips[g].Force = pulls[g];

        Moving = ElasticSolid.SumChunks(points.Count * 3, (from, to) =>
        {
            double sum = 0;
            for (int i = from; i < to; i++)
            {
                double speed = held[i] > 0 ? goals[held[i] - 1] : speeds[i] - Step * forces[i] / masses[i / 3];
                sum += masses[i / 3] * speed * speeds[i] / 2;
                speeds[i] = speed;
                moved[i] += Step * speed;
            }
            return sum;
        });
        if (!double.IsFinite(Moving)) throw new InvalidOperationException($"The solid flew apart at {Dials.Text(Time)} s: the time step isn't stable");
        Time += Step;
    }

    int Copy(int point)
    {
        int made = points.Count;
        if (made == masses.Length)
        {
            int room = made * 3 / 2 + 16;
            Array.Resize(ref masses, room);
            Array.Resize(ref moved, room * 3);
            Array.Resize(ref speeds, room * 3);
            Array.Resize(ref forces, room * 3);
            Array.Resize(ref held, room * 3);
        }
        points.Add(points[point]);
        for (int x = 0; x < 3; x++)
        {
            moved[made * 3 + x] = moved[point * 3 + x];
            speeds[made * 3 + x] = speeds[point * 3 + x];
            held[made * 3 + x] = held[point * 3 + x];
        }
        return made;
    }

    /// <summary>
    /// Measures the average speed along an axis of all points in a place, in m/s. It's half a step behind
    /// <see cref="Time"/>. The points are never exactly around the place that was asked for, so it also tells where they are.
    /// </summary>
    public (Vec3 Place, Func<double> Speed) SpeedAt(int axis, Func<Vec3, bool> which)
    {
        int[] there = [.. Enumerable.Range(0, points.Count).Where(p => which(points[p]))];
        if (there.Length == 0) throw new InvalidOperationException("There are no points where the speed is measured");
        return (there.Aggregate(new Vec3(), (sum, p) => sum + points[p]) * (1.0 / there.Length), () => there.Average(p => speeds[p * 3 + axis]));
    }

    public Frame Frame() => new(Time,
        [.. points.SelectMany((p, i) => new[] { (float)(p.X + moved[i * 3]), (float)(p.Y + moved[i * 3 + 1]), (float)(p.Z + moved[i * 3 + 2]) })],
        [.. Enumerable.Range(0, solid.Tets.Length).Where(s => s % 10 < 4).Select(s => solid.Tets[s])]);

    /// <summary>The edges of the tetrahedra on the front (z = 0), with all movement made larger so it can be seen.</summary>
    public Picture SideView(string moment, double larger)
    {
        var lines = new List<(double, double)[]>();
        var seen = new HashSet<int>();
        for (int t = 0; t < Tetrahedra; t++)
            for (int m = 0; m < 6; m++)
            {
                int a = solid.Tets[t * 10 + TetMesh.Edges[m].A], b = solid.Tets[t * 10 + TetMesh.Edges[m].B], middle = solid.Tets[t * 10 + 4 + m];
                if (points[a].Z == 0 && points[b].Z == 0 && seen.Add(middle)) lines.Add([At(a), At(middle), At(b)]);
            }
        return new(moment, lines);

        (double, double) At(int p) => (points[p].X + larger * moved[p * 3], points[p].Y + larger * moved[p * 3 + 1]);
    }
}
