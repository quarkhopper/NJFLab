namespace NJFLab.Simulator;

/// <summary>What a solid is made of, in SI units.</summary>
public sealed record Material(string Name, double Stiffness, double Poisson)
{
    public static readonly Material Concrete = new("concrete", 30e9, 0.2);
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
    const double Near = 0.5854101966249685, Far = 0.1381966011250105;
    const int Chunk = 4096, TetChunk = 128; // numbers and tetrahedra that one thread does at a time

    readonly int[] tets;
    readonly int count;
    readonly double[] slopes;     // per tetrahedron, how fast the share of each corner changes in x, y and z
    readonly double[] volumes;
    readonly double[] tetForces;  // 30 per tetrahedron, before they're added up per point
    readonly int[] firstSlot, slots; // for each point, its places in the tetrahedra
    readonly double lambda, shear;

    public TetMesh Mesh { get; }
    public int Size => Mesh.Points.Length * 3;

    public ElasticSolid(TetMesh mesh, Material material)
    {
        Mesh = mesh;
        tets = mesh.Tets;
        count = mesh.Count;
        lambda = material.Lambda;
        shear = material.Shear;
        slopes = new double[count * 12];
        volumes = new double[count];
        tetForces = new double[count * 30];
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

        firstSlot = new int[mesh.Points.Length + 1];
        foreach (int p in tets) firstSlot[p + 1]++;
        for (int p = 0; p < mesh.Points.Length; p++) firstSlot[p + 1] += firstSlot[p];
        slots = new int[tets.Length];
        var next = firstSlot[..^1];
        for (int s = 0; s < tets.Length; s++) slots[next[tets[s]]++] = s;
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
        double energy = SumChunks(count, (from, to) =>
        {
            Span<double> d = stackalloc double[30];
            double sum = 0;
            for (int t = from; t < to; t++)
            {
                var f = tetForces.AsSpan(t * 30, 30);
                f.Clear();
                double weight = volumes[t] / 4;
                for (int q = 0; q < 4; q++)
                {
                    PointSlopes(t, q, d);
                    double xx = 0, yy = 0, zz = 0, xy = 0, yz = 0, zx = 0;
                    for (int n = 0; n < 10; n++)
                    {
                        int p = tets[t * 10 + n] * 3;
                        double ux = moved[p], uy = moved[p + 1], uz = moved[p + 2];
                        double dx = d[n * 3], dy = d[n * 3 + 1], dz = d[n * 3 + 2];
                        xx += ux * dx; yy += uy * dy; zz += uz * dz;
                        xy += ux * dy + uy * dx; yz += uy * dz + uz * dy; zx += uz * dx + ux * dz;
                    }
                    double all = lambda * (xx + yy + zz);
                    double sxx = all + 2 * shear * xx, syy = all + 2 * shear * yy, szz = all + 2 * shear * zz;
                    double sxy = shear * xy, syz = shear * yz, szx = shear * zx;
                    sum += 0.5 * weight * (sxx * xx + syy * yy + szz * zz + sxy * xy + syz * yz + szx * zx);
                    for (int n = 0; n < 10; n++)
                    {
                        double dx = weight * d[n * 3], dy = weight * d[n * 3 + 1], dz = weight * d[n * 3 + 2];
                        f[n * 3] += sxx * dx + sxy * dy + szx * dz;
                        f[n * 3 + 1] += sxy * dx + syy * dy + syz * dz;
                        f[n * 3 + 2] += szx * dx + syz * dy + szz * dz;
                    }
                }
            }
            return sum;
        }, TetChunk);
        SumChunks(firstSlot.Length - 1, (from, to) =>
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
        return energy;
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
    static double SumChunks(int length, Func<int, int, double> work, int chunk = Chunk)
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
