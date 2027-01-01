using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace NJFLab.Simulator;

/// <summary>What a solid is made of, in SI units.</summary>
public sealed record Material(string Name, double Stiffness, double Poisson, double Density, double Strength, double CrackEnergy, double Crushing = double.PositiveInfinity)
{
    /// <summary>Ordinary concrete. The strength is for pulling, the crack energy in J for each m2 of crack, and it gets crushed at 30 MPa.</summary>
    public static readonly Material Concrete = new("concrete", 30e9, 0.2, 2400, 3e6, 100, 30e6);
    /// <summary>How far a crack has to open before nothing holds it together anymore, in m.</summary>
    public double CrackOpening => 2 * CrackEnergy / Strength;
    /// <summary>The two numbers of Lamé, that follow from the stiffness (E) and Poisson's ratio.</summary>
    public double Lambda => Stiffness * Poisson / ((1 + Poisson) * (1 - 2 * Poisson));
    public double Shear => Stiffness / (2 * (1 + Poisson));
    /// <summary>
    /// How much harder it gets to crush when it's also pressed from the sides (Drucker-Prager). It's for a friction
    /// of 30 degrees inside the material, that's on the low side for concrete.
    /// </summary>
    public const double Friction = 0.23094010767585;
}

/// <summary>
/// A solid that bends and springs back. With <c>turns</c> it can also turn as far as it wants: the stretch is
/// measured in a way that doesn't see turning (Green), and the stress is that of the solid before it turned.
/// Without, it's only for small bends, and twice as much load is exactly twice as much bend.
/// Displacements and forces are flat lists: x, y and z of point 0, then of point 1, and so on. The result doesn't depend on the number of threads.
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
    int[] firstSlot;              // for each point, its first place in the tetrahedra
    readonly int[] nextSlot;      // and for each place, the next one of the same point, or -1
    int points;
    readonly double[]? crushed;   // 24 per tetrahedron: the stretch that stays when the load is gone. Only with turns
    readonly double holds;        // how much shear it can take without any pressure, in Pa
    readonly double lambda, shear;
    readonly bool turns;

    public TetMesh Mesh { get; }
    public int Size => points * 3;
    /// <summary>Energy in J that went in to crushing the material.</summary>
    public double Crushed { get; private set; }
    internal int[] Tets => tets;
    internal double[] TetForceList => tetForces;
    internal double Volume(int t) => volumes[t];
    public ElasticSolid(TetMesh mesh, Material material, bool turns = false)
    {
        this.turns = turns;
        Mesh = mesh;
        tets = [.. mesh.Tets]; // a copy, because cracks change it
        count = mesh.Count;
        lambda = material.Lambda;
        shear = material.Shear;
        slopes = new double[count * 12];
        volumes = new double[count];
        tetForces = new double[count * 30];
        stresses = new double[count * 24];
        if (turns && double.IsFinite(material.Crushing))
        {
            crushed = new double[count * 24];
            holds = material.Crushing * (1 / Math.Sqrt(3) - Material.Friction);
        }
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

        points = mesh.Points.Length;
        firstSlot = new int[points];
        nextSlot = new int[tets.Length];
        Array.Fill(firstSlot, -1);
        for (int s = tets.Length - 1; s >= 0; s--) (nextSlot[s], firstSlot[tets[s]]) = (firstSlot[tets[s]], s);
    }

    /// <summary>After a crack gave some tetrahedra a new point, takes their places away from the old one.</summary>
    internal void Divide(int old, int made)
    {
        if (made >= firstSlot.Length) Array.Resize(ref firstSlot, made * 3 / 2 + 16);
        points = Math.Max(points, made + 1);
        int s = firstSlot[old], lastOld = -1, lastMade = -1;
        firstSlot[old] = firstSlot[made] = -1;
        while (s >= 0)
        {
            int next = nextSlot[s];
            nextSlot[s] = -1;
            bool isOld = tets[s] == old;
            int last = isOld ? lastOld : lastMade;
            if (last >= 0) nextSlot[last] = s; else firstSlot[isOld ? old : made] = s;
            if (isOld) lastOld = s; else lastMade = s;
            s = next;
        }
    }

    /// <summary>Adds up something that's given for each place in the tetrahedra, for one point.</summary>
    internal Vec3 SumAt(int point, double[] list)
    {
        Vec3 sum = default;
        for (int s = firstSlot[point]; s >= 0; s = nextSlot[s]) sum += new Vec3(list[s * 3], list[s * 3 + 1], list[s * 3 + 2]);
        return sum;
    }

    /// <summary>The share of the mass that a point has, in kg.</summary>
    internal double MassOf(int point, double density)
    {
        double mass = 0;
        for (int s = firstSlot[point]; s >= 0; s = nextSlot[s]) mass += MassPart(s % 10) * density * volumes[s / 10];
        return mass;
    }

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

    /// <summary>The stress anywhere in the four places isn't more than this, in any direction.</summary>
    internal double RoughStress(int t)
    {
        double most = 0;
        for (int q = 0; q < 4; q++)
        {
            var s = stresses.AsSpan(t * 24 + q * 6, 6);
            double xy = Math.Abs(s[3]), yz = Math.Abs(s[4]), zx = Math.Abs(s[5]);
            most = Math.Max(most, Math.Max(Math.Max(Math.Abs(s[0]) + xy + zx, Math.Abs(s[1]) + xy + yz), Math.Abs(s[2]) + yz + zx));
        }
        return most;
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
    internal double StretchTets(double[] moved)
    {
        if (crushed == null) return SumChunks(count, (from, to) =>
        {
            double sum = 0, none = 0;
            for (int t = from; t < to; t++) sum += StretchTet(t, moved, tets.AsSpan(t * 10, 10), tetForces.AsSpan(t * 30, 30), stresses.AsSpan(t * 24, 24), turns, default, ref none);
            return sum;
        }, TetChunk);

        var lost = new double[(count + TetChunk - 1) / TetChunk];
        double energy = SumChunks(count, (from, to) =>
        {
            double sum = 0, here = 0;
            for (int t = from; t < to; t++) sum += StretchTet(t, moved, tets.AsSpan(t * 10, 10), tetForces.AsSpan(t * 30, 30), stresses.AsSpan(t * 24, 24), turns, crushed.AsSpan(t * 24, 24), ref here);
            lost[from / TetChunk] = here;
            return sum;
        }, TetChunk);
        foreach (double l in lost) Crushed += l;
        return energy;
    }

    /// <summary>The second half of <see cref="Forces"/>: adds the forces of all tetrahedra up for each point.</summary>
    internal void AddUp(double[] forces) => SumChunks(points, (from, to) =>
    {
        for (int p = from; p < to; p++)
        {
            double x = 0, y = 0, z = 0;
            for (int s = firstSlot[p]; s >= 0; s = nextSlot[s])
            {
                int o = s * 3;
                x += tetForces[o]; y += tetForces[o + 1]; z += tetForces[o + 2];
            }
            forces[p * 3] = x; forces[p * 3 + 1] = y; forces[p * 3 + 2] = z;
        }
        return 0;
    });

    /// <summary>
    /// One tetrahedron. How fast the movement changes is the sum over the 4 corners of something that's
    /// different in each of the four places (h), times the slopes of the corners, that are the same everywhere.
    /// </summary>
    double StretchTet(int t, double[] moved, ReadOnlySpan<int> points, Span<double> f, Span<double> stress, bool turns, Span<double> crushed, ref double lost)
    {
        const double Mid = 4 * Far, Own = 4 * Far - 1, More = 4 * (Near - Far);
        Span<Vector256<double>> u = stackalloc Vector256<double>[10], basis = stackalloc Vector256<double>[4], total = stackalloc Vector256<double>[4], each = stackalloc Vector256<double>[16];
        for (int n = 0; n < 10; n++)
        {
            int p = points[n] * 3;
            u[n] = Vector256.Create(moved[p], moved[p + 1], moved[p + 2], 0);
        }
        // The middles are between corners 01, 02, 03, 12, 13 and 23
        basis[0] = Own * u[0] + Mid * (u[4] + u[5] + u[6]);
        basis[1] = Own * u[1] + Mid * (u[4] + u[7] + u[8]);
        basis[2] = Own * u[2] + Mid * (u[5] + u[7] + u[9]);
        basis[3] = Own * u[3] + Mid * (u[6] + u[8] + u[9]);
        total.Clear();
        var g = slopes.AsSpan(t * 12, 12);
        double weight = volumes[t] / 4, sum = 0;
        for (int q = 0; q < 4; q++)
        {
            Vector256<double> gx = default, gy = default, gz = default;
            for (int c = 0; c < 4; c++)
            {
                var h = basis[c] + More * u[Between(c, q)];
                gx += h * g[c * 3]; gy += h * g[c * 3 + 1]; gz += h * g[c * 3 + 2];
            }
            double xx = gx[0], yy = gy[1], zz = gz[2], xy = gy[0] + gx[1], yz = gz[1] + gy[2], zx = gx[2] + gz[0];
            if (turns)
            {
                xx += Vector256.Dot(gx, gx) / 2; yy += Vector256.Dot(gy, gy) / 2; zz += Vector256.Dot(gz, gz) / 2;
                xy += Vector256.Dot(gx, gy); yz += Vector256.Dot(gy, gz); zx += Vector256.Dot(gz, gx);
            }
            var stays = crushed.IsEmpty ? default : crushed.Slice(q * 6, 6);
            if (!stays.IsEmpty) { xx -= stays[0]; yy -= stays[1]; zz -= stays[2]; xy -= stays[3]; yz -= stays[4]; zx -= stays[5]; }
            double all = lambda * (xx + yy + zz);
            double sxx = all + 2 * shear * xx, syy = all + 2 * shear * yy, szz = all + 2 * shear * zz;
            double sxy = shear * xy, syz = shear * yz, szx = shear * zx;
            if (!stays.IsEmpty)
            {
                // What's over the limit changes the shape for good. The volume stays the same
                double mean = (sxx + syy + szz) / 3, dx = sxx - mean, dy = syy - mean, dz = szz - mean;
                double squares = (dx * dx + dy * dy + dz * dz) / 2 + sxy * sxy + syz * syz + szx * szx, most = Math.Max(0, holds - Material.Friction * 3 * mean);
                if (squares > most * most)
                {
                    double keep = most / Math.Sqrt(squares), over = (1 - keep) / (2 * shear);
                    Span<double> more = [over * dx, over * dy, over * dz, 2 * over * sxy, 2 * over * syz, 2 * over * szx];
                    sxx = mean + keep * dx; syy = mean + keep * dy; szz = mean + keep * dz; sxy *= keep; syz *= keep; szx *= keep;
                    xx -= more[0]; yy -= more[1]; zz -= more[2]; xy -= more[3]; yz -= more[4]; zx -= more[5];
                    for (int n = 0; n < 6; n++) stays[n] += more[n];
                    var was = stress.Slice(q * 6, 6);
                    lost += 0.5 * weight * ((was[0] + sxx) * more[0] + (was[1] + syy) * more[1] + (was[2] + szz) * more[2] + (was[3] + sxy) * more[3] + (was[4] + syz) * more[4] + (was[5] + szx) * more[5]);
                }
            }
            sum += 0.5 * weight * (sxx * xx + syy * yy + szz * zz + sxy * xy + syz * yz + szx * zx);
            var s = stress.Slice(q * 6, 6);
            (s[0], s[1], s[2], s[3], s[4], s[5]) = (sxx, syy, szz, sxy, syz, szx);

            var px = Vector256.Create(sxx, sxy, szx, 0);
            var py = Vector256.Create(sxy, syy, syz, 0);
            var pz = Vector256.Create(szx, syz, szz, 0);
            if (turns)
            {
                px += gx * sxx + gy * sxy + gz * szx;
                py += gx * sxy + gy * syy + gz * syz;
                pz += gx * szx + gy * syz + gz * szz;
            }
            for (int c = 0; c < 4; c++)
            {
                var pull = weight * (px * g[c * 3] + py * g[c * 3 + 1] + pz * g[c * 3 + 2]);
                total[c] += pull;
                each[c * 4 + q] = pull;
            }
        }
        for (int c = 0; c < 4; c++) Put(f, c, Own * total[c] + More * each[c * 5]);
        for (int m = 0; m < 6; m++)
        {
            var (a, b) = TetMesh.Edges[m];
            Put(f, m + 4, Mid * (total[a] + total[b]) + More * (each[a * 4 + b] + each[b * 4 + a]));
        }
        return sum;

        static void Put(Span<double> f, int n, Vector256<double> v) => (f[n * 3], f[n * 3 + 1], f[n * 3 + 2]) = (v[0], v[1], v[2]);
    }

    /// <summary>The point between two corners, or the corner itself.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Between(int a, int b) => a == b ? a : a + b + (a == 0 || b == 0 ? 3 : 4);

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
            var u = new double[30];
            Span<double> f = stackalloc double[30], stress = stackalloc double[24];
            double none = 0;
            for (int i = 0; i < 30; i++) u[i] = Math.Sin(1 + 7.3 * i); // anything uneven will do
            double fast = 0;
            for (int round = 0; round < 60; round++)
            {
                StretchTet(t, u, [0, 1, 2, 3, 4, 5, 6, 7, 8, 9], f, stress, false, default, ref none);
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
