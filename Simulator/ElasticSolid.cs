namespace NJFLab.Simulator;

/// <summary>What a solid is made of, in SI units.</summary>
public sealed record Material(string Name, double Stiffness, double Poisson, double Density, double Strength, double CrackEnergy)
{
    /// <summary>Ordinary concrete. The strength is for pulling, the crack energy in J for each m2 of crack.</summary>
    public static readonly Material Concrete = new("concrete", 30e9, 0.2, 2400, 3e6, 100);
    /// <summary>How far a crack has to open before nothing holds it together anymore, in m.</summary>
    public double CrackOpening => 2 * CrackEnergy / Strength;
    /// <summary>The two numbers of Lamé, that follow from the stiffness (E) and Poisson's ratio.</summary>
    public double Lambda => Stiffness * Poisson / ((1 + Poisson) * (1 - 2 * Poisson));
    public double Shear => Stiffness / (2 * (1 + Poisson));
}

/// <summary>
/// A solid that bends and springs back, for small bends. Displacements and forces are flat lists:
/// x, y and z of point 0, then of point 1, and so on. The result doesn't depend on the number of threads.
/// </summary>
public sealed class ElasticSolid
{
    // Four places in each tetrahedron where the stress is worked out, each for a quarter of the volume
    internal const double Near = 0.5854101966249685, Far = 0.1381966011250105;
    const int Chunk = 4096, TetChunk = 128; // numbers and tetrahedra that one thread does at a time

    readonly int[] tets;
    readonly int count;
    readonly double[] slopes;     // per tetrahedron, how fast the share of each corner changes in x, y and z
    readonly double[] volumes;
    readonly double[] tetForces;  // 30 per tetrahedron, before they're added up per point
    readonly double[] stresses;   // 24 per tetrahedron: xx, yy, zz, xy, yz and zx for each of the four places
    int[] firstSlot = [];         // for each point, where its places in the tetrahedra start in slots
    readonly int[] slots;
    readonly double lambda, shear;

    public TetMesh Mesh { get; }
    public int Size => (firstSlot.Length - 1) * 3;
    internal int[] Tets => tets;
    internal double[] TetForceList => tetForces;
    internal double Volume(int t) => volumes[t];
    public ElasticSolid(TetMesh mesh, Material material)
    {
        Mesh = mesh;
        tets = [.. mesh.Tets]; // a copy, because cracks change it
        count = mesh.Count;
        lambda = material.Lambda;
        shear = material.Shear;
        slopes = new double[count * 12];
        volumes = new double[count];
        tetForces = new double[count * 30];
        stresses = new double[count * 24];
        for (int t = 0; t < count; t++)
        {
            Vec3 a = mesh.Points[tets[t * 10]];
            Vec3 e1 = mesh.Points[tets[t * 10 + 1]] - a, e2 = mesh.Points[tets[t * 10 + 2]] - a, e3 = mesh.Points[tets[t * 10 + 3]] - a;
            double six = Vec3.Dot(e1, Vec3.Cross(e2, e3));
            volumes[t] = six / 6;
            Vec3 g1 = Vec3.Cross(e2, e3) * (1 / six), g2 = Vec3.Cross(e3, e1) * (1 / six), g3 = Vec3.Cross(e1, e2) * (1 / six);
            Vec3[] g = [(g1 + g2 + g3) * -1, g1, g2, g3];
            for (int n = 0; n < 4; n++)
                (slopes[t * 12 + n * 3], slopes[t * 12 + n * 3 + 1], slopes[t * 12 + n * 3 + 2]) = (g[n].X, g[n].Y, g[n].Z);
        }

        slots = new int[tets.Length];
        FindSlots(mesh.Points.Length);
    }

    /// <summary>Has to be done again after a crack gave some tetrahedra points of their own.</summary>
    internal void FindSlots(int points)
    {
        firstSlot = new int[points + 1];
        foreach (int p in tets) firstSlot[p + 1]++;
        for (int p = 0; p < points; p++) firstSlot[p + 1] += firstSlot[p];
        var next = firstSlot[..^1];
        for (int s = 0; s < tets.Length; s++) slots[next[tets[s]]++] = s;
    }

    /// <summary>All places in the tetrahedra where a point is used.</summary>
    internal ReadOnlySpan<int> SlotsOf(int point) => slots.AsSpan(firstSlot[point]..firstSlot[point + 1]);

    /// <summary>The stress in a tetrahedron, at the place with these shares of the four corners.</summary>
    internal void StressAt(int t, ReadOnlySpan<double> shares, Span<double> stress)
    {
        stress.Clear();
        for (int q = 0; q < 4; q++)
        {
            double part = (shares[q] - Far) / (Near - Far);
            for (int x = 0; x < 6; x++) stress[x] += part * stresses[t * 24 + q * 6 + x];
        }
    }
    /// <summary>How fast the share of each of the 10 points changes in x, y and z, at place q.</summary>
    void PointSlopes(int t, int q, Span<double> d)
    {
        var g = slopes.AsSpan(t * 12, 12);
        for (int n = 0; n < 4; n++)
        {
            double f = 4 * (n == q ? Near : Far) - 1;
            for (int x = 0; x < 3; x++) d[n * 3 + x] = f * g[n * 3 + x];
        }
        for (int m = 0; m < 6; m++)
        {
            var (a, b) = TetMesh.Edges[m];
            double la = 4 * (a == q ? Near : Far), lb = 4 * (b == q ? Near : Far);
            for (int x = 0; x < 3; x++) d[(m + 4) * 3 + x] = lb * g[a * 3 + x] + la * g[b * 3 + x];
        }
    }

    /// <summary>The forces it takes to hold the solid in this shape. Gives back the energy in it, in J.</summary>
    public double Forces(double[] moved, double[] forces)
    {
        double energy = StretchTets(moved);
        AddUp(forces);
        return energy;
    }

    /// <summary>The first half of <see cref="Forces"/>: the stress and the forces in each tetrahedron on its own.</summary>
    internal double StretchTets(double[] moved) => SumChunks(count, (from, to) =>
    {
        Span<double> u = stackalloc double[30], d = stackalloc double[30];
        double sum = 0;
        for (int t = from; t < to; t++)
        {
            for (int n = 0; n < 10; n++)
            {
                int p = tets[t * 10 + n] * 3;
                u[n * 3] = moved[p]; u[n * 3 + 1] = moved[p + 1]; u[n * 3 + 2] = moved[p + 2];
            }
            sum += StretchTet(t, u, d, tetForces.AsSpan(t * 30, 30), stresses.AsSpan(t * 24, 24));
        }
        return sum;
    }, TetChunk);

    /// <summary>The second half of <see cref="Forces"/>: adds the forces of all tetrahedra up for each point.</summary>
    internal void AddUp(double[] forces) => SumChunks(firstSlot.Length - 1, (from, to) =>
    {
        for (int p = from; p < to; p++)
        {
            double x = 0, y = 0, z = 0;
            for (int s = firstSlot[p]; s < firstSlot[p + 1]; s++)
            {
                int o = slots[s] * 3;
                x += tetForces[o]; y += tetForces[o + 1]; z += tetForces[o + 2];
            }
            forces[p * 3] = x; forces[p * 3 + 1] = y; forces[p * 3 + 2] = z;
        }
        return 0;
    });

    double StretchTet(int t, ReadOnlySpan<double> u, Span<double> d, Span<double> f, Span<double> stress)
    {
        f.Clear();
        double weight = volumes[t] / 4, sum = 0;
        for (int q = 0; q < 4; q++)
        {
            PointSlopes(t, q, d);
            double xx = 0, yy = 0, zz = 0, xy = 0, yz = 0, zx = 0;
            for (int n = 0; n < 30; n += 3)
            {
                double ux = u[n], uy = u[n + 1], uz = u[n + 2], dx = d[n], dy = d[n + 1], dz = d[n + 2];
                xx += ux * dx; yy += uy * dy; zz += uz * dz;
                xy += ux * dy + uy * dx; yz += uy * dz + uz * dy; zx += uz * dx + ux * dz;
            }
            double all = lambda * (xx + yy + zz);
            double sxx = all + 2 * shear * xx, syy = all + 2 * shear * yy, szz = all + 2 * shear * zz;
            double sxy = shear * xy, syz = shear * yz, szx = shear * zx;
            sum += 0.5 * weight * (sxx * xx + syy * yy + szz * zz + sxy * xy + syz * yz + szx * zx);
            for (int n = 0; n < 30; n += 3)
            {
                double dx = weight * d[n], dy = weight * d[n + 1], dz = weight * d[n + 2];
                f[n] += sxx * dx + sxy * dy + szx * dz;
                f[n + 1] += sxy * dx + syy * dy + syz * dz;
                f[n + 2] += szx * dx + syz * dy + szz * dz;
            }
            var s = stress.Slice(q * 6, 6);
            (s[0], s[1], s[2], s[3], s[4], s[5]) = (sxx, syy, szz, sxy, syz, szx);
        }
        return sum;
    }

    // With the mass spread so that every point has some: these are the parts of a corner and of a middle
    internal static double MassPart(int n) => n < 4 ? 1.0 / 36 : 4.0 / 27;

    /// <summary>
    /// The longest time step that's stable, in s. No solid can swing faster than the fastest of its
    /// tetrahedra on its own, so that one decides, and cracks don't change it.
    /// </summary>
    internal double LongestStep(double density)
    {
        double fastest = 0;
        var gate = new object();
        Parallel.For(0, count, t =>
        {
            Span<double> u = stackalloc double[30], d = stackalloc double[30], f = stackalloc double[30], stress = stackalloc double[24];
            for (int i = 0; i < 30; i++) u[i] = Math.Sin(1 + 7.3 * i); // anything uneven will do
            double fast = 0;
            for (int round = 0; round < 60; round++)
            {
                StretchTet(t, u, d, f, stress);
                double most = 0;
                for (int i = 0; i < 30; i++)
                {
                    f[i] /= MassPart(i / 3) * density * volumes[t];
                    if (Math.Abs(f[i]) > Math.Abs(most)) most = f[i];
                }
                fast = Math.Abs(most);
                for (int i = 0; i < 30; i++) u[i] = f[i] / most;
            }
            lock (gate) fastest = Math.Max(fastest, fast);
        });
        return 2 / Math.Sqrt(fastest);
    }
    /// <summary>How stiff each point is in its own direction. Only used to find the rest shape faster.</summary>
    double[] OwnStiffness()
    {
        var own = new double[Size];
        Span<double> d = stackalloc double[30];
        for (int t = 0; t < count; t++)
            for (int q = 0; q < 4; q++)
            {
                PointSlopes(t, q, d);
                for (int n = 0; n < 10; n++)
                {
                    double all = d[n * 3] * d[n * 3] + d[n * 3 + 1] * d[n * 3 + 1] + d[n * 3 + 2] * d[n * 3 + 2];
                    for (int x = 0; x < 3; x++)
                        own[tets[t * 10 + n] * 3 + x] += volumes[t] / 4 * (shear * all + (lambda + shear) * d[n * 3 + x] * d[n * 3 + x]);
                }
            }
        return own;
    }

    /// <summary>
    /// The shape in which the solid comes to rest under a load, with some points held in place
    /// (conjugate gradients). Stops with an error when it can't find it, and never gives half an answer.
    /// </summary>
    public (double[] Moved, int Rounds) Rest(double[] load, bool[] held, double exactness = 1e-9)
    {
        int size = Size;
        double[] moved = new double[size], push = new double[size], left = new double[size], way = new double[size];
        double[] own = OwnStiffness();
        for (int i = 0; i < size; i++)
        {
            own[i] = held[i / 3] ? 0 : 1 / own[i];
            left[i] = held[i / 3] ? 0 : load[i];
            way[i] = own[i] * left[i];
        }
        double start = Math.Sqrt(Dot(left, left));
        if (start == 0) return (moved, 0);
        double now = SumChunks(size, (from, to) => { double s = 0; for (int i = from; i < to; i++) s += left[i] * left[i] * own[i]; return s; });
        for (int round = 1; round <= 200_000; round++)
        {
            Forces(way, push);
            double alpha = now / SumChunks(size, (from, to) =>
            {
                double s = 0;
                for (int i = from; i < to; i++) if (own[i] != 0) s += way[i] * push[i];
                return s;
            });
            double off = SumChunks(size, (from, to) =>
            {
                double s = 0;
                for (int i = from; i < to; i++)
                {
                    if (own[i] == 0) continue;
                    moved[i] += alpha * way[i];
                    left[i] -= alpha * push[i];
                    s += left[i] * left[i];
                }
                return s;
            });
            if (!double.IsFinite(off)) break;
            if (Math.Sqrt(off) < exactness * start) return (moved, round);
            double before = now;
            now = SumChunks(size, (from, to) => { double s = 0; for (int i = from; i < to; i++) s += left[i] * left[i] * own[i]; return s; });
            double beta = now / before;
            SumChunks(size, (from, to) => { for (int i = from; i < to; i++) way[i] = own[i] * left[i] + beta * way[i]; return 0; });
        }
        throw new InvalidOperationException("The solid didn't come to rest: is it held in place anywhere?");
    }

    public static double Dot(double[] a, double[] b) =>
        SumChunks(a.Length, (from, to) => { double s = 0; for (int i = from; i < to; i++) s += a[i] * b[i]; return s; });

    /// <summary>Does the work in chunks of a fixed size, and adds those up in a fixed order.</summary>
    internal static double SumChunks(int length, Func<int, int, double> work, int chunk = Chunk)
    {
        int chunks = (length + chunk - 1) / chunk;
        if (chunks == 1) return work(0, length);
        var parts = new double[chunks];
        Parallel.For(0, chunks, c => parts[c] = work(c * chunk, Math.Min(length, (c + 1) * chunk)));
        double sum = 0;
        foreach (double part in parts) sum += part;
        return sum;
    }
}
