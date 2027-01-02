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
    double waiting, waitingLoad; // work of the grips and the load in the second half of the last step
    readonly double[] load;      // for each place in each tetrahedron, in N
    readonly bool[] loaded;
    readonly List<int> loadedTets = [], loadedPoints = [], heldPlaces = [];
    double[] outside;            // the load again, now added up for each point
    bool[] isLoaded = [];
    bool newLoad;

    public double Time { get; private set; }
    public double Step { get; }
    /// <summary>Energy in J: put in by the grips, in the movement, in bent and stretched material, and in cracks.</summary>
    public double Work { get; private set; }
    /// <summary>Energy in J that the load put in.</summary>
    public double LoadWork { get; private set; }
    public double Moving { get; private set; }
    public double Stretched { get; private set; }
    public double Cracked => cracks?.Energy ?? 0;
    public double CracksExpected => cracks?.Expected ?? 0;
    public double Crushed => solid.Crushed;
    public int Pieces => PieceOf().Distinct().Count();
    /// <summary>For each tetrahedron, one tetrahedron that's the same for the whole piece it's in.</summary>
    public int[] PieceOf() => cracks?.PieceOf() ?? new int[Tetrahedra];
    public int Opened => cracks?.Opened ?? 0;
    public int Tetrahedra => solid.Mesh.Count;

    /// <param name="strength">Leave it out for a solid that can't crack.</param>
    public MovingSolid(TetMesh mesh, Material material, double stepSafety, Func<Vec3, double>? strength = null)
    {
        solid = new(mesh, material, turns: true);
        density = material.Density;
        load = new double[mesh.Count * 30];
        loaded = new bool[mesh.Count];
        Step = stepSafety * solid.LongestStep(density);
        points = [.. mesh.Points];
        int size = points.Count * 3;
        (moved, speeds, forces, masses, held) = (new double[size], new double[size], new double[size], new double[points.Count], new byte[size]);
        if (strength != null) cracks = new(solid, material, strength);
        for (int p = 0; p < points.Count; p++) masses[p] = solid.MassOf(p, density);
        outside = new double[size];
    }

    public void Hold(Grip grip, Func<Vec3, bool> which)
    {
        grips.Add(grip);
        for (int p = 0; p < points.Count; p++)
        {
            if (!which(points[p])) continue;
            if (held[p * 3 + grip.Axis] == 0) heldPlaces.Add(p * 3 + grip.Axis);
            held[p * 3 + grip.Axis] = (byte)grips.Count;
        }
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
            cracks.Spread(Copy, place => points[solid.Tets[place]] + Of(moved, solid.Tets[place]));
            foreach (int p in cracks.Divided) masses[p] = solid.MassOf(p, density);
            if (!newLoad && loadedPoints.Count > 0)
            {
                if (isLoaded.Length < masses.Length) Array.Resize(ref isLoaded, masses.Length);
                foreach (int p in cracks.Divided) SetLoad(p, solid.SumAt(p, load));
            }
            cracks.Hold(points, moved, Step);
        }
        solid.AddUp(forces);
        if (newLoad) AddUpLoad();
        LoadWork += waitingLoad + WorkOfLoad();
        foreach (int p in loadedPoints)
            for (int x = p * 3; x < p * 3 + 3; x++) forces[x] -= outside[x];

        var pulls = new double[grips.Count];
        double next = Time + Step / 2;
        double[] goals = [.. grips.Select(g => g.Speed(next))];
        Work += waiting;
        waiting = 0;
        foreach (int i in heldPlaces)
        {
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
        waitingLoad = WorkOfLoad();
        if (!double.IsFinite(Moving)) throw new InvalidOperationException($"The solid flew apart at {Dials.Text(Time)} s: the time step isn't stable");
        Time += Step;
    }

    void SetLoad(int p, Vec3 force)
    {
        (outside[p * 3], outside[p * 3 + 1], outside[p * 3 + 2]) = (force.X, force.Y, force.Z);
        if (isLoaded[p] || force == default) return;
        isLoaded[p] = true;
        loadedPoints.Add(p);
    }

    void AddUpLoad()
    {
        foreach (int p in loadedPoints)
        {
            outside[p * 3] = outside[p * 3 + 1] = outside[p * 3 + 2] = 0;
            isLoaded[p] = false;
        }
        loadedPoints.Clear();
        if (isLoaded.Length < masses.Length) Array.Resize(ref isLoaded, masses.Length);
        foreach (int t in loadedTets)
            for (int n = 0; n < 10; n++)
            {
                int p = solid.Tets[t * 10 + n], o = (t * 10 + n) * 3;
                if (!isLoaded[p]) { isLoaded[p] = true; loadedPoints.Add(p); }
                outside[p * 3] += load[o]; outside[p * 3 + 1] += load[o + 1]; outside[p * 3 + 2] += load[o + 2];
            }
        newLoad = false;
    }

    /// <summary>What the load does in half a step, in J.</summary>
    double WorkOfLoad()
    {
        double work = 0;
        foreach (int p in loadedPoints) work += Vec3.Dot(Of(outside, p), Of(speeds, p));
        return work * Step / 2;
    }

    public void ClearLoad()
    {
        newLoad = true;
        foreach (int t in loadedTets)
        {
            loaded[t] = false;
            Array.Clear(load, t * 30, 30);
        }
        loadedTets.Clear();
    }

    /// <summary>Pushes on a place in a tetrahedron, given as shares of the corners, until <see cref="ClearLoad"/>.</summary>
    public void AddLoad(int tet, Vec3 place, Vec3 force)
    {
        if (!loaded[tet]) { loaded[tet] = true; loadedTets.Add(tet); }
        Span<double> shape = stackalloc double[10];
        Shares(place, shape);
        for (int n = 0; n < 10; n++)
        {
            int o = (tet * 10 + n) * 3;
            load[o] += shape[n] * force.X; load[o + 1] += shape[n] * force.Y; load[o + 2] += shape[n] * force.Z;
        }
    }

    static void Shares(Vec3 place, Span<double> shape)
    {
        ReadOnlySpan<double> l = [1 - place.X - place.Y - place.Z, place.X, place.Y, place.Z];
        for (int n = 0; n < 4; n++) shape[n] = l[n] * (2 * l[n] - 1);
        for (int m = 0; m < 6; m++) shape[m + 4] = 4 * l[TetMesh.Edges[m].A] * l[TetMesh.Edges[m].B];
    }

    /// <summary>How fast a place in a tetrahedron moves, and how far it went.</summary>
    public Vec3 SpeedIn(int tet, Vec3 place) => In(speeds, tet, place);
    public Vec3 MovedIn(int tet, Vec3 place) => In(moved, tet, place);

    Vec3 In(double[] list, int tet, Vec3 place)
    {
        Span<double> shape = stackalloc double[10];
        Shares(place, shape);
        Vec3 sum = default;
        for (int n = 0; n < 10; n++) sum += Of(list, solid.Tets[tet * 10 + n]) * shape[n];
        return sum;
    }

    /// <summary>For <see cref="Chunks"/>: of each point its mass, place, speed and if it's held, the 10 points of each tetrahedron, and the piece that one is in.</summary>
    internal (double[] Mass, Vec3[] At, Vec3[] Speed, bool[] Held, int[] Corners, int[] Piece) Broken()
    {
        var all = Enumerable.Range(0, points.Count);
        return ([.. all.Select(p => masses[p])], [.. all.Select(p => points[p] + Of(moved, p))], [.. all.Select(p => Of(speeds, p))],
            [.. all.Select(p => held[p * 3] + held[p * 3 + 1] + held[p * 3 + 2] > 0)], solid.Tets, PieceOf());
    }

    static Vec3 Of(double[] list, int p) => new(list[p * 3], list[p * 3 + 1], list[p * 3 + 2]);

    public TetShape Shape(int tet)
    {
        Vec3 At(int n) { int p = solid.Tets[tet * 10 + n]; return points[p] + Of(moved, p); }
        return new(At(0), At(1), At(2), At(3));
    }

    /// <summary>The average speed, or how far it went on average, by mass and for all points that were in some place at the start.</summary>
    public Vec3 Speed(Func<Vec3, bool>? which = null) => Average(speeds, which);
    public Vec3 Away(Func<Vec3, bool>? which = null) => Average(moved, which);

    /// <summary>Which part of the mass is further than this from where it was at the start.</summary>
    public double PartMoved(double far)
    {
        double there = 0, all = 0;
        for (int p = 0; p < points.Count; p++)
        {
            all += masses[p];
            if (Vec3.Dot(Of(moved, p), Of(moved, p)) > far * far) there += masses[p];
        }
        return there / all;
    }

    Vec3 Average(double[] list, Func<Vec3, bool>? which)
    {
        Vec3 sum = default;
        double all = 0;
        for (int p = 0; p < points.Count; p++)
        {
            if (which != null && !which(points[p])) continue;
            sum += Of(list, p) * masses[p];
            all += masses[p];
        }
        return sum * (1 / all);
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
            Array.Resize(ref outside, room * 3);
        }
        points.Add(points[point]);
        for (int x = 0; x < 3; x++)
        {
            moved[made * 3 + x] = moved[point * 3 + x];
            speeds[made * 3 + x] = speeds[point * 3 + x];
            held[made * 3 + x] = held[point * 3 + x];
            if (held[made * 3 + x] > 0) heldPlaces.Add(made * 3 + x);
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

    /// <summary>What a cut through the middle of z looks like.</summary>
    Picture Cross(string moment)
    {
        double z = points.Average(p => p.Z);
        var lines = new List<(double, double)[]>();
        for (int t = 0; t < Tetrahedra; t++)
        {
            var at = Enumerable.Range(0, 4).Select(n => solid.Tets[t * 10 + n]).Select(p => points[p] + Of(moved, p)).ToArray();
            var cut = TetMesh.Edges.Where(e => at[e.A].Z < z != at[e.B].Z < z)
                .Select(e => at[e.A] + (at[e.B] - at[e.A]) * ((z - at[e.A].Z) / (at[e.B].Z - at[e.A].Z))).ToArray();
            if (cut.Length < 3) continue;
            var middle = cut.Aggregate((a, b) => a + b) * (1.0 / cut.Length);
            var around = cut.OrderBy(c => Math.Atan2(c.Y - middle.Y, c.X - middle.X)).Select(c => (c.X, c.Y)).ToArray();
            lines.Add([.. around, around[0]]);
        }
        return new(moment, lines);
    }

    /// <summary>The mass of each piece in kg, and if any of it is still held.</summary>
    public List<(double Mass, bool Held)> PieceMasses()
    {
        var found = new Dictionary<int, (double Mass, bool Held)>();
        int[] piece = PieceOf();
        for (int t = 0; t < piece.Length; t++)
        {
            var (mass, holds) = found.GetValueOrDefault(piece[t]);
            for (int n = 0; n < 4; n++) holds |= held[solid.Tets[t * 10 + n] * 3] > 0;
            found[piece[t]] = (mass + density * solid.Volume(t), holds);
        }
        return [.. found.Values];
    }

    /// <summary>The edges of the tetrahedra on the front (the lowest z), or of a cut through the middle when there's no <paramref name="front"/>, with all movement made larger so it can be seen.</summary>
    public Picture SideView(string moment, double larger, double? front = 0)
    {
        if (front == null) return Cross(moment);
        var lines = new List<(double, double)[]>();
        var seen = new HashSet<int>();
        for (int t = 0; t < Tetrahedra; t++)
            for (int m = 0; m < 6; m++)
            {
                int a = solid.Tets[t * 10 + TetMesh.Edges[m].A], b = solid.Tets[t * 10 + TetMesh.Edges[m].B], middle = solid.Tets[t * 10 + 4 + m];
                if (points[a].Z == front && points[b].Z == front && seen.Add(middle)) lines.Add([At(a), At(middle), At(b)]);
            }
        return new(moment, lines);

        (double, double) At(int p) => (points[p].X + larger * moved[p * 3], points[p].Y + larger * moved[p * 3 + 1]);
    }
}
